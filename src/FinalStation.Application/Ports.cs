using FinalStation.Domain;

namespace FinalStation.Application;

/// <summary>Looks a part up in the records of every earlier station.</summary>
public interface IStationSearch
{
    /// <summary>One <see cref="StationCheck"/> per configured station, in line order.</summary>
    /// <exception cref="DataSourceUnavailableException">A station's data cannot be read.</exception>
    Task<IReadOnlyList<StationCheck>> CheckAsync(string partNumber, CancellationToken cancellationToken = default);
}

public sealed record ScanQuery(
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    string? ShiftName = null,
    string? PartCode = null,
    FinalStatus? Status = null,
    string? PartNumberContains = null,
    int Limit = 1000);

public readonly record struct ShiftTotals(int Ok, int Ng, int Verified);

/// <summary>The permanent record of every scan.</summary>
public interface IScanRepository
{
    Task AddAsync(ScanRecord record, CancellationToken cancellationToken = default);

    /// <summary>The most recent scan of this part, or null if it was never scanned.</summary>
    Task<ScanRecord?> FindLatestAsync(string partNumber, CancellationToken cancellationToken = default);

    /// <summary>Newest first.</summary>
    Task<IReadOnlyList<ScanRecord>> GetRecentAsync(int count, CancellationToken cancellationToken = default);

    /// <summary>Newest first.</summary>
    Task<IReadOnlyList<ScanRecord>> QueryAsync(ScanQuery query, CancellationToken cancellationToken = default);

    Task<ShiftTotals> GetShiftTotalsAsync(DateOnly shiftDate, string shiftName, CancellationToken cancellationToken = default);
}
