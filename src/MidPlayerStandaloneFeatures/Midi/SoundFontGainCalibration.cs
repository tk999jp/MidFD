using System.Security.Cryptography;
using MidFD.Standalone;
using NAudio.Midi;
using NAudio.Sampler;
using NAudio.SoundFont;

namespace MidFD.StandaloneMidi;

internal sealed record SoundFontGainSectionProfile(
    string SectionId,
    double ReferenceIntegratedLufs,
    double SoundFontIntegratedLufs,
    double GainDifferenceDb,
    double SoundFontTruePeakDbtp);

internal sealed record SoundFontGainProfile
{
    public string ReferenceVersion { get; init; } = string.Empty;
    public string SoundFontSha256 { get; init; } = string.Empty;
    public double GainDb { get; init; }
    public double PeakLimitedGainDb { get; init; }
    public DateTimeOffset MeasuredAtUtc { get; init; }
    public List<SoundFontGainSectionProfile> Sections { get; init; } = [];
}

internal sealed record SoundFontReferenceSection(
    string Id,
    double StartSeconds,
    double EndSeconds,
    int ChannelIndex,
    int Bank,
    int Program,
    double? IntegratedLufs,
    double? TruePeakDbtp);

internal sealed record SoundFontAudioMeasurement(double IntegratedLufs, double TruePeakDbtp);
internal sealed record SoundFontRawSectionMeasurement(string SectionId, double IntegratedLufs, double TruePeakDbtp);
internal sealed record SoundFontCorrectedPcmMeasurement(
    double GainDb,
    IReadOnlyList<SoundFontRawSectionMeasurement> Sections,
    double FullPcmTruePeakDbtp);
internal sealed record LoadedSoundFont(string FullPath, string ContentSha256, SoundFont SoundFont);
internal sealed record SoundFontCalibrationWorkerResult(
    string? StartContentSha256,
    SoundFontGainProfile? Profile,
    string? CurrentContentSha256,
    string? Failure);

internal sealed class SoundFontRegistrationTracker
{
    private readonly object _gate = new();
    private readonly Dictionary<string, long> _generations = new(StringComparer.OrdinalIgnoreCase);
    private long _nextGeneration;

    internal void Synchronize(IEnumerable<string>? registeredPaths)
    {
        var desired = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string? path in registeredPaths ?? [])
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            try { desired.Add(Path.GetFullPath(path)); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { }
        }

        lock (_gate)
        {
            foreach (string path in _generations.Keys.Where(path => !desired.Contains(path)).ToArray())
                _generations.Remove(path);
            foreach (string path in desired)
                if (!_generations.ContainsKey(path)) _generations.Add(path, ++_nextGeneration);
        }
    }

    internal bool TryCapture(string path, out long generation)
    {
        generation = 0;
        if (!TryNormalize(path, out string normalized)) return false;
        lock (_gate) return _generations.TryGetValue(normalized, out generation);
    }

    internal bool IsCurrent(string path, long generation)
    {
        if (!TryNormalize(path, out string normalized)) return false;
        lock (_gate) return _generations.TryGetValue(normalized, out long current) && current == generation;
    }

    internal bool IsRegistered(string path)
    {
        if (!TryNormalize(path, out string normalized)) return false;
        lock (_gate) return _generations.ContainsKey(normalized);
    }

    private static bool TryNormalize(string path, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            normalized = Path.GetFullPath(path);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}

internal readonly record struct SoundFontCalibrationRequest(long RegistrationGeneration, string? KnownContentSha256)
{
    internal SoundFontCalibrationRequest Normalize()
    {
        if (RegistrationGeneration <= 0)
            throw new ArgumentOutOfRangeException(nameof(RegistrationGeneration));
        if (KnownContentSha256 is not null && !SoundFontGainCalibration.IsSha256(KnownContentSha256))
            throw new ArgumentException("SoundFont SHA-256が不正です。", nameof(KnownContentSha256));
        return this with { KnownContentSha256 = KnownContentSha256?.ToUpperInvariant() };
    }
}

internal enum SoundFontCalibrationQueueCompletionKind
{
    Stale,
    ApplyResult,
    MeasurePending
}

