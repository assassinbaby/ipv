using System.Globalization;
using FinalStation.Application;

namespace FinalStation.Infrastructure;

/// <summary>
/// Runs inside the app: every few seconds/minutes it copies the day folders (today and the days before) of every station
/// from the network share into the data folder. Only new or changed files
/// are copied, each under a temporary name that is renamed when complete. It runs with the rights of the signed-in
/// Windows user, so no extra account or password is needed.
/// </summary>
public sealed class DataCopyService : IDataCopyService
{
    private static readonly TimeSpan RunTimeout = TimeSpan.FromSeconds(120);

    private readonly IObservableSettings _settings;
    private readonly TimeProvider _clock;
    private readonly IAppLog _log;
    private readonly FolderSyncEngine _engine;
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly object _gate = new();
    private bool _started;
    private Task? _running;
    private string _lastLogged = string.Empty;

    public DataCopyService(IObservableSettings settings, TimeProvider clock, IAppLog? log = null)
    {
        _settings = settings;
        _clock = clock;
        _log = log ?? NullAppLog.Instance;
        _engine = new FolderSyncEngine(clock);
    }

    public DataCopyState State { get; private set; } = DataCopyState.Disabled;

    public string Message { get; private set; } = "Starting...";

    public DateTimeOffset? LastSuccess { get; private set; }

    public event EventHandler? StateChanged;

    public void Start()
    {
        lock (_gate)
        {
            if (_started)
                return;

            _started = true;
        }

        _settings.Changed += (_, _) => RunNow();
        _ = Task.Run(LoopAsync);
    }

    public void RunNow()
    {
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
            // A run is already requested.
        }
    }

    /// <summary>The copy jobs for the given settings: every station, Pass and Fail.</summary>
    public static IReadOnlyList<SyncJob> BuildJobs(AppSettings settings)
    {
        var copy = settings.DataCopy;
        var jobs = new List<SyncJob>();

        foreach (var station in settings.Stations.Select(s => s.Folder))
        {
            foreach (var folder in new[] { StationFolderLayout.PassFolder, StationFolderLayout.FailFolder })
            {
                var source = string.IsNullOrWhiteSpace(copy.ProcessFolder)
                    ? Path.Combine(copy.SourceFolder, station, "{" + StationFolderLayout.DateFormat + "}", folder)
                    : Path.Combine(copy.SourceFolder, station, copy.ProcessFolder.Trim(), "{" + StationFolderLayout.DateFormat + "}", folder);
                var destination = Path.Combine(settings.DataFolder, station, "{" + StationFolderLayout.DateFormat + "}", folder);

                jobs.Add(new SyncJob($"{station} {folder}", source, destination, Array.Empty<string>(), false,
                    0, Math.Max(1, settings.SearchDays), copy.MinFileAgeSeconds)); // the copy covers the same days the search looks back
            }
        }

        return jobs;
    }

    private async Task LoopAsync()
    {
        while (true)
        {
            try
            {
                await RunOnceAsync(_settings.Current);
            }
            catch (Exception ex)
            {
                Set(DataCopyState.Error, "Unexpected error while copying: " + ex.Message);
            }

            var seconds = Math.Clamp(_settings.Current.DataCopy.IntervalSeconds, 10, 3600);
            // Wait for the next run, or for "copy now" / a settings change.
            await _wake.WaitAsync(TimeSpan.FromSeconds(_settings.Current.DataCopy.Enabled ? seconds : 5));
        }
    }

    private async Task RunOnceAsync(AppSettings settings)
    {
        if (!settings.DataCopy.Enabled)
        {
            Set(DataCopyState.Disabled, "Copy from the network is switched off.");
            return;
        }

        if (_running is { IsCompleted: false })
        {
            Set(DataCopyState.Error, "The network drive is not responding (the previous copy is still running).");
            return;
        }

        var jobs = BuildJobs(settings);
        var problems = settings.DataCopy.SourceFolder.Length == 0 || jobs.Count == 0
            ? new[] { "Copy settings are incomplete." }
            : FolderSyncEngine.Validate(jobs).ToArray();
        if (problems.Length > 0)
        {
            Set(DataCopyState.Error, string.Join(" ", problems));
            return;
        }

        Set(DataCopyState.Copying, "Copying...");

        using var cts = new CancellationTokenSource();
        var run = _engine.RunAsync(jobs, cts.Token);
        _running = run;

        var finished = await Task.WhenAny(run, Task.Delay(RunTimeout));
        if (finished != run)
        {
            cts.Cancel();
            Set(DataCopyState.Error, $"The copy did not finish within {RunTimeout.TotalSeconds:0} seconds (network drive slow or not responding).");
            return;
        }

        var result = await run;
        var now = _clock.GetLocalNow();

        if (result.Success && result.Warning is null)
        {
            LastSuccess = now;
            Set(DataCopyState.Ok,
                $"Last copy {now.ToString("HH:mm:ss", CultureInfo.InvariantCulture)} - {result.FilesCopied} new file(s), {result.FilesUpToDate} up to date" +
                (result.FilesSkipped > 0 ? $", {result.FilesSkipped} waiting (just changed)" : string.Empty),
                important: result.FilesCopied > 0);
            return;
        }

        var error = result.Jobs.SelectMany(j => j.Errors).FirstOrDefault()
                    ?? result.Warning
                    ?? "Some files could not be copied.";
        Set(DataCopyState.Error, error);
    }

    private void Set(DataCopyState state, string message, bool important = false)
    {
        var changed = state != State || message != Message;
        State = state;
        Message = message;

        if (!changed)
            return;

        StateChanged?.Invoke(this, EventArgs.Empty);

        // Log errors once per change, and runs that copied something; not every quiet run.
        if ((important || state == DataCopyState.Error) && message != _lastLogged)
        {
            _lastLogged = message;
            if (state == DataCopyState.Error)
                _log.Warning("Copy", message);
            else
                _log.Info("Copy", message);
        }
    }
}
