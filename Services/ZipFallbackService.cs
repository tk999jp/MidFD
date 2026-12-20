using System.Buffers;
using System.IO.Compression;

namespace MidFD.Services;

public static class ZipFallbackService
{
    public static void Pack(
        string outputArchivePath,
        IReadOnlyList<string> sourcePaths,
        CancellationToken cancellationToken = default)
        => Pack(outputArchivePath, sourcePaths, cancellationToken, onChunkCopied: null);

    internal static void Pack(
        string outputArchivePath,
        IReadOnlyList<string> sourcePaths,
        CancellationToken cancellationToken,
        Action? onChunkCopied)
        => PackCore(outputArchivePath, sourcePaths, cancellationToken, onChunkCopied, null, null);

    public static void Pack(
        string outputArchivePath,
        IReadOnlyList<string> sourcePaths,
        CancellationToken cancellationToken,
        Action<long, long?> onProgress,
        Action? onFinalizing)
        => PackCore(outputArchivePath, sourcePaths, cancellationToken, null, onProgress, onFinalizing);

    private static void PackCore(
        string outputArchivePath,
        IReadOnlyList<string> sourcePaths,
        CancellationToken cancellationToken,
        Action? onChunkCopied,
        Action<long, long?>? onProgress,
        Action? onFinalizing)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string fullOutputPath = Path.GetFullPath(outputArchivePath);
        string? outputDirectory = Path.GetDirectoryName(fullOutputPath);
        if (string.IsNullOrWhiteSpace(outputDirectory) || !Directory.Exists(outputDirectory))
        {
            throw new DirectoryNotFoundException($"出力先フォルダが見つかりません: {outputDirectory}");
        }

        bool hasExistingArchive = File.Exists(fullOutputPath);
        string workingPath;
        do
        {
            workingPath = Path.Combine(
                outputDirectory,
                $"{Path.GetFileName(fullOutputPath)}.midfd-zipwork-{Guid.NewGuid():N}");
        }
        while (File.Exists(workingPath));

