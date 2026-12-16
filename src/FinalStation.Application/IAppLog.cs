namespace FinalStation.Application;

/// <summary>Where the services write what happened (scanner connected, copy failed...). The app shell connects it to the log file.</summary>
public interface IAppLog
{
    void Info(string source, string message);
    void Warning(string source, string message);
    void Error(string source, string message);
}

/// <summary>Does nothing. Used when no log is given (tests).</summary>
public sealed class NullAppLog : IAppLog
{
    public static readonly NullAppLog Instance = new();
    public void Info(string source, string message) { }
    public void Warning(string source, string message) { }
    public void Error(string source, string message) { }
}
