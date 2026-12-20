using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using MidFD.Models;
using MidFD.Services;

namespace MidFD.Helpers;

/// <summary>
/// Browser 一覧の directory load 前後パイプラインを組み立てる。
/// MainForm 側には UI 最終適用と例外ハンドリングを残す。
/// </summary>
public sealed class BrowserLoadCoordinator
{
    public enum SnapshotPolicy
    {
        RebuildSnapshot,
        ReuseSnapshot
    }

    private DirectorySnapshot? _snapshot;

    private sealed record SnapshotEntry(DirectoryInfo? Directory, FileInfo? File, UncServerShareEntry? NetworkShare = null);
    private sealed record DirectorySnapshot(
        SnapshotKey Key,
        DirectoryInfo? Directory,
        DirectoryResult Result,
        IReadOnlyList<SnapshotEntry> Entries,
        IReadOnlyDictionary<string, bool> PathKinds,
        bool IsServerRoot);

    private sealed record SnapshotKey(
        string Path,
        string FilterPattern,
        bool FilterUseRegex,
        bool ShowHiddenFiles,
        SortKind SortKind,
        bool SortAscending,
        string FilterLockSignature,
        long ShareDataGeneration = -1,
        int SharePhase = -1);

    internal sealed class SnapshotScope : IDisposable
    {
        private BrowserLoadCoordinator? _owner;
        private readonly DirectorySnapshot? _previousSnapshot;
        private bool _committed;

        internal SnapshotScope(BrowserLoadCoordinator owner)
        {
            _owner = owner;
            _previousSnapshot = owner._snapshot;
        }

        internal void Commit()
        {
            ObjectDisposedException.ThrowIf(_owner == null, this);
            _committed = true;
        }

        public void Dispose()
        {
            BrowserLoadCoordinator? owner = _owner;
            if (owner == null)
            {
                return;
            }

            _owner = null;
            if (!_committed)
            {
                owner._snapshot = _previousSnapshot;
            }
        }
    }

    public sealed record DirectoryLoadRequest(
        string TargetPath,
        string? FocusTargetName,
        bool IsHistoryNavigation,
        bool SuppressRecent,
        string CurrentPath,
        int LastIndex,
        string? CurrentItemFullName,
        string FilterPattern,
        bool FilterUseRegex,
        bool ShowHiddenFiles,
        SortKind SortKind,
        bool SortAscending,
        TabFilterLockState? FilterLock,
        string? DateFormat,
        string? SizeFormat,
        bool ShowDirectoryMarker,
        int ItemsPerPage,
        SnapshotPolicy SnapshotPolicy)
    {
        public bool RequireFocusTarget { get; init; }
        public string? TargetTabId { get; init; }
        internal UncServerShareListingState? ServerShareListing { get; init; }
    }

    public sealed record DirectoryLoadResult(
        string NewPath,
        string PreviousPath,
        bool IsReload,
        string? FocusTargetName,
        int LastIndex,
        bool IsHistoryNavigation,
        bool SuppressRecent,
        IReadOnlyList<BrowserItemData> Items,
        int TotalItemCount,
        int RawDirectoryEntryCount,
        int PageStartIndex,
        long EnumerationAndSortMilliseconds,
        long ItemBuildMilliseconds,
        int GeneratedItemCount,
        bool ReusedSnapshot,
        IReadOnlyList<string> StatusMessages)
    {
        public IReadOnlyDictionary<string, bool> SnapshotPathKinds { get; init; } =
            new ReadOnlyDictionary<string, bool>(new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase));

