using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using MidFD.Models;
using MidFD.Services;

namespace MidFD.Presentation;

internal enum BrowserNativeMenuSelectionKind
{
    Cancelled,
    MidFdItem,
    ShellItem
}

internal readonly record struct BrowserNativeMenuSelection(
    BrowserNativeMenuSelectionKind Kind,
    ToolStripMenuItem? MidFdItem,
    int ShellCommandOffset,
    bool IsMergedShellLeaf = false);

internal readonly record struct MergedShellLeafEntry(
    int Position,
    int CommandId,
    string Verb,
    ToolStripMenuItem MidFdItem);

internal interface IWin32ContextMenuApi
{
    IntPtr CreatePopupMenu();
    bool InsertMenuItem(IntPtr hMenu, uint item, bool byPosition, ref BrowserNativeContextMenuPresenter.MENUITEMINFO mii);
    int GetMenuItemCount(IntPtr hMenu);
    bool GetMenuItemInfo(IntPtr hMenu, uint item, bool byPosition, ref BrowserNativeContextMenuPresenter.MENUITEMINFO mii);
    bool SetMenuItemInfo(IntPtr hMenu, uint item, bool byPosition, ref BrowserNativeContextMenuPresenter.MENUITEMINFO mii);
    bool DestroyMenu(IntPtr hMenu);
    int TrackPopupMenuEx(IntPtr hMenu, uint flags, int x, int y, IntPtr hwnd, IntPtr lptpm);
    bool EndMenu();
    bool DeleteObject(IntPtr hObject);
}

internal sealed class BrowserNativeContextMenuSession : IDisposable
{
    private readonly IWin32ContextMenuApi _api;
    private readonly IntPtr _rootMenu;
    private readonly HashSet<IntPtr> _midfdMenus;
    private readonly List<IntPtr> _ownedBitmaps;
    private readonly Dictionary<int, ToolStripMenuItem> _midfdItems;
    private readonly IReadOnlyDictionary<int, MergedShellLeafEntry>? _mergedShellToMidFd;
    private readonly WindowsShellContextMenuPrepareResult? _shellPrepare;
    private readonly int _midfdRootPrefixCount;
    private bool _isShowingPopup;
    private bool _isInvoking;
    private bool _dismissRequested;
    private bool _selectionConsumed;
    private int _selectedShellOffset = -1;
    private bool _disposed;

    public BrowserNativeContextMenuSession(
        Guid sessionId,
        IWin32ContextMenuApi api,
        IntPtr rootMenu,
        HashSet<IntPtr> midfdMenus,
        List<IntPtr> ownedBitmaps,
        Dictionary<int, ToolStripMenuItem> midfdItems,
        WindowsShellContextMenuPrepareResult? shellPrepare,
        IReadOnlyDictionary<int, MergedShellLeafEntry>? mergedShellToMidFd = null,
        int midfdRootPrefixCount = 0)
    {
        SessionId = sessionId;
        _api = api;
        _rootMenu = rootMenu;
        _midfdMenus = midfdMenus;
        _ownedBitmaps = ownedBitmaps;
        _midfdItems = midfdItems;
        _shellPrepare = shellPrepare;
        _mergedShellToMidFd = mergedShellToMidFd;
        _midfdRootPrefixCount = midfdRootPrefixCount;
    }

    public Guid SessionId { get; }
    public bool HasActiveShellMenu => !_disposed && !_dismissRequested && _shellPrepare is { Succeeded: true };
    public bool IsShowingPopup => _isShowingPopup;
    public bool IsInvoking => _isInvoking;
    public bool IsDismissRequested => _dismissRequested;
    public bool IsDisposed => _disposed;
    public bool CanDisposeImmediately => !_disposed && !_isShowingPopup && !_isInvoking;

