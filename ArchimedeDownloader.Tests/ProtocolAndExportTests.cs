using System.Globalization;
using System.Xml.Linq;
using ArchiLog.Export;
using ArchiLog.Localization;
using ArchiLog.Models;
using ArchiLog.Protocol;

namespace ArchiLog.Tests;

public class ProtocolAndExportTests
{
    [Fact]
    public void Archimede_FullDownloadAndParse_WithWraparoundAndRetry_Works()
    {
        // Build an 8 KB (0x2000) memory image for a Cressi Archimede (TUSA IQ700 layout)
        // Profile ringbuffer: 0x0000..0x1F60 (251 pages of 32 bytes)
        // Logbook: 0x1F80..0x2000 (4 pages = 128 bytes), config at +0x3C
        var memory = new byte[CressiEdyMemoryLayout.TusaIq700.MemSize];
        Array.Fill(memory, (byte)0xFF);

        // Dive 1 (older): 2 pages (64 bytes), placed at page 250 (0x1F40) wrapping around to page 0 (0x0000) -> ends at page 1 (0x0020)
        var dive1 = BuildArchimedeDive(
            year2Digit: 25, month: 10, day: 14, hour: 9, minute: 30,
            maxDepthTenths: 245, avgDepthTenths: 142, tempTenths: 185,
            durationMinutes: 42, o2Percent: 21,
            depthsTenths: [50, 150, 245, 180, 50]);

        // Dive 2 (newer): 2 pages (64 bytes), placed at page 1 (0x0020) -> ends at page 3 (0x0060)
        var dive2 = BuildArchimedeDive(
            year2Digit: 25, month: 10, day: 15, hour: 14, minute: 15,
            maxDepthTenths: 312, avgDepthTenths: 198, tempTenths: 162,
            durationMinutes: 35, o2Percent: 32,
            depthsTenths: [80, 220, 312, 120, 50]);

        // Write dive1 across wraparound boundary: first 32 bytes at 0x1F40, next 32 bytes at 0x0000
        Buffer.BlockCopy(dive1, 0, memory, 0x1F40, 32);
        Buffer.BlockCopy(dive1, 32, memory, 0x0000, 32);

        // Write dive2 at 0x0020..0x0060
        Buffer.BlockCopy(dive2, 0, memory, 0x0020, 64);

        // Populate logbook at 0x1F80
        int lb = CressiEdyMemoryLayout.TusaIq700.RbLogbookOffset;
        memory[lb + 0] = 250; // entry 0 -> page 250 (0x1F40)
        memory[lb + 1] = 1;   // entry 1 -> page 1 (0x0020)
        memory[lb + 0x3C + 0] = 1; // last = 1
        memory[lb + 0x3C + 1] = 0; // first = 0
        memory[lb + 0x3C + 2] = 3; // eop = page 3 (0x0060)

        var transport = new SimulatedCressiTransport(DiveComputerModel.Archimede, memory, corruptEchoOnce: true);

        DownloadResult result;
        using (var device = new CressiEdyDevice(transport))
        {
            device.Open("COM99");
            result = device.DownloadDives();
        }

        // Verify serial settings & quit command
        Assert.Equal(1200, transport.CurrentBaudRate);
        Assert.True(transport.DtrEnabled);
        Assert.False(transport.RtsEnabled);
        Assert.True(transport.QuitReceived);

        Assert.Equal(DiveComputerModel.Archimede, result.Model);
        Assert.Equal(2, result.Dives.Count);

        // Newest dive first (#2)
        var d2 = result.Dives[0];
        Assert.Equal(2, d2.DiveNumber);
        Assert.Equal(new DateTime(2025, 10, 15, 14, 15, 0), d2.StartTime);
        Assert.Equal(31.2, d2.MaxDepthMeters, 1);
        Assert.Equal(19.8, d2.AvgDepthMeters, 1);
        Assert.Equal(16.2, d2.MinTemperatureCelsius!.Value, 1);
        Assert.Equal(35 * 60, d2.DurationSeconds);
        Assert.Single(d2.GasMixes);
        Assert.Equal(32, d2.GasMixes[0].OxygenPercent);
        Assert.Equal(5, d2.Samples.Count);
        Assert.Equal(30, d2.Samples[0].TimeSeconds);
        Assert.Equal(8.0, d2.Samples[0].DepthMeters, 1);
        Assert.Equal(0, d2.Samples[0].GasMixIndex);
        Assert.Null(d2.Samples[1].GasMixIndex);

        // Older dive (#1, wrapped across ringbuffer boundary!)
        var d1 = result.Dives[1];
        Assert.Equal(1, d1.DiveNumber);
        Assert.Equal(new DateTime(2025, 10, 14, 9, 30, 0), d1.StartTime);
        Assert.Equal(24.5, d1.MaxDepthMeters, 1);
        Assert.Equal(14.2, d1.AvgDepthMeters, 1);
        Assert.Equal(18.5, d1.MinTemperatureCelsius!.Value, 1);
        Assert.Equal(42 * 60, d1.DurationSeconds);
        Assert.Single(d1.GasMixes);
        Assert.Equal(21, d1.GasMixes[0].OxygenPercent);
        Assert.Equal(5, d1.Samples.Count);
        Assert.Equal(24.5, d1.Samples[2].DepthMeters, 1);
    }

