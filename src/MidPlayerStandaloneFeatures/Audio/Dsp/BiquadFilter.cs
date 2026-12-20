namespace MidFD.StandaloneAudio.Dsp;

internal sealed record BiquadCoefficients(float B0, float B1, float B2, float A1, float A2)
{
    public static BiquadCoefficients Identity { get; } = new(1f, 0f, 0f, 0f, 0f);

    public static BiquadCoefficients CreatePeaking(float frequencyHz, float gainDb, float q, int sampleRate)
    {
        if (sampleRate <= 0 || !float.IsFinite(frequencyHz) || !float.IsFinite(gainDb) || !float.IsFinite(q))
            return Identity;

        double frequency = Math.Clamp(frequencyHz, 10d, sampleRate * 0.45d);
        double gain = Math.Clamp(gainDb, -24d, 24d);
        double quality = Math.Clamp(q, 0.1d, 10d);
        double omega = 2d * Math.PI * frequency / sampleRate;
        double alpha = Math.Sin(omega) / (2d * quality);
        double amplitude = Math.Pow(10d, gain / 40d);
        double cosine = Math.Cos(omega);
        double a0 = 1d + alpha / amplitude;
        if (!double.IsFinite(a0) || Math.Abs(a0) < 1e-12d)
            return Identity;

        var coefficients = new BiquadCoefficients(
            (float)((1d + alpha * amplitude) / a0),
            (float)(-2d * cosine / a0),
            (float)((1d - alpha * amplitude) / a0),
            (float)(-2d * cosine / a0),
            (float)((1d - alpha / amplitude) / a0));
        return coefficients.IsFinite ? coefficients : Identity;
    }

    internal bool IsFinite
        => float.IsFinite(B0) && float.IsFinite(B1) && float.IsFinite(B2)
            && float.IsFinite(A1) && float.IsFinite(A2);
}

/// <summary>Transposed direct-form II biquad with atomically replaceable coefficients.</summary>
internal sealed class BiquadFilter
{
    private const float StateLimit = 32f;
    private BiquadCoefficients _coefficients = BiquadCoefficients.Identity;
    private float[] _state1 = Array.Empty<float>();
    private float[] _state2 = Array.Empty<float>();

    public BiquadFilter() { }

    public BiquadFilter(BiquadCoefficients coefficients)
        => SetCoefficients(coefficients);

    public void SetCoefficients(BiquadCoefficients coefficients)
    {
        ArgumentNullException.ThrowIfNull(coefficients);
        Volatile.Write(ref _coefficients, coefficients.IsFinite ? coefficients : BiquadCoefficients.Identity);
    }

    public void Process(Span<float> interleavedSamples, int channels)
    {
        if (channels <= 0 || interleavedSamples.Length % channels != 0)
            throw new ArgumentOutOfRangeException(nameof(channels));
        EnsureChannels(channels);
        BiquadCoefficients coefficients = Volatile.Read(ref _coefficients);
        for (int index = 0; index < interleavedSamples.Length; index += channels)
        {
            for (int channel = 0; channel < channels; channel++)
            {
                int sampleIndex = index + channel;
                float input = interleavedSamples[sampleIndex];
                float output = coefficients.B0 * input + _state1[channel];
                if (!float.IsFinite(output))
                {
                    _state1[channel] = 0f;
                    _state2[channel] = 0f;
                    interleavedSamples[sampleIndex] = 0f;
                    continue;
                }

                float nextState1 = coefficients.B1 * input - coefficients.A1 * output + _state2[channel];
                float nextState2 = coefficients.B2 * input - coefficients.A2 * output;
                _state1[channel] = ClampState(nextState1);
                _state2[channel] = ClampState(nextState2);
                interleavedSamples[sampleIndex] = output;
            }
        }
    }

    public void Reset()
    {
        Array.Clear(_state1);
        Array.Clear(_state2);
    }

    private void EnsureChannels(int channels)
    {
        if (_state1.Length == channels) return;
        _state1 = new float[channels];
        _state2 = new float[channels];
    }

    private static float ClampState(float state)
        => float.IsFinite(state) ? Math.Clamp(state, -StateLimit, StateLimit) : 0f;
}
