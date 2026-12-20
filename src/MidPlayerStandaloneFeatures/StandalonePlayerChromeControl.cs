using System.Drawing;
using MidFD.Localization;
using MidFD.StandaloneAudio;

namespace MidFD.Standalone;

internal sealed class StandalonePlayerChromeControl : UserControl
{
    private readonly Button _open = ButtonOf(AppLocalization.Current.Get("player.chrome.open"));
    private readonly Button _previous = ButtonOf("◀|");
    private readonly Button _play = ButtonOf("▶");
    private readonly Button _pause = ButtonOf("Ⅱ");
    private readonly Button _stop = ButtonOf("■");
    private readonly Button _next = ButtonOf("|▶");
    private readonly Button _playlistButton = ButtonOf("Playlist");
    private readonly Button _audioOptionsButton = ButtonOf(AppLocalization.Current.Get("player.chrome.audioSettings"));
    private readonly Button _dspButton = ButtonOf("DSP…");
    private readonly Button _videoOptionsButton = ButtonOf(AppLocalization.Current.Get("player.chrome.videoOptions"));
    private readonly Label _volumeLabel = LabelOf(AppLocalization.Current.Get("player.audio.volume"));
    private readonly TrackBar _position = new() { Minimum = 0, Maximum = 10000, TickStyle = TickStyle.None, Dock = DockStyle.Fill };
    private readonly TrackBar _volume = new() { Minimum = 0, Maximum = 100, Value = 80, TickStyle = TickStyle.None };
    private readonly Label _time = new() { AutoSize = true, Text = "00:00 / 00:00", TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label _status = new() { AutoSize = true, Text = AppLocalization.Current.Get("player.status.openMediaPrompt"), TextAlign = ContentAlignment.MiddleLeft };
    private readonly TableLayoutPanel _root = new();
    private readonly FlowLayoutPanel _transport = new();
    private readonly ContextMenuStrip _audioMenu = new();
    private readonly ContextMenuStrip _videoMenu = new();
    private readonly ToolStripMenuItem _videoRateMenu = new(AppLocalization.Current.Get("player.video.playbackRate"));
    private readonly ToolStripMenuItem _replayGainMenu = new("ReplayGain");
    private readonly ToolStripMenuItem _replayGainOff = new("Off");
    private readonly ToolStripMenuItem _replayGainTrack = new("Track");
    private readonly ToolStripMenuItem _replayGainAlbum = new("Album");
    private readonly ToolStripMenuItem _videoSkipBack = new();
    private readonly ToolStripMenuItem _videoSkipForward = new();
    private readonly ToolStripMenuItem _videoDetails = new(AppLocalization.Current.Get("player.video.showDetails"));
    private bool _dragging;
    private bool _updating;
    private bool _initialized;
    private bool _hasVideo;
    private bool _audioOptionsAvailable;
    private bool _detailsExpanded;
    private int _videoSkipSeconds = 10;
    private double _videoPlaybackRate = 1d;
    private IReadOnlyList<double> _supportedPlaybackRates = VideoPlaybackRateContract.NormalOnly;
    private ReplayGainMode _replayGainMode;
    private (Color Background, Color SecondaryBackground, Color PrimaryText, Color SecondaryText,
        Color Separator, Color Accent, Color DisabledText, bool HighContrast)? _palette;

    public StandalonePlaylistControl Playlist { get; } = new();
    public event Action? OpenRequested;
    public event Action? PlaylistToggleRequested;
    public event Action? PreviousRequested;
    public event Action? PlayRequested;
    public event Action? PauseRequested;
    public event Action? StopRequested;
    public event Action? NextRequested;
    public event Action<double>? SeekRequested;
    public event Action<int>? VolumeChanged;
    public event Action<ReplayGainMode>? ReplayGainModeChanged;
    public event Action? AudioOptionsRequested;
    public event Action<int>? VideoSkipRequested;
    public event Action<double>? VideoPlaybackRateRequested;
    public event Action? VideoDetailsToggleRequested;

    internal ToolStripMenuItem ReplayGainMenu => _replayGainMenu;
    internal bool IsPlaylistStacked => false;
    internal Button PlaylistToggleButton => _playlistButton;
    internal TrackBar VolumeTrackBar => _volume;
    internal Button VideoOptionsButton => _videoOptionsButton;
    internal int VolumePercent => _volume.Value;
    internal bool HasOpenPopup => _audioMenu.Visible || _videoMenu.Visible || _audioMenu.Items.OfType<ToolStripDropDownItem>().Any(item => item.DropDown.Visible)
        || _videoMenu.Items.OfType<ToolStripDropDownItem>().Any(item => item.DropDown.Visible);
    internal int ChromePreferredHeight => Math.Max(1, GetPreferredSize(new Size(Math.Max(1, Width), 0)).Height);

    public StandalonePlayerChromeControl()
    {
        Dock = DockStyle.Fill;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Margin = Padding.Empty;

        _root.Name = "standaloneResponsiveRoot";
        _root.Dock = DockStyle.Fill;
        _root.AutoSize = true;
        _root.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _root.ColumnCount = 1;
        _root.RowCount = 3;
        _root.Margin = Padding.Empty;
        _root.Padding = new Padding(6);
        _root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _transport.Dock = DockStyle.Fill;
        _transport.AutoSize = true;
        _transport.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _transport.FlowDirection = FlowDirection.LeftToRight;
        _transport.WrapContents = true;
        _transport.Margin = Padding.Empty;
        _transport.Padding = new Padding(2);
        foreach (Button button in new[] { _open, _previous, _play, _pause, _stop, _next, _playlistButton, _audioOptionsButton, _videoOptionsButton })
            _transport.Controls.Add(button);
        _transport.Controls.Add(_volumeLabel);
        _transport.Controls.Add(_volume);
        _dspButton.Visible = false;
        _transport.Controls.Add(_dspButton);
        _root.Controls.Add(_transport, 0, 0);

        var seekRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty
        };
        seekRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        seekRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _position.MinimumSize = new Size(ScaleLogical(120), 0);
        _position.Width = ScaleLogical(180);
        _time.Margin = new Padding(ScaleLogical(4), 0, ScaleLogical(4), 0);
        seekRow.Controls.Add(_position, 0, 0);
        seekRow.Controls.Add(_time, 1, 0);
        _root.Controls.Add(seekRow, 0, 1);

        _status.Name = "standalonePlaybackStatus";
        _status.AutoEllipsis = true;
        _status.Margin = new Padding(ScaleLogical(4), 2, ScaleLogical(4), ScaleLogical(2));
        _root.Controls.Add(_status, 0, 2);
        Controls.Add(_root);

        _audioOptionsButton.Click += (_, _) => _audioMenu.Show(_audioOptionsButton, 0, _audioOptionsButton.Height);
        _dspButton.Click += (_, _) => AudioOptionsRequested?.Invoke();
        _playlistButton.Click += (_, _) => PlaylistToggleRequested?.Invoke();
        _videoOptionsButton.Click += (_, _) => _videoMenu.Show(_videoOptionsButton, 0, _videoOptionsButton.Height);
        _open.Click += (_, _) => OpenRequested?.Invoke();
        _previous.Click += (_, _) => PreviousRequested?.Invoke();
        _play.Click += (_, _) => PlayRequested?.Invoke();
        _pause.Click += (_, _) => PauseRequested?.Invoke();
        _stop.Click += (_, _) => StopRequested?.Invoke();
        _next.Click += (_, _) => NextRequested?.Invoke();
        _position.MouseDown += (_, _) => _dragging = true;
        _position.MouseUp += (_, _) =>
        {
            _dragging = false;
            SeekRequested?.Invoke((double)_position.Value / _position.Maximum);
        };
        _position.Scroll += (_, _) =>
        {
            if (!_updating && !_dragging)
                SeekRequested?.Invoke((double)_position.Value / _position.Maximum);
        };
        _volume.Scroll += (_, _) => VolumeChanged?.Invoke(_volume.Value);
        _audioMenu.Items.Add(_replayGainMenu);
        _audioMenu.Items.Add(new ToolStripSeparator());
        _audioMenu.Items.Add(new ToolStripMenuItem(AppLocalization.Current.Get("player.menu.output"), null, (_, _) => AudioOptionsRequested?.Invoke()));
        _replayGainMenu.DropDownItems.AddRange([_replayGainOff, _replayGainTrack, _replayGainAlbum]);
        _replayGainOff.Click += (_, _) => SelectReplayGain(ReplayGainMode.Off);
        _replayGainTrack.Click += (_, _) => SelectReplayGain(ReplayGainMode.Track);
        _replayGainAlbum.Click += (_, _) => SelectReplayGain(ReplayGainMode.Album);
        _videoMenu.Opening += (_, _) => RefreshVideoMenu();
        _videoSkipBack.Click += (_, _) => VideoSkipRequested?.Invoke(-_videoSkipSeconds);
        _videoSkipForward.Click += (_, _) => VideoSkipRequested?.Invoke(_videoSkipSeconds);
        _videoDetails.Click += (_, _) => VideoDetailsToggleRequested?.Invoke();
        _videoMenu.Items.AddRange([_videoSkipBack, _videoSkipForward, new ToolStripSeparator(), _videoRateMenu, _videoDetails]);
        _initialized = true;
        SetReplayGainMode(ReplayGainMode.Off);
        UpdateResponsiveLayout();
    }

