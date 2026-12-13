// SPDX-License-Identifier: GPL-3.0-or-later
//
// Copyright (C) 2026 René Bretz
//
// Ported from libdivecomputer (src/cressi_edy.c):
// Copyright (C) Jef Driesen and libdivecomputer contributors
// Original source licensed under LGPL-2.1-or-later (https://www.libdivecomputer.org/)

using ArchiLog.Localization;
using ArchiLog.Models;

namespace ArchiLog.Protocol;

public sealed class DiveComputerProtocolException(string message, Exception? inner = null)
    : Exception(message, inner);

public sealed record DownloadProgress(
    int CurrentBytes,
    int TotalBytes,
    string StatusMessage,
    int DivesLoaded = 0)
{
    public double Percentage => TotalBytes > 0
        ? Math.Clamp(100.0 * CurrentBytes / TotalBytes, 0.0, 100.0)
        : 0.0;
}

public sealed record DownloadResult(
    DiveComputerModel Model,
    byte RawModelByte,
    IReadOnlyList<DiveRecord> Dives);

/// <summary>
/// Port of libdivecomputer cressi_edy.c serial protocol for Cressi Archimede / Archimede 2,
/// TUSA IQ-700, and Cressi Edy dive computers.
/// </summary>
public sealed class CressiEdyDevice : IDisposable
{
    public const int MaxRetries = 4;
    public const int PageSize = 32;
    public const int HeaderSize = 32;

    private readonly ISerialTransport _transport;
    private readonly Action<string>? _log;

    private bool _isOpen;
    private byte _rawModelByte;
    private DiveComputerModel _model;
    private int _packetSize;
    private CressiEdyMemoryLayout? _layout;

    public DiveComputerModel Model => _model;
    public byte RawModelByte => _rawModelByte;

    public CressiEdyDevice(ISerialTransport? transport = null, Action<string>? log = null)
    {
        _transport = transport ?? new SerialPortTransport();
        _log = log;
    }

    public void Open(string portName, CancellationToken cancellationToken = default)
    {
        Log($"Opening serial port {portName} (1200 8N1, DTR=1, RTS=0)...");
        _transport.Open(portName, baudRate: 1200, readTimeoutMs: 1000, dtrEnable: true, rtsEnable: false);
        _isOpen = true;

        try
        {
            _transport.Sleep(300, cancellationToken);
            _transport.PurgeAll();

            // Init 1: 0x41 0x42 0x43 ("ABC") -> 3 bytes answer
            try
            {
                Log("Sending Init 1 (0x41 0x42 0x43)...");
                var init1Answer = new byte[3];
                Transfer([0x41, 0x42, 0x43], init1Answer, 0, init1Answer.Length, expectTrailer: false, cancellationToken);
                Log($"Init 1 response: {Convert.ToHexString(init1Answer)}");
            }
            catch (Exception ex) when (ex is TimeoutException or DiveComputerProtocolException)
            {
                // Matches libdivecomputer cressi_edy.c behavior where init1 failure is non-fatal
                Log($"Note: Init 1 without valid response ({ex.Message}), continuing with Init 2...");
            }

            // Init 2: 0x44 ("D") -> 1 byte model answer
            Log("Sending Init 2 (0x44) for model identification...");
            var modelAnswer = new byte[1];
            try
            {
                Transfer([0x44], modelAnswer, 0, 1, expectTrailer: false, cancellationToken);
            }
            catch (Exception ex) when (ex is TimeoutException or DiveComputerProtocolException)
            {
                throw new DiveComputerProtocolException(AppStrings.Instance.NoResponseFromDeviceError, ex);
            }

            _rawModelByte = modelAnswer[0];
            _model = Enum.IsDefined(typeof(DiveComputerModel), _rawModelByte)
                ? (DiveComputerModel)_rawModelByte
                : DiveComputerModel.Unknown;

            Log($"Model detected: {_model.ToDisplayName(_rawModelByte)} (0x{_rawModelByte:X2})");

            if (_model != DiveComputerModel.Archimede)
            {
                Log("Sending Init 3 (0x0C)...");
                Transfer([0x0C], [], 0, 0, expectTrailer: true, cancellationToken);
            }

            _packetSize = _model == DiveComputerModel.Archimede ? PageSize : PageSize * 4;
            _layout = _model is DiveComputerModel.Iq700 or DiveComputerModel.Archimede
                ? CressiEdyMemoryLayout.TusaIq700
                : CressiEdyMemoryLayout.CressiEdy;

            if (_model != DiveComputerModel.Archimede)
            {
                Log("Switching baud rate to 4800 8N1...");
                _transport.SetBaudRate(4800);
            }

            _transport.Sleep(300, cancellationToken);
            _transport.PurgeAll();
        }
        catch
        {
            CloseQuietly();
            throw;
        }
    }

    public DownloadResult DownloadDives(
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!_isOpen || _layout is null)
            throw new InvalidOperationException(AppStrings.Instance.DeviceNotOpenedError);

