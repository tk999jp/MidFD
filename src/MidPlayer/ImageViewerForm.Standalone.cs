using MidFD.Localization;

namespace MidFD;

internal enum StandaloneContextKind
{
    Audio,
    Image,
    Midi,
    Video
}

internal static class StandaloneVisualizerIdentity
{
    internal const string NeonSpectrum = "neonSpectrum";
    internal const string Aurora = "aurora";
    internal const string PulseRing = "pulseRing";
    internal const string Starfield = "starfield";
    internal const string Spectrum = "spectrum";
    internal const string Waveform = "waveform";
    internal const string Radial = "radial";
    internal const string Off = "OFF";

    internal const string CycleFixed = "fixed";
    internal const string CycleSequence = "sequence";
    internal const string CycleRandom = "random";

    internal static string[] GetModeIds() =>
    [NeonSpectrum, Aurora, PulseRing, Starfield, Spectrum, Waveform, Radial, Off];

    internal static string[] GetCycleModeIds() => [CycleFixed, CycleSequence, CycleRandom];

    // Earlier v1 settings stored Japanese display labels; accept them only while normalizing persisted values.
    internal static string? NormalizeModeId(string? value) => value switch
    {
        NeonSpectrum => NeonSpectrum,
        Aurora => Aurora,
        PulseRing => PulseRing,
        Starfield => Starfield,
        Spectrum => Spectrum,
        Waveform => Waveform,
        Radial => Radial,
        Off => Off,
        _ => null
    };

    internal static string? NormalizePersistedMode(string? value) => NormalizeModeId(value) ??
        (value switch
        {
            "ネオンスペクトラム" => NeonSpectrum,
            "オーロラ" => Aurora,
            "パルスリング" => PulseRing,
            "スターフィールド" => Starfield,
            "スペクトラム" => Spectrum,
            "波形" => Waveform,
            "放射状" => Radial,
            _ => null
        });

    internal static string? NormalizeCycleModeId(string? value) => value switch
    {
        CycleFixed => CycleFixed,
        CycleSequence => CycleSequence,
        CycleRandom => CycleRandom,
        _ => null
    };

    internal static string? NormalizePersistedCycleMode(string? value) => NormalizeCycleModeId(value) ??
        (value switch
        {
            "固定" => CycleFixed,
            "順番" => CycleSequence,
            "ランダム" => CycleRandom,
            _ => null
        });

    internal static string ModeResourceKey(string modeId) => modeId switch
    {
        NeonSpectrum => "player.visualizer.mode.neonSpectrum",
        Aurora => "player.visualizer.mode.aurora",
        PulseRing => "player.visualizer.mode.pulseRing",
        Starfield => "player.visualizer.mode.starfield",
        Spectrum => "player.visualizer.mode.spectrum",
        Waveform => "player.visualizer.mode.waveform",
        Radial => "player.visualizer.mode.radial",
        _ => "player.visualizer.mode.off"
    };

    internal static string CycleResourceKey(string cycleModeId) => cycleModeId switch
    {
        CycleFixed => "player.visualizer.cycle.fixed",
        CycleSequence => "player.visualizer.cycle.sequence",
        _ => "player.visualizer.cycle.random"
    };
}

internal interface IStandalonePlaylistDetachedState
{
    void SetDetached(bool detached);
}

internal interface IStandaloneAudioDspHeaderHost
{
    void SetSharedHeaderMode(bool shared);
}

public partial class ImageViewerForm
{
    private TableLayoutPanel? _standaloneHost;
    private TableLayoutPanel? _standaloneLayout;
    private Panel? _standalonePlaylistHost;
    private Panel? _standaloneRightHost;
    private Panel? _standaloneAudioHost;
    private Panel? _standaloneAudioHeader;
    private Button? _standaloneAudioEqTabButton;
    private Button? _standaloneAudioDspTabButton;
    private Button? _standaloneAudioCloseButton;
    private Panel? _standaloneAudioContentHost;
    private Control? _standaloneDspControl;
    private enum RightPanel { None, Playlist, Equalizer, Dsp }
    private RightPanel _audioPanel;
    private RightPanel VisiblePanel => _standaloneFullscreenChromeHidden ? RightPanel.None :
        _audioPanel != RightPanel.None ? _audioPanel :
        _standalonePlaylistOpen && _standaloneDetachedPlaylistWindow is null ? RightPanel.Playlist : RightPanel.None;
    private Panel? _eqHost;
    private Action? _cancelPreview;
    private Func<bool>? _pcmAvailable, _pcmSelected;
    private ToolStripMenuItem? _eqItem, _dspItem, _midiView, _midiSettings;
    private bool _audioAvailable;
    private Control? _standaloneChrome;
    private Control? _standalonePlaylistControl;
    private Form? _standaloneDetachedPlaylistWindow;
    private ToolStripMenuItem? _standalonePlaylistMenuItem;
    private ToolStripMenuItem? _standaloneViewMenuItem;
    private ToolStripMenuItem? _standaloneVisualizerMenuItem;
    private ContextMenuStrip? _standaloneVisualizerPopupMenu;
    private VisualizerMenuSurface? _viewVisualizerSurface;
    private VisualizerMenuSurface? _popupVisualizerSurface;
    private Func<string>? _getVisualizerIntensity;
    private Action<string>? _setVisualizerIntensity;

    private sealed class VisualizerMenuSurface
    {
        public required ToolStripItemCollection RootItems { get; init; }
        public Dictionary<string, ToolStripMenuItem> CurrentModeItems { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, ToolStripMenuItem> CandidateItems { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, ToolStripMenuItem> CycleItems { get; } = new(StringComparer.Ordinal);
        public Dictionary<int, ToolStripMenuItem> IntervalItems { get; } = new();
        public Dictionary<string, ToolStripMenuItem> StrengthItems { get; } = new(StringComparer.Ordinal);
        public ToolStripMenuItem? StrengthMenu { get; set; }
        public Action? RefreshState { get; set; }
    }
    private ToolStripMenuItem? _standaloneSettingsMenuItem;
    private ToolStripMenuItem? _standaloneRecentMenuItem;
    private Action<string>? _standaloneOpenRecentPath;
    private Action<bool>? _standalonePlaylistVisibilityChanged;
    private Action<int>? _standaloneSetChromeVolume;
    private Func<bool>? _standaloneHasChromePopup;
    private Func<int>? _standaloneGetPlaylistMinimumWidth;
    private Func<int>? _standaloneGetPlaylistMinimumHeight;
    private Action<(Color Background, Color SecondaryBackground, Color PrimaryText, Color SecondaryText,
        Color Separator, Color Accent, Color DisabledText, bool HighContrast)>? _standaloneApplyPalette;
    private Control? _standaloneSurface;
    private bool _retainStandaloneSurface;
    private Size _standaloneOriginalMinimumSize;
    private Size _standaloneRequiredSurfaceSize;
    private Func<string[], bool>? _standaloneCanAcceptPaths;
    private Action<string[]>? _standaloneOpenPaths;
    private Action? _standaloneOpenDialog;
    private Action<Control>? _standaloneShowAudioMenu;
    private Action? _standaloneShowMidiSettings;
    private ContextMenuStrip? _standaloneCentralContextMenu;
    private ToolStripMenuItem? _standaloneCentralPlayPauseMenuItem;
    private ToolStripMenuItem? _standaloneCentralStopMenuItem;
    private ToolStripMenuItem? _standaloneCentralSeekBackMenuItem;
    private ToolStripMenuItem? _standaloneCentralSeekForwardMenuItem;
    private ToolStripMenuItem? _standaloneCentralVolumeMenuItem;
    private ToolStripMenuItem? _standaloneCentralFullscreenMenuItem;
    private ToolStripMenuItem? _standaloneCentralCopyMenuItem;
    private ToolStripMenuItem? _standaloneCentralMidiSettingsMenuItem;
    private ToolStripMenuItem? _standaloneCentralSaveFrameMenuItem;
    private ToolStripMenuItem? _standaloneCentralDetailsMenuItem;
    private ToolStripMenuItem? _standaloneCentralImageInfoMenuItem;
    private ToolStripMenuItem? _standaloneCentralZoomMenuItem;
    private ToolStripMenuItem? _standaloneCentralRateMenuItem;
    private Action<int>? _standaloneSkip;
    private Action? _standaloneSettingsRequested;
    private Action? _standalonePlayPauseAction;
    private StandaloneContextKind? _standaloneContextKind;
    private bool _standaloneContextIsPlaying;
    private bool _standaloneCentralHasMedia;
    private bool _standalonePlaylistOpen;
    internal bool IsMidFdIntegratedPlayback { get; private set; }
    internal event Action<IntPtr>? IntegratedPlaybackEscapeCloseCompleted;
    private bool _integratedPlaybackEscapeCloseRequested;
    private IntPtr _integratedPlaybackEscapeCloseHandle;
    private bool _standaloneFullscreenChromeHidden;
    private bool _standaloneMenuVisibleBeforeFullscreen;
    private bool _standaloneStatusVisibleBeforeFullscreen;
    private bool _standaloneStatusVisibleBeforeMediaSwitch;
    private string _standaloneStatusTextBeforeMediaSwitch = string.Empty;
    private long? _standaloneStatusAreaHoldGeneration;
    private bool _standalonePlaylistOpenBeforeFullscreen;
    private bool _standaloneDetachedPlaylistVisibleBeforeFullscreen;
    private bool _standalonePlaylistRedocking;
    private bool _standaloneImageFit;
    private bool _standaloneApplyingImageFit;
    private bool _standaloneImageFitPending;
    private string _standaloneStatusText = string.Empty;
    private string? _standaloneFrameSaveDirectory;

    internal bool IsStandalonePlayer => _standaloneChrome is not null
        && _hostCommandDispatcher is null
        && !_hostedLifetime;

    internal MidFD.ViewerIpc.ViewerVideoPlaybackState StandaloneVideoPlaybackState
        => IsStandalonePlayer ? _embeddedVideoPlayer.CurrentPlaybackState : MidFD.ViewerIpc.ViewerVideoPlaybackState.Empty;

    internal event Action<long>? StandaloneVideoNaturalEnd;
    internal event Action<int>? StandaloneVideoVolumeChanged;

    internal void ConfigureStandalonePlayer(
        Control chrome,
        Func<string[], bool> canAcceptPaths,
        Action<string[]> openPaths,
        Action openDialog,
        Control? playlistControl = null,
        Action<bool>? playlistVisibilityChanged = null,
        Action<int>? setChromeVolume = null,
        Func<bool>? hasChromePopup = null,
        Func<int>? getPlaylistMinimumWidth = null,
        Func<int>? getPlaylistMinimumHeight = null,
        Action<(Color Background, Color SecondaryBackground, Color PrimaryText, Color SecondaryText,
            Color Separator, Color Accent, Color DisabledText, bool HighContrast)>? applyPalette = null,
        Action? playPause = null,
        Action? stop = null,
        Action<double>? seek = null,
        Action<int>? skip = null,
        Action<Control>? showAudioMenu = null,
        int initialVolumePercent = 80,
        Action? showMidiSettings = null,
        Action? toggleEqualizer = null,
        Control? equalizerControl = null,
        Control? dspControl = null,
        bool isMidFdIntegratedPlayback = false)
    {
        ArgumentNullException.ThrowIfNull(chrome);
        ArgumentNullException.ThrowIfNull(canAcceptPaths);
        ArgumentNullException.ThrowIfNull(openPaths);
        ArgumentNullException.ThrowIfNull(openDialog);

        if (_hostCommandDispatcher is not null || _hostedLifetime)
            throw new InvalidOperationException("Standalone controls cannot be attached to a hosted Viewer.");
        if (_standaloneChrome is not null)
            throw new InvalidOperationException("Standalone controls are already configured.");

        // The designer enables image scrolling for the hosted viewer. Standalone
        // starts with an empty viewport, so its native scrollbar must stay hidden
        // until an image has actually loaded.
        imageScrollPanel.AutoScroll = false;

        Control parent = imageScrollPanel.Parent
            ?? throw new InvalidOperationException("Standalone表示hostの親がありません。");
        int originalChildIndex = parent.Controls.GetChildIndex(imageScrollPanel);
        DockStyle originalDock = imageScrollPanel.Dock;

        _standaloneOriginalMinimumSize = MinimumSize;
        _standaloneChrome = chrome;
        IsMidFdIntegratedPlayback = isMidFdIntegratedPlayback;
        _standalonePlaylistControl = playlistControl;
        _standalonePlaylistVisibilityChanged = playlistVisibilityChanged;
        _standaloneSetChromeVolume = setChromeVolume;
        _standaloneHasChromePopup = hasChromePopup;
        _standaloneGetPlaylistMinimumWidth = getPlaylistMinimumWidth;
        _standaloneGetPlaylistMinimumHeight = getPlaylistMinimumHeight;
        _standaloneApplyPalette = applyPalette;
        _standaloneShowAudioMenu = showAudioMenu;
        _standaloneShowMidiSettings = showMidiSettings;
        _standalonePlayPauseAction = playPause;
        _standaloneSkip = skip;
        _standaloneCanAcceptPaths = canAcceptPaths;
        _standaloneOpenPaths = openPaths;
        _standaloneOpenDialog = openDialog;

        var host = new TableLayoutPanel
        {
            Name = "standalonePlayerHost",
            Dock = originalDock,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            BackColor = imageScrollPanel.BackColor
        };
        host.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        host.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 0));
        host.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        host.AutoSize = false;
        host.GrowStyle = TableLayoutPanelGrowStyle.FixedSize;
        _standaloneHost = host;
        _standaloneLayout = host;
        var center = new Panel
        {
            Name = "standalonePlayerCenter",
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            BackColor = imageScrollPanel.BackColor
        };
        var playlistHost = new Panel
        {
            Name = "standalonePlaylistHost",
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            Visible = false,
            BackColor = imageScrollPanel.BackColor
        };
        _standalonePlaylistHost = playlistHost;
        _standaloneRightHost = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = imageScrollPanel.BackColor };
        _standaloneRightHost.Controls.Add(playlistHost);

