using System.IO.Ports;
using FinalStation.Application;

namespace FinalStation.Infrastructure;

/// <summary>The COM ports Windows currently knows (a USB scanner appears while it is plugged in).</summary>
public sealed class SystemSerialPortCatalog : ISerialPortCatalog
{
    public IReadOnlyList<string> GetPortNames()
    {
        try
        {
            // COM9 before COM10.
            return SerialPort.GetPortNames()
                .OrderBy(n => n.Length)
                .ThenBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (Exception)
        {
            return Array.Empty<string>();
        }
    }
}
