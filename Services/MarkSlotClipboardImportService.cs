using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using MidFD.Models;

namespace MidFD.Services;

public enum MarkSlotClipboardImportFailureReason
{
    None,
    KdslResultNotFound,
    MultipleKdslResults,
    KdslResultFenceUnclosed,
    NoChangesDeclared,
    MalformedChangeSection,
    NoExplicitFiles,
    NoValidExistingFiles,
    InvalidEntriesDetected,
    RepositoryRootUnavailable
}

public sealed record MarkSlotClipboardImportResult(
    IReadOnlyList<string> Paths,
    int SyntaxInvalidEntryCount,
    int MissingFileCount,
    int OutsideRepositoryPathCount,
    int DirectoryPathCount,
    int DuplicatePathCount,
    bool IsSuccess,
    MarkSlotClipboardImportFailureReason FailureReason,
    int IgnoredEarlierResultCount = 0,
    IReadOnlyList<string>? UnresolvedPaths = null,
    IReadOnlyList<MarkSlotClipboardEntryDiagnostic>? EntryDiagnostics = null,
    int? DeclaredCount = null,
    int ListedEntryCount = 0)
{
    public int AmbiguousEntryCount => EntryDiagnostics?.Count(static entry =>
        entry.Kind == MarkSlotClipboardEntryDiagnosticKind.Ambiguous) ?? 0;
    public int RecoveredEntryCount => EntryDiagnostics?.Count(static entry =>
        entry.Kind == MarkSlotClipboardEntryDiagnosticKind.RecoveredDescription) ?? 0;
    public int FatalCount => SyntaxInvalidEntryCount + OutsideRepositoryPathCount + AmbiguousEntryCount;
    public int ExcludedCount => MissingFileCount + DirectoryPathCount + DuplicatePathCount;
    public bool CountMismatch => DeclaredCount.HasValue && DeclaredCount.Value != ListedEntryCount;
    public int InvalidPathCount => SyntaxInvalidEntryCount
        + MissingFileCount
        + OutsideRepositoryPathCount
        + DirectoryPathCount
        + AmbiguousEntryCount;
}

