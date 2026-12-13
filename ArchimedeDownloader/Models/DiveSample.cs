namespace ArchiLog.Models;

public sealed record DiveSample(
    int TimeSeconds,
    double DepthMeters,
    int? GasMixIndex = null);
