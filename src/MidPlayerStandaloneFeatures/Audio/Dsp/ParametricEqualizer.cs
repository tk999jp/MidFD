namespace MidFD.StandaloneAudio.Dsp;

internal sealed class ParametricEqualizer
{
    private BiquadFilter[] _filters = Array.Empty<BiquadFilter>();
    private ParametricEqualizerSettings? _configuredSettings;
    private int _configuredSampleRate;

    public void Process(
        Span<float> interleavedSamples,
        int channels,
        int sampleRate,
        ParametricEqualizerSettings settings)
    {
        EnsureFilters(settings, sampleRate);
        if (!settings.Enabled) return;

        BiquadFilter[] filters = Volatile.Read(ref _filters);
        foreach (BiquadFilter filter in filters)
            filter.Process(interleavedSamples, channels);
    }

    public void Reset()
    {
        foreach (BiquadFilter filter in Volatile.Read(ref _filters))
            filter.Reset();
    }

    private void EnsureFilters(ParametricEqualizerSettings settings, int sampleRate)
    {
        if (ReferenceEquals(_configuredSettings, settings) && _configuredSampleRate == sampleRate)
            return;

        BiquadFilter[] filters = settings.Enabled
            ? settings.Bands
                .Where(band => band.Enabled && Math.Abs(band.GainDb) > 0.001f)
                .Select(band => new BiquadFilter(BiquadCoefficients.CreatePeaking(
                    band.FrequencyHz,
                    band.GainDb,
                    band.Q,
                    sampleRate)))
                .ToArray()
            : Array.Empty<BiquadFilter>();

        Volatile.Write(ref _filters, filters);
        _configuredSettings = settings;
        _configuredSampleRate = sampleRate;
    }
}
