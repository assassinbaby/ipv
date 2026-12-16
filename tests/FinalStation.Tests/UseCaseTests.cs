using FinalStation.Application;
using FinalStation.Domain;

namespace FinalStation.Tests;

public class ScanPartUseCaseTests
{
    private readonly FixedClock _clock = new(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));
    private readonly FakeSearch _search = new() { Result = FakeSearch.AllPass() };
    private readonly InMemoryScans _scans = new();
    private readonly FixedSettings _settings = new();

    private ScanPartUseCase Scan() => new(_search, _scans, _settings, _clock);
    private ApproveRescanUseCase Approve() => new(_scans, _settings, _clock);

    [Fact]
    public async Task First_scan_with_all_pass_is_ok_and_saved()
    {
        var outcome = await Scan().ExecuteAsync(" 123478903\r\n", "1234");

        var done = Assert.IsType<ScanCompleted>(outcome);
        Assert.Equal(FinalStatus.Ok, done.Record.Status);
        Assert.Equal("123478903", done.Record.PartNumber);
        Assert.Equal("1234", done.Record.PartCode);
        Assert.Equal("Shift 1", done.Record.ShiftName);
        Assert.Equal(3, done.Record.Checks.Count);
        Assert.Single(_scans.Items);
    }

    [Fact]
    public async Task First_scan_with_a_fail_is_ng_and_saved()
    {
        _search.Result[1] = new StationCheck("MID Station", StationOutcome.Fail);

        var done = Assert.IsType<ScanCompleted>(await Scan().ExecuteAsync("123", "1234"));

        Assert.Equal(FinalStatus.Ng, done.Record.Status);
        Assert.Single(_scans.Items);
    }

    [Fact]
    public async Task Part_found_nowhere_is_ng()
    {
        _search.Result = new()
        {
            new("LH Station", StationOutcome.NoRecord), new("MID Station", StationOutcome.NoRecord), new("RH Station", StationOutcome.NoRecord),
        };

        var done = Assert.IsType<ScanCompleted>(await Scan().ExecuteAsync("123", "1234"));
        Assert.Equal(FinalStatus.Ng, done.Record.Status);
    }

    [Fact]
    public async Task Second_scan_needs_approval_and_saves_nothing()
    {
        await Scan().ExecuteAsync("123", "1234");

        var outcome = await Scan().ExecuteAsync("123", "1234");

        var rescan = Assert.IsType<RescanRequired>(outcome);
        Assert.Equal(FinalStatus.Ok, rescan.Previous.Status);
        Assert.Single(_scans.Items);
    }

    [Fact]
    public async Task Approval_saves_ok_verified_with_the_name()
    {
        await Scan().ExecuteAsync("123", "1234");
        var rescan = Assert.IsType<RescanRequired>(await Scan().ExecuteAsync("123", "1234"));

        var record = await Approve().ExecuteAsync(rescan, "1234", "  R. Kumar ");

        Assert.Equal(FinalStatus.OkVerified, record.Status);
        Assert.Equal("R. Kumar", record.VerifiedBy);
        Assert.NotNull(record.VerifiedAtUtc);
        Assert.Equal(2, _scans.Items.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Approval_without_a_name_is_refused(string name)
    {
        await Scan().ExecuteAsync("123", "1234");
        var rescan = Assert.IsType<RescanRequired>(await Scan().ExecuteAsync("123", "1234"));

        await Assert.ThrowsAnyAsync<ArgumentException>(() => Approve().ExecuteAsync(rescan, "1234", name));
        Assert.Single(_scans.Items);
    }

    [Fact]
    public async Task Verified_part_is_shown_only()
    {
        await Scan().ExecuteAsync("123", "1234");
        var rescan = Assert.IsType<RescanRequired>(await Scan().ExecuteAsync("123", "1234"));
        await Approve().ExecuteAsync(rescan, "1234", "R. Kumar");
        var searchCalls = _search.Calls;

        var outcome = await Scan().ExecuteAsync("123", "1234");

        var shown = Assert.IsType<AlreadyVerified>(outcome);
        Assert.Equal(FinalStatus.OkVerified, shown.Record.Status);
        Assert.Equal(2, _scans.Items.Count);
        Assert.Equal(searchCalls, _search.Calls);
    }

    [Fact]
    public async Task Approval_twice_is_refused()
    {
        await Scan().ExecuteAsync("123", "1234");
        var rescan = Assert.IsType<RescanRequired>(await Scan().ExecuteAsync("123", "1234"));
        await Approve().ExecuteAsync(rescan, "1234", "A");

        await Assert.ThrowsAsync<InvalidOperationException>(() => Approve().ExecuteAsync(rescan, "1234", "B"));
    }

    [Theory]
    [InlineData("", "1234")]
    [InlineData("  \r\n", "1234")]
    [InlineData("123", "")]
    [InlineData("123", null)]
    public async Task Empty_scan_or_missing_part_code_is_rejected(string scan, string? code)
    {
        Assert.IsType<ScanRejected>(await Scan().ExecuteAsync(scan, code));
        Assert.Empty(_scans.Items);
        Assert.Equal(0, _search.Calls);
    }

    [Fact]
    public async Task Unreadable_station_data_saves_nothing()
    {
        _search.Throw = new DataSourceUnavailableException("folder missing");

        await Assert.ThrowsAsync<DataSourceUnavailableException>(() => Scan().ExecuteAsync("123", "1234"));
        Assert.Empty(_scans.Items);
    }

    [Fact]
    public async Task Night_shift_scan_after_midnight_gets_the_day_before_as_shift_date()
    {
        _clock.Set(new DateTimeOffset(2026, 12, 15, 2, 0, 0, TimeSpan.Zero));

        var done = Assert.IsType<ScanCompleted>(await Scan().ExecuteAsync("123", "1234"));

        Assert.Equal("Shift 3", done.Record.ShiftName);
        Assert.Equal(new DateOnly(2026, 12, 14), done.Record.ShiftDate);
    }
}

public class DuplicateScanFilterTests
{
    [Fact]
    public void Same_scan_inside_the_window_is_a_duplicate_and_after_it_is_not()
    {
        var clock = new FixedClock(DateTimeOffset.UnixEpoch);
        var filter = new DuplicateScanFilter(clock);

        Assert.False(filter.IsDuplicate("123", 2000));
        clock.Set(DateTimeOffset.UnixEpoch.AddMilliseconds(500));
        Assert.True(filter.IsDuplicate("123", 2000));
        Assert.False(filter.IsDuplicate("456", 2000));
        clock.Set(DateTimeOffset.UnixEpoch.AddSeconds(10));
        Assert.False(filter.IsDuplicate("456", 2000));
    }

    [Fact]
    public void Window_zero_accepts_everything()
    {
        var filter = new DuplicateScanFilter(new FixedClock(DateTimeOffset.UnixEpoch));
        Assert.False(filter.IsDuplicate("123", 0));
        Assert.False(filter.IsDuplicate("123", 0));
    }
}
