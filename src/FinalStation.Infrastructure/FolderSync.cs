using System.Globalization;
using System.IO.Enumeration;
using System.Text.RegularExpressions;

namespace FinalStation.Infrastructure;

/// <summary>
/// One folder to keep in sync. Source and Destination may contain date parts in braces, for example
/// {yyyy_MM_dd}; they are replaced by the day (see <see cref="FolderSyncEngine.DaysFor"/>), so one job can follow
/// a folder that is created every day. Without braces the folder is copied as it is, every run.
/// </summary>
/// <param name="Include">File name patterns such as "*.csv". Empty or "*" = every file.</param>
/// <param name="DayOffset">0 = today, 1 = start with yesterday. Only used when the paths contain a date part.</param>
/// <param name="DayCount">How many days (going back from the offset). Only used when the paths contain a date part.</param>
/// <param name="MinFileAgeSeconds">Files changed more recently than this are skipped for now (still being written). 0 = off.</param>
public sealed record SyncJob(
    string Name,
    string Source,
    string Destination,
    IReadOnlyList<string> Include,
    bool Recursive,
    int DayOffset,
    int DayCount,
    int MinFileAgeSeconds);

public sealed record SyncJobResult(
    string Name,
    bool Reachable,
    int FoldersFound,
    int FilesCopied,
    int FilesUpToDate,
    int FilesSkipped,
    int FilesFailed,
    IReadOnlyList<string> Errors)
{
    public bool Success => Reachable && FilesFailed == 0 && Errors.Count == 0;
}

public sealed record SyncRunResult(IReadOnlyList<SyncJobResult> Jobs, IReadOnlyList<DateOnly> Days)
{
    public bool Success => Jobs.All(job => job.Success);
    public int FoldersFound => Jobs.Sum(job => job.FoldersFound);
    public int FilesCopied => Jobs.Sum(job => job.FilesCopied);
    public int FilesUpToDate => Jobs.Sum(job => job.FilesUpToDate);
    public int FilesSkipped => Jobs.Sum(job => job.FilesSkipped);
    public int FilesFailed => Jobs.Sum(job => job.FilesFailed);

    /// <summary>
    /// Set when the network location answers but not a single source folder exists: either there was nothing
    /// that day or a path in the configuration is wrong. Not an error, but worth showing.
    /// </summary>
    public string? Warning => FoldersFound == 0 && Jobs.Count > 0 && Jobs.All(job => job.Reachable)
        ? "No source folder was found for any job and day. Check the paths in the configuration (or there was no production on those days)."
        : null;
}

/// <summary>
/// Copies the configured folders from a source (usually a network drive) to a local destination.
/// Only new or changed files are copied. A file is copied under a temporary name and renamed when complete,
/// so a reader never sees a half-copied file (readers must ignore files ending in <see cref="TempSuffix"/>).
/// A source folder that does not exist (for example no Fail folder on a day without failed parts) is normal.
/// A network location that cannot be reached is reported as an error. One failing file or folder never stops the others.
/// </summary>
public sealed class FolderSyncEngine
{
    public const string TempSuffix = StationFolderLayout.TempSuffix;
    private const int MaxErrorsPerJob = 10;

    private static readonly Regex DatePart = new(@"\{([^{}]+)\}", RegexOptions.Compiled);

    private readonly TimeProvider _clock;

    public FolderSyncEngine(TimeProvider clock) => _clock = clock;

    // ---- date parts -------------------------------------------------------------------------------------------

    public static IReadOnlyList<string> DatePartsOf(string template) =>
        DatePart.Matches(template).Select(match => match.Groups[1].Value).ToList();

    public static string Expand(string template, DateOnly day) =>
        DatePart.Replace(template, match => day.ToString(match.Groups[1].Value, CultureInfo.InvariantCulture));

    /// <summary>The days a job copies: DayCount days, newest first, starting DayOffset days before today.</summary>
    public static IReadOnlyList<DateOnly> DaysFor(SyncJob job, DateOnly today) =>
        Enumerable.Range(0, Math.Max(1, job.DayCount))
            .Select(i => today.AddDays(-(job.DayOffset + i)))
            .ToList();

    // ---- configuration check ----------------------------------------------------------------------------------