internal sealed record SoundFontCalibrationQueueCompletion(
    SoundFontCalibrationQueueCompletionKind Kind,
    SoundFontCalibrationRequest? NextRequest = null);

internal sealed class SoundFontCalibrationRequestQueue
{
    private sealed class Entry(SoundFontCalibrationRequest active)
    {
        internal SoundFontCalibrationRequest Active { get; set; } = active;
        internal SoundFontCalibrationRequest? Pending { get; set; }
    }

    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);

    // The caller supplies a normalized full path. Only one worker is active per path.
    internal bool TryStartOrQueue(string normalizedPath, SoundFontCalibrationRequest request)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedPath);
        request = request.Normalize();
        lock (_gate)
        {
            if (!_entries.TryGetValue(normalizedPath, out Entry? entry))
            {
                _entries.Add(normalizedPath, new Entry(request));
                return true;
            }

            if (request.RegistrationGeneration < entry.Active.RegistrationGeneration)
                return false;

            if (entry.Pending is not { } pending)
            {
                if (request.RegistrationGeneration == entry.Active.RegistrationGeneration
                    && (request.KnownContentSha256 is null
                        || string.Equals(request.KnownContentSha256, entry.Active.KnownContentSha256,
                            StringComparison.OrdinalIgnoreCase)))
                    return false;

                entry.Pending = request;
                return false;
            }

            if (request.RegistrationGeneration < pending.RegistrationGeneration)
                return false;
            if (request.RegistrationGeneration == pending.RegistrationGeneration
                && (request.KnownContentSha256 is null
                    || string.Equals(request.KnownContentSha256, pending.KnownContentSha256,
                        StringComparison.OrdinalIgnoreCase)))
                return false;

            entry.Pending = request;
            return false;
        }
    }

    internal SoundFontCalibrationQueueCompletion Complete(string normalizedPath,
        SoundFontCalibrationRequest completedRequest, string? startContentSha256, string? currentContentSha256)
    {
        completedRequest = completedRequest.Normalize();
        lock (_gate)
        {
            if (!_entries.TryGetValue(normalizedPath, out Entry? entry) || entry.Active != completedRequest)
                return new SoundFontCalibrationQueueCompletion(SoundFontCalibrationQueueCompletionKind.Stale);

            if (entry.Pending is not { } pending)
            {
                _entries.Remove(normalizedPath);
                return new SoundFontCalibrationQueueCompletion(SoundFontCalibrationQueueCompletionKind.ApplyResult);
            }

            bool pendingMatchesCompletedContent = pending.RegistrationGeneration == completedRequest.RegistrationGeneration
                && startContentSha256 is not null
                && string.Equals(startContentSha256, currentContentSha256, StringComparison.OrdinalIgnoreCase)
                && (pending.KnownContentSha256 is null
                    || string.Equals(pending.KnownContentSha256, startContentSha256, StringComparison.OrdinalIgnoreCase));
            if (pendingMatchesCompletedContent)
            {
                _entries.Remove(normalizedPath);
                return new SoundFontCalibrationQueueCompletion(SoundFontCalibrationQueueCompletionKind.ApplyResult);
            }

            entry.Active = pending;
            entry.Pending = null;
            return new SoundFontCalibrationQueueCompletion(
                SoundFontCalibrationQueueCompletionKind.MeasurePending, pending);
        }
    }

    internal void Discard(string normalizedPath, SoundFontCalibrationRequest activeRequest)
    {
        activeRequest = activeRequest.Normalize();
        lock (_gate)
            if (_entries.TryGetValue(normalizedPath, out Entry? entry) && entry.Active == activeRequest)
                _entries.Remove(normalizedPath);
    }
}

internal static class SoundFontGainCalibration
{
    // v2 calculates the peak cap from all rendered PCM and flushes the FIR tail.
    internal const string ReferenceVersion = "midfd-gm-gs-reference-v2";
    internal const int AnalysisSampleRate = 48000;
    private const string ReferenceMidiResourceName = "MidFD.StandaloneMidi.Data.gm-soundfont-reference-v1.mid";

