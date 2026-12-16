using FinalStation.Application;
using FinalStation.Domain;
using FinalStation.Infrastructure;

namespace FinalStation.Tests;

public class SettingsValidatorTests
{
    private static IReadOnlyList<string> Check(AppSettings s) => SettingsValidator.Validate(SettingsValidator.Normalize(s));

    [Fact]
    public void Defaults_are_valid() => Assert.Empty(Check(new AppSettings()));

    [Fact]
    public void Empty_data_folder_is_refused() => Assert.NotEmpty(Check(new AppSettings { DataFolder = "  " }));

    [Theory]
    [InlineData(0)]
    [InlineData(366)]
    public void Search_days_out_of_range_are_refused(int days) => Assert.NotEmpty(Check(new AppSettings { SearchDays = days }));

    [Fact]
    public void At_least_one_station_is_required() => Assert.NotEmpty(Check(new AppSettings { Stations = Array.Empty<StationConfig>() }));

    [Fact]
    public void Duplicate_station_names_are_refused()
    {
        var s = new AppSettings { Stations = new[] { new StationConfig("LH", "a"), new StationConfig("lh", "b") } };
        Assert.Contains(Check(s), e => e.Contains("station name"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("../other")]
    [InlineData("a\\..\\b")]
    [InlineData("/absolute")]
    public void Bad_station_folders_are_refused(string folder)
    {
        var s = new AppSettings { Stations = new[] { new StationConfig("LH", folder) } };
        Assert.NotEmpty(Check(s));
    }

    [Fact]
    public void A_station_folder_with_a_sub_folder_is_fine()
    {
        var s = new AppSettings { Stations = new[] { new StationConfig("LH", "LH Station\\Hardening") } };
        Assert.Empty(Check(s));
    }

    [Fact]
    public void Overlapping_shifts_are_refused()
    {
        var s = new AppSettings
        {
            Shifts = new[]
            {
                new Shift("A", new TimeOnly(6, 0), new TimeOnly(14, 0)),
                new Shift("B", new TimeOnly(13, 0), new TimeOnly(22, 0)),
            },
        };
        Assert.Contains(Check(s), e => e.Contains("overlap"));
    }

    [Fact]
    public void A_night_shift_through_midnight_is_fine_and_gaps_are_allowed()
    {
        var s = new AppSettings
        {
            Shifts = new[]
            {
                new Shift("Day", new TimeOnly(8, 0), new TimeOnly(16, 0)),
                new Shift("Night", new TimeOnly(22, 0), new TimeOnly(6, 0)),
            },
        };
        Assert.Empty(Check(s));
    }

    [Fact]
    public void A_shift_with_the_same_start_and_end_is_refused()
    {
        var s = new AppSettings { Shifts = new[] { new Shift("A", new TimeOnly(6, 0), new TimeOnly(6, 0)) } };
        Assert.NotEmpty(Check(s));
    }

    [Theory]
    [InlineData("12 34")]
    [InlineData("")]
    [InlineData("12/34")]
    public void Bad_part_codes_are_refused(string code) => Assert.NotEmpty(Check(new AppSettings { PartCodes = new[] { code } }));

    [Fact]
    public void Duplicate_part_codes_are_refused() =>
        Assert.Contains(Check(new AppSettings { PartCodes = new[] { "1234", "1234" } }), e => e.Contains("part code"));

    [Fact]
    public void Normalize_trims()
    {
        var n = SettingsValidator.Normalize(new AppSettings { PartCodes = new[] { " 1234 " }, DataFolder = "  D:\\x " });
        Assert.Equal("1234", n.PartCodes[0]);
        Assert.Equal("D:\\x", n.DataFolder);
    }
}

public sealed class SettingsServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "st_" + Guid.NewGuid().ToString("N"));
    private string File_ => Path.Combine(_dir, "Config", "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private SettingsService Service() => new(new JsonSettingsStore(File_));

    [Fact]
    public void Missing_file_gives_defaults_without_a_warning()
    {
        var service = Service();
        Assert.Null(service.LoadWarning);
        Assert.Equal(3, service.Current.Stations.Count);
    }

    [Fact]
    public void Saved_settings_come_back_after_a_restart()
    {
        var first = Service();
        first.Update(new AppSettings
        {
            DataFolder = @"E:\Data",
            SearchDays = 60,
            PartCodes = new[] { "1234", "2345" },
            Stations = new[] { new StationConfig("LH Station", "LH"), new StationConfig("Wash", "Wash") },
            Shifts = new[] { new Shift("Night", new TimeOnly(22, 0), new TimeOnly(6, 30)) },
        });

        var second = Service();

        Assert.Equal(@"E:\Data", second.Current.DataFolder);
        Assert.Equal(60, second.Current.SearchDays);
        Assert.Equal(new[] { "1234", "2345" }, second.Current.PartCodes);
        Assert.Equal(new[] { "LH Station", "Wash" }, second.Current.Stations.Select(s => s.Name));
        Assert.Equal(new Shift("Night", new TimeOnly(22, 0), new TimeOnly(6, 30)), second.Current.Shifts[0]);
    }

    [Fact]
    public void A_file_with_missing_values_uses_the_defaults_for_them()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
        File.WriteAllText(File_, "{ \"searchDays\": 7 }");

        var service = Service();

        Assert.Equal(7, service.Current.SearchDays);
        Assert.Equal(3, service.Current.Shifts.Count);
        Assert.Equal(@"D:\ProductionData", service.Current.DataFolder);
    }

    [Fact]
    public void Invalid_update_is_refused_and_nothing_changes()
    {
        var service = Service();
        var before = service.Current;
        var changed = 0;
        service.Changed += (_, _) => changed++;

        var ex = Assert.Throws<SettingsValidationException>(() => service.Update(new AppSettings { SearchDays = 0 }));

        Assert.NotEmpty(ex.Errors);
        Assert.Same(before, service.Current);
        Assert.Equal(0, changed);
        Assert.False(File.Exists(File_));
    }

    [Fact]
    public void Valid_update_raises_Changed_once_and_is_cleaned()
    {
        var service = Service();
        var changed = 0;
        service.Changed += (_, _) => changed++;

        service.Update(new AppSettings { PartCodes = new[] { " 1234 " } });

        Assert.Equal(1, changed);
        Assert.Equal("1234", service.Current.PartCodes[0]);
    }

    [Fact]
    public void Damaged_file_is_kept_aside_and_defaults_are_used()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
        File.WriteAllText(File_, "{ this is not json");

        var service = Service();

        Assert.NotNull(service.LoadWarning);
        Assert.Equal(30, service.Current.SearchDays);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(File_)!, "settings.json.bad-*"));
    }

    [Fact]
    public void A_file_with_invalid_values_falls_back_to_the_defaults_with_a_warning()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
        File.WriteAllText(File_, "{ \"searchDays\": 0 }");

        var service = Service();

        Assert.NotNull(service.LoadWarning);
        Assert.Equal(30, service.Current.SearchDays);
    }
}

public class AppPathsTests
{
    [Fact]
    public void Folders_are_below_the_root()
    {
        var paths = new AppPaths(Path.Combine("x", "root"));
        Assert.Equal(Path.Combine("x", "root", "Config", "settings.json"), paths.SettingsFile);
        Assert.Equal(Path.Combine("x", "root", "Database", "scans.db"), paths.DatabaseFile);
        Assert.Equal(Path.Combine("x", "root", "Backup"), paths.BackupFolder);
    }
}
