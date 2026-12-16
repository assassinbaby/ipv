namespace FinalStation.Domain;

/// <summary>What one earlier station recorded for a part.</summary>
public enum StationOutcome
{
    Pass = 0,
    Fail = 1,
    NoRecord = 2,
}

/// <summary>The result of a scan at the final station. There are exactly three.</summary>
public enum FinalStatus
{
    Ok = 0,
    Ng = 1,
    OkVerified = 2,
}
