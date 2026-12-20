using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using MidFD.Helpers;
using MidFD.Runtime;

namespace MidFD.Services;

internal enum ObjectPresence
{
    Missing,
    Present,
    Unknown
}

internal enum ObjectMatchMode
{
    SameObject,
    UnchangedObject
}

internal readonly record struct VerifiedObjectStamp(
    TransferFileSnapshot Snapshot,
    uint ReparseTag,
    string? LinkTarget)
{
    public bool IsDirectory => (Snapshot.Attributes & FileAttributes.Directory) != 0;
    public bool IsReparsePoint => (Snapshot.Attributes & FileAttributes.ReparsePoint) != 0;
}

internal readonly record struct ObjectProbeResult(
    ObjectPresence Presence,
    VerifiedObjectStamp? Stamp,
    string? ErrorMessage = null);

internal readonly record struct DestinationExpectation(
    string Path,
    VerifiedObjectStamp? ExistingObject,
    bool ReplaceApproved)
{
    public static DestinationExpectation ExpectMissing(string path)
        => new(path, ExistingObject: null, ReplaceApproved: false);

    public static DestinationExpectation ExpectExisting(string path, VerifiedObjectStamp existing, bool replaceApproved)
        => new(path, ExistingObject: existing, ReplaceApproved: replaceApproved);
}

internal readonly record struct CommitPreparedResult(
    TransferItemExecutionState State,
    VerifiedObjectStamp? CommittedObject,
    string? ErrorMessage = null);

internal readonly record struct CreatedFileResult(
    string Path,
    VerifiedObjectStamp Identity);

/// <summary>
/// 照合済みオブジェクトに対してハンドル単位の安全な削除・移動・確定・後処理を提供する共通基盤。
/// </summary>
internal static class VerifiedFileSystemOperations
{
    internal const uint DeleteAccess = 0x00010000;
    internal const uint GenericWrite = 0x40000000;
    internal const uint FileReadAttributes = 0x00000080;
    internal const uint FileWriteAttributes = 0x00000100;
    internal const uint FileShareRead = 0x00000001;
    internal const uint FileShareWrite = 0x00000002;
    internal const uint FileShareDelete = 0x00000004;
    internal const uint FileShareAll = FileShareRead | FileShareWrite | FileShareDelete;

    private const uint OpenExisting = 3;
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const uint FileFlagOpenReparsePoint = 0x00200000;
    private const int FileBasicInfoClass = 0;
    private const int FileRenameInfoClass = 3;
    private const int FileDispositionInfoClass = 4;
    private const int FileAttributeTagInfoClass = 9;
    private const uint MoveFileReplaceExisting = 0x00000001;
    private const int ErrorFileNotFound = 2;
    private const int ErrorPathNotFound = 3;

    public static ObjectProbeResult Probe(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return new ObjectProbeResult(ObjectPresence.Unknown, null, "パスが空です。");
        }

