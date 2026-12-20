using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Runtime.InteropServices;

namespace MidFD.Services;

internal static class NetworkPathResolutionPolicy
{
    private const string VerbatimUncPrefix = @"\\?\UNC\";

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetDriveTypeW(string lpRootPathName);

    public static bool IsUncPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        return path.StartsWith(@"\\", StringComparison.Ordinal) ||
               path.StartsWith(VerbatimUncPrefix, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsValidBrowserLocation([NotNullWhen(true)] string? path)
    {
        return !string.IsNullOrWhiteSpace(path) &&
               (TryGetUncServerRoot(path, out _) || Directory.Exists(path));
    }

    public static bool IsAuxiliaryResolutionDeferred(string? path) => IsNetworkPath(path);

    public static bool IsNetworkPath(string? path)
    {
        return IsNetworkPath(path, ResolveDriveType);
    }

    internal static bool IsNetworkPath(string? path, Func<string, DriveType?> driveTypeResolver)
    {
        if (IsUncPath(path))
        {
            return true;
        }

        return TryGetDriveRoot(path, out string root) &&
               driveTypeResolver(root) == DriveType.Network;
    }

    public static bool TryGetNetworkRoot(string? path, out string networkRoot)
    {
        return TryGetNetworkRoot(path, ResolveDriveType, out networkRoot);
    }

    internal static bool TryGetNetworkRoot(
        string? path,
        Func<string, DriveType?> driveTypeResolver,
        out string networkRoot)
    {
        if (TryGetUncServerRoot(path, out _))
        {
            networkRoot = string.Empty;
            return false;
        }

        if (TryGetUncRoot(path, out networkRoot))
        {
            return true;
        }

        if (TryGetDriveRoot(path, out string driveRoot) && driveTypeResolver(driveRoot) == DriveType.Network)
        {
            networkRoot = driveRoot;
            return true;
        }

        networkRoot = string.Empty;
        return false;
    }

    public static string GetPathKind(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "Unknown";
        }

        if (IsUncPath(path))
        {
            return "UNC";
        }

        try
        {
            string? root = Path.GetPathRoot(path);
            if (!string.IsNullOrWhiteSpace(root) && root.Length >= 2 && char.IsLetter(root[0]) && root[1] == ':')
            {
                return ResolveDriveType(root) == DriveType.Network ? "MappedNetwork" : "DriveLetter";
            }
        }
        catch
        {
            // Unknown
        }

        return "Unknown";
    }

    public static string GetPathRoot(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "<empty>";
        }

        if (TryGetUncRoot(path, out string uncRoot))
        {
            return uncRoot;
        }

        try
        {
            string? root = Path.GetPathRoot(path);
            return string.IsNullOrWhiteSpace(root) ? "<none>" : root;
        }
        catch
        {
            return "<invalid>";
        }
    }

    public static bool TryGetDriveType(string? rootPath, out DriveType driveType)
    {
        driveType = DriveType.Unknown;
        if (string.IsNullOrWhiteSpace(rootPath))
        {
            return false;
        }

        try
        {
            driveType = (DriveType)GetDriveTypeW(rootPath);
            return true;
        }
        catch
        {
            driveType = DriveType.Unknown;
            return false;
        }
    }

    private static DriveType? ResolveDriveType(string root)
    {
        return TryGetDriveType(root, out DriveType driveType) ? driveType : null;
    }

    private static bool TryGetDriveRoot(string? path, out string root)
    {
        root = string.Empty;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            string? candidate = Path.GetPathRoot(path);
            if (!string.IsNullOrWhiteSpace(candidate) && candidate.Length >= 2 && char.IsLetter(candidate[0]) && candidate[1] == ':')
            {
                root = candidate;
                return true;
            }
        }
        catch
        {
            // Unknown
        }

        return false;
    }

    public static void LogDecision(
        string eventName,
        string scope,
        string caller,
        string? path,
        bool usedCached,
        bool resolvedSync,
        string reason)
    {
        LogService.Detail(
            $"[{eventName}] scope={scope} caller={caller} pathKind={GetPathKind(path)} pathRoot={GetPathRoot(path)} " +
            $"usedCached={usedCached} resolvedSync={resolvedSync} reason={reason}");
    }

    public static bool TryGetUncRoot(string? path, out string uncRoot)
    {
        uncRoot = string.Empty;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string candidate = path;
        if (candidate.StartsWith(VerbatimUncPrefix, StringComparison.OrdinalIgnoreCase))
        {
            candidate = @"\\" + candidate[VerbatimUncPrefix.Length..];
        }

        if (!candidate.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return false;
        }

        string trimmed = candidate.TrimStart('\\');
        string[] segments = trimmed.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2)
        {
            uncRoot = @"\\" + trimmed;
            return true;
        }

        uncRoot = $@"\\{segments[0]}\{segments[1]}";
        return true;
    }

    public static bool TryGetUncServerRoot(string? path, out string canonicalRoot)
    {
        canonicalRoot = string.Empty;
        if (!TryExtractNormalUncRemainder(path, out string remainder))
        {
            return false;
        }

        string trimmed = remainder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (trimmed.IndexOfAny(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }) >= 0 ||
            !IsValidUncSegment(trimmed))
        {
            return false;
        }

        canonicalRoot = @"\\" + trimmed;
        return true;
    }

    public static bool TryGetUncShareRootParent(string? path, out string serverRoot, out string shareName)
    {
        serverRoot = string.Empty;
        shareName = string.Empty;
        if (!TryExtractNormalUncRemainder(path, out string remainder))
        {
            return false;
        }

        string trimmed = remainder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (trimmed.IndexOf(Path.AltDirectorySeparatorChar) >= 0)
        {
            return false;
        }

        string[] segments = trimmed.Split(Path.DirectorySeparatorChar);
        if (segments.Length != 2 || !IsValidUncSegment(segments[0]) || !IsValidUncSegment(segments[1]))
        {
            return false;
        }

        serverRoot = @"\\" + segments[0];
        shareName = segments[1];
        return true;
    }

    private static bool TryExtractNormalUncRemainder(string? path, out string remainder)
    {
        remainder = string.Empty;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string trimmed = path.Trim();
        if ((!trimmed.StartsWith(@"\\", StringComparison.Ordinal) && !trimmed.StartsWith("//", StringComparison.Ordinal)) ||
            trimmed.StartsWith(@"\\?\", StringComparison.Ordinal) ||
            trimmed.StartsWith(@"\\.\", StringComparison.Ordinal) ||
            trimmed.Length <= 2 ||
            trimmed[2] == Path.DirectorySeparatorChar ||
            trimmed[2] == Path.AltDirectorySeparatorChar)
        {
            return false;
        }

        remainder = trimmed[2..];
        return true;
    }

    private static bool IsValidUncSegment(string segment)
    {
        if (string.IsNullOrWhiteSpace(segment) || segment == "." || segment == "..")
        {
            return false;
        }

        foreach (char c in segment)
        {
            if (c < 32 || c == '<' || c == '>' || c == ':' || c == '"' || c == '/' || c == '\\' || c == '|' || c == '?' || c == '*')
            {
                return false;
            }
        }

        return true;
    }
}
