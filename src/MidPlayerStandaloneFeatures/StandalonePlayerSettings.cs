using System.Text.Json;
using MidFD.StandaloneAudio.Dsp;
using MidFD.Configuration;
using MidFD.StandaloneMidi;

namespace MidFD.Standalone;

internal sealed record StandalonePlayerSettings
{
    public StandalonePlayerSettings() { }
    public int Version { get; init; } = 1;
    public int StandaloneSettingsOwnershipVersion { get; init; }
    public bool PlaylistOpen { get; init; }
    public bool SlideshowEnabled { get; init; }
    public int SlideshowIntervalSeconds { get; init; } = 5;
    public string? AudioDeviceId { get; init; }
    public bool AudioExclusiveMode { get; init; }
    public int AudioLatencyMilliseconds { get; init; } = 100;
    public int CommonVolumePercent { get; init; } = 80;
    public DspPipelineSettings DspSettings { get; init; } = new();
    public List<string> VisualizerModes { get; init; } = [StandaloneVisualizerIdentity.NeonSpectrum];
    public string? VisualizerCurrentMode { get; init; }
    public string VisualizerIntensity { get; init; } = "standard";
    internal static string NormalizeIntensity(string? value) =>
        value is "classic" or "dynamic" ? value : "standard";
    public string VisualizerCycleMode { get; init; } = StandaloneVisualizerIdentity.CycleFixed;
    public int VisualizerCycleIntervalSeconds { get; init; } = 15;
    public MidFD.StandaloneAudio.ReplayGainMode ReplayGainMode { get; init; }
    public bool AutoPlayOnOpen { get; init; } = true;
    public bool RestoreWindowBounds { get; init; }
    public int WindowX { get; init; }
    public int WindowY { get; init; }
    public int WindowWidth { get; init; } = 1000;
    public int WindowHeight { get; init; } = 600;
    public int StartupWindowWidth { get; init; } = 1000;
    public int StartupWindowHeight { get; init; } = 600;
    public bool RememberRecentFiles { get; init; }
    public bool RememberPlaybackPosition { get; init; }
    public List<string> RecentFiles { get; init; } = [];
    public Dictionary<string, double> PlaybackPositionsSeconds { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public bool CentralClickTogglesPlayback { get; init; } = true;
    public bool WheelChangesVolume { get; init; } = true;
    public bool DoubleClickTogglesFullscreen { get; init; } = true;
    public bool OverrideImageFitLimits { get; init; }
    public int ImageFitLimitWidth { get; init; } = 1920;
    public int ImageFitLimitHeight { get; init; } = 1080;
    public bool OverrideVideoSeekSettings { get; init; }
    public int VideoSeekStepSeconds { get; init; } = 10;
    public int VideoSkipSeconds { get; init; }
    public bool OpenVideosFullscreen { get; init; }
    public string? FrameSaveDirectory { get; init; }
    public string MidiOutputSelection { get; init; } = "system-default";
    public string MidiDisplayModeId { get; init; } = MidiDisplayModeIds.Keyboard;
    public List<string> SoundFontPaths { get; init; } = [];
    public List<SoundFontGainProfile> SoundFontGainProfiles { get; init; } = [];
    public List<string> SfzPaths { get; init; } = [];
    public MidiTextEncodingMode MidiTextEncoding { get; init; } = MidiTextEncodingMode.Automatic;
    public bool SusieOverrideEnabled { get; init; }
    public SusiePluginSettings SusiePlugins { get; init; } = new();
}

internal sealed class StandalonePlayerSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public string Path { get; }
    public StandalonePlayerSettings Current { get; private set; }
    public bool CanWrite { get; private set; }
    public string? ReadError { get; private set; }
    internal bool HasPersistedData { get; }
    internal bool RequiresInheritedViewerSettingsForOwnership
        => _hostedSave is null
            && CanWrite
            && HasPersistedData
            && Current.StandaloneSettingsOwnershipVersion < 1
            && (!Current.OverrideImageFitLimits
                || !Current.OverrideVideoSeekSettings
                || !Current.SusieOverrideEnabled);
    private readonly string? _databasePath;
    private readonly Action<StandalonePlayerSettings>? _hostedSave;
    private string? _lastHostedSerializedValue;

