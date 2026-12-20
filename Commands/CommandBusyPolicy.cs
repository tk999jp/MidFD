namespace MidFD.Commands;

internal enum CommandBusyBehavior
{
    Block,
    Allow,
    DelegateToFileOperation,
    QueueTransfer,
    Unaffected,
    Cancel
}

/// <summary>
/// FileOperation busy時のCommand policy。UI projectionとdispatcherで同じ分類を使う。
/// </summary>
internal static class CommandBusyPolicy
{
    public static CommandBusyBehavior GetBehavior(
        string commandId,
        CommandExecutionContext? context = null)
    {
        if (commandId == CommandIds.FileOperationCancel)
        {
            return CommandBusyBehavior.Cancel;
        }

        if (commandId == CommandIds.AppCancelTransferQueueTask
            || commandId == CommandIds.AppAbortTransferQueueTask
            || commandId == CommandIds.AppRetryTransferQueueTask
            || commandId == CommandIds.AppDiscardStoppedTransfers)
        {
            return context?.TransferQueueTaskId is not null
                ? CommandBusyBehavior.Allow
                : CommandBusyBehavior.Block;
        }

        if (commandId.StartsWith("app.transfer_queue.draft.", StringComparison.OrdinalIgnoreCase))
        {
            return context?.TransferQueueDraft is not null
                ? CommandBusyBehavior.Allow
                : CommandBusyBehavior.Block;
        }

        if (commandId == CommandIds.AppExit &&
            string.Equals(context?.Source, "ExternalDropSync.DeferredClose", StringComparison.Ordinal))
        {
            return CommandBusyBehavior.Allow;
        }

        if (commandId == CommandIds.AppOpenSystemInformation ||
            commandId == CommandIds.AppOpenSettings ||
            commandId == CommandIds.AppOpenTransferQueue ||
            commandId == CommandIds.AppOpenCommandLauncher)
        {
            return CommandBusyBehavior.Allow;
        }

        if (commandId == CommandIds.FileCopy || commandId == CommandIds.FileMove
            || commandId == CommandIds.FileCopyRegister)
        {
            return CommandBusyBehavior.QueueTransfer;
        }

        if (commandId == CommandIds.BrowserChangeAttributes ||
            commandId == CommandIds.BrowserCreateDirectory ||
            commandId == CommandIds.BrowserCreateFile ||
            commandId == CommandIds.BrowserCreateShortcut ||
            commandId == CommandIds.ArchivePack ||
            commandId == CommandIds.ArchiveUnpack ||
            commandId == CommandIds.ArchiveHash ||
            commandId == CommandIds.BrowserClipboardCopy ||
            commandId == CommandIds.BrowserClipboardCopyZip ||
            commandId == CommandIds.ClipboardPaste ||
            commandId == CommandIds.ClipboardCut ||
            commandId == CommandIds.FileImportExternalDrop ||
            commandId == CommandIds.FileRename ||
            commandId == CommandIds.FileDelete ||
            commandId == CommandIds.FileDeletePermanent ||
            commandId == CommandIds.AppEmptyManagedTrash ||
            commandId == CommandIds.AppRestoreManagedTrash ||
            commandId == CommandIds.AppDeleteManagedTrashForever ||
            commandId == CommandIds.AppCleanMissingManagedTrash)
        {
            return CommandBusyBehavior.DelegateToFileOperation;
        }

        if (commandId == CommandIds.AppSettingsImport &&
            context?.SettingsTransfer?.Action == SettingsTransferAction.ReadImport)
        {
            return CommandBusyBehavior.Unaffected;
        }

        if (IsUnaffectedCommand(commandId))
        {
            return CommandBusyBehavior.Unaffected;
        }

        return CommandBusyBehavior.Block;
    }

    public static bool IsEnabledWhileBusy(string commandId) =>
        IsAcceptedWhileBusy(GetBehavior(commandId));

    public static bool IsEnabledWhileBusy(string commandId, CommandExecutionContext? context) =>
        IsAcceptedWhileBusy(GetBehavior(commandId, context));

    public static bool CanExecute(CommandBusyBehavior behavior, bool isBusy) =>
        !isBusy || IsAcceptedWhileBusy(behavior);