        try
        {
            string extended = ToExtendedWindowsPath(path);
            using SafeFileHandle handle = CreateFileW(
                extended,
                FileReadAttributes,
                FileShareAll,
                IntPtr.Zero,
                OpenExisting,
                FileFlagBackupSemantics | FileFlagOpenReparsePoint,
                IntPtr.Zero);

            if (handle.IsInvalid)
            {
                int error = Marshal.GetLastWin32Error();
                if (error == ErrorFileNotFound || error == ErrorPathNotFound)
                {
                    return new ObjectProbeResult(ObjectPresence.Missing, null);
                }

                return new ObjectProbeResult(
                    ObjectPresence.Unknown,
                    null,
                    $"オブジェクト状態を確認できません (Win32 {error}): {path}");
            }

            VerifiedObjectStamp stamp = CaptureFromHandle(handle, path);
            return new ObjectProbeResult(ObjectPresence.Present, stamp);
        }
        catch (Exception ex)
        {
            return new ObjectProbeResult(ObjectPresence.Unknown, null, ex.Message);
        }
    }

    public static VerifiedObjectStamp CaptureRequired(string path)
    {
        ObjectProbeResult probe = Probe(path);
        if (probe.Presence != ObjectPresence.Present || probe.Stamp is not { } stamp)
        {
            throw new IOException(
                probe.ErrorMessage ?? $"対象のidentityを確認できません ({probe.Presence}): {path}");
        }

        return stamp;
    }

    public static VerifiedObjectStamp CaptureFromHandle(SafeFileHandle handle, string path)
    {
        if (!GetFileInformationByHandle(handle, out ByHandleFileInformation info))
        {
            int error = Marshal.GetLastWin32Error();
            throw new IOException(
                $"開いたオブジェクトのidentityを取得できません: {path}",
                new Win32Exception(error));
        }

        bool isDirectory = ((FileAttributes)info.FileAttributes & FileAttributes.Directory) != 0;
        bool isReparse = ((FileAttributes)info.FileAttributes & FileAttributes.ReparsePoint) != 0;
        TransferFileSnapshot snapshot = SnapshotFromInformation(info, isDirectory);

        uint reparseTag = 0;
        string? linkTarget = null;
        if (isReparse)
        {
            if (GetFileInformationByHandleEx(
                handle,
                FileAttributeTagInfoClass,
                out FileAttributeTagInfo tagInfo,
                (uint)Marshal.SizeOf<FileAttributeTagInfo>()))
            {
                reparseTag = tagInfo.ReparseTag;
            }

            try
            {
                linkTarget = ReparsePointHelper.GetLinkTarget(path);
            }
            catch
            {
                linkTarget = null;
            }
        }

        return new VerifiedObjectStamp(snapshot, reparseTag, linkTarget);
    }

    public static bool Matches(VerifiedObjectStamp actual, VerifiedObjectStamp expected, ObjectMatchMode matchMode)
    {
        if (actual.IsDirectory != expected.IsDirectory || actual.IsReparsePoint != expected.IsReparsePoint)
        {
            return false;
        }

        if (expected.Snapshot.VolumeSerialNumber != 0 || expected.Snapshot.FileIndex != 0)
        {
            if (actual.Snapshot.VolumeSerialNumber != expected.Snapshot.VolumeSerialNumber
                || actual.Snapshot.FileIndex != expected.Snapshot.FileIndex)
            {
                return false;
            }
        }
        else if (!actual.IsDirectory && actual.Snapshot != expected.Snapshot)
        {
            return false;
        }

        if (expected.Snapshot.CreationUtcTicks != 0
            && actual.Snapshot.CreationUtcTicks != expected.Snapshot.CreationUtcTicks)
        {
            return false;
        }

        if (actual.IsReparsePoint && expected.ReparseTag != 0 && actual.ReparseTag != expected.ReparseTag)
        {
            return false;
        }

        if (matchMode == ObjectMatchMode.SameObject)
        {
            return true;
        }

        // UnchangedObject
        if (actual.IsReparsePoint)
        {
            if (!string.Equals(actual.LinkTarget, expected.LinkTarget, StringComparison.Ordinal))
            {
                return false;
            }
        }

        if (actual.IsDirectory)
        {
            return (actual.Snapshot.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint))
                == (expected.Snapshot.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint));
        }

        return actual.Snapshot.Length == expected.Snapshot.Length
            && actual.Snapshot.LastWriteUtcTicks == expected.Snapshot.LastWriteUtcTicks
            && actual.Snapshot.Attributes == expected.Snapshot.Attributes;
    }

    internal static bool SnapshotMatchesExpected(TransferFileSnapshot actual, TransferFileSnapshot expected, bool isDirectory)
    {
        if (expected.VolumeSerialNumber != 0 || expected.FileIndex != 0)
        {
            if (actual.VolumeSerialNumber != expected.VolumeSerialNumber || actual.FileIndex != expected.FileIndex)
            {
                return false;
            }
        }
        else if (!isDirectory && actual != expected)
        {
            return false;
        }

        if (isDirectory)
        {
            return (actual.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint))
                == (expected.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint));
        }

        return actual.Length == expected.Length
            && actual.CreationUtcTicks == expected.CreationUtcTicks
            && actual.LastWriteUtcTicks == expected.LastWriteUtcTicks
            && actual.Attributes == expected.Attributes;
    }

    internal static SafeFileHandle OpenPathHandle(
        string path,
        uint desiredAccess,
        uint shareMode,
        bool isDirectory,
        bool openReparsePoint)
    {
        uint flags = (isDirectory ? FileFlagBackupSemantics : 0)
            | (openReparsePoint ? FileFlagOpenReparsePoint : 0);
        SafeFileHandle handle = CreateFileW(
            ToExtendedWindowsPath(path),
            desiredAccess,
            shareMode,
            IntPtr.Zero,
            OpenExisting,
            flags,
            IntPtr.Zero);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new IOException(
                $"ファイルidentityを開けません。安全のため操作を保留しました: {path}",
                new Win32Exception(error));
        }

        return handle;
    }

    internal static TransferFileSnapshot GetHandleSnapshot(SafeFileHandle handle, bool isDirectory)
    {
        if (!GetFileInformationByHandle(handle, out ByHandleFileInformation information))
        {
            throw new IOException(
                "開いたファイルのidentityを再確認できません。安全のため操作を保留しました。",
                new Win32Exception(Marshal.GetLastWin32Error()));
        }

        return SnapshotFromInformation(information, isDirectory);
    }

    internal static void MarkHandleForDeletion(SafeFileHandle handle, string path)
    {
        var disposition = new FileDispositionInfo { DeleteFile = true };
        if (!SetFileInformationByHandle(
            handle,
            FileDispositionInfoClass,
            ref disposition,
            (uint)Marshal.SizeOf<FileDispositionInfo>()))
        {
            throw new IOException(
                $"確定identityのオブジェクトを削除できません。対象を保持しています: {path}",
                new Win32Exception(Marshal.GetLastWin32Error()));
        }
    }

    public static void DeleteVerified(
        string path,
        VerifiedObjectStamp expected,
        ObjectMatchMode matchMode = ObjectMatchMode.SameObject)
    {
        uint desiredAccess = DeleteAccess | FileReadAttributes
            | ((expected.Snapshot.Attributes & FileAttributes.ReadOnly) != 0 ? FileWriteAttributes : 0);
        using SafeFileHandle handle = OpenPathHandle(
            path,
            desiredAccess,
            FileShareRead,
            expected.IsDirectory,
            openReparsePoint: true);

        VerifiedObjectStamp actual = CaptureFromHandle(handle, path);
        if (!Matches(actual, expected, matchMode))
        {
            throw new IOException($"削除対象のidentityが変化したため保持しました: {path}");
        }

        if ((actual.Snapshot.Attributes & FileAttributes.ReadOnly) != 0)
        {
            ClearReadOnlyOnHandle(handle, actual.Snapshot.Attributes, path);
        }

        MarkHandleForDeletion(handle, path);
    }

    public static VerifiedObjectStamp RenameVerified(
        string sourcePath,
        string destinationPath,
        VerifiedObjectStamp expected,
        ObjectMatchMode matchMode = ObjectMatchMode.SameObject)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || string.IsNullOrWhiteSpace(destinationPath))
        {
            throw new ArgumentException("移動元または移動先パスが空です。");
        }

        string fullDest = Path.GetFullPath(destinationPath);
        using SafeFileHandle handle = OpenPathHandle(
            sourcePath,
            DeleteAccess | FileReadAttributes,
            FileShareRead,
            expected.IsDirectory,
            openReparsePoint: true);

        VerifiedObjectStamp actual = CaptureFromHandle(handle, sourcePath);
        if (!Matches(actual, expected, matchMode))
        {
            throw new IOException($"移動対象のidentityが変化したため中止しました: {sourcePath}");
        }

        RenameHandleNoOverwrite(handle, fullDest, sourcePath);
        return CaptureFromHandle(handle, fullDest);
    }

    public static CommitPreparedResult CommitPrepared(
        string preparedPath,
        VerifiedObjectStamp preparedIdentity,
        DestinationExpectation destination,
        CancellationToken token = default)
    {
        if (token.IsCancellationRequested)
        {
            TryDeleteOwned(preparedPath, preparedIdentity);
            return new CommitPreparedResult(TransferItemExecutionState.NotCompleted, null, "確定前にキャンセルされました。");
        }

        ObjectProbeResult preparedProbe = Probe(preparedPath);
        if (preparedProbe.Presence != ObjectPresence.Present
            || preparedProbe.Stamp is not { } currentPrepared
            || !Matches(currentPrepared, preparedIdentity, ObjectMatchMode.SameObject))
        {
            return new CommitPreparedResult(
                TransferItemExecutionState.NotCompleted,
                null,
                $"準備オブジェクトの所有権を確認できないため確定を中止しました: {preparedPath}");
        }

        string fullDest = Path.GetFullPath(destination.Path);
        if (destination.ExistingObject is not { } expectedExisting)
        {
            // 新規宛先期待: 置換フラグなしのhandle renameを使用
            ObjectProbeResult destProbe = Probe(fullDest);
            if (destProbe.Presence != ObjectPresence.Missing)
            {
                TryDeleteOwned(preparedPath, preparedIdentity);
                return new CommitPreparedResult(
                    TransferItemExecutionState.NotCompleted,
                    null,
                    $"宛先が既に存在するか状態を確認できないため上書きしません: {fullDest}");
            }

            try
            {
                VerifiedObjectStamp committed = RenameVerified(
                    preparedPath,
                    fullDest,
                    preparedIdentity,
                    ObjectMatchMode.SameObject);
                return new CommitPreparedResult(TransferItemExecutionState.DestinationCommitted, committed);
            }
            catch (Exception ex)
            {
                return EvaluateCommitFailureState(preparedPath, preparedIdentity, expectedExisting: null, fullDest, ex.Message);
            }
        }

        // 既存宛先置換期待
        if (!destination.ReplaceApproved)
        {
            TryDeleteOwned(preparedPath, preparedIdentity);
            return new CommitPreparedResult(
                TransferItemExecutionState.NotCompleted,
                null,
                $"既存宛先への上書きが承認されていないため中止しました: {fullDest}");
        }

        ObjectProbeResult currentDestProbe = Probe(fullDest);
        if (currentDestProbe.Presence != ObjectPresence.Present
            || currentDestProbe.Stamp is not { } currentDest
            || !Matches(currentDest, expectedExisting, ObjectMatchMode.UnchangedObject))
        {
            TryDeleteOwned(preparedPath, preparedIdentity);
            return new CommitPreparedResult(
                TransferItemExecutionState.NotCompleted,
                null,
                $"宛先の状態が承認時から変化したか確認できないため上書きを中止しました: {fullDest}");
        }

        if (token.IsCancellationRequested)
        {
            TryDeleteOwned(preparedPath, preparedIdentity);
            return new CommitPreparedResult(TransferItemExecutionState.NotCompleted, null, "確定直前にキャンセルされました。");
        }

        if (!MoveFileExW(ToExtendedWindowsPath(preparedPath), ToExtendedWindowsPath(fullDest), MoveFileReplaceExisting))
        {
            int err = Marshal.GetLastWin32Error();
            return EvaluateCommitFailureState(
                preparedPath,
                preparedIdentity,
                expectedExisting,
                fullDest,
                $"宛先への確定移動に失敗しました (Win32 {err}): {fullDest}");
        }

        ObjectProbeResult afterProbe = Probe(fullDest);
        if (afterProbe.Presence == ObjectPresence.Present
            && afterProbe.Stamp is { } committedAfter
            && Matches(committedAfter, preparedIdentity, ObjectMatchMode.SameObject))
        {
            return new CommitPreparedResult(TransferItemExecutionState.DestinationCommitted, committedAfter);
        }

        return new CommitPreparedResult(
            TransferItemExecutionState.Uncertain,
            afterProbe.Stamp,
            $"確定移動後の宛先identityを確認できないため状態を不確定と判定しました: {fullDest}");
    }

    public static bool TryDeleteOwned(string? path, VerifiedObjectStamp? expected)
    {
        if (string.IsNullOrWhiteSpace(path) || expected is not { } stamp)
        {
            return false;
        }

        try
        {
            DeleteVerified(path, stamp, ObjectMatchMode.SameObject);
            return true;
        }
        catch
        {
            return false;
        }
    }

    internal static void DeleteVerifiedPath(
        string path,
        TransferFileSnapshot expected,
        bool isDirectory,
        bool openReparsePoint)
    {
        using SafeFileHandle handle = OpenPathHandle(
            path,
            DeleteAccess | FileReadAttributes,
            FileShareRead,
            isDirectory,
            openReparsePoint);
        TransferFileSnapshot actual = GetHandleSnapshot(handle, isDirectory);
        if (!SnapshotMatchesExpected(actual, expected, isDirectory))
        {
            throw new IOException($"削除対象のidentityが変化したため保持しました: {path}");
        }

        MarkHandleForDeletion(handle, path);
    }

    internal static void TryDeleteOwnedTempPath(
        string? tempPath,
        TransferFileSnapshot? expectedIdentity,
        bool isDirectory,
        bool openReparsePoint)
    {
        if (string.IsNullOrWhiteSpace(tempPath) || expectedIdentity is not { } expectedValue)
        {
            return;
        }

        try
        {
            DeleteVerifiedPath(tempPath, expectedValue, isDirectory, openReparsePoint);
        }
        catch
        {
            // Best-effort cleanup only when identity verification succeeds.
        }
    }

    private static CommitPreparedResult EvaluateCommitFailureState(
        string preparedPath,
        VerifiedObjectStamp preparedIdentity,
        VerifiedObjectStamp? expectedExisting,
        string destinationPath,
        string failureMessage)
    {
        ObjectProbeResult destAfter = Probe(destinationPath);
        if (destAfter.Presence == ObjectPresence.Present
            && destAfter.Stamp is { } destStamp
            && Matches(destStamp, preparedIdentity, ObjectMatchMode.SameObject))
        {
            return new CommitPreparedResult(TransferItemExecutionState.DestinationCommitted, destStamp);
        }

        if (expectedExisting is { } oldDest)
        {
            if (destAfter.Presence == ObjectPresence.Present
                && destAfter.Stamp is { } currentOld
                && Matches(currentOld, oldDest, ObjectMatchMode.SameObject))
            {
                TryDeleteOwned(preparedPath, preparedIdentity);
                return new CommitPreparedResult(TransferItemExecutionState.NotCompleted, null, failureMessage);
            }
        }
        else if (destAfter.Presence == ObjectPresence.Missing)
        {
            TryDeleteOwned(preparedPath, preparedIdentity);
            return new CommitPreparedResult(TransferItemExecutionState.NotCompleted, null, failureMessage);
        }

        return new CommitPreparedResult(TransferItemExecutionState.Uncertain, destAfter.Stamp, failureMessage);
    }

    internal static void ClearReadOnlyOnHandle(SafeFileHandle handle, FileAttributes currentAttributes, string path)
    {
        uint newAttrs = (uint)(currentAttributes & ~FileAttributes.ReadOnly);
        if (newAttrs == 0)
        {
            newAttrs = (uint)FileAttributes.Normal;
        }

        var basicInfo = new FileBasicInfo { FileAttributes = newAttrs };
        if (!SetFileInformationByHandle(
            handle,
            FileBasicInfoClass,
            ref basicInfo,
            (uint)Marshal.SizeOf<FileBasicInfo>()))
        {
            int error = Marshal.GetLastWin32Error();
            throw new IOException(
                $"読み取り専用属性を解除できないため削除を中止しました: {path}",
                new Win32Exception(error));
        }
    }

    private static void RenameHandleNoOverwrite(SafeFileHandle handle, string destinationPath, string sourcePath)
    {
        string fullDest = Path.GetFullPath(destinationPath);
        if (string.IsNullOrWhiteSpace(fullDest))
        {
            throw new IOException($"移動先パスが不正です: {destinationPath}");
        }

        byte[] nameBytes = Encoding.Unicode.GetBytes(fullDest);
        // FILE_RENAME_INFO layout on 64-bit:
        //   0: ReplaceIfExists (BYTE/BOOL, padded to 8 bytes)
        //   8: RootDirectory (IntPtr, NULL for full path)
        //  16: FileNameLength (DWORD, byte length without trailing NUL)
        //  20: FileName (WCHAR[], buffer includes trailing NUL)
        int offsetRoot = IntPtr.Size;
        int offsetLen = offsetRoot + IntPtr.Size;
        int offsetName = offsetLen + sizeof(uint);
        int bufferSize = offsetName + nameBytes.Length + sizeof(char);

        IntPtr buffer = Marshal.AllocHGlobal(bufferSize);
        try
        {
            for (int i = 0; i < bufferSize; i++) Marshal.WriteByte(buffer, i, 0);
            Marshal.WriteInt32(buffer, offsetLen, nameBytes.Length);
            Marshal.Copy(nameBytes, 0, IntPtr.Add(buffer, offsetName), nameBytes.Length);

            if (!SetFileInformationByHandleRaw(handle, FileRenameInfoClass, buffer, (uint)bufferSize))
            {
                int error = Marshal.GetLastWin32Error();
                throw new IOException(
                    $"オブジェクトの安全な移動に失敗しました (Win32 {error}): {sourcePath} -> {destinationPath}",
                    new Win32Exception(error));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    internal static string ToExtendedWindowsPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return path;
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path;
        string full = Path.GetFullPath(path);
        if (full.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return @"\\?\UNC\" + full[2..];
        }

        return @"\\?\" + full;
    }

    private static TransferFileSnapshot SnapshotFromInformation(ByHandleFileInformation information, bool isDirectory)
    {
        static long ToUtcTicks(NativeFileTime value)
        {
            long fileTime = unchecked((long)(((ulong)value.HighDateTime << 32) | value.LowDateTime));
            return DateTime.FromFileTimeUtc(fileTime).Ticks;
        }

        long length = isDirectory ? 0 : unchecked((long)(((ulong)information.FileSizeHigh << 32) | information.FileSizeLow));
        ulong fileIndex = ((ulong)information.FileIndexHigh << 32) | information.FileIndexLow;
        return new TransferFileSnapshot(
            length,
            ToUtcTicks(information.CreationTime),
            ToUtcTicks(information.LastWriteTime),
            (FileAttributes)information.FileAttributes,
            information.VolumeSerialNumber,
            fileIndex);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeFileTime
    {
        public uint LowDateTime;
        public uint HighDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public NativeFileTime CreationTime;
        public NativeFileTime LastAccessTime;
        public NativeFileTime LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileBasicInfo
    {
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public long ChangeTime;
        public uint FileAttributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileDispositionInfo
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool DeleteFile;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileAttributeTagInfo
    {
        public uint FileAttributes;
        public uint ReparseTag;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFileW(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "GetFileInformationByHandle")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleFileInformation information);

    [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "GetFileInformationByHandleEx")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(
        SafeFileHandle file,
        int fileInformationClass,
        out FileAttributeTagInfo fileInformation,
        uint bufferSize);

    [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "SetFileInformationByHandle")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(
        SafeFileHandle file,
        int fileInformationClass,
        ref FileDispositionInfo fileInformation,
        uint bufferSize);

    [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "SetFileInformationByHandle")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(
        SafeFileHandle file,
        int fileInformationClass,
        ref FileBasicInfo fileInformation,
        uint bufferSize);

    [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "SetFileInformationByHandle")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandleRaw(
        SafeFileHandle file,
        int fileInformationClass,
        IntPtr fileInformation,
        uint bufferSize);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "MoveFileExW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveFileExW(string existingFileName, string newFileName, uint flags);
}
