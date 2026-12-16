namespace FinalStation.Application;

/// <summary>What the Settings page may show after a key was entered.</summary>
public enum AccessLevel
{
    None = 0,
    /// <summary>The normal key: the simple settings.</summary>
    Normal = 1,
    /// <summary>The developer key: everything.</summary>
    Developer = 2,
}

/// <summary>
/// The login file. Each secret can be written in plain text (Password, NormalKey, DeveloperKey) by hand-editing the file;
/// the application replaces it by its hash (…Hash) the next time it starts, so plain text does not stay in the file.
/// </summary>
public sealed class SecuritySettings
{
    public const string DefaultUserId = "HCI";

    /// <summary>Placeholders for a first start. They are replaced during commissioning.</summary>
    public const string PlaceholderPassword = "ChangeMe-Login";
    public const string PlaceholderNormalKey = "ChangeMe-Normal";
    public const string PlaceholderDeveloperKey = "ChangeMe-Developer";

    /// <summary>Off while developing; switched on at commissioning.</summary>
    public bool LoginEnabled { get; set; }

    public string UserId { get; set; } = DefaultUserId;

    public string? Password { get; set; }
    public string? PasswordHash { get; set; }
    public string? NormalKey { get; set; }
    public string? NormalKeyHash { get; set; }
    public string? DeveloperKey { get; set; }
    public string? DeveloperKeyHash { get; set; }
}

public interface ISecurityStore
{
    /// <summary>The login file, or null if there is none yet.</summary>
    SecuritySettings? Load();

    void Save(SecuritySettings settings);
}

/// <summary>The one login (asked when the application starts) and the two Settings keys.</summary>
public sealed class AccessService
{
    public const int MinSecretLength = 4;

    private readonly ISecurityStore _store;
    private readonly object _gate = new();
    private readonly SecuritySettings _settings;

    public AccessService(ISecurityStore store)
    {
        _store = store;
        _settings = store.Load() ?? new SecuritySettings();

        var changed = false;
        changed |= Fix(_settings.Password, SecuritySettings.PlaceholderPassword, _settings.PasswordHash,
            h => _settings.PasswordHash = h, () => _settings.Password = null);
        changed |= Fix(_settings.NormalKey, SecuritySettings.PlaceholderNormalKey, _settings.NormalKeyHash,
            h => _settings.NormalKeyHash = h, () => _settings.NormalKey = null);
        changed |= Fix(_settings.DeveloperKey, SecuritySettings.PlaceholderDeveloperKey, _settings.DeveloperKeyHash,
            h => _settings.DeveloperKeyHash = h, () => _settings.DeveloperKey = null);
        if (string.IsNullOrWhiteSpace(_settings.UserId))
        {
            _settings.UserId = SecuritySettings.DefaultUserId;
            changed = true;
        }

        if (changed)
            _store.Save(_settings);
    }

    // Plain text in the file is hashed; a missing secret gets its placeholder so nobody is locked out.
    private static bool Fix(string? plain, string placeholder, string? hash, Action<string> setHash, Action clearPlain)
    {
        if (!string.IsNullOrEmpty(plain))
        {
            setHash(PasswordHasher.Hash(plain));
            clearPlain();
            return true;
        }

        if (string.IsNullOrEmpty(hash))
        {
            setHash(PasswordHasher.Hash(placeholder));
            return true;
        }

        return false;
    }

    public bool LoginEnabled
    {
        get { lock (_gate) return _settings.LoginEnabled; }
    }

    public string UserId
    {
        get { lock (_gate) return _settings.UserId; }
    }

    /// <summary>True when the user ID (any capitals) and the password are right.</summary>
    public bool TrySignIn(string? userId, string? password)
    {
        lock (_gate)
        {
            var idOk = string.Equals(userId?.Trim(), _settings.UserId, StringComparison.OrdinalIgnoreCase);
            var passwordOk = PasswordHasher.Verify(password, _settings.PasswordHash);
            return idOk && passwordOk;
        }
    }

    /// <summary>The developer key wins when both keys are the same.</summary>
    public AccessLevel Unlock(string? key)
    {
        lock (_gate)
        {
            if (PasswordHasher.Verify(key, _settings.DeveloperKeyHash)) return AccessLevel.Developer;
            if (PasswordHasher.Verify(key, _settings.NormalKeyHash)) return AccessLevel.Normal;
            return AccessLevel.None;
        }
    }

    public void SetLoginEnabled(bool enabled) => Update(s => s.LoginEnabled = enabled);

    public void SetPassword(string password) => Update(s => s.PasswordHash = HashChecked(password));

    public void SetNormalKey(string key) => Update(s => s.NormalKeyHash = HashChecked(key));

    public void SetDeveloperKey(string key) => Update(s => s.DeveloperKeyHash = HashChecked(key));

    private static string HashChecked(string secret)
    {
        if (secret is null || secret.Trim().Length < MinSecretLength)
            throw new ArgumentException($"Use at least {MinSecretLength} characters.");
        return PasswordHasher.Hash(secret);
    }

    private void Update(Action<SecuritySettings> change)
    {
        lock (_gate)
        {
            change(_settings);
            _store.Save(_settings);
        }
    }
}