public static class MarkSlotClipboardImportService
{
    public static MarkSlotClipboardImportResult Extract(
        string? text,
        string? currentDirectory = null,
        string? repositoryRoot = null,
        string? applicationDirectory = null)
    {
        _ = currentDirectory;
        _ = applicationDirectory;

        CanonicalBlockResult canonical = ExtractCanonicalBlock(text);
        if (canonical.FailureReason.HasValue)
        {
            return Failure(
                canonical.FailureReason.Value,
                canonical.IgnoredEarlierResultCount,
                new[] { CreateGlobalDiagnostic(canonical.FailureKind!.Value, canonical.FailureRawLine, canonical.FailureLineNumber) });
        }

        string[] lines = canonical.Text!.Split('\n');
        int[] sourceLineNumbers = canonical.SourceLineNumbers!;
        string? root = null;
        if (!string.IsNullOrWhiteSpace(repositoryRoot))
        {
            try
            {
                root = NormalizeRepositoryRoot(repositoryRoot);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException)
            {
                // Keep the change-section diagnostic distinct from an invalid repository root.
            }
        }

        ChangeSection? changeSection = FindChangeSection(lines, root);
        if (changeSection == null)
        {
            int malformedIndex = Array.FindIndex(lines, 1, IsMalformedChangeHeader);
            if (malformedIndex >= 0)
            {
                return Failure(
                    MarkSlotClipboardImportFailureReason.MalformedChangeSection,
                    canonical.IgnoredEarlierResultCount,
                    new[] { CreateGlobalDiagnostic(
                        MarkSlotClipboardEntryDiagnosticKind.MalformedChangeSection,
                        lines[malformedIndex],
                        sourceLineNumbers[malformedIndex]) });
            }

            return Failure(
                MarkSlotClipboardImportFailureReason.NoChangesDeclared,
                canonical.IgnoredEarlierResultCount,
                new[] { CreateGlobalDiagnostic(
                    MarkSlotClipboardEntryDiagnosticKind.ChangeSectionNotFound,
                    lines[0],
                    sourceLineNumbers[0]) });
        }

        if (root == null)
        {
            int listedWithoutRoot = CountListedEntries(lines, changeSection);
            var diagnostics = new List<MarkSlotClipboardEntryDiagnostic>
            {
                CreateGlobalDiagnostic(
                    MarkSlotClipboardEntryDiagnosticKind.RepositoryRootUnavailable,
                    changeSection.HeaderRaw,
                    changeSection.SourceLineNumber)
            };
            if (changeSection.DeclaredCount is int declaredWithoutRoot && declaredWithoutRoot != listedWithoutRoot)
            {
                diagnostics.Add(CreateCountMismatchDiagnostic(
                    changeSection.HeaderRaw,
                    changeSection.SourceLineNumber,
                    declaredWithoutRoot,
                    listedWithoutRoot));
            }

            return Failure(
                MarkSlotClipboardImportFailureReason.RepositoryRootUnavailable,
                canonical.IgnoredEarlierResultCount,
                diagnostics,
                changeSection.DeclaredCount,
                listedWithoutRoot);
        }

        var paths = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int syntaxInvalidEntryCount = 0;
        int missingFileCount = 0;
        int outsideRepositoryPathCount = 0;
        int directoryPathCount = 0;
        int duplicatePathCount = 0;
        int listedEntryCount = 0;
        bool hasAnyEntries = false;
        var unresolvedPaths = new List<string>();
        var entryDiagnostics = new List<MarkSlotClipboardEntryDiagnostic>();

        if (changeSection.InlineEntry is { } inlineEntry)
        {
            hasAnyEntries = true;
            listedEntryCount++;
            ProcessEntry(inlineEntry, root, paths, seen, unresolvedPaths, entryDiagnostics,
                ref syntaxInvalidEntryCount, ref missingFileCount, ref outsideRepositoryPathCount,
                ref directoryPathCount, ref duplicatePathCount,
                changeSection.SourceLineNumber);
        }

        for (int index = changeSection.HeaderIndex + 1; index < lines.Length; index++)
        {
            string rawLine = lines[index];
            string line = rawLine.Trim();
            if (IsChangeMetadataLine(rawLine, root))
            {
                continue;
            }

            if (IsSectionBoundary(rawLine, root))
            {
                break;
            }

            if (line.Length == 0 || IsCodeFence(line))
            {
                continue;
            }

            hasAnyEntries = true;
            listedEntryCount++;
            ProcessEntry(rawLine, root, paths, seen, unresolvedPaths, entryDiagnostics,
                ref syntaxInvalidEntryCount, ref missingFileCount, ref outsideRepositoryPathCount,
                ref directoryPathCount, ref duplicatePathCount,
                sourceLineNumbers[index]);
        }

        if (!hasAnyEntries)
        {
            return Failure(
                MarkSlotClipboardImportFailureReason.NoExplicitFiles,
                canonical.IgnoredEarlierResultCount,
                new[] { CreateGlobalDiagnostic(
                    MarkSlotClipboardEntryDiagnosticKind.NoFilesListed,
                    changeSection.HeaderRaw,
                    changeSection.SourceLineNumber) },
                changeSection.DeclaredCount,
                0,
                syntaxInvalidEntryCount);
        }

        if (changeSection.DeclaredCount is int declaredCount && declaredCount != listedEntryCount)
        {
            entryDiagnostics.Add(CreateCountMismatchDiagnostic(
                changeSection.HeaderRaw,
                changeSection.SourceLineNumber,
                declaredCount,
                listedEntryCount));
        }

        int fatalCount = syntaxInvalidEntryCount + outsideRepositoryPathCount
            + entryDiagnostics.Count(static entry => entry.Kind == MarkSlotClipboardEntryDiagnosticKind.Ambiguous);
        bool isSuccess = fatalCount == 0 && paths.Count > 0;

        MarkSlotClipboardImportFailureReason failureReason = MarkSlotClipboardImportFailureReason.None;
        if (!isSuccess)
        {
            if (fatalCount > 0)
            {
                failureReason = MarkSlotClipboardImportFailureReason.InvalidEntriesDetected;
            }
            else if (paths.Count == 0)
            {
                failureReason = MarkSlotClipboardImportFailureReason.NoValidExistingFiles;
            }
        }

        return new MarkSlotClipboardImportResult(
            paths,
            syntaxInvalidEntryCount,
            missingFileCount,
            outsideRepositoryPathCount,
            directoryPathCount,
            duplicatePathCount,
            isSuccess,
            failureReason,
            canonical.IgnoredEarlierResultCount,
            unresolvedPaths,
            entryDiagnostics,
            changeSection.DeclaredCount,
            listedEntryCount);
    }

