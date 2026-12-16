using FinalStation.Domain;

namespace FinalStation.Application;

/// <summary>
/// A part is scanned at the final station.
/// First scan: every station is searched, the result is OK or NG, and the scan is saved.
/// Rescan: nothing is saved, a person must approve it first. Already verified: shown only.
/// </summary>
public sealed class ScanPartUseCase
{
    private readonly IStationSearch _search;
    private readonly IScanRepository _scans;
    private readonly IAppSettingsProvider _settings;
    private readonly TimeProvider _clock;

    public ScanPartUseCase(IStationSearch search, IScanRepository scans, IAppSettingsProvider settings, TimeProvider clock)
    {
        _search = search;
        _scans = scans;
        _settings = settings;
        _clock = clock;
    }

    /// <exception cref="DataSourceUnavailableException">The station data cannot be read; nothing is saved.</exception>
    public async Task<ScanOutcome> ExecuteAsync(string rawScan, string? partCode, CancellationToken cancellationToken = default)
    {
        var part = PartNumber.Normalize(rawScan);
        if (part.Length == 0)
            return new ScanRejected("Empty scan.");
        if (string.IsNullOrWhiteSpace(partCode))
            return new ScanRejected("Select a part code before scanning.");

        var previous = await _scans.FindLatestAsync(part, cancellationToken);
        if (previous is { Status: FinalStatus.OkVerified })
            return new AlreadyVerified(previous);

        var checks = await _search.CheckAsync(part, cancellationToken);
        if (previous is not null)
            return new RescanRequired(previous, checks);

        var record = ScanRecord.CreateFirstScan(part, partCode.Trim(), _clock.GetUtcNow().UtcDateTime, CurrentShift(), checks);
        await _scans.AddAsync(record, cancellationToken);
        return new ScanCompleted(record);
    }

    private ShiftInfo CurrentShift() => ShiftResolver.Resolve(_settings.Current.Shifts, _clock.GetLocalNow().DateTime);
}
