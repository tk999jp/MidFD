using System.Collections.ObjectModel;

namespace MidFD.StandaloneAudio.Dsp;

internal sealed record DspPipelineSettings
{
    public DspPipelineSettings() { }
    public bool Bypass { get; init; }
    public ParametricEqualizerSettings Equalizer { get; init; } = new();
    public DynamicsCompressorSettings Compressor { get; init; } = new();
    public SamplePeakLimiterSettings Limiter { get; init; } = new();
    public HeadphoneCrossfeedSettings Crossfeed { get; init; } = new();
    public SchroederReverbSettings Reverb { get; init; } = new();
    public StereoExpanderSettings StereoExpander { get; init; } = new();
    public StereoRoomReflectionsSettings RoomReflections { get; init; } = new();
    public string? SpatialPresetId { get; init; }
    public int SpatialAmountPercent { get; init; } = 100;

    internal DspPipelineSettings CreateSnapshot()
        => this with
        {
            Equalizer = (Equalizer ?? new()).CreateSnapshot(),
            Compressor = (Compressor ?? new()).CreateSnapshot(),
            Limiter = (Limiter ?? new()).CreateSnapshot(),
            Crossfeed = (Crossfeed ?? new()).CreateSnapshot(),
            Reverb = (Reverb ?? new()).CreateSnapshot(),
            StereoExpander = (StereoExpander ?? new()).CreateSnapshot(),
            RoomReflections = (RoomReflections ?? new()).CreateSnapshot(),
            SpatialAmountPercent = Math.Clamp(SpatialAmountPercent, 0, 200),
            SpatialPresetId = string.IsNullOrWhiteSpace(SpatialPresetId) ? null : SpatialPresetId
        };
}

internal sealed record StereoExpanderSettings
{
    public StereoExpanderSettings() { }
    public bool Enabled { get; init; }
    public float Amount { get; init; } = 1.25f;

    internal StereoExpanderSettings CreateSnapshot()
        => this with { Amount = float.IsFinite(Amount) ? Math.Clamp(Amount, 1f, 1.5f) : 1.25f };
}

internal sealed record StereoRoomReflectionsSettings
{
    public StereoRoomReflectionsSettings() { }
    public bool Enabled { get; init; }
    public float LeftToRightDelayMilliseconds { get; init; } = 17f;
    public float RightToLeftDelayMilliseconds { get; init; } = 11f;
    public float Gain { get; init; } = 0.1258925f;

    internal StereoRoomReflectionsSettings CreateSnapshot()
        => this with
        {
            LeftToRightDelayMilliseconds = ClampFinite(LeftToRightDelayMilliseconds, 17f, 1f, 17f),
            RightToLeftDelayMilliseconds = ClampFinite(RightToLeftDelayMilliseconds, 11f, 1f, 17f),
            Gain = ClampFinite(Gain, 0.1258925f, 0f, 0.1258925f)
        };

    private static float ClampFinite(float value, float fallback, float minimum, float maximum)
        => float.IsFinite(value) ? Math.Clamp(value, minimum, maximum) : fallback;
}

internal sealed record ParametricEqualizerSettings
{
    public ParametricEqualizerSettings() { }
    public bool Enabled { get; init; }
    public IReadOnlyList<ParametricEqBand> Bands { get; init; } = Array.Empty<ParametricEqBand>();

    internal ParametricEqualizerSettings CreateSnapshot()
    {
        ParametricEqBand[] bands = (Bands ?? Array.Empty<ParametricEqBand>())
            .Take(16)
            .Where(band => band is not null)
            .Select(band => band.CreateSnapshot())
            .ToArray();
        return this with { Bands = new ReadOnlyCollection<ParametricEqBand>(bands) };
    }
}

internal sealed record ParametricEqBand
{
    public ParametricEqBand() { }
    public bool Enabled { get; init; } = true;
    public float FrequencyHz { get; init; } = 1000f;
    public float GainDb { get; init; }
    public float Q { get; init; } = 0.707f;

    internal ParametricEqBand CreateSnapshot()
        => this with
        {
            FrequencyHz = ClampFinite(FrequencyHz, 1000f, 10f, 20000f),
            GainDb = ClampFinite(GainDb, 0f, -24f, 24f),
            Q = ClampFinite(Q, 0.707f, 0.1f, 10f)
        };

    private static float ClampFinite(float value, float fallback, float minimum, float maximum)
        => float.IsFinite(value) ? Math.Clamp(value, minimum, maximum) : fallback;
}

internal sealed record DynamicsCompressorSettings
{
    public DynamicsCompressorSettings() { }
    public bool Enabled { get; init; }
    public float ThresholdDb { get; init; } = -18f;
    public float Ratio { get; init; } = 3f;
    public float AttackMs { get; init; } = 10f;
    public float ReleaseMs { get; init; } = 120f;
    public float MakeupGainDb { get; init; }

