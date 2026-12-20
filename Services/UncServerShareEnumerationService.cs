using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace MidFD.Services;

internal sealed record UncServerShareEntry(string ShareName, string FullPath);

internal sealed record UncServerShareEnumerationResult(
    bool Succeeded,
    int NativeErrorCode,
    string? ErrorMessage,
    IReadOnlyList<UncServerShareEntry> Shares);

internal static class UncServerShareEnumerationService
{
    internal const uint NERR_Success = 0;
    internal const uint ERROR_MORE_DATA = 234;
    internal const uint MAX_PREFERRED_LENGTH = 0xFFFFFFFFu;
    internal const uint STYPE_DISKTREE = 0x00000000u;
    internal const uint STYPE_SPECIAL = 0x80000000u;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct SHARE_INFO_1
    {
        public IntPtr shi1_netname;
        public uint shi1_type;
        public IntPtr shi1_remark;
    }

    internal delegate uint NetShareEnumDelegate(
        string serverName,
        uint level,
        out IntPtr bufPtr,
        uint prefMaxLen,
        out uint entriesRead,
        out uint totalEntries,
        ref uint resumeHandle);

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern uint NetShareEnum(
        [MarshalAs(UnmanagedType.LPWStr)] string? servername,
        uint level,
        out IntPtr bufptr,
        uint prefmaxlen,
        out uint entriesread,
        out uint totalentries,
        ref uint resume_handle);

    [DllImport("netapi32.dll")]
    private static extern uint NetApiBufferFree(IntPtr buffer);

    public static UncServerShareEnumerationResult EnumerateShares(string serverRoot)
    {
        return EnumerateShares(
            serverRoot,
            (string serverName, uint level, out IntPtr bufPtr, uint prefMaxLen, out uint entriesRead, out uint totalEntries, ref uint resumeHandle) =>
                NetShareEnum(serverName, level, out bufPtr, prefMaxLen, out entriesRead, out totalEntries, ref resumeHandle),
            static ptr => _ = NetApiBufferFree(ptr));
    }

    internal static UncServerShareEnumerationResult EnumerateShares(
        string serverRoot,
        NetShareEnumDelegate netShareEnum,
        Action<IntPtr> netApiBufferFree)
    {
        ArgumentNullException.ThrowIfNull(netShareEnum);
        ArgumentNullException.ThrowIfNull(netApiBufferFree);

        if (!NetworkPathResolutionPolicy.TryGetUncServerRoot(serverRoot, out string canonicalRoot))
        {
            return new UncServerShareEnumerationResult(
                Succeeded: false,
                NativeErrorCode: 87,
                ErrorMessage: $"無効なサーバールートです: {serverRoot}",
                Shares: Array.Empty<UncServerShareEntry>());
        }

        var shares = new List<UncServerShareEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        uint resumeHandle = 0;
        int structSize = Marshal.SizeOf<SHARE_INFO_1>();

        while (true)
        {
            IntPtr bufPtr = IntPtr.Zero;
            uint prevHandle = resumeHandle;
            uint status;
            uint entriesRead;

            try
            {
                status = netShareEnum(
                    canonicalRoot,
                    1,
                    out bufPtr,
                    MAX_PREFERRED_LENGTH,
                    out entriesRead,
                    out _,
                    ref resumeHandle);

                if (status != NERR_Success && status != ERROR_MORE_DATA)
                {
                    return new UncServerShareEnumerationResult(
                        Succeeded: false,
                        NativeErrorCode: unchecked((int)status),
                        ErrorMessage: FormatNativeErrorMessage(canonicalRoot, unchecked((int)status)),
                        Shares: Array.Empty<UncServerShareEntry>());
                }

                if (bufPtr != IntPtr.Zero && entriesRead > 0)
                {
                    for (int i = 0; i < (int)entriesRead; i++)
                    {
                        IntPtr itemPtr = IntPtr.Add(bufPtr, i * structSize);
                        SHARE_INFO_1 info = Marshal.PtrToStructure<SHARE_INFO_1>(itemPtr);
                        if (!IsPublicDiskShare(info.shi1_netname, info.shi1_type, out string shareName))
                        {
                            continue;
                        }

                        if (seen.Add(shareName))
                        {
                            shares.Add(new UncServerShareEntry(shareName, $@"{canonicalRoot}\{shareName}"));
                        }
                    }
                }
            }
            finally
            {
                if (bufPtr != IntPtr.Zero)
                {
                    netApiBufferFree(bufPtr);
                }
            }

            if (status == NERR_Success)
            {
                return new UncServerShareEnumerationResult(
                    Succeeded: true,
                    NativeErrorCode: 0,
                    ErrorMessage: null,
                    Shares: shares.ToArray());
            }

            // ERROR_MORE_DATA without resume handle progress or entries read would loop indefinitely.
            if (resumeHandle == prevHandle && entriesRead == 0)
            {
                return new UncServerShareEnumerationResult(
                    Succeeded: false,
                    NativeErrorCode: unchecked((int)ERROR_MORE_DATA),
                    ErrorMessage: $"共有フォルダ一覧の列挙が進行しませんでした: {canonicalRoot}",
                    Shares: Array.Empty<UncServerShareEntry>());
            }
        }
    }

    internal static bool IsPublicDiskShare(IntPtr namePtr, uint shareType, out string shareName)
    {
        shareName = string.Empty;
        if (namePtr == IntPtr.Zero)
        {
            return false;
        }

        if ((shareType & STYPE_SPECIAL) != 0 || (shareType & 0xFFu) != STYPE_DISKTREE)
        {
            return false;
        }

        string? rawName = Marshal.PtrToStringUni(namePtr);
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return false;
        }

        string trimmed = rawName.Trim();
        if (trimmed.EndsWith('$') || trimmed == "." || trimmed == "..")
        {
            return false;
        }

        if (trimmed.IndexOfAny(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }) >= 0)
        {
            return false;
        }

        foreach (char c in trimmed)
        {
            if (c < 32 || c == '<' || c == '>' || c == ':' || c == '"' || c == '/' || c == '\\' || c == '|' || c == '?' || c == '*')
            {
                return false;
            }
        }

        shareName = trimmed;
        return true;
    }

    private static string FormatNativeErrorMessage(string serverRoot, int errorCode)
    {
        return errorCode switch
        {
            5 => $"アクセスが拒否されました: {serverRoot}",
            53 => $"ネットワーク パスが見つかりません: {serverRoot}",
            1219 => $"既存の接続と異なる資格情報のため接続できません: {serverRoot}",
            1326 => $"ユーザー名またはパスワードが正しくありません: {serverRoot}",
            _ => $"共有フォルダ一覧を取得できませんでした ({errorCode}): {serverRoot}"
        };
    }
}