    // Values are filled only from the Windows Microsoft GS Wavetable Synth loopback capture.
    internal static readonly SoundFontReferenceSection[] ReferenceSections =
    [
        new("piano", 0, 5, 0, 0, 0, -31.27d, -13.43d),
        new("sustain", 6, 11, 1, 0, 48, -23.23d, -13.23d),
        new("percussion", 12, 17, 9, 128, 0, -25.06d, -11.65d)
    ];

    internal static byte[] ReadReferenceMidi()
    {
        using Stream stream = typeof(SoundFontGainCalibration).Assembly
            .GetManifestResourceStream(ReferenceMidiResourceName)
            ?? throw new InvalidDataException($"基準MIDIリソースがありません: {ReferenceMidiResourceName}");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    internal static MidiTimeline LoadReferenceTimeline()
    {
        using Stream stream = typeof(SoundFontGainCalibration).Assembly
            .GetManifestResourceStream(ReferenceMidiResourceName)
            ?? throw new InvalidDataException($"基準MIDIリソースがありません: {ReferenceMidiResourceName}");
        return MidiTimeline.Load(stream, "gm-soundfont-reference-v1.mid");
    }

    internal static string ComputeContentSha256(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var stream = new FileStream(Path.GetFullPath(path), FileMode.Open, FileAccess.Read,
            FileShare.Read, 1024 * 1024, FileOptions.SequentialScan);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    internal static LoadedSoundFont LoadSoundFontWithIdentity(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string fullPath = Path.GetFullPath(path);
        using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read,
            FileShare.Read, 1024 * 1024, FileOptions.SequentialScan);
        string contentHash = Convert.ToHexString(SHA256.HashData(stream));
        stream.Position = 0;
        // SoundFont(Stream) parses sample data into the returned SoundFont; the file can
        // be replaced after this point without changing the identity of the loaded object.
        return new LoadedSoundFont(fullPath, contentHash, new SoundFont(stream));
    }

    internal static SoundFontGainProfile Measure(string path, CancellationToken cancellationToken = default)
    {
        string fullPath = Path.GetFullPath(path);
        return MeasureCore(fullPath, expectedContentHash: null, cancellationToken);
    }

    internal static SoundFontGainProfile Measure(string path, string contentHash,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!IsSha256(contentHash)) throw new ArgumentException("SHA-256が不正です。", nameof(contentHash));
        return MeasureCore(Path.GetFullPath(path), contentHash, cancellationToken);
    }

    internal static Task<SoundFontCalibrationWorkerResult> MeasureAndVerifyAsync(string path,
        string? knownContentSha256, CancellationToken cancellationToken = default,
        Func<string, string>? computeContentSha256 = null,
        Func<string, string, CancellationToken, SoundFontGainProfile>? measure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (knownContentSha256 is not null && !IsSha256(knownContentSha256))
            throw new ArgumentException("SHA-256が不正です。", nameof(knownContentSha256));
        computeContentSha256 ??= ComputeContentSha256;
        measure ??= Measure;

        return Task.Run(() =>
        {
            string? startHash = knownContentSha256;
            string? currentHash = null;
            SoundFontGainProfile? profile = null;
            string? failure = null;
            try
            {
                startHash ??= computeContentSha256(path);
                profile = measure(path, startHash, cancellationToken);
                currentHash = computeContentSha256(path);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                failure = ex.Message;
                try { currentHash = computeContentSha256(path); }
                catch (Exception hashException) { failure = $"{failure} / {hashException.Message}"; }
            }

            return new SoundFontCalibrationWorkerResult(startHash, profile, currentHash, failure);
        }, cancellationToken);
    }

    private static SoundFontGainProfile MeasureCore(string fullPath, string? expectedContentHash,
        CancellationToken cancellationToken)
    {
        if (ReferenceSections.Any(section => section.IntegratedLufs is null || section.TruePeakDbtp is null))
            throw new InvalidOperationException("GS基準測定値が未登録です。補正値を算出できません。");

        SoundFontMeasurementRun run = MeasureSoundFontContent(fullPath, expectedContentHash, cancellationToken);
        var valid = run.Sections.Select(measurement =>
        {
            SoundFontReferenceSection reference = ReferenceSections.Single(section => section.Id == measurement.SectionId);
            double difference = reference.IntegratedLufs!.Value - measurement.IntegratedLufs;
            return new SoundFontGainSectionProfile(reference.Id, reference.IntegratedLufs.Value,
                measurement.IntegratedLufs, difference, measurement.TruePeakDbtp);
        }).ToList();
        double gainDb = SelectGainDb(valid, run.FullPcmTruePeakDbtp);
        double peakLimit = -1d - run.FullPcmTruePeakDbtp;
        return new SoundFontGainProfile
        {
            ReferenceVersion = ReferenceVersion,
            SoundFontSha256 = run.ContentSha256,
            GainDb = gainDb,
            PeakLimitedGainDb = peakLimit,
            MeasuredAtUtc = DateTimeOffset.UtcNow,
            Sections = valid
        };
    }