    public static bool CanExecute(CommandBusyBehavior behavior, bool isBusy, bool canQueueTransfer) =>
        !isBusy || IsAcceptedWhileBusy(behavior) || (behavior == CommandBusyBehavior.QueueTransfer && canQueueTransfer);

    public static bool CanExecute(
        CommandBusyBehavior behavior,
        bool isBusy,
        bool canQueueTransfer,
        bool transferQueueActive) => CanExecute(behavior, isBusy, canQueueTransfer);

    public static bool CanExecute(
        string commandId,
        CommandBusyBehavior behavior,
        bool isBusy,
        bool canQueueTransfer,
        bool transferQueueActive) =>
        CanExecute(behavior, isBusy, canQueueTransfer)
        || (transferQueueActive && IsSafeDuringTransferQueue(commandId));

    public static bool CanMutateBrowserState(bool isBusy) =>
        CanExecute(CommandBusyBehavior.Block, isBusy);

    public static bool CanMutateBrowserState(bool isBusy, bool transferQueueActive) =>
        CanExecute(CommandBusyBehavior.Block, isBusy);

    public static bool CanStartFileOperation(bool isBusy) =>
        CanExecute(CommandBusyBehavior.DelegateToFileOperation, isBusy);

    public static bool RequiresBusyState(CommandBusyBehavior behavior) =>
        behavior is CommandBusyBehavior.Block or CommandBusyBehavior.DelegateToFileOperation or CommandBusyBehavior.QueueTransfer;

    private static bool IsAcceptedWhileBusy(CommandBusyBehavior behavior) =>
        behavior is CommandBusyBehavior.Allow or CommandBusyBehavior.Unaffected or CommandBusyBehavior.Cancel;

    private static bool IsUnaffectedCommand(string commandId) =>
        commandId == CommandIds.AppCommandPaletteFavoriteToggle ||
        commandId == CommandIds.AppOpenExternalUrl ||
        commandId == CommandIds.ArchiveHashResultCopy ||
        commandId == CommandIds.BrowserDragOut ||
        commandId == CommandIds.BrowserSearchResultsFilter ||
        commandId == CommandIds.BrowserSearchResultsOpenHitInEditor ||
        commandId == CommandIds.BrowserTabNext ||
        commandId == CommandIds.BrowserTabPrevious ||
        commandId == CommandIds.BrowserTabActivate ||
        commandId == CommandIds.BrowserCursorMove ||
        commandId == CommandIds.BrowserCursorTop ||
        commandId == CommandIds.BrowserCursorBottom ||
        commandId == CommandIds.BrowserTabNavigationWidthSet ||
        commandId == CommandIds.ImageViewerClose ||
        commandId == CommandIds.ImageViewerShowInfo ||
        commandId == CommandIds.ImageViewerZoomIn ||
        commandId == CommandIds.ImageViewerZoomOut ||
        commandId == CommandIds.ImageViewerZoomReset ||
        commandId == CommandIds.ImageViewerFullscreenToggle ||
        commandId == CommandIds.ImageViewerFullscreenExit ||
        commandId == CommandIds.ImageViewerVideoSeekToStart ||
        commandId == CommandIds.ImageViewerVideoSeekBackward ||
        commandId == CommandIds.ImageViewerVideoSeekForward ||
        commandId == CommandIds.ImageViewerVideoSeekToPosition ||
        commandId == CommandIds.TextViewerWordWrapToggle ||
        commandId == CommandIds.TextViewerOpenExternalEditor ||
        commandId == CommandIds.TextViewerNavigate;