    private static void ProcessEntry(
        string rawEntry,
        string repositoryRoot,
        List<string> paths,
        HashSet<string> seen,
        List<string> unresolvedPaths,
        List<MarkSlotClipboardEntryDiagnostic> diagnostics,
        ref int syntaxInvalidEntryCount,
        ref int missingFileCount,
        ref int outsideRepositoryPathCount,
        ref int directoryPathCount,
        ref int duplicatePathCount,
        int lineNumber)
    {
        EntryResolution resolution = ResolveEntry(rawEntry, repositoryRoot);
        if (resolution.IsRecovered)
        {
            diagnostics.Add(new MarkSlotClipboardEntryDiagnostic(
                rawEntry,
                MarkSlotClipboardEntryDiagnosticKind.RecoveredDescription,
                resolution.CandidatePath,
                lineNumber,
                "明示された注釈を除き、既存fileとして一意に解決しました。"));
        }

        switch (resolution.Kind)
        {
            case EntryResolutionKind.File:
            {
                string fullPath = resolution.FullPath!;
                string identity = PathTextIntakeService.CanonicalIdentity(fullPath);
                if (seen.Add(identity))
                {
                    paths.Add(fullPath);
                }
                else
                {
                    duplicatePathCount++;
                    diagnostics.Add(new MarkSlotClipboardEntryDiagnostic(
                        rawEntry,
                        MarkSlotClipboardEntryDiagnosticKind.Duplicate,
                        resolution.CandidatePath,
                        lineNumber,
                        "同じfileがこの変更欄ですでに列挙されています。"));
                }
                break;
            }
            case EntryResolutionKind.Directory:
                directoryPathCount++;
                unresolvedPaths.Add(resolution.CandidatePath!);
                diagnostics.Add(new MarkSlotClipboardEntryDiagnostic(
                    rawEntry,
                    MarkSlotClipboardEntryDiagnosticKind.Directory,
                    resolution.CandidatePath,
                    lineNumber,
                    "対象はdirectoryです。Markできる既存fileを指定してください。"));
                break;
            case EntryResolutionKind.Missing:
                missingFileCount++;
                unresolvedPaths.Add(resolution.CandidatePath!);
                diagnostics.Add(new MarkSlotClipboardEntryDiagnostic(
                    rawEntry,
                    MarkSlotClipboardEntryDiagnosticKind.MissingFile,
                    resolution.CandidatePath,
                    lineNumber,
                    "repository内にfileが見つかりません。pathまたは削除済みfileか確認してください."));
                break;
            case EntryResolutionKind.OutsideRepository:
                outsideRepositoryPathCount++;
                diagnostics.Add(new MarkSlotClipboardEntryDiagnostic(
                    rawEntry,
                    MarkSlotClipboardEntryDiagnosticKind.OutsideRepository,
                    resolution.CandidatePath,
                    lineNumber,
                    "repository外または絶対pathです。repository相対pathを指定してください。"));
                break;
            case EntryResolutionKind.Ambiguous:
                diagnostics.Add(new MarkSlotClipboardEntryDiagnostic(
                    rawEntry,
                    MarkSlotClipboardEntryDiagnosticKind.Ambiguous,
                    resolution.CandidatePath,
                    lineNumber,
                    "pathを一意に判定できません。1行に1fileだけを記載してください。"));
                break;
            default:
                syntaxInvalidEntryCount++;
                diagnostics.Add(new MarkSlotClipboardEntryDiagnostic(
                    rawEntry,
                    MarkSlotClipboardEntryDiagnosticKind.SyntaxInvalid,
                    resolution.CandidatePath,
                    lineNumber,
                    "path形式を解釈できません。repository相対fileを1行に1つ記載してください。"));
                break;
        }
    }

    private static EntryResolution ResolveEntry(string rawEntry, string repositoryRoot)
    {
        string value = StripMarkdownListPrefix(rawEntry.Trim());

        if (value.Length == 0)
        {
            return EntryResolution.Syntax(rawEntry);
        }

        bool escapedCodeSpan = value.StartsWith("\\`", StringComparison.Ordinal);
        if (value.StartsWith('`') || escapedCodeSpan)
        {
            string delimiter = escapedCodeSpan ? "\\`" : "`";
            int contentStart = delimiter.Length;
            int close = value.IndexOf(delimiter, contentStart, StringComparison.Ordinal);
            if (close <= contentStart)
            {
                return EntryResolution.Syntax(rawEntry);
            }

            string codePath = value[contentStart..close];
            string suffix = value[(close + delimiter.Length)..];
            if (codePath.Contains('`') || suffix.Contains('`') || !HasValidCodeSpanSuffix(suffix))
            {
                return EntryResolution.Syntax(rawEntry, codePath);
            }

            if (!string.IsNullOrWhiteSpace(suffix)
                && HasExistingPathInterpretation(suffix.Trim(), repositoryRoot))
            {
                return EntryResolution.AmbiguousEntry(rawEntry);
            }

            EntryResolution codeResolution = EvaluatePath(codePath, repositoryRoot);
            return string.IsNullOrWhiteSpace(suffix)
                ? codeResolution
                : codeResolution with { IsRecovered = true };
        }

        if (value.Contains('`'))
        {
            return EntryResolution.Syntax(rawEntry, value);
        }

        // 完全一致する既存file／directoryを最優先し、file名内の空白・括弧・ハイフンを保持する。
        EntryResolution exact = EvaluatePath(value, repositoryRoot);
        if (exact.Kind is EntryResolutionKind.File or EntryResolutionKind.Directory)
        {
            return exact;
        }

        if (HasMultipleExistingPathParts(value, repositoryRoot))
        {
            return EntryResolution.AmbiguousEntry(rawEntry);
        }

        List<string> candidates = GetExplanationPathCandidates(value);
        if (candidates.Count == 0)
        {
            return exact;
        }

        List<EntryResolution> evaluated = candidates
            .Distinct(StringComparer.Ordinal)
            .Select(candidate => EvaluatePath(candidate, repositoryRoot))
            .ToList();
        List<EntryResolution> existing = evaluated
            .Where(static candidate => candidate.Kind is EntryResolutionKind.File or EntryResolutionKind.Directory)
            .GroupBy(static candidate => candidate.FullPath, StringComparer.OrdinalIgnoreCase)
            .Select(static group => group.First())
            .ToList();

        if (existing.Count > 1)
        {
            return EntryResolution.AmbiguousEntry(rawEntry);
        }

        if (existing.Count == 1)
        {
            return existing[0] with { IsRecovered = true };
        }

        List<EntryResolution> safeCandidates = evaluated
            .Where(static candidate => candidate.Kind is EntryResolutionKind.Missing or EntryResolutionKind.File or EntryResolutionKind.Directory)
            .GroupBy(static candidate => candidate.CandidatePath, StringComparer.OrdinalIgnoreCase)
            .Select(static group => group.First())
            .ToList();
        if (safeCandidates.Count == 1)
        {
            return safeCandidates[0] with { IsRecovered = true };
        }

        if (safeCandidates.Count > 1)
        {
            return EntryResolution.AmbiguousEntry(rawEntry);
        }

        EntryResolution? outside = evaluated.FirstOrDefault(static candidate =>
            candidate.Kind == EntryResolutionKind.OutsideRepository);
        return outside ?? exact;
    }

