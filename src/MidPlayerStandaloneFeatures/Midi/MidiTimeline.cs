using System.Text;
using NAudio.Midi;

namespace MidFD.StandaloneMidi;

internal enum MidiTextEncodingMode
{
    Automatic,
    Utf8,
    Cp932
}

internal enum MidiTimelineEventKind
{
    Channel,
    Tempo,
    Text,
    Lyric,
    SystemExclusive,
    Other
}

internal sealed record MidiTimelineEvent(
    int Index,
    int Track,
    int TrackEventIndex,
    long Tick,
    double PositionSeconds,
    int? ChannelIndex,
    MidiTimelineEventKind Kind,
    MidiEvent MidiEvent,
    byte[] RawData,
    string? Text,
    MidiTextEncodingMode DetectedEncoding);

internal sealed record MidiTimelineNote(
    int ChannelIndex,
    int NoteNumber,
    int Velocity,
    long StartTick,
    long EndTick,
    double StartSeconds,
    double EndSeconds);

internal sealed record MidiLyric(
    long Tick,
    double PositionSeconds,
    byte[] RawBytes,
    string Text,
    MidiTextEncodingMode EncodingMode,
    bool IsTextMeta = false,
    int EventIndex = 0);

internal sealed class MidiTimeline
{
    private readonly MidiTimelineEvent[] _events;
    private readonly MidiTimelineNote[] _notes;
    private readonly MidiLyric[] _lyrics;
    private readonly bool _isKaraoke;

    private MidiTimeline(string sourcePath, int format, int ticksPerQuarterNote, long endTick,
        MidiTimelineEvent[] events, MidiTimelineNote[] notes, MidiLyric[] lyrics, bool isKaraoke)
    {
        SourcePath = sourcePath;
        Format = format;
        TicksPerQuarterNote = ticksPerQuarterNote;
        EndTick = endTick;
        _events = events;
        _notes = notes;
        _lyrics = lyrics;
        _isKaraoke = isKaraoke;
        DurationSeconds = events.Length == 0 ? 0 : events[^1].PositionSeconds;
    }

    public string SourcePath { get; }
    public int Format { get; }
    public int TicksPerQuarterNote { get; }
    public long EndTick { get; }
    public double DurationSeconds { get; }
    public IReadOnlyList<MidiTimelineEvent> Events => _events;
    public IReadOnlyList<MidiTimelineNote> Notes => _notes;
    public IReadOnlyList<MidiLyric> Lyrics => _lyrics;

