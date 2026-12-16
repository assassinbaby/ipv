namespace FinalStation.Domain;

/// <summary>One saved scan at the final station. Records are only ever added, never changed or deleted.</summary>
public sealed class ScanRecord
{
    // Used by the database layer only.
    private ScanRecord()
    {
        PartNumber = string.Empty;
        PartCode = string.Empty;
        ShiftName = string.Empty;
    }

    public long Id { get; private set; }

    public string PartNumber { get; private set; }

    /// <summary>The part code the operator had selected when scanning.</summary>
    public string PartCode { get; private set; }

    public DateTime ScannedAtUtc { get; private set; }

    public string ShiftName { get; private set; }

    /// <summary>The date the shift started on.</summary>
    public DateOnly ShiftDate { get; private set; }

    public FinalStatus Status { get; private set; }

    /// <summary>Who approved the part (only for OK Verified).</summary>
    public string? VerifiedBy { get; private set; }

    public DateTime? VerifiedAtUtc { get; private set; }

    /// <summary>The earlier scan of the same part that this rescan refers to (only for OK Verified).</summary>
    public long? PreviousScanId { get; private set; }

    public List<StationCheck> Checks { get; private set; } = new();

    public static ScanRecord CreateFirstScan(
        string partNumber, string partCode, DateTime nowUtc, ShiftInfo shift, IEnumerable<StationCheck> checks)
    {
        var list = checks.ToList();
        return Create(partNumber, partCode, nowUtc, shift, VerificationRules.DecideFirstScan(list), list, null, null);
    }

    public static ScanRecord CreateVerified(
        string partNumber, string partCode, DateTime nowUtc, ShiftInfo shift, IEnumerable<StationCheck> checks,
        string verifiedBy, long previousScanId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(verifiedBy);
        return Create(partNumber, partCode, nowUtc, shift, FinalStatus.OkVerified, checks.ToList(), verifiedBy.Trim(), previousScanId);
    }

    private static ScanRecord Create(
        string partNumber, string partCode, DateTime nowUtc, ShiftInfo shift, FinalStatus status,
        List<StationCheck> checks, string? verifiedBy, long? previousScanId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(partNumber);
        ArgumentException.ThrowIfNullOrWhiteSpace(partCode);

        var utc = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc);
        return new ScanRecord
        {
            PartNumber = partNumber,
            PartCode = partCode,
            ScannedAtUtc = utc,
            ShiftName = shift.Name,
            ShiftDate = shift.Date,
            Status = status,
            VerifiedBy = verifiedBy,
            VerifiedAtUtc = verifiedBy is null ? null : utc,
            PreviousScanId = previousScanId,
            Checks = checks,
        };
    }
}
