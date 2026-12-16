namespace FinalStation.Infrastructure;

/// <summary>Where the application keeps its own files (settings, database, backups, reports).</summary>
public sealed class AppPaths
{
    public const string RootEnvironmentVariable = "FINALSTATION_ROOT";

    public AppPaths(string root) => Root = root;

    public string Root { get; }

    public string Config => Path.Combine(Root, "Config");
    public string SettingsFile => Path.Combine(Config, "settings.json");
    public string SecurityFile => Path.Combine(Config, "security.json");
    public string DatabaseFolder => Path.Combine(Root, "Database");
    public string DatabaseFile => Path.Combine(DatabaseFolder, "scans.db");
    public string BackupFolder => Path.Combine(Root, "Backup");
    public string ReportsFolder => Path.Combine(Root, "Reports");

    /// <summary>The environment variable, else D:\ProductionData when drive D exists, else the Windows ProgramData folder.</summary>
    public static AppPaths Resolve()
    {
        var fromEnvironment = Environment.GetEnvironmentVariable(RootEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
            return new AppPaths(fromEnvironment);

        if (Directory.Exists(@"D:\"))
            return new AppPaths(@"D:\ProductionData");

        return new AppPaths(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "FinalStation"));
    }
}
