using FinalStation.Application;
using FinalStation.Domain;
using FinalStation.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FinalStation.Tests;

public sealed class EfScanRepositoryTests : IDisposable
{
    private readonly TestDb _db = new();
    private readonly EfScanRepository _repo;
    private static readonly DateTime T0 = new(2026, 12, 14, 9, 0, 0, DateTimeKind.Utc);

    public EfScanRepositoryTests() => _repo = new EfScanRepository(_db);

    public void Dispose() => _db.Dispose();

    private static ScanRecord First(string part, DateTime at, StationOutcome mid = StationOutcome.Pass, string code = "1234", string shift = "Shift 1")
    {
        var checks = new[]
        {
            new StationCheck("LH Station", StationOutcome.Pass, at, @"LH Station\2026_12_14\Pass\x.DAT"),
            new StationCheck("MID Station", mid, at, @"MID Station\2026_12_14\Pass\x.DAT"),
            new StationCheck("RH Station", StationOutcome.NoRecord),
        };
        return ScanRecord.CreateFirstScan(part, code, at, new ShiftInfo(shift, new DateOnly(2026, 12, 14)), checks);
    }

    [Fact]
    public async Task Saves_and_reads_back_a_scan_with_its_station_checks()
    {
        await _repo.AddAsync(First("123", T0));

        var found = await _repo.FindLatestAsync("123");

        Assert.NotNull(found);
        Assert.True(found!.Id > 0);
        Assert.Equal("1234", found.PartCode);
        Assert.Equal(FinalStatus.Ng, found.Status);
        Assert.Equal(DateTimeKind.Utc, found.ScannedAtUtc.Kind);
        Assert.Equal(T0, found.ScannedAtUtc);
        Assert.Equal(new DateOnly(2026, 12, 14), found.ShiftDate);
        Assert.Equal(3, found.Checks.Count);
        Assert.Equal(StationOutcome.NoRecord, found.Checks[2].Outcome);
        Assert.Equal(DateTimeKind.Utc, found.Checks[0].FileCreatedUtc!.Value.Kind);
        Assert.Null(found.Checks[2].FileCreatedUtc);
    }

    [Fact]
    public async Task Unknown_part_is_not_found() => Assert.Null(await _repo.FindLatestAsync("nope"));

    [Fact]
    public async Task Latest_scan_wins_and_verification_fields_round_trip()
    {
        var first = First("123", T0);
        await _repo.AddAsync(first);
        var saved = (await _repo.FindLatestAsync("123"))!;
        var verified = ScanRecord.CreateVerified(
            "123", "1234", T0.AddHours(2), new ShiftInfo("Shift 1", new DateOnly(2026, 12, 14)), saved.Checks, "R. Kumar", saved.Id);
        await _repo.AddAsync(verified);

        var latest = (await _repo.FindLatestAsync("123"))!;

        Assert.Equal(FinalStatus.OkVerified, latest.Status);
        Assert.Equal("R. Kumar", latest.VerifiedBy);
        Assert.Equal(T0.AddHours(2), latest.VerifiedAtUtc);
        Assert.Equal(saved.Id, latest.PreviousScanId);
    }

    [Fact]
    public async Task Recent_scans_are_newest_first()
    {
        await _repo.AddAsync(First("1", T0));
        await _repo.AddAsync(First("2", T0.AddMinutes(1)));
        await _repo.AddAsync(First("3", T0.AddMinutes(2)));

        var recent = await _repo.GetRecentAsync(2);

        Assert.Equal(new[] { "3", "2" }, recent.Select(r => r.PartNumber));
    }

    [Fact]
    public async Task Query_filters_combine()
    {
        await _repo.AddAsync(First("111", T0, code: "1234", shift: "Shift 1"));
        await _repo.AddAsync(First("222", T0.AddHours(9), StationOutcome.Fail, code: "2345", shift: "Shift 2"));
        await _repo.AddAsync(First("333", T0.AddHours(9), code: "1234", shift: "Shift 2"));

        Assert.Equal(2, (await _repo.QueryAsync(new ScanQuery(ShiftName: "Shift 2"))).Count);
        Assert.Single(await _repo.QueryAsync(new ScanQuery(PartCode: "2345")));
        Assert.Single(await _repo.QueryAsync(new ScanQuery(PartNumberContains: "11")));
        Assert.Equal(3, (await _repo.QueryAsync(new ScanQuery(Status: FinalStatus.Ng))).Count);
        Assert.Equal(2, (await _repo.QueryAsync(new ScanQuery(FromUtc: T0.AddHours(1)))).Count);
        Assert.Single(await _repo.QueryAsync(new ScanQuery(ToUtc: T0.AddHours(1))));
        Assert.Equal(2, (await _repo.QueryAsync(new ScanQuery(Limit: 2))).Count);
    }

    [Fact]
    public async Task Shift_totals_count_by_status()
    {
        await _repo.AddAsync(First("1", T0));                                  // NG (RH has no record)
        await _repo.AddAsync(First("2", T0));                                  // NG
        var saved = (await _repo.FindLatestAsync("2"))!;
        await _repo.AddAsync(ScanRecord.CreateVerified(
            "2", "1234", T0, new ShiftInfo("Shift 1", new DateOnly(2026, 12, 14)), saved.Checks, "A", saved.Id));
        await _repo.AddAsync(First("3", T0, shift: "Shift 2"));

        var totals = await _repo.GetShiftTotalsAsync(new DateOnly(2026, 12, 14), "Shift 1");

        Assert.Equal(new ShiftTotals(Ok: 0, Ng: 2, Verified: 1), totals);
    }
}

public sealed class SqliteBackupServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bk_" + Guid.NewGuid().ToString("N"));

    public SqliteBackupServiceTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, true);
    }

    [Fact]
    public async Task Backup_contains_the_data_and_old_backups_are_removed()
    {
        var dbPath = Path.Combine(_dir, "scans.db");
        var options = new DbContextOptionsBuilder<FinalStationDbContext>()
            .UseSqlite($"Data Source={dbPath}").Options;
        using (var db = new FinalStationDbContext(options))
        {
            db.Database.EnsureCreated();
            db.Scans.Add(ScanRecord.CreateFirstScan(
                "123", "1234", DateTime.UtcNow, new ShiftInfo("Shift 1", new DateOnly(2026, 12, 14)),
                new[] { new StationCheck("LH Station", StationOutcome.Pass) }));
            db.SaveChanges();
        }

        var service = new SqliteBackupService(dbPath, Path.Combine(_dir, "backup"), keep: 2);
        await service.BackupAsync(new DateTime(2026, 12, 12, 1, 0, 0));
        await service.BackupAsync(new DateTime(2026, 12, 13, 1, 0, 0));
        var newest = await service.BackupAsync(new DateTime(2026, 12, 14, 1, 0, 0));

        Assert.Equal(2, Directory.GetFiles(Path.Combine(_dir, "backup"), "scans_*.db").Length);
        Assert.Empty(Directory.GetFiles(Path.Combine(_dir, "backup"), "*.tmp"));

        var restored = new DbContextOptionsBuilder<FinalStationDbContext>()
            .UseSqlite($"Data Source={newest}").Options;
        using var check = new FinalStationDbContext(restored);
        Assert.Single(check.Scans.ToList());
    }
}