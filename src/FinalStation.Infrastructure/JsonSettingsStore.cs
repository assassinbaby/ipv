using System.Text.Json;
using FinalStation.Application;

namespace FinalStation.Infrastructure;

public sealed class JsonSettingsStore : ISettingsStore
{
    private readonly string _path;
    private readonly TimeProvider _clock;

    public JsonSettingsStore(string path, TimeProvider? clock = null)
    {
        _path = path;
        _clock = clock ?? TimeProvider.System;
    }

    public SettingsLoadResult Load()
    {
        if (!File.Exists(_path))
            return new SettingsLoadResult(new AppSettings());

        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path), JsonFile.Options);
            return new SettingsLoadResult(settings ?? new AppSettings());
        }
        catch (JsonException)
        {
            var aside = JsonFile.SetAside(_path, _clock.GetLocalNow().DateTime);
            return new SettingsLoadResult(
                new AppSettings(), $"The settings file was damaged and was kept as {Path.GetFileName(aside)}. Defaults are used.");
        }
    }

    public void Save(AppSettings settings) => JsonFile.Write(_path, settings);
}
