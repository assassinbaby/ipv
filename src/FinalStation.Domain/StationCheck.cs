namespace FinalStation.Domain;

/// <summary>The result of one earlier station for one scanned part, with the record file it came from.</summary>
public sealed class StationCheck
{
    // Used by the database layer only.
    private StationCheck() => Station = string.Empty;

    public StationCheck(string station, StationOutcome outcome, DateTime? fileCreatedUtc = null, string? file = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(station);
        Station = station;
        Outcome = outcome;
        FileCreatedUtc = fileCreatedUtc;
        File = file;
    }

    public string Station { get; private set; }

    public StationOutcome Outcome { get; private set; }

    /// <summary>When the station's record file was created (UTC). Null when there is no record.</summary>
    public DateTime? FileCreatedUtc { get; private set; }

    /// <summary>Path of the record file relative to the data folder. Null when there is no record.</summary>
    public string? File { get; private set; }
}
