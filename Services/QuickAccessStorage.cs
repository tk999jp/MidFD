using System.Text.Json;
using MidFD.Configuration.Storage;
using MidFD.Models;

namespace MidFD.Services;

public static class QuickAccessStorage
{
    private static readonly string QuickAccessFilePath;
    private static readonly string DatabasePath;
    internal const string UserDataId = "quick_access";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    static QuickAccessStorage()
    {
        string exeDir = AppDomain.CurrentDomain.BaseDirectory;
        QuickAccessFilePath = Path.Combine(exeDir, "quickaccess.json");
        DatabasePath = UserDataSqliteStore.GetSharedDatabasePath(AppContext.BaseDirectory);
    }

    public static bool Exists()
    {
        if (Exists(QuickAccessFilePath)) return true;
        return !UserDataSqliteStore.TryHasEntry(DatabasePath, UserDataId, out bool exists, out _) || exists;
    }

    internal static bool Exists(string filePath)
    {
        try
        {
            using FileStream _ = File.Open(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return true;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        catch { return true; }
    }

    public static QuickAccessStore Load()
    {
        UserDataSqliteStore.LegacyImportResult import = ImportLegacyToDatabase(DatabasePath, QuickAccessFilePath);
        if (!UserDataSqliteStore.TryLoad(DatabasePath, UserDataId, DeserializeStored,
                out bool found, out QuickAccessStore? store, out _, out string? error))
        {
            LogService.Error($"Failed to load quick access from '{DatabasePath}'. {error}");
            if (UserDataSqliteStore.TryHasEntry(DatabasePath, UserDataId, out bool rowExists, out _) && rowExists)
                return new QuickAccessStore { LoadFailed = true };
            return LoadLegacyAsReadOnlyFallback();
        }
        if (found) return store!;
        if (import.State == UserDataSqliteStore.LegacyImportState.Failed) return LoadLegacyAsReadOnlyFallback();
        return new QuickAccessStore();
    }

    internal static QuickAccessStore Load(string filePath)
    {
        try
        {
            string json = JsonResourceSafety.ReadValidatedJsonFile(filePath, FileShare.ReadWrite | FileShare.Delete);
            var store = JsonSerializer.Deserialize<QuickAccessStore>(json, JsonOptions);
            if (store == null) throw new JsonException("Quick access payload is empty.");
            return QuickAccessService.SanitizeStore(store);
        }
        catch (FileNotFoundException) { return new QuickAccessStore(); }
        catch (DirectoryNotFoundException) { return new QuickAccessStore(); }
        catch (Exception ex)
        {
            LogService.Error("Failed to load quickaccess.json.", ex);
            return new QuickAccessStore { LoadFailed = true };
        }
    }

    public static bool Save(QuickAccessStore store)
    {
        if (store.LoadFailed)
        {
            LogService.Warn("Refusing to overwrite quick access after a load or import failure.");
            return false;
        }
        QuickAccessStore sanitized = QuickAccessService.SanitizeStore(store);
        return UserDataSqliteStore.TrySave(DatabasePath, UserDataId, sanitized, JsonOptions, out _);
    }

    internal static string GetLegacyFilePath() => QuickAccessFilePath;

    internal static UserDataSqliteStore.LegacyImportResult ImportLegacyToDatabase(string databasePath, string legacyPath)
        => UserDataSqliteStore.ImportLegacy(databasePath, UserDataId, legacyPath, JsonOptions,
            DeserializeLegacy, DeserializeStored);

    private static QuickAccessStore? DeserializeLegacy(byte[] bytes)
    {
        string json = JsonResourceSafety.DecodeAndValidateJsonBytes(bytes);
        QuickAccessStore store = JsonSerializer.Deserialize<QuickAccessStore>(json, JsonOptions)
            ?? throw new JsonException("Quick access payload is empty.");
        QuickAccessStore sanitized = QuickAccessService.SanitizeStore(store);
        if (sanitized.LoadFailed) throw new InvalidDataException("Quick access payload could not be normalized.");
        return sanitized;
    }

    private static QuickAccessStore? DeserializeStored(string json)
    {
        QuickAccessStore store = JsonSerializer.Deserialize<QuickAccessStore>(json, JsonOptions)
            ?? throw new JsonException("Quick access payload is empty.");
        QuickAccessStore sanitized = QuickAccessService.SanitizeStore(store);
        if (sanitized.LoadFailed) throw new InvalidDataException("Quick access database payload could not be normalized.");
        return sanitized;
    }

    private static QuickAccessStore LoadLegacyAsReadOnlyFallback()
    {
        QuickAccessStore fallback = Load(QuickAccessFilePath);
        fallback.LoadFailed = true;
        return fallback;
    }

    internal static bool Save(QuickAccessStore store, string filePath)
    {
        if (store.LoadFailed)
        {
            LogService.Warn("Refusing to overwrite quickaccess.json after a load failure.");
            return false;
        }

        try
        {
            JsonResourceSafety.WriteJsonAtomically(filePath, stream => JsonSerializer.Serialize(stream, store, JsonOptions));
            return true;
        }
        catch (Exception ex)
        {
            LogService.Error($"Failed to save quickaccess.json to '{filePath}'.", ex);
            return false;
        }
    }
}
