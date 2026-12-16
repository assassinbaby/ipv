namespace FinalStation.Domain;

/// <summary>
/// Normalization applied to scanner input before it is looked up or saved. Only the ends are trimmed
/// (whitespace, control characters such as CR/LF, a stray BOM); the inside of the value is never altered,
/// and matching stays exact and case-sensitive.
/// </summary>
public static class PartNumber
{
    public static string Normalize(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
            return string.Empty;

        var span = raw.AsSpan();
        var start = 0;
        var end = span.Length;

        while (start < end && IsPadding(span[start])) start++;
        while (end > start && IsPadding(span[end - 1])) end--;

        return span[start..end].ToString();
    }

    private static bool IsPadding(char c) => char.IsWhiteSpace(c) || char.IsControl(c) || c == '﻿';
}
