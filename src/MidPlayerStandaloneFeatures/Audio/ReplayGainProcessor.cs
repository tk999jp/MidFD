namespace MidFD.StandaloneAudio;

internal enum ReplayGainMode
{
    Off,
    Track,
    Album
}

internal readonly record struct ReplayGainMetadata(
    double? TrackGainDb,
    double? TrackPeak,
    double? AlbumGainDb,
    double? AlbumPeak)
{
    public static ReplayGainMetadata Empty => default;
}

internal readonly record struct ReplayGainPlan(
    double GainDb,
    double LinearGain,
    bool PeakLimited);

/// <summary>Calculates ReplayGain transforms without retaining state or changing source samples.</summary>
internal static class ReplayGainProcessor
{
    public static ReplayGainPlan Calculate(
        ReplayGainMode mode,
        ReplayGainMetadata metadata,
        double peakCeiling = 1d)
    {
        ValidateCeiling(peakCeiling);

        if (mode == ReplayGainMode.Off)
            return new ReplayGainPlan(0d, 1d, false);

        (double? gain, double? peak) = mode switch
        {
            ReplayGainMode.Track => (metadata.TrackGainDb, metadata.TrackPeak),
            ReplayGainMode.Album => (metadata.AlbumGainDb, metadata.AlbumPeak),
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };

        double gainDb = gain is { } candidate && double.IsFinite(candidate) ? candidate : 0d;
        double requestedGain = DecibelsToLinear(gainDb);
        double effectiveGain = requestedGain;
        bool peakLimited = false;

        if (peak is { } peakValue && double.IsFinite(peakValue) && peakValue > 0d)
        {
            double peakSafeGain = peakCeiling / peakValue;
            effectiveGain = Math.Min(requestedGain, peakSafeGain);
            peakLimited = effectiveGain < requestedGain;
        }
        else if (requestedGain > 1d)
        {
            // Without a usable peak value, do not apply an unbounded positive boost.
            effectiveGain = 1d;
            peakLimited = true;
        }

        effectiveGain = double.IsFinite(effectiveGain) ? Math.Max(0d, effectiveGain) : 1d;
        double effectiveGainDb = effectiveGain > 0d
            ? 20d * Math.Log10(effectiveGain)
            : double.NegativeInfinity;
        return new ReplayGainPlan(effectiveGainDb, effectiveGain, peakLimited);
    }

    /// <summary>
    /// Applies the selected gain into a separate destination span. Input samples are never modified.
    /// The selected peak tag limits boost; the final ceiling also protects against stale peak metadata.
    /// </summary>
    public static void Process(
        ReadOnlySpan<float> source,
        Span<float> destination,
        ReplayGainMode mode,
        ReplayGainMetadata metadata,
        double peakCeiling = 1d)
    {
        if (destination.Length < source.Length)
            throw new ArgumentException("Destination must be at least as long as source.", nameof(destination));

        ValidateCeiling(peakCeiling);
        ReplayGainPlan plan = Calculate(mode, metadata, peakCeiling);
        Span<float> output = destination[..source.Length];
        if (plan.LinearGain == 1d)
        {
            source.CopyTo(output);
            return;
        }

        double ceiling = peakCeiling;
        for (int index = 0; index < source.Length; index++)
        {
            float sample = source[index];
            if (!float.IsFinite(sample))
            {
                output[index] = 0f;
                continue;
            }

            double scaled = sample * plan.LinearGain;
            output[index] = (float)Math.Clamp(scaled, -ceiling, ceiling);
        }
    }

    private static double DecibelsToLinear(double gainDb)
    {
        double gain = Math.Pow(10d, gainDb / 20d);
        if (double.IsPositiveInfinity(gain)) return double.MaxValue;
        if (double.IsNaN(gain)) return 1d;
        return gain;
    }

    private static void ValidateCeiling(double peakCeiling)
    {
        if (!double.IsFinite(peakCeiling) || peakCeiling <= 0d || peakCeiling > 1d)
            throw new ArgumentOutOfRangeException(nameof(peakCeiling), "Peak ceiling must be finite and in (0, 1].");
    }
}