    /// <summary>Plain-language problems in the job list. Empty = valid.</summary>
    public static IReadOnlyList<string> Validate(IReadOnlyList<SyncJob> jobs)
    {
        var problems = new List<string>();

        if (jobs.Count == 0)
            problems.Add("No enabled sync job is configured.");

        var sample = new DateOnly(2026, 1, 15);

        foreach (var job in jobs)
        {
            var name = job.Name;

            if (string.IsNullOrWhiteSpace(job.Source) || string.IsNullOrWhiteSpace(job.Destination))
            {
                problems.Add($"{name}: Source and Destination are both required.");
                continue;
            }

            if (job.DayOffset < 0)
                problems.Add($"{name}: DayOffset cannot be negative.");
            if (job.DayCount < 1)
                problems.Add($"{name}: DayCount must be at least 1.");
            if (job.MinFileAgeSeconds < 0)
                problems.Add($"{name}: MinFileAgeSeconds cannot be negative.");

            try
            {
                var sourceParts = DatePartsOf(job.Source).OrderBy(p => p, StringComparer.Ordinal);
                var destinationParts = DatePartsOf(job.Destination).OrderBy(p => p, StringComparer.Ordinal);
                if (!sourceParts.SequenceEqual(destinationParts))
                {
                    problems.Add($"{name}: Source and Destination must contain the same date parts, for example {{yyyy_MM_dd}}.");
                    continue;
                }

                var source = Normalize(Path.GetFullPath(Expand(job.Source, sample)));
                var destination = Normalize(Path.GetFullPath(Expand(job.Destination, sample)));
                if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
                    problems.Add($"{name}: Source and Destination are the same folder.");
            }
            catch (FormatException)
            {
                problems.Add($"{name}: a date part in braces is not a valid date format. Example: {{yyyy_MM_dd}}.");
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                problems.Add($"{name}: a path is not valid ({ex.Message}).");
            }
        }

        return problems;
    }

    private static string Normalize(string path) =>
        path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    // ---- running ----------------------------------------------------------------------------------------------

    public Task<SyncRunResult> RunAsync(IReadOnlyList<SyncJob> jobs, CancellationToken cancellationToken = default) =>
        Task.Run(() => Run(jobs, cancellationToken), cancellationToken);

    private SyncRunResult Run(IReadOnlyList<SyncJob> jobs, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
        var days = new SortedSet<DateOnly>();
        var reachable = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var results = new List<SyncJobResult>();

        foreach (var job in jobs)
        {
            ct.ThrowIfCancellationRequested();
            results.Add(RunJob(job, today, days, reachable, ct));
        }

        return new SyncRunResult(results, days.Reverse().ToList());
    }

    private SyncJobResult RunJob(
        SyncJob job, DateOnly today, ISet<DateOnly> days, IDictionary<string, bool> reachable, CancellationToken ct)
    {
        var errors = new List<string>();
        int folders = 0, copied = 0, upToDate = 0, skipped = 0, failed = 0;

        // The network location itself (\\server\share or Z:\) must answer; otherwise a missing folder
        // would be indistinguishable from "nothing to copy".
        var root = Path.GetPathRoot(job.Source);
        if (!string.IsNullOrEmpty(root) && !RootAnswers(root, reachable))
        {
            errors.Add($"Network location not reachable: {root}");
            return new SyncJobResult(job.Name, false, 0, 0, 0, 0, 0, errors);
        }

        foreach (var (source, destination) in Pairs(job, today, days))
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                if (!Directory.Exists(source))
                    continue;

                folders++;
                Directory.CreateDirectory(destination);

                var option = job.Recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
                foreach (var file in Directory.EnumerateFiles(source, "*", option))
                {
                    ct.ThrowIfCancellationRequested();

                    var name = Path.GetFileName(file);
                    if (name.EndsWith(TempSuffix, StringComparison.OrdinalIgnoreCase) || !Matches(job.Include, name))
                        continue;

                    try
                    {
                        var info = new FileInfo(file);
                        if (IsTooRecent(info, job.MinFileAgeSeconds))
                        {
                            skipped++;
                            continue;
                        }

                        if (CopyIfNeeded(info, Path.Combine(destination, Path.GetRelativePath(source, file))))
                            copied++;
                        else
                            upToDate++;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        failed++;
                        AddError(errors, $"{file}: {ex.Message}");
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AddError(errors, $"{source}: {ex.Message}");
            }
        }

        return new SyncJobResult(job.Name, true, folders, copied, upToDate, skipped, failed, errors);
    }