        Dictionary<string, long>? measuredLengths = null;
        long? totalBytes = null;
        long processedBytes = 0;
        if (onProgress is not null)
        {
            try
            {
                measuredLengths = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                long total = 0;
                foreach (string sourcePath in sourcePaths)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    IEnumerable<string> files = Directory.Exists(sourcePath)
                        ? EnumerateSourceFiles(sourcePath, workingPath)
                        : File.Exists(sourcePath) ? [sourcePath] : [];
                    foreach (string file in files)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        long length = new FileInfo(file).Length;
                        measuredLengths[Path.GetFullPath(file)] = length;
                        total = checked(total + length);
                    }
                }
                if (total > 0) totalBytes = total;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OverflowException or ArgumentException or NotSupportedException)
            {
                measuredLengths = null;
            }
            onProgress(0, totalBytes);
        }

        void OnChunk(int bytes, string path, long actualLength)
        {
            if (totalBytes.HasValue && (measuredLengths is null
                || !measuredLengths.TryGetValue(Path.GetFullPath(path), out long measured)
                || measured != actualLength)) totalBytes = null;
            try { processedBytes = checked(processedBytes + bytes); }
            catch (OverflowException) { processedBytes = long.MaxValue; totalBytes = null; }
            if (totalBytes.HasValue && processedBytes > totalBytes.Value) totalBytes = null;
            onProgress?.Invoke(processedBytes, totalBytes);
            if (bytes > 0) onChunkCopied?.Invoke();
        }

        bool committed = false;
        try
        {
            if (hasExistingArchive)
            {
                File.Copy(fullOutputPath, workingPath, overwrite: false);
            }

            using (ZipArchive archive = ZipFile.Open(workingPath, ZipArchiveMode.Update))
            {
                foreach (string sourcePath in sourcePaths)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (Directory.Exists(sourcePath))
                    {
                        AddDirectoryToArchive(archive, sourcePath, Path.GetFileName(sourcePath), workingPath, cancellationToken, OnChunk, onProgress is not null);
                        continue;
                    }

                    if (File.Exists(sourcePath))
                    {
                        string entryName = Path.GetFileName(sourcePath);
                        AddFileToArchive(archive, sourcePath, entryName, cancellationToken, OnChunk, onProgress is not null);
                    }
                }
                if (onProgress is not null && totalBytes.HasValue && processedBytes != totalBytes.Value)
                    onProgress(processedBytes, null);
                onFinalizing?.Invoke();
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(workingPath, fullOutputPath, overwrite: hasExistingArchive);
            committed = true;
        }
        finally
        {
            if (!committed)
            {
                TryDeleteIncompleteArchive(workingPath);
            }
        }
    }

    public static void Unpack(string archivePath, string extractToDirectory)
    {
        Unpack(archivePath, extractToDirectory, selectedEntries: null);
    }

    public static void Unpack(
        string archivePath,
        string extractToDirectory,
        System.Collections.Generic.IEnumerable<string>? selectedEntries = null,
        System.Threading.CancellationToken token = default,
        System.Action<string>? onOutputLine = null)
        => UnpackCore(archivePath, extractToDirectory, selectedEntries, approvedExpectations: null, token, onOutputLine);

    internal static void UnpackCore(
        string archivePath,
        string extractToDirectory,
        System.Collections.Generic.IEnumerable<string>? selectedEntries,
        IReadOnlyDictionary<string, DestinationExpectation>? approvedExpectations,
        System.Threading.CancellationToken token = default,
        System.Action<string>? onOutputLine = null,
        ArchiveExtractionProgressTracker? tracker = null)
    {
        string fullArchivePath = Path.GetFullPath(archivePath);
        string fullExtractPath = Path.GetFullPath(extractToDirectory);

        System.Collections.Generic.HashSet<string>? selectedSet = null;
        if (selectedEntries != null)
        {
            selectedSet = selectedEntries
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Select(NormalizeEntryName)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            if (selectedSet.Count == 0)
            {
                throw new InvalidOperationException("解凍対象のエントリが指定されていません。");
            }
        }

        using ZipArchive archive = ZipFile.OpenRead(fullArchivePath);
        var extractionPlan = new List<(ZipArchiveEntry Entry, string NormalizedName, string DestinationPath, bool IsDirectory)>();
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            token.ThrowIfCancellationRequested();

            string normalizedEntryName = NormalizeEntryName(entry.FullName);
            if (string.IsNullOrEmpty(normalizedEntryName))
            {
                continue;
            }

            if (selectedSet != null)
            {
                if (!selectedSet.Contains(normalizedEntryName))
                {
                    continue;
                }
            }

            bool isDirectory = normalizedEntryName.EndsWith("/");
            string destinationPath = GetSafeDestinationPath(fullExtractPath, normalizedEntryName);
            EnsureNoReparseTraversal(fullExtractPath, destinationPath, normalizedEntryName);
            extractionPlan.Add((entry, normalizedEntryName, destinationPath, isDirectory));
        }

        Directory.CreateDirectory(fullExtractPath);
        foreach ((ZipArchiveEntry entry, string normalizedEntryName, string destinationPath, bool isDirectory) in extractionPlan)
        {
            token.ThrowIfCancellationRequested();
            EnsureNoReparseTraversal(fullExtractPath, destinationPath, normalizedEntryName);

            onOutputLine?.Invoke(entry.FullName);

            if (isDirectory)
            {
                Directory.CreateDirectory(destinationPath);
            }
            else
            {
                string? parentDir = Path.GetDirectoryName(destinationPath);
                if (!string.IsNullOrEmpty(parentDir))
                {
                    Directory.CreateDirectory(parentDir);
                }

                ExtractEntrySafely(entry, destinationPath, approvedExpectations, token, tracker);
            }
        }
    }

    private static string NormalizeEntryName(string entryName)
    {
        return (entryName ?? string.Empty)
            .Replace('\\', '/')
            .TrimStart('/')
            .Trim();
    }

    private static string GetSafeDestinationPath(string destinationRoot, string entryName)
    {
        string normalizedRoot = Path.GetFullPath(destinationRoot);
        string destinationPath = Path.GetFullPath(Path.Combine(normalizedRoot, entryName));

        string rootWithSeparator = normalizedRoot.TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        if (!destinationPath.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"ZIP entry の展開先が解凍先フォルダ外です: {entryName}");
        }

        return destinationPath;
    }

    private static void EnsureNoReparseTraversal(string destinationRoot, string destinationPath, string entryName)
    {
        if (ReparsePointHelper.Exists(destinationRoot) && ReparsePointHelper.IsReparsePoint(destinationRoot))
        {
            throw new InvalidOperationException($"ZIP entry の展開先rootがreparse pointです: {entryName}");
        }

        string relativePath = Path.GetRelativePath(destinationRoot, destinationPath);
        string currentPath = Path.GetFullPath(destinationRoot);
        string[] components = relativePath.Split(
            new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
            StringSplitOptions.RemoveEmptyEntries);

        foreach (string component in components)
        {
            currentPath = Path.Combine(currentPath, component);
            if (ReparsePointHelper.Exists(currentPath) && ReparsePointHelper.IsReparsePoint(currentPath))
            {
                throw new InvalidOperationException($"ZIP entry の展開先にreparse pointを経由するpathがあります: {entryName}");
            }
        }
    }

    private static void AddDirectoryToArchive(
        ZipArchive archive,
        string sourceDirectoryPath,
        string entryRoot,
        string workingArchivePath,
        CancellationToken cancellationToken,
        Action<int, string, long> onChunkCopied,
        bool reportMetadata)
    {
        bool hasAnyEntry = false;
        foreach (string filePath in EnumerateSourceFiles(sourceDirectoryPath, workingArchivePath))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string relativePath = Path.GetRelativePath(sourceDirectoryPath, filePath);
            string entryName = Path.Combine(entryRoot, relativePath).Replace('\\', '/');
            AddFileToArchive(archive, filePath, entryName, cancellationToken, onChunkCopied, reportMetadata);
            hasAnyEntry = true;
        }

        if (!hasAnyEntry)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string directoryEntryName = entryRoot.TrimEnd('/', '\\') + "/";
            ReplaceEntry(archive, directoryEntryName);
            archive.CreateEntry(directoryEntryName);
        }
    }

    private static void AddFileToArchive(
        ZipArchive archive,
        string filePath,
        string entryName,
        CancellationToken cancellationToken,
        Action<int, string, long> onChunkCopied,
        bool reportMetadata)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ReplaceEntry(archive, entryName);
        ZipArchiveEntry entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
        try
        {
            DateTime lastWrite = File.GetLastWriteTime(filePath);
            if (lastWrite.Year >= 1980 && lastWrite.Year <= 2107)
            {
                entry.LastWriteTime = lastWrite;
            }
        }
        catch
        {
            // Keep default entry timestamp if metadata lookup fails.
        }

        using Stream sourceStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using Stream entryStream = entry.Open();
        if (reportMetadata) onChunkCopied(0, filePath, TryGetStreamLength(sourceStream));
        byte[] buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            int bytesRead;
            while ((bytesRead = sourceStream.Read(buffer, 0, buffer.Length)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                entryStream.Write(buffer, 0, bytesRead);
                onChunkCopied(bytesRead, filePath, reportMetadata ? TryGetStreamLength(sourceStream) : -1);
                cancellationToken.ThrowIfCancellationRequested();
            }
            if (reportMetadata) onChunkCopied(0, filePath, TryGetStreamLength(sourceStream));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static long TryGetStreamLength(Stream stream)
    {
        try { return stream.Length; }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException)
        {
            return -1;
        }
    }

    private static void ExtractEntrySafely(
        ZipArchiveEntry entry,
        string destinationPath,
        IReadOnlyDictionary<string, DestinationExpectation>? approvedExpectations,
        CancellationToken token,
        ArchiveExtractionProgressTracker? tracker = null)
    {
        string parentDir = Path.GetDirectoryName(Path.GetFullPath(destinationPath))
            ?? throw new DirectoryNotFoundException($"展開先の親directoryを取得できません: {destinationPath}");
        string tempPath = Path.Combine(parentDir, $".midfd-zip-tmp-{Guid.NewGuid():N}");

        Microsoft.Win32.SafeHandles.SafeFileHandle handle = CreateFileWNative(
            tempPath,
            0x40000000u | 0x00010000u, // GENERIC_WRITE | DELETE
            0u,
            IntPtr.Zero,
            1u,                        // CREATE_NEW
            0x00000080u,               // FILE_ATTRIBUTE_NORMAL
            IntPtr.Zero);
        if (handle.IsInvalid)
        {
            int err = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new IOException($"ZIP展開用の一時fileを作成できませんでした (Win32 {err}): {destinationPath}");
        }

        VerifiedObjectStamp? preparedIdentity = null;
        try
        {
            using (var destStream = new FileStream(handle, FileAccess.Write, bufferSize: 81920, isAsync: false))
            {
                try
                {
                    using Stream sourceStream = entry.Open();
                    byte[] buffer = ArrayPool<byte>.Shared.Rent(81920);
                    try
                    {
                        int read;
                        while ((read = sourceStream.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            token.ThrowIfCancellationRequested();
                            destStream.Write(buffer, 0, read);
                        }
                    }
                    finally
                    {
                        ArrayPool<byte>.Shared.Return(buffer);
                    }

                    destStream.Flush(flushToDisk: false);
                    token.ThrowIfCancellationRequested();
                    preparedIdentity = VerifiedFileSystemOperations.CaptureFromHandle(destStream.SafeFileHandle, tempPath);
                }
                catch
                {
                    TryMarkHandleDeleteOnClose(destStream.SafeFileHandle);
                    throw;
                }
            }
        }
        catch
        {
            if (!handle.IsClosed && !handle.IsInvalid)
            {
                TryMarkHandleDeleteOnClose(handle);
                handle.Dispose();
            }
            throw;
        }

        if (preparedIdentity is not { } preparedStamp)
        {
            return;
        }

        DestinationExpectation expectation;
        if (approvedExpectations != null)
        {
            if (!approvedExpectations.TryGetValue(destinationPath, out DestinationExpectation approved))
            {
                VerifiedFileSystemOperations.TryDeleteOwned(tempPath, preparedStamp);
                throw new InvalidOperationException($"ZIP展開計画に含まれないentryのため確定を拒否しました: {destinationPath}");
            }
            expectation = approved;
        }
        else
        {
            ObjectProbeResult destProbe = VerifiedFileSystemOperations.Probe(destinationPath);
            if (destProbe.Presence == ObjectPresence.Unknown)
            {
                VerifiedFileSystemOperations.TryDeleteOwned(tempPath, preparedStamp);
                throw new IOException($"ZIP展開先の状態を確認できないため中止しました: {destinationPath}");
            }
            if (destProbe.Presence == ObjectPresence.Present)
            {
                VerifiedFileSystemOperations.TryDeleteOwned(tempPath, preparedStamp);
                throw new IOException($"未承認の既存fileを上書きできません: {destinationPath}");
            }
            expectation = DestinationExpectation.ExpectMissing(destinationPath);
        }

        CommitPreparedResult commit = ArchiveExtractService.PublishExtractedEntry(
            tempPath,
            preparedStamp,
            expectation,
            token);
        if (commit.State == MidFD.Runtime.TransferItemExecutionState.Uncertain)
        {
            tracker?.MarkUncertain();
            throw new ExtractionCommitUncertainException(
                commit.ErrorMessage ?? $"ZIP entryの確定状態が不明なため残存物を保持しました: {destinationPath}");
        }
        if (commit.State != MidFD.Runtime.TransferItemExecutionState.DestinationCommitted)
        {
            throw new IOException(commit.ErrorMessage ?? $"ZIP entryの確定に失敗しました ({commit.State}): {destinationPath}");
        }
        tracker?.RecordCommitted(destinationPath, expectation.ExistingObject is not null);
    }

    private static void TryMarkHandleDeleteOnClose(Microsoft.Win32.SafeHandles.SafeFileHandle? handle)
    {
        try
        {
            if (handle is { IsInvalid: false, IsClosed: false })
            {
                var disposition = new FileDispositionInfoNative { DeleteFile = true };
                _ = SetFileInformationByHandleNative(
                    handle,
                    4, // FileDispositionInfo
                    ref disposition,
                    (uint)System.Runtime.InteropServices.Marshal.SizeOf<FileDispositionInfoNative>());
            }
        }
        catch
        {
            // Best-effort handle-based cleanup only.
        }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct FileDispositionInfoNative
    {
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.U1)]
        public bool DeleteFile;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileWNative(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true, EntryPoint = "SetFileInformationByHandle")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandleNative(
        Microsoft.Win32.SafeHandles.SafeFileHandle hFile,
        int fileInformationClass,
        ref FileDispositionInfoNative fileInformation,
        uint bufferSize);

    private static IEnumerable<string> EnumerateSourceFiles(string sourceDirectoryPath, string workingArchivePath)
    {
        string normalizedRoot = Path.GetFullPath(sourceDirectoryPath);
        if (ReparsePointHelper.Exists(normalizedRoot) && ReparsePointHelper.IsReparsePoint(normalizedRoot))
        {
            yield break;
        }

        var stack = new Stack<string>();
        stack.Push(normalizedRoot);

        while (stack.Count > 0)
        {
            string currentDir = stack.Pop();
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(currentDir);
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            foreach (string filePath in files)
            {
                string fullFilePath = Path.GetFullPath(filePath);
                if (string.Equals(fullFilePath, workingArchivePath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (ReparsePointHelper.Exists(fullFilePath) && ReparsePointHelper.IsReparsePoint(fullFilePath))
                {
                    continue;
                }
                yield return fullFilePath;
            }

            IEnumerable<string> subDirs;
            try
            {
                subDirs = Directory.EnumerateDirectories(currentDir);
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            foreach (string subDir in subDirs)
            {
                // A3: Never recurse into directory symlinks/junctions to prevent external traversal or cycles.
                if (ReparsePointHelper.Exists(subDir) && ReparsePointHelper.IsReparsePoint(subDir))
                {
                    continue;
                }
                stack.Push(subDir);
            }
        }
    }

    private static void TryDeleteIncompleteArchive(string archivePath)
    {
        try
        {
            if (File.Exists(archivePath))
            {
                File.Delete(archivePath);
            }
        }
        catch
        {
            // Best-effort cleanup of incomplete newly created archive.
        }
    }

    private static void ReplaceEntry(ZipArchive archive, string entryName)
    {
        ZipArchiveEntry? existing = archive.GetEntry(entryName);
        existing?.Delete();
    }
}
