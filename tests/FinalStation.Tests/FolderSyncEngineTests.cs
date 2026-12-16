using FinalStation.Infrastructure;

namespace FinalStation.Tests;

public sealed class FolderSyncEngineTests : IDisposable
{
    // ManualTimeProvider starts on 2026-10-12, so "yesterday" is 2026_10_11.
    private const string Yesterday = "2026_10_11";
    private const string Today = "2026_10_12";
    private const string TwoDaysAgo = "2026_10_10";

    private static readonly string[] Stations = { "LH Station", "MID Station", "RH Station" };

    private readonly string _root = Path.Combine(Path.GetTempPath(), "ipv-sync-" + Guid.NewGuid().ToString("N"));
    private string Source => Path.Combine(_root, "Z");
    private string Local => Path.Combine(_root, "D");

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* temp folder */ }
    }

    // A job like the production ones: Data\{station}\Hardening\{yyyy_MM_dd}\{Pass|Fail}
    private SyncJob DayJob(string station, string result, int offset = 1, int count = 1, string[]? include = null, int minAge = 0) =>
        new($"{station} {result}",
            Path.Combine(Source, "Data", station, "Hardening", "{yyyy_MM_dd}", result),
            Path.Combine(Local, station, "{yyyy_MM_dd}", result),
            include ?? Array.Empty<string>(), true, offset, count, minAge);

    private IReadOnlyList<SyncJob> AllStationJobs(int offset = 1, int count = 1) =>
        Stations.SelectMany(station => new[] { DayJob(station, "Pass", offset, count), DayJob(station, "Fail", offset, count) }).ToList();

    private string SourceFile(string station, string date, string result, string name, string content = "x")
    {
        var path = Path.Combine(Source, "Data", station, "Hardening", date, result, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private string LocalFile(string station, string date, string result, string name) =>
        Path.Combine(Local, station, date, result, name);

    private static FolderSyncEngine Create(TimeProvider? clock = null) => new(clock ?? new ManualTimeProvider());

    // ---- date parts -------------------------------------------------------------------------------------------

    [Fact]
    public void Date_parts_are_replaced_by_the_day()
    {
        Assert.Equal(@"A\2026_10_11\Pass", FolderSyncEngine.Expand(@"A\{yyyy_MM_dd}\Pass", new DateOnly(2026, 10, 11)));
        Assert.Equal(@"A\2026-10\11", FolderSyncEngine.Expand(@"A\{yyyy-MM}\{dd}", new DateOnly(2026, 10, 11)));
    }

    [Fact]
    public void Days_start_at_the_offset_and_go_back()
    {
        var job = DayJob("LH Station", "Pass", offset: 1, count: 3);
        var days = FolderSyncEngine.DaysFor(job, new DateOnly(2026, 10, 12));

        Assert.Equal(new[] { new DateOnly(2026, 10, 11), new DateOnly(2026, 10, 10), new DateOnly(2026, 10, 9) }, days);
        Assert.Equal(new[] { new DateOnly(2026, 10, 12), new DateOnly(2026, 10, 11) },
            FolderSyncEngine.DaysFor(DayJob("LH Station", "Pass", offset: 0, count: 2), new DateOnly(2026, 10, 12)));
    }

    // ---- copying ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Copies_only_yesterday_from_all_three_stations()
    {
        foreach (var station in Stations)
        {
            SourceFile(station, Yesterday, "Pass", "A.txt");
            SourceFile(station, Yesterday, "Fail", "B.txt");
            SourceFile(station, Today, "Pass", "today.txt");
            SourceFile(station, TwoDaysAgo, "Pass", "old.txt");
        }

        var result = await Create().RunAsync(AllStationJobs());

        Assert.True(result.Success);
        Assert.Equal(6, result.FilesCopied);
        Assert.Equal(new[] { new DateOnly(2026, 10, 11) }, result.Days);
        foreach (var station in Stations)
        {
            Assert.True(File.Exists(LocalFile(station, Yesterday, "Pass", "A.txt")));
            Assert.True(File.Exists(LocalFile(station, Yesterday, "Fail", "B.txt")));
            Assert.False(File.Exists(LocalFile(station, Today, "Pass", "today.txt")));
            Assert.False(File.Exists(LocalFile(station, TwoDaysAgo, "Pass", "old.txt")));
        }
    }

    [Fact]
    public async Task A_missing_source_folder_is_not_an_error()
    {
        SourceFile("LH Station", Yesterday, "Pass", "A.txt"); // no Fail folder: no failed parts that day

        var result = await Create().RunAsync(new[] { DayJob("LH Station", "Pass"), DayJob("LH Station", "Fail") });

        Assert.True(result.Success);
        Assert.Equal(1, result.FilesCopied);
        Assert.Equal(1, result.FoldersFound);
        Assert.Null(result.Warning);
        Assert.False(Directory.Exists(Path.Combine(Local, "LH Station", Yesterday, "Fail")));
    }

    [Fact]
    public async Task No_folder_found_at_all_gives_a_warning_but_no_error()
    {
        var result = await Create().RunAsync(AllStationJobs());

        Assert.True(result.Success);
        Assert.NotNull(result.Warning);
    }

    [Fact]
    public async Task Second_run_copies_nothing_and_a_changed_file_is_copied_again()
    {
        var file = SourceFile("RH Station", Yesterday, "Pass", "A.txt", "one");
        var engine = Create();
        var jobs = new[] { DayJob("RH Station", "Pass") };

        Assert.Equal(1, (await engine.RunAsync(jobs)).FilesCopied);

        var second = await engine.RunAsync(jobs);
        Assert.Equal(0, second.FilesCopied);
        Assert.Equal(1, second.FilesUpToDate);

        File.WriteAllText(file, "one two three");
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(5));

        var third = await engine.RunAsync(jobs);
        Assert.Equal(1, third.FilesCopied);
        Assert.Equal("one two three", File.ReadAllText(LocalFile("RH Station", Yesterday, "Pass", "A.txt")));
    }

    [Fact]
    public async Task No_half_copied_temp_files_are_left_behind()
    {
        SourceFile("MID Station", Yesterday, "Pass", "A.txt");

        await Create().RunAsync(new[] { DayJob("MID Station", "Pass") });

        Assert.Empty(Directory.EnumerateFiles(Local, "*" + FolderSyncEngine.TempSuffix, SearchOption.AllDirectories));
    }

    [Fact]
    public async Task A_job_without_date_parts_copies_the_folder_as_it_is_and_honours_the_file_filter()
    {
        var source = Path.Combine(Source, "Compaired_Data");
        Directory.CreateDirectory(Path.Combine(source, "sub"));
        File.WriteAllText(Path.Combine(source, "a.csv"), "1");
        File.WriteAllText(Path.Combine(source, "b.txt"), "2");
        File.WriteAllText(Path.Combine(source, "sub", "c.csv"), "3");

        var job = new SyncJob("Compared", source, Path.Combine(Local, "Compaired_Data"), new[] { "*.csv" }, true, 1, 1, 0);
        var result = await Create().RunAsync(new[] { job });

        Assert.Equal(2, result.FilesCopied);
        Assert.True(File.Exists(Path.Combine(Local, "Compaired_Data", "a.csv")));
        Assert.True(File.Exists(Path.Combine(Local, "Compaired_Data", "sub", "c.csv")));
        Assert.False(File.Exists(Path.Combine(Local, "Compaired_Data", "b.txt")));
        Assert.Empty(result.Days); // no date parts: no days involved
    }

    [Fact]
    public async Task Files_that_are_still_being_written_wait_for_the_next_run()
    {
        var clock = new ManualTimeProvider();
        var file = SourceFile("LH Station", Yesterday, "Pass", "A.txt");
        File.SetLastWriteTimeUtc(file, clock.GetUtcNow().UtcDateTime.AddSeconds(-2));
        var engine = Create(clock);
        var jobs = new[] { DayJob("LH Station", "Pass", minAge: 10) };

        var first = await engine.RunAsync(jobs);
        Assert.Equal(0, first.FilesCopied);
        Assert.Equal(1, first.FilesSkipped);

        clock.Advance(TimeSpan.FromSeconds(20));

        var second = await engine.RunAsync(jobs);
        Assert.Equal(1, second.FilesCopied);
    }

    [Fact]
    public async Task Lookback_of_three_days_copies_all_three_days()
    {
        SourceFile("LH Station", Yesterday, "Pass", "A.txt");
        SourceFile("LH Station", TwoDaysAgo, "Pass", "B.txt");
        SourceFile("LH Station", "2026_10_09", "Pass", "C.txt");
        SourceFile("LH Station", "2026_10_08", "Pass", "D.txt");

        var result = await Create().RunAsync(new[] { DayJob("LH Station", "Pass", count: 3) });

        Assert.Equal(3, result.FilesCopied);
    }

    // ---- configuration check ----------------------------------------------------------------------------------

    [Fact]
    public void A_correct_job_list_has_no_problems()
    {
        Assert.Empty(FolderSyncEngine.Validate(AllStationJobs()));
    }

    [Fact]
    public void Configuration_mistakes_are_reported_in_plain_words()
    {
        Assert.NotEmpty(FolderSyncEngine.Validate(Array.Empty<SyncJob>()));

        var noSource = new SyncJob("A", "", "D:\\x", Array.Empty<string>(), true, 1, 1, 0);
        Assert.Contains(FolderSyncEngine.Validate(new[] { noSource }), p => p.Contains("required"));

        var mismatch = new SyncJob("B", @"Z:\a\{yyyy_MM_dd}", @"D:\a", Array.Empty<string>(), true, 1, 1, 0);
        Assert.Contains(FolderSyncEngine.Validate(new[] { mismatch }), p => p.Contains("same date parts"));

        var badFormat = new SyncJob("C", @"Z:\a\{HH}", @"D:\a\{HH}", Array.Empty<string>(), true, 1, 1, 0);
        Assert.Contains(FolderSyncEngine.Validate(new[] { badFormat }), p => p.Contains("valid date format"));

        var same = new SyncJob("D", Path.Combine(_root, "x"), Path.Combine(_root, "x"), Array.Empty<string>(), true, 1, 1, 0);
        Assert.Contains(FolderSyncEngine.Validate(new[] { same }), p => p.Contains("same folder"));

        var badDays = new SyncJob("E", @"Z:\a", @"D:\a", Array.Empty<string>(), true, -1, 0, 0);
        Assert.Equal(2, FolderSyncEngine.Validate(new[] { badDays }).Count);
    }
}

