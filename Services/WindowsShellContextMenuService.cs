using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;

namespace MidFD.Services;

internal enum ShellContextMenuTargetKind
{
    Item,
    Blank
}

internal interface IShellMenuHierarchyInspector
{
    int GetMenuItemCount(IntPtr hMenu);
    IntPtr GetSubMenu(IntPtr hMenu, int nPos);
}

internal sealed class WindowsShellContextMenuPrepareResult : IDisposable
{
    private readonly Action _disposeAction;
    private readonly Func<int, string?>? _getCommandVerb;
    private readonly Func<uint, IntPtr, IntPtr, (bool Handled, IntPtr Result)> _handleMenuMessage;
    private readonly Func<int, Point, string?, (bool Succeeded, int HResult, string? ErrorMessage)> _invokeCommand;
    private readonly Func<IntPtr, bool> _ownsMenuHandle;
    private bool _disposed;

    public WindowsShellContextMenuPrepareResult(
        bool succeeded,
        IntPtr shellSubmenuHandle,
        int idCmdFirst,
        int commandCount,
        string? errorMessage,
        Func<uint, IntPtr, IntPtr, (bool Handled, IntPtr Result)> handleMenuMessage,
        Func<int, Point, string?, (bool Succeeded, int HResult, string? ErrorMessage)> invokeCommand,
        Func<IntPtr, bool> ownsMenuHandle,
        Action disposeAction,
        Func<int, string?>? getCommandVerb = null)
    {
        Succeeded = succeeded;
        ShellSubmenuHandle = shellSubmenuHandle;
        IdCmdFirst = idCmdFirst;
        CommandCount = commandCount;
        ErrorMessage = errorMessage;
        _handleMenuMessage = handleMenuMessage;
        _invokeCommand = invokeCommand;
        _ownsMenuHandle = ownsMenuHandle;
        _disposeAction = disposeAction;
        _getCommandVerb = getCommandVerb;
    }

    public bool Succeeded { get; }
    public IntPtr ShellSubmenuHandle { get; private set; }
    public int IdCmdFirst { get; }
    public int CommandCount { get; }
    public string? ErrorMessage { get; }
    public bool SubmenuAttachedToRoot { get; private set; }
    public bool RootMenuTransferredToPresenter => SubmenuAttachedToRoot;

    public void MarkSubmenuAttachedToRoot()
    {
        SubmenuAttachedToRoot = true;
    }

    public void MarkRootMenuTransferredToPresenter()
    {
        SubmenuAttachedToRoot = true;
    }

    public bool TryGetCommandVerb(int offset, out string verb)
    {
        verb = string.Empty;
        if (_disposed || !Succeeded || offset < 0 || offset >= CommandCount || _getCommandVerb == null)
        {
            return false;
        }

        string? raw = _getCommandVerb(offset);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        verb = raw.Trim();
        return true;
    }

    public bool OwnsMenuHandle(IntPtr hMenu) => !_disposed && Succeeded && _ownsMenuHandle(hMenu);

    public bool TryHandleMenuMessage(uint msg, IntPtr wParam, IntPtr lParam, out IntPtr result)
    {
        if (_disposed || !Succeeded)
        {
            result = IntPtr.Zero;
            return false;
        }

        (bool handled, IntPtr lResult) = _handleMenuMessage(msg, wParam, lParam);
        result = lResult;
        return handled;
    }

    public (bool Succeeded, int HResult, string? ErrorMessage) InvokeOffset(
        int offset,
        Point screenPoint,
        string? workingDirectory)
    {
        if (_disposed || !Succeeded)
        {
            return (false, unchecked((int)0x80004005), "Shellメニューセッションが終了しています。");
        }

        if (offset < 0 || offset >= CommandCount)
        {
            return (false, unchecked((int)0x80070057), $"Shellコマンドのオフセットが範囲外です: {offset}");
        }

        return _invokeCommand(offset, screenPoint, workingDirectory);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _disposeAction();
        ShellSubmenuHandle = IntPtr.Zero;
    }
}

internal static class WindowsShellContextMenuService
{
    public const int ShellIdFirst = 0x4000;
    public const int ShellIdLast = 0x7FFF;

