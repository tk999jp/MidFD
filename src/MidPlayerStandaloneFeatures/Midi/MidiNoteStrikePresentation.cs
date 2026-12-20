using System.Drawing.Drawing2D;

namespace MidFD.StandaloneMidi;

internal readonly record struct MidiNoteStrike(
    int ChannelIndex,
    int NoteNumber,
    int Velocity,
    double PositionSeconds,
    int EventIndex);

/// <summary>Tracks Note On crossings in playback time. It has no Form or playback-shell dependency.</summary>
internal sealed class MidiNoteStrikeTracker
{
    internal const double GlowDurationSeconds = 0.24d;
    private const double MaximumContinuousAdvanceSeconds = 0.35d;
    private const double TimeEpsilon = 0.000001d;

    private readonly record struct IndexedNote(MidiTimelineNote Note, int EventIndex);

    private object? _timelineIdentity;
    private IndexedNote[] _notes = [];
    private readonly List<MidiNoteStrike> _recent = [];
    private bool _hasBaseline;
    private bool _wasPlaying;
    private bool _wasPaused;
    private double _previousPosition;

    internal void Reset()
    {
        _timelineIdentity = null;
        _notes = [];
        _recent.Clear();
        _hasBaseline = false;
        _wasPlaying = false;
        _wasPaused = false;
        _previousPosition = 0;
    }

    /// <summary>Clears transient strikes and rebases playback without treating it as a new timeline.</summary>
    internal void Rebase()
    {
        _recent.Clear();
        _hasBaseline = false;
        _wasPlaying = false;
        _wasPaused = false;
        _previousPosition = 0;
    }

    internal IReadOnlyList<MidiNoteStrike> Update(object? timelineIdentity,
        IReadOnlyList<MidiTimelineNote>? timelineNotes, double positionSeconds,
        double speed, bool isPlaying, bool isPaused)
    {
        if (timelineIdentity is null || timelineNotes is null)
        {
            Reset();
            return Array.Empty<MidiNoteStrike>();
        }

        double position = double.IsFinite(positionSeconds) ? Math.Max(0, positionSeconds) : 0;
        if (!ReferenceEquals(_timelineIdentity, timelineIdentity))
        {
            _timelineIdentity = timelineIdentity;
            BuildNoteIndex(timelineNotes);
            _recent.Clear();
            SetBaseline(position, isPlaying, isPaused);
            if (isPlaying && !isPaused && position <= TimeEpsilon)
            {
                AddStartingNotesAtZero();
                return _recent.Count == 0 ? Array.Empty<MidiNoteStrike>() : _recent.ToArray();
            }
            return Array.Empty<MidiNoteStrike>();
        }

        if (_hasBaseline && position < _previousPosition
            && _previousPosition - position <= TimeEpsilon)
        {
            // Keep the processed high-water mark through refresh jitter, including
            // the snapshot that arrives as playback enters Pause.
            position = _previousPosition;
        }

        if (!isPlaying || isPaused)
        {
            _recent.Clear();
            SetBaseline(position, isPlaying, isPaused);
            return Array.Empty<MidiNoteStrike>();
        }

        if (!_hasBaseline)
        {
            SetBaseline(position, isPlaying, isPaused);
            return Array.Empty<MidiNoteStrike>();
        }

        double advance = position - _previousPosition;
        double maximumAdvance = Math.Max(MaximumContinuousAdvanceSeconds, Math.Max(0.25d, speed) * 0.12d);
        if (advance < -TimeEpsilon || advance > maximumAdvance)
        {
            _recent.Clear();
            SetBaseline(position, isPlaying, isPaused);
            return Array.Empty<MidiNoteStrike>();
        }

        bool startingFromBeginning = !_wasPlaying && !_wasPaused && _previousPosition <= TimeEpsilon;
        int index = startingFromBeginning ? 0 : UpperBoundStart(_previousPosition);
        while (index < _notes.Length)
        {
            IndexedNote entry = _notes[index];
            if (entry.Note.StartSeconds > position) break;
            if (double.IsFinite(entry.Note.StartSeconds)
                && (entry.Note.StartSeconds > _previousPosition || startingFromBeginning && entry.Note.StartSeconds >= 0)
                && entry.Note.ChannelIndex is >= 0 and < 16
                && entry.Note.NoteNumber is >= 0 and < 128)
            {
                _recent.Add(new MidiNoteStrike(entry.Note.ChannelIndex, entry.Note.NoteNumber,
                    Math.Clamp(entry.Note.Velocity, 0, 127), entry.Note.StartSeconds, entry.EventIndex));
            }
            index++;
        }

        _recent.RemoveAll(strike => position - strike.PositionSeconds > GlowDurationSeconds);
        SetBaseline(position, isPlaying, isPaused);
        return _recent.Count == 0 ? Array.Empty<MidiNoteStrike>() : _recent.ToArray();
    }