    [Fact]
    public void Edy_FullDownload_SwitchesTo4800BaudAndReads128BytePackets()
    {
        var memory = new byte[CressiEdyMemoryLayout.CressiEdy.MemSize];
        Array.Fill(memory, (byte)0xFF);

        // Single 64-byte dive at start of Edy profile ringbuffer (0x3FE0)
        var dive = BuildEdyDive(
            year2Digit: 26, month: 6, day: 20, hour: 11, minute: 5,
            maxDepthTenths: 185, avgDepthTenths: 110, tempTenths: 210,
            durationMinutes: 2, durationSeconds: 45, o2Percent: 21,
            depthsTenths: [40, 120, 185, 90]);

        Buffer.BlockCopy(dive, 0, memory, 0x3FE0, dive.Length);

        int lb = CressiEdyMemoryLayout.CressiEdy.RbLogbookOffset;
        // Entry 0 -> relative page 0 (2 bytes LE)
        memory[lb + 0] = 0x00;
        memory[lb + 1] = 0x00;
        memory[lb + 0x7C + 0] = 0; // last = 0
        memory[lb + 0x7C + 1] = 0; // first = 0
        memory[lb + 0x7C + 2] = 2; // eop = 2 pages (64 bytes)
        memory[lb + 0x7C + 3] = 0;

        var transport = new SimulatedCressiTransport(DiveComputerModel.Edy, memory);

        DownloadResult result;
        using (var device = new CressiEdyDevice(transport))
        {
            device.Open("COM5");
            result = device.DownloadDives();
        }

        Assert.Equal(4800, transport.CurrentBaudRate);
        Assert.True(transport.QuitReceived);
        Assert.Equal(DiveComputerModel.Edy, result.Model);
        Assert.Single(result.Dives);

        var parsed = result.Dives[0];
        Assert.Equal(new DateTime(2026, 6, 20, 11, 5, 0), parsed.StartTime);
        Assert.Equal(18.5, parsed.MaxDepthMeters, 1);
        Assert.Equal(11.0, parsed.AvgDepthMeters, 1);
        Assert.Equal(21.0, parsed.MinTemperatureCelsius!.Value, 1);
        Assert.Equal(2 * 60 + 45, parsed.DurationSeconds);
        Assert.Equal(4, parsed.Samples.Count);
        Assert.Equal(1, parsed.Samples[0].TimeSeconds); // Edy uses 1s interval
    }

