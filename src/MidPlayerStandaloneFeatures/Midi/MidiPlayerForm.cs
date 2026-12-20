using System.Windows.Forms;
using System.Text.RegularExpressions;
using MidFD.Localization;
using MidFD.StandaloneAudio;

namespace MidFD.StandaloneMidi;

internal enum MidiDisplayMode
{
    Keyboard,
    PianoRoll,
    FallingNotes,
    MelodyTap
}

internal static class MidiDisplayModeIds
{
    public const string Keyboard = "keyboard";
    public const string PianoRoll = "piano-roll";
    public const string FallingNotes = "falling-notes";
    public const string MelodyTap = "melody-tap";

    public static MidiDisplayMode Parse(string? id) => id switch
    {
        PianoRoll => MidiDisplayMode.PianoRoll,
        FallingNotes => MidiDisplayMode.FallingNotes,
        MelodyTap => MidiDisplayMode.MelodyTap,
        _ => MidiDisplayMode.Keyboard
    };

    public static string ToId(MidiDisplayMode mode) => mode switch
    {
        MidiDisplayMode.PianoRoll => PianoRoll,
        MidiDisplayMode.FallingNotes => FallingNotes,
        MidiDisplayMode.MelodyTap => MelodyTap,
        _ => Keyboard
    };

    public static string Normalize(string? id) => ToId(Parse(id));
}

internal sealed class MidiWorkspaceControl : UserControl
{
    private sealed record MidiOutputChoice(string Key, string Label)
    {
        public override string ToString() => Label;
    }

    private readonly AudioOutputCoordinator _audioOutput;
    private readonly MidiPlaybackSession _session;
    private Func<string, string, float>? _soundFontGainResolver;
    private readonly MidiMonitorControl _monitor = new();
    private readonly MidiPianoRollControl _pianoRoll = new();
    private readonly MidiNoteStrikeTracker _noteStrikeTracker = new();
    private readonly Label _statusLabel = new();
    private readonly MidFD.MediaThemedComboBox _channelFilter = new();
    private readonly MidFD.MediaThemedComboBox _melodyChannel = new();

