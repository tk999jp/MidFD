namespace MidFD.StandaloneAudio.Dsp;

internal sealed class DynamicsCompressor
{
    private const float MinimumEnvelope = 1e-8f;
    private float[] _envelopes = Array.Empty<float>();

    public void Process(
        Span<float> interleavedSamples,
        int channels,
        int sampleRate,
        DynamicsCompressorSettings settings)
    {
        if (!settings.Enabled || interleavedSamples.IsEmpty)
        {
            if (!settings.Enabled) Reset();
            return;
        }
        EnsureChannels(channels);

        float attack = TimeCoefficient(settings.AttackMs, sampleRate);
        float release = TimeCoefficient(settings.ReleaseMs, sampleRate);
        float makeup = DecibelsToGain(settings.MakeupGainDb);
        for (int index = 0; index < interleavedSamples.Length; index += channels)
        {
            for (int channel = 0; channel < channels; channel++)
            {
                int sampleIndex = index + channel;
                float input = interleavedSamples[sampleIndex];
                float level = Math.Abs(input);
                float envelope = _envelopes[channel];
                float coefficient = level > envelope ? attack : release;
                envelope = coefficient * envelope + (1f - coefficient) * level;
                _envelopes[channel] = float.IsFinite(envelope) ? Math.Clamp(envelope, 0f, 32f) : 0f;

                float levelDb = 20f * MathF.Log10(Math.Max(_envelopes[channel], MinimumEnvelope));
                float overThreshold = levelDb - settings.ThresholdDb;
                float gainDb = overThreshold > 0f
                    ? -overThreshold * (1f - 1f / settings.Ratio)
                    : 0f;
                float output = input * DecibelsToGain(gainDb) * makeup;
                interleavedSamples[sampleIndex] = float.IsFinite(output) ? output : 0f;
            }
        }
    }

    public void Reset() => Array.Clear(_envelopes);

    private void EnsureChannels(int channels)
    {
        if (_envelopes.Length != channels)
            _envelopes = new float[channels];
    }

    private static float TimeCoefficient(float milliseconds, int sampleRate)
    {
        double seconds = Math.Clamp(milliseconds, 0.1d, 3000d) / 1000d;
        double coefficient = Math.Exp(-1d / (seconds * sampleRate));
        return double.IsFinite(coefficient) ? (float)Math.Clamp(coefficient, 0d, 0.999999d) : 0f;
    }

    private static float DecibelsToGain(float decibels)
    {
        double gain = Math.Pow(10d, Math.Clamp(decibels, -60d, 24d) / 20d);
        return double.IsFinite(gain) ? (float)gain : 1f;
    }
}