    public void SetItems(IReadOnlyList<StandaloneMediaItem> items, int selectedIndex,
        Guid? activeEntryId = null, string? failurePath = null)
        => Playlist.SetItems(items, selectedIndex, activeEntryId, failurePath);

    public void SetStatus(string message)
    {
        if (string.Equals(_status.Text, message, StringComparison.Ordinal)) return;
        _status.Text = message;
        UpdateResponsiveLayout();
    }

    public void SetPosition(double positionSeconds, double durationSeconds)
    {
        _updating = true;
        try
        {
            _position.Enabled = durationSeconds > 0;
            _position.Value = durationSeconds <= 0
                ? 0
                : Math.Clamp((int)Math.Round(positionSeconds / durationSeconds * _position.Maximum), 0, _position.Maximum);
            _time.Text = $"{FormatTime(positionSeconds)} / {FormatTime(durationSeconds)}";
        }
        finally { _updating = false; }
    }

    public void SetVolume(int volumePercent)
    {
        _updating = true;
        try { _volume.Value = Math.Clamp(volumePercent, _volume.Minimum, _volume.Maximum); }
        finally { _updating = false; }
    }

    public void SetReplayGainMode(ReplayGainMode mode)
    {
        _replayGainMode = mode;
        _replayGainOff.Checked = mode == ReplayGainMode.Off;
        _replayGainTrack.Checked = mode == ReplayGainMode.Track;
        _replayGainAlbum.Checked = mode == ReplayGainMode.Album;
    }

