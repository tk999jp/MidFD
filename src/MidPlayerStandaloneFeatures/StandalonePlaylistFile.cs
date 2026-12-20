using System.Text;

namespace MidFD.Standalone;

internal enum LegacyTextEncodingFailureKind
{
    Unsupported,
    Ambiguous
}

internal sealed class LegacyTextEncodingException(
    LegacyTextEncodingFailureKind kind,
    string message,
    IEnumerable<int>? candidateCodePages = null) : IOException(message)
{
    public LegacyTextEncodingFailureKind Kind { get; } = kind;
    public IReadOnlyList<int> CandidateCodePages { get; } = Array.AsReadOnly(
        candidateCodePages?.Distinct().ToArray() ?? Array.Empty<int>());
}

internal sealed record StandalonePlaylistSnapshot(IReadOnlyList<StandaloneMediaItem> Items, int SelectedIndex);

/// <summary>UTF-8 M3U/M3U8 file access. CUE virtual intervals are intentionally not representable.</summary>
internal static class StandalonePlaylistFile
{
    private const int MaximumFileSizeBytes = 16 * 1024 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private sealed record ParsedEntry(string Path, string? DisplayTitle, int LineNumber);
    private sealed record ParsedPlaylist(IReadOnlyList<ParsedEntry> Items);

    public static IReadOnlyList<StandaloneMediaItem> GetUnrepresentableItems(IReadOnlyList<StandaloneMediaItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return items.Where(item => item.VirtualTrack is not null).ToArray();
    }