    private readonly MidFD.MediaThemedComboBox _outputSelection = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260, MaxDropDownItems = 16 };
    private readonly MidFD.MediaThemedComboBox _viewMode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
    private readonly Label _channelLabel = new() { Text = "CH", AutoSize = true };
    private readonly Label _melodyLabel = new() { Text = AppLocalization.Current.Get("player.midi.displayChannel"), AutoSize = true };
    private MidiDisplayMode _selectedView = MidiDisplayMode.Keyboard;
    private bool _pianoScrollInitialized;
    private int _pianoScrollY;
    private readonly Button _changeOutput = new() { Text = AppLocalization.Current.Get("player.midi.outputSettings"), AutoSize = true };
    private readonly ToolTip _outputToolTip = new();
    private readonly Panel _pianoPanel = new();
    private Panel? _monitorPanel;
    private bool _changingView;
    internal SpectrumVisualizerControl? Spectrum { get; private set; }
    internal bool ShowingPcm { get; private set; }
    internal bool SoftwareOutput { get; private set; }
    internal bool SoftwarePlaying { get; private set; }
    internal event Action<bool>? PcmViewRequested;

    internal void SetPcmAvailable(bool available)
    {
        if (available && _viewMode.Items.Count == 4) _viewMode.Items.Add("PCM");
        if (!available && _viewMode.Items.Count > 4)
        {
            SetPcmVisible(false);
            _viewMode.Items.RemoveAt(4);
        }
    }

    internal void SetPcmVisible(bool show)
    {
        if (ShowingPcm == show || _monitorPanel is null) return;
        _changingView = true;
        try
        {
            ShowingPcm = show;
            if (show)
            {
                if (Spectrum is null)
                {
                    Spectrum = new SpectrumVisualizerControl { Dock = DockStyle.Fill };
                    Spectrum.SetPcmMode();
                    _monitorPanel.Controls.Add(Spectrum);
                }
                _viewMode.SelectedIndex = 4;
                Spectrum.Visible = true;
                Spectrum.BringToFront();
                _monitor.Visible = false;
                _pianoPanel.Visible = false;
                _monitorPanel.Visible = true;
                if (_monitorPanel.Parent is TableLayoutPanel layout)
                {
                    layout.RowStyles[0] = new RowStyle(SizeType.Percent, 100);
                    layout.RowStyles[1] = new RowStyle(SizeType.Absolute, 0);
                }
            }
            else
            {
                Spectrum!.Visible = false;
                Spectrum.ClearFrame();
                _monitor.Visible = true;
                _viewMode.SelectedIndex = (int)_selectedView;
                SelectTimelineView(_selectedView, false);
            }
        }
        finally { _changingView = false; }
    }
    private readonly MidiFallingNotesControl _fallingNotes = new();
    private readonly MidiMelodyTapControl _melodyTap = new();
    private FlowLayoutPanel? _toolbar;
    private Control? _channelGroup, _melodyGroup;
    private readonly System.Windows.Forms.Timer _refreshTimer = new() { Interval = 33 };
    private readonly System.Windows.Forms.Timer _centralClickTimer = new() { Interval = SystemInformation.DoubleClickTime };
    private bool _monitorRefreshActive;
    private bool _updatingOutputSelection;
    private bool _centralClickEnabled = true;
    private bool _doubleClickFullscreenEnabled;
    private bool _singleClickPending;
    private string? _loadFailureStatus;
    private string _appliedOutputSelection = "system-default";
    private long _mediaGeneration;
    private MidiTextEncodingMode _textEncodingMode = MidiTextEncodingMode.Automatic;

    public event Action<long>? NaturalPlaybackEnded;
    public event Action<MidiPlaybackSnapshot>? SnapshotUpdated;
    public event Action? ChangeOutputRequested;
    public event Action<string>? OutputSelectionRequested;
    public event Action? PlaybackToggleRequested;
    public event Action? FullscreenToggleRequested;
    public event Action<string>? DisplayModeChanged;

    public bool IsPlaying => _session.Snapshot().IsPlaying;
    public bool IsPaused => _session.Snapshot().IsPaused;
    public string StatusMessage => _loadFailureStatus ?? _session.Snapshot().StatusMessage;
    internal string LocalizedStatusMessage => LocalizeStatusMessage(StatusMessage);
    public double PositionSeconds => _session.Snapshot().PositionSeconds;
    public double DurationSeconds => _session.Snapshot().Timeline?.DurationSeconds ?? 0;
    public MidiPlaybackSnapshot CurrentSnapshot => _session.Snapshot();
    public double PlaybackSpeed => _session.Snapshot().Speed;
    public string AppliedOutputSelection => _appliedOutputSelection;
    public string DisplayModeId => MidiDisplayModeIds.ToId(_selectedView);

    internal void SetSoundFontGainResolver(Func<string, string, float> resolver)
        => _soundFontGainResolver = resolver ?? throw new ArgumentNullException(nameof(resolver));

    internal bool SetSoundFontGainForNextStart(string path, string contentSha256, float gain)
    {
        if (string.IsNullOrWhiteSpace(path)
            || !_appliedOutputSelection.StartsWith("sf2:", StringComparison.Ordinal)) return false;
        try
        {
            string selectedPath = Path.GetFullPath(_appliedOutputSelection["sf2:".Length..]);
            string measuredPath = Path.GetFullPath(path);
            if (!string.Equals(selectedPath, measuredPath, StringComparison.OrdinalIgnoreCase)) return false;
            return _session.SetSoftwareOutputGainForNextStart(measuredPath, contentSha256, gain);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
    public Size MinimumReadableSurfaceSize
    {
        get
        {
            Size monitor = _selectedView == MidiDisplayMode.Keyboard ? _monitor.MinimumReadableSize : new Size(360, 180);
            Size toolbar = _toolbar?.GetPreferredSize(new Size(Math.Max(monitor.Width, Width), 0)) ?? Size.Empty;
            int padding = Padding.Horizontal + 16;
            int statusHeight = Math.Max(Font.Height + 8, _statusLabel.GetPreferredSize(Size.Empty).Height);
            return new Size(Math.Max(monitor.Width, toolbar.Width + padding),
                monitor.Height + toolbar.Height + statusHeight + 16);
        }
    }

    public MidiWorkspaceControl(AudioOutputCoordinator audioOutput, string? initialDisplayModeId = null)
    {
        _audioOutput = audioOutput ?? throw new ArgumentNullException(nameof(audioOutput));
        _selectedView = MidiDisplayModeIds.Parse(initialDisplayModeId);
        _session = new MidiPlaybackSession(null, null, _audioOutput);
        Dock = DockStyle.Fill;
        BackColor = Color.FromArgb(25, 30, 37);
        ForeColor = Color.Gainsboro;
        Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = BackColor,
            Padding = new Padding(8)
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(root);

        root.Controls.Add(BuildToolbar(), 0, 0);

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = BackColor
        };
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
        var monitorPanel = new Panel { Dock = DockStyle.Fill, BackColor = BackColor };
        _monitorPanel = monitorPanel;
        _monitor.Dock = DockStyle.Fill;
        monitorPanel.Controls.Add(_monitor);
        content.Controls.Add(monitorPanel, 0, 0);
        _pianoPanel.Dock = DockStyle.Fill;
        _pianoPanel.AutoScroll = true;
        _pianoPanel.Visible = false;
        _pianoRoll.Dock = DockStyle.Top;
        _pianoRoll.Height = 24 + (8 * 128);
        _pianoPanel.Controls.Add(_pianoRoll);
        _fallingNotes.Visible = false;
        _fallingNotes.Dock = DockStyle.Fill;
        _pianoPanel.Controls.Add(_fallingNotes);
        _melodyTap.Visible = false;
        _melodyTap.Dock = DockStyle.Fill;
        _pianoPanel.Controls.Add(_melodyTap);
        content.Controls.Add(_pianoPanel, 0, 1);
        root.Controls.Add(content, 0, 1);

        _statusLabel.Dock = DockStyle.Fill;
        _statusLabel.TextAlign = ContentAlignment.MiddleLeft;
        _statusLabel.ForeColor = Color.FromArgb(169, 185, 199);
        root.Controls.Add(_statusLabel, 0, 2);

        _monitor.DisplayChannelSelected += SelectDisplayChannel;
        _monitor.DisplayChannelDoubleClicked += channelIndex =>
        {
            SelectDisplayChannel(channelIndex);
            _viewMode.SelectedIndex = (int)MidiDisplayMode.MelodyTap;
        };
        _monitor.MuteChanged += (channel, muted) =>
        {
            _noteStrikeTracker.Rebase();
            _session.SetChannelMute(channel, muted);
            RefreshSnapshot();
        };
        _monitor.SoloChanged += (channel, solo) =>
        {
            _noteStrikeTracker.Rebase();
            _session.SetChannelSolo(channel, solo);
            RefreshSnapshot();
        };
        _monitor.PlaybackSurfaceClicked += () =>
        {
            if (!_centralClickEnabled) return;
            if (!_doubleClickFullscreenEnabled)
            {
                PlaybackToggleRequested?.Invoke();
                return;
            }
            if (_singleClickPending)
            {
                CancelPendingCentralClick();
                return;
            }
            _singleClickPending = true;
            _centralClickTimer.Start();
        };
        _monitor.PlaybackSurfaceDoubleClicked += () =>
        {
            if (!_doubleClickFullscreenEnabled) return;
            CancelPendingCentralClick();
            FullscreenToggleRequested?.Invoke();
        };
        _centralClickTimer.Tick += (_, _) =>
        {
            _centralClickTimer.Stop();
            if (!_singleClickPending) return;
            _singleClickPending = false;
            PlaybackToggleRequested?.Invoke();
        };
        _outputSelection.SelectedIndexChanged += (_, _) =>
        {
            if (!_updatingOutputSelection && _outputSelection.SelectedItem is MidiOutputChoice choice)
            {
                _outputToolTip.SetToolTip(_outputSelection, GetOutputChoiceToolTip(choice));
                OutputSelectionRequested?.Invoke(choice.Key);
            }
        };
        _refreshTimer.Tick += (_, _) => RefreshSnapshot();
        Disposed += (_, _) =>
        {
            _refreshTimer.Stop();
            _centralClickTimer.Dispose();
            _outputToolTip.Dispose();
        };
        Disposed += (_, _) => _session.Dispose();
        _session.PlaybackEnded += generation =>
        {
            if (generation == _mediaGeneration)
                NaturalPlaybackEnded?.Invoke(_mediaGeneration);
        };
        RefreshSnapshot();
        SelectTimelineView(_selectedView, notifyOwner: false);
        SelectDefaultOutput();
    }

    public bool LoadMidiPath(string path, long mediaGeneration)
    {
        try
        {
            _loadFailureStatus = null;

            _noteStrikeTracker.Reset();
            _melodyTap.Reset();
            _mediaGeneration = mediaGeneration;
            _session.LoadFile(path, _textEncodingMode, mediaGeneration);
            _pianoScrollInitialized = false;
            _melodyChannel.Items.Clear();
            var melodyChoices = MidiMelodyChannelCatalog.Build(_session.Snapshot().Timeline);
            _melodyChannel.Items.AddRange(melodyChoices);
            _melodyChannel.SelectedItem = MidiMelodyChannelCatalog.SelectInitialChoice(melodyChoices);
            RefreshSnapshot();
            if (_selectedView == MidiDisplayMode.PianoRoll) RestorePianoScroll();
            return true;
        }
        catch (Exception ex)
        {
            _noteStrikeTracker.Reset();
            _melodyTap.Reset();
            _session.Unload();
            _melodyChannel.Items.Clear();
            var unselectedChoices = MidiMelodyChannelCatalog.Build(null);
            _melodyChannel.Items.AddRange(unselectedChoices);
            _melodyChannel.SelectedItem = MidiMelodyChannelCatalog.SelectInitialChoice(unselectedChoices);
            _monitor.DisplayChannelIndex = null;
            _loadFailureStatus = AppLocalization.Current.Format("player.midi.openFileFailed", Path.GetFileName(path), ex.Message);
            RefreshSnapshot();
            return false;
        }
    }

    public void Play() { _session.Play(); RefreshSnapshot(); }
    public void Pause() { _session.Pause(); RefreshSnapshot(); }
    public void Stop() { _noteStrikeTracker.Rebase(); _melodyTap.Reset(); _session.Stop(); RefreshSnapshot(); }
    public void Seek(double seconds) { _noteStrikeTracker.Rebase(); _melodyTap.Reset(); _session.Seek(seconds); RefreshSnapshot(); }
    public void SetMasterVolumePercent(int volumePercent) => _session.SetMasterVolumePercent(volumePercent);

    public void SetCentralClickSettings(bool clickEnabled, bool doubleClickFullscreenEnabled)
    {
        _centralClickEnabled = clickEnabled;
        _doubleClickFullscreenEnabled = doubleClickFullscreenEnabled;
        if (!_centralClickEnabled || !_doubleClickFullscreenEnabled) CancelPendingCentralClick();
    }

    public void CancelPendingCentralClick()
    {
        _singleClickPending = false;
        _centralClickTimer.Stop();
    }

    public void SetAvailableOutputChoices(IEnumerable<(string Key, string Label)> choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        string selectedKey = _appliedOutputSelection;
        _updatingOutputSelection = true;
        _outputSelection.BeginUpdate();
        try
        {
            _outputSelection.Items.Clear();
            foreach ((string key, string label) in choices)
                _outputSelection.Items.Add(new MidiOutputChoice(key, label));
            int selected = -1;
            for (int index = 0; index < _outputSelection.Items.Count; index++)
                if (_outputSelection.Items[index] is MidiOutputChoice choice
                    && string.Equals(choice.Key, selectedKey, StringComparison.OrdinalIgnoreCase))
                    selected = index;
            _outputSelection.SelectedIndex = selected;
            int widest = _outputSelection.Items.Cast<object>()
                .Select(item => TextRenderer.MeasureText(item.ToString() ?? string.Empty, _outputSelection.Font).Width + 28)
                .DefaultIfEmpty(_outputSelection.Width)
                .Max();
            int limit = Math.Max(_outputSelection.Width, Screen.FromControl(this).WorkingArea.Width - 48);
            _outputSelection.DropDownWidth = Math.Min(Math.Max(_outputSelection.Width, widest), limit);
            if (selected >= 0 && _outputSelection.Items[selected] is MidiOutputChoice selectedChoice)
                _outputToolTip.SetToolTip(_outputSelection, GetOutputChoiceToolTip(selectedChoice));
        }
        finally
        {
            _outputSelection.EndUpdate();
            _updatingOutputSelection = false;
        }
    }

    public void RestoreAppliedOutputChoice()
    {
        _updatingOutputSelection = true;
        try
        {
            for (int index = 0; index < _outputSelection.Items.Count; index++)
                if (_outputSelection.Items[index] is MidiOutputChoice choice
                    && string.Equals(choice.Key, _appliedOutputSelection, StringComparison.OrdinalIgnoreCase))
                {
                    _outputSelection.SelectedIndex = index;
                    _outputToolTip.SetToolTip(_outputSelection, GetOutputChoiceToolTip(choice));
                    return;
                }
            _outputSelection.SelectedIndex = -1;
        }
        finally { _updatingOutputSelection = false; }
    }

    public void SetPlaybackSpeed(double speed)
    {
        _session.SetSpeed(speed);
        RefreshSnapshot();
    }

    public void SetTextEncoding(MidiTextEncodingMode mode)
    {
        _textEncodingMode = mode;
        _session.SetTextEncoding(mode);
        RefreshSnapshot();
    }

    public bool ApplyOutputSelection(string selection)
    {
        bool applied;
        if (string.IsNullOrWhiteSpace(selection) || selection == "system-default")
        {
            IReadOnlyList<MidiOutputDevice> devices = MidiPlaybackSession.EnumerateMidiOutputs();
            MidiOutputDevice? selected = devices.FirstOrDefault(device => device.IsMicrosoftGs) ?? devices.FirstOrDefault();
            applied = selected is null ? DisableMidiOutput() : _session.OpenMidiOutput(selected.DeviceIndex);
            if (applied) { _appliedOutputSelection = "system-default"; _loadFailureStatus = null; }
            RefreshSnapshot();
            return applied;
        }
        if (selection.StartsWith("device:", StringComparison.Ordinal))
        {
            string name = selection["device:".Length..];
            MidiOutputDevice? device = MidiPlaybackSession.EnumerateMidiOutputs()
                .FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
            if (device is null) return ReportOutputFailure(AppLocalization.Current.Format("player.midi.outputDeviceMissing", name));
            applied = _session.OpenMidiOutput(device.DeviceIndex);
            if (applied) { _appliedOutputSelection = $"device:{device.Name}"; _loadFailureStatus = null; }
            RefreshSnapshot();
            return applied;
        }
        if (selection.StartsWith("sf2:", StringComparison.Ordinal))
        {
            string path = selection["sf2:".Length..];
            applied = File.Exists(path)
                ? _session.LoadSoundFont(path, (loadedPath, loadedSha256) =>
                    _soundFontGainResolver?.Invoke(loadedPath, loadedSha256) ?? 1f)
                : false;
            if (!applied) return ReportOutputFailure(File.Exists(path) ? _session.Snapshot().StatusMessage : AppLocalization.Current.Format("player.midi.soundFontMissing", path));
            _appliedOutputSelection = $"sf2:{Path.GetFullPath(path)}";
            _loadFailureStatus = null;
            RefreshSnapshot();
            return true;
        }
        if (selection.StartsWith("sfz:", StringComparison.Ordinal))
        {
            string path = selection["sfz:".Length..];
            applied = File.Exists(path) ? _session.LoadSfz(path) : false;
            if (!applied) return ReportOutputFailure(File.Exists(path) ? _session.Snapshot().StatusMessage : AppLocalization.Current.Format("player.midi.sfzMissing", path));
            _appliedOutputSelection = $"sfz:{Path.GetFullPath(path)}";
            _loadFailureStatus = null;
            RefreshSnapshot();
            return true;
        }
        return ReportOutputFailure(AppLocalization.Current.Get("player.midi.savedOutputUnknown"));
    }

    public void SetMonitorRefreshActive(bool active)
    {
        if (_monitorRefreshActive == active) return;
        _monitorRefreshActive = active;
        if (active && !_refreshTimer.Enabled) _refreshTimer.Start();
        else if (!active && _refreshTimer.Enabled) _refreshTimer.Stop();
    }

    private Control BuildToolbar()
    {
        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            BackColor = Color.FromArgb(31, 38, 47),
            Padding = new Padding(8)
        };
        _toolbar = toolbar;

        _changeOutput.Margin = new Padding(2, 1, 8, 1);
        _changeOutput.Click += (_, _) => ChangeOutputRequested?.Invoke();
        _outputSelection.Margin = new Padding(2, 1, 2, 1);
        _outputSelection.AccessibleName = AppLocalization.Current.Get("player.midi.outputAccessibleName");
        _outputToolTip.SetToolTip(_outputSelection, AppLocalization.Current.Get("player.midi.outputToolTip"));
        toolbar.Controls.Add(ToolbarGroup(new Label { Text = AppLocalization.Current.Get("player.midi.output"), AutoSize = true }, _outputSelection, _changeOutput));
        _viewMode.Items.AddRange([
            AppLocalization.Current.Get("player.midi.viewMode.keyboard"),
            AppLocalization.Current.Get("player.midi.viewMode.pianoRoll"),
            AppLocalization.Current.Get("player.midi.viewMode.fallingNotes"),
            AppLocalization.Current.Get("player.midi.viewMode.melodyTap")]);
        _viewMode.SelectedIndex = (int)_selectedView;
        _viewMode.SelectedIndexChanged += (_, _) =>
        {
            if (_changingView || _viewMode.SelectedIndex < 0) return;
            int index = _viewMode.SelectedIndex;
            if (index == 4) PcmViewRequested?.Invoke(true);
            else
            {
                if (ShowingPcm)
                {
                    PcmViewRequested?.Invoke(false);
                    if (index != _viewMode.SelectedIndex) _viewMode.SelectedIndex = index;
                    return;
                }
                SelectTimelineView((MidiDisplayMode)index);
            }
        };
        toolbar.Controls.Add(ToolbarGroup(new Label { Text = AppLocalization.Current.Get("player.midi.viewMode"), AutoSize = true }, _viewMode));
        _channelFilter.DropDownStyle = ComboBoxStyle.DropDownList;
        string allChannelsLabel = AppLocalization.Current.Get("player.midi.allChannels");
        int allChannelsTextWidth = TextRenderer.MeasureText(
            allChannelsLabel,
            _channelFilter.Font,
            Size.Empty,
            TextFormatFlags.NoPadding).Width;
        _channelFilter.Width = Math.Max(
            80,
            allChannelsTextWidth + SystemInformation.VerticalScrollBarWidth + 10);
        _channelFilter.Items.Add(allChannelsLabel);
        for (int index = 1; index <= 16; index++) _channelFilter.Items.Add($"CH{index:00}");
        _channelFilter.SelectedIndex = 0;
        _channelFilter.SelectedIndexChanged += (_, _) =>
        {
            _noteStrikeTracker.Rebase();
            RefreshSnapshot();
        };
        _channelGroup = ToolbarGroup(_channelLabel, _channelFilter);
        toolbar.Controls.Add(_channelGroup);
        _melodyChannel.DropDownStyle = ComboBoxStyle.DropDownList;
        _melodyChannel.Width = 320;
        _melodyChannel.DropDownWidth = 460;
        _melodyChannel.Items.AddRange(MidiMelodyChannelCatalog.Build(null));
        _melodyChannel.SelectedIndex = 0;
        _melodyChannel.SelectedIndexChanged += (_, _) =>
        {
            _noteStrikeTracker.Rebase();
            _melodyTap.Reset();
            RefreshSnapshot();
        };
        _melodyGroup = ToolbarGroup(_melodyLabel, _melodyChannel);
        toolbar.Controls.Add(_melodyGroup);
        toolbar.SizeChanged += (_, _) =>
        {
            FitToolbarInput(_outputSelection, 260);
            FitToolbarInput(_melodyChannel, 320);
        };

        return toolbar;
    }

    private void FitToolbarInput(ComboBox input, int maximumWidth)
    {
        if (_toolbar is null || input.Parent is not FlowLayoutPanel group) return;
        int others = group.Controls.Cast<Control>().Where(c => !ReferenceEquals(c, input))
            .Sum(c => c.GetPreferredSize(Size.Empty).Width + c.Margin.Horizontal);
        int available = _toolbar.ClientSize.Width - _toolbar.Padding.Horizontal - group.Margin.Horizontal
            - others - input.Margin.Horizontal;
        int width = Math.Clamp(available, 130, maximumWidth);
        if (input.Width != width) input.Width = width;
    }

    private static Control ToolbarGroup(params Control[] items)
    {
        var group = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false, Margin = new Padding(0, 1, 8, 1), Padding = Padding.Empty };
        foreach (Control item in items)
        {
            if (item is Label) item.Margin = new Padding(0, 5, 4, 0);
            if (item is ComboBox combo) combo.DropDownWidth = Math.Max(combo.DropDownWidth, 360);
            group.Controls.Add(item);
        }
        return group;
    }

    private void SelectDisplayChannel(int channelIndex)
    {
        for (int index = 0; index < _melodyChannel.Items.Count; index++)
            if (_melodyChannel.Items[index] is MidiMelodyChannelChoice choice && choice.ChannelIndex == channelIndex)
            {
                _melodyChannel.SelectedIndex = index;
                return;
            }
    }

    private void SelectDefaultOutput()
    {
        ApplyOutputSelection("system-default");
    }

    private void RefreshSnapshot()
    {
        if (IsDisposed) return;
        MidiPlaybackSnapshot snapshot = _session.Snapshot();
        _monitor.SetPlaybackSnapshot(snapshot);
        SoftwareOutput = snapshot.OutputMode is MidiOutputMode.SoundFont or MidiOutputMode.Sfz;
        SoftwarePlaying = SoftwareOutput && snapshot.IsPlaying;
        _monitor.DisplayChannelIndex = (_melodyChannel.SelectedItem as MidiMelodyChannelChoice)?.ChannelIndex;
        UpdateOutputSelectionPresentation(snapshot);
        _statusLabel.Text = LocalizeStatusMessage(_loadFailureStatus ?? snapshot.StatusMessage);

        int? selectedChannel = _channelFilter.SelectedIndex > 0 ? _channelFilter.SelectedIndex - 1 : null;
        IReadOnlyList<MidiNoteStrike> strikes = _noteStrikeTracker.Update(snapshot.Timeline,
            snapshot.Timeline?.Notes, snapshot.PositionSeconds, snapshot.Speed, snapshot.IsPlaying, snapshot.IsPaused);
        _pianoRoll.SetSnapshot(snapshot, selectedChannel, strikes);
        _fallingNotes.SetSnapshot(snapshot, selectedChannel, strikes);
        _melodyTap.SetSnapshot(snapshot, (_melodyChannel.SelectedItem as MidiMelodyChannelChoice)?.ChannelIndex, strikes);
        SnapshotUpdated?.Invoke(snapshot);
    }

    private void SelectTimelineView(MidiDisplayMode view, bool notifyOwner = true)
    {
        bool changed = _selectedView != view;
        if (_selectedView == MidiDisplayMode.PianoRoll) _pianoScrollY = -_pianoPanel.AutoScrollPosition.Y;
        _selectedView = view;
        _noteStrikeTracker.Rebase();
        _melodyTap.Reset();
        bool keyboard = view == MidiDisplayMode.Keyboard;
        _pianoPanel.Visible = !keyboard;
        if (_monitorPanel is not null) _monitorPanel.Visible = keyboard;
        _pianoRoll.Visible = view == MidiDisplayMode.PianoRoll;
        _fallingNotes.Visible = view == MidiDisplayMode.FallingNotes;
        _melodyTap.Visible = view == MidiDisplayMode.MelodyTap;
        _pianoPanel.AutoScroll = view == MidiDisplayMode.PianoRoll;
        if (view != MidiDisplayMode.PianoRoll) _pianoPanel.AutoScrollPosition = Point.Empty;
        if (_channelGroup is not null) _channelGroup.Visible = view is MidiDisplayMode.PianoRoll or MidiDisplayMode.FallingNotes;
        if (_melodyGroup is not null) _melodyGroup.Visible = view == MidiDisplayMode.MelodyTap;
        var parent = _pianoPanel.Parent as TableLayoutPanel;
        if (parent is not null)
        {
            parent.RowStyles[0].SizeType = keyboard ? SizeType.Percent : SizeType.Absolute;
            parent.RowStyles[0].Height = keyboard ? 100 : 0;
            parent.RowStyles[1].SizeType = keyboard ? SizeType.Absolute : SizeType.Percent;
            parent.RowStyles[1].Height = keyboard ? 0 : 100;
            parent.PerformLayout();
        }
        RefreshSnapshot();
        if (view == MidiDisplayMode.PianoRoll) RestorePianoScroll();
        if (notifyOwner && changed) DisplayModeChanged?.Invoke(MidiDisplayModeIds.ToId(view));
    }

    private void RestorePianoScroll()
    {
        _pianoPanel.PerformLayout();
        if (!_pianoScrollInitialized)
        {
            _pianoScrollY = _pianoRoll.GetInitialVerticalScroll(_pianoPanel.ClientSize.Height);
            _pianoScrollInitialized = true;
        }
        _pianoPanel.AutoScrollPosition = new Point(0, _pianoScrollY);
    }

    private void UpdateOutputSelectionPresentation(MidiPlaybackSnapshot snapshot)
    {
        if (_outputSelection.Items.Count == 0) return;

        int selectedIndex = _outputSelection.SelectedIndex;
        for (int index = 0; index < _outputSelection.Items.Count; index++)
        {
            if (_outputSelection.Items[index] is not MidiOutputChoice choice
                || !string.Equals(choice.Key, "system-default", StringComparison.OrdinalIgnoreCase))
                continue;

            string label = string.Equals(_appliedOutputSelection, "system-default", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(snapshot.OutputDescription)
                && !string.Equals(snapshot.OutputDescription, "音源未選択", StringComparison.Ordinal)
                ? AppLocalization.Current.Format("player.midi.defaultOutputWithDevice", snapshot.OutputDescription)
                : AppLocalization.Current.Get("player.settings.midiOutputSystemDefault");
            if (!string.Equals(choice.Label, label, StringComparison.Ordinal))
            {
                _updatingOutputSelection = true;
                _outputSelection.BeginUpdate();
                try
                {
                    _outputSelection.Items[index] = choice with { Label = label };
                    _outputSelection.SelectedIndex = selectedIndex;
                }
                finally
                {
                    _outputSelection.EndUpdate();
                    _updatingOutputSelection = false;
                }
            }

            if (_outputSelection.SelectedItem is MidiOutputChoice selectedChoice)
                _outputToolTip.SetToolTip(_outputSelection, GetOutputChoiceToolTip(selectedChoice, snapshot.OutputDescription));
            return;
        }
    }

    private static string GetOutputChoiceToolTip(MidiOutputChoice choice, string? currentOutput = null)
    {
        if (string.Equals(choice.Key, "system-default", StringComparison.OrdinalIgnoreCase))
            return string.IsNullOrWhiteSpace(currentOutput) || currentOutput == "音源未選択"
                ? AppLocalization.Current.Get("player.midi.defaultOutputToolTip")
                : AppLocalization.Current.Format("player.midi.currentOutputToolTip", currentOutput);
        if (choice.Key.StartsWith("sf2:", StringComparison.OrdinalIgnoreCase)
            || choice.Key.StartsWith("sfz:", StringComparison.OrdinalIgnoreCase))
            return choice.Key[(choice.Key.IndexOf(':') + 1)..];
        return choice.Label;
    }

    private static string FormatTime(double seconds)
    {
        TimeSpan time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)time.TotalMinutes:00}:{time.Seconds:00}";
    }

    private bool DisableMidiOutput()
    {
        _session.DisableOutput();
        return true;
    }

    private bool ReportOutputFailure(string message)
    {
        _loadFailureStatus = message;
        RefreshSnapshot();
        return false;
    }

    internal static string LocalizeStatusMessage(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        string? localized = message switch
        {
            "MIDI/KARを開いてください。" => AppLocalization.Current.Get("player.midi.openPrompt"),
            "MIDI/KARを開けません。" => AppLocalization.Current.Get("player.midi.openFailed"),
            "MIDI出力を切り替えました。" => AppLocalization.Current.Get("player.midi.outputChanged"),
            "Microsoft GS Wavetable Synthを選択しました." => AppLocalization.Current.Get("player.midi.microsoftGsSelected"),
            "MIDI出力deviceを選択しました。" => AppLocalization.Current.Get("player.midi.outputDeviceSelected"),
            "再生中" => AppLocalization.Current.Get("player.status.playing"),
            "一時停止" => AppLocalization.Current.Get("player.status.paused"),
            "停止" => AppLocalization.Current.Get("player.status.stopped"),
            "再生終了" => AppLocalization.Current.Get("player.status.playbackEnded"),
            "MIDI出力を無効にしました。SoundFontを選択するとソフトウェア再生できます。" => AppLocalization.Current.Get("player.midi.outputDisabled"),
            "位置を再構成しました。音源の音色包絡は復元されません。" => AppLocalization.Current.Get("player.midi.positionReconstructed"),
            "出力音源がこのMIDI eventを受け付けませんでした。" => AppLocalization.Current.Get("player.midi.outputRejectedEvent"),
            _ => null
        };
        if (localized is not null) return localized;

        (string Prefix, string Key)[] formattedPrefixes =
        [
            ("MIDI出力を開けません。現在の音源は維持しています: ", "player.midi.outputOpenFailedKept"),
            ("MIDI出力を切り替えられませんでした: ", "player.midi.outputSwitchFailed"),
            ("SoundFontを読み込めません。現在の音源は維持しています: ", "player.midi.soundFontLoadFailedKept"),
            ("SFZを読み込めません。現在の音源は維持しています: ", "player.midi.sfzLoadFailedKept"),
            ("音源は切り替わりましたがWASAPI再開に失敗しました: ", "player.midi.outputChangedResumeFailed"),
            ("SysEx送出失敗: ", "player.midi.sysexSendFailed"),
            ("MIDI event送出失敗: ", "player.midi.eventSendFailed"),
            ("MIDI出力失敗: ", "player.midi.outputFailed")
        ];
        foreach ((string prefix, string key) in formattedPrefixes)
            if (message.StartsWith(prefix, StringComparison.Ordinal))
                return AppLocalization.Current.Format(key, message[prefix.Length..]);

        Match timeline = Regex.Match(message, "^Format (?<format>\\d+), (?<events>\\d+) event, (?<duration>[0-9]+(?:\\.[0-9]+)?)秒$");
        if (timeline.Success)
            return AppLocalization.Current.Format("player.midi.timelineSummary",
                timeline.Groups["format"].Value, timeline.Groups["events"].Value, timeline.Groups["duration"].Value);
        Match unsupportedFormat = Regex.Match(message, "^MIDI Format (?<format>\\d+)には対応していません。Format 0/1を指定してください。$");
        if (unsupportedFormat.Success)
            return AppLocalization.Current.Format("player.midi.unsupportedFormat", unsupportedFormat.Groups["format"].Value);
        if (message == "MIDI/KARファイルではありません。")
            return AppLocalization.Current.Get("player.midi.invalidFile");
        if (message == "MIDIにtrackがありません。")
            return AppLocalization.Current.Get("player.midi.noTracks");
        if (message == "SysExの長さprefixが不正です。")
            return AppLocalization.Current.Get("player.midi.invalidSysexLengthPrefix");
        if (message == "SysExの長さprefixとpayloadが一致しません。")
            return AppLocalization.Current.Get("player.midi.sysexLengthMismatch");
        if (message.StartsWith("再生中（MIDI音源またはSoundFontを選択してください）。", StringComparison.Ordinal))
            return AppLocalization.Current.Get("player.midi.playingWithoutOutput");
        return message;
    }
}
