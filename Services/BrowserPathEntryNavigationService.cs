using MidFD.Models;

namespace MidFD.Services;

internal static class BrowserPathEntryNavigationService
{
    public static BrowserPathEntryNavigationResult Resolve(string? inputPath, Func<string, string> normalizeDestinationDirectory)
    {
        ArgumentNullException.ThrowIfNull(normalizeDestinationDirectory);
        return ResolveCore(inputPath, normalizeDestinationDirectory);
    }

    public static BrowserPathEntryNavigationResult Resolve(string? inputPath, NavigationService navigationService)
    {
        ArgumentNullException.ThrowIfNull(navigationService);
        return ResolveCore(inputPath, navigationService.NormalizeDestinationDirectory);
    }

    private static BrowserPathEntryNavigationResult ResolveCore(
        string? inputPath,
        Func<string, string> normalizeDestinationDirectory)
    {
        string[] candidates = PathTextIntakeService.EnumeratePathCandidates(inputPath).ToArray();
        if (candidates.Length == 0)
        {
            return Invalid(UiText.Get("browser.pathEntry.pathRequired"));
        }

        string? lastResolvedPath = null;
        string? lastResolutionError = null;
        foreach (string candidate in candidates)
        {
            string resolved;
            try
            {
                resolved = normalizeDestinationDirectory(candidate);
            }
            catch (Exception ex)
            {
                lastResolutionError = UiText.Format("browser.pathEntry.pathResolveFailed", ex.Message);
                continue;
            }

            if (string.IsNullOrWhiteSpace(resolved)) continue;
            lastResolvedPath = resolved;

            if (NetworkPathResolutionPolicy.TryGetUncServerRoot(resolved, out string serverRoot))
            {
                return new BrowserPathEntryNavigationResult
                {
                    TargetKind = BrowserPathEntryTargetKind.UncServerRoot,
                    ResolvedPath = serverRoot
                };
            }

            if (File.Exists(resolved) && !Directory.Exists(resolved))
            {
                return new BrowserPathEntryNavigationResult
                {
                    TargetKind = BrowserPathEntryTargetKind.File,
                    ResolvedPath = resolved
                };
            }

            if (Directory.Exists(resolved))
            {
                return new BrowserPathEntryNavigationResult
                {
                    TargetKind = BrowserPathEntryTargetKind.Directory,
                    ResolvedPath = resolved
                };
            }
        }

        if (lastResolvedPath != null) return Invalid(BuildMissingPathMessage(lastResolvedPath));
        return Invalid(lastResolutionError ?? UiText.Get("browser.pathEntry.pathResolveUnavailable"));
    }

    public static string BuildMissingPathMessage(string path)
    {
        return UiText.Format("browser.pathEntry.pathNotFound", path);
    }

    public static string BuildFileSelectionSuccessMessage(string path)
    {
        return UiText.Format("browser.pathEntry.fileSelected", Path.GetFileName(path));
    }

    private static BrowserPathEntryNavigationResult Invalid(string message)
    {
        return new BrowserPathEntryNavigationResult
        {
            TargetKind = BrowserPathEntryTargetKind.None,
            StatusMessage = message
        };
    }
}
