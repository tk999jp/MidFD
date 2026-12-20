using MidFD.StandaloneAudio.Dsp;

namespace MidFD.StandaloneAudio;

internal static class EqualizerPresetCatalog
{
    internal static readonly int[] FrequenciesHz = [31, 63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];

    private static readonly (string Name, int[] Gains)[] Presets =
    [
        ("フラット", [0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        ("低音強調", [3, 3, 2, 1, 0, 0, 0, 0, 0, 0]),
        ("ボーカル強調", [0, 0, 0, 1, 2, 3, 2, 1, 0, 0]),
        ("高音強調", [0, 0, 0, 0, 0, 0, 1, 2, 3, 3]),
        ("ロック", [3, 3, 2, 0, -1, -1, 1, 2, 3, 2]),
        ("ポップ", [-1, 0, 1, 2, 3, 2, 1, 0, -1, -1]),
        ("ダンス", [4, 4, 3, 0, -2, -1, 0, 2, 3, 2]),
        ("クラシック", [0, 0, 1, 1, 0, 0, 0, 1, 2, 2]),
        ("ジャズ", [2, 2, 1, 0, 0, 1, 2, 1, 1, 0]),
        ("低音＋高音", [4, 3, 2, 0, -1, -1, 0, 2, 3, 4]),
        ("会話", [-4, -3, -2, 0, 2, 3, 3, 1, -1, -3]),
        ("低音抑制", [-5, -4, -3, -2, -1, 0, 0, 0, 0, 0])
    ];

    internal static string[] GetPresetNames()
        => Presets.Select(preset => preset.Name).Append("カスタム").ToArray();

    internal static int[] GetGains(string presetName)
    {
        foreach ((string name, int[] gains) in Presets)
            if (string.Equals(name, presetName, StringComparison.Ordinal)) return gains.ToArray();
        return new int[FrequenciesHz.Length];
    }

    internal static string DetectPreset(IEnumerable<float> gains)
    {
        ArgumentNullException.ThrowIfNull(gains);
        float[] values = gains.Take(FrequenciesHz.Length).ToArray();
        if (values.Length != FrequenciesHz.Length
            || values.Any(value => !float.IsFinite(value) || Math.Abs(value - MathF.Round(value)) > 0.01f))
            return "カスタム";

        int[] rounded = values.Select(value => (int)MathF.Round(value)).ToArray();
        foreach ((string name, int[] presetGains) in Presets)
            if (presetGains.SequenceEqual(rounded)) return name;
        return "カスタム";
    }

    internal static ParametricEqualizerSettings CreateSettings(bool enabled, IReadOnlyList<float> gains)
    {
        ArgumentNullException.ThrowIfNull(gains);
        if (gains.Count != FrequenciesHz.Length)
            throw new ArgumentException($"Exactly {FrequenciesHz.Length} equalizer gains are required.", nameof(gains));

        ParametricEqBand[] bands = FrequenciesHz.Select((frequency, index) => new ParametricEqBand
        {
            Enabled = true,
            FrequencyHz = frequency,
            GainDb = Math.Clamp(float.IsFinite(gains[index]) ? gains[index] : 0f, -12f, 12f),
            Q = 0.707f
        }).ToArray();
        return new ParametricEqualizerSettings { Enabled = enabled, Bands = bands };
    }
}