    public BrowserNativeMenuSelection ShowPopup(IntPtr ownerHwnd, Point screenPoint)
    {
        if (_disposed || _dismissRequested || _isShowingPopup || _isInvoking || _rootMenu == IntPtr.Zero)
        {
            return new BrowserNativeMenuSelection(BrowserNativeMenuSelectionKind.Cancelled, null, -1);
        }

        const uint TPM_RIGHTBUTTON = 0x0002;
        const uint TPM_RETURNCMD = 0x0100;
        int cmd;
        _isShowingPopup = true;
        try
        {
            cmd = _api.TrackPopupMenuEx(_rootMenu, TPM_RETURNCMD | TPM_RIGHTBUTTON, screenPoint.X, screenPoint.Y, ownerHwnd, IntPtr.Zero);
        }
        finally
        {
            _isShowingPopup = false;
        }

        if (_disposed || _dismissRequested || cmd <= 0)
        {
            return new BrowserNativeMenuSelection(BrowserNativeMenuSelectionKind.Cancelled, null, -1);
        }

        if (cmd >= WindowsShellContextMenuService.ShellIdFirst &&
            cmd <= WindowsShellContextMenuService.ShellIdLast)
        {
            if (_shellPrepare is not { Succeeded: true })
            {
                return new BrowserNativeMenuSelection(BrowserNativeMenuSelectionKind.Cancelled, null, -1);
            }

            int offset = cmd - WindowsShellContextMenuService.ShellIdFirst;
            if (offset < 0 || offset >= _shellPrepare.CommandCount)
            {
                return new BrowserNativeMenuSelection(BrowserNativeMenuSelectionKind.Cancelled, null, -1);
            }

            if (_mergedShellToMidFd != null &&
                _mergedShellToMidFd.TryGetValue(cmd, out MergedShellLeafEntry mergedEntry))
            {
                if (!VerifyMergedShellLeafAtSelection(cmd, offset, mergedEntry))
                {
                    return new BrowserNativeMenuSelection(BrowserNativeMenuSelectionKind.Cancelled, null, -1);
                }

                return new BrowserNativeMenuSelection(
                    BrowserNativeMenuSelectionKind.MidFdItem,
                    mergedEntry.MidFdItem,
                    -1,
                    IsMergedShellLeaf: true);
            }

            _selectedShellOffset = offset;
            return new BrowserNativeMenuSelection(BrowserNativeMenuSelectionKind.ShellItem, null, offset);
        }

        if (_midfdItems.TryGetValue(cmd, out ToolStripMenuItem? menuItem))
        {
            return new BrowserNativeMenuSelection(BrowserNativeMenuSelectionKind.MidFdItem, menuItem, -1);
        }

        return new BrowserNativeMenuSelection(BrowserNativeMenuSelectionKind.Cancelled, null, -1);
    }

    public bool TryConsumeMidFdSelection(BrowserNativeMenuSelection selection)
    {
        if (_disposed || _dismissRequested || _selectionConsumed ||
            selection.Kind != BrowserNativeMenuSelectionKind.MidFdItem ||
            selection.MidFdItem == null)
        {
            return false;
        }

        _selectionConsumed = true;
        return true;
    }

    public bool TryHandleWindowMessage(int msg, IntPtr wParam, IntPtr lParam, out IntPtr result)
    {
        result = IntPtr.Zero;
        if (_disposed || !_isShowingPopup || _shellPrepare is not { Succeeded: true })
        {
            return false;
        }

        const int WM_DRAWITEM = 0x002B;
        const int WM_MEASUREITEM = 0x002C;
        const int WM_INITMENUPOPUP = 0x0117;
        const int WM_MENUCHAR = 0x0120;
        const uint ODT_MENU = 1;

        int shellIdEnd = WindowsShellContextMenuService.ShellIdFirst + _shellPrepare.CommandCount - 1;

        switch (msg)
        {
            case WM_INITMENUPOPUP:
                if (wParam == IntPtr.Zero || _midfdMenus.Contains(wParam) || !_shellPrepare.OwnsMenuHandle(wParam))
                {
                    return false;
                }
                return _shellPrepare.TryHandleMenuMessage((uint)msg, wParam, lParam, out result);

            case WM_DRAWITEM:
                if (lParam == IntPtr.Zero)
                {
                    return false;
                }
                var draw = Marshal.PtrToStructure<DRAWITEMSTRUCT>(lParam);
                if (draw.CtlType != ODT_MENU ||
                    draw.itemID < WindowsShellContextMenuService.ShellIdFirst ||
                    draw.itemID > shellIdEnd ||
                    (_mergedShellToMidFd != null && _mergedShellToMidFd.ContainsKey((int)draw.itemID)) ||
                    (draw.hwndItem != IntPtr.Zero && (_midfdMenus.Contains(draw.hwndItem) || !_shellPrepare.OwnsMenuHandle(draw.hwndItem))))
                {
                    return false;
                }
                return _shellPrepare.TryHandleMenuMessage((uint)msg, wParam, lParam, out result);

            case WM_MEASUREITEM:
                if (lParam == IntPtr.Zero)
                {
                    return false;
                }
                var measure = Marshal.PtrToStructure<MEASUREITEMSTRUCT>(lParam);
                if (measure.CtlType != ODT_MENU ||
                    measure.itemID < WindowsShellContextMenuService.ShellIdFirst ||
                    measure.itemID > shellIdEnd ||
                    (_mergedShellToMidFd != null && _mergedShellToMidFd.ContainsKey((int)measure.itemID)))
                {
                    return false;
                }
                return _shellPrepare.TryHandleMenuMessage((uint)msg, wParam, lParam, out result);

            case WM_MENUCHAR:
                if (lParam == IntPtr.Zero || _midfdMenus.Contains(lParam) || !_shellPrepare.OwnsMenuHandle(lParam))
                {
                    return false;
                }
                if (!_shellPrepare.TryHandleMenuMessage((uint)msg, wParam, lParam, out result))
                {
                    return false;
                }
                if (lParam == _rootMenu && _midfdRootPrefixCount > 0)
                {
                    const ushort MNC_EXECUTE = 2;
                    const ushort MNC_SELECT = 3;
                    long packed = result.ToInt64();
                    ushort action = unchecked((ushort)((packed >> 16) & 0xFFFF));
                    ushort pos = unchecked((ushort)(packed & 0xFFFF));
                    if ((action == MNC_EXECUTE || action == MNC_SELECT) && pos < _midfdRootPrefixCount)
                    {
                        result = IntPtr.Zero;
                        return false;
                    }
                }
                return true;

            default:
                return false;
        }
    }

