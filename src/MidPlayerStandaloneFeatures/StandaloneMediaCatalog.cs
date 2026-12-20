using MidFD.Services;
using MidFD.StandaloneAudio;
using System.Security;

namespace MidFD.Standalone;

internal enum StandaloneMediaKind
{
    Image,
    Video,
    Audio,
    Midi,
    CueSheet
}

internal sealed record StandaloneMediaItem(
    string Path,
    StandaloneMediaKind Kind,
    CueVirtualTrackSource? VirtualTrack = null,
    string? DisplayTitle = null,
    string? CueTitle = null,
    string? CuePerformer = null,
    string? CueAlbum = null)
{
    public Guid EntryId { get; init; } = Guid.NewGuid();
    public string DisplayName => string.IsNullOrWhiteSpace(DisplayTitle) ? System.IO.Path.GetFileName(Path) : DisplayTitle;
}

internal static class StandaloneMediaCatalog
{
    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".wav", ".mp3", ".flac", ".aac", ".m4a", ".wma", ".aif", ".aiff"
    };

    private static readonly HashSet<string> MidiExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mid", ".midi", ".kar"
    };

    public static bool TryClassify(string? path, out StandaloneMediaItem? item, out string reason)
    {
        item = null;
        reason = string.Empty;
        if (string.IsNullOrWhiteSpace(path))
        {
            reason = "pathが空です。";
            return false;
        }

        string fullPath;
        try { fullPath = Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            reason = $"pathを解決できません: {ex.Message}";
            return false;
        }

        if (Directory.Exists(fullPath))
        {
            reason = "フォルダーの自動再帰登録には対応していません。";
            return false;
        }
        if (!File.Exists(fullPath))
        {
            reason = "fileが存在しません。";
            return false;
        }

        StandaloneMediaKind kind;
        if (ImagePreviewService.IsSupportedExtension(fullPath)) kind = StandaloneMediaKind.Image;
        else if (VideoMediaCatalog.IsSupportedExtension(fullPath)
                 || VideoMediaCatalog.IsMpegTransportStreamFile(fullPath)) kind = StandaloneMediaKind.Video;
        else if (AudioExtensions.Contains(Path.GetExtension(fullPath))) kind = StandaloneMediaKind.Audio;
        else if (MidiExtensions.Contains(Path.GetExtension(fullPath))) kind = StandaloneMediaKind.Midi;
        else if (Path.GetExtension(fullPath).Equals(".cue", StringComparison.OrdinalIgnoreCase)) kind = StandaloneMediaKind.CueSheet;
        else
        {
            reason = "未対応のメディア形式です。";
            return false;
        }

        item = new StandaloneMediaItem(fullPath, kind);
        return true;
    }

    public static bool CanAcceptAny(IEnumerable<string> paths)
    {
        foreach (string path in paths)
            if (TryClassify(path, out _, out _)) return true;
        return false;
    }

    public static bool IsAudioExtension(string? extension)
        => !string.IsNullOrWhiteSpace(extension) && AudioExtensions.Contains(extension);

    public static bool IsMidiExtension(string? extension)
        => !string.IsNullOrWhiteSpace(extension) && MidiExtensions.Contains(extension);

    public static bool IsPlaybackExtension(string? extension)
        => IsAudioExtension(extension) || IsMidiExtension(extension)
            || string.Equals(extension, ".cue", StringComparison.OrdinalIgnoreCase);

    internal static StandaloneAudioFolderScanResult ScanAudioFolder(
        string folderPath,
        bool includeSubfolders = false,
        int maximumItems = int.MaxValue,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(folderPath);
        if (maximumItems < 0) throw new ArgumentOutOfRangeException(nameof(maximumItems));
        var audioPaths = new List<string>();
        int skippedLocations = 0;
        int itemsExamined = 0;
        string root;
        try { root = Path.GetFullPath(folderPath); }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or SecurityException)
        {
            return new StandaloneAudioFolderScanResult(audioPaths, 1, 0);
        }

        try
        {
            FileAttributes rootAttributes = File.GetAttributes(root);
            if ((rootAttributes & FileAttributes.Directory) == 0
                || (rootAttributes & FileAttributes.ReparsePoint) != 0)
                return new StandaloneAudioFolderScanResult(audioPaths, 1, 0);
        }
        catch (Exception ex) when (IsFolderScanException(ex))
        {
            return new StandaloneAudioFolderScanResult(audioPaths, 1, 0);
        }

        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string directory = pending.Pop();
            try
            {
                using IEnumerator<string> entries = Directory.EnumerateFileSystemEntries(directory).GetEnumerator();
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    bool moved;
                    try { moved = entries.MoveNext(); }
                    catch (Exception ex) when (IsFolderScanException(ex))
                    {
                        skippedLocations++;
                        break;
                    }
                    if (!moved) break;

                    string entry = entries.Current;
                    if (++itemsExamined > maximumItems)
                        return new StandaloneAudioFolderScanResult(Array.Empty<string>(), skippedLocations,
                            itemsExamined, LimitExceeded: true);
                    FileAttributes attributes;
                    try { attributes = File.GetAttributes(entry); }
                    catch (Exception ex) when (IsFolderScanException(ex))
                    {
                        skippedLocations++;
                        continue;
                    }

                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        skippedLocations++;
                        continue;
                    }
                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        if (includeSubfolders) pending.Push(entry);
                        continue;
                    }
                    string extension = Path.GetExtension(entry);
                    if (IsAudioExtension(extension) || extension.Equals(".cue", StringComparison.OrdinalIgnoreCase))
                        audioPaths.Add(entry);
                }
            }
            catch (Exception ex) when (IsFolderScanException(ex))
            {
                skippedLocations++;
            }
        }

        audioPaths.Sort((left, right) =>
        {
            string leftRelative = Path.GetRelativePath(root, left);
            string rightRelative = Path.GetRelativePath(root, right);
            int insensitive = StringComparer.OrdinalIgnoreCase.Compare(leftRelative, rightRelative);
            return insensitive != 0 ? insensitive : StringComparer.Ordinal.Compare(leftRelative, rightRelative);
        });
        return new StandaloneAudioFolderScanResult(audioPaths, skippedLocations, itemsExamined);
    }

    private static bool IsFolderScanException(Exception exception)
        => exception is IOException or UnauthorizedAccessException or SecurityException
            or ArgumentException or NotSupportedException;

    public static IReadOnlyList<string> SupportedExtensions =>
        ImagePreviewService.SupportedExtensions
            .Concat(VideoMediaCatalog.SupportedExtensions)
            .Concat(AudioExtensions)
            .Concat(MidiExtensions)
            .Append(".cue")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(extension => extension, StringComparer.OrdinalIgnoreCase)
            .ToArray();
}

internal sealed record StandaloneAudioFolderScanResult(
    IReadOnlyList<string> AudioPaths,
    int SkippedLocations,
    int ItemsExamined,
    bool LimitExceeded = false);
