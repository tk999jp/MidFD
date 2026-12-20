using System.Text.Json;
using System.Runtime.InteropServices;
using System.Text;
using MidFD.Configuration;

namespace MidFD;

internal enum ImageViewerSettingsLoadState
{
    Loaded,
    Missing,
    Failed
}

internal sealed record ImageViewerSettingsLoadResult(
    ImageViewerSettingsLoadState State,
    ImageViewerSettings Settings,
    string? Error)
{
    internal static ImageViewerSettingsLoadResult Loaded(ImageViewerSettings settings)
        => new(ImageViewerSettingsLoadState.Loaded, settings, null);

    internal static ImageViewerSettingsLoadResult Missing()
        => new(ImageViewerSettingsLoadState.Missing, new ImageViewerSettings(), null);

    internal static ImageViewerSettingsLoadResult Failed(ImageViewerSettings settings, string error)
        => new(ImageViewerSettingsLoadState.Failed, settings, error);
}

internal static class ImageViewerSettingsLoader
{
    private static readonly UTF8Encoding StrictUtf8Encoding = new(false, true);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    internal static ImageViewerSettings LoadStandalone()
        => LoadStandaloneWithStatus().Settings;

    internal static ImageViewerSettingsLoadResult LoadStandaloneWithStatus()
        => LoadFromDatabaseWithStatus(ResolveSettingsDatabasePath());

    internal static string GetStandalonePlayerSettingsPath()
        => Path.Combine(Path.GetDirectoryName(ResolveSettingsDatabasePath())!, "midplayer.settings.json");

    internal static ImageViewerSettings LoadFromDatabase(string databasePath)
        => LoadFromDatabaseWithStatus(databasePath).Settings;

