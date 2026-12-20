using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MidFD.Commands;
using MidFD.Configuration;
using MidFD.Helpers;
using MidFD.Models;
using MidFD.Presentation;
using MidFD.Services;
using MidFD.Runtime;

namespace MidFD;

public partial class MainForm
{
    private bool LoadDirectory(string targetPath, string? focusTargetName = null, bool isHistoryNavigation = false, bool suppressRecent = false, bool recordDirectoryMoveHistory = false)
        => LoadDirectory(targetPath, focusTargetName, isHistoryNavigation, suppressRecent, BrowserLoadCoordinator.SnapshotPolicy.RebuildSnapshot, recordDirectoryMoveHistory);

    private bool LoadDirectory(
        string targetPath,
        string? focusTargetName,
        bool isHistoryNavigation,
        bool suppressRecent,
        BrowserLoadCoordinator.SnapshotPolicy snapshotPolicy,
        bool recordDirectoryMoveHistory = false)
    {
        HideBrowserFileNameToolTip();
        BrowserDirectoryNavigationExecution execution = _browserNavigationWorkflowApplicationCoordinator.ExecuteDirectoryNavigation(
            targetPath,
            focusTargetName,
            isHistoryNavigation,
            suppressRecent,
            _browserTabWorkflowApplicationCoordinator.MaxTabCount,
            BuildBrowserTabStateFromCurrentUi(),
            CreateDirectoryLoadOptions() with { SnapshotPolicy = snapshotPolicy },
            _browserApplicationCoordinator.ColumnCount,
            CaptureBrowserRefreshShellState(),
            recordDirectoryMoveHistory);
        if (!execution.Succeeded || execution.Load is not { Succeeded: true, Result: not null })
        {
            if (execution.Error != null)
            {
                NotifyDirectoryLoadFailure(execution.Error);
            }
            return false;
        }

        PrepareDerivedBrowserTabPresentation(execution.DerivedTabIndex);
        ApplyDirectoryLoadUi(
            execution.Load.Value,
            CreateDerivedBrowserTabSelectionCallback(execution.DerivedTabIndex));
        ApplyDirectoryPostLoadEffects(execution.PostLoadEffects);
        return true;
    }

    private bool ExecuteConfirmedUserDirectoryNavigation(
        string targetPath,
        string? focusTargetName = null,
        bool isHistoryNavigation = false,
        bool suppressRecent = false,
        bool recordDirectoryMoveHistory = false,
        bool clearPreview = false)
    {
        return ExecuteCommandFromUi(CommandIds.BrowserNavigateToPath, new CommandExecutionContext
        {
            Scope = CommandScope.Browser,
            Source = "Browser.DirectoryNavigation",
            BrowserDirectoryNavigation = new BrowserDirectoryNavigationCommandContext(
                targetPath,
                focusTargetName,
                isHistoryNavigation,
                suppressRecent,
                recordDirectoryMoveHistory,
                clearPreview)
        });
    }

    private bool ShowBrowserDerivedTabNavigationConfirmation()
    {
        using var dialog = new Form
        {
            Text = UiText.Get("browser.navigation.derivedTab.confirm.title"),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowIcon = false,
            ShowInTaskbar = false,
            ControlBox = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = Padding.Empty,
            Font = SystemFonts.MessageBoxFont
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 2,
            Padding = new Padding(16)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var icon = new PictureBox
        {
            Image = SystemIcons.Question.ToBitmap(),
            SizeMode = PictureBoxSizeMode.AutoSize,
            Margin = new Padding(0, 2, 12, 0)
        };
        layout.Controls.Add(icon, 0, 0);
        layout.SetRowSpan(icon, 2);

        var messageLabel = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(360, 0),
            Text = UiText.Get("browser.navigation.derivedTab.confirm.message"),
            Margin = new Padding(0, 0, 0, 16)
        };
        layout.Controls.Add(messageLabel, 1, 0);

        var yesButton = new Button
        {
            AutoSize = true,
            MinimumSize = new Size(86, 28),
            Text = UiText.Get("common.yes") + "(&Y)",
            DialogResult = DialogResult.Yes
        };
        var noButton = new Button
        {
            AutoSize = true,
            MinimumSize = new Size(86, 28),
            Text = UiText.Get("common.no") + "(&N)",
            DialogResult = DialogResult.No
        };

        var buttonPanel = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Margin = Padding.Empty
        };
        buttonPanel.Controls.Add(noButton);
        buttonPanel.Controls.Add(yesButton);
        layout.Controls.Add(buttonPanel, 1, 1);

