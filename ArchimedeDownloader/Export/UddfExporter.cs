using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using ArchiLog.Localization;
using ArchiLog.Models;

namespace ArchiLog.Export;

/// <summary>
/// Exports selected dives to a standards-compliant UDDF 3.2.0 XML file.
/// All physical units follow UDDF SI conventions: meters, seconds, Kelvin, and 0.0-1.0 gas fractions.
/// </summary>
public static class UddfExporter
{
    public static readonly XNamespace UddfNs = "http://www.streit.cc/uddf/3.2/";

    public static void SaveToFile(IEnumerable<DiveRecord> dives, string filePath)
    {
        var document = BuildDocument(dives);

        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = true,
            IndentChars = "  ",
            NewLineChars = "\n"
        };

        using var writer = XmlWriter.Create(filePath, settings);
        document.Save(writer);
    }

    public static XDocument BuildDocument(IEnumerable<DiveRecord> dives)
    {
        var orderedDives = dives
            .OrderBy(d => d.StartTime ?? DateTime.MinValue)
            .ThenBy(d => d.DiveNumber)
            .ToList();

        if (orderedDives.Count == 0)
        {
            throw new InvalidOperationException(AppStrings.Instance.NoDivesSelectedForExportError);
        }

        // Collect deduplicated gas definitions across all selected dives
        var gasMixMap = new Dictionary<string, GasMix>(StringComparer.Ordinal);
        foreach (var dive in orderedDives)
        {
            foreach (var mix in dive.GasMixes)
            {
                gasMixMap.TryAdd(mix.UddfId, mix);
            }
        }

        var root = new XElement(UddfNs + "uddf",
            new XAttribute("version", "3.2.0"),
            new XElement(UddfNs + "generator",
                new XElement(UddfNs + "name", "ArchiLog"),
                new XElement(UddfNs + "version", "1.0.0"),
                new XElement(UddfNs + "datetime", DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture))));

        if (gasMixMap.Count > 0)
        {
            var gasDefinitions = new XElement(UddfNs + "gasdefinitions");
            foreach (var (id, mix) in gasMixMap)
            {
                gasDefinitions.Add(new XElement(UddfNs + "mix",
                    new XAttribute("id", id),
                    new XElement(UddfNs + "name", mix.Name),
                    new XElement(UddfNs + "o2", FormatDouble(mix.Oxygen, "0.000")),
                    new XElement(UddfNs + "n2", FormatDouble(mix.Nitrogen, "0.000")),
                    new XElement(UddfNs + "he", FormatDouble(mix.Helium, "0.000")),
                    new XElement(UddfNs + "ar", "0.000"),
                    new XElement(UddfNs + "h2", "0.000")));
            }
            root.Add(gasDefinitions);
        }

        var repetitionGroup = new XElement(UddfNs + "repetitiongroup",
            new XAttribute("id", "rg_1"));

        for (int i = 0; i < orderedDives.Count; i++)
        {
            var dive = orderedDives[i];
            repetitionGroup.Add(BuildDiveElement(dive, i + 1));
        }

        root.Add(new XElement(UddfNs + "profiledata", repetitionGroup));

        return new XDocument(new XDeclaration("1.0", "utf-8", null), root);
    }

    private static XElement BuildDiveElement(DiveRecord dive, int exportIndex)
    {
        var diveElement = new XElement(UddfNs + "dive",
            new XAttribute("id", $"dive_{exportIndex}"));

        // 1. informationbeforedive
        var beforeDive = new XElement(UddfNs + "informationbeforedive");
        if (dive.DiveNumber > 0)
        {
            beforeDive.Add(new XElement(UddfNs + "divenumber", dive.DiveNumber.ToString(CultureInfo.InvariantCulture)));
        }
        if (dive.StartTime.HasValue)
        {
            beforeDive.Add(new XElement(UddfNs + "datetime",
                dive.StartTime.Value.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)));
        }
        diveElement.Add(beforeDive);

        // 2. samples
        int lastWaypointTime = 0;
        if (dive.Samples.Count > 0)
        {
            var samplesElement = new XElement(UddfNs + "samples");
            bool initialMixEmittedAtZero = false;

            if (dive.Samples[0].TimeSeconds > 0)
            {
                var startWaypoint = new XElement(UddfNs + "waypoint",
                    new XElement(UddfNs + "depth", "0.0"),
                    new XElement(UddfNs + "divemode", new XAttribute("type", "opencircuit")),
                    new XElement(UddfNs + "divetime", "0.0"));

                if (dive.Samples[0].GasMixIndex is int firstMixIdx &&
                    firstMixIdx >= 0 && firstMixIdx < dive.GasMixes.Count)
                {
                    startWaypoint.Add(new XElement(UddfNs + "switchmix",
                        new XAttribute("ref", dive.GasMixes[firstMixIdx].UddfId)));
                    initialMixEmittedAtZero = true;
                }

                samplesElement.Add(startWaypoint);
            }

            for (int s = 0; s < dive.Samples.Count; s++)
            {
                var sample = dive.Samples[s];
                var waypoint = new XElement(UddfNs + "waypoint",
                    new XElement(UddfNs + "depth", FormatDouble(sample.DepthMeters, "0.0")),
                    new XElement(UddfNs + "divetime", FormatDouble(sample.TimeSeconds, "0.0")));

                if (sample.GasMixIndex is int mixIdx &&
                    mixIdx >= 0 && mixIdx < dive.GasMixes.Count &&
                    !(s == 0 && initialMixEmittedAtZero))
                {
                    waypoint.Add(new XElement(UddfNs + "switchmix",
                        new XAttribute("ref", dive.GasMixes[mixIdx].UddfId)));
                }

                samplesElement.Add(waypoint);
                lastWaypointTime = sample.TimeSeconds;
            }

            // Cressi computers stop recording samples before reaching 0.0 m; append the closing surface waypoint.
            if (dive.Samples[^1].DepthMeters > 0.0)
            {
                int surfaceEndTime = dive.GetSurfaceEndTimeSeconds();
                samplesElement.Add(new XElement(UddfNs + "waypoint",
                    new XElement(UddfNs + "depth", "0.0"),
                    new XElement(UddfNs + "divetime", FormatDouble(surfaceEndTime, "0.0"))));
                lastWaypointTime = surfaceEndTime;
            }

            diveElement.Add(samplesElement);
        }

        // 3. informationafterdive
        var afterDive = new XElement(UddfNs + "informationafterdive");

        if (dive.MinTemperatureCelsius is double minTempC)
        {
            double kelvin = minTempC + 273.15;
            afterDive.Add(new XElement(UddfNs + "lowesttemperature", FormatDouble(kelvin, "0.00")));
        }

        afterDive.Add(new XElement(UddfNs + "greatestdepth", FormatDouble(dive.MaxDepthMeters, "0.0")));

        if (dive.AvgDepthMeters > 0)
        {
            afterDive.Add(new XElement(UddfNs + "averagedepth", FormatDouble(dive.AvgDepthMeters, "0.0")));
        }

        int durationSec = dive.DurationSeconds > 0
            ? Math.Max(dive.DurationSeconds, lastWaypointTime)
            : lastWaypointTime;

        afterDive.Add(new XElement(UddfNs + "diveduration", FormatDouble(durationSec, "0.0")));

        afterDive.Add(new XElement(UddfNs + "notes",
            new XElement(UddfNs + "para",
                AppStrings.Instance.UddfDownloadedFromNote(dive.Model.ToDisplayName(dive.RawModelByte)))));

        diveElement.Add(afterDive);

        return diveElement;
    }

    private static string FormatDouble(double value, string format) =>
        value.ToString(format, CultureInfo.InvariantCulture);
}
