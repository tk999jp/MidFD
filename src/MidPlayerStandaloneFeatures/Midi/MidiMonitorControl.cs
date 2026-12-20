using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using MidFD.Localization;

namespace MidFD.StandaloneMidi;

internal sealed class MidiMonitorControl : Control
{
    private static readonly Color[] ChannelColors =
    [
        Color.FromArgb(91, 190, 211), Color.FromArgb(105, 148, 211), Color.FromArgb(157, 190, 103),
        Color.FromArgb(82, 169, 151), Color.FromArgb(128, 163, 202), Color.FromArgb(184, 190, 91),
        Color.FromArgb(72, 157, 190), Color.FromArgb(120, 177, 111), Color.FromArgb(119, 139, 195),
        Color.FromArgb(175, 139, 184), Color.FromArgb(153, 176, 95), Color.FromArgb(171, 145, 159),
        Color.FromArgb(81, 174, 178), Color.FromArgb(175, 164, 103), Color.FromArgb(135, 164, 193),
        Color.FromArgb(132, 177, 128)
    ];

    private MidiChannelSnapshot[] _channels = [];
    private MidiTimeline? _noteTimeline;
    private MidiTimelineNote[] _notesByStart = [];
    private readonly bool[,] _recentAttackNotes = new bool[16, 128];
    private int? _displayChannelIndex;
    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal int? DisplayChannelIndex
    {
        get => _displayChannelIndex;
        set { if (_displayChannelIndex != value) { _displayChannelIndex = value; Invalidate(); } }
    }
    private const int LogicalRowHeight = 24;
    private const int LogicalLabelAreaWidth = 260;
    private int _labelAreaWidth = LogicalLabelAreaWidth;
    private readonly ToolTip _rowToolTip = new();
    private int _hoveredChannel = -1;
    private const double RecentAttackSeconds = 0.09d;