        var layout = _layout;
        int logbookSize = 4 * PageSize;
        int initialMax = logbookSize + (layout.RbProfileEnd - layout.RbProfileBegin);

        progress?.Report(new DownloadProgress(0, initialMax, AppStrings.Instance.ReadingLogbookStatus));

        // Read the logbook data (4 pages = 128 bytes)
        var logbook = new byte[logbookSize];
        ReadMemory(layout.RbLogbookOffset, logbook, logbook.Length, cancellationToken);

        int last = logbook[layout.Config + 0];
        int first = logbook[layout.Config + 1];

        Log($"Logbook pointers: first={first} (0x{first:X2}), last={last} (0x{last:X2})");

        if (first < layout.RbLogbookBegin || first >= layout.RbLogbookEnd ||
            last < layout.RbLogbookBegin || last >= layout.RbLogbookEnd)
        {
            if (last == 0xFF)
            {
                Log("Logbook is empty (no dives stored).");
                progress?.Report(new DownloadProgress(logbookSize, logbookSize, AppStrings.Instance.NoDivesFoundOnDeviceStatus));
                return new DownloadResult(_model, _rawModelByte, []);
            }

            throw new DiveComputerProtocolException(
                $"Invalid ringbuffer pointers detected in logbook (first=0x{first:X2}, last=0x{last:X2}).");
        }

        int count = RingBuffer.Distance(first, last, RingBufferMode.Empty, layout.RbLogbookBegin, layout.RbLogbookEnd) + 1;

        int eop = ReadUIntLE(logbook, layout.Config + 2, layout.RbLogbookSize) * PageSize + layout.RbProfileBegin;
        if (eop < layout.RbProfileBegin || eop >= layout.RbProfileEnd)
        {
            throw new DiveComputerProtocolException($"Invalid profile end pointer (0x{eop:X4}).");
        }

        Log($"Logbook reports {count} dive(s), profile end at 0x{eop:X4}.");

        // Determine total bytes & check for profile ringbuffer overflow
        int total = 0;
        int idx = last;
        int previous = eop;
        int profileCapacity = layout.RbProfileEnd - layout.RbProfileBegin;

        for (int i = 0; i < count; i++)
        {
            int current = ReadUIntLE(logbook, idx * layout.RbLogbookSize, layout.RbLogbookSize) * PageSize + layout.RbProfileBegin;
            if (current < layout.RbProfileBegin || current >= layout.RbProfileEnd)
            {
                throw new DiveComputerProtocolException($"Invalid profile pointer for entry {idx} (0x{current:X4}).");
            }

            int length = RingBuffer.Distance(current, previous, RingBufferMode.Full, layout.RbProfileBegin, layout.RbProfileEnd);
            if (total + length > profileCapacity)
            {
                Log($"Profile ringbuffer overflow detected: limiting to newest {i} dive(s).");
                count = i;
                break;
            }

            total += length;
            previous = current;

            if (idx == layout.RbLogbookBegin)
                idx = layout.RbLogbookEnd;
            idx--;
        }

        int totalBytesToRead = logbookSize + total;
        int currentBytesRead = logbookSize;
        progress?.Report(new DownloadProgress(currentBytesRead, totalBytesToRead, AppStrings.Instance.DownloadingDivesProgress(count)));

        if (count == 0)
        {
            return new DownloadResult(_model, _rawModelByte, []);
        }

        var rbStream = new RingBufferStream(
            ReadMemory,
            PageSize,
            _packetSize,
            layout.RbProfileBegin,
            layout.RbProfileEnd,
            eop);

        var dives = new List<DiveRecord>(count);
        idx = last;
        previous = eop;

        for (int i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            int current = ReadUIntLE(logbook, idx * layout.RbLogbookSize, layout.RbLogbookSize) * PageSize + layout.RbProfileBegin;
            if (current < layout.RbProfileBegin || current >= layout.RbProfileEnd)
            {
                throw new DiveComputerProtocolException($"Invalid profile pointer (0x{current:X4}).");
            }

            int length = RingBuffer.Distance(current, previous, RingBufferMode.Full, layout.RbProfileBegin, layout.RbProfileEnd);
            var diveData = new byte[length];

            int diveIndexForProgress = i + 1;
            rbStream.ReadBackward(
                diveData,
                0,
                length,
                bytes =>
                {
                    currentBytesRead += bytes;
                    progress?.Report(new DownloadProgress(
                        currentBytesRead,
                        totalBytesToRead,
                        AppStrings.Instance.DownloadingDiveStepProgress(diveIndexForProgress, count),
                        dives.Count));
                },
                cancellationToken);

            if (length < HeaderSize)
            {
                throw new DiveComputerProtocolException($"Dive header too small ({length} bytes).");
            }

            // Dives are read newest-first, so dive number counts down from count to 1
            int diveNumber = count - i;
            var dive = CressiEdyParser.Parse(diveData, _model, _rawModelByte, diveNumber);
            dives.Add(dive);

            Log($"Dive #{diveNumber}: {dive.StartTimeFormatted}, max {dive.MaxDepthFormatted}, duration {dive.DurationFormatted}, {dive.SampleCount} samples.");

            previous = current;
            if (idx == layout.RbLogbookBegin)
                idx = layout.RbLogbookEnd;
            idx--;
        }

