using System.Text;
using FinalStation.Application;

namespace FinalStation.Infrastructure;

/// <summary>Turns a byte stream from the scanner into scans (line cutting). Double reads are filtered later, in one place, by DuplicateScanFilter.</summary>
public static class ScanStreamReader
{
    /// <summary>Reads until the stream ends (returns) or the token is cancelled (throws).</summary>
    public static async Task ReadAsync(Stream stream, Action<string> onScan, CancellationToken ct)
    {
        var decoder = Encoding.UTF8.GetDecoder(); // keeps multi-byte characters intact across packets
        var lines = new ScanLineBuffer();
        var bytes = new byte[1024];
        var chars = new char[Encoding.UTF8.GetMaxCharCount(bytes.Length)];

        while (true)
        {
            var read = await stream.ReadAsync(bytes, ct);
            if (read == 0)
                return;

            var charCount = decoder.GetChars(bytes, 0, read, chars, 0);
            foreach (var scan in lines.Append(chars.AsSpan(0, charCount)))
                onScan(scan);
        }
    }
}