    private const uint CMF_NORMAL = 0x00000000;
    private const uint CMF_EXPLORE = 0x00000004;
    private const uint GCS_VERBA = 0x00000000;
    private const uint GCS_VERBW = 0x00000004;
    private const uint CMIC_MASK_UNICODE = 0x00004000;
    private const uint CMIC_MASK_PTINVOKE = 0x20000000;
    private const int SW_SHOWNORMAL = 1;

    private static readonly Guid IID_IShellFolder = new("000214E6-0000-0000-C000-000000000046");
    private static readonly Guid IID_IContextMenu = new("000214E4-0000-0000-C000-000000000046");

    internal interface IShellNativeBackend : IShellMenuHierarchyInspector
    {
        int ParseDisplayName(string pszName, out IntPtr ppidl);
        int BindToParent(IntPtr pidl, out IShellFolder? parentFolder, out IntPtr childPidl);
        int GetDesktopFolder(out IShellFolder? desktopFolder);
        int BindToObject(IShellFolder desktopFolder, IntPtr pidl, out IShellFolder? targetFolder);
        int GetUIObjectOf(IShellFolder parentFolder, IntPtr ownerHwnd, IntPtr[] childPidls, out IContextMenu? contextMenu);
        int CreateViewObject(IShellFolder targetFolder, IntPtr ownerHwnd, out IContextMenu? contextMenu);
        void FreeCoTaskMem(IntPtr ptr);
        void ReleaseComObject(object comObj);
        IntPtr CreatePopupMenu();
        bool DestroyMenu(IntPtr hMenu);
    }

    public static WindowsShellContextMenuPrepareResult PrepareForItems(
        IntPtr ownerHwnd,
        IReadOnlyList<string> itemPaths)
        => PrepareForItems(ownerHwnd, itemPaths, DefaultShellNativeBackend.Instance);

    internal static WindowsShellContextMenuPrepareResult PrepareForItems(
        IntPtr ownerHwnd,
        IReadOnlyList<string> itemPaths,
        IShellNativeBackend backend)
    {
        if (itemPaths == null || itemPaths.Count == 0)
        {
            return Failure("対象項目がありません。");
        }

        string? commonParent = null;
        foreach (string path in itemPaths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return Failure("無効なパスが含まれています。");
            }

            string? parent = Path.GetDirectoryName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrWhiteSpace(parent))
            {
                return Failure("ドライブ直下など親フォルダを持たない項目はShellメニューの対象外です。");
            }