    internal DynamicsCompressorSettings CreateSnapshot()
        => this with
        {
            ThresholdDb = ClampFinite(ThresholdDb, -18f, -60f, 0f),
            Ratio = ClampFinite(Ratio, 3f, 1f, 20f),
            AttackMs = ClampFinite(AttackMs, 10f, 0.1f, 500f),
            ReleaseMs = ClampFinite(ReleaseMs, 120f, 1f, 3000f),
            MakeupGainDb = ClampFinite(MakeupGainDb, 0f, -24f, 24f)
        };

    private static float ClampFinite(float value, float fallback, float minimum, float maximum)
        => float.IsFinite(value) ? Math.Clamp(value, minimum, maximum) : fallback;
}

internal sealed record SamplePeakLimiterSettings
{
    public SamplePeakLimiterSettings() { }
    public bool Enabled { get; init; }
    public float Ceiling { get; init; } = 0.98f;
    public float ReleaseMs { get; init; } = 80f;

    internal SamplePeakLimiterSettings CreateSnapshot()
        => this with
        {
            Ceiling = ClampFinite(Ceiling, 0.98f, 0.1f, 1f),
            ReleaseMs = ClampFinite(ReleaseMs, 80f, 1f, 2000f)
        };

    private static float ClampFinite(float value, float fallback, float minimum, float maximum)
        => float.IsFinite(value) ? Math.Clamp(value, minimum, maximum) : fallback;
}

internal sealed record HeadphoneCrossfeedSettings
{
    public HeadphoneCrossfeedSettings() { }
    public bool Enabled { get; init; }
    public float Amount { get; init; } = 0.15f;
    public float CutoffHz { get; init; } = 700f;

    internal HeadphoneCrossfeedSettings CreateSnapshot()
        => this with
        {
            Amount = ClampFinite(Amount, 0.15f, 0f, 0.5f),
            CutoffHz = ClampFinite(CutoffHz, 700f, 50f, 2000f)
        };

    private static float ClampFinite(float value, float fallback, float minimum, float maximum)
        => float.IsFinite(value) ? Math.Clamp(value, minimum, maximum) : fallback;
}

internal sealed record SchroederReverbSettings
{
    public SchroederReverbSettings() { }
    public bool Enabled { get; init; }
    public float Wet { get; init; } = 0.18f;
    public float RoomSize { get; init; } = 0.65f;
    public float Damping { get; init; } = 0.35f;

    internal SchroederReverbSettings CreateSnapshot()
        => this with
        {
            Wet = ClampFinite(Wet, 0.18f, 0f, 0.75f),
            RoomSize = ClampFinite(RoomSize, 0.65f, 0f, 1f),
            Damping = ClampFinite(Damping, 0.35f, 0f, 0.95f)
        };

    private static float ClampFinite(float value, float fallback, float minimum, float maximum)
        => float.IsFinite(value) ? Math.Clamp(value, minimum, maximum) : fallback;
}

/// <summary>
/// Single-consumer float DSP chain. Parameter snapshots and reset requests may be
/// published from another thread; sample state is owned by the processing thread.
/// </summary>
internal sealed class DspPipeline
{
    private const int MaximumChannels = 32;
    private const int MinimumSampleRate = 8000;
    private const int MaximumSampleRate = 384000;
    private const float OutputCeiling = 1f;

    private DspPipelineSettings _settings = new();
    private DspPipelineSettings? _previewSettings;
    private readonly ParametricEqualizer _equalizer = new();
    private readonly DynamicsCompressor _compressor = new();
    private readonly SamplePeakLimiter _limiter = new();
    private readonly HeadphoneCrossfeed _crossfeed = new();
    private readonly SchroederReverb _reverb = new();
    private readonly StereoRoomReflections _roomReflections = new();
    private int _resetGeneration;
    private int _appliedResetGeneration;
    private int _sampleRate;
    private int _channels;
    private bool _wasBypassed;

    public DspPipelineSettings Settings => Volatile.Read(ref _settings);

    public void SetSettings(DspPipelineSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Volatile.Write(ref _settings, settings.CreateSnapshot());
    }

    public void SetPreviewSettings(DspPipelineSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Volatile.Write(ref _previewSettings, settings.CreateSnapshot());
    }

    public void ClearPreviewSettings() => Volatile.Write(ref _previewSettings, null);

    /// <summary>Requests a state reset on the next non-bypassed audio block.</summary>
    public void Reset() => Interlocked.Increment(ref _resetGeneration);

