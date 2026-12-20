using System.IO;
using System.Drawing;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using MidFD.Dialogs;
using MidFD.Services;
using MidFD.Configuration;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Media;
using MidFD.Models;
using MidFD.Helpers;
using MidFD.Commands;
using MidFD.Presentation;
using MidFD.Runtime;
using MidFD.Services.TrashManifestStore;
using MidFD.Services.Workspace;
namespace MidFD;

public partial class MainForm : Form
{
    private SelectionResult? _browserContextMenuSelectionOverride;
    private BrowserNativeContextMenuSession? _activeNativeContextMenuSession;
    private Point _activeShellContextMenuScreenPoint;
    private string? _activeShellContextMenuWorkingDirectory;
    private readonly SendToMenuIconCache _sendToMenuIconCache = new();
    private bool _browserMenuResourcesDisposed;

    internal SendToMenuIconCache SendToMenuIconCache => _sendToMenuIconCache;

    private void ExecuteOpenCurrentPathInExplorer()
    {
        try
        {
            var startInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                UseShellExecute = false
            };
            startInfo.ArgumentList.Add(_browserApplicationCoordinator.CurrentPath);
            System.Diagnostics.Process.Start(startInfo);
        }
        catch (Exception ex)
        {
            LogService.Error($"Explorer 起動失敗: {ex.Message}");
            MessageBox.Show(this, Services.UiText.Format("context.error.explorerOpen", ex.Message), Services.UiText.Get("common.error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ExecuteOpenBrowserItemInExplorer(string itemPath)
    {
        try
        {
            var startInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{itemPath}\"",
                UseShellExecute = false
            };
            System.Diagnostics.Process.Start(startInfo);
        }
        catch (Exception ex)
        {
            LogService.Error($"Explorer 選択起動失敗: {ex.Message}");
            ShowLocalizedStatusMessage(UiText.Get("mainForm.status.explorerSelectFailed"), "Explorer の起動に失敗しました。");
            MessageBox.Show(this, Services.UiText.Format("context.error.explorerSelect", ex.Message), Services.UiText.Get("common.error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ClearAndDisposeMenuItems(ContextMenuStrip menu)
    {
        var items = new ToolStripItem[menu.Items.Count];
        menu.Items.CopyTo(items, 0);
        menu.Items.Clear();
        for (int i = 0; i < items.Length; i++)
        {
            items[i].Dispose();
        }
    }

    private void RunWithBrowserContextMenuSelection(SelectionResult selection, Action action)
    {
        SelectionResult? previous = _browserContextMenuSelectionOverride;
        _browserContextMenuSelectionOverride = selection;
        try
        {
            action();
        }
        finally
        {
            _browserContextMenuSelectionOverride = previous;
        }
    }

    private void ShowBrowserItemContextMenu(Point location, ListViewItem item, BrowserContextMenuTargetResolution targetResolution)
    {
        using BrowserResponseDiagnostics.OperationScope response = BrowserResponseDiagnostics.Begin(
            "browser-context-menu-item",
            _browserApplicationCoordinator.CurrentPath,
            $"itemPath={item.Tag as string} selectedCount={targetResolution.Selection.Count}");
        if (TryConsumeBrowserContextMenuSuppress())
        {
            response.AddTag("result", "suppressed");
            return;
        }
        if (TryPreventNativeContextMenuReentry())
        {
            response.AddTag("result", "reentry-blocked");
            return;
        }
        if (_browserItemContextMenu == null)
        {
            _browserItemContextMenu = new ContextMenuStrip();
        }
        else
        {
            _browserItemContextMenu.Close();
            ClearAndDisposeMenuItems(_browserItemContextMenu);
        }
        using (BrowserResponseDiagnostics.Measure("midfd-item-menu-build"))
        {
            BuildBrowserItemContextMenu(_browserItemContextMenu, item, targetResolution);
        }
        response.AddTag("midFdItemCount", _browserItemContextMenu.Items.Count.ToString());
        if (_browserItemContextMenu.Items.Count == 0)
        {
            response.AddTag("result", "empty");
            return;
        }
        if (NetworkPathResolutionPolicy.TryGetUncServerRoot(_browserApplicationCoordinator.CurrentPath, out _))
        {
            _browserItemContextMenu.Show(browserPanel, location);
            response.AddTag("result", "unc-server-root-toolstrip");
            return;
        }
        ShowIntegratedNativeBrowserContextMenu(location, _browserItemContextMenu, isBlankTarget: false, targetResolution.Selection);
    }

    private void ShowBrowserBlankContextMenu(Point location)
    {
        if (TryConsumeBrowserContextMenuSuppress())
        {
            return;
        }
        if (TryPreventNativeContextMenuReentry())
        {
            return;
        }
        if (_browserBlankContextMenu == null)
        {
            _browserBlankContextMenu = new ContextMenuStrip();
        }
        else
        {
            _browserBlankContextMenu.Close();
            ClearAndDisposeMenuItems(_browserBlankContextMenu);
        }
        BuildBrowserBlankContextMenu(_browserBlankContextMenu);
        if (_browserBlankContextMenu.Items.Count == 0)
        {
            return;
        }
        if (NetworkPathResolutionPolicy.TryGetUncServerRoot(_browserApplicationCoordinator.CurrentPath, out _))
        {
            _browserBlankContextMenu.Show(browserPanel, location);
            return;
        }
        ShowIntegratedNativeBrowserContextMenu(location, _browserBlankContextMenu, isBlankTarget: true, SelectionResult.Empty);
    }

    private void ShowIntegratedNativeBrowserContextMenu(
        Point location,
        ContextMenuStrip sourceMenu,
        bool isBlankTarget,
        SelectionResult selection)
    {
        DismissActiveNativeContextMenuSession();

        BrowserTabState? activeTab = _browserApplicationCoordinator.Workspace.ActiveTabSnapshot;
        Guid capturedTabId = activeTab?.Id ?? Guid.Empty;
        string capturedCategoryId = _browserApplicationCoordinator.Workspace.ActiveCategoryId ?? BrowserTabSettings.DefaultCategoryId;
        string capturedPath = _browserApplicationCoordinator.CurrentPath ?? string.Empty;
        long capturedGeneration = _browserRefreshWorkflowApplicationCoordinator.DirectoryNavigationGeneration;

        ShellContextAdmissionResult admission = ShellContextAdmissionPolicy.Evaluate(
            _viewerApplicationCoordinator.Mode == ViewerApplicationMode.Browser,
            IsCurrentDirectoryBusy(),
            IsActiveBrowserTabReadOnly(),
            capturedPath,
            isBlankTarget,
            selection);

        WindowsShellContextMenuPrepareResult? shellPrepare = null;
        if (admission.Allowed)
        {
            shellPrepare = isBlankTarget
                ? WindowsShellContextMenuService.PrepareForBlank(Handle, capturedPath)
                : WindowsShellContextMenuService.PrepareForItems(Handle, admission.ValidatedPaths);
        }

        bool cascadeMidFdContextMenu = _settingsCoordinator.Value.FileOperations?.CascadeMidFdContextMenu ?? true;
        BrowserNativeContextMenuSession? session = BrowserNativeContextMenuPresenter.BuildSession(
            sourceMenu,
            shellPrepare,
            admission.DisabledReason,
            cascadeMidFdContextMenu,
            isBlankTarget,
            capturedPath,
            selection);
        if (session == null)
        {
            BrowserResponseDiagnostics.CompleteCurrentBeforeBlockingCall("toolstrip-fallback");
            shellPrepare?.Dispose();
            sourceMenu.Show(browserPanel, location);
            return;
        }

        Point screenPoint = browserPanel.PointToScreen(location);
        _activeNativeContextMenuSession = session;
        _activeShellContextMenuScreenPoint = screenPoint;
        _activeShellContextMenuWorkingDirectory = capturedPath;

        BrowserNativeMenuSelection picked;
        try
        {
            BrowserResponseDiagnostics.CompleteCurrentBeforeBlockingCall("native-popup-ready");
            picked = session.ShowPopup(Handle, screenPoint);
        }
        catch (Exception ex)
        {
            LogService.Error($"Native context menu表示失敗: {ex.Message}");
            ReleaseNativeContextMenuSession(session);
            sourceMenu.Show(browserPanel, location);
            return;
        }

        if (picked.Kind == BrowserNativeMenuSelectionKind.MidFdItem)
        {
            bool consumed = session.TryConsumeMidFdSelection(picked);
            ReleaseNativeContextMenuSession(session);
            if (consumed)
            {
                if (picked.IsMergedShellLeaf &&
                    !IsNativeMergedShellContextValid(
                        capturedTabId,
                        capturedCategoryId,
                        capturedPath,
                        capturedGeneration,
                        isBlankTarget,
                        selection))
                {
                    ShowLocalizedStatusMessage(
                        UiText.Get("mainForm.status.contextTargetChanged"),
                        "選択対象または表示状態が変更されたため、操作を実行しませんでした。");
                    return;
                }

                picked.MidFdItem?.PerformClick();
            }
            return;
        }

        if (picked.Kind == BrowserNativeMenuSelectionKind.ShellItem)
        {
            try
            {
                var invocation = new ShellContextInvocationCommandContext(
                    session.SessionId,
                    picked.ShellCommandOffset,
                    capturedTabId,
                    capturedCategoryId,
                    capturedPath,
                    capturedGeneration,
                    isBlankTarget,
                    selection);
                ExecuteCommandFromUi(
                    CommandIds.BrowserShellContextInvoke,
                    new CommandExecutionContext
                    {
                        Scope = CommandScope.Browser,
                        Source = isBlankTarget ? "Browser.ContextMenu.Blank.ShellInvoke" : "Browser.ContextMenu.Item.ShellInvoke",
                        SelectionSnapshot = selection,
                        ShellContextInvocation = invocation
                    });
            }
            finally
            {
                ReleaseNativeContextMenuSession(session);
            }
            return;
        }

        ReleaseNativeContextMenuSession(session);
    }

    private bool IsNativeMergedShellContextValid(
        Guid capturedTabId,
        string capturedCategoryId,
        string capturedPath,
        long capturedGeneration,
        bool isBlankTarget,
        SelectionResult selection)
    {
        if (_viewerApplicationCoordinator.Mode != ViewerApplicationMode.Browser)
        {
            return false;
        }

        BrowserTabState? currentTab = _browserApplicationCoordinator.Workspace.ActiveTabSnapshot;
        string currentCategoryId = _browserApplicationCoordinator.Workspace.ActiveCategoryId ?? BrowserTabSettings.DefaultCategoryId;
        string currentPath = _browserApplicationCoordinator.CurrentPath ?? string.Empty;
        if (currentTab == null ||
            currentTab.Id != capturedTabId ||
            !string.Equals(currentCategoryId, capturedCategoryId, StringComparison.Ordinal) ||
            !QuickAccessService.PathsEqual(currentPath, capturedPath) ||
            _browserRefreshWorkflowApplicationCoordinator.DirectoryNavigationGeneration != capturedGeneration)
        {
            return false;
        }

        ShellContextAdmissionResult admission = ShellContextAdmissionPolicy.Evaluate(
            isBrowserMode: true,
            IsCurrentDirectoryBusy(),
            IsActiveBrowserTabReadOnly(),
            currentPath,
            isBlankTarget,
            selection);
        return admission.Allowed;
    }

    private bool InvokeActiveShellContextMenu(ShellContextInvocationCommandContext? invocation)
    {
        BrowserNativeContextMenuSession? session = _activeNativeContextMenuSession;
        if (invocation == null ||
            session == null ||
            session.SessionId != invocation.SessionId ||
            !session.HasActiveShellMenu)
        {
            ShowLocalizedStatusMessage(
                UiText.Get("mainForm.status.shellSessionExpired"),
                "Windows拡張メニューのセッションが失効しています。");
            return false;
        }

        (bool succeeded, int hr, string? errorMessage) = session.InvokeShellCommand(
            invocation.CommandOffset,
            _activeShellContextMenuScreenPoint,
            _activeShellContextMenuWorkingDirectory);
        if (!succeeded)
        {
            LogService.Error($"Shellメニュー実行失敗: hr=0x{hr:X8}, {errorMessage}");
            if (errorMessage is null)
            {
                ShowLocalizedStatusMessage(
                    UiText.Get("mainForm.status.shellInvokeFailed"),
                    "Windows拡張メニューの実行に失敗しました。");
            }
            else
            {
                ShowStatusMessage(errorMessage);
            }
            return false;
        }

        BrowserTabState? currentTab = _browserApplicationCoordinator.Workspace.ActiveTabSnapshot;
        if (currentTab != null &&
            currentTab.Id == invocation.CapturedTabId &&
            QuickAccessService.PathsEqual(_browserApplicationCoordinator.CurrentPath, invocation.CapturedPath) &&
            !NetworkPathResolutionPolicy.TryGetUncServerRoot(_browserApplicationCoordinator.CurrentPath, out _))
        {
            ExecuteCommandFromUi(CommandIds.BrowserReload, CommandScope.Browser, "Browser.ContextMenu.ShellInvoke.Reload");
        }

        return true;
    }

    private bool TryHandleNativeContextMenuWindowMessage(ref Message m)
    {
        BrowserNativeContextMenuSession? session = _activeNativeContextMenuSession;
        if (session == null)
        {
            return false;
        }

        if (session.TryHandleWindowMessage(m.Msg, m.WParam, m.LParam, out IntPtr result))
        {
            m.Result = result;
            return true;
        }

        return false;
    }

    private bool TryPreventNativeContextMenuReentry()
    {
        BrowserNativeContextMenuSession? active = _activeNativeContextMenuSession;
        if (active == null || (!active.IsShowingPopup && !active.IsInvoking))
        {
            return false;
        }

        active.DismissMenuLoop();
        return true;
    }

    private void DismissActiveNativeContextMenuSession()
    {
        BrowserNativeContextMenuSession? current = _activeNativeContextMenuSession;
        if (current == null)
        {
            return;
        }

        current.DismissMenuLoop();
        if (current.CanDisposeImmediately)
        {
            ReleaseNativeContextMenuSession(current);
        }
    }

    private void ReleaseNativeContextMenuSession(BrowserNativeContextMenuSession session)
    {
        if (ReferenceEquals(_activeNativeContextMenuSession, session))
        {
            _activeNativeContextMenuSession = null;
            _activeShellContextMenuWorkingDirectory = null;
        }

        session.Dispose();
    }

    private void EnsureBrowserTabCategoryContextMenu()
    {
        if (_browserTabCategoryContextMenu != null)
        {
            return;
        }
        _browserTabCategoryContextMenu = new ContextMenuStrip();
        _browserTabCategoryContextMenu.Closed += (_, _) => ClearBrowserTabCategoryContextState();
        _addBrowserTabCategoryContextMenuItem = new ToolStripMenuItem(Services.UiText.Get("context.category.add"));
        _addBrowserTabCategoryContextMenuItem.ShortcutKeyDisplayString = ResolveBrowserCommandShortcutHint(CommandIds.BrowserTabCategoryAdd);
        _addBrowserTabCategoryContextMenuItem.Click += (_, _) => ExecuteCommandFromUi(CommandIds.BrowserTabCategoryAdd, CommandScope.Browser, "BrowserTabCategoryContextMenu.Add");
        _moveBrowserTabCategoryLeftContextMenuItem = new ToolStripMenuItem(Services.UiText.Get("context.category.moveLeft"));
        _moveBrowserTabCategoryLeftContextMenuItem.ShortcutKeyDisplayString = ResolveBrowserCommandShortcutHint(CommandIds.BrowserTabCategoryMoveLeft);
        _moveBrowserTabCategoryLeftContextMenuItem.Click += (_, _) => ExecuteCommandFromUi(CommandIds.BrowserTabCategoryMoveLeft, CommandScope.Browser, "BrowserTabCategoryContextMenu.MoveLeft", categoryId: _browserApplicationCoordinator.Workspace.ContextCategoryId);
        _moveBrowserTabCategoryRightContextMenuItem = new ToolStripMenuItem(Services.UiText.Get("context.category.moveRight"));
        _moveBrowserTabCategoryRightContextMenuItem.ShortcutKeyDisplayString = ResolveBrowserCommandShortcutHint(CommandIds.BrowserTabCategoryMoveRight);
        _moveBrowserTabCategoryRightContextMenuItem.Click += (_, _) => ExecuteCommandFromUi(CommandIds.BrowserTabCategoryMoveRight, CommandScope.Browser, "BrowserTabCategoryContextMenu.MoveRight", categoryId: _browserApplicationCoordinator.Workspace.ContextCategoryId);
        _renameBrowserTabCategoryContextMenuItem = new ToolStripMenuItem(Services.UiText.Get("context.category.rename"));
        _renameBrowserTabCategoryContextMenuItem.Click += (_, _) => ExecuteCommandFromUi(CommandIds.BrowserTabCategoryRename, CommandScope.Browser, "BrowserTabCategoryContextMenu.Rename", categoryId: _browserApplicationCoordinator.Workspace.ContextCategoryId);
        _deleteBrowserTabCategoryContextMenuItem = new ToolStripMenuItem(Services.UiText.Get("context.category.delete"));
        _deleteBrowserTabCategoryContextMenuItem.Click += (_, _) => ExecuteCommandFromUi(CommandIds.BrowserTabCategoryDelete, CommandScope.Browser, "BrowserTabCategoryContextMenu.Delete", categoryId: _browserApplicationCoordinator.Workspace.ContextCategoryId);
        _manageBrowserTabCategoriesContextMenuItem = new ToolStripMenuItem(Services.UiText.Get("context.category.manage"));
        _manageBrowserTabCategoriesContextMenuItem.Click += (_, _) => ExecuteCommandFromUi(CommandIds.BrowserTabCategoryManage, CommandScope.Browser, "BrowserTabCategoryContextMenu.Manage");
        _browserTabCategoryContextMenu.Items.AddRange(
        [
            _addBrowserTabCategoryContextMenuItem,
            new ToolStripSeparator(),
            _moveBrowserTabCategoryLeftContextMenuItem,
            _moveBrowserTabCategoryRightContextMenuItem,
            _renameBrowserTabCategoryContextMenuItem,
            _deleteBrowserTabCategoryContextMenuItem,
            new ToolStripSeparator(),
            _manageBrowserTabCategoriesContextMenuItem
        ]);
    }

    private void ShowBrowserTabCategoryContextMenu(BrowserTabStripCategoryEventArgs e)
    {
        ShowBrowserTabCategoryContextMenu(_browserTabStrip, e);
    }

    private void ShowBrowserTabCategoryContextMenu(Control? owner, BrowserTabStripCategoryEventArgs e)
    {
        if (_browserTabStrip == null)
        {
            return;
        }
        EnsureBrowserTabCategoryContextMenu();
        ClearBrowserTabCategoryContextState();
        _browserCategoryWorkflowApplicationCoordinator.PrepareContextCategory(
            e.Kind == BrowserTabStripCategoryItemKind.ManageEntry ? null : e.CategoryId);
        _browserTabCategoryContextKind = e.Kind;
        BrowserTabCategoryDefinition? targetCategory = FindBrowserTabCategoryDefinition(_browserApplicationCoordinator.Workspace.ContextCategoryId);
        int targetIndex = targetCategory == null
            ? -1
            : _browserApplicationCoordinator.Workspace.FindCategoryIndex(targetCategory.Id);
        var state = new BrowserTabCategoryContextMenuState(
            targetCategory != null,
            targetIndex > 0,
            targetIndex >= 0 && targetIndex < _browserApplicationCoordinator.Workspace.CategoryCount - 1);
        BrowserTabContextMenuPresenter.ApplyCategoryState(
            state,
            _moveBrowserTabCategoryLeftContextMenuItem,
            _moveBrowserTabCategoryRightContextMenuItem,
            _renameBrowserTabCategoryContextMenuItem,
            _deleteBrowserTabCategoryContextMenuItem,
            _browserTabCategoryContextMenu);
        if (owner != null)
        {
            _browserTabCategoryContextMenu?.Show(owner, e.Location);
        }
    }

    private void MoveBrowserTabCategoryFromContext(int delta)
    {
        if (!string.IsNullOrWhiteSpace(_browserApplicationCoordinator.Workspace.ContextCategoryId))
        {
            MoveBrowserTabCategory(_browserApplicationCoordinator.Workspace.ContextCategoryId, delta);
        }
    }

    private void RenameBrowserTabCategoryFromContext()
    {
        BrowserTabCategoryDefinition? target = FindBrowserTabCategoryDefinition(_browserApplicationCoordinator.Workspace.ContextCategoryId);
        if (target != null)
        {
            RenameBrowserTabCategory(target);
        }
    }

    private void DeleteBrowserTabCategoryFromContext()
    {
        BrowserTabCategoryDefinition? target = FindBrowserTabCategoryDefinition(_browserApplicationCoordinator.Workspace.ContextCategoryId);
        if (target != null)
        {
            DeleteBrowserTabCategory(target);
        }
    }

    private void EnsureBrowserTabContextMenu()
    {
        if (_browserTabContextMenu != null)
        {
            return;
        }
        _browserTabContextMenu = new ContextMenuStrip();
        _browserTabContextMenu.ShowItemToolTips = true;
        _toggleBrowserTabLockContextMenuItem = new ToolStripMenuItem();
        _toggleBrowserTabLockContextMenuItem.Click += (_, _) =>
        {
            if (!TryActivateBrowserTabContextCommandTarget(out int contextTabIndex, out Guid contextTabId))
            {
                return;
            }
            ExecuteBrowserTabContextCommand(CommandIds.BrowserTabLock, "BrowserTabContextMenu.Lock", contextTabIndex, contextTabId);
        };
        _toggleBrowserTabReadOnlyContextMenuItem = new ToolStripMenuItem();
        _toggleBrowserTabReadOnlyContextMenuItem.Click += (_, _) =>
        {
            if (!TryActivateBrowserTabContextCommandTarget(out int contextTabIndex, out Guid contextTabId))
            {
                return;
            }
            ExecuteBrowserTabContextCommand(CommandIds.BrowserTabReadOnlyToggle, "BrowserTabContextMenu.ReadOnly", contextTabIndex, contextTabId);
        };
        _openBrowserTabFilterLockContextMenuItem = new ToolStripMenuItem(Services.UiText.Get("context.tab.filter"));
        _openBrowserTabFilterLockContextMenuItem.Click += (_, _) =>
        {
            if (!TryActivateBrowserTabContextCommandTarget(out int contextTabIndex, out Guid contextTabId)) return;
            ExecuteBrowserTabContextCommand(CommandIds.BrowserFilter, "BrowserTabContextMenu.FilterFind", contextTabIndex, contextTabId);
        };
        _clearBrowserTabFilterLockContextMenuItem = new ToolStripMenuItem(Services.UiText.Get("context.tab.filter.clear"));
        _clearBrowserTabFilterLockContextMenuItem.Click += (_, _) =>
        {
            if (!TryActivateBrowserTabContextCommandTarget(out int contextTabIndex, out Guid contextTabId)) return;
            ExecuteBrowserTabContextCommand(CommandIds.BrowserFilterClear, "BrowserTabContextMenu.FilterClear", contextTabIndex, contextTabId);
        };
        _createBrowserTabGroupContextMenuItem = new ToolStripMenuItem(Services.UiText.Get("context.tabGroup.create"));
        _createBrowserTabGroupContextMenuItem.Click += (_, _) =>
        {
            ExecuteBrowserTabGroupContextCommand(
                CommandIds.BrowserTabGroupCreate,
                "BrowserTabContextMenu.GroupCreate");
        };
        _addBrowserTabGroupContextMenuItem = new ToolStripMenuItem(Services.UiText.Get("context.tabGroup.moveTo"));
        _removeBrowserTabGroupContextMenuItem = new ToolStripMenuItem(Services.UiText.Get("context.tabGroup.remove"));
        _removeBrowserTabGroupContextMenuItem.Click += (_, _) =>
        {
            ExecuteBrowserTabGroupContextCommand(
                CommandIds.BrowserTabGroupRemove,
                "BrowserTabContextMenu.GroupRemove");
        };
        _saveCurrentWorkspaceSnapshotContextMenuItem = BrowserTabContextMenuPresenter.CreateWorkspaceSnapshotSaveItem(() =>
        {
            if (GuardFeatureDisabled(FeatureId.WorkspaceSnapshot, UiText.Get("mainForm.status.workspaceSnapshotsDisabled"), "Workspace Snapshot は設定で無効です。"))
            {
                return;
            }
            _ = SaveWorkspaceSnapshotFromDialog(this);
        });
        _undoBrowserTabContextMenuItem = new ToolStripMenuItem(Services.UiText.Get("context.tab.undo"));
        _undoBrowserTabContextMenuItem.Click += (_, _) =>
            ExecuteCommandFromUi(CommandIds.EditUndo, CommandScope.Browser, "BrowserTabContextMenu.Undo");
        _redoBrowserTabContextMenuItem = new ToolStripMenuItem(Services.UiText.Get("context.tab.redo"));
        _redoBrowserTabContextMenuItem.Click += (_, _) =>
            ExecuteCommandFromUi(CommandIds.EditRedo, CommandScope.Browser, "BrowserTabContextMenu.Redo");
        _closeBrowserTabContextMenuItem = new ToolStripMenuItem(Services.UiText.Get("context.tab.close"));
        _closeBrowserTabContextMenuItem.Click += (_, _) =>
        {
            if (!TryActivateBrowserTabContextCommandTarget(out int contextTabIndex, out Guid contextTabId)) return;
            ExecuteBrowserTabContextCommand(
                CommandIds.BrowserTabClose,
                "BrowserTabContextMenu.Close",
                contextTabIndex,
                contextTabId);
        };
        _closeRightBrowserTabsContextMenuItem = new ToolStripMenuItem(Services.UiText.Get("context.tab.closeRight"));
        _closeRightBrowserTabsContextMenuItem.Click += (_, _) =>
        {
            if (!TryActivateBrowserTabContextCommandTarget(out int contextTabIndex, out Guid contextTabId)) return;
            ExecuteBrowserTabContextCommand(
                CommandIds.BrowserTabCloseRight,
                "BrowserTabContextMenu.CloseRight",
                contextTabIndex,
                contextTabId);
        };
        _closeLeftBrowserTabsContextMenuItem = new ToolStripMenuItem(Services.UiText.Get("context.tab.closeLeft"));
        _closeLeftBrowserTabsContextMenuItem.Click += (_, _) =>
        {
            if (!TryActivateBrowserTabContextCommandTarget(out int contextTabIndex, out Guid contextTabId)) return;
            ExecuteBrowserTabContextCommand(
                CommandIds.BrowserTabCloseLeft,
                "BrowserTabContextMenu.CloseLeft",
                contextTabIndex,
                contextTabId);
        };
        _closeOtherBrowserTabsContextMenuItem = new ToolStripMenuItem(Services.UiText.Get("context.tab.closeOthers"));
        _closeOtherBrowserTabsContextMenuItem.Click += (_, _) =>
        {
            if (!TryActivateBrowserTabContextCommandTarget(out int contextTabIndex, out Guid contextTabId)) return;
            ExecuteBrowserTabContextCommand(
                CommandIds.BrowserTabCloseOther,
                "BrowserTabContextMenu.CloseOther",
                contextTabIndex,
                contextTabId);
        };
        _browserTabContextMenu.Items.Add(_toggleBrowserTabLockContextMenuItem);
        _browserTabContextMenu.Items.Add(_toggleBrowserTabReadOnlyContextMenuItem);
        _browserTabContextMenu.Items.Add(new ToolStripSeparator());
        _browserTabContextMenu.Items.Add(_openBrowserTabFilterLockContextMenuItem);
        _browserTabContextMenu.Items.Add(_clearBrowserTabFilterLockContextMenuItem);
        _browserTabContextMenu.Items.Add(new ToolStripSeparator());
        _browserTabContextMenu.Items.Add(_createBrowserTabGroupContextMenuItem);
        _browserTabContextMenu.Items.Add(_addBrowserTabGroupContextMenuItem);
        _browserTabContextMenu.Items.Add(_removeBrowserTabGroupContextMenuItem);
        _workspaceSnapshotContextMenuSeparator = new ToolStripSeparator();
        _browserTabContextMenu.Items.Add(_workspaceSnapshotContextMenuSeparator);
        _browserTabContextMenu.Items.Add(_saveCurrentWorkspaceSnapshotContextMenuItem);
        _browserTabContextMenu.Items.Add(new ToolStripSeparator());
        _browserTabContextMenu.Items.Add(_undoBrowserTabContextMenuItem);
        _browserTabContextMenu.Items.Add(_redoBrowserTabContextMenuItem);
        _browserTabContextMenu.Items.Add(new ToolStripSeparator());
        _browserTabContextMenu.Items.Add(_closeBrowserTabContextMenuItem);
        _browserTabContextMenu.Items.Add(_closeRightBrowserTabsContextMenuItem);
        _browserTabContextMenu.Items.Add(_closeLeftBrowserTabsContextMenuItem);
        _browserTabContextMenu.Items.Add(_closeOtherBrowserTabsContextMenuItem);
        UpdateWorkspaceSnapshotContextMenuAvailability();
    }

    private void UpdateWorkspaceSnapshotContextMenuAvailability()
    {
        BrowserTabContextMenuPresenter.ApplyWorkspaceSnapshotAvailability(
            _featureGate.IsEnabled(FeatureId.WorkspaceSnapshot),
            _saveCurrentWorkspaceSnapshotContextMenuItem,
            _workspaceSnapshotContextMenuSeparator);
    }

    private void UpdateBrowserTabContextMenuItems(int tabIndex)
    {
        IReadOnlyList<BrowserTabState> targetTabs = GetBrowserTabContextStates(_browserTabContextCategoryId);
        if (tabIndex < 0 || tabIndex >= targetTabs.Count)
        {
            return;
        }
        BrowserTabState state = targetTabs[tabIndex];
        var menuState = new BrowserTabContextMenuState(
            state.IsLocked,
            state.IsReadOnly,
            TabFilterLockService.IsActive(state.FilterPattern, state.FilterLock),
            CountClosableBrowserContextTabs(targetTabs, tabIndex, BrowserTabCloseScope.Right) > 0,
            CountClosableBrowserContextTabs(targetTabs, tabIndex, BrowserTabCloseScope.Left) > 0,
            CountClosableBrowserContextTabs(targetTabs, tabIndex, BrowserTabCloseScope.Other) > 0);
        BrowserTabContextMenuPresenter.ApplyTabState(
            menuState,
            _toggleBrowserTabLockContextMenuItem,
            _toggleBrowserTabReadOnlyContextMenuItem,
            _clearBrowserTabFilterLockContextMenuItem,
            _closeBrowserTabContextMenuItem,
            _closeRightBrowserTabsContextMenuItem,
            _closeLeftBrowserTabsContextMenuItem,
            _closeOtherBrowserTabsContextMenuItem);
        UpdateBrowserTabGroupContextMenuItems(
            _browserTabContextCategoryId ?? _browserApplicationCoordinator.Workspace.ActiveCategoryId,
            state);
        UpdateWorkspaceSnapshotContextMenuAvailability();
        if (_undoBrowserTabContextMenuItem != null)
        {
            _undoBrowserTabContextMenuItem.Enabled = _unifiedUndoRedoCoordinator.CanUndo;
        }
        if (_redoBrowserTabContextMenuItem != null)
        {
            _redoBrowserTabContextMenuItem.Enabled = _unifiedUndoRedoCoordinator.CanRedo;
        }
    }

    private IReadOnlyList<BrowserTabState> GetBrowserTabContextStates(string? categoryId)
    {
        if (string.IsNullOrWhiteSpace(categoryId)
            || string.Equals(
                _browserApplicationCoordinator.Workspace.ResolveCategoryId(categoryId),
                _browserApplicationCoordinator.Workspace.ActiveCategoryId,
                StringComparison.OrdinalIgnoreCase))
        {
            return _browserApplicationCoordinator.Workspace.TabStates;
        }

        return BuildStoredBrowserTabPresentationStates(categoryId);
    }

    private bool ExecuteBrowserTabContextCommand(string commandId, string source, int contextTabIndex, Guid contextTabId)
        => ExecuteCommandFromUi(commandId, new CommandExecutionContext
        {
            Scope = CommandScope.Browser,
            Source = source,
            ContextTabIndex = contextTabIndex,
            ContextBrowserTabId = contextTabId
        });

    private bool TryActivateBrowserTabContextTarget(out int contextTabIndex)
    {
        contextTabIndex = _browserApplicationCoordinator.Workspace.ContextTabIndex;
        string targetCategoryId = _browserTabContextCategoryId
            ?? _browserApplicationCoordinator.Workspace.ActiveCategoryId;
        IReadOnlyList<BrowserTabState> targetTabs = GetBrowserTabContextStates(targetCategoryId);
        if (contextTabIndex < 0 || contextTabIndex >= targetTabs.Count)
        {
            return false;
        }

        if (!string.Equals(
                _browserApplicationCoordinator.Workspace.ResolveCategoryId(targetCategoryId),
                _browserApplicationCoordinator.Workspace.ActiveCategoryId,
                StringComparison.OrdinalIgnoreCase))
        {
            BrowserTabState targetTab = targetTabs[contextTabIndex];
            bool activated = ExecuteCommandFromUi(CommandIds.BrowserTabActivate, new CommandExecutionContext
            {
                Scope = CommandScope.Browser,
                Source = "BrowserTab.Context.Activate",
                CategoryId = targetCategoryId,
                ContextTabIndex = contextTabIndex,
                ContextBrowserTabId = targetTab.Id
            });
            if (!activated || !string.Equals(
                    _browserApplicationCoordinator.Workspace.ResolveCategoryId(targetCategoryId),
                    _browserApplicationCoordinator.Workspace.ActiveCategoryId,
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            contextTabIndex = _browserApplicationCoordinator.Workspace.ActiveTabIndex;
        }

        return contextTabIndex >= 0
            && contextTabIndex < _browserApplicationCoordinator.Workspace.TabCount;
    }

    private bool TryActivateBrowserTabContextCommandTarget(out int contextTabIndex, out Guid contextTabId)
    {
        contextTabId = _browserTabContextTabId ?? Guid.Empty;
        contextTabIndex = -1;
        if (contextTabId == Guid.Empty)
        {
            return false;
        }

        string targetCategoryId = _browserTabContextCategoryId
            ?? _browserApplicationCoordinator.Workspace.ActiveCategoryId;
        IReadOnlyList<BrowserTabState> targetTabs = GetBrowserTabContextStates(targetCategoryId);
        contextTabIndex = GetBrowserTabIndexById(targetTabs, contextTabId);
        if (contextTabIndex < 0 || contextTabIndex >= targetTabs.Count)
        {
            return false;
        }
        _browserTabWorkflowApplicationCoordinator.SetContextTabIndex(contextTabIndex);

        if (!string.Equals(
                _browserApplicationCoordinator.Workspace.ResolveCategoryId(targetCategoryId),
                _browserApplicationCoordinator.Workspace.ActiveCategoryId,
                StringComparison.OrdinalIgnoreCase))
        {
            bool activated = ExecuteCommandFromUi(CommandIds.BrowserTabActivate, new CommandExecutionContext
            {
                Scope = CommandScope.Browser,
                Source = "BrowserTab.Context.Activate",
                CategoryId = targetCategoryId,
                ContextTabIndex = contextTabIndex,
                ContextBrowserTabId = contextTabId
            });
            if (!activated || !string.Equals(
                    _browserApplicationCoordinator.Workspace.ResolveCategoryId(targetCategoryId),
                    _browserApplicationCoordinator.Workspace.ActiveCategoryId,
                    StringComparison.OrdinalIgnoreCase)
                || _browserApplicationCoordinator.Workspace.ActiveTabSnapshot?.Id != contextTabId)
            {
                return false;
            }
            contextTabIndex = _browserApplicationCoordinator.Workspace.ActiveTabIndex;
        }

        return contextTabIndex >= 0
            && contextTabIndex < _browserApplicationCoordinator.Workspace.TabCount
            && _browserApplicationCoordinator.Workspace.TabStates[contextTabIndex].Id == contextTabId;
    }

    private static int CountClosableBrowserContextTabs(
        IReadOnlyList<BrowserTabState> tabs,
        int contextTabIndex,
        BrowserTabCloseScope scope)
    {
        int count = 0;
        for (int index = 0; index < tabs.Count; index++)
        {
            bool included = scope switch
            {
                BrowserTabCloseScope.Left => index < contextTabIndex,
                BrowserTabCloseScope.Right => index > contextTabIndex,
                BrowserTabCloseScope.Other => index != contextTabIndex,
                _ => true
            };
            if (included && !tabs[index].IsLocked)
            {
                count++;
            }
        }
        return count;
    }

    private void BuildBrowserItemContextMenu(ContextMenuStrip menu, ListViewItem item, BrowserContextMenuTargetResolution targetResolution)
    {
        using IDisposable buildTimer = BrowserResponseDiagnostics.Measure("context-item-build");
        if (NetworkPathResolutionPolicy.TryGetUncServerRoot(_browserApplicationCoordinator.CurrentPath, out string serverRoot))
        {
            BuildUncServerRootItemContextMenu(menu, item, serverRoot);
            return;
        }

        var selection = targetResolution.Selection;
        bool isReadOnly = IsActiveBrowserTabReadOnly();
        bool isBusy = IsCurrentDirectoryBusy();
        bool isUncServerRoot = NetworkPathResolutionPolicy.TryGetUncServerRoot(_browserApplicationCoordinator.CurrentPath, out _);
        bool canQueueTransfer = _fileOperationApplicationCoordinator.CanAcceptTransferRequests;
        bool hasSelection = selection.Count > 0;
        string? itemPath = item.Tag as string;
        bool canUseItemPath = item.Text != ".." && !string.IsNullOrWhiteSpace(itemPath);
        string? browserItemWorkingDirectory = null;
        if (canUseItemPath && itemPath != null)
        {
            browserItemWorkingDirectory = GetBrowserItemWorkingDirectory(itemPath);
        }
        List<string>? passivePaths = null;
        if (selection.Count > 0 || (canUseItemPath && itemPath != null))
        {
            passivePaths = new List<string>(selection.Count + 1);
            passivePaths.AddRange(selection.FullPaths);
            if (canUseItemPath && itemPath != null)
            {
                passivePaths.Add(itemPath);
            }
        }
        IReadOnlyDictionary<string, bool> passivePathKinds = _browserApplicationCoordinator.GetPassivePathKinds(passivePaths);
        bool isDirectoryItem = false;
        if (canUseItemPath && itemPath != null)
        {
            if (passivePathKinds.TryGetValue(itemPath, out bool knownIsDirectory))
            {
                isDirectoryItem = knownIsDirectory;
            }
            else if (!isUncServerRoot && !selection.HasMarkedSelection)
            {
                isDirectoryItem = Directory.Exists(itemPath);
            }
        }
        BrowserOpenSelection openSelection = BrowserOpenSelectionResolver.Resolve(
            selection,
            item.Text,
            itemPath,
            passivePathKinds,
            allowFileSystemFallback: !selection.HasMarkedSelection);
        bool canRegisterItem = !isReadOnly
            && !isBusy
            && isDirectoryItem;
        bool canOpenInNewTab = !isBusy
            && BrowserOpenSelectionResolver.IsCommandEnabled(
                CommandIds.BrowserOpenInNewTab,
                openSelection);
        SelectionResult defaultOpenTarget = canUseItemPath
            ? new SelectionResult([itemPath!], hasMarkedSelection: false)
            : SelectionResult.Empty;
        BrowserOpenSelection defaultOpenSelection = BrowserOpenSelectionResolver.Resolve(
            defaultOpenTarget,
            item.Text,
            itemPath,
            passivePathKinds,
            allowFileSystemFallback: true);
        var openItem = new ToolStripMenuItem(Services.UiText.Get("context.item.open"), null, (s, e) =>
            ExecuteCommandFromUi(CommandIds.BrowserExecute, CommandScope.Browser, "Browser.ContextMenu.Open", selection))
        {
            Enabled = !isBusy && BrowserOpenSelectionResolver.IsCommandEnabled(
                CommandIds.BrowserExecute,
                openSelection),
            Tag = new BrowserContextMenuItemMetadata(
                BrowserContextMenuItemRole.StandardMidFdOnly,
                flatModeLabelOverride: Services.UiText.Get("context.flat.open"))
        };
        menu.Items.Add(openItem);
        PlaylistMenuMode playlistMode = isUncServerRoot
            ? PlaylistMenuMode.Hidden
            : BrowserContextMenuCompositionPolicy.ClassifyPlaylistMenu(selection, passivePathKinds);
        if (playlistMode == PlaylistMenuMode.DirectFilesOnly)
        {
            var addToPlaylistDirectItem = new ToolStripMenuItem(Services.UiText.Get("context.item.playlist.add"), null, (_, _) =>
                RequestBrowserPlaylistAdd(selection, includeSubfolders: false))
            {
                Enabled = !isUncServerRoot && !isBusy && hasSelection && !isReadOnly
            };
            menu.Items.Add(addToPlaylistDirectItem);
        }
        else if (playlistMode == PlaylistMenuMode.WithFolderSubmenu)
        {
            var addToPlaylistItem = new ToolStripMenuItem(Services.UiText.Get("context.item.playlist.add"));
            var addDirectItem = new ToolStripMenuItem(Services.UiText.Get("context.item.playlist.direct"), null, (_, _) =>
                RequestBrowserPlaylistAdd(selection, includeSubfolders: false))
            {
                Enabled = !isUncServerRoot && !isBusy && hasSelection && !isReadOnly
            };
            var addRecursiveItem = new ToolStripMenuItem(Services.UiText.Get("context.item.playlist.recursive"), null, (_, _) =>
                RequestBrowserPlaylistAdd(selection, includeSubfolders: true))
            {
                Enabled = !isUncServerRoot && !isBusy && hasSelection && !isReadOnly
            };
            addToPlaylistItem.DropDownItems.AddRange([addDirectItem, addRecursiveItem]);
            addToPlaylistItem.Enabled = !isUncServerRoot && !isBusy && hasSelection && !isReadOnly;
            menu.Items.Add(addToPlaylistItem);
        }
        ViewerOpenRequest? playbackLockedRequest = !isUncServerRoot && canUseItemPath && !isDirectoryItem && itemPath != null
            ? _viewerWorkflowApplicationCoordinator.CreatePlaybackLockedOpenRequest(itemPath)
            : null;
        if (playbackLockedRequest != null)
        {
            var playbackLockedItem = new ToolStripMenuItem(Services.UiText.Get("context.item.openPlayback"), null, (s, e) =>
                ExecuteCommandFromUi(
                    CommandIds.BrowserOpenPlaybackLocked,
                    CommandScope.Browser,
                    "Browser.ContextMenu.PlaybackLockedOpen",
                    defaultOpenTarget))
            {
                ShortcutKeyDisplayString = "Ctrl+Enter",
                Enabled = !isBusy
            };
            menu.Items.Add(playbackLockedItem);
        }
        if (BrowserOpenSelectionResolver.IsCommandEnabled(CommandIds.BrowserOpenInNewTab, openSelection))
        {
            var openInNewTabItem = new ToolStripMenuItem(Services.UiText.Get("context.item.openNewTab"), null, (s, e) =>
                ExecuteCommandFromUi(CommandIds.BrowserOpenInNewTab, CommandScope.Browser, "Browser.ContextMenu.OpenInNewTab", selection))
            {
                Enabled = canOpenInNewTab
            };
            menu.Items.Add(openInNewTabItem);
        }
        bool isSingleNonMarkedItem = selection.Count == 1 && !selection.HasMarkedSelection;
        if (!isUncServerRoot &&
            canUseItemPath &&
            BrowserOpenSelectionResolver.IsCommandEnabled(CommandIds.BrowserDefaultOpen, defaultOpenSelection))
        {
            var openDefaultItem = new ToolStripMenuItem(
                Services.UiText.Get(isSingleNonMarkedItem ? "context.item.openDefault" : "context.item.openDefaultContextItem"),
                null,
                (s, e) => ExecuteCommandFromUi(CommandIds.BrowserDefaultOpen, CommandScope.Browser, "Browser.ContextMenu.DefaultOpen", defaultOpenTarget))
            {
                Enabled = !isBusy,
                Tag = isSingleNonMarkedItem
                    ? new BrowserContextMenuItemMetadata(
                        BrowserContextMenuItemRole.ShellMergeCandidate,
                        "open",
                        flatModeLabelOverride: Services.UiText.Get("context.flat.openDefault"))
                    : BrowserContextMenuItemMetadata.Default
            };
            menu.Items.Add(openDefaultItem);
        }
        if (!isUncServerRoot &&
            canUseItemPath &&
            BrowserOpenSelectionResolver.IsCommandEnabled(CommandIds.BrowserOpenWith, defaultOpenSelection))
        {
            var openWithItem = new ToolStripMenuItem(Services.UiText.Get("context.item.openWith"), null, (s, e) =>
                ExecuteCommandFromUi(CommandIds.BrowserOpenWith, CommandScope.Browser, "Browser.ContextMenu.OpenWith", defaultOpenTarget))
            {
                Enabled = !isBusy,
                Tag = isSingleNonMarkedItem
                    ? new BrowserContextMenuItemMetadata(
                        BrowserContextMenuItemRole.ShellMergeCandidate,
                        "openas",
                        flatModeLabelOverride: Services.UiText.Get("context.flat.openWith"))
                    : BrowserContextMenuItemMetadata.Default
            };
            menu.Items.Add(openWithItem);
        }
        IReadOnlyList<string> markedPaths = CaptureCurrentMarkedPathSnapshot();
        SelectionResult markedOpenTarget = markedPaths.Count > 0
            ? new SelectionResult(markedPaths, hasMarkedSelection: true)
            : SelectionResult.Empty;
        BrowserOpenSelection markedOpenSelection = BrowserOpenSelectionResolver.Resolve(
            markedOpenTarget,
            currentItemName: null,
            currentItemPath: null);
        if (!isUncServerRoot &&
            BrowserOpenSelectionResolver.IsCommandEnabled(CommandIds.BrowserDefaultOpenMarked, markedOpenSelection))
        {
            var openMarkedItem = new ToolStripMenuItem(Services.UiText.Get("context.item.openMarked"), null, (s, e) =>
                ExecuteBrowserItemContextCommand(
                    CommandIds.BrowserDefaultOpenMarked,
                    new CommandExecutionContext
                    {
                        Scope = CommandScope.Browser,
                        Source = "Browser.ContextMenu.DefaultOpenMarked",
                        SelectionSnapshot = markedOpenTarget
                    }))
            {
                Enabled = !isBusy
            };
            menu.Items.Add(openMarkedItem);
        }
        menu.Items.Add(new ToolStripSeparator());

        ToolStripMenuItem? sevenZipMenu = isUncServerRoot ? null : Create7ZipMenu(selection, passivePathKinds);
        if (sevenZipMenu != null)
        {
            menu.Items.Add(sevenZipMenu);
        }

        var sendToMenu = new ToolStripMenuItem(Services.UiText.Get("context.item.sendTo"))
        {
            Tag = new BrowserContextMenuItemMetadata(
                BrowserContextMenuItemRole.SendToContainer,
                flatModeLabelOverride: Services.UiText.Get("context.flat.sendTo"))
        };
        if (!isUncServerRoot)
        {
            PopulateSendToMenu(sendToMenu, selection);
        }
        if (sendToMenu.DropDownItems.Count == 0)
        {
            sendToMenu.Enabled = false;
            sendToMenu.DropDownItems.Add(new ToolStripMenuItem(Services.UiText.Get("context.sendTo.empty")) { Enabled = false });
        }
        menu.Items.Add(sendToMenu);
        if (!isUncServerRoot && canUseItemPath)
        {
            var explorerItem = new ToolStripMenuItem(Services.UiText.Get("context.item.revealInExplorer"), null, (s, e) =>
            {
                if (!canUseItemPath || itemPath == null)
                {
                    return;
                }
                ExecuteCommandFromUi(
                    CommandIds.BrowserRevealInExplorer,
                    CommandScope.Browser,
                    "BrowserContextMenu.Item.RevealInExplorer",
                    contextTargetPath: itemPath);
            })
            {
                Enabled = !isBusy
            };
            menu.Items.Add(explorerItem);
        }
        if (!isUncServerRoot)
        {
            var shellItem = new ToolStripMenuItem(Services.UiText.Get("context.item.openPowerShellHere"), null, (s, e) =>
                ExecuteCommandFromUi(CommandIds.BrowserOpenShell, CommandScope.Browser, "BrowserContextMenu.Item.PowerShell"))
            {
                Enabled = !isBusy
            };
            menu.Items.Add(shellItem);
        }
        if (!isUncServerRoot && !string.IsNullOrWhiteSpace(browserItemWorkingDirectory))
        {
            var commandPromptItem = new ToolStripMenuItem(Services.UiText.Get("context.item.openCommandPromptHere"), null, (s, e) =>
            {
                if (!canUseItemPath || itemPath == null)
                {
                    return;
                }
                string? workingDirectory = browserItemWorkingDirectory;
                if (string.IsNullOrWhiteSpace(workingDirectory))
                {
                    return;
                }
                ExecuteCommandFromUi(
                    CommandIds.BrowserOpenCommandPrompt,
                    CommandScope.Browser,
                    "BrowserContextMenu.Item.CommandPrompt",
                    contextTargetPath: workingDirectory);
            })
            {
                Enabled = !isBusy
            };
            menu.Items.Add(commandPromptItem);
        }
        if (hasSelection)
        {
            menu.Items.Add(new ToolStripSeparator());
            var copyPathItem = new ToolStripMenuItem(Services.UiText.Get("context.item.copyPath"), null, (s, e) =>
                RunWithBrowserContextMenuSelection(selection, () =>
                    ExecuteCommandFromUi(CommandIds.BrowserCopyFullPath, CommandScope.Browser, "BrowserContextMenu.Item.CopyFullPath")))
            {
                Enabled = !isBusy && hasSelection
            };
            menu.Items.Add(copyPathItem);
            if (!isUncServerRoot)
            {
                var cutItem = new ToolStripMenuItem(Services.UiText.Get("context.item.cut"), null, (s, e) =>
                    ExecuteCommandFromUi(CommandIds.ClipboardCut, CommandScope.Browser, "BrowserContextMenu.Item.Cut", selection))
                {
                    Enabled = !isBusy && hasSelection && !isReadOnly,
                    Tag = new BrowserContextMenuItemMetadata(
                        BrowserContextMenuItemRole.ShellMergeCandidate,
                        "cut",
                        flatModeLabelOverride: Services.UiText.Get("context.flat.cut"))
                };
                menu.Items.Add(cutItem);
                var copyItem = new ToolStripMenuItem(Services.UiText.Get("context.item.copyTo"), null, (s, e) =>
                    RunWithBrowserContextMenuSelection(selection, () => ExecuteCommandFromUi(CommandIds.FileCopy, CommandScope.Browser, "BrowserContextMenu.Item.Copy", selection)))
                {
                    Enabled = (!isBusy || canQueueTransfer) && hasSelection
                };
                menu.Items.Add(copyItem);
                var moveItem = new ToolStripMenuItem(Services.UiText.Get("context.item.moveTo"), null, (s, e) =>
                    RunWithBrowserContextMenuSelection(selection, () => ExecuteCommandFromUi(CommandIds.FileMove, CommandScope.Browser, "BrowserContextMenu.Item.Move", selection)))
                {
                    Enabled = (!isBusy || canQueueTransfer) && hasSelection && !isReadOnly
                };
                menu.Items.Add(moveItem);
                var registerTransferItem = new ToolStripMenuItem(Services.UiText.Get("context.item.transferQueue"), null, (s, e) =>
                    RunWithBrowserContextMenuSelection(selection, () => ExecuteCommandFromUi(CommandIds.FileCopyRegister, CommandScope.Browser, "BrowserContextMenu.Item.TransferListAdd", selection)))
                {
                    Enabled = (!isBusy || canQueueTransfer) && hasSelection && !isReadOnly
                };
                menu.Items.Add(registerTransferItem);
                var renameItem = new ToolStripMenuItem(Services.UiText.Get("context.item.rename"), null, (s, e) =>
                    RunWithBrowserContextMenuSelection(selection, () => ExecuteCommandFromUi(CommandIds.FileRename, CommandScope.Browser, "BrowserContextMenu.Item.Rename", selection)))
                {
                    Enabled = !isBusy && hasSelection && !isReadOnly,
                    Tag = new BrowserContextMenuItemMetadata(
                        BrowserContextMenuItemRole.ShellMergeCandidate,
                        "rename",
                        flatModeLabelOverride: Services.UiText.Get("context.flat.rename"))
                };
                menu.Items.Add(renameItem);
                var deleteItem = new ToolStripMenuItem(Services.UiText.Get("context.item.delete"), null, (s, e) =>
                    RunWithBrowserContextMenuSelection(selection, () => ExecuteCommandFromUi(CommandIds.FileDelete, CommandScope.Browser, "BrowserContextMenu.Item.Delete", selection)))
                {
                    Enabled = !isBusy && hasSelection && !isReadOnly,
                    Tag = new BrowserContextMenuItemMetadata(
                        BrowserContextMenuItemRole.ShellMergeCandidate,
                        "delete",
                        flatModeLabelOverride: Services.UiText.Get("context.flat.delete"))
                };
                menu.Items.Add(deleteItem);
                var attributeItem = new ToolStripMenuItem(Services.UiText.Get("context.item.attributes"), null, (s, e) =>
                    ExecuteCommandFromUi(
                        CommandIds.BrowserChangeAttributes,
                        CommandScope.Browser,
                        "BrowserContextMenu.Item.Attribute",
                        selection))
                {
                    Enabled = !isBusy && hasSelection && !isReadOnly
                };
                menu.Items.Add(attributeItem);
                if (canUseItemPath)
                {
                    var shortcutItem = new ToolStripMenuItem(Services.UiText.Get("context.item.createShortcut"), null, (s, e) =>
                        RunWithBrowserContextMenuSelection(selection, () =>
                            ExecuteCommandFromUi(CommandIds.BrowserCreateShortcut, CommandScope.Browser, "BrowserContextMenu.Item.CreateShortcut", selection)))
                    {
                        Enabled = !isBusy && hasSelection && !isReadOnly && canUseItemPath,
                        Tag = new BrowserContextMenuItemMetadata(
                            BrowserContextMenuItemRole.ShellMergeCandidate,
                            "link",
                            flatModeLabelOverride: Services.UiText.Get("context.flat.createShortcut"))
                    };
                    menu.Items.Add(shortcutItem);
                }
            }
        }
        if (!isUncServerRoot && isDirectoryItem)
        {
            var quickAccessItem = new ToolStripMenuItem(Services.UiText.Get("context.item.favorite.add"), null, (_, _) => AddSelectedBrowserItemToFavorites(canRegisterItem ? itemPath : null))
            {
                Enabled = canRegisterItem
            };
            menu.Items.Add(quickAccessItem);
        }
        if (!isUncServerRoot && selection.Count == 1)
        {
            menu.Items.Add(new ToolStripSeparator());
            var propertiesItem = new ToolStripMenuItem(Services.UiText.Get("context.item.properties"), null, (s, e) => ExecuteCommandFromUi(CommandIds.BrowserProperties, CommandScope.Browser, "BrowserContextMenu.Item.Properties", selection))
            {
                Enabled = !isBusy && selection.Count == 1,
                Tag = new BrowserContextMenuItemMetadata(
                    BrowserContextMenuItemRole.ShellMergeCandidate,
                    "properties",
                    flatModeLabelOverride: Services.UiText.Get("context.flat.properties"))
            };
            menu.Items.Add(propertiesItem);
        }
    }

    private void BuildUncServerRootItemContextMenu(ContextMenuStrip menu, ListViewItem item, string serverRoot)
    {
        bool isReadOnly = IsActiveBrowserTabReadOnly();
        bool isBusy = IsCurrentDirectoryBusy();
        string? itemPath = item.Tag as string;
        bool hasShare = _browserApplicationCoordinator.TryResolveCurrentServerShareTarget(serverRoot, itemPath, out UncServerShareEntry share) &&
            item.Text != "..";
        SelectionResult shareSelection = hasShare
            ? new SelectionResult([share.FullPath], hasMarkedSelection: false)
            : SelectionResult.Empty;

        menu.Items.Add(new ToolStripMenuItem(Services.UiText.Get("context.item.open"), null, (_, _) =>
            ExecuteCommandFromUi(CommandIds.BrowserExecute, CommandScope.Browser, "Browser.ContextMenu.Open", shareSelection))
        {
            Enabled = !isBusy && hasShare
        });
        menu.Items.Add(new ToolStripMenuItem(Services.UiText.Get("context.item.openNewTab"), null, (_, _) =>
            ExecuteCommandFromUi(CommandIds.BrowserOpenInNewTab, CommandScope.Browser, "Browser.ContextMenu.OpenInNewTab", shareSelection))
        {
            Enabled = !isBusy && hasShare
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem(Services.UiText.Get("context.item.copyPath"), null, (_, _) =>
            RunWithBrowserContextMenuSelection(shareSelection, () =>
                ExecuteCommandFromUi(CommandIds.BrowserCopyFullPath, CommandScope.Browser, "BrowserContextMenu.Item.CopyFullPath", shareSelection)))
        {
            Enabled = !isBusy && hasShare
        });
        menu.Items.Add(new ToolStripMenuItem(Services.UiText.Get("context.blank.quickAccess"), null, (_, _) =>
            AddSelectedBrowserItemToFavorites(hasShare ? share.FullPath : null))
        {
            Enabled = !isReadOnly && !isBusy && hasShare
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem(Services.UiText.Get("context.blank.reload"), null, (_, _) =>
            ExecuteCommandFromUi(CommandIds.BrowserReload, CommandScope.Browser, "BrowserContextMenu.Item.Reload"))
        {
            Enabled = !isBusy
        });
    }

    private void BuildBrowserBlankContextMenu(ContextMenuStrip menu)
    {
        bool isReadOnly = IsActiveBrowserTabReadOnly();
        bool isBusy = IsCurrentDirectoryBusy();
        if (NetworkPathResolutionPolicy.TryGetUncServerRoot(_browserApplicationCoordinator.CurrentPath, out _))
        {
            menu.Items.Add(new ToolStripMenuItem(Services.UiText.Get("context.blank.favorite.add"), null, (_, _) => AddCurrentLocationToFavorites())
            {
                Enabled = !isReadOnly && !isBusy
            });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem(Services.UiText.Get("context.blank.reload"), null, (_, _) =>
                ExecuteCommandFromUi(CommandIds.BrowserReload, CommandScope.Browser, "BrowserContextMenu.Blank.Reload"))
            {
                Enabled = !isBusy
            });
            menu.Items.Add(new ToolStripMenuItem(Services.UiText.Get("context.blank.copyPath"), null, (_, _) =>
                ExecuteCommandFromUi(CommandIds.BrowserCopyCurrentPath, CommandScope.Browser, "BrowserContextMenu.Blank.CopyCurrentPath"))
            {
                Enabled = !isBusy
            });
            return;
        }
        bool isUncServerRoot = NetworkPathResolutionPolicy.TryGetUncServerRoot(_browserApplicationCoordinator.CurrentPath, out _);
        bool canCurrentPath = !string.IsNullOrWhiteSpace(_browserApplicationCoordinator.CurrentPath);
        bool canFileOperations = canCurrentPath && !isUncServerRoot;
        bool canClipboardPaste = !isReadOnly && !isBusy && !_fileOperationApplicationCoordinator.IsClipboardBusy && (
            canFileOperations &&
            (ShellClipboardService.HasFileDrop() ||
             ShellClipboardService.HasImage() ||
             ((_settingsCoordinator.Value.FileOperations?.ClipboardPasteTextAsFileEnabled ?? false) && ShellClipboardService.HasText())));
        bool canQuickAccess = !isReadOnly && !isBusy && canCurrentPath;
        menu.Items.Add(new ToolStripMenuItem(Services.UiText.Get("context.blank.paste"), null, (s, e) =>
            ExecuteCommandFromUi(CommandIds.ClipboardPaste, CommandScope.Browser, "BrowserContextMenu.Blank.Paste"))
        {
            Enabled = canClipboardPaste,
            Tag = new BrowserContextMenuItemMetadata(
                BrowserContextMenuItemRole.ShellMergeCandidate,
                "paste",
                flatModeLabelOverride: Services.UiText.Get("context.flat.paste"))
        });
        menu.Items.Add(new ToolStripMenuItem(Services.UiText.Get("context.blank.newFolder"), null, (s, e) => ExecuteCommandFromUi(CommandIds.BrowserCreateDirectory, CommandScope.Browser, "BrowserContextMenu.Blank.CreateDirectory"))
        {
            Enabled = canFileOperations && !isReadOnly && !isBusy
        });
        var createFileMenu = new ToolStripMenuItem(Services.UiText.Get("context.blank.new"));
        foreach (BrowserNewFileCreationMenuEntry entry in BrowserNewFileCreationMenuProjection.Build(
                     _settingsCoordinator.Value.FileOperations?.NewFileExtensions))
        {
            if (entry.IsSeparator)
            {
                createFileMenu.DropDownItems.Add(new ToolStripSeparator());
                continue;
            }

            if (entry.IsGenericFileNameEntry)
            {
                createFileMenu.DropDownItems.Add(new ToolStripMenuItem(Services.UiText.Get("context.blank.newFile"), null, (s, e) =>
                    ExecuteCommandFromUi(
                        CommandIds.BrowserCreateFile,
                        CommandScope.Browser,
                        "BrowserContextMenu.Blank.CreateFile.Generic"))
                {
                    Enabled = canFileOperations && !isReadOnly && !isBusy
                });
                continue;
            }

            string extension = entry.Extension!;
            createFileMenu.DropDownItems.Add(new ToolStripMenuItem(extension, null, (s, e) =>
                ExecuteCommandFromUi(
                    CommandIds.BrowserCreateFile,
                    CommandScope.Browser,
                    $"BrowserContextMenu.Blank.CreateFile.Preset:{extension}",
                    fileExtension: extension))
            {
                Enabled = canFileOperations && !isReadOnly && !isBusy
            });
        }
        menu.Items.Add(createFileMenu);
        menu.Items.Add(new ToolStripMenuItem(Services.UiText.Get("context.blank.favorite.add"), null, (_, _) => AddCurrentLocationToFavorites())
        {
            Enabled = canQuickAccess
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem(Services.UiText.Get("context.blank.reload"), null, (s, e) =>
            ExecuteCommandFromUi(CommandIds.BrowserReload, CommandScope.Browser, "BrowserContextMenu.Blank.Reload"))
        {
            Enabled = !isBusy
        });
        menu.Items.Add(new ToolStripMenuItem(Services.UiText.Get("context.blank.openExplorer"), null, (s, e) =>
            ExecuteCommandFromUi(CommandIds.BrowserOpenExplorer, CommandScope.Browser, "BrowserContextMenu.Blank.Explorer"))
        {
            Enabled = canFileOperations && !isBusy
        });
        menu.Items.Add(new ToolStripMenuItem(Services.UiText.Get("context.item.openPowerShellHere"), null, (s, e) =>
            ExecuteCommandFromUi(CommandIds.BrowserOpenShell, CommandScope.Browser, "BrowserContextMenu.Blank.PowerShell"))
        {
            Enabled = canFileOperations && !isBusy
        });
        menu.Items.Add(new ToolStripMenuItem(Services.UiText.Get("context.item.openCommandPromptHere"), null, (s, e) =>
            ExecuteCommandFromUi(CommandIds.BrowserOpenCommandPrompt, CommandScope.Browser, "BrowserContextMenu.Blank.CommandPrompt"))
        {
            Enabled = canFileOperations && !isBusy
        });
        menu.Items.Add(new ToolStripMenuItem(Services.UiText.Get("context.blank.copyPath"), null, (_, _) => ExecuteCommandFromUi(CommandIds.BrowserCopyCurrentPath, CommandScope.Browser, "BrowserContextMenu.Blank.CopyCurrentPath"))
        {
            Enabled = canCurrentPath && !isBusy
        });
    }

    private void PopulateSendToMenu(ToolStripMenuItem sendToMenu, SelectionResult selection)
    {
        using BrowserResponseDiagnostics.OperationScope response = BrowserResponseDiagnostics.Begin(
            "browser-sendto-populate",
            "SendTo",
            BrowserResponseDiagnostics.IsEnabled ? $"selectionCount={selection.Count}" : null);
        _sendToMenuIconCache.RemoveExpiredEntries();
        SendToMenuIconCacheStatistics initialCacheStatistics = _sendToMenuIconCache.Statistics;
        string sendToPath;
        using (BrowserResponseDiagnostics.Measure("sendto-resolve-folder"))
        {
            sendToPath = Environment.GetFolderPath(Environment.SpecialFolder.SendTo);
        }
        bool sendToDirectoryExists;
        using (BrowserResponseDiagnostics.Measure("sendto-directory-exists"))
        {
            sendToDirectoryExists = Directory.Exists(sendToPath);
        }
        if (!sendToDirectoryExists)
        {
            _sendToMenuIconCache.Clear();
            response.AddTag("result", "folder-missing");
            return;
        }

        var displayedFiles = new List<string>();
        int hiddenCount = 0;
        int displayFilteredCount = 0;
        int associatedIconCount = 0;
        int bitmapCount = 0;
        int menuImageCount = 0;
        int iconFailureCount = 0;
        try
        {
            string[] files;
            using (BrowserResponseDiagnostics.Measure("sendto-enumerate"))
            {
                files = Directory.GetFiles(sendToPath);
            }
            foreach (var file in files)
            {
                FileAttributes attr;
                using (BrowserResponseDiagnostics.Measure("sendto-attributes"))
                {
                    attr = File.GetAttributes(file);
                }
                if (attr.HasFlag(FileAttributes.Hidden))
                {
                    hiddenCount++;
                    continue;
                }
                string name;
                bool displayFiltered;
                using (BrowserResponseDiagnostics.Measure("sendto-display-filter"))
                {
                    name = Path.GetFileNameWithoutExtension(file);
                    displayFiltered = name.Contains("圧縮") || name.Contains("Pack");
                }
                if (displayFiltered)
                {
                    // 標準の圧縮機能やサブメニューと混同・重複するのを防ぐため、送るメニューからは除外する
                    displayFilteredCount++;
                    continue;
                }
                displayedFiles.Add(file);
                Bitmap? iconImage = null;
                try
                {
                    iconImage = _sendToMenuIconCache.GetMenuImage(file, attr, () =>
                    {
                        Icon? assocIcon;
                        using (BrowserResponseDiagnostics.Measure("sendto-extract-associated-icon"))
                        {
                            assocIcon = Icon.ExtractAssociatedIcon(file);
                        }
                        using (assocIcon)
                        {
                            if (assocIcon is null)
                            {
                                return null;
                            }

                            associatedIconCount++;
                            Bitmap bitmap;
                            using (BrowserResponseDiagnostics.Measure("sendto-to-bitmap"))
                            {
                                bitmap = assocIcon.ToBitmap();
                            }
                            bitmapCount++;
                            return bitmap;
                        }
                    });
                    if (iconImage is not null)
                    {
                        menuImageCount++;
                    }
                }
                catch (Exception ex)
                {
                    iconFailureCount++;
                    LogService.Detail($"SendTo アイコン取得失敗 (安全に無視): {file}, {ex.Message}");
                }

                ToolStripMenuItem? menuItem = null;
                try
                {
                    using (BrowserResponseDiagnostics.Measure("sendto-menu-item-build"))
                    {
                        menuItem = CreateBrowserSendToMenuItem(name, iconImage, file, selection);
                        iconImage = null;
                        sendToMenu.DropDownItems.Add(menuItem);
                        menuItem = null;
                    }
                }
                finally
                {
                    iconImage?.Dispose();
                    menuItem?.Dispose();
                }
            }
            _sendToMenuIconCache.RetainEntriesForDisplayedFiles(displayedFiles);
            if (BrowserResponseDiagnostics.IsEnabled)
            {
                SendToMenuIconCacheStatistics finalCacheStatistics = _sendToMenuIconCache.Statistics;
                response.AddTag("entryCount", files.Length.ToString());
                response.AddTag("hiddenCount", hiddenCount.ToString());
                response.AddTag("displayFilteredCount", displayFilteredCount.ToString());
                response.AddTag("displayedCount", sendToMenu.DropDownItems.Count.ToString());
                response.AddTag("associatedIconCount", associatedIconCount.ToString());
                response.AddTag("bitmapCount", bitmapCount.ToString());
                response.AddTag("menuImageCount", menuImageCount.ToString());
                response.AddTag("iconFailureCount", iconFailureCount.ToString());
                response.AddTag("cacheHits", (finalCacheStatistics.Hits - initialCacheStatistics.Hits).ToString());
                response.AddTag("cacheMisses", (finalCacheStatistics.Misses - initialCacheStatistics.Misses).ToString());
                response.AddTag(
                    "cacheExtractionAttempts",
                    (finalCacheStatistics.ExtractionAttempts - initialCacheStatistics.ExtractionAttempts).ToString());
            }
        }
        catch (Exception ex)
        {
            response.AddTag("result", "enumeration-error");
            LogService.Error($"SendTo 列挙失敗: {ex.Message}");
            var errorItem = new ToolStripMenuItem(Services.UiText.Get("context.sendTo.enumerationFailed"));
            errorItem.Enabled = false;
            sendToMenu.DropDownItems.Add(errorItem);
        }
    }

    private ToolStripMenuItem CreateBrowserSendToMenuItem(
        string name,
        Image? icon,
        string targetExeOrShortcut,
        SelectionResult selection) =>
        new BrowserSendToMenuItem(name, icon, (_, _) => ExecuteSendTo(targetExeOrShortcut, selection));

    private void DisposeBrowserMenuResources()
    {
        if (_browserMenuResourcesDisposed)
        {
            return;
        }

        _browserMenuResourcesDisposed = true;
        if (_browserItemContextMenu != null)
        {
            _browserItemContextMenu.Close();
            ClearAndDisposeMenuItems(_browserItemContextMenu);
            _browserItemContextMenu.Dispose();
            _browserItemContextMenu = null;
        }
        if (_browserBlankContextMenu != null)
        {
            _browserBlankContextMenu.Close();
            ClearAndDisposeMenuItems(_browserBlankContextMenu);
            _browserBlankContextMenu.Dispose();
            _browserBlankContextMenu = null;
        }

        _sendToMenuIconCache.Dispose();
    }

    private sealed class BrowserSendToMenuItem : ToolStripMenuItem
    {
        private Image? _ownedImage;
        private bool _imageDisposed;

        internal BrowserSendToMenuItem(string text, Image? image, EventHandler onClick)
            : base(text, image, onClick)
        {
            _ownedImage = image;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_imageDisposed)
            {
                _imageDisposed = true;
                Image? image = _ownedImage;
                _ownedImage = null;
                if (ReferenceEquals(Image, image))
                {
                    Image = null;
                }
                image?.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    private void ExecuteSendTo(string targetExeOrShortcut, SelectionResult selection)
    {
        if (selection.Count == 0) return;
        _ = ExecuteBrowserItemContextCommand(CommandIds.BrowserSendTo, new CommandExecutionContext
        {
            Scope = CommandScope.Browser,
            Source = "Browser.ContextMenu.SendTo",
            ContextTargetPath = targetExeOrShortcut,
            SelectionSnapshot = selection
        });
    }

    private bool ExecuteBrowserItemContextCommand(string commandId, CommandExecutionContext context)
    {
        bool? overrideResult = _integrationSeam?.BrowserItemContextCommandOverride?.Invoke(commandId, context);
        return overrideResult ?? ExecuteCommandFromUi(commandId, context);
    }

    private void RequestBrowserPlaylistAdd(SelectionResult selection, bool includeSubfolders)
    {
        _ = ExecuteBrowserItemContextCommand(CommandIds.BrowserPlaylistAdd, new CommandExecutionContext
        {
            Scope = CommandScope.Browser,
            Source = includeSubfolders
                ? "Browser.ContextMenu.PlaylistAddRecursive"
                : "Browser.ContextMenu.PlaylistAddDirect",
            SelectionSnapshot = selection,
            BrowserPlaylistAdd = new BrowserPlaylistAddCommandContext(selection, includeSubfolders)
        });
    }

    private bool ApplySendTo(string? targetExeOrShortcut, SelectionResult? selection)
    {
        if (string.IsNullOrWhiteSpace(targetExeOrShortcut) || selection is not { Count: > 0 })
        {
            return false;
        }
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = targetExeOrShortcut,
                UseShellExecute = true
            };
            var sb = new System.Text.StringBuilder();
            foreach (var path in selection.FullPaths)
            {
                string escaped = (path ?? string.Empty).Replace("\"", "\\\"");
                sb.Append('"').Append(escaped).Append("\" ");
            }
            psi.Arguments = sb.ToString().TrimEnd();
            System.Diagnostics.Process.Start(psi);
            return true;
        }
        catch (Exception ex)
        {
            LogService.Error($"SendTo 実行失敗: {ex.Message}");
            ShowLocalizedStatusMessage(
                UiText.Format("mainForm.status.sendToFailed", ex.Message),
                $"送る操作に失敗しました: {ex.Message}");
            return false;
        }
    }

    private void LaunchExternalTool(ExternalToolCommandDefinition definition)
    {
        var context = ExternalToolLaunchCoordinator.BuildExecutionContext(
            _browserApplicationCoordinator.CurrentPath,
            GetSelectedItemFullPathForHeaderCopy(),
            GetSelectedItemNameForHeaderCopy(),
            _browserApplicationCoordinator.Selection.Snapshot());

        if (ExternalToolLaunchCoordinator.ShouldConfirmEmptyMarkedPaths(definition, context))
        {
            var result = ShowEmptyMarkedPathsConfirmationDialog(
                ExternalToolLaunchCoordinator.BuildEmptyMarkedPathsConfirmationMessage()
            );
            if (result != DialogResult.Yes)
            {
                ShowLocalizedStatusMessage(
                    UiText.Get("mainForm.status.externalToolLaunchCancelled"),
                    "外部ツールの起動をキャンセルしました。");
                return;
            }
        }
        _ = ExecuteCommandFromUi(CommandIds.BrowserLaunchConfiguredExternalTool, new CommandExecutionContext
        {
            Scope = CommandScope.Browser,
            Source = "Browser.ExternalToolLaunch",
            ExternalToolLaunch = new ExternalToolLaunchCommandContext(definition, context)
        });
    }

    private DialogResult ShowEmptyMarkedPathsConfirmationDialog(string message)
    {
        using (var form = new Form())
        {
            form.Text = Services.UiText.Get("context.externalTool.confirm.title");
            form.FormBorderStyle = FormBorderStyle.FixedDialog;
            form.MaximizeBox = false;
            form.MinimizeBox = false;
            form.ShowInTaskbar = false;
            form.StartPosition = FormStartPosition.CenterParent;
            form.ClientSize = new Size(420, 140);

            var label = new Label
            {
                Text = message,
                Location = new Point(15, 15),
                Size = new Size(390, 60),
                TextAlign = ContentAlignment.MiddleLeft
            };

            var btnYes = new Button
            {
                Text = Services.UiText.Get("common.yes") + "(&Y)",
                DialogResult = DialogResult.Yes,
                Location = new Point(210, 90),
                Size = new Size(90, 30)
            };

            var btnNo = new Button
            {
                Text = Services.UiText.Get("common.no") + "(&N)",
                DialogResult = DialogResult.No,
                Location = new Point(310, 90),
                Size = new Size(90, 30)
            };

            form.Controls.Add(label);
            form.Controls.Add(btnYes);
            form.Controls.Add(btnNo);

            form.AcceptButton = btnYes;
            form.CancelButton = btnNo;

            return form.ShowDialog(this);
        }
    }

    private void OpenTerminalInWorkingDirectory(string workingDirectory, ShellKind kind)
    {
        string? error = ExternalToolService.OpenTerminal(workingDirectory, kind);
        if (error != null) ShowStatusMessage(error);
    }
}