        public bool SnapshotPathKindsAreFresh { get; init; }
        public bool FocusTargetFound { get; init; }
        public int RequestedLastIndex { get; init; }
        public bool IsUncServerRoot { get; init; }
        internal UncServerShareListingPhase? ServerShareListingPhase { get; init; }
        public string? ServerShareErrorMessage { get; init; }
    }

    public void InvalidateSnapshot() => _snapshot = null;

    internal SnapshotScope BeginSnapshotScope() => new(this);

    public bool TryGetCurrentSnapshotTargetPaths(
        string expectedPath,
        bool includeDirectories,
        out IReadOnlyList<string> paths)
    {
        paths = Array.Empty<string>();
        DirectorySnapshot? snapshot = _snapshot;
        if (snapshot == null || snapshot.IsServerRoot || !string.Equals(
                snapshot.Key.Path,
                NormalizeSnapshotPath(expectedPath),
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (SnapshotEntry entry in snapshot.Entries)
        {
            string? path = entry.Directory?.FullName ?? entry.File?.FullName;
            if (path == null || (!includeDirectories && entry.File == null))
            {
                continue;
            }
            if (seen.Add(path))
            {
                result.Add(path);
            }
        }
        paths = result;
        return true;
    }

    public bool TryGetCurrentSnapshotPathKinds(
        string expectedPath,
        out IReadOnlyDictionary<string, bool> pathKinds)
    {
        pathKinds = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        DirectorySnapshot? snapshot = _snapshot;
        if (snapshot == null || snapshot.IsServerRoot || !string.Equals(
                snapshot.Key.Path,
                NormalizeSnapshotPath(expectedPath),
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        pathKinds = snapshot.PathKinds;
        return true;
    }

    public bool TryFindCurrentSnapshotPrefixIndex(
        string expectedPath,
        string prefix,
        out int globalIndex)
    {
        return TryFindCurrentSnapshotPrefixIndex(expectedPath, prefix, startIndex: 0, wrap: false, out globalIndex);
    }

    public bool TryFindCurrentSnapshotPrefixIndex(
        string expectedPath,
        string prefix,
        int startIndex,
        bool wrap,
        out int globalIndex)
    {
        globalIndex = -1;
        if (string.IsNullOrEmpty(prefix))
        {
            return false;
        }

        DirectorySnapshot? snapshot = _snapshot;
        if (snapshot == null || !string.Equals(
                snapshot.Key.Path,
                NormalizeSnapshotPath(expectedPath),
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        int count = snapshot.Entries.Count;
        if (count <= 0)
        {
            return false;
        }

        int clampedStart = Math.Clamp(startIndex, 0, count);
        for (int index = clampedStart; index < count; index++)
        {
            if (IsSnapshotEntryPrefixMatch(snapshot.Entries[index], prefix))
            {
                globalIndex = index;
                return true;
            }
        }

        if (wrap)
        {
            for (int index = 0; index < clampedStart; index++)
            {
                if (IsSnapshotEntryPrefixMatch(snapshot.Entries[index], prefix))
                {
                    globalIndex = index;
                    return true;
                }
            }
        }

        return false;
    }

    internal bool TryResolveCurrentServerShareTarget(
        string expectedServerRoot,
        string? candidatePath,
        out UncServerShareEntry share)
    {
        share = default!;
        if (string.IsNullOrWhiteSpace(candidatePath) ||
            !NetworkPathResolutionPolicy.TryGetUncServerRoot(expectedServerRoot, out string canonicalRoot))
        {
            return false;
        }

        DirectorySnapshot? snapshot = _snapshot;
        if (snapshot == null || !snapshot.IsServerRoot ||
            !string.Equals(snapshot.Key.Path, canonicalRoot, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        foreach (SnapshotEntry entry in snapshot.Entries)
        {
            if (entry.NetworkShare != null &&
                string.Equals(entry.NetworkShare.FullPath, candidatePath, StringComparison.OrdinalIgnoreCase))
            {
                share = entry.NetworkShare;
                return true;
            }
        }

        return false;
    }

    private static string NormalizeSnapshotPath(string path)
    {
        return NetworkPathResolutionPolicy.TryGetUncServerRoot(path, out string serverRoot)
            ? serverRoot
            : new DirectoryInfo(path).FullName;
    }

    private static bool IsSnapshotEntryPrefixMatch(SnapshotEntry entry, string prefix)
    {
        if (entry.Directory == null && entry.File == null && entry.NetworkShare == null)
        {
            return false;
        }

        string? name = entry.Directory?.Name ?? entry.File?.Name ?? entry.NetworkShare?.ShareName;
        return name != null &&
               !string.Equals(name, "..", StringComparison.Ordinal) &&
               name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    public DirectoryLoadResult Execute(DirectoryLoadRequest request)
    {
        if (NetworkPathResolutionPolicy.TryGetUncServerRoot(request.TargetPath, out string serverRoot))
        {
            return ExecuteServerRoot(request, serverRoot);
        }

        var dirInfo = new DirectoryInfo(request.TargetPath);
        string newPath = dirInfo.FullName;
        string previousPath = request.CurrentPath;
        bool isReload = string.Equals(request.CurrentPath, newPath, StringComparison.OrdinalIgnoreCase);
        string? focusTargetName = request.FocusTargetName;

        if (isReload && request.SnapshotPolicy == SnapshotPolicy.RebuildSnapshot && string.IsNullOrEmpty(focusTargetName))
        {
            focusTargetName = request.CurrentItemFullName;
        }

        SnapshotKey key = CreateSnapshotKey(request);
        if (request.SnapshotPolicy == SnapshotPolicy.RebuildSnapshot)
        {
            _snapshot = null;
        }
        bool reusedSnapshot = _snapshot is not null && _snapshot.Key == key;
        DirectoryResult result;
        IReadOnlyList<SnapshotEntry> entries;
        long enumerationMilliseconds;
        if (reusedSnapshot)
        {
            result = _snapshot!.Result;
            entries = _snapshot.Entries;
            enumerationMilliseconds = 0;
        }
        else
        {
            var enumerationStopwatch = Stopwatch.StartNew();
            result = DirectoryProvider.GetSortedEntries(
                request.TargetPath,
                request.FilterPattern,
                request.FilterUseRegex,
                request.ShowHiddenFiles,
                request.SortKind,
                request.SortAscending,
                request.FilterLock);
            enumerationStopwatch.Stop();
            enumerationMilliseconds = enumerationStopwatch.ElapsedMilliseconds;
            entries = BuildSnapshotEntries(
                result,
                dirInfo,
                ShouldIncludeParentEntry(request.TargetPath, request.FilterPattern, request.FilterLock));
            _snapshot = new DirectorySnapshot(
                key,
                dirInfo,
                result,
                entries,
                BuildSnapshotPathKinds(entries),
                IsServerRoot: false);
        }

        int totalItemCount = entries.Count;
        int resolvedFocusIndex = ResolveFocusIndex(entries, focusTargetName);
        int lastIndex = BrowserPageIndex.ClampGlobalIndex(
            resolvedFocusIndex >= 0 ? resolvedFocusIndex : request.LastIndex,
            totalItemCount);
        int pageStart = BrowserPageIndex.GetPageStartForTotal(lastIndex, totalItemCount, request.ItemsPerPage);
        var itemBuildStopwatch = Stopwatch.StartNew();
        List<BrowserItemData> items = BuildItems(entries, request, pageStart);
        itemBuildStopwatch.Stop();
        IReadOnlyList<string> statusMessages = reusedSnapshot
            ? Array.Empty<string>()
            : result.FilterErrorMessages;

        return new DirectoryLoadResult(
            newPath,
            previousPath,
            isReload,
            focusTargetName,
            lastIndex,
            request.IsHistoryNavigation,
            request.SuppressRecent,
            items,
            totalItemCount,
            result.RawDirectoryEntryCount,
            pageStart,
            enumerationMilliseconds,
            itemBuildStopwatch.ElapsedMilliseconds,
            items.Count,
            reusedSnapshot,
            statusMessages)
        {
            SnapshotPathKinds = _snapshot!.PathKinds,
            SnapshotPathKindsAreFresh = !reusedSnapshot,
            FocusTargetFound = resolvedFocusIndex >= 0
        };
    }

    private static SnapshotKey CreateSnapshotKey(DirectoryLoadRequest request)
    {
        TabFilterLockState? filterLock = request.FilterLock;
        string filterLockSignature = filterLock == null
            ? string.Empty
            : string.Join(
                "|",
                filterLock.Enabled,
                filterLock.ExtensionText,
                string.Join(",", filterLock.IncludeExtensions.OrderBy(static value => value, StringComparer.OrdinalIgnoreCase)),
                filterLock.ModifiedFromLocal?.Ticks,
                filterLock.ModifiedToLocal?.Ticks,
                filterLock.GitUnignoredOnly);
        return new SnapshotKey(
            new DirectoryInfo(request.TargetPath).FullName,
            request.FilterPattern,
            request.FilterUseRegex,
            request.ShowHiddenFiles,
            request.SortKind,
            request.SortAscending,
            filterLockSignature);
    }

    internal static bool ShouldIncludeParentEntry(
        string targetPath,
        string filterPattern,
        TabFilterLockState? filterLock)
    {
        if (NetworkPathResolutionPolicy.TryGetUncServerRoot(targetPath, out _))
        {
            return false;
        }

        if (NetworkPathResolutionPolicy.TryGetUncShareRootParent(targetPath, out _, out _))
        {
            return !TabFilterLockService.IsActive(filterPattern, filterLock);
        }

        return new DirectoryInfo(targetPath).Parent != null
            && !TabFilterLockService.IsActive(filterPattern, filterLock);
    }

    private static IReadOnlyList<SnapshotEntry> BuildSnapshotEntries(
        DirectoryResult result,
        DirectoryInfo dirInfo,
        bool includeParent)
    {
        var entries = new List<SnapshotEntry>(result.RawDirectoryEntryCount + 1);
        if (includeParent)
        {
            entries.Add(new SnapshotEntry(null, null));
        }
        entries.AddRange(result.SelectedDirs.Select(static directory => new SnapshotEntry(directory, null)));
        entries.AddRange(result.SelectedFiles.Select(static file => new SnapshotEntry(null, file)));
        return entries;
    }

    private static IReadOnlyDictionary<string, bool> BuildSnapshotPathKinds(IReadOnlyList<SnapshotEntry> entries)
    {
        var pathKinds = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (SnapshotEntry entry in entries)
        {
            if (entry.Directory != null)
            {
                pathKinds[entry.Directory.FullName] = true;
            }
            else if (entry.File != null)
            {
                pathKinds[entry.File.FullName] = false;
            }
        }

        return new ReadOnlyDictionary<string, bool>(pathKinds);
    }

    private static int ResolveFocusIndex(IReadOnlyList<SnapshotEntry> entries, string? focusTargetName)
    {
        if (string.IsNullOrWhiteSpace(focusTargetName))
        {
            return -1;
        }
        for (int index = 0; index < entries.Count; index++)
        {
            SnapshotEntry entry = entries[index];
            if (entry.Directory == null && entry.File == null && focusTargetName == "..")
            {
                return index;
            }
            string? fullName = entry.Directory?.FullName ?? entry.File?.FullName ?? entry.NetworkShare?.FullPath;
            string? name = entry.Directory?.Name ?? entry.File?.Name ?? entry.NetworkShare?.ShareName;
            if (string.Equals(fullName, focusTargetName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, focusTargetName, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }
        return -1;
    }

    private static List<BrowserItemData> BuildItems(
        IReadOnlyList<SnapshotEntry> entries,
        DirectoryLoadRequest request,
        int pageStart)
    {
        var items = new List<BrowserItemData>();
        int pageSize = request.ItemsPerPage > 0 ? request.ItemsPerPage : int.MaxValue;
        int end = Math.Min(entries.Count, pageStart + pageSize);
        for (int logicalIndex = pageStart; logicalIndex < end; logicalIndex++)
        {
            SnapshotEntry entry = entries[logicalIndex];
            if (entry.NetworkShare != null)
            {
                items.Add(BrowserItemDataFactory.CreateNetworkShare(
                    entry.NetworkShare.ShareName,
                    entry.NetworkShare.FullPath,
                    request.ShowDirectoryMarker));
                continue;
            }
            if (entry.Directory == null && entry.File == null)
            {
                items.Add(BrowserItemDataFactory.CreateParent());
                continue;
            }
            if (entry.Directory != null)
            {
                items.Add(BrowserItemDataFactory.CreateDirectory(entry.Directory, request.DateFormat, request.ShowDirectoryMarker));
                continue;
            }
            if (entry.File != null)
            {
                items.Add(BrowserItemDataFactory.CreateFile(entry.File, request.DateFormat, request.SizeFormat));
            }
        }

        return items;
    }

    private DirectoryLoadResult ExecuteServerRoot(DirectoryLoadRequest request, string serverRoot)
    {
        string previousNormalized = NavigationService.NormalizeDirectoryForCompare(request.CurrentPath);
        bool isReload = string.Equals(previousNormalized, serverRoot, StringComparison.OrdinalIgnoreCase);
        string? focusTargetName = request.FocusTargetName;

        if (isReload && request.SnapshotPolicy == SnapshotPolicy.RebuildSnapshot && string.IsNullOrEmpty(focusTargetName))
        {
            focusTargetName = request.CurrentItemFullName;
        }

        UncServerShareListingState listing = request.ServerShareListing ??
            new UncServerShareListingState(
                serverRoot,
                0,
                UncServerShareListingPhase.Loading,
                Array.Empty<UncServerShareEntry>(),
                null);

        SnapshotKey key = CreateSnapshotKey(request, serverRoot, listing.RequestGeneration, (int)listing.Phase);
        if (request.SnapshotPolicy == SnapshotPolicy.RebuildSnapshot)
        {
            _snapshot = null;
        }

        bool reusedSnapshot = _snapshot is not null && _snapshot.Key == key;
        IReadOnlyList<SnapshotEntry> entries;
        var statusMessages = new List<string>();
        int rawCount;

        if (reusedSnapshot)
        {
            entries = _snapshot!.Entries;
            rawCount = _snapshot.Result.RawDirectoryEntryCount;
        }
        else
        {
            rawCount = listing.Shares.Count;
            var filtered = new List<UncServerShareEntry>(rawCount);
            bool regexFailed = false;
            foreach (UncServerShareEntry share in listing.Shares)
            {
                if (string.IsNullOrEmpty(request.FilterPattern))
                {
                    filtered.Add(share);
                    continue;
                }

                try
                {
                    if (NamePatternMatcher.IsMatch(share.ShareName, request.FilterPattern, request.FilterUseRegex))
                    {
                        filtered.Add(share);
                    }
                }
                catch (Exception ex)
                {
                    if (request.FilterUseRegex && !regexFailed)
                    {
                        regexFailed = true;
                        statusMessages.Add($"Filter Error: {ex.Message}");
                    }
                }
            }

            if (request.FilterLock is { Enabled: true } fl &&
                (fl.IncludeExtensions.Count > 0 || fl.ModifiedFromLocal.HasValue || fl.ModifiedToLocal.HasValue || fl.GitUnignoredOnly))
            {
                statusMessages.Add("サーバールートでは名前フィルタ条件のみ適用します。");
            }

            filtered.Sort((a, b) =>
            {
                int cmp = StringComparer.OrdinalIgnoreCase.Compare(a.ShareName, b.ShareName);
                return request.SortAscending ? cmp : -cmp;
            });

            entries = filtered.Select(static s => new SnapshotEntry(null, null, s)).ToArray();
            var result = new DirectoryResult
            {
                SelectedDirs = new List<DirectoryInfo>(),
                SelectedFiles = new List<FileInfo>(),
                RawDirectoryEntryCount = rawCount,
                FilterErrorMessages = statusMessages
            };
            _snapshot = new DirectorySnapshot(
                key,
                null,
                result,
                entries,
                new ReadOnlyDictionary<string, bool>(new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)),
                IsServerRoot: true);
        }

        int totalItemCount = entries.Count;
        int resolvedFocusIndex = ResolveFocusIndex(entries, focusTargetName);
        int lastIndex = BrowserPageIndex.ClampGlobalIndex(
            resolvedFocusIndex >= 0 ? resolvedFocusIndex : request.LastIndex,
            totalItemCount);
        int pageStart = BrowserPageIndex.GetPageStartForTotal(lastIndex, totalItemCount, request.ItemsPerPage);
        var itemBuildStopwatch = Stopwatch.StartNew();
        List<BrowserItemData> items = BuildItems(entries, request, pageStart);
        itemBuildStopwatch.Stop();

        return new DirectoryLoadResult(
            serverRoot,
            previousNormalized,
            isReload,
            focusTargetName,
            lastIndex,
            request.IsHistoryNavigation,
            request.SuppressRecent,
            items,
            totalItemCount,
            rawCount,
            pageStart,
            0,
            itemBuildStopwatch.ElapsedMilliseconds,
            items.Count,
            reusedSnapshot,
            reusedSnapshot ? Array.Empty<string>() : statusMessages)
        {
            SnapshotPathKinds = _snapshot!.PathKinds,
            SnapshotPathKindsAreFresh = !reusedSnapshot,
            FocusTargetFound = resolvedFocusIndex >= 0,
            RequestedLastIndex = request.LastIndex,
            IsUncServerRoot = true,
            ServerShareListingPhase = listing.Phase,
            ServerShareErrorMessage = listing.ErrorMessage
        };
    }

    private static SnapshotKey CreateSnapshotKey(
        DirectoryLoadRequest request,
        string normalizedPath,
        long shareGeneration,
        int sharePhase)
    {
        TabFilterLockState? filterLock = request.FilterLock;
        string filterLockSignature = filterLock == null
            ? string.Empty
            : string.Join(
                "|",
                filterLock.Enabled,
                filterLock.ExtensionText,
                string.Join(",", filterLock.IncludeExtensions.OrderBy(static value => value, StringComparer.OrdinalIgnoreCase)),
                filterLock.ModifiedFromLocal?.Ticks,
                filterLock.ModifiedToLocal?.Ticks,
                filterLock.GitUnignoredOnly);
        return new SnapshotKey(
            normalizedPath,
            request.FilterPattern,
            request.FilterUseRegex,
            request.ShowHiddenFiles,
            request.SortKind,
            request.SortAscending,
            filterLockSignature,
            shareGeneration,
            sharePhase);
    }
}