        _standaloneAudioHost = new Panel
        {
            Name = "standaloneAudioHost",
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            Visible = false,
            BackColor = imageScrollPanel.BackColor
        };
        _standaloneAudioHeader = new Panel
        {
            Name = "standaloneAudioHeader",
            Dock = DockStyle.Top,
            Height = ScaleShellLogical(36),
            Margin = Padding.Empty,
            Padding = new Padding(ScaleShellLogical(8), ScaleShellLogical(4), ScaleShellLogical(8), ScaleShellLogical(4)),
            BackColor = imageScrollPanel.BackColor
        };
        _standaloneAudioEqTabButton = new Button
        {
            Name = "standaloneAudioEqTabButton",
            Text = AppLocalization.Current.Get("player.audio.equalizerShort"),
            AccessibleName = AppLocalization.Current.Get("player.audio.equalizerAccessibleName"),
            AutoSize = false,
            Size = new Size(ScaleShellLogical(72), ScaleShellLogical(26)),
            Location = new Point(ScaleShellLogical(8), ScaleShellLogical(5)),
            FlatStyle = FlatStyle.Flat,
            TabStop = true
        };
        _standaloneAudioEqTabButton.Click += (_, _) => ShowAudioPanel(RightPanel.Equalizer);
        _standaloneAudioDspTabButton = new Button
        {
            Name = "standaloneAudioDspTabButton",
            Text = AppLocalization.Current.Get("player.audio.dspShort"),
            AccessibleName = AppLocalization.Current.Get("player.transport.dsp"),
            AutoSize = false,
            Size = new Size(ScaleShellLogical(72), ScaleShellLogical(26)),
            Location = new Point(ScaleShellLogical(86), ScaleShellLogical(5)),
            FlatStyle = FlatStyle.Flat,
            TabStop = true
        };
        _standaloneAudioDspTabButton.Click += (_, _) => ShowAudioPanel(RightPanel.Dsp);
        _standaloneAudioCloseButton = new Button
        {
            Name = "standaloneAudioCloseButton",
            Text = "×",
            AccessibleName = AppLocalization.Current.Get("common.close"),
            AutoSize = false,
            Size = new Size(ScaleShellLogical(28), ScaleShellLogical(26)),
            Dock = DockStyle.Right,
            FlatStyle = FlatStyle.Flat,
            TabStop = true
        };
        _standaloneAudioCloseButton.Click += (_, _) => CloseAudioPanel();
        _standaloneAudioHeader.Controls.Add(_standaloneAudioEqTabButton);
        _standaloneAudioHeader.Controls.Add(_standaloneAudioDspTabButton);
        _standaloneAudioHeader.Controls.Add(_standaloneAudioCloseButton);

        _standaloneAudioContentHost = new Panel
        {
            Name = "standaloneAudioContentHost",
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            BackColor = imageScrollPanel.BackColor
        };
        _standaloneAudioHost.Controls.Add(_standaloneAudioContentHost);
        _standaloneAudioHost.Controls.Add(_standaloneAudioHeader);
        _standaloneRightHost.Controls.Add(_standaloneAudioHost);

        _standaloneDspControl = dspControl;
        if (dspControl is not null)
        {
            if (dspControl is IStandaloneAudioDspHeaderHost headerHost)
                headerHost.SetSharedHeaderMode(true);
            dspControl.Dock = DockStyle.Fill;
            dspControl.Visible = false;
            _standaloneAudioContentHost.Controls.Add(dspControl);
        }

        _embeddedVideoPlayer.SetStandaloneControlsHidden(false);
        _embeddedVideoPlayer.ConfigureStandaloneTransport(playPause, stop, seek, skip,
            toggleEqualizer ?? ToggleStandaloneEqualizer, ToggleStandalonePlaylist, ToggleStandaloneDsp, ShowVisualizerChoices);
        if (equalizerControl is not null)
        {
            _eqHost = new Panel
            {
                Name = "standaloneEqualizerHost",
                Dock = DockStyle.Fill,
                AutoScroll = true,
                Visible = false,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            equalizerControl.Dock = DockStyle.Fill;
            _eqHost.Controls.Add(equalizerControl);
            _standaloneAudioContentHost.Controls.Add(_eqHost);
        }
        _embeddedVideoPlayer.PlaybackControlsHeightChanged += HandleStandalonePlaybackControlsHeightChanged;
        _embeddedVideoPlayer.SetUserVolumeForStandalone(Math.Clamp(initialVolumePercent, 0, 100));

        parent.SuspendLayout();
        host.SuspendLayout();
        imageScrollPanel.SuspendLayout();
        try
        {
            parent.Controls.Remove(imageScrollPanel);
            imageScrollPanel.Controls.Remove(_embeddedVideoPlayer);
            parent.Controls.Add(host);
            parent.Controls.SetChildIndex(host, originalChildIndex);
            host.Controls.Add(center, 0, 0);
            host.Controls.Add(_standaloneRightHost, 1, 0);

            _embeddedVideoPlayer.Dock = DockStyle.Fill;
            _embeddedVideoPlayer.Visible = true;
            center.Controls.Add(_embeddedVideoPlayer);
            _embeddedVideoPlayer.StandaloneStatusMessageChanged += SetStandaloneStatus;
            _embeddedVideoPlayer.AttachStandaloneViewerViewport(imageScrollPanel);
            // ConfigureMediaDropTargets owns the viewport handlers. Adding a second
            // Standalone handler here caused the same central drop to be opened twice.
            imageScrollPanel.AllowDrop = true;
            if (_standalonePlaylistControl is not null)
            {
                _standalonePlaylistControl.Dock = DockStyle.Fill;
                _standalonePlaylistControl.Visible = false;
                playlistHost.Controls.Add(_standalonePlaylistControl);
            }

            var viewMenu = new ToolStripMenuItem(AppLocalization.Current.Get("player.menu.view"));
            _standaloneViewMenuItem = viewMenu;
            _standalonePlaylistMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.menu.playlist"));
            _standalonePlaylistMenuItem.Click += (_, _) => ToggleStandalonePlaylist();
            viewMenu.DropDownItems.Add(_standalonePlaylistMenuItem);
            menuStrip1.Items.Add(viewMenu);
            ConfigureStandaloneCentralContextMenu(playPause, stop);
            RefreshStandaloneStatusDisplay();
        }
        finally
        {
            imageScrollPanel.ResumeLayout(performLayout: true);
            host.ResumeLayout(performLayout: true);
            parent.ResumeLayout(performLayout: true);
        }

        chrome.SizeChanged += (_, _) => UpdateStandaloneMinimumSize();
        host.SizeChanged += (_, _) => UpdateStandaloneMinimumSize();
        imageScrollPanel.Resize += (_, _) => QueueStandaloneImageFit();
        Shown += (_, _) => UpdateStandaloneMinimumSize();
        Shown += (_, _) => QueueStandaloneImageFit();
        Disposed += (_, _) =>
        {
            _standaloneCentralContextMenu?.Dispose();
            _standaloneVisualizerPopupMenu?.Dispose();
        };
        SetStandalonePlaylistOpen(false);
        ApplyModernShellTheme();
        UpdateStandaloneMinimumSize();
        Text = "MidPlayer";
    }

    internal void AddStandaloneSettingsMenuItem(Action showSettings)
    {
        ArgumentNullException.ThrowIfNull(showSettings);
        if (!IsStandalonePlayer) throw new InvalidOperationException("Standalone設定menuはStandalone Playerでのみ追加できます。");
        if (_standaloneSettingsMenuItem is not null) menuStrip1.Items.Remove(_standaloneSettingsMenuItem);
        _standaloneSettingsMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.menu.settings"));
        _standaloneSettingsMenuItem.Click += (_, _) => showSettings();
        _standaloneSettingsRequested = showSettings;
        menuStrip1.Items.Add(_standaloneSettingsMenuItem);
    }

