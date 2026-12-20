using MidFD.Models;

namespace MidFD.Services;

public static class PackOutputPathService
{
    private static readonly string[] KnownArchiveSuffixes =
    [
        ".tar.bz2", ".tar.gz", ".tar.xz", ".tbz2", ".tgz", ".txz",
        ".7z", ".zip", ".tar", ".gz", ".bz2", ".xz", ".wim"
    ];

    public static string GetFormatExtension(PackArchiveFormat format) => format switch
    {
        PackArchiveFormat.SevenZip => ".7z",
        PackArchiveFormat.Tar => ".tar",
        PackArchiveFormat.GZip => ".gz",
        PackArchiveFormat.BZip2 => ".bz2",
        PackArchiveFormat.Xz => ".xz",
        PackArchiveFormat.Wim => ".wim",
        _ => ".zip"
    };

    public static string ResolveArchivePath(string outputDirectory, string outputName, PackArchiveFormat format)
    {
        string effectiveName = ApplyFormatExtension(outputName, format);
        return Path.IsPathRooted(effectiveName)
            ? Path.GetFullPath(effectiveName)
            : Path.GetFullPath(Path.Combine(outputDirectory, effectiveName));
    }

    public static string ResolveIndividualArchivePath(string outputDirectory, string sourcePath, PackArchiveFormat format)
        => Path.GetFullPath(Path.Combine(outputDirectory, Path.GetFileName(sourcePath) + GetFormatExtension(format)));

    public static IReadOnlyList<string> ResolveIndividualArchivePaths(
        string outputDirectory,
        IReadOnlyList<string> sourcePaths,
        PackArchiveFormat format)
        => sourcePaths.Select(path => ResolveIndividualArchivePath(outputDirectory, path, format)).ToArray();

    public static bool HasDuplicateOutputPaths(IReadOnlyList<string> outputArchivePaths)
    {
        ArgumentNullException.ThrowIfNull(outputArchivePaths);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in outputArchivePaths)
        {
            if (!seen.Add(Path.GetFullPath(path)))
            {
                return true;
            }
        }
        return false;
    }

    public static string? FindExistingOutputArtifact(IReadOnlyList<string> outputArchivePaths)
    {
        ArgumentNullException.ThrowIfNull(outputArchivePaths);
        return outputArchivePaths
            .SelectMany(SevenZipService.GetPackOutputArtifacts)
            .FirstOrDefault(File.Exists);
    }

    public static string ApplyFormatExtension(string archiveName, PackArchiveFormat format)
    {
        string extension = GetFormatExtension(format);
        string? directoryPart = Path.GetDirectoryName(archiveName);
        string fileNamePart = Path.GetFileName(archiveName);
        string baseName = StripKnownArchiveSuffix(fileNamePart);
        if (string.IsNullOrWhiteSpace(baseName))
        {
            baseName = "archive";
        }

        string resolvedFileName = baseName + extension;
        return string.IsNullOrWhiteSpace(directoryPart)
            ? resolvedFileName
            : Path.Combine(directoryPart, resolvedFileName);
    }

    public static string StripKnownArchiveSuffix(string fileName)
    {
        foreach (string suffix in KnownArchiveSuffixes.OrderByDescending(static suffix => suffix.Length))
        {
            if (fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return fileName[..^suffix.Length];
            }
        }
        return fileName;
    }
}