    private StandalonePlayerSettingsStore(string path, StandalonePlayerSettings current, bool canWrite, string? readError,
        Action<StandalonePlayerSettings>? hostedSave = null, string? databasePath = null,
        bool hasPersistedData = false)
    {
        Path = path;
        Current = current;
        CanWrite = canWrite;
        ReadError = readError;
        _hostedSave = hostedSave;
        _databasePath = databasePath;
        HasPersistedData = hasPersistedData;
        if (hostedSave is not null) _lastHostedSerializedValue = JsonSerializer.Serialize(current, JsonOptions);
    }

    public static StandalonePlayerSettingsStore Load()
        => Load(ImageViewerSettingsLoader.GetStandalonePlayerSettingsPath());

    internal static StandalonePlayerSettingsStore Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string databasePath = StandalonePlayerSettingsSqliteStore.GetDatabasePath(path);
        StandalonePlayerSettingsSqliteStore.LegacyImportResult import = StandalonePlayerSettingsSqliteStore.ImportLegacy(
            databasePath, path, bytes => JsonSerializer.Serialize(ParseAndNormalize(DecodeLegacyBytes(bytes)), JsonOptions),
            payload => TryParseStoredPayload(payload, out _));
        if (!StandalonePlayerSettingsSqliteStore.TryRead(databasePath, out string? payload, out bool found, out string? databaseError))
            return LoadLegacyAsReadOnlyFallback(path, databasePath, databaseError);
        if (found)
        {
            try
            {
                StandalonePlayerSettings settings = ParseAndNormalize(payload!);
                return new StandalonePlayerSettingsStore(path, settings, true, null, databasePath: databasePath,
                    hasPersistedData: true);
            }
            catch (Exception ex) when (IsSettingsReadException(ex))
            {
                return new StandalonePlayerSettingsStore(path, new(), false, ex.Message, databasePath: databasePath,
                    hasPersistedData: true);
            }
        }
        if (import.State == StandalonePlayerSettingsSqliteStore.LegacyImportState.Failed)
            return LoadLegacyAsReadOnlyFallback(path, databasePath, import.Error);
        return new StandalonePlayerSettingsStore(path, new() { StandaloneSettingsOwnershipVersion = 1 }, true, null,
            databasePath: databasePath);
    }

    internal static StandalonePlayerSettingsStore CreateHosted(JsonElement? payload,
        Action<StandalonePlayerSettings> save)
    {
        ArgumentNullException.ThrowIfNull(save);
        if (payload is not { ValueKind: JsonValueKind.Object } element)
            return new StandalonePlayerSettingsStore("MidFD SQLite settings",
                new() { StandaloneSettingsOwnershipVersion = 1 }, true, null, save);
        try
        {
            StandalonePlayerSettings settings = element.Deserialize<StandalonePlayerSettings>(JsonOptions)
                ?? throw new InvalidDataException("MidPlayerPlayback設定が空です。");
            if (settings.Version != 1) throw new InvalidDataException($"未対応の設定versionです: {settings.Version}");
            return new StandalonePlayerSettingsStore("MidFD SQLite settings",
                Normalize(settings with { StandaloneSettingsOwnershipVersion = 1 }), true, null, save);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or NotSupportedException)
        {
            return new StandalonePlayerSettingsStore("MidFD SQLite settings", new(), false,
                $"MidPlayerPlayback設定を読み込めません: {ex.Message}");
        }
    }

    internal static JsonElement ToJsonElement(StandalonePlayerSettings settings)
        => JsonSerializer.SerializeToElement(settings, JsonOptions);

    internal bool EnsureStandaloneOwnership(ImageViewerSettings inherited)
    {
        ArgumentNullException.ThrowIfNull(inherited);
        if (_hostedSave is not null || !CanWrite || Current.StandaloneSettingsOwnershipVersion >= 1)
            return true;

        if (!HasPersistedData)
        {
            Current = Current with { StandaloneSettingsOwnershipVersion = 1 };
            return true;
        }

        StandalonePlayerSettings previous = Current;
        StandalonePlayerSettings resolved = Normalize(previous with
        {
            StandaloneSettingsOwnershipVersion = 1,
            OverrideImageFitLimits = true,
            ImageFitLimitWidth = previous.OverrideImageFitLimits
                ? previous.ImageFitLimitWidth : inherited.InitialFitLimitWidth,
            ImageFitLimitHeight = previous.OverrideImageFitLimits
                ? previous.ImageFitLimitHeight : inherited.InitialFitLimitHeight,
            OverrideVideoSeekSettings = true,
            VideoSeekStepSeconds = previous.OverrideVideoSeekSettings
                ? previous.VideoSeekStepSeconds : inherited.VideoSeekStepSeconds,
            VideoSkipSeconds = previous.OverrideVideoSeekSettings
                ? previous.VideoSkipSeconds : inherited.VideoSkipSeconds,
            SusieOverrideEnabled = true,
            SusiePlugins = previous.SusieOverrideEnabled
                ? previous.SusiePlugins.Clone() : inherited.SusiePlugins.Clone()
        });

        try
        {
            Save(resolved);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            Current = previous;
            ProtectWritesUntilReload($"Standalone settings ownership migration was not saved: {ex.Message}");
            System.Diagnostics.Trace.TraceWarning($"Standalone MidPlayer settings ownership migration was not saved: {ex.Message}");
            return false;
        }
    }

    internal void ProtectWritesUntilReload(string reason)
    {
        if (_hostedSave is not null || !CanWrite) return;
        CanWrite = false;
        ReadError = string.IsNullOrWhiteSpace(reason)
            ? "設定移行を完了できないため、次回起動まで既存の設定を保護しています。"
            : reason;
    }

    private static StandalonePlayerSettings Normalize(StandalonePlayerSettings settings)
        => settings with
        {
                SlideshowIntervalSeconds = Math.Clamp(settings.SlideshowIntervalSeconds, 1, 3600),
                AudioLatencyMilliseconds = Math.Clamp(settings.AudioLatencyMilliseconds, 20, 500),
                CommonVolumePercent = Math.Clamp(settings.CommonVolumePercent, 0, 100),
                StandaloneSettingsOwnershipVersion = Math.Clamp(settings.StandaloneSettingsOwnershipVersion, 0, 1),
                DspSettings = settings.DspSettings ?? new DspPipelineSettings(),
                VisualizerModes = NormalizeVisualizerModes(settings.VisualizerModes),
                VisualizerCurrentMode = StandaloneVisualizerIdentity.NormalizePersistedMode(settings.VisualizerCurrentMode),
                VisualizerIntensity = StandalonePlayerSettings.NormalizeIntensity(settings.VisualizerIntensity),
                VisualizerCycleMode = StandaloneVisualizerIdentity.NormalizePersistedCycleMode(settings.VisualizerCycleMode)
                    ?? StandaloneVisualizerIdentity.CycleFixed,
                VisualizerCycleIntervalSeconds = settings.VisualizerCycleIntervalSeconds is 15 or 30 or 60
                    ? settings.VisualizerCycleIntervalSeconds : 15,
                WindowWidth = Math.Clamp(settings.WindowWidth, 400, 10000),
                WindowHeight = Math.Clamp(settings.WindowHeight, 300, 10000),
                StartupWindowWidth = Math.Clamp(settings.StartupWindowWidth, 560, 10000),
                StartupWindowHeight = Math.Clamp(settings.StartupWindowHeight, 320, 10000),
                ImageFitLimitWidth = Math.Clamp(settings.ImageFitLimitWidth, 320, 10000),
                ImageFitLimitHeight = Math.Clamp(settings.ImageFitLimitHeight, 240, 10000),
                VideoSeekStepSeconds = Math.Clamp(settings.VideoSeekStepSeconds, 1, 600),
                VideoSkipSeconds = Math.Clamp(settings.VideoSkipSeconds, 0, 3600),
                RecentFiles = (settings.RecentFiles ?? []).Where(path => !string.IsNullOrWhiteSpace(path)).Distinct(StringComparer.OrdinalIgnoreCase).Take(50).ToList(),
                PlaybackPositionsSeconds = (settings.PlaybackPositionsSeconds ?? new Dictionary<string, double>())
                    .Where(pair => !string.IsNullOrWhiteSpace(pair.Key) && double.IsFinite(pair.Value) && pair.Value >= 0)
                    .Take(100).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase),
                SoundFontPaths = (settings.SoundFontPaths ?? []).Where(path => !string.IsNullOrWhiteSpace(path)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                SoundFontGainProfiles = NormalizeSoundFontGainProfiles(settings.SoundFontGainProfiles),
                SfzPaths = (settings.SfzPaths ?? []).Where(path => !string.IsNullOrWhiteSpace(path)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                MidiDisplayModeId = MidiDisplayModeIds.Normalize(settings.MidiDisplayModeId),
                SusiePlugins = settings.SusiePlugins?.Clone() ?? new SusiePluginSettings()
        };

    private static List<SoundFontGainProfile> NormalizeSoundFontGainProfiles(
        IEnumerable<SoundFontGainProfile>? profiles)
        => (profiles ?? [])
            .Where(profile => profile is not null
                && string.Equals(profile.ReferenceVersion, SoundFontGainCalibration.ReferenceVersion, StringComparison.Ordinal)
                && SoundFontGainCalibration.IsSha256(profile.SoundFontSha256)
                && double.IsFinite(profile.GainDb) && profile.GainDb <= 12d
                && double.IsFinite(profile.PeakLimitedGainDb)
                && profile.Sections is not null
                && profile.Sections.Count is > 0 and <= 3
                && profile.Sections.All(section => section is not null
                    && SoundFontGainCalibration.ReferenceSections.Any(reference => reference.Id == section.SectionId)
                    && double.IsFinite(section.ReferenceIntegratedLufs)
                    && double.IsFinite(section.SoundFontIntegratedLufs)
                    && double.IsFinite(section.GainDifferenceDb)
                    && double.IsFinite(section.SoundFontTruePeakDbtp)))
            .GroupBy(profile => profile.ReferenceVersion + ":" + profile.SoundFontSha256,
                StringComparer.OrdinalIgnoreCase)
            .Select(group => group.Last())
            .Take(128)
            .ToList();

    private static List<string> NormalizeVisualizerModes(IEnumerable<string>? modes)
    {
        string[] normalized = (modes ?? [])
            .Select(StandaloneVisualizerIdentity.NormalizePersistedMode)
            .Where(static mode => mode is not null)
            .Select(static mode => mode!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return normalized.Length == 0
            ? [StandaloneVisualizerIdentity.NeonSpectrum]
            : normalized.ToList();
    }

    public void Save(StandalonePlayerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!CanWrite) throw new InvalidDataException($"既存の設定fileを読み取れないため上書きしません: {ReadError}");
        if (_hostedSave is not null)
        {
            string serialized = JsonSerializer.Serialize(settings, JsonOptions);
            if (string.Equals(serialized, _lastHostedSerializedValue, StringComparison.Ordinal)) return;
            _hostedSave(settings);
            _lastHostedSerializedValue = serialized;
            Current = settings;
            return;
        }
        string databasePath = _databasePath ?? StandalonePlayerSettingsSqliteStore.GetDatabasePath(Path);
        string payload = JsonSerializer.Serialize(settings, JsonOptions);
        if (!StandalonePlayerSettingsSqliteStore.TrySave(databasePath, payload, out string? error))
            throw new IOException($"MidPlayer設定をSQLiteへ保存できませんでした: {error}");
        Current = settings;
    }

    private static StandalonePlayerSettingsStore LoadLegacyAsReadOnlyFallback(string path, string databasePath, string? databaseError)
    {
        try
        {
            if (!File.Exists(path))
                return new StandalonePlayerSettingsStore(path, new(), false, databaseError ?? "設定SQLiteを読み取れません。", databasePath: databasePath);
            StandalonePlayerSettings settings = ParseAndNormalize(File.ReadAllText(path));
            return new StandalonePlayerSettingsStore(path, settings, false,
                databaseError ?? "設定JSONは読み込みましたが、SQLite移行が完了していないため保存を停止しました。",
                databasePath: databasePath);
        }
        catch (Exception ex) when (IsSettingsReadException(ex))
        {
            return new StandalonePlayerSettingsStore(path, new(), false, ex.Message, databasePath: databasePath);
        }
    }

    private static StandalonePlayerSettings ParseAndNormalize(string json)
    {
        StandalonePlayerSettings settings = JsonSerializer.Deserialize<StandalonePlayerSettings>(json, JsonOptions)
            ?? throw new InvalidDataException("設定JSONが空です。");
        if (settings.Version != 1) throw new InvalidDataException($"未対応の設定versionです: {settings.Version}");
        return Normalize(settings);
    }

    private static bool TryParseStoredPayload(string json, out StandalonePlayerSettings? settings)
    {
        try { settings = ParseAndNormalize(json); return true; }
        catch (Exception ex) when (IsSettingsReadException(ex)) { settings = null; return false; }
    }

    private static string DecodeLegacyBytes(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var reader = new StreamReader(stream, new System.Text.UTF8Encoding(false, false), detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static bool IsSettingsReadException(Exception ex)
        => ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or NotSupportedException;
}