    private static string StripMarkdownListPrefix(string value)
    {
        int prefixLength = 0;
        if (value.Length >= 2
            && value[0] == '\\'
            && (value[1] is '-' or '*' or '+'))
        {
            prefixLength = 2;
        }
        else if (value.Length >= 1 && (value[0] is '-' or '*' or '+'))
        {
            prefixLength = 1;
        }
        else
        {
            int index = 0;
            while (index < value.Length && char.IsDigit(value[index]))
            {
                index++;
            }

            if (index > 0 && index < value.Length && (value[index] is '.' or ')'))
            {
                prefixLength = index + 1;
            }
        }

        if (prefixLength == 0 || prefixLength >= value.Length || !char.IsWhiteSpace(value[prefixLength]))
        {
            return value;
        }

        return value[(prefixLength + 1)..].TrimStart();
    }

    private static bool HasValidCodeSpanSuffix(string suffix)
    {
        if (string.IsNullOrWhiteSpace(suffix))
        {
            return true;
        }

        char first = suffix[0];
        return char.IsWhiteSpace(first) || first is '：' or ':' or '—' or '-' or '（' or '(';
    }

    private static bool HasMultipleExistingPathParts(string value, string repositoryRoot)
    {
        foreach (string separator in new[] { ", ", "; ", "、" })
        {
            int index = value.IndexOf(separator, StringComparison.Ordinal);
            if (index <= 0 || index + separator.Length >= value.Length)
            {
                continue;
            }

            EntryResolution left = EvaluatePath(value[..index].Trim(), repositoryRoot);
            EntryResolution right = EvaluatePath(value[(index + separator.Length)..].Trim(), repositoryRoot);
            if (left.Kind == EntryResolutionKind.File && right.Kind == EntryResolutionKind.File
                && !string.Equals(left.FullPath, right.FullPath, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static List<string> GetExplanationPathCandidates(string value)
    {
        var candidates = new List<string>();
        AddSeparatedCandidates(value, "：", candidates);
        AddColonExplanationCandidates(value, candidates);
        AddHashExplanationCandidates(value, candidates);
        AddSpacedSeparatorCandidates(value, " — ", candidates);
        AddSpacedSeparatorCandidates(value, " - ", candidates);
        AddParenthesizedDescriptionCandidates(value, "（", "）", candidates);
        AddParenthesizedDescriptionCandidates(value, "(", ")", candidates);
        return candidates;
    }

    private static void AddColonExplanationCandidates(string value, List<string> candidates)
    {
        for (int index = value.IndexOf(':'); index >= 0; index = value.IndexOf(':', index + 1))
        {
            if (index <= 0 || index + 1 >= value.Length || !char.IsWhiteSpace(value[index + 1]))
            {
                continue;
            }

            string prefix = value[..index].TrimEnd();
            string suffix = value[(index + 1)..].Trim();
            if (prefix.Length > 0 && suffix.Length > 0)
            {
                candidates.Add(prefix);
            }
        }
    }

    private static void AddHashExplanationCandidates(string value, List<string> candidates)
    {
        for (int index = value.IndexOf('#'); index >= 0; index = value.IndexOf('#', index + 1))
        {
            if (index <= 0 || index + 1 >= value.Length || !char.IsWhiteSpace(value[index - 1]))
            {
                continue;
            }

            string prefix = value[..index].TrimEnd();
            string suffix = value[(index + 1)..].Trim();
            if (prefix.Length > 0 && suffix.Length > 0)
            {
                candidates.Add(prefix);
            }
        }
    }

    private static bool HasExistingPathInterpretation(string value, string repositoryRoot)
    {
        EntryResolution exact = EvaluatePath(value, repositoryRoot);
        if (exact.Kind is EntryResolutionKind.File or EntryResolutionKind.Directory)
        {
            return true;
        }

        // Only reuse the existing explicit description delimiters. Do not search arbitrary prose for path fragments.
        return GetExplanationPathCandidates(value)
            .Distinct(StringComparer.Ordinal)
            .Select(candidate => EvaluatePath(candidate, repositoryRoot))
            .Any(static candidate =>
                candidate.Kind is EntryResolutionKind.File or EntryResolutionKind.Directory);
    }

    private static void AddSeparatedCandidates(string value, string separator, List<string> candidates)
    {
        int start = 0;
        while ((start = value.IndexOf(separator, start, StringComparison.Ordinal)) >= 0)
        {
            int split = start;
            string suffix = value[(split + separator.Length)..].Trim();
            string prefix = value[..split].Trim();
            if (prefix.Length > 0 && suffix.Length > 0)
            {
                candidates.Add(prefix);
            }
            start += separator.Length;
        }
    }

    private static void AddSpacedSeparatorCandidates(string value, string separator, List<string> candidates)
    {
        int start = 0;
        while ((start = value.IndexOf(separator, start, StringComparison.Ordinal)) >= 0)
        {
            string prefix = value[..start].Trim();
            string suffix = value[(start + separator.Length)..].Trim();
            if (prefix.Length > 0 && suffix.Length > 0)
            {
                candidates.Add(prefix);
            }
            start += separator.Length;
        }
    }

    private static void AddParenthesizedDescriptionCandidates(
        string value,
        string opening,
        string closing,
        List<string> candidates)
    {
        int start = value.IndexOf(opening, StringComparison.Ordinal);
        if (start <= 0 || !char.IsWhiteSpace(value[start - 1]) || !value.EndsWith(closing, StringComparison.Ordinal))
        {
            return;
        }

        int contentStart = start + opening.Length;
        int contentLength = value.Length - contentStart - closing.Length;
        if (contentLength > 0 && !string.IsNullOrWhiteSpace(value.Substring(contentStart, contentLength)))
        {
            string prefix = value[..start].TrimEnd();
            if (prefix.Length > 0)
            {
                candidates.Add(prefix);
            }
        }
    }

    private static EntryResolution EvaluatePath(string candidatePath, string repositoryRoot)
    {
        if (candidatePath.Length == 0
            || candidatePath.Contains("...", StringComparison.Ordinal)
            || candidatePath.Contains('…')
            || candidatePath.Any(character => Path.GetInvalidPathChars().Contains(character)
                || character is '*' or '?' or '"' or '<' or '>' or '|'))
        {
            return EntryResolution.Syntax(candidatePath, candidatePath);
        }

        string[] segments = candidatePath.Split(new[] { '/', '\\' }, StringSplitOptions.None);
        if (segments.Any(static segment => segment is "." or ".."))
        {
            return EntryResolution.Outside(candidatePath);
        }

        if (Path.IsPathRooted(candidatePath))
        {
            return EntryResolution.Outside(candidatePath);
        }

        if (candidatePath.Contains(':'))
        {
            return EntryResolution.Syntax(candidatePath, candidatePath);
        }

        try
        {
            string fullPath = Path.GetFullPath(Path.Combine(repositoryRoot, candidatePath));
            string prefix = repositoryRoot.EndsWith(Path.DirectorySeparatorChar)
                || repositoryRoot.EndsWith(Path.AltDirectorySeparatorChar)
                ? repositoryRoot
                : repositoryRoot + Path.DirectorySeparatorChar;
            if (!fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return EntryResolution.Outside(candidatePath);
            }

            if (Directory.Exists(fullPath))
            {
                return EntryResolution.Directory(candidatePath, fullPath);
            }

            return File.Exists(fullPath)
                ? EntryResolution.File(candidatePath, fullPath)
                : EntryResolution.Missing(candidatePath, fullPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
            return EntryResolution.Outside(candidatePath);
        }
    }

    private static ChangeSection? FindChangeSection(string[] lines, string? repositoryRoot)
    {
        for (int index = 1; index < lines.Length; index++)
        {
            string line = lines[index].Trim();
            if (!TryGetChangeHeaderValue(line, out string value))
            {
                continue;
            }

            if (value.Length == 0)
            {
                return new ChangeSection(index, null, null, lines[index], index + 1);
            }

            if (IsChangeCountHeader(value))
            {
                if (!TryParseChangeCountHeader(value, out int declaredCount))
                {
                    // An out-of-range count is malformed, not a reason to reinterpret the section.
                    return null;
                }

                return new ChangeSection(index, null, declaredCount, lines[index], index + 1);
            }

            if (repositoryRoot != null)
            {
                EntryResolution inline = ResolveEntry(value, repositoryRoot);
                if (inline.Kind == EntryResolutionKind.File)
                {
                    return new ChangeSection(index, value, null, lines[index], index + 1);
                }
            }

            if (IsRunChangedHeader(value))
            {
                int? declaredRunChangedCount = TryParseRunChangedCount(value, out int runChangedCount)
                    ? runChangedCount
                    : null;
                return new ChangeSection(index, null, declaredRunChangedCount, lines[index], index + 1);
            }
        }

        return null;
    }

    private static bool IsRunChangedHeader(string value)
        => Regex.IsMatch(
            value,
            @"^RunChanged(?:\b|\s|[（(:：])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static bool TryParseRunChangedCount(string value, out int count)
    {
        count = 0;
        Match match = Regex.Match(
            value,
            @"(?<!\w)(?<count>\d+)\s*(?:paths?|files?|件)(?!\w)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success
            && int.TryParse(match.Groups["count"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out count);
    }

    private static bool TryGetChangeHeaderValue(string line, out string value)
    {
        value = string.Empty;
        if (!line.StartsWith("変更", StringComparison.Ordinal) || line.Length <= "変更".Length)
        {
            return false;
        }

        string remainder = line["変更".Length..].TrimStart();
        if (remainder.Length == 0 || remainder[0] is not (':' or '：'))
        {
            return false;
        }

        value = remainder[1..].Trim();
        return true;
    }

    private static bool IsChangeCountHeader(string value)
        => Regex.IsMatch(
            value,
            @"^\d+\s*(?:path(?:s)?|files?|件)(?:\s*[（(].*[）)])?[。.]?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static bool TryParseChangeCountHeader(string value, out int declaredCount)
    {
        declaredCount = 0;
        Match match = Regex.Match(
            value,
            @"^(?<count>\d+)\s*(?:path(?:s)?|files?|件)(?:\s*[（(].*[）)])?[。.]?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success
            && int.TryParse(match.Groups["count"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out declaredCount);
    }

    private enum EntryResolutionKind
    {
        File,
        Directory,
        Missing,
        SyntaxInvalid,
        OutsideRepository,
        Ambiguous
    }

    private sealed record EntryResolution(
        EntryResolutionKind Kind,
        string? CandidatePath,
        string? FullPath = null,
        bool IsRecovered = false)
    {
        public static EntryResolution File(string candidate, string fullPath) =>
            new(EntryResolutionKind.File, candidate, fullPath);
        public static EntryResolution Directory(string candidate, string fullPath) =>
            new(EntryResolutionKind.Directory, candidate, fullPath);
        public static EntryResolution Missing(string candidate, string fullPath) =>
            new(EntryResolutionKind.Missing, candidate, fullPath);
        public static EntryResolution Syntax(string? rawEntry, string? candidate = null) =>
            new(EntryResolutionKind.SyntaxInvalid, candidate ?? rawEntry);
        public static EntryResolution Outside(string candidate) =>
            new(EntryResolutionKind.OutsideRepository, candidate);
        public static EntryResolution AmbiguousEntry(string rawEntry) =>
            new(EntryResolutionKind.Ambiguous, rawEntry);
    }

    private sealed record ChangeSection(
        int HeaderIndex,
        string? InlineEntry,
        int? DeclaredCount,
        string HeaderRaw,
        int SourceLineNumber);

    private static MarkSlotClipboardImportResult Failure(
        MarkSlotClipboardImportFailureReason reason,
        int ignoredEarlierResultCount = 0,
        IReadOnlyList<MarkSlotClipboardEntryDiagnostic>? diagnostics = null,
        int? declaredCount = null,
        int listedEntryCount = 0,
        int syntaxInvalidEntryCount = 0)
        => new(
            Array.Empty<string>(),
            syntaxInvalidEntryCount,
            0,
            0,
            0,
            0,
            false,
            reason,
            ignoredEarlierResultCount,
            EntryDiagnostics: diagnostics,
            DeclaredCount: declaredCount,
            ListedEntryCount: listedEntryCount);

    private static MarkSlotClipboardEntryDiagnostic CreateGlobalDiagnostic(
        MarkSlotClipboardEntryDiagnosticKind kind,
        string? rawEntry,
        int? lineNumber)
    {
        string message = kind switch
        {
            MarkSlotClipboardEntryDiagnosticKind.ResultNotFound => "KDSL_RESULT:がありません。R1形式の結果を貼り付けてください。",
            MarkSlotClipboardEntryDiagnosticKind.ResultFenceUnclosed => "KDSL_RESULTを囲むコードfenceが閉じていません。閉じfenceを含めて貼り付けてください。",
            MarkSlotClipboardEntryDiagnosticKind.ChangeSectionNotFound => "最新RESULTに変更欄がありません。変更対象がない場合はそのまま、対象がある場合は変更:の後にfileを列挙してください。",
            MarkSlotClipboardEntryDiagnosticKind.MalformedChangeSection => "変更欄を認識できません。変更: RunChanged（HEAD …）または変更: <件数> pathの後にfileを列挙してください。",
            MarkSlotClipboardEntryDiagnosticKind.NoFilesListed => "変更欄にfileがありません。変更:の次行からrepository相対pathを1行に1つ列挙してください。",
            MarkSlotClipboardEntryDiagnosticKind.RepositoryRootUnavailable => "repository rootを判定できないため照合できません。MidFD repository内から再度取り込んでください。",
            _ => "入力内容を確認してください。"
        };
        return new MarkSlotClipboardEntryDiagnostic(
            string.IsNullOrWhiteSpace(rawEntry) ? "（入力なし）" : rawEntry,
            kind,
            LineNumber: lineNumber,
            Message: message);
    }

    private static MarkSlotClipboardEntryDiagnostic CreateCountMismatchDiagnostic(
        string rawEntry,
        int lineNumber,
        int declaredCount,
        int listedEntryCount)
        => new(
            rawEntry,
            MarkSlotClipboardEntryDiagnosticKind.CountMismatch,
            LineNumber: lineNumber,
            Message: $"件数不一致です。宣言{declaredCount}件に対し、変更欄の列挙は{listedEntryCount}entryです。file一覧を確認してください。");

    private static int CountListedEntries(string[] lines, ChangeSection section)
    {
        int count = section.InlineEntry == null ? 0 : 1;
        for (int index = section.HeaderIndex + 1; index < lines.Length; index++)
        {
            string rawLine = lines[index];
            string line = rawLine.Trim();
            if (IsChangeMetadataLine(rawLine, repositoryRoot: null))
            {
                continue;
            }

            if (IsSectionBoundary(rawLine, repositoryRoot: null))
            {
                break;
            }

            if (line.Length > 0 && !IsCodeFence(line))
            {
                count++;
            }
        }

        return count;
    }

    private static string NormalizeRepositoryRoot(string repositoryRoot)
    {
        string fullPath = Path.GetFullPath(repositoryRoot.Trim());
        string? filesystemRoot = Path.GetPathRoot(fullPath);
        if (!string.IsNullOrEmpty(filesystemRoot) &&
            string.Equals(fullPath, filesystemRoot, StringComparison.OrdinalIgnoreCase))
        {
            return filesystemRoot;
        }

        return fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private static CanonicalBlockResult ExtractCanonicalBlock(string? text)
    {
        string normalized = (text ?? string.Empty)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');
        string[] lines = normalized.Split('\n');
        var markerIndexes = new List<int>();
        var fences = new List<FenceRange>();
        int? fenceStart = null;
        int fenceLength = 0;

        for (int index = 0; index < lines.Length; index++)
        {
            string line = lines[index].Trim();
            if (string.Equals(line, "KDSL_RESULT:", StringComparison.Ordinal))
            {
                markerIndexes.Add(index);
            }

            if (fenceStart.HasValue)
            {
                if (IsClosingFence(line, fenceLength))
                {
                    fences.Add(new FenceRange(fenceStart.Value, index, fenceLength));
                    fenceStart = null;
                    fenceLength = 0;
                }

                continue;
            }

            if (TryGetOpeningFenceLength(line, out int openingLength))
            {
                fenceStart = index;
                fenceLength = openingLength;
            }
        }

        if (fenceStart.HasValue)
        {
            fences.Add(new FenceRange(fenceStart.Value, lines.Length, fenceLength));
        }

        if (markerIndexes.Count == 0)
        {
            string rawInput = lines.FirstOrDefault(static line => !string.IsNullOrWhiteSpace(line)) ?? string.Empty;
            return new CanonicalBlockResult(
                null,
                MarkSlotClipboardImportFailureReason.KdslResultNotFound,
                0,
                null,
                MarkSlotClipboardEntryDiagnosticKind.ResultNotFound,
                rawInput,
                rawInput.Length == 0 ? 1 : Array.IndexOf(lines, rawInput) + 1);
        }

        int ignoredEarlierResultCount = markerIndexes.Count - 1;
        int markerIndex = markerIndexes.Last();

        FenceRange? containingFence = fences.FirstOrDefault(fence => markerIndex > fence.Start && markerIndex < fence.End);
        if (containingFence != null)
        {
            if (containingFence.End >= lines.Length)
            {
                return new CanonicalBlockResult(
                    null,
                    MarkSlotClipboardImportFailureReason.KdslResultFenceUnclosed,
                    ignoredEarlierResultCount,
                    null,
                    MarkSlotClipboardEntryDiagnosticKind.ResultFenceUnclosed,
                    lines[markerIndex],
                    markerIndex + 1);
            }

            int[] sourceLineNumbers = Enumerable.Range(markerIndex, containingFence.End - markerIndex)
                .Select(static index => index + 1)
                .ToArray();
            return new CanonicalBlockResult(
                string.Join('\n', lines[markerIndex..containingFence.End]),
                null,
                ignoredEarlierResultCount,
                sourceLineNumbers);
        }

        var blockLines = new List<string>();
        var blockLineNumbers = new List<int>();
        for (int index = markerIndex; index < lines.Length; index++)
        {
            FenceRange? fence = fences.FirstOrDefault(candidate => index >= candidate.Start && index <= candidate.End);
            if (fence != null)
            {
                continue;
            }

            blockLines.Add(lines[index]);
            blockLineNumbers.Add(index + 1);
        }

        return new CanonicalBlockResult(
            string.Join('\n', blockLines),
            null,
            ignoredEarlierResultCount,
            blockLineNumbers.ToArray());
    }

    private static bool TryGetOpeningFenceLength(string line, out int length)
    {
        length = 0;
        if (!line.StartsWith("```", StringComparison.Ordinal))
        {
            return false;
        }

        int count = line.TakeWhile(character => character == '`').Count();
        if (count < 3)
        {
            return false;
        }

        string language = line[count..].Trim();
        if (language.Contains('`', StringComparison.Ordinal))
        {
            return false;
        }

        length = count;
        return true;
    }

    private static bool IsClosingFence(string line, int openingLength)
        => line.Length >= openingLength
            && line.All(character => character == '`');

    private sealed record FenceRange(int Start, int End, int Length);

    private sealed record CanonicalBlockResult(
        string? Text,
        MarkSlotClipboardImportFailureReason? FailureReason,
        int IgnoredEarlierResultCount,
        int[]? SourceLineNumbers,
        MarkSlotClipboardEntryDiagnosticKind? FailureKind = null,
        string? FailureRawLine = null,
        int? FailureLineNumber = null);

    private static readonly HashSet<string> KnownSectionKeys = new(StringComparer.Ordinal)
    {
        "状態", "要約", "理由", "検証", "実機", "未確認", "次", "実行", "危険", "commit", "変更"
    };

    private static bool IsSectionBoundary(string rawLine, string? repositoryRoot)
    {
        if (string.IsNullOrWhiteSpace(rawLine))
        {
            return false;
        }

        string line = rawLine.Trim();
        if (IsCodeFence(line))
        {
            return false;
        }

        string pathCandidate = StripMarkdownListPrefix(line);
        if (repositoryRoot != null)
        {
            EntryResolution exact = EvaluatePath(pathCandidate, repositoryRoot);
            if (exact.Kind is EntryResolutionKind.File or EntryResolutionKind.Directory)
            {
                return false;
            }
        }

        if (IsListEntry(line) || line.StartsWith('`') || line.StartsWith("\\`", StringComparison.Ordinal))
        {
            return false;
        }

        if (Regex.IsMatch(line, @"^#{1,6}\s+", RegexOptions.CultureInvariant))
        {
            return true;
        }

        if (KnownSectionKeys.Contains(line))
        {
            return true;
        }

        int colon = line.IndexOfAny(new[] { ':', '：' });
        if (colon <= 0)
        {
            return false;
        }

        string key = line[..colon].Trim();
        if (key.Length == 0 || key.Contains('/', StringComparison.Ordinal) || key.Contains('\\', StringComparison.Ordinal) || key.Contains('.', StringComparison.Ordinal) || key.Contains('`', StringComparison.Ordinal))
        {
            return false;
        }

        if (KnownSectionKeys.Contains(key))
        {
            return true;
        }

        if (repositoryRoot != null
            && GetExplanationPathCandidates(line)
                .Distinct(StringComparer.Ordinal)
                .Select(candidate => EvaluatePath(candidate, repositoryRoot))
                .Any(static candidate => candidate.Kind is EntryResolutionKind.File or EntryResolutionKind.Directory))
        {
            return false;
        }

        if (colon == 1 && char.IsLetter(line[0]) && line.Length > 2 && (line[2] == '\\' || line[2] == '/'))
        {
            return false;
        }

        return true;
    }

    private static bool IsListEntry(string line)
    {
        if (line.Length >= 2 && (line[0] is '-' or '*' or '+') && char.IsWhiteSpace(line[1]))
        {
            return true;
        }

        if (line.Length >= 3
            && line[0] == '\\'
            && (line[1] is '-' or '*' or '+')
            && char.IsWhiteSpace(line[2]))
        {
            return true;
        }

        int index = 0;
        while (index < line.Length && char.IsDigit(line[index]))
        {
            index++;
        }

        return index > 0
            && index + 1 < line.Length
            && (line[index] is '.' or ')')
            && char.IsWhiteSpace(line[index + 1]);
    }

    private static bool IsChangeMetadataLine(string rawLine, string? repositoryRoot)
    {
        string line = rawLine.Trim();
        if (line.Length == 0)
        {
            return false;
        }

        if (repositoryRoot != null)
        {
            EntryResolution exact = EvaluatePath(StripMarkdownListPrefix(line), repositoryRoot);
            if (exact.Kind is EntryResolutionKind.File or EntryResolutionKind.Directory)
            {
                return false;
            }
        }

        return Regex.IsMatch(
                line,
                @"^RunChanged(?:$|\s|[（(:：])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            || Regex.IsMatch(
                line,
                @"^(?:InitialHEAD|FinalHEAD|HEAD)(?:$|\s|[:=（(])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static bool IsCodeFence(string line)
        => line.StartsWith("```", StringComparison.Ordinal);

    private static bool IsMalformedChangeHeader(string line)
    {
        string trimmed = line.Trim();
        if (trimmed.Equals("変更:", StringComparison.Ordinal)
            || !trimmed.StartsWith("変更", StringComparison.Ordinal))
        {
            return false;
        }

        if (TryGetChangeHeaderValue(trimmed, out string value)
            && IsChangeCountHeader(value)
            && TryParseChangeCountHeader(value, out _))
        {
            return false;
        }

        if (TryGetChangeHeaderValue(trimmed, out value) && IsRunChangedHeader(value))
        {
            return false;
        }

        string remainder = trimmed["変更".Length..].TrimStart();
        return remainder.StartsWith(':') || remainder.StartsWith('：');
    }
}