    [Fact]
    public void UddfExporter_GeneratesValidUddf320WithSiUnitsAndSurfaceStartAndEnd()
    {
        var air = new GasMix(0.21, 0.79, 0.0);
        var ean32 = new GasMix(0.32, 0.68, 0.0);

        var newerDive = new DiveRecord
        {
            DiveNumber = 2,
            StartTime = new DateTime(2025, 10, 15, 14, 15, 0),
            MaxDepthMeters = 31.2,
            AvgDepthMeters = 19.8,
            DurationSeconds = 120,
            MinTemperatureCelsius = 16.2,
            Model = DiveComputerModel.Archimede,
            GasMixes = [ean32],
            Samples =
            [
                new DiveSample(30, 8.0, 0),
                new DiveSample(60, 22.0, null),
                new DiveSample(90, 3.2, null)
            ]
        };

        var olderDive = new DiveRecord
        {
            DiveNumber = 1,
            StartTime = new DateTime(2025, 10, 14, 9, 30, 0),
            MaxDepthMeters = 24.5,
            AvgDepthMeters = 14.2,
            DurationSeconds = 2520,
            MinTemperatureCelsius = 18.5,
            Model = DiveComputerModel.Archimede,
            GasMixes = [air],
            Samples =
            [
                new DiveSample(30, 5.0, 0),
                new DiveSample(60, 24.5, null)
            ]
        };

        // Pass newest first; exporter should sort chronologically
        XDocument doc = UddfExporter.BuildDocument([newerDive, olderDive]);
        XNamespace ns = UddfExporter.UddfNs;

        Assert.Equal("3.2.0", doc.Root!.Attribute("version")?.Value);
        Assert.Equal("ArchiLog", doc.Root.Element(ns + "generator")?.Element(ns + "name")?.Value);

        var mixes = doc.Root.Element(ns + "gasdefinitions")!.Elements(ns + "mix").ToList();
        Assert.Equal(2, mixes.Count);
        Assert.Contains(mixes, m => m.Element(ns + "name")?.Value == "Air" && m.Element(ns + "o2")?.Value == "0.210");
        Assert.Contains(mixes, m => m.Element(ns + "name")?.Value == "EAN32" && m.Element(ns + "o2")?.Value == "0.320");

        var dives = doc.Root
            .Element(ns + "profiledata")!
            .Element(ns + "repetitiongroup")!
            .Elements(ns + "dive")
            .ToList();

        Assert.Equal(2, dives.Count);
        // First exported dive should be the older one
        Assert.Equal("2025-10-14T09:30:00",
            dives[0].Element(ns + "informationbeforedive")!.Element(ns + "datetime")!.Value);
        Assert.Equal("2025-10-15T14:15:00",
            dives[1].Element(ns + "informationbeforedive")!.Element(ns + "datetime")!.Value);

        // Verify Kelvin conversion: 18.5 °C + 273.15 = 291.65 K
        var afterDive1 = dives[0].Element(ns + "informationafterdive")!;
        Assert.Equal("291.65", afterDive1.Element(ns + "lowesttemperature")!.Value);
        Assert.Equal("24.5", afterDive1.Element(ns + "greatestdepth")!.Value);
        Assert.Equal("2520.0", afterDive1.Element(ns + "diveduration")!.Value);

        // Verify initial surface waypoint, sample waypoints, AND closing surface waypoint (0.0 m)
        var waypoints1 = dives[0].Element(ns + "samples")!.Elements(ns + "waypoint").ToList();
        Assert.Equal(4, waypoints1.Count);
        Assert.Equal("0.0", waypoints1[0].Element(ns + "divetime")!.Value);
        Assert.Equal("0.0", waypoints1[0].Element(ns + "depth")!.Value);
        Assert.Equal(air.UddfId, waypoints1[0].Element(ns + "switchmix")!.Attribute("ref")!.Value);
        Assert.Equal("30.0", waypoints1[1].Element(ns + "divetime")!.Value);
        Assert.Equal("5.0", waypoints1[1].Element(ns + "depth")!.Value);
        Assert.Equal("60.0", waypoints1[2].Element(ns + "divetime")!.Value);
        Assert.Equal("24.5", waypoints1[2].Element(ns + "depth")!.Value);
        Assert.Equal("90.0", waypoints1[3].Element(ns + "divetime")!.Value);
        Assert.Equal("0.0", waypoints1[3].Element(ns + "depth")!.Value);

        // For dive 2, DurationSeconds = 120 matches lastSample (90) + interval (30)
        var waypoints2 = dives[1].Element(ns + "samples")!.Elements(ns + "waypoint").ToList();
        Assert.Equal(5, waypoints2.Count);
        Assert.Equal("120.0", waypoints2[^1].Element(ns + "divetime")!.Value);
        Assert.Equal("0.0", waypoints2[^1].Element(ns + "depth")!.Value);
    }

    [Fact]
    public void Localization_SwitchesBetweenGermanAndEnglish()
    {
        var original = AppStrings.Instance.CurrentLanguage;
        try
        {
            var dive = new DiveRecord
            {
                StartTime = new DateTime(2025, 10, 14, 9, 30, 0),
                MaxDepthMeters = 24.5
            };

            AppStrings.Instance.CurrentLanguage = AppLanguage.German;
            Assert.Equal("Tauchgänge herunterladen", AppStrings.Instance.DownloadButton);
            Assert.Equal("14.10.2025 09:30", dive.StartTimeFormatted);
            Assert.Equal("24,5 m", dive.MaxDepthFormatted);

            AppStrings.Instance.CurrentLanguage = AppLanguage.English;
            Assert.Equal("Download Dives", AppStrings.Instance.DownloadButton);
            Assert.Equal("2025-10-14 09:30", dive.StartTimeFormatted);
            Assert.Equal("24.5 m", dive.MaxDepthFormatted);
        }
        finally
        {
            AppStrings.Instance.CurrentLanguage = original;
        }
    }

