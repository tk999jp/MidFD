namespace MidFD.StandaloneAudio.Dsp;

internal sealed class SchroederReverb
{
    private static readonly double[] CombDelayMilliseconds = [29.7d, 37.1d, 41.1d, 43.7d];
    private static readonly double[] AllPassDelayMilliseconds = [5.0d, 1.7d];
    private ChannelState[] _states = Array.Empty<ChannelState>();
    private int _sampleRate;
    private bool _wasEnabled;

    public void Process(
        Span<float> interleavedSamples,
        int channels,
        int sampleRate,
        SchroederReverbSettings settings,
        float amountScale = 1f)
    {
        float intensity = Math.Clamp(amountScale, 0f, 2f);
        if (!settings.Enabled || settings.Wet * intensity <= 0f || interleavedSamples.IsEmpty)
        {
            if (_wasEnabled)
                Reset();
            return;
        }

        EnsureState(channels, sampleRate);
        _wasEnabled = true;
        float wet = Math.Clamp(settings.Wet * intensity, 0f, 0.75f);
        float feedback = 0.2f + Math.Clamp(settings.RoomSize, 0f, 1f) * 0.72f;
        float damping = Math.Clamp(settings.Damping, 0f, 0.95f);

        for (int index = 0; index < interleavedSamples.Length; index += channels)
        {
            for (int channel = 0; channel < channels; channel++)
            {
                int sampleIndex = index + channel;
                float dry = interleavedSamples[sampleIndex];
                float reverberated = _states[channel].Process(dry, feedback, damping);
                float output = dry * (1f - wet) + reverberated * wet;
                interleavedSamples[sampleIndex] = float.IsFinite(output) ? output : 0f;
            }
        }
    }

    public void Reset()
    {
        foreach (ChannelState state in _states)
            state.Reset();
        _wasEnabled = false;
    }

    private void EnsureState(int channels, int sampleRate)
    {
        if (_states.Length == channels && _sampleRate == sampleRate) return;

        _sampleRate = sampleRate;
        _states = Enumerable.Range(0, channels)
            .Select(channel => new ChannelState(
                CombDelayMilliseconds.Select((delay, index) => CreateDelayLength(delay, sampleRate, channel, index)).ToArray(),
                AllPassDelayMilliseconds.Select((delay, index) => CreateDelayLength(delay, sampleRate, channel, index + 4)).ToArray()))
            .ToArray();
    }

    private static int CreateDelayLength(double milliseconds, int sampleRate, int channel, int offset)
    {
        int baseLength = (int)Math.Round(milliseconds * sampleRate / 1000d);
        return Math.Clamp(baseLength + channel * (11 + offset * 2), 1, 65536);
    }

    private sealed class ChannelState(int[] combLengths, int[] allPassLengths)
    {
        private readonly CombFilter[] _combs = combLengths.Select(length => new CombFilter(length)).ToArray();
        private readonly AllPassFilter[] _allPasses = allPassLengths.Select(length => new AllPassFilter(length)).ToArray();

        public float Process(float input, float feedback, float damping)
        {
            float sum = 0f;
            foreach (CombFilter comb in _combs)
                sum += comb.Process(input, feedback, damping);
            float output = sum * (1f / _combs.Length);
            foreach (AllPassFilter allPass in _allPasses)
                output = allPass.Process(output);
            return float.IsFinite(output) ? Math.Clamp(output, -16f, 16f) : 0f;
        }

        public void Reset()
        {
            foreach (CombFilter comb in _combs) comb.Reset();
            foreach (AllPassFilter allPass in _allPasses) allPass.Reset();
        }
    }

    private sealed class CombFilter(int length)
    {
        private readonly float[] _delay = new float[length];
        private int _index;
        private float _damped;

        public float Process(float input, float feedback, float damping)
        {
            float delayed = _delay[_index];
            _damped = ClampState(delayed * (1f - damping) + _damped * damping);
            _delay[_index] = ClampState(input + _damped * feedback);
            if (++_index == _delay.Length) _index = 0;
            return delayed;
        }

        public void Reset()
        {
            Array.Clear(_delay);
            _index = 0;
            _damped = 0f;
        }
    }

    private sealed class AllPassFilter(int length)
    {
        private const float Feedback = 0.5f;
        private readonly float[] _delay = new float[length];
        private int _index;

        public float Process(float input)
        {
            float delayed = _delay[_index];
            float output = delayed - input;
            _delay[_index] = ClampState(input + delayed * Feedback);
            if (++_index == _delay.Length) _index = 0;
            return float.IsFinite(output) ? output : 0f;
        }

        public void Reset()
        {
            Array.Clear(_delay);
            _index = 0;
        }
    }

    private static float ClampState(float value)
        => float.IsFinite(value) ? Math.Clamp(value, -16f, 16f) : 0f;
}
