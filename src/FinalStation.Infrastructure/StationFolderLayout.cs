namespace FinalStation.Infrastructure;

/// <summary>How the station data is laid out on disk: {station folder}\...\yyyy_MM_dd\Pass|Fail\{part number}.{ext}</summary>
public static class StationFolderLayout
{
    public const string PassFolder = "Pass";
    public const string FailFolder = "Fail";
    public const string DateFormat = "yyyy_MM_dd";

    /// <summary>Files still being copied end with this and are ignored.</summary>
    public const string TempSuffix = ".copying";
}
