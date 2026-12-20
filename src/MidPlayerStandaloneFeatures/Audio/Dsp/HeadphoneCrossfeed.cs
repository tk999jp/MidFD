namespace MidFD.StandaloneAudio.Dsp;

internal sealed class HeadphoneCrossfeed
{
    private float _leftLowPass;
    private float _rightLowPass;

    public void Process(
        Span<float> interleavedSamples,
        int channels,
        int sampleRate,
        HeadphoneCrossfeedSettings settings)
    {
        if (!settings.Enabled || channels < 2 || interleavedSamples.IsEmpty)
        {
            if (!settings.Enabled) Reset();
            return;
        }
        float amount = Math.Clamp(settings.Amount, 0f, 0.5f);
        if (amount <= 0f)
        {
            Reset();
            return;
        }

        double cutoff = Math.Clamp(settings.CutoffHz, 50d, 2000d);
        float pole = (float)Math.Exp(-2d * Math.PI * cutoff / sampleRate);
        for (int index = 0; index < interleavedSamples.Length; index += channels)
        {
            float left = interleavedSamples[index];
            float right = interleavedSamples[index + 1];
            _leftLowPass = ClampState(pole * _leftLowPass + (1f - pole) * left);
            _rightLowPass = ClampState(pole * _rightLowPass + (1f - pole) * right);
            float outputLeft = left + amount * (_rightLowPass - left);
            float outputRight = right + amount * (_leftLowPass - right);
            interleavedSamples[index] = float.IsFinite(outputLeft) ? outputLeft : 0f;
            interleavedSamples[index + 1] = float.IsFinite(outputRight) ? outputRight : 0f;
        }
    }

    public void Reset()
    {
        _leftLowPass = 0f;
        _rightLowPass = 0f;
    }

    private static float ClampState(float value)
        => float.IsFinite(value) ? Math.Clamp(value, -32f, 32f) : 0f;
}
