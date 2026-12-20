using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using MidFD.StandaloneAudio.Dsp;
using MidFD.Localization;

namespace MidFD.StandaloneAudio;

internal sealed record StandaloneAudioOutputDevice(string Id, string Name);

/// <summary>Owns the one WASAPI render stream shared by standalone audio and software MIDI.</summary>
internal sealed class AudioOutputCoordinator : IDisposable
{
    private readonly object _gate = new();
    private readonly DspPipeline _dsp = new();
    private readonly AudioSpectrumCapture _spectrumCapture = new();
    private WasapiPlayer? _player;
    private MMDevice? _activeDevice;
    private MMDeviceEnumerator? _enumerator;
    private string? _deviceId;
    private bool _exclusive;
    private int _latencyMilliseconds = 100;
    private int _volumePercent = 80;
    private bool _muted;
    private long _generation;
    private bool _disposed;
    private IWaveProvider? _provider;
    private float _sourceGain = 1f;
    private OutputGainSnapshot _gainSnapshot = new(0, 80, false, 1f);

    public event Action<long>? PlaybackEnded;
    public event Action<string>? OutputFailed;
    public DspPipeline Dsp => _dsp;
    internal AudioSpectrumCapture SpectrumCapture => _spectrumCapture;
    public int VolumePercent { get { lock (_gate) return _volumePercent; } }
    public bool IsMuted { get { lock (_gate) return _muted; } }
    public string? ConfiguredDeviceId { get { lock (_gate) return _deviceId; } }
    public bool ExclusiveMode { get { lock (_gate) return _exclusive; } }
    public int LatencyMilliseconds { get { lock (_gate) return _latencyMilliseconds; } }
    internal bool HasActivePcmProvider { get { lock (_gate) return _provider is not null; } }

    public IReadOnlyList<StandaloneAudioOutputDevice> EnumerateDevices()
    {
        ThrowIfDisposed();
        using var enumerator = new MMDeviceEnumerator();
        return enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
            .Select(device => new StandaloneAudioOutputDevice(device.ID, device.FriendlyName))
            .ToArray();
    }

