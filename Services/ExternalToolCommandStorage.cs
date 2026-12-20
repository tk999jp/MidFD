using System;
using System.IO;
using System.Text.Json;
using MidFD.Configuration.Storage;
using MidFD.Models;

namespace MidFD.Services;

/// <summary>
/// 外部ツール定義の読み込みと保存を担うサービス。
/// </summary>
public static class ExternalToolCommandStorage
{
    private static readonly string FilePath;
    private static readonly string DatabasePath;
    internal const string UserDataId = "external_tool_commands";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    static ExternalToolCommandStorage()
    {
        // ポータブル運用のため実行ディレクトリに配置
        string exeDir = AppContext.BaseDirectory;
        FilePath = Path.Combine(exeDir, "external_tools.json");
        DatabasePath = UserDataSqliteStore.GetSharedDatabasePath(AppContext.BaseDirectory);
    }

    public static ExternalToolCommandStore Load()
    {
        UserDataSqliteStore.LegacyImportResult import = ImportLegacyToDatabase(DatabasePath, FilePath);
        if (!UserDataSqliteStore.TryLoad(DatabasePath, UserDataId, DeserializeStored,
                out bool found, out ExternalToolCommandStore? store, out _, out string? error))
        {
            LogService.Error($"Failed to load external tool definitions from '{DatabasePath}'. {error}");
            if (UserDataSqliteStore.TryHasEntry(DatabasePath, UserDataId, out bool rowExists, out _) && rowExists)
                return new ExternalToolCommandStore { LoadFailed = true };
            return LoadLegacyAsReadOnlyFallback();
        }
        if (found) return store!;
        if (import.State == UserDataSqliteStore.LegacyImportState.Failed) return LoadLegacyAsReadOnlyFallback();
        return new ExternalToolCommandStore();
    }

    internal static ExternalToolCommandStore Load(string filePath)
    {
        try
        {
            string json = JsonResourceSafety.ReadValidatedJsonFile(filePath, FileShare.ReadWrite | FileShare.Delete);
            var store = JsonSerializer.Deserialize<ExternalToolCommandStore>(json, JsonOptions);
            if (store == null || store.SchemaVersion != 1) throw new InvalidDataException("Unsupported external tool definitions schema.");
            return store;
        }
        catch (FileNotFoundException) { return new ExternalToolCommandStore(); }
        catch (DirectoryNotFoundException) { return new ExternalToolCommandStore(); }
        catch (Exception ex)
        {
            LogService.Error("Failed to load external_tools.json.", ex);
            return new ExternalToolCommandStore { LoadFailed = true };
        }
    }

    public static bool Save(ExternalToolCommandStore store)
    {
        if (store.LoadFailed || store.SchemaVersion != 1)
        {
            LogService.Warn("Refusing to overwrite external tool definitions after a load or schema failure.");
            return false;
        }
        return UserDataSqliteStore.TrySave(DatabasePath, UserDataId, store, JsonOptions, out _);
    }

    internal static UserDataSqliteStore.LegacyImportResult ImportLegacyToDatabase(string databasePath, string legacyPath)
        => UserDataSqliteStore.ImportLegacy(databasePath, UserDataId, legacyPath, JsonOptions,
            DeserializeLegacy, DeserializeStored);

    private static ExternalToolCommandStore? DeserializeLegacy(byte[] bytes)
    {
        string json = JsonResourceSafety.DecodeAndValidateJsonBytes(bytes);
        return DeserializeStored(json);
    }

    private static ExternalToolCommandStore? DeserializeStored(string json)
    {
        ExternalToolCommandStore store = JsonSerializer.Deserialize<ExternalToolCommandStore>(json, JsonOptions)
            ?? throw new JsonException("External tool definitions payload is empty.");
        if (store.SchemaVersion != 1) throw new InvalidDataException("Unsupported external tool definitions schema.");
        return store;
    }

    private static ExternalToolCommandStore LoadLegacyAsReadOnlyFallback()
    {
        ExternalToolCommandStore fallback = Load(FilePath);
        fallback.LoadFailed = true;
        return fallback;
    }

    internal static bool Save(ExternalToolCommandStore store, string filePath)
    {
        if (store.LoadFailed)
        {
            LogService.Warn("Refusing to overwrite external_tools.json after a load failure.");
            return false;
        }

        try
        {
            JsonResourceSafety.WriteJsonAtomically(filePath, stream => JsonSerializer.Serialize(stream, store, JsonOptions));
            return true;
        }
        catch (Exception ex)
        {
            LogService.Error($"Failed to save external tool definitions to '{filePath}'.", ex);
            return false;
        }
    }

    public static string GetFilePath() => FilePath;
    internal static string GetLegacyFilePath() => FilePath;
}
