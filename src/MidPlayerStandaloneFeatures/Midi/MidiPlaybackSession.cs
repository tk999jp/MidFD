using System.Diagnostics;
using NAudio.Midi;
using NAudio.Sampler;
using NAudio.SoundFont;
using NAudio.Wave;
using MidFD.StandaloneAudio;

namespace MidFD.StandaloneMidi;

internal enum MidiOutputMode
{
    None,
    MidiDevice,
    SoundFont,
    Sfz
}

internal sealed record MidiOutputDevice(int DeviceIndex, string Name, bool IsMicrosoftGs);

internal sealed record MidiPlaybackSnapshot(
    MidiTimeline? Timeline,
    MidiChannelSnapshot[] Channels,
    double PositionSeconds,
    double Speed,
    bool IsPlaying,
    bool IsPaused,
    MidiOutputMode OutputMode,
    string OutputDescription,
    string StatusMessage,
    string? CurrentLyric,
    MidiTextEncodingMode TextEncodingMode);

internal sealed class MidiPlaybackSession : IDisposable
{
    private readonly object _gate = new();
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Task _playbackLoop;
    private readonly MidiChannelStateBank _state = new();
    private readonly Action<int>? _outputMessageObserver;
    private readonly Action? _outputResetObserver;
    private MidiTimeline? _timeline;
    private MidiLyric[] _lyricCues = [];
    private MidiOut? _midiOutput;
    private SoundFont? _soundFont;
    private SoundFontSampler? _sampler;
    private string? _soundFontPath;
    private string? _soundFontContentSha256;
    private SfzSampler? _sfzSampler;
    private LiveMidiInstrument? _liveInstrument;
    private readonly AudioOutputCoordinator? _audioOutputCoordinator;
    private MidiOutputMode _outputMode;
    private string _outputDescription = "音源未選択";
    private string _statusMessage = "MIDI/KARを開いてください。";
    private double _positionSeconds;
    private double _speed = 1;
    private int _masterVolumePercent = 80;
    private float _softwareOutputGain = 1f;
    private bool _isPlaying;
    private bool _isPaused;
    private long _playStartTimestamp;
    private double _playStartPositionSeconds;
    private int _eventCursor;
    private long _mediaGeneration;
    private long _localGeneration;
    private MidiTextEncodingMode _textEncodingMode = MidiTextEncodingMode.Automatic;
    private int _disposed;

    public event Action<long>? PlaybackEnded;
    internal float CurrentSoftwareOutputGain { get { lock (_gate) return _softwareOutputGain; } }

