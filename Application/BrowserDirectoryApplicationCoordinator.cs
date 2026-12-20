using System;
using MidFD.Helpers;
using MidFD.Models;
using MidFD.Presentation;
using MidFD.Services;

namespace MidFD.Runtime;

internal interface IBrowserServerShareEnumerationUiPort
{
    void OnServerShareEnumerationCompleted(UncServerShareEnumerationCompletion completion);
}

/// <summary>
/// Directory load成功時のapplication state遷移を担当する。
/// UI concrete objectを保持せず、UIへ返す効果だけを返す。
/// </summary>
internal sealed class BrowserDirectoryApplicationCoordinator
{
    private readonly BrowserSessionState _state;
    private readonly BrowserLoadCoordinator _loadCoordinator = new();
    private readonly object _shareWorkerLock = new();
    private Func<string, UncServerShareEnumerationResult> _shareEnumerator = UncServerShareEnumerationService.EnumerateShares;
    private UncServerShareListingState? _currentServerShareListing;
    private long _serverShareRequestSeq;
    private string? _activeListingTabId;
    private string? _pendingServerShareFocusTargetName;
    private int _pendingServerShareCursorIndex;
    private bool _pendingServerShareSuppressRecent;
    private bool _pendingServerShareRecordRecent;
    private bool _shareWorkerRunning;
    private (PendingServerShareEnumerationRequest Request, IBrowserServerShareEnumerationUiPort UiPort)? _queuedShareRequest;

    public BrowserDirectoryApplicationCoordinator(BrowserSessionState state)
    {
        _state = state;
    }

    internal void SetUncServerShareEnumeratorForTesting(Func<string, UncServerShareEnumerationResult> enumerator)
    {
        _shareEnumerator = enumerator ?? throw new ArgumentNullException(nameof(enumerator));
    }

    internal void BeginExplicitServerShareReload()
    {
        _serverShareRequestSeq++;
        _currentServerShareListing = null;
    }

    internal void CancelPendingServerShareEnumeration()
    {
        _serverShareRequestSeq++;
        _currentServerShareListing = null;
        _activeListingTabId = null;
        _pendingServerShareFocusTargetName = null;
        _pendingServerShareCursorIndex = 0;
        _pendingServerShareSuppressRecent = false;
        _pendingServerShareRecordRecent = false;
        lock (_shareWorkerLock)
        {
            _queuedShareRequest = null;
        }
    }

    internal void StartServerShareEnumeration(
        PendingServerShareEnumerationRequest request,
        IBrowserServerShareEnumerationUiPort uiPort)
    {
        ArgumentNullException.ThrowIfNull(uiPort);
        lock (_shareWorkerLock)
        {
            if (_shareWorkerRunning)
            {
                _queuedShareRequest = (request, uiPort);
                return;
            }

            _shareWorkerRunning = true;
            _queuedShareRequest = null;
        }

        _ = System.Threading.Tasks.Task.Run(() => RunShareWorkerLoop(request, uiPort));
    }

    private void RunShareWorkerLoop(
        PendingServerShareEnumerationRequest initialRequest,
        IBrowserServerShareEnumerationUiPort initialUiPort)
    {
        PendingServerShareEnumerationRequest current = initialRequest;
        IBrowserServerShareEnumerationUiPort uiPort = initialUiPort;
        while (true)
        {
            UncServerShareEnumerationResult enumResult;
            try
            {
                enumResult = _shareEnumerator(current.ServerRoot);
            }
            catch (Exception ex)
            {
                enumResult = new UncServerShareEnumerationResult(
                    Succeeded: false,
                    NativeErrorCode: -1,
                    ErrorMessage: UiText.Format("browser.directory.shareEnumerationFailed", ex.Message),
                    Shares: Array.Empty<UncServerShareEntry>());
            }

            try
            {
                uiPort.OnServerShareEnumerationCompleted(new UncServerShareEnumerationCompletion(
                    current.ServerRoot,
                    current.Generation,
                    current.TabId,
                    enumResult));
            }
            catch
            {
                // UI callback disposal guard
            }

            lock (_shareWorkerLock)
            {
                if (_queuedShareRequest is { } next)
                {
                    _queuedShareRequest = null;
                    current = next.Request;
                    uiPort = next.UiPort;
                    continue;
                }

                _shareWorkerRunning = false;
                break;
            }
        }
    }

