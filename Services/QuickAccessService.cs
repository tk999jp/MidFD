using MidFD.Models;

namespace MidFD.Services;

public static class QuickAccessService
{
    private const int MaxRecentCount = 20;
    private const string UncategorizedCategoryLabel = "未分類";
    public static int RecentLimit => MaxRecentCount;

    public static QuickAccessStore LoadOrMigrate(IEnumerable<string>? legacyPaths)
        => LoadOrMigrate(legacyPaths, out _);

    public static QuickAccessStore LoadOrMigrate(
        IEnumerable<string>? legacyPaths,
        out bool? migrationPersistenceSucceeded)
        => LoadOrMigrate(legacyPaths, null, out migrationPersistenceSucceeded);

    internal static QuickAccessStore LoadOrMigrate(
        IEnumerable<string>? legacyPaths,
        string? filePath,
        out bool? migrationPersistenceSucceeded)
    {
        migrationPersistenceSucceeded = null;
        if (filePath == null ? QuickAccessStorage.Exists() : QuickAccessStorage.Exists(filePath))
        {
            return filePath == null ? QuickAccessStorage.Load() : QuickAccessStorage.Load(filePath);
        }

        var store = new QuickAccessStore();
        bool migrated = false;

        foreach (string path in legacyPaths ?? Array.Empty<string>())
        {
            string? normalized = NormalizePath(path, null);
            if (string.IsNullOrEmpty(normalized))
            {
                continue;
            }

            if (store.Bookmarks.Any(item => PathsEqual(item.Path, normalized)))
            {
                continue;
            }

            store.Bookmarks.Add(new QuickAccessEntry
            {
                Kind = QuickAccessEntryKind.Bookmark,
                Path = normalized,
                DisplayName = CreateDisplayName(normalized)
            });
            migrated = true;
        }

        if (migrated)
        {
            migrationPersistenceSucceeded = filePath == null
                ? QuickAccessStorage.Save(store)
                : QuickAccessStorage.Save(store, filePath);
        }

        return store;
    }

    public static bool Save(QuickAccessStore store)
    {
        return QuickAccessStorage.Save(SanitizeStore(store));
    }

    internal static bool Save(QuickAccessStore store, string? filePath)
    {
        return filePath == null
            ? Save(store)
            : QuickAccessStorage.Save(SanitizeStore(store), filePath);
    }

    public static bool TryAddBookmark(QuickAccessStore store, string path, string? currentPath, out string message)
    {
        string? normalized = NormalizePath(path, currentPath);
        if (string.IsNullOrEmpty(normalized))
        {
            message = UiText.Get("quickAccess.message.pathRequired");
            return false;
        }

        if (!NetworkPathResolutionPolicy.IsValidBrowserLocation(normalized))
        {
            message = UiText.Format("quickAccess.message.pathNotFound", normalized);
            return false;
        }

        if (ContainsManagedPath(store, normalized))
        {
            message = UiText.Get("quickAccess.message.bookmarkAlreadyExists");
            return false;
        }

        store.Bookmarks.Add(new QuickAccessEntry
        {
            Kind = QuickAccessEntryKind.Bookmark,
            Path = normalized,
            DisplayName = CreateDisplayName(normalized)
        });
        RemoveRecentByPath(store, normalized);

        message = UiText.Get("quickAccess.message.bookmarkAdded");
        return true;
    }