    internal void AddStandaloneVisualizerMenu(Func<string> getCurrentMode,
        Func<IReadOnlyList<string>> getSelectedModes, Func<string> getCycleMode, Func<int> getIntervalSeconds,
        Action<string> setCurrentMode, Action<IReadOnlyList<string>, string, int> changeSettings)
    {
        ArgumentNullException.ThrowIfNull(getCurrentMode);
        ArgumentNullException.ThrowIfNull(getSelectedModes);
        ArgumentNullException.ThrowIfNull(getCycleMode);
        ArgumentNullException.ThrowIfNull(getIntervalSeconds);
        ArgumentNullException.ThrowIfNull(setCurrentMode);
        ArgumentNullException.ThrowIfNull(changeSettings);
        if (!IsStandalonePlayer) throw new InvalidOperationException("Standalone表示menuはStandalone Playerでのみ追加できます。");
        ToolStripMenuItem? viewMenu = _standaloneViewMenuItem;
        if (viewMenu is null) return;

        viewMenu.DropDownItems.Add(new ToolStripSeparator());
        var visualizerMenu = new ToolStripMenuItem(AppLocalization.Current.Get("player.visualizer.title"));
        _viewVisualizerSurface = BuildVisualizerMenuSurface(
            visualizerMenu.DropDownItems,
            getCurrentMode,
            getSelectedModes,
            getCycleMode,
            getIntervalSeconds,
            setCurrentMode,
            changeSettings);
        visualizerMenu.DropDownOpening += (_, _) =>
        {
            _viewVisualizerSurface?.RefreshState?.Invoke();
            ApplyStandaloneVisualizerTheme();
        };
        viewMenu.DropDownItems.Add(visualizerMenu);
        _standaloneVisualizerMenuItem = visualizerMenu;

        _standaloneVisualizerPopupMenu?.Dispose();
        var popupMenu = new ContextMenuStrip
        {
            Name = "standaloneVisualizerPopupMenu"
        };
        _popupVisualizerSurface = BuildVisualizerMenuSurface(
            popupMenu.Items,
            getCurrentMode,
            getSelectedModes,
            getCycleMode,
            getIntervalSeconds,
            setCurrentMode,
            changeSettings);
        popupMenu.Opening += (_, e) =>
        {
            if (_standaloneVisualizerMenuItem is not { Enabled: true })
            {
                e.Cancel = true;
                return;
            }
            _popupVisualizerSurface?.RefreshState?.Invoke();
            ApplyStandaloneVisualizerTheme();
        };
        _standaloneVisualizerPopupMenu = popupMenu;

        if (_getVisualizerIntensity is not null && _setVisualizerIntensity is not null)
        {
            EnsureVisualizerStrengthItem(_viewVisualizerSurface, _getVisualizerIntensity, _setVisualizerIntensity);
            EnsureVisualizerStrengthItem(_popupVisualizerSurface, _getVisualizerIntensity, _setVisualizerIntensity);
        }

        visualizerMenu.Enabled = _pcmAvailable?.Invoke() ?? (_standaloneContextKind == StandaloneContextKind.Audio && _standaloneCentralHasMedia);
        ApplyStandaloneVisualizerTheme();
    }

    private VisualizerMenuSurface BuildVisualizerMenuSurface(
        ToolStripItemCollection rootItems,
        Func<string> getCurrentMode,
        Func<IReadOnlyList<string>> getSelectedModes,
        Func<string> getCycleMode,
        Func<int> getIntervalSeconds,
        Action<string> setCurrentMode,
        Action<IReadOnlyList<string>, string, int> changeSettings)
    {
        var surface = new VisualizerMenuSurface { RootItems = rootItems };
        string[] modes = StandaloneVisualizerIdentity.GetModeIds();
        foreach (string mode in modes)
        {
            var item = new ToolStripMenuItem(GetVisualizerModeLabel(mode)) { CheckOnClick = false };
            surface.CurrentModeItems[mode] = item;
            item.Click += (_, _) =>
            {
                setCurrentMode(mode);
                surface.RefreshState?.Invoke();
            };
            rootItems.Add(item);
        }

        rootItems.Add(new ToolStripSeparator());
        var automaticMenu = new ToolStripMenuItem(AppLocalization.Current.Get("player.visualizer.automatic"));
        automaticMenu.DropDownItems.Add(new ToolStripMenuItem(AppLocalization.Current.Get("player.visualizer.candidates")) { Enabled = false });
        foreach (string mode in modes)
        {
            var item = new ToolStripMenuItem(GetVisualizerModeLabel(mode)) { CheckOnClick = false };
            surface.CandidateItems[mode] = item;
            item.Click += (_, _) =>
            {
                var currentSet = new HashSet<string>(getSelectedModes(), StringComparer.Ordinal);
                if (currentSet.Contains(mode))
                {
                    if (currentSet.Count <= 1)
                    {
                        surface.RefreshState?.Invoke();
                        return;
                    }
                    currentSet.Remove(mode);
                }
                else
                {
                    currentSet.Add(mode);
                }

                string[] updated = modes.Where(currentSet.Contains).ToArray();
                if (updated.Length == 0)
                {
                    surface.RefreshState?.Invoke();
                    return;
                }

                changeSettings(updated, getCycleMode(), getIntervalSeconds());
                surface.RefreshState?.Invoke();
            };
            automaticMenu.DropDownItems.Add(item);
        }

        var cycleMenu = new ToolStripMenuItem(AppLocalization.Current.Get("player.visualizer.cycleMode"));
        foreach (string cycleMode in StandaloneVisualizerIdentity.GetCycleModeIds())
        {
            var item = new ToolStripMenuItem(GetVisualizerCycleLabel(cycleMode)) { CheckOnClick = false };
            surface.CycleItems[cycleMode] = item;
            item.Click += (_, _) =>
            {
                changeSettings(getSelectedModes(), cycleMode, getIntervalSeconds());
                surface.RefreshState?.Invoke();
            };
            cycleMenu.DropDownItems.Add(item);
        }
        cycleMenu.DropDownOpening += (_, _) => surface.RefreshState?.Invoke();

        var intervalMenu = new ToolStripMenuItem(AppLocalization.Current.Get("player.visualizer.interval"));
        foreach (int seconds in new[] { 15, 30, 60 })
        {
            var item = new ToolStripMenuItem(AppLocalization.Current.Format("player.visualizer.intervalSeconds", seconds)) { CheckOnClick = false };
            surface.IntervalItems[seconds] = item;
            item.Click += (_, _) =>
            {
                changeSettings(getSelectedModes(), getCycleMode(), seconds);
                surface.RefreshState?.Invoke();
            };
            intervalMenu.DropDownItems.Add(item);
        }
        intervalMenu.DropDownOpening += (_, _) => surface.RefreshState?.Invoke();

        automaticMenu.DropDownItems.Add(cycleMenu);
        automaticMenu.DropDownItems.Add(intervalMenu);
        automaticMenu.DropDownOpening += (_, _) => surface.RefreshState?.Invoke();
        rootItems.Add(automaticMenu);

        surface.RefreshState = () =>
        {
            string current = getCurrentMode();
            foreach ((string name, ToolStripMenuItem option) in surface.CurrentModeItems)
            {
                option.Enabled = true;
                option.Checked = name == current;
            }

            var selected = new HashSet<string>(getSelectedModes(), StringComparer.Ordinal);
            foreach ((string name, ToolStripMenuItem option) in surface.CandidateItems)
                option.Checked = selected.Contains(name);

            string currentCycle = getCycleMode();
            foreach ((string name, ToolStripMenuItem option) in surface.CycleItems)
                option.Checked = name == currentCycle;

            int currentInterval = getIntervalSeconds();
            foreach ((int seconds, ToolStripMenuItem option) in surface.IntervalItems)
                option.Checked = seconds == currentInterval;

            if (_getVisualizerIntensity is not null)
            {
                string currentStrength = _getVisualizerIntensity();
                foreach ((string id, ToolStripMenuItem option) in surface.StrengthItems)
                    option.Checked = id == currentStrength;
            }
        };
        surface.RefreshState();
        return surface;
    }

    private static void EnsureVisualizerStrengthItem(
        VisualizerMenuSurface surface,
        Func<string> intensity,
        Action<string> setIntensity)
    {
        if (surface.StrengthMenu is not null) return;
        var strength = new ToolStripMenuItem(AppLocalization.Current.Get("player.visualizer.intensity"));
        foreach (string id in new[] { "classic", "standard", "dynamic" })
        {
            var option = new ToolStripMenuItem(AppLocalization.Current.Get("player.visualizer." + id))
            {
                CheckOnClick = false
            };
            option.Click += (_, _) =>
            {
                setIntensity(id);
                surface.RefreshState?.Invoke();
            };
            surface.StrengthItems[id] = option;
            strength.DropDownItems.Add(option);
        }
        strength.DropDownOpening += (_, _) => surface.RefreshState?.Invoke();
        surface.StrengthMenu = strength;
        surface.RootItems.Add(strength);
        surface.RefreshState?.Invoke();
    }

    private static string GetVisualizerModeLabel(string mode)
        => AppLocalization.Current.Get(StandaloneVisualizerIdentity.ModeResourceKey(mode));

    private static string GetVisualizerCycleLabel(string mode)
        => AppLocalization.Current.Get(StandaloneVisualizerIdentity.CycleResourceKey(mode));

    internal void ConfigureStandaloneRecentFiles(Action<string> openRecentPath)
    {
        ArgumentNullException.ThrowIfNull(openRecentPath);
        if (!IsStandalonePlayer) return;
        _standaloneOpenRecentPath = openRecentPath;
        if (_standaloneRecentMenuItem is not null) menuFile.DropDownItems.Remove(_standaloneRecentMenuItem);
        _standaloneRecentMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.menu.recentFiles"));
        menuFile.DropDownItems.Add(new ToolStripSeparator());
        menuFile.DropDownItems.Add(_standaloneRecentMenuItem);
    }

    internal void SetStandaloneRecentFiles(IReadOnlyList<string> paths)
    {
        if (!IsStandalonePlayer || _standaloneRecentMenuItem is null) return;
        _standaloneRecentMenuItem.DropDownItems.Clear();
        foreach (string path in paths.Where(File.Exists).Take(20))
        {
            var item = new ToolStripMenuItem(Path.GetFileName(path)) { ToolTipText = path };
            item.Click += (_, _) => _standaloneOpenRecentPath?.Invoke(path);
            _standaloneRecentMenuItem.DropDownItems.Add(item);
        }
        if (_standaloneRecentMenuItem.DropDownItems.Count == 0)
            _standaloneRecentMenuItem.DropDownItems.Add(new ToolStripMenuItem(AppLocalization.Current.Get("player.recent.empty")) { Enabled = false });
    }

    internal void ApplyStandaloneWindowSettings(bool restoreBounds, int x, int y, int width, int height)
    {
        if (!IsStandalonePlayer || !restoreBounds || width < 400 || height < 300) return;
        var bounds = new Rectangle(x, y, width, height);
        bool visibleOnScreen = Screen.AllScreens.Any(screen => Rectangle.Intersect(screen.WorkingArea, bounds).Width >= 100
            && Rectangle.Intersect(screen.WorkingArea, bounds).Height >= 100);
        if (!visibleOnScreen) return;
        StartPosition = FormStartPosition.Manual;
        Bounds = bounds;
    }

    internal void ApplyStandaloneStartupWindowSize(int width, int height)
    {
        if (!IsStandalonePlayer || width < 400 || height < 300) return;
        ClientSize = new Size(
            Math.Clamp(width, MinimumSize.Width, 10000),
            Math.Clamp(height, MinimumSize.Height, 10000));
    }

