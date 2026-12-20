using MidFD.Configuration;
using MidFD.Localization;
using MidFD.StandaloneAudio;
using MidFD.StandaloneAudio.Dsp;
using MidFD.StandaloneMidi;
using System.Diagnostics;
using System.Text;

namespace MidFD.Standalone;

/// <summary>Standalone media and playlist owner. The embedded ImageViewerForm is only the UI/surface adapter.</summary>
internal sealed class StandalonePlaybackCoordinator : IDisposable
{
    private const int MaximumPlaylistScanItems = 10_000;
    private const int MaximumPlaylistRowsPerAdd = 1_000;
    private readonly ImageViewerForm _form;
    private readonly StandalonePlaylistSession _playlist = new();
    private readonly StandalonePlaybackQueue _queue = new();
    private readonly AudioOutputCoordinator _audioOutput = new();
    private readonly StandaloneEqualizerControl _equalizerControl;
    private readonly StandaloneAudioDspControl _audioDspControl;
    private readonly AudioSpectrumMonitor _spectrumMonitor;
    private StandalonePlayerSettingsStore _settingsStore;
    private ImageViewerSettings _inheritedViewerSettings;
    private readonly Action<string?>? _hostedSettingsRequested;
    private readonly StandalonePlayerChromeControl _chrome = new();
    private readonly System.Windows.Forms.Timer _uiTimer = new() { Interval = 200 };
    private readonly object _dspPreviewGate = new();
    private readonly SoundFontCalibrationRequestQueue _soundFontCalibrationRequests = new();
    private readonly SoundFontRegistrationTracker _soundFontRegistrations = new();
    private readonly CancellationTokenSource _soundFontCalibrationShutdown = new();
    private StandaloneAudioPlaybackSession? _audioSession;
    private MidiWorkspaceControl? _midiWorkspace;
    private StandaloneMediaInfoControl? _midiInfoControl;
    private StandaloneMediaInfoControl? _audioInfoControl;
    private TableLayoutPanel? _audioSurfaceLayout;
    private SpectrumVisualizerControl? _audioSpectrumControl;
    private Control? _midiSurface;
    private StandaloneMediaItem? _current;
    private string? _failedPath;
    private string? _currentStatus;
    private ReplayGainMode _replayGainMode = ReplayGainMode.Off;
    private long _activeGeneration;
    private long? _sameKindSwitchPresentationGeneration;
    private long _nextDspPreviewSessionId;
    private long _activeDspPreviewSessionId;
    private long _mainDspPreviewSessionId;
    private long _queueGenerationForCurrent;
    private long _imageSlideshowStartedAt;
    private double _imageSlideshowRemainingSeconds;
    internal Func<DateTime> VisualizerClockUtc { get; set; } = static () => DateTime.UtcNow;
    private bool _slideshowEnabled;
    private int _slideshowIntervalSeconds = 5;
    private bool _slideshowPaused;
    private bool _currentAutoPlay;
    private bool _applyingSettings;
    private SpectrumVisualizerMode _visualizerMode = SpectrumVisualizerMode.Spectrum;
    private string _manualVisualizerMode = StandaloneVisualizerIdentity.NeonSpectrum;
    private string[] _selectedVisualizerModes = [StandaloneVisualizerIdentity.NeonSpectrum];
    private string _visualizerCycleMode = StandaloneVisualizerIdentity.CycleFixed;
    private int _visualizerCycleIntervalSeconds = 15;
    private DateTime _nextVisualizerCycleUtc;
    private bool _visualizerWasPlaying;
    private readonly Random _visualizerRandom = new();
    private double? _pendingVideoRestoreSeconds;
    private DateTime _lastPositionSaveUtc;
    private bool _disposed;
    private Task _pendingPlaylistAdd = Task.CompletedTask;
    private readonly List<CancellationTokenSource> _playlistAddCancellationSources = [];
    private CancellationTokenSource? _activePlaylistAddCancellation;
    private long _editablePlaylistGeneration;

    public StandalonePlayerChromeControl Chrome => _chrome;
    public Control EqualizerControl => _equalizerControl;
    public Control DspControl => _audioDspControl;
    internal IReadOnlyList<string> SelectedVisualizerModes => _selectedVisualizerModes;
    internal string ManualVisualizerMode => _manualVisualizerMode;
    internal string CurrentVisualizerMode => VisualizerNameFromMode(_visualizerMode);
    internal string VisualizerCycleMode => _visualizerCycleMode;
    internal int VisualizerCycleIntervalSeconds => _visualizerCycleIntervalSeconds;
    public int VolumePercent => _audioOutput.VolumePercent;

    public StandalonePlaybackCoordinator(ImageViewerForm form)
        : this(form, StandalonePlayerSettingsStore.Load(), ImageViewerSettingsLoader.LoadStandalone())
    {
    }

    internal StandalonePlaybackCoordinator(ImageViewerForm form, StandalonePlayerSettingsStore settingsStore)
        : this(form, settingsStore, ImageViewerSettingsLoader.LoadStandalone())
    {
    }

