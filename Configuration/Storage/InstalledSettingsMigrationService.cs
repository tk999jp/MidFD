using System.Text.Json;
using Microsoft.Data.Sqlite;
using MidFD.Services;

namespace MidFD.Configuration.Storage;

public static class InstalledSettingsMigrationService
{
    public const string MarkerFileName = "installed-profile-migration.json";
    internal const string UserDataId = "installed_settings_migration_marker";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static InstalledSettingsMigrationResult EnsureInitialSettingsMigration(
        AppStoragePaths portablePaths,
        AppStoragePaths installedPaths)
    {
        string sourceDbPath = Path.GetFullPath(portablePaths.SettingsDbPath);
        string targetDbPath = Path.GetFullPath(installedPaths.SettingsDbPath);
        string markerPath = Path.Combine(Path.GetDirectoryName(targetDbPath) ?? installedPaths.ProfileRoot, MarkerFileName);
        string userDataDbPath = UserDataSqliteStore.GetProfileDatabasePath(targetDbPath);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(targetDbPath) ?? installedPaths.ProfileRoot);
            Directory.CreateDirectory(installedPaths.BackupDirectory);

            UserDataSqliteStore.LegacyImportResult import = ImportLegacyMarker(userDataDbPath, markerPath);
            if (import.State == UserDataSqliteStore.LegacyImportState.Failed)
                return new InstalledSettingsMigrationResult(sourceDbPath, targetDbPath, markerPath, "failed",
                    $"Existing migration marker was not imported: {import.Error}");

            if (!TryLoadMarker(userDataDbPath, out bool hasMarker, out _, out string? loadError))
                return new InstalledSettingsMigrationResult(sourceDbPath, targetDbPath, markerPath, "failed", loadError ?? "Migration marker database could not be read.");

            if (File.Exists(targetDbPath))
            {
                if (hasMarker)
                {
                    return new InstalledSettingsMigrationResult(sourceDbPath, targetDbPath, markerPath, "already_exists", "Installed settings migration marker already exists.");
                }

                return WriteMarker(markerPath, sourceDbPath, targetDbPath, "skipped", "Installed settings DB already exists.", userDataDbPath);
            }

            if (!File.Exists(sourceDbPath))
            {
                return WriteMarker(markerPath, sourceDbPath, targetDbPath, "skipped", "Portable settings DB does not exist.", userDataDbPath);
            }

            using var source = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = sourceDbPath,
                Mode = SqliteOpenMode.ReadOnly
            }.ToString());
            using var target = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = targetDbPath,
                Mode = SqliteOpenMode.ReadWriteCreate
            }.ToString());

            source.Open();
            target.Open();
            source.BackupDatabase(target);

            return WriteMarker(markerPath, sourceDbPath, targetDbPath, "copied", "Portable settings DB copied to Installed profile.", userDataDbPath);
        }
        catch (Exception ex)
        {
            LogService.Warn($"Installed profile settings migration failed. Source={sourceDbPath} Target={targetDbPath} Error={ex.Message}");
            try
            {
                return WriteMarker(markerPath, sourceDbPath, targetDbPath, "failed", ex.Message, userDataDbPath);
            }
            catch
            {
                return new InstalledSettingsMigrationResult(sourceDbPath, targetDbPath, markerPath, "failed", ex.Message);
            }
        }
    }

    private static InstalledSettingsMigrationResult WriteMarker(
        string markerPath,
        string sourceDbPath,
        string targetDbPath,
        string result,
        string message,
        string userDataDbPath)
    {
        var marker = new InstalledSettingsMigrationMarker(
            SourceProfile: "portable",
            TargetProfile: "installed",
            SourceDbPath: sourceDbPath,
            TargetDbPath: targetDbPath,
            TimestampUtc: DateTime.UtcNow,
            Result: result,
            Message: message,
            Rollback: "Portable source DB is not moved or deleted; remove Installed profile DB to return to a fresh Installed profile.");

        if (!UserDataSqliteStore.TrySave(userDataDbPath, UserDataId, marker, JsonOptions, out string? error))
            throw new IOException($"Installed settings migration marker could not be saved: {error}");
        return new InstalledSettingsMigrationResult(sourceDbPath, targetDbPath, markerPath, result, message);
    }

    internal static UserDataSqliteStore.LegacyImportResult ImportLegacyMarker(string databasePath, string markerPath)
        => UserDataSqliteStore.ImportLegacy(databasePath, UserDataId, markerPath, JsonOptions,
            bytes => DeserializeLegacyMarker(bytes), DeserializeStoredMarker);

    private static InstalledSettingsMigrationMarker? DeserializeLegacyMarker(byte[] bytes)
    {
        string json = JsonResourceSafety.DecodeAndValidateJsonBytes(bytes);
        return DeserializeStoredMarker(json);
    }

    private static InstalledSettingsMigrationMarker? DeserializeStoredMarker(string json)
        => JsonSerializer.Deserialize<InstalledSettingsMigrationMarker>(json, JsonOptions)
            ?? throw new JsonException("Installed migration marker payload is empty.");

    internal static bool TryLoadMarker(string databasePath, out bool found,
        out InstalledSettingsMigrationMarker? marker, out string? error)
        => UserDataSqliteStore.TryLoad(databasePath, UserDataId, DeserializeStoredMarker,
            out found, out marker, out _, out error);

    internal static string GetUserDataDatabasePath(AppStoragePaths paths)
        => UserDataSqliteStore.GetProfileDatabasePath(paths.SettingsDbPath);

    public sealed record InstalledSettingsMigrationResult(
        string SourceDbPath,
        string TargetDbPath,
        string MarkerPath,
        string Result,
        string Message);

    public sealed record InstalledSettingsMigrationMarker(
        string SourceProfile,
        string TargetProfile,
        string SourceDbPath,
        string TargetDbPath,
        DateTime TimestampUtc,
        string Result,
        string Message,
        string Rollback);
}