    public static void Save(string playlistPath, IReadOnlyList<StandaloneMediaItem> items)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(playlistPath);
        ArgumentNullException.ThrowIfNull(items);
        string extension = Path.GetExtension(playlistPath);
        if (!extension.Equals(".m3u", StringComparison.OrdinalIgnoreCase)
            && !extension.Equals(".m3u8", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Playlistは.m3uまたは.m3u8として保存してください。");

        IReadOnlyList<StandaloneMediaItem> unsupported = GetUnrepresentableItems(items);
        if (unsupported.Count > 0)
            throw new InvalidDataException("CUE区間は通常M3Uで表現できません。元音源全体へ変換せず保存を中止しました: "
                + string.Join("、", unsupported.Select(item => item.DisplayName)));

        string fullPlaylistPath = Path.GetFullPath(playlistPath);
        string directory = Path.GetDirectoryName(fullPlaylistPath)
            ?? throw new InvalidDataException("Playlist保存先のdirectoryを解決できません。");
        Directory.CreateDirectory(directory);
        var lines = new List<string> { "#EXTM3U" };
        foreach (StandaloneMediaItem item in items)
        {
            if (item.Kind == StandaloneMediaKind.CueSheet)
                throw new InvalidDataException($"CUE sheetは再生trackへ展開してから保存してください: {item.DisplayName}");
            string fullPath = Path.GetFullPath(item.Path);
            string storedPath = Path.GetRelativePath(directory, fullPath);
            if (Path.IsPathFullyQualified(storedPath)) storedPath = fullPath;
            else storedPath = storedPath.Replace('\\', '/');
            string title = item.DisplayName.Replace('\r', ' ').Replace('\n', ' ').Trim();
            lines.Add($"#EXTINF:-1,{title}");
            lines.Add(storedPath);
        }

        string temporaryPath = Path.Combine(directory, $".{Path.GetFileName(fullPlaylistPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporaryPath, string.Join("\r\n", lines) + "\r\n", new UTF8Encoding(false));
            File.Move(temporaryPath, fullPlaylistPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    public static StandalonePlaylistSnapshot Load(string playlistPath)
        => LoadCore(playlistPath, candidateCodePages: null);

    internal static StandalonePlaylistSnapshot LoadWithLegacyCodePages(string playlistPath, params int[] candidateCodePages)
    {
        ArgumentNullException.ThrowIfNull(candidateCodePages);
        if (candidateCodePages.Length == 0 || candidateCodePages.Any(codePage => codePage <= 0))
            throw new ArgumentOutOfRangeException(nameof(candidateCodePages));
        return LoadCore(playlistPath, candidateCodePages);
    }

    private static StandalonePlaylistSnapshot LoadCore(string playlistPath, int[]? candidateCodePages)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(playlistPath);
        string fullPlaylistPath = Path.GetFullPath(playlistPath);
        var info = new FileInfo(fullPlaylistPath);
        if (!info.Exists) throw new FileNotFoundException("Playlist fileが見つかりません。", fullPlaylistPath);
        if (info.Length <= 0 || info.Length > MaximumFileSizeBytes)
            throw new InvalidDataException("Playlist fileのsizeが不正です。");

        byte[] bytes = File.ReadAllBytes(fullPlaylistPath);
        string extension = Path.GetExtension(fullPlaylistPath);
        bool isM3u8 = extension.Equals(".m3u8", StringComparison.OrdinalIgnoreCase);
        if (isM3u8 || HasUtf8Bom(bytes))
        {
            return ParseSnapshot(DecodeUtf8(bytes, allowBom: true), fullPlaylistPath);
        }

        try
        {
            return ParseSnapshot(StrictUtf8.GetString(bytes), fullPlaylistPath);
        }
        catch (DecoderFallbackException)
        {
            return ParseLegacyCandidates(bytes, fullPlaylistPath, candidateCodePages ?? GetDefaultLegacyCodePages());
        }
    }

    private static StandalonePlaylistSnapshot ParseLegacyCandidates(
        byte[] bytes,
        string playlistPath,
        IEnumerable<int> candidateCodePages)
    {
        var candidates = new List<(int CodePage, ParsedPlaylist Playlist)>();
        var decodeErrors = new List<Exception>();
        foreach (int codePage in candidateCodePages.Distinct())
        {
            try
            {
                string text = GetStrictCodePage(codePage).GetString(bytes);
                ParsedPlaylist playlist = ParseContent(text, playlistPath);
                candidates.Add((codePage, playlist));
            }
            catch (Exception ex) when (ex is DecoderFallbackException or InvalidDataException)
            {
                decodeErrors.Add(ex);
            }
        }

        if (candidates.Count == 0)
        {
            string detail = decodeErrors.LastOrDefault()?.Message
                ?? "No supported legacy code page produced a valid playlist.";
            throw new LegacyTextEncodingException(
                LegacyTextEncodingFailureKind.Unsupported,
                detail);
        }

        int? existingReferenceCandidateIndex = FindUniqueExistingReferenceCandidateIndex(
            candidates,
            candidate => candidate.Playlist.Items.Select(item => item.Path),
            (left, right) => HasSharedPathMetadataDifference(left.Playlist, right.Playlist));
        if (existingReferenceCandidateIndex is int selectedCandidateIndex)
        {
            candidates = [candidates[selectedCandidateIndex]];
        }

        ParsedPlaylist first = candidates[0].Playlist;
        if (candidates.Skip(1).Any(candidate => !EquivalentContent(first, candidate.Playlist)))
        {
            throw new LegacyTextEncodingException(
                LegacyTextEncodingFailureKind.Ambiguous,
                "Strict legacy code-page candidates produce different playlist paths or metadata.",
                candidates.Select(candidate => candidate.CodePage));
        }

        // Keep CP932 compatibility only when all strict decodes produce the same playlist content.
        var selected = candidates.FirstOrDefault(candidate => candidate.CodePage == 932);
        return CreateSnapshot(selected.Playlist ?? first);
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

    private static bool HasSharedPathMetadataDifference(ParsedPlaylist left, ParsedPlaylist right)
    {
        Dictionary<string, string?[]> rightTitlesByPath = right.Items
            .GroupBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Select(item => item.DisplayTitle).ToArray(), StringComparer.OrdinalIgnoreCase);

        foreach (IGrouping<string, ParsedEntry> group in left.Items.GroupBy(item => item.Path, StringComparer.OrdinalIgnoreCase))
        {
            if (!rightTitlesByPath.TryGetValue(group.Key, out string?[]? rightTitles))
            {
                continue;
            }

            string?[] leftTitles = group.Select(item => item.DisplayTitle).ToArray();
            if (!leftTitles.SequenceEqual(rightTitles, StringComparer.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    internal static string? TryFormatLegacyCandidatePreview(string playlistPath, int codePage)
    {
        if (string.IsNullOrWhiteSpace(playlistPath) || codePage <= 0)
        {
            return null;
        }

        try
        {
            string fullPath = Path.GetFullPath(playlistPath);
            byte[] bytes = File.ReadAllBytes(fullPath);
            string text = GetStrictCodePage(codePage).GetString(bytes);
            ParsedPlaylist playlist = ParseContent(text, fullPath);
            if (playlist.Items.Count == 0)
            {
                return null;
            }

            string playlistDirectory = Path.GetDirectoryName(fullPath)
                ?? throw new InvalidDataException("Playlist fileのdirectoryを解決できません。");
            return string.Join(" / ", playlist.Items.Take(2).Select(item =>
            {
                string relativePath = Path.GetRelativePath(playlistDirectory, item.Path);
                return !string.IsNullOrWhiteSpace(item.DisplayTitle)
                    && !string.Equals(item.DisplayTitle, Path.GetFileNameWithoutExtension(item.Path), StringComparison.Ordinal)
                    ? $"{item.DisplayTitle} ({relativePath})"
                    : relativePath;
            }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException or InvalidDataException)
        {
            return null;
        }
    }

    private static StandalonePlaylistSnapshot ParseSnapshot(string text, string playlistPath)
        => CreateSnapshot(ParseContent(text, playlistPath));

    private static ParsedPlaylist ParseContent(string text, string playlistPath)
    {
        string baseDirectory = Path.GetDirectoryName(playlistPath)
            ?? throw new InvalidDataException("Playlist fileのdirectoryを解決できません。");
        var items = new List<ParsedEntry>();
        string? pendingTitle = null;
        using var reader = new StringReader(text.TrimStart('\uFEFF'));
        string? line;
        int lineNumber = 0;
        while ((line = reader.ReadLine()) is not null)
        {
            lineNumber++;
            string entry = line.Trim();
            if (entry.Length == 0) continue;
            if (entry.StartsWith("#EXTINF:", StringComparison.OrdinalIgnoreCase))
            {
                int comma = entry.IndexOf(',');
                pendingTitle = comma >= 0 && comma + 1 < entry.Length ? entry[(comma + 1)..].Trim() : null;
                continue;
            }
            if (entry.StartsWith('#')) continue;

            string resolvedPath;
            try { resolvedPath = Path.GetFullPath(entry, baseDirectory); }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
            {
                throw InvalidEntry(lineNumber, $"pathを解決できません: {ex.Message}", ex);
            }

            items.Add(new ParsedEntry(resolvedPath, pendingTitle, lineNumber));
            pendingTitle = null;
        }

        return new ParsedPlaylist(items.AsReadOnly());
    }

    private static StandalonePlaylistSnapshot CreateSnapshot(ParsedPlaylist parsed)
    {
        var items = new List<StandaloneMediaItem>(parsed.Items.Count);
        foreach (ParsedEntry entry in parsed.Items)
        {
            if (!StandaloneMediaCatalog.TryClassify(entry.Path, out StandaloneMediaItem? item, out string reason)
                || item is null)
            {
                throw InvalidEntry(entry.LineNumber, $"媒体参照を確認できません: {reason}");
            }
            if (entry.DisplayTitle is { Length: > 0 }) item = item with { DisplayTitle = entry.DisplayTitle };
            items.Add(item);
        }

        int selectedIndex = items.Count == 0 ? -1 : 0;
        return new StandalonePlaylistSnapshot(items.AsReadOnly(), selectedIndex);
    }

    private static bool EquivalentContent(ParsedPlaylist left, ParsedPlaylist right)
        => left.Items.Count == right.Items.Count
            && left.Items.Zip(right.Items).All(pair =>
                string.Equals(pair.First.Path, pair.Second.Path, StringComparison.OrdinalIgnoreCase)
                && string.Equals(pair.First.DisplayTitle, pair.Second.DisplayTitle, StringComparison.Ordinal));

    private static string DecodeUtf8(byte[] bytes, bool allowBom)
    {
        int offset = allowBom && HasUtf8Bom(bytes) ? 3 : 0;
        return StrictUtf8.GetString(bytes, offset, bytes.Length - offset);
    }

    private static bool HasUtf8Bom(byte[] bytes)
        => bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;

    private static int GetActiveAnsiCodePage()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(0).CodePage;
    }

    private static int[] GetDefaultLegacyCodePages() => [932, GetActiveAnsiCodePage()];

    private static Encoding GetStrictCodePage(int codePage)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(codePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    }

    private static InvalidDataException InvalidEntry(int line, string reason, Exception? inner = null)
        => new($"Playlist {line}行目: {reason}", inner);
}