    private static bool IsSafeDuringTransferQueue(string commandId) =>
        commandId == CommandIds.AppExit ||
        commandId == CommandIds.AppOpenTransferQueue ||
        commandId == CommandIds.AppCancelTransferQueueTask ||
        commandId == CommandIds.AppAbortTransferQueueTask ||
        commandId == CommandIds.AppRetryTransferQueueTask ||
        commandId == CommandIds.AppDiscardStoppedTransfers ||
        commandId == CommandIds.FileCopy ||
        commandId == CommandIds.FileMove ||
        commandId == CommandIds.FileCopyRegister ||
        commandId == CommandIds.AppTransferQueueDraftAddBrowserTargets ||
        commandId == CommandIds.AppTransferQueueDraftAddExternalTargets ||
        commandId == CommandIds.AppTransferQueueDraftRemoveTargets ||
        commandId == CommandIds.AppTransferQueueDraftSetDestination ||
        commandId == CommandIds.AppTransferQueueDraftSetKind ||
        commandId == CommandIds.AppTransferQueueDraftDelete ||
        commandId == CommandIds.AppTransferQueueDraftMove ||
        commandId == CommandIds.AppTransferQueueDraftExecute ||
        commandId == CommandIds.AppTransferQueueDraftExecuteAll ||
        commandId == CommandIds.BrowserNavigateParent ||
        commandId == CommandIds.BrowserNavigateDriveRoot ||
        commandId == CommandIds.BrowserNavigateBack ||
        commandId == CommandIds.BrowserNavigateForward ||
        commandId == CommandIds.BrowserReload ||
        commandId == CommandIds.BrowserExecute ||
        commandId == CommandIds.BrowserPreview ||
        commandId == CommandIds.BrowserCursorMove ||
        commandId == CommandIds.BrowserCursorTop ||
        commandId == CommandIds.BrowserCursorBottom ||
        commandId == CommandIds.BrowserNamePrefixJump ||
        commandId == CommandIds.BrowserIncrementalSearch ||
        commandId == CommandIds.BrowserToggleIncrementalSearchShiftRoute ||
        commandId == CommandIds.BrowserMarkAllFiles ||
        commandId == CommandIds.BrowserMarkAllItems ||
        commandId == CommandIds.BrowserMarkToggle ||
        commandId == CommandIds.BrowserMarkRangeAdd ||
        commandId == CommandIds.BrowserMarkInvert ||
        commandId == CommandIds.BrowserMarkClear ||
        commandId == CommandIds.BrowserTabNext ||
        commandId == CommandIds.BrowserTabPrevious ||
        commandId == CommandIds.BrowserTabActivate ||
        commandId == CommandIds.BrowserTabHistoryBack ||
        commandId == CommandIds.BrowserTabHistoryForward ||
        commandId == CommandIds.BrowserTabLayoutToggle ||
        commandId == CommandIds.BrowserTabLayoutSet ||
        commandId == CommandIds.BrowserTabCategoryActivate ||
        commandId == CommandIds.BrowserTabCategoryNext ||
        commandId == CommandIds.BrowserTabCategoryPrevious ||
        commandId == CommandIds.BrowserFilter ||
        commandId == CommandIds.BrowserFilterClear ||
        commandId == CommandIds.BrowserSearch ||
        commandId == CommandIds.BrowserSearchCloseResults ||
        commandId == CommandIds.BrowserSearchResultsFilter ||
        commandId == CommandIds.BrowserSearchResultsActivate ||
        commandId == CommandIds.BrowserSearchResultsActivateInNewTab ||
        commandId == CommandIds.BrowserSearchResultsOpenHitInEditor ||
        commandId == CommandIds.BrowserTree ||
        commandId == CommandIds.BrowserQuickAccess ||
        commandId == CommandIds.BrowserQuickAccessActivate ||
        commandId == CommandIds.BrowserLogdisk ||
        commandId == CommandIds.ImageViewerClose ||
        commandId == CommandIds.ImageViewerShowInfo ||
        commandId == CommandIds.ImageViewerZoomIn ||
        commandId == CommandIds.ImageViewerZoomOut ||
        commandId == CommandIds.ImageViewerZoomReset ||
        commandId == CommandIds.ImageViewerFullscreenToggle ||
        commandId == CommandIds.ImageViewerFullscreenExit ||
        commandId == CommandIds.ImageViewerVideoSeekToStart ||
        commandId == CommandIds.ImageViewerVideoSeekBackward ||
        commandId == CommandIds.ImageViewerVideoSeekForward ||
        commandId == CommandIds.ImageViewerVideoSeekToPosition ||
        commandId == CommandIds.TextViewerReturnToBrowser ||
        commandId == CommandIds.TextViewerWordWrapToggle ||
        commandId == CommandIds.TextViewerSearch ||
        commandId == CommandIds.TextViewerSearchNext ||
        commandId == CommandIds.TextViewerSearchPrevious ||
        commandId == CommandIds.TextViewerNavigate;
}
