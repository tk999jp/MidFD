using System.Drawing.Drawing2D;
using System.Windows.Forms;
using MidFD.Localization;
using MidFD.StandaloneVisuals;

namespace MidFD.StandaloneMidi;

internal sealed class MidiMelodyTapControl : Control
{
    internal const double ApproachSeconds = 0.7d;

    private sealed record IndexedNote(MidiTimelineNote Note, int Index);

    private MidiPlaybackSnapshot? _snapshot;
    private MidiTimeline? _indexedTimeline;
    private IndexedNote[] _notes = [];
    private double[] _prefixEnd = [];
    private readonly (int Low, int High)[] _channelRanges = new (int, int)[16];
    private int? _selectedChannel;
    private IReadOnlyList<MidiNoteStrike> _recentStrikes = Array.Empty<MidiNoteStrike>();

    internal MidiMelodyTapControl()
    {
        Dock = DockStyle.Fill;
        BackColor = Color.FromArgb(18, 22, 29);
        ForeColor = Color.Gainsboro;
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);
        AccessibleName = AppLocalization.Current.Get("player.midi.melodyTap.accessibleName");
    }

    internal void Reset()
    {
        _snapshot = null;
        _selectedChannel = null;
        _recentStrikes = Array.Empty<MidiNoteStrike>();
        Invalidate();
    }

    internal void SetSnapshot(MidiPlaybackSnapshot snapshot, int? selectedChannel,
        IReadOnlyList<MidiNoteStrike>? recentStrikes = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!ReferenceEquals(_indexedTimeline, snapshot.Timeline)) BuildNoteIndex(snapshot.Timeline);
        _selectedChannel = selectedChannel;
        _snapshot = snapshot;
        _recentStrikes = recentStrikes ?? Array.Empty<MidiNoteStrike>();
        Invalidate();
    }

    private void BuildNoteIndex(MidiTimeline? timeline)
    {
        _indexedTimeline = timeline;
        for (int channel = 0; channel < 16; channel++)
            _channelRanges[channel] = GetDisplayRange(timeline?.Notes ?? [], channel);
        _notes = timeline?.Notes.Select((note, index) => new IndexedNote(note, index))
            .OrderBy(item => item.Note.StartSeconds)
            .ThenBy(item => item.Note.StartTick)
            .ThenBy(item => item.Index)
            .ToArray() ?? [];
        _prefixEnd = new double[_notes.Length];
        double end = 0;
        for (int i = 0; i < _notes.Length; i++) { end = Math.Max(end, _notes[i].Note.EndSeconds); _prefixEnd[i] = end; }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics graphics = e.Graphics;
        graphics.Clear(BackColor);
        if (ClientSize.Width < 2 || ClientSize.Height < 2) return;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;

        MidiPlaybackSnapshot? snapshot = _snapshot;
        if (snapshot?.Timeline is null)
        {
            DrawCentered(graphics, AppLocalization.Current.Get("player.midi.melodyTap.openPrompt"), ClientRectangle);
            return;
        }
        if (_selectedChannel is not int channel)
        {
            DrawCentered(graphics, AppLocalization.Current.Get("player.midi.melodyTap.selectChannelPrompt"), ClientRectangle);
            return;
        }
        if (!MidiPlaybackChannelSelector.IsAudible(snapshot.Channels, channel))
        {
            DrawCentered(graphics, AppLocalization.Current.Format("player.midi.melodyTap.channelNotAudible", channel + 1), ClientRectangle);
            return;
        }

        int width = ClientSize.Width;
        int height = ClientSize.Height;
        int keyboardTop = MidiFallingNotesControl.GetTimingLine(height, DeviceDpi);
        double position = Math.Max(0, snapshot.PositionSeconds);

        using var gridPen = new Pen(Color.FromArgb(29, 38, 48));
        using var targetPen = new Pen(Color.FromArgb(88, 210, 243), Math.Max(1f, DeviceDpi / 96f));
        for (int line = 1; line <= 4; line++)
        {
            int y = (keyboardTop * line) / 5;
            graphics.DrawLine(gridPen, 0, y, width, y);
        }

        DrawApproachingNotes(graphics, snapshot, position, width, keyboardTop, channel);
        DrawReferenceKeyboard(graphics, snapshot, width, keyboardTop, height, channel);
        DrawActiveKeys(graphics, snapshot, width, keyboardTop, channel);
        DrawContactGlows(graphics, width, keyboardTop, position, channel);
        graphics.DrawLine(targetPen, 0, keyboardTop, width, keyboardTop);
        string status = AppLocalization.Current.Get(snapshot.IsPlaying ? "player.status.playing" : snapshot.IsPaused ? "player.status.paused" : "player.status.stopped");
        TextRenderer.DrawText(graphics, AppLocalization.Current.Format("player.midi.melodyTap.caption", channel + 1, status, position),
            Font, new Rectangle(6, 4, Math.Max(1, width - 12), Font.Height + 6), ForeColor,
            TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
    }

    private void DrawReferenceKeyboard(Graphics graphics, MidiPlaybackSnapshot snapshot, int width, int lineY, int height, int channel)
    {
        var state = snapshot.Channels.FirstOrDefault(ch => ch.ChannelIndex == channel);
        using var keyBed = new SolidBrush(Color.FromArgb(175, 186, 199));
        graphics.FillRectangle(keyBed, 0, lineY, width, Math.Max(1, height - lineY));
        for (int note = 0; note < 128; note++)
        {
            Rectangle key = VisibleKey(note, width);
            if (key.IsEmpty) continue;
            bool black = MidiMonitorControl.IsBlackKey(note);
            bool active = state?.ActiveNotes.Any(n => n.NoteNumber == note) == true;
            using var fill = new SolidBrush(active ? MidiMonitorControl.GetChannelColor(channel)
                : black ? Color.FromArgb(24, 29, 37) : Color.FromArgb(175, 186, 199));
            using var border = new Pen(Color.FromArgb(65, 77, 91));
            int keyHeight = black ? (height - lineY) * 2 / 3 : height - lineY;
            graphics.FillRectangle(fill, key.X, lineY, key.Width, Math.Max(1, keyHeight));
            graphics.DrawRectangle(border, key.X, lineY, Math.Max(1, key.Width - 1), Math.Max(1, keyHeight - 1));
            if (note % 12 == 0 && key.Width > 12)
                TextRenderer.DrawText(graphics, $"C{note / 12 - 1}", Font,
                    new Rectangle(key.X, lineY + 9, key.Width, Math.Max(1, height - lineY - 9)),
                    Color.FromArgb(30, 36, 44), TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }
    }

    internal static Rectangle GetLaneKeyBounds(int note, int lowest, int highest, int width)
    {
        int count = Math.Max(1, highest - lowest + 1);
        if (note < lowest || note > highest) return Rectangle.Empty;
        int left = (note - lowest) * width / count, right = (note - lowest + 1) * width / count;
        return new Rectangle(left, 0, Math.Max(1, right - left), 1);
    }

    internal static (int Low, int High) GetDisplayRange(IEnumerable<MidiTimelineNote> notes, int channel)
    {
        int[] pitches = notes.Where(n => n.ChannelIndex == channel).Select(n => n.NoteNumber).ToArray();
        if (pitches.Length == 0) return (48, 59);
        int low = pitches.Min() - 2, high = pitches.Max() + 2;
        int missing = Math.Max(0, 12 - (high - low + 1));
        low -= missing / 2; high += missing - missing / 2;
        if (low < 0) { high -= low; low = 0; }
        if (high > 127) { low -= high - 127; high = 127; }
        return (Math.Max(0, low), Math.Min(127, high));
    }

    private Rectangle VisibleKey(int note, int width)
    {
        var range = _channelRanges[_selectedChannel ?? 0];
        return GetLaneKeyBounds(note, range.Low, range.High, width);
    }

    internal static RectangleF GetLaneNoteBounds(MidiTimelineNote note, Rectangle key, double position, int lineY)
    {
        float pixelsPerSecond = Math.Max(1, lineY) / (float)ApproachSeconds;
        float headY = lineY - (float)(note.StartSeconds - position) * pixelsPerSecond;
        float length = Math.Max(5, (float)(note.EndSeconds - note.StartSeconds) * pixelsPerSecond);
        float noteWidth = Math.Max(1, key.Width * 0.8f);
        return new RectangleF(key.Left + (key.Width - noteWidth) / 2, headY - length, noteWidth, length);
    }

    private void DrawApproachingNotes(Graphics graphics, MidiPlaybackSnapshot snapshot,
        double position, int width, int keyboardTop, int channel)
    {
        using var lanePen = new Pen(Color.FromArgb(25, 33, 42));
        using var octavePen = new Pen(Color.FromArgb(53, 64, 77));
        for (int pitch = 0; pitch < 128; pitch++)
        {
            Rectangle lane = VisibleKey(pitch, width);
            if (!lane.IsEmpty) graphics.DrawLine(pitch % 12 == 0 ? octavePen : lanePen, lane.Left, 0, lane.Left, keyboardTop);
        }
        int first = LowerBoundStart(position);
        while (first > 0 && _prefixEnd[first - 1] >= position) first--;
        for (int i = first; i < _notes.Length; i++)
        {
            var note = _notes[i].Note;
            if (note.StartSeconds > position + ApproachSeconds) break;
            if (note.EndSeconds < position || note.ChannelIndex != channel) continue;
            Rectangle key = VisibleKey(note.NoteNumber, width);
            if (key.IsEmpty) continue;
            RectangleF bounds = GetLaneNoteBounds(note, key, position, keyboardTop);
            Color noteColor = Color.FromArgb(170 + note.Velocity * 85 / 127, MidiMonitorControl.GetChannelColor(channel));
            GraphicsState state = graphics.Save();
            graphics.SetClip(new Rectangle(0, 0, width, keyboardTop));
            SoftRoundedBarRenderer.Draw(graphics, bounds, noteColor, verticalGradient: false, dpi: DeviceDpi);
            graphics.Restore(state);
        }
    }

    private void DrawActiveKeys(Graphics graphics, MidiPlaybackSnapshot snapshot,
        int width, int keyboardTop, int channel)
    {
        MidiChannelSnapshot? state = snapshot.Channels.FirstOrDefault(item => item.ChannelIndex == channel);
        if (state is not null)
            foreach (MidiActiveNoteSnapshot active in state.ActiveNotes)
            {
                Rectangle key = VisibleKey(active.NoteNumber, width);
                if (key.IsEmpty) continue;
                using var held = new SolidBrush(Color.FromArgb(100, MidiMonitorControl.GetChannelColor(channel)));
                graphics.FillRectangle(held, key.X, keyboardTop - ScaleLogical(5), key.Width, ScaleLogical(5));
            }
    }

    private void DrawContactGlows(Graphics graphics, int width, int lineY, double positionSeconds, int channel)
    {
        foreach (MidiNoteStrike strike in _recentStrikes)
        {
            if (strike.ChannelIndex != channel) continue;
            Rectangle key = VisibleKey(strike.NoteNumber, width);
            MidiNoteStrikeGlow.Draw(graphics, key, lineY,
                MidiMonitorControl.GetChannelColor(strike.ChannelIndex),
                positionSeconds - strike.PositionSeconds, DeviceDpi);
        }
    }

    private int LowerBoundStart(double positionSeconds)
    {
        int low = 0;
        int high = _notes.Length;
        while (low < high)
        {
            int middle = low + ((high - low) / 2);
            if (_notes[middle].Note.StartSeconds < positionSeconds) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    private static void DrawCentered(Graphics graphics, string text, Rectangle bounds)
        => TextRenderer.DrawText(graphics, text, SystemFonts.MessageBoxFont ?? SystemFonts.DefaultFont,
            bounds, Color.Gainsboro, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

    private int ScaleLogical(int value)
        => Math.Max(1, (int)Math.Round(value * Math.Max(1, DeviceDpi) / 96d));
}
