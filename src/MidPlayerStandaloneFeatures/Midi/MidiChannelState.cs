using NAudio.Midi;

namespace MidFD.StandaloneMidi;

internal sealed record MidiActiveNoteSnapshot(int NoteNumber, int Velocity, bool SustainHeld);

internal sealed record MidiChannelSnapshot(
    int ChannelIndex,
    int Program,
    int BankMsb,
    int BankLsb,
    int PitchBend,
    int ChannelPressure,
    int LastVelocity,
    IReadOnlyDictionary<int, int> Controllers,
    IReadOnlyList<MidiActiveNoteSnapshot> ActiveNotes,
    bool IsMuted,
    bool IsSolo);

internal sealed class MidiChannelState
{
    private readonly List<ActiveNote>[] _notes = Enumerable.Range(0, 128).Select(_ => new List<ActiveNote>()).ToArray();
    private readonly int[] _controllers = new int[128];
    private bool _sustain;

    public MidiChannelState(int channelIndex)
    {
        ChannelIndex = channelIndex;
        ResetControllers();
    }

    public int ChannelIndex { get; }
    public int Program { get; private set; }
    public int BankMsb { get; private set; }
    public int BankLsb { get; private set; }
    public int PitchBend { get; private set; } = 8192;
    public int ChannelPressure { get; private set; }
    public int LastVelocity { get; private set; }
    public bool IsMuted { get; set; }
    public bool IsSolo { get; set; }
    public int ActiveNoteCount => _notes.Sum(notes => notes.Count);

    public int GetController(int controller) => controller is >= 0 and < 128 ? _controllers[controller] : 0;

    public IReadOnlyList<MidiActiveNoteSnapshot> GetActiveNotes()
    {
        var result = new List<MidiActiveNoteSnapshot>();
        for (int note = 0; note < _notes.Length; note++)
        {
            foreach (ActiveNote active in _notes[note])
                result.Add(new MidiActiveNoteSnapshot(note, active.Velocity, active.ReleasedByNoteOff));
        }
        return result;
    }

    public MidiChannelSnapshot Snapshot()
    {
        var controllers = new Dictionary<int, int>();
        for (int index = 0; index < _controllers.Length; index++)
        {
            if (_controllers[index] != 0 || index is 7 or 10 or 11 or 64)
                controllers[index] = _controllers[index];
        }
        return new MidiChannelSnapshot(ChannelIndex, Program, BankMsb, BankLsb, PitchBend,
            ChannelPressure, LastVelocity, controllers, GetActiveNotes(), IsMuted, IsSolo);
    }

    public void Apply(MidiTimelineEvent timelineEvent)
    {
        if (timelineEvent.ChannelIndex != ChannelIndex) return;
        MidiEvent midiEvent = timelineEvent.MidiEvent;

        if (midiEvent is NoteEvent noteEvent)
        {
            if (midiEvent.CommandCode == MidiCommandCode.NoteOn && noteEvent.Velocity > 0)
            {
                _notes[noteEvent.NoteNumber].Add(new ActiveNote(noteEvent.Velocity));
                LastVelocity = noteEvent.Velocity;
            }
            else if (midiEvent.CommandCode == MidiCommandCode.NoteOff
                     || (midiEvent.CommandCode == MidiCommandCode.NoteOn && noteEvent.Velocity == 0))
            {
                ReleaseOne(noteEvent.NoteNumber);
            }
            return;
        }

        switch (midiEvent)
        {
            case ControlChangeEvent control:
                ApplyController((int)control.Controller, control.ControllerValue);
                break;
            case PatchChangeEvent patch:
                Program = Math.Clamp(patch.Patch, 0, 127);
                break;
            case PitchWheelChangeEvent pitch:
                PitchBend = Math.Clamp(pitch.Pitch, 0, 16383);
                break;
            case ChannelAfterTouchEvent afterTouch:
                ChannelPressure = Math.Clamp(afterTouch.AfterTouchPressure, 0, 127);
                break;
        }
    }

    public void ClearActiveNotes()
    {
        foreach (List<ActiveNote> notes in _notes) notes.Clear();
    }

    public void ResetForSeek()
    {
        Program = 0;
        BankMsb = 0;
        BankLsb = 0;
        PitchBend = 8192;
        ChannelPressure = 0;
        LastVelocity = 0;
        ClearActiveNotes();
        ResetControllers();
    }

    private void ApplyController(int controller, int value)
    {
        if (controller is < 0 or >= 128) return;
        int clamped = Math.Clamp(value, 0, 127);
        _controllers[controller] = clamped;
        switch (controller)
        {
            case 0:
                BankMsb = clamped;
                break;
            case 32:
                BankLsb = clamped;
                break;
            case 64:
                bool sustainWasOn = _sustain;
                _sustain = clamped >= 64;
                if (sustainWasOn && !_sustain) RemoveReleasedNotes();
                break;
            case 120:
                ClearActiveNotes();
                break;
            case 121:
                ResetControllers();
                RemoveReleasedNotes();
                break;
            case 123:
                ReleaseAll();
                break;
        }
    }

    private void ReleaseOne(int noteNumber)
    {
        if (noteNumber is < 0 or >= 128) return;
        List<ActiveNote> notes = _notes[noteNumber];
        if (notes.Count == 0) return;
        if (_sustain)
        {
            ActiveNote? soundingNote = notes.FirstOrDefault(note => !note.ReleasedByNoteOff);
            if (soundingNote is not null) soundingNote.ReleasedByNoteOff = true;
        }
        else
            notes.RemoveAt(0);
    }

    private void ReleaseAll()
    {
        if (!_sustain)
        {
            ClearActiveNotes();
            return;
        }
        foreach (List<ActiveNote> notes in _notes)
            foreach (ActiveNote note in notes)
                note.ReleasedByNoteOff = true;
    }

    private void RemoveReleasedNotes()
    {
        foreach (List<ActiveNote> notes in _notes)
            notes.RemoveAll(note => note.ReleasedByNoteOff);
    }

    private void ResetControllers()
    {
        Array.Clear(_controllers);
        _controllers[7] = 100;
        _controllers[10] = 64;
        _controllers[11] = 127;
        _controllers[64] = 0;
        _sustain = false;
    }

    private sealed class ActiveNote(int velocity)
    {
        public int Velocity { get; } = velocity;
        public bool ReleasedByNoteOff { get; set; }
    }
}

internal sealed class MidiChannelStateBank
{
    private readonly MidiChannelState[] _channels = Enumerable.Range(0, 16).Select(index => new MidiChannelState(index)).ToArray();

    public IReadOnlyList<MidiChannelState> Channels => _channels;

    public void Apply(MidiTimelineEvent item)
    {
        if (item.ChannelIndex is int channel && channel is >= 0 and < 16)
            _channels[channel].Apply(item);
    }

    public MidiChannelSnapshot[] Snapshot() => _channels.Select(channel => channel.Snapshot()).ToArray();

    public void ResetForSeek()
    {
        foreach (MidiChannelState channel in _channels) channel.ResetForSeek();
    }
}
