using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using MidFD.Localization;

namespace MidFD.StandaloneAudio;

internal sealed record StandaloneAudioSnapshot(
    string Path,
    double PositionSeconds,
    double DurationSeconds,
    bool IsPlaying,
    bool IsPaused,
    string Status);

internal sealed class StandaloneAudioPlaybackSession : IDisposable
{
    private readonly AudioOutputCoordinator _output;
    private AudioFileReader? _reader;
    private long _generation;
    private bool _isPlaying;
    private bool _isPaused;
    private bool _disposed;
    private string _path = string.Empty;
    private string _status = AppLocalization.Current.Get("player.status.openAudioFilePrompt");
    private double _segmentStartSeconds;
    private double? _segmentEndSeconds;
    private AudioMetadata? _metadata;
    private ReplayGainMode _replayGainMode;

    public event Action<long>? PlaybackEnded;
    public event Action<string>? PlaybackFailed;

    public StandaloneAudioPlaybackSession(AudioOutputCoordinator output)
    {
        _output = output ?? throw new ArgumentNullException(nameof(output));
        _output.PlaybackEnded += HandleOutputEnded;
        _output.OutputFailed += HandleOutputFailed;
    }

    public void Load(string path, long generation, double? segmentStartSeconds = null, double? segmentEndSeconds = null)
    {
        ThrowIfDisposed();
        AudioFileReader candidate = AudioDecoderFactory.Open(path);
        AudioFileReader? previous = _reader;
        if (previous is not null) _output.Stop(_generation);
        _reader = candidate;
        _generation = generation;
        _path = candidate.FileName;
        _metadata = AudioMetadataReader.Read(_path);
        _segmentStartSeconds = Math.Clamp(segmentStartSeconds ?? 0, 0, candidate.TotalTime.TotalSeconds);
        _segmentEndSeconds = segmentEndSeconds is double end
            ? Math.Clamp(end, _segmentStartSeconds, candidate.TotalTime.TotalSeconds)
            : null;
        candidate.CurrentTime = TimeSpan.FromSeconds(_segmentStartSeconds);
        _isPlaying = false;
        _isPaused = false;
        _status = AppLocalization.Current.Format("player.status.audioReady", Path.GetFileName(_path));
        previous?.Dispose();
        _output.ResetDsp();
    }

    public bool Play()
    {
        ThrowIfDisposed();
        if (_reader is null) return false;
        if (_reader.CurrentTime.TotalSeconds >= SegmentEndSeconds)
            _reader.CurrentTime = TimeSpan.FromSeconds(_segmentStartSeconds);

        try
        {
            _output.Attach(CreateOutputProvider(), _generation, CurrentReplayGainLinearGain());
            _isPlaying = true;
            _isPaused = false;
            _status = AppLocalization.Current.Get("player.status.playing");
            return true;
        }
        catch (Exception ex)
        {
            _isPlaying = false;
            _isPaused = false;
            _status = AppLocalization.Current.Format("player.status.playbackStartFailed", ex.Message);
            PlaybackFailed?.Invoke(_status);
            return false;
        }
    }

    public void Pause()
    {
        ThrowIfDisposed();
        if (!_isPlaying) return;
        _output.Pause();
        _isPlaying = false;
        _isPaused = true;
        _status = AppLocalization.Current.Get("player.status.paused");
    }

    public void Stop()
    {
        ThrowIfDisposed();
        _output.Pause();
        if (_reader is not null) _reader.CurrentTime = TimeSpan.FromSeconds(_segmentStartSeconds);
        _isPlaying = false;
        _isPaused = false;
        _status = AppLocalization.Current.Get("player.status.stopped");
        _output.ResetDsp();
    }

    public void Seek(double positionSeconds)
    {
        ThrowIfDisposed();
        if (_reader is null) return;
        double clamped = Math.Clamp(positionSeconds, 0, DurationSeconds);
        _reader.CurrentTime = TimeSpan.FromSeconds(_segmentStartSeconds + clamped);
        _output.ResetDsp();
        if (_isPlaying) _output.Attach(CreateOutputProvider(), _generation, CurrentReplayGainLinearGain());
        if (_isPlaying) _status = AppLocalization.Current.Get("player.status.playing");
    }

