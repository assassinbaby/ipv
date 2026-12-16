namespace FinalStation.Domain;

/// <summary>The rules that turn the station results into the result of a FIRST scan.</summary>
public static class VerificationRules
{
    /// <summary>
    /// OK only when every station has a Pass. NG when any station has a Fail, or no record at all.
    /// OK Verified is never decided here: it only comes from the approval of a rescan.
    /// </summary>
    public static FinalStatus DecideFirstScan(IReadOnlyCollection<StationCheck> checks) =>
        checks.Count > 0 && checks.All(c => c.Outcome == StationOutcome.Pass)
            ? FinalStatus.Ok
            : FinalStatus.Ng;
}