    private static IEnumerable<(string Source, string Destination)> Pairs(SyncJob job, DateOnly today, ISet<DateOnly> days)
    {
        if (DatePartsOf(job.Source).Count == 0)
        {
            yield return (job.Source, job.Destination);
            yield break;
        }

        foreach (var day in DaysFor(job, today))
        {
            days.Add(day);
            yield return (Expand(job.Source, day), Expand(job.Destination, day));
        }
    }

    private static bool RootAnswers(string root, IDictionary<string, bool> cache)
    {
        if (cache.TryGetValue(root, out var known))
            return known;

        bool answers;
        try
        {
            answers = Directory.Exists(root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            answers = false;
        }

        cache[root] = answers;
        return answers;
    }

    private static bool Matches(IReadOnlyList<string> patterns, string fileName)
    {
        if (patterns.Count == 0)
            return true;

        foreach (var pattern in patterns)
        {
            if (string.IsNullOrWhiteSpace(pattern) || pattern == "*" || FileSystemName.MatchesSimpleExpression(pattern, fileName, ignoreCase: true))
                return true;
        }

        return false;
    }

    private bool IsTooRecent(FileInfo file, int minAgeSeconds) =>
        minAgeSeconds > 0
        && _clock.GetUtcNow() - new DateTimeOffset(file.LastWriteTimeUtc) < TimeSpan.FromSeconds(minAgeSeconds);

    /// <summary>Returns true if the file was copied, false if the local copy was already current.</summary>
    private static bool CopyIfNeeded(FileInfo source, string targetFile)
    {
        var target = new FileInfo(targetFile);

        if (target.Exists && target.Length == source.Length && target.LastWriteTimeUtc >= source.LastWriteTimeUtc)
            return false;

        Directory.CreateDirectory(Path.GetDirectoryName(targetFile)!);

        var temp = targetFile + TempSuffix;
        try
        {
            File.Copy(source.FullName, temp, overwrite: true);
            File.SetLastWriteTimeUtc(temp, source.LastWriteTimeUtc);
            File.Move(temp, targetFile, overwrite: true);
        }
        catch
        {
            try { File.Delete(temp); } catch { /* best effort */ }
            throw;
        }

        return true;
    }

    private static void AddError(List<string> errors, string message)
    {
        if (errors.Count < MaxErrorsPerJob)
            errors.Add(message);
    }
}

/// <summary>When the next run is due: every N seconds, or at fixed clock times such as 07:00 and 15:00.</summary>
public static class SyncSchedule
{
    private static readonly string[] TimeFormats = { "HH:mm", "H:mm" };

    /// <summary>Time to wait until the next run. Fixed times, when given, replace the interval.</summary>
    public static TimeSpan NextDelay(DateTimeOffset now, int intervalSeconds, IEnumerable<string> runAtTimes)
    {
        var times = ParseTimes(runAtTimes);
        if (times.Count == 0)
            return TimeSpan.FromSeconds(Math.Max(1, intervalSeconds));

        var best = TimeSpan.MaxValue;
        foreach (var time in times)
        {
            var candidate = new DateTimeOffset(now.Year, now.Month, now.Day, time.Hour, time.Minute, 0, now.Offset);
            if (candidate <= now)
                candidate = candidate.AddDays(1);

            var delay = candidate - now;
            if (delay < best)
                best = delay;
        }

        return best;
    }

    public static IReadOnlyList<TimeOnly> ParseTimes(IEnumerable<string> values)
    {
        var times = new List<TimeOnly>();
        foreach (var value in values)
        {
            if (TimeOnly.TryParseExact(value?.Trim(), TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                times.Add(time);
        }

        return times;
    }

    /// <summary>Entries that are not a time in HH:mm form.</summary>
    public static IReadOnlyList<string> InvalidTimes(IEnumerable<string> values) =>
        values.Where(value => !TimeOnly.TryParseExact(value?.Trim(), TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
              .ToList();
}
