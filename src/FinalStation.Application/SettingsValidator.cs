using System.Text.RegularExpressions;
using FinalStation.Domain;

namespace FinalStation.Application;

/// <summary>Cleans up and checks the settings before they are used or saved.</summary>
public static class SettingsValidator
{
    private static readonly Regex PartCodePattern = new("^[A-Za-z0-9_-]{1,32}$", RegexOptions.Compiled);

    /// <summary>Trims names, folders and part codes. Does not remove anything; duplicates are reported by <see cref="Validate"/>.</summary>
    public static AppSettings Normalize(AppSettings s) => new()
    {
        DataFolder = (s.DataFolder ?? string.Empty).Trim(),
        SearchDays = s.SearchDays,
        DuplicateScanWindowMs = s.DuplicateScanWindowMs,
        Stations = (s.Stations ?? Array.Empty<StationConfig>())
            .Select(x => new StationConfig((x.Name ?? string.Empty).Trim(), (x.Folder ?? string.Empty).Trim()))
            .ToList(),
        Shifts = (s.Shifts ?? Array.Empty<Shift>())
            .Select(x => x with { Name = (x.Name ?? string.Empty).Trim() })
            .ToList(),
        PartCodes = (s.PartCodes ?? Array.Empty<string>()).Select(x => (x ?? string.Empty).Trim()).ToList(),
        Scanner = (s.Scanner ?? new ScannerSettings()) with { ComPort = (s.Scanner?.ComPort ?? string.Empty).Trim() },
        DataCopy = (s.DataCopy ?? new DataCopySettings()) with
        {
            SourceFolder = (s.DataCopy?.SourceFolder ?? string.Empty).Trim(),
            ProcessFolder = (s.DataCopy?.ProcessFolder ?? string.Empty).Trim().Trim('\\', '/'),
        },
    };

    /// <summary>The problems found, in plain words. Empty when the settings are valid.</summary>
    public static IReadOnlyList<string> Validate(AppSettings s)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(s.DataFolder))
            errors.Add("The data folder is empty.");
        if (s.SearchDays is < 1 or > 365)
            errors.Add("Search days must be between 1 and 365.");
        if (s.DuplicateScanWindowMs is < 0 or > 10000)
            errors.Add("The double-read window must be between 0 and 10000 ms.");

        // Stations
        if (s.Stations.Count == 0)
            errors.Add("At least one station is required.");
        foreach (var station in s.Stations)
        {
            if (station.Name.Length == 0)
                errors.Add("A station has no name.");
            if (station.Folder.Length == 0 || Path.IsPathRooted(station.Folder)
                || station.Folder.Split('\\', '/').Contains("..")
                || station.Folder.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
                errors.Add($"Station '{station.Name}': the folder must be a relative folder name below the data folder.");
        }
        AddDuplicates(errors, s.Stations.Select(x => x.Name), "station name");
        AddDuplicates(errors, s.Stations.Select(x => x.Folder), "station folder");

        // Shifts
        var used = new int[24 * 60];
        foreach (var shift in s.Shifts)
        {
            if (shift.Name.Length == 0)
                errors.Add("A shift has no name.");

            var start = shift.Start.Hour * 60 + shift.Start.Minute;
            var end = shift.End.Hour * 60 + shift.End.Minute;
            if (start == end)
            {
                errors.Add($"Shift '{shift.Name}': start and end are the same.");
                continue;
            }

            for (var m = start; m != end; m = (m + 1) % used.Length)
                used[m]++;
        }
        AddDuplicates(errors, s.Shifts.Select(x => x.Name), "shift name");
        if (used.Any(x => x > 1))
            errors.Add("Shifts overlap.");

        // Part codes
        foreach (var code in s.PartCodes)
        {
            if (!PartCodePattern.IsMatch(code))
                errors.Add($"Part code '{code}' is not valid (letters, digits, - and _ only, up to 32 characters).");
        }
        AddDuplicates(errors, s.PartCodes, "part code");

        // Scanner
        if (s.Scanner.Enabled && s.Scanner.ComPort.Length == 0)
            errors.Add("The scanner is switched on but no COM port is chosen.");
        if (s.Scanner.BaudRate is < 300 or > 921600)
            errors.Add("The scanner baud rate must be between 300 and 921600.");

        // Copy from the network
        var copy = s.DataCopy;
        if (copy.Enabled && copy.SourceFolder.Length == 0)
            errors.Add("Copy from the network is switched on but the source folder is empty.");
        if (copy.IntervalSeconds is < 10 or > 3600)
            errors.Add("The copy interval must be between 10 and 3600 seconds.");
        if (copy.MinFileAgeSeconds is < 0 or > 3600)
            errors.Add("The minimum file age must be between 0 and 3600 seconds.");
        if (copy.ProcessFolder.Split('\\', '/').Contains("..") || copy.ProcessFolder.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            errors.Add("The process folder is not valid.");

        return errors;
    }

    private static void AddDuplicates(List<string> errors, IEnumerable<string> values, string what)
    {
        foreach (var dup in values.Where(v => v.Length > 0)
                     .GroupBy(v => v, StringComparer.OrdinalIgnoreCase)
                     .Where(g => g.Count() > 1))
            errors.Add($"The {what} '{dup.Key}' is used more than once.");
    }
}