    public void SetReplayGainMode(ReplayGainMode mode)
    {
        ThrowIfDisposed();
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        _replayGainMode = mode;
        if (_isPlaying && _reader is not null)
            _output.SetSourceGain(_generation, CurrentReplayGainLinearGain());
    }

    public ReplayGainMode CurrentReplayGainMode => _replayGainMode;
    public ReplayGainPlan CurrentReplayGainPlan => _metadata is null
        ? ReplayGainProcessor.Calculate(_replayGainMode, ReplayGainMetadata.Empty)
        : ReplayGainProcessor.Calculate(_replayGainMode, _metadata.ReplayGain);

    public double PositionSeconds => _reader is null ? 0
        : Math.Clamp(_reader.CurrentTime.TotalSeconds - _segmentStartSeconds, 0, DurationSeconds);
    public double DurationSeconds => _reader is null ? 0
        : Math.Max(0, SegmentEndSeconds - _segmentStartSeconds);
    public bool IsPlaying => _isPlaying;
    public bool IsPaused => _isPaused;
    public long Generation => _generation;
    public AudioMetadata? Metadata => _metadata;

    public StandaloneAudioSnapshot Snapshot()
        => new(_path, PositionSeconds, DurationSeconds, _isPlaying, _isPaused, _status);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _output.PlaybackEnded -= HandleOutputEnded;
        _output.OutputFailed -= HandleOutputFailed;
        _output.Stop(_generation);
        _reader?.Dispose();
        _reader = null;
        _metadata = null;
    }

    private void HandleOutputEnded(long generation)
    {
        if (_disposed || generation != _generation) return;
        _isPlaying = false;
        _isPaused = false;
        _status = AppLocalization.Current.Get("player.status.playbackEnded");
        _output.Pause();
        PlaybackEnded?.Invoke(generation);
    }

    private void HandleOutputFailed(string message)
    {
        if (_disposed) return;
        _isPlaying = false;
        _status = message;
        PlaybackFailed?.Invoke(message);
    }

    private double SegmentEndSeconds => Math.Clamp(_segmentEndSeconds ?? _reader?.TotalTime.TotalSeconds ?? 0,
        _segmentStartSeconds, _reader?.TotalTime.TotalSeconds ?? 0);

    private IWaveProvider CreateOutputProvider()
    {
        AudioFileReader reader = _reader ?? throw new InvalidOperationException(AppLocalization.Current.Get("player.error.audioDecoderNotOpen"));
        if (_segmentEndSeconds is not double end) return reader;
        var bounded = new CueBoundedSampleProvider(reader, end);
        return new SampleToWaveProvider(bounded);
    }

    private float CurrentReplayGainLinearGain()
        => (float)CurrentReplayGainPlan.LinearGain;

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}

internal sealed class CueBoundedSampleProvider : ISampleProvider
{
    private readonly AudioFileReader _reader;
    private readonly double _endSeconds;

    public CueBoundedSampleProvider(AudioFileReader reader, double endSeconds)
    {
        _reader = reader;
        _endSeconds = Math.Clamp(endSeconds, 0, reader.TotalTime.TotalSeconds);
    }

    public WaveFormat WaveFormat => _reader.WaveFormat;

    public int Read(Span<float> buffer)
    {
        double remainingSeconds = _endSeconds - _reader.CurrentTime.TotalSeconds;
        if (remainingSeconds <= 0) return 0;
        long remainingFrames = (long)Math.Floor(remainingSeconds * WaveFormat.SampleRate);
        int maxSamples = (int)Math.Min(buffer.Length, Math.Min(int.MaxValue, remainingFrames * WaveFormat.Channels));
        if (maxSamples <= 0) return 0;
        return _reader.Read(buffer[..maxSamples]);
    }
}
