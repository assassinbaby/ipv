using FinalStation.Application;

namespace FinalStation.Tests;

/// <summary>A clock that only moves when the test says so. Starts on 2026-10-12 09:00 (UTC = local).</summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    private DateTimeOffset _now = new(2026, 10, 12, 9, 0, 0, TimeSpan.Zero);

    public void Advance(TimeSpan by) => _now += by;

    public override DateTimeOffset GetUtcNow() => _now;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

internal sealed class InMemorySettingsStore : ISettingsStore
{
    public AppSettings Stored { get; set; } = new();

    public SettingsLoadResult Load() => new(Stored);

    public void Save(AppSettings settings) => Stored = settings;
}
