using System;
using System.IO;

namespace MidFD.Helpers;

/// <summary>
/// Browser 文脈の「どこへ移動するか」という request と、
/// その request を MainForm 側の既存 LoadDirectory 導線へ渡す前後の最小 orchestration を担当する。
/// </summary>
public sealed class BrowserNavigationCoordinator
{
    public sealed class DirectoryNavigationRequest
    {
        public required string TargetPath { get; init; }
        public string? FocusTargetName { get; init; }
        public bool IsHistoryNavigation { get; init; }
        public bool SuppressRecent { get; init; }
        public bool RequireFocusTarget { get; init; }
    }

    public DirectoryNavigationRequest? CreateParentNavigationRequest(string currentPath)
    {
        if (MidFD.Services.NetworkPathResolutionPolicy.TryGetUncServerRoot(currentPath, out _))
        {
            return null;
        }

        if (MidFD.Services.NetworkPathResolutionPolicy.TryGetUncShareRootParent(currentPath, out string serverRoot, out string shareName))
        {
            return new DirectoryNavigationRequest
            {
                TargetPath = serverRoot,
                FocusTargetName = shareName,
                IsHistoryNavigation = false,
                SuppressRecent = false
            };
        }

        var parent = Directory.GetParent(currentPath);
        if (parent == null)
        {
            return null;
        }

        string currentDirectoryName = new DirectoryInfo(currentPath).Name;
        return new DirectoryNavigationRequest
        {
            TargetPath = parent.FullName,
            FocusTargetName = currentDirectoryName,
            IsHistoryNavigation = false,
            SuppressRecent = false
        };
    }

    public DirectoryNavigationRequest CreateDirectoryNavigationRequest(
        string targetPath,
        string? focusTargetName = null,
        bool isHistoryNavigation = false,
        bool suppressRecent = false,
        bool requireFocusTarget = false)
    {
        return new DirectoryNavigationRequest
        {
            TargetPath = targetPath,
            FocusTargetName = focusTargetName,
            IsHistoryNavigation = isHistoryNavigation,
            SuppressRecent = suppressRecent,
            RequireFocusTarget = requireFocusTarget
        };
    }

}
