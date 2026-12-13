// SPDX-License-Identifier: GPL-3.0-or-later
//
// Copyright (C) 2026 René Bretz
//
// Ported from libdivecomputer (src/rbstream.c):
// Copyright (C) Jef Driesen and libdivecomputer contributors
// Original source licensed under LGPL-2.1-or-later (https://www.libdivecomputer.org/)

namespace ArchiLog.Protocol;

/// <summary>
/// Port of libdivecomputer rbstream.c (backward direction) for reading dive profiles
/// across ringbuffer wraparound boundaries.
/// </summary>
public sealed class RingBufferStream
{
    private readonly Action<int, byte[], int, CancellationToken> _readMemory;
    private readonly int _pageSize;
    private readonly int _packetSize;
    private readonly int _begin;
    private readonly int _end;
    private readonly byte[] _cache;

    private int _address;
    private int _available;
    private int _skip;

    public RingBufferStream(
        Action<int, byte[], int, CancellationToken> readMemory,
        int pageSize,
        int packetSize,
        int begin,
        int end,
        int startAddress)
    {
        if (pageSize <= 0 || packetSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(pageSize), "Page and packet size must be > 0.");
        if (packetSize % pageSize != 0)
            throw new ArgumentException("Packet size must be a multiple of page size.");
        if (begin % pageSize != 0 || end % pageSize != 0)
            throw new ArgumentException("Ringbuffer boundaries must be aligned to page size.");
        if (begin > end)
            throw new ArgumentException("Ringbuffer boundaries are reversed.");
        if (packetSize > end - begin)
            throw new ArgumentException("Packet size is larger than ringbuffer size.");
        if (startAddress < begin || startAddress > end)
            throw new ArgumentOutOfRangeException(nameof(startAddress), "Start address is outside ringbuffer.");

        _readMemory = readMemory;
        _pageSize = pageSize;
        _packetSize = packetSize;
        _begin = begin;
        _end = end;
        _cache = new byte[packetSize];

        // Backward mode initialization matching dc_rbstream_new:
        _address = ICeil(startAddress, pageSize);
        _skip = _address - startAddress;
        _available = 0;
    }

    public void ReadBackward(
        byte[] destination,
        int destinationOffset,
        int size,
        Action<int>? onBytesRead,
        CancellationToken cancellationToken)
    {
        int nbytes = 0;
        int offset = size;

        while (nbytes < size)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (_available == 0)
            {
                // Handle the ringbuffer wrap point.
                if (_address == _begin)
                    _address = _end;

                // Calculate the packet length up to begin.
                int len = _packetSize;
                if (_begin + len > _address)
                    len = _address - _begin;

                // Read a full packet into cache starting at (_address - len).
                _readMemory(_address - len, _cache, _packetSize, cancellationToken);

                // Move to the end of the next packet.
                _address -= len;
                _available = len - _skip;
                _skip = 0;
            }

            int length = _available;
            if (nbytes + length > size)
                length = size - nbytes;

            offset -= length;
            _available -= length;

            Buffer.BlockCopy(_cache, _available, destination, destinationOffset + offset, length);

            onBytesRead?.Invoke(length);
            nbytes += length;
        }
    }

    private static int ICeil(int x, int n) => ((x + n - 1) / n) * n;
}
