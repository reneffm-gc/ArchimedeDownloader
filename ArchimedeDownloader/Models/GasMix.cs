namespace ArchiLog.Models;

public sealed record GasMix(double Oxygen, double Nitrogen, double Helium)
{
    public int OxygenPercent => (int)Math.Round(Oxygen * 100.0);

    public string Name => OxygenPercent switch
    {
        21 when Helium <= 0.001 => "Air",
        > 21 and < 100 when Helium <= 0.001 => $"EAN{OxygenPercent}",
        100 => "O2",
        _ => $"Mix {OxygenPercent}% O2"
    };

    public string UddfId => $"mix_o2_{OxygenPercent}_he_{(int)Math.Round(Helium * 100.0)}";

    public override string ToString() => OxygenPercent == 21 && Helium <= 0.001
        ? "Air (21%)"
        : $"{Name} ({OxygenPercent}% O2)";
}