    internal static IReadOnlyList<SoundFontRawSectionMeasurement> MeasureSoundFontSections(string path,
        CancellationToken cancellationToken = default)
    {
        string fullPath = Path.GetFullPath(path);
        return MeasureSoundFontContent(fullPath, expectedContentHash: null, cancellationToken).Sections;
    }

    internal static IReadOnlyList<SoundFontRawSectionMeasurement> MeasureSoundFontSections(string path,
        string contentHash, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!IsSha256(contentHash)) throw new ArgumentException("SHA-256が不正です。", nameof(contentHash));
        return MeasureSoundFontContent(Path.GetFullPath(path), contentHash, cancellationToken).Sections;
    }

    internal static SoundFontCorrectedPcmMeasurement MeasureCorrectedPcm(string path,
        SoundFontGainProfile profile, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(profile);
        if (!string.Equals(profile.ReferenceVersion, ReferenceVersion, StringComparison.Ordinal)
            || !IsSha256(profile.SoundFontSha256)
            || !double.IsFinite(profile.GainDb))
            throw new ArgumentException("SoundFont補正profileが現行基準に適合しません。", nameof(profile));

        SoundFontMeasurementRun run = MeasureSoundFontContent(Path.GetFullPath(path),
            profile.SoundFontSha256, cancellationToken);
        float linearGain = checked((float)Math.Pow(10d, profile.GainDb / 20d));
        float[] correctedSamples = run.Samples;
        for (int index = 0; index < correctedSamples.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            correctedSamples[index] *= linearGain;
        }

        double fullPcmTruePeakDbtp = Bs1770LoudnessMeter.MeasureTruePeakDbtp(correctedSamples, run.Channels);
        var correctedSections = new List<SoundFontRawSectionMeasurement>();
        foreach (SoundFontRawSectionMeasurement rawSection in run.Sections)
        {
            SoundFontReferenceSection section = ReferenceSections.Single(item => item.Id == rawSection.SectionId);
            int startFrame = checked((int)Math.Round(section.StartSeconds * AnalysisSampleRate));
            int endFrame = checked((int)Math.Round(section.EndSeconds * AnalysisSampleRate));
            int sampleOffset = checked(startFrame * run.Channels);
            int sampleCount = checked((endFrame - startFrame) * run.Channels);
            SoundFontAudioMeasurement? measured = Bs1770LoudnessMeter.Measure(
                correctedSamples.AsSpan(sampleOffset, sampleCount), run.Channels, AnalysisSampleRate);
            if (measured is not null)
                correctedSections.Add(new SoundFontRawSectionMeasurement(section.Id,
                    measured.IntegratedLufs, measured.TruePeakDbtp));
        }

        return new SoundFontCorrectedPcmMeasurement(profile.GainDb, correctedSections, fullPcmTruePeakDbtp);
    }

    private static SoundFontMeasurementRun MeasureSoundFontContent(string fullPath, string? expectedContentHash,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        byte[] referenceBytes = ReadReferenceMidi();
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(referenceBytes)), ReferenceMidiSha256,
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("基準MIDIの内容が登録版と一致しません。");
        using var referenceStream = new MemoryStream(referenceBytes, writable: false);
        MidiTimeline timeline = MidiTimeline.Load(referenceStream, "gm-soundfont-reference-v1.mid");

        LoadedSoundFont loaded = LoadSoundFontWithIdentity(fullPath);
        if (expectedContentHash is not null
            && !string.Equals(loaded.ContentSha256, expectedContentHash, StringComparison.OrdinalIgnoreCase))
            throw new IOException("SoundFontの内容が測定開始前に変更されました。");
        var soundFont = loaded.SoundFont;
        var sampler = new SoundFontSampler(soundFont, AnalysisSampleRate);
        var instrument = new LiveMidiInstrument(sampler);
        (float[] samples, int channels) = Render(timeline, instrument, cancellationToken);
        double fullPcmTruePeakDbtp = Bs1770LoudnessMeter.MeasureTruePeakDbtp(samples, channels);
        var valid = new List<SoundFontRawSectionMeasurement>();
        foreach (SoundFontReferenceSection section in ReferenceSections)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!HasExactPreset(soundFont, section.Bank, section.Program)) continue;

            int startFrame = checked((int)Math.Round(section.StartSeconds * AnalysisSampleRate));
            int endFrame = checked((int)Math.Round(section.EndSeconds * AnalysisSampleRate));
            int sampleOffset = checked(startFrame * channels);
            int sampleCount = checked((endFrame - startFrame) * channels);
            if (startFrame < 0 || endFrame <= startFrame || sampleOffset + sampleCount > samples.Length) continue;

            SoundFontAudioMeasurement? measurement = Bs1770LoudnessMeter.Measure(
                samples.AsSpan(sampleOffset, sampleCount), channels, AnalysisSampleRate);
            if (measurement is null) continue;
            valid.Add(new SoundFontRawSectionMeasurement(section.Id,
                measurement.IntegratedLufs, measurement.TruePeakDbtp));
        }

        if (valid.Count == 0)
            throw new InvalidDataException("基準MIDIの有効な音色区間をSoundFontから測定できませんでした。");

        return new SoundFontMeasurementRun(loaded.ContentSha256, valid, fullPcmTruePeakDbtp, samples, channels);
    }

    internal static bool TryResolveLinearGain(StandalonePlayerSettings settings, string path, out float linearGain)
    {
        ArgumentNullException.ThrowIfNull(settings);
        linearGain = 1f;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
        string contentHash = ComputeContentSha256(path);
        return TryResolveLinearGain(settings, path, contentHash, out linearGain);
    }

    internal static bool TryResolveLinearGain(StandalonePlayerSettings settings, string path,
        string loadedContentSha256, out float linearGain)
    {
        ArgumentNullException.ThrowIfNull(settings);
        linearGain = 1f;
        if (string.IsNullOrWhiteSpace(path) || !IsSha256(loadedContentSha256)) return false;
        string fullPath;
        try { fullPath = Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
        bool isRegisteredPath = (settings.SoundFontPaths ?? []).Any(candidate =>
        {
            try { return string.Equals(Path.GetFullPath(candidate), fullPath, StringComparison.OrdinalIgnoreCase); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
        });
        if (!isRegisteredPath) return false;
        SoundFontGainProfile? profile = (settings.SoundFontGainProfiles ?? [])
            .LastOrDefault(candidate => string.Equals(candidate.ReferenceVersion, ReferenceVersion, StringComparison.Ordinal)
                && string.Equals(candidate.SoundFontSha256, loadedContentSha256, StringComparison.OrdinalIgnoreCase));
        if (profile is null || !double.IsFinite(profile.GainDb)) return false;
        double gain = Math.Pow(10d, profile.GainDb / 20d);
        if (!double.IsFinite(gain) || gain is < 0 or > 1000) return false;
        linearGain = (float)gain;
        return true;
    }

    internal static bool IsSha256(string? value)
        => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    internal static bool HasExactPreset(SoundFont soundFont, int bank, int program)
        => soundFont.Presets.Any(preset => preset.Bank == bank && preset.PatchNumber == program);

    internal static double Median(IEnumerable<double> values)
    {
        double[] ordered = values.Where(double.IsFinite).OrderBy(value => value).ToArray();
        if (ordered.Length == 0) throw new ArgumentException("測定値がありません。", nameof(values));
        int middle = ordered.Length / 2;
        return ordered.Length % 2 == 0 ? (ordered[middle - 1] + ordered[middle]) / 2d : ordered[middle];
    }

    internal static double SelectGainDb(IEnumerable<SoundFontGainSectionProfile> sections,
        double fullPcmTruePeakDbtp)
    {
        SoundFontGainSectionProfile[] valid = sections
            .Where(section => section is not null
                && double.IsFinite(section.GainDifferenceDb))
            .ToArray();
        if (valid.Length == 0) throw new ArgumentException("有効な基準区間がありません。", nameof(sections));
        if (!double.IsFinite(fullPcmTruePeakDbtp))
            throw new ArgumentOutOfRangeException(nameof(fullPcmTruePeakDbtp));

        double medianDifference = Median(valid.Select(section => section.GainDifferenceDb));
        double peakLimit = -1d - fullPcmTruePeakDbtp;
        return Math.Min(Math.Min(medianDifference, 12d), peakLimit);
    }

    private sealed record SoundFontMeasurementRun(string ContentSha256,
        IReadOnlyList<SoundFontRawSectionMeasurement> Sections, double FullPcmTruePeakDbtp,
        float[] Samples, int Channels);

    private static (float[] Samples, int Channels) Render(MidiTimeline timeline,
        LiveMidiInstrument instrument, CancellationToken cancellationToken)
    {
        int channels = instrument.WaveFormat.Channels;
        int sampleRate = instrument.WaveFormat.SampleRate;
        if (sampleRate != AnalysisSampleRate || channels != 2)
            throw new InvalidOperationException($"測定用Sampler形式が想定外です: {sampleRate} Hz / {channels}ch");

        int totalFrames = checked((int)Math.Ceiling((timeline.DurationSeconds + 2d) * sampleRate));
        var rendered = new List<float>(checked(totalFrames * channels));
        float[] buffer = new float[4096 * channels];
        int renderedFrames = 0;

        foreach (MidiTimelineEvent item in timeline.Events)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (item.Kind != MidiTimelineEventKind.Channel || item.ChannelIndex is null) continue;
            int eventFrame = Math.Clamp((int)Math.Round(item.PositionSeconds * sampleRate), renderedFrames, totalFrames);
            ReadUntil(eventFrame);
            instrument.Send(item.MidiEvent);
        }
        ReadUntil(totalFrames);
        return (rendered.ToArray(), channels);

        void ReadUntil(int targetFrame)
        {
            while (renderedFrames < targetFrame)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int requestedFrames = Math.Min(4096, targetFrame - renderedFrames);
                int readSamples = instrument.Read(buffer.AsSpan(0, requestedFrames * channels));
                if (readSamples <= 0) throw new EndOfStreamException("SoundFontSamplerのPCMが終了しました。");
                for (int index = 0; index < readSamples; index++) rendered.Add(buffer[index]);
                renderedFrames += readSamples / channels;
            }
        }
    }

    internal const string ReferenceMidiSha256 = "BC048E54BD8EF70EED6BF4FE00E51DCF228C1E6DC2476F9E21FCE02B7EBD5B9F";
}

