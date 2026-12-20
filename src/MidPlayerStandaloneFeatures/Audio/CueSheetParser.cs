using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MidFD.Standalone;

namespace MidFD.StandaloneAudio;

public enum CueTextEncoding
{
    Utf8 = 0,
    Cp932 = 1,
    AnsiCodePage = 2
}

public sealed record CueTrack(
    int Number,
    string Mode,
    string? Title,
    string? Performer,
    long Index01Frame)
{
    public string SourceFilePath { get; init; } = string.Empty;
    public string SourceFileType { get; init; } = string.Empty;
    public int FileBlockIndex { get; init; }
    public string? Album { get; init; }
}

public sealed record CueFileReference(int BlockIndex, string SourceFilePath, string SourceFileType);

public sealed record CueSheet(
    string CuePath,
    string SourceFilePath,
    string SourceFileType,
    string? Title,
    string? Performer,
    CueTextEncoding TextEncoding,
    IReadOnlyList<CueTrack> Tracks)
{
    public string? Album { get; init; }
    public IReadOnlyList<CueFileReference> Files { get; init; } = Array.Empty<CueFileReference>();
    public int? LegacyCodePage { get; init; }
}

public sealed class CueSheetFormatException : FormatException
{
    public CueSheetFormatException(string message) : base(message) { }

    internal CueSheetFormatException(
        string message,
        LegacyTextEncodingFailureKind failureKind,
        IEnumerable<int>? candidateCodePages = null) : base(message)
    {
        LegacyEncodingFailureKind = failureKind;
        CandidateCodePages = Array.AsReadOnly(candidateCodePages?.Distinct().ToArray() ?? Array.Empty<int>());
    }

    internal LegacyTextEncodingFailureKind? LegacyEncodingFailureKind { get; }
    internal IReadOnlyList<int> CandidateCodePages { get; } = Array.Empty<int>();
}