        dialog.AcceptButton = yesButton;
        dialog.CancelButton = noButton;
        dialog.Controls.Add(layout);
        dialog.ActiveControl = yesButton;
        return dialog.ShowDialog(this) == DialogResult.Yes;
    }

    private void PrepareDerivedBrowserTabPresentation(int? derivedTabIndex)
    {
        if (derivedTabIndex.HasValue)
        {
            RefreshBrowserTabHeaders();
            ShowLocalizedStatusMessage(
                UiText.Get("browser.navigation.derivedTab.created"),
                "固定タブから派生タブを作成しました。");
        }
    }

    private Action? CreateDerivedBrowserTabSelectionCallback(int? derivedTabIndex)
    {
        return derivedTabIndex is { } index
            ? () => ApplyVisibleBrowserTabSelection(index)
            : null;
    }

    private BrowserRefreshShellState CaptureBrowserRefreshShellState() =>
        new(
            _featureGate.IsEnabled(FeatureId.FileSystemWatcherAutoRefresh),
            _isExitConfirmationPending || _isClosingFromEscExitPath,
            IsDisposed || Disposing,
            _directoryCountAuditTimer.Enabled,
            _currentDirectoryWatcher?.NotifyFilter);

    private void ApplyDirectoryPostLoadEffects(BrowserDirectoryPostLoadEffects effects)
    {
        ApplyWatcherUpdate(effects.Watcher);
        ApplyDirectoryCountAuditLifecycle(effects.Audit);
    }

    private void ApplyDirectoryCountAuditLifecycle(BrowserCountAuditLifecyclePlan lifecycle)
    {
        if (lifecycle.StopTimer)
        {
            StopDirectoryCountAudit(dispose: false);
            return;
        }
        if (lifecycle.StartTimer)
        {
            _directoryCountAuditTimer.Interval = lifecycle.IntervalMilliseconds;
            _directoryCountAuditTimer.Start();
        }
    }

    private BrowserDirectoryLoadOptions CreateDirectoryLoadOptions(
        string? currentItemFullName = null,
        TabFilterLockState? filterLock = null,
        int? itemsPerPage = null,
        string? filterPattern = null,
        bool? filterUseRegex = null,
        SortKind? sortKind = null,
        bool? sortAscending = null)
    {
        string? currentFullNameValue = currentItemFullName;
        if (currentFullNameValue == null)
        {
            ListViewItem? currentItem = GetCurrentBrowserItem();
            currentFullNameValue = currentItem == null ? null : GetItemFullName(currentItem);
        }
        return new BrowserDirectoryLoadOptions(
            currentFullNameValue,
            _settingsCoordinator.Value.Appearance?.ShowHiddenFiles ?? false,
            filterLock ?? GetActiveTabFilterLock(),
            _settingsCoordinator.Value.Appearance?.DateFormat,
            _settingsCoordinator.Value.Appearance?.SizeFormat,
            _settingsCoordinator.Value.Appearance?.ShowDirectoryMarker ?? true,
            itemsPerPage ?? GetBrowserItemsPerPage(),
            BrowserLoadCoordinator.SnapshotPolicy.RebuildSnapshot,
            filterPattern,
            filterUseRegex,
            sortKind,
            sortAscending,
            CreateBrowserLayoutProjectionInput());
    }

    private BrowserLayoutProjectionInput CreateBrowserLayoutProjectionInput() =>
        new(
            browserPanel.Width,
            browserPanel.Height,
            HeaderLayoutHelper.GetMeasuredLineHeight(browserPanel.Font, 4),
            GetBrowserFileDisplayMode(),
            BrowserLayoutProjection.GetLeadingPresentationSlotCount(
                TabFilterLockService.IsActive(
                    _browserApplicationCoordinator.FilterPattern,
                    GetActiveTabFilterLock())));

    private void PopulateListView(IReadOnlyList<BrowserItemData> items)
    {
        fileListView.Items.Clear();
        if (items.Count > 0)
        {
            fileListView.Items.AddRange(items.Select(item =>
            {
                ListViewItem listViewItem = FileSystemItemFactory.CreateItem(item);
                if (!item.IsParent && item.FullPath != null)
                {
                    ApplyMarkColor(listViewItem, item.FullPath);
                }
                return listViewItem;
            }).ToArray());
        }
    }
    private void ApplyDirectoryLoadUi(
        BrowserLoadCoordinator.DirectoryLoadResult result,
        BrowserDirectoryApplicationTransition transition,
        Action? applyFinalPresentation = null)
    {
        if (transition.DirectoryChanged || !result.ReusedSnapshot || !_browserApplicationCoordinator.IncrementalSearch.IsActive)
        {
            ClearBrowserIncrementalSearch();
        }
        fileListView.BeginUpdate();
        try
        {
            DismissTransientContextMenus();
            foreach (string statusMessage in result.StatusMessages)
            {
                ShowBrowserDirectoryStatusMessage(statusMessage);
            }
            _browserMarkInteractionController.ClearPendingPromotionCandidate();
            if (transition.DirectoryChanged)
            {
                InvalidateRecentMultiMarkIntent();
                if (!TryCarryMarkSummaryAcrossDirectoryChange(result.PreviousPath))
                {
                    InvalidateMarkSummaryCache();
                }
            }
            SyncBreadcrumbPathPresentation();
            var listApplyStopwatch = Stopwatch.StartNew();
            _browserRefreshWorkflowApplicationCoordinator.SetApplyingDirectoryList(true);
            try
            {
                PopulateListView(result.Items);
                listApplyStopwatch.Stop();
                var selectionRestoreStopwatch = Stopwatch.StartNew();
                int pageLocalIndex = result.LastIndex - result.PageStartIndex;
                RestoreSelectionState(result.FocusTargetName, pageLocalIndex, result.IsReload);
                selectionRestoreStopwatch.Stop();
                LogService.Info(
                    $"[DirectoryLoadTiming] path='{result.NewPath}' itemCount={result.Items.Count} " +
                    $"enumerationSortMs={result.EnumerationAndSortMilliseconds} itemBuildMs={result.ItemBuildMilliseconds} generatedItemCount={result.GeneratedItemCount} totalItemCount={result.TotalItemCount} pageStartIndex={result.PageStartIndex} reusedSnapshot={result.ReusedSnapshot} " +
                    $"listApplyMs={listApplyStopwatch.ElapsedMilliseconds} selectionRestoreMs={selectionRestoreStopwatch.ElapsedMilliseconds}");
            }
            finally
            {
                _browserRefreshWorkflowApplicationCoordinator.SetApplyingDirectoryList(false);
            }
            if (transition.ShouldApplySelection && fileListView.SelectedIndices.Count > 0)
            {
                ApplyBrowserSelectionChanged(scheduleInfoUpdate: false);
            }
            if (transition.ShouldApplyActiveTabPresentation)
            {
                ApplyActiveBrowserTabPresentation(synchronizeSelection: false);
            }
            applyFinalPresentation?.Invoke();
            UpdateMenuStripState();
            UpdateInfoPanel();
            if (transition.ShouldInvalidateBrowserPanel)
            {
                browserPanel.Invalidate();
            }
            NotifyQuickAccessPersistenceResult(transition);
            ApplyUncServerRootPresentationAndSchedule(result, transition);
        }
        finally
        {
            fileListView.EndUpdate();
        }
    }

    private void ApplyDirectoryLoadUi(
        BrowserDirectoryLoadApplicationResult load,
        Action? applyFinalPresentation = null)
    {
        if (load.Result is not { } result)
        {
            return;
        }

        ApplyDirectoryLoadUi(result, load.Transition, applyFinalPresentation);
    }

    private void ApplyDirectoryLoadUiForCommandResult(
        BrowserDirectoryLoadApplicationResult load,
        Action? applyFinalPresentation = null,
        Action<bool>? applySelectionChanged = null)
    {
        if (load.Result is not { } result)
        {
            return;
        }

        BrowserDirectoryApplicationTransition transition = load.Transition;
        if (transition.DirectoryChanged || !result.ReusedSnapshot || !_browserApplicationCoordinator.IncrementalSearch.IsActive)
        {
            ClearBrowserIncrementalSearch();
        }
        fileListView.BeginUpdate();
        try
        {
            DismissTransientContextMenus();
            foreach (string statusMessage in result.StatusMessages)
            {
                ShowBrowserDirectoryStatusMessage(statusMessage);
            }
            _browserMarkInteractionController.ClearPendingPromotionCandidate();
            if (transition.DirectoryChanged)
            {
                InvalidateRecentMultiMarkIntent();
                if (!TryCarryMarkSummaryAcrossDirectoryChange(result.PreviousPath))
                {
                    InvalidateMarkSummaryCache();
                }
            }
            SyncBreadcrumbPathPresentation();
            var listApplyStopwatch = Stopwatch.StartNew();
            _browserRefreshWorkflowApplicationCoordinator.SetApplyingDirectoryList(true);
            try
            {
                PopulateListView(result.Items);
                listApplyStopwatch.Stop();
                var selectionRestoreStopwatch = Stopwatch.StartNew();
                int pageLocalIndex = result.LastIndex - result.PageStartIndex;
                RestoreSelectionState(result.FocusTargetName, pageLocalIndex, result.IsReload);
                selectionRestoreStopwatch.Stop();
                LogService.Info(
                    $"[DirectoryLoadTiming] path='{result.NewPath}' itemCount={result.Items.Count} " +
                    $"enumerationSortMs={result.EnumerationAndSortMilliseconds} itemBuildMs={result.ItemBuildMilliseconds} generatedItemCount={result.GeneratedItemCount} totalItemCount={result.TotalItemCount} pageStartIndex={result.PageStartIndex} reusedSnapshot={result.ReusedSnapshot} " +
                    $"listApplyMs={listApplyStopwatch.ElapsedMilliseconds} selectionRestoreMs={selectionRestoreStopwatch.ElapsedMilliseconds}");
            }
            finally
            {
                _browserRefreshWorkflowApplicationCoordinator.SetApplyingDirectoryList(false);
            }
            if (transition.ShouldApplySelection && fileListView.SelectedIndices.Count > 0)
            {
                (applySelectionChanged ?? ApplyBrowserSelectionChangedForCommandResult)(false);
            }
            if (transition.ShouldApplyActiveTabPresentation)
            {
                ApplyActiveBrowserTabPresentation(synchronizeSelection: false);
            }
            applyFinalPresentation?.Invoke();
            UpdateMenuStripState();
            UpdateInfoPanel();
            if (transition.ShouldInvalidateBrowserPanel)
            {
                browserPanel.Invalidate();
            }
            NotifyQuickAccessPersistenceResult(transition);
            ApplyUncServerRootPresentationAndSchedule(result, transition);
        }
        finally
        {
            fileListView.EndUpdate();
        }
    }

    private void ApplyUncServerRootPresentationAndSchedule(
        BrowserLoadCoordinator.DirectoryLoadResult result,
        BrowserDirectoryApplicationTransition transition)
    {
        if (result.IsUncServerRoot)
        {
            switch (result.ServerShareListingPhase)
            {
                case UncServerShareListingPhase.Loading:
                    ShowLocalizedStatusMessage(
                        UiText.Format("browser.navigation.uncSharesLoading", result.NewPath),
                        $"共有フォルダ一覧を取得中: {result.NewPath}");
                    break;
                case UncServerShareListingPhase.Failed when !string.IsNullOrWhiteSpace(result.ServerShareErrorMessage):
                    ShowBrowserDirectoryShareError(result.ServerShareErrorMessage);
                    break;
                case UncServerShareListingPhase.Failed:
                    ShowLocalizedStatusMessage(
                        UiText.Format("browser.navigation.uncSharesUnavailable", result.NewPath),
                        $"共有フォルダ一覧を取得できませんでした: {result.NewPath}");
                    break;
                case UncServerShareListingPhase.Loaded:
                    ShowLocalizedStatusMessage(
                        UiText.Format("browser.navigation.uncSharesLoaded", result.TotalItemCount, result.NewPath),
                        $"共有フォルダ {result.TotalItemCount} 件: {result.NewPath}");
                    break;
            }
        }

        if (transition.PendingServerShareEnumeration is { } pendingRequest)
        {
            _browserApplicationCoordinator.StartServerShareEnumeration(
                pendingRequest,
                this);
        }
    }

    void IBrowserServerShareEnumerationUiPort.OnServerShareEnumerationCompleted(
        UncServerShareEnumerationCompletion completion)
    {
        if (IsDisposed || Disposing || !IsHandleCreated)
        {
            return;
        }

        try
        {
            BeginInvoke(() => ApplyServerShareEnumerationCompletion(completion));
        }
        catch
        {
            // Form disposed during shutdown
        }
    }

    private void ApplyServerShareEnumerationCompletion(UncServerShareEnumerationCompletion completion)
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        if (_browserApplicationCoordinator.TryCompleteServerShareEnumeration(
            completion,
            CreateDirectoryLoadOptions(),
            _browserApplicationCoordinator.ColumnCount,
            out BrowserDirectoryLoadApplicationResult? completedLoad) &&
            completedLoad is { } load)
        {
            ApplyDirectoryLoadUi(load);
        }
    }

    private void ShowBrowserDirectoryStatusMessage(string sourceMessage)
    {
        const string filterErrorPrefix = "Filter Error: ";
        if (sourceMessage.StartsWith(filterErrorPrefix, StringComparison.Ordinal))
        {
            string detail = sourceMessage[filterErrorPrefix.Length..];
            ShowLocalizedStatusMessage(
                UiText.Format("browser.navigation.filterError", detail),
                sourceMessage);
            return;
        }

        if (sourceMessage == "サーバールートでは名前フィルタ条件のみ適用します。")
        {
            ShowLocalizedStatusMessage(
                UiText.Get("browser.navigation.serverRootNameFilterOnly"),
                sourceMessage);
            return;
        }

        ShowStatusMessage(sourceMessage);
    }

    private void ShowBrowserDirectoryShareError(string message)
    {
        string template = UiText.Get("browser.directory.shareEnumerationFailed");
        int placeholderIndex = template.IndexOf("{0}", StringComparison.Ordinal);
        if (placeholderIndex >= 0)
        {
            string prefix = template[..placeholderIndex];
            if (message.StartsWith(prefix, StringComparison.Ordinal))
            {
                string detail = message[prefix.Length..];
                ShowLocalizedStatusMessage(
                    UiText.Format("browser.directory.shareEnumerationFailed", detail),
                    $"共有フォルダ一覧を取得できませんでした: {detail}");
                return;
            }
        }

        ShowStatusMessage(message);
    }

    private void NotifyQuickAccessPersistenceResult(BrowserDirectoryApplicationTransition transition)
    {
        if (transition.QuickAccessPersistenceSucceeded == false)
        {
            ShowLocalizedStatusMessage(
                UiText.Get("browser.navigation.quickAccessHistorySaveFailed"),
                "フォルダ移動は完了しましたが、QuickAccess履歴を保存できませんでした。");
        }
    }

    private void ApplyPreparedBrowserTabSwitchDirectoryLoad(
        BrowserDirectoryLoadApplicationResult load,
        Action? applyFinalPresentation = null)
    {
        ApplyDirectoryLoadUi(load, applyFinalPresentation);
    }

    private void ApplyPreparedBrowserTabSwitchDirectoryLoadForCommandResult(
        BrowserDirectoryLoadApplicationResult load,
        Action? applyFinalPresentation = null)
    {
        ApplyDirectoryLoadUiForCommandResult(load, applyFinalPresentation);
    }

    private int GetBrowserPageLocalCursorIndex()
    {
        if (fileListView.Items.Count == 0)
        {
            return -1;
        }
        return BrowserPageIndex.ToLocal(_browserApplicationCoordinator.CursorIndex, _browserApplicationCoordinator.PageStartIndex, fileListView.Items.Count);
    }

    private void RematerializeBrowserPageIfCapacityChanged()
    {
        if (_viewerApplicationCoordinator.Mode != ViewerApplicationMode.Browser || _browserRefreshWorkflowApplicationCoordinator.IsApplyingDirectoryList || IsCurrentDirectoryBusy())
        {
            return;
        }
        int itemsPerPage = GetBrowserItemsPerPage();
        if (itemsPerPage <= 0 || itemsPerPage == _browserApplicationCoordinator.ItemsPerPage || string.IsNullOrWhiteSpace(_browserApplicationCoordinator.CurrentPath))
        {
            return;
        }
        LoadDirectory(
            _browserApplicationCoordinator.CurrentPath,
            focusTargetName: null,
            isHistoryNavigation: false,
            suppressRecent: false,
            snapshotPolicy: BrowserLoadCoordinator.SnapshotPolicy.ReuseSnapshot);
    }

    private void SetBrowserGlobalCursorIndex(int globalIndex)
    {
        _ = ExecuteBrowserCursorMoveCommand(globalIndex, "Browser.CursorMove");
    }

    private bool ApplyCursorNavigationEffect(BrowserCursorNavigationExecution cursorNavigation)
    {
        if (!IsCursorNavigationEffectCurrent(cursorNavigation))
        {
            return false;
        }
        if (cursorNavigation.Load is { Succeeded: false, Error: { } cursorLoadError })
        {
            NotifyDirectoryLoadFailure(cursorLoadError);
            return false;
        }
        if (!cursorNavigation.Cursor.Applied)
        {
            return false;
        }
        bool cursorSelectionPathChanged;
        if (cursorNavigation.Load is { Succeeded: true } cursorLoad)
        {
            ApplyDirectoryLoadUiForCommandResult(cursorLoad, applySelectionChanged: _ => { });
            cursorSelectionPathChanged = SyncBrowserSelectionForCommandResult();
            ApplyDirectoryPostLoadEffects(cursorNavigation.PostLoadEffects);
        }
        else if (cursorNavigation.Load == null)
        {
            cursorSelectionPathChanged = SyncBrowserSelectionForCommandResult();
        }
        else
        {
            return false;
        }
        if (!IsCursorNavigationEffectCurrent(cursorNavigation))
        {
            return false;
        }
        if (cursorSelectionPathChanged)
        {
            RequestPreviewRefresh();
        }
        ListViewItem? cursorItem = GetCurrentBrowserItem();
        string? focusTargetName = cursorItem == null ? null : GetItemFullName(cursorItem);
        if (cursorNavigation.TargetTabId is Guid cursorTargetTabId)
        {
            _browserTabWorkflowApplicationCoordinator.UpdateActiveTabCursorFocusForCurrentGeneration(
                cursorTargetTabId,
                cursorNavigation.TargetDirectoryNavigationGeneration,
                cursorNavigation.TargetDirectoryContentGeneration,
                cursorNavigation.Cursor.CurrentIndex,
                focusTargetName);
        }
        return true;
    }

    private bool ApplyIncrementalSearchEffect(BrowserIncrementalSearchExecution execution)
    {
        if (execution.CursorNavigation is { } cursorNavigation &&
            !ApplyCursorNavigationEffect(cursorNavigation))
        {
            return false;
        }

        if (execution.IsActive)
        {
            ShowIncrementalSearchStatus(execution);
        }
        else
        {
            ClearIncrementalSearchStatus();
        }

        return true;
    }

    private void ShowIncrementalSearchStatus(BrowserIncrementalSearchExecution execution)
    {
        string text = BrowserIncrementalSearchBorderPresentation.FormatIndicatorText(execution);
        if (execution.Mode == BrowserIncrementalSearchMode.AtSign &&
            !string.IsNullOrEmpty(execution.Buffer) &&
            execution.TimeoutMilliseconds is > 0)
        {
            long lastInputTick = _browserApplicationCoordinator.IncrementalSearch.LastInputTick;
            long deadlineTick = unchecked(lastInputTick + BrowserIncrementalSearchSession.AtSignTimeoutMilliseconds);
            SetIncrementalSearchIndicatorText(text);
            _notificationService.ScheduleSearchDisplayExpiry(deadlineTick, ClearIncrementalSearchStatus);
            return;
        }

        SetIncrementalSearchIndicatorText(text);
        _notificationService.CancelSearchDisplayExpiry();
    }

    private void ClearIncrementalSearchStatus()
    {
        _notificationService.CancelSearchDisplayExpiry();
        RefreshBrowserShiftRoutePriorityIndicator();
    }

    private void RefreshBrowserShiftRoutePriorityIndicator()
    {
        if (!_browserApplicationCoordinator.IsShiftIncrementalSearchModeEnabled)
        {
            SetIncrementalSearchIndicatorText(null);
            return;
        }

        SetIncrementalSearchIndicatorText(
            UiText.Get(_browserApplicationCoordinator.IsShiftSearchPriority
                ? "browser.incrementalSearch.shiftRoutePriority.search"
                : "browser.incrementalSearch.shiftRoutePriority.command"));
    }

    private void ClearBrowserIncrementalSearch()
    {
        _browserApplicationCoordinator.IncrementalSearch.Reset();
        ClearIncrementalSearchStatus();
    }

    private void ClearBrowserShiftIncrementalSearch()
    {
        if (_browserApplicationCoordinator.IncrementalSearch.Mode == BrowserIncrementalSearchMode.ShiftHold)
        {
            ClearBrowserIncrementalSearch();
        }
    }

    private bool NotifyDirectoryLoadFailure(Exception ex)
    {
        ShowLocalizedStatusMessage(
            UiText.Format("browser.navigation.loadFailed", ex.Message),
            $"読み込み失敗: {ex.Message}");
        return false;
    }
    private bool ApplyReloadExecution(BrowserReloadExecution execution, string reason)
    {
        switch (execution.Kind)
        {
            case BrowserReloadExecutionKind.Loaded when execution.DirectoryLoad is { Succeeded: true } load:
                if (!string.IsNullOrWhiteSpace(execution.FallbackReason))
                {
                    LogService.Info($"[DirectoryRefresh] Fallback applied. path={execution.Path}, reason={execution.FallbackReason}");
                    string sourceMessage = $"現在のフォルダが見つからないため、{execution.FallbackReason}フォルダへ移動しました。";
                    ShowLocalizedStatusMessage(
                        UiText.Format("browser.navigation.reloadFallbackApplied", LocalizeNavigationFallbackReason(execution.FallbackReason)),
                        sourceMessage);
                }
                ApplyDirectoryLoadUi(load);
                ApplyDirectoryPostLoadEffects(execution.PostLoadEffects);
                if (string.IsNullOrWhiteSpace(execution.FallbackReason))
                {
                    ShowBrowserReloadStatus(reason);
                }
                return true;
            case BrowserReloadExecutionKind.RetryScheduled:
                ScheduleReloadRetry(execution.Path, execution.DelayMilliseconds, reason);
                return false;
            case BrowserReloadExecutionKind.NoCurrentPath:
                ShowLocalizedStatusMessage(
                    UiText.Get("browser.navigation.reloadNoCurrentPath"),
                    "現在ディレクトリが未確定のため再読込できません。");
                return false;
            case BrowserReloadExecutionKind.Blocked:
                return false;
            case BrowserReloadExecutionKind.Missing:
                ApplyWatcherUpdate(execution.Watcher);
                ShowLocalizedStatusMessage(
                    UiText.Get("browser.navigation.currentDirectoryMissing"),
                    "現在ディレクトリが見つかりません。");
                return false;
            case BrowserReloadExecutionKind.Stale:
                return false;
            default:
                NotifyDirectoryLoadFailure(
                    execution.Error ?? new IOException("Directory reload failed."));
                return false;
        }
    }

    private static string LocalizeNavigationFallbackReason(string? reason) => reason switch
    {
        "親" => UiText.Get("browser.navigation.fallbackReason.parent"),
        "ルート" => UiText.Get("browser.navigation.fallbackReason.root"),
        "ユーザープロファイル" => UiText.Get("browser.navigation.fallbackReason.userProfile"),
        "アプリケーション" => UiText.Get("browser.navigation.fallbackReason.application"),
        _ => reason ?? string.Empty
    };

    private void ShowBrowserReloadStatus(string sourceMessage)
    {
        string? key = sourceMessage switch
        {
            "現在ディレクトリを再読込しました。" => "browser.navigation.reloadCompleted",
            "フィルタ条件を適用して再読込しました。" => "browser.navigation.reloadAfterFilterApplied",
            _ => null
        };
        if (key == null)
        {
            ShowStatusMessage(sourceMessage);
            return;
        }
        ShowLocalizedStatusMessage(UiText.Get(key), sourceMessage);
    }

    private static string LocalizeExternalChangeReason(string reason)
    {
        if (reason.StartsWith("Bulk(", StringComparison.Ordinal)
            && reason.EndsWith(")", StringComparison.Ordinal)
            && int.TryParse(reason.AsSpan(5, reason.Length - 6), out int eventCount))
        {
            return UiText.Format("browser.navigation.externalChangeReason.bulk", eventCount);
        }

        return string.Join(", ", reason.Split('+').Select(static value => value switch
        {
            "Changed" => UiText.Get("browser.navigation.externalChangeReason.changed"),
            "Created" => UiText.Get("browser.navigation.externalChangeReason.created"),
            "Deleted" => UiText.Get("browser.navigation.externalChangeReason.deleted"),
            "Renamed" => UiText.Get("browser.navigation.externalChangeReason.renamed"),
            "Error" => UiText.Get("browser.navigation.externalChangeReason.error"),
            _ => value
        }));
    }

    private void ScheduleReloadRetry(string expectedPath, int delayMilliseconds, string reason)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delayMilliseconds).ConfigureAwait(false);
                if (IsDisposed || !IsHandleCreated)
                {
                    _browserRefreshWorkflowApplicationCoordinator.CancelReloadRetry();
                    return;
                }

                BeginInvoke(new Action(() =>
                {
                    BrowserReloadExecution execution = _browserRefreshWorkflowApplicationCoordinator.ExecuteReloadRetry(
                        expectedPath,
                        CreateDirectoryLoadOptions(),
                        _browserApplicationCoordinator.ColumnCount,
                        CaptureBrowserRefreshShellState());
                    ApplyReloadExecution(execution, reason);
                }));
            }
            catch (ObjectDisposedException)
            {
                _browserRefreshWorkflowApplicationCoordinator.CancelReloadRetry();
            }
        });
    }
    private bool ApplyManualRefreshExecutionForCommandResult(
        BrowserManualRefreshExecution execution,
        string statusMessage)
    {
        if (!execution.Decision.ShouldRun)
        {
            if (execution.Decision.Kind == BrowserManualRefreshDecisionKind.Busy)
            {
                ShowLocalizedStatusMessage(
                    UiText.Get("browser.navigation.reloadBusy"),
                    "処理中のため再読込できません。");
                return true;
            }
            return false;
        }

        if (execution.Reload.DirectoryLoad is { Succeeded: true } load)
        {
            ApplyDirectoryLoadUiForCommandResult(load);
            ApplyDirectoryPostLoadEffects(execution.PostLoadEffects);
            ShowBrowserReloadStatus(statusMessage);
            return true;
        }

        return ApplyReloadExecutionForCommandResult(execution.Reload, statusMessage);
    }

    private bool ApplyReloadExecutionForCommandResult(
        BrowserReloadExecution execution,
        string reason)
    {
        switch (execution.Kind)
        {
            case BrowserReloadExecutionKind.Loaded when execution.DirectoryLoad is { Succeeded: true } load:
                if (!string.IsNullOrWhiteSpace(execution.FallbackReason))
                {
                    LogService.Info($"[DirectoryRefresh] Fallback applied. path={execution.Path}, reason={execution.FallbackReason}");
                    string sourceMessage = $"現在のフォルダが見つからないため、{execution.FallbackReason}フォルダへ移動しました。";
                    ShowLocalizedStatusMessage(
                        UiText.Format("browser.navigation.reloadFallbackApplied", LocalizeNavigationFallbackReason(execution.FallbackReason)),
                        sourceMessage);
                }
                ApplyDirectoryLoadUiForCommandResult(load);
                ApplyDirectoryPostLoadEffects(execution.PostLoadEffects);
                if (string.IsNullOrWhiteSpace(execution.FallbackReason))
                {
                    ShowBrowserReloadStatus(reason);
                }
                return true;
            case BrowserReloadExecutionKind.RetryScheduled:
                ScheduleReloadRetry(execution.Path, execution.DelayMilliseconds, reason);
                return false;
            case BrowserReloadExecutionKind.NoCurrentPath:
                ShowLocalizedStatusMessage(
                    UiText.Get("browser.navigation.reloadNoCurrentPath"),
                    "現在ディレクトリが未確定のため再読込できません。");
                return false;
            case BrowserReloadExecutionKind.Blocked:
                return false;
            case BrowserReloadExecutionKind.Missing:
                ApplyWatcherUpdate(execution.Watcher);
                ShowLocalizedStatusMessage(
                    UiText.Get("browser.navigation.currentDirectoryMissing"),
                    "現在ディレクトリが見つかりません。");
                return false;
            case BrowserReloadExecutionKind.Stale:
                return false;
            default:
                NotifyDirectoryLoadFailure(
                    execution.Error ?? new IOException("Directory reload failed."));
                return false;
        }
    }

    private void QueueCurrentDirectoryRefresh(string watchedDirectoryPath, long watcherGeneration, string reason, Exception? exception = null)
    {
        if (IsDisposed || Disposing || _isExitConfirmationPending || _isClosingFromEscExitPath)
        {
            return;
        }
        if (InvokeRequired)
        {
            try
            {
                BeginInvoke(new Action(() => QueueCurrentDirectoryRefresh(watchedDirectoryPath, watcherGeneration, reason, exception)));
            }
            catch (ObjectDisposedException)
            {
            }
            catch (InvalidOperationException)
            {
            }
            return;
        }
        BrowserRefreshQueueExecution execution = _browserRefreshWorkflowApplicationCoordinator.QueueExternalChangeAndProcessIfNeeded(
            watchedDirectoryPath,
            watcherGeneration,
            reason,
            exception,
            BrowserRefreshConstants.CurrentDirectoryRefreshDebounceMilliseconds,
            _viewerApplicationCoordinator.Mode == ViewerApplicationMode.Browser,
            IsCurrentDirectoryBusy(),
            _isExitConfirmationPending || _isClosingFromEscExitPath,
            IsDisposed || Disposing,
            CreateDirectoryLoadOptions(),
            _browserApplicationCoordinator.ColumnCount,
            CaptureBrowserRefreshShellState());
        BrowserRefreshQueueTransition queueTransition = execution.Queue;
        _directoryCountAuditTimer.Interval = queueTransition.AuditIntervalMilliseconds;
        if (queueTransition.RestartQuietTimer)
        {
            _directoryRefreshDebounceTimer.Interval = queueTransition.QuietWindowMilliseconds;
            _directoryRefreshDebounceTimer.Stop();
            _directoryRefreshDebounceTimer.Start();
        }
        if (execution.Processed is { } processed)
        {
            ApplyPendingRefreshExecution(processed, "BulkThreshold");
        }
        if (queueTransition.ShowPassiveRefreshHint)
        {
            ShowLocalizedStatusMessage(
                UiText.Get("browser.navigation.externalChangesFrequentHint"),
                "外部変更あり［高頻度フォルダ］ Ctrl+Rで更新できます。");
        }
    }
    private void TryProcessPendingCurrentDirectoryRefresh(string source)
    {
        BrowserRefreshProcessExecution execution = _browserRefreshWorkflowApplicationCoordinator.ExecutePendingRefreshProcessing(
            _viewerApplicationCoordinator.Mode == ViewerApplicationMode.Browser,
            IsCurrentDirectoryBusy(),
            _isExitConfirmationPending || _isClosingFromEscExitPath,
            IsDisposed || Disposing,
            CreateDirectoryLoadOptions(),
            _browserApplicationCoordinator.ColumnCount,
            CaptureBrowserRefreshShellState());
        ApplyPendingRefreshExecution(execution, source);
    }

    private void ApplyPendingRefreshExecution(BrowserRefreshProcessExecution execution, string source)
    {
        if (!execution.Started)
        {
            return;
        }
        string currentPath = _browserApplicationCoordinator.CurrentPath;
        if (!execution.Started)
        {
            return;
        }
        NavigationRefreshBatch batch = execution.Batch;
        string statusBefore = statusLabel?.Text ?? "<null>";
        string reason = execution.Reason;
        string statusMessage = UiText.Format(
            "browser.navigation.externalChangesApplied",
            LocalizeExternalChangeReason(reason));
        string sourceStatusMessage = $"外部変更を反映しました: {reason}";
        string result = execution.Completion.ReloadSucceeded ? "Success" : "Error";
        string exceptionType = batch.ExceptionType ?? "-";
        string exceptionMessage = batch.ExceptionMessage ?? "-";
        try
        {
            if (execution.Reload.DirectoryLoad is { Succeeded: true } load)
            {
                ApplyDirectoryLoadUi(load);
                ApplyDirectoryPostLoadEffects(execution.PostLoadEffects);
                ShowLocalizedStatusMessage(statusMessage, sourceStatusMessage);
            }
            else if (execution.Reload.Error != null)
            {
                NotifyDirectoryLoadFailure(execution.Reload.Error);
            }
        }
        catch (Exception ex)
        {
            result = "Error";
            exceptionType = ex.GetType().Name;
            exceptionMessage = ex.Message;
            LogService.Warn(
                $"[ExternalChangeReload] source={source} path='{currentPath}' reason='{reason}' result=Error " +
                $"exceptionType='{exceptionType}' message='{exceptionMessage}'");
            throw;
        }
        finally
        {
            string statusAfter = statusLabel?.Text ?? "<null>";
            LogService.Info(
                $"[StatusUpdate] source='ExternalChangeReload' before='{statusBefore}' after='{statusAfter}'");
            LogService.Info(
                $"[ExternalChangeReload] source={source} path='{currentPath}' reason='{reason}' result={result} " +
                $"exceptionType='{exceptionType}' message='{exceptionMessage}' elapsedMs={execution.ElapsedMilliseconds} " +
                $"itemEvents={batch.EventCount} watcherGeneration={batch.WatcherGeneration} followUpPending={_browserRefreshWorkflowApplicationCoordinator.IsPending}");
            if (execution.Completion.HasFollowUpPending)
            {
                _directoryRefreshDebounceTimer.Interval = execution.Completion.QuietWindowMilliseconds;
                _directoryRefreshDebounceTimer.Start();
            }
        }
    }
    private void ClearPendingCurrentDirectoryRefresh()
    {
        _browserRefreshWorkflowApplicationCoordinator.ClearPendingRefresh();
        _directoryRefreshDebounceTimer.Stop();
    }

    private void RearmCurrentDirectoryWatcherAfterInternalMutation(string currentPath)
    {
        DisposeCurrentDirectoryWatcher();
        ClearPendingCurrentDirectoryRefresh();
        UpdateCurrentDirectoryWatcher(currentPath, "InternalMutation");
    }

    private void StopDirectoryCountAudit(bool dispose)
    {
        _directoryCountAuditTimer.Stop();
        _browserRefreshWorkflowApplicationCoordinator.CancelCountAudit();
        if (dispose)
        {
            _directoryCountAuditTimer.Dispose();
        }
    }

    private void ResetDirectoryCountAuditBackoff()
    {
        _directoryCountAuditTimer.Interval = _browserRefreshWorkflowApplicationCoordinator.ResetAuditBackoff();
    }

    private void RunCurrentDirectoryCountAudit()
    {
        if (_isExitConfirmationPending || IsDisposed || Disposing || _isClosingFromEscExitPath)
        {
            return;
        }

        _ = RunCurrentDirectoryCountAuditAsync();
    }

    private async Task RunCurrentDirectoryCountAuditAsync()
    {
        BrowserCountAuditExecution execution =
            await _browserRefreshWorkflowApplicationCoordinator.ExecuteCountAuditLifecycleAsync(
                _settingsCoordinator.Value.Appearance?.ShowHiddenFiles ?? false,
                _isExitConfirmationPending || _isClosingFromEscExitPath,
                IsDisposed || Disposing).ConfigureAwait(false);
        if (!execution.Completed || IsDisposed || Disposing || _isExitConfirmationPending || _isClosingFromEscExitPath)
        {
            return;
        }

        try
        {
            BeginInvoke(new Action(() =>
            {
                if (IsDisposed || Disposing || _isExitConfirmationPending || _isClosingFromEscExitPath || execution.Applied.IsStale)
                {
                    return;
                }

                _directoryCountAuditTimer.Interval = execution.Applied.NextIntervalMilliseconds;
                if (execution.Applied.Changed)
                {
                    DirectoryCountAuditResult result = execution.Result!;
                    ShowLocalizedStatusMessage(
                        UiText.Get("browser.navigation.externalChangesFrequentHint"),
                        "外部変更あり［高頻度フォルダ］ Ctrl+Rで更新できます。");
                    LogService.Info($"[DirectoryCountAudit] path='{execution.Request.CurrentPath}' rawCount={result.VisibleEntryCount} " +
                        $"enumerated={result.EnumeratedEntryCount} attributeReads={result.AttributeReadCount} " +
                        $"dirty=true nextIntervalMs={_directoryCountAuditTimer.Interval} " +
                        $"filteredTotalItemCount={execution.Applied.FilteredTotalItemCount} generatedUiItemCount=0 listApply=false");
                }
            }));
        }
        catch (InvalidOperationException)
        {
        }
    }
    private void UpdateCurrentDirectoryWatcher(string? currentPath, string reason)
    {
        BrowserWatcherUpdate watcherUpdate = _browserRefreshWorkflowApplicationCoordinator.PrepareWatcherUpdate(
            currentPath,
            _featureGate.IsEnabled(FeatureId.FileSystemWatcherAutoRefresh),
            _currentDirectoryWatcher?.NotifyFilter);
        ApplyWatcherUpdate(watcherUpdate, reason);
    }

    private void ApplyWatcherUpdate(BrowserWatcherUpdate watcherUpdate, string reason = "PostLoad")
    {
        if (watcherUpdate.Kind == BrowserWatcherPlanKind.Keep)
        {
            return;
        }
        DisposeCurrentDirectoryWatcher();
        StopDirectoryCountAudit(dispose: false);
        if (watcherUpdate.Kind == BrowserWatcherPlanKind.Disable)
        {
            return;
        }
        try
        {
            var watcher = new FileSystemWatcher(watcherUpdate.Path!)
            {
                IncludeSubdirectories = false,
                NotifyFilter = watcherUpdate.NotifyFilter,
                EnableRaisingEvents = false
            };
            long generation = watcherUpdate.Generation;
            watcher.Changed += (_, _) => QueueCurrentDirectoryRefresh(watcherUpdate.Path!, generation, "Changed");
            watcher.Created += (_, _) => QueueCurrentDirectoryRefresh(watcherUpdate.Path!, generation, "Created");
            watcher.Deleted += (_, _) => QueueCurrentDirectoryRefresh(watcherUpdate.Path!, generation, "Deleted");
            watcher.Renamed += (_, _) => QueueCurrentDirectoryRefresh(watcherUpdate.Path!, generation, "Renamed");
            watcher.Error += (_, e) => QueueCurrentDirectoryRefresh(watcherUpdate.Path!, generation, "Error", e.GetException());
            watcher.EnableRaisingEvents = true;
            _currentDirectoryWatcher = watcher;
            _browserRefreshWorkflowApplicationCoordinator.CompleteWatcherUpdate(watcherUpdate, materialized: true);
        }
        catch (Exception ex)
        {
            _browserRefreshWorkflowApplicationCoordinator.CompleteWatcherUpdate(watcherUpdate, materialized: false);
            LogService.Warn($"[DirectoryRefreshWatcher] Watcher init failed. reason={reason}, path={watcherUpdate.Path}, message={ex.Message}");
            ShowLocalizedStatusMessage(
                UiText.Get("browser.navigation.watcherStartFailed"),
                "現在ディレクトリ監視を開始できませんでした。Ctrl+R で再読込してください。");
        }
    }
    private void DisposeCurrentDirectoryWatcher()
    {
        if (_currentDirectoryWatcher == null)
        {
            return;
        }
        try
        {
            _currentDirectoryWatcher.EnableRaisingEvents = false;
            _currentDirectoryWatcher.Dispose();
        }
        catch (Exception ex)
        {
            LogService.Warn($"[DirectoryRefreshWatcher] Dispose failed. message={ex.Message}");
        }
        finally
        {
            _currentDirectoryWatcher = null;
        }
    }
}