            if (commonParent == null)
            {
                commonParent = parent;
            }
            else if (!string.Equals(commonParent, parent, StringComparison.OrdinalIgnoreCase))
            {
                return Failure("異なるフォルダの項目を一括処理できません。");
            }
        }

        var absolutePidls = new List<IntPtr>(itemPaths.Count);
        var childPidls = new List<IntPtr>(itemPaths.Count);
        IShellFolder? firstParentFolder = null;
        IContextMenu? contextMenu = null;
        bool pidlsTransferred = false;
        bool contextMenuTransferred = false;

        try
        {
            for (int i = 0; i < itemPaths.Count; i++)
            {
                int hrParse = backend.ParseDisplayName(itemPaths[i], out IntPtr absPidl);
                if (hrParse != 0 || absPidl == IntPtr.Zero)
                {
                    return Failure($"Shell対象を解決できませんでした (HRESULT=0x{hrParse:X8})。");
                }
                absolutePidls.Add(absPidl);

                int hrBind = backend.BindToParent(absPidl, out IShellFolder? parentFolder, out IntPtr childPidl);
                if (hrBind != 0 || parentFolder == null || childPidl == IntPtr.Zero)
                {
                    if (parentFolder != null)
                    {
                        backend.ReleaseComObject(parentFolder);
                    }
                    return Failure($"親Shellフォルダを取得できませんでした (HRESULT=0x{hrBind:X8})。");
                }

                // childPidl is borrowed inside absPidl and must NOT be freed individually.
                childPidls.Add(childPidl);
                if (i == 0)
                {
                    firstParentFolder = parentFolder;
                }
                else
                {
                    backend.ReleaseComObject(parentFolder);
                }
            }

            if (firstParentFolder == null)
            {
                return Failure("親Shellフォルダを取得できませんでした。");
            }

            int hrUi = backend.GetUIObjectOf(firstParentFolder, ownerHwnd, childPidls.ToArray(), out contextMenu);
            if (hrUi != 0 || contextMenu == null)
            {
                return Failure($"Windows拡張メニューを取得できませんでした (HRESULT=0x{hrUi:X8})。");
            }

            return BuildSessionFromContextMenu(
                ownerHwnd,
                contextMenu,
                absolutePidls,
                backend,
                ref contextMenuTransferred,
                ref pidlsTransferred);
        }
        catch (Exception ex)
        {
            return Failure($"Windows拡張メニューの準備に失敗しました: {ex.Message}");
        }
        finally
        {
            if (firstParentFolder != null)
            {
                backend.ReleaseComObject(firstParentFolder);
            }
            if (!contextMenuTransferred && contextMenu != null)
            {
                backend.ReleaseComObject(contextMenu);
            }
            if (!pidlsTransferred)
            {
                FreePidls(absolutePidls, backend);
            }
        }
    }

    public static WindowsShellContextMenuPrepareResult PrepareForBlank(
        IntPtr ownerHwnd,
        string directoryPath)
        => PrepareForBlank(ownerHwnd, directoryPath, DefaultShellNativeBackend.Instance);

    internal static WindowsShellContextMenuPrepareResult PrepareForBlank(
        IntPtr ownerHwnd,
        string directoryPath,
        IShellNativeBackend backend)
    {
        if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
        {
            return Failure("対象フォルダが見つかりません。");
        }

        var absolutePidls = new List<IntPtr>(1);
        IShellFolder? desktopFolder = null;
        IShellFolder? targetFolder = null;
        IContextMenu? contextMenu = null;
        bool pidlsTransferred = false;
        bool contextMenuTransferred = false;

        try
        {
            int hrParse = backend.ParseDisplayName(directoryPath, out IntPtr folderPidl);
            if (hrParse != 0 || folderPidl == IntPtr.Zero)
            {
                return Failure($"フォルダのShell対象を解決できませんでした (HRESULT=0x{hrParse:X8})。");
            }
            absolutePidls.Add(folderPidl);

            int hrDesktop = backend.GetDesktopFolder(out desktopFolder);
            if (hrDesktop != 0 || desktopFolder == null)
            {
                return Failure($"デスクトップShellフォルダを取得できませんでした (HRESULT=0x{hrDesktop:X8})。");
            }

            int hrBind = backend.BindToObject(desktopFolder, folderPidl, out targetFolder);
            if (hrBind != 0 || targetFolder == null)
            {
                if (IsActualDesktopDirectory(directoryPath))
                {
                    targetFolder = desktopFolder;
                }
                else
                {
                    return Failure($"対象フォルダへバインドできませんでした (HRESULT=0x{hrBind:X8})。");
                }
            }

            int hrView = backend.CreateViewObject(targetFolder, ownerHwnd, out contextMenu);
            if (hrView != 0 || contextMenu == null)
            {
                return Failure($"背景のWindows拡張メニューを取得できませんでした (HRESULT=0x{hrView:X8})。");
            }

            return BuildSessionFromContextMenu(
                ownerHwnd,
                contextMenu,
                absolutePidls,
                backend,
                ref contextMenuTransferred,
                ref pidlsTransferred);
        }
        catch (Exception ex)
        {
            return Failure($"Windows拡張メニューの準備に失敗しました: {ex.Message}");
        }
        finally
        {
            if (targetFolder != null && !ReferenceEquals(targetFolder, desktopFolder))
            {
                backend.ReleaseComObject(targetFolder);
            }
            if (desktopFolder != null)
            {
                backend.ReleaseComObject(desktopFolder);
            }
            if (!contextMenuTransferred && contextMenu != null)
            {
                backend.ReleaseComObject(contextMenu);
            }
            if (!pidlsTransferred)
            {
                FreePidls(absolutePidls, backend);
            }
        }
    }

    private static bool IsActualDesktopDirectory(string directoryPath)
    {
        string desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (string.IsNullOrWhiteSpace(desktopPath))
        {
            return false;
        }

        string normalizedInput = Path.GetFullPath(directoryPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string normalizedDesktop = Path.GetFullPath(desktopPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Equals(normalizedInput, normalizedDesktop, StringComparison.OrdinalIgnoreCase);
    }

    private static WindowsShellContextMenuPrepareResult BuildSessionFromContextMenu(
        IntPtr ownerHwnd,
        IContextMenu contextMenu,
        List<IntPtr> ownedPidls,
        IShellNativeBackend backend,
        ref bool contextMenuTransferred,
        ref bool pidlsTransferred)
    {
        IntPtr submenu = backend.CreatePopupMenu();
        if (submenu == IntPtr.Zero)
        {
            return Failure("Shellサブメニューの生成に失敗しました。");
        }

        bool submenuTransferred = false;
        try
        {
            int hrQuery = contextMenu.QueryContextMenu(
                submenu,
                0,
                (uint)ShellIdFirst,
                (uint)ShellIdLast,
                CMF_NORMAL | CMF_EXPLORE);
            if (hrQuery < 0)
            {
                return Failure($"Windows拡張メニューの列挙に失敗しました (HRESULT=0x{hrQuery:X8})。");
            }

            int count = hrQuery & 0xFFFF;
            if (count <= 0 || ShellIdFirst + count - 1 > ShellIdLast)
            {
                return Failure("利用可能なWindows拡張メニュー項目がありません。");
            }

            IContextMenu2? cm2 = contextMenu as IContextMenu2;
            IContextMenu3? cm3 = contextMenu as IContextMenu3;

            WindowsShellContextMenuPrepareResult? sessionRef = null;

            sessionRef = new WindowsShellContextMenuPrepareResult(
                succeeded: true,
                shellSubmenuHandle: submenu,
                idCmdFirst: ShellIdFirst,
                commandCount: count,
                errorMessage: null,
                handleMenuMessage: (msg, wParam, lParam) =>
                {
                    if (cm3 != null)
                    {
                        int hr3 = cm3.HandleMenuMsg2(msg, wParam, lParam, out IntPtr lRes);
                        if (hr3 >= 0)
                        {
                            return (true, lRes);
                        }
                    }

                    if (cm2 != null)
                    {
                        int hr2 = cm2.HandleMenuMsg(msg, wParam, lParam);
                        if (hr2 >= 0)
                        {
                            return (true, IntPtr.Zero);
                        }
                    }

                    return (false, IntPtr.Zero);
                },
                invokeCommand: (offset, screenPoint, workingDirectory) =>
                {
                    try
                    {
                        var info = new CMINVOKECOMMANDINFOEX
                        {
                            cbSize = (uint)Marshal.SizeOf<CMINVOKECOMMANDINFOEX>(),
                            fMask = CMIC_MASK_UNICODE | CMIC_MASK_PTINVOKE,
                            hwnd = ownerHwnd,
                            lpVerb = (IntPtr)offset,
                            lpVerbW = (IntPtr)offset,
                            lpDirectory = workingDirectory,
                            lpDirectoryW = workingDirectory,
                            nShow = SW_SHOWNORMAL,
                            ptInvoke = new POINT { X = screenPoint.X, Y = screenPoint.Y }
                        };
                        int hrInvoke = contextMenu.InvokeCommand(ref info);
                        if (hrInvoke < 0)
                        {
                            return (false, hrInvoke, $"Windows拡張コマンドの実行に失敗しました (HRESULT=0x{hrInvoke:X8})。");
                        }
                        return (true, hrInvoke, null);
                    }
                    catch (Exception ex)
                    {
                        return (false, ex.HResult, $"Windows拡張コマンドの実行に失敗しました: {ex.Message}");
                    }
                },
                ownsMenuHandle: hMenu => IsMenuInHierarchy(backend, submenu, hMenu),
                disposeAction: () =>
                {
                    if (sessionRef is { SubmenuAttachedToRoot: false } && submenu != IntPtr.Zero)
                    {
                        backend.DestroyMenu(submenu);
                    }

                    backend.ReleaseComObject(contextMenu);
                    FreePidls(ownedPidls, backend);
                },
                getCommandVerb: offset => TryQueryCommandVerb(contextMenu, offset));

            submenuTransferred = true;
            contextMenuTransferred = true;
            pidlsTransferred = true;
            return sessionRef;
        }
        finally
        {
            if (!submenuTransferred && submenu != IntPtr.Zero)
            {
                backend.DestroyMenu(submenu);
            }
        }
    }

    private static string? TryQueryCommandVerb(IContextMenu contextMenu, int offset)
    {
        const int charCount = 256;
        IntPtr buffer = Marshal.AllocHGlobal(charCount * 2);
        try
        {
            Marshal.WriteInt16(buffer, 0);
            int hrW = contextMenu.GetCommandString(
                (UIntPtr)(uint)offset,
                GCS_VERBW,
                IntPtr.Zero,
                buffer,
                (uint)charCount);
            if (hrW >= 0)
            {
                string? verbW = Marshal.PtrToStringUni(buffer);
                if (!string.IsNullOrWhiteSpace(verbW))
                {
                    return verbW.Trim();
                }
            }

            Marshal.WriteByte(buffer, 0);
            int hrA = contextMenu.GetCommandString(
                (UIntPtr)(uint)offset,
                GCS_VERBA,
                IntPtr.Zero,
                buffer,
                (uint)charCount);
            if (hrA >= 0)
            {
                string? verbA = Marshal.PtrToStringAnsi(buffer);
                if (!string.IsNullOrWhiteSpace(verbA))
                {
                    return verbA.Trim();
                }
            }

            return null;
        }
        catch
        {
            return null;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    internal static bool IsMenuInHierarchy(IShellMenuHierarchyInspector inspector, IntPtr rootSubmenu, IntPtr target)
    {
        if (rootSubmenu == IntPtr.Zero || target == IntPtr.Zero)
        {
            return false;
        }

        if (rootSubmenu == target)
        {
            return true;
        }

        var visited = new HashSet<IntPtr>();
        var queue = new Queue<IntPtr>();
        queue.Enqueue(rootSubmenu);

        while (queue.Count > 0)
        {
            IntPtr current = queue.Dequeue();
            if (!visited.Add(current))
            {
                continue;
            }

            int count = inspector.GetMenuItemCount(current);
            if (count <= 0)
            {
                continue;
            }

            for (int i = 0; i < count; i++)
            {
                IntPtr child = inspector.GetSubMenu(current, i);
                if (child == IntPtr.Zero)
                {
                    continue;
                }

                if (child == target)
                {
                    return true;
                }

                if (!visited.Contains(child))
                {
                    queue.Enqueue(child);
                }
            }
        }

        return false;
    }

    private static WindowsShellContextMenuPrepareResult Failure(string message) =>
        new(
            succeeded: false,
            shellSubmenuHandle: IntPtr.Zero,
            idCmdFirst: ShellIdFirst,
            commandCount: 0,
            errorMessage: message,
            handleMenuMessage: static (_, _, _) => (false, IntPtr.Zero),
            invokeCommand: (_, _, _) => (false, unchecked((int)0x80004005), message),
            ownsMenuHandle: static _ => false,
            disposeAction: static () => { });

    private static void FreePidls(List<IntPtr> pidls, IShellNativeBackend backend)
    {
        foreach (IntPtr pidl in pidls)
        {
            if (pidl != IntPtr.Zero)
            {
                backend.FreeCoTaskMem(pidl);
            }
        }
        pidls.Clear();
    }

    private sealed class DefaultShellNativeBackend : IShellNativeBackend
    {
        public static readonly DefaultShellNativeBackend Instance = new();

        public int ParseDisplayName(string pszName, out IntPtr ppidl)
        {
            uint attrs = 0;
            return SHParseDisplayName(pszName, IntPtr.Zero, out ppidl, 0, ref attrs);
        }

        public int BindToParent(IntPtr pidl, out IShellFolder? parentFolder, out IntPtr childPidl)
        {
            parentFolder = null;
            Guid iid = IID_IShellFolder;
            int hr = SHBindToParent(pidl, ref iid, out IntPtr parentPtr, out childPidl);
            if (hr == 0 && parentPtr != IntPtr.Zero)
            {
                try
                {
                    parentFolder = (IShellFolder)Marshal.GetObjectForIUnknown(parentPtr);
                }
                finally
                {
                    Marshal.Release(parentPtr);
                }
            }
            else if (parentPtr != IntPtr.Zero)
            {
                Marshal.Release(parentPtr);
            }
            return hr;
        }

        public int GetDesktopFolder(out IShellFolder? desktopFolder) => SHGetDesktopFolder(out desktopFolder);

        public int BindToObject(IShellFolder desktopFolder, IntPtr pidl, out IShellFolder? targetFolder)
        {
            targetFolder = null;
            Guid iid = IID_IShellFolder;
            int hr = desktopFolder.BindToObject(pidl, IntPtr.Zero, ref iid, out IntPtr targetPtr);
            if (hr == 0 && targetPtr != IntPtr.Zero)
            {
                try
                {
                    targetFolder = (IShellFolder)Marshal.GetObjectForIUnknown(targetPtr);
                }
                finally
                {
                    Marshal.Release(targetPtr);
                }
            }
            else if (targetPtr != IntPtr.Zero)
            {
                Marshal.Release(targetPtr);
            }
            return hr;
        }

        public int GetUIObjectOf(IShellFolder parentFolder, IntPtr ownerHwnd, IntPtr[] childPidls, out IContextMenu? contextMenu)
        {
            contextMenu = null;
            Guid iid = IID_IContextMenu;
            int hr = parentFolder.GetUIObjectOf(ownerHwnd, (uint)childPidls.Length, childPidls, ref iid, IntPtr.Zero, out IntPtr cmPtr);
            if (hr == 0 && cmPtr != IntPtr.Zero)
            {
                try
                {
                    contextMenu = (IContextMenu)Marshal.GetObjectForIUnknown(cmPtr);
                }
                finally
                {
                    Marshal.Release(cmPtr);
                }
            }
            else if (cmPtr != IntPtr.Zero)
            {
                Marshal.Release(cmPtr);
            }
            return hr;
        }

        public int CreateViewObject(IShellFolder targetFolder, IntPtr ownerHwnd, out IContextMenu? contextMenu)
        {
            contextMenu = null;
            Guid iid = IID_IContextMenu;
            int hr = targetFolder.CreateViewObject(ownerHwnd, ref iid, out IntPtr cmPtr);
            if (hr == 0 && cmPtr != IntPtr.Zero)
            {
                try
                {
                    contextMenu = (IContextMenu)Marshal.GetObjectForIUnknown(cmPtr);
                }
                finally
                {
                    Marshal.Release(cmPtr);
                }
            }
            else if (cmPtr != IntPtr.Zero)
            {
                Marshal.Release(cmPtr);
            }
            return hr;
        }

        public void FreeCoTaskMem(IntPtr ptr) => Marshal.FreeCoTaskMem(ptr);
        public void ReleaseComObject(object comObj) => Marshal.ReleaseComObject(comObj);
        public IntPtr CreatePopupMenu() => NativeCreatePopupMenu();
        public bool DestroyMenu(IntPtr hMenu) => NativeDestroyMenu(hMenu);
        public int GetMenuItemCount(IntPtr hMenu) => NativeGetMenuItemCount(hMenu);
        public IntPtr GetSubMenu(IntPtr hMenu, int nPos) => NativeGetSubMenu(hMenu, nPos);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(
        string pszName,
        IntPtr pbc,
        out IntPtr ppidl,
        uint sfgaoIn,
        ref uint psfgaoOut);

    [DllImport("shell32.dll")]
    private static extern int SHBindToParent(
        IntPtr pidl,
        ref Guid riid,
        out IntPtr ppv,
        out IntPtr ppidlLast);

    [DllImport("shell32.dll")]
    private static extern int SHGetDesktopFolder(out IShellFolder? ppshf);

    [DllImport("user32.dll", EntryPoint = "CreatePopupMenu")]
    private static extern IntPtr NativeCreatePopupMenu();

    [DllImport("user32.dll", EntryPoint = "DestroyMenu")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool NativeDestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll", EntryPoint = "GetMenuItemCount")]
    private static extern int NativeGetMenuItemCount(IntPtr hMenu);

    [DllImport("user32.dll", EntryPoint = "GetSubMenu")]
    private static extern IntPtr NativeGetSubMenu(IntPtr hMenu, int nPos);

    [StructLayout(LayoutKind.Sequential)]
    internal struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct CMINVOKECOMMANDINFOEX
    {
        public uint cbSize;
        public uint fMask;
        public IntPtr hwnd;
        public IntPtr lpVerb;
        [MarshalAs(UnmanagedType.LPStr)]
        public string? lpParameters;
        [MarshalAs(UnmanagedType.LPStr)]
        public string? lpDirectory;
        public int nShow;
        public uint dwHotKey;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.LPStr)]
        public string? lpTitle;
        public IntPtr lpVerbW;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpParametersW;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpDirectoryW;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpTitleW;
        public POINT ptInvoke;
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214E6-0000-0000-C000-000000000046")]
    internal interface IShellFolder
    {
        [PreserveSig]
        int ParseDisplayName(IntPtr hwnd, IntPtr pbc, [MarshalAs(UnmanagedType.LPWStr)] string pszDisplayName, ref uint pchEaten, out IntPtr ppidl, ref uint pdwAttributes);
        [PreserveSig]
        int EnumObjects(IntPtr hwnd, uint grfFlags, out IntPtr ppenumIDList);
        [PreserveSig]
        int BindToObject(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
        [PreserveSig]
        int BindToStorage(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
        [PreserveSig]
        int CompareIDs(IntPtr lParam, IntPtr pidl1, IntPtr pidl2);
        [PreserveSig]
        int CreateViewObject(IntPtr hwndOwner, ref Guid riid, out IntPtr ppv);
        [PreserveSig]
        int GetAttributesOf(uint cidl, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] IntPtr[] apidl, ref uint rgfInOut);
        [PreserveSig]
        int GetUIObjectOf(IntPtr hwndOwner, uint cidl, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] IntPtr[] apidl, ref Guid riid, IntPtr rgfReserved, out IntPtr ppv);
        [PreserveSig]
        int GetDisplayNameOf(IntPtr pidl, uint uFlags, IntPtr pName);
        [PreserveSig]
        int SetNameOf(IntPtr hwnd, IntPtr pidl, [MarshalAs(UnmanagedType.LPWStr)] string pszName, uint uFlags, out IntPtr ppidlOut);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214E4-0000-0000-C000-000000000046")]
    internal interface IContextMenu
    {
        [PreserveSig]
        int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);
        [PreserveSig]
        int InvokeCommand(ref CMINVOKECOMMANDINFOEX pici);
        [PreserveSig]
        int GetCommandString(UIntPtr idCmd, uint uType, IntPtr pReserved, IntPtr pszName, uint cchMax);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F4-0000-0000-C000-000000000046")]
    internal interface IContextMenu2
    {
        [PreserveSig]
        int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);
        [PreserveSig]
        int InvokeCommand(ref CMINVOKECOMMANDINFOEX pici);
        [PreserveSig]
        int GetCommandString(UIntPtr idCmd, uint uType, IntPtr pReserved, IntPtr pszName, uint cchMax);
        [PreserveSig]
        int HandleMenuMsg(uint uMsg, IntPtr wParam, IntPtr lParam);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719")]
    internal interface IContextMenu3
    {
        [PreserveSig]
        int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);
        [PreserveSig]
        int InvokeCommand(ref CMINVOKECOMMANDINFOEX pici);
        [PreserveSig]
        int GetCommandString(UIntPtr idCmd, uint uType, IntPtr pReserved, IntPtr pszName, uint cchMax);
        [PreserveSig]
        int HandleMenuMsg(uint uMsg, IntPtr wParam, IntPtr lParam);
        [PreserveSig]
        int HandleMenuMsg2(uint uMsg, IntPtr wParam, IntPtr lParam, out IntPtr plResult);
    }
}