    /// <summary>Configuration applies on the next attached provider; it never reports a failed live switch as success.</summary>
    public void ConfigureOutput(string? deviceId, bool exclusive, int latencyMilliseconds)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            _deviceId = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId;
            _exclusive = exclusive;
            _latencyMilliseconds = Math.Clamp(latencyMilliseconds, 20, 500);
        }
    }

    public void SetVolume(int volumePercent)
    {
        lock (_gate)
        {
            _volumePercent = Math.Clamp(volumePercent, 0, 100);
            PublishGainSnapshotLocked();
        }
    }

    public void SetMuted(bool muted)
    {
        lock (_gate)
        {
            _muted = muted;
            PublishGainSnapshotLocked();
        }
    }

    public bool SetSourceGain(long expectedGeneration, float sourceGain)
    {
        if (!float.IsFinite(sourceGain) || sourceGain < 0) throw new ArgumentOutOfRangeException(nameof(sourceGain));
        lock (_gate)
        {
            if (_disposed || expectedGeneration != _generation || _provider is null) return false;
            _sourceGain = sourceGain;
            PublishGainSnapshotLocked();
            return true;
        }
    }

    public void Attach(IWaveProvider provider, long generation, float sourceGain = 1f)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (!float.IsFinite(sourceGain) || sourceGain < 0) throw new ArgumentOutOfRangeException(nameof(sourceGain));

        lock (_gate)
        {
            ThrowIfDisposed();
            StopPlayerLocked();
            try
            {
                _generation = generation;
                _provider = provider;
                _sourceGain = sourceGain;
                _spectrumCapture.Reset(generation, provider.WaveFormat.SampleRate);
                PublishGainSnapshotLocked();
                var sampleProvider = new WaveToSampleProvider(provider);
                var volumeDsp = new VolumeDspSampleProvider(sampleProvider, this, generation);
                IWaveProvider floatProvider = new SampleToWaveProvider(volumeDsp);

                WasapiPlayerBuilder builder = new WasapiPlayerBuilder()
                    .WithLatency(_latencyMilliseconds);
                MMDevice? selectedDevice = null;
                if (_deviceId is not null)
                {
                    _enumerator ??= new MMDeviceEnumerator();
                    selectedDevice = _enumerator.GetDevice(_deviceId);
                    builder.WithDevice(selectedDevice);
                }
                if (_exclusive) builder.WithExclusiveMode();
                else builder.WithSharedMode();

                WasapiPlayer player = builder.Build();
                try { player.Init(floatProvider); }
                catch
                {
                    player.Dispose();
                    selectedDevice?.Dispose();
                    throw;
                }
                _activeDevice?.Dispose();
                _activeDevice = selectedDevice;
                _player = player;
                _dsp.Reset();
                player.Play();
            }
            catch (Exception ex)
            {
                StopPlayerLocked();
                _provider = null;
                _spectrumCapture.Reset(_generation);
                PublishGainSnapshotLocked();
                OutputFailed?.Invoke(AppLocalization.Current.Format("player.status.wasapiOutputStartFailed", ex.Message));
                throw;
            }
        }
    }

    public void Resume()
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            if (_player is null && _provider is not null)
            {
                Attach(_provider, _generation, _sourceGain);
                return;
            }
            _player?.Play();
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _player?.Pause();
            _spectrumCapture.Reset(_generation);
        }
    }

    public void Stop(long? expectedGeneration = null)
    {
        lock (_gate)
        {
            if (_disposed || (expectedGeneration.HasValue && expectedGeneration.Value != _generation)) return;
            StopPlayerLocked();
            _provider = null;
            _spectrumCapture.Reset(_generation);
            PublishGainSnapshotLocked();
            _dsp.Reset();
        }
    }

    public void ResetDsp() => _dsp.Reset();

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            StopPlayerLocked();
            _provider = null;
            _spectrumCapture.Reset(_generation);
            PublishGainSnapshotLocked();
            _enumerator?.Dispose();
            _enumerator = null;
        }
    }

    private void StopPlayerLocked()
    {
        try { _player?.Stop(); } catch { }
        _player?.Dispose();
        _player = null;
        _activeDevice?.Dispose();
        _activeDevice = null;
    }

    private float GetGain(long generation)
    {
        OutputGainSnapshot snapshot = Volatile.Read(ref _gainSnapshot);
        if (snapshot.Generation != generation || snapshot.Muted) return 0f;
        return snapshot.SourceGain * snapshot.VolumePercent / 100f;
    }

    private void PublishGainSnapshotLocked()
        => Volatile.Write(ref _gainSnapshot, new OutputGainSnapshot(_generation, _volumePercent, _muted, _sourceGain));

    private void QueueNaturalEnd(long generation)
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            lock (_gate)
            {
                if (_disposed || generation != _generation) return;
            }
            PlaybackEnded?.Invoke(generation);
        });
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private sealed record OutputGainSnapshot(long Generation, int VolumePercent, bool Muted, float SourceGain);

    private sealed class VolumeDspSampleProvider : ISampleProvider
    {
        private readonly ISampleProvider _source;
        private readonly AudioOutputCoordinator _owner;
        private readonly long _generation;
        private int _ended;

        public VolumeDspSampleProvider(ISampleProvider source, AudioOutputCoordinator owner, long generation)
        {
            _source = source;
            _owner = owner;
            _generation = generation;
        }

        public WaveFormat WaveFormat => _source.WaveFormat;

        public int Read(Span<float> buffer)
        {
            int read = _source.Read(buffer);
            if (read <= 0)
            {
                if (Interlocked.Exchange(ref _ended, 1) == 0) _owner.QueueNaturalEnd(_generation);
                return 0;
            }

            float gain = _owner.GetGain(_generation);
            for (int index = 0; index < read; index++)
                buffer[index] *= gain;
            int completeLength = read - (read % WaveFormat.Channels);
            if (completeLength > 0)
                _owner._dsp.Process(buffer[..completeLength], WaveFormat.Channels, WaveFormat.SampleRate);
            for (int index = completeLength; index < read; index++)
                buffer[index] = float.IsFinite(buffer[index]) ? Math.Clamp(buffer[index], -1f, 1f) : 0f;
            if (completeLength > 0)
                _owner._spectrumCapture.Publish(buffer[..completeLength], WaveFormat.Channels, WaveFormat.SampleRate, _generation);
            return read;
        }
    }
}
