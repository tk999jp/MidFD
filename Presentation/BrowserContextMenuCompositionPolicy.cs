extern alias MidPlayerPlayback;

using System;
using System.Collections.Generic;
using System.IO;
using MidFD.Models;
using StandaloneMediaCatalog = MidPlayerPlayback::MidFD.Standalone.StandaloneMediaCatalog;

namespace MidFD.Presentation;

internal enum BrowserContextMenuItemRole
{
    StandardMidFdOnly,
    ShellMergeCandidate,
    SevenZipContainer,
    SendToContainer,
}

internal enum PlaylistMenuMode
{
    Hidden,
    DirectFilesOnly,
    WithFolderSubmenu,
}

internal sealed class BrowserContextMenuItemMetadata
{
    public static BrowserContextMenuItemMetadata Default { get; } = new(BrowserContextMenuItemRole.StandardMidFdOnly);

    public BrowserContextMenuItemMetadata(
        BrowserContextMenuItemRole role,
        string? canonicalShellVerb = null,
        string? flatModeLabelOverride = null,
        bool includeInMenu = true)
    {
        Role = role;
        CanonicalShellVerb = string.IsNullOrWhiteSpace(canonicalShellVerb) ? null : canonicalShellVerb.Trim();
        FlatModeLabelOverride = string.IsNullOrWhiteSpace(flatModeLabelOverride) ? null : flatModeLabelOverride;
        IncludeInMenu = includeInMenu;
    }

    public BrowserContextMenuItemRole Role { get; }

    public string? CanonicalShellVerb { get; }

    public string? FlatModeLabelOverride { get; }

    public bool IncludeInMenu { get; }

    public static BrowserContextMenuItemMetadata GetOrDefault(System.Windows.Forms.ToolStripItem? item)
    {
        return item?.Tag as BrowserContextMenuItemMetadata ?? Default;
    }
}

internal static class BrowserContextMenuCompositionPolicy
{
    public static PlaylistMenuMode ClassifyPlaylistMenu(
        SelectionResult? selection,
        IReadOnlyDictionary<string, bool>? passivePathKinds)
    {
        if (selection == null || selection.Count == 0)
        {
            return PlaylistMenuMode.Hidden;
        }

        bool hasSupportedFile = false;
        bool hasUnknown = false;

        foreach (string path in selection.FullPaths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            if (passivePathKinds != null && passivePathKinds.TryGetValue(path, out bool isDirectory))
            {
                if (isDirectory)
                {
                    return PlaylistMenuMode.WithFolderSubmenu;
                }

                string ext = Path.GetExtension(path);
                if (StandaloneMediaCatalog.IsPlaybackExtension(ext))
                {
                    hasSupportedFile = true;
                }
            }
            else
            {
                hasUnknown = true;
            }
        }

        if (hasUnknown)
        {
            return PlaylistMenuMode.WithFolderSubmenu;
        }

        return hasSupportedFile ? PlaylistMenuMode.DirectFilesOnly : PlaylistMenuMode.Hidden;
    }

    public static string? NormalizeShellVerb(string? rawVerb)
    {
        if (string.IsNullOrWhiteSpace(rawVerb))
        {
            return null;
        }

        return rawVerb.Trim().ToLowerInvariant();
    }

    public static bool CanMergeStandardShellVerb(
        string? rawVerb,
        BrowserContextMenuItemMetadata? metadata,
        bool isBlankTarget,
        string? currentDirectoryPath,
        SelectionResult? selection)
    {
        if (metadata == null ||
            !metadata.IncludeInMenu ||
            metadata.Role != BrowserContextMenuItemRole.ShellMergeCandidate ||
            string.IsNullOrWhiteSpace(metadata.CanonicalShellVerb))
        {
            return false;
        }

        string? normalizedVerb = NormalizeShellVerb(rawVerb);
        if (normalizedVerb == null ||
            !string.Equals(normalizedVerb, metadata.CanonicalShellVerb, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return normalizedVerb switch
        {
            "paste" => isBlankTarget,
            "open" or "openas" => !isBlankTarget && selection != null && selection.Count == 1 && !selection.HasMarkedSelection,
            "link" => !isBlankTarget && selection != null && selection.Count > 0 && AreAllTargetsInDirectory(selection, currentDirectoryPath),
            "cut" or "delete" or "rename" => !isBlankTarget && selection != null && selection.Count > 0,
            "properties" => !isBlankTarget && selection != null && selection.Count == 1,
            _ => false,
        };
    }

    private static bool AreAllTargetsInDirectory(SelectionResult selection, string? currentDirectoryPath)
    {
        if (string.IsNullOrWhiteSpace(currentDirectoryPath) || selection.Count == 0)
        {
            return false;
        }

        string normalizedCurrent = NormalizeDirectoryComparable(currentDirectoryPath);
        foreach (string path in selection.FullPaths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            string? parent = Path.GetDirectoryName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrWhiteSpace(parent))
            {
                return false;
            }

            if (!string.Equals(NormalizeDirectoryComparable(parent), normalizedCurrent, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static string NormalizeDirectoryComparable(string path)
    {
        string trimmed = path.Trim();
        string? root = Path.GetPathRoot(trimmed);
        if (!string.IsNullOrEmpty(root) &&
            string.Equals(trimmed.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
        {
            return root;
        }

        return trimmed.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }
}