    internal void EnsureStandaloneSurfaceFits(Size requiredSurfaceSize)
    {
        if (!IsStandalonePlayer || WindowState != FormWindowState.Normal
            || requiredSurfaceSize.Width <= 0 || requiredSurfaceSize.Height <= 0)
            return;

        _standaloneRequiredSurfaceSize = requiredSurfaceSize;

        Rectangle workArea = Screen.FromControl(this).WorkingArea;
        int nonClientWidth = Math.Max(0, Width - ClientSize.Width);
        int nonClientHeight = Math.Max(0, Height - ClientSize.Height);
        int maximumClientWidth = Math.Max(1, workArea.Width - nonClientWidth);
        int maximumClientHeight = Math.Max(1, workArea.Height - nonClientHeight);
        int playlistWidth = _standalonePlaylistOpen && _standaloneDetachedPlaylistWindow is null
            ? GetStandalonePlaylistDisplayWidth()
            : 0;
        int fixedClientHeight = (menuStrip1.Visible ? menuStrip1.Height : 0)
            + (statusStrip1.Visible ? statusStrip1.Height : 0)
            + _embeddedVideoPlayer.PlaybackControlsHeight;
        int requestedWidth = requiredSurfaceSize.Width + playlistWidth;
        int requestedHeight = requiredSurfaceSize.Height + fixedClientHeight;

        if (maximumClientWidth < MinimumSize.Width || maximumClientHeight < MinimumSize.Height)
            return;

        int targetWidth = Math.Min(maximumClientWidth, Math.Max(ClientSize.Width, requestedWidth));
        int targetHeight = Math.Min(maximumClientHeight, Math.Max(ClientSize.Height, requestedHeight));
        if (targetWidth != ClientSize.Width || targetHeight != ClientSize.Height)
            ClientSize = new Size(targetWidth, targetHeight);
    }

    private void HandleStandalonePlaybackControlsHeightChanged()
    {
        if (IsStandalonePlayer && _standaloneContextKind == StandaloneContextKind.Midi
            && _standaloneRequiredSurfaceSize.Width > 0 && _standaloneRequiredSurfaceSize.Height > 0)
            EnsureStandaloneSurfaceFits(_standaloneRequiredSurfaceSize);
    }

    private void RefreshToolSelection()
    {
        bool eq = VisiblePanel == RightPanel.Equalizer, dsp = VisiblePanel == RightPanel.Dsp;
        bool list = VisiblePanel == RightPanel.Playlist || _standaloneDetachedPlaylistWindow?.Visible == true;
        if (_eqItem != null) { _eqItem.Checked = eq; _eqItem.Enabled = _audioAvailable; }
        if (_dspItem != null) { _dspItem.Checked = dsp; _dspItem.Enabled = _audioAvailable; }
        if (_standalonePlaylistMenuItem != null) _standalonePlaylistMenuItem.Checked = list;
        if (_midiSettings != null) _midiSettings.Enabled = _standaloneContextKind == StandaloneContextKind.Midi;
        if (_midiView != null) _midiView.Enabled = _standaloneContextKind == StandaloneContextKind.Midi;
        _embeddedVideoPlayer.SetStandalonePlaylistButtonState(list);
        _embeddedVideoPlayer.SetStandaloneToolState(eq, dsp, _standaloneVisualizerMenuItem?.Enabled == true, _pcmSelected?.Invoke() == true);
    }

    private void ShowVisualizerChoices(Control anchor)
    {
        if (_standaloneVisualizerMenuItem is not { Enabled: true } || _standaloneVisualizerPopupMenu is null) return;
        _popupVisualizerSurface?.RefreshState?.Invoke();
        ApplyStandaloneVisualizerTheme();
        _standaloneVisualizerPopupMenu.PerformLayout();
        Size popupSize = _standaloneVisualizerPopupMenu.GetPreferredSize(Size.Empty);
        if (popupSize.Width <= 0 || popupSize.Height <= 0)
            popupSize = _standaloneVisualizerPopupMenu.Size;
        Rectangle anchorScreen = anchor.RectangleToScreen(anchor.ClientRectangle);
        Rectangle workingArea = Screen.FromControl(anchor).WorkingArea;
        Point screenLocation = CalculateVisualizerPopupScreenLocation(anchorScreen, popupSize, workingArea);
        _standaloneVisualizerPopupMenu.Show(screenLocation);
    }

    internal static Point CalculateVisualizerPopupScreenLocation(Rectangle anchorScreen, Size popupSize, Rectangle workingArea)
    {
        int width = Math.Max(1, popupSize.Width);
        int height = Math.Max(1, popupSize.Height);

        int x = anchorScreen.Left;
        if (x + width > workingArea.Right)
            x = workingArea.Right - width;
        if (x < workingArea.Left)
            x = workingArea.Left;

        int spaceAbove = anchorScreen.Top - workingArea.Top;
        int spaceBelow = workingArea.Bottom - anchorScreen.Bottom;
        int y = spaceAbove >= height || spaceAbove >= spaceBelow
            ? anchorScreen.Top - height
            : anchorScreen.Bottom;

        if (y + height > workingArea.Bottom)
            y = workingArea.Bottom - height;
        if (y < workingArea.Top)
            y = workingArea.Top;

        return new Point(x, y);
    }

    internal void ConnectPlayerMenus(Action cancelPreview, Func<bool> available, Func<bool> selected,
        Func<string> intensity, Action<string> setIntensity, Action restoreMidi,
        Action add, Action load, Action save, ToolStripMenuItem replayGain, Action output,
        Action previous, Action next, Func<bool> canPrevious, Func<bool> canNext,
        Action<int> seek, Func<bool> canSeek, Func<int> getSeekStepSeconds,
        Func<IReadOnlyList<double>> getPlaybackRates,
        Func<double> getPlaybackRate, Action<double> setPlaybackRate)
    {
        _cancelPreview = cancelPreview;
        _pcmAvailable = available;
        _pcmSelected = selected;
        ToolStripMenuItem Entry(string key, Action action) =>
            new(AppLocalization.Current.Get("player." + key), null, (_, _) => action());
        menuFile.DropDownItems.AddRange(new ToolStripItem[] {
            Entry("playlist.add", add), Entry("playlist.load", load), Entry("playlist.save", save) });
        var playback = new ToolStripMenuItem(AppLocalization.Current.Get("player.menu.playback"));
        ToolStripMenuItem previousItem = Entry("transport.previous", previous);
        ToolStripMenuItem nextItem = Entry("transport.next", next);
        playback.DropDownItems.Add(Entry("transport.playPause", () => _standaloneCentralPlayPauseMenuItem?.PerformClick()));
        playback.DropDownItems.Add(Entry("transport.stop", () => _standaloneCentralStopMenuItem?.PerformClick()));
        playback.DropDownItems.Add(new ToolStripSeparator());
        playback.DropDownItems.Add(previousItem);
        playback.DropDownItems.Add(nextItem);
        int SeekStep() => Math.Clamp(getSeekStepSeconds(), 1, 600);
        ToolStripMenuItem seekBack = new(AppLocalization.Current.Format("player.transport.seekBackSeconds", SeekStep()), null,
            (_, _) => seek(-SeekStep()));
        ToolStripMenuItem seekForward = new(AppLocalization.Current.Format("player.transport.seekForwardSeconds", SeekStep()), null,
            (_, _) => seek(SeekStep()));
        playback.DropDownItems.Add(seekBack);
        playback.DropDownItems.Add(seekForward);
        var playbackRate = Entry("video.playbackRate", () => { });
        void RefreshPlaybackRates()
        {
            playbackRate.DropDownItems.Clear();
            IReadOnlyList<double> rates = getPlaybackRates();
            if (rates.Count <= 1)
            {
                playbackRate.DropDownItems.Add(new ToolStripMenuItem(
                    AppLocalization.Current.Get("player.menu.playbackRateUnavailable")) { Enabled = false });
                return;
            }

            double currentRate = getPlaybackRate();
            foreach (double rate in rates.Distinct())
            {
                var item = new ToolStripMenuItem(AppLocalization.Current.Format("player.video.playbackRateMultiple", rate), null,
                    (_, _) => setPlaybackRate(rate))
                {
                    Checked = Math.Abs(currentRate - rate) < 0.001d
                };
                playbackRate.DropDownItems.Add(item);
            }
        }
        playbackRate.DropDownOpening += (_, _) => RefreshPlaybackRates();
        playback.DropDownItems.Add(playbackRate);
        var details = Entry("menu.toggleVideoDetails", () => _standaloneCentralDetailsMenuItem?.PerformClick());
        playback.DropDownItems.Add(details);
        playback.DropDownOpening += (_, _) => {
            RefreshPlaybackRates();
            playback.DropDownItems[0].Enabled = playback.DropDownItems[1].Enabled = _standaloneCentralHasMedia;
            previousItem.Enabled = _standaloneCentralHasMedia && canPrevious();
            nextItem.Enabled = _standaloneCentralHasMedia && canNext();
            seekBack.Enabled = seekForward.Enabled = _standaloneCentralHasMedia && canSeek();
            int seekStep = SeekStep();
            seekBack.Text = AppLocalization.Current.Format("player.transport.seekBackSeconds", seekStep);
            seekForward.Text = AppLocalization.Current.Format("player.transport.seekForwardSeconds", seekStep);
            details.Visible = _standaloneContextKind == StandaloneContextKind.Video;
        };
        var audio = new ToolStripMenuItem(AppLocalization.Current.Get("player.menu.audio"));
        _eqItem = Entry("audio.equalizerAccessibleName", ToggleStandaloneEqualizer);
        _dspItem = Entry("transport.dsp", ToggleStandaloneDsp);
        _midiSettings = Entry("menu.midiOutputSettings", () => _standaloneShowMidiSettings?.Invoke());
        audio.DropDownItems.AddRange(new ToolStripItem[] { _eqItem, _dspItem, replayGain, Entry("menu.output", output), _midiSettings });
        int index = menuStrip1.Items.IndexOf(_standaloneViewMenuItem!);
        menuStrip1.Items.Insert(index, playback);
        menuStrip1.Items.Insert(index + 1, audio);
        _midiView = Entry("menu.midiView", restoreMidi);
        _standaloneViewMenuItem!.DropDownItems.Add(_midiView);
        _standaloneViewMenuItem.DropDownItems.Add(Entry("menu.toggleFullscreen", ToggleStandaloneFullscreen));
        _getVisualizerIntensity = intensity;
        _setVisualizerIntensity = setIntensity;
        if (_viewVisualizerSurface is not null)
            EnsureVisualizerStrengthItem(_viewVisualizerSurface, intensity, setIntensity);
        if (_popupVisualizerSurface is not null)
            EnsureVisualizerStrengthItem(_popupVisualizerSurface, intensity, setIntensity);
        if (_standaloneVisualizerMenuItem is not null)
            _standaloneVisualizerMenuItem.ToolTipText = AppLocalization.Current.Get("player.visualizer.unavailable");
        ApplyToolStripItemTheme(menuStrip1.Items);
        ApplyStandaloneVisualizerTheme();
        RefreshToolSelection();
    }