    public MidiMonitorControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                 | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Color.FromArgb(22, 26, 32);
        ForeColor = Color.Gainsboro;
        MinimumSize = Size.Empty;
        Height = 16 * LogicalRowHeight;
        Font = new Font("Consolas", 8.5f, FontStyle.Regular, GraphicsUnit.Point);
        UpdateKeyboardMetrics();
    }

    public event Action<int>? DisplayChannelSelected;
    public event Action<int>? DisplayChannelDoubleClicked;
    public event Action<int, bool>? MuteChanged;
    public event Action<int, bool>? SoloChanged;
    public event Action? PlaybackSurfaceClicked;
    public event Action? PlaybackSurfaceDoubleClicked;
    internal Size MinimumReadableSize
    {
        get
        {
            int whiteKeyWidth = ScaleLogical(6);
            return new Size(
                ScaleLogical(160) + WhiteKeyIndex(128) * whiteKeyWidth,
                16 * ScaleLogical(20));
        }
    }

    public void SetChannels(MidiChannelSnapshot[] channels)
    {
        _channels = channels;
        Invalidate();
    }

    internal void SetPlaybackSnapshot(MidiPlaybackSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!ReferenceEquals(_noteTimeline, snapshot.Timeline))
        {
            _noteTimeline = snapshot.Timeline;
            _notesByStart = snapshot.Timeline?.Notes.OrderBy(note => note.StartSeconds).ToArray() ?? [];
        }

        Array.Clear(_recentAttackNotes);
        if (snapshot.IsPlaying || snapshot.IsPaused)
        {
            double position = Math.Max(0d, snapshot.PositionSeconds);
            int first = LowerBoundNoteStart(position - RecentAttackSeconds);
            for (int index = first; index < _notesByStart.Length; index++)
            {
                MidiTimelineNote note = _notesByStart[index];
                if (note.StartSeconds > position) break;
                if (note.ChannelIndex is >= 0 and < 16 && note.NoteNumber is >= 0 and < 128
                    && IsWithinRecentAttackWindow(note.StartSeconds, position))
                    _recentAttackNotes[note.ChannelIndex, note.NoteNumber] = true;
            }
        }
        SetChannels(snapshot.Channels);
    }

    internal static Color GetChannelColor(int index) => ChannelColors[Math.Clamp(index, 0, ChannelColors.Length - 1)];

    internal static bool IsWithinRecentAttackWindow(double noteStartSeconds, double positionSeconds, double windowSeconds = RecentAttackSeconds)
        => double.IsFinite(noteStartSeconds) && double.IsFinite(positionSeconds) && double.IsFinite(windowSeconds)
            && windowSeconds >= 0d && noteStartSeconds <= positionSeconds
            && positionSeconds - noteStartSeconds <= windowSeconds;

    private int LowerBoundNoteStart(double seconds)
    {
        int low = 0;
        int high = _notesByStart.Length;
        while (low < high)
        {
            int middle = low + ((high - low) / 2);
            if (_notesByStart[middle].StartSeconds < seconds) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateKeyboardMetrics();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        UpdateKeyboardMetrics();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics graphics = e.Graphics;
        graphics.SmoothingMode = SmoothingMode.None;
        graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        using var borderPen = new Pen(Color.FromArgb(51, 61, 72));
        using var mutedBrush = new SolidBrush(Color.FromArgb(135, 142, 150));
        using var textBrush = new SolidBrush(ForeColor);
        using var mutedNoteBrush = new SolidBrush(Color.FromArgb(98, 111, 125));
        using var keyBrush = new SolidBrush(Color.FromArgb(224, 228, 233));
        using var blackKeyBrush = new SolidBrush(Color.FromArgb(22, 27, 34));
        using var selectedBrush = new SolidBrush(Color.FromArgb(36, 51, 66));
        using var alternateRowBrush = new SolidBrush(Color.FromArgb(30, 36, 44));
        using var muteOnBrush = new SolidBrush(Color.FromArgb(132, 54, 56));
        using var soloOnBrush = new SolidBrush(Color.FromArgb(129, 101, 31));
        using var muteOffBrush = new SolidBrush(Color.FromArgb(48, 56, 66));
        using var keyBorder = new Pen(Color.FromArgb(75, 84, 94));
        using var muteFont = new Font(Font, FontStyle.Bold);
        int labelWidth = GetLabelAreaWidth();
        int noteViewportWidth = Math.Max(1, Width - labelWidth);

        for (int index = 0; index < 16; index++)
        {
            ChannelRowGeometry row = GetRowGeometry(index);
            int y = row.Top;
            int rowHeight = row.Height;
            MidiChannelSnapshot? channel = index < _channels.Length ? _channels[index] : null;
            graphics.FillRectangle(index % 2 == 0 ? selectedBrush : alternateRowBrush, 0, y, Width, rowHeight);
            if (_displayChannelIndex == index)
            {
                using var marker = new SolidBrush(ChannelColors[index]);
                graphics.FillRectangle(marker, 0, y, ScaleLogical(4), rowHeight);
            }
            if (rowHeight > 0) graphics.DrawLine(borderPen, 0, y + rowHeight - 1, Width, y + rowHeight - 1);

            string programName = channel is null ? "---" : GeneralMidiInstruments.GetName(channel.Program);
            string velocity = channel is null ? "  0" : channel.LastVelocity.ToString("000");
            string volume = channel is null ? "100" : channel.Controllers.TryGetValue(7, out int cc7) ? cc7.ToString("000") : "100";
            string pan = channel is null ? "064" : channel.Controllers.TryGetValue(10, out int cc10) ? cc10.ToString("000") : "064";
            string drum = index == 9 ? " DRUM" : string.Empty;
            int expression = channel is null ? 127 : channel.Controllers.TryGetValue(11, out int cc11) ? cc11 : 127;
            Color channelTextColor = channel?.IsMuted == true ? mutedBrush.Color : textBrush.Color;
            Rectangle muteRect = row.MuteBounds;
            Rectangle soloRect = row.SoloBounds;
            int textWidth = Math.Max(1, muteRect.Left - ScaleLogical(12));
            int textHeight = Math.Max(Font.Height, TextRenderer.MeasureText(graphics, "Mg", Font, Size.Empty, TextFormatFlags.NoPadding).Height);
            bool controllerLineFits = rowHeight >= textHeight * 2 + ScaleLogical(2);
            int visibleTextHeight = controllerLineFits ? textHeight * 2 : textHeight;
            int firstLineTop = y + Math.Max(0, (rowHeight - visibleTextHeight) / 2);
            Rectangle channelLabel = new(ScaleLogical(8), firstLineTop, textWidth, textHeight);
            Rectangle controllerLabel = new(ScaleLogical(8), firstLineTop + textHeight, textWidth, textHeight);
            TextRenderer.DrawText(graphics, $"CH{index + 1:00} {programName}{drum}", Font,
                channelLabel, channelTextColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            if (controllerLineFits)
            {
                TextRenderer.DrawText(graphics, $"V{velocity} CC7:{volume} CC10:{pan} CC11:{expression:000}", Font,
                    controllerLabel, channelTextColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            }

            graphics.FillRectangle(channel?.IsMuted == true ? muteOnBrush : muteOffBrush, muteRect);
            graphics.FillRectangle(channel?.IsSolo == true ? soloOnBrush : muteOffBrush, soloRect);
            graphics.DrawRectangle(borderPen, muteRect);
            graphics.DrawRectangle(borderPen, soloRect);
            TextRenderer.DrawText(graphics, "M", muteFont, muteRect, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(graphics, "S", muteFont, soloRect, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            var rowState = graphics.Save();
            graphics.SetClip(new Rectangle(labelWidth, y, noteViewportWidth, rowHeight));
            using var activeNoteBrush = new SolidBrush(channel?.IsMuted == true ? mutedNoteBrush.Color : ChannelColors[index]);
            for (int keyLayer = 0; keyLayer < 2; keyLayer++)
            {
                bool drawBlackKeys = keyLayer == 1;
                for (int note = 0; note < 128; note++)
                {
                    bool isBlackKey = IsBlackKey(note);
                    if (isBlackKey != drawBlackKeys) continue;
                    Rectangle key = GetKeyBounds(index, note);
                    if (key.Right < labelWidth || key.Left >= Width) continue;
                    bool active = channel?.ActiveNotes.Any(item => item.NoteNumber == note) == true
                        || _recentAttackNotes[index, note];
                    graphics.FillRectangle(isBlackKey ? blackKeyBrush : keyBrush, key);
                    if (active)
                    {
                        Rectangle activeBounds = key.Width >= 4 && key.Height >= 4
                            ? Rectangle.Inflate(key, -1, -1)
                            : key;
                        graphics.FillRectangle(activeNoteBrush, activeBounds);
                    }
                    graphics.DrawRectangle(keyBorder, key);
                }
            }

            graphics.Restore(rowState);
            graphics.DrawLine(keyBorder, labelWidth, y, labelWidth, y + rowHeight);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        if (!TryGetChannelControl(e.Location, out int channel, out Rectangle muteRect, out Rectangle soloRect)) return;
        if (muteRect.Contains(e.Location))
            MuteChanged?.Invoke(channel, !_channels[channel].IsMuted);
        else if (soloRect.Contains(e.Location))
            SoloChanged?.Invoke(channel, !_channels[channel].IsSolo);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!TryGetChannelRow(e.Location, out int channel, out _))
        {
            _hoveredChannel = -1;
            _rowToolTip.SetToolTip(this, string.Empty);
            return;
        }
        string toolTipText = BuildChannelToolTip(channel);
        if (channel == _hoveredChannel && _rowToolTip.GetToolTip(this) == toolTipText) return;

        _hoveredChannel = channel;
        _rowToolTip.SetToolTip(this, toolTipText);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hoveredChannel = -1;
        _rowToolTip.SetToolTip(this, string.Empty);
        base.OnMouseLeave(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _rowToolTip.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left) return;
        if (TryGetChannelLabel(e.Location, out int channel))
        {
            DisplayChannelSelected?.Invoke(channel);
            return;
        }
        if (!TryGetChannelControl(e.Location, out _, out _, out _))
            PlaybackSurfaceClicked?.Invoke();
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button != MouseButtons.Left) return;
        if (TryGetChannelLabel(e.Location, out int channel))
        {
            DisplayChannelDoubleClicked?.Invoke(channel);
            return;
        }
        if (!TryGetChannelControl(e.Location, out _, out _, out _)) PlaybackSurfaceDoubleClicked?.Invoke();
    }

    private bool TryGetChannelLabel(Point point, out int channel)
    {
        if (!TryGetChannelRow(point, out channel, out ChannelRowGeometry row)
            || channel >= _channels.Length)
            return false;

        return point.X < row.MuteBounds.Left - ScaleLogical(3);
    }

    private bool TryGetChannelControl(Point point, out int channel, out Rectangle muteRect, out Rectangle soloRect)
    {
        muteRect = Rectangle.Empty;
        soloRect = Rectangle.Empty;
        if (!TryGetChannelRow(point, out channel, out ChannelRowGeometry row)
            || channel >= _channels.Length)
            return false;

        muteRect = row.MuteBounds;
        soloRect = row.SoloBounds;
        return muteRect.Contains(point) || soloRect.Contains(point);
    }

    private bool TryGetChannelRow(Point point, out int channel, out ChannelRowGeometry geometry)
    {
        channel = -1;
        geometry = default;
        if (point.X < 0 || point.X >= Width || point.Y < 0 || point.Y >= Height)
            return false;

        // Rows are painted in ascending order, so if a very short control makes
        // one-pixel rows overlap, the last matching row is the visible one.
        for (int index = 15; index >= 0; index--)
        {
            ChannelRowGeometry candidate = GetRowGeometry(index);
            if (point.Y < candidate.Top || point.Y >= candidate.Top + candidate.Height)
                continue;

            channel = index;
            geometry = candidate;
            return true;
        }

        return false;
    }

    internal static bool IsBlackKey(int note) => note % 12 is 1 or 3 or 6 or 8 or 10;

    internal static int WhiteKeyIndex(int note)
    {
        int index = 0;
        for (int current = 0; current < Math.Clamp(note, 0, 128); current++)
            if (!IsBlackKey(current)) index++;
        return index;
    }

    internal static Rectangle GetKeyHorizontalBounds(int noteNumber, int viewportLeft, int viewportWidth)
    {
        if (noteNumber is < 0 or >= 128 || viewportWidth <= 0) return Rectangle.Empty;
        int whiteKeyCount = WhiteKeyIndex(128);
        int whiteIndex = WhiteKeyIndex(noteNumber);
        int leftBoundary = viewportLeft + (int)Math.Round(whiteIndex * viewportWidth / (double)whiteKeyCount);
        int rightBoundary = viewportLeft + (int)Math.Round((whiteIndex + 1) * viewportWidth / (double)whiteKeyCount);
        int whiteWidth = Math.Max(1, rightBoundary - leftBoundary);
        return IsBlackKey(noteNumber)
            ? new Rectangle(leftBoundary - Math.Max(1, (int)Math.Round(whiteWidth * 0.62)) / 2, 0,
                Math.Max(1, (int)Math.Round(whiteWidth * 0.62)), 0)
            : new Rectangle(leftBoundary, 0, Math.Max(1, whiteWidth - 1), 0);
    }

    private void UpdateKeyboardMetrics()
    {
        _labelAreaWidth = ScaleLogical(LogicalLabelAreaWidth);
        Invalidate();
    }

    private int GetLabelAreaWidth()
    {
        int maximum = Math.Max(1, Width - ScaleLogical(60));
        int adaptive = Math.Max(ScaleLogical(180), Width * 2 / 5);
        return Math.Min(Math.Min(_labelAreaWidth, adaptive), maximum);
    }

    private string BuildChannelToolTip(int index)
    {
        MidiChannelSnapshot? channel = index < _channels.Length ? _channels[index] : null;
        if (channel is null) return $"CH{index + 1:00}";
        string drum = index == 9 ? AppLocalization.Current.Get("player.midi.drumChannelLabel") : string.Empty;
        int volume = channel.Controllers.TryGetValue(7, out int cc7) ? cc7 : 100;
        int pan = channel.Controllers.TryGetValue(10, out int cc10) ? cc10 : 64;
        int expression = channel.Controllers.TryGetValue(11, out int cc11) ? cc11 : 127;
        return $"CH{index + 1:00} {GeneralMidiInstruments.GetName(channel.Program)}{drum}{Environment.NewLine}"
            + $"Velocity {channel.LastVelocity:000} · CC7 {volume:000} · CC10 {pan:000} · CC11 {expression:000}";
    }

    private ChannelRowGeometry GetRowGeometry(int index)
    {
        int top = index * Height / 16;
        int bottom = (index + 1) * Height / 16;
        int rowHeight = Math.Max(1, bottom - top);
        int labelWidth = GetLabelAreaWidth();
        int right = Math.Max(1, labelWidth - ScaleLogical(4));
        int buttonGap = Math.Min(ScaleLogical(4), Math.Max(0, right / 24));
        int buttonWidth = Math.Max(1, Math.Min(ScaleLogical(30), (right - buttonGap) / 2));
        int buttonHeight = Math.Max(1, Math.Min(ScaleLogical(24), rowHeight - 2));
        int buttonY = top + Math.Max(0, (rowHeight - buttonHeight) / 2);
        var mute = new Rectangle(right - buttonWidth * 2 - buttonGap, buttonY, buttonWidth, buttonHeight);
        var solo = new Rectangle(right - buttonWidth, buttonY, buttonWidth, buttonHeight);
        return new ChannelRowGeometry(top, rowHeight, mute, solo);
    }

    private Rectangle GetKeyBounds(int channelIndex, int noteNumber)
    {
        if (channelIndex is < 0 or >= 16 || noteNumber is < 0 or >= 128) return Rectangle.Empty;
        ChannelRowGeometry row = GetRowGeometry(channelIndex);
        int labelWidth = GetLabelAreaWidth();
        int noteViewportWidth = Math.Max(1, Width - labelWidth);
        Rectangle horizontal = GetKeyHorizontalBounds(noteNumber, labelWidth, noteViewportWidth);
        int y = row.Top + 1;
        return IsBlackKey(noteNumber)
            ? new Rectangle(horizontal.X, y, horizontal.Width, Math.Max(1, row.Height * 2 / 3))
            : new Rectangle(horizontal.X, y, horizontal.Width, Math.Max(1, row.Height - 2));
    }

    private readonly record struct ChannelRowGeometry(int Top, int Height, Rectangle MuteBounds, Rectangle SoloBounds);

    private int ScaleLogical(int value)
        => Math.Max(1, (int)Math.Round(value * Math.Max(1, DeviceDpi) / 96d));
}

internal static class GeneralMidiInstruments
{
    private static readonly string[] Names =
    [
        "Acoustic Grand", "Bright Piano", "Electric Grand", "Honky-tonk", "Electric Piano 1", "Electric Piano 2", "Harpsichord", "Clavinet",
        "Celesta", "Glockenspiel", "Music Box", "Vibraphone", "Marimba", "Xylophone", "Tubular Bells", "Dulcimer",
        "Drawbar Organ", "Percussive Organ", "Rock Organ", "Church Organ", "Reed Organ", "Accordion", "Harmonica", "Bandoneon",
        "Nylon Guitar", "Steel Guitar", "Jazz Guitar", "Clean Guitar", "Muted Guitar", "Overdrive Guitar", "Distortion Guitar", "Guitar Harmonics",
        "Acoustic Bass", "Finger Bass", "Picked Bass", "Fretless Bass", "Slap Bass 1", "Slap Bass 2", "Synth Bass 1", "Synth Bass 2",
        "Violin", "Viola", "Cello", "Contrabass", "Tremolo Strings", "Pizzicato Strings", "Orchestral Harp", "Timpani",
        "String Ensemble 1", "String Ensemble 2", "Synth Strings 1", "Synth Strings 2", "Choir Aahs", "Voice Oohs", "Synth Voice", "Orchestra Hit",
        "Trumpet", "Trombone", "Tuba", "Muted Trumpet", "French Horn", "Brass Section", "Synth Brass 1", "Synth Brass 2",
        "Soprano Sax", "Alto Sax", "Tenor Sax", "Baritone Sax", "Oboe", "English Horn", "Bassoon", "Clarinet",
        "Piccolo", "Flute", "Recorder", "Pan Flute", "Bottle Blow", "Shakuhachi", "Whistle", "Ocarina",
        "Square Lead", "Saw Lead", "Calliope Lead", "Chiff Lead", "Charang Lead", "Voice Lead", "Fifths Lead", "Bass + Lead",
        "New Age Pad", "Warm Pad", "Polysynth Pad", "Choir Pad", "Bowed Pad", "Metallic Pad", "Halo Pad", "Sweep Pad",
        "Rain FX", "Soundtrack FX", "Crystal FX", "Atmosphere FX", "Brightness FX", "Goblins FX", "Echoes FX", "Sci-fi FX",
        "Sitar", "Banjo", "Shamisen", "Koto", "Kalimba", "Bag Pipe", "Fiddle", "Shanai",
        "Tinkle Bell", "Agogo", "Steel Drums", "Woodblock", "Taiko Drum", "Melodic Tom", "Synth Drum", "Reverse Cymbal",
        "Guitar Fret Noise", "Breath Noise", "Seashore", "Bird Tweet", "Telephone", "Helicopter", "Applause", "Gunshot"
    ];

    public static string GetName(int program) => program is >= 0 and < 128 ? Names[program] : "Unknown";
}