        progress?.Report(new DownloadProgress(
            totalBytesToRead,
            totalBytesToRead,
            AppStrings.Instance.DownloadSuccessProgress(dives.Count),
            dives.Count));

        return new DownloadResult(_model, _rawModelByte, dives);
    }

    public void ReadMemory(int address, byte[] data, int size, CancellationToken cancellationToken = default)
    {
        if (address % PageSize != 0 || size % _packetSize != 0)
            throw new ArgumentException($"Invalid memory address (0x{address:X4}) or packet size ({size}).");

        var command = new byte[3];
        int nbytes = 0;

        while (nbytes < size)
        {
            cancellationToken.ThrowIfCancellationRequested();

            int number = address / PageSize;
            if (_model == DiveComputerModel.Archimede)
            {
                command[0] = 0x45; // 'E'
                command[1] = 0x52; // 'R'
                command[2] = (byte)(number & 0xFF);
            }
            else
            {
                command[0] = 0x52; // 'R'
                command[1] = (byte)((number >> 8) & 0xFF);
                command[2] = (byte)(number & 0xFF);
            }

            Transfer(command, data, nbytes, _packetSize, expectTrailer: true, cancellationToken);

            nbytes += _packetSize;
            address += _packetSize;
        }

        if (_model == DiveComputerModel.Archimede)
        {
            ReverseNibbles(data, 0, size);
        }
    }

    private void Transfer(
        byte[] command,
        byte[] answer,
        int answerOffset,
        int answerLength,
        bool expectTrailer,
        CancellationToken cancellationToken)
    {
        int retries = 0;
        while (true)
        {
            try
            {
                SendPacket(command, answer, answerOffset, answerLength, expectTrailer, cancellationToken);
                return;
            }
            catch (Exception ex) when (ex is TimeoutException or DiveComputerProtocolException)
            {
                if (retries++ >= MaxRetries)
                {
                    throw;
                }

                Log($"Transfer error ({ex.Message}), retry {retries}/{MaxRetries}...");
                _transport.Sleep(300, cancellationToken);
                _transport.PurgeInput();
            }
        }
    }

    private void SendPacket(
        byte[] command,
        byte[] answer,
        int answerOffset,
        int answerLength,
        bool expectTrailer,
        CancellationToken cancellationToken)
    {
        var singleByte = new byte[1];

        for (int i = 0; i < command.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            singleByte[0] = command[i];
            _transport.Write(singleByte, 0, 1);

            _transport.ReadExact(singleByte, 0, 1, cancellationToken);
            if (singleByte[0] != command[i])
            {
                throw new DiveComputerProtocolException(
                    $"Unexpected echo: expected 0x{command[i]:X2}, received 0x{singleByte[0]:X2}.");
            }
        }

        if (answerLength > 0)
        {
            _transport.ReadExact(answer, answerOffset, answerLength, cancellationToken);
        }

        if (expectTrailer)
        {
            _transport.ReadExact(singleByte, 0, 1, cancellationToken);
            if (singleByte[0] != 0x45)
            {
                throw new DiveComputerProtocolException(
                    $"Unexpected packet trailer byte: expected 0x45, received 0x{singleByte[0]:X2}.");
            }
        }
    }

    private void SendQuit()
    {
        if (!_isOpen) return;

        try
        {
            Log("Sending Quit command (0x46)...");
            Transfer([0x46], [], 0, 0, expectTrailer: false, CancellationToken.None);
        }
        catch (Exception ex)
        {
            Log($"Note while closing: {ex.Message}");
        }
    }

    private void CloseQuietly()
    {
        _isOpen = false;
        _transport.Dispose();
    }

    public void Dispose()
    {
        if (_isOpen)
        {
            SendQuit();
            CloseQuietly();
        }
        else
        {
            _transport.Dispose();
        }
    }

    internal static void ReverseNibbles(byte[] data, int offset, int count)
    {
        for (int i = offset; i < offset + count; i++)
        {
            byte tmp = data[i];
            data[i] = (byte)(((tmp & 0xF0) >> 4) | ((tmp & 0x0F) << 4));
        }
    }

    internal static int ReadUIntLE(byte[] data, int offset, int length)
    {
        int value = 0;
        int shift = 0;
        for (int i = 0; i < length; i++)
        {
            value |= data[offset + i] << shift;
            shift += 8;
        }
        return value;
    }

    private void Log(string message) => _log?.Invoke(message);
}