    public void Process(Span<float> interleavedSamples, int channels, int sampleRate)
    {
        if (channels is < 1 or > MaximumChannels)
            throw new ArgumentOutOfRangeException(nameof(channels));
        if (sampleRate is < MinimumSampleRate or > MaximumSampleRate)
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        if (interleavedSamples.Length % channels != 0)
            throw new ArgumentException("Sample count must contain complete interleaved frames.", nameof(interleavedSamples));

        DspPipelineSettings settings = Volatile.Read(ref _previewSettings) ?? Volatile.Read(ref _settings);
        if (settings.Bypass)
        {
            _wasBypassed = true;
            return;
        }
        if (interleavedSamples.IsEmpty)
            return;

        int resetGeneration = Volatile.Read(ref _resetGeneration);
        if (_wasBypassed || resetGeneration != _appliedResetGeneration || sampleRate != _sampleRate || channels != _channels)
        {
            _equalizer.Reset();
            _compressor.Reset();
            _limiter.Reset();
            _crossfeed.Reset();
            _reverb.Reset();
            _roomReflections.Reset();
            _sampleRate = sampleRate;
            _channels = channels;
            _appliedResetGeneration = resetGeneration;
            _wasBypassed = false;
        }

        SanitizeInputs(interleavedSamples);
        _equalizer.Process(interleavedSamples, channels, sampleRate, settings.Equalizer);
        StereoExpander.Process(interleavedSamples, channels, settings.StereoExpander, settings.SpatialAmountPercent);
        _roomReflections.Process(interleavedSamples, channels, sampleRate, settings.RoomReflections, settings.SpatialAmountPercent);
        _crossfeed.Process(interleavedSamples, channels, sampleRate, settings.Crossfeed);
        _reverb.Process(interleavedSamples, channels, sampleRate, settings.Reverb, settings.SpatialAmountPercent / 100f);
        _compressor.Process(interleavedSamples, channels, sampleRate, settings.Compressor);
        _limiter.Process(interleavedSamples, channels, sampleRate, settings.Limiter);
        SanitizeAndLimitOutputs(interleavedSamples);
    }

    private static void SanitizeInputs(Span<float> samples)
    {
        for (int index = 0; index < samples.Length; index++)
        {
            if (!float.IsFinite(samples[index]))
                samples[index] = 0f;
        }
    }

    private static void SanitizeAndLimitOutputs(Span<float> samples)
    {
        for (int index = 0; index < samples.Length; index++)
        {
            float sample = samples[index];
            samples[index] = float.IsFinite(sample)
                ? Math.Clamp(sample, -OutputCeiling, OutputCeiling)
                : 0f;
        }
    }
}

internal static class StereoExpander
{
    internal static void Process(Span<float> samples, int channels, StereoExpanderSettings settings, int amountPercent = 100)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!settings.Enabled || channels != 2) return;
        float master = Math.Clamp(amountPercent, 0, 200) / 100f;
        float amount = 1f + ((Math.Clamp(float.IsFinite(settings.Amount) ? settings.Amount : 1f, 1f, 1.5f) - 1f) * master);
        for (int index = 0; index + 1 < samples.Length; index += 2)
        {
            float left = samples[index];
            float right = samples[index + 1];
            float center = (left + right) * 0.5f;
            float side = (left - right) * 0.5f * amount;
            samples[index] = center + side;
            samples[index + 1] = center - side;
        }
    }
}

internal sealed class StereoRoomReflections
{
    private const int MaximumDelayFrames = 6530;
    private readonly float[] _leftToRight = new float[MaximumDelayFrames];
    private readonly float[] _rightToLeft = new float[MaximumDelayFrames];
    private int _writeIndex;

    internal void Process(Span<float> samples, int channels, int sampleRate,
        StereoRoomReflectionsSettings settings, int amountPercent)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (channels != 2 || sampleRate <= 0) return;
        float gain = settings.Enabled ? settings.Gain * (Math.Clamp(amountPercent, 0, 200) / 100f) : 0f;
        int leftToRightDelay = Math.Clamp((int)Math.Round(settings.LeftToRightDelayMilliseconds * sampleRate / 1000f), 1, MaximumDelayFrames - 1);
        int rightToLeftDelay = Math.Clamp((int)Math.Round(settings.RightToLeftDelayMilliseconds * sampleRate / 1000f), 1, MaximumDelayFrames - 1);

        for (int offset = 0; offset + 1 < samples.Length; offset += 2)
        {
            float left = samples[offset];
            float right = samples[offset + 1];
            int leftRead = (_writeIndex - leftToRightDelay + MaximumDelayFrames) % MaximumDelayFrames;
            int rightRead = (_writeIndex - rightToLeftDelay + MaximumDelayFrames) % MaximumDelayFrames;
            samples[offset] = left + (_rightToLeft[rightRead] * gain);
            samples[offset + 1] = right + (_leftToRight[leftRead] * gain);
            _leftToRight[_writeIndex] = left;
            _rightToLeft[_writeIndex] = right;
            if (++_writeIndex == MaximumDelayFrames) _writeIndex = 0;
        }
    }

    internal void Reset()
    {
        Array.Clear(_leftToRight);
        Array.Clear(_rightToLeft);
        _writeIndex = 0;
    }
}