    internal bool MatchesLoadedSoundFont(string path, string contentSha256)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        lock (_gate)
            return _outputMode == MidiOutputMode.SoundFont
                && MatchesSoundFontContentIdentity(_soundFontPath, _soundFontContentSha256, path, contentSha256);
    }

    internal static bool MatchesSoundFontContentIdentity(string? loadedPath, string? loadedSha256,
        string requestedPath, string requestedSha256)
    {
        if (string.IsNullOrWhiteSpace(loadedPath) || string.IsNullOrWhiteSpace(requestedPath)
            || !SoundFontGainCalibration.IsSha256(loadedSha256)
            || !SoundFontGainCalibration.IsSha256(requestedSha256)) return false;
        try
        {
            return string.Equals(Path.GetFullPath(loadedPath), Path.GetFullPath(requestedPath), StringComparison.OrdinalIgnoreCase)
                && string.Equals(loadedSha256, requestedSha256, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    public MidiPlaybackSession() : this(null, null, null)
    {
    }

    internal MidiPlaybackSession(
        Action<int>? outputMessageObserver,
        Action? outputResetObserver = null,
        AudioOutputCoordinator? audioOutputCoordinator = null)
    {
        _outputMessageObserver = outputMessageObserver;
        _outputResetObserver = outputResetObserver;
        _audioOutputCoordinator = audioOutputCoordinator;
        if (outputMessageObserver is not null)
        {
            _outputMode = MidiOutputMode.MidiDevice;
            _outputDescription = "観測用MIDI出力";
        }
        _playbackLoop = Task.Run(() => PlaybackLoopAsync(_shutdown.Token));
    }

    public static IReadOnlyList<MidiOutputDevice> EnumerateMidiOutputs()
    {
        if (!OperatingSystem.IsWindows()) return [];
        var devices = new List<MidiOutputDevice>();
        for (int index = 0; index < MidiOut.NumberOfDevices; index++)
        {
            try
            {
                string name = MidiOut.DeviceInfo(index).ProductName;
                devices.Add(new MidiOutputDevice(index, name,
                    name.Contains("Microsoft GS Wavetable Synth", StringComparison.OrdinalIgnoreCase)));
            }
            catch (Exception)
            {
                // A device may disappear while the WinMM list is being read.
            }
        }
        return devices;
    }

    public bool OpenMidiOutput(int deviceIndex)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            if (_outputMessageObserver is not null)
            {
                SilenceAllLocked();
                DisposeOutputLocked();
                _outputMode = MidiOutputMode.MidiDevice;
                _outputDescription = "観測用MIDI出力";
                _statusMessage = "MIDI出力を切り替えました。";
                RebuildOutputStateLocked(restoreActiveNotes: _isPlaying);
                return true;
            }

            MidiOut candidate;
            try
            {
                candidate = new MidiOut(deviceIndex);
            }
            catch (Exception ex)
            {
                _statusMessage = $"MIDI出力を開けません。現在の音源は維持しています: {ex.Message}";
                return false;
            }

            SilenceAllLocked();
            DisposeOutputLocked();
            _midiOutput = candidate;
            _outputMode = MidiOutputMode.MidiDevice;
            try
            {
                _outputDescription = MidiOut.DeviceInfo(deviceIndex).ProductName;
                _statusMessage = _outputDescription.Contains("Microsoft GS Wavetable Synth", StringComparison.OrdinalIgnoreCase)
                    ? "Microsoft GS Wavetable Synthを選択しました."
                    : "MIDI出力deviceを選択しました。";
                RebuildOutputStateLocked(restoreActiveNotes: _isPlaying);
                return true;
            }
            catch (Exception ex)
            {
                _statusMessage = $"MIDI出力を切り替えられませんでした: {ex.Message}";
                return false;
            }
        }
    }

    public bool LoadSoundFont(string path)
        => LoadSoundFont(path, 1f);

    public bool LoadSoundFont(string path, float sourceGain)
        => LoadSoundFont(path, (_, _) => sourceGain);

    internal bool LoadSoundFont(string path, Func<string, string, float> sourceGainResolver)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(sourceGainResolver);
        lock (_gate)
        {
            ThrowIfDisposed();
            SoundFont candidateSoundFont;
            SoundFontSampler candidateSampler;
            LiveMidiInstrument candidateInstrument;
            string fullPath;
            string contentSha256;
            float sourceGain;
            try
            {
                if (_audioOutputCoordinator is null)
                    throw new InvalidOperationException("SoundFont再生には共通WASAPI出力が必要です。");
                LoadedSoundFont loaded = SoundFontGainCalibration.LoadSoundFontWithIdentity(path);
                fullPath = loaded.FullPath;
                contentSha256 = loaded.ContentSha256;
                candidateSoundFont = loaded.SoundFont;
                candidateSampler = new SoundFontSampler(candidateSoundFont);
                candidateInstrument = new LiveMidiInstrument(candidateSampler);
                sourceGain = sourceGainResolver(fullPath, contentSha256);
                if (!float.IsFinite(sourceGain) || sourceGain is < 0f or > 1000f)
                    throw new ArgumentOutOfRangeException(nameof(sourceGain));
            }
            catch (Exception ex)
            {
                _statusMessage = $"SoundFontを読み込めません。現在の音源は維持しています: {ex.Message}";
                return false;
            }

            SwitchToSoftwareOutputLocked(MidiOutputMode.SoundFont, fullPath, candidateSoundFont, candidateSampler, null, candidateInstrument,
                _isPlaying ? "再生中" : _isPaused ? "一時停止" : "停止", sourceGain, contentSha256);
            return true;
        }
    }

    internal bool SetSoftwareOutputGainForNextStart(string path, string contentSha256, float sourceGain)
    {
        if (!float.IsFinite(sourceGain) || sourceGain is < 0f or > 1000f) return false;
        if (!MatchesLoadedSoundFont(path, contentSha256)) return false;
        lock (_gate)
        {
            ThrowIfDisposed();
            if (_outputMode != MidiOutputMode.SoundFont
                || !MatchesSoundFontContentIdentity(_soundFontPath, _soundFontContentSha256, path, contentSha256)) return false;
            _softwareOutputGain = sourceGain;
            return true;
        }
    }

    public bool LoadSfz(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        lock (_gate)
        {
            ThrowIfDisposed();
            SfzSampler candidateSfz;
            LiveMidiInstrument candidateInstrument;
            try
            {
                if (_audioOutputCoordinator is null)
                    throw new InvalidOperationException("SFZ再生には共通WASAPI出力が必要です。");
                candidateSfz = SfzSampler.FromFile(Path.GetFullPath(path));
                if (candidateSfz.RegionCount == 0)
                    throw new InvalidDataException("SFZから再生可能なWAV sample regionを読み込めませんでした。");
                candidateInstrument = new LiveMidiInstrument(candidateSfz);
            }
            catch (Exception ex)
            {
                _statusMessage = $"SFZを読み込めません。現在の音源は維持しています: {ex.Message}";
                return false;
            }

            SwitchToSoftwareOutputLocked(MidiOutputMode.Sfz, path, null, null, candidateSfz, candidateInstrument,
                "単一SFZ instrumentをWASAPIで再生します。未対応opcodeは保証しません。sampleは配布物に含みません。");
            return true;
        }
    }

    private void SwitchToSoftwareOutputLocked(MidiOutputMode mode, string path, SoundFont? soundFont,
        SoundFontSampler? sampler, SfzSampler? sfzSampler, LiveMidiInstrument instrument, string status,
        float softwareOutputGain = 1f, string? soundFontContentSha256 = null)
    {
        bool resume = _isPlaying;
        SilenceAllLocked();
        DisposeOutputLocked();
        _soundFont = soundFont;
        _sampler = sampler;
        _soundFontPath = mode == MidiOutputMode.SoundFont ? Path.GetFullPath(path) : null;
        _soundFontContentSha256 = mode == MidiOutputMode.SoundFont ? soundFontContentSha256 : null;
        _sfzSampler = sfzSampler;
        _liveInstrument = instrument;
        _outputMode = mode;
        _softwareOutputGain = mode == MidiOutputMode.SoundFont ? softwareOutputGain : 1f;
        _outputDescription = $"{(mode == MidiOutputMode.SoundFont ? "SoundFont" : "SFZ")}: {Path.GetFileName(path)}";
        _statusMessage = status;
        RebuildOutputStateLocked(restoreActiveNotes: resume, silenceOutput: false);
        if (resume && _liveInstrument is not null)
        {
            try { _audioOutputCoordinator?.Attach(_liveInstrument.ToWaveProvider(), _mediaGeneration, _softwareOutputGain); }
            catch (Exception error) { _statusMessage = $"音源は切り替わりましたがWASAPI再開に失敗しました: {error.Message}"; }
        }
    }

    public void DisableOutput()
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            SilenceAllLocked();
            DisposeOutputLocked();
            _statusMessage = "MIDI出力を無効にしました。SoundFontを選択するとソフトウェア再生できます。";
        }
    }

    public void LoadFile(string path, MidiTextEncodingMode encodingMode, long mediaGeneration = 0)
    {
        MidiTimeline timeline = MidiTimeline.Load(path, encodingMode);
        lock (_gate)
        {
            ThrowIfDisposed();
            StopLocked();
            _timeline = timeline;
            _mediaGeneration = mediaGeneration > 0 ? mediaGeneration : ++_localGeneration;
            _textEncodingMode = encodingMode;
            _lyricCues = timeline.CreateLyricCues(encodingMode).ToArray();
            _positionSeconds = 0;
            _eventCursor = 0;
            _statusMessage = $"Format {timeline.Format}, {timeline.Events.Count} event, {timeline.DurationSeconds:0.0}秒";
            RebuildOutputStateLocked(restoreActiveNotes: false);
        }
    }

    public void Play()
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            if (_isPlaying || _timeline is null) return;
            if (_positionSeconds >= _timeline.DurationSeconds)
            {
                _positionSeconds = 0;
                _eventCursor = 0;
                _state.ResetForSeek();
            }
            RebuildOutputStateLocked(restoreActiveNotes: true);
            if (UsesSoftwareOutputLocked() && _liveInstrument is not null)
                _audioOutputCoordinator?.Attach(_liveInstrument.ToWaveProvider(), _mediaGeneration, _softwareOutputGain);
            _isPaused = false;
            _isPlaying = true;
            _playStartPositionSeconds = _positionSeconds;
            _playStartTimestamp = Stopwatch.GetTimestamp();
            _statusMessage = _outputMode == MidiOutputMode.None
                ? "再生中（MIDI音源またはSoundFontを選択してください）。"
                : "再生中";
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (!_isPlaying) return;
            UpdatePositionLocked();
            _isPlaying = false;
            _isPaused = true;
            SilenceAllLocked();
            if (UsesSoftwareOutputLocked()) _audioOutputCoordinator?.Pause();
            _statusMessage = "一時停止";
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            StopLocked();
            _statusMessage = "停止";
        }
    }

    public void Unload()
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            StopLocked();
            _timeline = null;
            _lyricCues = [];
            _positionSeconds = 0;
            _eventCursor = 0;
            _mediaGeneration = ++_localGeneration;
            _state.ResetForSeek();
            _statusMessage = "MIDI/KARを開けません。";
        }
    }

    public void Seek(double positionSeconds)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            if (_timeline is null) return;
            bool resume = _isPlaying;
            bool wasPaused = _isPaused;
            _positionSeconds = Math.Clamp(positionSeconds, 0, _timeline.DurationSeconds);
            ReconstructStateAtLocked(_positionSeconds, restoreActiveNotes: resume);
            _eventCursor = LowerBoundEvent(_positionSeconds);
            _isPlaying = resume;
            _isPaused = wasPaused;
            if (resume)
            {
                _playStartPositionSeconds = _positionSeconds;
                _playStartTimestamp = Stopwatch.GetTimestamp();
            }
            _statusMessage = "位置を再構成しました。音源の音色包絡は復元されません。";
        }
    }

    public void SetSpeed(double speed)
    {
        double normalized = Math.Clamp(speed, 0.25, 3.0);
        lock (_gate)
        {
            ThrowIfDisposed();
            if (_isPlaying) UpdatePositionLocked();
            _speed = normalized;
            if (_isPlaying)
            {
                _playStartPositionSeconds = _positionSeconds;
                _playStartTimestamp = Stopwatch.GetTimestamp();
            }
        }
    }

    public void SetMasterVolumePercent(int volumePercent)
    {
        lock (_gate)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            int normalized = Math.Clamp(volumePercent, 0, 100);
            if (_masterVolumePercent == normalized) return;
            _masterVolumePercent = normalized;
            if (_outputMode == MidiOutputMode.MidiDevice)
                SendCurrentChannelVolumesLocked();
        }
    }

    public void SetTextEncoding(MidiTextEncodingMode mode)
    {
        lock (_gate)
        {
            _textEncodingMode = mode;
            _lyricCues = _timeline?.CreateLyricCues(mode).ToArray() ?? [];
        }
    }

    public void SetChannelMute(int channelIndex, bool muted)
    {
        lock (_gate)
        {
            if (channelIndex is < 0 or >= 16) return;
            MidiChannelState channel = _state.Channels[channelIndex];
            bool wasAudible = IsAudibleLocked(channelIndex);
            channel.IsMuted = muted;
            bool isAudible = IsAudibleLocked(channelIndex);
            if (wasAudible && !isAudible) SilenceChannelLocked(channelIndex);
            else if (!wasAudible && isAudible) RestoreChannelLocked(channel, restoreActiveNotes: _isPlaying);
        }
    }

    public void SetChannelSolo(int channelIndex, bool solo)
    {
        lock (_gate)
        {
            if (channelIndex is < 0 or >= 16) return;
            bool[] before = _state.Channels.Select(channel => IsAudibleLocked(channel.ChannelIndex)).ToArray();
            _state.Channels[channelIndex].IsSolo = solo;
            foreach (MidiChannelState channel in _state.Channels)
            {
                bool wasAudible = before[channel.ChannelIndex];
                bool isAudible = IsAudibleLocked(channel.ChannelIndex);
                if (wasAudible && !isAudible) SilenceChannelLocked(channel.ChannelIndex);
                else if (!wasAudible && isAudible) RestoreChannelLocked(channel, restoreActiveNotes: _isPlaying);
            }
        }
    }

    public MidiPlaybackSnapshot Snapshot()
    {
        lock (_gate)
        {
            if (_isPlaying) UpdatePositionLocked();
            string? lyric = null;
            MidiLyric? current = MidiTimeline.FindLyricCue(_lyricCues, _positionSeconds);
            if (current is not null) lyric = current.Text;
            return new MidiPlaybackSnapshot(_timeline, _state.Snapshot(), _positionSeconds, _speed,
                _isPlaying, _isPaused, _outputMode, _outputDescription, _statusMessage, lyric, _textEncodingMode);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _shutdown.Cancel();
        try { _playbackLoop.GetAwaiter().GetResult(); } catch (OperationCanceledException) { }
        lock (_gate) DisposeOutputLocked();
        _shutdown.Dispose();
    }

    private async Task PlaybackLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(3));
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            long? endedGeneration = null;
            lock (_gate)
            {
                if (!_isPlaying || _timeline is null) continue;
                UpdatePositionLocked();
                while (_eventCursor < _timeline.Events.Count
                       && _timeline.Events[_eventCursor].PositionSeconds <= _positionSeconds)
                {
                    MidiTimelineEvent item = _timeline.Events[_eventCursor++];
                    _state.Apply(item);
                    SendTimelineEventLocked(item);
                }

                if (_positionSeconds >= _timeline.DurationSeconds)
                {
                    _positionSeconds = _timeline.DurationSeconds;
                    _isPlaying = false;
                    _isPaused = false;
                    SilenceAllLocked();
                    foreach (MidiChannelState channel in _state.Channels) channel.ClearActiveNotes();
                    if (UsesSoftwareOutputLocked()) _audioOutputCoordinator?.Pause();
                    _statusMessage = "再生終了";
                    endedGeneration = _mediaGeneration;
                }
            }
            if (endedGeneration.HasValue) PlaybackEnded?.Invoke(endedGeneration.Value);
        }
    }

    private void UpdatePositionLocked()
    {
        if (!_isPlaying) return;
        double elapsed = Stopwatch.GetElapsedTime(_playStartTimestamp).TotalSeconds * _speed;
        if (_timeline is null) return;
        _positionSeconds = Math.Min(_timeline.DurationSeconds, _playStartPositionSeconds + elapsed);
    }

    private void StopLocked()
    {
        _isPlaying = false;
        _isPaused = false;
        _positionSeconds = 0;
        _eventCursor = 0;
        _state.ResetForSeek();
        SilenceAllLocked();
        if (UsesSoftwareOutputLocked()) _audioOutputCoordinator?.Pause();
    }

    private void ReconstructStateAtLocked(double positionSeconds, bool restoreActiveNotes)
    {
        if (_timeline is null) return;
        SilenceAllLocked();
        _state.ResetForSeek();
        foreach (MidiTimelineEvent item in _timeline.Events)
        {
            if (item.PositionSeconds >= positionSeconds) break;
            _state.Apply(item);
        }
        RebuildOutputStateLocked(restoreActiveNotes, silenceOutput: false);
    }

    private int LowerBoundEvent(double positionSeconds)
    {
        if (_timeline is null) return 0;
        int low = 0;
        int high = _timeline.Events.Count;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            if (_timeline.Events[middle].PositionSeconds < positionSeconds) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    private void SendTimelineEventLocked(MidiTimelineEvent item)
    {
        if (item.Kind == MidiTimelineEventKind.SystemExclusive)
        {
            if (_midiOutput is not null && item.MidiEvent is SysexEvent sysex)
            {
                try { _midiOutput.SendBuffer(FormatSystemExclusive(item.RawData, sysex.CommandCode)); }
                catch (Exception ex) { _statusMessage = $"SysEx送出失敗: {ex.Message}"; }
                if (_outputMode == MidiOutputMode.MidiDevice && IsInstrumentReset(item.RawData))
                    SendCurrentChannelVolumesLocked();
            }
            return;
        }

        if (item.Kind != MidiTimelineEventKind.Channel || item.ChannelIndex is not int channelIndex
            || !IsAudibleLocked(channelIndex)) return;

        try
        {
            int shortMessage = item.MidiEvent.GetAsShortMessage();
            int deviceMessage = ApplyMasterVolumeToDeviceMessage(shortMessage);
            _midiOutput?.Send(deviceMessage);
            _liveInstrument?.Send(item.MidiEvent);
            if (_outputMode != MidiOutputMode.None)
                _outputMessageObserver?.Invoke(_outputMode == MidiOutputMode.MidiDevice ? deviceMessage : shortMessage);
            if (_outputMode == MidiOutputMode.MidiDevice
                && item.MidiEvent is ControlChangeEvent control
                && (int)control.Controller == 121)
            {
                SendChannelVolumeLocked(channelIndex, _state.Channels[channelIndex].GetController(7));
            }
        }
        catch (InvalidOperationException)
        {
            _statusMessage = "出力音源がこのMIDI eventを受け付けませんでした。";
        }
        catch (Exception ex)
        {
            _statusMessage = $"MIDI event送出失敗: {ex.Message}";
        }
    }

    private static byte[] FormatSystemExclusive(byte[] payload, MidiCommandCode commandCode)
    {
        byte start = commandCode == MidiCommandCode.Eox ? (byte)0xf7 : (byte)0xf0;
        byte[] source = payload;
        bool hasStart = source.Length > 0 && source[0] is 0xf0 or 0xf7;
        bool hasEnd = source.Length > 0 && source[^1] == 0xf7;
        int prefix = hasStart ? 0 : 1;
        int suffix = hasEnd ? 0 : 1;
        var result = new byte[source.Length + prefix + suffix];
        int offset = 0;
        if (prefix > 0) result[offset++] = start;
        Buffer.BlockCopy(source, 0, result, offset, source.Length);
        if (suffix > 0) result[^1] = 0xf7;
        return result;
    }

    private void RebuildOutputStateLocked(bool restoreActiveNotes, bool silenceOutput = true)
    {
        if (silenceOutput) SilenceAllLocked();
        foreach (MidiChannelState channel in _state.Channels)
            if (IsAudibleLocked(channel.ChannelIndex)) RestoreChannelLocked(channel, restoreActiveNotes);
    }

    private void RestoreChannelLocked(MidiChannelState channel, bool restoreActiveNotes)
    {
        if (_outputMode == MidiOutputMode.None || !IsAudibleLocked(channel.ChannelIndex)) return;
        int index = channel.ChannelIndex;
        SendShortMessageLocked(0xb0 | index, 0, channel.BankMsb);
        SendShortMessageLocked(0xb0 | index, 32, channel.BankLsb);
        SendShortMessageLocked(0xc0 | index, channel.Program, 0);
        MidiChannelSnapshot snapshot = channel.Snapshot();
        foreach ((int controller, int value) in snapshot.Controllers)
        {
            if (controller is 0 or 32 or 120 or 121 or 123) continue;
            SendShortMessageLocked(0xb0 | index, controller, value);
        }
        SendShortMessageLocked(0xe0 | index, channel.PitchBend & 0x7f, channel.PitchBend >> 7 & 0x7f);
        if (channel.ChannelPressure > 0)
            SendShortMessageLocked(0xd0 | index, channel.ChannelPressure, 0);
        if (!restoreActiveNotes) return;
        foreach (MidiActiveNoteSnapshot note in channel.GetActiveNotes())
        {
            SendShortMessageLocked(0x90 | index, note.NoteNumber, note.Velocity);
            if (note.SustainHeld)
                SendShortMessageLocked(0x80 | index, note.NoteNumber, 0);
        }
    }

    private void SilenceChannelLocked(int channelIndex)
    {
        SendShortMessageLocked(0xb0 | channelIndex, 120, 0);
        SendShortMessageLocked(0xb0 | channelIndex, 64, 0);
    }

    private void SilenceAllLocked()
    {
        ResetMidiOutputLocked();
        _liveInstrument?.AllSoundOff();
    }

    private void ResetMidiOutputLocked()
    {
        try { _midiOutput?.Reset(); } catch { }
        _outputResetObserver?.Invoke();
    }

    private void SendShortMessageLocked(int status, int data1, int data2)
    {
        int message = (status & 0xff) | ((data1 & 0x7f) << 8) | ((data2 & 0x7f) << 16);
        int deviceMessage = ApplyMasterVolumeToDeviceMessage(message);
        try { _midiOutput?.Send(deviceMessage); } catch (Exception ex) { _statusMessage = $"MIDI出力失敗: {ex.Message}"; }
        _liveInstrument?.Send(MidiEvent.FromRawMessage(message));
        if (_outputMode != MidiOutputMode.None)
            _outputMessageObserver?.Invoke(_outputMode == MidiOutputMode.MidiDevice ? deviceMessage : message);
    }

    private int ApplyMasterVolumeToDeviceMessage(int message)
    {
        int status = message & 0xff;
        int controller = message >> 8 & 0x7f;
        if (_outputMode != MidiOutputMode.MidiDevice || (status & 0xf0) != 0xb0 || controller != 7)
            return message;

        int sourceVolume = message >> 16 & 0x7f;
        int scaledVolume = Math.Clamp(
            (int)Math.Round(sourceVolume * _masterVolumePercent / 100d, MidpointRounding.AwayFromZero),
            0,
            127);
        return (message & ~(0x7f << 16)) | (scaledVolume << 16);
    }

    private void SendCurrentChannelVolumesLocked()
    {
        foreach (MidiChannelState channel in _state.Channels)
            SendChannelVolumeLocked(channel.ChannelIndex, channel.GetController(7));
    }

    private void SendChannelVolumeLocked(int channelIndex, int sourceVolume)
        => SendShortMessageLocked(0xb0 | channelIndex, 7, sourceVolume);

    private static bool IsInstrumentReset(byte[] payload)
    {
        int offset = payload.Length > 0 && payload[0] is 0xf0 or 0xf7 ? 1 : 0;
        int length = payload.Length - offset;
        if (length > 0 && payload[offset + length - 1] == 0xf7) length--;
        if (length >= 4
            && payload[offset] == 0x7e
            && payload[offset + 1] == 0x7f
            && payload[offset + 2] == 0x09
            && payload[offset + 3] is 0x01 or 0x03)
            return true;

        ReadOnlySpan<byte> gsReset = [0x41, 0x10, 0x42, 0x12, 0x40, 0x00, 0x7f, 0x00, 0x41];
        return length >= gsReset.Length && payload.AsSpan(offset, gsReset.Length).SequenceEqual(gsReset);
    }

    private bool IsAudibleLocked(int channelIndex)
    {
        return MidiChannelOutputPolicy.IsAudible(_state.Channels, channelIndex);
    }

    private void DisposeOutputLocked()
    {
        bool wasSoftwareOutput = UsesSoftwareOutputLocked();
        ResetMidiOutputLocked();
        _midiOutput?.Dispose();
        _midiOutput = null;
        if (wasSoftwareOutput) _audioOutputCoordinator?.Stop(_mediaGeneration);
        _liveInstrument = null;
        _sampler = null;
        _sfzSampler = null;
        _soundFont = null;
        _soundFontPath = null;
        _soundFontContentSha256 = null;
        _softwareOutputGain = 1f;
        _outputMode = MidiOutputMode.None;
        _outputDescription = "音源未選択";
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

    private bool UsesSoftwareOutputLocked()
        => _outputMode is MidiOutputMode.SoundFont or MidiOutputMode.Sfz;
}

internal static class MidiChannelOutputPolicy
{
    public static bool IsAudible(IReadOnlyList<MidiChannelState> channels, int channelIndex)
    {
        if (channelIndex is < 0 or >= 16 || channelIndex >= channels.Count) return false;
        MidiChannelState channel = channels[channelIndex];
        if (channel.IsMuted) return false;
        bool anySolo = channels.Any(item => item.IsSolo);
        return !anySolo || channel.IsSolo;
    }
}
