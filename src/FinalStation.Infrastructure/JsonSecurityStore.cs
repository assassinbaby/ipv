using System.Text.Json;
using FinalStation.Application;

namespace FinalStation.Infrastructure;

public sealed class JsonSecurityStore : ISecurityStore
{
    private readonly string _path;
    private readonly TimeProvider _clock;

    public JsonSecurityStore(string path, TimeProvider? clock = null)
    {
        _path = path;
        _clock = clock ?? TimeProvider.System;
    }

    /// <summary>Null when the file does not exist yet (the access service then creates it with placeholders). A damaged file is set aside and treated the same.</summary>
    public SecuritySettings? Load()
    {
        if (!File.Exists(_path))
            return null;

        try
        {
            return JsonSerializer.Deserialize<SecuritySettings>(File.ReadAllText(_path), JsonFile.Options);
        }
        catch (JsonException)
        {
            JsonFile.SetAside(_path, _clock.GetLocalNow().DateTime);
            return null;
        }
    }

    public void Save(SecuritySettings settings) => JsonFile.Write(_path, settings);
}
