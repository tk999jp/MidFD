using System.Text.Json;
using MidFD.Configuration.Storage;
using MidFD.Services;

namespace MidFD.Configuration;

public static class AuthorToolsStateStore
{
    private const string StateFileName = "author-tools.json";
    internal const string UserDataId = "author_tools_state";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static string CurrentStatePath => GetStatePath(SettingsManager.CurrentSettingsDbPath);

    public static bool Load(out bool enabled, out string? errorMessage)
    {
        string path = CurrentStatePath;
        string databasePath = UserDataSqliteStore.GetProfileDatabasePath(SettingsManager.CurrentSettingsDbPath);
        UserDataSqliteStore.LegacyImportResult import = ImportLegacyToDatabase(databasePath, path);
        if (!UserDataSqliteStore.TryLoad(databasePath, UserDataId, DeserializeStored,
                out bool found, out AuthorToolsState? state, out _, out string? databaseError))
        {
            if (UserDataSqliteStore.TryHasEntry(databasePath, UserDataId, out bool rowExists, out _) && rowExists)
            {
                enabled = false;
                errorMessage = databaseError;
                return false;
            }
            if (LoadFromPath(path, out enabled, out string? legacyError))
            {
                errorMessage = databaseError ?? legacyError ?? "作者状態は旧JSONから読み込みました。SQLite保存は停止しています。";
                return true;
            }
            enabled = false;
            errorMessage = databaseError ?? legacyError;
            return false;
        }
        if (found)
        {
            enabled = state!.Enabled;
            errorMessage = null;
            return true;
        }
        if (import.State == UserDataSqliteStore.LegacyImportState.Failed)
        {
            if (LoadFromPath(path, out enabled, out string? legacyError))
            {
                errorMessage = import.Error ?? legacyError ?? "作者状態のSQLite移行が完了していません。";
                return true;
            }
            enabled = false;
            errorMessage = import.Error ?? legacyError;
            return false;
        }
        enabled = false;
        errorMessage = null;
        return true;
    }

    public static bool TrySave(bool enabled, out string? errorMessage)
    {
        string databasePath = UserDataSqliteStore.GetProfileDatabasePath(SettingsManager.CurrentSettingsDbPath);
        UserDataSqliteStore.LegacyImportResult import = ImportLegacyToDatabase(databasePath, CurrentStatePath);
        if (import.State == UserDataSqliteStore.LegacyImportState.Failed)
        {
            errorMessage = import.Error;
            return false;
        }
        if (!UserDataSqliteStore.TryLoad(databasePath, UserDataId, DeserializeStored,
                out bool found, out _, out _, out errorMessage))
            return false;
        if (!found && File.Exists(CurrentStatePath))
        {
            errorMessage = "作者状態の旧JSONを取り込めなかったため、保存を停止しました。";
            return false;
        }
        if (!UserDataSqliteStore.TrySave(databasePath, UserDataId, new AuthorToolsState(enabled), JsonOptions, out errorMessage))
            return false;
        return true;
    }

    internal static UserDataSqliteStore.LegacyImportResult ImportLegacyToDatabase(string databasePath, string legacyPath)
        => UserDataSqliteStore.ImportLegacy(databasePath, UserDataId, legacyPath, JsonOptions,
            DeserializeLegacy, DeserializeStored);

    private static AuthorToolsState? DeserializeLegacy(byte[] bytes)
    {
        string json = JsonResourceSafety.DecodeAndValidateJsonBytes(bytes);
        return DeserializeStored(json);
    }

    private static AuthorToolsState? DeserializeStored(string json)
        => JsonSerializer.Deserialize<AuthorToolsState>(json, JsonOptions)
            ?? throw new JsonException("Author-tools state payload is empty.");

    internal static string GetStatePath(string settingsDbPath)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(settingsDbPath)) ?? AppContext.BaseDirectory;
        return Path.Combine(directory, StateFileName);
    }

    internal static bool LoadFromPath(string path, out bool enabled, out string? errorMessage)
    {
        enabled = false;
        errorMessage = null;
        try
        {
            if (!File.Exists(path))
            {
                return true;
            }

            AuthorToolsState? state = JsonSerializer.Deserialize<AuthorToolsState>(File.ReadAllText(path), JsonOptions);
            if (state == null)
            {
                errorMessage = "作者状態ファイルが空です。";
                return false;
            }

            enabled = state.Enabled;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    internal static bool TrySaveToPath(string path, bool enabled, out string? errorMessage)
    {
        errorMessage = null;
        string? temporaryPath = null;
        try
        {
            string? directory = Path.GetDirectoryName(path);
            if (string.IsNullOrWhiteSpace(directory))
            {
                errorMessage = "作者状態保存先が不正です。";
                return false;
            }

            Directory.CreateDirectory(directory);
            temporaryPath = path + ".tmp-" + Guid.NewGuid().ToString("N");
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(new AuthorToolsState(enabled), JsonOptions));
            if (File.Exists(path))
            {
                File.Replace(temporaryPath, path, null);
                temporaryPath = null;
            }
            else
            {
                File.Move(temporaryPath, path);
                temporaryPath = null;
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            errorMessage = ex.Message;
            return false;
        }
        finally
        {
            if (temporaryPath != null)
            {
                try { File.Delete(temporaryPath); } catch { }
            }
        }
    }

    private sealed record AuthorToolsState(bool Enabled);
}