    internal void ToggleStandaloneEqualizer()
        => SelectAudioPanel(RightPanel.Equalizer);

    internal void SetStandaloneCentralContextAvailability(StandaloneContextKind? kind, bool hasMedia, bool isPlaying)
    {
        if (!IsStandalonePlayer) return;
        _standaloneCentralHasMedia = hasMedia;
        _standaloneContextKind = kind;
        _standaloneContextIsPlaying = isPlaying;
        if (_standaloneCentralPlayPauseMenuItem is not null)
        {
            _standaloneCentralPlayPauseMenuItem.Text = AppLocalization.Current.Get(isPlaying ? "player.transport.pause" : "player.transport.playPause");
            _standaloneCentralPlayPauseMenuItem.Enabled = hasMedia;
        }
        if (_standaloneCentralStopMenuItem is not null)
            _standaloneCentralStopMenuItem.Enabled = hasMedia;
        bool video = kind == StandaloneContextKind.Video;
        bool image = kind == StandaloneContextKind.Image;
        bool midi = kind == StandaloneContextKind.Midi;
        bool visAvailable = _pcmAvailable?.Invoke() ?? (kind == StandaloneContextKind.Audio && hasMedia);
        if (_standaloneVisualizerMenuItem is not null)
            _standaloneVisualizerMenuItem.Enabled = visAvailable;
        if (!visAvailable && _standaloneVisualizerPopupMenu?.Visible == true)
            _standaloneVisualizerPopupMenu.Close(ToolStripDropDownCloseReason.AppFocusChange);
        RefreshToolSelection();
        bool timed = kind is StandaloneContextKind.Audio or StandaloneContextKind.Midi or StandaloneContextKind.Video;
        if (_standaloneCentralMidiSettingsMenuItem is not null)
            _standaloneCentralMidiSettingsMenuItem.Visible = midi;
        if (_standaloneCentralSeekBackMenuItem is not null) _standaloneCentralSeekBackMenuItem.Visible = timed;
        if (_standaloneCentralSeekForwardMenuItem is not null) _standaloneCentralSeekForwardMenuItem.Visible = timed;
        if (_standaloneCentralVolumeMenuItem is not null) _standaloneCentralVolumeMenuItem.Visible = timed;
        if (_standaloneCentralFullscreenMenuItem is not null) _standaloneCentralFullscreenMenuItem.Visible = hasMedia;
        if (_standaloneCentralCopyMenuItem is not null)
        {
            _standaloneCentralCopyMenuItem.Visible = image || video;
            _standaloneCentralCopyMenuItem.Text = AppLocalization.Current.Get(video ? "viewer.menu.copyCurrentFrame" : "viewer.menu.copyImage");
        }
        if (_standaloneCentralSaveFrameMenuItem is not null) _standaloneCentralSaveFrameMenuItem.Visible = video;
        if (_standaloneCentralDetailsMenuItem is not null) _standaloneCentralDetailsMenuItem.Visible = video;
        if (_standaloneCentralImageInfoMenuItem is not null) _standaloneCentralImageInfoMenuItem.Visible = image;
        if (_standaloneCentralZoomMenuItem is not null) _standaloneCentralZoomMenuItem.Visible = image;
        if (_standaloneCentralRateMenuItem is not null) _standaloneCentralRateMenuItem.Visible = video;
        menuCopy.Text = AppLocalization.Current.Get(video ? "viewer.menu.copyCurrentFrame" : "viewer.menu.copyImage");
        menuCopy.Enabled = image || video;
    }

    internal void ShowStandaloneSurface(Control surface, bool retainForReuse = false)
    {
        ArgumentNullException.ThrowIfNull(surface);
        if (!IsStandalonePlayer)
            throw new InvalidOperationException("Standalone display surfaces are unavailable in the hosted Viewer.");
        if (!ReferenceEquals(_standaloneSurface, surface))
        {
            DetachStandaloneSurface(dispose: !_retainStandaloneSurface);

            if (surface.Parent is not null && !ReferenceEquals(surface.Parent, imageScrollPanel))
                surface.Parent.Controls.Remove(surface);

            _standaloneSurface = surface;
            _retainStandaloneSurface = retainForReuse;
            surface.Dock = DockStyle.Fill;
            surface.AllowDrop = true;
            surface.DragEnter -= Standalone_DragEnter;
            surface.DragDrop -= Standalone_DragDrop;
            surface.DragEnter += Standalone_DragEnter;
            surface.DragDrop += Standalone_DragDrop;
            AttachStandaloneCentralContextMenu(surface);
            imageScrollPanel.Controls.Add(surface);
            ApplyStandaloneChromeTheme(surface);
        }

        pictureBox1.Visible = false;
        imageScrollPanel.AutoScroll = false;
        _embeddedVideoPlayer.SetStandaloneViewerViewportVisible(true);
        _embeddedVideoPlayer.Visible = true;
        imageScrollPanel.Visible = true;
        surface.Visible = true;
        surface.BringToFront();
    }

    internal void SetStandaloneTransportState(
        bool useExternalState,
        bool hasMedia,
        bool isPlaying,
        bool canSeek,
        double positionSeconds,
        double durationSeconds,
        string? status)
    {
        if (IsStandalonePlayer)
            _embeddedVideoPlayer.SetStandaloneTransportState(
                useExternalState, hasMedia, isPlaying, canSeek, positionSeconds, durationSeconds, status);
    }

    internal void SetStandalonePlaybackRateOptions(IReadOnlyList<double>? rates, double currentRate, Action<double>? setRate)
    {
        if (IsStandalonePlayer)
            _embeddedVideoPlayer.SetStandaloneExternalPlaybackRateState(rates, currentRate, setRate);
    }

    internal void SetStandaloneEqualizerAvailable(bool available)
    {
        if (!IsStandalonePlayer) return;
        bool lostAudio = _audioAvailable && !available;
        _audioAvailable = available;
        _embeddedVideoPlayer.SetStandaloneEqualizerAvailable(available);
        if (lostAudio && _audioPanel != RightPanel.None) SelectAudioPanel(RightPanel.None);
        RefreshToolSelection();
    }

    internal void SetStandaloneStatus(string? message)
    {
        if (!IsStandalonePlayer) return;
        _standaloneStatusText = string.IsNullOrWhiteSpace(message) ? string.Empty : message.Trim();
        RefreshStandaloneStatusDisplay();
    }

    internal void BeginStandaloneStatusAreaHold(long generation)
    {
        if (!IsStandalonePlayer) return;
        if (_standaloneStatusAreaHoldGeneration is null)
        {
            _standaloneStatusVisibleBeforeMediaSwitch = statusStrip1.Visible;
            _standaloneStatusTextBeforeMediaSwitch = _standaloneStatusText;
        }
        _standaloneStatusAreaHoldGeneration = generation;
        RefreshStandaloneStatusDisplay();
    }

    internal void EndStandaloneStatusAreaHold(long generation)
    {
        if (!IsStandalonePlayer || _standaloneStatusAreaHoldGeneration != generation) return;
        _standaloneStatusAreaHoldGeneration = null;
        _standaloneStatusTextBeforeMediaSwitch = string.Empty;
        RefreshStandaloneStatusDisplay();
    }

    private void RefreshStandaloneStatusDisplay()
    {
        if (!IsStandalonePlayer || statusLabel is null) return;
        string zoom = _imageSourceKind == ImageSourceKind.File && pictureBox1.Image is not null
            ? AppLocalization.Current.Format("viewer.status.zoomPercent", (int)Math.Round(_zoom * 100))
            : string.Empty;
        string statusText = _standaloneStatusAreaHoldGeneration is not null
            ? _standaloneStatusTextBeforeMediaSwitch
            : _standaloneStatusText;
        statusLabel.Text = zoom.Length == 0
            ? statusText
            : statusText.Length == 0 ? zoom : $"{zoom}  |  {statusText}";
        bool statusAreaVisible = _standaloneStatusAreaHoldGeneration is not null
            ? _standaloneStatusVisibleBeforeMediaSwitch
            : statusLabel.Text.Length > 0;
        statusStrip1.Visible = !_standaloneFullscreenChromeHidden && statusAreaVisible;
    }

    private void SetViewerImageViewportVisible()
    {
        if (IsStandalonePlayer)
        {
            imageScrollPanel.AutoScroll = pictureBox1.Image is not null;
            _embeddedVideoPlayer.Visible = true;
            _embeddedVideoPlayer.SetStandaloneViewerViewportVisible(true);
            imageScrollPanel.Visible = true;
        }
        else
        {
            _embeddedVideoPlayer.Visible = false;
        }
    }

    private void SetViewerVideoViewportVisible()
    {
        if (IsStandalonePlayer)
        {
            imageScrollPanel.AutoScroll = false;
            _embeddedVideoPlayer.Visible = true;
            _embeddedVideoPlayer.SetStandaloneViewerViewportVisible(false);
            imageScrollPanel.Visible = false;
        }
        else
        {
            _embeddedVideoPlayer.Visible = true;
        }
    }

    internal void SetStandaloneTitle(string title)
    {
        if (IsStandalonePlayer)
            Text = string.IsNullOrWhiteSpace(title) ? "MidPlayer" : $"MidPlayer — {title}";
    }

    internal void ToggleStandaloneFullscreen()
    {
        if (IsStandalonePlayer) ToggleFullscreen();
    }

    internal void EnterStandaloneVideoFullscreen()
    {
        if (!IsStandalonePlayer || _imageSourceKind != ImageSourceKind.VideoPlayback) return;
        if (!_isFullscreen) ToggleFullscreen();
        else SetStandaloneFullscreenChromeHidden(true);
    }

    internal void ApplyStandalonePlayerSettings(
        ImageViewerSettings inherited,
        bool overrideImageFitLimits,
        int imageFitLimitWidth,
        int imageFitLimitHeight,
        bool overrideVideoSeekSettings,
        int videoSeekStepSeconds,
        int videoSkipSeconds,
        bool susieOverrideEnabled,
        MidFD.Configuration.SusiePluginSettings susiePlugins,
        string? frameSaveDirectory)
    {
        ArgumentNullException.ThrowIfNull(inherited);
        ArgumentNullException.ThrowIfNull(susiePlugins);
        if (!IsStandalonePlayer) return;

        _previewSettings.InitialFitLimitWidth = overrideImageFitLimits ? imageFitLimitWidth : inherited.InitialFitLimitWidth;
        _previewSettings.InitialFitLimitHeight = overrideImageFitLimits ? imageFitLimitHeight : inherited.InitialFitLimitHeight;
        _previewSettings.VideoSeekStepSeconds = overrideVideoSeekSettings ? videoSeekStepSeconds : inherited.VideoSeekStepSeconds;
        _previewSettings.VideoSkipSeconds = overrideVideoSeekSettings ? videoSkipSeconds : inherited.VideoSkipSeconds;
        _previewSettings.SusiePlugins = susieOverrideEnabled ? susiePlugins.Clone() : inherited.SusiePlugins.Clone();
        _embeddedVideoPlayer.VideoSeekStepSeconds = _previewSettings.VideoSeekStepSeconds;
        _standaloneFrameSaveDirectory = frameSaveDirectory;
        _susieDecoderService.UpdateSettings(_previewSettings.SusiePlugins);
    }

