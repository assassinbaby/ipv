using FinalStation.Application;
using FinalStation.Infrastructure;

namespace FinalStation.Tests;

public class DataCopyServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "fs-copy-" + Guid.NewGuid().ToString("N"));
    private string Source => Path.Combine(_root, "share");
    private string Target => Path.Combine(_root, "local");

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* temp */ }
    }

    private AppSettings Settings(bool enabled = true, string process = "Hardening") => new()
    {
        DataFolder = Target,
        SearchDays = 3,
        Stations = new[] { new StationConfig("Left", "LH Station"), new StationConfig("Right", "RH Station") },
        DataCopy = new DataCopySettings { Enabled = enabled, SourceFolder = Source, ProcessFolder = process, IntervalSeconds = 10, MinFileAgeSeconds = 0 },
    };

    private DataCopyService Create(AppSettings s) => new(new SettingsService(new InMemorySettingsStore { Stored = s }), TimeProvider.System);

    [Fact]
    public void Jobs_cover_every_station_pass_and_fail_for_the_search_days()
    {
        var jobs = DataCopyService.BuildJobs(Settings());

        Assert.Equal(4, jobs.Count);
        var job = jobs.Single(j => j.Name == "LH Station Pass");
        Assert.Equal(Path.Combine(Source, "LH Station", "Hardening", "{yyyy_MM_dd}", "Pass"), job.Source);
        Assert.Equal(Path.Combine(Target, "LH Station", "{yyyy_MM_dd}", "Pass"), job.Destination);
        Assert.Equal(3, job.DayCount);
    }

    [Fact]
    public void An_empty_process_folder_is_left_out()
    {
        var job = DataCopyService.BuildJobs(Settings(process: "")).First();

        Assert.Equal(Path.Combine(Source, "LH Station", "{yyyy_MM_dd}", "Pass"), job.Source);
    }

    [Fact]
    public void New_files_are_copied_from_the_share_and_the_station_search_finds_them()
    {
        var day = DateTime.Now.ToString("yyyy_MM_dd");
        var pass = Path.Combine(Source, "LH Station", "Hardening", day, "Pass");
        Directory.CreateDirectory(pass);
        File.WriteAllText(Path.Combine(pass, "112611254753.dat"), "x");

        var service = Create(Settings());
        service.Start();

        var expected = Path.Combine(Target, "LH Station", day, "Pass", "112611254753.dat");
        Assert.True(SpinWait.SpinUntil(() => File.Exists(expected), TimeSpan.FromSeconds(15)), "file was not copied");
        Assert.True(SpinWait.SpinUntil(() => service.State == DataCopyState.Ok, TimeSpan.FromSeconds(5)), service.Message);
    }

    [Fact]
    public void A_file_created_later_is_copied_by_RunNow()
    {
        var day = DateTime.Now.ToString("yyyy_MM_dd");
        var fail = Path.Combine(Source, "RH Station", "Hardening", day, "Fail");
        Directory.CreateDirectory(fail);

        var service = Create(Settings());
        service.Start();
        Assert.True(SpinWait.SpinUntil(() => service.State == DataCopyState.Ok, TimeSpan.FromSeconds(15)), service.Message);

        File.WriteAllText(Path.Combine(fail, "A1.dat"), "x");
        service.RunNow();

        var expected = Path.Combine(Target, "RH Station", day, "Fail", "A1.dat");
        Assert.True(SpinWait.SpinUntil(() => File.Exists(expected), TimeSpan.FromSeconds(15)), "file was not copied");
    }

    [Fact]
    public void Switched_off_does_not_copy()
    {
        var day = DateTime.Now.ToString("yyyy_MM_dd");
        var pass = Path.Combine(Source, "LH Station", "Hardening", day, "Pass");
        Directory.CreateDirectory(pass);
        File.WriteAllText(Path.Combine(pass, "A1.dat"), "x");

        var service = Create(Settings(enabled: false));
        service.Start();

        Assert.True(SpinWait.SpinUntil(() => service.State == DataCopyState.Disabled, TimeSpan.FromSeconds(5)));
        Thread.Sleep(300);
        Assert.False(Directory.Exists(Target));
    }

    [Fact]
    public void An_unreachable_share_is_an_error_never_a_silent_ok()
    {
        var service = Create(Settings()); // the share folder does not exist
        service.Start();

        Assert.True(SpinWait.SpinUntil(() => service.State is DataCopyState.Error or DataCopyState.Ok, TimeSpan.FromSeconds(15)));
        Assert.Equal(DataCopyState.Error, service.State);
    }
}