internal static class Bs1770LoudnessMeter
{
    private const int RequiredSampleRate = 48000;
    private const int BlockFrames = RequiredSampleRate * 400 / 1000;
    private const int StepFrames = RequiredSampleRate * 100 / 1000;
    private const double AbsoluteGateLufs = -70d;
    private const double LoudnessOffset = -0.691d;

    private static readonly BiquadCoefficients HighShelf = new(
        1.53512485958697, -2.69169618940638, 1.19839281085285,
        -1.69065929318241, 0.73248077421585);
    private static readonly BiquadCoefficients RlbHighPass = new(
        1d, -2d, 1d, -1.99004745483398, 0.990072250366211);

    private static readonly double[] TruePeakHalfFilter =
    [
        0.0017089843750, -0.0291748046875, -0.0189208984375, -0.0083007812500,
        0.0109863281250, 0.0292968750000, 0.0330810546875, 0.0148925781250,
        -0.0196533203125, -0.0517578125000, -0.0582275390625, -0.0266113281250,
        0.0332031250000, 0.0891113281250, 0.1015625000000, 0.0476074218750,
        -0.0594482421875, -0.1665039062500, -0.2003173828125, -0.1022949218750,
        0.1373291015625, 0.4650878906250, 0.7797851562500, 0.9721679687500
    ];

