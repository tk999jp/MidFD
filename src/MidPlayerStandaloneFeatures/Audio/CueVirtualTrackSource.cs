namespace MidFD.StandaloneAudio;

/// <summary>A virtual track interval over the shared source media referenced by a CUE sheet.</summary>
public sealed record CueVirtualTrackSource(
    string SourceFilePath,
    int TrackNumber,
    long StartFrame,
    long? EndFrameExclusive)
{
    public long? LengthFrames => EndFrameExclusive is long end ? end - StartFrame : null;

    public bool ContainsSourceFrame(long sourceFrame)
        => sourceFrame >= StartFrame && (EndFrameExclusive is null || sourceFrame < EndFrameExclusive.Value);

    public long ToSourceFrame(long trackRelativeFrame)
    {
        if (trackRelativeFrame < 0)
            throw new ArgumentOutOfRangeException(nameof(trackRelativeFrame));
        if (LengthFrames is long length && trackRelativeFrame >= length)
            throw new ArgumentOutOfRangeException(nameof(trackRelativeFrame), "Frame is outside this virtual track interval.");
        return checked(StartFrame + trackRelativeFrame);
    }

    public static IReadOnlyList<CueVirtualTrackSource> FromCueSheet(CueSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        if (sheet.Tracks.Count == 0)
            return Array.Empty<CueVirtualTrackSource>();

        var intervals = new CueVirtualTrackSource[sheet.Tracks.Count];
        for (int index = 0; index < sheet.Tracks.Count; index++)
        {
            CueTrack track = sheet.Tracks[index];
            long? end = index + 1 < sheet.Tracks.Count
                && sheet.Tracks[index + 1].FileBlockIndex == track.FileBlockIndex
                ? sheet.Tracks[index + 1].Index01Frame
                : null;
            if (end is long endFrame && endFrame <= track.Index01Frame)
                throw new ArgumentException("CUE track INDEX 01 positions must be strictly increasing.", nameof(sheet));
            string sourcePath = string.IsNullOrWhiteSpace(track.SourceFilePath)
                ? sheet.SourceFilePath
                : track.SourceFilePath;
            intervals[index] = new CueVirtualTrackSource(sourcePath, track.Number, track.Index01Frame, end);
        }
        return Array.AsReadOnly(intervals);
    }
}