    internal void ShowUnifiedOpenDialog()
    {
        if (IsStandalonePlayer)
            _standaloneOpenDialog?.Invoke();
        else
            DispatchViewerCommand(ImageViewerCommandIds.ImageViewerOpen);
    }

    internal void ToggleStandaloneVideoPlayback()
    {
        if (IsStandalonePlayer && _imageSourceKind == ImageSourceKind.VideoPlayback && _embeddedVideoPlayer.HasMedia)
            _ = _embeddedVideoPlayer.TogglePlaybackAsync();
    }

    internal void PlayStandaloneVideoPlayback()
    {
        if (IsStandalonePlayer
            && _imageSourceKind == ImageSourceKind.VideoPlayback
            && _embeddedVideoPlayer.HasMedia
            && _embeddedVideoPlayer.CurrentPlaybackState != MidFD.ViewerIpc.ViewerVideoPlaybackState.Playing)
            _ = _embeddedVideoPlayer.TogglePlaybackAsync();
    }

    internal void StopStandaloneVideoPlayback()
    {
        if (IsStandalonePlayer && _imageSourceKind == ImageSourceKind.VideoPlayback && _embeddedVideoPlayer.HasMedia)
            _ = _embeddedVideoPlayer.StopCurrentMediaAsync();
    }

    internal long GetStandaloneVideoPositionMilliseconds()
        => IsStandalonePlayer && _imageSourceKind == ImageSourceKind.VideoPlayback
            ? _embeddedVideoPlayer.PositionMilliseconds
            : 0;

    internal long GetStandaloneVideoDurationMilliseconds()
        => IsStandalonePlayer && _imageSourceKind == ImageSourceKind.VideoPlayback
            ? _embeddedVideoPlayer.DurationMilliseconds
            : 0;

    internal void SeekStandaloneVideoToMilliseconds(long milliseconds)
    {
        if (IsStandalonePlayer && _imageSourceKind == ImageSourceKind.VideoPlayback)
            _embeddedVideoPlayer.SeekToMilliseconds(milliseconds);
    }

    internal void SetStandaloneVideoVolume(int volumePercent)
    {
        if (IsStandalonePlayer) _embeddedVideoPlayer.SetUserVolumeForStandalone(volumePercent);
    }

    private void HandleStandaloneEmbeddedVolumeChanged(int volumePercent)
    {
        int effectiveVolume = Math.Clamp(volumePercent, 0, 100);
        _userSelectedVideoVolumePercent = effectiveVolume;
        if (!IsStandalonePlayer) return;
        _standaloneSetChromeVolume?.Invoke(effectiveVolume);
        StandaloneVideoVolumeChanged?.Invoke(effectiveVolume);
    }

    internal bool SeekStandaloneVideoBySeconds(int seconds)
        => IsStandalonePlayer && ExecuteRegisteredCommand(
            seconds < 0 ? ImageViewerCommandAction.VideoSeekBackward : ImageViewerCommandAction.VideoSeekForward,
            Math.Abs(seconds));

    internal bool SetStandaloneVideoPlaybackRate(double rate)
        => IsStandalonePlayer && ExecuteRegisteredCommand(ImageViewerCommandAction.VideoSetPlaybackRate, null, rate);

    internal void ToggleStandaloneVideoDetails()
    {
        if (IsStandalonePlayer) _embeddedVideoPlayer.ToggleDetailsExpanded();
    }

    internal IReadOnlyList<double> StandaloneVideoSupportedRates
        => IsStandalonePlayer ? _embeddedVideoPlayer.SupportedPlaybackRates : VideoPlaybackRateContract.NormalOnly;

    internal double StandaloneVideoPlaybackRate
        => IsStandalonePlayer ? _embeddedVideoPlayer.PlaybackRate : 1d;

    internal int StandaloneVideoSkipSeconds
        => IsStandalonePlayer ? _embeddedVideoPlayer.VideoSeekStepSeconds : 10;

    internal bool StandaloneVideoDetailsExpanded
        => IsStandalonePlayer && _embeddedVideoPlayer.DetailsExpanded;

    internal void SetStandalonePlaylistOpen(bool isOpen)
    {
        if (!IsStandalonePlayer || _standaloneHost is null) return;
        if (isOpen && _audioPanel != RightPanel.None)
            SelectAudioPanel(RightPanel.None);
        bool changed = _standalonePlaylistOpen != isOpen;
        _standalonePlaylistOpen = isOpen;
        if (_standaloneDetachedPlaylistWindow is { IsDisposed: false } detached)
        {
            if (_standaloneFullscreenChromeHidden || !isOpen) detached.Hide();
            else if (!detached.Visible && detached.IsHandleCreated) detached.Show(this);
        }
        _embeddedVideoPlayer.SetStandalonePlaylistButtonState(isOpen);
        if (_standalonePlaylistMenuItem is not null)
            _standalonePlaylistMenuItem.Checked = isOpen;
        ApplyStandaloneHostVisibility();
        if (changed) _standalonePlaylistVisibilityChanged?.Invoke(isOpen);
        UpdateStandaloneMinimumSize();
    }

    internal void ToggleStandalonePlaylist()
    {
        bool show = _audioPanel != RightPanel.None || !_standalonePlaylistOpen;
        if (_audioPanel != RightPanel.None) SelectAudioPanel(RightPanel.None);
        SetStandalonePlaylistOpen(show);
    }

    private bool HasStandaloneEscapeOwnedPopup()
    {
        if (_standaloneHasChromePopup?.Invoke() == true) return true;
        if (IsVisualizerPopupOpen()) return true;
        if (menuStrip1.Items.OfType<ToolStripDropDownItem>().Any(HasOpenDropDown)) return true;
        return EnumerateControls(this).OfType<ComboBox>().Any(combo => combo.DroppedDown);
    }

    private bool IsVisualizerPopupOpen()
        => _standaloneVisualizerPopupMenu is not null
            && (_standaloneVisualizerPopupMenu.Visible
                || _standaloneVisualizerPopupMenu.Items.OfType<ToolStripDropDownItem>().Any(HasOpenDropDown));

    private void ApplyStandaloneVisualizerTheme()
    {
        _shellToolStripRenderer ??= new ImageViewerToolStripRenderer(_shellPalette);
        if (_standaloneVisualizerMenuItem is not null)
        {
            _standaloneVisualizerMenuItem.ForeColor = _shellPalette.PrimaryText;
            _standaloneVisualizerMenuItem.BackColor = _shellPalette.Background;
            if (_shellFont is not null)
                _standaloneVisualizerMenuItem.Font = _shellFont;
            _standaloneVisualizerMenuItem.DropDown.BackColor = _shellPalette.SecondaryBackground;
            _standaloneVisualizerMenuItem.DropDown.ForeColor = _shellPalette.PrimaryText;
            if (_shellFont is not null)
                _standaloneVisualizerMenuItem.DropDown.Font = _shellFont;
            _standaloneVisualizerMenuItem.DropDown.Renderer = _shellToolStripRenderer;
            ApplyToolStripItemTheme(_standaloneVisualizerMenuItem.DropDownItems);
        }

        if (_standaloneVisualizerPopupMenu is not null)
        {
            if (_shellFont is not null)
                _standaloneVisualizerPopupMenu.Font = _shellFont;
            _standaloneVisualizerPopupMenu.BackColor = _shellPalette.SecondaryBackground;
            _standaloneVisualizerPopupMenu.ForeColor = _shellPalette.PrimaryText;
            _standaloneVisualizerPopupMenu.RenderMode = ToolStripRenderMode.Professional;
            _standaloneVisualizerPopupMenu.Renderer = _shellToolStripRenderer;
            ApplyToolStripItemTheme(_standaloneVisualizerPopupMenu.Items);
        }
    }

    private bool HasStandalonePlaylistInputFocus()
        => _standalonePlaylistControl?.ContainsFocus == true
            || _standaloneDetachedPlaylistWindow?.ContainsFocus == true;

    private static bool HasOpenDropDown(ToolStripDropDownItem item)
        => item.DropDown.Visible || item.DropDownItems.OfType<ToolStripDropDownItem>().Any(HasOpenDropDown);