    private void BuildNoteIndex(IReadOnlyList<MidiTimelineNote> timelineNotes)
    {
        _notes = timelineNotes.Select((note, index) => new IndexedNote(note, index))
            .Where(entry => double.IsFinite(entry.Note.StartSeconds))
            .OrderBy(entry => entry.Note.StartSeconds)
            .ThenBy(entry => entry.Note.StartTick)
            .ThenBy(entry => entry.EventIndex)
            .ToArray();
    }

    private void AddStartingNotesAtZero()
    {
        foreach (IndexedNote entry in _notes)
        {
            if (entry.Note.StartSeconds > TimeEpsilon) break;
            if (entry.Note.StartSeconds >= -TimeEpsilon
                && entry.Note.ChannelIndex is >= 0 and < 16
                && entry.Note.NoteNumber is >= 0 and < 128)
            {
                _recent.Add(new MidiNoteStrike(entry.Note.ChannelIndex, entry.Note.NoteNumber,
                    Math.Clamp(entry.Note.Velocity, 0, 127), Math.Max(0, entry.Note.StartSeconds), entry.EventIndex));
            }
        }
    }

    private int UpperBoundStart(double positionSeconds)
    {
        int low = 0;
        int high = _notes.Length;
        while (low < high)
        {
            int middle = low + ((high - low) / 2);
            if (_notes[middle].Note.StartSeconds <= positionSeconds) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    private void SetBaseline(double position, bool isPlaying, bool isPaused)
    {
        _previousPosition = position;
        _wasPlaying = isPlaying;
        _wasPaused = isPaused;
        _hasBaseline = true;
    }
}

internal static class MidiPlaybackChannelSelector
{
    internal static int? FindActiveChannel(IReadOnlyList<MidiChannelSnapshot> channels, int noteNumber,
        int? channelFilter = null)
    {
        ArgumentNullException.ThrowIfNull(channels);
        if (noteNumber is < 0 or >= 128) return null;
        bool hasSolo = channels.Any(channel => channel.IsSolo);
        foreach (MidiChannelSnapshot channel in channels)
        {
            if (channel.ChannelIndex is < 0 or >= 16
                || channelFilter.HasValue && channel.ChannelIndex != channelFilter.Value
                || channel.IsMuted || hasSolo && !channel.IsSolo)
                continue;
            if (channel.ActiveNotes.Any(active => active.NoteNumber == noteNumber))
                return channel.ChannelIndex;
        }
        return null;
    }

    internal static bool IsAudible(IReadOnlyList<MidiChannelSnapshot> channels, int channelIndex)
    {
        if (channelIndex is < 0 or >= 16) return false;
        MidiChannelSnapshot? channel = channels.FirstOrDefault(item => item.ChannelIndex == channelIndex);
        return channel is not null && !channel.IsMuted
            && (!channels.Any(item => item.IsSolo) || channel.IsSolo);
    }

    internal static int? FindStrikeChannel(IReadOnlyList<MidiChannelSnapshot> channels,
        IEnumerable<int> strikeChannels, int? channelFilter)
    {
        ArgumentNullException.ThrowIfNull(channels);
        ArgumentNullException.ThrowIfNull(strikeChannels);
        var candidates = strikeChannels.ToHashSet();
        bool hasSolo = channels.Any(channel => channel.IsSolo);
        foreach (MidiChannelSnapshot channel in channels)
        {
            if (!candidates.Contains(channel.ChannelIndex)
                || channelFilter.HasValue && channel.ChannelIndex != channelFilter.Value
                || channel.IsMuted || hasSolo && !channel.IsSolo)
                continue;
            return channel.ChannelIndex;
        }
        return null;
    }
}

internal static class MidiNoteStrikeGlow
{
    internal static float GetOpacity(double elapsedSeconds, double durationSeconds = MidiNoteStrikeTracker.GlowDurationSeconds)
    {
        if (!double.IsFinite(elapsedSeconds) || durationSeconds <= 0 || elapsedSeconds < 0 || elapsedSeconds >= durationSeconds)
            return 0;
        float progress = (float)(elapsedSeconds / durationSeconds);
        return MathF.Pow(1f - progress, .7f);
    }

    internal static void Draw(Graphics graphics, Rectangle keyBounds, int contactY, Color channelColor,
        double elapsedSeconds, int dpi)
    {
        float opacity = GetOpacity(elapsedSeconds);
        if (opacity <= 0 || keyBounds.Width <= 0) return;

        int scale = Math.Max(1, (int)Math.Round(Math.Max(1, dpi) / 96d));
        float centerX = keyBounds.Left + keyBounds.Width / 2f;
        float progress = (float)(elapsedSeconds / MidiNoteStrikeTracker.GlowDurationSeconds);
        float haloWidth = Math.Max(keyBounds.Width * 2.6f, 34 * scale) * (.72f + .28f * progress);
        float haloHeight = 28 * scale;
        var haloBounds = new RectangleF(centerX - haloWidth / 2f, contactY - haloHeight * .65f,
            haloWidth, haloHeight);

        Color haloColor = Lift(channelColor, .28f);
        Color haloCenter = WithAlpha(haloColor, (int)Math.Round(220 * opacity));
        Color transparent = Color.FromArgb(0, channelColor.R, channelColor.G, channelColor.B);
        using (var path = new GraphicsPath())
        {
            path.AddEllipse(haloBounds);
            using var brush = new PathGradientBrush(path)
            {
                CenterPoint = new PointF(centerX, contactY),
                CenterColor = haloCenter,
                SurroundColors = [transparent],
                FocusScales = new PointF(.42f, .32f)
            };
            graphics.FillPath(brush, path);
        }

        var ringBounds = new RectangleF(centerX - haloWidth * (.34f + .16f * progress),
            contactY - haloHeight * (.34f + .16f * progress),
            haloWidth * (.68f + .32f * progress), haloHeight * (.68f + .32f * progress));
        using (var ringPen = new Pen(WithAlpha(Lift(channelColor, .42f), (int)Math.Round(210 * opacity)),
                   Math.Max(1.5f, 2f * scale)))
            graphics.DrawEllipse(ringPen, ringBounds);

        int stripHeight = Math.Max(4, 8 * scale);
        int stripY = contactY - stripHeight / 2;
        using var stripBrush = new SolidBrush(WithAlpha(Lift(channelColor, .45f), (int)Math.Round(250 * opacity)));
        graphics.FillRectangle(stripBrush, keyBounds.Left, stripY, Math.Max(1, keyBounds.Width), stripHeight);
        using var corePen = new Pen(WithAlpha(Lift(channelColor, .65f), (int)Math.Round(245 * opacity)),
            Math.Max(1.5f, 2f * scale));
        graphics.DrawLine(corePen, keyBounds.Left, contactY, keyBounds.Right, contactY);
    }

    internal static void DrawPianoRollContact(Graphics graphics, Rectangle keyBounds, int contactX,
        Color channelColor, double elapsedSeconds, int dpi)
    {
        float opacity = GetOpacity(elapsedSeconds);
        if (opacity <= 0 || keyBounds.Width <= 0 || keyBounds.Height <= 0) return;
        int scale = Math.Max(1, (int)Math.Round(Math.Max(1, dpi) / 96d));
        float centerY = keyBounds.Top + keyBounds.Height / 2f;
        float haloWidth = Math.Max(24 * scale, keyBounds.Width * .62f);
        float haloHeight = Math.Max(12 * scale, keyBounds.Height * 2.6f);
        var haloBounds = new RectangleF(contactX - haloWidth, centerY - haloHeight / 2f,
            haloWidth * 1.25f, haloHeight);
        using (var path = new GraphicsPath())
        {
            path.AddEllipse(haloBounds);
            using var brush = new PathGradientBrush(path)
            {
                CenterPoint = new PointF(contactX - 2 * scale, centerY),
                CenterColor = WithAlpha(Lift(channelColor, .3f), (int)Math.Round(220 * opacity)),
                SurroundColors = [Color.FromArgb(0, channelColor.R, channelColor.G, channelColor.B)],
                FocusScales = new PointF(.35f, .42f)
            };
            graphics.FillPath(brush, path);
        }

        int edgeWidth = Math.Min(keyBounds.Width, Math.Max(3 * scale, 5 * scale));
        using var edge = new SolidBrush(WithAlpha(Lift(channelColor, .5f), (int)Math.Round(250 * opacity)));
        graphics.FillRectangle(edge, Math.Max(keyBounds.Left, contactX - edgeWidth), keyBounds.Top,
            edgeWidth, keyBounds.Height);
    }

    private static Color Lift(Color color, float amount)
        => Color.FromArgb(
            (int)Math.Round(color.R + ((255 - color.R) * amount)),
            (int)Math.Round(color.G + ((255 - color.G) * amount)),
            (int)Math.Round(color.B + ((255 - color.B) * amount)));

    private static Color WithAlpha(Color color, int alpha)
        => Color.FromArgb(Math.Clamp(alpha, 0, 255), color.R, color.G, color.B);
}
