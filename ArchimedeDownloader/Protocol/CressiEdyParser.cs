// SPDX-License-Identifier: GPL-3.0-or-later
//
// Copyright (C) 2026 René Bretz
//
// Ported from libdivecomputer (src/cressi_edy_parser.c):
// Copyright (C) Jef Driesen and libdivecomputer contributors
// Original source licensed under LGPL-2.1-or-later (https://www.libdivecomputer.org/)

using System.IO;
using ArchiLog.Models;

namespace ArchiLog.Protocol;

/// <summary>
/// Port of libdivecomputer cressi_edy_parser.c for Cressi Archimede / Archimede 2,
/// TUSA IQ-700, and Cressi Edy dive logs.
/// </summary>
public static class CressiEdyParser
{
    public const int HeaderSize = 32;

    private sealed record ParserLayout(
        int DateTimeY,
        int DateTimeMd,
        int DateTimeHm,
        int AvgDepth,
        int MaxDepth,
        int Temperature,
        int DiveTime,
        int GasMix,
        int GasMixCount);

    private static readonly ParserLayout EdyLayout = new(
        DateTimeY: 8,
        DateTimeMd: 10,
        DateTimeHm: 28,
        AvgDepth: 1,
        MaxDepth: 5,
        Temperature: 22,
        DiveTime: 25,
        GasMix: 46,
        GasMixCount: 3);

    private static readonly ParserLayout ArchimedeLayout = new(
        DateTimeY: 2,
        DateTimeMd: 5,
        DateTimeHm: 25,
        AvgDepth: 22,
        MaxDepth: 9,
        Temperature: 45,
        DiveTime: 29,
        GasMix: 43,
        GasMixCount: 1);

    public static DiveRecord Parse(byte[] data, DiveComputerModel model, byte rawModelByte, int diveNumber = 0)
    {
        if (data.Length < HeaderSize)
        {
            throw new InvalidDataException($"Tauchgang-Header ist zu klein ({data.Length} Bytes, erwartet mindestens {HeaderSize}).");
        }

        var layout = model == DiveComputerModel.Archimede ? ArchimedeLayout : EdyLayout;

        var startTime = ParseDateTime(data, layout);

        int durationSeconds = model == DiveComputerModel.Edy
            ? Decode(data, layout.DiveTime, 1) * 60 + Decode(data, layout.DiveTime + 1, 2)
            : Decode(data, layout.DiveTime, 3) * 60;

        double maxDepth = Decode(data, layout.MaxDepth, 3) / 10.0;
        double avgDepth = Decode(data, layout.AvgDepth, 3) / 10.0;
        double minTemp = Decode(data, layout.Temperature, 3) / 10.0;

        var gasMixes = ParseGasMixes(data, layout);
        var samples = ParseSamples(data, model, gasMixes.Count);

        return new DiveRecord
        {
            DiveNumber = diveNumber,
            StartTime = startTime,
            MaxDepthMeters = maxDepth,
            AvgDepthMeters = avgDepth,
            DurationSeconds = durationSeconds,
            MinTemperatureCelsius = minTemp > 0 && minTemp < 60 ? minTemp : null,
            Model = model,
            RawModelByte = rawModelByte,
            GasMixes = gasMixes,
            Samples = samples,
            RawData = (byte[])data.Clone()
        };
    }

    private static DateTime? ParseDateTime(ReadOnlySpan<byte> data, ParserLayout layout)
    {
        int year = Decode(data, layout.DateTimeY, 2) + 2000;
        int month = Decode(data, layout.DateTimeMd, 1);
        int day = Decode(data, layout.DateTimeMd + 1, 2);
        int hour = Decode(data, layout.DateTimeHm, 2);
        int minute = Decode(data, layout.DateTimeHm + 2, 2);

        if (month is < 1 or > 12) return null;
        if (day < 1 || day > DateTime.DaysInMonth(year, month)) return null;
        if (hour is < 0 or > 23) return null;
        if (minute is < 0 or > 59) return null;

        try
        {
            return new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Local);
        }
        catch
        {
            return null;
        }
    }

    private static List<GasMix> ParseGasMixes(ReadOnlySpan<byte> data, ParserLayout layout)
    {
        int count = CountGasMixes(data, layout);
        var mixes = new List<GasMix>(count);

        for (int i = 0; i < count; i++)
        {
            double oxygen = Decode(data, layout.GasMix - i * 2, 2) / 100.0;
            if (oxygen is <= 0.0 or > 1.0)
            {
                oxygen = 0.21;
            }
            double helium = 0.0;
            double nitrogen = Math.Max(0.0, 1.0 - oxygen - helium);
            mixes.Add(new GasMix(oxygen, nitrogen, helium));
        }

        return mixes;
    }

    private static int CountGasMixes(ReadOnlySpan<byte> data, ParserLayout layout)
    {
        int i = 0;
        while (i < layout.GasMixCount)
        {
            int state = Decode(data, layout.GasMix - i * 2, 1);
            if (state == 0x0F)
                break;
            i++;
        }
        return i;
    }

    private static List<DiveSample> ParseSamples(ReadOnlySpan<byte> data, DiveComputerModel model, int gasMixCount)
    {
        int interval = 30;
        if (model == DiveComputerModel.Edy)
        {
            interval = 1;
        }
        else if (model == DiveComputerModel.Iq700)
        {
            if ((data[0x07] & 0x40) != 0)
                interval = 15;
        }

        var samples = new List<DiveSample>();
        int time = 0;
        int currentGasMix = -1;
        int offset = HeaderSize;

        while (offset + 2 <= data.Length)
        {
            if (data[offset] == 0xFF)
                break;

            int extra = (data[offset] & 0x80) != 0 ? 4 : 0;

            time += interval;
            double depth = Decode(data[offset..], 1, 3) / 10.0;

            int? switchedGasMix = null;
            if (gasMixCount > 0)
            {
                int idx = (data[offset] & 0x60) >> 5;
                if (model is DiveComputerModel.Iq700 or DiveComputerModel.Archimede)
                    idx = 0;

                if (idx >= 0 && idx < gasMixCount && idx != currentGasMix)
                {
                    switchedGasMix = idx;
                    currentGasMix = idx;
                }
            }

            samples.Add(new DiveSample(time, depth, switchedGasMix));
            offset += 2 + extra;
        }

        return samples;
    }

    internal static int Decode(ReadOnlySpan<byte> data, int nibbleOffset, int count)
    {
        int result = 0;
        for (int i = 0; i < count; i++)
        {
            byte b = data[nibbleOffset / 2];
            int nibble = (nibbleOffset & 1) == 0
                ? (b >> 4) & 0x0F
                : b & 0x0F;

            result = result * 10 + nibble;
            nibbleOffset++;
        }
        return result;
    }
}
