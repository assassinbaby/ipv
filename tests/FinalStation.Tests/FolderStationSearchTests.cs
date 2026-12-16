using FinalStation.Application;
using FinalStation.Domain;
using FinalStation.Infrastructure;

namespace FinalStation.Tests;

public sealed class FolderStationSearchTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "fs_" + Guid.NewGuid().ToString("N"));
    private readonly FixedClock _clock = new(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));

    public FolderStationSearchTests()
    {
        foreach (var s in new[] { "LH Station", "MID Station", "RH Station" })
            Directory.CreateDirectory(Path.Combine(_root, s));
    }

    public void Dispose() => Directory.Delete(_root, true);

    private FolderStationSearch Search(int days = 30) =>
        new(new FixedSettings(new AppSettings { DataFolder = _root, SearchDays = days }), _clock);

    private void Put(string station, string day, string result, string file)
    {
        var folder = Path.Combine(_root, station, day, result);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, file), "x");
    }

    [Fact]
    public async Task Reports_each_station_in_line_order()
    {
        Put("LH Station", "2026_12_14", "Pass", "123.DAT");
        Put("MID Station", "2026_12_13", "Fail", "123.DAT");

        var checks = await Search().CheckAsync("123");

        Assert.Equal(new[] { "LH Station", "MID Station", "RH Station" }, checks.Select(c => c.Station));
        Assert.Equal(StationOutcome.Pass, checks[0].Outcome);
        Assert.Equal(StationOutcome.Fail, checks[1].Outcome);
        Assert.Equal(StationOutcome.NoRecord, checks[2].Outcome);
    }

    [Fact]
    public async Task Fail_wins_over_pass_in_the_same_station()
    {
        Put("MID Station", "2026_12_10", "Fail", "123.DAT");
        Put("MID Station", "2026_12_12", "Pass", "123.DAT");

        var mid = (await Search().CheckAsync("123"))[1];

        Assert.Equal(StationOutcome.Fail, mid.Outcome);
        Assert.Contains("Fail", mid.File);
        Assert.NotNull(mid.FileCreatedUtc);
    }

    [Fact]
    public async Task Only_the_last_days_are_searched()
    {
        Put("LH Station", "2026_10_01", "Pass", "123.DAT");

        Assert.Equal(StationOutcome.NoRecord, (await Search(30).CheckAsync("123"))[0].Outcome);
        Assert.Equal(StationOutcome.Pass, (await Search(90).CheckAsync("123"))[0].Outcome);
    }

    [Fact]
    public async Task Finds_day_folders_at_any_depth()
    {
        var folder = Path.Combine(_root, "RH Station", "Hardening", "2026_12_14", "Pass");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "123.DAT"), "x");

        Assert.Equal(StationOutcome.Pass, (await Search().CheckAsync("123"))[2].Outcome);
    }

    [Fact]
    public async Task Match_is_exact_and_half_copied_files_are_ignored()
    {
        Put("LH Station", "2026_12_14", "Pass", "1234.DAT");
        Put("MID Station", "2026_12_14", "Pass", "123.DAT.copying");

        var checks = await Search().CheckAsync("123");

        Assert.Equal(StationOutcome.NoRecord, checks[0].Outcome);
        Assert.Equal(StationOutcome.NoRecord, checks[1].Outcome);
    }

    [Fact]
    public async Task Missing_station_folder_is_a_data_problem()
    {
        Directory.Delete(Path.Combine(_root, "MID Station"), true);

        await Assert.ThrowsAsync<DataSourceUnavailableException>(() => Search().CheckAsync("123"));
    }

    [Theory]
    [InlineData("*")]
    [InlineData("12?")]
    [InlineData("..\\x")]
    public async Task Wildcard_or_path_characters_never_match(string scan)
    {
        Put("LH Station", "2026_12_14", "Pass", "123.DAT");

        var checks = await Search().CheckAsync(scan);

        Assert.All(checks, c => Assert.Equal(StationOutcome.NoRecord, c.Outcome));
    }
}