    internal bool TryCompleteServerShareEnumeration(
        UncServerShareEnumerationCompletion completion,
        BrowserDirectoryLoadOptions options,
        int columnCount,
        out BrowserDirectoryLoadApplicationResult? loadResult)
    {
        loadResult = null;
        string currentNormalized = NavigationService.NormalizeDirectoryForCompare(_state.NavigationState.Navigation.CurrentPath);
        string activeTabId = _state.Tabs.ActiveTab?.Id.ToString("N") ?? string.Empty;
        if (!string.Equals(currentNormalized, completion.ServerRoot, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(activeTabId, completion.TabId, StringComparison.Ordinal) ||
            _serverShareRequestSeq != completion.Generation)
        {
            return false;
        }

        UncServerShareListingPhase phase = completion.Result.Succeeded
            ? UncServerShareListingPhase.Loaded
            : UncServerShareListingPhase.Failed;
        _currentServerShareListing = new UncServerShareListingState(
            completion.ServerRoot,
            completion.Generation,
            phase,
            completion.Result.Shares,
            completion.Result.ErrorMessage);

        string? focusName = _pendingServerShareFocusTargetName;
        int cursorIndex = _pendingServerShareCursorIndex;
        bool suppressRecent = _pendingServerShareSuppressRecent;
        _pendingServerShareFocusTargetName = null;
        _pendingServerShareCursorIndex = 0;
        if (phase != UncServerShareListingPhase.Loaded)
        {
            _pendingServerShareRecordRecent = false;
        }

        var request = new BrowserLoadCoordinator.DirectoryLoadRequest(
            completion.ServerRoot,
            focusName,
            IsHistoryNavigation: true,
            SuppressRecent: suppressRecent,
            _state.NavigationState.Navigation.CurrentPath,
            cursorIndex,
            options.CurrentItemFullName,
            options.FilterPattern ?? _state.NavigationState.FilterPattern,
            options.FilterUseRegex ?? _state.NavigationState.FilterUseRegex,
            options.ShowHiddenFiles,
            options.SortKind ?? _state.NavigationState.CurrentSort,
            options.SortAscending ?? _state.NavigationState.SortAscending,
            options.FilterLock,
            options.DateFormat,
            options.SizeFormat,
            options.ShowDirectoryMarker,
            options.ItemsPerPage,
            BrowserLoadCoordinator.SnapshotPolicy.RebuildSnapshot)
        {
            ServerShareListing = _currentServerShareListing
        };

        loadResult = ExecuteAndApply(request, columnCount, isSwitchingBrowserTab: false);
        return loadResult.Value.Succeeded;
    }

    public BrowserDirectoryApplicationTransition ApplyDirectoryLoad(
        BrowserLoadCoordinator.DirectoryLoadResult result,
        int itemsPerPage,
        int columnCount,
        SortKind sortKind,
        bool sortAscending,
        bool isSwitchingBrowserTab)
    {
        if (isSwitchingBrowserTab)
        {
            IncrementDirectoryContentGeneration();
            CancelCountAudit();
        }

        bool directoryChanged = !string.Equals(
            NavigationService.NormalizeDirectoryForCompare(result.PreviousPath),
            NavigationService.NormalizeDirectoryForCompare(result.NewPath),
            StringComparison.OrdinalIgnoreCase);

        BrowserNavigationSessionState navigation = _state.NavigationState;
        navigation.Navigation.SetCurrentPath(result.NewPath, result.IsHistoryNavigation);
        navigation.PageStartIndex = result.PageStartIndex;
        navigation.TotalItemCount = result.TotalItemCount;
        navigation.CursorIndex = result.LastIndex;
        navigation.ItemsPerPage = itemsPerPage;
        bool? quickAccessPersistenceSucceeded = null;
        bool canRecordRecent = !result.IsUncServerRoot;
        if (canRecordRecent && !result.SuppressRecent && !result.IsReload && !string.IsNullOrWhiteSpace(result.PreviousPath) &&
            !QuickAccessService.PathsEqual(result.PreviousPath, result.NewPath) &&
            QuickAccessService.RecordRecent(_state.Workspace.QuickAccess, result.NewPath))
        {
            quickAccessPersistenceSucceeded = QuickAccessService.Save(
                _state.Workspace.QuickAccess,
                _state.Workspace.IsolatedQuickAccessFilePath);
        }

        BrowserTabState? activeTab = _state.Tabs.ActiveTab;
        string activeTabId = activeTab?.Id.ToString("N") ?? string.Empty;
        PendingServerShareEnumerationRequest? pendingServerShareEnumeration = null;
        if (result.IsUncServerRoot)
        {
            if (result.ServerShareListingPhase == UncServerShareListingPhase.Loading &&
                (_currentServerShareListing == null ||
                 !string.Equals(_currentServerShareListing.ServerRoot, result.NewPath, StringComparison.OrdinalIgnoreCase) ||
                 !string.Equals(_activeListingTabId, activeTabId, StringComparison.Ordinal)))
            {
                long generation = ++_serverShareRequestSeq;
                _activeListingTabId = activeTabId;
                _currentServerShareListing = new UncServerShareListingState(
                    result.NewPath,
                    generation,
                    UncServerShareListingPhase.Loading,
                    Array.Empty<UncServerShareEntry>(),
                    null);
                _pendingServerShareFocusTargetName = result.FocusTargetName;
                _pendingServerShareCursorIndex = Math.Max(0, result.RequestedLastIndex);
                _pendingServerShareSuppressRecent = result.SuppressRecent;
                _pendingServerShareRecordRecent = !result.SuppressRecent &&
                    !result.IsReload &&
                    !string.IsNullOrWhiteSpace(result.PreviousPath) &&
                    !QuickAccessService.PathsEqual(result.PreviousPath, result.NewPath);
                pendingServerShareEnumeration = new PendingServerShareEnumerationRequest(
                    result.NewPath,
                    generation,
                    activeTabId);
            }
            else if (result.ServerShareListingPhase == UncServerShareListingPhase.Loaded)
            {
                _pendingServerShareFocusTargetName = null;
                _pendingServerShareCursorIndex = 0;
                if (_pendingServerShareRecordRecent)
                {
                    _pendingServerShareRecordRecent = false;
                    if (!result.SuppressRecent && QuickAccessService.RecordRecent(_state.Workspace.QuickAccess, result.NewPath))
                    {
                        quickAccessPersistenceSucceeded = QuickAccessService.Save(
                            _state.Workspace.QuickAccess,
                            _state.Workspace.IsolatedQuickAccessFilePath);
                    }
                }
            }
            else if (result.ServerShareListingPhase == UncServerShareListingPhase.Failed)
            {
                _pendingServerShareFocusTargetName = null;
                _pendingServerShareCursorIndex = 0;
                _pendingServerShareRecordRecent = false;
            }
        }
        else
        {
            _serverShareRequestSeq++;
            _currentServerShareListing = null;
            _activeListingTabId = null;
            _pendingServerShareFocusTargetName = null;
            _pendingServerShareCursorIndex = 0;
            _pendingServerShareSuppressRecent = false;
            _pendingServerShareRecordRecent = false;
        }
        if (activeTab != null)
        {
            activeTab.Title = BrowserTabPresentationHelper.BuildTabTitle(
                result.NewPath,
                normalizedPath => QuickAccessService.FindAliasDisplayName(_state.Workspace.QuickAccess, normalizedPath));
            activeTab.CurrentPath = result.NewPath;
            activeTab.Navigation = navigation.Navigation.CaptureState();
            if (!result.IsUncServerRoot || result.ServerShareListingPhase != UncServerShareListingPhase.Loading)
            {
                activeTab.FocusTargetName = result.FocusTargetName;
                activeTab.CursorIndex = result.LastIndex;
            }
            else
            {
                if (!string.IsNullOrEmpty(result.FocusTargetName))
                {
                    activeTab.FocusTargetName = result.FocusTargetName;
                }
                if (result.RequestedLastIndex > 0)
                {
                    activeTab.CursorIndex = result.RequestedLastIndex;
                }
            }
            activeTab.ColumnCount = Math.Clamp(columnCount, 1, 9);
            activeTab.SortKind = sortKind;
            activeTab.SortAscending = sortAscending;
        }

        if (directoryChanged)
        {
            _state.NavigationState.RefreshCoordinator.ClearPendingRefresh();
            _state.NavigationState.RefreshCoordinator.State.IsPassiveRefresh = false;
            IncrementDirectoryNavigationGeneration();
            CancelCountAudit();
        }

        if (!result.ReusedSnapshot)
        {
            _state.NavigationState.RefreshCoordinator.ConfigureDirectoryCost(
                result.RawDirectoryEntryCount,
                result.TotalItemCount,
                result.ItemBuildMilliseconds);
        }

        if (isSwitchingBrowserTab || directoryChanged || !result.ReusedSnapshot)
        {
            navigation.IncrementalSearch.Reset();
        }

        return new BrowserDirectoryApplicationTransition(
            directoryChanged,
            ShouldApplySelection: true,
            ShouldApplyActiveTabPresentation: !isSwitchingBrowserTab,
            ShouldInvalidateBrowserPanel: !isSwitchingBrowserTab,
            ShouldConfigureDirectoryCost: !result.ReusedSnapshot)
        {
            QuickAccessPersistenceSucceeded = quickAccessPersistenceSucceeded,
            PendingServerShareEnumeration = pendingServerShareEnumeration
        };
    }

    public BrowserDirectoryLoadApplicationResult ExecuteAndApply(
        BrowserLoadCoordinator.DirectoryLoadRequest request,
        int columnCount,
        bool isSwitchingBrowserTab)
    {
        BrowserDirectoryLoadExecution execution = Execute(request);
        if (execution.Succeeded)
        {
            BrowserLoadCoordinator.DirectoryLoadResult result = execution.Result!;
            if (request.RequireFocusTarget && !result.FocusTargetFound)
            {
                return BrowserDirectoryLoadApplicationResult.Failure(
                    new InvalidOperationException(
                        UiText.Get("browser.directory.focusTargetFiltered")));
            }

            BrowserDirectoryApplicationTransition transition = ApplyDirectoryLoad(
                result,
                request.ItemsPerPage,
                columnCount,
                request.SortKind,
                request.SortAscending,
                isSwitchingBrowserTab);
            return BrowserDirectoryLoadApplicationResult.Success(result, transition);
        }

        return BrowserDirectoryLoadApplicationResult.Failure(execution.Error!);
    }

    public BrowserDirectoryLoadExecution Execute(BrowserLoadCoordinator.DirectoryLoadRequest request)
    {
        if (request.SnapshotPolicy == BrowserLoadCoordinator.SnapshotPolicy.RebuildSnapshot)
        {
            IncrementDirectoryContentGeneration();
            CancelCountAudit();
        }

        try
        {
            return BrowserDirectoryLoadExecution.Success(ExecuteLoad(request));
        }
        catch (Exception ex)
        {
            return BrowserDirectoryLoadExecution.Failure(ex);
        }
    }

    public BrowserLoadCoordinator.DirectoryLoadResult ExecuteLoad(
        BrowserLoadCoordinator.DirectoryLoadRequest request)
    {
        if (request.ServerShareListing == null &&
            NetworkPathResolutionPolicy.TryGetUncServerRoot(request.TargetPath, out string serverRoot))
        {
            string targetTabId = !string.IsNullOrEmpty(request.TargetTabId)
                ? request.TargetTabId
                : (_state.Tabs.ActiveTab?.Id.ToString("N") ?? string.Empty);
            if (_currentServerShareListing != null &&
                string.Equals(_currentServerShareListing.ServerRoot, serverRoot, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(_activeListingTabId, targetTabId, StringComparison.Ordinal))
            {
                request = request with { ServerShareListing = _currentServerShareListing };
            }
        }

        return _loadCoordinator.Execute(request);
    }

    internal bool TryResolveCurrentServerShareTarget(
        string expectedServerRoot,
        string? candidatePath,
        out UncServerShareEntry share)
    {
        return _loadCoordinator.TryResolveCurrentServerShareTarget(expectedServerRoot, candidatePath, out share);
    }

    internal BrowserLoadCoordinator.SnapshotScope BeginSnapshotScope() =>
        _loadCoordinator.BeginSnapshotScope();

    public bool TryGetCurrentSnapshotTargetPaths(
        string expectedPath,
        bool includeDirectories,
        out IReadOnlyList<string> paths)
    {
        return _loadCoordinator.TryGetCurrentSnapshotTargetPaths(expectedPath, includeDirectories, out paths);
    }

    public bool TryGetCurrentSnapshotPathKinds(
        string expectedPath,
        out IReadOnlyDictionary<string, bool> pathKinds)
    {
        return _loadCoordinator.TryGetCurrentSnapshotPathKinds(expectedPath, out pathKinds);
    }

    public bool TryFindCurrentSnapshotPrefixIndex(
        string expectedPath,
        string prefix,
        out int globalIndex)
    {
        return _loadCoordinator.TryFindCurrentSnapshotPrefixIndex(expectedPath, prefix, out globalIndex);
    }

    public bool TryFindCurrentSnapshotPrefixIndex(
        string expectedPath,
        string prefix,
        int startIndex,
        bool wrap,
        out int globalIndex)
    {
        return _loadCoordinator.TryFindCurrentSnapshotPrefixIndex(expectedPath, prefix, startIndex, wrap, out globalIndex);
    }

    public void InvalidateSnapshot()
    {
        _state.NavigationState.IncrementalSearch.Reset();
        _loadCoordinator.InvalidateSnapshot();
    }

    private void IncrementDirectoryContentGeneration() => _state.NavigationState.DirectoryContentGeneration++;

    private void IncrementDirectoryNavigationGeneration() => _state.NavigationState.DirectoryNavigationGeneration++;

    private void CancelCountAudit()
    {
        BrowserNavigationSessionState navigation = _state.NavigationState;
        lock (navigation.CountAuditSyncRoot)
        {
            navigation.CountAuditCancellation?.Cancel();
        }
    }
}

internal readonly record struct BrowserDirectoryApplicationTransition(
    bool DirectoryChanged,
    bool ShouldApplySelection,
    bool ShouldApplyActiveTabPresentation,
    bool ShouldInvalidateBrowserPanel,
    bool ShouldConfigureDirectoryCost)
{
    public bool? QuickAccessPersistenceSucceeded { get; init; }
    internal PendingServerShareEnumerationRequest? PendingServerShareEnumeration { get; init; }
}

internal sealed record PendingServerShareEnumerationRequest(
    string ServerRoot,
    long Generation,
    string TabId);

internal sealed record UncServerShareEnumerationCompletion(
    string ServerRoot,
    long Generation,
    string TabId,
    UncServerShareEnumerationResult Result);

internal readonly record struct BrowserDirectoryLoadApplicationResult(
    BrowserLoadCoordinator.DirectoryLoadResult? Result,
    BrowserDirectoryApplicationTransition Transition,
    Exception? Error)
{
    public bool Succeeded => Result != null && Error == null;

    public static BrowserDirectoryLoadApplicationResult Success(
        BrowserLoadCoordinator.DirectoryLoadResult result,
        BrowserDirectoryApplicationTransition transition) =>
        new(result, transition, null);

    public static BrowserDirectoryLoadApplicationResult Failure(Exception error) =>
        new(null, default, error);
}