    internal static ImageViewerSettingsLoadResult LoadFromDatabaseWithStatus(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        try
        {
            using FileStream _ = File.Open(databasePath, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
        }
        catch (FileNotFoundException)
        {
            return ImageViewerSettingsLoadResult.Missing();
        }
        catch (DirectoryNotFoundException)
        {
            return ImageViewerSettingsLoadResult.Missing();
        }
        catch (Exception ex)
        {
            return LogReadFailure(databasePath, ex);
        }

        try
        {
            if (!TryReadSettingsPayload(databasePath, out string payload))
                return ImageViewerSettingsLoadResult.Missing();

            using JsonDocument document = JsonDocument.Parse(payload);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("The settings payload root is not an object.");
            JsonElement preview = FindProperty(document.RootElement, "Preview");
            if (preview.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("The settings payload does not contain a valid Preview object.");

            var settings = new ImageViewerSettings
            {
                InitialFitLimitWidth = ReadInt(preview, "InitialFitLimitWidth", 1920),
                InitialFitLimitHeight = ReadInt(preview, "InitialFitLimitHeight", 1080),
                VideoSkipSeconds = ReadInt(preview, "VideoSkipSeconds", 0),
                VideoSeekStepSeconds = ReadInt(preview, "VideoSeekStepSeconds", 10),
                VideoPlaybackBackend = VideoPlaybackBackendKind.Normalize(ReadString(preview, "VideoPlaybackBackend")),
                VideoPlaybackVolumePercent = ReadInt(preview, "VideoPlaybackVolumePercent", 100)
            };

            string? invalidProperty = FindInvalidPreviewProperty(preview);
            if (invalidProperty is not null)
                return LogReadFailure(databasePath,
                    new InvalidDataException($"The Preview.{invalidProperty} setting has an invalid value type."), settings);

            JsonElement susiePlugins = FindProperty(preview, "SusiePlugins");
            if (susiePlugins.ValueKind == JsonValueKind.Object)
            {
                settings.SusiePlugins = susiePlugins.Deserialize<SusiePluginSettings>(JsonOptions) ?? new SusiePluginSettings();
                settings.SusiePlugins.Normalize();
            }
            else if (susiePlugins.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null))
                return LogReadFailure(databasePath,
                    new InvalidDataException("The Preview.SusiePlugins setting has an invalid value type."), settings);

            return ImageViewerSettingsLoadResult.Loaded(settings);
        }
        catch (Exception ex)
        {
            return LogReadFailure(databasePath, ex);
        }
    }

    private static string? FindInvalidPreviewProperty(JsonElement preview)
    {
        string[] integerProperties =
        [
            "InitialFitLimitWidth", "InitialFitLimitHeight", "VideoSkipSeconds",
            "VideoSeekStepSeconds", "VideoPlaybackVolumePercent"
        ];
        foreach (string name in integerProperties)
        {
            JsonElement value = FindProperty(preview, name);
            if (value.ValueKind != JsonValueKind.Undefined
                && (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out _)))
                return name;
        }

        JsonElement backend = FindProperty(preview, "VideoPlaybackBackend");
        if (backend.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null or JsonValueKind.String))
            return "VideoPlaybackBackend";
        return null;
    }

    private static ImageViewerSettingsLoadResult LogReadFailure(string databasePath, Exception exception,
        ImageViewerSettings? fallback = null)
    {
        Services.LogService.Warn($"[MidPlayer Settings] Unable to read the active MidFD settings database '{databasePath}': {exception.GetType().Name}: {exception.Message}");
        return ImageViewerSettingsLoadResult.Failed(fallback ?? new ImageViewerSettings(), exception.Message);
    }

    private static string ResolveSettingsDatabasePath()
    {
        string profile = Environment.GetEnvironmentVariable("MIDFD_STORAGE_PROFILE") ?? string.Empty;
        if (profile.Length == 0)
        {
            string bootstrapPath = Path.Combine(AppContext.BaseDirectory, "storage-profile.json");
            if (File.Exists(bootstrapPath))
            {
                try
                {
                    using JsonDocument document = JsonDocument.Parse(File.ReadAllText(bootstrapPath));
                    profile = ReadString(document.RootElement, "profile") ?? string.Empty;
                }
                catch { }
            }
        }

        string root = string.Equals(profile, "installed", StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MidFD")
            : AppContext.BaseDirectory;
        return Path.Combine(root, "Data", "Settings", "settings.db");
    }

    private static JsonElement FindProperty(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object) return default;
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) return property.Value;
        }
        return default;
    }

    private static int ReadInt(JsonElement element, string name, int fallback)
    {
        JsonElement value = FindProperty(element, name);
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) ? number : fallback;
    }

    private static string? ReadString(JsonElement element, string name)
    {
        JsonElement value = FindProperty(element, name);
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static bool TryReadSettingsPayload(string databasePath, out string payload)
    {
        payload = string.Empty;
        IntPtr database = IntPtr.Zero;
        IntPtr statement = IntPtr.Zero;
        try
        {
            int result = sqlite3_open_v2(Utf8Z(databasePath), out database, SqliteOpenReadOnly, IntPtr.Zero);
            if (result != SqliteOk) throw new IOException($"SQLite open failed ({result}): {GetSqliteError(database)}");
            result = sqlite3_prepare_v2(database, Utf8Z("SELECT payload_json FROM settings_state WHERE id = 1"), -1, out statement, IntPtr.Zero);
            if (result != SqliteOk) throw new IOException($"SQLite query preparation failed ({result}): {GetSqliteError(database)}");
            result = sqlite3_step(statement);
            if (result == SqliteDone) return false;
            if (result != SqliteRow) throw new IOException($"SQLite query failed ({result}): {GetSqliteError(database)}");
            IntPtr text = sqlite3_column_text(statement, 0);
            int byteLength = sqlite3_column_bytes(statement, 0);
            if (text == IntPtr.Zero || byteLength <= 0)
                throw new InvalidDataException("The settings database contains an empty Preview payload.");
            byte[] bytes = new byte[byteLength];
            Marshal.Copy(text, bytes, 0, byteLength);
            try { payload = StrictUtf8Encoding.GetString(bytes); }
            catch (DecoderFallbackException ex) { throw new InvalidDataException("The settings payload is not valid UTF-8.", ex); }
            return true;
        }
        finally
        {
            if (statement != IntPtr.Zero) sqlite3_finalize(statement);
            if (database != IntPtr.Zero) sqlite3_close_v2(database);
        }
    }

    private static byte[] Utf8Z(string value) => Encoding.UTF8.GetBytes(value + "\0");

    private static string GetSqliteError(IntPtr database)
    {
        if (database == IntPtr.Zero) return string.Empty;
        IntPtr message = sqlite3_errmsg(database);
        return message == IntPtr.Zero ? string.Empty : Marshal.PtrToStringUTF8(message) ?? string.Empty;
    }

    private const int SqliteOk = 0;
    private const int SqliteRow = 100;
    private const int SqliteDone = 101;
    private const int SqliteOpenReadOnly = 0x00000001;

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_open_v2(byte[] filename, out IntPtr database, int flags, IntPtr vfs);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_prepare_v2(IntPtr database, byte[] sql, int byteCount, out IntPtr statement, IntPtr tail);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_step(IntPtr statement);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_column_text(IntPtr statement, int column);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_column_bytes(IntPtr statement, int column);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_finalize(IntPtr statement);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close_v2(IntPtr database);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_errmsg(IntPtr database);
}