    private static byte[] BuildArchimedeDive(
        int year2Digit, int month, int day, int hour, int minute,
        int maxDepthTenths, int avgDepthTenths, int tempTenths,
        int durationMinutes, int o2Percent, int[] depthsTenths)
    {
        var data = new byte[64];
        Array.Fill(data, (byte)0xFF);

        // Archimede nibble offsets from cressi_edy_parser.c:
        // datetime_y=2 (2), datetime_md=5 (1+2), datetime_hm=25 (2+2)
        // maxdepth=9 (3), avgdepth=22 (3), divetime=29 (3), gasmix=43 (2), temperature=45 (3)
        EncodeBcd(data, 2, year2Digit, 2);
        SetNibble(data, 5, month); // 1 nibble: 1..12 (0x1..0xC)
        EncodeBcd(data, 6, day, 2);
        EncodeBcd(data, 9, maxDepthTenths, 3);
        EncodeBcd(data, 22, avgDepthTenths, 3);
        EncodeBcd(data, 25, hour, 2);
        EncodeBcd(data, 27, minute, 2);
        EncodeBcd(data, 29, durationMinutes, 3);
        EncodeBcd(data, 43, o2Percent, 2);
        EncodeBcd(data, 45, tempTenths, 3);

        int offset = 32;
        foreach (int depth in depthsTenths)
        {
            data[offset] = 0x00;
            data[offset + 1] = 0x00;
            EncodeBcd(data, offset * 2 + 1, depth, 3);
            offset += 2;
        }
        data[offset] = 0xFF;

        return data;
    }

    private static byte[] BuildEdyDive(
        int year2Digit, int month, int day, int hour, int minute,
        int maxDepthTenths, int avgDepthTenths, int tempTenths,
        int durationMinutes, int durationSeconds, int o2Percent, int[] depthsTenths)
    {
        var data = new byte[64];
        Array.Fill(data, (byte)0xFF);

        // Edy nibble offsets from cressi_edy_parser.c:
        // avgdepth=1 (3), maxdepth=5 (3), datetime_y=8 (2), datetime_md=10 (1+2)
        // temperature=22 (3), divetime=25 (1+2), datetime_hm=28 (2+2), gasmix=46 (3 mixes going backward by 2)
        EncodeBcd(data, 1, avgDepthTenths, 3);
        EncodeBcd(data, 5, maxDepthTenths, 3);
        EncodeBcd(data, 8, year2Digit, 2);
        SetNibble(data, 10, month);
        EncodeBcd(data, 11, day, 2);
        EncodeBcd(data, 22, tempTenths, 3);
        EncodeBcd(data, 25, durationMinutes, 1);
        EncodeBcd(data, 26, durationSeconds, 2);
        EncodeBcd(data, 28, hour, 2);
        EncodeBcd(data, 30, minute, 2);
        EncodeBcd(data, 46, o2Percent, 2);
        // Disable 2nd gas mix at 44 with 0xF
        SetNibble(data, 44, 0x0F);

        int offset = 32;
        foreach (int depth in depthsTenths)
        {
            data[offset] = 0x00;
            data[offset + 1] = 0x00;
            EncodeBcd(data, offset * 2 + 1, depth, 3);
            offset += 2;
        }
        data[offset] = 0xFF;

        return data;
    }

    private static void EncodeBcd(byte[] data, int nibbleOffset, int value, int digits)
    {
        string text = value.ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0');
        for (int i = 0; i < digits; i++)
        {
            SetNibble(data, nibbleOffset + i, text[i] - '0');
        }
    }

    private static void SetNibble(byte[] data, int nibbleOffset, int value)
    {
        int byteIndex = nibbleOffset / 2;
        if ((nibbleOffset & 1) == 0)
        {
            data[byteIndex] = (byte)((data[byteIndex] & 0x0F) | ((value & 0x0F) << 4));
        }
        else
        {
            data[byteIndex] = (byte)((data[byteIndex] & 0xF0) | (value & 0x0F));
        }
    }

    /// <summary>
    /// Simulates a Cressi Archimede / Edy dive computer over serial wire protocol.
    /// </summary>
    private sealed class SimulatedCressiTransport : ISerialTransport
    {
        private readonly DiveComputerModel _model;
        private readonly byte[] _memory;
        private readonly Queue<byte> _rxQueue = new();
        private readonly List<byte> _cmdBuffer = [];
        private bool _corruptEchoOnce;

