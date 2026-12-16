using System.Globalization;
using FinalStation.Application;
using FinalStation.Domain;

namespace FinalStation.Infrastructure;

/// <summary>
/// Looks a part up in the folders of every configured station.
/// Per station: the day folders (yyyy_MM_dd, at any depth below the station folder) of the last SearchDays days are searched;
/// a file named like the part number (any extension) in a "Pass" folder is a Pass, in a "Fail" folder a Fail.
/// A Fail anywhere in that station wins over a Pass. Nothing found = NoRecord.
/// A station folder that does not exist or cannot be read is a data problem, not a NoRecord.
/// Nothing is cached: the folders are read at the moment of the scan.
/// </summary>
public sealed class FolderStationSearch : IStationSearch
{
    private const int MaxDepth = 6;

    private readonly IAppSettingsProvider _settings;
    private readonly TimeProvider _clock;

    public FolderStationSearch(IAppSettingsProvider settings, TimeProvider? clock = null)
    {
        _settings = settings;
        _clock = clock ?? TimeProvider.System;
    }

    public Task<IReadOnlyList<StationCheck>> CheckAsync(string partNumber, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(partNumber);
        var settings = _settings.Current;
        var today = DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);

        return Task.Run<IReadOnlyList<StationCheck>>(() =>
        {
            var result = new List<StationCheck>();
            foreach (var station in settings.Stations)
            {
                cancellationToken.ThrowIfCancellationRequested();
                result.Add(CheckStation(station, partNumber, settings, today, cancellationToken));
            }

            return result;
        }, cancellationToken);
    }

    private static StationCheck CheckStation(
        StationConfig station, string partNumber, AppSettings settings, DateOnly today, CancellationToken ct)
    {
        var root = Path.Combine(settings.DataFolder, station.Folder);
        if (!Directory.Exists(root))
            throw new DataSourceUnavailableException($"Folder of {station.Name} not found: {root}");

        if (!IsPossibleFileName(partNumber))
            return new StationCheck(station.Name, StationOutcome.NoRecord);

        var fails = new List<string>();
        var passes = new List<string>();
        foreach (var day in GetDayFolders(root, settings.SearchDays, today))
        {
            ct.ThrowIfCancellationRequested();
            FindPart(Path.Combine(day, StationFolderLayout.FailFolder), partNumber, fails);
            FindPart(Path.Combine(day, StationFolderLayout.PassFolder), partNumber, passes);
        }

        if (fails.Count > 0)
            return ToCheck(station, StationOutcome.Fail, fails, settings.DataFolder);
        if (passes.Count > 0)
            return ToCheck(station, StationOutcome.Pass, passes, settings.DataFolder);
        return new StationCheck(station.Name, StationOutcome.NoRecord);
    }

    // Newest file of the list (days are searched newest first, so the first one found is the newest day).
    private static StationCheck ToCheck(StationConfig station, StationOutcome outcome, List<string> files, string dataFolder)
    {
        var file = files[0];
        DateTime? created = null;
        try
        {
            created = File.GetCreationTimeUtc(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The file was found; its time is only extra information.
        }

        return new StationCheck(station.Name, outcome, created, Path.GetRelativePath(dataFolder, file));
    }

    /// <summary>The day folders of the last <paramref name="searchDays"/> days below the station folder, newest first.</summary>
    private static List<string> GetDayFolders(string root, int searchDays, DateOnly today)
    {
        var oldest = today.AddDays(-Math.Max(1, searchDays));
        var found = new List<(DateOnly Date, string Path)>();

        bool TryDate(string folder, out DateOnly date) =>
            DateOnly.TryParseExact(
                Path.GetFileName(folder), StationFolderLayout.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

        void Walk(string folder, int depth)
        {
            List<string> children;
            try
            {
                children = Directory.EnumerateDirectories(folder).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (depth == 0)
                    throw new DataSourceUnavailableException($"Folder could not be read: {folder} ({ex.Message})", ex);
                return; // an unreadable sub-folder is skipped; the station folder itself must be readable
            }

            foreach (var child in children)
            {
                if (TryDate(child, out var date))
                {
                    if (date >= oldest && date <= today)
                        found.Add((date, child));
                }
                else if (depth + 1 < MaxDepth)
                {
                    Walk(child, depth + 1);
                }
            }
        }

        Walk(root, 0);

        return found
            .OrderByDescending(f => f.Date)
            .ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
            .Select(f => f.Path)
            .ToList();
    }

    private static void FindPart(string folder, string partNumber, List<string> found)
    {
        try
        {
            if (!Directory.Exists(folder))
                return;

            foreach (var file in Directory.EnumerateFiles(folder, partNumber + ".*"))
            {
                // "123.DAT.copying" has the name part "123.DAT", so a half-copied file never matches.
                if (string.Equals(Path.GetFileNameWithoutExtension(file), partNumber, StringComparison.Ordinal))
                    found.Add(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new DataSourceUnavailableException($"{folder} could not be read: {ex.Message}", ex);
        }
    }

    // A scan with wildcard or path characters can never be a file name (and must not widen the search).
    private static bool IsPossibleFileName(string part) =>
        part.Length > 0
        && part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && part.IndexOfAny(new[] { '*', '?' }) < 0;
}