/// <summary>
/// Parses CUE sheets used to expose AUDIO tracks as virtual intervals.
/// Relative FILE paths are confined to the directory containing the CUE sheet.
/// </summary>
public static class CueSheetParser
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly Regex TrackPattern = new("^TRACK\\s+(\\d{1,2})\\s+(\\S+)\\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex IndexPattern = new("^INDEX\\s+(\\d{2})\\s+(\\d{2}):(\\d{2}):(\\d{2})\\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex FilePattern = new("^FILE\\s+(?:\"([^\"]+)\"|(\\S+))\\s+(\\S+)\\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex MetadataPattern = new("^(TITLE|PERFORMER|ALBUM)\\s+(.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static CueSheet ParseFile(string cuePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cuePath);
        string fullCuePath = Path.GetFullPath(cuePath);
        return Parse(fullCuePath, File.ReadAllBytes(fullCuePath));
    }

    internal static CueSheet ParseFileWithLegacyCodePage(string cuePath, int codePage)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cuePath);
        if (codePage <= 0) throw new ArgumentOutOfRangeException(nameof(codePage));
        string fullCuePath = Path.GetFullPath(cuePath);
        return ParseWithLegacyCodePages(fullCuePath, File.ReadAllBytes(fullCuePath), codePage);
    }

    public static CueSheet Parse(string cuePath, byte[] contents)
    {
        ArgumentNullException.ThrowIfNull(contents);
        return Parse(cuePath, contents.AsSpan());
    }

    public static CueSheet Parse(string cuePath, ReadOnlySpan<byte> contents)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cuePath);
        string fullCuePath = Path.GetFullPath(cuePath);
        string cueDirectory = Path.GetDirectoryName(fullCuePath)
            ?? throw new CueSheetFormatException("CUE file path has no containing directory.");
        bool hasUtf8Bom = contents.Length >= 3
            && contents[0] == 0xEF && contents[1] == 0xBB && contents[2] == 0xBF;
        if (hasUtf8Bom)
        {
            return ParseDecoded(fullCuePath, cueDirectory, StrictUtf8.GetString(contents[3..]), CueTextEncoding.Utf8, null);
        }

        try
        {
            return ParseDecoded(fullCuePath, cueDirectory, StrictUtf8.GetString(contents), CueTextEncoding.Utf8, null);
        }
        catch (DecoderFallbackException)
        {
            return ParseLegacyCandidates(fullCuePath, cueDirectory, contents, GetDefaultLegacyCodePages());
        }
    }

    internal static CueSheet ParseWithLegacyCodePages(string cuePath, byte[] contents, params int[] candidateCodePages)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cuePath);
        ArgumentNullException.ThrowIfNull(contents);
        ArgumentNullException.ThrowIfNull(candidateCodePages);
        if (candidateCodePages.Length == 0 || candidateCodePages.Any(codePage => codePage <= 0))
            throw new ArgumentOutOfRangeException(nameof(candidateCodePages));

        string fullCuePath = Path.GetFullPath(cuePath);
        string cueDirectory = Path.GetDirectoryName(fullCuePath)
            ?? throw new CueSheetFormatException("CUE file path has no containing directory.");
        return ParseLegacyCandidates(fullCuePath, cueDirectory, contents, candidateCodePages);
    }

    private static CueSheet ParseDecoded(
        string fullCuePath,
        string cueDirectory,
        string text,
        CueTextEncoding textEncoding,
        int? legacyCodePage)
    {

        var files = new List<CueFileReference>();
        CueFileReference? currentFile = null;
        string? sheetTitle = null;
        string? sheetPerformer = null;
        string? sheetAlbum = null;
        var tracks = new List<MutableTrack>();
        MutableTrack? currentTrack = null;

        using var reader = new StringReader(text);
        string? line;
        int lineNumber = 0;
        while ((line = reader.ReadLine()) is not null)
        {
            lineNumber++;
            string trimmed = line.Trim();
            if (trimmed.Length == 0) continue;

            if (TryReadFile(trimmed, lineNumber, out string? fileReference, out string? fileType))
            {
                string sourcePath = ResolveSafeSourcePath(cueDirectory, fileReference!);
                currentFile = new CueFileReference(files.Count, sourcePath, fileType!);
                files.Add(currentFile);
                currentTrack = null;
                continue;
            }

            Match trackMatch = TrackPattern.Match(trimmed);
            if (trackMatch.Success)
            {
                if (currentFile is null)
                    throw Error(lineNumber, "TRACK must follow FILE.");
                int number = int.Parse(trackMatch.Groups[1].Value, CultureInfo.InvariantCulture);
                string mode = trackMatch.Groups[2].Value.ToUpperInvariant();
                if (number is < 1 or > 99)
                    throw Error(lineNumber, "TRACK number must be between 01 and 99.");
                if (tracks.Any(track => track.Number == number))
                    throw Error(lineNumber, $"TRACK {number:00} is duplicated.");
                if (tracks.Count > 0 && number <= tracks[^1].Number)
                    throw Error(lineNumber, "TRACK numbers must be in ascending order.");
                currentTrack = new MutableTrack(number, mode, currentFile);
                tracks.Add(currentTrack);
                continue;
            }
            if (Regex.IsMatch(trimmed, @"^TRACK\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                throw Error(lineNumber, "malformed TRACK directive.");

            Match indexMatch = IndexPattern.Match(trimmed);
            if (indexMatch.Success)
            {
                if (currentTrack is null)
                    throw Error(lineNumber, "INDEX must follow TRACK.");
                if (indexMatch.Groups[1].Value == "01")
                {
                    if (currentTrack.Index01Frame is not null)
                        throw Error(lineNumber, $"TRACK {currentTrack.Number:00} has duplicate INDEX 01.");
                    currentTrack.Index01Frame = ParseCueFrame(
                        indexMatch.Groups[2].Value,
                        indexMatch.Groups[3].Value,
                        indexMatch.Groups[4].Value,
                        lineNumber);
                }
                continue;
            }
            if (Regex.IsMatch(trimmed, @"^INDEX\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                throw Error(lineNumber, "malformed INDEX directive.");

            Match metadataMatch = MetadataPattern.Match(trimmed);
            if (metadataMatch.Success)
            {
                string key = metadataMatch.Groups[1].Value.ToUpperInvariant();
                string value = ReadMetadataValue(metadataMatch.Groups[2].Value, lineNumber);
                if (currentTrack is null)
                {
                    if (key == "TITLE") sheetTitle = value;
                    else if (key == "PERFORMER") sheetPerformer = value;
                    else if (key == "ALBUM") sheetAlbum = value;
                }
                else
                {
                    if (key == "TITLE") currentTrack.Title = value;
                    else if (key == "PERFORMER") currentTrack.Performer = value;
                    else if (key == "ALBUM") currentTrack.Album = value;
                }
            }
        }

        if (files.Count == 0)
            throw new CueSheetFormatException("CUE sheet must contain at least one FILE reference.");
        if (tracks.Count == 0)
            throw new CueSheetFormatException("CUE sheet contains no TRACK entries.");

        var completedTracks = new List<CueTrack>(tracks.Count);
        var previousFramesByFileBlock = new Dictionary<int, long>();
        foreach (MutableTrack track in tracks)
        {
            if (track.Index01Frame is not long index01Frame)
                throw new CueSheetFormatException($"TRACK {track.Number:00} has no INDEX 01.");
            if (previousFramesByFileBlock.TryGetValue(track.File.BlockIndex, out long previousFrame)
                && index01Frame <= previousFrame)
                throw new CueSheetFormatException("TRACK INDEX 01 positions must be strictly increasing within each FILE block.");
            previousFramesByFileBlock[track.File.BlockIndex] = index01Frame;
            completedTracks.Add(new CueTrack(track.Number, track.Mode, track.Title, track.Performer, index01Frame)
            {
                SourceFilePath = track.File.SourceFilePath,
                SourceFileType = track.File.SourceFileType,
                FileBlockIndex = track.File.BlockIndex,
                Album = track.Album
            });
        }

        return new CueSheet(
            fullCuePath,
            files[0].SourceFilePath,
            files[0].SourceFileType,
            sheetTitle,
            sheetPerformer,
            textEncoding,
            Array.AsReadOnly(completedTracks.ToArray()))
        {
            Album = sheetAlbum,
            Files = Array.AsReadOnly(files.ToArray()),
            LegacyCodePage = legacyCodePage
        };
    }

    private static CueSheet ParseLegacyCandidates(
        string fullCuePath,
        string cueDirectory,
        ReadOnlySpan<byte> contents,
        IEnumerable<int> candidateCodePages)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var candidates = new List<(int CodePage, CueSheet Sheet)>();
        var errors = new List<Exception>();
        foreach (int codePage in candidateCodePages.Distinct())
        {
            try
            {
                Encoding strict = Encoding.GetEncoding(
                    codePage,
                    EncoderFallback.ExceptionFallback,
                    DecoderFallback.ExceptionFallback);
                string text = strict.GetString(contents);
                CueTextEncoding kind = codePage == 932 ? CueTextEncoding.Cp932 : CueTextEncoding.AnsiCodePage;
                CueSheet sheet = ParseDecoded(fullCuePath, cueDirectory, text, kind, codePage);
                candidates.Add((codePage, sheet));
            }
            catch (Exception ex) when (ex is DecoderFallbackException or CueSheetFormatException)
            {
                errors.Add(ex);
            }
        }

        if (candidates.Count == 0)
        {
            string detail = errors.LastOrDefault()?.Message ?? "No supported legacy encoding decoded the CUE.";
            throw new CueSheetFormatException(detail, LegacyTextEncodingFailureKind.Unsupported);
        }

        int? existingReferenceCandidateIndex = FindUniqueExistingReferenceCandidateIndex(
            candidates,
            candidate => candidate.Sheet.Files.Select(file => file.SourceFilePath),
            (left, right) => HasSharedPathMetadataDifference(left.Sheet, right.Sheet));
        if (existingReferenceCandidateIndex is int selectedCandidateIndex)
        {
            candidates = [candidates[selectedCandidateIndex]];
        }

        CueSheet first = candidates[0].Sheet;
        if (candidates.Skip(1).Any(candidate => !EquivalentContent(first, candidate.Sheet)))
        {
            throw new CueSheetFormatException(
                "Strict legacy code-page candidates produce different CUE paths or metadata.",
                LegacyTextEncodingFailureKind.Ambiguous,
                candidates.Select(candidate => candidate.CodePage));
        }

        // Keep CP932 compatibility only when every strict decode produces the same CUE content.
        return candidates.FirstOrDefault(candidate => candidate.CodePage == 932).Sheet ?? first;
    }

    private static int? FindUniqueExistingReferenceCandidateIndex<TCandidate>(
        IReadOnlyList<TCandidate> candidates,
        Func<TCandidate, IEnumerable<string>> getReferencePaths,
        Func<TCandidate, TCandidate, bool> hasSharedPathMetadataDifference)
    {
        for (int leftIndex = 0; leftIndex < candidates.Count; leftIndex++)
        {
            for (int rightIndex = leftIndex + 1; rightIndex < candidates.Count; rightIndex++)
            {
                if (hasSharedPathMetadataDifference(candidates[leftIndex], candidates[rightIndex]))
                {
                    return null;
                }
            }
        }

        var candidateIndexesByPath = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
        for (int candidateIndex = 0; candidateIndex < candidates.Count; candidateIndex++)
        {
            var distinctPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in getReferencePaths(candidates[candidateIndex]))
            {
                if (string.IsNullOrWhiteSpace(path) || !distinctPaths.Add(path))
                {
                    continue;
                }

                if (!candidateIndexesByPath.TryGetValue(path, out HashSet<int>? candidateIndexes))
                {
                    candidateIndexes = new HashSet<int>();
                    candidateIndexesByPath.Add(path, candidateIndexes);
                }

                candidateIndexes.Add(candidateIndex);
            }
        }

        int? uniquelySupportedCandidateIndex = null;
        foreach ((string path, HashSet<int> candidateIndexes) in candidateIndexesByPath)
        {
            if (candidateIndexes.Count != 1 || !File.Exists(path))
            {
                continue;
            }

            int candidateIndex = candidateIndexes.First();
            if (uniquelySupportedCandidateIndex is int existingIndex && existingIndex != candidateIndex)
            {
                return null;
            }

            uniquelySupportedCandidateIndex = candidateIndex;
        }

        return uniquelySupportedCandidateIndex;
    }

    private static bool HasSharedPathMetadataDifference(CueSheet left, CueSheet right)
    {
        Dictionary<string, CueFileReference[]> rightFilesByPath = right.Files
            .GroupBy(file => file.SourceFilePath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.OrdinalIgnoreCase);

        foreach (IGrouping<string, CueFileReference> group in left.Files.GroupBy(file => file.SourceFilePath, StringComparer.OrdinalIgnoreCase))
        {
            if (!rightFilesByPath.TryGetValue(group.Key, out CueFileReference[]? rightFiles))
            {
                continue;
            }

            if (!string.Equals(left.Title, right.Title, StringComparison.Ordinal)
                || !string.Equals(left.Performer, right.Performer, StringComparison.Ordinal)
                || !string.Equals(left.Album, right.Album, StringComparison.Ordinal))
            {
                return true;
            }

            CueFileReference[] leftFiles = group.ToArray();
            if (leftFiles.Length != rightFiles.Length)
            {
                return true;
            }

            for (int index = 0; index < leftFiles.Length; index++)
            {
                if (leftFiles[index].BlockIndex != rightFiles[index].BlockIndex
                    || !string.Equals(leftFiles[index].SourceFileType, rightFiles[index].SourceFileType, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            CueTrack[] leftTracks = left.Tracks.Where(track => string.Equals(track.SourceFilePath, group.Key, StringComparison.OrdinalIgnoreCase)).ToArray();
            CueTrack[] rightTracks = right.Tracks.Where(track => string.Equals(track.SourceFilePath, group.Key, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (leftTracks.Length != rightTracks.Length)
            {
                return true;
            }

            for (int index = 0; index < leftTracks.Length; index++)
            {
                CueTrack leftTrack = leftTracks[index];
                CueTrack rightTrack = rightTracks[index];
                if (leftTrack.Number != rightTrack.Number
                    || !string.Equals(leftTrack.Mode, rightTrack.Mode, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(leftTrack.Title, rightTrack.Title, StringComparison.Ordinal)
                    || !string.Equals(leftTrack.Performer, rightTrack.Performer, StringComparison.Ordinal)
                    || leftTrack.Index01Frame != rightTrack.Index01Frame
                    || !string.Equals(leftTrack.SourceFileType, rightTrack.SourceFileType, StringComparison.OrdinalIgnoreCase)
                    || leftTrack.FileBlockIndex != rightTrack.FileBlockIndex
                    || !string.Equals(leftTrack.Album, rightTrack.Album, StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal static string? TryFormatLegacyCandidatePreview(string cuePath, int codePage)
    {
        if (string.IsNullOrWhiteSpace(cuePath) || codePage <= 0)
        {
            return null;
        }

        try
        {
            CueSheet sheet = ParseFileWithLegacyCodePage(cuePath, codePage);
            string cueDirectory = Path.GetDirectoryName(Path.GetFullPath(cuePath))
                ?? throw new CueSheetFormatException("CUE file path has no containing directory.");
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(sheet.Title))
            {
                parts.Add(sheet.Title!);
            }
            foreach (CueTrack track in sheet.Tracks.Take(2))
            {
                string relativePath = Path.GetRelativePath(cueDirectory, track.SourceFilePath);
                parts.Add(string.IsNullOrWhiteSpace(track.Title)
                    ? relativePath
                    : $"{track.Title} ({relativePath})");
            }
            if (sheet.Tracks.Count == 0)
            {
                parts.AddRange(sheet.Files.Take(2).Select(file => Path.GetRelativePath(cueDirectory, file.SourceFilePath)));
            }
            return parts.Count > 0 ? string.Join(" / ", parts) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException or CueSheetFormatException)
        {
            return null;
        }
    }

    private static bool EquivalentContent(CueSheet left, CueSheet right)
    {
        if (!string.Equals(left.Title, right.Title, StringComparison.Ordinal)
            || !string.Equals(left.Performer, right.Performer, StringComparison.Ordinal)
            || !string.Equals(left.Album, right.Album, StringComparison.Ordinal)
            || left.Files.Count != right.Files.Count
            || left.Tracks.Count != right.Tracks.Count)
        {
            return false;
        }

        for (int index = 0; index < left.Files.Count; index++)
        {
            CueFileReference first = left.Files[index];
            CueFileReference second = right.Files[index];
            if (first.BlockIndex != second.BlockIndex
                || !string.Equals(first.SourceFilePath, second.SourceFilePath, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(first.SourceFileType, second.SourceFileType, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        for (int index = 0; index < left.Tracks.Count; index++)
        {
            CueTrack first = left.Tracks[index];
            CueTrack second = right.Tracks[index];
            if (first.Number != second.Number
                || !string.Equals(first.Mode, second.Mode, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(first.Title, second.Title, StringComparison.Ordinal)
                || !string.Equals(first.Performer, second.Performer, StringComparison.Ordinal)
                || first.Index01Frame != second.Index01Frame
                || !string.Equals(first.SourceFilePath, second.SourceFilePath, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(first.SourceFileType, second.SourceFileType, StringComparison.OrdinalIgnoreCase)
                || first.FileBlockIndex != second.FileBlockIndex
                || !string.Equals(first.Album, second.Album, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static int[] GetDefaultLegacyCodePages()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return [932, Encoding.GetEncoding(0).CodePage];
    }

    private static bool TryReadFile(string line, int lineNumber, out string? reference, out string? fileType)
    {
        Match match = FilePattern.Match(line);
        if (!match.Success)
        {
            reference = null;
            fileType = null;
            if (Regex.IsMatch(line, @"^FILE\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                throw Error(lineNumber, "malformed FILE directive.");
            return false;
        }

        reference = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
        fileType = match.Groups[3].Value.ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(reference))
            throw new CueSheetFormatException("FILE reference cannot be empty.");
        return true;
    }

    private static string ResolveSafeSourcePath(string cueDirectory, string reference)
    {
        if (Path.IsPathRooted(reference)
            || reference.StartsWith('\\')
            || reference.StartsWith('/')
            || reference.Contains(':')
            || Uri.TryCreate(reference, UriKind.Absolute, out _))
        {
            throw new CueSheetFormatException("FILE reference must be a relative local path.");
        }

        string normalized = reference.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        if (normalized.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries).Any(segment => segment == ".."))
            throw new CueSheetFormatException("FILE reference cannot traverse outside the CUE directory.");

        string fullPath = Path.GetFullPath(Path.Combine(cueDirectory, normalized));
        string relative = Path.GetRelativePath(cueDirectory, fullPath);
        if (Path.IsPathRooted(relative)
            || relative == ".."
            || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new CueSheetFormatException("FILE reference resolves outside the CUE directory.");
        }
        return fullPath;
    }

    private static long ParseCueFrame(string minutesText, string secondsText, string framesText, int lineNumber)
    {
        int minutes = int.Parse(minutesText, CultureInfo.InvariantCulture);
        int seconds = int.Parse(secondsText, CultureInfo.InvariantCulture);
        int frames = int.Parse(framesText, CultureInfo.InvariantCulture);
        if (seconds > 59 || frames > 74)
            throw Error(lineNumber, "INDEX 01 must use mm:ss:ff with seconds 00-59 and frames 00-74.");
        return checked(((long)minutes * 60 + seconds) * 75 + frames);
    }

    private static string ReadMetadataValue(string value, int lineNumber)
    {
        string trimmed = value.Trim();
        if (!trimmed.StartsWith('"')) return trimmed;
        if (trimmed.Length < 2 || !trimmed.EndsWith('"'))
            throw Error(lineNumber, "quoted metadata value is not terminated.");
        return trimmed[1..^1];
    }

    private static CueSheetFormatException Error(int lineNumber, string message)
        => new($"CUE line {lineNumber}: {message}");

    private sealed class MutableTrack(int number, string mode, CueFileReference file)
    {
        public int Number { get; } = number;
        public string Mode { get; } = mode;
        public CueFileReference File { get; } = file;
        public string? Title { get; set; }
        public string? Performer { get; set; }
        public string? Album { get; set; }
        public long? Index01Frame { get; set; }
    }
}
