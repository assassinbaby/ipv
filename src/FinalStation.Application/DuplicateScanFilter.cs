namespace FinalStation.Application;

/// <summary>
/// Ignores a scan identical to the last accepted scan that arrives within the configured window
/// (a reader that reads the same code twice must not open the rescan window).
/// </summary>
public sealed class DuplicateScanFilter
{
    private readonly TimeProvider _clock;
    private readonly object _gate = new();
    private string? _lastText;
    private DateTimeOffset _lastAcceptedAt;

    public DuplicateScanFilter(TimeProvider clock) => _clock = clock;

    /// <summary>True if the scan must be ignored. A window of 0 accepts everything.</summary>
    public bool IsDuplicate(string text, int windowMs)
    {
        var now = _clock.GetUtcNow();

        lock (_gate)
        {
            if (windowMs > 0
                && _lastText is not null
                && string.Equals(_lastText, text, StringComparison.Ordinal)
                && now - _lastAcceptedAt < TimeSpan.FromMilliseconds(windowMs))
            {
                return true;
            }

            _lastText = text;
            _lastAcceptedAt = now;
            return false;
        }
    }
}