    private static IEnumerable<Control> EnumerateControls(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (Control descendant in EnumerateControls(child)) yield return descendant;
        }
    }

    internal void SetStandaloneFullscreenChromeHidden(bool hidden)
    {
        if (!IsStandalonePlayer || _standaloneHost is null) return;
        if (hidden == _standaloneFullscreenChromeHidden) return;
        if (hidden)
        {
            _standaloneMenuVisibleBeforeFullscreen = menuStrip1.Visible;
            _standaloneStatusVisibleBeforeFullscreen = statusStrip1.Visible;
            _standalonePlaylistOpenBeforeFullscreen = _standalonePlaylistOpen;
            _standaloneDetachedPlaylistVisibleBeforeFullscreen = _standaloneDetachedPlaylistWindow?.Visible == true;
            _standaloneFullscreenChromeHidden = true;
            menuStrip1.Visible = false;
            statusStrip1.Visible = false;
            _embeddedVideoPlayer.SetStandaloneControlsHidden(true);
            if (_standaloneDetachedPlaylistWindow is { Visible: true } detached) detached.Hide();
        }
        else
        {
            _standaloneFullscreenChromeHidden = false;
            menuStrip1.Visible = _standaloneMenuVisibleBeforeFullscreen;
            statusStrip1.Visible = _standaloneStatusVisibleBeforeFullscreen;
            _embeddedVideoPlayer.SetStandaloneControlsHidden(false);
            _standalonePlaylistOpen = _standalonePlaylistOpenBeforeFullscreen;
            if (_standaloneDetachedPlaylistVisibleBeforeFullscreen) _standaloneDetachedPlaylistWindow?.Show(this);
        }
        ApplyStandaloneHostVisibility();
        UpdateStandaloneMinimumSize();
        PerformLayout();
    }

    internal void ClearStandaloneMedia()
        => _ = ClearStandaloneMediaAsync();

    internal Task ClearStandaloneMediaAsync()
        => ClearStandaloneMediaAsync(preserveCurrentSurface: false);

    internal async Task ClearStandaloneMediaAsync(bool preserveCurrentSurface)
    {
        if (!IsStandalonePlayer) return;
        ++_loadRequestId;
        ++_imageGeneration;
        _pendingFirstPaintRequestId = 0;
        _imageDecodeCts?.Cancel();
        _mediaLoadCts?.Cancel();
        _activeLoadIsSelectionFollow = false;
        _activeLoadPath = null;
        _currentPath = null;
        _imageSourceKind = ImageSourceKind.Unknown;
        if (!preserveCurrentSurface)
            await _embeddedVideoPlayer.StopForReuseAsync();
        if (IsDisposed || Disposing) return;
        if (preserveCurrentSurface)
        {
            ClearSelection();
            ClearHistory();
            ResetTonePreview();
            return;
        }
        _embeddedVideoPlayer.Visible = true;
        _embeddedVideoPlayer.SetStandaloneViewerViewportVisible(true);
        _embeddedVideoPlayer.SetStatusMessage(null);
        HideStandaloneSurfaceForViewerMedia();
        pictureBox1.Image = null;
        pictureBox1.Visible = true;
        imageScrollPanel.AutoScroll = false;
        DisposeImage(_displayImage);
        DisposeImage(_originalImage);
        _displayImage = null;
        _originalImage = null;
        ClearSelection();
        ClearHistory();
        ResetTonePreview();
        statusLabel.Text = string.Empty;
        SetStandaloneStatus(null);
        SetStandaloneTitle(string.Empty);
    }

    internal void ToggleStandalonePlaylistDetachment()
    {
        if (!IsStandalonePlayer || _standalonePlaylistControl is null || _standalonePlaylistHost is null) return;
        if (_standalonePlaylistControl.Parent is Form detached)
        {
            RedockStandalonePlaylist(detached, openAfterRedock: true);
            return;
        }
        if (!ReferenceEquals(_standalonePlaylistControl.Parent, _standalonePlaylistHost)) return;

        var window = new Form
        {
            Text = "MidPlayer Playlist",
            StartPosition = FormStartPosition.Manual,
            Size = new Size(Math.Max(ScaleShellLogical(300), _standaloneGetPlaylistMinimumWidth?.Invoke() ?? 0),
                Math.Max(ScaleShellLogical(420), _standaloneGetPlaylistMinimumHeight?.Invoke() ?? 0)),
            MinimumSize = new Size(ScaleShellLogical(250), ScaleShellLogical(280))
        };
        _standalonePlaylistHost.Controls.Remove(_standalonePlaylistControl);
        window.Controls.Add(_standalonePlaylistControl);
        _standalonePlaylistControl.Dock = DockStyle.Fill;
        (_standalonePlaylistControl as IStandalonePlaylistDetachedState)?.SetDetached(true);
        _standaloneDetachedPlaylistWindow = window;
        window.FormClosing += (_, e) =>
        {
            if (e.CloseReason != CloseReason.UserClosing || _standalonePlaylistRedocking) return;
            MoveStandalonePlaylistToDockedHost();
            if (ReferenceEquals(_standaloneDetachedPlaylistWindow, window))
                _standaloneDetachedPlaylistWindow = null;
            SetStandalonePlaylistOpen(false);
        };
        window.FormClosed += (_, _) =>
        {
            if (ReferenceEquals(_standaloneDetachedPlaylistWindow, window))
                _standaloneDetachedPlaylistWindow = null;
            ApplyStandaloneHostVisibility();
        };
        ApplyStandaloneHostVisibility();
        SetStandalonePlaylistOpen(true);
        window.Show(this);
        UpdateStandaloneMinimumSize();
    }

    private void RedockStandalonePlaylist(Form window, bool openAfterRedock)
    {
        _standalonePlaylistRedocking = true;
        try
        {
            MoveStandalonePlaylistToDockedHost();
            if (ReferenceEquals(_standaloneDetachedPlaylistWindow, window))
                _standaloneDetachedPlaylistWindow = null;
            SetStandalonePlaylistOpen(openAfterRedock);
            window.Close();
        }
        finally
        {
            _standalonePlaylistRedocking = false;
        }
    }

    private void MoveStandalonePlaylistToDockedHost()
    {
        if (_standalonePlaylistControl is null || _standalonePlaylistHost is null) return;
        _standalonePlaylistControl.Parent?.Controls.Remove(_standalonePlaylistControl);
        if (!_standalonePlaylistHost.Controls.Contains(_standalonePlaylistControl))
            _standalonePlaylistHost.Controls.Add(_standalonePlaylistControl);
        _standalonePlaylistControl.Dock = DockStyle.Fill;
        (_standalonePlaylistControl as IStandalonePlaylistDetachedState)?.SetDetached(false);
    }

    private void HideStandaloneSurfaceForViewerMedia()
    {
        if (!IsStandalonePlayer || _standaloneSurface is null) return;
        DetachStandaloneSurface(dispose: !_retainStandaloneSurface);
        pictureBox1.Visible = true;
        _embeddedVideoPlayer.Visible = true;
        _embeddedVideoPlayer.SetStandaloneViewerViewportVisible(true);
    }

    private void DetachStandaloneSurface(bool dispose)
    {
        Control? surface = _standaloneSurface;
        if (surface is null) return;

        surface.Visible = false;
        surface.DragEnter -= Standalone_DragEnter;
        surface.DragDrop -= Standalone_DragDrop;
        imageScrollPanel.Controls.Remove(surface);
        _standaloneSurface = null;
        _retainStandaloneSurface = false;
        if (dispose) surface.Dispose();
    }

    private void Standalone_DragEnter(object? sender, DragEventArgs e)
    {
        e.Effect = TryGetStandaloneDropPaths(e.Data, out string[] paths)
            && (_standaloneCanAcceptPaths?.Invoke(paths) ?? false)
                ? DragDropEffects.Copy
                : DragDropEffects.None;
    }

    private void Standalone_DragDrop(object? sender, DragEventArgs e)
    {
        e.Effect = DragDropEffects.None;
        if (!TryGetStandaloneDropPaths(e.Data, out string[] paths)
            || !(_standaloneCanAcceptPaths?.Invoke(paths) ?? false)) return;
        _standaloneOpenPaths?.Invoke(paths);
        e.Effect = DragDropEffects.Copy;
    }

    private void ConfigureStandaloneCentralContextMenu(Action? playPause, Action? stop)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem(AppLocalization.Current.Get("player.menu.openMedia"), null, (_, _) => _standaloneOpenDialog?.Invoke()));
        menu.Items.Add(new ToolStripMenuItem(AppLocalization.Current.Get("player.menu.togglePlaylist"), null,
            (_, _) => ToggleStandalonePlaylist()));
        var settings = new ToolStripMenuItem(AppLocalization.Current.Get("player.menu.settings"), null, (_, _) => _standaloneSettingsRequested?.Invoke());
        menu.Items.Add(settings);
        _standaloneCentralMidiSettingsMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.menu.midiOutputSettings"), null,
            (_, _) => _standaloneShowMidiSettings?.Invoke()) { Visible = false };
        menu.Items.Add(_standaloneCentralMidiSettingsMenuItem);
        menu.Items.Add(new ToolStripSeparator());
        _standaloneCentralPlayPauseMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.transport.playPause"), null, (_, _) => playPause?.Invoke());
        _standaloneCentralStopMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.transport.stop"), null, (_, _) => stop?.Invoke());
        menu.Items.Add(_standaloneCentralPlayPauseMenuItem);
        menu.Items.Add(_standaloneCentralStopMenuItem);
        _standaloneCentralSeekBackMenuItem = new ToolStripMenuItem(AppLocalization.Current.Format("player.transport.seekBackSeconds", 10), null, (_, _) => RunStandaloneContextSeek(-10));
        _standaloneCentralSeekForwardMenuItem = new ToolStripMenuItem(AppLocalization.Current.Format("player.transport.seekForwardSeconds", 10), null, (_, _) => RunStandaloneContextSeek(10));
        menu.Items.Add(_standaloneCentralSeekBackMenuItem);
        menu.Items.Add(_standaloneCentralSeekForwardMenuItem);
        _standaloneCentralVolumeMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.audio.volume"));
        foreach (int volume in new[] { 0, 25, 50, 75, 100 })
            _standaloneCentralVolumeMenuItem.DropDownItems.Add(new ToolStripMenuItem($"{volume}%", null,
                (_, _) => _standaloneSetChromeVolume?.Invoke(volume)));
        menu.Items.Add(_standaloneCentralVolumeMenuItem);
        _standaloneCentralFullscreenMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.menu.toggleFullscreen"), null,
            (_, _) => DispatchViewerCommand(ImageViewerCommandIds.ImageViewerFullscreenToggle));
        menu.Items.Add(_standaloneCentralFullscreenMenuItem);
        _standaloneCentralCopyMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("viewer.menu.copyImage"), null,
            (_, _) => DispatchViewerCommand(ImageViewerCommandIds.ImageViewerCopy));
        menu.Items.Add(_standaloneCentralCopyMenuItem);
        _standaloneCentralSaveFrameMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("viewer.menu.saveCurrentFrame"), null,
            (_, _) => DispatchViewerCommand(ImageViewerCommandIds.ImageViewerVideoSaveFrame));
        menu.Items.Add(_standaloneCentralSaveFrameMenuItem);
        _standaloneCentralDetailsMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.menu.toggleVideoDetails"), null,
            (_, _) => ToggleStandaloneVideoDetails());
        menu.Items.Add(_standaloneCentralDetailsMenuItem);
        _standaloneCentralRateMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.video.playbackRate"));
        foreach (double rate in new[] { 0.5d, 0.75d, 1d, 1.25d, 1.5d, 2d })
            _standaloneCentralRateMenuItem.DropDownItems.Add(new ToolStripMenuItem(AppLocalization.Current.Format("player.video.playbackRateMultiple", rate), null,
                (_, _) => ExecuteRegisteredCommand(ImageViewerCommandAction.VideoSetPlaybackRate, null, rate)));
        menu.Items.Add(_standaloneCentralRateMenuItem);
        _standaloneCentralImageInfoMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("viewer.menu.imageInfo"), null,
            (_, _) => DispatchViewerCommand(ImageViewerCommandIds.ImageViewerShowInfo));
        menu.Items.Add(_standaloneCentralImageInfoMenuItem);
        _standaloneCentralZoomMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("viewer.zoom.title"));
        _standaloneCentralZoomMenuItem.DropDownItems.Add(new ToolStripMenuItem(AppLocalization.Current.Get("viewer.zoom.fit"), null,
            (_, _) => FitStandaloneImageToWindow()));
        _standaloneCentralZoomMenuItem.DropDownItems.Add(new ToolStripMenuItem(AppLocalization.Current.Get("viewer.zoom.in"), null,
            (_, _) => DispatchViewerCommand(ImageViewerCommandIds.ImageViewerZoomIn)));
        _standaloneCentralZoomMenuItem.DropDownItems.Add(new ToolStripMenuItem(AppLocalization.Current.Get("viewer.zoom.out"), null,
            (_, _) => DispatchViewerCommand(ImageViewerCommandIds.ImageViewerZoomOut)));
        _standaloneCentralZoomMenuItem.DropDownItems.Add(new ToolStripMenuItem("100%", null,
            (_, _) => DispatchViewerCommand(ImageViewerCommandIds.ImageViewerZoomReset)));
        menu.Items.Add(_standaloneCentralZoomMenuItem);
        menu.Opening += (_, _) =>
        {
            settings.Enabled = true;
            if (_standaloneCentralPlayPauseMenuItem is not null) _standaloneCentralPlayPauseMenuItem.Enabled = _standaloneCentralHasMedia;
            if (_standaloneCentralStopMenuItem is not null) _standaloneCentralStopMenuItem.Enabled = _standaloneCentralHasMedia;
            if (_standaloneCentralPlayPauseMenuItem is not null)
                _standaloneCentralPlayPauseMenuItem.Text = AppLocalization.Current.Get(_standaloneContextIsPlaying ? "player.transport.pause" : "player.transport.playPause");
            if (_standaloneCentralSeekBackMenuItem is not null && _standaloneContextKind == StandaloneContextKind.Video)
                _standaloneCentralSeekBackMenuItem.Text = AppLocalization.Current.Format("player.transport.seekBackSeconds", _previewSettings.VideoSeekStepSeconds);
            if (_standaloneCentralSeekForwardMenuItem is not null && _standaloneContextKind == StandaloneContextKind.Video)
                _standaloneCentralSeekForwardMenuItem.Text = AppLocalization.Current.Format("player.transport.seekForwardSeconds", _previewSettings.VideoSeekStepSeconds);
        };
        _standaloneCentralContextMenu = menu;
        AttachStandaloneCentralContextMenu(imageScrollPanel);
        AttachStandaloneCentralContextMenu(pictureBox1);
        AttachStandaloneCentralContextMenu(_embeddedVideoPlayer);
    }

    private void RunStandaloneContextSeek(int seconds)
    {
        if (_standaloneContextKind == StandaloneContextKind.Video)
        {
            DispatchViewerCommand(seconds < 0
                ? ImageViewerCommandIds.ImageViewerVideoSeekBackward
                : ImageViewerCommandIds.ImageViewerVideoSeekForward,
                Math.Abs(seconds));
            return;
        }
        _standaloneSkip?.Invoke(seconds);
    }

    private void AttachStandaloneCentralContextMenu(Control root)
    {
        if (_standaloneCentralContextMenu is null) return;
        if (root is not ButtonBase and not ComboBox and not TrackBar and not TextBoxBase
            && root.ContextMenuStrip is null)
            root.ContextMenuStrip = _standaloneCentralContextMenu;
        root.ControlAdded -= StandaloneCentralContextControlAdded;
        root.ControlAdded += StandaloneCentralContextControlAdded;
        foreach (Control child in root.Controls)
            AttachStandaloneCentralContextMenu(child);
    }

    private void StandaloneCentralContextControlAdded(object? sender, ControlEventArgs e)
    {
        if (e.Control is Control child)
            AttachStandaloneCentralContextMenu(child);
    }

    private void FitStandaloneImageToWindow()
    {
        if (!IsStandalonePlayer || _imageSourceKind == ImageSourceKind.VideoPlayback || _displayImage is null) return;
        ApplyStandaloneImageFit(_displayImage);
    }

    private void ApplyStandaloneImageFit(Image image)
    {
        if (!IsStandalonePlayer || _imageSourceKind == ImageSourceKind.VideoPlayback) return;
        if (imageScrollPanel.ClientSize.Width <= 0 || imageScrollPanel.ClientSize.Height <= 0)
        {
            _standaloneImageFit = true;
            QueueStandaloneImageFit();
            return;
        }

        int fitWidth = Math.Max(1, Math.Min(imageScrollPanel.ClientSize.Width, _previewSettings.InitialFitLimitWidth));
        int fitHeight = Math.Max(1, Math.Min(imageScrollPanel.ClientSize.Height, _previewSettings.InitialFitLimitHeight));
        float zoom = Math.Min(1f, Math.Min((float)fitWidth / image.Width, (float)fitHeight / image.Height));
        _standaloneImageFit = true;
        _standaloneApplyingImageFit = true;
        try { SetZoom(zoom); }
        finally { _standaloneApplyingImageFit = false; }
    }

    private void QueueStandaloneImageFit()
    {
        if (!IsStandalonePlayer || !_standaloneImageFit || _imageSourceKind == ImageSourceKind.VideoPlayback
            || _displayImage is null || _standaloneImageFitPending || IsDisposed || Disposing)
            return;
        if (!imageScrollPanel.IsHandleCreated) return;

        _standaloneImageFitPending = true;
        void Apply()
        {
            _standaloneImageFitPending = false;
            FitStandaloneImageToWindow();
        }

        try { imageScrollPanel.BeginInvoke((Action)Apply); }
        catch (InvalidOperationException) { _standaloneImageFitPending = false; }
    }

    private void UpdateStandaloneMinimumSize()
    {
        if (!IsStandalonePlayer || _standaloneChrome is null) return;

        int nonClientHeight = Math.Max(0, Height - ClientSize.Height);
        int nonClientWidth = Math.Max(0, Width - ClientSize.Width);
        int contentMinimumHeight = _standalonePlaylistOpen
            ? Math.Max(ScaleShellLogical(96), _standaloneGetPlaylistMinimumHeight?.Invoke() ?? 0)
            : ScaleShellLogical(96);
        int requiredClientHeight = GetStandaloneChromeHeight()
            + (menuStrip1.Visible ? menuStrip1.Height : 0)
            + (statusStrip1.Visible ? statusStrip1.Height : 0)
            + contentMinimumHeight;
        int minimumHeight = Math.Max(
            _standaloneOriginalMinimumSize.Height,
            requiredClientHeight + nonClientHeight);
        int playlistWidth = _standalonePlaylistOpen && _standaloneDetachedPlaylistWindow is null
            ? GetStandalonePlaylistDisplayWidth()
            : 0;
        int requiredClientWidth = ScaleShellLogical(400) + playlistWidth;
        MinimumSize = new Size(
            Math.Max(_standaloneOriginalMinimumSize.Width, requiredClientWidth + nonClientWidth),
            minimumHeight);
        if (Height < MinimumSize.Height)
            Height = MinimumSize.Height;
        if (_audioPanel != RightPanel.None && _standaloneLayout is not null && !_standaloneFullscreenChromeHidden)
        {
            int targetAudioWidth = GetStandaloneAudioPanelDisplayWidth();
            if ((int)Math.Round(_standaloneLayout.ColumnStyles[1].Width) != targetAudioWidth)
            {
                _standaloneLayout.ColumnStyles[1].Width = targetAudioWidth;
                _standaloneLayout.PerformLayout();
            }
        }
    }

    private int GetStandaloneAudioPanelDisplayWidth()
    {
        int preferred = ScaleShellLogical(360);
        int maxAllowed = Math.Max(0, (int)Math.Floor(ClientSize.Width * 0.42));
        return Math.Min(preferred, maxAllowed);
    }

    private int GetStandaloneChromeHeight()
        => IsStandalonePlayer && !_standaloneFullscreenChromeHidden ? _embeddedVideoPlayer.PlaybackControlsHeight : 0;

    private int GetStandalonePlaylistDisplayWidth()
    {
        int minimum = Math.Max(ScaleShellLogical(190), _standaloneGetPlaylistMinimumWidth?.Invoke() ?? 0);
        int preferred = ScaleShellLogical(240);
        int maximum = Math.Max(minimum, ClientSize.Width - ScaleShellLogical(420));
        return Math.Clamp(preferred, minimum, maximum);
    }

    internal void ToggleStandaloneDsp() => SelectAudioPanel(RightPanel.Dsp);

    private void ShowAudioPanel(RightPanel panel)
    {
        if (panel == RightPanel.None || _audioPanel == panel) return;
        SelectAudioPanel(panel);
    }

    private void CloseAudioPanel()
    {
        if (_audioPanel != RightPanel.None)
            SelectAudioPanel(RightPanel.None);
    }

    private void SelectAudioPanel(RightPanel panel)
    {
        if (_audioPanel == RightPanel.Dsp && panel != RightPanel.Dsp) _cancelPreview?.Invoke();
        _audioPanel = _audioPanel == panel ? RightPanel.None : panel;
        ApplyStandaloneHostVisibility();
    }

    private void ApplyStandaloneHostVisibility()
    {
        if (_standaloneHost is null || _standaloneLayout is null) return;
        bool showDsp = VisiblePanel == RightPanel.Dsp;
        bool showEq = VisiblePanel == RightPanel.Equalizer;
        bool showAudio = showEq || showDsp;
        bool showPlaylist = VisiblePanel == RightPanel.Playlist;
        RefreshToolSelection();
        _standaloneLayout.SuspendLayout();
        try
        {
            _standaloneLayout.ColumnStyles[1].Width = showAudio
                ? GetStandaloneAudioPanelDisplayWidth()
                : showPlaylist ? GetStandalonePlaylistDisplayWidth() : 0;
            if (_standaloneAudioHost is not null) _standaloneAudioHost.Visible = showAudio;
            if (_standaloneDspControl is not null) _standaloneDspControl.Visible = showDsp;
            if (_standaloneRightHost is not null) _standaloneRightHost.Visible = showAudio || showPlaylist;
            if (_eqHost != null) _eqHost.Visible = showEq;
            if (_standalonePlaylistHost is not null)
                _standalonePlaylistHost.Visible = showPlaylist;
            if (_standalonePlaylistControl is not null && ReferenceEquals(_standalonePlaylistControl.Parent, _standalonePlaylistHost))
                _standalonePlaylistControl.Visible = showPlaylist;
            RefreshStandaloneAudioHeaderTheme();
            _standaloneLayout.PerformLayout();
        }
        finally { _standaloneLayout.ResumeLayout(performLayout: true); }
    }

    private void RefreshStandaloneAudioHeaderTheme()
    {
        if (_standaloneAudioHost is null || _standaloneAudioHeader is null) return;
        _standaloneAudioHost.BackColor = _shellPalette.Background;
        _standaloneAudioHeader.BackColor = _shellPalette.SecondaryBackground;
        if (_standaloneAudioContentHost is not null)
            _standaloneAudioContentHost.BackColor = _shellPalette.Background;
        if (_eqHost is not null)
            _eqHost.BackColor = _shellPalette.Background;

        bool eqActive = VisiblePanel == RightPanel.Equalizer;
        bool dspActive = VisiblePanel == RightPanel.Dsp;
        StyleHeaderButton(_standaloneAudioEqTabButton, eqActive);
        StyleHeaderButton(_standaloneAudioDspTabButton, dspActive);
        StyleHeaderButton(_standaloneAudioCloseButton, active: false);
    }

    private void StyleHeaderButton(Button? button, bool active)
    {
        if (button is null) return;
        button.Font = _shellFont ?? Font;
        if (_shellPalette.HighContrast)
        {
            button.BackColor = active ? SystemColors.Highlight : SystemColors.Control;
            button.ForeColor = active ? SystemColors.HighlightText : SystemColors.ControlText;
            button.FlatAppearance.BorderColor = SystemColors.WindowText;
            button.FlatAppearance.BorderSize = 1;
            return;
        }

        button.BackColor = active ? _shellPalette.Accent : _shellPalette.Background;
        button.ForeColor = active ? Color.White : _shellPalette.PrimaryText;
        button.FlatAppearance.BorderColor = active ? _shellPalette.Accent : _shellPalette.Separator;
        button.FlatAppearance.BorderSize = 1;
    }

    private static bool TryGetStandaloneDropPaths(IDataObject? data, out string[] paths)
    {
        paths = [];
        if (data is null || !data.GetDataPresent(DataFormats.FileDrop, autoConvert: false)
            || data.GetData(DataFormats.FileDrop, autoConvert: false) is not string[] dropped
            || dropped.Length == 0)
            return false;

        paths = dropped.Where(path => !string.IsNullOrWhiteSpace(path)).ToArray();
        return paths.Length > 0;
    }
}