    internal StandalonePlaybackCoordinator(ImageViewerForm form, StandalonePlayerSettingsStore settingsStore,
        ImageViewerSettings inheritedViewerSettings, Action<string?>? hostedSettingsRequested = null)
    {
        _form = form ?? throw new ArgumentNullException(nameof(form));
        _inheritedViewerSettings = inheritedViewerSettings?.Clone() ?? throw new ArgumentNullException(nameof(inheritedViewerSettings));
        _settingsStore = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));
        _hostedSettingsRequested = hostedSettingsRequested;
        StandalonePlayerSettings saved = _settingsStore.Current;
        _soundFontRegistrations.Synchronize(saved.SoundFontPaths);
        _slideshowEnabled = saved.SlideshowEnabled;
        _slideshowIntervalSeconds = saved.SlideshowIntervalSeconds;
        _replayGainMode = saved.ReplayGainMode;
        VisualizerIntensity = StandalonePlayerSettings.NormalizeIntensity(saved.VisualizerIntensity);
        _selectedVisualizerModes = NormalizeVisualizerModes(saved.VisualizerModes);
        _manualVisualizerMode = StandaloneVisualizerIdentity.NormalizeModeId(saved.VisualizerCurrentMode)
            ?? _selectedVisualizerModes[0];
        _visualizerCycleMode = StandaloneVisualizerIdentity.NormalizeCycleModeId(saved.VisualizerCycleMode)
            ?? StandaloneVisualizerIdentity.CycleFixed;
        _visualizerCycleIntervalSeconds = saved.VisualizerCycleIntervalSeconds is 15 or 30 or 60 ? saved.VisualizerCycleIntervalSeconds : 15;
        _visualizerMode = VisualizerModeFromName(_manualVisualizerMode);
        _audioOutput.ConfigureOutput(saved.AudioDeviceId, saved.AudioExclusiveMode, saved.AudioLatencyMilliseconds);
        _audioOutput.Dsp.SetSettings(saved.DspSettings);
        _equalizerControl = new StandaloneEqualizerControl(_audioOutput.Dsp.Settings);
        _equalizerControl.EqualizerChanged += ApplyEqualizerSettings;
        _equalizerControl.SettingsCommitted += SaveEqualizerSettings;
        _audioDspControl = new StandaloneAudioDspControl(_equalizerControl, _audioOutput.Dsp.Settings);
        _audioDspControl.PreviewRequested += PreviewMainDspSettings;
        _audioDspControl.RestoreRequested += RestoreMainDspPreview;
        _audioDspControl.ApplyRequested += ApplyMainDspSettings;
        _audioDspControl.CancelRequested += CancelAudioDspPreview;
        _audioDspControl.EqualizerRequested += ToggleEqualizerPanel;
        _audioDspControl.CloseRequested += _form.ToggleStandaloneDsp;
        _spectrumMonitor = new AudioSpectrumMonitor(_audioOutput.SpectrumCapture);
        _spectrumMonitor.Updated += HandlePcmSpectrumUpdated;
        _audioOutput.SetVolume(saved.CommonVolumePercent);
        _chrome.OpenRequested += OpenDialog;
        _chrome.Playlist.AddRequested += AddDialog;
        _chrome.Playlist.SelectionChanged += Select;
        _chrome.Playlist.QueueSelectionChanged += SelectQueueIndex;
        _chrome.Playlist.PlaybackRequested += StartPlaybackForSelection;
        _chrome.Playlist.RemoveEntriesRequested += RemoveEntries;
        _chrome.Playlist.ClearRequested += ClearPlaylist;
        _chrome.Playlist.MoveRequested += Move;
        _chrome.Playlist.MoveEntryRequested += MoveEntry;
        _chrome.Playlist.PathsDropped += AddPaths;
        _chrome.Playlist.AddFolderRequested += () => AddFolderDialog(includeSubfolders: false);
        _chrome.Playlist.AddFolderRecursiveRequested += () => AddFolderDialog(includeSubfolders: true);
        _chrome.Playlist.CancelAddRequested += CancelPlaylistAdds;
        _chrome.Playlist.SaveRequested += SavePlaylistDialog;
        _chrome.Playlist.LoadRequested += LoadPlaylistDialog;
        _chrome.Playlist.DetachRequested += _form.ToggleStandalonePlaylistDetachment;
        _chrome.Playlist.CloseRequested += () => _form.SetStandalonePlaylistOpen(false);
        _chrome.PlaylistToggleRequested += _form.ToggleStandalonePlaylist;
        _chrome.PreviousRequested += Previous;
        _chrome.PlayRequested += Play;
        _chrome.PauseRequested += Pause;
        _chrome.StopRequested += Stop;
        _chrome.NextRequested += Next;
        _chrome.SeekRequested += Seek;
        _chrome.VolumeChanged += SetCommonVolume;
        _chrome.ReplayGainModeChanged += SetReplayGainMode;
        _chrome.AudioOptionsRequested += ShowAudioOptions;
        _chrome.VideoSkipRequested += SkipVideo;
        _chrome.VideoPlaybackRateRequested += SetVideoPlaybackRate;
        _chrome.VideoDetailsToggleRequested += _form.ToggleStandaloneVideoDetails;
        _form.VideoPlaybackStateChanged += HandleVideoPlaybackState;
        _form.MediaLoadCompleted += HandleViewerMediaLoadCompleted;
        _form.StandaloneVideoVolumeChanged += HandleStandaloneVideoVolumeChanged;
        _form.FormClosed += HandleFormClosed;
        _audioOutput.OutputFailed += SetStatus;
        _uiTimer.Tick += (_, _) =>
        {
            TickImageSlideshow();
            TickVisualizerCycle();
            RefreshTransport();
            if (DateTime.UtcNow - _lastPositionSaveUtc >= TimeSpan.FromSeconds(5))
            {
                _lastPositionSaveUtc = DateTime.UtcNow;
                SaveCurrentSettings();
            }
        };
        _uiTimer.Start();
        _form.SetStandaloneVideoVolume(_audioOutput.VolumePercent);
        RefreshPlaylist();
        if (_settingsStore.ReadError is not null)
            SetStatus(AppLocalization.Current.Format("player.status.settingsReadFailed", _settingsStore.ReadError));
    }

    internal void ApplySavedUiSettings()
    {
        _applyingSettings = true;
        _form.ConfigureStandaloneRecentFiles(path => OpenPaths([path]));
        _form.SetStandaloneRecentFiles(_settingsStore.Current.RememberRecentFiles ? _settingsStore.Current.RecentFiles : []);
        _form.ApplyStandaloneStartupWindowSize(_settingsStore.Current.StartupWindowWidth,
            _settingsStore.Current.StartupWindowHeight);
        _form.ApplyStandaloneWindowSettings(_settingsStore.Current.RestoreWindowBounds,
            _settingsStore.Current.WindowX, _settingsStore.Current.WindowY,
            _settingsStore.Current.WindowWidth, _settingsStore.Current.WindowHeight);
        _chrome.SetPlaylistVisible(_settingsStore.Current.PlaylistOpen);
        _form.SetStandalonePlaylistOpen(_settingsStore.Current.PlaylistOpen);
        ApplyViewerSettings(_settingsStore.Current);
        _applyingSettings = false;
    }

    internal void HandlePlaylistVisibilityChanged(bool visible)
    {
        _chrome.SetPlaylistVisible(visible);
        if (!_applyingSettings) SaveCurrentSettings(playlistOpen: visible);
    }

    public void AddPaths(string[] paths) => AddPaths(paths, includeSubfolders: false);

    internal void FocusEditablePlaylist()
    {
        if (_disposed) return;
        _form.SetStandalonePlaylistOpen(true);
        _chrome.Playlist.FocusEditablePlaylist();
    }

    internal void AddPaths(string[] paths, bool includeSubfolders)
    {
        if (_disposed || paths is null || paths.Length == 0) return;
        long acceptedGeneration = Volatile.Read(ref _editablePlaylistGeneration);
        var cancellation = new CancellationTokenSource();
        _playlistAddCancellationSources.Add(cancellation);
        _chrome.Playlist.SetPlaylistAddInProgress(true);
        _pendingPlaylistAdd = AddPathsQueuedAsync(_pendingPlaylistAdd, paths.ToArray(), acceptedGeneration,
            includeSubfolders, cancellation);
    }

    private async Task AddPathsQueuedAsync(Task precedingAdd, string[] paths, long acceptedGeneration,
        bool includeSubfolders, CancellationTokenSource cancellation)
    {
        try { await precedingAdd; }
        catch { /* Each queued add reports its own failure and must not block later requests. */ }
        CancellationToken token = cancellation.Token;
        if (token.IsCancellationRequested)
        {
            FinishPlaylistAddCancellation(cancellation);
            return;
        }
        if (_disposed || !IsEditablePlaylistGenerationCurrent(acceptedGeneration))
        {
            if (!_disposed) SetStatus(AppLocalization.Current.Get("player.status.stalePlaylistAddDiscarded"));
            FinishPlaylistAddCancellation(cancellation);
            return;
        }

        _activePlaylistAddCancellation = cancellation;
        SetStatus(AppLocalization.Current.Get("player.status.playlistItemsChecking"));
        try
        {
            PlaylistPathPreparation preparation = await Task.Run(() =>
            {
                PlaylistPathExpansion expansion = ExpandPlaylistPaths(paths, includeSubfolders, token);
                ClassifiedPaths classified = ClassifyPaths(expansion.Paths, token);
                if (classified.Accepted.Count + classified.AmbiguousCues.Count > MaximumPlaylistRowsPerAdd)
                    throw new PlaylistAddLimitException(AppLocalization.Current.Format("player.status.playlistAddRowsLimitExceeded", MaximumPlaylistRowsPerAdd));
                token.ThrowIfCancellationRequested();
                return new PlaylistPathPreparation(
                    classified.Accepted,
                    classified.Rejected,
                    expansion.SkippedLocations,
                    classified.AmbiguousCues);
            }, token);
            if (_disposed) return;
            if (preparation.AmbiguousCues.Count > 0)
            {
                AmbiguousCueResolution resolved =
                    await ResolveAmbiguousCueEntriesAsync(preparation.AmbiguousCues, token);
                if (resolved.Canceled)
                {
                    SetStatus(AppLocalization.Current.Get("player.status.playlistAddCancelled"));
                    return;
                }
                List<StandaloneMediaItem> accepted = [.. preparation.Accepted];
                InsertResolvedCueEntries(accepted, resolved.Entries);
                List<string> rejected = [.. preparation.Rejected, .. resolved.Rejected];
                if (accepted.Count > MaximumPlaylistRowsPerAdd)
                    throw new PlaylistAddLimitException(AppLocalization.Current.Format("player.status.playlistAddRowsLimitExceeded", MaximumPlaylistRowsPerAdd));
                preparation = preparation with { Accepted = accepted, Rejected = rejected, AmbiguousCues = [] };
            }
            token.ThrowIfCancellationRequested();
            TryAppendPreparedPlaylistPaths(acceptedGeneration, preparation.Accepted, preparation.Rejected,
                preparation.SkippedLocations, paths.Length);
        }
        catch (OperationCanceledException)
        {
            if (!_disposed) SetStatus(AppLocalization.Current.Get("player.status.playlistAddCancelled"));
        }
        catch (PlaylistAddLimitException ex)
        {
            if (!_disposed) SetStatus(ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                   or NotSupportedException or System.Security.SecurityException)
        {
            if (!_disposed) SetStatus(AppLocalization.Current.Format("player.status.folderSearchFailed", ex.Message));
        }
        catch (Exception ex)
        {
            if (!_disposed) SetStatus(AppLocalization.Current.Format("player.status.playlistAddFailed", ex.Message));
        }
        finally
        {
            FinishPlaylistAddCancellation(cancellation);
        }
    }

    private void CancelPlaylistAdds()
    {
        foreach (CancellationTokenSource cancellation in _playlistAddCancellationSources.ToArray())
            cancellation.Cancel();
    }

    private void FinishPlaylistAddCancellation(CancellationTokenSource cancellation)
    {
        _playlistAddCancellationSources.Remove(cancellation);
        if (ReferenceEquals(_activePlaylistAddCancellation, cancellation)) _activePlaylistAddCancellation = null;
        cancellation.Dispose();
        if (!_disposed) _chrome.Playlist.SetPlaylistAddInProgress(_playlistAddCancellationSources.Count > 0);
    }

    private void AddClassifiedPaths(List<StandaloneMediaItem> accepted, List<string> rejected,
        int skippedLocations, int inputPathCount)
    {
        if (!_slideshowEnabled)
        {
            int blocked = accepted.RemoveAll(item => item.Kind == StandaloneMediaKind.Image);
            if (blocked > 0) rejected.Insert(0, AppLocalization.Current.Format("player.status.slideshowImagesNotAdded", blocked));
        }
        int added = _playlist.Add(accepted);
        RefreshPlaylist();
        string? message = rejected.Count > 0
            ? AppLocalization.Current.Format("player.status.playlistAddPartial", added, rejected.Count, rejected[0])
            : added > 0
                ? AppLocalization.Current.Format("player.status.playlistAdded", added)
                : inputPathCount > 0 ? AppLocalization.Current.Get("player.status.noAddableFiles") : null;
        if (skippedLocations > 0)
            message = AppLocalization.Current.Format("player.status.playlistAddSkippedLocations", message ?? AppLocalization.Current.Get("player.status.noAudioFiles"), skippedLocations);
        if (message is not null) SetStatus(message);
    }

    internal long EditablePlaylistGeneration => Volatile.Read(ref _editablePlaylistGeneration);

    internal bool IsEditablePlaylistGenerationCurrent(long generation)
        => generation == Volatile.Read(ref _editablePlaylistGeneration);

    internal bool TryAppendPreparedPlaylistPaths(long acceptedGeneration,
        IReadOnlyList<StandaloneMediaItem> accepted, IReadOnlyList<string> rejected,
        int skippedLocations, int inputPathCount)
    {
        if (_disposed || !IsEditablePlaylistGenerationCurrent(acceptedGeneration)) return false;
        AddClassifiedPaths(accepted.ToList(), rejected.ToList(), skippedLocations, inputPathCount);
        return true;
    }

    public void OpenPaths(string[] paths)
    {
        if (_disposed) return;
        ClassifiedPaths classified = ClassifyPaths(paths);
        List<StandaloneMediaItem> accepted = classified.Accepted;
        List<string> rejected = classified.Rejected;
        if (!TryResolveAmbiguousCueEntries(classified.AmbiguousCues, accepted, rejected)) return;
        if (accepted.Count == 0)
        {
            if (rejected.Count > 0) SetStatus(AppLocalization.Current.Format("player.status.noOpenableFiles", rejected[0]));
            return;
        }
        _queue.Replace(accepted.Select(item => new StandalonePlaybackQueue.QueueEntry(item, PlaybackQueueSource.TransientOpen)));
        _slideshowPaused = false;
        _imageSlideshowRemainingSeconds = _slideshowIntervalSeconds;
        RefreshQueue();
        if (_settingsStore.Current.RememberRecentFiles)
        {
            List<string> recent = _settingsStore.Current.RecentFiles.ToList();
            foreach (string path in accepted.Select(item => Path.GetFullPath(item.Path)).Reverse())
            {
                recent.RemoveAll(item => string.Equals(item, path, StringComparison.OrdinalIgnoreCase));
                recent.Insert(0, path);
            }
            _settingsStore.Save(_settingsStore.Current with { RecentFiles = recent.Take(50).ToList() });
            _form.SetStandaloneRecentFiles(_settingsStore.Current.RecentFiles);
        }
        LoadCurrentItem(autoPlay: _settingsStore.Current.AutoPlayOnOpen);
        if (rejected.Count > 0) SetStatus(AppLocalization.Current.Format("player.status.transientQueuePartial", accepted.Count, rejected.Count, rejected[0]));
    }

    public void OpenDialog()
    {
        using var dialog = new OpenFileDialog
        {
            Filter = BuildOpenFilter(),
            CheckFileExists = true,
            Multiselect = true,
            Title = AppLocalization.Current.Get("player.dialog.openMediaTitle")
        };
        if (dialog.ShowDialog(_form) == DialogResult.OK)
            OpenPaths(dialog.FileNames);
    }

    private void AddDialog()
    {
        using var dialog = new OpenFileDialog
        {
            Filter = BuildOpenFilter(),
            CheckFileExists = true,
            Multiselect = true,
            Title = AppLocalization.Current.Get("player.dialog.addToPlaylistTitle")
        };
        if (dialog.ShowDialog(_form) == DialogResult.OK)
            AddPaths(dialog.FileNames);
    }

    private void AddFolderDialog(bool includeSubfolders)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = includeSubfolders
                ? AppLocalization.Current.Get("player.dialog.selectAudioFolderRecursive")
                : AppLocalization.Current.Get("player.dialog.selectAudioFolderTopLevel"),
            ShowNewFolderButton = false
        };
        if (dialog.ShowDialog(_form) == DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
            AddPaths([dialog.SelectedPath], includeSubfolders);
    }

    private static PlaylistPathExpansion ExpandPlaylistPaths(IEnumerable<string> paths, bool includeSubfolders,
        CancellationToken cancellationToken)
    {
        var expanded = new List<string>();
        int skippedLocations = 0;
        int itemsExamined = 0;
        foreach (string path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++itemsExamined > MaximumPlaylistScanItems)
                throw new PlaylistAddLimitException(AppLocalization.Current.Format("player.status.playlistScanLimitExceeded", MaximumPlaylistScanItems));
            string fullPath;
            try { fullPath = Path.GetFullPath(path); }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException
                                       or System.Security.SecurityException)
            {
                expanded.Add(path);
                continue;
            }

            FileAttributes attributes;
            try { attributes = File.GetAttributes(fullPath); }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                expanded.Add(path);
                continue;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                skippedLocations++;
                continue;
            }

            if ((attributes & FileAttributes.Directory) == 0)
            {
                expanded.Add(path);
                continue;
            }

            StandaloneAudioFolderScanResult scan = StandaloneMediaCatalog.ScanAudioFolder(
                fullPath, includeSubfolders, MaximumPlaylistScanItems - itemsExamined, cancellationToken);
            if (scan.LimitExceeded)
                throw new PlaylistAddLimitException(AppLocalization.Current.Format("player.status.playlistScanLimitExceeded", MaximumPlaylistScanItems));
            itemsExamined += scan.ItemsExamined;
            expanded.AddRange(scan.AudioPaths);
            skippedLocations += scan.SkippedLocations;
        }

        return new PlaylistPathExpansion(expanded, skippedLocations, itemsExamined);
    }

    private sealed record PlaylistPathExpansion(IReadOnlyList<string> Paths, int SkippedLocations, int ItemsExamined);
    private sealed record AmbiguousCueRequest(string Path, IReadOnlyList<int> CandidateCodePages,
        int AcceptedIndex);
    private sealed record ResolvedCueEntries(int AcceptedIndex, List<StandaloneMediaItem> Items);
    private sealed record ClassifiedPaths(List<StandaloneMediaItem> Accepted,
        List<string> Rejected, List<AmbiguousCueRequest> AmbiguousCues);
    private sealed record PlaylistPathPreparation(List<StandaloneMediaItem> Accepted,
        List<string> Rejected, int SkippedLocations, List<AmbiguousCueRequest> AmbiguousCues);
    private sealed record LegacyEncodingChoice(int CodePage, string Label, string? Preview = null)
    {
        public override string ToString() => string.IsNullOrWhiteSpace(Preview) ? Label : $"{Label} — {Preview}";
    }
    private sealed record AmbiguousCueResolution(List<ResolvedCueEntries> Entries,
        List<string> Rejected, bool Canceled);
    private sealed class PlaylistAddLimitException(string message) : Exception(message);

    private void SavePlaylistDialog()
    {
        using var dialog = new SaveFileDialog
        {
            AddExtension = true,
            DefaultExt = "m3u8",
            FileName = "Playlist.m3u8",
            Filter = AppLocalization.Current.Get("player.dialog.playlistSaveFilter"),
            OverwritePrompt = true,
            Title = AppLocalization.Current.Get("player.dialog.savePlaylistTitle")
        };
        if (dialog.ShowDialog(_form) != DialogResult.OK) return;
        IReadOnlyList<StandaloneMediaItem> cueItems = StandalonePlaylistFile.GetUnrepresentableItems(_playlist.Items);
        if (cueItems.Count > 0)
        {
            string affected = string.Join(Environment.NewLine, cueItems.Select(item => $"・{item.DisplayName}"));
            MessageBox.Show(_form,
                AppLocalization.Current.Format("player.dialog.cuePlaylistSaveUnsupported", affected),
                AppLocalization.Current.Get("player.dialog.playlistSaveUnsupportedTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            SetStatus(AppLocalization.Current.Get("player.status.cuePlaylistSaveCancelled"));
            return;
        }
        try
        {
            StandalonePlaylistFile.Save(dialog.FileName, _playlist.Items);
            SetStatus(AppLocalization.Current.Format("player.status.playlistSaved", dialog.FileName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                   or InvalidDataException or NotSupportedException)
        {
            SetStatus(AppLocalization.Current.Format("player.status.playlistSaveFailed", ex.Message));
            MessageBox.Show(_form, ex.Message, AppLocalization.Current.Get("player.dialog.playlistSaveFailedTitle"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void LoadPlaylistDialog()
    {
        using var dialog = new OpenFileDialog
        {
            CheckFileExists = true,
            Multiselect = false,
            Filter = AppLocalization.Current.Get("player.dialog.playlistLoadFilter"),
            Title = AppLocalization.Current.Get("player.dialog.loadPlaylistTitle")
        };
        if (dialog.ShowDialog(_form) != DialogResult.OK) return;

        if (!TryLoadPlaylistSnapshot(dialog.FileName, out StandalonePlaylistSnapshot? snapshot)
            || snapshot is null) return;

        List<StandaloneMediaItem> expanded = ExpandCueEntries(snapshot.Items,
            out List<string> rejected, out bool canceled);
        if (canceled) return;
        if (rejected.Count > 0)
        {
            MessageBox.Show(_form, string.Join(Environment.NewLine, rejected), AppLocalization.Current.Get("player.dialog.playlistLoadFailedTitle"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        int selectedIndex = expanded.Count == 0 ? -1 : 0;
        ReplaceEditablePlaylistEntries(expanded, selectedIndex);
        if (_playlist.Current is null)
        {
            _queue.Replace([], -1);
            LoadEmptyState(AppLocalization.Current.Get("player.status.emptyPlaylistLoaded"));
            return;
        }
        _queue.Replace(expanded.Select(item => new StandalonePlaybackQueue.QueueEntry(item, PlaybackQueueSource.EditablePlaylist)), 0);
        RefreshQueue();
        LoadCurrentItem(autoPlay: false);
        SetStatus(AppLocalization.Current.Format("player.status.playlistLoadedWaiting", _playlist.Current.DisplayName));
    }

    private bool TryLoadPlaylistSnapshot(string playlistPath, out StandalonePlaylistSnapshot? snapshot)
    {
        snapshot = null;
        try
        {
            snapshot = StandalonePlaylistFile.Load(playlistPath);
            return true;
        }
        catch (LegacyTextEncodingException ex) when (ex.Kind == LegacyTextEncodingFailureKind.Ambiguous)
        {
            if (!TryChooseLegacyCodePage(playlistPath, ex.CandidateCodePages, out int codePage)) return false;
            try
            {
                snapshot = StandalonePlaylistFile.LoadWithLegacyCodePages(playlistPath, codePage);
                return true;
            }
            catch (Exception selectedError) when (IsPlaylistLoadException(selectedError))
            {
                ShowPlaylistLoadFailed(selectedError);
                return false;
            }
        }
        catch (Exception ex) when (IsPlaylistLoadException(ex))
        {
            ShowPlaylistLoadFailed(ex);
            return false;
        }
    }

    private static bool IsPlaylistLoadException(Exception exception)
        => exception is IOException or UnauthorizedAccessException or ArgumentException
            or InvalidDataException or NotSupportedException;

    private void ShowPlaylistLoadFailed(Exception exception)
    {
        string detail = FormatLegacyEncodingDiagnostic(exception);
        SetStatus(AppLocalization.Current.Format("player.status.playlistLoadFailedKeptCurrent", detail));
        MessageBox.Show(_form, detail, AppLocalization.Current.Get("player.dialog.playlistLoadFailedTitle"),
            MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    internal void ReplaceEditablePlaylistEntries(IReadOnlyList<StandaloneMediaItem> items, int selectedIndex)
    {
        _playlist.Replace(items, selectedIndex);
        Interlocked.Increment(ref _editablePlaylistGeneration);
        RefreshPlaylist();
    }

    internal static string FormatLegacyEncodingDiagnostic(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        LegacyTextEncodingFailureKind? failureKind = exception switch
        {
            LegacyTextEncodingException playlistFailure => playlistFailure.Kind,
            CueSheetFormatException cueFailure => cueFailure.LegacyEncodingFailureKind,
            _ => null
        };
        if (failureKind is null)
        {
            return exception.Message;
        }

        string resourceKey = failureKind.Value switch
        {
            LegacyTextEncodingFailureKind.Ambiguous => "player.error.legacyEncodingAmbiguous",
            LegacyTextEncodingFailureKind.Unsupported => "player.error.legacyEncodingUnsupported",
            _ => "player.error.legacyEncodingUnsupported"
        };
        return AppLocalization.Current.Get(resourceKey);
    }

    private ClassifiedPaths ClassifyPaths(
        IEnumerable<string> paths, CancellationToken cancellationToken = default)
    {
        var accepted = new List<StandaloneMediaItem>();
        var rejected = new List<string>();
        var ambiguousCues = new List<AmbiguousCueRequest>();

        foreach (string path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!StandaloneMediaCatalog.TryClassify(path, out StandaloneMediaItem? item, out string reason)
                || item is null)
            {
                rejected.Add($"{path}: {reason}");
                continue;
            }

            if (item.Kind != StandaloneMediaKind.CueSheet)
            {
                accepted.Add(item);
                continue;
            }

            try
            {
                CueSheet sheet = CueSheetParser.ParseFile(item.Path);
                AppendCueTracks(item.Path, sheet, accepted, rejected, cancellationToken);
            }
            catch (CueSheetFormatException ex) when (
                ex.LegacyEncodingFailureKind == LegacyTextEncodingFailureKind.Ambiguous)
            {
                ambiguousCues.Add(new AmbiguousCueRequest(item.Path, ex.CandidateCodePages, accepted.Count));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException
                                       or ArgumentException or NotSupportedException)
            {
                rejected.Add(AppLocalization.Current.Format(
                    "player.error.cueLoadFailed",
                    item.Path,
                    FormatLegacyEncodingDiagnostic(ex)));
            }
        }

        return new ClassifiedPaths(accepted, rejected, ambiguousCues);
    }

    private List<StandaloneMediaItem> ExpandCueEntries(IEnumerable<StandaloneMediaItem> input,
        out List<string> rejected, out bool canceled)
    {
        rejected = [];
        canceled = false;
        var expanded = new List<StandaloneMediaItem>();
        foreach (StandaloneMediaItem item in input)
        {
            if (item.Kind != StandaloneMediaKind.CueSheet)
            {
                expanded.Add(item);
                continue;
            }
            try
            {
                CueSheet sheet = CueSheetParser.ParseFile(item.Path);
                AppendCueTracks(item.Path, sheet, expanded, rejected, CancellationToken.None);
            }
            catch (CueSheetFormatException ex) when (
                ex.LegacyEncodingFailureKind == LegacyTextEncodingFailureKind.Ambiguous)
            {
                if (!TryChooseLegacyCodePage(item.Path, ex.CandidateCodePages, out int codePage))
                {
                    canceled = true;
                    return [];
                }
                try
                {
                    CueSheet sheet = CueSheetParser.ParseFileWithLegacyCodePage(item.Path, codePage);
                    AppendCueTracks(item.Path, sheet, expanded, rejected, CancellationToken.None);
                }
                catch (Exception selectedError) when (IsCueLoadException(selectedError))
                {
                    rejected.Add(FormatCueLoadFailure(item.Path, selectedError));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException
                                       or ArgumentException or NotSupportedException)
            {
                rejected.Add(FormatCueLoadFailure(item.Path, ex));
            }
        }
        return expanded;
    }

    private static bool IsCueLoadException(Exception exception)
        => exception is IOException or UnauthorizedAccessException or FormatException
            or ArgumentException or NotSupportedException;

    private static string FormatCueLoadFailure(string path, Exception exception)
        => AppLocalization.Current.Format("player.error.cueLoadFailed", path,
            FormatLegacyEncodingDiagnostic(exception));

    private bool TryResolveAmbiguousCueEntries(IReadOnlyList<AmbiguousCueRequest> requests,
        List<StandaloneMediaItem> accepted, List<string> rejected)
    {
        var resolvedEntries = new List<ResolvedCueEntries>(requests.Count);
        foreach (AmbiguousCueRequest request in requests)
        {
            if (!TryChooseLegacyCodePage(request.Path, request.CandidateCodePages, out int codePage))
                return false;
            try
            {
                CueSheet sheet = CueSheetParser.ParseFileWithLegacyCodePage(request.Path, codePage);
                var cueEntries = new List<StandaloneMediaItem>();
                AppendCueTracks(request.Path, sheet, cueEntries, rejected, CancellationToken.None);
                resolvedEntries.Add(new ResolvedCueEntries(request.AcceptedIndex, cueEntries));
            }
            catch (Exception ex) when (IsCueLoadException(ex))
            {
                rejected.Add(FormatCueLoadFailure(request.Path, ex));
            }
        }
        InsertResolvedCueEntries(accepted, resolvedEntries);
        return true;
    }

    private static void InsertResolvedCueEntries(List<StandaloneMediaItem> accepted,
        IReadOnlyList<ResolvedCueEntries> resolvedEntries)
    {
        for (int i = resolvedEntries.Count - 1; i >= 0; i--)
        {
            ResolvedCueEntries entry = resolvedEntries[i];
            accepted.InsertRange(entry.AcceptedIndex, entry.Items);
        }
    }

    private async Task<AmbiguousCueResolution> ResolveAmbiguousCueEntriesAsync(
        IReadOnlyList<AmbiguousCueRequest> requests, CancellationToken cancellationToken)
    {
        var accepted = new List<ResolvedCueEntries>();
        var rejected = new List<string>();
        foreach (AmbiguousCueRequest request in requests)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryChooseLegacyCodePage(request.Path, request.CandidateCodePages, out int codePage))
                return new AmbiguousCueResolution(accepted, rejected, Canceled: true);
            try
            {
                CueSheet sheet = await Task.Run(
                    () => CueSheetParser.ParseFileWithLegacyCodePage(request.Path, codePage), cancellationToken);
                var cueEntries = new List<StandaloneMediaItem>();
                AppendCueTracks(request.Path, sheet, cueEntries, rejected, cancellationToken);
                accepted.Add(new ResolvedCueEntries(request.AcceptedIndex, cueEntries));
            }
            catch (Exception ex) when (IsCueLoadException(ex))
            {
                rejected.Add(FormatCueLoadFailure(request.Path, ex));
            }
        }
        return new AmbiguousCueResolution(accepted, rejected, Canceled: false);
    }

    private bool TryChooseLegacyCodePage(string path, IReadOnlyList<int> candidateCodePages,
        out int selectedCodePage)
    {
        selectedCodePage = 0;
        int[] candidates = candidateCodePages.Distinct().ToArray();
        if (candidates.Length == 0 || _form.IsDisposed || _disposed) return false;
        if (_form.IsHandleCreated && _form.InvokeRequired)
        {
            var result = (int[]?)_form.Invoke(new Func<int[]>(() => ChooseLegacyCodePageOnUi(path, candidates)));
            if (result is null || result.Length == 0) return false;
            selectedCodePage = result[0];
            return true;
        }

        int[] selected = ChooseLegacyCodePageOnUi(path, candidates);
        if (selected.Length == 0) return false;
        selectedCodePage = selected[0];
        return true;
    }

    private int[] ChooseLegacyCodePageOnUi(string path, IReadOnlyList<int> candidateCodePages)
    {
        int activeAnsiCodePage = GetActiveAnsiCodePage();
        bool isCue = string.Equals(Path.GetExtension(path), ".cue", StringComparison.OrdinalIgnoreCase);
        var choices = candidateCodePages.Select(codePage =>
        {
            string baseLabel = codePage == 932
                ? AppLocalization.Current.Get("dialog.viewer_encoding.cp932")
                : codePage == activeAnsiCodePage
                    ? AppLocalization.Current.Format("player.dialog.legacyEncoding.activeAnsi", codePage)
                    : AppLocalization.Current.Format("player.dialog.legacyEncoding.codePage", codePage);
            string? preview = isCue
                ? CueSheetParser.TryFormatLegacyCandidatePreview(path, codePage)
                : StandalonePlaylistFile.TryFormatLegacyCandidatePreview(path, codePage);
            return new LegacyEncodingChoice(codePage, baseLabel, preview);
        }).ToArray();
        using var dialog = new Form
        {
            Text = AppLocalization.Current.Get("dialog.viewer_encoding.title"),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false,
            MinimizeBox = false,
            MaximizeBox = false,
            ClientSize = new Size(520, 212),
            AutoScaleMode = AutoScaleMode.Font
        };
        var message = new Label
        {
            AutoSize = false,
            Dock = DockStyle.Top,
            Height = 48,
            Padding = new Padding(12, 8, 12, 0),
            Text = AppLocalization.Current.Get("player.dialog.legacyEncoding.message") + Environment.NewLine + Path.GetFileName(path)
        };
        var label = new Label
        {
            AutoSize = false,
            Text = AppLocalization.Current.Get("dialog.viewer_encoding.label"),
            Left = 12,
            Top = 60,
            Width = 110,
            Height = 24
        };
        var combo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Left = 128,
            Top = 58,
            Width = 376,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        combo.Items.AddRange(choices);
        combo.SelectedIndex = -1;
        var previewLabel = new Label
        {
            AutoSize = false,
            Left = 12,
            Top = 94,
            Width = 492,
            Height = 60,
            BorderStyle = BorderStyle.FixedSingle,
            Padding = new Padding(6),
            Text = string.Empty,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        var ok = new Button
        {
            Text = AppLocalization.Current.Get("common.ok"),
            DialogResult = DialogResult.OK,
            Left = 334,
            Top = 168,
            Width = 80,
            Enabled = false,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right
        };
        var cancel = new Button
        {
            Text = AppLocalization.Current.Get("common.cancel"),
            DialogResult = DialogResult.Cancel,
            Left = 424,
            Top = 168,
            Width = 80,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right
        };
        combo.SelectedIndexChanged += (_, _) =>
        {
            ok.Enabled = combo.SelectedIndex >= 0;
            previewLabel.Text = combo.SelectedItem is LegacyEncodingChoice selected && !string.IsNullOrWhiteSpace(selected.Preview)
                ? selected.Preview
                : string.Empty;
        };
        dialog.Controls.Add(message);
        dialog.Controls.Add(label);
        dialog.Controls.Add(combo);
        dialog.Controls.Add(previewLabel);
        dialog.Controls.Add(ok);
        dialog.Controls.Add(cancel);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        return dialog.ShowDialog(_form) == DialogResult.OK && combo.SelectedItem is LegacyEncodingChoice choice
            ? [choice.CodePage]
            : [];
    }

    private static int GetActiveAnsiCodePage()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(0).CodePage;
    }

    private static void AppendCueTracks(string cuePath, CueSheet sheet,
        List<StandaloneMediaItem> accepted, List<string> rejected, CancellationToken cancellationToken)
    {
        IReadOnlyList<CueVirtualTrackSource> intervals = CueVirtualTrackSource.FromCueSheet(sheet);
        foreach ((CueTrack track, CueVirtualTrackSource interval) in sheet.Tracks.Zip(intervals))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!StandaloneMediaCatalog.TryClassify(track.SourceFilePath, out StandaloneMediaItem? sourceItem, out string reason)
                || sourceItem?.Kind != StandaloneMediaKind.Audio)
            {
                rejected.Add(AppLocalization.Current.Format("player.error.cueTrackAudioFileInvalid", cuePath, track.Number, reason));
                continue;
            }
            if (!track.Mode.Equals("AUDIO", StringComparison.OrdinalIgnoreCase))
            {
                rejected.Add(AppLocalization.Current.Format("player.error.cueTrackNotAudio", cuePath, track.Number));
                continue;
            }

            string displayTitle = string.IsNullOrWhiteSpace(track.Title)
                ? $"{Path.GetFileNameWithoutExtension(track.SourceFilePath)} — {track.Number:00}"
                : $"{track.Number:00}. {track.Title}";
            string? cueTitle = FirstCueValue(track.Title, sheet.Title);
            string? cuePerformer = FirstCueValue(track.Performer, sheet.Performer);
            string? cueAlbum = FirstCueValue(track.Album, sheet.Album);
            accepted.Add(new StandaloneMediaItem(track.SourceFilePath, StandaloneMediaKind.Audio,
                interval, displayTitle, cueTitle, cuePerformer, cueAlbum));
        }
    }

    private static string? FirstCueValue(params string?[] values)
        => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

    private void Select(int index)
    {
        if (_playlist.Select(index) is null) return;
        RefreshPlaylist();
    }

    private void SelectQueueIndex(int index)
    {
        if (_queue.Select(index) is null) return;
        RefreshQueue();
    }

    private void StartPlaybackForSelection(int index, bool queueSelection)
    {
        if (queueSelection)
        {
            if (_queue.Start(index) is null) return;
        }
        else
        {
            if (index < 0 || index >= _playlist.Items.Count) return;
            _playlist.Select(index);
            _queue.Replace(_playlist.Items.Skip(index)
                .Select(item => new StandalonePlaybackQueue.QueueEntry(item, PlaybackQueueSource.EditablePlaylist)));
        }
        _slideshowPaused = false;
        _imageSlideshowRemainingSeconds = _slideshowIntervalSeconds;
        LoadCurrentItem(autoPlay: true);
    }

    private void Previous()
    {
        if (_queue.Start(_queue.CurrentIndex - 1) is not null)
        {
            LoadCurrentItem();
        }
    }

    private void Next()
    {
        if (_queue.Start(_queue.CurrentIndex + 1) is not null)
        {
            LoadCurrentItem();
        }
    }

    private void Move(int index, int destinationIndex)
    {
        if (_playlist.Move(index, destinationIndex)) RefreshPlaylist();
    }

    private void MoveEntry(Guid entryId, int destinationIndex)
    {
        int sourceIndex = _playlist.Items.ToList().FindIndex(item => item.EntryId == entryId);
        if (sourceIndex >= 0) Move(sourceIndex, destinationIndex);
    }

    private void RemoveEntries(Guid[] entryIds)
    {
        if (entryIds is null || entryIds.Length == 0) return;
        HashSet<Guid> requested = entryIds.ToHashSet();
        int[] indexes = _playlist.Items
            .Select((item, index) => (item, index))
            .Where(pair => requested.Contains(pair.item.EntryId))
            .Select(pair => pair.index)
            .OrderByDescending(index => index)
            .ToArray();
        if (indexes.Length == 0) return;

        Guid? removedCurrentId = _queue.Current is { Source: PlaybackQueueSource.EditablePlaylist } current
            && requested.Contains(current.Item.EntryId)
                ? current.Item.EntryId
                : null;
        if (removedCurrentId is { } currentId)
            _queue.MarkCurrentRemovedFromEditablePlaylist(currentId);

        foreach (int index in indexes) _playlist.RemoveAt(index);
        RefreshPlaylist();
        RefreshQueue();

        if (removedCurrentId is { } removedId && _current?.EntryId == removedId)
            SetStatus(AppLocalization.Current.Get("player.status.currentItemRemovedFromPlaylist"));
    }

    private void ClearPlaylist()
    {
        Interlocked.Increment(ref _editablePlaylistGeneration);
        Guid? removedCurrentId = _queue.Current is { Source: PlaybackQueueSource.EditablePlaylist } current
            && _playlist.Items.Any(item => item.EntryId == current.Item.EntryId)
                ? current.Item.EntryId
                : null;
        if (removedCurrentId is { } currentId)
            _queue.MarkCurrentRemovedFromEditablePlaylist(currentId);

        _playlist.Clear();
        RefreshPlaylist();
        RefreshQueue();
        if (removedCurrentId is { } removedId && _current?.EntryId == removedId)
            SetStatus(AppLocalization.Current.Get("player.status.currentItemRemovedFromPlaylist"));
    }

    private void LoadCurrentItem(bool autoPlay = true)
        => _ = LoadCurrentItemAsync(autoPlay);

    private async Task LoadCurrentItemAsync(bool autoPlay)
    {
        if (_disposed) return;
        StandaloneMediaItem? item = _queue.Current?.Item;
        if (item is null)
        {
            _current = null;
            return;
        }

        StandaloneMediaItem? previousItem = _current;
        long generation = ++_activeGeneration;
        bool holdPresentation = previousItem is not null
            && previousItem.Kind == item.Kind
            && item.Kind is (StandaloneMediaKind.Audio or StandaloneMediaKind.Midi);
        if (_sameKindSwitchPresentationGeneration is long previousHold && previousHold != generation)
        {
            _sameKindSwitchPresentationGeneration = null;
            _form.EndStandaloneStatusAreaHold(previousHold);
        }
        if (holdPresentation)
        {
            _sameKindSwitchPresentationGeneration = generation;
            _form.BeginStandaloneStatusAreaHold(generation);
        }
        _queueGenerationForCurrent = _queue.Generation;

        try
        {
            _current = item;
            _currentAutoPlay = autoPlay;
            _failedPath = null;
            _currentStatus = null;
            _slideshowPaused = false;
            _imageSlideshowRemainingSeconds = _slideshowIntervalSeconds;
            _imageSlideshowStartedAt = 0;
            _audioInfoControl?.CancelPendingClick();
            _midiInfoControl?.CancelPendingClick();
            _midiWorkspace?.CancelPendingCentralClick();
            StopCurrentMedia();
            if (!holdPresentation)
            {
                _form.SetStandaloneTitle(item.DisplayName);
                RefreshPlaylist();
                RefreshQueue();
            }

            try
            {
                await _form.ClearStandaloneMediaAsync(preserveCurrentSurface: holdPresentation);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or IOException
                                       or UnauthorizedAccessException or OperationCanceledException)
            {
                if (_disposed || generation != _activeGeneration) return;
                MarkLoadFailure(item.Path, AppLocalization.Current.Format("player.status.previousMediaCloseFailed", ex.Message));
                _form.ShowStandaloneSurface(CreateErrorSurface(AppLocalization.Current.Get("player.error.mediaSwitchFailed"), ex.Message));
                RefreshTransport();
                return;
            }
            if (_disposed || generation != _activeGeneration) return;

            if (!holdPresentation) _form.SetStandaloneTitle(item.DisplayName);

            switch (item.Kind)
            {
                case StandaloneMediaKind.Image:
                    _form.LoadMedia(item.Path, ImageViewerMediaKind.Image, requestId: generation);
                    SetStatus(AppLocalization.Current.Format("player.status.imageLoaded", item.DisplayName));
                    break;
                case StandaloneMediaKind.Video:
                    _pendingVideoRestoreSeconds = TryGetRememberedPosition(item.Path, out double videoPosition)
                        ? videoPosition : null;
                    _form.LoadMedia(item.Path, ImageViewerMediaKind.Video, requestId: generation,
                        autoplay: autoPlay && _pendingVideoRestoreSeconds is null);
                    SetStatus(AppLocalization.Current.Format("player.status.videoLoaded", item.DisplayName, "Media Foundation"));
                    break;
                case StandaloneMediaKind.Audio:
                    LoadAudio(item, autoPlay);
                    break;
                case StandaloneMediaKind.Midi:
                    LoadMidi(item, autoPlay);
                    break;
                default:
                    MarkLoadFailure(item.Path, AppLocalization.Current.Get("player.error.playlistItemCannotPlay"));
                    break;
            }
            RefreshTransport();
        }
        finally
        {
            if (holdPresentation && _sameKindSwitchPresentationGeneration == generation)
            {
                _sameKindSwitchPresentationGeneration = null;
                if (!_disposed && generation == _activeGeneration)
                {
                    _form.SetStandaloneTitle(_current?.DisplayName ?? string.Empty);
                    RefreshPlaylist();
                    RefreshQueue();
                    RefreshTransport();
                }
                _form.EndStandaloneStatusAreaHold(generation);
            }
        }
    }

    private void LoadAudio(StandaloneMediaItem item, bool autoPlay)
    {
        try
        {
            var session = new StandaloneAudioPlaybackSession(_audioOutput);
            session.PlaybackEnded += HandleAudioPlaybackEnded;
            session.PlaybackFailed += SetStatus;
            session.Load(item.Path, _activeGeneration,
                item.VirtualTrack is null ? null : item.VirtualTrack.StartFrame / 75d,
                item.VirtualTrack?.EndFrameExclusive is long endFrame ? endFrame / 75d : null);
            if (TryGetRememberedPosition(item.Path, out double position)) session.Seek(position);
            session.SetReplayGainMode(_replayGainMode);
            _audioSession = session;
            _form.ShowStandaloneSurface(CreateAudioSurface(item, session.Metadata));
            ApplyCurrentVisualizerModeToVisibleSurfaces();
            SetStatus(AppLocalization.Current.Format("player.status.audioLoaded", item.DisplayName, "Media Foundation/NAudio"));
            if (autoPlay) _audioSession.Play();
        }
        catch (Exception ex)
        {
            _audioSession?.Dispose();
            _audioSession = null;
            MarkLoadFailure(item.Path, ex.Message);
            _form.ShowStandaloneSurface(CreateErrorSurface(AppLocalization.Current.Get("player.error.audioOpenFailed"), ex.Message));
        }
    }

    private void LoadMidi(StandaloneMediaItem item, bool autoPlay)
    {
        _midiWorkspace ??= CreateMidiWorkspace();
        _midiInfoControl ??= new StandaloneMediaInfoControl();
        if (!_midiWorkspace.LoadMidiPath(item.Path, _activeGeneration))
        {
            string reason = _midiWorkspace.LocalizedStatusMessage;
            MarkLoadFailure(item.Path, reason);
            _form.ShowStandaloneSurface(CreateErrorSurface(AppLocalization.Current.Get("player.error.midiOpenFailed"), reason));
            return;
        }
        if (TryGetRememberedPosition(item.Path, out double midiPosition)) _midiWorkspace.Seek(midiPosition);
        _midiInfoControl.SetInfo(item.DisplayName, null, null, _midiWorkspace.CurrentSnapshot.CurrentLyric);
        _midiSurface ??= CreateMidiSurface(_midiInfoControl, _midiWorkspace);
        _form.ShowStandaloneSurface(_midiSurface, retainForReuse: true);
        Size requiredMidiSize = _midiWorkspace.MinimumReadableSurfaceSize;
        _form.EnsureStandaloneSurfaceFits(new Size(requiredMidiSize.Width,
            requiredMidiSize.Height + (_midiInfoControl?.Height ?? 0)));
        _midiWorkspace.SetMonitorRefreshActive(true);
        UpdateSpectrumMonitorEnabled();
        if (autoPlay) _midiWorkspace.Play();
        SetStatus(AppLocalization.Current.Format("player.status.midiLoaded", item.DisplayName, _midiWorkspace.LocalizedStatusMessage));
    }

    private MidiWorkspaceControl CreateMidiWorkspace()
    {
        var workspace = new MidiWorkspaceControl(_audioOutput, _settingsStore.Current.MidiDisplayModeId);
        workspace.SetSoundFontGainResolver(ResolveSoundFontGain);
        workspace.DisplayModeChanged += SaveMidiDisplayMode;
        workspace.PcmViewRequested += show =>
        {
            if (!show) RestoreMidiDisplay();
            else if (PcmAvailable && IsMidiCurrent)
            {
                if (_visualizerMode == SpectrumVisualizerMode.Off)
                    SetVisualizerMode(_selectedVisualizerModes.FirstOrDefault(mode => mode != StandaloneVisualizerIdentity.Off)
                        ?? StandaloneVisualizerIdentity.NeonSpectrum);
                else
                {
                    MidiPcmSelected = true;
                    ApplyCurrentVisualizerModeToVisibleSurfaces();
                }
            }
        };
        workspace.SetCentralClickSettings(_settingsStore.Current.CentralClickTogglesPlayback,
            _settingsStore.Current.DoubleClickTogglesFullscreen);
        workspace.SetMasterVolumePercent(_audioOutput.VolumePercent);
        workspace.SetTextEncoding(_settingsStore.Current.MidiTextEncoding);
        workspace.SetAvailableOutputChoices(BuildMidiOutputChoices(_settingsStore.Current));
        workspace.PlaybackToggleRequested += TogglePlayPause;
        workspace.FullscreenToggleRequested += _form.ToggleStandaloneFullscreen;
        workspace.OutputSelectionRequested += HandleMidiOutputSelectionRequested;
        if (!workspace.ApplyOutputSelection(_settingsStore.Current.MidiOutputSelection))
        {
            string failure = workspace.LocalizedStatusMessage;
            if (_settingsStore.CanWrite)
                _settingsStore.Save(_settingsStore.Current with { MidiOutputSelection = workspace.AppliedOutputSelection });
            workspace.RestoreAppliedOutputChoice();
            SetStatus(AppLocalization.Current.Format("player.status.savedMidiOutputUnavailable", failure));
        }
        workspace.RestoreAppliedOutputChoice();
        workspace.NaturalPlaybackEnded += HandleMidiPlaybackEnded;
        workspace.SnapshotUpdated += HandleMidiSnapshotUpdated;
        workspace.ChangeOutputRequested += ShowMidiSettings;
        return workspace;
    }

    private float ResolveSoundFontGain(string path, string loadedContentSha256)
    {
        try
        {
            if (SoundFontGainCalibration.TryResolveLinearGain(_settingsStore.Current, path,
                    loadedContentSha256, out float gain))
                return gain;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                   or System.Security.SecurityException)
        {
            SetStatus(AppLocalization.Current.Format("player.status.soundFontCalibrationLookupFailed", ex.Message));
            return 1f;
        }

        ScheduleSoundFontCalibration(path, loadedContentSha256);
        return 1f;
    }

    private void ScheduleSoundFontCalibration(string path)
        => ScheduleSoundFontCalibration(path, knownContentSha256: null);

    private void ScheduleSoundFontCalibration(string path, string? knownContentSha256)
    {
        if (_disposed || !_settingsStore.CanWrite || string.IsNullOrWhiteSpace(path)
            || (knownContentSha256 is not null && !SoundFontGainCalibration.IsSha256(knownContentSha256))
            || !_settingsStore.Current.SoundFontPaths.Contains(path, StringComparer.OrdinalIgnoreCase)) return;

        string fullPath;
        try { fullPath = Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return; }
        if (!_soundFontRegistrations.TryCapture(fullPath, out long registrationGeneration)) return;

        var request = new SoundFontCalibrationRequest(registrationGeneration, knownContentSha256?.ToUpperInvariant());
        if (!_soundFontCalibrationRequests.TryStartOrQueue(fullPath, request)) return;
        StartSoundFontCalibrationWorker(fullPath, request);
    }

    private void StartSoundFontCalibrationWorker(string path, SoundFontCalibrationRequest request)
        => _ = MeasureAndPersistSoundFontCalibrationAsync(path, request, _soundFontCalibrationShutdown.Token);

    private async Task MeasureAndPersistSoundFontCalibrationAsync(string path,
        SoundFontCalibrationRequest request, CancellationToken cancellationToken)
    {
        SoundFontCalibrationWorkerResult result;
        try
        {
            result = await SoundFontGainCalibration.MeasureAndVerifyAsync(path, request.KnownContentSha256,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _soundFontCalibrationRequests.Discard(path, request);
            return;
        }
        catch (Exception ex)
        {
            result = new SoundFontCalibrationWorkerResult(request.KnownContentSha256, null, null, ex.Message);
        }

        void CompleteOnUiThread()
        {
            SoundFontCalibrationQueueCompletion completion = _soundFontCalibrationRequests.Complete(path,
                request, result.StartContentSha256, result.CurrentContentSha256);
            if (completion.Kind == SoundFontCalibrationQueueCompletionKind.Stale) return;

            if (completion.Kind == SoundFontCalibrationQueueCompletionKind.MeasurePending)
            {
                SoundFontCalibrationRequest nextRequest = completion.NextRequest!.Value;
                if (_disposed || cancellationToken.IsCancellationRequested)
                {
                    _soundFontCalibrationRequests.Discard(path, nextRequest);
                    return;
                }

                if (!_soundFontRegistrations.IsCurrent(path, nextRequest.RegistrationGeneration)
                    || !_soundFontRegistrations.IsRegistered(path))
                {
                    _soundFontCalibrationRequests.Discard(path, nextRequest);
                    if (_soundFontRegistrations.IsRegistered(path))
                        ScheduleSoundFontCalibration(path, result.CurrentContentSha256);
                    return;
                }

                StartSoundFontCalibrationWorker(path, nextRequest);
                return;
            }

            if (_disposed || cancellationToken.IsCancellationRequested) return;
            if (!_soundFontRegistrations.IsCurrent(path, request.RegistrationGeneration))
            {
                if (_soundFontRegistrations.IsRegistered(path))
                    ScheduleSoundFontCalibration(path, result.CurrentContentSha256);
                return;
            }

            if (!_soundFontRegistrations.IsRegistered(path)) return;

            bool contentChanged = result.StartContentSha256 is not null
                && result.CurrentContentSha256 is not null
                && !string.Equals(result.StartContentSha256, result.CurrentContentSha256,
                    StringComparison.OrdinalIgnoreCase);
            if (contentChanged)
            {
                ScheduleSoundFontCalibration(path, result.CurrentContentSha256);
                return;
            }

            SoundFontGainProfile? profile = result.Profile;
            if (profile is null)
            {
                if (result.StartContentSha256 is null && result.CurrentContentSha256 is not null)
                {
                    ScheduleSoundFontCalibration(path, result.CurrentContentSha256);
                    return;
                }
                if (!string.IsNullOrWhiteSpace(result.Failure))
                    SetStatus(AppLocalization.Current.Format("player.status.soundFontCalibrationMeasureFailed", result.Failure));
                return;
            }

            if (result.CurrentContentSha256 is null
                || !string.Equals(profile.SoundFontSha256, result.StartContentSha256, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(profile.SoundFontSha256, result.CurrentContentSha256, StringComparison.OrdinalIgnoreCase))
            {
                if (result.CurrentContentSha256 is not null)
                    ScheduleSoundFontCalibration(path, result.CurrentContentSha256);
                else
                    SetStatus(AppLocalization.Current.Format("player.status.soundFontCalibrationContentMismatch", result.Failure));
                return;
            }

            try
            {
                StandalonePlayerSettings current = _settingsStore.Current;
                List<SoundFontGainProfile> profiles = (current.SoundFontGainProfiles ?? [])
                    .Where(candidate => !string.Equals(candidate.ReferenceVersion, profile.ReferenceVersion, StringComparison.Ordinal)
                        || !string.Equals(candidate.SoundFontSha256, profile.SoundFontSha256, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                profiles.Add(profile);
                _settingsStore.Save(current with { SoundFontGainProfiles = profiles });
                if (SoundFontGainCalibration.TryResolveLinearGain(_settingsStore.Current, path,
                        profile.SoundFontSha256, out float nextStartGain))
                    _midiWorkspace?.SetSoundFontGainForNextStart(path, profile.SoundFontSha256, nextStartGain);
                SetStatus(AppLocalization.Current.Format("player.status.soundFontCalibrationSaved", Path.GetFileName(path), profile.GainDb));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                       or NotSupportedException)
            {
                SetStatus(AppLocalization.Current.Format("player.status.soundFontCalibrationSaveFailed", ex.Message));
            }
        }

        if (_form.IsDisposed || !_form.IsHandleCreated)
        {
            _soundFontCalibrationRequests.Discard(path, request);
            return;
        }
        try { _form.BeginInvoke((Action)CompleteOnUiThread); }
        catch (ObjectDisposedException)
        {
            _soundFontCalibrationRequests.Discard(path, request);
        }
        catch (InvalidOperationException)
        {
            _soundFontCalibrationRequests.Discard(path, request);
        }
    }

    private void SaveMidiDisplayMode(string modeId)
    {
        string normalizedModeId = MidiDisplayModeIds.Normalize(modeId);
        StandalonePlayerSettings current = _settingsStore.Current;
        if (string.Equals(current.MidiDisplayModeId, normalizedModeId, StringComparison.Ordinal)) return;
        if (!_settingsStore.CanWrite)
        {
            SetStatus(AppLocalization.Current.Format("player.status.midiDisplayModeSaveProtected", _settingsStore.ReadError));
            return;
        }

        try
        {
            _settingsStore.Save(current with { MidiDisplayModeId = normalizedModeId });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            SetStatus(AppLocalization.Current.Format("player.status.midiDisplayModeSaveFailed", ex.Message));
        }
    }

    private static IReadOnlyList<(string Key, string Label)> BuildMidiOutputChoices(StandalonePlayerSettings settings)
    {
        var choices = new List<(string Key, string Label)> { ("system-default", AppLocalization.Current.Get("player.settings.midiOutputSystemDefault")) };
        try
        {
            choices.AddRange(MidiPlaybackSession.EnumerateMidiOutputs()
                .Select(device => ($"device:{device.Name}", AppLocalization.Current.Format("player.settings.midiOutputDevice", device.Name))));
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Registered software outputs remain available if device enumeration fails.
        }
        AddMidiFileOutputChoices(choices, settings.SoundFontPaths, "sf2", AppLocalization.Current.Get("player.settings.soundFontLabel"));
        AddMidiFileOutputChoices(choices, settings.SfzPaths, "sfz", AppLocalization.Current.Get("player.settings.sfzLabel"));
        return choices.DistinctBy(choice => choice.Key, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static void AddMidiFileOutputChoices(
        List<(string Key, string Label)> choices,
        IEnumerable<string> paths,
        string keyPrefix,
        string labelPrefix)
    {
        string[] fullPaths = paths.Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var counts = fullPaths.GroupBy(path => Path.GetFileName(path) ?? path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
        foreach (string path in fullPaths)
        {
            string fileName = Path.GetFileName(path) ?? path;
            string label = counts[fileName] > 1
                ? AppLocalization.Current.Format("player.settings.midiFileOutputWithFolder", labelPrefix, fileName, Path.GetFileName(Path.GetDirectoryName(path)))
                : AppLocalization.Current.Format("player.settings.midiFileOutput", labelPrefix, fileName);
            choices.Add(($"{keyPrefix}:{path}", label));
        }
    }

    private void HandleMidiOutputSelectionRequested(string selection)
    {
        MidiWorkspaceControl? workspace = _midiWorkspace;
        if (workspace is null) return;
        CancelAudioDspPreview();
        ClearSpectrum();
        if (!workspace.ApplyOutputSelection(selection))
        {
            string reason = workspace.LocalizedStatusMessage;
            workspace.RestoreAppliedOutputChoice();
            SetStatus(AppLocalization.Current.Format("player.status.midiOutputSwitchFailed", reason));
            return;
        }

        if (_settingsStore.CanWrite)
        {
            try { _settingsStore.Save(_settingsStore.Current with { MidiOutputSelection = workspace.AppliedOutputSelection }); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                SetStatus(AppLocalization.Current.Format("player.status.midiOutputChangedButNotSaved", ex.Message));
            }
        }
        RefreshTransport();
        SetStatus(AppLocalization.Current.Format("player.status.midiOutputChanged", workspace.CurrentSnapshot.OutputDescription));
    }

    private Control CreateMidiSurface(StandaloneMediaInfoControl info, MidiWorkspaceControl workspace)
    {
        ConfigureMediaInfoInput(info, _settingsStore.Current);
        Size workspaceSize = workspace.MinimumReadableSurfaceSize;
        int infoHeight = Math.Clamp(info.GetPreferredSize(new Size(workspaceSize.Width, 0)).Height, 80, 180);
        info.AutoSize = false;
        info.Height = infoHeight;
        workspace.MinimumSize = Size.Empty;
        workspace.Size = Size.Empty;
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            MinimumSize = Size.Empty,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.FromArgb(17, 21, 27),
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            GrowStyle = TableLayoutPanelGrowStyle.FixedSize
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        info.Dock = DockStyle.Top;
        workspace.Dock = DockStyle.Fill;
        layout.Controls.Add(info, 0, 0);
        layout.Controls.Add(workspace, 0, 1);
        return layout;
    }

    private void HandleMidiSnapshotUpdated(MidiPlaybackSnapshot snapshot)
    {
        if (_current?.Kind != StandaloneMediaKind.Midi || _midiInfoControl is null) return;
        string title = string.IsNullOrWhiteSpace(_current.DisplayName)
            ? Path.GetFileNameWithoutExtension(_current.Path)
            : _current.DisplayName;
        _midiInfoControl.SetInfo(title, null, null, snapshot.CurrentLyric);
    }

    private void SetCommonVolume(int volumePercent)
    {
        _audioOutput.SetVolume(volumePercent);
        _midiWorkspace?.SetMasterVolumePercent(volumePercent);
        _form.SetStandaloneVideoVolume(volumePercent);
    }

    private void HandleStandaloneVideoVolumeChanged(int volumePercent) => SetCommonVolume(volumePercent);

    internal void SkipVideo(int seconds)
    {
        switch (_current?.Kind)
        {
            case StandaloneMediaKind.Audio when _audioSession is not null:
                _audioSession.Seek(_audioSession.PositionSeconds + seconds);
                break;
            case StandaloneMediaKind.Midi when _midiWorkspace is not null:
                _midiWorkspace.Seek(_midiWorkspace.PositionSeconds + seconds);
                break;
            case StandaloneMediaKind.Video:
                _form.SeekStandaloneVideoBySeconds(seconds);
                break;
        }
        RefreshTransport();
    }

    private void SetVideoPlaybackRate(double rate)
    {
        if (_current?.Kind == StandaloneMediaKind.Video && !_form.SetStandaloneVideoPlaybackRate(rate))
            SetStatus(AppLocalization.Current.Format("player.status.videoPlaybackRateFailed", rate));
    }

    internal void PlayPrevious() => Previous();

    internal void PlayNext() => Next();

    internal bool CanPlayPrevious => _queue.CurrentIndex > 0;

    internal bool CanPlayNext => _queue.CurrentIndex >= 0 && _queue.CurrentIndex < _queue.Entries.Count - 1;

    internal int PlaybackMenuSeekStepSeconds
        => _current?.Kind == StandaloneMediaKind.Video ? _form.StandaloneVideoSkipSeconds : 10;

    internal bool CanSeekCurrentMedia => _current?.Kind switch
    {
        StandaloneMediaKind.Audio => _audioSession?.DurationSeconds > 0,
        StandaloneMediaKind.Midi => _midiWorkspace?.DurationSeconds > 0,
        StandaloneMediaKind.Video => _form.GetStandaloneVideoDurationMilliseconds() > 0,
        _ => false
    };

    internal IReadOnlyList<double> AvailablePlaybackRates => _current?.Kind switch
    {
        StandaloneMediaKind.Midi when _midiWorkspace is not null => [0.5d, 0.75d, 1d, 1.25d, 1.5d, 2d],
        StandaloneMediaKind.Video => _form.StandaloneVideoSupportedRates,
        _ => []
    };

    internal double CurrentPlaybackRate => _current?.Kind switch
    {
        StandaloneMediaKind.Midi => _midiWorkspace?.PlaybackSpeed ?? 1d,
        StandaloneMediaKind.Video => _form.StandaloneVideoPlaybackRate,
        _ => 1d
    };

    internal void SetPlaybackRate(double rate)
    {
        if (!double.IsFinite(rate) || !AvailablePlaybackRates.Contains(rate)) return;
        switch (_current?.Kind)
        {
            case StandaloneMediaKind.Midi:
                _midiWorkspace?.SetPlaybackSpeed(rate);
                RefreshTransport();
                break;
            case StandaloneMediaKind.Video:
                SetVideoPlaybackRate(rate);
                RefreshTransport();
                break;
        }
    }

    private void Play()
    {
        if (_current is null) return;
        switch (_current.Kind)
        {
            case StandaloneMediaKind.Audio:
                if (_audioSession is null) LoadCurrentItem(); else _audioSession.Play();
                break;
            case StandaloneMediaKind.Midi:
                _midiWorkspace?.Play();
                break;
            case StandaloneMediaKind.Image:
                StartImageSlideshowTimer();
                break;
            case StandaloneMediaKind.Video:
                _form.PlayStandaloneVideoPlayback();
                break;
        }
        RefreshTransport();
    }

    private void Pause()
    {
        switch (_current?.Kind)
        {
            case StandaloneMediaKind.Audio:
                _audioSession?.Pause();
                break;
            case StandaloneMediaKind.Midi:
                _midiWorkspace?.Pause();
                break;
            case StandaloneMediaKind.Video:
                if (_form.IsStandalonePlayer
                    && _form.StandaloneVideoPlaybackState == MidFD.ViewerIpc.ViewerVideoPlaybackState.Playing)
                    _form.ToggleStandaloneVideoPlayback();
                break;
            case StandaloneMediaKind.Image:
                PauseImageSlideshowTimer();
                SetStatus(AppLocalization.Current.Format("player.status.slideshowPausedRemaining", _imageSlideshowRemainingSeconds));
                break;
        }
        RefreshTransport();
    }

    internal void Stop()
    {
        ClearSpectrum();
        CancelAudioDspPreview();
        switch (_current?.Kind)
        {
            case StandaloneMediaKind.Audio: _audioSession?.Stop(); break;
            case StandaloneMediaKind.Midi: _midiWorkspace?.Stop(); break;
            case StandaloneMediaKind.Video: _form.StopStandaloneVideoPlayback(); break;
            case StandaloneMediaKind.Image:
                _imageSlideshowStartedAt = 0;
                _imageSlideshowRemainingSeconds = _slideshowIntervalSeconds;
                _slideshowPaused = true;
                SetStatus(AppLocalization.Current.Get("player.status.slideshowStopped"));
                break;
        }
        RefreshTransport();
    }

    internal void Seek(double fraction)
    {
        double position = 0;
        switch (_current?.Kind)
        {
            case StandaloneMediaKind.Audio when _audioSession is not null:
                position = _audioSession.DurationSeconds * fraction;
                _audioSession.Seek(position);
                break;
            case StandaloneMediaKind.Midi when _midiWorkspace is not null:
                position = _midiWorkspace.DurationSeconds * fraction;
                _midiWorkspace.Seek(position);
                break;
            case StandaloneMediaKind.Video:
                long duration = _form.GetStandaloneVideoDurationMilliseconds();
                position = duration * fraction;
                _form.SeekStandaloneVideoToMilliseconds((long)position);
                break;
        }
        RefreshTransport();
    }

    internal void TogglePlayPause()
    {
        bool playing = _current?.Kind switch
        {
            StandaloneMediaKind.Audio => _audioSession?.IsPlaying == true,
            StandaloneMediaKind.Midi => _midiWorkspace?.IsPlaying == true,
            StandaloneMediaKind.Video => _form.StandaloneVideoPlaybackState == MidFD.ViewerIpc.ViewerVideoPlaybackState.Playing,
            StandaloneMediaKind.Image => _imageSlideshowStartedAt != 0,
            _ => false
        };
        if (playing) Pause(); else Play();
    }

    private void StopCurrentMedia()
    {
        ClearSpectrum();
        if (!IsMidiCurrent) MidiPcmSelected = false;
        CancelAudioDspPreview();
        _audioSession?.Dispose();
        _audioSession = null;
        _midiWorkspace?.SetMonitorRefreshActive(false);
        _midiWorkspace?.Stop();
    }

    private void HandleAudioPlaybackEnded(long generation) => AdvanceAfterNaturalEnd(generation);
    private void HandleMidiPlaybackEnded(long generation) => AdvanceAfterNaturalEnd(generation);

    private void HandleVideoPlaybackState(long requestId, MidFD.ViewerIpc.ViewerVideoPlaybackState state)
    {
        if (state == MidFD.ViewerIpc.ViewerVideoPlaybackState.Ended)
            AdvanceAfterNaturalEnd(requestId);
    }

    private void AdvanceAfterNaturalEnd(long generation)
    {
        if (_disposed || generation != _activeGeneration || _queueGenerationForCurrent != _queue.Generation) return;
        if (_form.IsDisposed || !_form.IsHandleCreated) return;
        if (_form.InvokeRequired)
        {
            try { _form.BeginInvoke((Action)(() => AdvanceAfterNaturalEnd(generation))); }
            catch (InvalidOperationException) { }
            return;
        }

        ClearSpectrum();
        StandalonePlaybackQueue.QueueEntry? next = _queue.AdvanceAfterNaturalEnd(_queueGenerationForCurrent);
        while (next is not null && next.Item.Kind == StandaloneMediaKind.Image && !_slideshowEnabled)
            next = _queue.AdvanceAfterNaturalEnd(_queue.Generation);
        if (next is null)
        {
            RefreshPlaylist();
            RefreshQueue();
            _imageSlideshowStartedAt = 0;
            SetStatus(AppLocalization.Current.Get("player.status.playlistEndReached"));
            return;
        }
        LoadCurrentItem();
    }

    private void HandleViewerMediaLoadCompleted(string path, long requestId, bool success, bool cancelled)
    {
        if (requestId != _activeGeneration || cancelled) return;
        if (!success)
        {
            MarkLoadFailure(path, AppLocalization.Current.Get("player.error.imageVideoLoadFailedKept"));
            return;
        }
        if (_current?.Kind == StandaloneMediaKind.Image && _slideshowEnabled && _currentAutoPlay)
            StartImageSlideshowTimer();
        if (_current?.Kind == StandaloneMediaKind.Video && _pendingVideoRestoreSeconds is double videoPosition)
        {
            _form.SeekStandaloneVideoToMilliseconds((long)(videoPosition * 1000));
            _pendingVideoRestoreSeconds = null;
            if (_currentAutoPlay) _form.PlayStandaloneVideoPlayback();
            RefreshTransport();
        }
        if (_current?.Kind == StandaloneMediaKind.Video && _settingsStore.Current.OpenVideosFullscreen)
            _form.EnterStandaloneVideoFullscreen();
    }

    private void MarkLoadFailure(string path, string message)
    {
        _failedPath = path;
        RefreshPlaylist();
        SetStatus(AppLocalization.Current.Format("player.status.mediaLoadFailedKept", message));
    }

    private void RefreshPlaylist()
    {
        if (_sameKindSwitchPresentationGeneration is not null) return;
        Guid? activeEntryId = _queue.Current is { Source: PlaybackQueueSource.EditablePlaylist } entry
            ? entry.Item.EntryId
            : null;
        _chrome.SetItems(_playlist.Items, _playlist.CurrentIndex, activeEntryId, _failedPath);
    }

    private void RefreshQueue()
    {
        if (_sameKindSwitchPresentationGeneration is not null) return;
        _chrome.Playlist.SetQueueItems(_queue.Entries, _queue.SelectedIndex, _queue.CurrentIndex);
    }

    private void LoadEmptyState(string status)
    {
        long generation = ++_activeGeneration;
        _current = null;
        _failedPath = null;
        StopCurrentMedia();
        _imageSlideshowStartedAt = 0;
        _ = ClearEmptyStateAsync(generation, status);
    }

    private async Task ClearEmptyStateAsync(long generation, string status)
    {
        await _form.ClearStandaloneMediaAsync();
        if (_disposed || generation != _activeGeneration) return;
        _form.SetStandaloneTitle(string.Empty);
        SetStatus(status);
        RefreshTransport();
    }

    private void TickImageSlideshow()
    {
        if (_disposed || _current?.Kind != StandaloneMediaKind.Image || !_slideshowEnabled
            || _slideshowPaused || _imageSlideshowStartedAt == 0) return;
        double elapsed = Stopwatch.GetElapsedTime(_imageSlideshowStartedAt).TotalSeconds;
        if (elapsed < _imageSlideshowRemainingSeconds) return;
        long generation = _activeGeneration;
        _imageSlideshowStartedAt = 0;
        AdvanceAfterNaturalEnd(generation);
    }

    private void StartImageSlideshowTimer()
    {
        if (!_slideshowEnabled || _current?.Kind != StandaloneMediaKind.Image) return;
        if (_imageSlideshowRemainingSeconds <= 0) _imageSlideshowRemainingSeconds = _slideshowIntervalSeconds;
        _slideshowPaused = false;
        _imageSlideshowStartedAt = Stopwatch.GetTimestamp();
        SetStatus(AppLocalization.Current.Format("player.status.slideshowNextInSeconds", _imageSlideshowRemainingSeconds));
    }

    private void PauseImageSlideshowTimer()
    {
        if (_imageSlideshowStartedAt == 0) return;
        double elapsed = Stopwatch.GetElapsedTime(_imageSlideshowStartedAt).TotalSeconds;
        _imageSlideshowRemainingSeconds = Math.Max(0, _imageSlideshowRemainingSeconds - elapsed);
        _imageSlideshowStartedAt = 0;
        _slideshowPaused = true;
    }

    private void RefreshTransport()
    {
        if (_disposed || _sameKindSwitchPresentationGeneration is not null) return;
        ApplyCurrentVisualizerModeToVisibleSurfaces();
        bool equalizerAvailable = _current?.Kind == StandaloneMediaKind.Audio && _audioSession is not null;
        if (_current?.Kind == StandaloneMediaKind.Midi && _midiWorkspace is not null)
            equalizerAvailable = _midiWorkspace.CurrentSnapshot.OutputMode is MidiOutputMode.SoundFont or MidiOutputMode.Sfz;
        _chrome.SetAudioOptionsAvailable(equalizerAvailable);
        _form.SetStandaloneEqualizerAvailable(equalizerAvailable);
        bool contextPlaying = _current?.Kind switch
        {
            StandaloneMediaKind.Audio => _audioSession?.IsPlaying == true,
            StandaloneMediaKind.Midi => _midiWorkspace?.IsPlaying == true,
            StandaloneMediaKind.Video => _form.StandaloneVideoPlaybackState == MidFD.ViewerIpc.ViewerVideoPlaybackState.Playing,
            StandaloneMediaKind.Image => _imageSlideshowStartedAt != 0,
            _ => false
        };
        StandaloneContextKind? contextKind = _current?.Kind switch
        {
            StandaloneMediaKind.Audio => StandaloneContextKind.Audio,
            StandaloneMediaKind.Image => StandaloneContextKind.Image,
            StandaloneMediaKind.Midi => StandaloneContextKind.Midi,
            StandaloneMediaKind.Video => StandaloneContextKind.Video,
            _ => null
        };
        _form.SetStandaloneCentralContextAvailability(contextKind, _current is not null && _failedPath is null, contextPlaying);
        switch (_current?.Kind)
        {
            case StandaloneMediaKind.Audio when _audioSession is not null:
                if (_audioSpectrumControl is { IsDisposed: false, Visible: true })
                    _audioSpectrumControl.SetPcmMode();
                StandaloneAudioSnapshot audio = _audioSession.Snapshot();
                _form.SetStandalonePlaybackRateOptions([1d], 1d, null);
                _form.SetStandaloneTransportState(true, true, audio.IsPlaying, audio.DurationSeconds > 0,
                    audio.PositionSeconds, audio.DurationSeconds, _failedPath is null ? audio.Status : _currentStatus);
                break;
            case StandaloneMediaKind.Midi when _midiWorkspace is not null:
                _form.SetStandalonePlaybackRateOptions([0.5d, 0.75d, 1d, 1.25d, 1.5d, 2d], _midiWorkspace.PlaybackSpeed, _midiWorkspace.SetPlaybackSpeed);
                _form.SetStandaloneTransportState(true, _midiWorkspace.DurationSeconds > 0, _midiWorkspace.IsPlaying,
                    _midiWorkspace.DurationSeconds > 0, _midiWorkspace.PositionSeconds, _midiWorkspace.DurationSeconds,
                    _failedPath is null ? _midiWorkspace.LocalizedStatusMessage : _currentStatus);
                break;
            case StandaloneMediaKind.Video:
                _form.SetStandalonePlaybackRateOptions(null, _form.StandaloneVideoPlaybackRate, null);
                _form.SetStandaloneTransportState(false, false, false, false, 0, 0, null);
                break;
            case StandaloneMediaKind.Image:
                _form.SetStandalonePlaybackRateOptions(null, 1d, null);
                _form.SetStandaloneTransportState(true, true, _imageSlideshowStartedAt != 0,
                    false, 0, _slideshowEnabled ? _slideshowIntervalSeconds : 0, _currentStatus);
                break;
            default:
                _form.SetStandalonePlaybackRateOptions(null, 1d, null);
                _form.SetStandaloneTransportState(true, false, false, false, 0, 0, _currentStatus);
                break;
        }
    }

    private void SetStatus(string message)
    {
        if (_disposed) return;
        _currentStatus = message;
        if (_sameKindSwitchPresentationGeneration is null)
            _form.SetStandaloneStatus(message);
    }

    private void ApplyViewerSettings(StandalonePlayerSettings settings)
    {
        bool integrated = _form.IsMidFdIntegratedPlayback;
        _form.ApplyStandalonePlayerSettings(_inheritedViewerSettings,
            !integrated, settings.ImageFitLimitWidth, settings.ImageFitLimitHeight,
            !integrated, settings.VideoSeekStepSeconds, settings.VideoSkipSeconds,
            !integrated, settings.SusiePlugins, settings.FrameSaveDirectory);
    }

    private void SetReplayGainMode(ReplayGainMode mode)
    {
        _replayGainMode = mode;
        _audioSession?.SetReplayGainMode(mode);
        SaveCurrentSettings();
        RefreshTransport();
    }

    internal void ShowAudioOptions()
    {
        CancelAudioDspPreview();
        using var dialog = new AudioOptionsDialog(
            _audioOutput,
            _audioOutput.ConfiguredDeviceId,
            _audioOutput.ExclusiveMode,
            _audioOutput.LatencyMilliseconds,
            _audioOutput.Dsp.Settings,
            AudioOptionsDialog.InitialPage.Output,
            HasPcmPlaybackForPreview(),
            CreateAudioDspPreviewActions(), outputOnly: true);
        if (dialog.ShowDialog(_form) != DialogResult.OK) return;
        _audioOutput.ConfigureOutput(dialog.DeviceId, dialog.UseExclusiveMode, dialog.LatencyMilliseconds);
        DspPipelineSettings settings = dialog.DspSettings;
        _audioOutput.Dsp.SetSettings(settings);
        _audioDspControl.SetCommittedSettings(settings);
        SaveCurrentSettings();
        SetStatus(AppLocalization.Current.Get("player.status.audioOutputSettingsSaved"));
    }

    internal void ToggleEqualizerPanel() => _form.ToggleStandaloneEqualizer();

    private void ApplyEqualizerSettings(ParametricEqualizerSettings equalizer)
    {
        DspPipelineSettings current = _audioOutput.Dsp.Settings;
        _audioOutput.Dsp.SetSettings(current with { Equalizer = equalizer });
        _audioDspControl.SetCommittedSettings(_audioOutput.Dsp.Settings);
        if (_current?.Kind == StandaloneMediaKind.Midi && _midiWorkspace?.CurrentSnapshot.OutputMode == MidiOutputMode.MidiDevice)
            SetStatus(AppLocalization.Current.Get("player.status.equalizerNotAppliedToMidiDevice"));
    }

    private void SaveEqualizerSettings() => SaveCurrentSettings();

    internal string VisualizerIntensity { get; private set; } = "standard";
    internal bool IsMidiCurrent => _current?.Kind == StandaloneMediaKind.Midi;
    internal bool MidiPcmSelected { get; private set; }
    internal bool PcmAvailable => !_disposed && _failedPath is null && (_current?.Kind switch
    {
        StandaloneMediaKind.Audio => _audioSession is not null,
        StandaloneMediaKind.Midi => _midiWorkspace?.SoftwareOutput == true,
        _ => false
    });

    internal void SetVisualizerIntensity(string intensity)
    {
        VisualizerIntensity = StandalonePlayerSettings.NormalizeIntensity(intensity);
        ApplyCurrentVisualizerModeToVisibleSurfaces();
        SaveCurrentSettings();
    }

    internal void RestoreMidiDisplay()
    {
        MidiPcmSelected = false;
        ApplyCurrentVisualizerModeToVisibleSurfaces();
    }

    private SpectrumVisualizerControl? PlayingSpectrum =>
        !PcmAvailable || _visualizerMode == SpectrumVisualizerMode.Off || _sameKindSwitchPresentationGeneration != null
            ? null
            : IsMidiCurrent
                ? MidiPcmSelected && _midiWorkspace?.SoftwarePlaying == true ? _midiWorkspace.Spectrum : null
                : _audioSession?.IsPlaying == true ? _audioSpectrumControl : null;

    private sealed record SpectrumRoute(SpectrumVisualizerControl Control, long Generation, int ResetVersion, SpectrumVisualizerMode Mode);
    private volatile SpectrumRoute? _spectrumRoute;
    private int _framePending;

    private void ClearSpectrum()
    {
        var old = _spectrumRoute;
        _spectrumRoute = null;
        if (!_disposed) _spectrumMonitor.SetEnabled(false);
        if (old?.Control is { IsDisposed: false } control) control.ClearFrame();
        bool keepMidiAutoCycle = IsMidiCurrent && MidiPcmSelected && PcmAvailable
            && _sameKindSwitchPresentationGeneration is null
            && _visualizerCycleMode != StandaloneVisualizerIdentity.CycleFixed && _selectedVisualizerModes.Length > 1
            && _midiWorkspace?.SoftwarePlaying == true;
        if (!keepMidiAutoCycle) _visualizerWasPlaying = false;
    }

    private void HandlePcmSpectrumUpdated(AudioSpectrumFrame frame)
    {
        var route = _spectrumRoute;
        if (route is null || frame.Generation != route.Generation || frame.ResetVersion != route.ResetVersion
            || frame.ChannelCount == 0 || !_form.IsHandleCreated || Interlocked.Exchange(ref _framePending, 1) != 0) return;
        try
        {
            _form.BeginInvoke((Action)(() =>
            {
                Volatile.Write(ref _framePending, 0);
                if (_disposed || !ReferenceEquals(route, _spectrumRoute) || frame.Generation != _activeGeneration
                    || frame.ResetVersion != _audioOutput.SpectrumCapture.ResetVersion
                    || !ReferenceEquals(route.Control, PlayingSpectrum)
                    || route.Control.IsDisposed || !route.Control.WantsAudioFrames) return;
                route.Control.SetPcmFrame(frame);
            }));
        }
        catch (InvalidOperationException) { Volatile.Write(ref _framePending, 0); }
    }

    private void UpdateSpectrumMonitorEnabled()
    {
        if (_disposed) return;
        var target = PlayingSpectrum;
        int version = _audioOutput.SpectrumCapture.ResetVersion;
        if (target is not { IsDisposed: false, WantsAudioFrames: true } || _form.WindowState == FormWindowState.Minimized)
        {
            if (_spectrumRoute != null) ClearSpectrum();
            return;
        }
        if (_spectrumRoute is { } route && ReferenceEquals(target, route.Control)
            && route.Generation == _activeGeneration && route.ResetVersion == version && route.Mode == _visualizerMode) return;
        if (_spectrumRoute != null) ClearSpectrum();
        _spectrumRoute = new SpectrumRoute(target, _activeGeneration, version, _visualizerMode);
        _spectrumMonitor.SetEnabled(true);
    }

    internal void SetVisualizerMode(string name)
    {
        string? modeId = StandaloneVisualizerIdentity.NormalizeModeId(name);
        if (modeId is null) return;
        if (IsMidiCurrent)
        {
            if (!PcmAvailable) return;
            MidiPcmSelected = modeId != StandaloneVisualizerIdentity.Off;
        }
        _manualVisualizerMode = modeId;
        _visualizerMode = VisualizerModeFromName(_manualVisualizerMode);
        ApplyCurrentVisualizerModeToVisibleSurfaces();
        SaveCurrentSettings();
    }

    internal void SetVisualizerConfiguration(IReadOnlyList<string> modes, string cycleMode, int intervalSeconds)
    {
        _selectedVisualizerModes = NormalizeVisualizerModes(modes);
        bool wasAutomatic = _visualizerCycleMode != StandaloneVisualizerIdentity.CycleFixed;
        _visualizerCycleMode = StandaloneVisualizerIdentity.NormalizeCycleModeId(cycleMode)
            ?? StandaloneVisualizerIdentity.CycleFixed;
        if (wasAutomatic && _visualizerCycleMode == StandaloneVisualizerIdentity.CycleFixed)
            _visualizerMode = VisualizerModeFromName(_manualVisualizerMode);
        _visualizerCycleIntervalSeconds = intervalSeconds is 15 or 30 or 60 ? intervalSeconds : 15;
        _visualizerWasPlaying = false;
        _nextVisualizerCycleUtc = VisualizerClockUtc().AddSeconds(_visualizerCycleIntervalSeconds);
        ApplyCurrentVisualizerModeToVisibleSurfaces();
        SaveCurrentSettings();
    }

    private void TickVisualizerCycle()
    {
        bool midiPcmPlaying = IsMidiCurrent && MidiPcmSelected && PcmAvailable
            && _sameKindSwitchPresentationGeneration is null && _midiWorkspace?.SoftwarePlaying == true;
        bool playing = _form.WindowState != FormWindowState.Minimized && (IsMidiCurrent
            ? midiPcmPlaying
            : _current?.Kind == StandaloneMediaKind.Audio && _audioSession?.IsPlaying == true);
        if (!playing)
        {
            _visualizerWasPlaying = false;
            return;
        }
        if (_visualizerCycleMode == StandaloneVisualizerIdentity.CycleFixed || _selectedVisualizerModes.Length < 2) return;
        DateTime now = VisualizerClockUtc();
        if (!_visualizerWasPlaying || _nextVisualizerCycleUtc == default)
        {
            _visualizerWasPlaying = true;
            _nextVisualizerCycleUtc = now.AddSeconds(_visualizerCycleIntervalSeconds);
            return;
        }
        if (now < _nextVisualizerCycleUtc) return;
        string current = VisualizerNameFromMode(_visualizerMode);
        string next;
        if (_visualizerCycleMode == StandaloneVisualizerIdentity.CycleSequence)
        {
            int currentIndex = Array.IndexOf(_selectedVisualizerModes, current);
            next = _selectedVisualizerModes[(currentIndex + 1 + _selectedVisualizerModes.Length) % _selectedVisualizerModes.Length];
        }
        else
        {
            string[] choices = _selectedVisualizerModes.Where(name => !string.Equals(name, current, StringComparison.Ordinal)).ToArray();
            next = choices[_visualizerRandom.Next(choices.Length)];
        }
        _visualizerMode = VisualizerModeFromName(next);
        ApplyCurrentVisualizerModeToVisibleSurfaces();
        _nextVisualizerCycleUtc = now.AddSeconds(_visualizerCycleIntervalSeconds);
    }

    private void ApplyCurrentVisualizerModeToVisibleSurfaces()
    {
        bool midiAvailable = IsMidiCurrent && PcmAvailable;
        if (!midiAvailable) MidiPcmSelected = false;
        bool midiPcmVisible = midiAvailable && MidiPcmSelected && _visualizerMode != SpectrumVisualizerMode.Off;
        if (_midiWorkspace is { IsDisposed: false } workspace)
        {
            workspace.SetPcmAvailable(midiAvailable);
            workspace.SetPcmVisible(midiPcmVisible);
            ApplyVisualizerModeToVisibleControl(workspace.Spectrum, midiPcmVisible, _visualizerMode);
        }
        bool audioSurfaceVisible = _current?.Kind == StandaloneMediaKind.Audio
            && _audioSurfaceLayout is { IsDisposed: false, Visible: true };
        ApplyVisualizerModeToVisibleControl(_audioSpectrumControl, audioSurfaceVisible, _visualizerMode);
        UpdateAudioVisualizerLayout();
        UpdateSpectrumMonitorEnabled();
    }

    private void ApplyVisualizerModeToVisibleControl(SpectrumVisualizerControl? control,
        bool surfaceVisible, SpectrumVisualizerMode mode)
    {
        if (!surfaceVisible || control is null || control.IsDisposed) return;
        control.Intensity = VisualizerIntensity;
        if (control.DisplayMode == mode) return;
        control.SetDisplayMode(mode);
    }

    private void UpdateAudioVisualizerLayout()
    {
        if (_audioSurfaceLayout is null || _audioSurfaceLayout.IsDisposed
            || _audioSpectrumControl is null || _audioSpectrumControl.IsDisposed
            || _audioInfoControl is null || _audioInfoControl.IsDisposed)
            return;
        ApplyAudioVisualizerLayout(_audioSurfaceLayout, _audioInfoControl,
            _visualizerMode != SpectrumVisualizerMode.Off);
    }

    private static string[] NormalizeVisualizerModes(IEnumerable<string>? modes)
    {
        string[] result = (modes ?? [])
            .Select(StandaloneVisualizerIdentity.NormalizeModeId)
            .Where(static mode => mode is not null)
            .Select(static mode => mode!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return result.Length == 0 ? [StandaloneVisualizerIdentity.NeonSpectrum] : result;
    }

    private static SpectrumVisualizerMode VisualizerModeFromName(string name) => name switch
    {
        StandaloneVisualizerIdentity.Waveform => SpectrumVisualizerMode.Waveform,
        StandaloneVisualizerIdentity.Radial => SpectrumVisualizerMode.Radial,
        StandaloneVisualizerIdentity.NeonSpectrum => SpectrumVisualizerMode.NeonSpectrum,
        StandaloneVisualizerIdentity.Aurora => SpectrumVisualizerMode.Aurora,
        StandaloneVisualizerIdentity.PulseRing => SpectrumVisualizerMode.PulseRing,
        StandaloneVisualizerIdentity.Starfield => SpectrumVisualizerMode.Starfield,
        StandaloneVisualizerIdentity.Off => SpectrumVisualizerMode.Off,
        _ => SpectrumVisualizerMode.Spectrum
    };

    private static string VisualizerNameFromMode(SpectrumVisualizerMode mode) => mode switch
    {
        SpectrumVisualizerMode.Waveform => StandaloneVisualizerIdentity.Waveform,
        SpectrumVisualizerMode.Radial => StandaloneVisualizerIdentity.Radial,
        SpectrumVisualizerMode.NeonSpectrum => StandaloneVisualizerIdentity.NeonSpectrum,
        SpectrumVisualizerMode.Aurora => StandaloneVisualizerIdentity.Aurora,
        SpectrumVisualizerMode.PulseRing => StandaloneVisualizerIdentity.PulseRing,
        SpectrumVisualizerMode.Starfield => StandaloneVisualizerIdentity.Starfield,
        SpectrumVisualizerMode.Off => StandaloneVisualizerIdentity.Off,
        _ => StandaloneVisualizerIdentity.Spectrum
    };

    internal void ShowSettings() => ShowSettings(initialCategory: null);

    internal void ShowMidiSettings() => ShowSettings(initialCategory: "MIDI");

    private void ShowSettings(string? initialCategory)
    {
        if (_form.IsMidFdIntegratedPlayback && _hostedSettingsRequested is not null)
        {
            _hostedSettingsRequested(initialCategory);
            return;
        }
        if (!_settingsStore.CanWrite)
        {
            MessageBox.Show(_form,
                AppLocalization.Current.Format("player.dialog.settingsSaveBlockedExistingUnreadable", _settingsStore.Path, _settingsStore.ReadError),
                AppLocalization.Current.Get("player.dialog.settingsSaveFailedTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dialog = new StandalonePlayerSettingsDialog(
            _inheritedViewerSettings, _settingsStore.Current, _audioOutput, initialCategory,
            HasPcmPlaybackForPreview(), CreateAudioDspPreviewActions);
        if (dialog.ShowDialog(_form) != DialogResult.OK) return;
        StandalonePlayerSettings previousSettings = _settingsStore.Current;
        try
        {
            _settingsStore.Save(dialog.Result);
            ApplySettings(_settingsStore.Current);
            foreach (string path in _settingsStore.Current.SoundFontPaths
                         .Where(path => !previousSettings.SoundFontPaths.Contains(path, StringComparer.OrdinalIgnoreCase)))
                ScheduleSoundFontCalibration(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            MessageBox.Show(_form, ex.Message, AppLocalization.Current.Get("player.dialog.settingsSaveFailedTitle"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    internal StandalonePlaybackSettingsEditor CreateHostedSettingsEditor(
        System.Text.Json.JsonElement? payload, string viewerSettingsJson, string? initialCategory)
        => new(ImageViewerSettings.FromJson(viewerSettingsJson), StandalonePlayerSettingsStore.CreateHosted(payload, _ => { }), _audioOutput,
            initialCategory, HasPcmPlaybackForPreview(), CreateAudioDspPreviewActions, ownsAudioOutput: false);

    internal void ApplyHostedSettings(StandalonePlayerSettingsStore settingsStore, string viewerSettingsJson)
    {
        if (!_form.IsMidFdIntegratedPlayback)
            throw new InvalidOperationException("Hosted MidPlayer設定は統合再生画面にのみ適用できます。");
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentException.ThrowIfNullOrWhiteSpace(viewerSettingsJson);
        StandalonePlayerSettings previous = _settingsStore.Current;
        _settingsStore = settingsStore;
        _inheritedViewerSettings = ImageViewerSettings.FromJson(viewerSettingsJson);
        if (!_settingsStore.CanWrite) return;
        ApplySettings(_settingsStore.Current);
        foreach (string path in _settingsStore.Current.SoundFontPaths
                     .Where(path => !previous.SoundFontPaths.Contains(path, StringComparer.OrdinalIgnoreCase)))
            ScheduleSoundFontCalibration(path);
    }

    internal void ApplySettings(StandalonePlayerSettings settings)
    {
        VisualizerIntensity = StandalonePlayerSettings.NormalizeIntensity(settings.VisualizerIntensity);
        _soundFontRegistrations.Synchronize(settings.SoundFontPaths);
        CancelAudioDspPreview();
        bool intervalChanged = _slideshowIntervalSeconds != settings.SlideshowIntervalSeconds;
        _slideshowEnabled = settings.SlideshowEnabled;
        _slideshowIntervalSeconds = settings.SlideshowIntervalSeconds;
        _replayGainMode = settings.ReplayGainMode;
        _audioOutput.ConfigureOutput(settings.AudioDeviceId, settings.AudioExclusiveMode, settings.AudioLatencyMilliseconds);
        _audioOutput.SetVolume(settings.CommonVolumePercent);
        _audioOutput.Dsp.SetSettings(settings.DspSettings);
        _audioDspControl.SetCommittedSettings(settings.DspSettings);
        ApplyViewerSettings(settings);
        _form.SetStandaloneVideoVolume(settings.CommonVolumePercent);
        _form.SetStandalonePlaylistOpen(settings.PlaylistOpen);
        _audioSession?.SetReplayGainMode(settings.ReplayGainMode);
        _midiWorkspace?.SetMasterVolumePercent(settings.CommonVolumePercent);
        _midiWorkspace?.SetCentralClickSettings(settings.CentralClickTogglesPlayback,
            settings.DoubleClickTogglesFullscreen);
        _midiWorkspace?.SetAvailableOutputChoices(BuildMidiOutputChoices(settings));
        _midiWorkspace?.SetTextEncoding(settings.MidiTextEncoding);
        string? midiOutputFailure = null;
        if (_midiWorkspace is not null
            && !string.Equals(_midiWorkspace.AppliedOutputSelection, settings.MidiOutputSelection, StringComparison.OrdinalIgnoreCase)
            && !_midiWorkspace.ApplyOutputSelection(settings.MidiOutputSelection))
        {
            midiOutputFailure = _midiWorkspace.LocalizedStatusMessage;
            if (_settingsStore.CanWrite)
                _settingsStore.Save(_settingsStore.Current with { MidiOutputSelection = _midiWorkspace.AppliedOutputSelection });
        }
        _midiWorkspace?.RestoreAppliedOutputChoice();
        if (_audioInfoControl is not null) ConfigureMediaInfoInput(_audioInfoControl, settings);
        if (_midiInfoControl is not null) ConfigureMediaInfoInput(_midiInfoControl, settings);
        _form.SetStandaloneRecentFiles(settings.RememberRecentFiles ? settings.RecentFiles : []);
        if (_current?.Kind == StandaloneMediaKind.Image)
        {
            if (!_slideshowEnabled)
            {
                _imageSlideshowStartedAt = 0;
                _slideshowPaused = true;
            }
            else if (intervalChanged || _slideshowPaused || _imageSlideshowStartedAt == 0)
            {
                _imageSlideshowRemainingSeconds = _slideshowIntervalSeconds;
                StartImageSlideshowTimer();
            }
        }
        RefreshTransport();
        SetStatus(midiOutputFailure is null
            ? AppLocalization.Current.Get("player.status.settingsSaved")
            : AppLocalization.Current.Format("player.status.settingsSavedMidiOutputRetained", midiOutputFailure));
    }

    private bool HasPcmPlaybackForPreview()
        => _audioOutput.HasActivePcmProvider
            && (_current?.Kind == StandaloneMediaKind.Audio
                || (_current?.Kind == StandaloneMediaKind.Midi
                    && _midiWorkspace?.CurrentSnapshot.OutputMode is MidiOutputMode.SoundFont or MidiOutputMode.Sfz));

    private AudioDspPreviewActions CreateAudioDspPreviewActions()
    {
        long sessionId;
        lock (_dspPreviewGate)
        {
            _mainDspPreviewSessionId = 0;
            sessionId = ++_nextDspPreviewSessionId;
            _activeDspPreviewSessionId = sessionId;
            _audioOutput.Dsp.ClearPreviewSettings();
        }

        return new AudioDspPreviewActions(
            settings =>
            {
                lock (_dspPreviewGate)
                {
                    if (_disposed || _activeDspPreviewSessionId != sessionId) return;
                    _audioOutput.Dsp.SetPreviewSettings(settings);
                }
            },
            () =>
            {
                lock (_dspPreviewGate)
                {
                    if (_disposed || _activeDspPreviewSessionId != sessionId) return;
                    _audioOutput.Dsp.ClearPreviewSettings();
                }
            },
            () =>
            {
                lock (_dspPreviewGate)
                {
                    if (_activeDspPreviewSessionId != sessionId) return;
                    _audioOutput.Dsp.ClearPreviewSettings();
                    _activeDspPreviewSessionId = 0;
                }
            });
    }

    internal void CancelAudioDspPreview()
    {
        lock (_dspPreviewGate)
        {
            _activeDspPreviewSessionId = 0;
            _mainDspPreviewSessionId = 0;
            _audioOutput.Dsp.ClearPreviewSettings();
        }
        _audioDspControl?.ResetPreviewStateFromCommitted();
    }

    private void PreviewMainDspSettings(DspPipelineSettings settings)
    {
        lock (_dspPreviewGate)
        {
            if (_disposed) return;
            if (_mainDspPreviewSessionId == 0 || _activeDspPreviewSessionId != _mainDspPreviewSessionId)
            {
                _mainDspPreviewSessionId = ++_nextDspPreviewSessionId;
                _activeDspPreviewSessionId = _mainDspPreviewSessionId;
                _audioOutput.Dsp.ClearPreviewSettings();
            }
            _audioOutput.Dsp.SetPreviewSettings(settings);
        }
    }

    private void RestoreMainDspPreview()
    {
        lock (_dspPreviewGate)
        {
            if (_mainDspPreviewSessionId == 0 || _activeDspPreviewSessionId != _mainDspPreviewSessionId) return;
            _audioOutput.Dsp.ClearPreviewSettings();
        }
    }

    private void EndMainDspPreview()
    {
        lock (_dspPreviewGate)
        {
            if (_mainDspPreviewSessionId != 0 && _activeDspPreviewSessionId == _mainDspPreviewSessionId)
                _audioOutput.Dsp.ClearPreviewSettings();
            if (_activeDspPreviewSessionId == _mainDspPreviewSessionId) _activeDspPreviewSessionId = 0;
            _mainDspPreviewSessionId = 0;
        }
    }

    private void ApplyMainDspSettings(DspPipelineSettings settings)
    {
        EndMainDspPreview();
        _audioOutput.Dsp.SetSettings(settings);
        _audioDspControl.SetCommittedSettings(settings);
        SaveCurrentSettings();
    }

    private void SaveCurrentSettings(bool? playlistOpen = null)
    {
        if (!_settingsStore.CanWrite) return;
        try
        {
            StandalonePlayerSettings current = _settingsStore.Current;
            Dictionary<string, double> positions = new(current.PlaybackPositionsSeconds, StringComparer.OrdinalIgnoreCase);
            if (current.RememberPlaybackPosition && _current is not null)
            {
                double position = CurrentPositionSeconds();
                if (double.IsFinite(position) && position > 0)
                    positions[Path.GetFullPath(_current.Path)] = position;
                if (positions.Count > 100)
                    foreach (string key in positions.Keys.Take(positions.Count - 100).ToArray()) positions.Remove(key);
            }
            Rectangle windowBounds = _form.WindowState == FormWindowState.Normal ? _form.Bounds : _form.RestoreBounds;
            _settingsStore.Save(current with
            {
                PlaylistOpen = playlistOpen ?? _settingsStore.Current.PlaylistOpen,
                SlideshowEnabled = _slideshowEnabled,
                SlideshowIntervalSeconds = _slideshowIntervalSeconds,
                PlaybackPositionsSeconds = positions,
                WindowX = windowBounds.X,
                WindowY = windowBounds.Y,
                WindowWidth = windowBounds.Width,
                WindowHeight = windowBounds.Height,
                AudioDeviceId = _audioOutput.ConfiguredDeviceId,
                AudioExclusiveMode = _audioOutput.ExclusiveMode,
                AudioLatencyMilliseconds = _audioOutput.LatencyMilliseconds,
                CommonVolumePercent = _audioOutput.VolumePercent,
                ReplayGainMode = _replayGainMode,
                VisualizerModes = _selectedVisualizerModes.ToList(),
                VisualizerCurrentMode = _manualVisualizerMode,
                VisualizerIntensity = VisualizerIntensity,
                VisualizerCycleMode = _visualizerCycleMode,
                VisualizerCycleIntervalSeconds = _visualizerCycleIntervalSeconds,
                MidiDisplayModeId = _midiWorkspace?.DisplayModeId ?? current.MidiDisplayModeId,
                DspSettings = _audioOutput.Dsp.Settings.CreateSnapshot()
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            SetStatus(AppLocalization.Current.Format("player.status.settingsSaveFailed", ex.Message));
        }
    }

    private bool TryGetRememberedPosition(string path, out double position)
    {
        position = 0;
        if (!_settingsStore.Current.RememberPlaybackPosition) return false;
        string fullPath;
        try { fullPath = Path.GetFullPath(path); }
        catch { return false; }
        return _settingsStore.Current.PlaybackPositionsSeconds.TryGetValue(fullPath, out position)
            && double.IsFinite(position) && position > 0;
    }

    private double CurrentPositionSeconds() => _current?.Kind switch
    {
        StandaloneMediaKind.Audio => _audioSession?.PositionSeconds ?? 0,
        StandaloneMediaKind.Midi => _midiWorkspace?.PositionSeconds ?? 0,
        StandaloneMediaKind.Video => _form.GetStandaloneVideoPositionMilliseconds() / 1000d,
        _ => 0
    };

    private string DescribeAudioOutput()
    {
        string device = AppLocalization.Current.Get("player.audio.defaultDevice");
        if (_audioOutput.ConfiguredDeviceId is string deviceId)
        {
            try
            {
                device = _audioOutput.EnumerateDevices()
                    .FirstOrDefault(item => string.Equals(item.Id, deviceId, StringComparison.OrdinalIgnoreCase))?.Name
                    ?? deviceId;
            }
            catch { device = deviceId; }
        }
        string mode = AppLocalization.Current.Get(_audioOutput.ExclusiveMode ? "player.audio.exclusive" : "player.audio.shared");
        return AppLocalization.Current.Format("player.settings.audioOutputSummary", device, mode,
            _audioOutput.LatencyMilliseconds, _audioOutput.VolumePercent);
    }

    private void HandleFormClosed(object? sender, FormClosedEventArgs e) => SaveCurrentSettings();

    internal void ShowAudioOptionsMenu(Control anchor) => _chrome.ShowAudioMenu(anchor);

    private Control CreateAudioSurface(StandaloneMediaItem item, AudioMetadata? metadata)
    {
        var info = new StandaloneMediaInfoControl();
        string title = FirstCueValue(item.CueTitle, metadata?.Title, item.DisplayName)
            ?? Path.GetFileNameWithoutExtension(item.Path);
        string? artist = FirstCueValue(item.CuePerformer, metadata?.Artist);
        string? album = FirstCueValue(item.CueAlbum, metadata?.Album);
        info.SetInfo(title, artist, album, metadata?.Lyrics);
        _audioInfoControl = info;
        var spectrum = new SpectrumVisualizerControl { Dock = DockStyle.Fill, Margin = new Padding(12, 2, 12, 2) };
        spectrum.SetPcmMode();
        _audioSpectrumControl = spectrum;
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.FromArgb(17, 21, 27),
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(info, 0, 0);
        layout.Controls.Add(spectrum, 0, 1);
        spectrum.SetDisplayMode(_visualizerMode);
        _audioSurfaceLayout = layout;
        void UpdateInfoHeight() => ApplyAudioVisualizerLayout(layout, info,
            _visualizerMode != SpectrumVisualizerMode.Off);
        layout.SizeChanged += (_, _) => UpdateInfoHeight();
        info.SizeChanged += (_, _) => UpdateInfoHeight();
        UpdateInfoHeight();
        StandalonePlayerSettings settings = _settingsStore.Current;
        ConfigureMediaInfoInput(info, settings);
        return layout;
    }

    internal static void ApplyAudioVisualizerLayout(TableLayoutPanel layout,
        StandaloneMediaInfoControl info, bool visualizerEnabled)
    {
        if (layout.RowStyles.Count < 2) return;
        int totalHeight = Math.Max(0, layout.ClientSize.Height - layout.Padding.Vertical);
        int preferredInfoHeight = info.GetContentPreferredHeight(layout.ClientSize.Width);
        int maximumInfoHeight = visualizerEnabled
            ? Math.Min(totalHeight, Math.Max(72, totalHeight * 2 / 5))
            : totalHeight;
        int infoHeight = totalHeight <= 0
            ? 72
            : Math.Clamp(preferredInfoHeight, Math.Min(72, maximumInfoHeight), Math.Max(1, maximumInfoHeight));
        bool changed = false;
        void SetRow(int index, SizeType sizeType, float height)
        {
            RowStyle row = layout.RowStyles[index];
            if (row.SizeType == sizeType && Math.Abs(row.Height - height) < 0.01f) return;
            row.SizeType = sizeType;
            row.Height = height;
            changed = true;
        }

        if (visualizerEnabled)
        {
            SetRow(0, SizeType.Absolute, infoHeight);
            SetRow(1, SizeType.Percent, 100);
        }
        else
        {
            SetRow(0, SizeType.Percent, 100);
            SetRow(1, SizeType.Absolute, 0);
        }
        if (changed) layout.PerformLayout();
    }

    private void ConfigureMediaInfoInput(StandaloneMediaInfoControl info, StandalonePlayerSettings settings)
        => info.ConfigureAudioInput(settings.CentralClickTogglesPlayback, settings.WheelChangesVolume,
            settings.DoubleClickTogglesFullscreen, TogglePlayPause,
            delta => SetCommonVolume(Math.Clamp(_audioOutput.VolumePercent + delta, 0, 100)),
            _form.ToggleStandaloneFullscreen);

    private static Control CreateErrorSurface(string title, string message)
        => CreateStatusSurface(title, message, AppLocalization.Current.Get("player.status.playlistItemRetained"));

    private static Control CreateStatusSurface(string title, string detail, string note)
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Color.FromArgb(17, 21, 27),
            Padding = new Padding(32)
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 60));
        layout.Controls.Add(new Label
        {
            Text = title,
            Dock = DockStyle.Fill,
            ForeColor = Color.Gainsboro,
            TextAlign = ContentAlignment.BottomCenter,
            Font = new Font("Segoe UI", 18f, FontStyle.Bold)
        }, 0, 0);
        layout.Controls.Add(new Label
        {
            Text = detail,
            Dock = DockStyle.Fill,
            ForeColor = Color.White,
            TextAlign = ContentAlignment.MiddleCenter,
            AutoEllipsis = true,
            Font = new Font("Segoe UI", 14f, FontStyle.Regular)
        }, 0, 1);
        layout.Controls.Add(new Label
        {
            Text = note,
            Dock = DockStyle.Fill,
            ForeColor = Color.Silver,
            TextAlign = ContentAlignment.TopCenter
        }, 0, 2);
        return layout;
    }

    private static string BuildOpenFilter()
    {
        string pattern = string.Join(';', StandaloneMediaCatalog.SupportedExtensions.Select(extension => "*" + extension));
        return AppLocalization.Current.Format("player.dialog.openMediaFilter", pattern);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (CancellationTokenSource cancellation in _playlistAddCancellationSources.ToArray())
            cancellation.Cancel();
        _soundFontCalibrationShutdown.Cancel();
        _soundFontCalibrationShutdown.Dispose();
        _uiTimer.Stop();
        _uiTimer.Dispose();
        _form.VideoPlaybackStateChanged -= HandleVideoPlaybackState;
        _form.MediaLoadCompleted -= HandleViewerMediaLoadCompleted;
        _form.StandaloneVideoVolumeChanged -= HandleStandaloneVideoVolumeChanged;
        _form.FormClosed -= HandleFormClosed;
        if (_midiWorkspace is not null) _midiWorkspace.SnapshotUpdated -= HandleMidiSnapshotUpdated;
        _equalizerControl.EqualizerChanged -= ApplyEqualizerSettings;
        _equalizerControl.SettingsCommitted -= SaveEqualizerSettings;
        _spectrumMonitor.Updated -= HandlePcmSpectrumUpdated;
        _spectrumMonitor.SetEnabled(false);
        _spectrumMonitor.Dispose();
        _audioDspControl.PreviewRequested -= PreviewMainDspSettings;
        _audioDspControl.RestoreRequested -= RestoreMainDspPreview;
        _audioDspControl.ApplyRequested -= ApplyMainDspSettings;
        _audioDspControl.CancelRequested -= CancelAudioDspPreview;
        _audioDspControl.Dispose();
        _chrome.ReplayGainModeChanged -= SetReplayGainMode;
        _chrome.AudioOptionsRequested -= ShowAudioOptions;
        StopCurrentMedia();
        _midiWorkspace?.Dispose();
        _audioOutput.Dispose();
        _chrome.Dispose();
    }
}
