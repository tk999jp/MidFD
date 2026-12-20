namespace MidFD.StandaloneAudio.Dsp;

internal sealed class SamplePeakLimiter
{
    private float[] _gains = Array.Empty<float>();

    public void Process(
        Span<float> interleavedSamples,
        int channels,
        int sampleRate,
        SamplePeakLimiterSettings settings)
    {
        if (!settings.Enabled || interleavedSamples.IsEmpty)
        {
            if (!settings.Enabled) Reset();
            return;
        }
        EnsureChannels(channels);

        double releaseSeconds = Math.Clamp(settings.ReleaseMs, 1d, 2000d) / 1000d;
        float releaseStep = (float)(1d - Math.Exp(-1d / (releaseSeconds * sampleRate)));
        float ceiling = Math.Clamp(settings.Ceiling, 0.1f, 1f);
        for (int index = 0; index < interleavedSamples.Length; index += channels)
        {
            for (int channel = 0; channel < channels; channel++)
            {
                int sampleIndex = index + channel;
                float input = interleavedSamples[sampleIndex];
                float peak = Math.Abs(input);
                float gain = _gains[channel];
                if (peak > ceiling)
                {
                    gain = ceiling / peak;
                }
                else
                {
                    gain += (1f - gain) * releaseStep;
                }

                gain = float.IsFinite(gain) ? Math.Clamp(gain, 0f, 1f) : 0f;
                _gains[channel] = gain;
                float output = input * gain;
                interleavedSamples[sampleIndex] = float.IsFinite(output) ? output : 0f;
            }
        }
    }

    public void Reset()
    {
        Array.Clear(_gains);
        Array.Fill(_gains, 1f);
    }

    private void EnsureChannels(int channels)
    {
        if (_gains.Length == channels) return;
        _gains = new float[channels];
        Array.Fill(_gains, 1f);
    }
}
