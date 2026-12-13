using System.ComponentModel;
using System.Runtime.CompilerServices;
using ArchiLog.Localization;

namespace ArchiLog.Models;

public sealed class DiveRecord : INotifyPropertyChanged
{
    private bool _isSelected = true;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            OnPropertyChanged();
        }
    }

    public int DiveNumber { get; set; }
    public DateTime? StartTime { get; init; }
    public double MaxDepthMeters { get; init; }
    public double AvgDepthMeters { get; init; }
    public int DurationSeconds { get; init; }
    public double? MinTemperatureCelsius { get; init; }
    public DiveComputerModel Model { get; init; }
    public byte RawModelByte { get; init; }
    public IReadOnlyList<GasMix> GasMixes { get; init; } = [];
    public IReadOnlyList<DiveSample> Samples { get; init; } = [];
    public byte[] RawData { get; init; } = [];

    public string StartTimeFormatted => StartTime.HasValue
        ? StartTime.Value.ToString(
            AppStrings.Instance.CurrentLanguage == AppLanguage.English ? "yyyy-MM-dd HH:mm" : "dd.MM.yyyy HH:mm",
            AppStrings.Instance.CurrentCulture)
        : AppStrings.Instance.Unknown;

    public string MaxDepthFormatted =>
        $"{MaxDepthMeters.ToString("F1", AppStrings.Instance.CurrentCulture)} m";

    public string AvgDepthFormatted => AvgDepthMeters > 0
        ? $"{AvgDepthMeters.ToString("F1", AppStrings.Instance.CurrentCulture)} m"
        : "–";

    public string DurationFormatted
    {
        get
        {
            var ts = TimeSpan.FromSeconds(DurationSeconds);
            return ts.TotalHours >= 1
                ? $"{(int)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}"
                : $"{ts.Minutes:D2}:{ts.Seconds:D2}";
        }
    }

    public string MinTemperatureFormatted => MinTemperatureCelsius is > 0
        ? $"{MinTemperatureCelsius.Value.ToString("F1", AppStrings.Instance.CurrentCulture)} °C"
        : "–";

    public string GasSummary =>
        GasMixes.Count > 0 ? string.Join(", ", GasMixes.Select(g => g.Name)) : "Air";

    public int SampleCount => Samples.Count;

    public int GetSampleIntervalSeconds()
    {
        if (Samples.Count >= 2)
        {
            int diff = Samples[1].TimeSeconds - Samples[0].TimeSeconds;
            if (diff > 0) return diff;
        }

        if (Samples.Count == 1 && Samples[0].TimeSeconds > 0)
        {
            return Samples[0].TimeSeconds;
        }

        return Model == DiveComputerModel.Edy ? 1 : 30;
    }

    public int GetSurfaceEndTimeSeconds()
    {
        if (Samples.Count == 0)
            return DurationSeconds;

        int lastTime = Samples[^1].TimeSeconds;
        int interval = GetSampleIntervalSeconds();

        if (DurationSeconds > lastTime && DurationSeconds <= lastTime + interval * 2)
        {
            return DurationSeconds;
        }

        return lastTime + interval;
    }

    public void RefreshLocalizedProperties()
    {
        OnPropertyChanged(nameof(StartTimeFormatted));
        OnPropertyChanged(nameof(MaxDepthFormatted));
        OnPropertyChanged(nameof(AvgDepthFormatted));
        OnPropertyChanged(nameof(MinTemperatureFormatted));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
