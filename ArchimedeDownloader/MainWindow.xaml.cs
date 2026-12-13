using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO.Ports;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using ArchiLog.Export;
using ArchiLog.Localization;
using ArchiLog.Models;
using ArchiLog.Protocol;
using Microsoft.Win32;

namespace ArchiLog;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<DiveRecord> _dives = [];
    private CancellationTokenSource? _downloadCts;
    private bool _isDownloading;
    private Func<string>? _currentStatusFactory;
    private (DiveComputerModel Model, byte RawByte)? _connectedDevice;

    private static AppStrings S => AppStrings.Instance;

    public MainWindow()
    {
        InitializeComponent();
        DivesDataGrid.ItemsSource = _dives;

        LanguageComboBox.ItemsSource = AppStrings.AvailableLanguages;
        LanguageComboBox.SelectedValue = S.CurrentLanguage;
        S.LanguageChanged += OnLanguageChanged;

        ApplyColumnHeaders();
        LoadAvailablePorts();
        UpdateSelectionState();
    }

    private void LanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LanguageComboBox.SelectedValue is AppLanguage selectedLanguage &&
            S.CurrentLanguage != selectedLanguage)
        {
            S.CurrentLanguage = selectedLanguage;
        }
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        ApplyColumnHeaders();

        foreach (var dive in _dives)
        {
            dive.RefreshLocalizedProperties();
        }

        if (_connectedDevice is var (model, rawByte))
        {
            DeviceBadgeText.Text = model.ToDisplayName(rawByte);
        }

        if (_currentStatusFactory is not null)
        {
            StatusText.Text = _currentStatusFactory();
        }

        UpdateSelectionState();
        UpdateProfileSummary();
        ProfileCanvas.InvalidateVisual();
    }

    private void ApplyColumnHeaders()
    {
        ExportColumn.Header = S.ColExport;
        NumberColumn.Header = S.ColNumber;
        DateTimeColumn.Header = S.ColDateTime;
        MaxDepthColumn.Header = S.ColMaxDepth;
        AvgDepthColumn.Header = S.ColAvgDepth;
        DurationColumn.Header = S.ColDuration;
        MinTempColumn.Header = S.ColMinTemp;
        GasColumn.Header = S.ColGas;
        SamplesColumn.Header = S.ColSamples;
    }

    private void SetStatus(Func<string> statusFactory)
    {
        _currentStatusFactory = statusFactory;
        StatusText.Text = statusFactory();
    }

    private void LoadAvailablePorts()
    {
        string? previousSelection = PortComboBox.SelectedItem as string;

        string[] ports;
        try
        {
            ports = SerialPort.GetPortNames()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(GetPortSortKey)
                .ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (Exception ex)
        {
            AppendLog(S.LogPortEnumError(ex.Message));
            ports = [];
        }

        PortComboBox.ItemsSource = ports;

        if (previousSelection is not null && ports.Contains(previousSelection, StringComparer.OrdinalIgnoreCase))
        {
            PortComboBox.SelectedItem = ports.First(p => p.Equals(previousSelection, StringComparison.OrdinalIgnoreCase));
        }
        else if (ports.Length > 0)
        {
            PortComboBox.SelectedIndex = 0;
        }

        if (ports.Length == 0)
        {
            SetStatus(() => S.NoPortsFoundStatus);
        }
        else if (!_isDownloading)
        {
            int portCount = ports.Length;
            SetStatus(() => S.PortsFoundStatus(portCount));
        }

        UpdateButtonStates();
    }

    private static int GetPortSortKey(string portName)
    {
        var match = Regex.Match(portName, @"\d+");
        return match.Success && int.TryParse(match.Value, out int num) ? num : int.MaxValue;
    }

    private void PortComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateButtonStates();
    }

    private void RefreshPortsButton_Click(object sender, RoutedEventArgs e)
    {
        LoadAvailablePorts();
    }

    private async void DownloadButton_Click(object sender, RoutedEventArgs e)
    {
        if (PortComboBox.SelectedItem is not string portName || string.IsNullOrWhiteSpace(portName))
        {
            MessageBox.Show(this,
                S.NoPortSelectedMessage,
                S.NoPortSelectedTitle,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        _isDownloading = true;
        _downloadCts = new CancellationTokenSource();
        _connectedDevice = null;
        ClearDives();
        DeviceBadge.Visibility = Visibility.Collapsed;
        DownloadProgressBar.Value = 0;
        ProgressPercentText.Text = "0 %";
        SetStatus(() => S.ConnectingStatus(portName));
        LogTextBox.Clear();
        AppendLog(S.LogStartDownload(portName));
        UpdateButtonStates();

        var progress = new Progress<DownloadProgress>(p =>
        {
            DownloadProgressBar.Value = p.Percentage;
            ProgressPercentText.Text = $"{p.Percentage:0} %";
            _currentStatusFactory = null;
            StatusText.Text = p.StatusMessage;
        });

        try
        {
            var token = _downloadCts.Token;
            var result = await Task.Run(() =>
            {
                using var device = new CressiEdyDevice(log: msg => Dispatcher.BeginInvoke(() => AppendLog(msg)));
                device.Open(portName, token);
                return device.DownloadDives(progress, token);
            }, token);

            _connectedDevice = (result.Model, result.RawModelByte);
            DeviceBadgeText.Text = result.Model.ToDisplayName(result.RawModelByte);
            DeviceBadge.Visibility = Visibility.Visible;

            foreach (var dive in result.Dives)
            {
                dive.PropertyChanged += Dive_PropertyChanged;
                _dives.Add(dive);
            }

            if (_dives.Count > 0)
            {
                DivesDataGrid.SelectedIndex = 0;
                int loadedCount = _dives.Count;
                SetStatus(() => S.DivesLoadedStatus(loadedCount, result.Model.ToDisplayName(result.RawModelByte)));
            }
            else
            {
                SetStatus(() => S.ConnectedNoDivesStatus(result.Model.ToDisplayName(result.RawModelByte)));
            }

            DownloadProgressBar.Value = 100;
            ProgressPercentText.Text = "100 %";
            AppendLog(S.LogDownloadCompleted);
        }
        catch (OperationCanceledException)
        {
            SetStatus(() => S.DownloadCancelledStatus);
            ProgressPercentText.Text = "";
            AppendLog(S.LogDownloadCancelled);
        }
        catch (Exception ex)
        {
            string errMsg = ex.Message;
            SetStatus(() => S.ErrorStatus(errMsg));
            ProgressPercentText.Text = "";
            AppendLog($"ERROR: {ex}");
            MessageBox.Show(this,
                ex.Message,
                S.ConnectionErrorTitle,
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            _downloadCts?.Dispose();
            _downloadCts = null;
            _isDownloading = false;
            UpdateSelectionState();
            UpdateButtonStates();
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        _downloadCts?.Cancel();
        CancelButton.IsEnabled = false;
        SetStatus(() => S.CancellingDownloadStatus);
    }

    private void SelectAllButton_Click(object sender, RoutedEventArgs e)
    {
        foreach (var dive in _dives)
        {
            dive.IsSelected = true;
        }
        UpdateSelectionState();
    }

    private void SelectNoneButton_Click(object sender, RoutedEventArgs e)
    {
        foreach (var dive in _dives)
        {
            dive.IsSelected = false;
        }
        UpdateSelectionState();
    }

    private void DivesDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ProfileCanvas.Dive = DivesDataGrid.SelectedItem as DiveRecord;
        UpdateProfileSummary();
    }

    private void UpdateProfileSummary()
    {
        if (DivesDataGrid.SelectedItem is DiveRecord selected)
        {
            ProfileSummaryText.Text = S.ProfileSummary(
                selected.DiveNumber,
                selected.StartTimeFormatted,
                selected.MaxDepthFormatted,
                selected.DurationFormatted,
                selected.MinTemperatureFormatted);
        }
        else
        {
            ProfileSummaryText.Text = "";
        }
    }

    private void ExportUddfButton_Click(object sender, RoutedEventArgs e)
    {
        var selectedDives = _dives.Where(d => d.IsSelected).ToList();
        if (selectedDives.Count == 0)
        {
            MessageBox.Show(this,
                S.NoSelectionMessage,
                S.NoSelectionTitle,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = S.SaveDialogTitle,
            Filter = S.SaveDialogFilter,
            DefaultExt = ".uddf",
            FileName = S.DefaultExportFileName(DateTime.Now)
        };

        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            UddfExporter.SaveToFile(selectedDives, dialog.FileName);
            int exportedCount = selectedDives.Count;
            string savedPath = dialog.FileName;
            SetStatus(() => S.ExportSavedStatus(exportedCount, savedPath));
            AppendLog(S.LogUddfExported(exportedCount, savedPath));

            MessageBox.Show(this,
                S.ExportSuccessMessage(exportedCount, savedPath),
                S.ExportSuccessTitle,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            AppendLog($"ERROR: {ex}");
            MessageBox.Show(this,
                S.ExportErrorMessage(ex.Message),
                S.ExportErrorTitle,
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void Dive_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DiveRecord.IsSelected))
        {
            UpdateSelectionState();
        }
    }

    private void ClearDives()
    {
        foreach (var dive in _dives)
        {
            dive.PropertyChanged -= Dive_PropertyChanged;
        }
        _dives.Clear();
        ProfileCanvas.Dive = null;
        ProfileSummaryText.Text = "";
    }

    private void UpdateSelectionState()
    {
        int total = _dives.Count;
        int selected = _dives.Count(d => d.IsSelected);

        SelectionSummaryText.Text = total == 0
            ? S.SelectionSummaryEmpty
            : S.SelectionSummaryCount(selected, total);

        SelectAllButton.IsEnabled = !_isDownloading && total > 0 && selected < total;
        SelectNoneButton.IsEnabled = !_isDownloading && selected > 0;
        ExportUddfButton.IsEnabled = !_isDownloading && selected > 0;
    }

    private void UpdateButtonStates()
    {
        bool hasPort = PortComboBox.SelectedItem is string s && !string.IsNullOrWhiteSpace(s);
        PortComboBox.IsEnabled = !_isDownloading;
        RefreshPortsButton.IsEnabled = !_isDownloading;
        DownloadButton.IsEnabled = !_isDownloading && hasPort;
        CancelButton.IsEnabled = _isDownloading;
    }

    private void AppendLog(string message)
    {
        LogTextBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        LogTextBox.ScrollToEnd();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        S.LanguageChanged -= OnLanguageChanged;
        _downloadCts?.Cancel();
        base.OnClosing(e);
    }
}
