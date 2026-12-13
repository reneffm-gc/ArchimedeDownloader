using ArchiLog.Localization;

namespace ArchiLog.Models;

public enum DiveComputerModel : byte
{
    Unknown = 0x00,
    Archimede = 0x01,
    Iq700 = 0x05,
    Edy = 0x08
}

public static class DiveComputerModelExtensions
{
    public static string ToDisplayName(this DiveComputerModel model, byte rawModelByte = 0)
    {
        return model switch
        {
            DiveComputerModel.Archimede => "Cressi Archimede",
            DiveComputerModel.Iq700 => "TUSA IQ-700",
            DiveComputerModel.Edy => "Cressi Edy",
            _ => rawModelByte != 0
                ? AppStrings.Instance.UnknownModelWithByte(rawModelByte)
                : AppStrings.Instance.Unknown
        };
    }
}
