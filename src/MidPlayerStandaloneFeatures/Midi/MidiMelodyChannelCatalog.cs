using NAudio.Midi;
using MidFD.Localization;

namespace MidFD.StandaloneMidi;

internal sealed record MidiMelodyChannelChoice(int? ChannelIndex, string Label, bool IsCandidate = false)
{
    public override string ToString() => Label;
}

internal static class MidiMelodyChannelCatalog
{
    internal sealed record Candidate(int ChannelIndex, double MonophonicRatio, double MedianPitch, int NoteCount,
        double Activity, double Score, int RepresentativeProgram);

    internal static Candidate[] Rank(IEnumerable<MidiTimelineNote> source,
        IEnumerable<MidiTimelineEvent>? timelineEvents = null, double? songDurationSeconds = null)
    {
        var notes = source.ToArray();
        var programs = new int[16];
        var onsetPrograms = new Dictionary<(int Channel, int Note, long Tick, int Velocity), Queue<int>>();
        foreach (var e in (timelineEvents ?? []).OrderBy(e => e.Tick).ThenBy(e => e.Index))
        {
            if (e.ChannelIndex is not int ch || ch is < 0 or > 15) continue;
            if (e.MidiEvent is PatchChangeEvent patch) programs[ch] = patch.Patch;
            else if (e.MidiEvent is NoteEvent n && n.CommandCode == MidiCommandCode.NoteOn && n.Velocity > 0)
            {
                var key = (ch, n.NoteNumber, e.Tick, n.Velocity);
                if (!onsetPrograms.TryGetValue(key, out var queue)) onsetPrograms[key] = queue = new();
                queue.Enqueue(programs[ch]);
            }
        }
        var eligible = new List<(MidiTimelineNote Note, int Program)>();
        foreach (var n in notes)
        {
            int program = onsetPrograms.TryGetValue((n.ChannelIndex, n.NoteNumber, n.StartTick, n.Velocity), out var queue)
                && queue.Count > 0 ? queue.Dequeue() : 0;
            if (n.ChannelIndex is >= 0 and < 16 && n.ChannelIndex != 9 && n.EndSeconds > n.StartSeconds && program < 119)
                eligible.Add((n, program));
        }
        double duration = Math.Max(0.001, songDurationSeconds ?? notes.Select(n => n.EndSeconds).DefaultIfEmpty(0).Max());
        return eligible.GroupBy(n => n.Note.ChannelIndex).Select(group =>
        {
            var channelNotes = group.Select(n => n.Note).ToArray();
            var events = channelNotes.SelectMany(n => new[] { (Time: n.StartSeconds, Delta: 1), (Time: n.EndSeconds, Delta: -1) })
                .GroupBy(e => e.Time).OrderBy(e => e.Key);
            int active = 0;
            double previous = 0, sounding = 0, single = 0;
            foreach (var e in events)
            {
                double elapsed = e.Key - previous;
                if (active > 0) sounding += elapsed;
                if (active == 1) single += elapsed;
                active += e.Sum(x => x.Delta);
                previous = e.Key;
            }
            int[] pitches = channelNotes.Select(n => n.NoteNumber).Order().ToArray();
            double median = (pitches[(pitches.Length - 1) / 2] + pitches[pitches.Length / 2]) / 2d;
            double ratio = sounding > 0 ? single / sounding : 0;
            double coverage = channelNotes.Select(n => Math.Clamp((int)(n.StartSeconds / duration * 12), 0, 11)).Distinct().Count() / 12d;
            double activity = 0.6 * coverage + 0.4 * Math.Min(channelNotes.Length / 16d, 1);
            int representative = group.GroupBy(n => n.Program).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
            return new Candidate(group.Key, ratio, median, pitches.Length, activity,
                0.45 * ratio + 0.45 * activity + 0.10 * median / 127d, representative);
        }).OrderByDescending(c => c.Score).ThenByDescending(c => c.Activity).ThenBy(c => c.ChannelIndex).Take(3).ToArray();
    }

    internal static MidiMelodyChannelChoice[] Build(MidiTimeline? timeline)
    {
        string Name(int ch, int? program = null)
        {
            var patch = timeline?.Events.FirstOrDefault(e => e.ChannelIndex == ch && e.MidiEvent is PatchChangeEvent);
            int number = program ?? (patch?.MidiEvent is PatchChangeEvent change ? change.Patch : 0);
            return $"CH{ch + 1:00} {GeneralMidiInstruments.GetName(number)}";
        }
        var choices = new List<MidiMelodyChannelChoice> { new(null, AppLocalization.Current.Get("player.midi.selectMelodyChannel")) };
        if (timeline is not null)
            choices.AddRange(Rank(timeline.Notes, timeline.Events, timeline.DurationSeconds).Select((c, i) =>
                new MidiMelodyChannelChoice(c.ChannelIndex,
                    AppLocalization.Current.Format("player.midi.melodyChannelCandidate", i + 1, Name(c.ChannelIndex, c.RepresentativeProgram), c.NoteCount), true)));
        choices.AddRange(Enumerable.Range(0, 16).Select(ch => new MidiMelodyChannelChoice(ch, Name(ch))));
        return choices.ToArray();
    }

    internal static MidiMelodyChannelChoice? SelectInitialChoice(IEnumerable<MidiMelodyChannelChoice> choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        MidiMelodyChannelChoice[] values = choices.ToArray();
        return values.FirstOrDefault(choice => choice.IsCandidate)
            ?? values.FirstOrDefault(choice => choice.ChannelIndex is null);
    }
}
