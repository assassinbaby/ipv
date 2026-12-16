using System.Text;
using FinalStation.Domain;

namespace FinalStation.Application;

/// <summary>
/// Cuts the text stream from the scanner into single scans. A scan ends at CR or LF (so CR+LF, CR and LF
/// terminators all work); empty lines are dropped and every scan is trimmed like a typed one.
/// Text that arrives in several pieces is joined correctly.
/// </summary>
public sealed class ScanLineBuffer
{
    // A scanner never sends this much without a terminator; anything longer is noise and is discarded.
    private const int MaxLength = 4096;

    private readonly StringBuilder _pending = new();
    private bool _overflowed;

    public IReadOnlyList<string> Append(ReadOnlySpan<char> chunk)
    {
        var scans = new List<string>();

        foreach (var c in chunk)
        {
            if (c is '\r' or '\n')
            {
                var scan = _overflowed ? string.Empty : PartNumber.Normalize(_pending.ToString());
                _pending.Clear();
                _overflowed = false;
                if (scan.Length > 0)
                    scans.Add(scan);
            }
            else if (_pending.Length < MaxLength)
            {
                _pending.Append(c);
            }
            else
            {
                // Too long to be a scan: drop it, including the rest of this line.
                _overflowed = true;
                _pending.Clear();
            }
        }

        return scans;
    }

    /// <summary>Forget a half-received scan (after the connection was lost).</summary>
    public void Clear()
    {
        _pending.Clear();
        _overflowed = false;
    }
}