public class SyncScheduleTests
{
    private static readonly TimeSpan India = TimeSpan.FromHours(5.5);

    [Fact]
    public void Without_fixed_times_the_interval_is_used()
    {
        var now = new DateTimeOffset(2026, 11, 23, 10, 0, 0, India);

        Assert.Equal(TimeSpan.FromSeconds(300), SyncSchedule.NextDelay(now, 300, Array.Empty<string>()));
        Assert.Equal(TimeSpan.FromSeconds(1), SyncSchedule.NextDelay(now, 0, Array.Empty<string>()));
    }

    [Fact]
    public void Fixed_times_pick_the_next_one_today_or_tomorrow()
    {
        var times = new[] { "07:00", "15:00", "23:00" };

        Assert.Equal(TimeSpan.FromHours(5), SyncSchedule.NextDelay(new DateTimeOffset(2026, 11, 23, 10, 0, 0, India), 300, times));
        Assert.Equal(TimeSpan.FromHours(8), SyncSchedule.NextDelay(new DateTimeOffset(2026, 11, 23, 23, 0, 0, India), 300, times));
        Assert.Equal(TimeSpan.FromHours(6), SyncSchedule.NextDelay(new DateTimeOffset(2026, 11, 23, 1, 0, 0, India), 300, times));
    }

    [Fact]
    public void Invalid_times_are_reported_and_ignored()
    {
        var times = new[] { "07:00", "noon", "25:99" };

        Assert.Equal(new[] { "noon", "25:99" }, SyncSchedule.InvalidTimes(times));
        Assert.Single(SyncSchedule.ParseTimes(times));
    }
}
