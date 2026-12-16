using Microsoft.Data.Sqlite;

namespace FinalStation.Infrastructure.Persistence;

/// <summary>
/// Makes a consistent copy of the database while the application is using it (SQLite "VACUUM INTO"),
/// and keeps only the newest <c>keep</c> copies.
/// </summary>
public sealed class SqliteBackupService
{
    private readonly string _databasePath;
    private readonly string _backupFolder;
    private readonly int _keep;

    public SqliteBackupService(string databasePath, string backupFolder, int keep = 30)
    {
        _databasePath = databasePath;
        _backupFolder = backupFolder;
        _keep = Math.Max(1, keep);
    }

    /// <summary>Returns the path of the new backup file.</summary>
    public async Task<string> BackupAsync(DateTime localNow, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(_backupFolder);

        var name = $"scans_{localNow:yyyy_MM_dd_HHmmss}.db";
        var finalPath = Path.Combine(_backupFolder, name);
        var tempPath = finalPath + ".tmp";
        if (File.Exists(tempPath))
            File.Delete(tempPath);

        await using (var connection = new SqliteConnection($"Data Source={_databasePath}"))
        {
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = $"VACUUM INTO '{tempPath.Replace("'", "''")}'";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        File.Move(tempPath, finalPath, overwrite: true);
        DeleteOldBackups();
        return finalPath;
    }

    private void DeleteOldBackups()
    {
        var old = Directory.EnumerateFiles(_backupFolder, "scans_*.db")
            .OrderByDescending(f => Path.GetFileName(f), StringComparer.Ordinal)
            .Skip(_keep);

        foreach (var file in old)
        {
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* try again next time */ }
        }
    }
}
