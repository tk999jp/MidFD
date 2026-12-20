using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using MidFD.StandaloneAudio;

namespace MidFD.Standalone;

internal sealed class StandalonePlaybackSettingsEditor : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly StandalonePlayerSettingsStore _store;
    private readonly StandalonePlayerSettingsDialog _dialog;
    private readonly AudioOutputCoordinator _audioOutput;
    private readonly bool _ownsAudioOutput;
    private JsonElement _baselinePayload;
    private bool _disposed;

    internal Control View => _dialog;
    internal bool CanWrite => _store.CanWrite;
    internal string? ReadError => _store.ReadError;
    internal void ShowEmbeddedEditor(string? categoryKey = null) => _dialog.ShowEmbeddedEditor(categoryKey);
    internal void AttachHostedVideoSettings(Control control) => _dialog.AttachHostedVideoSettings(control);
    internal IReadOnlyDictionary<string, Control> GetEmbeddedSettingsSections() => _dialog.GetEmbeddedSettingsSections();

    internal StandalonePlaybackSettingsEditor(ImageViewerSettings inherited,
        StandalonePlayerSettingsStore store, AudioOutputCoordinator audioOutput,
        string? initialCategory, bool previewAvailable,
        Func<AudioDspPreviewActions>? previewActionsFactory, bool ownsAudioOutput)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _audioOutput = audioOutput ?? throw new ArgumentNullException(nameof(audioOutput));
        _ownsAudioOutput = ownsAudioOutput;
        _baselinePayload = StandalonePlayerSettingsStore.ToJsonElement(_store.Current);
        _dialog = new StandalonePlayerSettingsDialog(inherited, _store.Current, _audioOutput,
            initialCategory, previewAvailable, previewActionsFactory,
            hostedEditor: true, embeddedEditor: true);
        if (!_store.CanWrite) _dialog.Enabled = false;
    }

    internal bool TryMergeIntoLatest(JsonElement? latestPayload, out JsonElement? mergedPayload)
    {
        mergedPayload = latestPayload?.Clone();
        if (!_store.CanWrite) return false;

        JsonObject baseline = ParseObject(_baselinePayload);
        JsonObject edited = ParseObject(StandalonePlayerSettingsStore.ToJsonElement(_dialog.BuildEditorResult()));
        JsonObject? latest = latestPayload is { ValueKind: JsonValueKind.Object } current
            ? ParseObject(current)
            : (JsonObject)baseline.DeepClone();

        bool changed = false;
        foreach (KeyValuePair<string, JsonNode?> property in edited)
        {
            baseline.TryGetPropertyValue(property.Key, out JsonNode? originalValue);
            if (JsonNode.DeepEquals(originalValue, property.Value)) continue;
            latest[property.Key] = property.Value?.DeepClone();
            changed = true;
        }

        if (changed) mergedPayload = JsonSerializer.SerializeToElement(latest, JsonOptions);
        return changed;
    }

    internal void AcceptSavedPayload(JsonElement? payload)
    {
        if (!_store.CanWrite) return;
        StandalonePlayerSettingsStore saved = StandalonePlayerSettingsStore.CreateHosted(payload, _ => { });
        if (!saved.CanWrite) return;
        _dialog.ReplaceEditorSettings(saved.Current);
        _baselinePayload = StandalonePlayerSettingsStore.ToJsonElement(saved.Current);
    }

    private static JsonObject ParseObject(JsonElement element)
        => JsonNode.Parse(element.GetRawText()) as JsonObject
            ?? throw new InvalidDataException("MidPlayerPlayback設定のobjectを読み取れません。");

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _dialog.Dispose();
        if (_ownsAudioOutput) _audioOutput.Dispose();
    }
}
