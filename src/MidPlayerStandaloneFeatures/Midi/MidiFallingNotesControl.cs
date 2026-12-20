using System.Drawing.Drawing2D;
using System.Windows.Forms;
using MidFD.Localization;
using MidFD.StandaloneVisuals;

namespace MidFD.StandaloneMidi;

internal sealed class MidiFallingNotesControl : Control
{
    internal const double LookAheadSeconds = 2d;
    private const double MinimumDisplayedNoteSeconds = 0.045d;
    private MidiPlaybackSnapshot? _snapshot;
    private MidiTimeline? _indexedTimeline;
    private MidiTimelineNote[] _notesByStart = [];
    private double[] _subtreeMaximumEndSeconds = [];
    private int _treeLeafCount;
    private int? _selectedChannel;
    private IReadOnlyList<MidiNoteStrike> _recentStrikes = Array.Empty<MidiNoteStrike>();

    internal MidiFallingNotesControl()
    {
        Dock = DockStyle.Fill;
        BackColor = Color.FromArgb(18, 22, 29);
        ForeColor = Color.Gainsboro;
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);
        AccessibleName = AppLocalization.Current.Get("player.midi.fallingNotes.accessibleName");
    }

    internal void SetSnapshot(MidiPlaybackSnapshot snapshot, int? selectedChannel,
        IReadOnlyList<MidiNoteStrike>? recentStrikes = null)
    {
        _snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
        _selectedChannel = selectedChannel;
        _recentStrikes = recentStrikes ?? Array.Empty<MidiNoteStrike>();
        if (!ReferenceEquals(_indexedTimeline, snapshot.Timeline)) BuildNoteIndex(snapshot.Timeline);
        AccessibleName = AppLocalization.Current.Get(snapshot.OutputMode == MidiOutputMode.MidiDevice
            ? "player.midi.fallingNotes.externalOutputAccessibleName"
            : "player.midi.fallingNotes.accessibleName");
        Invalidate();
    }

    internal static MidiTimelineNote[] SelectVisibleNotes(IEnumerable<MidiTimelineNote> notes, double positionSeconds,
        int? selectedChannel = null)
    {
        ArgumentNullException.ThrowIfNull(notes);
        double position = Math.Max(0, positionSeconds);
        double end = position + LookAheadSeconds;
        return notes.Where(note => note.ChannelIndex is >= 0 and < 16
                && note.NoteNumber is >= 0 and < 128
                && (!selectedChannel.HasValue || note.ChannelIndex == selectedChannel.Value)
                && note.EndSeconds >= position && note.StartSeconds <= end)
            .ToArray();
    }

    internal static Rectangle GetNoteBounds(MidiTimelineNote note, double positionSeconds,
        int viewportWidth, int timingLineY)
    {
        if (note.NoteNumber is < 0 or >= 128 || viewportWidth <= 0 || timingLineY < 0)
            return Rectangle.Empty;

        double position = Math.Max(0, positionSeconds);
        double windowEnd = position + LookAheadSeconds;
        double noteStart = Math.Max(position, note.StartSeconds);
        double noteEnd = Math.Min(windowEnd, Math.Max(note.EndSeconds, note.StartSeconds + MinimumDisplayedNoteSeconds));
        if (noteEnd <= noteStart) return Rectangle.Empty;

        Rectangle key = MidiMonitorControl.GetKeyHorizontalBounds(note.NoteNumber, 0, viewportWidth);
        if (key.IsEmpty) return Rectangle.Empty;
        double trackHeight = Math.Max(1, timingLineY);
        double topAt = timingLineY - ((noteEnd - position) / LookAheadSeconds * trackHeight);
        double bottomAt = timingLineY - ((noteStart - position) / LookAheadSeconds * trackHeight);
        int top = (int)Math.Floor(topAt);
        int bottom = (int)Math.Ceiling(bottomAt);
        if (bottom - top < 2) top = bottom - 2;
        Rectangle track = new(0, 0, viewportWidth, timingLineY + 1);
        return Rectangle.Intersect(new Rectangle(key.X + 1, top, Math.Max(1, key.Width - 2), Math.Max(2, bottom - top)), track);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics graphics = e.Graphics;
        graphics.Clear(BackColor);
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        MidiPlaybackSnapshot? snapshot = _snapshot;
        if (snapshot?.Timeline is null)
        {
            TextRenderer.DrawText(graphics, AppLocalization.Current.Get("player.midi.fallingNotes.openPrompt"), Font,
                ClientRectangle, ForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }

        int width = ClientSize.Width;
        int height = ClientSize.Height;
        int timingLineY = GetTimingLine(height, DeviceDpi);
        int trackHeight = Math.Max(1, timingLineY);
        double position = Math.Max(0, snapshot.PositionSeconds);
        double windowEnd = position + LookAheadSeconds;

        using var gridPen = new Pen(Color.FromArgb(29, 38, 48));
        using var axisPen = new Pen(Color.FromArgb(88, 210, 243), 1f);
        using var octavePen = new Pen(Color.FromArgb(49, 63, 76));
        using var captionBrush = new SolidBrush(Color.FromArgb(185, ForeColor));

        for (int division = 1; division <= 4; division++)
        {
            int y = timingLineY - (int)Math.Round(trackHeight * division / 5d);
            graphics.DrawLine(gridPen, 0, y, width, y);
        }
        for (int pitch = 0; pitch < 128; pitch += 12)
        {
            Rectangle key = MidiMonitorControl.GetKeyHorizontalBounds(pitch, 0, width);
            if (!key.IsEmpty) graphics.DrawLine(octavePen, key.Left, 0, key.Left, timingLineY);
            TextRenderer.DrawText(graphics, $"{MidiNoteName(pitch)}{pitch / 12 - 1}", Font,
                new Rectangle(Math.Clamp(key.Left + 3, 0, Math.Max(0, width - 34)), 1, Math.Min(34, width), Font.Height + 2),
                captionBrush.Color, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding);
        }

        bool hasSolo = snapshot.Channels.Any(channel => channel.IsSolo);
        DrawVisibleNotes(graphics, snapshot, position, windowEnd, hasSolo, width, timingLineY);
        DrawReferenceKeyboard(graphics, snapshot, width, timingLineY, height);
        DrawContactGlows(graphics, snapshot, width, timingLineY, height, position);
        graphics.DrawLine(axisPen, 0, timingLineY, width, timingLineY);
    }

    internal static int GetTimingLine(int height, int dpi)
        => Math.Max(1, height - Math.Min(Math.Max(16, (int)Math.Round(38 * dpi / 96d)), Math.Max(1, height / 4)));

    internal static Rectangle GetReferenceKeyBounds(int note, int width, int lineY, int height)
    {
        Rectangle key = MidiMonitorControl.GetKeyHorizontalBounds(note, 0, width);
        return new Rectangle(key.X, lineY, key.Width, Math.Max(1,
            MidiMonitorControl.IsBlackKey(note) ? (height - lineY) * 2 / 3 : height - lineY));
    }

    private void DrawReferenceKeyboard(Graphics graphics, MidiPlaybackSnapshot snapshot, int width, int lineY, int height)
    {
        for (int pass = 0; pass < 2; pass++)
            for (int note = 0; note < 128; note++)
            {
                bool black = MidiMonitorControl.IsBlackKey(note);
                if (black != (pass == 1)) continue;
                int? channel = MidiPlaybackChannelSelector.FindActiveChannel(snapshot.Channels, note, _selectedChannel);
                Color color = channel is null ? black ? Color.FromArgb(24, 29, 37) : Color.FromArgb(175, 186, 199)
                    : MidiMonitorControl.GetChannelColor(channel.Value);
                using var fill = new SolidBrush(color);
                using var border = new Pen(Color.FromArgb(65, 77, 91));
                Rectangle key = GetReferenceKeyBounds(note, width, lineY, height);
                graphics.FillRectangle(fill, key);
                graphics.DrawRectangle(border, key.X, key.Y, Math.Max(1, key.Width - 1), Math.Max(1, key.Height - 1));
            }
    }

    private void DrawContactGlows(Graphics graphics, MidiPlaybackSnapshot snapshot, int width, int lineY,
        int height, double positionSeconds)
    {
        foreach (MidiNoteStrike strike in _recentStrikes)
        {
            if (_selectedChannel.HasValue && strike.ChannelIndex != _selectedChannel.Value
                || !MidiPlaybackChannelSelector.IsAudible(snapshot.Channels, strike.ChannelIndex))
                continue;
            double elapsed = positionSeconds - strike.PositionSeconds;
            Rectangle key = GetReferenceKeyBounds(strike.NoteNumber, width, lineY, height);
            MidiNoteStrikeGlow.Draw(graphics, key, lineY,
                MidiMonitorControl.GetChannelColor(strike.ChannelIndex), elapsed, DeviceDpi);
        }
    }

    private void BuildNoteIndex(MidiTimeline? timeline)
    {
        _indexedTimeline = timeline;
        _notesByStart = timeline?.Notes.OrderBy(note => note.StartSeconds)
            .ThenBy(note => note.StartTick)
            .ToArray() ?? [];
        _treeLeafCount = 1;
        while (_treeLeafCount < _notesByStart.Length) _treeLeafCount <<= 1;
        _subtreeMaximumEndSeconds = new double[_treeLeafCount * 2];
        Array.Fill(_subtreeMaximumEndSeconds, double.NegativeInfinity);
        for (int index = 0; index < _notesByStart.Length; index++)
            _subtreeMaximumEndSeconds[_treeLeafCount + index] = _notesByStart[index].EndSeconds;
        for (int node = _treeLeafCount - 1; node > 0; node--)
            _subtreeMaximumEndSeconds[node] = Math.Max(_subtreeMaximumEndSeconds[node * 2], _subtreeMaximumEndSeconds[(node * 2) + 1]);
    }

    private void DrawVisibleNotes(Graphics graphics, MidiPlaybackSnapshot snapshot, double position, double windowEnd,
        bool hasSolo, int width, int timingLineY)
    {
        if (_notesByStart.Length == 0 || _treeLeafCount == 0) return;
        int endExclusive = UpperBoundStart(windowEnd);
        if (endExclusive == 0) return;
        VisitOverlappingNotes(1, 0, _treeLeafCount, endExclusive, position, note =>
        {
            if (note.ChannelIndex is < 0 or >= 16 || note.ChannelIndex >= snapshot.Channels.Length) return;
            if (_selectedChannel.HasValue && note.ChannelIndex != _selectedChannel.Value) return;
            MidiChannelSnapshot channel = snapshot.Channels[note.ChannelIndex];
            if (channel.IsMuted || (hasSolo && !channel.IsSolo)) return;
            Rectangle bounds = GetNoteBounds(note, position, width, timingLineY);
            if (bounds.IsEmpty) return;
            Color baseColor = MidiMonitorControl.GetChannelColor(note.ChannelIndex);
            int intensity = Math.Clamp(100 + (note.Velocity * 155 / 127), 100, 255);
            SoftRoundedBarRenderer.Draw(graphics, bounds, Color.FromArgb(intensity, baseColor),
                verticalGradient: false, dpi: DeviceDpi);
        });
    }

    private int UpperBoundStart(double maximumStartSeconds)
    {
        int low = 0;
        int high = _notesByStart.Length;
        while (low < high)
        {
            int middle = low + ((high - low) / 2);
            if (_notesByStart[middle].StartSeconds <= maximumStartSeconds) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    private void VisitOverlappingNotes(int node, int start, int end, int queryEndExclusive,
        double minimumEndSeconds, Action<MidiTimelineNote> visit)
    {
        if (start >= queryEndExclusive || _subtreeMaximumEndSeconds[node] < minimumEndSeconds) return;
        if (end - start == 1)
        {
            if (start < _notesByStart.Length && _notesByStart[start].EndSeconds >= minimumEndSeconds)
                visit(_notesByStart[start]);
            return;
        }
        int middle = start + ((end - start) / 2);
        VisitOverlappingNotes(node * 2, start, middle, queryEndExclusive, minimumEndSeconds, visit);
        if (middle < queryEndExclusive)
            VisitOverlappingNotes((node * 2) + 1, middle, end, queryEndExclusive, minimumEndSeconds, visit);
    }

    private static string MidiNoteName(int noteNumber)
    {
        string[] names = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];
        return names[noteNumber % 12];
    }

    private int ScaleLogical(int value)
        => Math.Max(1, (int)Math.Round(value * Math.Max(1, DeviceDpi) / 96d));
}