        public int CurrentBaudRate { get; private set; }
        public bool DtrEnabled { get; private set; }
        public bool RtsEnabled { get; private set; }
        public bool QuitReceived { get; private set; }

        public SimulatedCressiTransport(DiveComputerModel model, byte[] memory, bool corruptEchoOnce = false)
        {
            _model = model;
            _memory = memory;
            _corruptEchoOnce = corruptEchoOnce;
        }

        public void Open(string portName, int baudRate, int readTimeoutMs, bool dtrEnable, bool rtsEnable)
        {
            CurrentBaudRate = baudRate;
            DtrEnabled = dtrEnable;
            RtsEnabled = rtsEnable;
        }

        public void SetBaudRate(int baudRate) => CurrentBaudRate = baudRate;
        public void PurgeInput()
        {
            _rxQueue.Clear();
            _cmdBuffer.Clear();
        }
        public void PurgeAll() => PurgeInput();
        public void Sleep(int milliseconds, CancellationToken cancellationToken) => cancellationToken.ThrowIfCancellationRequested();

        public void Write(byte[] buffer, int offset, int count)
        {
            for (int i = 0; i < count; i++)
            {
                byte b = buffer[offset + i];
                _cmdBuffer.Add(b);

                // Inject a single corrupted echo on a memory read to test retry logic
                if (_corruptEchoOnce && _cmdBuffer.Count == 1 && b == 0x45)
                {
                    _corruptEchoOnce = false;
                    _rxQueue.Enqueue(0x00);
                    _cmdBuffer.Clear();
                    continue;
                }

                // Echo every command byte
                _rxQueue.Enqueue(b);
                HandleCommand();
            }
        }

        private void HandleCommand()
        {
            if (_cmdBuffer.Count == 3 && _cmdBuffer[0] == 0x41 && _cmdBuffer[1] == 0x42 && _cmdBuffer[2] == 0x43)
            {
                // Init 1: 3-byte answer
                _rxQueue.Enqueue(0x11);
                _rxQueue.Enqueue(0x22);
                _rxQueue.Enqueue(0x33);
                _cmdBuffer.Clear();
            }
            else if (_cmdBuffer.Count == 1 && _cmdBuffer[0] == 0x44)
            {
                // Init 2: model byte
                _rxQueue.Enqueue((byte)_model);
                _cmdBuffer.Clear();
            }
            else if (_cmdBuffer.Count == 1 && _cmdBuffer[0] == 0x0C)
            {
                // Init 3: trailer 0x45
                _rxQueue.Enqueue(0x45);
                _cmdBuffer.Clear();
            }
            else if (_cmdBuffer.Count == 1 && _cmdBuffer[0] == 0x46)
            {
                // Quit
                QuitReceived = true;
                _cmdBuffer.Clear();
            }
            else if (_cmdBuffer.Count == 3 && _cmdBuffer[0] == 0x45 && _cmdBuffer[1] == 0x52)
            {
                // Archimede read page (32 bytes, nibble-reversed on the wire!) + 0x45 trailer
                int page = _cmdBuffer[2];
                int addr = page * CressiEdyDevice.PageSize;
                for (int i = 0; i < CressiEdyDevice.PageSize; i++)
                {
                    byte raw = _memory[addr + i];
                    byte wire = (byte)(((raw & 0xF0) >> 4) | ((raw & 0x0F) << 4));
                    _rxQueue.Enqueue(wire);
                }
                _rxQueue.Enqueue(0x45);
                _cmdBuffer.Clear();
            }
            else if (_cmdBuffer.Count == 3 && _cmdBuffer[0] == 0x52)
            {
                // Edy / IQ700 read 4 pages (128 bytes) + 0x45 trailer
                int page = (_cmdBuffer[1] << 8) | _cmdBuffer[2];
                int addr = page * CressiEdyDevice.PageSize;
                for (int i = 0; i < CressiEdyDevice.PageSize * 4; i++)
                {
                    _rxQueue.Enqueue(_memory[addr + i]);
                }
                _rxQueue.Enqueue(0x45);
                _cmdBuffer.Clear();
            }
        }

        public void ReadExact(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            for (int i = 0; i < count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_rxQueue.Count == 0)
                    throw new TimeoutException("Simulated timeout.");
                buffer[offset + i] = _rxQueue.Dequeue();
            }
        }

        public void Dispose() { }
    }
}