    public static bool TrySaveManagedLocationEntry(
        QuickAccessStore store,
        QuickAccessEntry? existingEntry,
        string displayName,
        string path,
        string? categoryName,
        bool useAlias,
        string? currentPath,
        out string normalizedPath,
        out string message)
    {
        normalizedPath = string.Empty;
        string? normalized = NormalizePath(path, currentPath);
        if (string.IsNullOrEmpty(normalized))
        {
            message = UiText.Get("quickAccess.message.pathRequired");
            return false;
        }

        if (!NetworkPathResolutionPolicy.IsValidBrowserLocation(normalized))
        {
            message = UiText.Format("quickAccess.message.pathNotFound", normalized);
            return false;
        }

        string resolvedDisplayName = displayName.Trim();
        if (string.IsNullOrWhiteSpace(resolvedDisplayName))
        {
            resolvedDisplayName = CreateDisplayName(normalized);
        }

        QuickAccessEntry? target = existingEntry == null ? null : FindManagedEntry(store, existingEntry);
        if (existingEntry != null && target == null)
        {
            message = UiText.Get("quickAccess.message.editTargetMissing");
            return false;
        }

        if (ContainsManagedPath(store, normalized, target))
        {
            message = UiText.Get("quickAccess.message.pathAlreadyRegistered");
            return false;
        }

        QuickAccessEntryKind targetKind = useAlias ? QuickAccessEntryKind.Alias : QuickAccessEntryKind.Bookmark;
        string targetDisplayName = resolvedDisplayName;
        string? targetCategoryName = NormalizeCategoryName(categoryName);

        if (target == null)
        {
            var newEntry = new QuickAccessEntry
            {
                Kind = targetKind,
                Path = normalized,
                DisplayName = targetDisplayName,
                CategoryName = targetCategoryName
            };

            if (targetKind == QuickAccessEntryKind.Alias)
            {
                store.Aliases.Add(newEntry);
                message = UiText.Format("quickAccess.message.aliasRegisteredWithTabTitle", targetDisplayName);
            }
            else
            {
                store.Bookmarks.Add(newEntry);
                message = UiText.Format("quickAccess.message.bookmarkRegistered", targetDisplayName);
            }
        }
        else
        {
            if (target.Kind != targetKind)
            {
                if (target.Kind == QuickAccessEntryKind.Bookmark)
                {
                    store.Bookmarks.Remove(target);
                }
                else if (target.Kind == QuickAccessEntryKind.Alias)
                {
                    store.Aliases.Remove(target);
                }

                var replacement = new QuickAccessEntry
                {
                    Kind = targetKind,
                    Path = normalized,
                    DisplayName = targetDisplayName,
                    CategoryName = targetCategoryName
                };

                if (targetKind == QuickAccessEntryKind.Alias)
                {
                    store.Aliases.Add(replacement);
                }
                else
                {
                    store.Bookmarks.Add(replacement);
                }
            }
            else
            {
                target.Path = normalized;
                target.DisplayName = targetDisplayName;
                target.CategoryName = targetCategoryName;
            }

            message = targetKind == QuickAccessEntryKind.Alias
                ? UiText.Format("quickAccess.message.aliasUpdatedWithTabTitle", targetDisplayName)
                : UiText.Format("quickAccess.message.bookmarkUpdated", targetDisplayName);
        }

        RemoveRecentByPath(store, normalized);
        normalizedPath = normalized;
        return true;
    }

    public static bool TryAddAlias(QuickAccessStore store, string displayName, string path, string? currentPath, out string normalizedPath, out string message)
    {
        normalizedPath = string.Empty;
        string? normalized = NormalizePath(path, currentPath);
        if (string.IsNullOrEmpty(normalized))
        {
            message = UiText.Get("quickAccess.message.pathRequired");
            return false;
        }

        string trimmedName = displayName.Trim();
        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            message = UiText.Get("quickAccess.message.aliasNameRequired");
            return false;
        }

        if (ContainsManagedPath(store, normalized))
        {
            message = UiText.Get("quickAccess.message.pathAlreadyRegistered");
            return false;
        }

        store.Aliases.Add(new QuickAccessEntry
        {
            Kind = QuickAccessEntryKind.Alias,
            Path = normalized,
            DisplayName = trimmedName
        });
        RemoveRecentByPath(store, normalized);