    internal static SoundFontAudioMeasurement? Measure(ReadOnlySpan<float> interleavedSamples,
        int channels, int sampleRate)
    {
        if (channels != 2 || sampleRate != RequiredSampleRate || interleavedSamples.Length % channels != 0)
            throw new ArgumentOutOfRangeException(nameof(interleavedSamples), "48 kHz stereo PCMが必要です。");
        int frames = interleavedSamples.Length / channels;
        if (frames < BlockFrames) return null;

        var filteredLeft = new double[frames];
        var filteredRight = new double[frames];
        var shelfLeft = new BiquadState();
        var shelfRight = new BiquadState();
        var highPassLeft = new BiquadState();
        var highPassRight = new BiquadState();
        for (int frame = 0; frame < frames; frame++)
        {
            double left = interleavedSamples[frame * 2];
            double right = interleavedSamples[frame * 2 + 1];
            if (!double.IsFinite(left) || !double.IsFinite(right)) return null;
            filteredLeft[frame] = highPassLeft.Process(RlbHighPass, shelfLeft.Process(HighShelf, left));
            filteredRight[frame] = highPassRight.Process(RlbHighPass, shelfRight.Process(HighShelf, right));
        }

        var blockPowers = new List<double>();
        for (int start = 0; start + BlockFrames <= frames; start += StepFrames)
        {
            double energy = 0;
            int end = start + BlockFrames;
            for (int frame = start; frame < end; frame++)
                energy += (filteredLeft[frame] * filteredLeft[frame]) + (filteredRight[frame] * filteredRight[frame]);
            double power = energy / BlockFrames;
            if (power > 0 && Loudness(power) >= AbsoluteGateLufs) blockPowers.Add(power);
        }
        if (blockPowers.Count == 0) return null;

        double preliminaryLufs = Loudness(blockPowers.Average());
        double relativeThreshold = preliminaryLufs - 10d;
        double[] gated = blockPowers.Where(power => Loudness(power) >= relativeThreshold).ToArray();
        if (gated.Length == 0) return null;
        return new SoundFontAudioMeasurement(Loudness(gated.Average()), MeasureTruePeakDbtp(interleavedSamples, channels));
    }

