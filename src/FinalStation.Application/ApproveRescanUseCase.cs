using FinalStation.Domain;

namespace FinalStation.Application;

/// <summary>A person approves a rescanned part: it is saved as OK Verified together with the person's name.</summary>
public sealed class ApproveRescanUseCase
{
    private readonly IScanRepository _scans;
    private readonly IAppSettingsProvider _settings;
    private readonly TimeProvider _clock;

    public ApproveRescanUseCase(IScanRepository scans, IAppSettingsProvider settings, TimeProvider clock)
    {
        _scans = scans;
        _settings = settings;
        _clock = clock;
    }

    /// <param name="outcome">The <see cref="RescanRequired"/> outcome being approved.</param>
    /// <param name="partCode">The part code selected on the screen.</param>
    /// <param name="verifierName">Required. The name of the person approving.</param>
    /// <exception cref="ArgumentException">The name is empty.</exception>
    /// <exception cref="InvalidOperationException">The part was already verified in the meantime.</exception>
    public async Task<ScanRecord> ExecuteAsync(
        RescanRequired outcome, string partCode, string verifierName, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentException.ThrowIfNullOrWhiteSpace(verifierName);

        var partNumber = outcome.Previous.PartNumber;
        var latest = await _scans.FindLatestAsync(partNumber, cancellationToken);
        if (latest is { Status: FinalStatus.OkVerified })
            throw new InvalidOperationException($"Part {partNumber} is already verified.");

        var shift = ShiftResolver.Resolve(_settings.Current.Shifts, _clock.GetLocalNow().DateTime);
        var record = ScanRecord.CreateVerified(
            partNumber, partCode.Trim(), _clock.GetUtcNow().UtcDateTime, shift, outcome.Checks,
            verifierName, (latest ?? outcome.Previous).Id);

        await _scans.AddAsync(record, cancellationToken);
        return record;
    }
}