    private bool VerifyMergedShellLeafAtSelection(int cmdId, int offset, MergedShellLeafEntry mergedEntry)
    {
        if (_shellPrepare is not { Succeeded: true } ||
            !mergedEntry.MidFdItem.Available ||
            !mergedEntry.MidFdItem.Enabled)
        {
            return false;
        }

        if (!_shellPrepare.TryGetCommandVerb(offset, out string currentVerb))
        {
            return false;
        }

        string? normalizedVerb = BrowserContextMenuCompositionPolicy.NormalizeShellVerb(currentVerb);
        if (!string.Equals(normalizedVerb, mergedEntry.Verb, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        const uint MIIM_STATE = 0x00000001;
        const uint MIIM_ID = 0x00000002;
        const uint MIIM_SUBMENU = 0x00000004;
        const uint MIIM_FTYPE = 0x00000100;
        const uint MFT_OWNERDRAW = 0x00000100;
        const uint MFT_SEPARATOR = 0x00000800;
        const uint MFS_GRAYED = 0x00000003;

        var mii = new BrowserNativeContextMenuPresenter.MENUITEMINFO
        {
            cbSize = (uint)Marshal.SizeOf<BrowserNativeContextMenuPresenter.MENUITEMINFO>(),
            fMask = MIIM_ID | MIIM_STATE | MIIM_SUBMENU | MIIM_FTYPE
        };
        if (!_api.GetMenuItemInfo(_rootMenu, (uint)mergedEntry.Position, true, ref mii))
        {
            return false;
        }

        if (mii.wID != (uint)cmdId ||
            (mii.fType & (MFT_SEPARATOR | MFT_OWNERDRAW)) != 0 ||
            mii.hSubMenu != IntPtr.Zero ||
            (mii.fState & MFS_GRAYED) != 0)
        {
            return false;
        }

        return true;
    }

    public (bool Succeeded, int HResult, string? ErrorMessage) InvokeShellCommand(
        int offset,
        Point screenPoint,
        string? workingDirectory)
    {
        if (_disposed || _dismissRequested || _isShowingPopup || _isInvoking || _shellPrepare is not { Succeeded: true })
        {
            return (false, unchecked((int)0x80004005), "Shellメニューセッションは無効または終了しています。");
        }

        if (_selectionConsumed || _selectedShellOffset < 0 || _selectedShellOffset != offset)
        {
            return (false, unchecked((int)0x80070057), "選択されていないか消費済みのShellコマンドです。");
        }

        _selectionConsumed = true;
        _isInvoking = true;
        try
        {
            return _shellPrepare.InvokeOffset(offset, screenPoint, workingDirectory);
        }
        finally
        {
            _isInvoking = false;
        }
    }

    public void DismissMenuLoop()
    {
        if (_disposed)
        {
            return;
        }

        _dismissRequested = true;
        if (_isShowingPopup)
        {
            _api.EndMenu();
        }
    }

    public void Dispose()
    {
        if (_disposed || _isShowingPopup || _isInvoking)
        {
            return;
        }

        _disposed = true;
        if (_rootMenu != IntPtr.Zero)
        {
            _api.DestroyMenu(_rootMenu);
        }

        foreach (IntPtr hBitmap in _ownedBitmaps)
        {
            if (hBitmap != IntPtr.Zero)
            {
                _api.DeleteObject(hBitmap);
            }
        }
        _ownedBitmaps.Clear();
        _shellPrepare?.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DRAWITEMSTRUCT
    {
        public uint CtlType;
        public uint CtlID;
        public uint itemID;
        public uint itemAction;
        public uint itemState;
        public IntPtr hwndItem;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEASUREITEMSTRUCT
    {
        public uint CtlType;
        public uint CtlID;
        public uint itemID;
    }
}

internal static class BrowserNativeContextMenuPresenter
{
    private const int MidFdIdFirst = 1;
    private const int MidFdIdLast = 0x3FFF;

    private const uint MIIM_STATE = 0x00000001;
    private const uint MIIM_ID = 0x00000002;
    private const uint MIIM_SUBMENU = 0x00000004;
    private const uint MIIM_FTYPE = 0x00000100;
    private const uint MIIM_STRING = 0x00000040;
    private const uint MIIM_BITMAP = 0x00000080;

    private const uint MFT_STRING = 0x00000000;
    private const uint MFT_OWNERDRAW = 0x00000100;
    private const uint MFT_SEPARATOR = 0x00000800;

    private const uint MFS_ENABLED = 0x00000000;
    private const uint MFS_GRAYED = 0x00000003;
    private const uint MFS_CHECKED = 0x00000008;

    private readonly record struct OsMenuLeafCandidate(int Position, int CommandId, uint State, string Verb);

    public static BrowserNativeContextMenuSession? BuildSession(
        ContextMenuStrip sourceMenu,
        WindowsShellContextMenuPrepareResult? shellPrepare,
        string? shellDisabledReason,
        bool cascadeMidFdContextMenu = true,
        bool isBlankTarget = false,
        string? currentDirectoryPath = null,
        SelectionResult? selection = null,
        IWin32ContextMenuApi? api = null)
    {
        ArgumentNullException.ThrowIfNull(sourceMenu);
        IWin32ContextMenuApi menuApi = api ?? DefaultWin32ContextMenuApi.Instance;

        bool useShellRoot = shellPrepare is { Succeeded: true } && shellPrepare.ShellSubmenuHandle != IntPtr.Zero;
        IntPtr rootMenu = useShellRoot ? shellPrepare!.ShellSubmenuHandle : menuApi.CreatePopupMenu();
        if (rootMenu == IntPtr.Zero)
        {
            return null;
        }

        var midfdMenus = new HashSet<IntPtr>();
        var unattachedOwnedMenus = new HashSet<IntPtr>();
        if (useShellRoot)
        {
            // Shell root 採用時点で所有権を Presenter 側へ移譲し、失敗時も HMENU -> HBITMAP の順で解放する
            shellPrepare!.MarkRootMenuTransferredToPresenter();
            unattachedOwnedMenus.Add(rootMenu);
        }
        else
        {
            midfdMenus.Add(rootMenu);
            unattachedOwnedMenus.Add(rootMenu);
        }

        var ownedBitmaps = new List<IntPtr>();
        var midfdItems = new Dictionary<int, ToolStripMenuItem>();
        var mergedShellToMidFd = new Dictionary<int, MergedShellLeafEntry>();
        int midfdRootPrefixCount = 0;
        int nextId = MidFdIdFirst;
        bool transferredOwnership = false;

        try
        {
            if (useShellRoot)
            {
                int osCount = Math.Max(0, menuApi.GetMenuItemCount(rootMenu));
                var mergedMidFdItems = MergeStandardShellLeaves(
                    menuApi,
                    rootMenu,
                    osCount,
                    shellPrepare!,
                    sourceMenu.Items,
                    isBlankTarget,
                    currentDirectoryPath,
                    selection,
                    mergedShellToMidFd);

                List<ToolStripItem> remainingItems = CollectProjectedItems(
                    sourceMenu.Items,
                    mergedMidFdItems,
                    expandSevenZip: true);

                if (remainingItems.Count > 0)
                {
                    if (cascadeMidFdContextMenu)
                    {
                        IntPtr midfdSubmenu = menuApi.CreatePopupMenu();
                        if (midfdSubmenu == IntPtr.Zero)
                        {
                            return null;
                        }

                        midfdMenus.Add(midfdSubmenu);
                        unattachedOwnedMenus.Add(midfdSubmenu);
                        uint childPos = 0;
                        if (!ProjectCollectedItems(
                                menuApi,
                                midfdSubmenu,
                                remainingItems,
                                useFlatModeLabels: false,
                                midfdMenus,
                                ownedBitmaps,
                                midfdItems,
                                ref nextId,
                                ref childPos))
                        {
                            return null;
                        }

                        uint rootInsertPos = 0;
                        string midfdLabel = UiText.Get("menu.browser.midfdSubmenu");
                        var midfdSubInfo = new MENUITEMINFO
                        {
                            cbSize = (uint)Marshal.SizeOf<MENUITEMINFO>(),
                            fMask = MIIM_STRING | MIIM_STATE | MIIM_SUBMENU,
                            fType = MFT_STRING,
                            fState = MFS_ENABLED,
                            hSubMenu = midfdSubmenu,
                            dwTypeData = midfdLabel,
                            cch = (uint)midfdLabel.Length
                        };
                        if (!menuApi.InsertMenuItem(rootMenu, rootInsertPos++, true, ref midfdSubInfo))
                        {
                            return null;
                        }

                        // 親 rootMenu への attach 完了後は親の DestroyMenu で再帰解放される
                        unattachedOwnedMenus.Remove(midfdSubmenu);

                        if (osCount > 0 && !InsertSeparator(menuApi, rootMenu, ref rootInsertPos))
                        {
                            return null;
                        }

                        midfdRootPrefixCount = (int)rootInsertPos;
                    }
                    else
                    {
                        uint rootInsertPos = 0;
                        if (!ProjectCollectedItems(
                                menuApi,
                                rootMenu,
                                remainingItems,
                                useFlatModeLabels: true,
                                midfdMenus,
                                ownedBitmaps,
                                midfdItems,
                                ref nextId,
                                ref rootInsertPos))
                        {
                            return null;
                        }

                        if (rootInsertPos > 0 && osCount > 0 && !InsertSeparator(menuApi, rootMenu, ref rootInsertPos))
                        {
                            return null;
                        }

                        midfdRootPrefixCount = (int)rootInsertPos;
                    }

                    if (midfdRootPrefixCount > 0 && mergedShellToMidFd.Count > 0)
                    {
                        foreach (int cmdId in mergedShellToMidFd.Keys.ToList())
                        {
                            MergedShellLeafEntry entry = mergedShellToMidFd[cmdId];
                            mergedShellToMidFd[cmdId] = entry with { Position = entry.Position + midfdRootPrefixCount };
                        }
                    }
                }
            }
            else
            {
                List<ToolStripItem> fallbackItems = CollectProjectedItems(
                    sourceMenu.Items,
                    mergedMidFdItems: null,
                    expandSevenZip: true);

                uint insertPos = 0;
                if (!ProjectCollectedItems(
                        menuApi,
                        rootMenu,
                        fallbackItems,
                        useFlatModeLabels: !cascadeMidFdContextMenu,
                        midfdMenus,
                        ownedBitmaps,
                        midfdItems,
                        ref nextId,
                        ref insertPos))
                {
                    return null;
                }

                string reason = !string.IsNullOrWhiteSpace(shellDisabledReason)
                    ? shellDisabledReason!
                    : shellPrepare?.ErrorMessage ?? UiText.Get("menu.browser.unavailable");
                if (!string.IsNullOrWhiteSpace(reason) && nextId <= MidFdIdLast)
                {
                    if (insertPos > 0 && !InsertSeparator(menuApi, rootMenu, ref insertPos))
                    {
                        return null;
                    }

                    string label = UiText.Format("menu.browser.windowsShellMenuUnavailable", reason);
                    var disabledShellInfo = new MENUITEMINFO
                    {
                        cbSize = (uint)Marshal.SizeOf<MENUITEMINFO>(),
                        fMask = MIIM_STRING | MIIM_STATE | MIIM_ID,
                        fType = MFT_STRING,
                        fState = MFS_GRAYED,
                        wID = (uint)nextId++,
                        dwTypeData = label,
                        cch = (uint)label.Length
                    };
                    if (!menuApi.InsertMenuItem(rootMenu, insertPos++, true, ref disabledShellInfo))
                    {
                        return null;
                    }
                }
            }

            var session = new BrowserNativeContextMenuSession(
                Guid.NewGuid(),
                menuApi,
                rootMenu,
                midfdMenus,
                ownedBitmaps,
                midfdItems,
                shellPrepare,
                mergedShellToMidFd,
                midfdRootPrefixCount);
            transferredOwnership = true;
            return session;
        }
        finally
        {
            if (!transferredOwnership)
            {
                // 未 attach の HMENU のみ先に解放し、attach 済みの子は親の DestroyMenu へ委ねる
                foreach (IntPtr unattachedMenu in unattachedOwnedMenus)
                {
                    if (unattachedMenu != IntPtr.Zero)
                    {
                        menuApi.DestroyMenu(unattachedMenu);
                    }
                }

                // HMENU 解放後に HBITMAP を解放する
                foreach (IntPtr hBitmap in ownedBitmaps)
                {
                    if (hBitmap != IntPtr.Zero)
                    {
                        menuApi.DeleteObject(hBitmap);
                    }
                }
            }
        }
    }

    private static HashSet<ToolStripMenuItem> MergeStandardShellLeaves(
        IWin32ContextMenuApi menuApi,
        IntPtr rootMenu,
        int osCount,
        WindowsShellContextMenuPrepareResult shellPrepare,
        ToolStripItemCollection sourceItems,
        bool isBlankTarget,
        string? currentDirectoryPath,
        SelectionResult? selection,
        Dictionary<int, MergedShellLeafEntry> mergedShellToMidFd)
    {
        var mergedMidFdItems = new HashSet<ToolStripMenuItem>(ReferenceEqualityComparer.Instance);
        if (osCount <= 0)
        {
            return mergedMidFdItems;
        }

        int shellIdEnd = WindowsShellContextMenuService.ShellIdFirst + shellPrepare.CommandCount - 1;
        var osCandidatesByVerb = new Dictionary<string, List<OsMenuLeafCandidate>>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < osCount; i++)
        {
            var mii = new MENUITEMINFO
            {
                cbSize = (uint)Marshal.SizeOf<MENUITEMINFO>(),
                fMask = MIIM_ID | MIIM_STATE | MIIM_SUBMENU | MIIM_FTYPE
            };
            if (!menuApi.GetMenuItemInfo(rootMenu, (uint)i, true, ref mii))
            {
                continue;
            }

            if ((mii.fType & MFT_SEPARATOR) != 0 ||
                (mii.fType & MFT_OWNERDRAW) != 0 ||
                mii.hSubMenu != IntPtr.Zero)
            {
                continue;
            }

            int cmdId = unchecked((int)mii.wID);
            if (cmdId < WindowsShellContextMenuService.ShellIdFirst || cmdId > shellIdEnd)
            {
                continue;
            }

            int offset = cmdId - WindowsShellContextMenuService.ShellIdFirst;
            if (!shellPrepare.TryGetCommandVerb(offset, out string rawVerb))
            {
                continue;
            }

            string? verb = BrowserContextMenuCompositionPolicy.NormalizeShellVerb(rawVerb);
            if (verb == null)
            {
                continue;
            }

            if (!osCandidatesByVerb.TryGetValue(verb, out List<OsMenuLeafCandidate>? list))
            {
                list = new List<OsMenuLeafCandidate>(1);
                osCandidatesByVerb[verb] = list;
            }

            list.Add(new OsMenuLeafCandidate(i, cmdId, mii.fState, verb));
        }

        var midfdCandidatesByVerb = new Dictionary<string, List<ToolStripMenuItem>>(StringComparer.OrdinalIgnoreCase);
        foreach (ToolStripItem rawItem in sourceItems)
        {
            if (!rawItem.Available || rawItem is not ToolStripMenuItem menuItem || menuItem.HasDropDownItems)
            {
                continue;
            }

            BrowserContextMenuItemMetadata meta = BrowserContextMenuItemMetadata.GetOrDefault(menuItem);
            if (meta.Role != BrowserContextMenuItemRole.ShellMergeCandidate ||
                string.IsNullOrWhiteSpace(meta.CanonicalShellVerb))
            {
                continue;
            }

            string? verb = BrowserContextMenuCompositionPolicy.NormalizeShellVerb(meta.CanonicalShellVerb);
            if (verb == null)
            {
                continue;
            }

            if (!midfdCandidatesByVerb.TryGetValue(verb, out List<ToolStripMenuItem>? list))
            {
                list = new List<ToolStripMenuItem>(1);
                midfdCandidatesByVerb[verb] = list;
            }

            list.Add(menuItem);
        }

        foreach ((string verb, List<OsMenuLeafCandidate> osList) in osCandidatesByVerb)
        {
            if (osList.Count != 1)
            {
                continue;
            }

            if (!midfdCandidatesByVerb.TryGetValue(verb, out List<ToolStripMenuItem>? midfdList) || midfdList.Count != 1)
            {
                continue;
            }

            ToolStripMenuItem midfdItem = midfdList[0];
            BrowserContextMenuItemMetadata meta = BrowserContextMenuItemMetadata.GetOrDefault(midfdItem);
            if (!BrowserContextMenuCompositionPolicy.CanMergeStandardShellVerb(
                    verb,
                    meta,
                    isBlankTarget,
                    currentDirectoryPath,
                    selection))
            {
                continue;
            }

            OsMenuLeafCandidate osCandidate = osList[0];
            bool osEnabled = (osCandidate.State & MFS_GRAYED) == 0;
            if (!osEnabled && midfdItem.Enabled)
            {
                continue;
            }

            bool combinedEnabled = osEnabled && midfdItem.Enabled;
            uint updatedState = (osCandidate.State & ~MFS_GRAYED) | (combinedEnabled ? MFS_ENABLED : MFS_GRAYED);
            if (updatedState != osCandidate.State)
            {
                var stateUpdate = new MENUITEMINFO
                {
                    cbSize = (uint)Marshal.SizeOf<MENUITEMINFO>(),
                    fMask = MIIM_STATE,
                    fState = updatedState
                };
                if (!menuApi.SetMenuItemInfo(rootMenu, (uint)osCandidate.Position, true, ref stateUpdate))
                {
                    continue;
                }
            }

            mergedShellToMidFd[osCandidate.CommandId] = new MergedShellLeafEntry(
                osCandidate.Position,
                osCandidate.CommandId,
                verb,
                midfdItem);
            mergedMidFdItems.Add(midfdItem);
        }

        return mergedMidFdItems;
    }

    private static List<ToolStripItem> CollectProjectedItems(
        ToolStripItemCollection items,
        HashSet<ToolStripMenuItem>? mergedMidFdItems,
        bool expandSevenZip)
    {
        var collected = new List<ToolStripItem>();

        void AppendItem(ToolStripItem rawItem)
        {
            if (!rawItem.Available)
            {
                return;
            }

            if (rawItem is ToolStripSeparator)
            {
                if (collected.Count > 0 && collected[^1] is not ToolStripSeparator)
                {
                    collected.Add(rawItem);
                }
                return;
            }

            if (rawItem is not ToolStripMenuItem menuItem)
            {
                return;
            }

            BrowserContextMenuItemMetadata meta = BrowserContextMenuItemMetadata.GetOrDefault(menuItem);
            if (!meta.IncludeInMenu)
            {
                return;
            }

            if (mergedMidFdItems != null && mergedMidFdItems.Contains(menuItem))
            {
                return;
            }

            if (expandSevenZip && meta.Role == BrowserContextMenuItemRole.SevenZipContainer)
            {
                if (collected.Count > 0 && collected[^1] is not ToolStripSeparator)
                {
                    collected.Add(new ToolStripSeparator());
                }

                foreach (ToolStripItem child in menuItem.DropDownItems)
                {
                    AppendItem(child);
                }

                if (collected.Count > 0 && collected[^1] is not ToolStripSeparator)
                {
                    collected.Add(new ToolStripSeparator());
                }
                return;
            }

            collected.Add(menuItem);
        }

        foreach (ToolStripItem rawItem in items)
        {
            AppendItem(rawItem);
        }

        while (collected.Count > 0 && collected[^1] is ToolStripSeparator)
        {
            collected.RemoveAt(collected.Count - 1);
        }

        return collected;
    }

    private static bool ProjectCollectedItems(
        IWin32ContextMenuApi api,
        IntPtr targetMenu,
        IReadOnlyList<ToolStripItem> visibleItems,
        bool useFlatModeLabels,
        HashSet<IntPtr> midfdMenus,
        List<IntPtr> ownedBitmaps,
        Dictionary<int, ToolStripMenuItem> midfdItems,
        ref int nextId,
        ref uint insertPos)
    {
        foreach (ToolStripItem item in visibleItems)
        {
            if (item is ToolStripSeparator)
            {
                if (!InsertSeparator(api, targetMenu, ref insertPos))
                {
                    return false;
                }
                continue;
            }

            if (item is not ToolStripMenuItem menuItem)
            {
                continue;
            }

            BrowserContextMenuItemMetadata meta = BrowserContextMenuItemMetadata.GetOrDefault(menuItem);
            string displayText = BuildDisplayText(menuItem, useFlatModeLabels ? meta.FlatModeLabelOverride : null);
            uint fState = menuItem.Enabled ? MFS_ENABLED : MFS_GRAYED;
            if (menuItem.Checked)
            {
                fState |= MFS_CHECKED;
            }

            IntPtr hBitmap = TryCreateMenuBitmap(menuItem.Image, ownedBitmaps);

            if (menuItem.HasDropDownItems)
            {
                IntPtr childMenu = api.CreatePopupMenu();
                if (childMenu == IntPtr.Zero)
                {
                    return false;
                }
                midfdMenus.Add(childMenu);
                bool childAttached = false;
                try
                {
                    List<ToolStripItem> childItems = CollectProjectedItems(
                        menuItem.DropDownItems,
                        mergedMidFdItems: null,
                        expandSevenZip: false);
                    uint childPos = 0;
                    if (!ProjectCollectedItems(
                            api,
                            childMenu,
                            childItems,
                            useFlatModeLabels: false,
                            midfdMenus,
                            ownedBitmaps,
                            midfdItems,
                            ref nextId,
                            ref childPos))
                    {
                        return false;
                    }

                    uint mask = MIIM_STRING | MIIM_STATE | MIIM_SUBMENU;
                    if (hBitmap != IntPtr.Zero)
                    {
                        mask |= MIIM_BITMAP;
                    }
                    var subInfo = new MENUITEMINFO
                    {
                        cbSize = (uint)Marshal.SizeOf<MENUITEMINFO>(),
                        fMask = mask,
                        fType = MFT_STRING,
                        fState = fState,
                        hSubMenu = childMenu,
                        dwTypeData = displayText,
                        cch = (uint)displayText.Length,
                        hbmpItem = hBitmap
                    };
                    if (!api.InsertMenuItem(targetMenu, insertPos++, true, ref subInfo))
                    {
                        return false;
                    }
                    childAttached = true;
                }
                finally
                {
                    if (!childAttached)
                    {
                        midfdMenus.Remove(childMenu);
                        api.DestroyMenu(childMenu);
                    }
                }
            }
            else
            {
                if (nextId > MidFdIdLast)
                {
                    return false;
                }
                int id = nextId++;
                midfdItems[id] = menuItem;

                uint mask = MIIM_STRING | MIIM_STATE | MIIM_ID;
                if (hBitmap != IntPtr.Zero)
                {
                    mask |= MIIM_BITMAP;
                }
                var itemInfo = new MENUITEMINFO
                {
                    cbSize = (uint)Marshal.SizeOf<MENUITEMINFO>(),
                    fMask = mask,
                    fType = MFT_STRING,
                    fState = fState,
                    wID = (uint)id,
                    dwTypeData = displayText,
                    cch = (uint)displayText.Length,
                    hbmpItem = hBitmap
                };
                if (!api.InsertMenuItem(targetMenu, insertPos++, true, ref itemInfo))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool InsertSeparator(IWin32ContextMenuApi api, IntPtr targetMenu, ref uint insertPos)
    {
        var sep = new MENUITEMINFO
        {
            cbSize = (uint)Marshal.SizeOf<MENUITEMINFO>(),
            fMask = MIIM_FTYPE,
            fType = MFT_SEPARATOR
        };
        if (!api.InsertMenuItem(targetMenu, insertPos++, true, ref sep))
        {
            return false;
        }
        return true;
    }

    private static string BuildDisplayText(ToolStripMenuItem item, string? labelOverride = null)
    {
        string text = !string.IsNullOrWhiteSpace(labelOverride)
            ? labelOverride
            : item.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(item.ShortcutKeyDisplayString))
        {
            return text;
        }
        return $"{text}\t{item.ShortcutKeyDisplayString}";
    }

    private static IntPtr TryCreateMenuBitmap(Image? image, List<IntPtr> ownedBitmaps)
    {
        if (image == null)
        {
            return IntPtr.Zero;
        }

        try
        {
            using var bitmap = new Bitmap(image);
            IntPtr hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
            if (hBitmap != IntPtr.Zero)
            {
                ownedBitmaps.Add(hBitmap);
            }
            return hBitmap;
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct MENUITEMINFO
    {
        public uint cbSize;
        public uint fMask;
        public uint fType;
        public uint fState;
        public uint wID;
        public IntPtr hSubMenu;
        public IntPtr hbmpChecked;
        public IntPtr hbmpUnchecked;
        public UIntPtr dwItemData;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? dwTypeData;
        public uint cch;
        public IntPtr hbmpItem;
    }

    private sealed class DefaultWin32ContextMenuApi : IWin32ContextMenuApi
    {
        public static readonly DefaultWin32ContextMenuApi Instance = new();

        public IntPtr CreatePopupMenu() => NativeCreatePopupMenu();
        public bool InsertMenuItem(IntPtr hMenu, uint item, bool byPosition, ref MENUITEMINFO mii) =>
            NativeInsertMenuItem(hMenu, item, byPosition, ref mii);
        public int GetMenuItemCount(IntPtr hMenu) => NativeGetMenuItemCount(hMenu);
        public bool GetMenuItemInfo(IntPtr hMenu, uint item, bool byPosition, ref MENUITEMINFO mii) =>
            NativeGetMenuItemInfo(hMenu, item, byPosition, ref mii);
        public bool SetMenuItemInfo(IntPtr hMenu, uint item, bool byPosition, ref MENUITEMINFO mii) =>
            NativeSetMenuItemInfo(hMenu, item, byPosition, ref mii);
        public bool DestroyMenu(IntPtr hMenu) => NativeDestroyMenu(hMenu);
        public int TrackPopupMenuEx(IntPtr hMenu, uint flags, int x, int y, IntPtr hwnd, IntPtr lptpm) =>
            NativeTrackPopupMenuEx(hMenu, flags, x, y, hwnd, lptpm);
        public bool EndMenu() => NativeEndMenu();
        public bool DeleteObject(IntPtr hObject) => NativeDeleteObject(hObject);

        [DllImport("user32.dll", EntryPoint = "CreatePopupMenu")]
        private static extern IntPtr NativeCreatePopupMenu();

        [DllImport("user32.dll", EntryPoint = "InsertMenuItemW", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool NativeInsertMenuItem(IntPtr hMenu, uint item, [MarshalAs(UnmanagedType.Bool)] bool byPosition, ref MENUITEMINFO mii);

        [DllImport("user32.dll", EntryPoint = "GetMenuItemCount")]
        private static extern int NativeGetMenuItemCount(IntPtr hMenu);

        [DllImport("user32.dll", EntryPoint = "GetMenuItemInfoW", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool NativeGetMenuItemInfo(IntPtr hMenu, uint item, [MarshalAs(UnmanagedType.Bool)] bool byPosition, ref MENUITEMINFO mii);

        [DllImport("user32.dll", EntryPoint = "SetMenuItemInfoW", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool NativeSetMenuItemInfo(IntPtr hMenu, uint item, [MarshalAs(UnmanagedType.Bool)] bool byPosition, ref MENUITEMINFO mii);

        [DllImport("user32.dll", EntryPoint = "DestroyMenu")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool NativeDestroyMenu(IntPtr hMenu);

        [DllImport("user32.dll", EntryPoint = "TrackPopupMenuEx")]
        private static extern int NativeTrackPopupMenuEx(IntPtr hMenu, uint flags, int x, int y, IntPtr hwnd, IntPtr lptpm);

        [DllImport("user32.dll", EntryPoint = "EndMenu")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool NativeEndMenu();

        [DllImport("gdi32.dll", EntryPoint = "DeleteObject")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool NativeDeleteObject(IntPtr hObject);
    }
}
