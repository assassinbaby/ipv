using System.Text.Json;
using System.Text.Json.Serialization;

namespace FinalStation.Infrastructure;

/// <summary>Reading and writing the small JSON files. Writing is safe against a power cut: a temporary file is written first, then moved over the old one.</summary>
internal static class JsonFile
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static void Write<T>(string path, T value)
    {
        var folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder))
            Directory.CreateDirectory(folder);

        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, Options));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Moves a damaged file aside (so it can be looked at) and returns the new name.</summary>
    public static string SetAside(string path, DateTime now)
    {
        var aside = $"{path}.bad-{now:yyyyMMdd-HHmmss}";
        File.Move(path, aside, overwrite: true);
        return aside;
    }
}
