using FinalStation.Application;
using FinalStation.Infrastructure;

namespace FinalStation.Tests;

public class PasswordHasherTests
{
    [Fact]
    public void Right_secret_verifies_and_wrong_does_not()
    {
        var hash = PasswordHasher.Hash("secret-1");
        Assert.True(PasswordHasher.Verify("secret-1", hash));
        Assert.False(PasswordHasher.Verify("secret-2", hash));
        Assert.False(PasswordHasher.Verify("", hash));
        Assert.False(PasswordHasher.Verify(null, hash));
    }

    [Fact]
    public void The_same_secret_gives_different_hashes_and_the_hash_hides_it()
    {
        var a = PasswordHasher.Hash("secret-1");
        var b = PasswordHasher.Hash("secret-1");
        Assert.NotEqual(a, b);
        Assert.DoesNotContain("secret-1", a);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a hash")]
    [InlineData("pbkdf2-sha256$x$y$z")]
    [InlineData("pbkdf2-sha256$1000$!!!$???")]
    public void Garbage_never_verifies(string? stored) => Assert.False(PasswordHasher.Verify("anything", stored));
}

internal sealed class MemorySecurityStore : ISecurityStore
{
    public SecuritySettings? Stored { get; set; }
    public int Saves { get; private set; }
    public SecuritySettings? Load() => Stored;
    public void Save(SecuritySettings settings)
    {
        Stored = settings;
        Saves++;
    }
}

public class AccessServiceTests
{
    [Fact]
    public void First_start_creates_the_file_with_hashed_placeholders_and_login_off()
    {
        var store = new MemorySecurityStore();

        var access = new AccessService(store);

        Assert.False(access.LoginEnabled);
        Assert.Equal("HCI", access.UserId);
        Assert.NotNull(store.Stored);
        Assert.Null(store.Stored!.Password);
        Assert.True(access.TrySignIn("HCI", SecuritySettings.PlaceholderPassword));
        Assert.Equal(AccessLevel.Normal, access.Unlock(SecuritySettings.PlaceholderNormalKey));
        Assert.Equal(AccessLevel.Developer, access.Unlock(SecuritySettings.PlaceholderDeveloperKey));
    }

    [Fact]
    public void Plain_values_typed_into_the_file_are_hashed_and_removed()
    {
        var store = new MemorySecurityStore
        {
            Stored = new SecuritySettings { Password = "plant-pass", NormalKey = "1234", DeveloperKey = "dev-key-9", LoginEnabled = true },
        };

        var access = new AccessService(store);

        Assert.Null(store.Stored.Password);
        Assert.Null(store.Stored.NormalKey);
        Assert.Null(store.Stored.DeveloperKey);
        Assert.DoesNotContain("plant-pass", store.Stored.PasswordHash);
        Assert.True(access.LoginEnabled);
        Assert.True(access.TrySignIn("hci", "plant-pass"));
        Assert.Equal(AccessLevel.Normal, access.Unlock("1234"));
        Assert.Equal(AccessLevel.Developer, access.Unlock("dev-key-9"));
    }

    [Fact]
    public void Wrong_login_or_key_is_refused()
    {
        var access = new AccessService(new MemorySecurityStore
        {
            Stored = new SecuritySettings { Password = "plant-pass", NormalKey = "1234", DeveloperKey = "dev-key-9" },
        });

        Assert.False(access.TrySignIn("HCI", "wrong"));
        Assert.False(access.TrySignIn("someone", "plant-pass"));
        Assert.False(access.TrySignIn(null, null));
        Assert.Equal(AccessLevel.None, access.Unlock("nope"));
        Assert.Equal(AccessLevel.None, access.Unlock(null));
        Assert.Equal(AccessLevel.None, access.Unlock(""));
    }

    [Fact]
    public void Developer_key_wins_when_both_keys_are_the_same()
    {
        var access = new AccessService(new MemorySecurityStore
        {
            Stored = new SecuritySettings { Password = "p-pass", NormalKey = "same-key", DeveloperKey = "same-key" },
        });

        Assert.Equal(AccessLevel.Developer, access.Unlock("same-key"));
    }

    [Fact]
    public void Restart_keeps_the_hashes_and_does_not_rewrite_the_file()
    {
        var store = new MemorySecurityStore();
        _ = new AccessService(store);
        var saves = store.Saves;

        var again = new AccessService(store);

        Assert.Equal(saves, store.Saves);
        Assert.True(again.TrySignIn("HCI", SecuritySettings.PlaceholderPassword));
    }

    [Fact]
    public void Changing_secrets_saves_them_and_the_old_ones_stop_working()
    {
        var store = new MemorySecurityStore();
        var access = new AccessService(store);

        access.SetPassword("new-pass");
        access.SetNormalKey("new-normal");
        access.SetDeveloperKey("new-dev");
        access.SetLoginEnabled(true);

        Assert.True(access.TrySignIn("HCI", "new-pass"));
        Assert.False(access.TrySignIn("HCI", SecuritySettings.PlaceholderPassword));
        Assert.Equal(AccessLevel.Normal, access.Unlock("new-normal"));
        Assert.Equal(AccessLevel.Developer, access.Unlock("new-dev"));
        Assert.Equal(AccessLevel.None, access.Unlock(SecuritySettings.PlaceholderNormalKey));
        Assert.True(store.Stored!.LoginEnabled);
        Assert.True(new AccessService(store).TrySignIn("HCI", "new-pass"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("   ")]
    public void Too_short_secrets_are_refused(string secret)
    {
        var access = new AccessService(new MemorySecurityStore());
        Assert.Throws<ArgumentException>(() => access.SetNormalKey(secret));
    }
}

public sealed class JsonSecurityStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sec_" + Guid.NewGuid().ToString("N"));
    private string Path_ => Path.Combine(_dir, "Config", "security.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public void The_file_never_holds_plain_secrets_after_the_first_start()
    {
        var access = new AccessService(new JsonSecurityStore(Path_));
        access.SetPassword("very-secret");

        var text = File.ReadAllText(Path_);

        Assert.DoesNotContain("very-secret", text);
        Assert.DoesNotContain(SecuritySettings.PlaceholderPassword, text);
        Assert.Contains("PasswordHash", text, StringComparison.OrdinalIgnoreCase);
        Assert.True(new AccessService(new JsonSecurityStore(Path_)).TrySignIn("HCI", "very-secret"));
    }

    [Fact]
    public void A_hand_edited_plain_password_is_picked_up_and_hashed()
    {
        _ = new AccessService(new JsonSecurityStore(Path_));
        File.WriteAllText(Path_, "{ \"loginEnabled\": true, \"password\": \"typed-by-hand\" }");

        var access = new AccessService(new JsonSecurityStore(Path_));

        Assert.True(access.LoginEnabled);
        Assert.True(access.TrySignIn("HCI", "typed-by-hand"));
        Assert.DoesNotContain("typed-by-hand", File.ReadAllText(Path_));
    }

    [Fact]
    public void A_damaged_file_is_set_aside_and_placeholders_are_used()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path_)!);
        File.WriteAllText(Path_, "garbage{");

        var access = new AccessService(new JsonSecurityStore(Path_));

        Assert.True(access.TrySignIn("HCI", SecuritySettings.PlaceholderPassword));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(Path_)!, "security.json.bad-*"));
    }
}