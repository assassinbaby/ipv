namespace FinalStation.Application;

/// <summary>The station data cannot be read (folder missing, locked or unreadable). The scan is NOT judged or saved in that case.</summary>
public sealed class DataSourceUnavailableException : Exception
{
    public DataSourceUnavailableException(string message) : base(message) { }

    public DataSourceUnavailableException(string message, Exception innerException) : base(message, innerException) { }
}
