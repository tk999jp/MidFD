using System.Windows.Forms;
using System.Text.Json;
using MidFD.StandaloneAudio;

namespace MidFD.Standalone;

internal sealed class StandalonePlaybackSession : IDisposable
{
    private readonly ImageViewerForm _form;
    private readonly StandalonePlaybackCoordinator _playback;
    private bool _disposed;

    internal MidFD.ImageViewerForm Window => _form;
    internal bool IsDisposed => _disposed || _form.IsDisposed;
    internal event Action<IntPtr>? IntegratedEscapeCloseCompleted;

    internal StandalonePlaybackSettingsEditor CreateSettingsEditor(JsonElement? payload,
        string viewerSettingsJson, string? initialCategory)
        => _playback.CreateHostedSettingsEditor(payload, viewerSettingsJson, initialCategory);

    internal void ApplyHostedSettings(StandalonePlayerSettingsStore settingsStore, string viewerSettingsJson)
        => _playback.ApplyHostedSettings(settingsStore, viewerSettingsJson);

    internal StandalonePlaybackSession(ImageViewerForm form, StandalonePlaybackCoordinator playback)
    {
        _form = form;
        _playback = playback;
        _form.IntegratedPlaybackEscapeCloseCompleted += HandleIntegratedEscapeCloseCompleted;
    }

    private void HandleIntegratedEscapeCloseCompleted(IntPtr playerWindowHandle)
    {
        if (!_disposed) IntegratedEscapeCloseCompleted?.Invoke(playerWindowHandle);
    }

    internal void OpenPaths(string[] paths) => _playback.OpenPaths(paths);
    internal void AddPaths(string[] paths, bool includeSubfolders) => _playback.AddPaths(paths, includeSubfolders);
    internal void FocusEditablePlaylist() => _playback.FocusEditablePlaylist();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _form.IntegratedPlaybackEscapeCloseCompleted -= HandleIntegratedEscapeCloseCompleted;
        _playback.Dispose();
        if (!_form.IsDisposed) _form.Dispose();
    }
}

internal static class StandalonePlaybackSessionFactory
{
    internal static StandalonePlaybackSession CreateStandalone()
    {
        StandalonePlayerSettingsStore settingsStore = StandalonePlayerSettingsStore.Load();
        ImageViewerSettings settings = ResolveStandaloneViewerSettings(
            settingsStore, ImageViewerSettingsLoader.LoadStandaloneWithStatus);
        return Create(new ImageViewerForm(settings), settingsStore, settings, isIntegratedPlayback: false);
    }

    internal static ImageViewerSettings ResolveStandaloneViewerSettings(
        StandalonePlayerSettingsStore settingsStore, Func<ImageViewerSettingsLoadResult> loadInheritedSettings)
    {
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(loadInheritedSettings);

        if (!settingsStore.RequiresInheritedViewerSettingsForOwnership)
        {
            ImageViewerSettings defaults = new();
            settingsStore.EnsureStandaloneOwnership(defaults);
            return defaults;
        }

        ImageViewerSettingsLoadResult result = loadInheritedSettings();
        if (result.State == ImageViewerSettingsLoadState.Failed)
        {
            string reason = result.Error ?? "The active MidFD settings database could not be read.";
            settingsStore.ProtectWritesUntilReload(reason);
            System.Diagnostics.Trace.TraceWarning(
                $"Standalone MidPlayer ownership migration is deferred until the MidFD settings database can be read: {reason}");
            return new ImageViewerSettings();
        }

        ImageViewerSettings settings = result.Settings;
        settingsStore.EnsureStandaloneOwnership(settings);
        return settings;
    }

    internal static StandalonePlaybackSession CreateHosted(string viewerSettingsJson,
        StandalonePlayerSettingsStore settingsStore, Action<string?>? hostedSettingsRequested = null)
    {
        ImageViewerSettings settings = ImageViewerSettings.FromJson(viewerSettingsJson);
        return Create(new ImageViewerForm(settings), settingsStore, settings, isIntegratedPlayback: true,
            hostedSettingsRequested);
    }

    internal static StandalonePlaybackSettingsEditor CreateSettingsEditor(
        JsonElement? payload, string viewerSettingsJson, string? initialCategory)
    {
        var audioOutput = new AudioOutputCoordinator();
        return new StandalonePlaybackSettingsEditor(ImageViewerSettings.FromJson(viewerSettingsJson),
            StandalonePlayerSettingsStore.CreateHosted(payload, _ => { }), audioOutput,
            initialCategory, previewAvailable: false, previewActionsFactory: null, ownsAudioOutput: true);
    }

    private static StandalonePlaybackSession Create(ImageViewerForm form,
        StandalonePlayerSettingsStore settingsStore, ImageViewerSettings viewerSettings,
        bool isIntegratedPlayback, Action<string?>? hostedSettingsRequested = null)
    {
        var playback = new StandalonePlaybackCoordinator(form, settingsStore, viewerSettings,
            hostedSettingsRequested);
        form.ConfigureStandalonePlayer(
            playback.Chrome,
            StandaloneMediaCatalog.CanAcceptAny,
            playback.OpenPaths,
            playback.OpenDialog,
            playback.Chrome.Playlist,
            playback.HandlePlaylistVisibilityChanged,
            playback.Chrome.SetVolume,
            () => playback.Chrome.HasOpenPopup,
            () => playback.Chrome.Playlist.MinimumReadableWidth,
            () => playback.Chrome.Playlist.MinimumReadableHeight,
            playback.Chrome.ApplyPalette,
            playback.TogglePlayPause,
            playback.Stop,
            playback.Seek,
            playback.SkipVideo,
            playback.ShowAudioOptionsMenu,
            playback.VolumePercent,
            showMidiSettings: playback.ShowMidiSettings,
            toggleEqualizer: form.ToggleStandaloneEqualizer,
            equalizerControl: playback.EqualizerControl,
            dspControl: playback.DspControl,
            isMidFdIntegratedPlayback: isIntegratedPlayback);
        playback.ApplySavedUiSettings();
        form.AddStandaloneSettingsMenuItem(playback.ShowSettings);
        form.AddStandaloneVisualizerMenu(
            () => playback.CurrentVisualizerMode,
            () => playback.SelectedVisualizerModes,
            () => playback.VisualizerCycleMode,
            () => playback.VisualizerCycleIntervalSeconds,
            playback.SetVisualizerMode,
            playback.SetVisualizerConfiguration);
        var list = playback.Chrome.Playlist;
        form.ConnectPlayerMenus(playback.CancelAudioDspPreview, () => playback.PcmAvailable,
            () => playback.PcmAvailable && (!playback.IsMidiCurrent || playback.MidiPcmSelected) && playback.CurrentVisualizerMode != "OFF",
            () => playback.VisualizerIntensity, playback.SetVisualizerIntensity, playback.RestoreMidiDisplay,
            list.RequestAdd, list.RequestLoad, list.RequestSave, playback.Chrome.ReplayGainMenu, playback.ShowAudioOptions,
            playback.PlayPrevious, playback.PlayNext, () => playback.CanPlayPrevious, () => playback.CanPlayNext,
            playback.SkipVideo, () => playback.CanSeekCurrentMedia, () => playback.PlaybackMenuSeekStepSeconds,
            () => playback.AvailablePlaybackRates,
            () => playback.CurrentPlaybackRate, playback.SetPlaybackRate);
        return new StandalonePlaybackSession(form, playback);
    }
}