    public static MidiTimeline Load(string path, MidiTextEncodingMode encodingMode = MidiTextEncodingMode.Automatic)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string fullPath = Path.GetFullPath(path);
        using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Load(stream, fullPath, encodingMode);
    }

    internal static MidiTimeline Load(Stream stream, string sourcePath,
        MidiTextEncodingMode encodingMode = MidiTextEncodingMode.Automatic)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        string fullPath = Path.GetFullPath(sourcePath);
        string extension = Path.GetExtension(fullPath);
        if (!extension.Equals(".mid", StringComparison.OrdinalIgnoreCase)
            && !extension.Equals(".midi", StringComparison.OrdinalIgnoreCase)
            && !extension.Equals(".kar", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("MIDI/KARファイルではありません。");
        }

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var file = new MidiFile(stream, strictChecking: true);
        if (file.FileFormat is < 0 or > 1)
            throw new InvalidDataException($"MIDI Format {file.FileFormat}には対応していません。Format 0/1を指定してください。");
        if (file.Tracks <= 0)
            throw new InvalidDataException("MIDIにtrackがありません。");

        var rawEvents = new List<(int Track, int Order, MidiEvent Event, byte[] Data, string? Text, MidiTextEncodingMode Detected)>();
        for (int track = 0; track < file.Tracks; track++)
        {
            IList<MidiEvent> trackEvents = file.Events.GetTrackEvents(track);
            for (int order = 0; order < trackEvents.Count; order++)
            {
                MidiEvent midiEvent = trackEvents[order];
                byte[] data = GetRawData(midiEvent);
                string? text = null;
                MidiTextEncodingMode detected = encodingMode;
                if (midiEvent is TextEvent textEvent)
                {
                    (text, detected) = DecodeText(textEvent.Data, encodingMode);
                }

                rawEvents.Add((track, order, midiEvent, data, text, detected));
            }
        }

        var ordered = rawEvents
            .OrderBy(item => item.Event.AbsoluteTime)
            .ThenBy(item => item.Track)
            .ThenBy(item => item.Order)
            .ToArray();
        long endTick = ordered.Length == 0 ? 0 : Math.Max(0, ordered[^1].Event.AbsoluteTime);
        var timeMap = new MidiTimeMap(file.DeltaTicksPerQuarterNote, ordered);
        var events = new MidiTimelineEvent[ordered.Length];
        var lyrics = new List<MidiLyric>();

        for (int index = 0; index < ordered.Length; index++)
        {
            var item = ordered[index];
            long tick = Math.Max(0, item.Event.AbsoluteTime);
            double position = timeMap.SecondsAt(tick);
            int? channelIndex = item.Event.Channel is >= 1 and <= 16 ? item.Event.Channel - 1 : null;
            MidiTimelineEventKind kind = GetKind(item.Event);
            events[index] = new MidiTimelineEvent(index, item.Track, item.Order, tick, position,
                channelIndex, kind, item.Event, item.Data, item.Text, item.Detected);

            if (item.Event is TextEvent lyricEvent
                && lyricEvent.MetaEventType is MetaEventType.TextEvent or MetaEventType.Lyric)
            {
                (string lyricText, MidiTextEncodingMode lyricEncoding) = DecodeText(lyricEvent.Data, encodingMode);
                if (!string.IsNullOrEmpty(lyricText))
                    lyrics.Add(new MidiLyric(tick, position, lyricEvent.Data.ToArray(), lyricText, lyricEncoding,
                        lyricEvent.MetaEventType == MetaEventType.TextEvent, index));
            }
        }

        MidiTimelineNote[] notes = BuildNotes(events, endTick, timeMap);
        return new MidiTimeline(fullPath, file.FileFormat, file.DeltaTicksPerQuarterNote, endTick,
            events, notes, lyrics.ToArray(), extension.Equals(".kar", StringComparison.OrdinalIgnoreCase));
    }

    public string DecodeLyric(MidiLyric lyric, MidiTextEncodingMode mode)
    {
        return DecodeText(lyric.RawBytes, mode).Text;
    }

    public IReadOnlyList<MidiLyric> CreateLyricCues(MidiTextEncodingMode mode)
    {
        var cues = new List<MidiLyric>(_lyrics.Length);
        var lineBytes = new List<byte>();

        foreach (MidiLyric fragment in _lyrics)
        {
            bool accumulatesLine = _isKaraoke || !fragment.IsTextMeta;
            if (!accumulatesLine)
            {
                cues.Add(fragment with { Text = DecodeLyric(fragment, mode), EncodingMode = mode });
                continue;
            }

            int rawOffset = ConsumeLeadingBomPrefix(lineBytes, fragment.RawBytes, mode);
            bool beginsLine = rawOffset < fragment.RawBytes.Length
                && fragment.RawBytes[rawOffset] is 0x5c or 0x2f
                && !IsCp932TrailContinuation(lineBytes, mode, fragment.RawBytes[rawOffset]);
            int metadataOffset = rawOffset + (beginsLine ? 1 : 0);
            if (_isKaraoke && IsKaraokeMetadata(fragment.RawBytes.AsSpan(metadataOffset)))
                continue;

            if (beginsLine)
            {
                lineBytes.Clear();
                rawOffset++;
            }

            lineBytes.AddRange(fragment.RawBytes.AsSpan(rawOffset).ToArray());
            StripLeadingUtf8Bom(lineBytes, mode);
            byte[] accumulatedBytes = lineBytes.ToArray();
            (string text, MidiTextEncodingMode detectedEncoding) = DecodeAccumulatedLyric(accumulatedBytes, mode);
            cues.Add(fragment with
            {
                RawBytes = accumulatedBytes,
                Text = text,
                EncodingMode = detectedEncoding
            });
        }

        return cues;
    }

    public static MidiLyric? FindLyricCue(IReadOnlyList<MidiLyric> cues, double positionSeconds)
    {
        int low = 0;
        int high = cues.Count;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            if (cues[middle].PositionSeconds <= positionSeconds) low = middle + 1;
            else high = middle;
        }
        return low == 0 ? null : cues[low - 1];
    }

    private static int ConsumeLeadingBomPrefix(List<byte> lineBytes, byte[] fragmentBytes, MidiTextEncodingMode mode)
    {
        if (mode == MidiTextEncodingMode.Cp932) return 0;

        if (lineBytes.Count == 0)
            return StartsWithUtf8Bom(fragmentBytes) ? 3 : 0;

        if (lineBytes.Count >= 3 || !IsUtf8BomPrefix(lineBytes)) return 0;
        int missingBytes = 3 - lineBytes.Count;
        if (fragmentBytes.Length < missingBytes) return 0;

        byte[] bom = [0xef, 0xbb, 0xbf];
        for (int index = 0; index < missingBytes; index++)
            if (fragmentBytes[index] != bom[lineBytes.Count + index]) return 0;

        lineBytes.Clear();
        return missingBytes;
    }

    private static bool StartsWithUtf8Bom(ReadOnlySpan<byte> bytes)
    {
        return bytes.Length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf;
    }

    private static bool IsUtf8BomPrefix(IReadOnlyList<byte> bytes)
    {
        return bytes.Count switch
        {
            1 => bytes[0] == 0xef,
            2 => bytes[0] == 0xef && bytes[1] == 0xbb,
            _ => false
        };
    }

    private static void StripLeadingUtf8Bom(List<byte> bytes, MidiTextEncodingMode mode)
    {
        if (mode != MidiTextEncodingMode.Cp932 && StartsWithUtf8Bom(bytes.ToArray()))
            bytes.RemoveRange(0, 3);
    }

    private static bool IsCp932TrailContinuation(
        IReadOnlyList<byte> lineBytes, MidiTextEncodingMode mode, byte nextByte)
    {
        if (lineBytes.Count == 0 || mode == MidiTextEncodingMode.Utf8 || !IsCp932TrailByte(nextByte)) return false;
        byte[] bytes = lineBytes.ToArray();
        if (mode == MidiTextEncodingMode.Automatic && TryDecodePrefix(new UTF8Encoding(false, true), bytes, out _))
            return false;

        for (int index = 0; index < bytes.Length;)
        {
            byte current = bytes[index];
            if (IsCp932LeadByte(current))
            {
                if (index == bytes.Length - 1) return true;
                if (IsCp932TrailByte(bytes[index + 1]))
                {
                    index += 2;
                    continue;
                }
            }

            index++;
        }

        return false;
    }

    private static bool IsCp932LeadByte(byte value)
    {
        return value is >= 0x81 and <= 0x9f or >= 0xe0 and <= 0xfc;
    }

    private static bool IsCp932TrailByte(byte value)
    {
        return value is >= 0x40 and <= 0x7e or >= 0x80 and <= 0xfc;
    }

    private static bool IsKaraokeMetadata(ReadOnlySpan<byte> bytes)
    {
        int offset = 0;
        while (offset < bytes.Length && bytes[offset] is 0x09 or 0x0a or 0x0d or 0x20) offset++;
        if (bytes.Length - offset < 2 || bytes[offset] != (byte)'@') return false;
        byte marker = bytes[offset + 1];
        return marker is (byte)'T' or (byte)'t' or (byte)'L' or (byte)'l' or (byte)'K' or (byte)'k';
    }

    private static (string Text, MidiTextEncodingMode Detected) DecodeAccumulatedLyric(
        byte[] bytes, MidiTextEncodingMode mode)
    {
        if (mode == MidiTextEncodingMode.Utf8)
            return (DecodeWithPrefix(new UTF8Encoding(false, true), new UTF8Encoding(false, false), bytes), mode);

        Encoding cp932 = Encoding.GetEncoding(932);
        Encoding strictCp932 = Encoding.GetEncoding(932, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        if (mode == MidiTextEncodingMode.Cp932)
            return (DecodeWithPrefix(strictCp932, cp932, bytes), mode);

        if (TryDecodePrefix(new UTF8Encoding(false, true), bytes, out string utf8))
            return (utf8, MidiTextEncodingMode.Utf8);
        return (DecodeWithPrefix(strictCp932, cp932, bytes), MidiTextEncodingMode.Cp932);
    }

    private static string DecodeWithPrefix(Encoding strictEncoding, Encoding fallbackEncoding, byte[] bytes)
    {
        return TryDecodePrefix(strictEncoding, bytes, out string text) ? text : fallbackEncoding.GetString(bytes);
    }

    private static bool TryDecodePrefix(Encoding encoding, byte[] bytes, out string text)
    {
        Decoder decoder = encoding.GetDecoder();
        char[] characters = new char[encoding.GetMaxCharCount(bytes.Length)];
        try
        {
            decoder.Convert(bytes, 0, bytes.Length, characters, 0, characters.Length, flush: false,
                out _, out int charactersUsed, out _);
            text = new string(characters, 0, charactersUsed);
            return true;
        }
        catch (DecoderFallbackException)
        {
            text = string.Empty;
            return false;
        }
    }

    private static MidiTimelineEventKind GetKind(MidiEvent midiEvent)
    {
        if (midiEvent is TempoEvent) return MidiTimelineEventKind.Tempo;
        if (midiEvent is SysexEvent) return MidiTimelineEventKind.SystemExclusive;
        if (midiEvent is TextEvent textEvent)
            return textEvent.MetaEventType == MetaEventType.Lyric ? MidiTimelineEventKind.Lyric : MidiTimelineEventKind.Text;
        if (midiEvent is RawMetaEvent) return MidiTimelineEventKind.Other;
        if (midiEvent.Channel is >= 1 and <= 16 && midiEvent.CommandCode is not MidiCommandCode.MetaEvent)
            return MidiTimelineEventKind.Channel;
        return MidiTimelineEventKind.Other;
    }

    private static byte[] GetRawData(MidiEvent midiEvent)
    {
        return midiEvent switch
        {
            TextEvent textEvent => textEvent.Data.ToArray(),
            RawMetaEvent rawMetaEvent => rawMetaEvent.Data.ToArray(),
            SysexEvent sysexEvent => GetSystemExclusivePayload(sysexEvent),
            _ => []
        };
    }

    private static byte[] GetSystemExclusivePayload(SysexEvent sysexEvent)
    {
        byte[] encoded = sysexEvent.Data;
        int offset = 0;
        int declaredLength = 0;
        byte current;
        do
        {
            if (offset >= encoded.Length || offset == 4)
                throw new InvalidDataException("SysExの長さprefixが不正です。");
            current = encoded[offset++];
            declaredLength = checked((declaredLength << 7) | (current & 0x7f));
        } while ((current & 0x80) != 0);

        // NAudio's MIDI-file reader retains the SMF variable-length size prefix
        // in Data while removing the final 0xF7 terminator.
        if (declaredLength < 1 || encoded.Length != offset + declaredLength - 1)
            throw new InvalidDataException("SysExの長さprefixとpayloadが一致しません。");

        return encoded.AsSpan(offset).ToArray();
    }

    private static (string Text, MidiTextEncodingMode Detected) DecodeText(byte[] data, MidiTextEncodingMode mode)
    {
        if (data.Length == 0) return (string.Empty, mode == MidiTextEncodingMode.Automatic ? MidiTextEncodingMode.Utf8 : mode);
        if (mode == MidiTextEncodingMode.Utf8)
            return (new UTF8Encoding(false, false).GetString(data), mode);
        if (mode == MidiTextEncodingMode.Cp932)
            return (Encoding.GetEncoding(932).GetString(data), mode);

        try
        {
            return (new UTF8Encoding(false, true).GetString(data), MidiTextEncodingMode.Utf8);
        }
        catch (DecoderFallbackException)
        {
            return (Encoding.GetEncoding(932).GetString(data), MidiTextEncodingMode.Cp932);
        }
    }

    private static MidiTimelineNote[] BuildNotes(IReadOnlyList<MidiTimelineEvent> events, long endTick, MidiTimeMap timeMap)
    {
        var pending = new Dictionary<(int Channel, int Note), Queue<(long Tick, int Velocity)>>();
        var notes = new List<MidiTimelineNote>();
        foreach (MidiTimelineEvent item in events)
        {
            if (item.ChannelIndex is not int channel || item.MidiEvent is not NoteEvent note) continue;
            bool isOn = item.MidiEvent.CommandCode == MidiCommandCode.NoteOn && note.Velocity > 0;
            if (isOn)
            {
                var key = (channel, note.NoteNumber);
                if (!pending.TryGetValue(key, out Queue<(long Tick, int Velocity)>? queue))
                    pending[key] = queue = new Queue<(long, int)>();
                queue.Enqueue((item.Tick, note.Velocity));
                continue;
            }

            if (item.MidiEvent.CommandCode != MidiCommandCode.NoteOff
                && !(item.MidiEvent.CommandCode == MidiCommandCode.NoteOn && note.Velocity == 0)) continue;
            var offKey = (channel, note.NoteNumber);
            if (!pending.TryGetValue(offKey, out Queue<(long Tick, int Velocity)>? offQueue) || offQueue.Count == 0) continue;
            (long startTick, int velocity) = offQueue.Dequeue();
            long noteEnd = Math.Max(startTick, item.Tick);
            notes.Add(new MidiTimelineNote(channel, note.NoteNumber, velocity, startTick, noteEnd,
                timeMap.SecondsAt(startTick), timeMap.SecondsAt(noteEnd)));
        }

        foreach (((int channel, int note), Queue<(long Tick, int Velocity)> queue) in pending)
        {
            while (queue.Count > 0)
            {
                (long startTick, int velocity) = queue.Dequeue();
                notes.Add(new MidiTimelineNote(channel, note, velocity, startTick, Math.Max(startTick, endTick),
                    timeMap.SecondsAt(startTick), timeMap.SecondsAt(Math.Max(startTick, endTick))));
            }
        }

        return notes.OrderBy(note => note.StartTick).ThenBy(note => note.ChannelIndex).ToArray();
    }

    private sealed class MidiTimeMap
    {
        private readonly int _division;
        private readonly TempoPoint[] _tempoPoints;
        private readonly (long Tick, int MicrosecondsPerQuarterNote)[] _tempoEvents;

        public MidiTimeMap(int division, IEnumerable<(int Track, int Order, MidiEvent Event, byte[] Data, string? Text, MidiTextEncodingMode Detected)> events)
        {
            _division = division;
            _tempoEvents = events
                .Where(item => item.Event is TempoEvent)
                .Select(item =>
                {
                    var tempoEvent = (TempoEvent)item.Event;
                    return (Tick: tempoEvent.AbsoluteTime, Tempo: tempoEvent.MicrosecondsPerQuarterNote);
                })
                .OrderBy(item => item.Tick)
                .Select(item => (Tick: Math.Max(0, item.Tick), MicrosecondsPerQuarterNote: Math.Max(1, item.Tempo)))
                .ToArray();
            _tempoPoints = BuildTempoPoints();
        }

        public double SecondsAt(long tick)
        {
            long boundedTick = Math.Max(0, tick);
            if (_division <= 0)
            {
                int encodedFps = unchecked((sbyte)(_division >> 8));
                int ticksPerFrame = _division & 0xff;
                double framesPerSecond = encodedFps == -29 ? 30000.0 / 1001.0 : Math.Max(1, -encodedFps);
                return ticksPerFrame == 0 ? 0 : boundedTick / (framesPerSecond * ticksPerFrame);
            }

            TempoPoint active = _tempoPoints[0];
            for (int index = 1; index < _tempoPoints.Length && _tempoPoints[index].Tick <= boundedTick; index++)
                active = _tempoPoints[index];
            return active.Seconds + (boundedTick - active.Tick) * active.MicrosecondsPerQuarterNote
                / (double)_division / 1_000_000d;
        }

        private TempoPoint[] BuildTempoPoints()
        {
            var points = new List<TempoPoint> { new(0, 0, 500_000) };
            if (_division <= 0) return points.ToArray();
            long lastTick = 0;
            double elapsedSeconds = 0;
            int tempo = 500_000;
            foreach ((long tick, int nextTempo) in _tempoEvents)
            {
                elapsedSeconds += Math.Max(0, tick - lastTick) * tempo / (double)_division / 1_000_000d;
                points.Add(new TempoPoint(tick, elapsedSeconds, nextTempo));
                lastTick = tick;
                tempo = nextTempo;
            }
            return points.ToArray();
        }

        private sealed record TempoPoint(long Tick, double Seconds, int MicrosecondsPerQuarterNote);
    }
}
