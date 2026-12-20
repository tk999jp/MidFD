using MidFD.Configuration.Storage;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace MidFD.Services;

public sealed class ArchiveEntryPreviewResult
{
    public bool IsSupported { get; init; }
    public bool IsTruncated { get; init; }
    public string Text { get; init; } = string.Empty;
}

public static class ArchiveEntryPreviewService
{
    private static readonly AppStoragePaths StoragePaths = LegacyStoragePathProvider.CreateDefault().GetPaths();
    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".csv", ".log", ".json", ".xml", ".ini",
        ".yaml", ".yml", ".cs", ".csproj", ".config", ".bat", ".ps1"
    };

    public static bool IsTextFile(string entryPath)
    {
        string ext = Path.GetExtension(entryPath);
        return TextExtensions.Contains(ext);
    }

    public static ArchiveEntryPreviewResult GetZipEntryTextPreview(string archivePath, string entryPath, int maxBytes = 64 * 1024)
    {
        if (!File.Exists(archivePath))
        {
            return new ArchiveEntryPreviewResult { IsSupported = false, Text = UiText.Get("archive.preview.archiveMissing") };
        }

        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            Encoding sjis = Encoding.GetEncoding("shift_jis");
            using ZipArchive archive = ZipFile.Open(archivePath, ZipArchiveMode.Read, sjis);
            string targetNormalized = NormalizeEntryName(entryPath);
            ZipArchiveEntry? targetEntry = null;

            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                if (string.Equals(NormalizeEntryName(entry.FullName), targetNormalized, StringComparison.OrdinalIgnoreCase))
                {
                    targetEntry = entry;
                    break;
                }
            }

            if (targetEntry == null)
            {
                return new ArchiveEntryPreviewResult { IsSupported = false, Text = UiText.Get("archive.preview.entryMissing") };
            }

            if (targetEntry.Length == 0)
            {
                return new ArchiveEntryPreviewResult { IsSupported = true, Text = string.Empty };
            }

            using Stream stream = targetEntry.Open();
            byte[] buffer = new byte[maxBytes];
            int bytesRead = ReadExactOrEnd(stream, buffer, maxBytes);
            bool isTruncated = targetEntry.Length > bytesRead;

            string text = DetectEncodingAndGetString(buffer, bytesRead);

            if (isTruncated)
            {
                text += "\r\n\r\n" + UiText.Get("archive.preview.truncated");
            }

            return new ArchiveEntryPreviewResult
            {
                IsSupported = true,
                IsTruncated = isTruncated,
                Text = text
            };
        }
        catch (Exception ex)
        {
            return new ArchiveEntryPreviewResult { IsSupported = false, Text = UiText.Format("archive.preview.readFailed", ex.Message) };
        }
    }
    public static ArchiveEntryPreviewResult Get7zEntryTextPreview(string archivePath, string entryPath, string? sevenZipPath, int maxBytes = 64 * 1024)
    {
        if (!File.Exists(archivePath))
        {
            return new ArchiveEntryPreviewResult { IsSupported = false, Text = UiText.Get("archive.preview.archiveMissing") };
        }

        string? exePath = SevenZipService.ResolveCliExecutable(sevenZipPath);
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            return new ArchiveEntryPreviewResult { IsSupported = false, Text = UiText.Get("archive.preview.sevenZipNotConfigured") };
        }

        string tempDir = Path.Combine(Current7zPreviewTempRoot, $"midfd-7z-preview-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(tempDir);

            // 7z x "archive" -o"tempDir" "entryPath" -y
            var result = SevenZipService.ExtractSelectionToOwnedDirectory(
                exePath,
                archivePath,
                tempDir,
                new[] { entryPath },
                default);

            if (result.ExitCode != 0)
            {
                return new ArchiveEntryPreviewResult { IsSupported = false, Text = UiText.Format("archive.preview.sevenZipExtractionFailed", result.ExitCode, result.Error) };
            }

            // 展開されたファイルを検索
            string expectedPath = Path.Combine(tempDir, entryPath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(expectedPath))
            {
                // 例外的なパス展開（フラット展開等）に備え、reparse pointを追跡せずフォルダ内を探索
                expectedPath = FindFirstRegularFileNoFollow(tempDir) ?? string.Empty;
                if (string.IsNullOrEmpty(expectedPath))
                {
                    return new ArchiveEntryPreviewResult { IsSupported = false, Text = UiText.Get("archive.preview.extractedFileMissing") };
                }
            }

            using var stream = File.OpenRead(expectedPath);
            long fileLength = stream.Length;
            byte[] buffer = new byte[maxBytes];
            int bytesRead = ReadExactOrEnd(stream, buffer, maxBytes);
            bool isTruncated = fileLength > bytesRead;

            string text = DetectEncodingAndGetString(buffer, bytesRead);

            if (isTruncated)
            {
                text += "\r\n\r\n" + UiText.Get("archive.preview.truncated");
            }

            return new ArchiveEntryPreviewResult
            {
                IsSupported = true,
                IsTruncated = isTruncated,
                Text = text
            };
        }
        catch (Exception ex)
        {
            return new ArchiveEntryPreviewResult { IsSupported = false, Text = UiText.Format("archive.preview.readFailed", ex.Message) };
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, true);
                }
            }
            catch
            {
                // 一時ディレクトリのクリーンアップ失敗は無視
            }
        }
    }

    internal static string Current7zPreviewTempRoot => StoragePaths.TempRoot;

    private static string NormalizeEntryName(string entryName)
    {
        return (entryName ?? string.Empty)
            .Replace('\\', '/')
            .TrimStart('/')
            .TrimEnd('/');
    }

    private static string? FindFirstRegularFileNoFollow(string rootDir)
    {
        var stack = new Stack<string>();
        stack.Push(Path.GetFullPath(rootDir));
        while (stack.Count > 0)
        {
            string dir = stack.Pop();
            foreach (string file in Directory.EnumerateFiles(dir))
            {
                if (!ReparsePointHelper.IsReparsePoint(file))
                {
                    return file;
                }
            }
            foreach (string subDir in Directory.EnumerateDirectories(dir))
            {
                if (!ReparsePointHelper.IsReparsePoint(subDir))
                {
                    stack.Push(subDir);
                }
            }
        }
        return null;
    }

    private static int ReadExactOrEnd(Stream stream, byte[] buffer, int maxBytes)
    {
        int totalRead = 0;
        while (totalRead < maxBytes)
        {
            int read = stream.Read(buffer, totalRead, maxBytes - totalRead);
            if (read <= 0)
            {
                break;
            }
            totalRead += read;
        }
        return totalRead;
    }

    private static string DetectEncodingAndGetString(byte[] buffer, int length)
    {
        if (length == 0) return string.Empty;

        // BOMの判定
        if (length >= 3 && buffer[0] == 0xEF && buffer[1] == 0xBB && buffer[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(buffer, 3, length - 3);
        }
        if (length >= 2 && buffer[0] == 0xFF && buffer[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(buffer, 2, length - 2);
        }
        if (length >= 2 && buffer[0] == 0xFE && buffer[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(buffer, 2, length - 2);
        }

        try
        {
            var utf8Throw = new UTF8Encoding(false, true);
            return utf8Throw.GetString(buffer, 0, length);
        }
        catch
        {
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                Encoding sjis = Encoding.GetEncoding("shift_jis");
                return sjis.GetString(buffer, 0, length);
            }
            catch
            {
                return Encoding.UTF8.GetString(buffer, 0, length);
            }
        }
    }
}