        normalizedPath = normalized;
        message = UiText.Get("quickAccess.message.aliasAdded");
        return true;
    }

    public static bool TryUpdateEntry(QuickAccessStore store, QuickAccessEntry entry, string displayName, string path, string? currentPath, out string normalizedPath, out string message)
    {
        normalizedPath = string.Empty;

        if (entry.Kind != QuickAccessEntryKind.Bookmark &&
            entry.Kind != QuickAccessEntryKind.Alias)
        {
            message = UiText.Get("quickAccess.message.entryCannotBeEdited");
            return false;
        }

        return TrySaveManagedLocationEntry(
            store,
            entry,
            displayName,
            path,
            entry.CategoryName,
            entry.Kind == QuickAccessEntryKind.Alias,
            currentPath,
            out normalizedPath,
            out message);
    }

    public static bool RemoveManagedEntry(QuickAccessStore store, QuickAccessEntry entry)
    {
        QuickAccessEntry? existing = FindManagedEntry(store, entry);
        if (existing == null)
        {
            return false;
        }

        if (existing.Kind == QuickAccessEntryKind.Bookmark)
        {
            store.Bookmarks.Remove(existing);
        }
        else if (existing.Kind == QuickAccessEntryKind.Alias)
        {
            store.Aliases.Remove(existing);
        }

        return true;
    }

    public static bool CanMoveManagedEntry(QuickAccessStore store, QuickAccessEntry entry, bool moveUp)
    {
        List<QuickAccessEntry>? list = GetManagedList(store, entry.Kind);
        if (list == null)
        {
            return false;
        }

        QuickAccessEntry? existing = FindManagedEntry(store, entry);
        if (existing == null)
        {
            return false;
        }

        int index = list.IndexOf(existing);
        if (index < 0)
        {
            return false;
        }

        return TryGetCategoryMoveTargetIndex(list, existing, index, moveUp, out _);
    }

    public static bool TryMoveManagedEntry(QuickAccessStore store, QuickAccessEntry entry, bool moveUp)
    {
        List<QuickAccessEntry>? list = GetManagedList(store, entry.Kind);
        if (list == null)
        {
            return false;
        }

        QuickAccessEntry? existing = FindManagedEntry(store, entry);
        if (existing == null)
        {
            return false;
        }

        int index = list.IndexOf(existing);
        if (index < 0)
        {
            return false;
        }

        if (!TryGetCategoryMoveTargetIndex(list, existing, index, moveUp, out int targetIndex))
        {
            return false;
        }

        (list[index], list[targetIndex]) = (list[targetIndex], list[index]);
        return true;
    }

    public static bool CanMoveRegisteredCategory(QuickAccessStore store, string categoryName, bool moveUp)
    {
        return TryMoveRegisteredCategoryCore(store, categoryName, moveUp, apply: false);
    }

    public static bool TryMoveRegisteredCategory(QuickAccessStore store, string categoryName, bool moveUp)
    {
        return TryMoveRegisteredCategoryCore(store, categoryName, moveUp, apply: true);
    }

    public static bool RecordRecent(QuickAccessStore store, string path)
    {
        string? normalized = NormalizePath(path, null);
        if (string.IsNullOrEmpty(normalized) || !NetworkPathResolutionPolicy.IsValidBrowserLocation(normalized))
        {
            return false;
        }

        if (ShouldSuppressRecent(store, normalized))
        {
            RemoveRecentByPath(store, normalized);
            RefreshRecentDisplayNames(store);
            return false;
        }

        QuickAccessEntry? existing = store.Recents.FirstOrDefault(item => PathsEqual(item.Path, normalized));
        if (existing != null)
        {
            store.Recents.Remove(existing);
        }

        store.Recents.Insert(0, new QuickAccessEntry
        {
            Kind = QuickAccessEntryKind.Recent,
            Path = normalized,
            DisplayName = CreateDisplayName(normalized)
        });

        if (store.Recents.Count > MaxRecentCount)
        {
            store.Recents.RemoveRange(MaxRecentCount, store.Recents.Count - MaxRecentCount);
        }

        RefreshRecentDisplayNames(store);

        return true;
    }

    public static IReadOnlyList<QuickAccessEntry> GetRegisteredEntries(QuickAccessStore store)
    {
        return store.Bookmarks
            .Concat(store.Aliases)
            .Select(CloneEntry)
            .ToList();
    }

    public static IReadOnlyList<string> GetKnownCategoryNames(QuickAccessStore? store)
    {
        if (store == null)
        {
            return Array.Empty<string>();
        }

        var categories = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (QuickAccessEntry entry in store.Bookmarks.Concat(store.Aliases))
        {
            string? category = NormalizeCategoryName(entry.CategoryName);
            if (string.IsNullOrWhiteSpace(category))
            {
                continue;
            }

            if (seen.Add(category))
            {
                categories.Add(category);
            }
        }

        return categories;
    }

    public static IReadOnlyList<string> GetRegisteredCategoryOrder(IEnumerable<QuickAccessEntry> entries)
    {
        var ordered = new List<string>();
        bool hasUncategorized = false;
        foreach (QuickAccessEntry entry in entries)
        {
            string category = GetEntryCategoryLabel(entry);
            if (string.Equals(category, UncategorizedCategoryLabel, StringComparison.OrdinalIgnoreCase))
            {
                hasUncategorized = true;
                continue;
            }

            if (!ordered.Contains(category, StringComparer.OrdinalIgnoreCase))
            {
                ordered.Add(category);
            }
        }

        if (hasUncategorized)
        {
            ordered.Add(UncategorizedCategoryLabel);
        }

        return ordered;
    }

    public static string? FindAliasDisplayName(QuickAccessStore? store, string? path)
    {
        string? normalized = NormalizePath(path, null);
        if (store == null || string.IsNullOrWhiteSpace(normalized))
        {
            return null;
        }

        QuickAccessEntry? alias = store.Aliases.FirstOrDefault(item => PathsEqual(item.Path, normalized));
        if (alias == null)
        {
            return null;
        }

        string displayName = alias.DisplayName?.Trim() ?? string.Empty;
        return string.IsNullOrWhiteSpace(displayName) ? null : displayName;
    }

    public static IReadOnlyList<QuickAccessEntry> GetRecentEntries(QuickAccessStore store)
    {
        return store.Recents
            .Where(item => !ShouldSuppressRecent(store, item.Path))
            .Select(CloneEntry)
            .ToList();
    }

    public static IReadOnlyList<QuickAccessEntry> GetHistoryEntries(IReadOnlyList<QuickAccessEntry> historyEntries)
    {
        return historyEntries
            .Where(item => item.Kind == QuickAccessEntryKind.History && !string.IsNullOrWhiteSpace(item.Path))
            .Select(CloneEntry)
            .ToList();
    }

    public static IReadOnlyList<QuickAccessEntry> FilterEntries(
        IEnumerable<QuickAccessEntry> entries,
        string query,
        QuickAccessOpenDiagnostics? diagnostics = null)
    {
        string trimmed = query.Trim();
        IReadOnlyList<QuickAccessEntry> source = entries
            .Select(CloneEntry)
            .ToList();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return source;
        }

        return source
            .Where(entry =>
                entry.DisplayName.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ||
                GetEntryCategoryLabel(entry).Contains(trimmed, StringComparison.OrdinalIgnoreCase) ||
                GetEntryValueLabel(entry).Contains(trimmed, StringComparison.OrdinalIgnoreCase) ||
                GetEntryKindLabel(entry).Contains(trimmed, StringComparison.OrdinalIgnoreCase) ||
                GetEntryStatusLabel(entry, (string?)null, diagnostics).Contains(trimmed, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    public static string GetEntryCategoryLabel(QuickAccessEntry entry)
    {
        string? category = NormalizeCategoryName(entry.CategoryName);
        return string.IsNullOrWhiteSpace(category) ? "未分類" : category;
    }

    public static string GetEntryKindLabel(QuickAccessEntry entry)
    {
        return entry.Kind switch
        {
            QuickAccessEntryKind.Bookmark => UiText.Get("quickAccess.kind.bookmark"),
            QuickAccessEntryKind.Alias => UiText.Get("quickAccess.kind.alias"),
            QuickAccessEntryKind.Recent => UiText.Get("quickAccess.kind.recent"),
            QuickAccessEntryKind.History => UiText.Get(entry.DisplayName.StartsWith("進む:", StringComparison.Ordinal)
                ? "quickAccess.kind.forwardHistory"
                : "quickAccess.kind.backHistory"),
            _ => string.Empty
        };
    }

    public static string GetEntryValueLabel(QuickAccessEntry entry)
    {
        return entry.Path;
    }

    public static string GetEntryTooltipText(
        QuickAccessEntry entry,
        string? currentPath,
        QuickAccessOpenDiagnostics? diagnostics = null,
        string? precomputedStatus = null)
    {
        string statusLabel = precomputedStatus ?? GetEntryStatusLabel(entry, currentPath, diagnostics);
        return UiText.Format(
            "quickAccess.tooltip",
            entry.DisplayName,
            GetEntryCategoryDisplayLabel(entry),
            GetEntryValueLabel(entry),
            GetEntryKindLabel(entry),
            GetEntryStatusDisplayLabel(statusLabel));
    }

    private static string GetEntryCategoryDisplayLabel(QuickAccessEntry entry)
    {
        string category = GetEntryCategoryLabel(entry);
        return string.Equals(category, UncategorizedCategoryLabel, StringComparison.Ordinal)
            ? UiText.Get("quickAccess.category.uncategorized")
            : category;
    }

    private static string GetEntryStatusDisplayLabel(string status) => status switch
    {
        "現在地" => UiText.Get("quickAccess.status.currentLocation"),
        "戻る候補" => UiText.Get("quickAccess.status.backCandidate"),
        "進む候補" => UiText.Get("quickAccess.status.forwardCandidate"),
        "見つからない" => UiText.Get("quickAccess.status.notFound"),
        "移動可" => UiText.Get("quickAccess.status.navigable"),
        _ => status
    };

    public static string GetEntryStatusLabel(QuickAccessEntry entry, string? currentPath, QuickAccessOpenDiagnostics? diagnostics = null)
    {
        string candidatePath = entry.Path ?? string.Empty;
        if (string.IsNullOrWhiteSpace(candidatePath))
        {
            return string.Empty;
        }

        if (!string.IsNullOrWhiteSpace(currentPath) && PathsEqual(candidatePath, currentPath))
        {
            return "現在地";
        }

        if (entry.Kind == QuickAccessEntryKind.History)
        {
            return entry.DisplayName.StartsWith("進む:", StringComparison.Ordinal)
                ? "進む候補"
                : "戻る候補";
        }

        if (NetworkPathResolutionPolicy.IsAuxiliaryResolutionDeferred(candidatePath))
        {
            NetworkPathResolutionPolicy.LogDecision(
                "NetworkPathResolutionDeferral.Skip",
                "QuickAccessStatus",
                nameof(GetEntryStatusLabel),
                candidatePath,
                usedCached: false,
                resolvedSync: false,
                reason: "unc-path");
            return string.Empty;
        }

        bool exists = diagnostics?.MeasureDirectoryExists("QuickAccess.ResolvePath", candidatePath, "entry-status")
            ?? Directory.Exists(candidatePath);
        bool usedCached = diagnostics?.LastProbeUsedCache ?? false;
        if (!exists)
        {
            NetworkPathResolutionPolicy.LogDecision(
                "NetworkPathResolutionDeferral.AllowCritical",
                "QuickAccessStatus",
                nameof(GetEntryStatusLabel),
                candidatePath,
                usedCached: usedCached,
                resolvedSync: !usedCached,
                reason: usedCached ? "cached-entry-status" : "local-or-drive-letter");
            return "見つからない";
        }

        NetworkPathResolutionPolicy.LogDecision(
            "NetworkPathResolutionDeferral.AllowCritical",
            "QuickAccessStatus",
            nameof(GetEntryStatusLabel),
            candidatePath,
            usedCached: usedCached,
            resolvedSync: !usedCached,
            reason: usedCached ? "cached-entry-status" : "local-or-drive-letter");
        return "移動可";
    }

    public static IReadOnlyList<QuickAccessEntry> BuildHistoryEntries(IEnumerable<string> backHistory, IEnumerable<string> forwardHistory)
    {
        var entries = new List<QuickAccessEntry>();

        foreach (string path in backHistory)
        {
            string? normalized = NormalizePath(path, null);
            if (string.IsNullOrEmpty(normalized))
            {
                continue;
            }

            entries.Add(new QuickAccessEntry
            {
                Kind = QuickAccessEntryKind.History,
                Path = normalized,
                DisplayName = $"戻る: {CreateDisplayName(normalized)}"
            });
        }

        foreach (string path in forwardHistory)
        {
            string? normalized = NormalizePath(path, null);
            if (string.IsNullOrEmpty(normalized))
            {
                continue;
            }

            entries.Add(new QuickAccessEntry
            {
                Kind = QuickAccessEntryKind.History,
                Path = normalized,
                DisplayName = $"進む: {CreateDisplayName(normalized)}"
            });
        }

        return entries;
    }

    public static QuickAccessStore SanitizeStore(QuickAccessStore? store)
    {
        var result = new QuickAccessStore();
        if (store == null)
        {
            return result;
        }

        result.LoadFailed = store.LoadFailed;

        foreach (QuickAccessEntry entry in store.Bookmarks)
        {
            if (!TryNormalizeLoadedEntry(entry, QuickAccessEntryKind.Bookmark, out QuickAccessEntry? normalized))
            {
                continue;
            }

            if (!ContainsManagedPath(result, normalized.Path))
            {
                result.Bookmarks.Add(normalized);
            }
        }

        foreach (QuickAccessEntry entry in store.Aliases)
        {
            if (!TryNormalizeLoadedEntry(entry, QuickAccessEntryKind.Alias, out QuickAccessEntry? normalized))
            {
                continue;
            }

            if (!ContainsManagedPath(result, normalized.Path))
            {
                result.Aliases.Add(normalized);
            }
        }

        foreach (QuickAccessEntry entry in store.Recents)
        {
            if (!TryNormalizeLoadedEntry(entry, QuickAccessEntryKind.Recent, out QuickAccessEntry? normalized))
            {
                continue;
            }

            QuickAccessEntry? existing = result.Recents.FirstOrDefault(item => PathsEqual(item.Path, normalized.Path));
            if (existing != null)
            {
                result.Recents.Remove(existing);
            }

            if (ShouldSuppressRecent(result, normalized.Path))
            {
                continue;
            }

            result.Recents.Add(normalized);
            if (result.Recents.Count >= MaxRecentCount)
            {
                break;
            }
        }

        RefreshRecentDisplayNames(result);
        return result;
    }

    public static string CreateDisplayName(string path)
    {
        try
        {
            string trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string name = Path.GetFileName(trimmed);
            return string.IsNullOrWhiteSpace(name) ? trimmed : name;
        }
        catch
        {
            return path;
        }
    }

    public static string? NormalizePath(string? path, string? currentPath)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        string candidate = path.Trim();
        if (NetworkPathResolutionPolicy.TryGetUncServerRoot(candidate, out string serverRoot))
        {
            return serverRoot;
        }
        if (candidate.Length == 2 && candidate[1] == ':' && char.IsLetter(candidate[0]))
        {
            candidate = candidate + Path.DirectorySeparatorChar;
        }
        try
        {
            if (!Path.IsPathRooted(candidate) && !string.IsNullOrWhiteSpace(currentPath))
            {
                if (NetworkPathResolutionPolicy.TryGetUncServerRoot(currentPath, out string currentServerRoot))
                {
                    candidate = $@"{currentServerRoot}\{candidate.TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)}";
                    if (NetworkPathResolutionPolicy.TryGetUncServerRoot(candidate, out string nestedServerRoot))
                    {
                        return nestedServerRoot;
                    }
                }
                else
                {
                    candidate = Path.Combine(currentPath, candidate);
                }
            }

            return Path.GetFullPath(candidate).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch
        {
            return candidate;
        }
    }

    public static bool PathsEqual(string? left, string? right)
    {
        return string.Equals(
            NavigationService.NormalizeDirectoryForCompare(left ?? string.Empty),
            NavigationService.NormalizeDirectoryForCompare(right ?? string.Empty),
            StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryNormalizeLoadedEntry(QuickAccessEntry? entry, QuickAccessEntryKind expectedKind, out QuickAccessEntry normalized)
    {
        normalized = null!;
        if (entry == null)
        {
            return false;
        }

        string? path = NormalizePath(entry.Path, null);
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string displayName = string.IsNullOrWhiteSpace(entry.DisplayName)
            ? CreateDisplayName(path)
            : entry.DisplayName.Trim();

        normalized = new QuickAccessEntry
        {
            Kind = expectedKind,
            Path = path,
            DisplayName = displayName,
            CategoryName = NormalizeCategoryName(entry.CategoryName)
        };

        return true;
    }

    private static void RefreshRecentDisplayNames(QuickAccessStore store)
    {
        var duplicatePaths = store.Recents
            .GroupBy(item => CreateDisplayName(item.Path), StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (QuickAccessEntry entry in store.Recents)
        {
            string baseName = CreateDisplayName(entry.Path);
            if (!duplicatePaths.Contains(baseName))
            {
                entry.DisplayName = baseName;
                continue;
            }

            entry.DisplayName = $"{baseName} ({GetParentLabel(entry.Path)})";
        }
    }

    private static bool ShouldSuppressRecent(QuickAccessStore store, string path)
    {
        return ContainsManagedPath(store, path);
    }

    private static void RemoveRecentByPath(QuickAccessStore store, string normalizedPath)
    {
        store.Recents.RemoveAll(item => PathsEqual(item.Path, normalizedPath));
    }

    private static QuickAccessEntry CloneEntry(QuickAccessEntry entry)
    {
        return new QuickAccessEntry
        {
            Kind = entry.Kind,
            Path = entry.Path,
            DisplayName = entry.DisplayName,
            CategoryName = entry.CategoryName
        };
    }

    public static string? NormalizeCategoryName(string? categoryName)
    {
        if (string.IsNullOrWhiteSpace(categoryName))
        {
            return null;
        }

        string trimmed = categoryName.Trim();
        return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
    }

    private static string GetParentLabel(string path)
    {
        try
        {
            string? parent = Path.GetDirectoryName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrWhiteSpace(parent))
            {
                return path;
            }

            string parentName = Path.GetFileName(parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (!string.IsNullOrWhiteSpace(parentName))
            {
                return parentName;
            }

            return parent;
        }
        catch
        {
            return path;
        }
    }

    private static bool ContainsManagedPath(QuickAccessStore store, string normalizedPath, QuickAccessEntry? except = null)
    {
        return store.Bookmarks.Concat(store.Aliases).Any(item =>
            (except == null || !ReferenceEquals(item, except)) &&
            item.Kind != QuickAccessEntryKind.Recent &&
            item.Kind != QuickAccessEntryKind.History &&
            PathsEqual(item.Path, normalizedPath));
    }

    private static QuickAccessEntry? FindManagedEntry(QuickAccessStore store, QuickAccessEntry entry)
    {
        return store.Bookmarks.Concat(store.Aliases)
            .FirstOrDefault(item =>
                item.Kind == entry.Kind &&
                PathsEqual(item.Path, entry.Path));
    }

    private static List<QuickAccessEntry>? GetManagedList(QuickAccessStore store, QuickAccessEntryKind kind)
    {
        return kind switch
        {
            QuickAccessEntryKind.Bookmark => store.Bookmarks,
            QuickAccessEntryKind.Alias => store.Aliases,
            _ => null
        };
    }

    private static bool TryGetCategoryMoveTargetIndex(
        List<QuickAccessEntry> list,
        QuickAccessEntry entry,
        int index,
        bool moveUp,
        out int targetIndex)
    {
        string category = GetEntryCategoryLabel(entry);
        int step = moveUp ? -1 : 1;
        for (int candidate = index + step; candidate >= 0 && candidate < list.Count; candidate += step)
        {
            if (!string.Equals(GetEntryCategoryLabel(list[candidate]), category, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            targetIndex = candidate;
            return true;
        }

        targetIndex = -1;
        return false;
    }

    private static bool TryMoveRegisteredCategoryCore(QuickAccessStore store, string categoryName, bool moveUp, bool apply)
    {
        string? normalizedCategory = NormalizeCategoryName(categoryName);
        if (string.IsNullOrWhiteSpace(normalizedCategory) ||
            string.Equals(normalizedCategory, UncategorizedCategoryLabel, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        IReadOnlyList<string> categories = GetRegisteredCategoryOrder(store.Bookmarks.Concat(store.Aliases));
        int categoryIndex = -1;
        for (int index = 0; index < categories.Count; index++)
        {
            if (string.Equals(categories[index], normalizedCategory, StringComparison.OrdinalIgnoreCase))
            {
                categoryIndex = index;
                break;
            }
        }

        if (categoryIndex < 0)
        {
            return false;
        }

        int movableCount = categories.Count;
        bool appendUncategorized = movableCount > 0 &&
            string.Equals(categories[movableCount - 1], UncategorizedCategoryLabel, StringComparison.OrdinalIgnoreCase);
        if (appendUncategorized)
        {
            movableCount--;
        }

        if (categoryIndex >= movableCount)
        {
            return false;
        }

        int targetIndex = moveUp ? categoryIndex - 1 : categoryIndex + 1;
        if (targetIndex < 0 || targetIndex >= movableCount)
        {
            return false;
        }

        if (!apply)
        {
            return true;
        }

        var reorderedCategories = categories.Take(movableCount).ToList();
        (reorderedCategories[categoryIndex], reorderedCategories[targetIndex]) = (reorderedCategories[targetIndex], reorderedCategories[categoryIndex]);
        ReorderEntriesByCategoryOrder(store.Bookmarks, reorderedCategories, appendUncategorized);
        ReorderEntriesByCategoryOrder(store.Aliases, reorderedCategories, appendUncategorized);
        return true;
    }

    private static void ReorderEntriesByCategoryOrder(List<QuickAccessEntry> list, IReadOnlyList<string> categoryOrder, bool appendUncategorized)
    {
        if (list.Count == 0)
        {
            return;
        }

        var grouped = list
            .GroupBy(entry => GetEntryCategoryLabel(entry), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.OrdinalIgnoreCase);

        var reordered = new List<QuickAccessEntry>(list.Count);
        foreach (string category in categoryOrder)
        {
            if (grouped.TryGetValue(category, out List<QuickAccessEntry>? categoryEntries))
            {
                reordered.AddRange(categoryEntries);
            }
        }

        if (appendUncategorized && grouped.TryGetValue(UncategorizedCategoryLabel, out List<QuickAccessEntry>? uncategorizedEntries))
        {
            reordered.AddRange(uncategorizedEntries);
        }

        if (reordered.Count == list.Count)
        {
            list.Clear();
            list.AddRange(reordered);
        }
    }

}
