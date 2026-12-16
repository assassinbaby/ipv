namespace FinalStation.Application;

public enum ScannerState
{
    /// <summary>Switched off in Settings.</summary>
    Disabled,

    /// <summary>Opening the COM port.</summary>
    Connecting,

    /// <summary>Port open, scans are received.</summary>
    Connected,

    /// <summary>Not connected; retries by itself.</summary>
    Disconnected
}

public sealed class ScanReceivedEventArgs : EventArgs
{
    public ScanReceivedEventArgs(string text) => Text = text;

    /// <summary>One scan, already trimmed (see <c>PartNumber.Normalize</c>). Never empty. Double reads are NOT filtered here (see <see cref="DuplicateScanFilter"/>).</summary>
    public string Text { get; }
}

/// <summary>Live connection to the scanner. Follows the settings and reconnects by itself.</summary>
public interface IScannerService
{
    ScannerState State { get; }

    /// <summary>One line for the Diagnostics page.</summary>
    string Detail { get; }

    /// <summary>Raised on a background thread for every scan.</summary>
    event EventHandler<ScanReceivedEventArgs>? ScanReceived;

    event EventHandler? StateChanged;

    /// <summary>Starts following the settings. Call once at application start.</summary>
    void Start();
}

/// <summary>Lists the COM ports of this computer. A USB scanner in serial mode shows up as one.</summary>
public interface ISerialPortCatalog
{
    IReadOnlyList<string> GetPortNames();
}

public enum DataCopyState
{
    Disabled,
    Copying,
    Ok,
    Error
}

/// <summary>Copies the station data from the network share into the data folder while the app runs.</summary>
public interface IDataCopyService
{
    DataCopyState State { get; }

    /// <summary>One line for the screen, e.g. "Last copy 12:01:05 - 3 new file(s), 140 up to date".</summary>
    string Message { get; }

    DateTimeOffset? LastSuccess { get; }

    event EventHandler? StateChanged;

    void Start();

    /// <summary>Copy now instead of waiting for the next run.</summary>
    void RunNow();
}
