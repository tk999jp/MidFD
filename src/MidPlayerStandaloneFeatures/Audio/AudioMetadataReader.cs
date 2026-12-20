namespace MidFD.StandaloneAudio;

internal sealed record AudioMetadata(
    string FilePath,
    string Title,
    string Artist,
    string Album,
    string AlbumArtist,
    uint TrackNumber,
    uint Year,
    string Lyrics,
    ReplayGainMetadata ReplayGain,
    bool ReadSucceeded,
    string? ReadError);

/// <summary>Reads audio tags without exposing any write operation on the source file.</summary>
internal static class AudioMetadataReader
{
    public static AudioMetadata Read(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return CreateUnavailable(string.Empty, "音声file pathが空です。");

        string fullPath;
        try
        {
            fullPath = System.IO.Path.GetFullPath(path);
        }
        catch (Exception ex)
        {
            return CreateUnavailable(path, ex.Message);
        }

        try
        {
            using TagLib.File file = TagLib.File.Create(
                new ReadOnlyFileAbstraction(fullPath),
                null,
                TagLib.ReadStyle.None);

            TagLib.Tag? tag = file.Tag;
            if (tag is null)
                return CreateUnavailable(fullPath, null, readSucceeded: true);

            string title = string.IsNullOrWhiteSpace(tag.Title)
                ? System.IO.Path.GetFileNameWithoutExtension(fullPath)
                : tag.Title;

            return new AudioMetadata(
                FilePath: fullPath,
                Title: title,
                Artist: tag.FirstPerformer ?? string.Empty,
                Album: tag.Album ?? string.Empty,
                AlbumArtist: tag.FirstAlbumArtist ?? string.Empty,
                TrackNumber: tag.Track,
                Year: tag.Year,
                Lyrics: tag.Lyrics ?? string.Empty,
                ReplayGain: new ReplayGainMetadata(
                    ToFiniteValue(tag.ReplayGainTrackGain),
                    ToPositiveFiniteValue(tag.ReplayGainTrackPeak),
                    ToFiniteValue(tag.ReplayGainAlbumGain),
                    ToPositiveFiniteValue(tag.ReplayGainAlbumPeak)),
                ReadSucceeded: true,
                ReadError: null);
        }
        catch (Exception ex)
        {
            return CreateUnavailable(fullPath, ex.Message);
        }
    }

    private static double? ToFiniteValue(double value)
        => double.IsFinite(value) ? value : null;

    private static double? ToPositiveFiniteValue(double value)
        => double.IsFinite(value) && value > 0d ? value : null;

    private static AudioMetadata CreateUnavailable(string path, string? error, bool readSucceeded = false)
        => new(
            FilePath: path,
            Title: GetFallbackTitle(path),
            Artist: string.Empty,
            Album: string.Empty,
            AlbumArtist: string.Empty,
            TrackNumber: 0,
            Year: 0,
            Lyrics: string.Empty,
            ReplayGain: ReplayGainMetadata.Empty,
            ReadSucceeded: readSucceeded,
            ReadError: error);

    private static string GetFallbackTitle(string path)
    {
        try { return System.IO.Path.GetFileNameWithoutExtension(path); }
        catch { return string.Empty; }
    }

    private sealed class ReadOnlyFileAbstraction(string path) : TagLib.File.IFileAbstraction
    {
        public string Name { get; } = path;

        public Stream ReadStream
            => System.IO.File.Open(Name, FileMode.Open, FileAccess.Read, FileShare.Read);

        public Stream WriteStream
            => throw new NotSupportedException("Audio metadata is read-only.");

        public void CloseStream(Stream stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            stream.Dispose();
        }
    }
}
