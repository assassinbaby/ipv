namespace FinalStation.Application;

public sealed record SettingsLoadResult(AppSettings Settings, string? Warning = null);

/// <summary>Reads and writes the settings file. Implemented in Infrastructure.</summary>
public interface ISettingsStore
{
    /// <summary>Settings from the file. A missing file gives the defaults. A damaged file is set aside and gives the defaults with a warning.</summary>
    SettingsLoadResult Load();

    void Save(AppSettings settings);
}

public sealed class SettingsValidationException : Exception
{
    public SettingsValidationException(IReadOnlyList<string> errors) : base(string.Join(" ", errors)) => Errors = errors;

    public IReadOnlyList<string> Errors { get; }
}

/// <summary>Current settings plus a notice when they were changed and saved.</summary>
public interface IObservableSettings : IAppSettingsProvider
{
    event EventHandler? Changed;
}

/// <summary>The current settings. Changes are checked, saved and announced.</summary>
public sealed class SettingsService : IObservableSettings
{
    private readonly ISettingsStore _store;
    private AppSettings _current;

    public SettingsService(ISettingsStore store)
    {
        _store = store;

        var loaded = store.Load();
        var warning = loaded.Warning;
        var settings = SettingsValidator.Normalize(loaded.Settings);
        if (SettingsValidator.Validate(settings).Count > 0)
        {
            settings = new AppSettings();
            warning = (warning is null ? string.Empty : warning + " ") + "The saved settings were not valid, so the defaults are used.";
        }

        _current = settings;
        LoadWarning = warning;
    }

    public AppSettings Current => Volatile.Read(ref _current);

    /// <summary>Something went wrong while loading (shown to the admin), or null.</summary>
    public string? LoadWarning { get; }

    public event EventHandler? Changed;

    /// <exception cref="SettingsValidationException">Nothing is saved when the settings are not valid.</exception>
    public void Update(AppSettings settings)
    {
        var normalized = SettingsValidator.Normalize(settings);
        var errors = SettingsValidator.Validate(normalized);
        if (errors.Count > 0)
            throw new SettingsValidationException(errors);

        _store.Save(normalized);
        Volatile.Write(ref _current, normalized);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
