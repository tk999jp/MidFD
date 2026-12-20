using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;

namespace MidFD.Services;

internal readonly record struct ShellLinkCreationResult(
    bool Succeeded,
    string? CreatedPath,
    string? ErrorMessage);

internal static class ShellLinkCreationService
{
    private static readonly Guid CLSID_ShellLink = new("00021401-0000-0000-C000-000000000046");
    private static readonly Guid IID_IShellLinkW = new("000214F9-0000-0000-C000-000000000046");

    public static ShellLinkCreationResult CreateShortcut(string targetPath, string destinationDirectory)
    {
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            return new ShellLinkCreationResult(false, null, "対象パスが空です。");
        }

        if (string.IsNullOrWhiteSpace(destinationDirectory) || !Directory.Exists(destinationDirectory))
        {
            return new ShellLinkCreationResult(false, null, $"作成先フォルダが見つかりません: {destinationDirectory}");
        }

        if (!File.Exists(targetPath) && !Directory.Exists(targetPath))
        {
            return new ShellLinkCreationResult(false, null, $"ショートカットの対象が見つかりません: {targetPath}");
        }

        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
        {
            return CreateShortcutCore(targetPath, destinationDirectory);
        }

        ShellLinkCreationResult result = default;
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = CreateShortcutCore(targetPath, destinationDirectory);
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        })
        {
            IsBackground = true
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (captured != null)
        {
            return new ShellLinkCreationResult(false, null, captured.Message);
        }

        return result;
    }

    internal static bool TryReadShortcutTarget(string shortcutPath, out string targetPath, out string workingDirectory)
    {
        targetPath = string.Empty;
        workingDirectory = string.Empty;
        if (string.IsNullOrWhiteSpace(shortcutPath) || !File.Exists(shortcutPath))
        {
            return false;
        }

        bool RunRead(out string readTarget, out string readWorkDir)
        {
            readTarget = string.Empty;
            readWorkDir = string.Empty;
            Type? shellLinkType = Type.GetTypeFromCLSID(CLSID_ShellLink);
            if (shellLinkType == null)
            {
                return false;
            }

            object? comObj = Activator.CreateInstance(shellLinkType);
            if (comObj == null)
            {
                return false;
            }

            try
            {
                var persistFile = (IPersistFile)comObj;
                persistFile.Load(shortcutPath, 0 /* STGM_READ */);

                var shellLink = (IShellLinkW)comObj;
                var pathBuffer = new StringBuilder(1024);
                int hrPath = shellLink.GetPath(pathBuffer, pathBuffer.Capacity, IntPtr.Zero, 0);
                if (hrPath < 0)
                {
                    return false;
                }

                var workDirBuffer = new StringBuilder(1024);
                _ = shellLink.GetWorkingDirectory(workDirBuffer, workDirBuffer.Capacity);
                readTarget = pathBuffer.ToString();
                readWorkDir = workDirBuffer.ToString();
                return !string.IsNullOrWhiteSpace(readTarget);
            }
            finally
            {
                Marshal.FinalReleaseComObject(comObj);
            }
        }

        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
        {
            return RunRead(out targetPath, out workingDirectory);
        }

        bool ok = false;
        string t = string.Empty;
        string w = string.Empty;
        var thread = new Thread(() => ok = RunRead(out t, out w)) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        targetPath = t;
        workingDirectory = w;
        return ok;
    }

    private static ShellLinkCreationResult CreateShortcutCore(string targetPath, string destinationDirectory)
    {
        string normalizedTarget = Path.GetFullPath(targetPath);
        string trimmedTarget = normalizedTarget.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string baseName = Path.GetFileName(trimmedTarget);
        if (string.IsNullOrWhiteSpace(baseName))
        {
            baseName = trimmedTarget.TrimEnd(':');
        }
        else if (baseName.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && baseName.Length > 4)
        {
            baseName = baseName[..^4];
        }

        string workingDirectory = Directory.Exists(normalizedTarget)
            ? normalizedTarget
            : (Path.GetDirectoryName(trimmedTarget) ?? string.Empty);

        string tempPath = Path.Combine(destinationDirectory, $".midfd-shortcut-{Guid.NewGuid():N}.tmp.lnk");
        bool tempCreatedByUs = false;
        try
        {
            using (var tempStream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                tempCreatedByUs = true;
            }

            WriteShortcutFile(tempPath, normalizedTarget, workingDirectory);

            for (int suffix = 1; suffix <= 9999; suffix++)
            {
                string candidateName = suffix == 1
                    ? $"{baseName} - ショートカット.lnk"
                    : $"{baseName} - ショートカット ({suffix}).lnk";
                string candidatePath = Path.Combine(destinationDirectory, candidateName);
                if (File.Exists(candidatePath) || Directory.Exists(candidatePath))
                {
                    continue;
                }

                try
                {
                    File.Move(tempPath, candidatePath, overwrite: false);
                    tempCreatedByUs = false;
                    return new ShellLinkCreationResult(true, candidatePath, null);
                }
                catch (IOException) when (File.Exists(candidatePath) || Directory.Exists(candidatePath))
                {
                    continue;
                }
            }

            return new ShellLinkCreationResult(false, null, "ショートカットの一意なファイル名を決定できませんでした。");
        }
        catch (Exception ex)
        {
            return new ShellLinkCreationResult(false, null, ex.Message);
        }
        finally
        {
            if (tempCreatedByUs && File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                }
            }
        }
    }

    private static void WriteShortcutFile(string linkPath, string targetPath, string workingDirectory)
    {
        Type? shellLinkType = Type.GetTypeFromCLSID(CLSID_ShellLink);
        if (shellLinkType == null)
        {
            throw new InvalidOperationException("ShellLink COM クラスを取得できませんでした。");
        }

        object? comObj = Activator.CreateInstance(shellLinkType);
        if (comObj == null)
        {
            throw new InvalidOperationException("ShellLink COM インスタンスを作成できませんでした。");
        }

        try
        {
            var shellLink = (IShellLinkW)comObj;
            Marshal.ThrowExceptionForHR(shellLink.SetPath(targetPath));
            if (!string.IsNullOrWhiteSpace(workingDirectory))
            {
                Marshal.ThrowExceptionForHR(shellLink.SetWorkingDirectory(workingDirectory));
            }

            var persistFile = (IPersistFile)comObj;
            persistFile.Save(linkPath, true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(comObj);
        }
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        [PreserveSig]
        int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
        [PreserveSig]
        int GetIDList(out IntPtr ppidl);
        [PreserveSig]
        int SetIDList(IntPtr pidl);
        [PreserveSig]
        int GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        [PreserveSig]
        int SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        [PreserveSig]
        int GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        [PreserveSig]
        int SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        [PreserveSig]
        int GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        [PreserveSig]
        int SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        [PreserveSig]
        int GetHotkey(out short pwHotkey);
        [PreserveSig]
        int SetHotkey(short wHotkey);
        [PreserveSig]
        int GetShowCmd(out int piShowCmd);
        [PreserveSig]
        int SetShowCmd(int iShowCmd);
        [PreserveSig]
        int GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        [PreserveSig]
        int SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        [PreserveSig]
        int SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        [PreserveSig]
        int Resolve(IntPtr hwnd, uint fFlags);
        [PreserveSig]
        int SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }
}