    internal static double MeasureTruePeakDbtp(ReadOnlySpan<float> interleavedSamples, int channels)
    {
        if (channels <= 0 || interleavedSamples.Length % channels != 0)
            throw new ArgumentOutOfRangeException(nameof(interleavedSamples));
        double[] full = new double[TruePeakHalfFilter.Length * 2];
        Array.Copy(TruePeakHalfFilter, full, TruePeakHalfFilter.Length);
        for (int index = 0; index < TruePeakHalfFilter.Length; index++)
            full[full.Length - 1 - index] = TruePeakHalfFilter[index];

        int frames = interleavedSamples.Length / channels;
        var history = new double[channels, 12];
        double peak = 0;
        // Flush the interpolation FIR after the last source frame so edge peaks are
        // measured just like peaks in the middle of the PCM buffer.
        for (int frame = 0; frame < frames + 11; frame++)
        {
            for (int channel = 0; channel < channels; channel++)
            {
                for (int index = 11; index > 0; index--) history[channel, index] = history[channel, index - 1];
                history[channel, 0] = frame < frames ? interleavedSamples[frame * channels + channel] : 0d;
                for (int phase = 0; phase < 4; phase++)
                {
                    double value = 0;
                    for (int tap = 0; tap < 12; tap++)
                        value += full[phase + tap * 4] * history[channel, tap];
                    peak = Math.Max(peak, Math.Abs(value));
                }
            }
        }
        return peak <= 0 ? double.NegativeInfinity : 20d * Math.Log10(peak);
    }

    private static double Loudness(double power) => LoudnessOffset + 10d * Math.Log10(power);

    private readonly record struct BiquadCoefficients(double B0, double B1, double B2, double A1, double A2);

    private struct BiquadState
    {
        private double _x1, _x2, _y1, _y2;

        public double Process(BiquadCoefficients coefficients, double sample)
        {
            double output = coefficients.B0 * sample + coefficients.B1 * _x1 + coefficients.B2 * _x2
                - coefficients.A1 * _y1 - coefficients.A2 * _y2;
            _x2 = _x1; _x1 = sample; _y2 = _y1; _y1 = output;
            return output;
        }
    }
}
