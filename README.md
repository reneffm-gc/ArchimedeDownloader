# ArchiLog – Archimede I/II & IQ-700 Downloader

**ArchiLog** ist eine Windows-Desktop-Anwendung (WPF / .NET) zum Auslesen von Tauchgängen aus kompatiblen Cressi- und TUSA-Tauchcomputern über die serielle Schnittstelle (COM-Port) sowie zum Exportieren ausgewählter Tauchgänge im offenen **UDDF-3.2.0**-Format.

## Unterstützte Tauchcomputer

Das serielle Übertragungs- und Speicherprotokoll basiert auf dem `cressi_edy`-Protokoll aus [libdivecomputer](https://www.libdivecomputer.org/) und erkennt das angeschlossene Modell automatisch:

| Modell | Modell-Byte | Übertragung |
| --- | :---: | --- |
| **Cressi Archimede / Archimede 2** | `0x01` | 1200 Baud (8N1), 32-Byte-Pakete |
| **TUSA IQ-700** | `0x05` | 1200 → 4800 Baud (8N1), 128-Byte-Pakete |
| **Cressi Edy** | `0x08` | 1200 → 4800 Baud (8N1), 128-Byte-Pakete |

## Funktionen

- **COM-Port-Auswahl & Download:** Automatische Erkennung verfügbarer serieller Ports, Fortschrittsanzeige in Prozent, Abbruch-Funktion und Modell-Badge nach erfolgreicher Verbindung.
- **Übersichtliche Tauchgangsliste:** Anzeige von Tauchgangsnummer, Datum & Uhrzeit, maximaler und durchschnittlicher Tiefe, Dauer, minimaler Temperatur, Gasmischung (inkl. Nitrox) sowie Anzahl der Messpunkte.
- **Tiefenprofil-Vorschau:** Grafische Darstellung des ausgewählten Tauchgangs direkt im Hauptfenster inklusive Zusammenfassung der wichtigsten Kennwerte.
- **Selektiver UDDF-3.2.0-Export:** Export ausgewählter Tauchgänge (einzeln per Checkbox oder über *Alle auswählen* / *Keine auswählen*) als standardkonforme UDDF-3.2.0-Datei (`http://www.streit.cc/uddf/3.2/`) in SI-Einheiten – kompatibel mit Programmen wie **Subsurface**, **Diving Log** oder **MacDive**.
- **Zweisprachige Oberfläche (Deutsch / Englisch):** Umschaltbar direkt in der Kopfzeile; die Auswahl wird dauerhaft unter `%LOCALAPPDATA%\ArchiLog\language.txt` gespeichert.
- **Aufklappbares Verbindungsprotokoll:** Detailliertes Live-Log mit Zeitstempeln zur Diagnose von Verbindungs- oder Übertragungsproblemen.

## Voraussetzungen

- **Betriebssystem:** Windows (WPF)
- **.NET SDK:** .NET 11 (`net11.0-windows`)
- **Hardware:** Serielles PC-Interface bzw. USB-zu-Seriell-Adapter (COM-Port) für den jeweiligen Tauchcomputer

## Bedienung

1. Interface am PC anschließen und den Tauchcomputer in den **PC-Übertragungsmodus** versetzen.
2. **ArchiLog** starten und den passenden **COM-Port** auswählen (ggf. *Aktualisieren* klicken).
3. Auf **Tauchgänge herunterladen** klicken und den Ladevorgang abwarten.
4. Einzelne Tauchgänge in der Liste anklicken, um das **Tiefenprofil** in der Vorschau zu prüfen.
5. Gewünschte Tauchgänge per Checkbox markieren und über **Ausgewählte als UDDF speichern…** exportieren.

## Projektstruktur

```text
ArchimedeDownloader/
├── LICENSE
├── README.md
├── ArchimedeDownloader.slnx
├── ArchimedeDownloader/                  # WPF-Hauptanwendung (ArchiLog)
│   ├── MainWindow.xaml(.cs)              # Hauptfenster & UI-Logik
│   ├── Controls/
│   │   └── DiveProfileCanvas.cs          # Tiefenprofil-Diagramm
│   ├── Export/
│   │   └── UddfExporter.cs               # UDDF-3.2.0-XML-Export
│   ├── Localization/
│   │   └── AppStrings.cs                 # Deutsch/Englisch-Lokalisierung
│   ├── Models/                           # Datenmodelle (DiveRecord, DiveSample, GasMix, DiveComputerModel)
│   └── Protocol/                         # Serielles Protokoll, Ringpuffer & Parser (CressiEdyDevice, CressiEdyParser, ...)
└── ArchimedeDownloader.Tests/            # xUnit-Tests (ArchiLog.Tests)
    └── ProtocolAndExportTests.cs         # Tests für Protokoll, Ringpuffer-Wraparound, Parser & UDDF-Export
```

## Build & Tests

```powershell
# Solution bauen
dotnet build ArchimedeDownloader.slnx

# Anwendung starten
dotnet run --project ArchimedeDownloader/ArchimedeDownloader.csproj

# Unit-Tests ausführen
dotnet test ArchimedeDownloader.slnx
```

## Hinweise zum UDDF-Export

- Alle physikalischen Größen werden gemäß UDDF-3.2.0-Spezifikation in SI-Einheiten exportiert (Tiefe in Metern, Zeit in Sekunden, Temperatur in Kelvin, Gasanteile als Faktor `0.000`–`1.000`).
- Verwendete Gasmischungen werden automatisch dedupliziert im Abschnitt `<gasdefinitions>` abgelegt und in den Wegpunkten referenziert.
- Fehlende Start- oder End-Oberflächenpunkte (`0.0 m`) werden beim Export sauber ergänzt, damit das Profil in Logbuchprogrammen vollständig dargestellt wird.

## Lizenz & Drittanbieter-Hinweise

Dieses Projekt steht unter der **GNU General Public License v3.0 or later (`GPL-3.0-or-later`)** – siehe [LICENSE](LICENSE) für den vollständigen Lizenztext.

### libdivecomputer

Die Protokoll-, Speicherlayout-, Ringpuffer- und Parser-Implementierungen im Ordner `ArchimedeDownloader/Protocol/` sind C#-Portierungen bzw. Ableitungen aus **[libdivecomputer](https://www.libdivecomputer.org/)** (Copyright Jef Driesen und libdivecomputer-Mitwirkende), ursprünglich lizenziert unter der **GNU Lesser General Public License v2.1 or later (`LGPL-2.1-or-later`)**:

- `ArchimedeDownloader/Protocol/CressiEdyDevice.cs` (basiert auf `cressi_edy.c`)
- `ArchimedeDownloader/Protocol/CressiEdyLayout.cs` (basiert auf `cressi_edy.c`)
- `ArchimedeDownloader/Protocol/CressiEdyParser.cs` (basiert auf `cressi_edy_parser.c`)
- `ArchimedeDownloader/Protocol/RingBuffer.cs` (basiert auf `ringbuffer.c`)
- `ArchimedeDownloader/Protocol/RingBufferStream.cs` (basiert auf `rbstream.c`)

Gemäß der LGPL-2.1-or-later werden diese abgeleiteten Teile im Rahmen dieses Projekts unter der **GPL-3.0-or-later** weitergegeben.