    internal void SetPlaylistVisible(bool visible)
    {
        _playlistButton.Text = AppLocalization.Current.Get(visible ? "player.playlist.close" : "player.playlist.open");
        _playlistButton.AccessibleName = _playlistButton.Text;
    }

    internal void SetAudioOptionsAvailable(bool available)
    {
        if (_audioOptionsAvailable == available) return;
        _audioOptionsAvailable = available;
        _dspButton.Visible = available;
        UpdateResponsiveLayout();
    }

    internal void ShowAudioMenu(Control anchor)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        _audioMenu.Show(anchor, 0, anchor.Height);
    }

    internal void SetVideoOptions(bool hasVideo, IReadOnlyList<double> rates, double currentRate, int skipSeconds, bool detailsExpanded)
    {
        _hasVideo = hasVideo;
        _supportedPlaybackRates = rates.Count > 0 ? rates : VideoPlaybackRateContract.NormalOnly;
        _videoPlaybackRate = currentRate;
        _videoSkipSeconds = Math.Clamp(skipSeconds, 1, 600);
        _detailsExpanded = detailsExpanded;
        _videoOptionsButton.Enabled = hasVideo;
        _videoOptionsButton.Visible = hasVideo;
        _root.PerformLayout();
    }

    internal void ApplyPalette(
        (Color Background, Color SecondaryBackground, Color PrimaryText, Color SecondaryText,
         Color Separator, Color Accent, Color DisabledText, bool HighContrast) palette)
    {
        _palette = palette;
        ApplyStoredPalette();
        Invalidate(invalidateChildren: true);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateResponsiveLayout();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        UpdateResponsiveLayout();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        UpdateResponsiveLayout();
    }

    private void SelectReplayGain(ReplayGainMode mode)
    {
        SetReplayGainMode(mode);
        ReplayGainModeChanged?.Invoke(mode);
    }

    private void RefreshVideoMenu()
    {
        _videoSkipBack.Text = AppLocalization.Current.Format("player.transport.seekBackSeconds", _videoSkipSeconds);
        _videoSkipForward.Text = AppLocalization.Current.Format("player.transport.seekForwardSeconds", _videoSkipSeconds);
        _videoSkipBack.Enabled = _hasVideo;
        _videoSkipForward.Enabled = _hasVideo;
        _videoRateMenu.DropDownItems.Clear();
        foreach (double rate in _supportedPlaybackRates)
        {
            var rateItem = new ToolStripMenuItem($"{rate:0.##}×") { Checked = Math.Abs(rate - _videoPlaybackRate) < 0.001, Tag = rate };
            rateItem.Click += (_, _) =>
            {
                if (rateItem.Tag is double selectedRate) VideoPlaybackRateRequested?.Invoke(selectedRate);
            };
            _videoRateMenu.DropDownItems.Add(rateItem);
        }
        _videoDetails.Checked = _detailsExpanded;
        _videoDetails.Text = AppLocalization.Current.Get(_detailsExpanded ? "player.video.closeDetails" : "player.video.showDetails");
        _videoRateMenu.Enabled = _hasVideo;
        _videoDetails.Enabled = _hasVideo;
    }

    private void UpdateResponsiveLayout()
    {
        if (!_initialized || _updating || IsDisposed) return;
        _updating = true;
        _root.SuspendLayout();
        try
        {
            int width = Math.Max(1, ClientSize.Width > 0 ? ClientSize.Width : Width);
            int padding = ScaleLogical(6);
            _root.Padding = new Padding(padding);
            _volume.Width = Math.Max(ScaleLogical(72), Math.Min(ScaleLogical(130), width / 5));
            _position.Width = Math.Max(ScaleLogical(100), width / 3);
            _status.MaximumSize = new Size(Math.Max(1, width - padding * 2), 0);
            _root.PerformLayout();
            int targetHeight = _root.GetPreferredSize(new Size(width, 0)).Height;
            if (Height != targetHeight) Height = targetHeight;
        }
        finally
        {
            _root.ResumeLayout(performLayout: true);
            _updating = false;
        }
        PerformLayout();
    }

    private static void ApplyControlPalette(
        Control parent,
        (Color Background, Color SecondaryBackground, Color PrimaryText, Color SecondaryText,
         Color Separator, Color Accent, Color DisabledText, bool HighContrast) palette)
    {
        parent.BackColor = palette.Background;
        parent.ForeColor = palette.PrimaryText;
        foreach (Control child in parent.Controls)
        {
            child.BackColor = palette.Background;
            child.ForeColor = palette.PrimaryText;
            switch (child)
            {
                case Button button:
                    button.BackColor = palette.HighContrast ? SystemColors.Control : palette.SecondaryBackground;
                    button.ForeColor = palette.HighContrast ? SystemColors.ControlText : palette.PrimaryText;
                    button.UseVisualStyleBackColor = palette.HighContrast;
                    button.FlatStyle = palette.HighContrast ? FlatStyle.Standard : FlatStyle.Flat;
                    if (!palette.HighContrast) button.FlatAppearance.BorderColor = palette.Separator;
                    break;
                case ComboBox combo:
                    combo.BackColor = palette.HighContrast ? SystemColors.Window : palette.SecondaryBackground;
                    combo.ForeColor = palette.HighContrast ? SystemColors.WindowText : palette.PrimaryText;
                    combo.FlatStyle = palette.HighContrast ? FlatStyle.Standard : FlatStyle.Flat;
                    break;
                case TrackBar trackBar:
                    trackBar.BackColor = palette.Background;
                    trackBar.ForeColor = palette.Accent;
                    break;
                case Label label:
                    label.BackColor = palette.Background;
                    label.ForeColor = palette.PrimaryText;
                    break;
            }
            if (child.HasChildren) ApplyControlPalette(child, palette);
        }
    }

    private void ApplyStoredPalette()
    {
        if (_palette is not { } palette) return;
        ApplyControlPalette(this, palette);
        _volumeLabel.ForeColor = palette.HighContrast ? SystemColors.ControlText : palette.SecondaryText;
        _time.ForeColor = palette.PrimaryText;
        _status.ForeColor = palette.PrimaryText;
        Playlist.ApplyPalette(palette);
    }

    private int ScaleLogical(int value)
        => Math.Max(1, (int)Math.Round(value * Math.Max(1, DeviceDpi) / 96d));

    private static Button ButtonOf(string text) => new()
    {
        Text = text,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Margin = new Padding(2),
        Padding = new Padding(4, 1, 4, 1),
        FlatStyle = FlatStyle.Flat
    };

    private static Label LabelOf(string text) => new()
    {
        Text = text,
        AutoSize = true,
        TextAlign = ContentAlignment.MiddleLeft,
        Margin = new Padding(4, 0, 4, 0)
    };

    private static string FormatTime(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0) seconds = 0;
        TimeSpan time = TimeSpan.FromSeconds(seconds);
        return $"{(int)time.TotalMinutes:00}:{time.Seconds:00}";
    }
}
