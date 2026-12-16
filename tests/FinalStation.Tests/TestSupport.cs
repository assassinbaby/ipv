using FinalStation.Application;
using FinalStation.Domain;
using FinalStation.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FinalStation.Tests;

internal sealed class FixedClock : TimeProvider
{
    private DateTimeOffset _now;
    public FixedClock(DateTimeOffset now) => _now = now;
    public void Set(DateTimeOffset now) => _now = now;
    public override DateTimeOffset GetUtcNow() => _now;
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

internal sealed class FixedSettings : IAppSettingsProvider
{
    public FixedSettings(AppSettings? settings = null) => Current = settings ?? new AppSettings();
    public AppSettings Current { get; set; }
}

internal sealed class FakeSearch : IStationSearch
{
    public List<StationCheck> Result { get; set; } = new();
    public Exception? Throw { get; set; }
    public int Calls { get; private set; }

    public Task<IReadOnlyList<StationCheck>> CheckAsync(string partNumber, CancellationToken cancellationToken = default)
    {
        Calls++;
        if (Throw is not null) throw Throw;
        return Task.FromResult<IReadOnlyList<StationCheck>>(Result);
    }

    public static List<StationCheck> AllPass() => new()
    {
        new("LH Station", StationOutcome.Pass), new("MID Station", StationOutcome.Pass), new("RH Station", StationOutcome.Pass),
    };
}

internal sealed class InMemoryScans : IScanRepository
{
    public List<ScanRecord> Items { get; } = new();

    public Task AddAsync(ScanRecord record, CancellationToken cancellationToken = default)
    {
        Items.Add(record);
        return Task.CompletedTask;
    }

    // The in-memory list has no database ids; the latest added record is the latest scan.
    public Task<ScanRecord?> FindLatestAsync(string partNumber, CancellationToken cancellationToken = default) =>
        Task.FromResult(Items.LastOrDefault(r => r.PartNumber == partNumber));

    public Task<IReadOnlyList<ScanRecord>> GetRecentAsync(int count, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ScanRecord>>(Items.AsEnumerable().Reverse().Take(count).ToList());

    public Task<IReadOnlyList<ScanRecord>> QueryAsync(ScanQuery query, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<ShiftTotals> GetShiftTotalsAsync(DateOnly shiftDate, string shiftName, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
}

/// <summary>A real SQLite database in memory, created from the model.</summary>
internal sealed class TestDb : IDbContextFactory<FinalStationDbContext>, IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly DbContextOptions<FinalStationDbContext> _options;

    public TestDb()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<FinalStationDbContext>().UseSqlite(_connection).Options;
        using var db = new FinalStationDbContext(_options);
        db.Database.EnsureCreated();
    }

    public FinalStationDbContext CreateDbContext() => new(_options);

    public void Dispose() => _connection.Dispose();
}
