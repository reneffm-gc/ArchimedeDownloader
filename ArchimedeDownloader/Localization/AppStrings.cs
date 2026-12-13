using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Reflection;

namespace ArchiLog.Localization;

public enum AppLanguage
{
    German,
    English
}

public sealed record LanguageOption(AppLanguage Language, string DisplayName);

public sealed class AppStrings : INotifyPropertyChanged
{
    private static readonly string SettingsFilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ArchiLog",
        "language.txt");

    public static AppStrings Instance { get; } = new();

    public static IReadOnlyList<LanguageOption> AvailableLanguages { get; } =
    [
        new(AppLanguage.German, "Deutsch"),
        new(AppLanguage.English, "English")
    ];

    private AppLanguage _currentLanguage;

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? LanguageChanged;

    private AppStrings()
    {
        _currentLanguage = LoadSavedLanguage();
    }

    public AppLanguage CurrentLanguage
    {
        get => _currentLanguage;
        set
        {
            if (_currentLanguage == value) return;
            _currentLanguage = value;
            SaveLanguage(value);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
            LanguageChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public CultureInfo CurrentCulture => _currentLanguage == AppLanguage.English
        ? CultureInfo.GetCultureInfo("en-US")
        : CultureInfo.GetCultureInfo("de-DE");

    private string T(string de, string en) => _currentLanguage == AppLanguage.English ? en : de;

    private readonly string programmversion = Assembly.GetExecutingAssembly().GetName().Version?.ToString(2) ?? "1.0";
    // Window & Top Bar
    public string WindowTitle => T(
        "ArchiLog - Archimede I/II and IQ-700 Downloader & UDDF Export v" + programmversion,
        "ArchiLog - Archimede I/II and IQ-700 Downloader & UDDF Export v" + programmversion);

    public string ComPortLabel => T("COM-Port:", "COM Port:");
    public string RefreshButton => T("Aktualisieren", "Refresh");
    public string DownloadButton => T("Tauchgänge herunterladen", "Download Dives");
    public string CancelButton => T("Abbrechen", "Cancel");
    public string LanguageLabel => T("Sprache:", "Language:");

    // Dive List
    public string DownloadedDivesTitle => T("Heruntergeladene Tauchgänge", "Downloaded Dives");
    public string SelectAllButton => T("Alle auswählen", "Select All");
    public string SelectNoneButton => T("Keine auswählen", "Select None");

    // DataGrid Columns
    public string ColExport => T("Export", "Export");
    public string ColNumber => T("Nr.", "#");
    public string ColDateTime => T("Datum & Uhrzeit", "Date & Time");
    public string ColMaxDepth => T("Max. Tiefe", "Max Depth");
    public string ColAvgDepth => T("Ø Tiefe", "Avg Depth");
    public string ColDuration => T("Dauer", "Duration");
    public string ColMinTemp => T("Min. Temp.", "Min Temp");
    public string ColGas => T("Gas", "Gas");
    public string ColSamples => T("Messpunkte", "Samples");

    // Profile Preview
    public string ProfilePreviewTitle => T("Tiefenprofil-Vorschau", "Depth Profile Preview");
    public string ProfileSelectDiveHint => T(
        "Tauchgang in der Liste anklicken, um das Tiefenprofil anzuzeigen.",
        "Click a dive in the list to display its depth profile.");
    public string ProfileNoSamplesHint => T(
        "Für diesen Tauchgang sind keine Profil-Messpunkte vorhanden.",
        "No profile samples available for this dive.");

    // Log & Export Bar
    public string ShowConnectionLogHeader => T("Verbindungsprotokoll anzeigen", "Show Connection Log");
    public string ExportFormatHint => T(
        "Exportformat: UDDF 3.2.0 (kompatibel mit Subsurface, Diving Log, MacDive u. a.)",
        "Export format: UDDF 3.2.0 (compatible with Subsurface, Diving Log, MacDive, etc.)");
    public string ExportUddfButton => T("Ausgewählte als UDDF speichern…", "Save Selected as UDDF…");

    // Initial / Status Messages
    public string InitialStatusHint => T(
        "Wähle den COM-Port des Tauchcomputers und klicke auf „Tauchgänge herunterladen“.",
        "Select your dive computer's COM port and click \"Download Dives\".");
    public string NoPortsFoundStatus => T(
        "Keine COM-Ports gefunden. Bitte Interface anschließen und „Aktualisieren“ klicken.",
        "No COM ports found. Please connect the interface and click \"Refresh\".");
    public string DownloadCancelledStatus => T("Download abgebrochen.", "Download cancelled.");
    public string CancellingDownloadStatus => T("Breche Download ab…", "Cancelling download…");
    public string ReadingLogbookStatus => T("Lese Logbuch-Verzeichnis…", "Reading logbook directory…");
    public string NoDivesFoundOnDeviceStatus => T(
        "Keine Tauchgänge auf dem Gerät gefunden.",
        "No dives found on device.");

    // Common Words
    public string Unknown => T("Unbekannt", "Unknown");
    public string UnknownModelWithByte(byte raw) => T(
        $"Unbekanntes Modell (0x{raw:X2})",
        $"Unknown Model (0x{raw:X2})");

    // Formatted Messages
    public string PortsFoundStatus(int count) => T(
        $"{count} serielle Schnittstelle(n) gefunden. Bereit zum Herunterladen.",
        $"{count} serial port(s) found. Ready to download.");

    public string ConnectingStatus(string portName) => T(
        $"Verbinde mit {portName}…",
        $"Connecting to {portName}…");

    public string DivesLoadedStatus(int count, string modelName) => T(
        $"{count} Tauchgang/Tauchgänge von {modelName} geladen.",
        $"Loaded {count} dive(s) from {modelName}.");

    public string ConnectedNoDivesStatus(string modelName) => T(
        $"Verbindung erfolgreich ({modelName}), aber keine Tauchgänge gespeichert.",
        $"Connected successfully ({modelName}), but no dives are stored.");

    public string ErrorStatus(string message) => T($"Fehler: {message}", $"Error: {message}");

    public string ExportSavedStatus(int count, string filePath) => T(
        $"{count} Tauchgang/Tauchgänge erfolgreich gespeichert: {filePath}",
        $"Saved {count} dive(s) successfully: {filePath}");

    public string SelectionSummaryEmpty => T("(0 Tauchgänge)", "(0 dives)");

    public string SelectionSummaryCount(int selected, int total) => T(
        $"({selected} von {total} ausgewählt)",
        $"({selected} of {total} selected)");

    public string ProfileSummary(int diveNumber, string startTime, string maxDepth, string duration, string minTemp) => T(
        $"Tauchgang #{diveNumber}  •  {startTime}  •  Max: {maxDepth}  •  Dauer: {duration}  •  Temp: {minTemp}",
        $"Dive #{diveNumber}  •  {startTime}  •  Max: {maxDepth}  •  Duration: {duration}  •  Temp: {minTemp}");

    public string DownloadingDivesProgress(int count) => T(
        $"Lade {count} Tauchgänge herunter…",
        $"Downloading {count} dive(s)…");

    public string DownloadingDiveStepProgress(int current, int total) => T(
        $"Lade Tauchgang {current} von {total}…",
        $"Downloading dive {current} of {total}…");

    public string DownloadSuccessProgress(int count) => T(
        $"{count} Tauchgänge erfolgreich heruntergeladen.",
        $"Successfully downloaded {count} dive(s).");

    // Dialogs
    public string NoPortSelectedTitle => T("Kein COM-Port ausgewählt", "No COM Port Selected");
    public string NoPortSelectedMessage => T("Bitte wähle zuerst einen COM-Port aus.", "Please select a COM port first.");

    public string ConnectionErrorTitle => T("Verbindungs- oder Lesefehler", "Connection or Read Error");

    public string NoSelectionTitle => T("Keine Auswahl", "No Selection");
    public string NoSelectionMessage => T(
        "Bitte wähle mindestens einen Tauchgang aus der Liste aus.",
        "Please select at least one dive from the list.");

    public string SaveDialogTitle => T(
        "Ausgewählte Tauchgänge als UDDF speichern",
        "Save Selected Dives as UDDF");
    public string SaveDialogFilter => T(
        "UDDF-Dateien (*.uddf)|*.uddf|XML-Dateien (*.xml)|*.xml|Alle Dateien (*.*)|*.*",
        "UDDF Files (*.uddf)|*.uddf|XML Files (*.xml)|*.xml|All Files (*.*)|*.*");
    public string DefaultExportFileName(DateTime date) => T(
        $"Tauchgaenge_{date:yyyy-MM-dd}.uddf",
        $"Dives_{date:yyyy-MM-dd}.uddf");

    public string ExportSuccessTitle => T("UDDF-Export erfolgreich", "UDDF Export Successful");
    public string ExportSuccessMessage(int count, string filePath) => T(
        $"{count} Tauchgang/Tauchgänge wurden erfolgreich als UDDF-Datei gespeichert:\n\n{filePath}",
        $"{count} dive(s) were saved successfully as a UDDF file:\n\n{filePath}");

    public string ExportErrorTitle => T("Exportfehler", "Export Error");
    public string ExportErrorMessage(string error) => T(
        $"Die UDDF-Datei konnte nicht gespeichert werden:\n{error}",
        $"Failed to save the UDDF file:\n{error}");

    // UDDF Note
    public string UddfDownloadedFromNote(string modelName) => T(
        $"Heruntergeladen von {modelName}",
        $"Downloaded from {modelName}");

    public string NoDivesSelectedForExportError => T(
        "Es wurden keine Tauchgänge für den Export ausgewählt.",
        "No dives were selected for export.");

    // Protocol & Error Messages
    public string NoResponseFromDeviceError => T(
        "Keine Antwort vom Tauchcomputer. Bitte prüfen Sie, ob das Interface angeschlossen ist, der richtige COM-Port gewählt wurde und der Tauchcomputer sich im PC-Übertragungsmodus befindet.",
        "No response from the dive computer. Please verify that the interface is connected, the correct COM port is selected, and the dive computer is in PC transfer mode.");

    public string PortNotOpenError => T(
        "Serielle Schnittstelle ist nicht geöffnet.",
        "Serial port is not open.");

    public string NoDataReceivedError => T(
        "Keine Daten von der seriellen Schnittstelle empfangen.",
        "No data received from the serial port.");

    public string DeviceNotOpenedError => T(
        "Verbindung zum Tauchcomputer wurde noch nicht geöffnet.",
        "Connection to the dive computer has not been opened yet.");

    // Log Messages
    public string LogPortEnumError(string message) => T(
        $"Fehler beim Ermitteln der COM-Ports: {message}",
        $"Failed to enumerate COM ports: {message}");
    public string LogStartDownload(string portName) => T(
        $"Starte Download über {portName}…",
        $"Starting download via {portName}…");
    public string LogDownloadCompleted => T("Download abgeschlossen.", "Download completed.");
    public string LogDownloadCancelled => T(
        "Download wurde vom Benutzer abgebrochen.",
        "Download was cancelled by the user.");
    public string LogUddfExported(int count, string filePath) => T(
        $"UDDF exportiert ({count} Tauchgänge): {filePath}",
        $"Exported UDDF ({count} dives): {filePath}");

    private static AppLanguage LoadSavedLanguage()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                string value = File.ReadAllText(SettingsFilePath).Trim();
                if (Enum.TryParse<AppLanguage>(value, ignoreCase: true, out var parsed))
                {
                    return parsed;
                }
            }
        }
        catch
        {
            // Ignore settings read errors and fall back to default
        }

        return AppLanguage.German;
    }

    private static void SaveLanguage(AppLanguage language)
    {
        try
        {
            string? dir = Path.GetDirectoryName(SettingsFilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(SettingsFilePath, language.ToString());
        }
        catch
        {
            // Ignore settings write errors
        }
    }
}
