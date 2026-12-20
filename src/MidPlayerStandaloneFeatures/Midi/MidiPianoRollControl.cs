using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using MidFD.Localization;
using MidFD.StandaloneVisuals;

namespace MidFD.StandaloneMidi;

internal sealed class MidiPianoRollControl : Control
{
    private MidiTimeline? _timeline;
    private MidiPlaybackSnapshot? _snapshot;
    private IReadOnlyList<MidiNoteStrike> _recentStrikes = Array.Empty<MidiNoteStrike>();
    private double _positionSeconds;
    private int? _channelFilter;
    private const float PixelsPerSecond = 72f;
    private const float NoteRowHeight = 8f;
    private const float HeaderHeight = 24f;

    public MidiPianoRollControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                 | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Color.FromArgb(18, 23, 29);
        ForeColor = Color.Gainsboro;
        AutoScrollOffset = Point.Empty;
        Font = new Font("Consolas", 8f, FontStyle.Regular, GraphicsUnit.Point);
        MinimumSize = new Size(500, 180);
    }

    internal void SetSnapshot(MidiPlaybackSnapshot snapshot, int? channelFilter,
        IReadOnlyList<MidiNoteStrike>? recentStrikes = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _snapshot = snapshot;
        _timeline = snapshot.Timeline;
        _positionSeconds = snapshot.PositionSeconds;
        _channelFilter = channelFilter;
        _recentStrikes = recentStrikes ?? Array.Empty<MidiNoteStrike>();
        Invalidate();
    }

    internal int GetInitialVerticalScroll(int viewportHeight)
    {
        int[] pitches = (_timeline?.Notes ?? []).Where(n => !_channelFilter.HasValue || n.ChannelIndex == _channelFilter)
            .Select(n => n.NoteNumber).Order().ToArray();
        int centerNote = pitches.Length > 0 ? pitches[pitches.Length / 2] : 60;
        float rowHeight = Math.Max(5f, Math.Min(NoteRowHeight, (Height - HeaderHeight) / 128f));
        return Math.Max(0, (int)(HeaderHeight + (127 - centerNote) * rowHeight) - Math.Max(1, viewportHeight) / 2);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics graphics = e.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        using var gridPen = new Pen(Color.FromArgb(30, 39, 49));
        using var barPen = new Pen(Color.FromArgb(49, 63, 76));
        using var playheadPen = new Pen(Color.FromArgb(88, 210, 243), 1f);
        using var keyBrush = new SolidBrush(Color.FromArgb(31, 38, 46));
        using var blackKeyBrush = new SolidBrush(Color.FromArgb(23, 29, 35));
        using var labelBrush = new SolidBrush(Color.FromArgb(160, 172, 185));
        using var playheadBrush = new SolidBrush(Color.FromArgb(88, 210, 243));
        using var whiteKey = new SolidBrush(Color.FromArgb(185, 195, 205));
        using var darkKey = new SolidBrush(Color.FromArgb(25, 30, 38));
        using var keyBorder = new Pen(Color.FromArgb(68, 82, 96));

        float rowHeight = GetNoteRowBounds(60, Height).Height;
        float noteAreaHeight = rowHeight * 128;
        int timelineLeft = Math.Max(40, (int)Math.Round(52 * DeviceDpi / 96d));
        graphics.FillRectangle(keyBrush, timelineLeft, HeaderHeight, Math.Max(0, Width - timelineLeft), noteAreaHeight);
        // Leave the white key bed visible beyond the shorter black keys.
        graphics.FillRectangle(whiteKey, 0, HeaderHeight, timelineLeft - 1, noteAreaHeight);
        for (int note = 0; note < 128; note++)
        {
            RectangleF row = GetNoteRowBounds(note, Height);
            float y = row.Y;
            if (IsBlackKey(note)) graphics.FillRectangle(blackKeyBrush, timelineLeft, y, Width - timelineLeft, row.Height);
            graphics.DrawLine(note % 12 == 0 ? barPen : gridPen, timelineLeft, y, Width, y);
            float keyWidth = IsBlackKey(note) ? timelineLeft * .65f : timelineLeft - 1;
            int? activeChannel = _snapshot is null
                ? null
                : MidiPlaybackChannelSelector.FindActiveChannel(_snapshot.Channels, note, _channelFilter);
            Color keyColor = activeChannel.HasValue
                ? MidiMonitorControl.GetChannelColor(activeChannel.Value)
                : IsBlackKey(note) ? darkKey.Color : whiteKey.Color;
            using (var activeKey = new SolidBrush(keyColor))
                graphics.FillRectangle(activeKey, 0, y, keyWidth, row.Height);
            graphics.DrawRectangle(keyBorder, 0, y, keyWidth, row.Height);
            if (note % 12 == 0)
                TextRenderer.DrawText(graphics, $"C{note / 12 - 1}", Font,
                    new Rectangle(2, (int)y, timelineLeft - 4, Math.Max(Font.Height, (int)row.Height)),
                    Color.FromArgb(23, 29, 35), TextFormatFlags.NoPadding | TextFormatFlags.Top);
        }

        if (_timeline is null)
        {
            graphics.DrawString(AppLocalization.Current.Get("player.midi.pianoRoll.openPrompt"), Font, labelBrush, 12, 8);
            return;
        }

        double viewportStart = Math.Max(0, _positionSeconds - 5.0);
        double visibleSeconds = Math.Max(1, (Width - timelineLeft) / PixelsPerSecond);
        double viewportEnd = viewportStart + visibleSeconds;
        GraphicsState saved = graphics.Save();
        graphics.SetClip(new Rectangle(timelineLeft, 0, Math.Max(0, Width - timelineLeft), Height));
        for (double seconds = Math.Floor(viewportStart * 2) / 2; seconds <= viewportEnd; seconds += 0.5)
        {
            float x = timelineLeft + (float)((seconds - viewportStart) * PixelsPerSecond);
            graphics.DrawLine(Math.Abs(seconds % 2) < 0.001 ? barPen : gridPen, x, HeaderHeight, x, HeaderHeight + noteAreaHeight);
            if (Math.Abs(seconds % 1) < 0.001)
                graphics.DrawString($"{seconds:0.0}s", Font, labelBrush, x + 2, 5);
        }

        foreach (MidiTimelineNote note in _timeline.Notes)
        {
            if (_channelFilter is int channel && note.ChannelIndex != channel) continue;
            if (note.EndSeconds < viewportStart || note.StartSeconds > viewportEnd) continue;
            float x = timelineLeft + (float)((note.StartSeconds - viewportStart) * PixelsPerSecond);
            float width = Math.Max(2, (float)((note.EndSeconds - note.StartSeconds) * PixelsPerSecond));
            float y = GetNoteRowBounds(note.NoteNumber, Height).Y;
            var bounds = new RectangleF(x, y + 1, width, Math.Max(2, rowHeight - 1));
            SoftRoundedBarRenderer.Draw(graphics, bounds, MidiMonitorControl.GetChannelColor(note.ChannelIndex),
                verticalGradient: true, dpi: DeviceDpi);
        }

        float playheadX = timelineLeft + (float)((_positionSeconds - viewportStart) * PixelsPerSecond);
        graphics.DrawLine(playheadPen, playheadX, HeaderHeight, playheadX, HeaderHeight + noteAreaHeight);
        graphics.FillRectangle(playheadBrush, playheadX - 2, HeaderHeight - 2, 5, 5);
        graphics.Restore(saved);

        GraphicsState keyArea = graphics.Save();
        graphics.SetClip(new Rectangle(0, (int)HeaderHeight, timelineLeft, Math.Max(0, Height - (int)HeaderHeight)));
        DrawRecentStrikes(graphics, timelineLeft);
        graphics.Restore(keyArea);
    }

    private void DrawRecentStrikes(Graphics graphics, int timelineLeft)
    {
        if (_snapshot is null || _recentStrikes.Count == 0) return;
        foreach (IGrouping<int, MidiNoteStrike> pitchGroup in _recentStrikes.GroupBy(strike => strike.NoteNumber))
        {
            MidiNoteStrike[] candidates = pitchGroup.Where(strike =>
                    (!_channelFilter.HasValue || strike.ChannelIndex == _channelFilter.Value)
                    && MidiPlaybackChannelSelector.IsAudible(_snapshot.Channels, strike.ChannelIndex))
                .ToArray();
            int? displayChannel = MidiPlaybackChannelSelector.FindStrikeChannel(_snapshot.Channels,
                candidates.Select(strike => strike.ChannelIndex), _channelFilter);
            if (!displayChannel.HasValue) continue;

            RectangleF row = GetNoteRowBounds(pitchGroup.Key, Height);
            int keyWidth = IsBlackKey(pitchGroup.Key) ? Math.Max(1, (int)Math.Floor(timelineLeft * .65f)) : Math.Max(1, timelineLeft - 1);
            var key = new Rectangle(0, (int)Math.Floor(row.Top), keyWidth,
                Math.Max(1, (int)Math.Ceiling(row.Height)));
            foreach (MidiNoteStrike strike in candidates.Where(strike => strike.ChannelIndex == displayChannel.Value))
                MidiNoteStrikeGlow.DrawPianoRollContact(graphics, key, key.Right,
                    MidiMonitorControl.GetChannelColor(strike.ChannelIndex),
                    _positionSeconds - strike.PositionSeconds, DeviceDpi);
        }
    }

    internal static RectangleF GetNoteRowBounds(int note, int height)
    {
        float rowHeight = Math.Max(5f, Math.Min(NoteRowHeight, (height - HeaderHeight) / 128f));
        return new RectangleF(0, HeaderHeight + (127 - note) * rowHeight, 1, rowHeight);
    }

    private static bool IsBlackKey(int note) => note % 12 is 1 or 3 or 6 or 8 or 10;
}
