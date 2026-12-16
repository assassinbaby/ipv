using System.Text.Json.Serialization;
using FinalStation.Domain;

namespace FinalStation.Application;

/// <summary>An earlier station on the line. <see cref="Folder"/> is its folder below the data folder.</summary>
public sealed record StationConfig(string Name, string Folder);

/// <summary>All settings the application needs. Defaults are used for anything missing from the saved settings.</summary>
public sealed class AppSettings
{
    /// <summary>Folder that holds one folder per station (each with day folders yyyy_MM_dd, each with Pass and Fail).</summary>
    public string DataFolder { get; init; } = @"D:\ProductionData";

    /// <summary>How many past days are searched (and copied).</summary>
    public int SearchDays { get; init; } = 30;

    /// <summary>A scan identical to the previous one within this time is ignored (scanner double read). 0 = off.</summary>
    public int DuplicateScanWindowMs { get; init; } = 2000;

    /// <summary>Earlier stations in line order. The final station is this application and is not listed.</summary>
    public IReadOnlyList<StationConfig> Stations { get; init; } = new[]
    {
        new StationConfig("LH Station", "LH Station"),
        new StationConfig("MID Station", "MID Station"),
        new StationConfig("RH Station", "RH Station"),
    };

    public IReadOnlyList<Shift> Shifts { get; init; } = new[]
    {
        new Shift("Shift 1", new TimeOnly(6, 0), new TimeOnly(14, 0)),
        new Shift("Shift 2", new TimeOnly(14, 0), new TimeOnly(22, 0)),
        new Shift("Shift 3", new TimeOnly(22, 0), new TimeOnly(6, 0)),
    };

    public IReadOnlyList<string> PartCodes { get; init; } = Array.Empty<string>();

    public ScannerSettings Scanner { get; init; } = new();

    public DataCopySettings DataCopy { get; init; } = new();
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SerialParity
{
    None,
    Even,
    Odd
}

/// <summary>USB scanner in serial (virtual COM port) mode. 8 data bits and 1 stop bit are fixed.</summary>
public sealed record ScannerSettings
{
    public bool Enabled { get; init; }

    /// <summary>For example COM33.</summary>
    public string ComPort { get; init; } = string.Empty;

    public int BaudRate { get; init; } = 115200;

    public SerialParity Parity { get; init; } = SerialParity.None;
}

/// <summary>Copies the stations' data from the network share to the data folder.</summary>
public sealed record DataCopySettings
{
    public bool Enabled { get; init; }

    /// <summary>Folder on the network that holds one folder per station.</summary>
    public string SourceFolder { get; init; } = @"\\SNWSFFSP01.LOCAL.HV.GROUP\MACHINING\ROTOR_SHAFT_INDUCTION_HARDENING\Data";

    /// <summary>Folder between the station folder and the day folders on the share. Empty = none.</summary>
    public string ProcessFolder { get; init; } = "Hardening";

    public int IntervalSeconds { get; init; } = 60;

    /// <summary>A file changed less than this many seconds ago is copied at the next run (it may still be written).</summary>
    public int MinFileAgeSeconds { get; init; } = 20;
}

/// <summary>Gives the current settings. Reads always see the latest saved values.</summary>
public interface IAppSettingsProvider
{
    AppSettings Current { get; }
}
