namespace MidFD.Standalone;

internal sealed class StandaloneMediaInfoControl : UserControl
{
    private readonly Label _title = new() { AutoSize = true, Font = new Font("Segoe UI", 15f, FontStyle.Bold), ForeColor = Color.White };
    private readonly Label _metadata = new() { AutoSize = true, ForeColor = Color.Gainsboro };
    private readonly Label _lyrics = new() { AutoSize = true, MaximumSize = new Size(900, 0), ForeColor = Color.FromArgb(255, 221, 102) };
    private readonly FlowLayoutPanel _content;
    private readonly System.Windows.Forms.Timer _clickTimer = new() { Interval = SystemInformation.DoubleClickTime };
    private bool _clickEnabled;
    private bool _wheelEnabled;
    private bool _doubleClickEnabled;
    private bool _singleClickPending;
    private Action? _togglePlayback;
    private Action<int>? _changeVolume;
    private Action? _toggleFullscreen;

    public StandaloneMediaInfoControl()
    {
        Dock = DockStyle.Fill;
        BackColor = Color.FromArgb(17, 21, 27);
        _content = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(24, 14, 24, 10),
            BackColor = BackColor
        };
        _title.Margin = new Padding(0, 0, 0, 4);
        _metadata.Margin = new Padding(0, 0, 0, 4);
        _lyrics.Margin = new Padding(0, 0, 0, 0);
        _content.Controls.AddRange([_title, _metadata, _lyrics]);
        Controls.Add(_content);
        TabStop = true;
        _clickTimer.Tick += (_, _) =>
        {
            _clickTimer.Stop();
            if (!_singleClickPending) return;
            _singleClickPending = false;
            _togglePlayback?.Invoke();
        };
        Disposed += (_, _) => _clickTimer.Dispose();
        AttachInputHandlers(this);
        AttachInputHandlers(_content);
        AttachInputHandlers(_title);
        AttachInputHandlers(_metadata);
        AttachInputHandlers(_lyrics, captureWheel: false);
        _lyrics.MouseWheel += ForwardLyricsWheel;
        SetInfo(null, null, null, null);
    }

    public void ConfigureAudioInput(bool clickEnabled, bool wheelEnabled, bool doubleClickEnabled,
        Action togglePlayback, Action<int> changeVolume, Action toggleFullscreen)
    {
        _clickEnabled = clickEnabled;
        _wheelEnabled = wheelEnabled;
        _doubleClickEnabled = doubleClickEnabled;
        _togglePlayback = togglePlayback ?? throw new ArgumentNullException(nameof(togglePlayback));
        _changeVolume = changeVolume ?? throw new ArgumentNullException(nameof(changeVolume));
        _toggleFullscreen = toggleFullscreen ?? throw new ArgumentNullException(nameof(toggleFullscreen));
    }

    internal void CancelPendingClick()
    {
        if (IsDisposed) return;
        _singleClickPending = false;
        _clickTimer.Stop();
    }

    public void SetInfo(string? title, string? artist, string? album, string? lyrics)
    {
        string nextTitle = title?.Trim() ?? string.Empty;
        if (!string.Equals(_title.Text, nextTitle, StringComparison.Ordinal)) _title.Text = nextTitle;
        _title.Visible = nextTitle.Length > 0;

        string metadata = string.Join(" · ", new[] { artist?.Trim(), album?.Trim() }
            .Where(value => !string.IsNullOrWhiteSpace(value)));
        if (!string.Equals(_metadata.Text, metadata, StringComparison.Ordinal)) _metadata.Text = metadata;
        _metadata.Visible = metadata.Length > 0;

        string nextLyrics = lyrics?.Trim() ?? string.Empty;
        if (!string.Equals(_lyrics.Text, nextLyrics, StringComparison.Ordinal)) _lyrics.Text = nextLyrics;
        _lyrics.Visible = nextLyrics.Length > 0;
        UpdateLyricsMaximumWidth();
    }

    internal int GetContentPreferredHeight(int availableWidth)
    {
        int width = Math.Max(240, availableWidth - Padding.Horizontal - _content.Padding.Horizontal);
        int height = _content.Padding.Vertical;
        foreach (Label label in new[] { _title, _metadata, _lyrics })
        {
            if (!label.Visible || string.IsNullOrWhiteSpace(label.Text)) continue;
            Size measured = TextRenderer.MeasureText(label.Text, label.Font,
                new Size(width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
            height += Math.Max(label.Font.Height, measured.Height) + label.Margin.Vertical;
        }
        return Math.Max(56, height);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateLyricsMaximumWidth();
    }

    private void UpdateLyricsMaximumWidth()
    {
        int textWidth = Math.Max(250, ClientSize.Width - Padding.Horizontal - _content.Padding.Horizontal);
        if (_title.MaximumSize.Width != textWidth || _title.MaximumSize.Height != 0)
            _title.MaximumSize = new Size(textWidth, 0);
        if (_metadata.MaximumSize.Width != textWidth || _metadata.MaximumSize.Height != 0)
            _metadata.MaximumSize = new Size(textWidth, 0);
        if (_lyrics.MaximumSize.Width != textWidth || _lyrics.MaximumSize.Height != 0)
            _lyrics.MaximumSize = new Size(textWidth, 0);
    }

    private void ForwardLyricsWheel(object? sender, MouseEventArgs e)
    {
        if (e.Delta == 0) return;
        if (_content.VerticalScroll.Visible)
        {
            int current = -_content.AutoScrollPosition.Y;
            int notches = e.Delta / SystemInformation.MouseWheelScrollDelta;
            int lines = SystemInformation.MouseWheelScrollLines < 0 ? 3 : Math.Max(1, SystemInformation.MouseWheelScrollLines);
            int offset = Math.Max(1, Font.Height) * lines * notches;
            _content.AutoScrollPosition = new Point(-_content.AutoScrollPosition.X, Math.Max(0, current - offset));
            return;
        }

        // Lyrics keep wheel scrolling when overflow exists; otherwise the media
        // information surface behaves like the surrounding audio display area.
        HandleMouseWheel(sender, e);
    }

    private void AttachInputHandlers(Control control, bool captureWheel = true)
    {
        control.MouseEnter += (_, _) => Focus();
        control.MouseClick += HandleMouseClick;
        control.MouseDoubleClick += HandleMouseDoubleClick;
        if (captureWheel) control.MouseWheel += HandleMouseWheel;
    }

    private void HandleMouseClick(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || !_clickEnabled) return;
        if (_doubleClickEnabled)
        {
            if (_singleClickPending)
            {
                _singleClickPending = false;
                _clickTimer.Stop();
                return;
            }
            _singleClickPending = true;
            _clickTimer.Start();
            return;
        }
        _togglePlayback?.Invoke();
    }

    private void HandleMouseDoubleClick(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || !_doubleClickEnabled) return;
        _singleClickPending = false;
        _clickTimer.Stop();
        _toggleFullscreen?.Invoke();
    }

    private void HandleMouseWheel(object? sender, MouseEventArgs e)
    {
        if (!_wheelEnabled || e.Delta == 0) return;
        int stepCount = Math.Max(1, Math.Abs(e.Delta) / SystemInformation.MouseWheelScrollDelta);
        _changeVolume?.Invoke(Math.Sign(e.Delta) * 5 * stepCount);
    }
}
