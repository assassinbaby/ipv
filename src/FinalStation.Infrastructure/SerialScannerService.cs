using System.IO.Ports;
using FinalStation.Application;

namespace FinalStation.Infrastructure;

/// <summary>
/// Reads scans from a USB scanner that works as a virtual COM port (serial / CDC mode).
/// Runs only when the scanner is switched on in Settings. If the scanner is unplugged or the
/// port is busy, it keeps retrying every 3 seconds and continues by itself when the scanner is back.
/// </summary>
public sealed class SerialScannerService : IScannerService, IDisposable
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan WatchInterval = TimeSpan.FromSeconds(2);

    private readonly IObservableSettings _settings;
    private readonly IAppLog _log;
    private readonly ISerialPortCatalog _ports;
    private readonly object _gate = new();

    private CancellationTokenSource? _cts;
    private Task _runner = Task.CompletedTask;
    private ScannerSettings? _applied;
    private bool _started;
    private bool _disposed;
    private string? _lastLoggedProblem;

    private volatile ScannerState _state = ScannerState.Disabled;
    private volatile string _detail = "Not started.";

    public SerialScannerService(IObservableSettings settings, ISerialPortCatalog ports, IAppLog? log = null)
    {
        _settings = settings;
        _log = log ?? NullAppLog.Instance;
        _ports = ports;
    }

    public ScannerState State => _state;

    public string Detail => _detail;

    public event EventHandler<ScanReceivedEventArgs>? ScanReceived;

    public event EventHandler? StateChanged;

    public void Start()
    {
        lock (_gate)
        {
            if (_started || _disposed)
                return;

            _started = true;
            _settings.Changed += OnSettingsChanged;
            Apply(_settings.Current.Scanner);
        }
    }

    public void Dispose()
    {
        Task runner;
        lock (_gate)
        {
            if (_disposed)
                return;

            _disposed = true;
            _settings.Changed -= OnSettingsChanged;
            _cts?.Cancel();
            runner = _runner;
        }

        try
        {
            runner.Wait(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // Shutting down: nothing to report.
        }

        lock (_gate)
            _cts?.Dispose();
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            var scanner = _settings.Current.Scanner;
            if (scanner == _applied)
                return; // some other setting changed

            Apply(scanner);
        }
    }

    // Caller holds _gate.
    private void Apply(ScannerSettings scanner)
    {
        _cts?.Cancel();
        var oldCts = _cts;
        _ = _runner.ContinueWith(_ => oldCts?.Dispose(), TaskScheduler.Default);

        _applied = scanner;
        _lastLoggedProblem = null;

        var cts = new CancellationTokenSource();
        _cts = cts;
        _runner = Task.Run(() => RunAsync(scanner, cts.Token));
    }

    private async Task RunAsync(ScannerSettings scanner, CancellationToken ct)
    {
        try
        {
            if (!scanner.Enabled)
            {
                SetState(ct, ScannerState.Disabled, "Switched off in Settings.");
                return;
            }

            await ConnectLoopAsync(scanner, ct);
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            // Stopped because of new settings or shutdown.
        }
        catch (Exception ex)
        {
            SetState(ct, ScannerState.Disconnected, "Scanner service stopped: " + ex.Message);
            _log.Error("Scanner", "USB scanner service stopped unexpectedly: " + ex.Message);
        }
    }

    private async Task ConnectLoopAsync(ScannerSettings scanner, CancellationToken ct)
    {
        var name = scanner.ComPort;

        while (!ct.IsCancellationRequested)
        {
            string problem;

            try
            {
                if (!PortExists(name))
                {
                    problem = $"{name} not found. Is the USB scanner plugged in?";
                }
                else
                {
                    SetState(ct, ScannerState.Connecting, $"Opening {name}...");
                    await ServeAsync(scanner, name, ct);
                    problem = $"{name} was disconnected.";
                }
            }
            catch (Exception) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                          or ArgumentException or TimeoutException or ObjectDisposedException)
            {
                // UnauthorizedAccessException = the port is open in another program.
                problem = $"Cannot use {name}: {ex.Message}";
            }

            SetState(ct, ScannerState.Disconnected, problem + " Retrying...");
            LogProblem(ct, problem);

            try
            {
                await Task.Delay(RetryDelay, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Opens the port and reads scans until the port is lost. Throws when the port cannot be opened.</summary>
    private async Task ServeAsync(ScannerSettings scanner, string name, CancellationToken ct)
    {
        using var port = new SerialPort(name, scanner.BaudRate, ToParity(scanner.Parity), 8, StopBits.One)
        {
            Handshake = Handshake.None,
            DtrEnable = true, // some USB readers only send while DTR is on
            ReadTimeout = SerialPort.InfiniteTimeout
        };
        port.Open();

        SetState(ct, ScannerState.Connected, $"Connected to {name} ({scanner.BaudRate} baud, {scanner.Parity} parity).");
        _log.Info("Scanner", $"Serial scanner connected on {name} at {scanner.BaudRate} baud, 8 data bits, {scanner.Parity} parity, 1 stop bit.");
        _lastLoggedProblem = null;

        using var link = CancellationTokenSource.CreateLinkedTokenSource(ct);
        // Closing the port is what interrupts a read that is waiting for data.
        using var closeOnCancel = link.Token.Register(() =>
        {
            try
            {
                port.Dispose();
            }
            catch
            {
                // Already closed.
            }
        });

        // A USB device that is pulled out does not always make the read fail: watch the port list too.
        var watchdog = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    await Task.Delay(WatchInterval, link.Token);
                    if (!PortExists(name))
                    {
                        link.Cancel();
                        return;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Done.
            }
        }, CancellationToken.None);

        try
        {
            await ScanStreamReader.ReadAsync(port.BaseStream, RaiseScan, link.Token);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested
                                   && ex is OperationCanceledException or ObjectDisposedException or IOException
                                       or InvalidOperationException or UnauthorizedAccessException)
        {
            // The port was lost (unplugged): the caller reports it and retries.
        }
        finally
        {
            link.Cancel();
            await watchdog;
        }
    }

    private static Parity ToParity(FinalStation.Application.SerialParity parity) => parity switch
    {
        FinalStation.Application.SerialParity.Even => Parity.Even,
        FinalStation.Application.SerialParity.Odd => Parity.Odd,
        _ => Parity.None
    };

    private bool PortExists(string name) =>
        _ports.GetPortNames().Any(p => string.Equals(p, name, StringComparison.OrdinalIgnoreCase));

    private void RaiseScan(string scan)
    {
        try
        {
            ScanReceived?.Invoke(this, new ScanReceivedEventArgs(scan));
        }
        catch (Exception ex)
        {
            // A faulty subscriber must not break the connection.
            _log.Error("Scanner", $"Error while processing scan '{scan}': {ex.Message}");
        }
    }

    // Logs a problem once, not on every retry.
    private void LogProblem(CancellationToken ct, string problem)
    {
        if (ct.IsCancellationRequested || problem == _lastLoggedProblem)
            return;

        _lastLoggedProblem = problem;
        _log.Warning("Scanner", problem);
    }

    // A run that was replaced by new settings (cancelled token) must not overwrite the new run's state.
    private void SetState(CancellationToken ct, ScannerState state, string detail)
    {
        if (ct.IsCancellationRequested)
            return;

        _state = state;
        _detail = detail;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
