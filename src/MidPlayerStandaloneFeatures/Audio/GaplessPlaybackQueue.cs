namespace MidFD.StandaloneAudio;

public sealed record PcmFormat
{
    public PcmFormat(int sampleRate, int channels, int bytesPerSample)
    {
        if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        if (channels <= 0) throw new ArgumentOutOfRangeException(nameof(channels));
        if (bytesPerSample <= 0) throw new ArgumentOutOfRangeException(nameof(bytesPerSample));
        SampleRate = sampleRate;
        Channels = channels;
        BytesPerSample = bytesPerSample;
    }

    public int SampleRate { get; }
    public int Channels { get; }
    public int BytesPerSample { get; }
    public int BytesPerFrame => checked(Channels * BytesPerSample);
}

/// <summary>
/// Evidence supplied by a decoder that the PCM it emitted has been trimmed at
/// both ends. Unknown encoder delay or end padding is deliberately unresolved.
/// </summary>
public sealed record PcmBoundaryEvidence(
    string PreviousTrackId,
    string NextTrackId,
    bool EncoderDelayKnown,
    long EncoderDelayFrames,
    bool EndPaddingKnown,
    long EndPaddingFrames,
    bool TrimsApplied)
{
    public bool IsResolvedAndApplied
        => EncoderDelayKnown && EndPaddingKnown
            && EncoderDelayFrames >= 0 && EndPaddingFrames >= 0
            && TrimsApplied;

    public static PcmBoundaryEvidence Unknown(string previousTrackId, string nextTrackId)
        => new(previousTrackId, nextTrackId, false, 0, false, 0, false);
}

/// <summary>A PCM-only queue block. Compressed media must be decoded before enqueue.</summary>
public sealed class PcmTrackChunk
{
    public PcmTrackChunk(string trackId, PcmFormat format, ReadOnlySpan<byte> pcm, PcmBoundaryEvidence? boundaryBefore = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trackId);
        ArgumentNullException.ThrowIfNull(format);
        if (pcm.Length % format.BytesPerFrame != 0)
            throw new ArgumentException("PCM data must contain a whole number of sample frames.", nameof(pcm));
        TrackId = trackId;
        Format = format;
        Data = pcm.ToArray();
        FrameCount = pcm.Length / format.BytesPerFrame;
        BoundaryBefore = boundaryBefore;
    }

    public string TrackId { get; }
    public PcmFormat Format { get; }
    public ReadOnlyMemory<byte> Data { get; }
    public int FrameCount { get; }
    public PcmBoundaryEvidence? BoundaryBefore { get; }
}

/// <summary>
/// FIFO for finalized PCM chunks. It keeps chunks adjacent in output order but
/// does not claim codec-level gaplessness when boundary trim evidence is unknown.
/// </summary>
public sealed class GaplessPlaybackQueue
{
    private readonly object _gate = new();
    private readonly Queue<PcmTrackChunk> _chunks = new();
    private PcmFormat? _format;
    private string? _lastEnqueuedTrack;
    private int _unresolvedTrackBoundaryCount;

    public int Count
    {
        get { lock (_gate) return _chunks.Count; }
    }

    public long QueuedFrameCount
    {
        get { lock (_gate) return _chunks.Sum(chunk => (long)chunk.FrameCount); }
    }

    /// <summary>Number of track transitions lacking verified encoder-delay and padding trims.</summary>
    public int UnresolvedTrackBoundaryCount
    {
        get { lock (_gate) return _unresolvedTrackBoundaryCount; }
    }

    public void Enqueue(PcmTrackChunk chunk)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        lock (_gate)
        {
            if (_format is not null && _format != chunk.Format)
                throw new InvalidOperationException("Queued PCM chunks must share one output format.");

            if (_lastEnqueuedTrack is string previous && !string.Equals(previous, chunk.TrackId, StringComparison.Ordinal))
            {
                PcmBoundaryEvidence? evidence = chunk.BoundaryBefore;
                if (evidence is null
                    || !string.Equals(evidence.PreviousTrackId, previous, StringComparison.Ordinal)
                    || !string.Equals(evidence.NextTrackId, chunk.TrackId, StringComparison.Ordinal)
                    || !evidence.IsResolvedAndApplied)
                {
                    _unresolvedTrackBoundaryCount++;
                }
            }
            else if (chunk.BoundaryBefore is not null)
            {
                throw new InvalidOperationException("Boundary evidence is valid only when the track changes.");
            }

            _format ??= chunk.Format;
            _lastEnqueuedTrack = chunk.TrackId;
            _chunks.Enqueue(chunk);
        }
    }

    public bool TryDequeue(out PcmTrackChunk? chunk)
    {
        lock (_gate)
        {
            if (_chunks.TryDequeue(out chunk))
                return true;
            chunk = null;
            return false;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _chunks.Clear();
            _format = null;
            _lastEnqueuedTrack = null;
            _unresolvedTrackBoundaryCount = 0;
        }
    }
}
