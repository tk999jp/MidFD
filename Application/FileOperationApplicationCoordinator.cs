using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using MidFD.Commands;
using MidFD.Configuration;
using MidFD.Dialogs;
using MidFD.FileOperationHelperProtocol;
using MidFD.Helpers;
using MidFD.Models;
using MidFD.Services;
using MidFD.Services.TrashManifestStore;

namespace MidFD.Runtime;

internal enum FileOperationCommandKind
{
    Copy,
    Move,
    Rename,
    Delete,
    Paste,
    Cut,
    Pack,
    Unpack,
    Undo,
    Redo,
    CreateDirectory,
    CreateFile,
    ChangeAttributes,
    ClipboardCopy,
    ClipboardCopyZip,
    ArchiveHash,
    EmptyManagedTrash,
    ExternalDropImport,
    CreateShortcut
}

internal enum TransferFailureOperation
{
    Copy,
    Move,
    PasteCopy,
    PasteMove,
    UndoCopy,
    UndoMove,
    RedoCopy,
    RedoMove
}

internal readonly record struct TransferFailureDetails(
    string InternalDetail,
    string PresentationDetail);

internal enum FileOperationCancellationRequestStatus
{
    Inactive,
    Requested,
    AlreadyRequested,
    NotCancelable
}

internal readonly record struct FileOperationCancellationRequest(
    FileOperationCancellationRequestStatus Status,
    string OperationName);

internal enum FileOperationMultiMarkSelectionAction
{
    CurrentOnly,
    MarkedAll,
    Cancel
}

internal readonly record struct FileOperationCommandRequest(
    FileOperationCommandKind Kind,
    SelectionResult? SelectionSnapshot = null,
    bool PermanentDelete = false,
    string? DestinationDirectory = null,
    bool ForcePackEachFolderIndividually = false,
    SevenZipHashAlgorithm? HashAlgorithm = null,
    FileOperationPackRequest? PackRequestOverride = null,
    Action? CompletionCallback = null,
    bool RecordDragCopyUndo = false,
    string? CreateFileExtension = null,
    FileOperationOriginSnapshot? Origin = null,
    BrowserExternalDropImportCommandContext? ExternalDropImport = null,
    TransferRegistrationIntent RegistrationIntent = TransferRegistrationIntent.Explicit,
    FileOperationCommandOrigin CommandOrigin = FileOperationCommandOrigin.Ordinary,
    bool? IncludeDragZipManifest = null);

internal enum FileOperationCollisionPolicy
{
    Cancel,
    Skip,
    Overwrite,
    RenameCopy,
    NewerOnly
}

internal enum FileOperationDirectoryMergePolicy
{
    Cancel,
    Skip,
    Merge
}

internal enum FileOperationSameDirectoryCopyDecision
{
    Cancel,
    Skip,
    CopyWithUniqueName,
    CopyWithUniqueNameForAll
}

internal enum FileOperationTransferFailureCategory
{
    ItemLocal,
    PlanChanged,
    StorageUnavailable,
    FinalizationUncertain
}

internal enum FileOperationTransferFailureAction
{
    Retry,
    Skip,
    Abort
}

internal readonly record struct FileOperationTransferFailurePrompt(
    Guid OperationId,
    Guid? TaskId,
    int Attempt,
    int ActionIndex,
    string OperationName,
    string SourcePath,
    string DestinationPath,
    string Detail,
    FileOperationTransferFailureCategory Category,
    bool CanRetry,
    bool CanSkip,
    bool CanSkipSameCategory);

internal readonly record struct FileOperationTransferFailureResolution(
    FileOperationTransferFailureAction Action,
    bool SkipSameCategory = false);

internal enum FileOperationCollisionAnswer
{
    Cancel,
    Skip,
    Overwrite,
    RenameCopy,
    NewerOnly
}

internal enum FileOperationDirectoryMergeAnswer
{
    Cancel,
    Skip,
    Merge
}

internal enum FileOperationSameDirectoryCopyAnswer
{
    Cancel,
    Skip,
    CopyWithUniqueName,
    CopyWithUniqueNameForAll
}

/// <summary>Paste専用collision応答。ApplyToAll情報を付加して旧PasteCollisionDialogの契約を復元する。</summary>
internal readonly record struct FileOperationPasteCollisionAnswer(
    FileOperationCollisionAnswer Policy,
    bool ApplyToAll);

/// <summary>Paste専用directory merge応答。ApplyToAll情報を付加して旧PasteFolderMergeDialogの契約を復元する。</summary>
internal readonly record struct FileOperationPasteDirectoryMergeAnswer(
    FileOperationDirectoryMergeAnswer Policy,
    bool ApplyToAll);

internal readonly record struct FileOperationDestinationSelection(
    string Directory,
    bool NeedsCreateDirectory);

internal readonly record struct FileOperationDestinationDialogOptions(
    string OperationName,
    string CurrentPath,
    string SummaryText,
    string? WarningText,
    IReadOnlyList<string>? DirectoryHistory,
    IReadOnlyList<QuickAccessEntry>? QuickAccessEntries = null,
    IReadOnlyList<string>? SourcePaths = null,
    bool AllowSourceExclusion = false);

internal readonly record struct FileOperationDestinationDialogResult(
    string DestinationDirectory,
    IReadOnlyList<string>? SourcePaths);

internal enum FileOperationPackIndividualTargetAnswer
{
    Cancel,
    IncludeFiles,
    FoldersOnly
}

internal enum FileOperationPackExistingArchiveAnswer
{
    Add,
    Overwrite,
    Cancel
}

internal enum FileOperationPackExistingArchiveAction
{
    Add,
    Overwrite
}

internal readonly record struct FileOperationPackRequest(
    PackRequest? Request,
    IReadOnlyList<string>? SourcePaths = null,
    string? NativeGuiExecutablePath = null,
    string? NativeArchivePath = null,
    string? RouteError = null,
    FileOperationPackExistingArchiveAction ExistingArchiveAction = FileOperationPackExistingArchiveAction.Add)
{
    public bool IsNative => !string.IsNullOrWhiteSpace(NativeGuiExecutablePath);
}

internal readonly record struct FileOperationPackDialogOptions(
    string InitialDirectory,
    string DefaultArchiveName,
    string TargetSummary,
    bool CanPackEachFolderIndividually,
    bool DefaultPackEachFolderIndividually,
    IReadOnlyList<PackArchiveFormat> AvailableFormats,
    string HintText,
    IReadOnlyList<string>? TargetPaths = null,
    bool SupportsAdvancedOptions = true);

internal readonly record struct FileOperationPackDialogResult(
    string OutputArchivePath,
    PackArchiveFormat Format,
    PackCompressionLevel CompressionLevel,
    string? SplitSize,
    bool PackEachFolderIndividually,
    FileOperationPackExistingArchiveAction ExistingArchiveAction,
    PackIndividualTargetMode IndividualTargetMode = PackIndividualTargetMode.FoldersAndFiles);

internal readonly record struct FileOperationUnpackDestinationDialogOptions(
    string CurrentPath,
    string ArchiveDisplayName,
    IReadOnlyList<string> ArchivePaths,
    string TargetSummary);

internal readonly record struct FileOperationRenamePlan(
    bool Canceled,
    IReadOnlyList<RenamePreviewItem> Items);

internal enum FileOperationRenameEntryMode
{
    Cancel,
    SingleStep,
    Bulk
}

internal readonly record struct FileOperationRenameEntryResult(
    bool Confirmed,
    FileOperationRenameEntryMode Mode,
    string SingleStepInitialName);

internal readonly record struct FileOperationRenameSingleResult(
    bool WasCanceled,
    bool WillRename,
    RenamePreviewItem? PreviewItem);

internal readonly record struct FileOperationRenameBatchResult(
    bool Confirmed,
    IReadOnlyList<RenamePreviewItem> Items,
    bool RememberTemplate,
    string LastTemplateCandidate);

internal readonly record struct FileOperationClipboardTransfer(
    IReadOnlyList<string> Paths,
    bool IsCut,
    uint SequenceNumber = 0);

internal readonly record struct FileOperationSelectionContext(
    string? CurrentPath,
    bool IsParentEntry,
    string? CurrentName = null);

internal readonly record struct FileOperationOriginSnapshot(
    string CategoryId,
    Guid TabId,
    string CurrentPath,
    bool IsReadOnly,
    SelectionResult Selection,
    IReadOnlyList<string> MarkedPaths,
    FileOperationSelectionContext SelectionContext);

internal readonly record struct FileOperationPostOperationApplicationResult(
    FileOperationPostOperationCoordinator.PostOperationPlan Plan,
    BrowserDirectoryNavigationExecution? BrowserReload);

internal readonly record struct FileOperationAttributeOptions(
    FileOperationAttributeChangeAction ReadOnlyAction,
    FileOperationAttributeChangeAction HiddenAction,
    FileOperationAttributeChangeAction SystemAction,
    FileOperationAttributeChangeAction ArchiveAction,
    bool ChangeLastWriteTime,
    DateTime LastWriteTime,
    bool ChangeCreationTime,
    DateTime CreationTime,
    bool ChangeLastAccessTime,
    DateTime LastAccessTime,
    bool IncludeSubdirectories);

internal enum FileOperationAttributeChangeAction
{
    Preserve,
    Set,
    Clear
}

internal enum FileOperationAttributeAggregateState
{
    AllClear,
    AllSet,
    Mixed
}

internal readonly record struct FileOperationAttributeDialogOptions(
    string TargetLabel,
    FileOperationAttributeAggregateState ReadOnlyState,
    FileOperationAttributeAggregateState HiddenState,
    FileOperationAttributeAggregateState SystemState,
    FileOperationAttributeAggregateState ArchiveState,
    DateTime InitialLastWriteTime,
    DateTime InitialCreationTime,
    DateTime InitialLastAccessTime);

internal readonly record struct FileOperationAttributeDialogResult(
    FileOperationAttributeChangeAction ReadOnlyAction,
    FileOperationAttributeChangeAction HiddenAction,
    FileOperationAttributeChangeAction SystemAction,
    FileOperationAttributeChangeAction ArchiveAction,
    bool ChangeLastWriteTime,
    DateTime LastWriteTime,
    bool ChangeCreationTime,
    DateTime CreationTime,
    bool ChangeLastAccessTime,
    DateTime LastAccessTime,
    bool IncludeSubdirectories);

internal readonly record struct ManagedTrashOperationFailure(
    string ItemName,
    string Detail);

internal readonly record struct ManagedTrashOperationResult(
    FileOpExitStatus ExitStatus,
    int SuccessCount,
    int TotalCount,
    IReadOnlyList<ManagedTrashOperationFailure> Failures,
    string? ErrorMessage = null);

internal interface IFileOperationUiPort
{
    FileOperationSelectionContext ReadSelectionContext();
    FileOperationMultiMarkSelectionAction ChooseMultiMarkSelection(string operationName, string currentName, int markedCount);
    BrowserPostOperationReloadContext CapturePostOperationReloadContext();
    FileOperationDestinationDialogResult? RequestDestinationDirectory(FileOperationDestinationDialogOptions options);
    void ShowDestinationPathError(string message);
    bool ConfirmCreateDirectory(string destinationDirectory);
    bool ConfirmDelete(SelectionResult selection, bool permanentDelete);
    bool ConfirmEmptyManagedTrash();
    FileOperationRenameEntryResult RequestRenameEntry(IReadOnlyList<string> sourcePaths);
    FileOperationRenameSingleResult RequestRenameSingle(
        string sourcePath,
        string? initialValue,
        bool skipInitialPrompt,
        bool showValidationMessage);
    FileOperationRenameBatchResult RequestRenameBatch(
        IReadOnlyList<string> sourcePaths,
        string initialTemplate,
        bool rememberTemplate);
    FileOperationPackDialogResult? RequestPackDialog(FileOperationPackDialogOptions options);
    FileOperationPackIndividualTargetAnswer ChoosePackIndividualTargets(int folderCount, int fileCount);
    FileOperationPackExistingArchiveAnswer ChoosePackExistingArchive(string archivePath);
    ArchiveExtractDestinationOptions? RequestUnpackDestination(
        string currentPath,
        string archiveDisplayName);
    ArchiveExtractDestinationOptions? RequestUnpackDestination(FileOperationUnpackDestinationDialogOptions options)
        => RequestUnpackDestination(options.CurrentPath, options.ArchiveDisplayName);
    string? RequestNewItemName(bool directory, string? fileExtension);
    FileOperationAttributeDialogResult? RequestAttributeChangeDialog(
        FileOperationAttributeDialogOptions options);
    FileOperationCollisionAnswer ChooseCollision(
        string sourcePath,
        string destinationPath,
        bool allowRename,
        bool isMove,
        ref CopyCollisionDecision? applyToAllDecision);
    FileOperationDirectoryMergeAnswer ChooseDirectoryMerge(
        string sourcePath,
        string destinationPath,
        bool isMove,
        ref DirectoryMergeDecision? applyToAllDecision);
    FileOperationSameDirectoryCopyAnswer ChooseSameDirectoryCopy(string sourcePath, string suggestedDestinationPath, bool showApplyToAll);
    LinkOperationDecision ChooseLinkOperation(LinkOperationPlan plan);
    bool ConfirmBulkPasteMove(IReadOnlyList<string> sourcePaths, string destinationDirectory);
    bool ConfirmArchiveOverwrite(string archivePath, IReadOnlyList<string> conflictingPaths) => false;
    /// <summary>Paste専用collision dialog（PasteCollisionDialog）を表示する。isCut文言とApplyToAllを持つ。</summary>
    FileOperationPasteCollisionAnswer ChoosePasteCollision(string sourcePath, string destinationPath, bool allowRename, bool isCut, ref CopyCollisionDecision? applyToAllDecision);
    /// <summary>Paste専用directory merge dialog（PasteFolderMergeDialog）を表示する。isCut文言とApplyToAllを持つ。</summary>
    FileOperationPasteDirectoryMergeAnswer ChoosePasteDirectoryMerge(string sourcePath, string destinationPath, bool isCut, ref DirectoryMergeDecision? applyToAllDecision);
    FileOperationClipboardTransfer? ReadClipboardFileTransfer();
    void SetClipboardFileTransfer(IReadOnlyList<string> paths, bool isCut);
    bool TrySetClipboardFileTransfer(IReadOnlyList<string> paths, bool isCut, out string? error)
    {
        error = "クリップボードへの書込みに対応していません。";
        return false;
    }
    bool ClearClipboardFileTransferIfMatches(FileOperationClipboardTransfer expected) => false;
    bool TryGetClipboardImage(out System.Drawing.Image? image);
    bool TryGetClipboardText(out string? text);
    ClipboardPasteChoice ChooseClipboardPasteMode();
    DeleteCancelResolution ShowDeleteCancelResolution(int successCount, int pendingCount, int failedCount);
    void ShowTypeMismatchConflict(string conflictPath);

    void ShowStatus(string message);
    void ShowStatus(string message, StatusKind kind) => ShowStatus(message);
    void ShowError(string operationName, string targetName, string detail);
    Task<FileOperationTransferFailureResolution> ResolveTransferFailureAsync(
        FileOperationTransferFailurePrompt prompt,
        CancellationToken cancellationToken)
        => Task.FromResult(new FileOperationTransferFailureResolution(FileOperationTransferFailureAction.Abort));
    void ShowUnexpectedError(string operationName, Exception exception);
    void ShowHashResult(string targetSummary, SevenZipHashAlgorithm algorithm, string output);
    void BeginOperation(string operationName, int totalCount);
    void ReportProgress(FileOperationProgress progress);
    void CompleteOperation(string message);
    void ClearOperationProgress();
    void ApplyPostOperation(FileOperationPostOperationApplicationResult result);
    void ApplyPostOperation(FileOperationPostOperationApplicationResult result, StatusKind? statusKind)
        => ApplyPostOperation(result);
    void RefreshOperationUi();
    void TransferQueueChanged(IReadOnlyList<TransferQueueTaskView> tasks) { }
    IReadOnlyList<TransferQueueDraftExecutionInput> ReadTransferQueueDraftExecutionInputs(IReadOnlyList<Guid> taskIds)
        => Array.Empty<TransferQueueDraftExecutionInput>();
    bool TryReadTransferQueueDraftExecutionInputs(
        IReadOnlyList<Guid> taskIds,
        out IReadOnlyList<TransferQueueDraftExecutionInput> inputs)
    {
        inputs = ReadTransferQueueDraftExecutionInputs(taskIds);
        return true;
    }
    void ObserveTransferOperationStarted(string operationName, int totalCount) { }
    void ObserveTransferProgress(FileOperationProgress progress) { }
    void ObserveTransferOperationCompleted(string message) { }
    void ShowTransferRegistration(Guid taskId, TransferRegistrationReturnTarget returnTarget = TransferRegistrationReturnTarget.Browser) { }
    void ShowTransferRegistration(Guid taskId, TransferRegistrationReturnTarget returnTarget, TransferRegistrationIntent intent)
        => ShowTransferRegistration(taskId, returnTarget);
    void ShowTransferRegistration(TransferRegistrationInputSession session)
        => ShowTransferRegistration(session.TaskId ?? session.SessionId, session.ReturnTarget);
    void RefreshTransferRegistration(Guid taskId) { }
    void CloseTransferRegistration(Guid taskId) { }
    void CancelTransferRegistration(TransferRegistrationInputSession session)
    {
        CloseTransferRegistration(session.SessionId);
    }
}

internal interface IManagedTrashDeleteProgressHook
{
    void OnProcessed(int processedCount);
}

internal interface IManagedTrashDeleteDiagnosticHook
{
    void OnStage(string stage, int successCount, int processedCount, bool cancellationRequested);
}

internal interface IFileOperationPackExecutionPort
{
    (int ExitCode, string Output, string Error) Pack(
        AppSettings settings,
        PackRequest request,
        IReadOnlyList<string> sourcePaths,
        CancellationToken cancellationToken);

    (int ExitCode, string Output, string Error) Pack(
        AppSettings settings, PackRequest request, IReadOnlyList<string> sourcePaths,
        CancellationToken cancellationToken, Action<PackProgress> onProgress)
        => Pack(settings, request, sourcePaths, cancellationToken);
}

/// <summary>
/// FileOperation の mutation と結果分類を所有する application coordinator。
/// UI adapterは <see cref="IFileOperationUiPort" /> 経由でのみ利用する。
/// </summary>
internal sealed class FileOperationApplicationCoordinator : IDisposable
{
    private readonly record struct TransferUndoRedoWarning(string ResultMessage, string PresentationMessage);

    private readonly record struct TransferFailureDecisionOptions(
        bool CanRetry,
        bool CanSkip,
        bool CanSkipSameCategory);

    private class TransferQueueUiDispatchProxy : DispatchProxy
    {
        internal IFileOperationUiPort Target { get; set; } = null!;
        internal SynchronizationContext? UiContext { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is null)
            {
                throw new InvalidOperationException("UI operation method is missing.");
            }

            if (UiContext is null || ReferenceEquals(SynchronizationContext.Current, UiContext))
            {
                return InvokeTarget(targetMethod, args);
            }

            object? result = null;
            Exception? failure = null;
            UiContext.Send(_ =>
            {
                try
                {
                    result = InvokeTarget(targetMethod, args);
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            }, null);
            if (failure is not null)
            {
                ExceptionDispatchInfo.Capture(failure).Throw();
            }
            return result;
        }

        private object? InvokeTarget(MethodInfo method, object?[]? args)
        {
            try
            {
                return method.Invoke(Target, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }
    }

    private readonly record struct QueuedTransferRevalidation(
        bool CanRun,
        TransferQueueTaskDefinition Definition,
        FileOpExitStatus FailureStatus,
        string? FailureMessage);

    private readonly record struct LinkDestinationPreimage(
        bool Exists,
        bool IsReparsePoint,
        bool IsDirectory,
        TransferFileSnapshot? Identity,
        uint? ReparseTag,
        string? LinkTarget);

    private sealed class TransferUndoRedoAttemptLog
    {
        public HashSet<int> AppliedItemIndexes { get; } = new();
        public HashSet<int> SkippedItemIndexes { get; } = new();
        public HashSet<int> FailedItemIndexes { get; } = new();
        public List<string> Lines { get; } = new();
        public bool WasCanceled { get; set; }
    }

    private const int ManagedTrashManifestCheckpointRecordCount = 1000;

    private sealed class OperationStartReservation
    {
        private readonly object _originSync = new();
        private FileOperationOriginSnapshot? _origin;
        private IReadOnlyList<TransferQueueDraftTarget>? _transferTargets;

        public Guid? TransferTaskId { get; set; }
        public TransferQueueTaskOrigin? TransferTaskOrigin { get; set; }
        public TaskCompletionSource<object?> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public FileOperationOriginSnapshot? Origin
        {
            get
            {
                lock (_originSync)
                {
                    return _origin;
                }
            }
            set
            {
                lock (_originSync)
                {
                    _origin = value;
                }
            }
        }

        public IReadOnlyList<TransferQueueDraftTarget>? TransferTargets
        {
            get
            {
                lock (_originSync)
                {
                    return _transferTargets;
                }
            }
            set
            {
                lock (_originSync)
                {
                    _transferTargets = value;
                }
            }
        }
    }

    private readonly FileOperationState _fileState;
    private readonly BrowserSelectionApplicationCoordinator _selection;
    private readonly SettingsApplicationCoordinator _settings;
    private readonly FileOperationUndoRedoService _undoRedo;
    private readonly FileOperationPostOperationCoordinator _postOperation = new();
    private readonly BrowserApplicationCoordinator _browser;
    private readonly BrowserNavigationWorkflowApplicationCoordinator _browserNavigation;
    private readonly ViewerSessionState _viewerState;
    private readonly IFileOperationExecutionProbe? _executionProbe;
    private readonly IManagedTrashDeleteProgressHook? _managedTrashDeleteProgressHook;
    private readonly IManagedTrashDeleteDiagnosticHook? _managedTrashDeleteDiagnosticHook;
    private readonly ManagedTrashRestoreDiagnostics? _managedTrashRestoreDiagnostics;
    private readonly ILinkOperationCopyPort _linkCopyPort;
    private readonly IFileOperationPackExecutionPort _packExecutionPort;
    private readonly Func<string> _dragArchiveTempDirectory;
    private readonly IExternalDropImportExecutionPort _externalDropImportExecutionPort;
    private readonly ITransferExecutionPort _transferExecutionPort;
    private readonly TransferQueueApplicationCoordinator _transferQueue = new();
    private readonly Dictionary<(Guid OperationId, int ItemIndex, bool Undo), TransferMoveCheckpoint> _transferUndoRedoCheckpoints = new();
    private readonly object _transferQueueRunnerSync = new();
    private int _transferQueueRunnerActive;
    private int _transferRegistrationActive;
    private int _transferQueueShutdownRequested;
    private TaskCompletionSource? _transferQueueDrainCompletion;
    private readonly object _transferQueueUiRefreshSync = new();
    private long _lastTransferQueueUiRefreshTimestamp;
    private readonly object _transferQueueProgressRefreshSync = new();
    private long _lastTransferQueueProgressRefreshTimestamp;
    private FileOperationOriginSnapshot? _transferRegistrationOrigin;
    private ManagedTrashDeleteCancellationDiagnostics? _activeManagedTrashDeleteDiagnostics;
    private OperationStartReservation? _operationStartReservation;
    private FileOperationOriginSnapshot? _activeOperationOrigin
        => Volatile.Read(ref _operationStartReservation)?.Origin;

    private IReadOnlyList<TransferQueueDraftTarget>? _activeTransferQueueOriginTargets
        => Volatile.Read(ref _operationStartReservation)?.TransferTargets;

    private readonly record struct ManagedTrashDeleteCancellationSnapshot(
        int SuccessCount,
        int FailureCount,
        int PendingCount,
        int ProcessedCount,
        int ManifestRecordCount,
        int PendingManifestRecordCount,
        bool CancelRequested);

    private sealed class ManagedTrashDeleteCancellationDiagnostics
    {
        private readonly string _operationId;
        private readonly object _sync = new();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly IManagedTrashDeleteDiagnosticHook? _diagnosticHook;
        private ManagedTrashDeleteCancellationSnapshot _snapshot;

        public ManagedTrashDeleteCancellationDiagnostics(
            string operationId,
            IManagedTrashDeleteDiagnosticHook? diagnosticHook)
        {
            _operationId = operationId;
            _diagnosticHook = diagnosticHook;
        }

        public void UpdateSnapshot(ManagedTrashDeleteCancellationSnapshot snapshot)
        {
            lock (_sync)
            {
                _snapshot = snapshot;
            }
        }

        public void UpdateCancellationRequested(bool cancellationRequested)
        {
            lock (_sync)
            {
                _snapshot = _snapshot with { CancelRequested = cancellationRequested };
            }
        }

        public void Record(string stage)
        {
            try
            {
                ManagedTrashDeleteCancellationSnapshot snapshot;
                lock (_sync)
                {
                    snapshot = _snapshot;
                }
                LogService.Info(
                    $"[DeleteCancelRuntime] stage={stage}, operationId={_operationId}, " +
                    $"elapsedMs={_clock.ElapsedMilliseconds}, threadId={Environment.CurrentManagedThreadId}, " +
                    $"successCount={snapshot.SuccessCount}, failureCount={snapshot.FailureCount}, " +
                    $"pendingCount={snapshot.PendingCount}, processedCount={snapshot.ProcessedCount}, " +
                    $"manifestRecordCount={snapshot.ManifestRecordCount}, " +
                    $"pendingManifestRecordCount={snapshot.PendingManifestRecordCount}, " +
                    $"cancelRequested={snapshot.CancelRequested}");
                _diagnosticHook?.OnStage(
                    stage,
                    snapshot.SuccessCount,
                    snapshot.ProcessedCount,
                    snapshot.CancelRequested);
            }
            catch
            {
                // Diagnostic logging must not change the cancellation path.
            }
        }
    }

    public FileOperationApplicationCoordinator(
        FileOperationState fileState,
        BrowserSelectionApplicationCoordinator selection,
        SettingsApplicationCoordinator settings,
        FileOperationUndoRedoService undoRedo,
        BrowserApplicationCoordinator? browser = null,
        ViewerSessionState? viewerState = null,
        BrowserNavigationWorkflowApplicationCoordinator? browserNavigation = null,
        IManagedTrashDeleteProgressHook? managedTrashDeleteProgressHook = null,
        IManagedTrashDeleteDiagnosticHook? managedTrashDeleteDiagnosticHook = null,
        ManagedTrashRestoreDiagnostics? managedTrashRestoreDiagnostics = null,
        IFileOperationExecutionProbe? executionProbe = null,
        ILinkOperationCopyPort? linkCopyPort = null,
        IFileOperationPackExecutionPort? packExecutionPort = null,
        IExternalDropImportExecutionPort? externalDropImportExecutionPort = null,
        ITransferExecutionPort? transferExecutionPort = null,
        Func<string>? dragArchiveTempDirectory = null)
    {
        _fileState = fileState;
        _selection = selection;
        _settings = settings;
        _undoRedo = undoRedo;
        _browser = browser ?? new BrowserApplicationCoordinator();
        _browserNavigation = browserNavigation ?? new BrowserNavigationWorkflowApplicationCoordinator(_browser);
        _viewerState = viewerState ?? new ViewerSessionState();
        _managedTrashDeleteProgressHook = managedTrashDeleteProgressHook;
        _managedTrashDeleteDiagnosticHook = managedTrashDeleteDiagnosticHook;
        _managedTrashRestoreDiagnostics = managedTrashRestoreDiagnostics;
        _executionProbe = executionProbe;
        _linkCopyPort = linkCopyPort ?? new ElevatedLinkCopyClient();
        _packExecutionPort = packExecutionPort ?? new DefaultPackExecutionPort();
        _dragArchiveTempDirectory = dragArchiveTempDirectory ?? DragArchiveService.GetDragArchiveTempDirectory;
        _externalDropImportExecutionPort = externalDropImportExecutionPort ?? new DefaultExternalDropImportExecutionPort();
        _transferExecutionPort = transferExecutionPort ?? new TransferExecutionPort();
    }

    public bool IsBusy => _fileState.IsBusy
        || Volatile.Read(ref _operationStartReservation) != null
        || _transferQueue.HasActiveTasks
        || Volatile.Read(ref _transferQueueRunnerActive) != 0
        || Volatile.Read(ref _transferRegistrationActive) != 0;
    public bool IsBusyForBrowserStateMutation => IsBusy
        && !(_transferQueue.HasActiveTasks && Volatile.Read(ref _transferQueueRunnerActive) != 0);
    public bool IsClipboardBusy => _fileState.IsClipboardBusy || _transferQueue.HasActiveTasks;
    public bool CanAcceptTransferRequests
    {
        get
        {
            if (_viewerState.Mode != ViewerApplicationMode.Browser
                || Volatile.Read(ref _transferQueueShutdownRequested) != 0
                || Volatile.Read(ref _transferRegistrationActive) != 0
                || _transferQueue.HasActiveOrdinaryCopyMove)
            {
                return false;
            }

            OperationStartReservation? reservation = Volatile.Read(ref _operationStartReservation);
            bool managerOwnsReservation = reservation?.TransferTaskOrigin == TransferQueueTaskOrigin.ManagerRegistration;
            bool queueCompletionCallbackCanEnqueue = Volatile.Read(ref _transferQueueRunnerActive) != 0
                && !_transferQueue.HasActiveTasks
                && reservation is null
                && !_fileState.IsBusy;
            bool managerOnlyBusy = _transferQueue.HasActiveManagerTasks
                && (reservation is null || managerOwnsReservation)
                && (!_fileState.IsBusy || managerOwnsReservation);
            return !IsBusy || managerOnlyBusy || queueCompletionCallbackCanEnqueue;
        }
    }
    private readonly Dictionary<Guid, (TaskCompletionSource<object?> Completion, OperationStartReservation? Reservation)> _activeImmediateTransferCompletions = new();
    public bool IsTransferQueueShuttingDown => Volatile.Read(ref _transferQueueShutdownRequested) != 0;
    public bool HasActiveTransferTasks
    {
        get
        {
            lock (_transferQueueRunnerSync)
            {
                return _transferQueue.HasActiveTasks || _activeImmediateTransferCompletions.Count > 0;
            }
        }
    }
    public bool HasActiveManagerTransferTasks => _transferQueue.HasActiveManagerTasks;
    public int RegisteredTransferDraftCount => _transferQueue.RegisteredDraftsSnapshot().Count;
    public IReadOnlyList<TransferQueueTaskView> TransferQueueSnapshot => _transferQueue.Snapshot();
    public IReadOnlyList<TransferQueueTaskView> TransferQueueManagerSnapshot => _transferQueue.ManagerProjectionSnapshot();
    public CancellationTokenSource? CancellationTokenSource => _fileState.Ui.Cts;
    public bool CanCancel => _fileState.Ui.CanCancel;
    public bool IsCancellationRequested => _fileState.Ui.Cts?.IsCancellationRequested ?? false;
    public string? ActiveOperationName => _fileState.Ui.ActiveOperationName;
    public int StatusVersion => _fileState.Ui.StatusVersion;

    private void PublishTransferQueueChanged(IFileOperationUiPort ui, bool force = false)
    {
        long now = Environment.TickCount64;
        lock (_transferQueueUiRefreshSync)
        {
            if (!force && now - _lastTransferQueueUiRefreshTimestamp < 120)
            {
                return;
            }
            _lastTransferQueueUiRefreshTimestamp = now;
        }

        try
        {
            ui.TransferQueueChanged(_transferQueue.Snapshot());
        }
        catch (Exception ex)
        {
            LogService.Error("Transfer queue view update failed.", ex);
        }
    }

    private void PublishTransferQueueProgress(IFileOperationUiPort ui, FileOperationProgress progress, bool force = false)
    {
        long now = Environment.TickCount64;
        lock (_transferQueueProgressRefreshSync)
        {
            if (!force && now - _lastTransferQueueProgressRefreshTimestamp < 120)
            {
                return;
            }
            _lastTransferQueueProgressRefreshTimestamp = now;
        }

        try
        {
            ui.ObserveTransferProgress(progress);
        }
        catch (Exception ex)
        {
            LogService.Error("Transfer progress view update failed.", ex);
        }
    }

    private bool TryStartImmediateTransferTracking(
        Guid taskId,
        FileOperationCommandKind kind,
        SelectionResult selection,
        string destinationDirectory,
        IEnumerable<PlannedFileOperation> actions,
        string operationName,
        bool recordDragCopyUndo,
        out int attempt,
        out CancellationToken cancellationToken,
        FileOperationClipboardTransfer? pasteClipboard = null)
    {
        PlannedFileOperation[] actionList = actions.ToArray();
        TransferPlanAction[] planActions = actionList.Select(action => new TransferPlanAction(
            action.SourcePath,
            action.DestinationPath,
            action.Skip,
            action.Overwrite,
            action.IsDirectory,
            action.IsDirectoryMergeRoot,
            action.SourceSnapshot ?? TransferPathSnapshot.Capture(action.SourcePath),
            action.DestinationSnapshot ?? TransferPathSnapshot.Capture(action.DestinationPath),
            action.MergeSourceDirectories,
            action.MergeSourceDirectoryCaptureComplete)).ToArray();
        var definition = new TransferQueueTaskDefinition(
            taskId,
            kind,
            new SelectionResult(selection.FullPaths, selection.HasMarkedSelection),
            destinationDirectory,
            CreateDestinationDirectory: false,
            Actions: planActions,
            Origin: _operationStartReservation?.Origin,
            RecordDragCopyUndo: recordDragCopyUndo,
            CompletionCallback: null,
            RegisteredAt: DateTimeOffset.UtcNow,
            IsImmediateOperation: true,
            OperationNameOverride: operationName,
            PasteClipboard: pasteClipboard is { } clipboard
                ? clipboard with { Paths = Array.AsReadOnly(clipboard.Paths.ToArray()) }
                : null);
        lock (_transferQueueRunnerSync)
        {
            if (Volatile.Read(ref _transferQueueShutdownRequested) != 0
                || !_transferQueue.TryStartImmediateOperation(definition, out TransferQueueTaskState? task, out cancellationToken)
                || task is null)
            {
                attempt = 0;
                cancellationToken = CancellationToken.None;
                return false;
            }

            _activeImmediateTransferCompletions[taskId] = (
                new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously),
                Volatile.Read(ref _operationStartReservation));
            attempt = task.Attempt;
            return true;
        }
    }

    private void CompleteImmediateTransferCompletion(Guid taskId)
    {
        TaskCompletionSource<object?>? completion = null;
        lock (_transferQueueRunnerSync)
        {
            if (_activeImmediateTransferCompletions.Remove(taskId, out var tracked))
            {
                completion = tracked.Completion;
            }
        }

        completion?.TrySetResult(null);
    }

    private static IFileOperationUiPort CreateTransferQueueUiDispatchProxy(IFileOperationUiPort target)
    {
        IFileOperationUiPort proxy = DispatchProxy.Create<IFileOperationUiPort, TransferQueueUiDispatchProxy>();
        TransferQueueUiDispatchProxy dispatch = (TransferQueueUiDispatchProxy)(object)proxy;
        dispatch.Target = target;
        dispatch.UiContext = SynchronizationContext.Current;
        return proxy;
    }

    private void CompleteImmediateTransferTracking(
        Guid taskId,
        FileOperationResult result,
        string message,
        string presentationMessage)
        => _transferQueue.Complete(taskId, result, message, presentationMessage);

    private FileOperationResult WithTransferCompletionMessage(
        FileOperationResult result,
        string message,
        string presentationMessage)
        => new(
            result.OperationName,
            result.ExitStatus,
            result.SuccessCount,
            result.TotalCount,
            result.NextFocusTarget,
            result.DestinationDir,
            result.ShouldClearPreview,
            result.ShouldClearMarks,
            message,
            result.SkipCount,
            result.FailCount,
            presentationCustomMessage: presentationMessage);

    private string BuildTransferCompletionMessage(
        FileOperationResult result,
        IReadOnlyCollection<FileOperationUndoRedoItem> transferUndoItems,
        Guid operationId,
        bool historyUpdateFailed,
        IReadOnlyCollection<TransferUndoRedoWarning> transferUndoWarnings,
        IReadOnlyCollection<TransferUndoRedoWarning> finalizationWarnings)
    {
        string message = !string.IsNullOrWhiteSpace(result.CustomMessage)
            ? result.CustomMessage
            : FileOperationPresentationHelper.GetOperationResultLogMessage(result);
        int undoableHistoryItems = !historyUpdateFailed
            && _undoRedo.TryPeekUndo(out FileOperationUndoRedoBatch recordedUndo)
            && recordedUndo.OperationId == operationId
                ? recordedUndo.Items.Count(IsUndoableTransferHistoryItem)
                : 0;
        int overwrittenItems = transferUndoItems.Count(item => item.TransferWasOverwritten);
        int unavailableItems = transferUndoItems.Count(item =>
            !item.TransferWasOverwritten
            && item.TransferUndoUnavailable
            && item.TransferKind is TransferItemKind.Copy or TransferItemKind.Move);

        bool hasUndoEntry = _undoRedo.TryPeekUndo(out FileOperationUndoRedoBatch nextUndo);
        bool currentOperationIsNextUndo = hasUndoEntry && nextUndo.OperationId == operationId;
        bool previousOperationIsNextUndo = hasUndoEntry && !currentOperationIsNextUndo;
        var details = new List<string>();
        // transferUndoItems describes possible inverses, not a batch accepted by
        // the Undo stack. On a history update failure, the finalization warning is
        // the only reliable statement about Undo availability.
        if (!historyUpdateFailed && undoableHistoryItems > 0 && (overwrittenItems > 0 || unavailableItems > 0))
        {
            details.Add($"元に戻せる履歴項目 {undoableHistoryItems}件");
        }
        else if (!historyUpdateFailed && undoableHistoryItems == 0 && (overwrittenItems > 0 || unavailableItems > 0))
        {
            if (previousOperationIsNextUndo)
            {
                details.Add("今回の操作に元に戻せる項目はありません。次のUndoは以前の操作が対象です。");
            }
            else if (!currentOperationIsNextUndo)
            {
                details.Add("今回の操作は元に戻せません。");
            }
        }
        if (overwrittenItems > 0)
        {
            details.Add($"上書き {overwrittenItems}件は対象外");
        }
        if (unavailableItems > 0)
        {
            details.Add($"安全な逆操作情報が不足する履歴項目 {unavailableItems}件は対象外");
        }

        if (transferUndoWarnings.Count > 0)
        {
            details.Add(transferUndoWarnings.First().ResultMessage);
        }
        details.AddRange(finalizationWarnings
            .Where(warning => !string.IsNullOrWhiteSpace(warning.ResultMessage))
            .DistinctBy(warning => warning.ResultMessage, StringComparer.Ordinal)
            .Select(warning => warning.ResultMessage));
        return details.Count == 0
            ? message
            : $"{message}（{string.Join("／", details)}）";
    }

    private string BuildTransferCompletionPresentationMessage(
        FileOperationResult result,
        IReadOnlyCollection<FileOperationUndoRedoItem> transferUndoItems,
        Guid operationId,
        bool historyUpdateFailed,
        IReadOnlyCollection<TransferUndoRedoWarning> transferUndoWarnings,
        IReadOnlyCollection<TransferUndoRedoWarning> finalizationWarnings)
    {
        FileOperationResult summaryResult = new(
            result.OperationName,
            result.ExitStatus,
            result.SuccessCount,
            result.TotalCount,
            result.NextFocusTarget,
            result.DestinationDir,
            result.ShouldClearPreview,
            result.ShouldClearMarks,
            skipCount: result.SkipCount,
            failCount: result.FailCount);
        string message = !string.IsNullOrWhiteSpace(result.CustomMessage)
            && string.IsNullOrWhiteSpace(result.PresentationCustomMessage)
                ? result.CustomMessage
                : FileOperationPresentationHelper.GetOperationResultStatusMessage(summaryResult);
        int undoableHistoryItems = !historyUpdateFailed
            && _undoRedo.TryPeekUndo(out FileOperationUndoRedoBatch recordedUndo)
            && recordedUndo.OperationId == operationId
                ? recordedUndo.Items.Count(IsUndoableTransferHistoryItem)
                : 0;
        int overwrittenItems = transferUndoItems.Count(item => item.TransferWasOverwritten);
        int unavailableItems = transferUndoItems.Count(item =>
            !item.TransferWasOverwritten
            && item.TransferUndoUnavailable
            && item.TransferKind is TransferItemKind.Copy or TransferItemKind.Move);
        bool hasUndoEntry = _undoRedo.TryPeekUndo(out FileOperationUndoRedoBatch nextUndo);
        bool currentOperationIsNextUndo = hasUndoEntry && nextUndo.OperationId == operationId;
        bool previousOperationIsNextUndo = hasUndoEntry && !currentOperationIsNextUndo;
        var details = new List<string>();
        if (!string.IsNullOrWhiteSpace(result.PresentationCustomMessage))
        {
            details.Add(result.PresentationCustomMessage);
        }
        if (!historyUpdateFailed && undoableHistoryItems > 0 && (overwrittenItems > 0 || unavailableItems > 0))
        {
            details.Add(UiText.Format(
                "application.file_operation.transfer_completion.undoable_history_available",
                undoableHistoryItems));
        }
        else if (!historyUpdateFailed && undoableHistoryItems == 0 && (overwrittenItems > 0 || unavailableItems > 0))
        {
            if (previousOperationIsNextUndo)
            {
                details.Add(UiText.Get("application.file_operation.transfer_completion.no_undo_but_previous"));
            }
            else if (!currentOperationIsNextUndo)
            {
                details.Add(UiText.Get("application.file_operation.transfer_completion.no_undo_available"));
            }
        }
        if (overwrittenItems > 0)
        {
            details.Add(UiText.Format(
                "application.file_operation.transfer_completion.overwritten_excluded",
                overwrittenItems));
        }
        if (unavailableItems > 0)
        {
            details.Add(UiText.Format(
                "application.file_operation.transfer_completion.unsafe_inverse_excluded",
                unavailableItems));
        }
        if (transferUndoWarnings.Count > 0)
        {
            details.Add(transferUndoWarnings.First().PresentationMessage);
        }
        details.AddRange(finalizationWarnings
            .Where(warning => !string.IsNullOrWhiteSpace(warning.PresentationMessage))
            .DistinctBy(warning => warning.ResultMessage, StringComparer.Ordinal)
            .Select(warning => warning.PresentationMessage));
        return details.Count == 0
            ? message
            : UiText.Format(
                "application.file_operation.transfer_completion.details",
                message,
                string.Join(UiText.Get("application.file_operation.transfer_completion.details_separator"), details));
    }

    private bool FinalizeTransferHistory(
        bool isMove,
        IReadOnlyCollection<FileOperationUndoRedoItem> transferUndoItems,
        Guid operationId,
        bool isPartialCancellation,
        bool mutationObserved,
        int successCount,
        ICollection<TransferUndoRedoWarning> finalizationWarnings,
        bool recordDragCopyUndo = false)
    {
        bool hasUndoAction = transferUndoItems.Any(IsUndoableTransferHistoryItem);
        bool mutationMayHaveOccurred = mutationObserved || successCount > 0;

        if (transferUndoItems.Count > 0)
        {
            try
            {
                _undoRedo.RecordBatch(
                    GetTransferUndoBatchOperation(isMove, transferUndoItems, recordDragCopyUndo),
                    transferUndoItems,
                    isPartialCancellation,
                    operationId);
                return false;
            }
            catch (Exception ex)
            {
                bool operationWasRecorded = _undoRedo.TryPeekUndo(out FileOperationUndoRedoBatch currentUndo)
                    && currentUndo.OperationId == operationId;
                if (operationWasRecorded)
                {
                    finalizationWarnings.Add(new TransferUndoRedoWarning(
                        "Undo履歴は記録されましたが、履歴通知に失敗しました。",
                        UiText.Get("application.file_operation.transfer_completion.undo_recorded_notification_failed")));
                }
                else if (hasUndoAction)
                {
                    finalizationWarnings.Add(new TransferUndoRedoWarning(
                        "Undo/Redo履歴を確定できませんでした。",
                        UiText.Get("application.file_operation.transfer_completion.undo_history_commit_failed")));
                }
                else
                {
                    finalizationWarnings.Add(new TransferUndoRedoWarning(
                        "転送履歴の変更通知に失敗しました。",
                        UiText.Get("application.file_operation.transfer_completion.transfer_history_notification_failed")));
                }

                TryLogTransferFinalizationError("FileOperation transfer history update failed.", ex);
                bool historyUpdateFailed = hasUndoAction && !operationWasRecorded;
                if (mutationMayHaveOccurred && !operationWasRecorded)
                {
                    historyUpdateFailed |= TryInvalidateTransferRedo(finalizationWarnings);
                }
                return historyUpdateFailed;
            }
        }

        return mutationMayHaveOccurred
            && TryInvalidateTransferRedo(finalizationWarnings);
    }

    private bool TryInvalidateTransferRedo(ICollection<TransferUndoRedoWarning> finalizationWarnings)
    {
        if (!_undoRedo.CanRedo)
        {
            return false;
        }

        try
        {
            _undoRedo.InvalidateRedoForTransferMutation();
            return false;
        }
        catch (Exception ex)
        {
            bool redoWasInvalidated = !_undoRedo.CanRedo;
            finalizationWarnings.Add(redoWasInvalidated
                ? new TransferUndoRedoWarning(
                    "Redo履歴は無効化されましたが、履歴通知に失敗しました。",
                    UiText.Get("application.file_operation.transfer_completion.redo_invalidated_notification_failed"))
                : new TransferUndoRedoWarning(
                    "Redo履歴を無効化できませんでした。",
                    UiText.Get("application.file_operation.transfer_completion.redo_invalidation_failed")));
            TryLogTransferFinalizationError("FileOperation transfer Redo invalidation failed.", ex);
            return !redoWasInvalidated;
        }
    }

    private static bool IsUndoableTransferHistoryItem(FileOperationUndoRedoItem item)
        => !item.TransferWasOverwritten
            && !item.TransferUndoUnavailable
            && !item.TransferUndoSkipped
            && item.TransferKind is TransferItemKind.Copy or TransferItemKind.Move
            && !item.TransferIsUndone;

    private static void TryLogTransferFinalizationError(string message, Exception exception)
    {
        try
        {
            LogService.Error(message, exception);
        }
        catch
        {
            // Logging must not prevent queue, result, and operation finalization.
        }
    }

    public async Task CancelTransfersForShutdownAsync(IFileOperationUiPort ui)
    {
        Task? drainTask;
        lock (_transferQueueRunnerSync)
        {
            Interlocked.Exchange(ref _transferQueueShutdownRequested, 1);
            drainTask = Volatile.Read(ref _transferQueueRunnerActive) != 0
                ? Volatile.Read(ref _transferQueueDrainCompletion)?.Task
                : null;
        }

        foreach (Action callback in _transferQueue.CancelAllForShutdown())
        {
            NotifyCompletion(callback);
        }
        PublishTransferQueueChanged(ui, force: true);
        TryRefreshOperationUi(ui);

        if (drainTask is not null)
        {
            await drainTask.ConfigureAwait(true);
        }

        var observedReservations = new List<OperationStartReservation>();
        while (true)
        {
            Task[] immediateTasks;
            lock (_transferQueueRunnerSync)
            {
                if (_activeImmediateTransferCompletions.Count == 0)
                {
                    break;
                }

                immediateTasks = _activeImmediateTransferCompletions.Values
                    .Select(entry =>
                    {
                        if (entry.Reservation is not null)
                        {
                            observedReservations.Add(entry.Reservation);
                        }
                        return entry.Completion.Task;
                    })
                    .ToArray();
            }

            await Task.WhenAll(immediateTasks).ConfigureAwait(true);
        }

        if (observedReservations.Count > 0)
        {
            await Task.WhenAll(observedReservations.Distinct().Select(static reservation => reservation.Completion.Task))
                .ConfigureAwait(true);
        }
    }

    public void SetClipboardBusy(bool value) => _fileState.IsClipboardBusy = value;

    public bool RequestCancellation()
    {
        CancellationTokenSource? cts = _fileState.Ui.Cts;
        if (cts == null)
        {
            return false;
        }

        if (!_fileState.Ui.CanCancel)
        {
            return false;
        }

        if (!cts.IsCancellationRequested)
        {
            _fileState.Ui.CancelRequestedTimestamp = Stopwatch.GetTimestamp();
            _activeManagedTrashDeleteDiagnostics?.Record("CancelRequestEntered");
            cts.Cancel();
            _activeManagedTrashDeleteDiagnostics?.UpdateCancellationRequested(cts.IsCancellationRequested);
            _activeManagedTrashDeleteDiagnostics?.Record("CancelSignalCompleted");
            _activeManagedTrashDeleteDiagnostics?.Record("CancelRequested");
        }
        return true;
    }

    public FileOperationCancellationRequest RequestActiveCancellation()
    {
        string operationName = _fileState.Ui.ActiveOperationName ?? "ファイル操作";

        if (_transferQueue.TryGetRunningTask(out Guid runningTaskId, out string transferOperationName, out bool cancelAccepted, out int attempt))
        {
            if (cancelAccepted)
            {
                return new FileOperationCancellationRequest(
                    FileOperationCancellationRequestStatus.AlreadyRequested,
                    transferOperationName);
            }
            if (_transferQueue.Cancel(runningTaskId, out Action? queuedCompletion, attempt))
            {
                if (queuedCompletion is not null)
                {
                    NotifyCompletion(queuedCompletion);
                }
                return new FileOperationCancellationRequest(
                    FileOperationCancellationRequestStatus.Requested,
                    transferOperationName);
            }
            return new FileOperationCancellationRequest(
                _transferQueue.TryGetRunningTask(out _, out _, out bool acceptedAfterRace, out _) && acceptedAfterRace
                    ? FileOperationCancellationRequestStatus.AlreadyRequested
                    : FileOperationCancellationRequestStatus.NotCancelable,
                transferOperationName);
        }

        if (!_fileState.IsClipboardBusy && !_fileState.IsUndoRedoBusy)
        {
            return new FileOperationCancellationRequest(
                FileOperationCancellationRequestStatus.Inactive,
                operationName);
        }

        if (!_fileState.IsClipboardBusy)
        {
            return new FileOperationCancellationRequest(
                FileOperationCancellationRequestStatus.NotCancelable,
                operationName);
        }

        CancellationTokenSource? cts = _fileState.Ui.Cts;
        if (cts is null || !_fileState.Ui.CanCancel)
        {
            return new FileOperationCancellationRequest(
                FileOperationCancellationRequestStatus.NotCancelable,
                operationName);
        }

        if (cts.IsCancellationRequested)
        {
            return new FileOperationCancellationRequest(
                FileOperationCancellationRequestStatus.AlreadyRequested,
                operationName);
        }

        if (RequestCancellation())
        {
            return new FileOperationCancellationRequest(
                FileOperationCancellationRequestStatus.Requested,
                operationName);
        }

        if (!_fileState.IsClipboardBusy && !_fileState.IsUndoRedoBusy)
        {
            return new FileOperationCancellationRequest(
                FileOperationCancellationRequestStatus.Inactive,
                operationName);
        }

        return new FileOperationCancellationRequest(
            _fileState.Ui.Cts?.IsCancellationRequested == true
                ? FileOperationCancellationRequestStatus.AlreadyRequested
                : FileOperationCancellationRequestStatus.NotCancelable,
            operationName);
    }

    public void RefreshTransferQueue(IFileOperationUiPort ui)
        => PublishTransferQueueChanged(ui, force: true);

    public void RecordTransferQueueUiTerminalApplied(Guid taskId, int attempt)
        => _transferQueue.RecordUiTerminalApplied(taskId, attempt);

    public bool RegisterTransferDraft(FileOperationCommandRequest request, IFileOperationUiPort ui)
    {
        if (request.Kind is not (FileOperationCommandKind.Copy or FileOperationCommandKind.Move)
            || _viewerState.Mode != ViewerApplicationMode.Browser
            || IsTransferQueueShuttingDown)
        {
            return false;
        }

        request = CaptureOperationOrigin(request, ui);
        if (request.Origin is not { } capturedOrigin)
        {
            return false;
        }
        if (capturedOrigin.IsReadOnly)
        {
            ui.ShowStatus(BuildReadOnlyBlockedMessage(request.Kind));
            return true;
        }

        SelectionResult selection = ResolveSelection(request.SelectionSnapshot, ui);
        if (selection.Count == 0)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.registration_targets_empty"));
            return true;
        }
        if (!TryResolveMultiMarkSelectionAction(
                UiText.Get(request.Kind == FileOperationCommandKind.Move
                    ? "application.file_operation.operation.registration.move"
                    : "application.file_operation.operation.registration.copy"),
                UiText.Get("application.file_operation.status.transfer_registration_cancelled"),
                selection,
                ui,
                out selection,
                capturedOrigin))
        {
            return true;
        }

        FileOperationOriginSnapshot origin = CloneOrigin(capturedOrigin with
        {
            Selection = new SelectionResult(selection.FullPaths, selection.HasMarkedSelection)
        });
        TransferQueueDraftTarget[] targets = selection.FullPaths
            .Select(path => new TransferQueueDraftTarget(
                path,
                origin,
                origin.MarkedPaths.Contains(path, StringComparer.OrdinalIgnoreCase)))
            .ToArray();
        string operation = request.Kind == FileOperationCommandKind.Move ? "移動" : "コピー";
        Guid draftId = Guid.NewGuid();
        if (!_transferQueue.TryCreateDraft(
                draftId,
                request.Kind,
                targets,
                request.RecordDragCopyUndo,
                string.Empty,
                destinationNeedsCreate: false,
                out TransferQueueTaskView? created)
            || created is null)
        {
            ui.ShowStatus(UiText.Format(
                "application.file_operation.status.registration_create_failed_operation",
                GetFileOperationCommandLabel(request.Kind)));
            return true;
        }
        PublishTransferQueueChanged(ui, force: true);
        TransferRegistrationInputSession session = TryGetDraftSession(
            created.Id,
            TransferRegistrationReturnTarget.Browser,
            out TransferRegistrationInputSession? resolved)
            && resolved is not null
            ? resolved
            : new TransferRegistrationInputSession(
                Guid.NewGuid(), created.Id, created.DraftGeneration, request.Kind, targets, string.Empty, false,
                request.RecordDragCopyUndo, TransferRegistrationReturnTarget.Browser);
        ui.ShowStatus(UiText.Format(
            "application.file_operation.status.registration_created_operation",
            GetFileOperationCommandLabel(request.Kind)));
        ui.ShowTransferRegistration(session);
        ui.RefreshOperationUi();
        return true;
    }

    public bool CreateManagerTransferDraft(
        FileOperationCommandKind kind,
        IReadOnlyList<string>? externalPaths,
        IFileOperationUiPort ui)
    {
        if (kind is not (FileOperationCommandKind.Copy or FileOperationCommandKind.Move)
            || IsTransferQueueShuttingDown)
        {
            return false;
        }

        string[] requestedPaths = externalPaths?.Where(static path => !string.IsNullOrWhiteSpace(path)).ToArray()
            ?? Array.Empty<string>();
        var targets = new List<TransferQueueDraftTarget>(requestedPaths.Length);
        foreach (string path in requestedPaths)
        {
            try
            {
                targets.Add(new TransferQueueDraftTarget(Path.GetFullPath(path.Trim()), null, false));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                ui.ShowStatus(UiText.Format("application.file_operation.status.invalid_target_path_skipped", path));
            }
        }
        if (requestedPaths.Length > 0 && targets.Count == 0)
        {
            return true;
        }
        if (!TransferQueueApplicationCoordinator.TryNormalizeDraftTargets(targets, out TransferQueueDraftTarget[] normalizedTargets))
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.registration_targets_unverified"));
            return true;
        }
        if (normalizedTargets.Length == 0)
        {
            var emptySession = new TransferRegistrationInputSession(
                Guid.NewGuid(), null, null, kind,
                normalizedTargets,
                string.Empty,
                false,
                RecordDragCopyUndo: false,
                TransferRegistrationReturnTarget.TransferQueueManager);
            ui.ShowTransferRegistration(emptySession);
            ui.ShowStatus(UiText.Get("application.file_operation.status.registration_opened"));
            ui.RefreshOperationUi();
            return true;
        }

        Guid draftId = Guid.NewGuid();
        if (!_transferQueue.TryCreateDraft(
                draftId,
                kind,
                normalizedTargets,
                recordDragCopyUndo: false,
                string.Empty,
                destinationNeedsCreate: false,
                out TransferQueueTaskView? created)
            || created is null)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.registration_create_failed"));
            return true;
        }
        PublishTransferQueueChanged(ui, force: true);
        TransferRegistrationInputSession session = TryGetDraftSession(
            created.Id,
            TransferRegistrationReturnTarget.TransferQueueManager,
            out TransferRegistrationInputSession? resolved)
            && resolved is not null
            ? resolved
            : new TransferRegistrationInputSession(
                Guid.NewGuid(), created.Id, created.DraftGeneration, kind,
                normalizedTargets,
                string.Empty,
                false,
                RecordDragCopyUndo: false,
                TransferRegistrationReturnTarget.TransferQueueManager);
        ui.ShowTransferRegistration(session);
        ui.ShowStatus(UiText.Format("application.file_operation.status.draft_targets_registered", normalizedTargets.Length));
        ui.RefreshOperationUi();
        return true;
    }

    public bool AddBrowserSelectionToRegisteredDraft(
        Guid taskId,
        IFileOperationUiPort ui,
        SelectionResult? selectionSnapshot = null,
        int? expectedGeneration = null)
    {
        if (_viewerState.Mode != ViewerApplicationMode.Browser)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.browser_must_be_active"));
            return false;
        }
        FileOperationCommandKind kind = _transferQueue.TryGetDraft(taskId, out TransferQueueDraftState? current)
            ? current!.Kind
            : FileOperationCommandKind.Copy;
        FileOperationCommandRequest request = CaptureOperationOrigin(
            new FileOperationCommandRequest(kind, selectionSnapshot),
            ui);
        if (request.Origin is not { } capturedOrigin)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.browser_targets_unavailable"));
            return false;
        }
        if (capturedOrigin.IsReadOnly)
        {
            ui.ShowStatus(BuildReadOnlyBlockedMessage(kind));
            return false;
        }
        SelectionResult selection = ResolveSelection(request.SelectionSnapshot, ui);
        if (selection.Count == 0)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.browser_add_targets_missing"));
            return false;
        }
        if (!TryResolveMultiMarkSelectionAction(
                UiText.Get("application.file_operation.operation.add_to_registered_task"),
                UiText.Get("application.file_operation.status.registered_targets_add_cancelled"),
                selection,
                ui,
                out selection,
                capturedOrigin))
        {
            return false;
        }

        FileOperationOriginSnapshot origin = CloneOrigin(capturedOrigin with
        {
            Selection = new SelectionResult(selection.FullPaths, selection.HasMarkedSelection)
        });
        TransferQueueDraftTarget[] targets = selection.FullPaths
            .Select(path => new TransferQueueDraftTarget(path, origin, origin.MarkedPaths.Contains(path, StringComparer.OrdinalIgnoreCase)))
            .ToArray();
        return OpenRegisteredDraftEditor(
            taskId,
            expectedGeneration,
            TransferRegistrationReturnTarget.TransferQueueManager,
            ui,
            targets);
    }

    public bool AddExternalTargetsToRegisteredDraft(
        Guid taskId,
        IReadOnlyList<string> paths,
        IFileOperationUiPort ui,
        int? expectedGeneration = null)
    {
        var targets = new List<TransferQueueDraftTarget>();
        foreach (string path in paths.Where(static path => !string.IsNullOrWhiteSpace(path)))
        {
            try
            {
                targets.Add(new TransferQueueDraftTarget(Path.GetFullPath(path.Trim()), null, false));
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                ui.ShowStatus(UiText.Format("application.file_operation.status.target_add_invalid", path));
                return false;
            }
        }
        return OpenRegisteredDraftEditor(
            taskId,
            expectedGeneration,
            TransferRegistrationReturnTarget.TransferQueueManager,
            ui,
            targets);
    }

    public bool RemoveRegisteredDraftTargets(Guid taskId, IReadOnlyCollection<string> paths, IFileOperationUiPort ui)
    {
        bool changed = _transferQueue.TryRemoveDraftTargets(taskId, paths, out _);
        if (changed)
        {
            PublishTransferQueueChanged(ui, force: true);
            ui.RefreshTransferRegistration(taskId);
        }
        return changed;
    }

    public bool SetRegisteredDraftKind(Guid taskId, FileOperationCommandKind kind, IFileOperationUiPort ui)
    {
        bool changed = _transferQueue.TrySetDraftOptions(taskId, kind, null, null, out TransferQueueTaskView? updated);
        if (!changed)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.registration_operation_mode_conflict"));
            return false;
        }
        PublishTransferQueueChanged(ui, force: true);
        ui.RefreshTransferRegistration(taskId);
        if (updated is not null)
        {
            ui.ShowStatus(UiText.Format(
                "application.file_operation.status.transfer_mode_changed",
                GetFileOperationCommandLabel(kind)));
        }
        return true;
    }

    public bool SetRegisteredDraftDestination(
        Guid taskId,
        string destination,
        IFileOperationUiPort ui,
        int? expectedGeneration = null)
    {
        if (!_transferQueue.TryGetDraft(taskId, out TransferQueueDraftState? draft) || draft is null)
        {
            return false;
        }
        if (expectedGeneration is { } generation && draft.Generation != generation)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.registration_execution_changed"));
            return false;
        }
        string normalized = _browser.NormalizeDestinationDirectory(destination);
        string originPath = draft.Targets.Select(target => target.Origin?.CurrentPath).FirstOrDefault(path => !string.IsNullOrWhiteSpace(path))
            ?? _browser.CurrentPath;
        string? error = FileOperationPresentationHelper.GetDestinationPathErrorMessage(destination, originPath, normalized, draft.Kind);
        if (!string.IsNullOrWhiteSpace(error))
        {
            ui.ShowDestinationPathError(error);
            return false;
        }
        bool needsCreate = !Directory.Exists(normalized);
        bool changed = _transferQueue.TrySetDraftOptions(
            taskId, null, normalized, needsCreate, out _, expectedGeneration: draft.Generation);
        if (changed)
        {
            PublishTransferQueueChanged(ui, force: true);
            ui.RefreshTransferRegistration(taskId);
        }
        return changed;
    }

    public bool ExecuteRegisteredDraftFromDialog(
        Guid taskId,
        int expectedGeneration,
        string destination,
        IFileOperationUiPort ui)
    {
        if (!_transferQueue.TryGetDraft(taskId, out TransferQueueDraftState? draft)
            || draft is null
            || draft.Generation != expectedGeneration)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.registration_execution_changed"));
            return true;
        }
        if (string.IsNullOrWhiteSpace(destination))
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.destination_required"));
            return true;
        }
        return ExecuteRegisteredDrafts(
            [taskId],
            ui,
            [new TransferQueueDraftExecutionInput(taskId, expectedGeneration, destination)]);
    }

    public bool HoldRegisteredDraftFromDialog(
        Guid taskId,
        int expectedGeneration,
        string? destination,
        IFileOperationUiPort ui)
    {
        if (!_transferQueue.TryGetDraft(taskId, out TransferQueueDraftState? draft)
            || draft is null
            || draft.Generation != expectedGeneration)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.registration_hold_changed"));
            return true;
        }
        if (destination is not null && string.IsNullOrWhiteSpace(destination))
        {
            if (!_transferQueue.TrySetDraftOptions(
                    taskId,
                    kind: null,
                    destinationDirectory: string.Empty,
                    destinationNeedsCreate: false,
                    out _,
                    expectedGeneration: expectedGeneration))
            {
                ui.ShowStatus(UiText.Get("application.file_operation.status.registration_hold_changed"));
                return true;
            }
        }
        else if (destination is not null
            && !SetRegisteredDraftDestination(taskId, destination, ui, expectedGeneration))
        {
            return true;
        }
        return HoldRegisteredDraft(taskId, ui);
    }

    public bool HoldRegisteredDraft(Guid taskId, IFileOperationUiPort ui)
    {
        if (!_transferQueue.TryHoldDraft(taskId))
        {
            return false;
        }
        ui.CloseTransferRegistration(taskId);
        ui.ShowStatus(UiText.Get("application.file_operation.status.registration_held"));
        PublishTransferQueueChanged(ui, force: true);
        return true;
    }

    public bool RequestRegisteredDraftDestination(Guid taskId, string? initialDestination, IFileOperationUiPort ui)
    {
        if (!_transferQueue.TryGetDraft(taskId, out TransferQueueDraftState? draft) || draft is null)
        {
            return false;
        }
        SelectionResult selection = new(draft.Targets.Select(target => target.SourcePath), draft.Targets.Any(target => target.HasMarkedOrigin));
        string currentPath = !string.IsNullOrWhiteSpace(initialDestination)
            ? initialDestination
            : !string.IsNullOrWhiteSpace(draft.DestinationDirectory)
                ? draft.DestinationDirectory
                : draft.Targets.Select(target => target.Origin?.CurrentPath).FirstOrDefault(path => !string.IsNullOrWhiteSpace(path))
                    ?? _browser.CurrentPath;
        string operation = draft.Kind == FileOperationCommandKind.Move ? "移動" : "コピー";
        string? input = ui.RequestDestinationDirectory(new FileOperationDestinationDialogOptions(
            operation,
            currentPath,
            BuildSelectionSummaryText(selection),
            BuildSelectionOutsideCurrentDirectoryWarning(selection, currentPath),
            _settings.GetDirectoryMoveHistory()))?.DestinationDirectory;
        if (string.IsNullOrWhiteSpace(input)) return false;
        return SetRegisteredDraftDestination(taskId, input, ui);
    }

    public bool DeleteRegisteredDraft(Guid taskId, IFileOperationUiPort ui)
    {
        return DeleteRegisteredDrafts([taskId], expectedGenerations: null, ui);
    }

    public bool DeleteRegisteredDrafts(
        IReadOnlyCollection<Guid> taskIds,
        IReadOnlyDictionary<Guid, int>? expectedGenerations,
        IFileOperationUiPort ui,
        IReadOnlyDictionary<Guid, int>? stoppedAttempts = null)
    {
        if (!_transferQueue.TryDeleteRegisteredDrafts(taskIds, expectedGenerations, stoppedAttempts, out TransferQueueActionRejectionReason rejectionReason))
        {
            bool rejectionKeepsStopDecision = rejectionReason is TransferQueueActionRejectionReason.MoveCleanupPending
                or TransferQueueActionRejectionReason.MoveCheckpointMayContainCommittedMutation
                or TransferQueueActionRejectionReason.CopyCheckpointUncertain;
            if (stoppedAttempts is { Count: 1 } && rejectionKeepsStopDecision)
            {
                KeyValuePair<Guid, int> stopped = stoppedAttempts.Single();
                bool decisionResolved = ResolveRejectedStopDecision(stopped.Key, stopped.Value, ui);
                ui.ShowStatus(BuildStoppedActionRejectionMessage(rejectionReason, decisionResolved));
            }
            else
            {
                ui.ShowStatus(BuildStoppedActionRejectionMessage(rejectionReason, decisionResolved: false));
                if (stoppedAttempts is { Count: > 0 })
                {
                    PublishTransferQueueChanged(ui, force: true);
                }
            }
            return false;
        }

        PublishTransferQueueChanged(ui, force: true);
        if (stoppedAttempts is { Count: > 0 })
        {
            StartTransferQueue(ui);
        }
        return true;
    }

    public bool TryGetDraftSession(
        Guid taskId,
        TransferRegistrationReturnTarget returnTarget,
        out TransferRegistrationInputSession? session)
    {
        session = null;
        if (!_transferQueue.TryGetDraft(taskId, out TransferQueueDraftState? draft)
            || draft is null
            || _transferQueue.Snapshot().Any(task => task.Id == taskId && task.Status != TransferQueueTaskStatus.Registered))
        {
            return false;
        }

        session = new TransferRegistrationInputSession(
            Guid.NewGuid(),
            draft.Id,
            draft.Generation,
            draft.Kind,
            draft.Targets.ToArray(),
            draft.DestinationDirectory,
            draft.DestinationNeedsCreate,
            draft.RecordDragCopyUndo,
            returnTarget);
        return true;
    }

    public bool OpenRegisteredDraftEditor(
        Guid taskId,
        int? expectedGeneration,
        TransferRegistrationReturnTarget returnTarget,
        IFileOperationUiPort ui,
        IReadOnlyList<TransferQueueDraftTarget>? additionalTargets = null)
    {
        if (!_transferQueue.TryGetDraft(taskId, out TransferQueueDraftState? draft)
            || draft is null
            || _transferQueue.Snapshot().Any(task => task.Id == taskId && task.Status != TransferQueueTaskStatus.Registered)
            || (expectedGeneration is { } generation && draft.Generation != generation))
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.registration_selection_changed"));
            return false;
        }
        if (additionalTargets is { Count: > 0 })
        {
            if (!TransferQueueApplicationCoordinator.TryNormalizeDraftTargets(
                    draft.Targets.Concat(additionalTargets), out TransferQueueDraftTarget[] normalizedTargets))
            {
                ui.ShowStatus(UiText.Get("application.file_operation.status.registration_target_add_unverified"));
                return false;
            }
            if (!normalizedTargets.SequenceEqual(draft.Targets))
            {
                if (!_transferQueue.TryUpdateDraft(
                        taskId,
                        draft.Generation,
                        draft.Kind,
                        normalizedTargets,
                        draft.DestinationDirectory,
                        draft.DestinationNeedsCreate,
                        out TransferQueueTaskView? updated)
                    || updated is null)
                {
                    ui.ShowStatus(UiText.Get("application.file_operation.status.registration_target_add_changed"));
                    return false;
                }
                PublishTransferQueueChanged(ui, force: true);
            ui.ShowStatus(UiText.Format(
                "application.file_operation.status.registration_target_count_updated",
                normalizedTargets.Length));
            }
        }
        if (!TryGetDraftSession(taskId, returnTarget, out TransferRegistrationInputSession? session)
            || session is null)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.registration_selection_changed"));
            return false;
        }
        ui.ShowTransferRegistration(session);
        return true;
    }

    public bool CommitTransferRegistration(TransferRegistrationInputSession session, IFileOperationUiPort ui)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.SessionId == Guid.Empty
            || session.Kind is not (FileOperationCommandKind.Copy or FileOperationCommandKind.Move))
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.registered_task_content_unverified"));
            return false;
        }
        if (session.TaskId is null && session.Targets.Count == 0)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.registration_targets_missing"));
            return false;
        }

        if (!TransferQueueApplicationCoordinator.TryNormalizeDraftTargets(session.Targets, out TransferQueueDraftTarget[] normalizedTargets))
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.registered_task_targets_unverified"));
            return false;
        }

        if (session.TaskId is { } taskId
            && (session.DraftGeneration is not { } expectedGeneration
                || !_transferQueue.TryGetDraft(taskId, out TransferQueueDraftState? current)
                || current is null
                || current.Generation != expectedGeneration
                || _transferQueue.Snapshot().Any(task => task.Id == taskId && task.Status != TransferQueueTaskStatus.Registered)))
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.registration_commit_changed_preserved"));
            return false;
        }

        string normalizedDestination = string.Empty;
        bool destinationNeedsCreate = false;
        if (!string.IsNullOrWhiteSpace(session.DestinationDirectory))
        {
            try
            {
                normalizedDestination = _browser.NormalizeDestinationDirectory(session.DestinationDirectory.Trim());
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException or IOException)
            {
                ui.ShowDestinationPathError(UiText.Format(
                    "application.file_operation.destination.validation_failed",
                    exception.Message));
                return false;
            }
            string originPath = normalizedTargets
                .Select(target => target.Origin?.CurrentPath)
                .FirstOrDefault(path => !string.IsNullOrWhiteSpace(path))
                ?? _browser.CurrentPath;
            string? error = FileOperationPresentationHelper.GetDestinationPathErrorMessage(
                session.DestinationDirectory, originPath, normalizedDestination, session.Kind);
            if (!string.IsNullOrWhiteSpace(error))
            {
                ui.ShowDestinationPathError(error);
                return false;
            }
            destinationNeedsCreate = !Directory.Exists(normalizedDestination);
        }

        TransferQueueTaskView? committed = null;
        bool accepted = session.TaskId is { } existingTaskId
            ? session.DraftGeneration is { } baseGeneration
                && _transferQueue.TryUpdateDraft(
                    existingTaskId, baseGeneration, session.Kind, normalizedTargets,
                    normalizedDestination, destinationNeedsCreate, out committed)
            : _transferQueue.TryCreateDraft(
                session.SessionId, session.Kind, normalizedTargets, session.RecordDragCopyUndo,
                normalizedDestination, destinationNeedsCreate, out committed);
        if (!accepted || committed is null)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.registration_commit_invalid_preserved"));
            return false;
        }

        PublishTransferQueueChanged(ui, force: true);
        ui.ShowStatus(UiText.Get(session.TaskId is null
            ? "application.file_operation.status.registration_targets_added"
            : "application.file_operation.status.registration_updated"));
        ui.RefreshOperationUi();
        return true;
    }

    public bool CancelTransferRegistration(TransferRegistrationInputSession session, IFileOperationUiPort ui)
    {
        ArgumentNullException.ThrowIfNull(session);
        ui.CancelTransferRegistration(session);
        return true;
    }

    public bool MoveRegisteredDraft(Guid taskId, int offset, IFileOperationUiPort ui)
    {
        bool moved = _transferQueue.TryMoveDraft(taskId, offset);
        if (moved) PublishTransferQueueChanged(ui, force: true);
        return moved;
    }

    public bool ExecuteRegisteredDrafts(
        IReadOnlyCollection<Guid>? selectedIds,
        IFileOperationUiPort ui,
        IReadOnlyList<TransferQueueDraftExecutionInput>? draftExecutionInputs = null)
    {
        IReadOnlyList<Guid> ids = _transferQueue.RegisteredDraftsSnapshot()
            .Where(view => selectedIds is null || selectedIds.Contains(view.Id))
            .Select(view => view.Id)
            .ToArray();
        if (ids.Count == 0)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.no_registered_tasks_to_run"));
            return true;
        }

        Dictionary<Guid, TransferQueueDraftExecutionInput> executionInputs = new();
        if (draftExecutionInputs is not null)
        {
            foreach (TransferQueueDraftExecutionInput input in draftExecutionInputs)
            {
                if (!executionInputs.TryAdd(input.TaskId, input) || !ids.Contains(input.TaskId))
                {
                    ui.ShowStatus(UiText.Get("application.file_operation.status.batch_registration_changed"));
                    return true;
                }
            }
        }

        List<TransferQueueTaskDefinition> definitions = new(ids.Count);
        foreach (Guid id in ids)
        {
            if (!_transferQueue.TryGetDraft(id, out TransferQueueDraftState? draft) || draft is null)
            {
                ui.ShowStatus(UiText.Get("application.file_operation.status.batch_registration_changed"));
                return true;
            }
            if (draft.Targets.Count == 0)
            {
                ui.ShowStatus(UiText.Format(
                    "application.file_operation.status.batch_operation_targets_missing",
                    GetFileOperationCommandLabel(draft.Kind)));
                return true;
            }
            if (draft.Targets.Any(target => target.HasReadOnlyOrigin))
            {
                ui.ShowStatus(UiText.Get("application.file_operation.status.batch_readonly_source"));
                return true;
            }
            if (draft.Targets.Select(target => target.SourcePath).Distinct(StringComparer.OrdinalIgnoreCase).Count() != draft.Targets.Count)
            {
                ui.ShowStatus(UiText.Get("application.file_operation.status.batch_duplicate_targets"));
                return true;
            }

            string destinationInput;
            if (executionInputs.TryGetValue(id, out TransferQueueDraftExecutionInput? editorInput))
            {
                if (editorInput.DraftGeneration != draft.Generation)
                {
                    ui.ShowStatus(UiText.Get("application.file_operation.status.batch_registration_changed"));
                    return true;
                }
                destinationInput = editorInput.DestinationDirectory;
                if (string.IsNullOrWhiteSpace(destinationInput))
                {
                    ui.ShowStatus(UiText.Get("application.file_operation.status.destination_required"));
                    return true;
                }
            }
            else
            {
                destinationInput = draft.DestinationDirectory;
                if (string.IsNullOrWhiteSpace(destinationInput))
                {
                    SelectionResult selection = new(draft.Targets.Select(target => target.SourcePath), draft.Targets.Any(target => target.HasMarkedOrigin));
                    string operation = draft.Kind == FileOperationCommandKind.Move ? "移動" : "コピー";
                    string currentPath = draft.Targets.Select(target => target.Origin?.CurrentPath).FirstOrDefault(path => !string.IsNullOrWhiteSpace(path))
                        ?? _browser.CurrentPath;
                    destinationInput = ui.RequestDestinationDirectory(new FileOperationDestinationDialogOptions(
                        operation, currentPath, BuildSelectionSummaryText(selection),
                        BuildSelectionOutsideCurrentDirectoryWarning(selection, currentPath), _settings.GetDirectoryMoveHistory()))?.DestinationDirectory ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(destinationInput))
                    {
                        ui.ShowStatus(UiText.Get("application.file_operation.status.batch_destination_missing"));
                        return true;
                    }
                }
            }

            string normalizedDestination = _browser.NormalizeDestinationDirectory(destinationInput);
            string operationPath = draft.Targets.Select(target => target.Origin?.CurrentPath).FirstOrDefault(path => !string.IsNullOrWhiteSpace(path))
                ?? _browser.CurrentPath;
            string? destinationError = FileOperationPresentationHelper.GetDestinationPathErrorMessage(
                destinationInput, operationPath, normalizedDestination, draft.Kind);
            if (!string.IsNullOrWhiteSpace(destinationError))
            {
                ui.ShowDestinationPathError(destinationError);
                ui.ShowStatus(UiText.Get("application.file_operation.status.batch_invalid_destination"));
                return true;
            }
            bool needsCreate = !Directory.Exists(normalizedDestination);
            if (needsCreate && !ui.ConfirmCreateDirectory(normalizedDestination))
            {
                ui.ShowStatus(UiText.Get("application.file_operation.status.batch_destination_creation_unapproved"));
                return true;
            }

            TransferQueueDraftTarget[] targets = draft.Targets.ToArray();
            FileOperationOriginSnapshot? origin = targets.Select(target => target.Origin).FirstOrDefault(value => value.HasValue);
            SelectionResult taskSelection = new(targets.Select(target => target.SourcePath), targets.Any(target => target.HasMarkedOrigin));
            definitions.Add(new TransferQueueTaskDefinition(
                draft.Id,
                draft.Kind,
                taskSelection,
                normalizedDestination,
                needsCreate,
                Array.Empty<TransferPlanAction>(),
                origin,
                draft.RecordDragCopyUndo,
                null,
                draft.RegisteredAt,
                targets,
                draft.Generation,
                AllowDestinationOverrideForExecution: executionInputs.ContainsKey(id),
                OriginKind: TransferQueueTaskOrigin.ManagerRegistration));
        }

        if (!_transferQueue.TryPromoteDrafts(definitions, out _))
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.batch_registration_changed"));
            return true;
        }
        foreach (Guid id in ids)
        {
            ui.CloseTransferRegistration(id);
        }
        PublishTransferQueueChanged(ui, force: true);
        ui.RefreshOperationUi();
        StartTransferQueue(ui);
        return true;
    }

    public void Dispose() => _fileState.Dispose();

    private bool IsUncServerRootBlockedOperation(
        string? destinationDirectory,
        string? originCurrentPath = null)
    {
        string originPath = originCurrentPath ?? _browser.CurrentPath;
        if (NetworkPathResolutionPolicy.TryGetUncServerRoot(originPath, out _))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(destinationDirectory) &&
               NetworkPathResolutionPolicy.TryGetUncServerRoot(destinationDirectory, out _);
    }

    public bool TryStart(FileOperationCommandRequest request, IFileOperationUiPort ui)
    {
        if (IsUncServerRootBlockedOperation(request.DestinationDirectory, request.Origin?.CurrentPath))
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.unc_server_root_forbidden"));
            NotifyCompletion(request.CompletionCallback);
            return false;
        }

        if (request.Kind is FileOperationCommandKind.Copy or FileOperationCommandKind.Move)
        {
            return TryQueueTransfer(request, ui);
        }

        if (_viewerState.Mode != ViewerApplicationMode.Browser || !CommandBusyPolicy.CanStartFileOperation(IsBusy))
        {
            return false;
        }

        OperationStartReservation? reservation = TryReserveOperationStart();
        if (reservation == null)
        {
            return false;
        }

        bool executionOwnsReservation = false;
        try
        {
            request = CaptureExternalDropImportDestination(CaptureOperationOrigin(request, ui));
            if (request.Kind == FileOperationCommandKind.ClipboardCopyZip)
                request = request with { IncludeDragZipManifest = _settings.Value.FileOperations.IncludeDragZipManifest };
            reservation.Origin = request.Origin;
            if (IsReadOnlyBlocked(request.Kind))
            {
                ui.ShowStatus(BuildReadOnlyBlockedMessage(request.Kind));
                return false;
            }

            if (request.Kind != FileOperationCommandKind.ExternalDropImport)
            {
                ui.RefreshOperationUi();
            }
            _ = ExecuteAsync(request, ui, reservation);
            executionOwnsReservation = true;
            return true;
        }
        finally
        {
            if (!executionOwnsReservation)
            {
                ReleaseOperationStartReservation(reservation, ui);
            }
        }
    }

    public bool CancelTransferTask(
        Guid taskId,
        IFileOperationUiPort ui,
        int? expectedAttempt = null,
        bool requiresStopDecision = false)
    {
        if (!_transferQueue.Cancel(taskId, out Action? completedWhileQueued, expectedAttempt, requiresStopDecision))
        {
            return false;
        }

        if (completedWhileQueued is not null)
        {
            NotifyCompletion(completedWhileQueued);
        }
        PublishTransferQueueChanged(ui, force: true);
        ui.RefreshOperationUi();
        StartTransferQueue(ui);
        return true;
    }

    public bool AbortTransferTask(Guid taskId, int expectedAttempt, IFileOperationUiPort ui)
    {
        if (!_transferQueue.Abort(taskId, expectedAttempt, out TransferQueueActionRejectionReason rejectionReason))
        {
            bool rejectionKeepsStopDecision = rejectionReason is TransferQueueActionRejectionReason.MoveCleanupPending
                    or TransferQueueActionRejectionReason.MoveCheckpointMayContainCommittedMutation
                    or TransferQueueActionRejectionReason.CopyCheckpointUncertain;
            bool decisionResolved = rejectionKeepsStopDecision
                && ResolveRejectedStopDecision(taskId, expectedAttempt, ui);
            ui.ShowStatus(BuildStoppedActionRejectionMessage(rejectionReason, decisionResolved));
            return false;
        }

        PublishTransferQueueChanged(ui, force: true);
        ui.RefreshOperationUi();
        StartTransferQueue(ui);
        return true;
    }

    private static string BuildStoppedActionRejectionMessage(
        TransferQueueActionRejectionReason rejectionReason,
        bool decisionResolved)
        => rejectionReason switch
        {
            TransferQueueActionRejectionReason.QueueShuttingDown => UiText.Get("application.file_operation.status.rejection.queue_shutting_down"),
            TransferQueueActionRejectionReason.TaskNotFound => UiText.Get("application.file_operation.status.rejection.task_not_found"),
            TransferQueueActionRejectionReason.AttemptChanged => UiText.Get("application.file_operation.status.rejection.attempt_changed"),
            TransferQueueActionRejectionReason.TaskNotStopped => UiText.Get("application.file_operation.status.rejection.task_not_stopped"),
            TransferQueueActionRejectionReason.MoveCleanupPending => decisionResolved
                ? UiText.Get("application.file_operation.status.rejection.move_cleanup_pending_continue")
                : UiText.Get("application.file_operation.status.rejection.move_cleanup_pending_retained"),
            TransferQueueActionRejectionReason.MoveCheckpointMayContainCommittedMutation => decisionResolved
                ? UiText.Get("application.file_operation.status.rejection.move_checkpoint_committed_continue")
                : UiText.Get("application.file_operation.status.rejection.move_checkpoint_committed_retained"),
            TransferQueueActionRejectionReason.CopyCheckpointUncertain => decisionResolved
                ? UiText.Get("application.file_operation.status.rejection.copy_checkpoint_uncertain_continue")
                : UiText.Get("application.file_operation.status.rejection.copy_checkpoint_uncertain_retained"),
            TransferQueueActionRejectionReason.DraftNotFound => UiText.Get("application.file_operation.status.rejection.draft_not_found"),
            TransferQueueActionRejectionReason.DraftAlreadyPromoted => UiText.Get("application.file_operation.status.rejection.draft_already_promoted"),
            TransferQueueActionRejectionReason.DraftGenerationChanged => UiText.Get("application.file_operation.status.rejection.draft_generation_changed"),
            TransferQueueActionRejectionReason.InvalidSelection => UiText.Get("application.file_operation.status.rejection.invalid_selection"),
            _ => UiText.Get("application.file_operation.status.rejection.other")
        };

    public bool RetryTransferTask(Guid taskId, IFileOperationUiPort ui, int? expectedAttempt = null)
    {
        if (!_transferQueue.Retry(taskId, expectedAttempt))
        {
            if (expectedAttempt is { } attempt)
            {
                _ = ResolveRejectedStopDecision(taskId, attempt, ui);
            }
            return false;
        }

        PublishTransferQueueChanged(ui, force: true);
        ui.RefreshOperationUi();
        StartTransferQueue(ui);
        return true;
    }

    private bool ResolveRejectedStopDecision(Guid taskId, int attempt, IFileOperationUiPort ui)
    {
        if (!_transferQueue.ResolveStopDecisionAfterRejectedChoice(taskId, attempt))
        {
            return false;
        }

        PublishTransferQueueChanged(ui, force: true);
        ui.RefreshOperationUi();
        StartTransferQueue(ui);
        return true;
    }

    private bool TryQueueTransfer(FileOperationCommandRequest request, IFileOperationUiPort ui)
    {
        if (IsTransferQueueShuttingDown)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.app_closing_transfer_rejected"));
            NotifyCompletion(request.CompletionCallback);
            return false;
        }
        if (!CanAcceptTransferRequests)
        {
            if (_viewerState.Mode != ViewerApplicationMode.Browser)
            {
                return false;
            }

            ui.ShowStatus(UiText.Get("application.file_operation.status.transfer_operation_conflict"));
            NotifyCompletion(request.CompletionCallback);
            return true;
        }

        if (Interlocked.CompareExchange(ref _transferRegistrationActive, 1, 0) != 0)
        {
            return false;
        }

        bool enqueued = false;
        try
        {
            ui.RefreshOperationUi();
            return PrepareAndEnqueueTransfer(request, ui, out enqueued);
        }
        catch (Exception ex)
        {
            LogService.Error($"FileOperation transfer registration failed: {request.Kind}", ex);
            if (enqueued)
            {
                // The immutable task is already owned by the queue. Keep it executable and
                // do not signal completion before its operation result is known.
                try
                {
                    ui.ShowStatus(UiText.Get("application.file_operation.status.queue_refresh_failed_continuing"));
                }
                catch
                {
                    // A presentation failure must not orphan a registered transfer.
                }
                StartTransferQueue(ui);
                return true;
            }

            ui.ShowUnexpectedError(GetFileOperationCommandLabel(request.Kind), ex);
            NotifyCompletion(request.CompletionCallback);
            return true;
        }
        finally
        {
            _transferRegistrationOrigin = null;
            Interlocked.Exchange(ref _transferRegistrationActive, 0);
            ui.RefreshOperationUi();
        }
    }

    private bool PrepareAndEnqueueTransfer(
        FileOperationCommandRequest request,
        IFileOperationUiPort ui,
        out bool enqueued)
    {
        enqueued = false;
        request = CaptureExternalDropImportDestination(CaptureOperationOrigin(request, ui));
        _transferRegistrationOrigin = request.Origin;
        string operation = request.Kind == FileOperationCommandKind.Move ? "移動" : "コピー";
        if (request.Origin is not { } origin)
        {
            return false;
        }
        if (origin.IsReadOnly)
        {
            ui.ShowStatus(BuildReadOnlyBlockedMessage(request.Kind));
            NotifyCompletion(request.CompletionCallback);
            return true;
        }

        SelectionResult selection = ResolveSelection(request.SelectionSnapshot, ui);
        if (selection.Count == 0)
        {
            ui.ShowStatus(UiText.Format(
                "application.file_operation.status.operation_targets_missing",
                GetFileOperationCommandLabel(request.Kind)));
            NotifyCompletion(request.CompletionCallback);
            return true;
        }

        if (!TryResolveMultiMarkSelectionAction(
                GetFileOperationCommandLabel(request.Kind),
                UiText.Format(
                    "application.file_operation.status.command_canceled",
                    GetFileOperationCommandLabel(request.Kind)),
                selection,
                ui,
                out selection))
        {
            NotifyCompletion(request.CompletionCallback);
            return true;
        }

        FileOperationDestinationSelection destination;
        if (!string.IsNullOrWhiteSpace(request.DestinationDirectory))
        {
            destination = new FileOperationDestinationSelection(request.DestinationDirectory, NeedsCreateDirectory: false);
        }
        else if (!TryBuildDestinationSelection(operation, ref selection, ui, out destination, request.Kind))
        {
            NotifyCompletion(request.CompletionCallback);
            return true;
        }

        if (destination.NeedsCreateDirectory && !ui.ConfirmCreateDirectory(destination.Directory))
        {
            NotifyCompletion(request.CompletionCallback);
            return true;
        }

        var registeredSelection = new SelectionResult(selection.FullPaths.ToArray(), selection.HasMarkedSelection);
        FileOperationOriginSnapshot registeredOrigin = origin with
        {
            Selection = new SelectionResult(origin.Selection.FullPaths.ToArray(), origin.Selection.HasMarkedSelection),
            MarkedPaths = Array.AsReadOnly(origin.MarkedPaths.ToArray())
        };
        var definition = new TransferQueueTaskDefinition(
            Guid.NewGuid(),
            request.Kind,
            registeredSelection,
            destination.Directory,
            destination.NeedsCreateDirectory,
            Array.Empty<TransferPlanAction>(),
            registeredOrigin,
            RecordDragCopyUndo: request.RecordDragCopyUndo,
            CompletionCallback: request.CompletionCallback,
            RegisteredAt: DateTimeOffset.UtcNow,
            RequestCompactPresentationOnStart: request.Kind is FileOperationCommandKind.Copy or FileOperationCommandKind.Move,
            OriginKind: request.CommandOrigin == FileOperationCommandOrigin.Ordinary
                ? TransferQueueTaskOrigin.OrdinaryCopyMove
                : TransferQueueTaskOrigin.Other);

        if (!_transferQueue.TryEnqueue(definition, out _))
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.app_closing_transfer_rejected"));
            NotifyCompletion(request.CompletionCallback);
            return true;
        }
        _transferQueue.AppendLog(definition.Id, $"{operation}タスク登録: {string.Join(", ", definition.Selection.FullPaths.Select(Path.GetFileName))} → {definition.DestinationDirectory}");
        enqueued = true;
        ui.ShowStatus(UiText.Format(
            "application.file_operation.status.transfer_queued",
            GetFileOperationCommandLabel(request.Kind),
            Path.GetFileName(selection.FirstPath ?? string.Empty)));
        PublishTransferQueueChanged(ui, force: true);
        ui.RefreshOperationUi();
        StartTransferQueue(ui);
        return true;
    }

    private void StartTransferQueue(IFileOperationUiPort ui)
    {
        TaskCompletionSource completion;
        lock (_transferQueueRunnerSync)
        {
            if (Volatile.Read(ref _transferQueueShutdownRequested) != 0
                || Volatile.Read(ref _transferQueueRunnerActive) != 0)
            {
                return;
            }

            completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Volatile.Write(ref _transferQueueDrainCompletion, completion);
            Volatile.Write(ref _transferQueueRunnerActive, 1);
        }

        _ = DrainTransferQueueAsync(ui, completion);
    }

    private async Task<TransferQueueTaskDefinition?> PrepareQueuedTransferPlanAsync(
        TransferQueueTaskDefinition definition,
        IFileOperationUiPort ui,
        CancellationToken cancellationToken)
    {
        SynchronizationContext? uiContext = SynchronizationContext.Current;
        IFileOperationUiPort backgroundUi = DispatchProxy.Create<IFileOperationUiPort, TransferQueueUiDispatchProxy>();
        TransferQueueUiDispatchProxy uiDispatch = (TransferQueueUiDispatchProxy)(object)backgroundUi;
        uiDispatch.Target = ui;
        uiDispatch.UiContext = uiContext;
        long startedAt = Stopwatch.GetTimestamp();
        int attempt = _transferQueue.TryGetTaskAttempt(definition.Id, out int currentAttempt) ? currentAttempt : 0;
        _transferQueue.AppendLog(definition.Id, $"準備開始 / attempt={attempt}");
        try
        {
            return await Task.Run(() =>
            {
                var actions = new List<PlannedFileOperation>();
                bool renameSameDirectoryToAll = false;
                CopyCollisionDecision? copyCollisionApplyToAll = null;
                DirectoryMergeDecision? directoryMergeApplyToAll = null;
                foreach (string sourcePath in definition.Selection.FullPaths)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string destinationPath = Path.Combine(definition.DestinationDirectory, Path.GetFileName(sourcePath));
                    if (!TryPlanActions(
                            sourcePath,
                            destinationPath,
                            isMove: definition.Kind == FileOperationCommandKind.Move,
                            definition.Selection.Count,
                            backgroundUi,
                            ref renameSameDirectoryToAll,
                            ref copyCollisionApplyToAll,
                            ref directoryMergeApplyToAll,
                            actions,
                            cancellationToken))
                    {
                        return null;
                    }
                }

                var actionSnapshot = new TransferPlanAction[actions.Count];
                for (int index = 0; index < actions.Count; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    PlannedFileOperation action = actions[index];
                    actionSnapshot[index] = new TransferPlanAction(
                        action.SourcePath,
                        action.DestinationPath,
                        action.Skip,
                        action.Overwrite,
                        action.IsDirectory,
                        action.IsDirectoryMergeRoot,
                        TransferPathSnapshot.Capture(action.SourcePath),
                        TransferPathSnapshot.Capture(action.DestinationPath),
                        action.MergeSourceDirectories,
                        action.MergeSourceDirectoryCaptureComplete);
                }

                cancellationToken.ThrowIfCancellationRequested();
                return definition with { Actions = Array.AsReadOnly(actionSnapshot) };
            }, cancellationToken).ConfigureAwait(true);
        }
        finally
        {
            long elapsed = Stopwatch.GetElapsedTime(startedAt).Ticks / TimeSpan.TicksPerMillisecond;
            _transferQueue.AppendLog(definition.Id, $"準備終了 / T1から{elapsed} ms / attempt={attempt}");
        }
    }

    private async Task DrainTransferQueueAsync(IFileOperationUiPort ui, TaskCompletionSource completion)
    {
        try
        {
            while (_transferQueue.TryStartNext(out TransferQueueTaskState? task) && task is not null)
            {
                PublishTransferQueueChanged(ui, force: true);
                OperationStartReservation? reservation;
                try
                {
                    reservation = TryReserveOperationStart(task.Definition.Id, task.Definition.OriginKind);
                }
                catch (Exception ex)
                {
                    LogService.Error("Transfer queue task reservation failed.", ex);
                    FileOperationResult reservationFailure = CreateTransferQueueTerminalResult(task, FileOpExitStatus.Error, ex.Message);
                    _transferQueue.Complete(task.Definition.Id, reservationFailure, ex.Message);
                    PublishTransferQueueChanged(ui, force: true);
                    NotifyTransferQueueCompletion(task.Definition.Id, task.Attempt);
                    continue;
                }
                if (reservation is null)
                {
                    if (IsTransferQueueShuttingDown)
                    {
                        _transferQueue.Complete(task.Definition.Id, new FileOperationResult(
                            task.Definition.Kind == FileOperationCommandKind.Move ? "Move" : "Copy",
                            FileOpExitStatus.Canceled,
                            task.CompletedActionIndexes.Count,
                            task.TotalItems,
                            destinationDir: task.Definition.DestinationDirectory,
                            shouldClearMarks: false), "アプリ終了のため開始前に中断されました。");
                        PublishTransferQueueChanged(ui, force: true);
                        NotifyTransferQueueCompletion(task.Definition.Id, task.Attempt);
                        continue;
                    }

                    if (!_transferQueue.RequeueAfterTransientReservationConflict(task.Definition.Id, task.Attempt))
                    {
                        bool canceled = IsTransferQueueShuttingDown || task.Cancellation?.IsAccepted == true;
                        FileOperationResult retryResult = CreateTransferQueueTerminalResult(
                            task,
                            canceled ? FileOpExitStatus.Canceled : FileOpExitStatus.Error,
                            canceled ? "開始前に中断されました。" : "ファイル操作の実行枠を取得できませんでした。");
                        _transferQueue.Complete(task.Definition.Id, retryResult, retryResult.CustomMessage);
                        PublishTransferQueueChanged(ui, force: true);
                        NotifyTransferQueueCompletion(task.Definition.Id, task.Attempt);
                        continue;
                    }
                    await Task.Delay(150).ConfigureAwait(true);
                    continue;
                }

                // The queued task already captured its originating tab and selection.
                // Keep that operation context active while collision/merge decisions are
                // prepared off the UI thread so re-entrant UI queries do not observe a
                // different tab that became active in the meantime.
                reservation.Origin = task.Definition.Origin;
                reservation.TransferTargets = task.Definition.OriginTargets;

                if (IsTransferQueueShuttingDown)
                {
                    ReleaseOperationStartReservation(reservation, ui);
                    FileOperationResult shutdownResult = CreateTransferQueueTerminalResult(
                        task,
                        FileOpExitStatus.Canceled,
                        "アプリ終了のため開始前に中断されました。");
                    _transferQueue.Complete(task.Definition.Id, shutdownResult, shutdownResult.CustomMessage);
                    PublishTransferQueueChanged(ui, force: true);
                    NotifyTransferQueueCompletion(task.Definition.Id, task.Attempt);
                    continue;
                }

                TransferQueueTaskDefinition taskDefinition = task.Definition;
                CancellationToken revalidationCancellation = task.Cancellation?.Token ?? CancellationToken.None;
                if (taskDefinition.Actions.Count == 0)
                {
                    try
                    {
                        TransferQueueTaskDefinition? plannedDefinition = await PrepareQueuedTransferPlanAsync(
                            taskDefinition,
                            ui,
                            revalidationCancellation).ConfigureAwait(true);
                        if (plannedDefinition is null)
                        {
                            ReleaseOperationStartReservation(reservation, ui);
                            FileOperationResult planningCanceled = CreateTransferQueueTerminalResult(
                                task,
                                FileOpExitStatus.Canceled,
                                "転送準備が中止されました。移動元は変更していません。");
                            _transferQueue.RecordCancellationWorkerStopped(task.Definition.Id, task.Attempt);
                            _transferQueue.Complete(task.Definition.Id, planningCanceled, planningCanceled.CustomMessage);
                            PublishTransferQueueChanged(ui, force: true);
                            NotifyTransferQueueCompletion(task.Definition.Id, task.Attempt);
                            continue;
                        }
                        revalidationCancellation.ThrowIfCancellationRequested();
                        taskDefinition = plannedDefinition;
                        if (!_transferQueue.TryReplaceDefinition(taskDefinition.Id, task.Attempt, taskDefinition))
                        {
                            revalidationCancellation.ThrowIfCancellationRequested();
                            throw new InvalidOperationException("転送準備のtask／attemptが現在のQueue状態と一致しません。");
                        }
                        _transferQueue.AppendLog(taskDefinition.Id, $"転送準備完了: {taskDefinition.Actions.Count}項目");
                        PublishTransferQueueChanged(ui, force: true);
                    }
                    catch (OperationCanceledException) when (revalidationCancellation.IsCancellationRequested)
                    {
                        ReleaseOperationStartReservation(reservation, ui);
                        FileOperationResult canceledDuringPlanning = CreateTransferQueueTerminalResult(
                            task,
                            FileOpExitStatus.Canceled,
                            "転送準備中に中断しました。移動元は変更していません。");
                        _transferQueue.RecordCancellationWorkerStopped(task.Definition.Id, task.Attempt);
                        _transferQueue.Complete(task.Definition.Id, canceledDuringPlanning, canceledDuringPlanning.CustomMessage);
                        PublishTransferQueueChanged(ui, force: true);
                        NotifyTransferQueueCompletion(task.Definition.Id, task.Attempt);
                        continue;
                    }
                    catch (Exception ex)
                    {
                        LogService.Error("Transfer queue task planning failed.", ex);
                        TryShowUnexpectedError(ui, GetFileOperationCommandLabel(task.Definition.Kind), ex);
                        ReleaseOperationStartReservation(reservation, ui);
                        FileOperationResult planningFailure = CreateTransferQueueTerminalResult(task, FileOpExitStatus.Error, ex.Message);
                        _transferQueue.Complete(task.Definition.Id, planningFailure, ex.Message);
                        PublishTransferQueueChanged(ui, force: true);
                        NotifyTransferQueueCompletion(task.Definition.Id, task.Attempt);
                        continue;
                    }
                }
                QueuedTransferRevalidation revalidation;
                try
                {
                    IFileOperationUiPort backgroundUi = DispatchProxy.Create<IFileOperationUiPort, TransferQueueUiDispatchProxy>();
                    TransferQueueUiDispatchProxy uiDispatch = (TransferQueueUiDispatchProxy)(object)backgroundUi;
                    uiDispatch.Target = ui;
                    uiDispatch.UiContext = SynchronizationContext.Current;
                    revalidation = await Task.Run(() =>
                    {
                        bool canRun = TryRevalidateQueuedTransfer(
                            task,
                            backgroundUi,
                            revalidationCancellation,
                            out TransferQueueTaskDefinition updated,
                            out FileOpExitStatus status,
                            out string? message);
                        return new QueuedTransferRevalidation(canRun, updated, status, message);
                    }).ConfigureAwait(true);
                }
                catch (OperationCanceledException) when (task.Cancellation?.IsCancellationRequested == true)
                {
                    ReleaseOperationStartReservation(reservation, ui);
                    FileOperationResult canceledDuringRevalidation = CreateTransferQueueTerminalResult(
                        task,
                        FileOpExitStatus.Canceled,
                        "再検証中に中断されました。移動元と確定済みデータを保持しています。");
                    _transferQueue.RecordCancellationWorkerStopped(task.Definition.Id, task.Attempt);
                    _transferQueue.Complete(task.Definition.Id, canceledDuringRevalidation, canceledDuringRevalidation.CustomMessage);
                    PublishTransferQueueChanged(ui, force: true);
                    NotifyTransferQueueCompletion(task.Definition.Id, task.Attempt);
                    continue;
                }
                catch (Exception ex)
                {
                    LogService.Error("Transfer queue task revalidation failed.", ex);
                    ReleaseOperationStartReservation(reservation, ui);
                    FileOperationResult revalidationFailure = CreateTransferQueueTerminalResult(task, FileOpExitStatus.Error, ex.Message);
                    _transferQueue.Complete(task.Definition.Id, revalidationFailure, ex.Message);
                    PublishTransferQueueChanged(ui, force: true);
                    NotifyTransferQueueCompletion(task.Definition.Id, task.Attempt);
                    continue;
                }
                taskDefinition = revalidation.Definition;
                if (!revalidation.CanRun)
                {
                    ReleaseOperationStartReservation(reservation, ui);
                    FileOperationResult revalidationResult = CreateTransferQueueTerminalResult(task, revalidation.FailureStatus, revalidation.FailureMessage);
                    _transferQueue.Complete(taskDefinition.Id, revalidationResult, revalidation.FailureMessage);
                    PublishTransferQueueChanged(ui, force: true);
                    NotifyTransferQueueCompletion(taskDefinition.Id, task.Attempt);
                    continue;
                }
                if (!_transferQueue.TryReplaceDefinition(taskDefinition.Id, task.Attempt, taskDefinition))
                {
                    ReleaseOperationStartReservation(reservation, ui);
                    bool canceledBeforeExecution = revalidationCancellation.IsCancellationRequested;
                    FileOperationResult staleDefinitionResult = CreateTransferQueueTerminalResult(
                        task,
                        canceledBeforeExecution ? FileOpExitStatus.Canceled : FileOpExitStatus.Error,
                        canceledBeforeExecution
                            ? "再検証後に中断しました。移動元は変更していません。"
                            : "転送task／attemptが再検証中に変化しました。");
                    if (canceledBeforeExecution)
                    {
                        _transferQueue.RecordCancellationWorkerStopped(task.Definition.Id, task.Attempt);
                    }
                    _transferQueue.Complete(taskDefinition.Id, staleDefinitionResult, staleDefinitionResult.CustomMessage);
                    PublishTransferQueueChanged(ui, force: true);
                    NotifyTransferQueueCompletion(taskDefinition.Id, task.Attempt);
                    continue;
                }
                reservation.Origin = task.Definition.Origin;
                reservation.TransferTargets = task.Definition.OriginTargets;
                FileOperationResult? result = null;
                Exception? executionFailure = null;
                try
                {
                    if (taskDefinition.PasteClipboard is { } pasteClipboard)
                    {
                        await ExecutePlannedPasteAsync(
                            taskDefinition.Actions.Select(ToPlannedFileOperation).ToList(),
                            taskDefinition.Kind == FileOperationCommandKind.Move,
                            taskDefinition.DestinationDirectory,
                            pasteClipboard,
                            pasteCollisionApplyToAll: null,
                            ui,
                            task).ConfigureAwait(true);
                        continue;
                    }

                    result = await ExecuteCopyOrMoveAsync(
                        taskDefinition.Selection,
                        isMove: taskDefinition.Kind == FileOperationCommandKind.Move,
                        destinationDirectory: taskDefinition.DestinationDirectory,
                        ui,
                        taskDefinition.RecordDragCopyUndo,
                        preparedTask: taskDefinition,
                        queuedCancellation: task.Cancellation?.Token ?? CancellationToken.None,
                        completedActionIndexes: _transferQueue.GetCompletedActionIndexes(taskDefinition.Id),
                        queuedAttempt: task.Attempt,
                        explicitlySkippedActionIndexes: _transferQueue.GetExplicitlySkippedActionIndexes(taskDefinition.Id)).ConfigureAwait(true);
                }
                catch (Exception ex)
                {
                    executionFailure = ex;
                    LogService.Error("Transfer queue task failed.", ex);
                    if (task.Cancellation?.IsCancellationRequested != true)
                    {
                        TryShowUnexpectedError(ui, GetFileOperationCommandLabel(task.Definition.Kind), ex);
                    }
                    result = CreateTransferQueueTerminalResult(
                        task,
                        ex is OperationCanceledException && task.Cancellation?.IsCancellationRequested == true
                            ? FileOpExitStatus.Canceled
                            : FileOpExitStatus.Error,
                        ex.Message,
                        ex.Message);
                }
                finally
                {
                    ReleaseOperationStartReservation(reservation, ui);
                }

                result ??= CreateTransferQueueTerminalResult(
                    task,
                    task.Cancellation?.IsCancellationRequested == true ? FileOpExitStatus.Canceled : FileOpExitStatus.Error,
                    "転送結果を確定できませんでした。",
                    UiText.Get("application.file_operation.status.transfer_result_unavailable"));
                _transferQueue.RecordCancellationWorkerStopped(
                    task.Definition.Id,
                    task.Attempt,
                    verificationCompleted: true,
                    verificationFailure: executionFailure?.Message);
                _transferQueue.Complete(
                    task.Definition.Id,
                    result,
                    result.CustomMessage ?? FileOperationPresentationHelper.GetOperationResultLogMessage(result),
                    FileOperationPresentationHelper.GetOperationResultStatusMessage(result));
                PublishTransferQueueChanged(ui, force: true);
                NotifyTransferQueueCompletion(task.Definition.Id, task.Attempt);
            }
        }
        finally
        {
            TaskCompletionSource? restartCompletion = null;
            lock (_transferQueueRunnerSync)
            {
                Volatile.Write(ref _transferQueueRunnerActive, 0);
                if (Volatile.Read(ref _transferQueueShutdownRequested) == 0
                    && _transferQueue.HasRunnableTasks)
                {
                    restartCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    Volatile.Write(ref _transferQueueDrainCompletion, restartCompletion);
                    Volatile.Write(ref _transferQueueRunnerActive, 1);
                }
            }

            completion.TrySetResult();
            if (restartCompletion is not null)
            {
                _ = DrainTransferQueueAsync(ui, restartCompletion);
            }
            PublishTransferQueueChanged(ui, force: true);
            TryRefreshOperationUi(ui);

            IReadOnlyList<TransferQueueTaskView> tasks = _transferQueue.Snapshot();
            if (tasks.Any(task => task.Status is TransferQueueTaskStatus.Failed
                or TransferQueueTaskStatus.Partial
                or TransferQueueTaskStatus.Canceled
                or TransferQueueTaskStatus.Skipped))
            {
                PublishTransferQueueChanged(ui, force: true);
            }
        }
    }

    private FileOperationResult CreateTransferQueueTerminalResult(
        TransferQueueTaskState task,
        FileOpExitStatus requestedStatus,
        string? message,
        string? presentationMessage = null)
    {
        int completedActions = _transferQueue.GetCompletedActionIndexes(task.Definition.Id).Count
            + _transferQueue.GetExplicitlySkippedActionIndexes(task.Definition.Id).Count;
        FileOpExitStatus status = requestedStatus switch
        {
            FileOpExitStatus.Canceled => FileOpExitStatus.Canceled,
            FileOpExitStatus.Skipped => FileOpExitStatus.Skipped,
            FileOpExitStatus.PartialSuccess => FileOpExitStatus.PartialSuccess,
            _ when completedActions > 0 => FileOpExitStatus.PartialSuccess,
            _ => FileOpExitStatus.Error
        };
        return new FileOperationResult(
            task.Definition.Kind == FileOperationCommandKind.Move ? "Move" : "Copy",
            status,
            completedActions,
            task.TotalItems,
            destinationDir: task.Definition.DestinationDirectory,
            shouldClearMarks: false,
            customMessage: message,
            presentationCustomMessage: presentationMessage,
            failCount: status is FileOpExitStatus.Canceled or FileOpExitStatus.Skipped ? 0 : 1);
    }

    private bool TryRevalidateQueuedTransfer(
        TransferQueueTaskState task,
        IFileOperationUiPort ui,
        CancellationToken cancellationToken,
        out TransferQueueTaskDefinition updatedDefinition,
        out FileOpExitStatus failureStatus,
        out string? failureMessage)
    {
        updatedDefinition = task.Definition;
        failureStatus = FileOpExitStatus.Error;
        failureMessage = null;
        List<TransferPlanAction> actions = task.Definition.Actions.ToList();
        IReadOnlySet<int> completed = _transferQueue.GetCompletedActionIndexes(task.Definition.Id);
        IReadOnlySet<int> skipped = _transferQueue.GetExplicitlySkippedActionIndexes(task.Definition.Id);
        IReadOnlySet<string> preparedLinkSources = _transferQueue.GetPreparedLinkSources(task.Definition.Id);
        IReadOnlyDictionary<int, TransferMoveFinalizationEvidence> finalizedMoves = _transferQueue.GetMoveFinalizationEvidence(task.Definition.Id);
        bool isMove = task.Definition.Kind == FileOperationCommandKind.Move;

        for (int index = 0; index < actions.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TransferPlanAction action = actions[index];
            if (completed.Contains(index)
                || skipped.Contains(index)
                || action.Skip)
            {
                continue;
            }

            if (finalizedMoves.TryGetValue(index, out TransferMoveFinalizationEvidence? evidence))
            {
                TransferMoveCheckpoint checkpoint = evidence.Checkpoint;
                if (evidence.TaskId != task.Definition.Id
                    || evidence.ActionIndex != index
                    || evidence.FinalizedAttempt <= 0
                    || evidence.FinalizedAttempt > task.Attempt
                    || !string.Equals(Path.GetFullPath(checkpoint.SourcePath), Path.GetFullPath(action.SourcePath), StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(Path.GetFullPath(checkpoint.DestinationPath), Path.GetFullPath(action.DestinationPath), StringComparison.OrdinalIgnoreCase)
                    || checkpoint.IsDirectory != action.IsDirectory
                    || checkpoint.ItemCheckpoints is not { Count: > 0 })
                {
                    failureMessage = $"転送checkpointが現在のタスクと一致しません。再確認のため開始しません: {action.SourcePath}";
                    return false;
                }

                foreach (TransferActionItemCheckpoint item in checkpoint.ItemCheckpoints.Values)
                {
                    if (!TransferExecutionPort.CheckpointIdentityMatchesCurrentState(item, out string? itemFailure))
                    {
                        failureMessage = itemFailure ?? $"転送item checkpointを再確認できません: {item.SourcePath}";
                        return false;
                    }
                }

                continue;
            }

            TransferPathSnapshot sourceNow = TransferPathSnapshot.Capture(action.SourcePath);
            cancellationToken.ThrowIfCancellationRequested();
            if (sourceNow != action.SourceSnapshot)
            {
                failureMessage = $"キュー待機中に移動元が変化しました。安全のためタスクを開始しません: {action.SourcePath}";
                return false;
            }

            // The helper has already written this link. The executor compares the source and
            // destination link identities before it can finalize a Move.
            if (action.SourceSnapshot.IsReparsePoint && preparedLinkSources.Contains(action.SourcePath))
            {
                continue;
            }
            TransferPathSnapshot destinationNow = TransferPathSnapshot.Capture(action.DestinationPath);
            cancellationToken.ThrowIfCancellationRequested();
            if (destinationNow == action.DestinationSnapshot)
            {
                continue;
            }

            if (action.IsDirectoryMergeRoot)
            {
                if (destinationNow.Exists && destinationNow.IsDirectory && !destinationNow.IsReparsePoint)
                {
                    DirectoryMergeDecision? mergeApplyToAll = null;
                    FileOperationDirectoryMergeAnswer answer = ui.ChooseDirectoryMerge(
                        action.SourcePath,
                        action.DestinationPath,
                        isMove,
                        ref mergeApplyToAll);
                    if (answer == FileOperationDirectoryMergeAnswer.Cancel)
                    {
                        failureStatus = FileOpExitStatus.Canceled;
                        failureMessage = "移動先の変更確認でキャンセルされました。";
                        return false;
                    }
                    if (answer == FileOperationDirectoryMergeAnswer.Skip)
                    {
                        for (int descendantIndex = index; descendantIndex < actions.Count; descendantIndex++)
                        {
                            if (!completed.Contains(descendantIndex) && !skipped.Contains(descendantIndex)
                                && (string.Equals(actions[descendantIndex].SourcePath, action.SourcePath, StringComparison.OrdinalIgnoreCase)
                                    || FileOperationService.IsSameOrDescendantPath(action.SourcePath, actions[descendantIndex].SourcePath)))
                            {
                                actions[descendantIndex] = actions[descendantIndex] with { Skip = true };
                            }
                        }
                    }
                    actions[index] = actions[index] with { DestinationSnapshot = destinationNow };
                    continue;
                }

                if (!destinationNow.Exists)
                {
                    failureMessage = $"待機中にマージ先フォルダーがなくなりました。安全のため再登録してください: {action.DestinationPath}";
                    return false;
                }

                failureMessage = $"待機中に移動先の種類が変わりました。再登録して衝突を確認してください: {action.DestinationPath}";
                return false;
            }

            if (action.IsDirectory && task.Definition.Selection.FullPaths.Contains(action.SourcePath, StringComparer.OrdinalIgnoreCase))
            {
                if (destinationNow.Exists && destinationNow.IsReparsePoint)
                {
                    failureMessage = $"待機中に移動先がリンクへ変化しました。再登録してください: {action.DestinationPath}";
                    return false;
                }

                var expanded = new List<PlannedFileOperation>();
                bool renameSameDirectoryToAll = false;
                CopyCollisionDecision? copyCollisionApplyToAll = null;
                DirectoryMergeDecision? directoryMergeApplyToAll = null;
                if (!TryPlanActions(
                        action.SourcePath,
                        action.DestinationPath,
                        isMove,
                        task.Definition.Selection.Count,
                        ui,
                        ref renameSameDirectoryToAll,
                        ref copyCollisionApplyToAll,
                        ref directoryMergeApplyToAll,
                        expanded,
                        cancellationToken))
                {
                    failureStatus = FileOpExitStatus.Canceled;
                    failureMessage = "待機中の移動先変更確認でキャンセルされました。";
                    return false;
                }

                if (expanded.Count == 0)
                {
                    failureMessage = $"変更後の移動先を再計画できません: {action.DestinationPath}";
                    return false;
                }

                actions[index] = ToTransferPlanAction(expanded[0], action.SourceSnapshot);
                foreach (PlannedFileOperation additional in expanded.Skip(1))
                {
                    actions.Add(ToTransferPlanAction(
                        additional,
                        TransferPathSnapshot.Capture(additional.SourcePath)));
                }
                continue;
            }

            if (action.IsDirectory)
            {
                if (destinationNow.Exists && destinationNow.IsDirectory && !destinationNow.IsReparsePoint)
                {
                    // A child directory is structural; existing directories are safe merge containers.
                    actions[index] = action with { Skip = true, DestinationSnapshot = destinationNow };
                    continue;
                }
                if (destinationNow.Exists)
                {
                    ui.ShowTypeMismatchConflict(action.DestinationPath);
                    actions[index] = action with { Skip = true, DestinationSnapshot = destinationNow };
                    continue;
                }
                actions[index] = action with { DestinationSnapshot = destinationNow };
                continue;
            }

            string destinationPath = action.DestinationPath;
            CopyCollisionDecision? copyApplyToAll = null;
            DirectoryMergeDecision? directoryApplyToAll = null;
            if (!TryPlanAction(
                    action.SourcePath,
                    ref destinationPath,
                    isMove,
                    ui,
                    ref copyApplyToAll,
                    ref directoryApplyToAll,
                    out PlannedFileOperation replanned,
                    allowDirectoryMerge: false,
                    cancellationToken: cancellationToken))
            {
                failureStatus = FileOpExitStatus.Canceled;
                failureMessage = "移動先の変更確認でキャンセルされました。";
                return false;
            }

            actions[index] = action with
            {
                DestinationPath = replanned.DestinationPath,
                Skip = replanned.Skip,
                Overwrite = replanned.Overwrite,
                DestinationSnapshot = TransferPathSnapshot.Capture(replanned.DestinationPath)
            };
        }

        cancellationToken.ThrowIfCancellationRequested();
        updatedDefinition = task.Definition with { Actions = Array.AsReadOnly(actions.ToArray()) };
        return true;
    }

    private static TransferPlanAction ToTransferPlanAction(
        PlannedFileOperation action,
        TransferPathSnapshot? knownSourceSnapshot = null)
        => new(
            action.SourcePath,
            action.DestinationPath,
            action.Skip,
            action.Overwrite,
            action.IsDirectory,
            action.IsDirectoryMergeRoot,
            knownSourceSnapshot ?? TransferPathSnapshot.Capture(action.SourcePath),
            TransferPathSnapshot.Capture(action.DestinationPath),
            action.MergeSourceDirectories,
            action.MergeSourceDirectoryCaptureComplete);

    internal static bool IsBlockedByReadOnly(FileOperationCommandKind kind)
        => kind is
            FileOperationCommandKind.Copy or
            FileOperationCommandKind.Move or
            FileOperationCommandKind.Rename or
            FileOperationCommandKind.Delete or
            FileOperationCommandKind.Paste or
            FileOperationCommandKind.Cut or
            FileOperationCommandKind.Pack or
            FileOperationCommandKind.Unpack or
            FileOperationCommandKind.Undo or
            FileOperationCommandKind.Redo or
            FileOperationCommandKind.CreateDirectory or
            FileOperationCommandKind.CreateFile or
            FileOperationCommandKind.ChangeAttributes or
            FileOperationCommandKind.ExternalDropImport or
            FileOperationCommandKind.CreateShortcut;

    internal bool IsReadOnlyBlocked(FileOperationCommandKind kind)
    {
        FileOperationOriginSnapshot? origin = Volatile.Read(ref _transferRegistrationActive) != 0
            ? _transferRegistrationOrigin
            : _activeOperationOrigin;
        return (origin?.IsReadOnly ?? _browser.Workspace.ActiveTabSnapshot?.IsReadOnly == true)
            && IsBlockedByReadOnly(kind);
    }

    private static string GetFileOperationCommandLabel(FileOperationCommandKind kind) => kind switch
    {
        FileOperationCommandKind.Copy => UiText.Get("application.file_operation.command.copy"),
        FileOperationCommandKind.Move => UiText.Get("application.file_operation.command.move"),
        FileOperationCommandKind.Rename => UiText.Get("application.file_operation.command.rename"),
        FileOperationCommandKind.Delete => UiText.Get("application.file_operation.command.delete"),
        FileOperationCommandKind.Paste => UiText.Get("application.file_operation.command.paste"),
        FileOperationCommandKind.Cut => UiText.Get("application.file_operation.command.cut"),
        FileOperationCommandKind.Pack => UiText.Get("application.file_operation.command.pack"),
        FileOperationCommandKind.Unpack => UiText.Get("application.file_operation.command.unpack"),
        FileOperationCommandKind.Undo => UiText.Get("application.file_operation.command.undo"),
        FileOperationCommandKind.Redo => UiText.Get("application.file_operation.command.redo"),
        FileOperationCommandKind.CreateDirectory => UiText.Get("application.file_operation.command.create_directory"),
        FileOperationCommandKind.CreateFile => UiText.Get("application.file_operation.command.create_file"),
        FileOperationCommandKind.ChangeAttributes => UiText.Get("application.file_operation.command.change_attributes"),
        FileOperationCommandKind.ClipboardCopy => UiText.Get("application.file_operation.command.copy"),
        FileOperationCommandKind.ClipboardCopyZip => UiText.Get("application.file_operation.command.drag_zip"),
        FileOperationCommandKind.ArchiveHash => UiText.Get("application.file_operation.command.hash"),
        FileOperationCommandKind.EmptyManagedTrash => UiText.Get("application.file_operation.command.empty_managed_trash"),
        FileOperationCommandKind.ExternalDropImport => UiText.Get("application.file_operation.command.import"),
        FileOperationCommandKind.CreateShortcut => UiText.Get("application.file_operation.command.create_shortcut"),
        _ => UiText.Get("application.file_operation.command.generic")
    };

    private static string BuildReadOnlyBlockedMessage(FileOperationCommandKind kind) =>
        UiText.Format(
            "application.file_operation.status.readonly_operation_blocked",
            GetFileOperationCommandLabel(kind));

    public bool TryStart(
        FileOperationCommandKind kind,
        IFileOperationUiPort ui,
        SelectionResult? selectionSnapshot = null,
        bool permanentDelete = false,
        string? destinationDirectory = null,
        bool forcePackEachFolderIndividually = false,
        SevenZipHashAlgorithm? hashAlgorithm = null,
        FileOperationPackRequest? packRequestOverride = null,
        Action? completionCallback = null,
        bool recordDragCopyUndo = false)
        => TryStart(
            new FileOperationCommandRequest(
                kind,
                selectionSnapshot,
                permanentDelete,
                destinationDirectory,
                forcePackEachFolderIndividually,
                hashAlgorithm,
                packRequestOverride,
                completionCallback,
                recordDragCopyUndo),
            ui);

    public void ApplyOperationResult(
        FileOperationResult result,
        IFileOperationUiPort ui,
        StatusKind? statusKind = null)
    {
        FileOperationPostOperationCoordinator.PostOperationPlan plan = _postOperation.CreatePlan(
            result,
            _settings.Value.FileOperations?.ReloadAfterFileOperation ?? true,
            CurrentOperationPath);
        if (!_transferQueue.HasActiveTasks)
        {
            ui.ClearOperationProgress();
        }
        if (plan.ShouldClearMarks)
        {
            ClearMarksAfterFileOperation();
        }
        ApplyPostOperationPlan(plan, ui, statusKind);
    }

    private void ApplyPostOperationPlan(
        FileOperationPostOperationCoordinator.PostOperationPlan plan,
        IFileOperationUiPort ui,
        StatusKind? statusKind = null)
    {
        if (!IsOperationOriginCurrentView())
        {
            return;
        }

        BrowserDirectoryNavigationExecution? browserReload = null;
        if (plan.ShouldReloadCurrentDirectory)
        {
            BrowserPostOperationReloadContext context = ui.CapturePostOperationReloadContext();
            browserReload = _browserNavigation.ExecuteCurrentDirectoryReload(
                plan.NextFocusTarget,
                context);
        }
        ui.ApplyPostOperation(new FileOperationPostOperationApplicationResult(plan, browserReload), statusKind);
    }

    public FileOperationPackRequest? BuildPackRequest(
        SelectionResult selection,
        bool forcePackEachFolderIndividually,
        string currentPath,
        IFileOperationUiPort ui)
    {
        if (selection.Count == 0)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.pack_targets_missing"));
            return null;
        }

        string defaultName = BuildPackDefaultArchiveName(selection, currentPath);
        string? sevenZipExecutable = SevenZipService.ResolveExecutable(_settings.Value.SevenZip?.ExePath);
        bool sevenZipConsoleAvailable = !string.IsNullOrWhiteSpace(sevenZipExecutable) && File.Exists(sevenZipExecutable);
        string? guiExecutable = string.IsNullOrWhiteSpace(sevenZipExecutable)
            ? null
            : SevenZipService.ResolveGuiExecutable(sevenZipExecutable);
        string nativeArchivePath = Path.Combine(currentPath, Path.GetFileName(defaultName));
        PackDialogRouteDecision route = PackDialogRoutingService.Resolve(
            forcePackEachFolderIndividually
                ? PackDialogMode.MidFd
                : _settings.Value.SevenZip?.PackDialogMode ?? PackDialogMode.Auto,
            guiExecutable,
            selection.FullPaths,
            nativeArchivePath);
        if (!string.IsNullOrWhiteSpace(route.ErrorMessage))
        {
            return new FileOperationPackRequest(null, selection.FullPaths, RouteError: route.ErrorMessage);
        }

        if (route.IsNative)
        {
            return new FileOperationPackRequest(
                null,
                selection.FullPaths,
                guiExecutable,
                nativeArchivePath);
        }

        var formats = new List<PackArchiveFormat> { PackArchiveFormat.Zip };
        if (sevenZipConsoleAvailable)
        {
            formats.AddRange([PackArchiveFormat.SevenZip, PackArchiveFormat.Tar, PackArchiveFormat.Wim]);
            if (selection.Count == 1 && File.Exists(selection.FullPaths[0]))
            {
                formats.AddRange([PackArchiveFormat.GZip, PackArchiveFormat.BZip2, PackArchiveFormat.Xz]);
            }
        }
        else if (TarFallbackService.IsAvailable())
        {
            formats.AddRange([PackArchiveFormat.SevenZip, PackArchiveFormat.Tar]);
        }

        FileOperationPackDialogResult? values = ui.RequestPackDialog(
            new FileOperationPackDialogOptions(
                currentPath,
                defaultName,
                BuildPackSelectionSummary(selection),
                CanPackEachFolderIndividually(selection),
                forcePackEachFolderIndividually,
                formats,
                sevenZipConsoleAvailable
                    ? UiText.Get("dialog.pack.hint.outputSelection")
                    : UiText.Get("dialog.pack.hint.builtinFallback"),
                selection.FullPaths,
                SupportsAdvancedOptions: sevenZipConsoleAvailable));
        if (values is not { } result)
        {
            return null;
        }

        IReadOnlyList<string> selectedTargets = !result.PackEachFolderIndividually
            ? selection.FullPaths
            : result.IndividualTargetMode switch
            {
                PackIndividualTargetMode.FilesOnly => selection.FullPaths.Where(File.Exists).ToArray(),
                PackIndividualTargetMode.FoldersOnly => selection.FullPaths.Where(Directory.Exists).ToArray(),
                _ => selection.FullPaths
            };
        return new FileOperationPackRequest(
            new PackRequest
            {
                OutputArchivePath = result.OutputArchivePath,
                Format = result.Format,
                CompressionLevel = result.CompressionLevel,
                SplitSize = result.SplitSize,
                PackEachFolderIndividually = result.PackEachFolderIndividually
            },
            selectedTargets,
            ExistingArchiveAction: result.ExistingArchiveAction);
    }

    private bool TryBuildDestinationSelection(
        string operationName,
        ref SelectionResult selection,
        IFileOperationUiPort ui,
        out FileOperationDestinationSelection destination,
        FileOperationCommandKind operationKind)
    {
        destination = default;
        string operationPath = CurrentOperationPath;
        FileOperationDestinationDialogResult? dialogResult = ui.RequestDestinationDirectory(new FileOperationDestinationDialogOptions(
            operationName,
            operationPath,
            BuildSelectionSummaryText(selection),
            BuildSelectionOutsideCurrentDirectoryWarning(selection, operationPath),
            _settings.GetDirectoryMoveHistory(),
            SourcePaths: selection.FullPaths,
            AllowSourceExclusion: selection.Count > 0));
        string? input = dialogResult?.DestinationDirectory;
        if (dialogResult is null || string.IsNullOrWhiteSpace(input))
        {
            ui.ShowStatus(UiText.Format(
                "application.file_operation.status.command_canceled",
                GetFileOperationCommandLabel(operationKind)));
            return false;
        }

        string normalized = _browser.NormalizeDestinationDirectory(input);
        string? validationError = FileOperationPresentationHelper.GetDestinationPathErrorMessage(
            input,
            operationPath,
            normalized,
            operationKind);
        if (!string.IsNullOrWhiteSpace(validationError))
        {
            ui.ShowDestinationPathError(validationError);
            return false;
        }

        if (selection.Count > 0)
        {
            IReadOnlyList<string>? confirmedSources = dialogResult.Value.SourcePaths;
            if (confirmedSources is null || confirmedSources.Count == 0)
            {
                ui.ShowDestinationPathError(UiText.Get("application.file_operation.destination.targets_missing"));
                return false;
            }

            var allowedNormalized = new HashSet<string>(
                selection.FullPaths.Select(Path.GetFullPath),
                StringComparer.OrdinalIgnoreCase);
            var confirmedNormalized = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string candidate in confirmedSources)
            {
                if (string.IsNullOrWhiteSpace(candidate))
                {
                    ui.ShowDestinationPathError(UiText.Get("application.file_operation.destination.invalid_target"));
                    return false;
                }

                string normalizedCandidate = Path.GetFullPath(candidate);
                if (!allowedNormalized.Contains(normalizedCandidate) || !confirmedNormalized.Add(normalizedCandidate))
                {
                    ui.ShowDestinationPathError(UiText.Get("application.file_operation.destination.invalid_target"));
                    return false;
                }
            }

            string[] remainingSources = selection.FullPaths
                .Where(path => confirmedNormalized.Contains(Path.GetFullPath(path)))
                .ToArray();
            if (remainingSources.Length == 0)
            {
                ui.ShowDestinationPathError(UiText.Get("application.file_operation.destination.targets_missing"));
                return false;
            }

            selection = new SelectionResult(remainingSources, selection.HasMarkedSelection);
        }

        destination = new FileOperationDestinationSelection(
            normalized,
            NeedsCreateDirectory: !Directory.Exists(normalized));
        return true;
    }

    private static string BuildSelectionSummaryText(SelectionResult selection)
        => FileOperationPresentationHelper.BuildSelectionSummaryText(selection);

    private static string? BuildSelectionOutsideCurrentDirectoryWarning(
        SelectionResult selection,
        string currentPath)
        => FileOperationPresentationHelper.BuildSelectionOutsideCurrentDirectoryWarning(selection, currentPath);

    private SelectionResult? ResolvePackIndividualTargets(SelectionResult selection, IFileOperationUiPort ui)
    {
        var folders = selection.FullPaths.Where(Directory.Exists).ToList();
        var files = selection.FullPaths.Where(File.Exists).ToList();
        if (folders.Count == 0 || files.Count == 0)
        {
            return selection;
        }

        return ui.ChoosePackIndividualTargets(folders.Count, files.Count) switch
        {
            FileOperationPackIndividualTargetAnswer.IncludeFiles => selection,
            FileOperationPackIndividualTargetAnswer.FoldersOnly => new SelectionResult(folders, selection.HasMarkedSelection),
            _ => null
        };
    }

    public IReadOnlyList<ArchiveExtractRequest>? BuildUnpackRequests(
        SelectionResult selection,
        string currentPath,
        IFileOperationUiPort ui)
    {
        List<string> archivePaths = selection.FullPaths
            .Where(path => File.Exists(path) && ArchiveFileTypeHelper.IsArchive(path))
            .ToList();
        if (archivePaths.Count == 0)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.unpack_archives_missing"));
            return null;
        }

        ArchiveExtractDestinationOptions? destination = ui.RequestUnpackDestination(new FileOperationUnpackDestinationDialogOptions(
            currentPath,
            archivePaths.Count == 1 ? Path.GetFileNameWithoutExtension(archivePaths[0]) : "archive",
            archivePaths,
            BuildSelectionSummaryText(new SelectionResult(archivePaths, hasMarkedSelection: false))));
        if (destination == null)
        {
            return null;
        }

        return archivePaths
            .Select(archivePath => new ArchiveExtractRequest
            {
                ArchivePath = archivePath,
                DestinationDirectory = ArchiveExtractService.ResolveDestinationDirectory(
                    destination.BaseDirectory,
                    archivePath,
                    destination.CreateArchiveRootDirectory),
                ExtractAll = true,
                EntryPaths = Array.Empty<string>()
            })
            .ToArray();
    }

    public FileOperationRenamePlan BuildRenamePlan(
        SelectionResult selection,
        IFileOperationUiPort ui)
    {
        if (selection.Count == 1)
        {
            FileOperationRenameSingleResult single = ui.RequestRenameSingle(
                selection.FirstPath ?? string.Empty,
                initialValue: null,
                skipInitialPrompt: false,
                showValidationMessage: true);
            return new FileOperationRenamePlan(
                single.WasCanceled,
                single.PreviewItem is { } item && single.WillRename
                    ? new[] { item }
                    : Array.Empty<RenamePreviewItem>());
        }

        FileOperationRenameEntryResult entry = ui.RequestRenameEntry(selection.FullPaths);
        if (!entry.Confirmed || entry.Mode == FileOperationRenameEntryMode.Cancel)
        {
            return new FileOperationRenamePlan(true, Array.Empty<RenamePreviewItem>());
        }

        if (entry.Mode == FileOperationRenameEntryMode.SingleStep)
        {
            var items = new List<RenamePreviewItem>();
            string? initialName = entry.SingleStepInitialName;
            foreach (string path in selection.FullPaths)
            {
                FileOperationRenameSingleResult single = ui.RequestRenameSingle(
                    path,
                    initialName,
                    skipInitialPrompt: initialName != null,
                    showValidationMessage: false);
                if (single.WasCanceled)
                {
                    return new FileOperationRenamePlan(true, items);
                }
                if (single.WillRename && single.PreviewItem is { } item)
                {
                    items.Add(item);
                    initialName = null;
                }
            }
            return new FileOperationRenamePlan(false, items);
        }

        string initialTemplate = _settings.Value.Rename.RememberLastTemplate
            && !string.IsNullOrWhiteSpace(_settings.Value.Rename.LastTemplate)
            ? _settings.Value.Rename.LastTemplate
            : "$F$E";
        FileOperationRenameBatchResult batch = ui.RequestRenameBatch(
            selection.FullPaths,
            initialTemplate,
            _settings.Value.Rename.RememberLastTemplate);
        if (!batch.Confirmed)
        {
            return new FileOperationRenamePlan(true, Array.Empty<RenamePreviewItem>());
        }

        _settings.SetRenameTemplate(batch.RememberTemplate, batch.RememberTemplate ? batch.LastTemplateCandidate : null);
        _settings.Save();
        return new FileOperationRenamePlan(false, batch.Items);
    }

    public FileOperationAttributeOptions? BuildAttributeOptions(
        SelectionResult selection,
        IFileOperationUiPort ui)
    {
        List<string> roots = selection.FullPaths
            .Where(path => File.Exists(path) || Directory.Exists(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (roots.Count == 0)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.attributes_targets_missing"));
            return null;
        }

        string firstPath = roots[0];
        DateTime lastWrite = File.GetLastWriteTime(firstPath);
        DateTime creation = File.GetCreationTime(firstPath);
        DateTime access = File.GetLastAccessTime(firstPath);
        FileOperationAttributeDialogResult? result = ui.RequestAttributeChangeDialog(
            new FileOperationAttributeDialogOptions(
                roots.Count == 1 ? Path.GetFileName(firstPath) : $"Mark {roots.Count} 件",
                AggregateAttributeState(roots, FileAttributes.ReadOnly),
                AggregateAttributeState(roots, FileAttributes.Hidden),
                AggregateAttributeState(roots, FileAttributes.System),
                AggregateAttributeState(roots, FileAttributes.Archive),
                lastWrite,
                creation,
                access));
        if (result is not { } values)
        {
            return null;
        }

        return new FileOperationAttributeOptions(
            values.ReadOnlyAction,
            values.HiddenAction,
            values.SystemAction,
            values.ArchiveAction,
            values.ChangeLastWriteTime,
            values.LastWriteTime,
            values.ChangeCreationTime,
            values.CreationTime,
            values.ChangeLastAccessTime,
            values.LastAccessTime,
            values.IncludeSubdirectories);
    }

    private static FileOperationAttributeAggregateState AggregateAttributeState(
        IReadOnlyList<string> paths,
        FileAttributes targetBit)
    {
        bool anySet = false;
        bool anyClear = false;
        foreach (string path in paths)
        {
            try
            {
                if (File.GetAttributes(path).HasFlag(targetBit))
                {
                    anySet = true;
                }
                else
                {
                    anyClear = true;
                }
            }
            catch
            {
            }
            if (anySet && anyClear)
            {
                return FileOperationAttributeAggregateState.Mixed;
            }
        }
        return anySet
            ? FileOperationAttributeAggregateState.AllSet
            : FileOperationAttributeAggregateState.AllClear;
    }

    public static bool IsArchiveTarget(string path)
        => ArchiveFileTypeHelper.IsArchive(path);

    public static bool CanPackEachFolderIndividually(SelectionResult selection)
        => selection.Count >= 1;

    private static string BuildPackSelectionSummary(SelectionResult selection)
    {
        if (selection.HasMarkedSelection)
        {
            int directoryCount = selection.FullPaths.Count(Directory.Exists);
            int fileCount = selection.Count - directoryCount;
            if (fileCount > 0 && directoryCount > 0)
            {
                return UiText.Format(
                    "dialog.pack.selection_summary.marked_files_folders",
                    selection.Count,
                    fileCount,
                    directoryCount);
            }
            if (directoryCount > 0)
            {
                return UiText.Format("dialog.pack.selection_summary.marked_folders", selection.Count, directoryCount);
            }
            return UiText.Format("dialog.pack.selection_summary.marked", selection.Count);
        }
        string selectedName = selection.FirstFileName ?? $"({UiText.Get("common.unknown")})";
        return UiText.Format("dialog.pack.selection_summary.selected", selectedName);
    }

    private static string BuildPackDefaultArchiveName(SelectionResult selection, string currentPath)
    {
        if (selection.Count == 1)
        {
            return (selection.FirstFileName ?? "archive") + ".zip";
        }
        string dirName = Path.GetFileName(currentPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return string.IsNullOrEmpty(dirName) ? "archive.zip" : dirName + ".zip";
    }

    public ManagedTrashOperationResult RestoreManagedTrash(IReadOnlyList<ManagedTrashRecordView> selected)
    {
        ArgumentNullException.ThrowIfNull(selected);
        int successCount = 0;
        var failures = new List<ManagedTrashOperationFailure>();
        foreach (ManagedTrashRecordView view in selected)
        {
            if (!view.CanRestore)
            {
                failures.Add(new ManagedTrashOperationFailure(
                    view.Record.OriginalName,
                    "復元できないrecordが選択されています。状態を確認してください。"));
                continue;
            }

            TrashManifestRecord record = view.Record;
            try
            {
                var item = new FileOperationUndoRedoItem
                {
                    BeforePath = record.OriginalPath,
                    BeforeName = record.OriginalName,
                    RecycleBinPath = record.TrashPath,
                    RecycleBinDeletedAtUtc = record.DeletedAtUtc
                };
                MidFdManagedTrashService.RestoreFromTrash(item, skipStatusUpdate: false);
                successCount++;
            }
            catch (Exception ex)
            {
                LogService.Warn($"[FileOperation] Failed to restore managed trash item. path={record.TrashPath}, error={ex.Message}");
                failures.Add(new ManagedTrashOperationFailure(record.OriginalName, ex.Message));
            }
        }

        return CreateManagedTrashResult(successCount, selected.Count, failures);
    }

    public ManagedTrashOperationResult DeleteManagedTrashForever(IReadOnlyList<ManagedTrashRecordView> selected)
    {
        ArgumentNullException.ThrowIfNull(selected);
        int successCount = 0;
        var failures = new List<ManagedTrashOperationFailure>();
        foreach (ManagedTrashRecordView view in selected)
        {
            if (!view.CanDeletePhysicalItem)
            {
                failures.Add(new ManagedTrashOperationFailure(
                    view.Record.OriginalName,
                    "完全削除できないrecordが選択されています。状態を確認してください。"));
                continue;
            }

            TrashManifestRecord record = view.Record;
            try
            {
                MidFdManagedTrashService.DeleteFromTrashForever(record.TrashPath, _undoRedo);
                successCount++;
            }
            catch (Exception ex)
            {
                LogService.Warn($"[FileOperation] Failed to delete managed trash item forever. path={record.TrashPath}, error={ex.Message}");
                failures.Add(new ManagedTrashOperationFailure(record.OriginalName, ex.Message));
            }
        }

        return CreateManagedTrashResult(successCount, selected.Count, failures);
    }

    public ManagedTrashOperationResult EmptyManagedTrash()
    {
        try
        {
            MidFdManagedTrashService.EmptyTrashResult emptyResult = MidFdManagedTrashService.EmptyTrashWithResult();
            // Always prune undo items ONLY for entries physically deleted, even when manifest persistence failed.
            if (emptyResult.DeletedTrashPaths.Count > 0)
            {
                _undoRedo.PruneTrashDeleteItemsByRecycleBinPaths(emptyResult.DeletedTrashPaths);
            }

            var failures = emptyResult.Failures
                .Select(msg => new ManagedTrashOperationFailure("ManagedTrash", msg))
                .ToList();
            if (!string.IsNullOrEmpty(emptyResult.ManifestError))
            {
                failures.Add(new ManagedTrashOperationFailure("Manifest", emptyResult.ManifestError));
                FileOpExitStatus status = emptyResult.DeletedCount > 0
                    ? FileOpExitStatus.PartialSuccess
                    : FileOpExitStatus.Error;
                int total = Math.Max(emptyResult.DeletedCount + emptyResult.FailedCount + emptyResult.MissingCount, 1);
                return new ManagedTrashOperationResult(
                    status,
                    emptyResult.DeletedCount,
                    total,
                    failures,
                    $"管理ゴミ箱の台帳削除に失敗しました（実体削除 {emptyResult.DeletedCount} 件、失敗 {emptyResult.FailedCount} 件、不存在保持 {emptyResult.MissingCount} 件）: {emptyResult.ManifestError}");
            }

            int totalCount = Math.Max(emptyResult.DeletedCount + emptyResult.FailedCount + emptyResult.MissingCount, 1);
            if (emptyResult.FailedCount > 0)
            {
                FileOpExitStatus status = emptyResult.DeletedCount > 0
                    ? FileOpExitStatus.PartialSuccess
                    : FileOpExitStatus.Error;
                return new ManagedTrashOperationResult(
                    status,
                    emptyResult.DeletedCount,
                    totalCount,
                    failures,
                    $"管理ゴミ箱の消去に一部失敗しました（削除 {emptyResult.DeletedCount} 件、失敗 {emptyResult.FailedCount} 件、不存在保持 {emptyResult.MissingCount} 件）。");
            }

            return new ManagedTrashOperationResult(
                FileOpExitStatus.Success,
                emptyResult.DeletedCount,
                Math.Max(emptyResult.DeletedCount, 1),
                Array.Empty<ManagedTrashOperationFailure>());
        }
        catch (Exception ex)
        {
            LogService.Error("Managed trash empty failed.", ex);
            return new ManagedTrashOperationResult(
                FileOpExitStatus.Error,
                0,
                1,
                Array.Empty<ManagedTrashOperationFailure>(),
                ex.Message);
        }
    }

    public ManagedTrashOperationResult CleanMissingManagedTrash()
    {
        try
        {
            int cleanedCount = MidFdManagedTrashService.CleanMissingTrashRecords(_undoRedo);
            return new ManagedTrashOperationResult(
                FileOpExitStatus.Success,
                cleanedCount,
                cleanedCount,
                Array.Empty<ManagedTrashOperationFailure>());
        }
        catch (Exception ex)
        {
            LogService.Error("Managed trash missing-record cleanup failed.", ex);
            return new ManagedTrashOperationResult(
                FileOpExitStatus.Error,
                0,
                1,
                Array.Empty<ManagedTrashOperationFailure>(),
                ex.Message);
        }
    }

    public Task StartManagedTrashRetentionCleanupAsync(string trigger)
        => MidFdManagedTrashService.RunRetentionCleanupAsync(
            _settings.Value,
            _undoRedo,
            trigger);

    private static ManagedTrashOperationResult CreateManagedTrashResult(
        int successCount,
        int totalCount,
        IReadOnlyList<ManagedTrashOperationFailure> failures)
    {
        FileOpExitStatus status = failures.Count == 0
            ? FileOpExitStatus.Success
            : successCount > 0
                ? FileOpExitStatus.PartialSuccess
                : FileOpExitStatus.Error;
        return new ManagedTrashOperationResult(status, successCount, totalCount, failures);
    }

    private async Task ExecuteAsync(
        FileOperationCommandRequest request,
        IFileOperationUiPort ui,
        OperationStartReservation reservation)
    {
        try
        {
            switch (request.Kind)
            {
                case FileOperationCommandKind.Copy:
                    await ExecuteCopyOrMoveAsync(request.SelectionSnapshot, isMove: false, request.DestinationDirectory, ui, request.RecordDragCopyUndo).ConfigureAwait(true);
                    break;
                case FileOperationCommandKind.Move:
                    await ExecuteCopyOrMoveAsync(request.SelectionSnapshot, isMove: true, request.DestinationDirectory, ui).ConfigureAwait(true);
                    break;
                case FileOperationCommandKind.Rename:
                    await ExecuteRenameAsync(request.SelectionSnapshot, ui).ConfigureAwait(true);
                    break;
                case FileOperationCommandKind.Delete:
                    await ExecuteDeleteAsync(request.SelectionSnapshot, request.PermanentDelete, ui).ConfigureAwait(true);
                    break;
                case FileOperationCommandKind.Paste:
                    await ExecutePasteAsync(ui).ConfigureAwait(true);
                    break;
                case FileOperationCommandKind.Cut:
                    ExecuteCut(request.SelectionSnapshot, ui);
                    break;
                case FileOperationCommandKind.Undo:
                    await ExecuteUndoRedoAsync(undo: true, ui).ConfigureAwait(true);
                    break;
                case FileOperationCommandKind.Redo:
                    await ExecuteUndoRedoAsync(undo: false, ui).ConfigureAwait(true);
                    break;
                case FileOperationCommandKind.Pack:
                    await ExecutePackAsync(
                        request.SelectionSnapshot,
                        request.ForcePackEachFolderIndividually,
                        request.PackRequestOverride,
                        ui).ConfigureAwait(true);
                    break;
                case FileOperationCommandKind.Unpack:
                    await ExecuteUnpackAsync(request.SelectionSnapshot, ui).ConfigureAwait(true);
                    break;
                case FileOperationCommandKind.CreateDirectory:
                    ExecuteCreateItem(request.SelectionSnapshot, directory: true, ui: ui, fileExtension: null);
                    break;
                case FileOperationCommandKind.CreateFile:
                    ExecuteCreateItem(
                        request.SelectionSnapshot,
                        directory: false,
                        ui: ui,
                        fileExtension: request.CreateFileExtension);
                    break;
                case FileOperationCommandKind.ChangeAttributes:
                    await ExecuteAttributeChangeAsync(request.SelectionSnapshot, ui).ConfigureAwait(true);
                    break;
                case FileOperationCommandKind.ClipboardCopy:
                    ExecuteClipboardCopy(request.SelectionSnapshot, ui);
                    break;
                case FileOperationCommandKind.ClipboardCopyZip:
                    await ExecuteClipboardCopyZipAsync(request, ui).ConfigureAwait(true);
                    break;
                case FileOperationCommandKind.ArchiveHash:
                    await ExecuteHashAsync(request.SelectionSnapshot, request.HashAlgorithm ?? SevenZipHashAlgorithm.Sha256, ui).ConfigureAwait(true);
                    break;
                case FileOperationCommandKind.EmptyManagedTrash:
                    await ExecuteEmptyManagedTrashAsync(ui).ConfigureAwait(true);
                    break;
                case FileOperationCommandKind.ExternalDropImport:
                    await ExecuteExternalDropImportAsync(request.ExternalDropImport, ui).ConfigureAwait(true);
                    break;
                case FileOperationCommandKind.CreateShortcut:
                    ExecuteCreateShortcut(request.SelectionSnapshot, ui);
                    break;
                default:
                    ui.ShowStatus(UiText.Format(
                        "application.file_operation.status.command_not_supported",
                        GetFileOperationCommandLabel(request.Kind)));
                    break;
            }
        }
        catch (OperationCanceledException)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.operation_canceled"));
        }
        catch (Exception ex)
        {
            LogService.Error($"FileOperation application workflow failed: {request.Kind}", ex);
            ui.ShowUnexpectedError(GetFileOperationCommandLabel(request.Kind), ex);
        }
        finally
        {
            try
            {
                ReleaseOperationStartReservation(reservation, ui);
            }
            finally
            {
                NotifyCompletion(request.CompletionCallback);
            }
        }
    }

    public bool TryStartArchiveExtract(ArchiveExtractRequest request, IFileOperationUiPort ui)
    {
        if (IsUncServerRootBlockedOperation(request.DestinationDirectory))
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.unc_server_root_forbidden"));
            return false;
        }

        if (_viewerState.Mode != ViewerApplicationMode.Browser || !CommandBusyPolicy.CanStartFileOperation(IsBusy))
        {
            return false;
        }

        OperationStartReservation? reservation = TryReserveOperationStart();
        if (reservation == null)
        {
            return false;
        }

        bool executionOwnsReservation = false;
        try
        {
            reservation.Origin = CaptureOperationOrigin(new FileOperationCommandRequest(
                FileOperationCommandKind.Unpack), ui).Origin;
            if (IsReadOnlyBlocked(FileOperationCommandKind.Unpack))
            {
                ui.ShowStatus(BuildReadOnlyBlockedMessage(FileOperationCommandKind.Unpack));
                return false;
            }

            _ = ExecuteArchiveExtractAsync(request, ui, reservation);
            executionOwnsReservation = true;
            return true;
        }
        finally
        {
            if (!executionOwnsReservation)
            {
                ReleaseOperationStartReservation(reservation, ui);
            }
        }
    }

    public bool TryStartArchiveExtract(
        string archivePath,
        string destinationDirectory,
        IFileOperationUiPort ui)
        => TryStartArchiveExtract(
            new ArchiveExtractRequest
            {
                ArchivePath = archivePath,
                DestinationDirectory = destinationDirectory,
                ExtractAll = true
            },
            ui);

    public bool TryStartQuickPack(SelectionResult selection, IFileOperationUiPort ui)
    {
        ArgumentNullException.ThrowIfNull(selection);
        if (IsUncServerRootBlockedOperation(null))
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.unc_server_root_forbidden"));
            return false;
        }

        string? sevenZipExecutable = SevenZipService.ResolveCliExecutable(_settings.Value.SevenZip?.ExePath);
        if (string.IsNullOrWhiteSpace(sevenZipExecutable))
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.seven_zip_pack_unavailable"));
            return false;
        }

        string archiveDirectory = Path.GetDirectoryName(selection.FirstPath ?? string.Empty) ?? CurrentOperationPath;
        string archiveName = selection.Count == 1
            ? Path.GetFileNameWithoutExtension(selection.FirstPath ?? string.Empty)
            : Path.GetFileName(archiveDirectory);
        if (string.IsNullOrEmpty(archiveName))
        {
            archiveName = "archive";
        }

        string archivePath = Path.Combine(archiveDirectory, archiveName + ".zip");
        var request = new FileOperationPackRequest(
            new PackRequest
            {
                OutputArchivePath = archivePath,
                Format = PackArchiveFormat.Zip,
                CompressionLevel = PackCompressionLevel.Normal
            },
            selection.FullPaths,
            ExistingArchiveAction: FileOperationPackExistingArchiveAction.Add);
        return TryStart(
            new FileOperationCommandRequest(
                FileOperationCommandKind.Pack,
                selection,
                PackRequestOverride: request),
            ui);
    }

    internal static string ResolveArchiveExtractErrorMessage(ArchiveExtractResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        string details = string.Join(
            Environment.NewLine,
            new[] { result.DiagnosticMessage, result.StandardError }
                .Where(message => !string.IsNullOrWhiteSpace(message)));

        if (result.FailureKind == ArchiveExecutionFailureKind.DestinationUnavailable)
        {
            string destinationMessage = UiText.Format(
                "archive.extract.destinationUnavailable",
                result.DestinationDirectory);
            return string.IsNullOrWhiteSpace(details)
                ? destinationMessage
                : destinationMessage + Environment.NewLine + Environment.NewLine + details;
        }

        if (result.Backend == ArchiveExtractionBackend.TarFallback)
        {
            string fallbackMessage = result.FailureKind switch
            {
                ArchiveExecutionFailureKind.Canceled => UiText.Get("archive.extract.tarCanceled"),
                ArchiveExecutionFailureKind.OutputLimitExceeded => UiText.Get("archive.extract.tarOutputLimit"),
                ArchiveExecutionFailureKind.OutputCallbackFailed => UiText.Get("archive.extract.tarOutputCallbackFailed"),
                ArchiveExecutionFailureKind.ProcessStartFailed => UiText.Get("archive.extract.tarStartFailed"),
                ArchiveExecutionFailureKind.ExecutionFailed => UiText.Get("archive.extract.tarExecutionFailed"),
                ArchiveExecutionFailureKind.ProcessFailed when result.ExitCode.HasValue
                    => UiText.Format("archive.extract.windowsBuiltInFailed", result.ExitCode.Value),
                _ => result.ErrorMessage ?? UiText.Get("archive.extract.failedGeneric")
            };
            string likelyReason = result.FailureKind == ArchiveExecutionFailureKind.ProcessFailed
                ? UiText.Get("archive.extract.encryptionOrSplitPossible")
                : string.Empty;
            string message = string.IsNullOrWhiteSpace(likelyReason)
                ? fallbackMessage
                : fallbackMessage + Environment.NewLine + likelyReason;
            return string.IsNullOrWhiteSpace(details)
                ? message
                : message + Environment.NewLine + Environment.NewLine + details;
        }

        if (result.Backend == ArchiveExtractionBackend.SevenZip)
        {
            string sevenZipSummary = result.FailureKind == ArchiveExecutionFailureKind.ProcessFailed
                && result.ExitCode.HasValue
                ? UiText.Format("archive.extract.sevenZipFailed", result.ExitCode.Value)
                : result.ErrorMessage ?? UiText.Get("archive.extract.failedGeneric");
            string[] sevenZipDetails = new[] { result.DiagnosticMessage, result.StandardError }
                .OfType<string>()
                .Where(detail => !string.IsNullOrWhiteSpace(detail)
                    && !sevenZipSummary.Contains(detail, StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            return sevenZipDetails.Length == 0
                ? sevenZipSummary
                : sevenZipSummary + Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, sevenZipDetails);
        }

        return result.ErrorMessage ?? UiText.Get("archive.extract.failedGeneric");
    }

    private async Task ExecuteArchiveExtractAsync(
        ArchiveExtractRequest request,
        IFileOperationUiPort ui,
        OperationStartReservation reservation)
    {
        bool operationStarted = false;
        try
        {
            CancellationToken token = BeginOperation("archive 解凍");
            operationStarted = true;
            ui.BeginOperation("archive 解凍", 1);
            AppSettings settings = _settings.Value;
            ArchiveExtractionPlan plan = await Task.Run(
                () => ArchiveExtractService.PrepareExtraction(settings.SevenZip?.ExePath, request, token),
                token).ConfigureAwait(true);
            token.ThrowIfCancellationRequested();

            IReadOnlyList<string> conflicts = plan.DestinationExpectations.Values
                .Where(e => e.ExistingObject is not null)
                .Select(e => e.Path)
                .ToList();
            if (conflicts.Count > 0)
            {
                bool approved = ui.ConfirmArchiveOverwrite(request.ArchivePath, conflicts);
                if (!approved)
                {
                    ApplyOperationResult(new FileOperationResult(
                        "Unpack",
                        FileOpExitStatus.Canceled,
                        0,
                        1,
                        destinationDir: request.DestinationDirectory,
                        nextFocusTarget: Path.GetFileName(request.ArchivePath),
                        shouldClearMarks: false), ui);
                    return;
                }
                plan = ArchiveExtractService.ApprovePlan(plan, approveExistingOverwrite: true);
            }

            ArchiveExtractResult result = await Task.Run(
                () => ArchiveExtractService.ExecuteExtraction(plan, token),
                token).ConfigureAwait(true);
            if (!result.Success)
            {
                bool isPartial = result.ExtractedEntryCount > 0;
                string summarySuffix = isPartial || result.IsUncertain
                    ? $" (確定 {result.ExtractedEntryCount} 件、うち上書き {result.OverwrittenEntryCount} 件{(result.IsUncertain ? " / 状態不明あり" : string.Empty)})"
                    : string.Empty;
                string message = ResolveArchiveExtractErrorMessage(result) + summarySuffix;
                ui.ShowError(
                    UiText.Get("archive.operation.extract"),
                    Path.GetFileName(request.ArchivePath),
                    message);
                FileOpExitStatus failStatus = result.FailureKind == ArchiveExecutionFailureKind.Canceled
                    ? FileOpExitStatus.Canceled
                    : isPartial
                        ? FileOpExitStatus.PartialSuccess
                        : FileOpExitStatus.Error;
                ApplyOperationResult(new FileOperationResult(
                    "Unpack",
                    failStatus,
                    result.ExtractedEntryCount,
                    Math.Max(1, result.ExtractedEntryCount + (failStatus == FileOpExitStatus.Error || failStatus == FileOpExitStatus.Canceled ? 1 : 0)),
                    destinationDir: request.DestinationDirectory,
                    nextFocusTarget: Path.GetFileName(request.ArchivePath),
                    shouldClearMarks: false,
                    customMessage: isPartial || result.IsUncertain ? message : null), ui);
                return;
            }

            ApplyOperationResult(new FileOperationResult(
                "Unpack",
                FileOpExitStatus.Success,
                Math.Max(1, result.ExtractedEntryCount),
                Math.Max(1, result.ExtractedEntryCount),
                destinationDir: request.DestinationDirectory,
                nextFocusTarget: Path.GetFileName(request.ArchivePath),
                shouldClearMarks: false), ui);
        }
        catch (OperationCanceledException)
        {
            ApplyOperationResult(new FileOperationResult(
                "Unpack",
                FileOpExitStatus.Canceled,
                0,
                1,
                destinationDir: request.DestinationDirectory,
                nextFocusTarget: Path.GetFileName(request.ArchivePath),
                shouldClearMarks: false), ui);
        }
        catch (Exception ex)
        {
            ui.ShowUnexpectedError(UiText.Get("archive.operation.extract"), ex);
            ApplyOperationResult(new FileOperationResult(
                "Unpack",
                FileOpExitStatus.Error,
                0,
                1,
                destinationDir: request.DestinationDirectory,
                nextFocusTarget: Path.GetFileName(request.ArchivePath),
                shouldClearMarks: false), ui);
        }
        finally
        {
            try
            {
                if (operationStarted)
                {
                    EndOperation(ui, "解凍完了");
                }
            }
            finally
            {
                ReleaseOperationStartReservation(reservation, ui);
            }
        }
    }

    private async Task ExecutePackAsync(
        SelectionResult? snapshot,
        bool forcePackEachFolderIndividually,
        FileOperationPackRequest? packRequestOverride,
        IFileOperationUiPort ui)
    {
        if (_activeOperationOrigin?.IsReadOnly == true)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.readonly_pack_blocked"));
            return;
        }

        SelectionResult selection = ResolveSelection(snapshot, ui);
        FileOperationPackRequest? packRequest = packRequestOverride
            ?? BuildPackRequest(selection, forcePackEachFolderIndividually, CurrentOperationPath, ui);
        if (packRequest == null)
        {
            return;
        }

        if (packRequest.Value.SourcePaths is { } selectedPackTargets)
        {
            selection = new SelectionResult(selectedPackTargets, selection.HasMarkedSelection);
        }

        if (!string.IsNullOrWhiteSpace(packRequest.Value.RouteError))
        {
            ui.ShowError(GetFileOperationCommandLabel(FileOperationCommandKind.Pack), "7-Zip", packRequest.Value.RouteError!);
            return;
        }

        if (packRequest.Value.IsNative)
        {
            await ExecuteNativePackDialogAsync(packRequest.Value, ui).ConfigureAwait(true);
            return;
        }

        PackRequest? request = packRequest.Value.Request;
        if (request == null)
        {
            return;
        }

        if (request.PackEachFolderIndividually)
        {
            await ExecutePackEachIndividuallyAsync(
                selection,
                request,
                packRequest.Value.ExistingArchiveAction,
                ui,
                individualTargetsResolved: packRequest.Value.SourcePaths is not null).ConfigureAwait(true);
            return;
        }

        CancellationToken token = BeginOperation("Pack");
        ui.BeginOperation("Pack", 1);
        int progressVersion = StatusVersion;
        Action<PackProgress> reportPack = CreatePackProgressReporter(ui, token, progressVersion);
        string archiveName = Path.GetFileName(request.OutputArchivePath);
        reportPack(new PackProgress(PackProgressPhase.Preparing, archiveName, null, 0, 1));
        PackOverwriteBackupSession? overwriteBackup = null;
        bool completed = false;
        try
        {
            AppSettings settings = _settings.Value;
            if (packRequest.Value.ExistingArchiveAction == FileOperationPackExistingArchiveAction.Overwrite)
            {
                overwriteBackup = PackOverwriteBackupSession.Create(
                    SevenZipService.GetPackOutputArtifacts(request.OutputArchivePath));
            }

            await Task.Run(() =>
            {
                (int ExitCode, string Output, string Error) result = _packExecutionPort.Pack(
                    settings,
                    request,
                    selection.FullPaths,
                    token,
                    progress => reportPack(progress with { ArchiveName = archiveName, CompletedArchives = 0, TotalArchives = 1 }));
                token.ThrowIfCancellationRequested();
                if (result.ExitCode != 0)
                {
                    throw new IOException(string.IsNullOrWhiteSpace(result.Error) ? "archive 圧縮に失敗しました。" : result.Error);
                }
            }, token).ConfigureAwait(true);

            completed = true;
            overwriteBackup?.Discard();
            ApplyOperationResult(new FileOperationResult(
                "Pack",
                FileOpExitStatus.Success,
                1,
                1,
                Path.GetFileName(request.OutputArchivePath),
                CurrentOperationPath,
                shouldClearMarks: false), ui);
        }
        catch (OperationCanceledException)
        {
            ApplyOperationResult(new FileOperationResult("Pack", FileOpExitStatus.Canceled, 0, 1, shouldClearMarks: false), ui);
        }
        catch (Exception ex)
        {
            ui.ShowUnexpectedError(GetFileOperationCommandLabel(FileOperationCommandKind.Pack), ex);
            ApplyOperationResult(new FileOperationResult("Pack", FileOpExitStatus.Error, 0, 1, shouldClearMarks: false), ui);
        }
        finally
        {
            if (completed)
            {
                overwriteBackup?.Discard();
            }
            else
            {
                overwriteBackup?.Restore();
            }
            EndOperation(ui, "圧縮完了");
        }
    }

    private async Task ExecutePackEachIndividuallyAsync(
        SelectionResult selection,
        PackRequest request,
        FileOperationPackExistingArchiveAction initialArchiveAction,
        IFileOperationUiPort ui,
        bool individualTargetsResolved = false)
    {
        SelectionResult? targetSelection = individualTargetsResolved
            ? selection
            : ResolvePackIndividualTargets(selection, ui);
        if (targetSelection == null || targetSelection.Count == 0)
        {
            return;
        }

        string outputDirectory = Path.GetDirectoryName(request.OutputArchivePath) ?? CurrentOperationPath;
        var outputPaths = PackOutputPathService.ResolveIndividualArchivePaths(
            outputDirectory,
            targetSelection.FullPaths,
            request.Format).ToList();
        if (PackOutputPathService.HasDuplicateOutputPaths(outputPaths))
        {
            ui.ShowError(
                GetFileOperationCommandLabel(FileOperationCommandKind.Pack),
                UiText.Get("dialog.pack.output_directory"),
                UiText.Get("dialog.pack.validation_duplicate_output_paths"));
            return;
        }
        FileOperationPackExistingArchiveAction archiveAction = initialArchiveAction;
        string? firstExisting = PackOutputPathService.FindExistingOutputArtifact(outputPaths);
        if (firstExisting != null)
        {
            FileOperationPackExistingArchiveAnswer answer = ui.ChoosePackExistingArchive(firstExisting);
            if (answer == FileOperationPackExistingArchiveAnswer.Cancel)
            {
                return;
            }
            archiveAction = answer == FileOperationPackExistingArchiveAnswer.Overwrite
                ? FileOperationPackExistingArchiveAction.Overwrite
                : FileOperationPackExistingArchiveAction.Add;
        }

        CancellationToken token = BeginOperation("Pack");
        ui.BeginOperation("Pack", targetSelection.Count);
        Action<PackProgress> reportPack = CreatePackProgressReporter(ui, token, StatusVersion);
        int successCount = 0;
        int failCount = 0;
        try
        {
            AppSettings settings = _settings.Value;

            await Task.Run(() =>
            {
                for (int index = 0; index < targetSelection.Count; index++)
                {
                    token.ThrowIfCancellationRequested();
                    string sourcePath = targetSelection.FullPaths[index];
                    string outputPath = outputPaths[index];
                    int completedArchives = index;
                    string archiveName = Path.GetFileName(outputPath);
                    reportPack(new PackProgress(PackProgressPhase.Preparing, archiveName, null, completedArchives, targetSelection.Count));
                    string[] preExistingArtifacts = SevenZipService.GetPackOutputArtifacts(outputPath).ToArray();
                    PackOverwriteBackupSession? itemBackup = null;
                    bool itemSucceeded = false;
                    try
                    {
                        if (archiveAction == FileOperationPackExistingArchiveAction.Overwrite)
                        {
                            itemBackup = PackOverwriteBackupSession.Create(preExistingArtifacts);
                        }

                        PackRequest itemRequest = new()
                        {
                            OutputArchivePath = outputPath,
                            Format = request.Format,
                            CompressionLevel = request.CompressionLevel,
                            SplitSize = request.SplitSize
                        };
                        (int ExitCode, string Output, string Error) result = _packExecutionPort.Pack(
                            settings,
                            itemRequest,
                            new[] { sourcePath },
                            token,
                            progress => reportPack(progress with { ArchiveName = archiveName, CompletedArchives = completedArchives, TotalArchives = targetSelection.Count }));
                        token.ThrowIfCancellationRequested();
                        if (result.ExitCode != 0)
                        {
                            throw new IOException(string.IsNullOrWhiteSpace(result.Error) ? "archive 圧縮に失敗しました。" : result.Error);
                        }

                        itemSucceeded = true;
                        itemBackup?.Discard();
                        successCount++;
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        failCount++;
                        ui.ShowError(GetFileOperationCommandLabel(FileOperationCommandKind.Pack), Path.GetFileName(sourcePath), ex.Message);
                    }
                    finally
                    {
                        if (!itemSucceeded)
                        {
                            itemBackup?.Restore();
                            if (archiveAction == FileOperationPackExistingArchiveAction.Overwrite
                                || preExistingArtifacts.Length == 0)
                            {
                                CleanupUnbackedPackArtifacts(
                                    SevenZipService.GetPackOutputArtifacts(outputPath),
                                    preExistingArtifacts);
                            }
                        }
                    }

                    reportPack(new PackProgress(PackProgressPhase.Finalizing, archiveName, null, index + 1, targetSelection.Count));
                }
            }, token).ConfigureAwait(true);

            FileOpExitStatus status = FileOperationPresentationHelper.NormalizeExitStatus(
                failCount > 0 ? FileOpExitStatus.Error : FileOpExitStatus.Success,
                successCount,
                targetSelection.Count,
                failCount: failCount);
            ApplyOperationResult(new FileOperationResult(
                "Pack",
                status,
                successCount,
                targetSelection.Count,
                shouldClearMarks: false,
                customMessage: status == FileOpExitStatus.Success ? "個別圧縮が完了しました。" : null,
                failCount: failCount,
                presentationCustomMessage: status == FileOpExitStatus.Success
                    ? UiText.Get("application.file_operation.status.individual_pack_completed")
                    : null), ui);
        }
        catch (OperationCanceledException)
        {
            ApplyOperationResult(new FileOperationResult(
                "Pack",
                FileOpExitStatus.Canceled,
                successCount,
                targetSelection.Count,
                shouldClearMarks: false,
                failCount: failCount), ui);
        }
        catch (Exception ex)
        {
            ui.ShowUnexpectedError(GetFileOperationCommandLabel(FileOperationCommandKind.Pack), ex);
            ApplyOperationResult(new FileOperationResult(
                "Pack",
                FileOpExitStatus.Error,
                successCount,
                targetSelection.Count,
                shouldClearMarks: false,
                failCount: failCount + 1), ui);
        }
        finally
        {
            EndOperation(ui, "圧縮完了");
        }
    }

    private sealed class DefaultPackExecutionPort : IFileOperationPackExecutionPort
    {
        public (int ExitCode, string Output, string Error) Pack(
            AppSettings settings,
            PackRequest request,
            IReadOnlyList<string> sourcePaths,
            CancellationToken cancellationToken)
            => PackOne(settings, request, sourcePaths, cancellationToken);

        public (int ExitCode, string Output, string Error) Pack(
            AppSettings settings, PackRequest request, IReadOnlyList<string> sourcePaths,
            CancellationToken cancellationToken, Action<PackProgress> onProgress)
            => PackOne(settings, request, sourcePaths, cancellationToken, onProgress);
    }

    private Action<PackProgress> CreatePackProgressReporter(IFileOperationUiPort ui, CancellationToken token, int version)
    {
        var gate = new object();
        long lastTicks = 0;
        PackProgressPhase? lastPhase = null;
        string? lastArchive = null;
        int lastCompleted = -1;
        return progress =>
        {
            lock (gate)
            {
                if (token.IsCancellationRequested || StatusVersion != version) return;
                long now = Environment.TickCount64;
                if (lastPhase == progress.Phase && lastArchive == progress.ArchiveName
                    && lastCompleted == progress.CompletedArchives && now - lastTicks < 150) return;
                lastTicks = now;
                lastPhase = progress.Phase;
                lastArchive = progress.ArchiveName;
                lastCompleted = progress.CompletedArchives;
                ui.ReportProgress(new FileOperationProgress(progress.CompletedArchives, progress.TotalArchives, progress.ArchiveName)
                { PackProgress = progress, StatusVersion = version });
            }
        };
    }

    internal static void ValidateFallbackPackOptions(PackRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.CompressionLevel != PackCompressionLevel.Normal || !string.IsNullOrWhiteSpace(request.SplitSize))
        {
            throw new InvalidOperationException(
                "現在の内蔵圧縮経路では圧縮率の指定または分割出力を適用できません。7-Zip CLIを利用できる状態にしてから再実行してください。");
        }
    }

    private static (int ExitCode, string Output, string Error) PackOne(
        AppSettings settings,
        PackRequest request,
        IReadOnlyList<string> sourcePaths,
        CancellationToken token,
        Action<PackProgress>? onProgress = null)
    {
        string archiveName = Path.GetFileName(request.OutputArchivePath);
        void Report(PackProgressPhase phase, double? percent = null, long? bytes = null, long? total = null)
            => onProgress?.Invoke(new PackProgress(phase, archiveName, percent, 0, 1, bytes, total));
        Report(PackProgressPhase.Processing);
        string? executable = SevenZipService.ResolveExecutable(settings.SevenZip?.ExePath);
        if (!string.IsNullOrWhiteSpace(executable) && File.Exists(executable))
        {
            PackCapabilityService.ValidateCliOptions(request);
            return SevenZipService.Pack(executable, sourcePaths.ToList(), request, token,
                onProgressPercent: onProgress == null ? null : percent => Report(percent == 100 ? PackProgressPhase.Finalizing : PackProgressPhase.Processing, percent));
        }

        ValidateFallbackPackOptions(request);

        if (request.Format == PackArchiveFormat.Zip)
        {
            if (onProgress == null) ZipFallbackService.Pack(request.OutputArchivePath, sourcePaths, token);
            else ZipFallbackService.Pack(request.OutputArchivePath, sourcePaths, token,
                (bytes, total) => Report(PackProgressPhase.Processing, total is > 0 ? Math.Min(100d, bytes * 100d / total.Value) : null, bytes, total),
                () => Report(PackProgressPhase.Finalizing));
            return (0, string.Empty, string.Empty);
        }

        if ((request.Format == PackArchiveFormat.SevenZip || request.Format == PackArchiveFormat.Tar)
            && TarFallbackService.IsAvailable())
        {
            (string baseDirectory, IReadOnlyList<string> relativePaths) = BuildTarPackSourceSet(sourcePaths);
            return TarFallbackService.Pack(
                request.OutputArchivePath,
                baseDirectory,
                relativePaths,
                token);
        }

        throw new FileNotFoundException(SevenZipService.BuildUnavailableMessage(settings.SevenZip?.ExePath, "archive を圧縮"));
    }

    internal static (string BaseDirectory, IReadOnlyList<string> RelativePaths) BuildTarPackSourceSet(IReadOnlyList<string> sourcePaths)
    {
        if (sourcePaths.Count == 0)
        {
            throw new InvalidOperationException("archive 圧縮対象がありません。");
        }

        string[] fullPaths = sourcePaths.Select(Path.GetFullPath).ToArray();
        string commonDirectory = Path.GetDirectoryName(fullPaths[0])
            ?? throw new InvalidOperationException("圧縮元ディレクトリを解決できません。");
        foreach (string sourcePath in fullPaths.Skip(1))
        {
            while (!FileOperationService.IsSameOrDescendantPath(commonDirectory, sourcePath))
            {
                DirectoryInfo? parent = Directory.GetParent(commonDirectory);
                if (parent == null)
                {
                    throw new InvalidOperationException("圧縮元の共通ディレクトリを解決できません。");
                }
                commonDirectory = parent.FullName;
            }
        }

        return (commonDirectory, fullPaths.Select(path => Path.GetRelativePath(commonDirectory, path)).ToArray());
    }

    private static void CleanupUnbackedPackArtifacts(
        IEnumerable<string> currentArtifacts,
        IEnumerable<string> preExistingArtifacts)
    {
        var preExistingSet = new HashSet<string>(preExistingArtifacts, StringComparer.OrdinalIgnoreCase);
        foreach (string artifact in currentArtifacts)
        {
            if (preExistingSet.Contains(artifact))
            {
                continue;
            }

            try
            {
                if (File.Exists(artifact))
                {
                    File.Delete(artifact);
                }
            }
            catch
            {
                // Best-effort cleanup of newly created incomplete output artifacts.
            }
        }
    }

    private sealed class PackOverwriteBackupSession
    {
        private readonly IReadOnlyList<(string OriginalPath, string BackupPath)> _movedFiles;

        private PackOverwriteBackupSession(IReadOnlyList<(string OriginalPath, string BackupPath)> movedFiles)
        {
            _movedFiles = movedFiles;
        }

        public static PackOverwriteBackupSession Create(IEnumerable<string> targetPaths)
        {
            var movedFiles = new List<(string OriginalPath, string BackupPath)>();
            try
            {
                foreach (string originalPath in targetPaths
                    .Where(File.Exists)
                    .Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    string directory = Path.GetDirectoryName(originalPath) ?? string.Empty;
                    string backupPath;
                    do
                    {
                        backupPath = Path.Combine(
                            directory,
                            $"{Path.GetFileName(originalPath)}.midfd-packbak-{Guid.NewGuid():N}");
                    }
                    while (File.Exists(backupPath));

                    File.Move(originalPath, backupPath);
                    movedFiles.Add((originalPath, backupPath));
                }

                return new PackOverwriteBackupSession(movedFiles);
            }
            catch
            {
                RestorePaths(movedFiles);
                throw;
            }
        }

        public void Restore() => RestorePaths(_movedFiles);

        public void Discard()
        {
            foreach ((_, string backupPath) in _movedFiles)
            {
                if (File.Exists(backupPath))
                {
                    File.Delete(backupPath);
                }
            }
        }

        private static void RestorePaths(IReadOnlyList<(string OriginalPath, string BackupPath)> movedFiles)
        {
            for (int index = movedFiles.Count - 1; index >= 0; index--)
            {
                (string originalPath, string backupPath) = movedFiles[index];
                if (File.Exists(originalPath))
                {
                    File.Delete(originalPath);
                }
                if (File.Exists(backupPath))
                {
                    File.Move(backupPath, originalPath);
                }
            }
        }
    }

    private async Task ExecuteNativePackDialogAsync(FileOperationPackRequest request, IFileOperationUiPort ui)
    {
        try
        {
            using Process? process = SevenZipService.StartNativePackDialog(
                request.NativeGuiExecutablePath!,
                request.NativeArchivePath!,
                request.SourcePaths ?? Array.Empty<string>());
            if (process == null)
            {
                throw new InvalidOperationException("7zG.exe のプロセスを開始できませんでした。");
            }

            ui.ShowStatus(UiText.Get("application.file_operation.status.seven_zip_dialog_opened"));
            await process.WaitForExitAsync().ConfigureAwait(true);
            ApplyPostOperationPlan(FileOperationPostOperationCoordinator.CreateReloadPlan(), ui);
        }
        catch (Exception ex)
        {
            ui.ShowUnexpectedError(GetFileOperationCommandLabel(FileOperationCommandKind.Pack), ex);
        }
    }

    private async Task ExecuteUnpackAsync(SelectionResult? snapshot, IFileOperationUiPort ui)
    {
        if (_activeOperationOrigin?.IsReadOnly == true)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.readonly_unpack_blocked"));
            return;
        }

        SelectionResult selection = ResolveSelection(snapshot, ui);
        IReadOnlyList<ArchiveExtractRequest>? requests = BuildUnpackRequests(
            selection,
            CurrentOperationPath,
            ui);
        if (requests == null || requests.Count == 0)
        {
            return;
        }

        CancellationToken token = BeginOperation("Unpack");
        ui.BeginOperation("Unpack", requests.Count);
        int successCount = 0;
        int failCount = 0;
        var unpackedArchives = new List<string>();
        bool unpackMarksApplied = false;
        try
        {
            AppSettings settings = _settings.Value;
            for (int index = 0; index < requests.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                ArchiveExtractRequest request = requests[index];
                try
                {
                    ArchiveExtractionPlan plan = await Task.Run(
                        () => ArchiveExtractService.PrepareExtraction(settings.SevenZip?.ExePath, request, token),
                        token).ConfigureAwait(true);
                    token.ThrowIfCancellationRequested();

                    IReadOnlyList<string> conflicts = plan.DestinationExpectations.Values
                        .Where(e => e.ExistingObject is not null)
                        .Select(e => e.Path)
                        .ToList();
                    if (conflicts.Count > 0)
                    {
                        bool approved = ui.ConfirmArchiveOverwrite(request.ArchivePath, conflicts);
                        if (!approved)
                        {
                            continue;
                        }
                        plan = ArchiveExtractService.ApprovePlan(plan, approveExistingOverwrite: true);
                    }

                    ArchiveExtractResult result = await Task.Run(
                        () => ArchiveExtractService.ExecuteExtraction(plan, token),
                        token).ConfigureAwait(true);
                    if (!result.Success)
                    {
                        string summarySuffix = result.ExtractedEntryCount > 0 || result.IsUncertain
                            ? $" (確定 {result.ExtractedEntryCount} 件、うち上書き {result.OverwrittenEntryCount} 件{(result.IsUncertain ? " / 状態不明あり" : string.Empty)})"
                            : string.Empty;
                        string detail = ResolveArchiveExtractErrorMessage(result) + summarySuffix;
                        if (result.FailureKind == ArchiveExecutionFailureKind.Canceled)
                        {
                            ui.ShowError(GetFileOperationCommandLabel(FileOperationCommandKind.Unpack), Path.GetFileName(request.ArchivePath), detail);
                            throw new OperationCanceledException(detail, token);
                        }
                        throw new IOException(detail);
                    }

                    successCount++;
                    unpackedArchives.Add(request.ArchivePath);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    failCount++;
                    ui.ShowError(GetFileOperationCommandLabel(FileOperationCommandKind.Unpack), Path.GetFileName(request.ArchivePath), ex.Message);
                }
                finally
                {
                    ui.ReportProgress(new FileOperationProgress(
                        index + 1,
                        requests.Count,
                        Path.GetFileName(request.ArchivePath)));
                }
            }

            RemoveMarksAfterFileOperation(unpackedArchives);
            unpackMarksApplied = true;

            FileOpExitStatus status = FileOperationPresentationHelper.NormalizeExitStatus(
                failCount > 0 ? FileOpExitStatus.Error : FileOpExitStatus.Success,
                successCount,
                requests.Count,
                failCount: failCount);
            ApplyOperationResult(new FileOperationResult(
                "Unpack",
                status,
                successCount,
                requests.Count,
                destinationDir: requests[0].DestinationDirectory,
                shouldClearMarks: false,
                failCount: failCount), ui);
        }
        catch (OperationCanceledException)
        {
            ApplyOperationResult(new FileOperationResult(
                "Unpack",
                FileOpExitStatus.Canceled,
                successCount,
                requests.Count,
                destinationDir: requests[0].DestinationDirectory,
                shouldClearMarks: false,
                failCount: failCount), ui);
        }
        catch (Exception ex)
        {
            ui.ShowUnexpectedError(GetFileOperationCommandLabel(FileOperationCommandKind.Unpack), ex);
            ApplyOperationResult(new FileOperationResult(
                "Unpack",
                FileOpExitStatus.Error,
                successCount,
                requests.Count,
                destinationDir: requests[0].DestinationDirectory,
                shouldClearMarks: false,
                failCount: failCount + 1), ui);
        }
        finally
        {
            if (!unpackMarksApplied)
            {
                RemoveMarksAfterFileOperation(unpackedArchives);
            }
            EndOperation(ui, "解凍完了");
        }
    }

    private void ExecuteCreateItem(
        SelectionResult? snapshot,
        bool directory,
        IFileOperationUiPort ui,
        string? fileExtension)
    {
        if (_activeOperationOrigin?.IsReadOnly == true)
        {
            return;
        }

        string? name = ui.RequestNewItemName(directory, fileExtension);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        name = NewFileExtensionHelper.ApplyToFileName(name, directory ? null : fileExtension);

        string target = Path.Combine(CurrentOperationPath, name);
        try
        {
            if (File.Exists(target) || Directory.Exists(target))
            {
                ui.ShowStatus(UiText.Format("application.file_operation.status.duplicate_item_name", name));
                return;
            }

            if (directory)
            {
                FileOperationService.CreateDirectoryForUserMutation(target);
            }
            else
            {
                // Do not overwrite a file created after the preflight check.
                using var created = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }
            bool selectCreated = _settings.Value.FileOperations?.SelectCreatedItemAfterCreate ?? true;
            string? focusTarget = selectCreated ? name : null;
            ApplyOperationResult(new FileOperationResult(
                directory ? "フォルダ作成" : "ファイル作成",
                FileOpExitStatus.Success,
                1,
                1,
                focusTarget,
                CurrentOperationPath,
                customMessage: directory ? "フォルダを作成しました。" : "ファイルを作成しました。",
                shouldClearMarks: false,
                presentationCustomMessage: UiText.Get(directory
                    ? "application.file_operation.status.directory_created"
                    : "application.file_operation.status.file_created")), ui);
        }
        catch (Exception ex)
        {
            ui.ShowUnexpectedError(GetFileOperationCommandLabel(directory
                ? FileOperationCommandKind.CreateDirectory
                : FileOperationCommandKind.CreateFile), ex);
        }
    }

    private void ExecuteCreateShortcut(SelectionResult? snapshot, IFileOperationUiPort ui)
    {
        if (_activeOperationOrigin?.IsReadOnly == true)
        {
            return;
        }

        string destinationDirectory = CurrentOperationPath;
        if (string.IsNullOrWhiteSpace(destinationDirectory) ||
            NetworkPathResolutionPolicy.TryGetUncServerRoot(destinationDirectory, out _) ||
            !Directory.Exists(destinationDirectory))
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.shortcut_current_folder_blocked"));
            return;
        }

        IReadOnlyList<string> rawTargets;
        if (snapshot != null)
        {
            rawTargets = snapshot.FullPaths;
        }
        else if (_selection.Count > 0)
        {
            rawTargets = _selection.Snapshot();
        }
        else
        {
            FileOperationSelectionContext selectionContext = ui.ReadSelectionContext();
            rawTargets = !selectionContext.IsParentEntry && !string.IsNullOrWhiteSpace(selectionContext.CurrentPath)
                ? [selectionContext.CurrentPath]
                : Array.Empty<string>();
        }

        var targets = rawTargets
            .Where(static path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (targets.Count == 0)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.shortcut_targets_missing"));
            return;
        }

        var createdPaths = new List<string>(targets.Count);
        var errors = new List<string>();
        foreach (string target in targets)
        {
            ShellLinkCreationResult created = ShellLinkCreationService.CreateShortcut(target, destinationDirectory);
            if (created.Succeeded && !string.IsNullOrWhiteSpace(created.CreatedPath))
            {
                createdPaths.Add(created.CreatedPath);
            }
            else
            {
                errors.Add($"{Path.GetFileName(target)}: {created.ErrorMessage ?? "作成に失敗しました。"}");
            }
        }

        if (createdPaths.Count == 0)
        {
            ui.ShowStatus(errors.Count > 0
                ? UiText.Format("application.file_operation.status.shortcut_creation_failed_with_details", errors[0])
                : UiText.Get("application.file_operation.status.shortcut_creation_failed"));
            ApplyOperationResult(new FileOperationResult(
                "ショートカット作成",
                FileOpExitStatus.Error,
                0,
                targets.Count,
                destinationDir: destinationDirectory,
                shouldClearMarks: false,
                failCount: targets.Count,
                customMessage: errors.Count > 0 ? $"ショートカット作成に失敗しました: {errors[0]}" : "ショートカット作成に失敗しました。",
                presentationCustomMessage: errors.Count > 0
                    ? UiText.Format("application.file_operation.status.shortcut_creation_failed_with_details", errors[0])
                    : UiText.Get("application.file_operation.status.shortcut_creation_failed")), ui);
            return;
        }

        bool selectCreated = _settings.Value.FileOperations?.SelectCreatedItemAfterCreate ?? true;
        string? focusTarget = selectCreated ? Path.GetFileName(createdPaths[0]) : null;
        bool hasErrors = errors.Count > 0;
        string message = hasErrors
            ? $"ショートカットを {createdPaths.Count} 件作成しました（失敗 {errors.Count} 件）。"
            : createdPaths.Count == 1
                ? "ショートカットを作成しました。"
                : $"ショートカットを {createdPaths.Count} 件作成しました。";

        ApplyOperationResult(new FileOperationResult(
            "ショートカット作成",
            hasErrors ? FileOpExitStatus.PartialSuccess : FileOpExitStatus.Success,
            createdPaths.Count,
            targets.Count,
            focusTarget,
            destinationDirectory,
            customMessage: message,
            shouldClearMarks: false,
            failCount: errors.Count,
            presentationCustomMessage: hasErrors
                ? UiText.Format("application.file_operation.status.shortcuts_created_with_failures", createdPaths.Count, errors.Count)
                : UiText.Format("application.file_operation.status.shortcuts_created", createdPaths.Count)), ui);
    }

    private async Task ExecuteAttributeChangeAsync(SelectionResult? snapshot, IFileOperationUiPort ui)
    {
        if (_activeOperationOrigin?.IsReadOnly == true)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.readonly_attributes_blocked"));
            return;
        }

        SelectionResult selection = ResolveSelection(snapshot, ui);
        FileOperationAttributeOptions? options = BuildAttributeOptions(selection, ui);
        if (options == null)
        {
            return;
        }

        IReadOnlyList<string> targets = ResolveAttributeTargets(selection.FullPaths, options.Value.IncludeSubdirectories);
        if (targets.Count == 0)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.attributes_apply_targets_missing"));
            return;
        }

        CancellationToken token = BeginOperation("属性 / 日時変更");
        ui.BeginOperation("属性 / 日時変更", targets.Count);
        int successCount = 0;
        int failCount = 0;
        try
        {
            await Task.Run(() =>
            {
                for (int index = 0; index < targets.Count; index++)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        ApplyAttributesAndTimestamps(targets[index], options.Value);
                        successCount++;
                    }
                    catch (Exception ex)
                    {
                        failCount++;
                        ui.ShowError(
                            UiText.Get("application.file_operation.error.operation.attributes_and_timestamps"),
                            Path.GetFileName(targets[index]),
                            ex.Message);
                    }
                    ui.ReportProgress(new FileOperationProgress(index + 1, targets.Count, Path.GetFileName(targets[index])));
                }
            }, token).ConfigureAwait(true);
            FileOpExitStatus status = FileOperationPresentationHelper.NormalizeExitStatus(
                failCount > 0 ? FileOpExitStatus.Error : FileOpExitStatus.Success,
                successCount,
                targets.Count,
                failCount: failCount);
            ApplyOperationResult(new FileOperationResult(
                "属性 / 日時変更",
                status,
                successCount,
                targets.Count,
                destinationDir: CurrentOperationPath,
                shouldClearMarks: false,
                customMessage: $"属性/日時を変更しました。({successCount} 件 / 失敗 {failCount} 件)",
                failCount: failCount,
                presentationCustomMessage: UiText.Format(
                    "application.file_operation.status.attributes_changed",
                    successCount,
                    failCount)), ui);
        }
        finally
        {
            EndOperation(ui, "属性 / 日時変更完了");
        }
    }

    private static IReadOnlyList<string> ResolveAttributeTargets(IReadOnlyList<string> roots, bool includeSubdirectories)
    {
        var result = new List<string>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string root in roots)
        {
            if (!visited.Add(root) || (!File.Exists(root) && !Directory.Exists(root))) continue;
            result.Add(root);
            if (!includeSubdirectories || !Directory.Exists(root)) continue;
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                string current = pending.Pop();
                try
                {
                    foreach (string file in Directory.EnumerateFiles(current))
                    {
                        if (visited.Add(file)) result.Add(file);
                    }
                    foreach (string directory in Directory.EnumerateDirectories(current))
                    {
                        if (!visited.Add(directory)) continue;
                        result.Add(directory);
                        if (!ReparsePointHelper.IsReparsePoint(directory)) pending.Push(directory);
                    }
                }
                catch
                {
                    // Keep the existing partial-operation contract: unreadable descendants are reported by their parent operation.
                }
            }
        }
        return new ReadOnlyCollection<string>(result);
    }

    private static void ApplyAttributesAndTimestamps(string path, FileOperationAttributeOptions options)
    {
        FileAttributes current = File.GetAttributes(path);
        FileAttributes next = ApplyAttributeAction(current, FileAttributes.ReadOnly, options.ReadOnlyAction);
        next = ApplyAttributeAction(next, FileAttributes.Hidden, options.HiddenAction);
        next = ApplyAttributeAction(next, FileAttributes.System, options.SystemAction);
        next = ApplyAttributeAction(next, FileAttributes.Archive, options.ArchiveAction);

        bool changeTimestamps = options.ChangeLastWriteTime || options.ChangeCreationTime || options.ChangeLastAccessTime;
        bool clearedReadOnly = changeTimestamps && (current & FileAttributes.ReadOnly) != 0;
        if (clearedReadOnly)
        {
            File.SetAttributes(path, current & ~FileAttributes.ReadOnly);
        }

        try
        {
            bool directory = Directory.Exists(path);
            if (options.ChangeLastWriteTime) { if (directory) Directory.SetLastWriteTime(path, options.LastWriteTime); else File.SetLastWriteTime(path, options.LastWriteTime); }
            if (options.ChangeCreationTime) { if (directory) Directory.SetCreationTime(path, options.CreationTime); else File.SetCreationTime(path, options.CreationTime); }
            if (options.ChangeLastAccessTime) { if (directory) Directory.SetLastAccessTime(path, options.LastAccessTime); else File.SetLastAccessTime(path, options.LastAccessTime); }
            if (next != current || clearedReadOnly) File.SetAttributes(path, next);
        }
        catch
        {
            if (clearedReadOnly)
            {
                try { File.SetAttributes(path, current); }
                catch (Exception restoreError)
                {
                    LogService.Warn($"Failed to restore original attributes after timestamp error: {path}; {restoreError.Message}");
                }
            }
            throw;
        }
    }

    private static FileAttributes ApplyAttributeAction(FileAttributes current, FileAttributes bit, FileOperationAttributeChangeAction action)
        => action switch
        {
            FileOperationAttributeChangeAction.Set => current | bit,
            FileOperationAttributeChangeAction.Clear => current & ~bit,
            _ => current
        };

    private async Task ExecuteRenameAsync(SelectionResult? snapshot, IFileOperationUiPort ui)
    {
        if (_activeOperationOrigin?.IsReadOnly == true)
        {
            return;
        }

        SelectionResult selection = ResolveSelection(snapshot, ui);
        if (selection.Count == 0)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.rename_targets_missing"));
            return;
        }

        if (!TryResolveMultiMarkSelectionAction(
                GetFileOperationCommandLabel(FileOperationCommandKind.Rename),
                UiText.Get("application.file_operation.status.rename_canceled"),
                selection,
                ui,
                out selection))
        {
            return;
        }

        FileOperationRenamePlan plan = BuildRenamePlan(selection, ui);
        if (plan.Canceled || plan.Items.Count == 0)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.rename_canceled"));
            return;
        }

        IReadOnlyList<RenamePreviewItem> applicable = plan.Items.Where(item => item.WillRename).ToList();
        if (applicable.Count == 0)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.no_changes"));
            return;
        }

        CancellationToken token = BeginOperation("Rename");
        ui.BeginOperation("Rename", applicable.Count);
        var successful = new List<(RenamePreviewItem Item, VerifiedObjectStamp Identity)>();
        int failures = 0;
        try
        {
            await Task.Run(() =>
            {
                for (int index = 0; index < applicable.Count; index++)
                {
                    token.ThrowIfCancellationRequested();
                    RenamePreviewItem item = applicable[index];
                    try
                    {
                        VerifiedObjectStamp beforeStamp = VerifiedFileSystemOperations.CaptureRequired(item.SourcePath);
                        VerifiedObjectStamp afterStamp = FileOperationService.RenameVerified(item.SourcePath, item.DestinationPath, beforeStamp, ObjectMatchMode.SameObject);
                        successful.Add((item, afterStamp));
                        ui.ReportProgress(new FileOperationProgress(index + 1, applicable.Count, item.DestinationName));
                    }
                    catch (Exception ex)
                    {
                        failures++;
                        ui.ShowError(GetFileOperationCommandLabel(FileOperationCommandKind.Rename), item.SourceName, ex.Message);
                        break;
                    }
                }
            }, token).ConfigureAwait(true);

            if (successful.Count > 0)
            {
                _undoRedo.RecordBatch(
                    FileOperationUndoRedoOperation.Rename,
                    FileOperationUndoRedoService.CreateRenameBatch(successful));
            }

            FileOpExitStatus status = FileOperationPresentationHelper.NormalizeExitStatus(
                failures > 0 ? FileOpExitStatus.Error : FileOpExitStatus.Success,
                successful.Count,
                selection.Count,
                skipCount: Math.Max(0, selection.Count - successful.Count - failures),
                failCount: failures);
            ApplyOperationResult(new FileOperationResult(
                "Rename",
                status,
                successful.Count,
                selection.Count,
                successful.LastOrDefault().Item?.DestinationName,
                shouldClearMarks: status is FileOpExitStatus.Success or FileOpExitStatus.PartialSuccess or FileOpExitStatus.Skipped,
                customMessage: FileOperationPresentationHelper.GetRenameResultStatusMessage(
                    new FileOperationResult(
                        "Rename",
                        status,
                        successful.Count,
                        selection.Count,
                        skipCount: Math.Max(0, selection.Count - successful.Count - failures),
                        failCount: failures)),
                skipCount: Math.Max(0, selection.Count - successful.Count - failures),
                failCount: failures,
                presentationCustomMessage: FileOperationPresentationHelper.GetRenameResultPresentationMessage(
                    new FileOperationResult(
                        "Rename",
                        status,
                        successful.Count,
                        selection.Count,
                        skipCount: Math.Max(0, selection.Count - successful.Count - failures),
                        failCount: failures))), ui);
        }
        finally
        {
            EndOperation(ui, "リネーム完了");
        }
    }

    private async Task ExecuteCopyAsync(SelectionResult? snapshot, IFileOperationUiPort ui)
    {
        await ExecuteCopyOrMoveAsync(snapshot, isMove: false, destinationDirectory: null, ui).ConfigureAwait(true);
    }

    private async Task ExecuteMoveAsync(SelectionResult? snapshot, IFileOperationUiPort ui)
    {
        if (_activeOperationOrigin?.IsReadOnly == true)
        {
            return;
        }

        await ExecuteCopyOrMoveAsync(snapshot, isMove: true, destinationDirectory: null, ui).ConfigureAwait(true);
    }

    private async Task ExecuteHashAsync(
        SelectionResult? snapshot,
        SevenZipHashAlgorithm algorithm,
        IFileOperationUiPort ui)
    {
        SelectionResult selection = ResolveSelection(snapshot, ui);
        if (selection.Count == 0)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.hash_targets_missing"));
            return;
        }
        if (selection.FullPaths.Any(Directory.Exists))
        {
            ui.ShowError(
                UiText.Get("command.archive.hash.name"),
                UiText.Get("dialog.pack.all_selected_items"),
                UiText.Get("application.file_operation.error.directory_hash_unsupported"));
            return;
        }

        AppSettings settings = _settings.Value;
        string? executable = SevenZipService.ResolveExecutable(settings.SevenZip?.ExePath);
        if (string.IsNullOrWhiteSpace(executable) || !File.Exists(executable))
        {
            string hashOperation = UiText.Get("command.archive.hash.name");
            string hashAction = UiText.Get("application.file_operation.error.hash_action");
            string unavailableKey = string.IsNullOrWhiteSpace(settings.SevenZip?.ExePath)
                ? "archive.sevenZipUnavailable.notConfigured"
                : "archive.sevenZipUnavailable.configuredPathMissing";
            ui.ShowError(hashOperation, "7-Zip", UiText.Format(unavailableKey, hashAction));
            return;
        }

        string targetSummary = selection.Count == 1
            ? Path.GetFileName(selection.FirstPath ?? string.Empty)
            : UiText.Format(
                "application.file_operation.error.hash.target_summary_multiple",
                Path.GetFileName(selection.FirstPath ?? string.Empty),
                selection.Count - 1);
        CancellationToken token = BeginOperation("CRC/SHA 計算");
        ui.BeginOperation("CRC/SHA 計算", selection.Count);
        try
        {
            (int ExitCode, string Output, string Error) result = await SevenZipService.HashAsync(
                executable,
                selection.FullPaths.ToList(),
                algorithm,
                token).ConfigureAwait(true);
            token.ThrowIfCancellationRequested();
            if (result.ExitCode == 0)
            {
                ui.ShowHashResult(targetSummary, algorithm, result.Output);
                ui.ShowStatus(UiText.Get("application.file_operation.status.hash_completed"));
            }
            else
            {
                ui.ShowError(
                    UiText.Get("command.archive.hash.name"),
                    targetSummary,
                    string.IsNullOrWhiteSpace(result.Error)
                        ? UiText.Get("application.file_operation.error.hash_failed")
                        : result.Error);
            }
        }
        finally
        {
            EndOperation(ui, "CRC/SHA 計算完了");
        }
    }

    private async Task<FileOperationResult?> ExecuteCopyOrMoveAsync(
        SelectionResult? snapshot,
        bool isMove,
        string? destinationDirectory,
        IFileOperationUiPort ui,
        bool recordDragCopyUndo = false,
        TransferQueueTaskDefinition? preparedTask = null,
        CancellationToken queuedCancellation = default,
        IReadOnlySet<int>? completedActionIndexes = null,
        int? queuedAttempt = null,
        IReadOnlySet<int>? explicitlySkippedActionIndexes = null)
    {
        if (isMove && ((preparedTask?.Origin?.IsReadOnly ?? _activeOperationOrigin?.IsReadOnly) == true
            || preparedTask?.OriginTargets?.Any(target => target.HasReadOnlyOrigin) == true))
        {
            return null;
        }

        SelectionResult selection = preparedTask?.Selection ?? ResolveSelection(snapshot, ui);
        string operation = isMove ? "移動" : "コピー";
        if (selection.Count == 0)
        {
        ui.ShowStatus(UiText.Format(
            "application.file_operation.status.operation_targets_missing",
            GetFileOperationCommandLabel(isMove ? FileOperationCommandKind.Move : FileOperationCommandKind.Copy)));
            return null;
        }

        if (preparedTask is null
            && !TryResolveMultiMarkSelectionAction(
                GetFileOperationCommandLabel(isMove ? FileOperationCommandKind.Move : FileOperationCommandKind.Copy),
                UiText.Format(
                    "application.file_operation.status.command_canceled",
                    GetFileOperationCommandLabel(isMove ? FileOperationCommandKind.Move : FileOperationCommandKind.Copy)),
                selection,
                ui,
                out selection))
        {
            return null;
        }

        FileOperationDestinationSelection destination;
        if (preparedTask is not null)
        {
            destination = new FileOperationDestinationSelection(
                preparedTask.DestinationDirectory,
                preparedTask.CreateDestinationDirectory);
        }
        else if (!string.IsNullOrWhiteSpace(destinationDirectory))
        {
            destination = new FileOperationDestinationSelection(destinationDirectory, NeedsCreateDirectory: false);
        }
        else if (!TryBuildDestinationSelection(
                     operation,
                     ref selection,
                     ui,
                     out destination,
                     isMove ? FileOperationCommandKind.Move : FileOperationCommandKind.Copy))
        {
            return null;
        }

        if (preparedTask is null && destination.NeedsCreateDirectory && !ui.ConfirmCreateDirectory(destination.Directory))
        {
            return null;
        }

        bool createdDestinationForOperation = false;
        if (destination.NeedsCreateDirectory && !Directory.Exists(destination.Directory))
        {
            if (File.Exists(destination.Directory))
            {
                throw new IOException($"移動先に同名のファイルがあります: {destination.Directory}");
            }
            Directory.CreateDirectory(destination.Directory);
            createdDestinationForOperation = true;
        }

        var actions = new List<PlannedFileOperation>();
        CopyCollisionDecision? copyCollisionApplyToAll = null;
        DirectoryMergeDecision? directoryMergeApplyToAll = null;
        if (preparedTask is not null)
        {
            actions.AddRange(preparedTask.Actions.Select(ToPlannedFileOperation));
        }
        else
        {
            bool renameSameDirectoryToAll = false;
            foreach (string sourcePath in selection.FullPaths)
            {
                string destinationPath = Path.Combine(destination.Directory, Path.GetFileName(sourcePath));
                if (!TryPlanActions(
                        sourcePath,
                        destinationPath,
                        isMove,
                        selection.Count,
                        ui,
                        ref renameSameDirectoryToAll,
                        ref copyCollisionApplyToAll,
                        ref directoryMergeApplyToAll,
                        actions))
                {
                    return null;
                }
            }
        }

        if (preparedTask is null)
        {
            for (int index = 0; index < actions.Count; index++)
            {
                actions[index] = actions[index] with
                {
                    DestinationSnapshot = TransferPathSnapshot.Capture(actions[index].DestinationPath),
                    SourceSnapshot = TransferPathSnapshot.Capture(actions[index].SourcePath)
                };
            }
        }

        CancellationToken operationToken = BeginOperation(isMove ? "Move" : "Copy");
        if (preparedTask is not null)
        {
            ui.ObserveTransferOperationStarted(isMove ? "Move" : "Copy", actions.Count);
        }
        for (int index = 0; index < actions.Count; index++)
        {
            PlannedFileOperation action = actions[index];
            if (completedActionIndexes?.Contains(index) == true
                || explicitlySkippedActionIndexes?.Contains(index) == true
                || action.Skip || ReparsePointHelper.Exists(action.SourcePath))
            {
                continue;
            }

            actions[index] = action with { Skip = true };
            string message = $"移動元が見つからないため、この項目をスキップして続行します: {action.SourcePath}";
            if (preparedTask is not null)
            {
                _transferQueue.AppendLog(preparedTask.Id, $"Skip: {action.SourcePath}", queuedAttempt ?? 1);
            }
            ui.ShowStatus(UiText.Format(
                "application.file_operation.status.transfer_source_missing_skipped",
                action.SourcePath));
        }
        Guid transferOperationId = Guid.NewGuid();
        Guid? trackedTransferTaskId = preparedTask?.Id;
        int trackedTransferAttempt = queuedAttempt ?? 1;
        CancellationToken trackedTransferCancellation = CancellationToken.None;
        bool immediateTrackingStarted = false;
        FileOperationResult? finalResult = null;
        try
        {
        if (preparedTask is null)
        {
            if (!TryStartImmediateTransferTracking(
                    transferOperationId,
                    isMove ? FileOperationCommandKind.Move : FileOperationCommandKind.Copy,
                    selection,
                    destination.Directory,
                    actions,
                    isMove ? "移動（即時）" : "コピー（即時）",
                    recordDragCopyUndo,
                    out trackedTransferAttempt,
                    out trackedTransferCancellation))
            {
                EndOperation(ui, "転送状態を開始できなかったため、転送を開始しませんでした。");
                return null;
            }

            immediateTrackingStarted = true;
            trackedTransferTaskId = transferOperationId;
        }

        CancellationToken[] transferCancellationTokens = new[]
            { operationToken, queuedCancellation, trackedTransferCancellation }
            .Where(candidate => candidate.CanBeCanceled)
            .Distinct()
            .ToArray();
        using CancellationTokenSource? linkedCancellation = transferCancellationTokens.Length > 1
            ? CancellationTokenSource.CreateLinkedTokenSource(transferCancellationTokens)
            : null;
        CancellationToken token = linkedCancellation?.Token ?? operationToken;
        int successCount = preparedTask is null ? 0 : (completedActionIndexes?.Count ?? 0);
        int skipCount = actions.Count(action => action.Skip);
        int failCount = 0;
        int verifiedHelperSuccessCount = 0;
        var transferUndoItems = new List<FileOperationUndoRedoItem>();
        var transferUndoWarnings = new List<TransferUndoRedoWarning>();
        string? focusTarget = null;
        var successfulSourcePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var successfulMoveSourceDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var verifiedPreparedLinkSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        HashSet<string> selectedSourcePaths = selection.FullPaths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool sourceMarksApplied = false;
        bool transferMutationObserved = false;
        var helperCreatedParentPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (preparedTask is null)
            {
                ui.ObserveTransferOperationStarted(isMove ? "Move" : "Copy", actions.Count);
                for (int index = 0; index < actions.Count; index++)
                {
                    if (actions[index].Skip)
                    {
                        _transferQueue.ReportActionSkipped(
                            transferOperationId,
                            trackedTransferAttempt,
                            index,
                            "転送開始前に対象外となりました。");
                    }
                }
                PublishTransferQueueChanged(ui, force: true);
            }
            var moveFinalizationEvidenceForAttempt = preparedTask is not null
                ? new Dictionary<int, TransferMoveFinalizationEvidence>(_transferQueue.GetMoveFinalizationEvidence(preparedTask.Id))
                : new Dictionary<int, TransferMoveFinalizationEvidence>();
            var moveCheckpointAtAttemptStart = new Dictionary<int, TransferMoveFinalizationEvidence>(moveFinalizationEvidenceForAttempt);
            IReadOnlyList<LinkOperationRoot> finalLinkRoots = BuildFinalLinkRoots(
                actions.Where((_, index) => completedActionIndexes?.Contains(index) != true
                    && explicitlySkippedActionIndexes?.Contains(index) != true).ToList(),
                selection.FullPaths);
            IReadOnlyList<LinkOperationRoot> helperRoots = isMove
                ? LinkOperationPreparationService.BuildCrossVolumeMoveRoots(finalLinkRoots)
                : finalLinkRoots;
            IReadOnlySet<string>? priorPreparedLinks = trackedTransferTaskId is { } linkTrackingId
                ? _transferQueue.GetPreparedLinkSources(linkTrackingId)
                : null;
            IReadOnlySet<string> priorExplicitlySkippedLinks = moveFinalizationEvidenceForAttempt.Values
                .Where(evidence => evidence.Checkpoint.ItemCheckpoints is not null)
                .SelectMany(evidence => evidence.Checkpoint.ItemCheckpoints!.Values)
                .Where(item => item.IsReparsePoint && item.State == TransferItemExecutionState.Skipped)
                .Select(item => Path.GetFullPath(item.SourcePath))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var destinationDirectoryIdentitiesBeforeHelper = new Dictionary<int, TransferFileSnapshot>();
            var helperCheckpointItemsByAction = new Dictionary<int, Dictionary<string, TransferActionItemCheckpoint>>();
            string? helperCheckpointFailureMessage = null;
            var helperDestinationPreimages = new Dictionary<string, LinkDestinationPreimage>(StringComparer.OrdinalIgnoreCase);
            foreach (LinkOperationPlanItem item in LinkOperationPlanService.BuildCopyPlan(helperRoots).Items)
            {
                try
                {
                    helperDestinationPreimages[Path.GetFullPath(item.DestinationPath)] = CaptureLinkDestinationPreimage(item.DestinationPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
                {
                    helperCheckpointFailureMessage ??= $"helper要求前にdestination identityを確認できません: {item.DestinationPath} — {ex.Message}";
                }
            }

            bool DestinationMatchesPreimage(string path)
            {
                if (!helperDestinationPreimages.TryGetValue(Path.GetFullPath(path), out LinkDestinationPreimage expected))
                {
                    return false;
                }
                LinkDestinationPreimage current = CaptureLinkDestinationPreimage(path);
                return current == expected;
            }
            foreach (LinkOperationRoot root in helperRoots)
            {
                int rootActionIndex = actions.FindIndex(action => action.IsDirectory
                    && string.Equals(action.SourcePath, root.SourcePath, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(action.DestinationPath, root.DestinationPath, StringComparison.OrdinalIgnoreCase));
                if (rootActionIndex < 0
                    || actions[rootActionIndex].DestinationSnapshot is not { Exists: true, IsReparsePoint: false })
                {
                    continue;
                }
                try
                {
                    destinationDirectoryIdentitiesBeforeHelper[rootActionIndex] =
                        TransferExecutionPort.CaptureTransferDirectoryIdentity(actions[rootActionIndex].DestinationPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    transferUndoWarnings.Add(new TransferUndoRedoWarning(
                        $"既存destination directory identityをhelper開始前に確認できませんでした: {actions[rootActionIndex].DestinationPath} — {ex.Message}",
                        UiText.Format("application.file_operation.transfer_completion.destination_identity_unavailable", actions[rootActionIndex].DestinationPath, ex.Message)));
                }
            }

            void ReportCheckpointItem(int actionIndex, TransferActionItemCheckpoint checkpointItem)
            {
                PlannedFileOperation action = actions[actionIndex];
                if (!helperCheckpointItemsByAction.TryGetValue(actionIndex, out Dictionary<string, TransferActionItemCheckpoint>? recordedItems))
                {
                    recordedItems = new Dictionary<string, TransferActionItemCheckpoint>(StringComparer.OrdinalIgnoreCase);
                    helperCheckpointItemsByAction[actionIndex] = recordedItems;
                }
                recordedItems[Path.GetFullPath(checkpointItem.SourcePath)] = checkpointItem;

                TransferMoveCheckpoint? current = moveFinalizationEvidenceForAttempt.TryGetValue(actionIndex, out TransferMoveFinalizationEvidence? existingEvidence)
                    ? existingEvidence.Checkpoint
                    : null;
                var itemCheckpoints = new Dictionary<string, TransferActionItemCheckpoint>(StringComparer.OrdinalIgnoreCase);
                if (current?.ItemCheckpoints is not null)
                {
                    foreach ((string key, TransferActionItemCheckpoint value) in current.ItemCheckpoints)
                        itemCheckpoints[key] = value;
                }

                if (action.IsDirectory && !action.IsDirectoryMergeRoot && action.SourceSnapshot?.IsReparsePoint != true)
                {
                    string rootSourcePath = Path.GetFullPath(action.SourcePath);
                    if (!itemCheckpoints.ContainsKey(rootSourcePath))
                    {
                        TransferFileSnapshot sourceIdentity = TransferExecutionPort.CaptureTransferDirectoryIdentity(action.SourcePath);
                        TransferFileSnapshot? destinationIdentity = destinationDirectoryIdentitiesBeforeHelper.TryGetValue(actionIndex, out TransferFileSnapshot capturedDestination)
                            ? capturedDestination
                            : null;
                        itemCheckpoints[rootSourcePath] = new TransferActionItemCheckpoint(
                            rootSourcePath,
                            Path.GetFullPath(action.DestinationPath),
                            IsDirectory: true,
                            IsReparsePoint: false,
                            WasOverwritten: false,
                            State: TransferItemExecutionState.NotCompleted,
                            SourceIdentity: sourceIdentity,
                            DestinationIdentity: destinationIdentity);
                    }
                }

                itemCheckpoints[Path.GetFullPath(checkpointItem.SourcePath)] = checkpointItem;
                TransferMoveCheckpoint merged = new(
                    action.SourcePath,
                    action.DestinationPath,
                    action.IsDirectory,
                    itemCheckpoints);
                int checkpointAttempt = queuedAttempt ?? 1;
                Guid checkpointTaskId = preparedTask?.Id ?? transferOperationId;
                if (trackedTransferTaskId is { } taskIdForCheckpoint)
                {
                    if (!_transferQueue.ReportMoveCheckpoint(taskIdForCheckpoint, actionIndex, checkpointAttempt, merged))
                        throw new InvalidOperationException("helper成立結果を現在のtransfer task／attemptへ保存できませんでした。");
                    if (_transferQueue.GetMoveFinalizationEvidence(taskIdForCheckpoint).TryGetValue(actionIndex, out TransferMoveFinalizationEvidence? stored))
                    {
                        moveFinalizationEvidenceForAttempt[actionIndex] = stored;
                        return;
                    }
                    throw new InvalidOperationException("helper成立結果のtransfer checkpointを再取得できませんでした。");
                }

                moveFinalizationEvidenceForAttempt[actionIndex] = new TransferMoveFinalizationEvidence(
                    checkpointTaskId,
                    actionIndex,
                    checkpointAttempt,
                    TransferCheckpointSnapshot.Freeze(merged));
            }

            void RecordCreatedHelperParent(LinkCreatedParent createdParent)
            {
                // The directory was created by this operation even if it cannot be
                // represented by a source Action (for example, a shared destination parent).
                helperCreatedParentPaths.Add(Path.GetFullPath(createdParent.Path));
                if (!TryMapCreatedLinkParent(actions, createdParent.Path, out int actionIndex, out string sourceDirectoryPath))
                {
                    transferUndoWarnings.Add(new TransferUndoRedoWarning(
                        $"転送元Actionに対応しないhelper共通親directoryは架空のcheckpointへ割り当てず保持しました: {createdParent.Path}",
                        UiText.Format("application.file_operation.transfer_completion.unmapped_helper_parent_retained", createdParent.Path)));
                    return;
                }

                try
                {
                    TransferFileSnapshot destinationIdentity = createdParent.Snapshot
                        ?? TransferExecutionPort.CaptureTransferDirectoryIdentity(createdParent.Path);
                    if (!TransferExecutionPort.TransferDirectoryObjectIdentityMatches(createdParent.Path, createdParent.Identity))
                    {
                        throw new IOException($"helper作成親directoryのidentityが作成直後に変化しました: {createdParent.Path}");
                    }
                    TransferFileSnapshot sourceIdentity = TransferExecutionPort.CaptureTransferDirectoryIdentity(sourceDirectoryPath);
                    ReportCheckpointItem(actionIndex, new TransferActionItemCheckpoint(
                        Path.GetFullPath(sourceDirectoryPath),
                        Path.GetFullPath(createdParent.Path),
                        IsDirectory: true,
                        IsReparsePoint: false,
                        WasOverwritten: false,
                        State: TransferItemExecutionState.DestinationCommitted,
                        SourceIdentity: sourceIdentity,
                        DestinationIdentity: destinationIdentity,
                        CreatedDestinationDirectory: true));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
                {
                    helperCheckpointFailureMessage ??= $"helper作成親directoryを転送checkpointへ記録できません: {createdParent.Path} — {ex.Message}";
                }
            }

            void ForgetCreatedHelperParent(LinkCreatedParent cleanedParent)
            {
                helperCreatedParentPaths.Remove(Path.GetFullPath(cleanedParent.Path));
                if (!TryMapCreatedLinkParent(actions, cleanedParent.Path, out int actionIndex, out string sourceDirectoryPath))
                {
                    return;
                }

                string sourceKey = Path.GetFullPath(sourceDirectoryPath);
                if (trackedTransferTaskId is { } taskIdForRemoval)
                {
                    if (!_transferQueue.RemoveCreatedDestinationDirectoryCheckpoint(
                            taskIdForRemoval,
                            actionIndex,
                            trackedTransferAttempt,
                            sourceKey,
                            cleanedParent.Path,
                            cleanedParent.Identity))
                    {
                        throw new InvalidOperationException($"identity確認後にcleanupしたhelper親directoryのcheckpointを除去できません: {cleanedParent.Path}");
                    }
                    if (_transferQueue.GetMoveFinalizationEvidence(taskIdForRemoval)
                        .TryGetValue(actionIndex, out TransferMoveFinalizationEvidence? stored))
                    {
                        moveFinalizationEvidenceForAttempt[actionIndex] = stored;
                    }
                    else
                    {
                        moveFinalizationEvidenceForAttempt.Remove(actionIndex);
                    }
                }

                if (helperCheckpointItemsByAction.TryGetValue(actionIndex, out Dictionary<string, TransferActionItemCheckpoint>? recordedItems))
                {
                    recordedItems.Remove(sourceKey);
                }
            }

            void CleanupHelperParents(IEnumerable<LinkCreatedParent> parents)
            {
                _ = LinkOperationPreparationService.CleanupCreatedParents(parents, ForgetCreatedHelperParent);
            }

            LinkOperationPreparationResult linkPreparation = await LinkOperationPreparationService.PrepareAsync(
                helperRoots,
                allowHelper: !isMove || helperRoots.Count > 0,
                plan => helperCheckpointFailureMessage is null
                    ? ui.ChooseLinkOperation(plan)
                    : LinkOperationDecision.Cancel,
                plan => LinkOperationPreparationService.EnsureDestinationParents(plan, RecordCreatedHelperParent, ForgetCreatedHelperParent),
                CleanupHelperParents,
                _linkCopyPort.CopyAsync,
                isMove ? "move-link" : "copy-link",
                token,
                priorPreparedLinks,
                priorExplicitlySkippedLinks).ConfigureAwait(true);

            IReadOnlyList<LinkOperationPlanItem> submittedLinkItems = linkPreparation.SubmittedItems ?? Array.Empty<LinkOperationPlanItem>();
            foreach (string skippedSource in linkPreparation.ExplicitlySkippedSources ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase))
            {
                LinkOperationPlanItem? skippedPlanItem = linkPreparation.Plan.Items.FirstOrDefault(item =>
                    string.Equals(Path.GetFullPath(item.SourcePath), Path.GetFullPath(skippedSource), StringComparison.OrdinalIgnoreCase));
                if (skippedPlanItem is null || !TryMapLinkPlanItemToAction(actions, skippedPlanItem, out int skippedActionIndex))
                {
                    helperCheckpointFailureMessage ??= $"明示SkipされたlinkをActionへ対応付けられません: {skippedSource}";
                    continue;
                }

                TransferFileSnapshot? skippedSourceIdentity = null;
                uint? skippedSourceTag = null;
                string? skippedSourceTarget = null;
                bool skippedIsDirectory = skippedPlanItem.Kind is LinkOperationKind.DirectorySymbolicLink or LinkOperationKind.Junction;
                try
                {
                    TransferPreparedLinkSnapshot sourceLink = TransferExecutionPort.CapturePreparedLinkSnapshot(skippedPlanItem.SourcePath);
                    skippedSourceIdentity = sourceLink.FileSnapshot;
                    skippedSourceTag = sourceLink.ReparseTag;
                    skippedSourceTarget = sourceLink.LinkTarget;
                    skippedIsDirectory = sourceLink.IsDirectory;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    transferUndoWarnings.Add(new TransferUndoRedoWarning(
                        $"明示Skipされたlinkのsource identityを取得できませんでした: {skippedPlanItem.SourcePath} — {ex.Message}",
                        UiText.Format("application.file_operation.transfer_completion.skipped_link_identity_unavailable", skippedPlanItem.SourcePath, ex.Message)));
                }

                try
                {
                    ReportCheckpointItem(skippedActionIndex, new TransferActionItemCheckpoint(
                        Path.GetFullPath(skippedPlanItem.SourcePath),
                        Path.GetFullPath(skippedPlanItem.DestinationPath),
                        skippedIsDirectory,
                        IsReparsePoint: true,
                        WasOverwritten: false,
                        State: TransferItemExecutionState.Skipped,
                        SourceIdentity: skippedSourceIdentity,
                        FailureMessage: "利用者がlink itemを明示的にスキップしました。",
                        SourceLinkReparseTag: skippedSourceTag,
                        SourceLinkTarget: skippedSourceTarget));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
                {
                    helperCheckpointFailureMessage ??= $"明示Skipされたlink checkpointを保存できません: {skippedPlanItem.SourcePath} — {ex.Message}";
                }
            }

            if (linkPreparation.CommunicationFailure is not null && linkPreparation.HelperMayHaveMutated)
            {
                foreach (LinkOperationPlanItem item in submittedLinkItems)
                {
                    if (!TryMapLinkPlanItemToAction(actions, item, out int actionIndex))
                    {
                        helperCheckpointFailureMessage ??= $"helper応答未取得itemをActionへ対応付けられません: {item.SourcePath} → {item.DestinationPath}";
                        continue;
                    }
                    try
                    {
                        ReportCheckpointItem(actionIndex, CreateUncertainLinkCheckpoint(item, linkPreparation.CommunicationFailure.Message));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
                    {
                        helperCheckpointFailureMessage ??= $"helper応答未取得itemのUncertain checkpointを保存できません: {item.SourcePath} — {ex.Message}";
                    }
                }
            }
            else if (linkPreparation.ResultsBySource is { } helperResults)
            {
                foreach (LinkOperationPlanItem item in submittedLinkItems)
                {
                    if (!helperResults.TryGetValue(item.SourcePath, out ElevatedLinkCopyResult? helperResult))
                    {
                        helperCheckpointFailureMessage ??= $"helper応答に計画itemの結果がありません: {item.SourcePath}";
                        continue;
                    }
                    if (helperResult.Status == "success")
                    {
                        if (!TryMapLinkPlanItemToAction(actions, item, out int actionIndex))
                        {
                            helperCheckpointFailureMessage ??= $"helper成功itemをActionへ対応付けられません: {item.SourcePath} → {item.DestinationPath}";
                            continue;
                        }
                        try
                        {
                            ReportCheckpointItem(actionIndex, CreatePreparedLinkCheckpoint(item, helperResult, isMove));
                            if (verifiedPreparedLinkSources.Add(Path.GetFullPath(item.SourcePath)))
                            {
                                verifiedHelperSuccessCount++;
                            }
                            transferMutationObserved = true;
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
                        {
                            helperCheckpointFailureMessage ??= $"helper成功後の物理identity／checkpoint確認に失敗しました: {item.SourcePath} → {item.DestinationPath} — {ex.Message}";
                            try
                            {
                                ReportCheckpointItem(actionIndex, CreateUncertainLinkCheckpoint(item, helperCheckpointFailureMessage));
                            }
                            catch (Exception checkpointEx) when (checkpointEx is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
                            {
                                helperCheckpointFailureMessage += $" Uncertain checkpointも保存できません: {checkpointEx.Message}";
                            }
                        }
                        continue;
                    }

                    if (helperResult.Status == "not_started")
                    {
                        continue;
                    }

                    // A failed helper item must never fall through to the normal engine in this
                    // attempt. If the destination differs from its pre-helper identity, retain an
                    // uncertain checkpoint so a later retry cannot silently recreate it.
                    try
                    {
                        if (!DestinationMatchesPreimage(item.DestinationPath))
                        {
                            if (!TryMapLinkPlanItemToAction(actions, item, out int actionIndex))
                            {
                                helperCheckpointFailureMessage ??= $"helper失敗itemの残存destinationをActionへ対応付けられません: {item.DestinationPath}";
                                continue;
                            }
                            ReportCheckpointItem(actionIndex, CreateUncertainLinkCheckpoint(
                                item,
                                string.IsNullOrWhiteSpace(helperResult.ErrorMessage)
                                    ? "helper失敗後にdestinationが残り、物理成立状態を確定できません。"
                                    : helperResult.ErrorMessage));
                            helperCheckpointFailureMessage ??= $"helper失敗後のdestination状態が未確定です: {item.DestinationPath}";
                        }
                        else
                        {
                            // No destination change was observed. Preserve the existing fallback
                            // path so the normal engine can apply its established item handling.
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
                    {
                        helperCheckpointFailureMessage ??= $"helper失敗itemのdestination状態を確認できません: {item.DestinationPath} — {ex.Message}";
                    }
                }
            }

            // A helper Copy is already a physical operation. A helper Move has only prepared
            // the destination; let the executor validate it and finish removing the source.
            var completedLinkCopies = new HashSet<int>();
            if (!isMove)
            {
                foreach (LinkOperationPlanItem item in linkPreparation.Plan.Items
                    .Where(item => verifiedPreparedLinkSources.Contains(Path.GetFullPath(item.SourcePath))))
                {
                    int index = actions.FindIndex(action => !action.Skip && action.SourceSnapshot?.IsReparsePoint == true
                        && string.Equals(action.SourcePath, item.SourcePath, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(action.DestinationPath, item.DestinationPath, StringComparison.OrdinalIgnoreCase));

                    // Nested links are included in the directory executor's outcome and are
                    // recorded once with that action. A top-level link bypasses the executor.
                    if (item.IsTopLevel && index >= 0 && priorPreparedLinks?.Contains(item.SourcePath) != true)
                    {
                        transferMutationObserved = true;
                        TryAppendTransferUndoItem(
                            transferUndoItems, transferUndoWarnings, FileOperationUndoRedoOperation.TransferCopy,
                            item.SourcePath, item.DestinationPath,
                            item.Kind is LinkOperationKind.DirectorySymbolicLink or LinkOperationKind.Junction,
                            transferTaskId: trackedTransferTaskId);
                    }

                    if (index < 0 || completedActionIndexes?.Contains(index) == true
                        || explicitlySkippedActionIndexes?.Contains(index) == true || !completedLinkCopies.Add(index))
                    {
                        continue;
                    }

                    successCount++;
                    if (trackedTransferTaskId is { } completedLinkTaskId)
                    {
                        _transferQueue.ReportActionCompleted(completedLinkTaskId, trackedTransferAttempt, index);
                    }
                    if (selectedSourcePaths.Contains(item.SourcePath))
                    {
                        successfulSourcePaths.Add(item.SourcePath);
                    }
                    focusTarget ??= Path.GetFileName(item.DestinationPath);
                }
            }
            void RecordActionUndo(int actionIndex, TransferExecutionOutcome outcome, bool includeDestinationCommittedAsCopy, CancellationToken undoToken)
            {
                IReadOnlyDictionary<string, TransferActionItemCheckpoint>? baseline = moveCheckpointAtAttemptStart.TryGetValue(actionIndex, out TransferMoveFinalizationEvidence? initialEvidence)
                    ? initialEvidence.Checkpoint.ItemCheckpoints
                    : null;
                AppendAttemptTransferUndoItems(
                    transferUndoItems,
                    transferUndoWarnings,
                    outcome,
                    baseline,
                    isMove,
                    includeDestinationCommittedAsCopy,
                    undoToken,
                    trackedTransferTaskId);
                if (isMove && trackedTransferTaskId is { } taskIdForLocalSupersession)
                {
                    SupersedeLocalPartialMoveCopies(transferUndoItems, taskIdForLocalSupersession);
                }
            }

            void RecordHelperCheckpointUndo(bool includeCreatedDirectories)
            {
                foreach ((int actionIndex, Dictionary<string, TransferActionItemCheckpoint> recordedItems) in helperCheckpointItemsByAction)
                {
                    if (completedLinkCopies.Contains(actionIndex))
                    {
                        continue;
                    }

                    TransferActionItemCheckpoint[] candidates = GetHelperCheckpointUndoCandidates(
                        recordedItems.Values,
                        includeCreatedDirectories);
                    if (candidates.Length == 0)
                    {
                        continue;
                    }
                    RecordActionUndo(
                        actionIndex,
                        new TransferExecutionOutcome(Succeeded: true, Items: candidates),
                        includeDestinationCommittedAsCopy: isMove,
                        undoToken: CancellationToken.None);
                }
            }

            bool HasUnfinishedTransferWork()
            {
                IReadOnlySet<int> completedNow = trackedTransferTaskId is { } currentTaskId
                    ? _transferQueue.GetCompletedActionIndexes(currentTaskId)
                    : completedActionIndexes ?? new HashSet<int>();
                IReadOnlySet<int> skippedNow = trackedTransferTaskId is { } currentSkippedTaskId
                    ? _transferQueue.GetExplicitlySkippedActionIndexes(currentSkippedTaskId)
                    : explicitlySkippedActionIndexes ?? new HashSet<int>();
                for (int index = 0; index < actions.Count; index++)
                {
                    if (actions[index].Skip
                        || completedNow.Contains(index)
                        || skippedNow.Contains(index)
                        || completedLinkCopies.Contains(index))
                    {
                        continue;
                    }
                    return true;
                }
                bool mergeCleanupPending = trackedTransferTaskId is { } cleanupTaskId
                    && _transferQueue.IsMergeCleanupPending(cleanupTaskId);
                return isMove && (mergeCleanupPending
                    || actions.Where((action, index) => action.IsDirectoryMergeRoot
                        && !action.Skip
                        && !skippedNow.Contains(index)).Any());
            }

            FileOperationResult CreateHelperFailureResult(string message)
            {
                FileOpExitStatus status = successCount > 0 || verifiedHelperSuccessCount > 0
                    ? FileOpExitStatus.PartialSuccess
                    : FileOpExitStatus.Error;
                int reportedFailures = Math.Max(1, failCount);
                return isMove
                    ? _postOperation.CreateMoveResult(
                        status,
                        successCount,
                        actions.Count,
                        focusTarget,
                        destination.Directory,
                        shouldClearMarks: false,
                        customMessage: message,
                        skipCount: skipCount,
                        failCount: reportedFailures,
                        presentationCustomMessage: UiText.Format(
                            "application.file_operation.transfer_completion.failure_detail",
                            message))
                    : new FileOperationResult(
                        "Copy",
                        status,
                        successCount,
                        actions.Count,
                        focusTarget,
                        destination.Directory,
                        shouldClearMarks: false,
                        skipCount: skipCount,
                        failCount: reportedFailures,
                        customMessage: message,
                        presentationCustomMessage: UiText.Format(
                            "application.file_operation.transfer_completion.failure_detail",
                            message));
            }

            skipCount += linkPreparation.SkipCount;
            if (linkPreparation.ResultsBySource is null)
            {
                failCount += linkPreparation.FailCount;
            }
            if (linkPreparation.CommunicationFailure is not null
                || linkPreparation.HelperExitFailureMessage is not null
                || helperCheckpointFailureMessage is not null)
            {
                RecordHelperCheckpointUndo(includeCreatedDirectories: true);
                if (!linkPreparation.HelperMayHaveMutated)
                {
                    CleanupOperationCreatedDestination(destination.Directory, createdDestinationForOperation);
                }
                string failureMessage = helperCheckpointFailureMessage
                    ?? linkPreparation.HelperExitFailureMessage
                    ?? linkPreparation.CommunicationFailure?.Message
                    ?? "link helperの結果をcheckpointへ確定できませんでした。";
                if (linkPreparation.CommunicationFailure is not null && linkPreparation.HelperMayHaveMutated)
                {
                    failureMessage = $"helper通信が応答前に失敗し、物理成立が未確定のitemを保持しました: {failureMessage}";
                }
                finalResult = CreateHelperFailureResult(failureMessage);
                return finalResult;
            }

            bool unfinishedWork = HasUnfinishedTransferWork();
            if (!unfinishedWork)
            {
                FileOpExitStatus completedStatus = FileOperationPresentationHelper.NormalizeExitStatus(
                    failCount > 0 ? FileOpExitStatus.Error : FileOpExitStatus.Success,
                    successCount,
                    actions.Count,
                    skipCount,
                    failCount);
                finalResult = isMove
                    ? _postOperation.CreateMoveResult(completedStatus, successCount, actions.Count, focusTarget,
                        destination.Directory, shouldClearMarks: false, customMessage: null, skipCount, failCount)
                    : new FileOperationResult("Copy", completedStatus, successCount, actions.Count, focusTarget,
                        destination.Directory, shouldClearMarks: false, skipCount: skipCount, failCount: failCount);
                return finalResult;
            }

            if (linkPreparation.Canceled || token.IsCancellationRequested)
            {
                RecordHelperCheckpointUndo(includeCreatedDirectories: true);
                FileOperationResult canceledResult = isMove
                    ? _postOperation.CreateMoveResult(
                        FileOpExitStatus.Canceled,
                        successCount,
                        actions.Count,
                        focusTarget,
                        destination.Directory,
                        shouldClearMarks: false,
                        customMessage: null,
                        skipCount,
                        failCount)
                    : new FileOperationResult(
                        "Copy",
                        FileOpExitStatus.Canceled,
                        successCount,
                        actions.Count,
                        focusTarget,
                        destination.Directory,
                        shouldClearMarks: false,
                        skipCount: skipCount,
                        failCount: failCount);
                finalResult = canceledResult;
                return finalResult;
            }

            IFileOperationUiPort prefetchProgressUi = CreateTransferQueueUiDispatchProxy(ui);
            IReadOnlyList<TransferDirectoryManifestWorkItem> manifestWorkItems = BuildTransferDirectoryManifestWorkItems(
                actions,
                isMove,
                selectedSourcePaths,
                linkPreparation,
                completedActionIndexes,
                explicitlySkippedActionIndexes,
                moveFinalizationEvidenceForAttempt.Keys.ToHashSet());
            using var manifestPrefetcher = new TransferDirectoryManifestPrefetcher(
                manifestWorkItems,
                (path, cancellationToken) => TransferExecutionPort.CaptureFileManifest(path, isDirectory: true, cancellationToken),
                (actionIndex, path, manifest) =>
                {
                    if (trackedTransferTaskId is not { } taskId)
                    {
                        return;
                    }
                    _transferQueue.ReportActionFileManifest(
                        taskId,
                        trackedTransferAttempt,
                        actionIndex,
                        TransferExecutionPort.ToAbsoluteFileSizes(path, isDirectory: true, manifest));
                    PublishTransferQueueChanged(prefetchProgressUi);
                },
                token);
            await Task.Run(async () =>
            {
                FileOperationCommandKind operationKind = isMove
                    ? FileOperationCommandKind.Move
                    : FileOperationCommandKind.Copy;
                HashSet<FileOperationTransferFailureCategory> skipRemainingFailureCategories = [];
                _executionProbe?.OnWorkerStarted(operationKind);
                try
                {
                    _executionProbe?.WaitForWorkerRelease(operationKind, token);
                    for (int index = 0; index < actions.Count; index++)
                    {
                        if (preparedTask is not null)
                        {
                            Task? priorityStopSignal = _transferQueue.TryAcceptPriorityInterruptionAtBoundary(
                                preparedTask.Id,
                                queuedAttempt ?? 1);
                            if (priorityStopSignal is not null)
                            {
                                await priorityStopSignal.ConfigureAwait(false);
                            }
                        }

                        PlannedFileOperation action = actions[index];
                        if (preparedTask is not null && completedActionIndexes?.Contains(index) == true)
                        {
                            continue;
                        }
                        if (preparedTask is not null && explicitlySkippedActionIndexes?.Contains(index) == true)
                        {
                            skipCount++;
                            _transferQueue.ReportProgress(preparedTask.Id, index + 1, action.SourcePath, queuedAttempt ?? 1);
                            PublishTransferQueueChanged(ui);
                            PublishTransferQueueProgress(ui, new FileOperationProgress(index + 1, actions.Count, Path.GetFileName(action.DestinationPath)));
                            continue;
                        }

                        if (action.Skip)
                        {
                            if (trackedTransferTaskId is { } skippedTaskId)
                            {
                                _transferQueue.ReportActionSkipped(skippedTaskId, trackedTransferAttempt, index, "計画で対象外です。");
                                if (preparedTask is not null)
                                {
                                    _transferQueue.AppendLog(skippedTaskId, $"Skip: {action.SourcePath}");
                                }
                            }
                            if (trackedTransferTaskId is { } progressTaskId)
                            {
                                _transferQueue.ReportProgress(progressTaskId, index + 1, action.SourcePath, trackedTransferAttempt);
                                PublishTransferQueueChanged(ui);
                            }
                            FileOperationProgress progress = new(index + 1, actions.Count, Path.GetFileName(action.DestinationPath));
                            if (trackedTransferTaskId is null)
                            {
                                ui.ReportProgress(progress);
                            }
                            else
                            {
                                PublishTransferQueueProgress(ui, progress);
                            }
                            continue;
                        }

                        token.ThrowIfCancellationRequested();

                        bool helperPreparedRoot = verifiedPreparedLinkSources.Contains(Path.GetFullPath(action.SourcePath));
                        if (completedLinkCopies.Contains(index))
                        {
                            continue;
                        }
                        if (linkPreparation.ExcludedSources.Contains(action.SourcePath) && !helperPreparedRoot)
                        {
                            if (linkPreparation.ExplicitlySkippedSources?.Contains(Path.GetFullPath(action.SourcePath)) == true)
                            {
                                RecordTransferActionSkip(trackedTransferTaskId, trackedTransferAttempt,
                                    index, "リンク処理をスキップしました。", ui);
                            }
                            continue;
                        }

                        bool destinationExistedBeforeAction = ReparsePointHelper.Exists(action.DestinationPath);
                        int actionRetryCount = 0;
                        bool actionHasPreparedLinks = linkPreparation.Plan.Items.Any(item =>
                            string.Equals(item.SourcePath, action.SourcePath, StringComparison.OrdinalIgnoreCase)
                            || (action.IsDirectory
                                && FileOperationService.IsSameOrDescendantPath(action.SourcePath, item.SourcePath)));
                        TransferExecutionOutcome? executionOutcome = null;

                        if (preparedTask is not null)
                        {
                            _transferQueue.AppendLog(preparedTask.Id, $"開始: {action.SourcePath} → {action.DestinationPath}");
                        }

                    RetryCurrentTransferAction:
                        try
                        {
                            bool actionTouchesDirectoryMerge = action.IsDirectoryMergeRoot
                                || actions.Any(mergeRoot => mergeRoot.IsDirectoryMergeRoot
                                    && FileOperationService.IsSameOrDescendantPath(
                                        mergeRoot.DestinationPath,
                                        action.DestinationPath));
                            bool isSelectedDirectoryRoot = action.IsDirectory
                                && selectedSourcePaths.Contains(action.SourcePath);
                            if (action.IsDirectoryMergeRoot)
                            {
                                // The merge root is a structural row; child rows carry the mutations.
                            }
                            else if (action.IsDirectory && actionTouchesDirectoryMerge && !isSelectedDirectoryRoot && !helperPreparedRoot)
                            {
                                EnsurePlannedDestinationUnchanged(action);
                                FileOperationService.CreateDirectoryForUserMutation(action.DestinationPath);
                                if (trackedTransferTaskId is { } structuralDirectoryTaskId)
                                {
                                    _transferQueue.ReportActionFileManifest(
                                        structuralDirectoryTaskId,
                                        trackedTransferAttempt,
                                        index,
                                        new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase));
                                    PublishTransferQueueChanged(prefetchProgressUi);
                                }
                            }
                            else
                            {
                                IReadOnlyDictionary<string, long>? sourceFileManifest = await manifestPrefetcher.GetManifestAsync(
                                    index,
                                    action.SourcePath,
                                    action.SourceSnapshot,
                                    token).ConfigureAwait(false);
                                IFileOperationUiPort backgroundTransferUi = CreateTransferQueueUiDispatchProxy(ui);
                                IReadOnlyDictionary<string, string> preparedReparseDestinations = linkPreparation.Plan.Items
                                    .Where(item => linkPreparation.SuccessfulSources.Contains(item.SourcePath)
                                        && (string.Equals(item.SourcePath, action.SourcePath, StringComparison.OrdinalIgnoreCase)
                                            || action.IsDirectory && FileOperationService.IsSameOrDescendantPath(action.SourcePath, item.SourcePath)))
                                    .ToDictionary(
                                        item => Path.GetFullPath(item.SourcePath),
                                        item => Path.GetFullPath(item.DestinationPath),
                                        StringComparer.OrdinalIgnoreCase);
                                TransferMoveCheckpoint? resumeCheckpoint = moveFinalizationEvidenceForAttempt.TryGetValue(index, out TransferMoveFinalizationEvidence? storedCheckpoint)
                                    ? storedCheckpoint.Checkpoint
                                    : null;
                                executionOutcome = await Task.Run(() => _transferExecutionPort.ExecuteAsync(
                                    new TransferExecutionRequest(
                                        action.SourcePath,
                                        action.DestinationPath,
                                        IsMove: isMove,
                                        IsDirectory: action.IsDirectory,
                                        Overwrite: action.Overwrite,
                                        ExcludedReparsePaths: linkPreparation.ExcludedSources,
                                        ActionIndex: index,
                                        ExpectedDestinationSnapshot: action.DestinationSnapshot,
                                        SourceFileManifest: sourceFileManifest,
                                        ResumeCheckpoint: resumeCheckpoint,
                                        PreparedReparseDestinations: preparedReparseDestinations),
                                    currentPath =>
                                    {
                                        if (trackedTransferTaskId is { } trackedTaskIdForCurrentPath)
                                        {
                                            _transferQueue.ReportProgress(
                                                trackedTaskIdForCurrentPath,
                                                index,
                                                currentPath ?? action.SourcePath,
                                                trackedTransferAttempt);
                                            PublishTransferQueueChanged(backgroundTransferUi);
                                        }
                                    },
                                    message =>
                                    {
                                        if (trackedTransferTaskId is { } trackedTaskIdForLog)
                                        {
                                            _transferQueue.AppendLog(trackedTaskIdForLog, message, trackedTransferAttempt);
                                            PublishTransferQueueChanged(backgroundTransferUi);
                                        }
                                    },
                                    trackedTransferTaskId is null
                                        ? null
                                        : (actionIndex, manifest) =>
                                        {
                                            _transferQueue.ReportActionFileManifest(
                                                trackedTransferTaskId.Value,
                                                trackedTransferAttempt,
                                                actionIndex,
                                                manifest);
                                            PublishTransferQueueChanged(backgroundTransferUi);
                                        },
                                    trackedTransferTaskId is null
                                        ? null
                                        : (path, transferred, total) =>
                                        {
                                            _transferQueue.ReportFileBytes(
                                                trackedTransferTaskId.Value,
                                                trackedTransferAttempt,
                                                index,
                                                path,
                                                transferred,
                                                total);
                                            PublishTransferQueueChanged(backgroundTransferUi);
                                        },
                                    trackedTransferTaskId is null
                                        ? null
                                        : progress =>
                                        {
                                            _transferQueue.ReportFilePercent(
                                                trackedTransferTaskId.Value,
                                                trackedTransferAttempt,
                                                index,
                                                progress.SourcePath,
                                                progress.Percent);
                                            PublishTransferQueueChanged(backgroundTransferUi);
                                        },
                                    trackedTransferTaskId is null
                                        ? null
                                        : phase =>
                                        {
                                            _transferQueue.SetProgressPhase(
                                                trackedTransferTaskId.Value,
                                                trackedTransferAttempt,
                                                phase,
                                                action.SourcePath);
                                            PublishTransferQueueChanged(backgroundTransferUi);
                                        },
                                    checkpoint =>
                                    {
                                        int checkpointAttempt = queuedAttempt ?? 1;
                                        Guid checkpointTaskId = preparedTask?.Id ?? transferOperationId;
                                        if (trackedTransferTaskId is { } checkpointTaskIdForReport)
                                        {
                                            bool accepted = _transferQueue.ReportMoveCheckpoint(
                                                checkpointTaskIdForReport,
                                                index,
                                                checkpointAttempt,
                                                checkpoint);
                                            if (!accepted)
                                            {
                                                if (isMove)
                                                {
                                                    throw new InvalidOperationException("移動先確定Evidenceを現在のtask／attemptへ保存できませんでした。");
                                                }
                                                return;
                                            }
                                            if (_transferQueue.GetMoveFinalizationEvidence(checkpointTaskIdForReport)
                                                .TryGetValue(index, out TransferMoveFinalizationEvidence? storedCheckpoint))
                                            {
                                                moveFinalizationEvidenceForAttempt[index] = storedCheckpoint;
                                                return;
                                            }
                                            throw new InvalidOperationException("移動先確定EvidenceをQueueから再取得できませんでした。");
                                        }
                                        moveFinalizationEvidenceForAttempt[index] = new TransferMoveFinalizationEvidence(
                                            checkpointTaskId,
                                            index,
                                            checkpointAttempt,
                                            checkpoint);
                                    },
                                    token), token).ConfigureAwait(true);
                            }

                            transferMutationObserved |= executionOutcome is { } completedOutcome
                                && HasTransferMutation(completedOutcome);
                            if (executionOutcome is { } incompleteOutcome
                                && (!incompleteOutcome.Succeeded
                                    || incompleteOutcome.Items?.Any(item => item.State is TransferItemExecutionState.DestinationCommitted
                                        or TransferItemExecutionState.Uncertain) == true))
                            {
                                throw new TransferExecutionPartialException(
                                    "転送結果が確定していないため、完了扱いにしません。",
                                    new IOException("転送結果が確定していない項目があります。"),
                                    incompleteOutcome);
                            }
                            successCount++;
                            if (!action.Skip && !action.IsDirectoryMergeRoot && executionOutcome?.Items is { Count: > 0 })
                            {
                                RecordActionUndo(index, executionOutcome.Value, includeDestinationCommittedAsCopy: false, undoToken: token);
                            }
                            else if (!action.Skip && !action.IsDirectoryMergeRoot && executionOutcome is null)
                            {
                                bool wasOverwritten = action.Overwrite && destinationExistedBeforeAction;
                                TryAppendTransferUndoItem(
                                    transferUndoItems,
                                    transferUndoWarnings,
                                    isMove ? FileOperationUndoRedoOperation.TransferMove : FileOperationUndoRedoOperation.TransferCopy,
                                    action.SourcePath,
                                    action.DestinationPath,
                                    action.IsDirectory,
                                    createdDirectory: action.IsDirectory && actionTouchesDirectoryMerge && !destinationExistedBeforeAction,
                                    wasOverwritten: wasOverwritten,
                                    cancellationToken: token);
                            }
                            if (isMove && action.IsDirectory)
                            {
                                successfulMoveSourceDirectories.Add(Path.GetFullPath(action.SourcePath));
                            }
                            focusTarget ??= Path.GetFileName(action.DestinationPath);
                            if (selectedSourcePaths.Contains(action.SourcePath))
                            {
                                successfulSourcePaths.Add(action.SourcePath);
                            }
                            if (trackedTransferTaskId is { } trackedTaskIdForCompletedAction)
                            {
                                _transferQueue.ReportActionCompleted(trackedTaskIdForCompletedAction, trackedTransferAttempt, index);
                                if (preparedTask is not null)
                                {
                                    _transferQueue.AppendLog(trackedTaskIdForCompletedAction, $"完了: {action.SourcePath}");
                                }
                            }
                        }
                        catch (TransferExecutionCanceledException canceledTransfer)
                        {
                            transferMutationObserved |= HasTransferMutation(canceledTransfer.Outcome);
                            RecordActionUndo(index, canceledTransfer.Outcome, includeDestinationCommittedAsCopy: isMove, undoToken: CancellationToken.None);
                            throw new OperationCanceledException(canceledTransfer.Message, canceledTransfer, token);
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            if (ex is TransferExecutionPartialException partialTransfer)
                            {
                                executionOutcome = partialTransfer.Outcome;
                                transferMutationObserved |= HasTransferMutation(partialTransfer.Outcome);
                                RecordActionUndo(index, partialTransfer.Outcome, includeDestinationCommittedAsCopy: isMove, undoToken: CancellationToken.None);
                            }
                            TransferMoveCheckpoint? actionMoveCheckpoint = moveFinalizationEvidenceForAttempt.TryGetValue(index, out TransferMoveFinalizationEvidence? currentCheckpoint)
                                ? currentCheckpoint.Checkpoint
                                : null;
                            transferMutationObserved |= executionOutcome is { } observedOutcome
                                && HasTransferMutation(observedOutcome);
                            transferMutationObserved |= HasTransferMutation(actionMoveCheckpoint);
                            bool hasPendingSourceDeletion = HasPendingSourceDeletionCheckpoint(actionMoveCheckpoint)
                                || HasPendingSourceDeletionOutcome(executionOutcome)
                                || HasKnownMoveFinalizationFailure(ex);
                            FileOperationTransferFailureCategory category = ClassifyTransferFailure(
                                ex,
                                isMove,
                                action.IsDirectory,
                                actionHasPreparedLinks,
                                action.SourcePath,
                                action.DestinationPath,
                                action.SourceSnapshot,
                                action.DestinationSnapshot,
                                hasPendingSourceDeletion);
                            bool hasResumableMoveCheckpoint = HasResumableTransferCheckpoint(actionMoveCheckpoint)
                                || HasResumableTransferCheckpoint(executionOutcome)
                                || hasPendingSourceDeletion;
                            bool canResumePendingSourceDeletion = CanResumePendingSourceDeletion(actionMoveCheckpoint)
                                || CanResumePendingSourceDeletion(executionOutcome);
                            TransferFailureDecisionOptions failureOptions = GetTransferFailureDecisionOptions(
                                category,
                                hasPendingSourceDeletion,
                                canResumePendingSourceDeletion,
                                hasResumableMoveCheckpoint,
                                category == FileOperationTransferFailureCategory.PlanChanged
                                    || hasResumableMoveCheckpoint
                                    || TransferActionSnapshotsStillMatch(action));
                            TransferFailureDetails failureDetails = BuildTransferFailureDetails(
                                isMove ? TransferFailureOperation.Move : TransferFailureOperation.Copy,
                                action.SourcePath,
                                action.DestinationPath,
                                ex,
                                executionOutcome,
                                actionMoveCheckpoint);
                            string failureDetail = failureDetails.InternalDetail;
                            string failurePresentationDetail = failureDetails.PresentationDetail;
                            bool canSkip = failureOptions.CanSkip;
                            bool canRetry = failureOptions.CanRetry;

                            if (canSkip && skipRemainingFailureCategories.Contains(category))
                            {
                                if (GetObservedTransferOutcome(executionOutcome, actionMoveCheckpoint) is { } skippedOutcome)
                                {
                                    RecordActionUndo(index, skippedOutcome, includeDestinationCommittedAsCopy: true, undoToken: CancellationToken.None);
                                }
                                RecordTransferActionSkip(trackedTransferTaskId, trackedTransferAttempt, index, failureDetail, ui);
                                skipCount++;
                                continue;
                            }

                            if (category == FileOperationTransferFailureCategory.FinalizationUncertain
                                    && !hasResumableMoveCheckpoint)
                            {
                                failCount++;
                                if (preparedTask is not null)
                                {
                                    _transferQueue.AppendLog(preparedTask.Id, $"状態未確定のため停止: {failureDetail}");
                                }
                                else
                                {
                                ui.ShowStatus(UiText.Format(
                                    "application.file_operation.status.transfer_state_uncertain_stopped",
                                    failurePresentationDetail));
                                }
                                break;
                            }

                            FileOperationTransferFailurePrompt prompt = new(
                                transferOperationId,
                                preparedTask?.Id,
                                queuedAttempt ?? 1,
                                index,
                                GetTransferFailureOperationDisplayName(isMove
                                    ? TransferFailureOperation.Move
                                    : TransferFailureOperation.Copy),
                                action.SourcePath,
                                action.DestinationPath,
                                failurePresentationDetail,
                                category,
                                canRetry,
                                canSkip,
                                CanSkipSameCategory: failureOptions.CanSkipSameCategory);
                            FileOperationTransferFailureResolution resolution = await ui.ResolveTransferFailureAsync(prompt, token).ConfigureAwait(false);
                            token.ThrowIfCancellationRequested();
                            if (preparedTask is not null
                                && (!_transferQueue.TryGetTaskAttempt(preparedTask.Id, out int currentAttempt)
                                    || currentAttempt != (queuedAttempt ?? 1)))
                            {
                                throw new OperationCanceledException("古い転送task／attemptの判断結果を破棄しました。", token);
                            }

                            if (resolution.Action == FileOperationTransferFailureAction.Retry && canRetry)
                            {
                                if (category == FileOperationTransferFailureCategory.PlanChanged)
                                {
                                    if (!TryReplanChangedTransferAction(
                                            action,
                                            isMove,
                                            ui,
                                            token,
                                            ref copyCollisionApplyToAll,
                                            ref directoryMergeApplyToAll,
                                            out PlannedFileOperation replanned))
                                    {
                                        failCount++;
                                        break;
                                    }
                                    if (trackedTransferTaskId is { } replannedTaskId)
                                    {
                                        if (!_transferQueue.TryReplanAction(
                                                replannedTaskId,
                                                trackedTransferAttempt,
                                                index,
                                                ToTransferPlanAction(replanned, replanned.SourceSnapshot),
                                                out bool checkpointDiscarded))
                                        {
                                            failCount++;
                                            ui.ShowStatus(UiText.Get("application.file_operation.status.replan_checkpoint_mismatch_stopped"));
                                            break;
                                        }
                                        if (checkpointDiscarded)
                                        {
                                            moveFinalizationEvidenceForAttempt.Remove(index);
                                        }
                                        PublishTransferQueueChanged(prefetchProgressUi);
                                    }
                                    manifestPrefetcher.Invalidate(index);
                                    action = replanned;
                                    actions[index] = replanned;
                                    destinationExistedBeforeAction = ReparsePointHelper.Exists(replanned.DestinationPath);
                                    if (replanned.Skip)
                                    {
                                        RecordTransferActionSkip(trackedTransferTaskId, trackedTransferAttempt, index, "再確認後に対象または衝突先をスキップしました。", ui);
                                        skipCount++;
                                        continue;
                                    }
                                }
                                actionRetryCount++;
                                if (preparedTask is not null)
                                {
                                    _transferQueue.AppendLog(preparedTask.Id, $"項目を再試行 {actionRetryCount}: {action.SourcePath}", queuedAttempt ?? 1);
                                }
                                goto RetryCurrentTransferAction;
                            }

                            if (resolution.Action == FileOperationTransferFailureAction.Skip && canSkip)
                            {
                                if (GetObservedTransferOutcome(executionOutcome, actionMoveCheckpoint) is { } skippedOutcome)
                                {
                                    RecordActionUndo(index, skippedOutcome, includeDestinationCommittedAsCopy: true, undoToken: CancellationToken.None);
                                }
                                if (resolution.SkipSameCategory)
                                {
                                    skipRemainingFailureCategories.Add(category);
                                }
                                RecordTransferActionSkip(trackedTransferTaskId, trackedTransferAttempt, index, failureDetail, ui);
                                skipCount++;
                                continue;
                            }

                            failCount++;
                            if (preparedTask is not null)
                            {
                                _transferQueue.AppendLog(preparedTask.Id, $"転送taskを中止: {failureDetail}", queuedAttempt ?? 1);
                            }
                            break;
                        }
                        finally
                        {
                            if (trackedTransferTaskId is { } trackedTaskIdForProgress)
                            {
                                _transferQueue.ReportProgress(trackedTaskIdForProgress, index + 1, null, trackedTransferAttempt);
                                PublishTransferQueueChanged(ui);
                            }
                            FileOperationProgress progress = new(index + 1, actions.Count, Path.GetFileName(action.DestinationPath));
                            if (trackedTransferTaskId is null)
                            {
                                ui.ReportProgress(progress);
                            }
                            else
                            {
                                PublishTransferQueueProgress(ui, progress);
                            }
                        }
                    }
                }
                finally
                {
                    _executionProbe?.OnWorkerCompleted(operationKind);
                }
            }, token).ConfigureAwait(true);
            manifestPrefetcher.Dispose();

            if (isMove)
            {
                failCount += CleanupMergeSourceDirectories(
                    actions.Where((action, index) => action.IsDirectoryMergeRoot && !action.Skip
                        && explicitlySkippedActionIndexes?.Contains(index) != true),
                    trackedTransferTaskId, trackedTransferAttempt,
                    successfulMoveSourceDirectories, transferUndoItems, transferUndoWarnings, token);
            }

            FileOpExitStatus status = FileOperationPresentationHelper.NormalizeExitStatus(
                failCount > 0 ? FileOpExitStatus.Error : FileOpExitStatus.Success,
                successCount,
                actions.Count,
                skipCount,
                failCount);
            FileOperationResult result = isMove
                ? _postOperation.CreateMoveResult(status, successCount, actions.Count, focusTarget, destination.Directory, false, null, skipCount, failCount)
                : new FileOperationResult(
                    "Copy",
                    status,
                    successCount,
                    actions.Count,
                    focusTarget,
                    destination.Directory,
                    shouldClearMarks: false,
                    skipCount: skipCount,
                    failCount: failCount);
            finalResult = result;
        }
        catch (OperationCanceledException)
        {
            FileOperationResult result = isMove
                ? _postOperation.CreateMoveResult(
                    FileOpExitStatus.Canceled,
                    successCount,
                    actions.Count,
                    focusTarget,
                    destination.Directory,
                    shouldClearMarks: false,
                    customMessage: null,
                    skipCount,
                    failCount)
                : new FileOperationResult(
                    "Copy",
                    FileOpExitStatus.Canceled,
                    successCount,
                    actions.Count,
                    focusTarget,
                    destination.Directory,
                    shouldClearMarks: false,
                    skipCount: skipCount,
                    failCount: failCount);
            finalResult = result;
        }
        finally
        {
            var finalizationWarnings = new List<TransferUndoRedoWarning>();
            void TryFinalizeStep(string stepName, Action action)
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    finalizationWarnings.Add(new TransferUndoRedoWarning(
                        $"{stepName}に失敗しました。",
                        UiText.Get("application.file_operation.transfer_completion.completion_step_failed")));
                    try
                    {
                        LogService.Error($"FileOperation transfer finalization failed: {stepName}", ex);
                    }
                    catch
                    {
                        // Logging must not prevent the remaining terminal steps.
                    }
                }
            }

            bool historyUpdateFailed = false;
            try
            {
                transferMutationObserved |= helperCreatedParentPaths.Count > 0;
                if (isMove && trackedTransferTaskId is { } finalizedMoveTaskId)
                {
                    _undoRedo.SupersedePartialMoveCopyItems(finalizedMoveTaskId, transferUndoItems);
                }
                historyUpdateFailed = FinalizeTransferHistory(
                    isMove,
                    transferUndoItems,
                    transferOperationId,
                    isPartialCancellation: failCount > 0 || skipCount > 0 || finalResult?.ExitStatus == FileOpExitStatus.Canceled,
                    mutationObserved: transferMutationObserved,
                    successCount: successCount,
                    finalizationWarnings: finalizationWarnings,
                    recordDragCopyUndo: recordDragCopyUndo && !isMove);
            }
            catch (Exception ex)
            {
                historyUpdateFailed = true;
                finalizationWarnings.Add(new TransferUndoRedoWarning(
                    "Undo/Redo履歴を確定できませんでした。",
                    UiText.Get("application.file_operation.transfer_completion.undo_history_commit_failed")));
                TryLogTransferFinalizationError("FileOperation transfer history finalization failed.", ex);
                if (transferMutationObserved || successCount > 0)
                {
                    TryFinalizeStep("Redo履歴の無効化", _undoRedo.InvalidateRedoForTransferMutation);
                }
            }

            if (!sourceMarksApplied)
            {
                sourceMarksApplied = true;
                TryFinalizeStep("Mark更新", () => RemoveMarksAfterFileOperation(successfulSourcePaths));
            }

            FileOperationResult resultForCompletion = finalResult ?? new FileOperationResult(
                isMove ? "Move" : "Copy",
                FileOpExitStatus.Error,
                successCount,
                actions.Count,
                focusTarget,
                destination.Directory,
                shouldClearMarks: false,
                skipCount: skipCount,
                failCount: Math.Max(failCount, actions.Count - successCount - skipCount),
                customMessage: "転送を完了できませんでした。",
                presentationCustomMessage: UiText.Get("application.file_operation.status.transfer_incomplete"));
            string completionMessage = BuildTransferCompletionMessage(
                resultForCompletion,
                transferUndoItems,
                transferOperationId,
                historyUpdateFailed,
                transferUndoWarnings,
                finalizationWarnings);
            string completionPresentationMessage = BuildTransferCompletionPresentationMessage(
                resultForCompletion,
                transferUndoItems,
                transferOperationId,
                historyUpdateFailed,
                transferUndoWarnings,
                finalizationWarnings);
            finalResult = WithTransferCompletionMessage(resultForCompletion, completionMessage, completionPresentationMessage);

            if (preparedTask is null && trackedTransferTaskId is { } immediateTaskId)
            {
                TryFinalizeStep(
                    "即時転送Queue確定",
                    () =>
                    {
                        _transferQueue.RecordCancellationWorkerStopped(immediateTaskId, trackedTransferAttempt, verificationCompleted: true);
                        CompleteImmediateTransferTracking(immediateTaskId, finalResult, completionMessage, completionPresentationMessage);
                    });
                TryFinalizeStep("即時転送Queue表示更新", () => PublishTransferQueueChanged(ui, force: true));
            }

            StatusKind? resultStatusKind = resultForCompletion.ExitStatus == FileOpExitStatus.Success
                ? StatusKind.Result
                : null;
            TryFinalizeStep("転送結果表示", () => ApplyOperationResult(finalResult, ui, resultStatusKind));
            TryFinalizeStep(
                "転送操作終端",
                () => EndOperation(
                    ui,
                    completionMessage,
                    transferQueueOperation: trackedTransferTaskId is not null));
        }
        }
        finally
        {
            if (immediateTrackingStarted)
            {
                CompleteImmediateTransferCompletion(transferOperationId);
            }
        }

        return finalResult;
    }

    private static void TryAppendTransferUndoItem(
        ICollection<FileOperationUndoRedoItem> items,
        ICollection<TransferUndoRedoWarning> warnings,
        FileOperationUndoRedoOperation operation,
        string sourcePath,
        string destinationPath,
        bool isDirectory,
        bool createdDirectory = false,
        bool wasOverwritten = false,
        CancellationToken cancellationToken = default,
        FileOperationTransferUndoEvidence? knownDestinationEvidence = null,
        FileOperationTransferUndoEvidence? knownSourceEvidence = null,
        bool destinationEvidenceCaptureAttempted = false,
        string? destinationEvidenceCaptureError = null,
        bool sourceEvidenceCaptureAttempted = false,
        string? sourceEvidenceCaptureError = null,
        TransferItemKind? transferKind = null,
        Guid? transferTaskId = null)
    {
        TransferItemKind itemKind = transferKind
            ?? (wasOverwritten
                ? TransferItemKind.Overwrite
                : operation == FileOperationUndoRedoOperation.TransferMove
                    ? TransferItemKind.Move
                    : TransferItemKind.Copy);
        if (items.Any(item =>
            string.Equals(item.BeforePath, sourcePath, StringComparison.OrdinalIgnoreCase)
            && string.Equals(item.AfterPath, destinationPath, StringComparison.OrdinalIgnoreCase)
            && item.TransferKind == itemKind
            && item.TransferIsCreatedDirectory == createdDirectory
            && !item.TransferIsRemovedSourceDirectory))
        {
            return;
        }

        if (itemKind == TransferItemKind.Overwrite)
        {
            items.Add(new FileOperationUndoRedoItem
            {
                BeforePath = Path.GetFullPath(sourcePath),
                AfterPath = Path.GetFullPath(destinationPath),
                BeforeName = Path.GetFileName(sourcePath),
                AfterName = Path.GetFileName(destinationPath),
                TransferIsDirectory = isDirectory,
                TransferKind = TransferItemKind.Overwrite
            });
            return;
        }

        FileOperationUndoRedoItem item = new()
        {
            BeforePath = Path.GetFullPath(sourcePath),
            AfterPath = Path.GetFullPath(destinationPath),
            BeforeName = Path.GetFileName(sourcePath),
            AfterName = Path.GetFileName(destinationPath),
            TransferKind = itemKind,
            TransferIsDirectory = isDirectory,
            TransferIsCreatedDirectory = createdDirectory,
            TransferQueueTaskId = transferTaskId
        };
        FileOperationTransferUndoEvidence? destinationEvidence = knownDestinationEvidence;
        FileOperationTransferUndoEvidence? sourceEvidence = knownSourceEvidence;
        string? evidenceFailure = null;
        bool requiresSourceEvidence = itemKind == TransferItemKind.Copy && !createdDirectory;
        try
        {
            if (destinationEvidenceCaptureAttempted && destinationEvidence is null)
            {
                evidenceFailure = destinationEvidenceCaptureError ?? "転送後のdestination Evidence取得に失敗しました。";
            }
            else
            {
                destinationEvidence ??= createdDirectory
                    ? TransferExecutionPort.CaptureTransferUndoRootEvidence(destinationPath, isDirectory, cancellationToken)
                    : TransferExecutionPort.CaptureTransferUndoEvidence(destinationPath, isDirectory, cancellationToken);
            }

            if (evidenceFailure is null && requiresSourceEvidence)
            {
                if (sourceEvidenceCaptureAttempted && sourceEvidence is null)
                {
                    evidenceFailure = sourceEvidenceCaptureError ?? "転送後のsource Evidence取得に失敗しました。";
                }
                else
                {
                    sourceEvidence ??= TransferExecutionPort.CaptureTransferUndoEvidence(sourcePath, isDirectory, cancellationToken);
                }
            }

            if (evidenceFailure is null && destinationEvidence is not null
                && (!requiresSourceEvidence || sourceEvidence is not null))
            {
                item.TransferExpectedEvidence = destinationEvidence;
                item.TransferSourceEvidence = sourceEvidence;
                items.Add(item);
                return;
            }

            evidenceFailure ??= "必要なUndo Evidenceがありません。";
        }
        catch (Exception ex)
        {
            evidenceFailure = ex.Message;
        }

        item.TransferUndoUnavailable = true;
        items.Add(item);
        warnings.Add(new TransferUndoRedoWarning(
            $"転送は成立しましたが、安全な逆操作用Evidenceを取得できず、このitemはUndo対象外です: {destinationPath} — {evidenceFailure}",
            UiText.Format("application.file_operation.transfer_completion.undo_evidence_unavailable", destinationPath, evidenceFailure)));
    }

    private static void AppendTransferExecutionUndoItems(
        ICollection<FileOperationUndoRedoItem> items,
        ICollection<TransferUndoRedoWarning> warnings,
        TransferExecutionOutcome outcome,
        bool isMove,
        bool includeDestinationCommittedAsCopy,
        CancellationToken cancellationToken,
        Guid? transferTaskId = null)
    {
        if (outcome.Items is null)
        {
            return;
        }

        FileOperationUndoRedoOperation operation = isMove
            ? FileOperationUndoRedoOperation.TransferMove
            : FileOperationUndoRedoOperation.TransferCopy;
        bool hasSingleOutcomeItem = outcome.Items.Count == 1;
        foreach (TransferActionItemCheckpoint item in outcome.Items)
        {
            // Directory creation/removal is a separate committed filesystem change.
            // Keep its checkpoint even if a later child item left the transfer action
            // incomplete or uncertain.
            if (item.CreatedDestinationDirectory)
            {
                TryAppendTransferUndoItem(
                    items,
                    warnings,
                    operation,
                    item.SourcePath,
                    item.DestinationPath,
                    isDirectory: true,
                    createdDirectory: true,
                    knownDestinationEvidence: item.DestinationEvidence ?? (hasSingleOutcomeItem ? outcome.DestinationEvidence : null),
                    destinationEvidenceCaptureAttempted: item.DestinationEvidenceCaptureAttempted
                        || hasSingleOutcomeItem && outcome.DestinationEvidenceCaptureAttempted,
                    destinationEvidenceCaptureError: item.DestinationEvidenceCaptureError
                        ?? (hasSingleOutcomeItem ? outcome.DestinationEvidenceCaptureError : null),
                    cancellationToken: cancellationToken,
                    transferKind: TransferItemKind.Copy,
                    transferTaskId: transferTaskId);
            }

            if (item.RemovedSourceDirectory && item.SourceIdentity is { } sourceDirectoryIdentity)
            {
                bool alreadyRecorded = items.Any(existing =>
                    existing.TransferIsRemovedSourceDirectory
                    && string.Equals(existing.BeforePath, item.SourcePath, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(existing.AfterPath, item.DestinationPath, StringComparison.OrdinalIgnoreCase));
                if (!alreadyRecorded)
                {
                    items.Add(new FileOperationUndoRedoItem
                    {
                        BeforePath = Path.GetFullPath(item.SourcePath),
                        AfterPath = Path.GetFullPath(item.DestinationPath),
                        BeforeName = Path.GetFileName(item.SourcePath),
                        AfterName = Path.GetFileName(item.DestinationPath),
                        TransferKind = TransferItemKind.Move,
                        TransferIsDirectory = true,
                        TransferIsRemovedSourceDirectory = true,
                        TransferRemovedSourceDirectoryLastWriteUtcTicks = sourceDirectoryIdentity.LastWriteUtcTicks,
                    TransferRemovedSourceDirectoryAttributes = sourceDirectoryIdentity.Attributes,
                    TransferQueueTaskId = transferTaskId
                    });
                }
            }

            bool completed = item.State == TransferItemExecutionState.Completed;
            bool committedAsCopy = includeDestinationCommittedAsCopy
                && item.State == TransferItemExecutionState.DestinationCommitted;
            if (!completed && !committedAsCopy)
            {
                continue;
            }

            if (item.WasOverwritten)
            {
                TryAppendTransferUndoItem(
                    items,
                    warnings,
                    operation,
                    item.SourcePath,
                    item.DestinationPath,
                    item.IsDirectory,
                    wasOverwritten: true,
                    transferKind: TransferItemKind.Overwrite,
                    cancellationToken: cancellationToken);
                continue;
            }

            bool representedAsDirectoryParts = item.IsDirectory
                && (item.CreatedDestinationDirectory || item.RemovedSourceDirectory);
            if (!representedAsDirectoryParts)
            {
                bool wasPartialMoveCopy = committedAsCopy;
                TryAppendTransferUndoItem(
                    items,
                    warnings,
                    operation,
                    item.SourcePath,
                    item.DestinationPath,
                    item.IsDirectory,
                    wasOverwritten: false,
                    knownDestinationEvidence: item.DestinationEvidence ?? (hasSingleOutcomeItem ? outcome.DestinationEvidence : null),
                    knownSourceEvidence: item.SourceEvidence ?? (hasSingleOutcomeItem ? outcome.SourceEvidence : null),
                    destinationEvidenceCaptureAttempted: item.DestinationEvidenceCaptureAttempted
                        || hasSingleOutcomeItem && outcome.DestinationEvidenceCaptureAttempted,
                    destinationEvidenceCaptureError: item.DestinationEvidenceCaptureError
                        ?? (hasSingleOutcomeItem ? outcome.DestinationEvidenceCaptureError : null),
                    sourceEvidenceCaptureAttempted: item.SourceEvidenceCaptureAttempted
                        || hasSingleOutcomeItem && outcome.SourceEvidenceCaptureAttempted,
                    sourceEvidenceCaptureError: item.SourceEvidenceCaptureError
                        ?? (hasSingleOutcomeItem ? outcome.SourceEvidenceCaptureError : null),
                    cancellationToken: cancellationToken,
                    transferKind: wasPartialMoveCopy ? TransferItemKind.Copy : itemKindForOperation(item, isMove),
                    transferTaskId: transferTaskId);
            }
        }

        static TransferItemKind itemKindForOperation(TransferActionItemCheckpoint item, bool isMove)
            => isMove ? TransferItemKind.Move : TransferItemKind.Copy;
    }

    private static void AppendAttemptTransferUndoItems(
        ICollection<FileOperationUndoRedoItem> items,
        ICollection<TransferUndoRedoWarning> warnings,
        TransferExecutionOutcome outcome,
        IReadOnlyDictionary<string, TransferActionItemCheckpoint>? baseline,
        bool isMove,
        bool includeDestinationCommittedAsCopy,
        CancellationToken cancellationToken,
        Guid? transferTaskId)
    {
        TransferExecutionOutcome attemptDelta = FilterTransferUndoOutcomeToAttemptDelta(
            outcome,
            baseline,
            includeDestinationCommittedAsCopy);
        AppendTransferExecutionUndoItems(
            items,
            warnings,
            attemptDelta,
            isMove,
            includeDestinationCommittedAsCopy,
            cancellationToken,
            transferTaskId);
    }

    private static TransferActionItemCheckpoint[] GetHelperCheckpointUndoCandidates(
        IEnumerable<TransferActionItemCheckpoint> items,
        bool includeCreatedDirectories)
        => items.Where(item => includeCreatedDirectories
            ? item.State is TransferItemExecutionState.Completed or TransferItemExecutionState.DestinationCommitted
                || item.CreatedDestinationDirectory || item.RemovedSourceDirectory
            : item.IsReparsePoint && item.State is TransferItemExecutionState.Completed or TransferItemExecutionState.DestinationCommitted)
            .ToArray();

    private static TransferExecutionOutcome FilterTransferUndoOutcomeToAttemptDelta(
        TransferExecutionOutcome outcome,
        IReadOnlyDictionary<string, TransferActionItemCheckpoint>? baseline,
        bool includeDestinationCommittedAsCopy)
    {
        if (outcome.Items is null || baseline is null)
        {
            return outcome;
        }

        TransferActionItemCheckpoint[] delta = outcome.Items.Where(item =>
        {
            string key = Path.GetFullPath(item.SourcePath);
            if (!baseline.TryGetValue(key, out TransferActionItemCheckpoint? prior))
            {
                return item.State == TransferItemExecutionState.Completed
                    || includeDestinationCommittedAsCopy && item.State == TransferItemExecutionState.DestinationCommitted
                    || item.CreatedDestinationDirectory
                    || item.RemovedSourceDirectory;
            }

            bool completedNow = item.State == TransferItemExecutionState.Completed
                && prior.State != TransferItemExecutionState.Completed;
            bool destinationCommittedNow = includeDestinationCommittedAsCopy
                && item.State == TransferItemExecutionState.DestinationCommitted
                && prior.State != TransferItemExecutionState.DestinationCommitted;
            bool createdDirectoryNow = item.CreatedDestinationDirectory && !prior.CreatedDestinationDirectory;
            bool removedDirectoryNow = item.RemovedSourceDirectory && !prior.RemovedSourceDirectory;
            bool overwriteNow = item.WasOverwritten && !prior.WasOverwritten;
            return completedNow || destinationCommittedNow || createdDirectoryNow || removedDirectoryNow || overwriteNow;
        }).ToArray();

        return outcome with { Items = delta };
    }

    private static void SupersedeLocalPartialMoveCopies(
        ICollection<FileOperationUndoRedoItem> items,
        Guid taskId)
    {
        var finalizedMoves = items
            .Where(item => item.TransferQueueTaskId == taskId && item.TransferKind == TransferItemKind.Move)
            .Select(item => (Source: item.BeforePath, Destination: item.AfterPath))
            .ToHashSet(new TransferUndoPathPairComparer());
        if (finalizedMoves.Count == 0) return;

        foreach (FileOperationUndoRedoItem item in items)
        {
            if (item.TransferQueueTaskId == taskId
                && item.TransferKind == TransferItemKind.Copy
                && finalizedMoves.Contains((item.BeforePath, item.AfterPath)))
            {
                item.TransferUndoSkipped = true;
                item.TransferUndoSkipReason = "同一転送Attempt内で宛先準備済みCopyがMove履歴へ確定しました。";
            }
        }
    }

    private sealed class TransferUndoPathPairComparer : IEqualityComparer<(string Source, string Destination)>
    {
        public bool Equals((string Source, string Destination) x, (string Source, string Destination) y)
            => string.Equals(x.Source, y.Source, StringComparison.OrdinalIgnoreCase)
                && string.Equals(x.Destination, y.Destination, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string Source, string Destination) value)
            => HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(value.Source),
                StringComparer.OrdinalIgnoreCase.GetHashCode(value.Destination));
    }

    private static FileOperationUndoRedoOperation GetTransferUndoBatchOperation(
        bool requestedMove,
        IEnumerable<FileOperationUndoRedoItem> items,
        bool recordDragCopyUndo = false)
    {
        if (recordDragCopyUndo)
        {
            // Drag-copy results are copy items, but their transfer history must support Redo.
            return FileOperationUndoRedoOperation.TransferMove;
        }
        if (!requestedMove)
        {
            return FileOperationUndoRedoOperation.TransferCopy;
        }

        bool hasActualMove = items.Any(item =>
            item.TransferKind == TransferItemKind.Move || item.TransferIsRemovedSourceDirectory);
        bool hasCommittedCopy = items.Any(item => item.TransferKind == TransferItemKind.Copy);
        return hasActualMove || !hasCommittedCopy
            ? FileOperationUndoRedoOperation.TransferMove
            : FileOperationUndoRedoOperation.TransferCopy;
    }

    private static string BuildTransferUndoRedoOperationName(
        FileOperationUndoRedoBatch batch,
        bool undo,
        int requestedCount)
    {
        bool IsEligible(FileOperationUndoRedoItem item)
            => !item.TransferWasOverwritten
                && !item.TransferUndoUnavailable
                && !item.TransferUndoSkipped
                && item.TransferIsUndone != undo;

        bool IsCopy(FileOperationUndoRedoItem item)
            => item.TransferKind == TransferItemKind.Copy
                || item.TransferKind == TransferItemKind.Unspecified
                    && batch.Operation == FileOperationUndoRedoOperation.TransferCopy;

        bool IsMove(FileOperationUndoRedoItem item)
            => item.TransferKind == TransferItemKind.Move
                || item.TransferIsRemovedSourceDirectory
                || item.TransferKind == TransferItemKind.Unspecified
                    && batch.Operation == FileOperationUndoRedoOperation.TransferMove;

        FileOperationUndoRedoItem[] eligible = batch.Items.Where(IsEligible).ToArray();
        bool hasCopy = eligible.Any(IsCopy);
        bool hasMove = eligible.Any(IsMove);
        string verb = undo ? "元に戻す" : "やり直す";
        if (hasCopy && hasMove)
        {
            int count = requestedCount > 0 ? requestedCount : eligible.Length;
            return $"転送 {count}項目を{verb}";
        }

        int sameKindCount = requestedCount > 0 ? requestedCount : eligible.Length;
        string kind = hasMove || !hasCopy && batch.Operation == FileOperationUndoRedoOperation.TransferMove
            ? "移動"
            : "コピー";
        return sameKindCount > 0
            ? $"{kind} {sameKindCount}件を{verb}"
            : $"{kind}を{verb}";
    }

    private static bool HasTransferMutation(TransferExecutionOutcome outcome)
        => outcome.Items?.Any(item => item.State is TransferItemExecutionState.Completed
            or TransferItemExecutionState.DestinationCommitted
            or TransferItemExecutionState.Uncertain) == true;

    private static bool HasTransferMutation(TransferMoveCheckpoint? checkpoint)
        => checkpoint?.ItemCheckpoints?.Values.Any(item => item.State is TransferItemExecutionState.Completed
            or TransferItemExecutionState.DestinationCommitted
            or TransferItemExecutionState.Uncertain) == true;

    private static TransferExecutionOutcome? GetObservedTransferOutcome(
        TransferExecutionOutcome? outcome,
        TransferMoveCheckpoint? checkpoint)
    {
        if (outcome is { Items: { Count: > 0 } })
        {
            return outcome;
        }
        return checkpoint?.ItemCheckpoints is { Count: > 0 } items
            ? new TransferExecutionOutcome(Succeeded: false, Items: items.Values.ToArray())
            : outcome;
    }

    private static bool HasPendingSourceDeletionCheckpoint(TransferMoveCheckpoint? checkpoint)
        => checkpoint?.ItemCheckpoints?.Values.Any(item => item.State == TransferItemExecutionState.DestinationCommitted) == true;

    private static bool HasPendingSourceDeletionOutcome(TransferExecutionOutcome? outcome)
        => outcome?.Items?.Any(item => item.State == TransferItemExecutionState.DestinationCommitted) == true;

    private static bool HasResumableTransferCheckpoint(TransferMoveCheckpoint? checkpoint)
        => checkpoint?.ItemCheckpoints?.Values.Any(item => item.State is TransferItemExecutionState.DestinationCommitted
            or TransferItemExecutionState.Uncertain) == true;

    private static bool HasResumableTransferCheckpoint(TransferExecutionOutcome? outcome)
        => outcome?.Items?.Any(item => item.State is TransferItemExecutionState.DestinationCommitted
            or TransferItemExecutionState.Uncertain) == true;

    private static bool HasUncertainTransferCheckpoint(TransferMoveCheckpoint? checkpoint)
        => checkpoint?.ItemCheckpoints?.Values.Any(item => item.State == TransferItemExecutionState.Uncertain) == true;

    private static bool CanResumePendingSourceDeletion(TransferMoveCheckpoint? checkpoint)
    {
        TransferActionItemCheckpoint[] pending = checkpoint?.ItemCheckpoints?.Values
            .Where(item => item.State == TransferItemExecutionState.DestinationCommitted)
            .ToArray() ?? [];
        return pending.Length > 0 && pending.All(item => item.SourceIdentity is not null
            && item.DestinationIdentity is not null
            && (item.IsDirectory || item.IsReparsePoint || item.SourceStreams is not null));
    }

    private static bool CanResumePendingSourceDeletion(TransferExecutionOutcome? outcome)
    {
        TransferActionItemCheckpoint[] pending = outcome?.Items?
            .Where(item => item.State == TransferItemExecutionState.DestinationCommitted)
            .ToArray() ?? [];
        return pending.Length > 0 && pending.All(item => item.SourceIdentity is not null
            && item.DestinationIdentity is not null
            && (item.IsDirectory || item.IsReparsePoint || item.SourceStreams is not null));
    }

    private static bool HasKnownMoveFinalizationFailure(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is FileOperationService.MovePartialException)
            {
                return true;
            }
        }
        return false;
    }

    private static TransferFailureDecisionOptions GetTransferFailureDecisionOptions(
        FileOperationTransferFailureCategory category,
        bool hasPendingSourceDeletion,
        bool canResumePendingSourceDeletion,
        bool hasResumableCheckpoint,
        bool actionSnapshotsMatch)
    {
        bool canRetry = category is FileOperationTransferFailureCategory.ItemLocal
                or FileOperationTransferFailureCategory.PlanChanged
                or FileOperationTransferFailureCategory.StorageUnavailable
            || category == FileOperationTransferFailureCategory.FinalizationUncertain && hasResumableCheckpoint;
        if (hasPendingSourceDeletion && !canResumePendingSourceDeletion)
        {
            canRetry = false;
        }
        if (canRetry
            && category != FileOperationTransferFailureCategory.PlanChanged
            && !hasResumableCheckpoint
            && !actionSnapshotsMatch)
        {
            canRetry = false;
        }

        bool canSkip = category is FileOperationTransferFailureCategory.ItemLocal
                or FileOperationTransferFailureCategory.PlanChanged
            || hasPendingSourceDeletion;
        return new TransferFailureDecisionOptions(
            canRetry,
            canSkip,
            canSkip && category == FileOperationTransferFailureCategory.ItemLocal);
    }

    private static TransferFailureDetails BuildTransferFailureDetails(
        TransferFailureOperation operation,
        string sourcePath,
        string destinationPath,
        Exception exception,
        TransferExecutionOutcome? outcome = null,
        TransferMoveCheckpoint? checkpoint = null)
    {
        bool pendingSourceDeletion = HasPendingSourceDeletionCheckpoint(checkpoint)
            || HasPendingSourceDeletionOutcome(outcome)
            || HasKnownMoveFinalizationFailure(exception);
        IEnumerable<TransferActionItemCheckpoint>? checkpointItems = outcome?.Items
            ?? checkpoint?.ItemCheckpoints?.Values;
        string? checkpointDiagnostic = DescribeTransferCheckpointState(checkpointItems);
        if (!string.IsNullOrWhiteSpace(checkpointDiagnostic))
        {
            LogService.Info($"[FileOperation] Transfer checkpoint detail: {checkpointDiagnostic}");
        }
        string? checkpointState = DescribeTransferCheckpointUserState(checkpointItems);
        string internalStateDetail = pendingSourceDeletion
            ? "宛先は確定済みで、移動元の整理待ちです。"
            : checkpointState ?? string.Empty;
        string? presentationCheckpointState = DescribeTransferCheckpointPresentationState(checkpointItems);
        string presentationStateDetail = pendingSourceDeletion
            ? UiText.Get("application.file_operation.transfer_failure.state.destination_committed")
            : presentationCheckpointState ?? string.Empty;
        Exception cause = GetInnermostTransferFailureCause(exception);
        System.ComponentModel.Win32Exception? nativeCause = FindInnermostWin32Exception(exception);
        string causeText = nativeCause is null
            ? cause.Message
            : $"Win32 Error {nativeCause.NativeErrorCode}: {nativeCause.Message}";
        string internalDetail = $"{GetTransferFailureOperationInternalName(operation)}に失敗しました。元: {sourcePath}。先: {destinationPath}。{internalStateDetail}原因: {causeText}";
        string presentationDetail = string.IsNullOrEmpty(presentationStateDetail)
            ? UiText.Format(
                "application.file_operation.transfer_failure.detail",
                GetTransferFailureOperationDisplayName(operation),
                sourcePath,
                destinationPath,
                causeText)
            : UiText.Format(
                "application.file_operation.transfer_failure.detail_with_state",
                GetTransferFailureOperationDisplayName(operation),
                sourcePath,
                destinationPath,
                presentationStateDetail,
                causeText);
        return new TransferFailureDetails(internalDetail, presentationDetail);
    }

    private static string GetTransferFailureOperationInternalName(TransferFailureOperation operation)
        => operation switch
        {
            TransferFailureOperation.Copy => "コピー",
            TransferFailureOperation.Move => "移動",
            TransferFailureOperation.PasteCopy => "貼り付け（コピー）",
            TransferFailureOperation.PasteMove => "貼り付け（移動）",
            TransferFailureOperation.UndoCopy => "Undo（コピー）",
            TransferFailureOperation.UndoMove => "Undo（移動）",
            TransferFailureOperation.RedoCopy => "Redo（コピー）",
            TransferFailureOperation.RedoMove => "Redo（移動）",
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, null)
        };

    private static string GetTransferFailureOperationDisplayName(TransferFailureOperation operation)
    {
        string action = UiText.Get(operation is TransferFailureOperation.Move
            or TransferFailureOperation.PasteMove
            or TransferFailureOperation.UndoMove
            or TransferFailureOperation.RedoMove
                ? "application.file_operation.command.move"
                : "application.file_operation.command.copy");
        return operation switch
        {
            TransferFailureOperation.PasteCopy or TransferFailureOperation.PasteMove
                => UiText.Format("application.file_operation.transfer_failure.operation.paste", action),
            TransferFailureOperation.UndoCopy or TransferFailureOperation.UndoMove
                => UiText.Format("application.file_operation.transfer_failure.operation.undo", action),
            TransferFailureOperation.RedoCopy or TransferFailureOperation.RedoMove
                => UiText.Format("application.file_operation.transfer_failure.operation.redo", action),
            _ => action
        };
    }

    private static string? DescribeTransferCheckpointUserState(IEnumerable<TransferActionItemCheckpoint>? items)
    {
        if (items is null)
        {
            return null;
        }

        TransferActionItemCheckpoint[] snapshot = items.ToArray();
        if (snapshot.Length == 0)
        {
            return null;
        }
        if (snapshot.Any(item => item.State == TransferItemExecutionState.DestinationCommitted))
        {
            return "宛先は確定済みで、移動元の整理待ちです。";
        }
        if (snapshot.Any(item => item.State == TransferItemExecutionState.Completed))
        {
            return "一部の項目は処理済みです。";
        }
        if (snapshot.Any(item => item.State == TransferItemExecutionState.Uncertain))
        {
            return "一部の項目は状態を確認できていません。";
        }
        if (snapshot.Any(item => item.State == TransferItemExecutionState.Skipped))
        {
            return "一部の項目は対象外です。";
        }
        return snapshot.Any(item => item.State == TransferItemExecutionState.NotCompleted)
            ? "転送は成立していません。"
            : null;
    }

    private static string? DescribeTransferCheckpointPresentationState(IEnumerable<TransferActionItemCheckpoint>? items)
    {
        if (items is null)
        {
            return null;
        }

        TransferActionItemCheckpoint[] snapshot = items.ToArray();
        if (snapshot.Length == 0)
        {
            return null;
        }
        if (snapshot.Any(item => item.State == TransferItemExecutionState.DestinationCommitted))
        {
            return UiText.Get("application.file_operation.transfer_failure.state.destination_committed");
        }
        if (snapshot.Any(item => item.State == TransferItemExecutionState.Completed))
        {
            return UiText.Get("application.file_operation.transfer_failure.state.some_completed");
        }
        if (snapshot.Any(item => item.State == TransferItemExecutionState.Uncertain))
        {
            return UiText.Get("application.file_operation.transfer_failure.state.uncertain");
        }
        if (snapshot.Any(item => item.State == TransferItemExecutionState.Skipped))
        {
            return UiText.Get("application.file_operation.transfer_failure.state.skipped");
        }
        return snapshot.Any(item => item.State == TransferItemExecutionState.NotCompleted)
            ? UiText.Get("application.file_operation.transfer_failure.state.not_completed")
            : null;
    }

    private static string? DescribeTransferCheckpointState(IEnumerable<TransferActionItemCheckpoint>? items)
    {
        if (items is null)
        {
            return null;
        }
        TransferActionItemCheckpoint[] snapshot = items.ToArray();
        if (snapshot.Length == 0)
        {
            return null;
        }
        int completed = snapshot.Count(item => item.State == TransferItemExecutionState.Completed);
        int pendingDeletion = snapshot.Count(item => item.State == TransferItemExecutionState.DestinationCommitted);
        int uncertain = snapshot.Count(item => item.State == TransferItemExecutionState.Uncertain);
        int notCompleted = snapshot.Count(item => item.State == TransferItemExecutionState.NotCompleted);
        int skipped = snapshot.Count(item => item.State == TransferItemExecutionState.Skipped);
        return $"checkpoint項目数 {snapshot.Length}（成立済み {completed}、移動元削除待ち {pendingDeletion}、状態不明 {uncertain}、未成立 {notCompleted}、対象外 {skipped}）";
    }

    private static Exception GetInnermostTransferFailureCause(Exception exception)
    {
        while (true)
        {
            if (exception is TransferExecutionPartialException partial && partial.InnerException is not null)
            {
                exception = partial.InnerException;
                continue;
            }
            if (exception is FileOperationService.MovePartialException movePartial && movePartial.InnerException is not null)
            {
                exception = movePartial.InnerException;
                continue;
            }
            if (exception is AggregateException aggregate && aggregate.Flatten().InnerExceptions.Count == 1)
            {
                exception = aggregate.Flatten().InnerExceptions[0];
                continue;
            }
            if (exception.InnerException is not null)
            {
                exception = exception.InnerException;
                continue;
            }
            return exception;
        }
    }

    private static System.ComponentModel.Win32Exception? FindInnermostWin32Exception(Exception exception)
    {
        System.ComponentModel.Win32Exception? result = null;
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is System.ComponentModel.Win32Exception nativeException)
            {
                result = nativeException;
            }
        }
        return result;
    }

    private static void EnsurePlannedDestinationUnchanged(PlannedFileOperation action)
    {
        if (action.DestinationSnapshot is { } expected
            && TransferPathSnapshot.Capture(action.DestinationPath) != expected)
        {
            throw new TransferPlanChangedException($"確認後に移動先が変化しました。上書きせず、この項目を再確認してください: {action.DestinationPath}");
        }
    }

    private static FileOperationTransferFailureCategory ClassifyTransferFailure(
        Exception exception,
        bool isMove,
        bool isDirectory,
        bool hasPreparedLinks,
        string sourcePath,
        string destinationPath,
        TransferPathSnapshot? expectedSource,
        TransferPathSnapshot? expectedDestination,
        bool hasPendingSourceDeletion = false)
    {
        bool knownMoveFinalizationFailure = hasPendingSourceDeletion || HasKnownMoveFinalizationFailure(exception);
        exception = GetInnermostTransferFailureCause(exception);
        if (exception is TransferPlanChangedException)
        {
            return FileOperationTransferFailureCategory.PlanChanged;
        }
        int win32 = exception is System.ComponentModel.Win32Exception nativeException
            ? nativeException.NativeErrorCode
            : exception.HResult & 0xFFFF;
        if (win32 is 2 or 3 or 5 or 32 or 33 or 17)
        {
            return FileOperationTransferFailureCategory.ItemLocal;
        }
        if (win32 is 80 or 183)
        {
            return FileOperationTransferFailureCategory.PlanChanged;
        }
        if (win32 is 21 or 39 or 53 or 55 or 64 or 67 or 112 or 1167)
        {
            return FileOperationTransferFailureCategory.StorageUnavailable;
        }
        if (exception is UnauthorizedAccessException or IOException)
        {
            if (knownMoveFinalizationFailure && !isDirectory)
            {
                return FileOperationTransferFailureCategory.ItemLocal;
            }
            bool sourceUnchanged = expectedSource is { } sourceSnapshot
                && TransferPathSnapshotStillMatches(sourcePath, sourceSnapshot);
            bool destinationUnchanged = expectedDestination is { } destinationSnapshot
                && TransferPathSnapshotStillMatches(destinationPath, destinationSnapshot);
            if (sourceUnchanged && destinationUnchanged)
            {
                return FileOperationTransferFailureCategory.ItemLocal;
            }
            if (!isMove && !isDirectory && !hasPreparedLinks)
            {
                return FileOperationTransferFailureCategory.ItemLocal;
            }
            return FileOperationTransferFailureCategory.FinalizationUncertain;
        }
        return FileOperationTransferFailureCategory.FinalizationUncertain;
    }

    private static bool TransferPathSnapshotStillMatches(string path, TransferPathSnapshot expected)
    {
        try
        {
            return TransferPathSnapshot.Capture(path) == expected;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            return false;
        }
    }

    private bool TryReplanChangedTransferAction(
        PlannedFileOperation action,
        bool isMove,
        IFileOperationUiPort ui,
        CancellationToken cancellationToken,
        ref CopyCollisionDecision? copyApplyToAll,
        ref DirectoryMergeDecision? directoryApplyToAll,
        out PlannedFileOperation replanned)
    {
        replanned = action;
        cancellationToken.ThrowIfCancellationRequested();
        if (!ReparsePointHelper.Exists(action.SourcePath))
        {
            ui.ShowStatus(UiText.Format(
                "application.file_operation.status.transfer_source_missing_skipped",
                action.SourcePath));
            replanned = action with { Skip = true };
            return true;
        }

        string destinationPath = action.DestinationPath;
        if (!TryPlanAction(
                action.SourcePath,
                ref destinationPath,
                isMove,
                ui,
                ref copyApplyToAll,
                ref directoryApplyToAll,
                out replanned,
                allowDirectoryMerge: false,
                cancellationToken: cancellationToken))
        {
            return false;
        }

        replanned = replanned with
        {
            DestinationSnapshot = TransferPathSnapshot.Capture(replanned.DestinationPath),
            SourceSnapshot = TransferPathSnapshot.Capture(replanned.SourcePath)
        };
        return true;
    }

    private static IReadOnlyList<TransferDirectoryManifestWorkItem> BuildTransferDirectoryManifestWorkItems(
        IList<PlannedFileOperation> actions,
        bool isMove,
        IReadOnlySet<string> selectedSourcePaths,
        LinkOperationPreparationResult? linkPreparation,
        IReadOnlySet<int>? completedActionIndexes,
        IReadOnlySet<int>? explicitlySkippedActionIndexes,
        IReadOnlySet<int>? finalizedMoveActionIndexes)
    {
        var workItems = new List<TransferDirectoryManifestWorkItem>();
        PlannedFileOperation[] mergeRoots = actions
            .Where(action => action.IsDirectoryMergeRoot && !action.Skip)
            .ToArray();

        for (int index = 0; index < actions.Count; index++)
        {
            PlannedFileOperation action = actions[index];
            if (!action.IsDirectory
                || action.Skip
                || action.IsDirectoryMergeRoot
                || action.SourceSnapshot is { IsReparsePoint: true }
                || completedActionIndexes?.Contains(index) == true
                || explicitlySkippedActionIndexes?.Contains(index) == true
                || finalizedMoveActionIndexes?.Contains(index) == true)
            {
                continue;
            }

            bool selectedDirectoryRoot = selectedSourcePaths.Contains(action.SourcePath);
            bool isStructuralMergeDirectory = mergeRoots.Any(root =>
                FileOperationService.IsSameOrDescendantPath(root.DestinationPath, action.DestinationPath));
            if (isStructuralMergeDirectory && !selectedDirectoryRoot)
            {
                continue;
            }

            bool containsPreparedLinks = linkPreparation?.Plan.Items.Any(item =>
                string.Equals(item.SourcePath, action.SourcePath, StringComparison.OrdinalIgnoreCase)
                || FileOperationService.IsSameOrDescendantPath(action.SourcePath, item.SourcePath)) == true;
            if (containsPreparedLinks)
            {
                continue;
            }

            if (isMove && TransferExecutionPort.HaveSameLocalVolume(action.SourcePath, action.DestinationPath))
            {
                continue;
            }

            workItems.Add(new TransferDirectoryManifestWorkItem(index, action.SourcePath, action.SourceSnapshot));
        }

        return workItems;
    }

    private static bool TransferActionSnapshotsStillMatch(PlannedFileOperation action)
    {
        if (action.SourceSnapshot is { } source && TransferPathSnapshot.Capture(action.SourcePath) != source)
        {
            return false;
        }
        if (action.DestinationSnapshot is { } destination
            && TransferPathSnapshot.Capture(action.DestinationPath) != destination)
        {
            return false;
        }
        return true;
    }

    private void RecordTransferActionSkip(
        Guid? trackedTransferTaskId,
        int trackedTransferAttempt,
        int actionIndex,
        string reason,
        IFileOperationUiPort ui)
    {
        if (trackedTransferTaskId is not { } id)
        {
            ui.ShowStatus(UiText.Format("application.file_operation.status.transfer_item_skipped", reason));
            return;
        }
        if (!_transferQueue.ReportActionSkipped(id, trackedTransferAttempt, actionIndex, reason))
        {
            throw new InvalidOperationException("現在の転送task／attemptへSkipを記録できませんでした。");
        }
        PublishTransferQueueChanged(ui);
    }
    private int CleanupMergeSourceDirectories(
        IEnumerable<PlannedFileOperation> eligibleRoots,
        Guid? taskId,
        int attempt,
        HashSet<string> successfulMoveDirectories,
        ICollection<FileOperationUndoRedoItem> items,
        ICollection<TransferUndoRedoWarning> warnings,
        CancellationToken token)
    {
        PlannedFileOperation[] roots = eligibleRoots
            .DistinctBy(root => Path.GetFullPath(root.SourcePath), StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (taskId is { } id)
        {
            _transferQueue.SetMergeCleanupPending(id, attempt,
                roots.Any(root => root.MergeSourceDirectories is { Count: > 0 }));
        }

        int failures = 0;
        foreach (PlannedFileOperation root in roots)
        {
            successfulMoveDirectories.Add(Path.GetFullPath(root.SourcePath));
            failures += RemoveEmptyTransferSourceDirectories(
                root.SourcePath, root.MergeSourceDirectories ?? Array.Empty<TransferSourceDirectoryIdentity>(),
                root.MergeSourceDirectoryCaptureComplete, successfulMoveDirectories, items, warnings, token);
        }
        if (taskId is { } cleanedTaskId)
        {
            _transferQueue.SetMergeCleanupPending(cleanedTaskId, attempt, false);
        }
        return failures;
    }

    private int RemoveEmptyTransferSourceDirectories(
        string sourceRoot,
        IReadOnlyList<TransferSourceDirectoryIdentity> plannedCandidates,
        bool captureComplete,
        IReadOnlySet<string> successfulMoveDirectories,
        ICollection<FileOperationUndoRedoItem> items,
        ICollection<TransferUndoRedoWarning> warnings,
        CancellationToken token)
    {
        if (!captureComplete)
        {
            warnings.Add(new TransferUndoRedoWarning(
                $"source directory identityを固定できないため空directoryを変更せず残しました: {sourceRoot}",
                UiText.Format("application.file_operation.transfer_completion.source_directory_identity_unavailable", sourceRoot)));
        }

        string fullRoot = Path.GetFullPath(sourceRoot);
        if (!successfulMoveDirectories.Contains(fullRoot))
        {
            return 0;
        }

        int failureCount = 0;
        foreach (TransferSourceDirectoryIdentity candidate in plannedCandidates
            .OrderByDescending(item => item.Path.Length))
        {
            token.ThrowIfCancellationRequested();
            string path = Path.GetFullPath(candidate.Path);
            if (!FileOperationService.IsSameOrDescendantPath(fullRoot, path)
                || !Directory.Exists(path)
                || ReparsePointHelper.IsReparsePoint(path)
                || !TransferExecutionPort.TransferDirectoryObjectIdentityMatches(path, candidate.Identity))
            {
                continue;
            }

            try
            {
                _executionProbe?.OnBeforeRemovedSourceDirectoryDelete(path);
                token.ThrowIfCancellationRequested();
                if (Directory.EnumerateFileSystemEntries(path).Any())
                {
                    continue;
                }
                var info = new DirectoryInfo(path);
                long lastWriteUtcTicks = info.LastWriteTimeUtc.Ticks;
                FileAttributes attributes = File.GetAttributes(path);
                Directory.Delete(path, recursive: false);
                items.Add(new FileOperationUndoRedoItem
                {
                    BeforePath = path,
                    AfterPath = path,
                    BeforeName = info.Name,
                    AfterName = info.Name,
                    TransferIsDirectory = true,
                    TransferIsRemovedSourceDirectory = true,
                    TransferRemovedSourceDirectoryLastWriteUtcTicks = lastWriteUtcTicks,
                    TransferRemovedSourceDirectoryAttributes = attributes
                });
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                failureCount++;
                warnings.Add(new TransferUndoRedoWarning(
                    $"空の移動元directoryを非再帰で整理できませんでした。既存内容は保持しました: {path} — {ex.Message}",
                    UiText.Format("application.file_operation.transfer_completion.source_directory_cleanup_failed", path, ex.Message)));
            }
        }

        return failureCount;
    }
    private static TransferActionItemCheckpoint CreatePreparedLinkCheckpoint(
        LinkOperationPlanItem item,
        ElevatedLinkCopyResult result,
        bool isMove)
    {
        TransferPreparedLinkSnapshot source = TransferExecutionPort.CapturePreparedLinkSnapshot(item.SourcePath);
        TransferPreparedLinkSnapshot destination = TransferExecutionPort.CapturePreparedLinkSnapshot(item.DestinationPath);
        if (source.ReparseTag != destination.ReparseTag
            || source.IsDirectory != destination.IsDirectory
            || !string.Equals(source.LinkTarget, destination.LinkTarget, StringComparison.Ordinal)
            || result.ResultingKind != item.Kind.ToString()
            || !string.Equals(result.LinkTarget, destination.LinkTarget, StringComparison.Ordinal))
        {
            throw new IOException($"helper成功応答後のlink identity／targetが一致しません: {item.SourcePath} → {item.DestinationPath}");
        }

        FileOperationTransferUndoEvidence? destinationEvidence = null;
        FileOperationTransferUndoEvidence? sourceEvidence = null;
        string? destinationEvidenceError = null;
        string? sourceEvidenceError = null;
        try { destinationEvidence = TransferExecutionPort.CaptureTransferUndoEvidence(item.DestinationPath, destination.IsDirectory); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { destinationEvidenceError = ex.Message; }
        try { sourceEvidence = TransferExecutionPort.CaptureTransferUndoEvidence(item.SourcePath, source.IsDirectory); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { sourceEvidenceError = ex.Message; }

        return new TransferActionItemCheckpoint(
            Path.GetFullPath(item.SourcePath),
            Path.GetFullPath(item.DestinationPath),
            destination.IsDirectory,
            IsReparsePoint: true,
            WasOverwritten: false,
            State: isMove ? TransferItemExecutionState.DestinationCommitted : TransferItemExecutionState.Completed,
            SourceIdentity: source.FileSnapshot,
            DestinationIdentity: destination.FileSnapshot,
            DestinationEvidence: destinationEvidence,
            SourceEvidence: sourceEvidence,
            FailureMessage: destinationEvidenceError ?? sourceEvidenceError,
            DestinationEvidenceCaptureError: destinationEvidenceError,
            SourceEvidenceCaptureError: sourceEvidenceError,
            DestinationEvidenceCaptureAttempted: true,
            SourceEvidenceCaptureAttempted: true,
            SourceLinkReparseTag: source.ReparseTag,
            SourceLinkTarget: source.LinkTarget,
            DestinationLinkReparseTag: destination.ReparseTag,
            DestinationLinkTarget: destination.LinkTarget);
    }

    private static TransferActionItemCheckpoint CreateUncertainLinkCheckpoint(
        LinkOperationPlanItem item,
        string failureMessage = "helper応答がなく、linkの物理成立状態を確認できません。")
    {
        TransferFileSnapshot? sourceIdentity = null;
        uint? sourceTag = null;
        string? sourceTarget = null;
        bool isDirectory = item.Kind is LinkOperationKind.DirectorySymbolicLink or LinkOperationKind.Junction;
        try
        {
            TransferPreparedLinkSnapshot source = TransferExecutionPort.CapturePreparedLinkSnapshot(item.SourcePath);
            sourceIdentity = source.FileSnapshot;
            sourceTag = source.ReparseTag;
            sourceTarget = source.LinkTarget;
            isDirectory = source.IsDirectory;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // The unresolved state is retained even when source identity cannot be recaptured.
        }

        return new TransferActionItemCheckpoint(
            Path.GetFullPath(item.SourcePath),
            Path.GetFullPath(item.DestinationPath),
            isDirectory,
            IsReparsePoint: true,
            WasOverwritten: false,
            State: TransferItemExecutionState.Uncertain,
            SourceIdentity: sourceIdentity,
            FailureMessage: failureMessage,
            SourceLinkReparseTag: sourceTag,
            SourceLinkTarget: sourceTarget);
    }

    private static LinkDestinationPreimage CaptureLinkDestinationPreimage(string path)
    {
        string fullPath = Path.GetFullPath(path);
        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(fullPath);
        }
        catch (FileNotFoundException)
        {
            return new LinkDestinationPreimage(false, false, false, null, null, null);
        }
        catch (DirectoryNotFoundException)
        {
            return new LinkDestinationPreimage(false, false, false, null, null, null);
        }

        bool isReparsePoint = (attributes & FileAttributes.ReparsePoint) != 0;
        bool isDirectory = (attributes & FileAttributes.Directory) != 0;
        if (isReparsePoint)
        {
            TransferPreparedLinkSnapshot link = TransferExecutionPort.CapturePreparedLinkSnapshot(fullPath);
            return new LinkDestinationPreimage(
                true,
                true,
                link.IsDirectory,
                link.FileSnapshot,
                link.ReparseTag,
                link.LinkTarget);
        }

        return new LinkDestinationPreimage(
            true,
            false,
            isDirectory,
            TransferExecutionPort.CaptureFileSnapshot(fullPath, isDirectory, requireIdentity: true),
            null,
            null);
    }

    private static bool TryMapCreatedLinkParent(
        IReadOnlyList<PlannedFileOperation> actions,
        string parentPath,
        out int actionIndex,
        out string sourceDirectoryPath)
    {
        actionIndex = -1;
        sourceDirectoryPath = string.Empty;
        int bestRootLength = -1;
        string fullParent = Path.GetFullPath(parentPath);
        for (int index = 0; index < actions.Count; index++)
        {
            PlannedFileOperation action = actions[index];
            if (!action.IsDirectory
                || action.SourceSnapshot?.IsReparsePoint == true
                || !Directory.Exists(action.SourcePath)
                || ReparsePointHelper.IsReparsePoint(action.SourcePath))
            {
                continue;
            }

            string destinationRoot = Path.GetFullPath(action.DestinationPath);
            if (!FileOperationService.IsSameOrDescendantPath(destinationRoot, fullParent)
                || destinationRoot.Length <= bestRootLength)
            {
                continue;
            }

            string relative = Path.GetRelativePath(destinationRoot, fullParent);
            string sourceDirectory = string.Equals(relative, ".", StringComparison.Ordinal)
                ? Path.GetFullPath(action.SourcePath)
                : Path.GetFullPath(Path.Combine(action.SourcePath, relative));
            if (!Directory.Exists(sourceDirectory) || ReparsePointHelper.IsReparsePoint(sourceDirectory))
            {
                continue;
            }

            actionIndex = index;
            sourceDirectoryPath = sourceDirectory;
            bestRootLength = destinationRoot.Length;
        }
        return actionIndex >= 0;
    }

    private static bool TryMapLinkPlanItemToAction(
        IReadOnlyList<PlannedFileOperation> actions,
        LinkOperationPlanItem item,
        out int actionIndex)
    {
        actionIndex = -1;
        string source = Path.GetFullPath(item.SourcePath);
        string destination = Path.GetFullPath(item.DestinationPath);
        int bestRootLength = -1;
        for (int index = 0; index < actions.Count; index++)
        {
            PlannedFileOperation action = actions[index];
            if (action.Skip) continue;

            string actionSource = Path.GetFullPath(action.SourcePath);
            string actionDestination = Path.GetFullPath(action.DestinationPath);
            if (string.Equals(actionSource, source, StringComparison.OrdinalIgnoreCase)
                && string.Equals(actionDestination, destination, StringComparison.OrdinalIgnoreCase))
            {
                actionIndex = index;
                return true;
            }

            if (!action.IsDirectory
                || action.IsDirectoryMergeRoot
                || action.SourceSnapshot?.IsReparsePoint == true
                || actionSource.Length <= bestRootLength
                || !FileOperationService.IsSameOrDescendantPath(actionSource, source))
            {
                continue;
            }

            string relative = Path.GetRelativePath(actionSource, source);
            if (Path.IsPathRooted(relative)
                || relative == ".."
                || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                || relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal))
            {
                continue;
            }

            string expectedDestination = Path.GetFullPath(Path.Combine(actionDestination, relative));
            if (!string.Equals(expectedDestination, destination, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            actionIndex = index;
            bestRootLength = actionSource.Length;
        }

        return actionIndex >= 0;
    }

    private static IReadOnlyList<LinkOperationRoot> BuildFinalLinkRoots(
        IReadOnlyList<PlannedFileOperation> actions,
        IReadOnlyCollection<string> topLevelSources)
    {
        var topLevelSet = topLevelSources.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var roots = new List<LinkOperationRoot>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (PlannedFileOperation action in actions.Where(action => !action.Skip))
        {
            if (!ReparsePointHelper.Exists(action.SourcePath))
            {
                continue;
            }

            bool selectedTopLevel = topLevelSet.Contains(action.SourcePath);
            bool isReparsePoint = ReparsePointHelper.IsReparsePoint(action.SourcePath);
            bool isTopLevelDirectory = selectedTopLevel
                && !action.IsDirectoryMergeRoot
                && Directory.Exists(action.SourcePath)
                && !isReparsePoint;
            bool isExpandedChildLink = !selectedTopLevel && isReparsePoint;
            if (!isTopLevelDirectory && !(selectedTopLevel && isReparsePoint) && !isExpandedChildLink)
            {
                continue;
            }

            string key = $"{action.SourcePath}\0{action.DestinationPath}";
            if (seen.Add(key))
            {
                roots.Add(new LinkOperationRoot(action.SourcePath, action.DestinationPath));
            }
        }
        return roots;
    }

    internal static HashSet<string> ScopePreparedLinkPaths(string sourceRoot, IEnumerable<string> linkPaths)
        => linkPaths
            .Where(path => FileOperationService.IsSameOrDescendantPath(sourceRoot, path))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    internal static void CleanupOperationCreatedDestination(
        string destinationDirectory,
        bool createdByThisOperation)
    {
        if (!createdByThisOperation || !Directory.Exists(destinationDirectory))
        {
            return;
        }

        try
        {
            if (ReparsePointHelper.IsReparsePoint(destinationDirectory)
                || Directory.EnumerateFileSystemEntries(destinationDirectory).Any())
            {
                return;
            }

            Directory.Delete(destinationDirectory, recursive: false);
        }
        catch
        {
            // Cancellation cleanup is fail-safe: never turn a cancel into a data-loss path.
        }
    }

    private async Task ExecuteClipboardCopyZipAsync(FileOperationCommandRequest request, IFileOperationUiPort ui)
    {
        string[] marked = request.Origin?.MarkedPaths.ToArray() ?? [];
        if (marked.Length == 0)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.marked_targets_missing"));
            return;
        }

        BeginOperation("DragZIP", canCancel: false);
        ui.BeginOperation("DragZIP", marked.Length);
        try
        {
            var archiveRequest = new BrowserDragOutArchiveRequest(
                _dragArchiveTempDirectory(), marked, null,
                request.IncludeDragZipManifest == true);
            BrowserDragOutArchiveBuildResult result = await BrowserDragOutArchiveWorker.RunAsync(archiveRequest).ConfigureAwait(true);
            if (result.ErrorMessage is { Length: > 0 } error)
            {
                ui.ShowStatus(error);
                return;
            }
            if (result.ArchivePath is not { Length: > 0 } path || !File.Exists(path))
            {
                ui.ShowStatus(UiText.Get("application.file_operation.status.zip_targets_missing"));
                return;
            }
            if (!ui.TrySetClipboardFileTransfer([path], isCut: false, out string? clipboardError))
            {
                ui.ShowStatus(UiText.Format("application.file_operation.status.clipboard_copy_failed", clipboardError));
                return;
            }
            ui.ShowStatus(UiText.Format(
                "application.file_operation.status.marked_zip_clipboard_copied",
                result.ItemCount));
        }
        finally
        {
            EndOperation(ui, "DragZIP処理終了");
        }
    }

    private void ExecuteClipboardCopy(SelectionResult? snapshot, IFileOperationUiPort ui)
    {
        SelectionResult selection = ResolveSelection(snapshot, ui);
        if (selection.Count == 0)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.copy_targets_missing"));
            return;
        }

        if (!TryResolveMultiMarkSelectionAction(
                GetFileOperationCommandLabel(FileOperationCommandKind.ClipboardCopy),
                UiText.Format(
                    "application.file_operation.status.command_canceled",
                    GetFileOperationCommandLabel(FileOperationCommandKind.ClipboardCopy)),
                selection,
                ui,
                out selection))
        {
            return;
        }

        ui.SetClipboardFileTransfer(selection.FullPaths, isCut: false);
        ui.ShowStatus(UiText.Format("application.file_operation.status.clipboard_copy_completed", selection.Count));
    }

    private async Task ExecuteEmptyManagedTrashAsync(IFileOperationUiPort ui)
    {
        if (!ui.ConfirmEmptyManagedTrash())
        {
            return;
        }

        CancellationToken token = BeginOperation("管理ゴミ箱を空にする");
        ui.BeginOperation("管理ゴミ箱を空にする", 1);
        bool completed = false;
        try
        {
            ManagedTrashOperationResult result = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                return EmptyManagedTrash();
            }, token).ConfigureAwait(true);
            if (result.ExitStatus == FileOpExitStatus.Error)
            {
                ui.ShowStatus(UiText.Format(
                    "application.file_operation.status.managed_trash_empty_failed",
                    result.ErrorMessage ?? UiText.Get("application.file_operation.status.unknown_error")));
                return;
            }

            completed = true;
            ui.ShowStatus(UiText.Get("application.file_operation.status.managed_trash_emptied"));

            if (CurrentOperationPath.Contains(".midfd-trash", StringComparison.OrdinalIgnoreCase))
            {
                ApplyPostOperationPlan(FileOperationPostOperationCoordinator.CreateReloadPlan(), ui);
            }
        }
        finally
        {
            EndOperation(ui, completed ? "管理ゴミ箱を空にしました。" : "管理ゴミ箱処理を終了しました。");
        }
    }

    private async Task ExecuteDeleteAsync(SelectionResult? snapshot, bool permanent, IFileOperationUiPort ui)
    {
        if (_activeOperationOrigin?.IsReadOnly == true)
        {
            return;
        }

        SelectionResult selection = ResolveSelection(snapshot, ui);
        if (selection.Count == 0)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.delete_targets_missing"));
            return;
        }

        if (!TryResolveMultiMarkSelectionAction(
                permanent
                    ? UiText.Get("application.file_operation.command.permanent_delete")
                    : GetFileOperationCommandLabel(FileOperationCommandKind.Delete),
                UiText.Format(
                    "application.file_operation.status.command_canceled",
                    permanent
                        ? UiText.Get("application.file_operation.command.permanent_delete")
                        : GetFileOperationCommandLabel(FileOperationCommandKind.Delete)),
                selection,
                ui,
                out selection))
        {
            return;
        }

        if (selection.Count > 1)
        {
            selection = new SelectionResult(
                PathNormalizationHelper.FilterParentChildPaths(selection.FullPaths),
                selection.HasMarkedSelection);
        }

        var expectedPermanentDeleteIdentities = new Dictionary<string, VerifiedObjectStamp>(StringComparer.OrdinalIgnoreCase);
        var permanentDeleteCaptureErrors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (permanent)
        {
            foreach (string candidatePath in selection.FullPaths)
            {
                ObjectProbeResult probe = VerifiedFileSystemOperations.Probe(candidatePath);
                if (probe.Presence == ObjectPresence.Present && probe.Stamp is { } stamp)
                {
                    expectedPermanentDeleteIdentities[candidatePath] = stamp;
                }
                else
                {
                    permanentDeleteCaptureErrors[candidatePath] = probe.ErrorMessage
                        ?? $"削除対象のidentityを確認できません ({probe.Presence}): {candidatePath}";
                }
            }
        }

        bool shouldConfirm = permanent
            ? (_settings.Value.FileOperations?.ConfirmPermanentDelete ?? true)
            : (_settings.Value.FileOperations?.ConfirmDelete ?? true);
        if (shouldConfirm && !ui.ConfirmDelete(selection, permanent))
        {
            return;
        }

        CancellationToken token = BeginOperation(permanent ? "完全削除" : "削除");
        ui.BeginOperation(permanent ? "完全削除" : "削除", selection.Count);
        AppSettings settings = _settings.Value;
        bool useManagedTrash = !permanent && (settings.FileOperations?.UseMidFdManagedTrash ?? false) && MidFdManagedTrashService.IsAvailable;
        bool manifestBatchStarted = false;
        bool manifestFlushSucceeded = false;
        string managedTrashBatchId = useManagedTrash ? MidFdManagedTrashService.CreateBatchId() : string.Empty;
        int successCount = 0;
        int failCount = 0;
        var undoItems = new List<FileOperationUndoRedoItem>();
        var pendingTrashRecords = new List<TrashManifestRecord>();
        var deletedPaths = new List<string>();
        bool deleteMarksApplied = false;
        bool canceled = false;
        int processedCount = 0;
        int GetManifestRecordCount()
        {
            try
            {
                return MidFdManagedTrashService.GetManifestOperationDiagnostics().RecordCountAfter;
            }
            catch
            {
                return 0;
            }
        }

        ManagedTrashDeleteCancellationDiagnostics? cancellationDiagnostics = useManagedTrash
            ? new ManagedTrashDeleteCancellationDiagnostics(managedTrashBatchId, _managedTrashDeleteDiagnosticHook)
            : null;
        void UpdateCancellationDiagnosticsSnapshot()
        {
            cancellationDiagnostics?.UpdateSnapshot(new ManagedTrashDeleteCancellationSnapshot(
                successCount,
                failCount,
                Math.Max(0, selection.Count - successCount - failCount),
                processedCount,
                GetManifestRecordCount(),
                pendingTrashRecords.Count,
                _fileState.Ui.Cts?.IsCancellationRequested ?? false));
        }
        void RecordCancellationStage(string stage)
        {
            UpdateCancellationDiagnosticsSnapshot();
            cancellationDiagnostics?.Record(stage);
        }
        UpdateCancellationDiagnosticsSnapshot();
        _activeManagedTrashDeleteDiagnostics = cancellationDiagnostics;
        void FlushPendingTrashRecords()
        {
            if (!useManagedTrash || pendingTrashRecords.Count == 0)
            {
                return;
            }

            try
            {
                ManagedTrashRegistrationResult regResult = MidFdManagedTrashService.RegisterNewTrashRecordsWithResultPublic(pendingTrashRecords);
                if (regResult.HasNonRegistered)
                {
                    var nonRegisteredPaths = regResult.Items
                        .Where(i => i.Outcome != ManagedTrashRegistrationOutcome.Registered)
                        .Select(i => i.Record.OriginalPath)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    int reverted = deletedPaths.RemoveAll(nonRegisteredPaths.Contains);
                    undoItems.RemoveAll(item => nonRegisteredPaths.Contains(item.BeforePath));
                    successCount -= reverted;
                    failCount += reverted;
                    string summary =
                        $"管理ゴミ箱の台帳登録が一部完了しませんでした（登録済 {regResult.RegisteredCount} / 復旧済 {regResult.RolledBackCount} / 復旧保留 {regResult.RecoveryPendingCount}）。";
                    string detail = string.Join(" | ", regResult.Items
                        .Where(i => !string.IsNullOrWhiteSpace(i.ErrorMessage))
                        .Select(i => i.ErrorMessage));
                    throw new IOException(string.IsNullOrWhiteSpace(detail) ? summary : $"{summary} {detail}", regResult.RegistrationException);
                }

                MidFdManagedTrashService.SaveActiveBatch();
            }
            finally { pendingTrashRecords.Clear(); }
        }
        try
        {
            if (useManagedTrash)
            {
                MidFdManagedTrashService.BeginManifestBatch();
                manifestBatchStarted = true;
            }

            try
            {
                await Task.Run(() =>
                {
                    for (int index = 0; index < selection.FullPaths.Count; index++)
                    {
                        token.ThrowIfCancellationRequested();
                        string path = selection.FullPaths[index];
                        bool processedCountUpdated = false;
                        try
                        {
                            FileOperationUndoRedoItem? undoItem = null;
                            if (useManagedTrash)
                            {
                                undoItem = MidFdManagedTrashService.MoveToTrash(
                                    path,
                                    managedTrashBatchId,
                                    index + 1,
                                    skipRegistration: true,
                                    out TrashManifestRecord? record);
                                if (record != null)
                                {
                                    pendingTrashRecords.Add(record);
                                    if (pendingTrashRecords.Count >= ManagedTrashManifestCheckpointRecordCount)
                                    {
                                        FlushPendingTrashRecords();
                                    }
                                }
                            }
                            else if (permanent)
                            {
                                if (!expectedPermanentDeleteIdentities.TryGetValue(path, out VerifiedObjectStamp expectedDeleteStamp))
                                {
                                    string reason = permanentDeleteCaptureErrors.TryGetValue(path, out string? err)
                                        ? err
                                        : $"削除対象のidentityが未取得のため安全に削除できません: {path}";
                                    throw new IOException(reason);
                                }
                                FileOperationService.DeleteVerified(path, expectedDeleteStamp, token, ObjectMatchMode.SameObject);
                            }
                            else
                            {
                                FileOperationService.DeleteToRecycleBin(path);
                            }

                            if (undoItem != null)
                            {
                                undoItems.Add(undoItem);
                            }
                            successCount++;
                            deletedPaths.Add(path);
                            processedCount++;
                            processedCountUpdated = true;
                            UpdateCancellationDiagnosticsSnapshot();
                            _managedTrashDeleteProgressHook?.OnProcessed(successCount);
                        }
                        catch (Exception ex)
                        {
                            failCount++;
                            ui.ShowError(
                                permanent
                                    ? UiText.Get("application.file_operation.command.permanent_delete")
                                    : GetFileOperationCommandLabel(FileOperationCommandKind.Delete),
                                Path.GetFileName(path),
                                ex.Message);
                            break;
                        }
                        finally
                        {
                            if (!processedCountUpdated)
                            {
                                processedCount++;
                                UpdateCancellationDiagnosticsSnapshot();
                            }
                            ui.ReportProgress(new FileOperationProgress(index + 1, selection.Count, Path.GetFileName(path)));
                        }
                    }
                }, token).ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                canceled = true;
            }
            finally
            {
                RecordCancellationStage("WorkerCanceledOrReturned");
                RecordCancellationStage("PendingManifestFinalizeStart");
                try
                {
                    FlushPendingTrashRecords();
                }
                finally
                {
                    RecordCancellationStage("PendingManifestFinalizeEnd");
                }
            }

            if (token.IsCancellationRequested)
            {
                canceled = true;
            }

            RecordCancellationStage("RemoveMarksStart");
            try
            {
                RemoveMarksAfterFileOperation(deletedPaths);
                deleteMarksApplied = true;
            }
            finally
            {
                RecordCancellationStage("RemoveMarksEnd");
            }

            bool canRecordTrashUndo = useManagedTrash && undoItems.Count > 0;
            string? customCancelMessage = null;
            string? customCancelPresentationMessage = null;
            if (canceled && useManagedTrash && successCount > 0)
            {
                int pendingCount = selection.Count - successCount - failCount;
                RecordCancellationStage("CancelResolutionShowStart");
                DeleteCancelResolution resolution;
                try
                {
                    resolution = ui.ShowDeleteCancelResolution(successCount, pendingCount, failCount);
                }
                finally
                {
                    RecordCancellationStage("CancelResolutionShowReturned");
                }
                if (resolution == DeleteCancelResolution.RestoreNow)
                {
                    int restoreTargetCount = undoItems.Count;
                    ui.BeginOperation("復元", restoreTargetCount);
                    ui.ShowStatus(UiText.Format(
                        "application.file_operation.status.managed_trash_restore_in_progress",
                        successCount));
                    var restoredTrashPaths = new List<string>();
                    ManagedTrashRestoreDiagnostics restoreDiagnostics =
                        _managedTrashRestoreDiagnostics ?? new ManagedTrashRestoreDiagnostics();
                    bool restoreAllSuccess = true;
                    int restoreProcessedCount = 0;
                    RecordCancellationStage("RestoreStart");
                    try
                    {
                        ManagedTrashRestoreLookup restoreLookup =
                            MidFdManagedTrashService.CreateRestoreLookup(restoreDiagnostics);
                        await Task.Run(() =>
                        {
                            foreach (FileOperationUndoRedoItem item in undoItems)
                            {
                                try
                                {
                                    MidFdManagedTrashService.RestoreFromTrashWithDiagnostics(
                                        item,
                                        skipStatusUpdate: true,
                                        suppressLogging: true,
                                        diagnostics: restoreDiagnostics,
                                        restoreLookup: restoreLookup);
                                    ObjectProbeResult restoredProbe = VerifiedFileSystemOperations.Probe(item.BeforePath);
                                    item.ExpectedCurrentObject = restoredProbe.Presence == ObjectPresence.Present ? restoredProbe.Stamp : null;
                                    restoredTrashPaths.Add(item.RecycleBinPath);
                                }
                                catch (Exception ex)
                                {
                                    restoreAllSuccess = false;
                                    LogService.Error("[DeleteCancelResolution] RestoreNow item error", ex);
                                }
                                finally
                                {
                                    restoreProcessedCount++;
                                    ui.ReportProgress(new FileOperationProgress(
                                        restoreProcessedCount,
                                        restoreTargetCount,
                                        Path.GetFileName(item.BeforePath ?? item.RecycleBinPath ?? string.Empty)));
                                }
                            }
                        }).ConfigureAwait(true);

                        if (restoredTrashPaths.Count > 0)
                        {
                            int updated = 0;
                            var batchStatusSw = Stopwatch.StartNew();
                            try
                            {
                                updated = MidFdManagedTrashService.UpdateRecordStatuses(
                                    restoredTrashPaths,
                                    TrashRecordStatus.Restored);
                                // Confirm JSON persistence before reporting RestoreNow success.
                                MidFdManagedTrashService.SaveActiveBatch();
                                if (updated != restoredTrashPaths.Count)
                                {
                                    restoreAllSuccess = false;
                                    LogService.Error(
                                        $"[DeleteCancelResolution] RestoreNow status update count mismatch. expected={restoredTrashPaths.Count}, actual={updated}");
                                }
                            }
                            catch (Exception ex)
                            {
                                restoreAllSuccess = false;
                                LogService.Error("[DeleteCancelResolution] RestoreNow status update failed.", ex);
                            }
                            finally
                            {
                                batchStatusSw.Stop();
                                restoreDiagnostics.RecordBatchStatusUpdate(batchStatusSw.ElapsedMilliseconds, updated);
                            }
                        }

                        if (restoreDiagnostics.Snapshot().RestoreCount > 0)
                        {
                            LogService.Info(restoreDiagnostics.BuildLogMessage(managedTrashBatchId));
                        }

                        RecordCancellationStage("RestoreProgressSummary");
                    }
                    catch (Exception ex)
                    {
                        restoreAllSuccess = false;
                        LogService.Error("[DeleteCancelResolution] RestoreNow lookup or batch error", ex);
                    }
                    finally
                    {
                        RecordCancellationStage("RestoreEnd");
                    }

                    canRecordTrashUndo = false;
                    undoItems.Clear();
                    customCancelMessage = restoreAllSuccess
                        ? "中断し、削除済みのファイルを復元しました。"
                        : "中断しましたが、一部のファイル復元に失敗しました。";
                    customCancelPresentationMessage = UiText.Get(restoreAllSuccess
                        ? "application.file_operation.status.delete_canceled_restored"
                        : "application.file_operation.status.delete_canceled_restore_partial");
                }
                else
                {
                    canRecordTrashUndo = true;
                    customCancelMessage = $"中断しました。削除済み {successCount} 件は Ctrl+Z で復元できます。";
                    customCancelPresentationMessage = UiText.Format(
                        "application.file_operation.status.delete_canceled_undoable",
                        successCount);
                }
            }

            if (canRecordTrashUndo && (failCount == 0 || (canceled && undoItems.Count > 0)))
            {
                _undoRedo.RecordBatch(
                    FileOperationUndoRedoOperation.DeleteToMidFdTrash,
                    FileOperationUndoRedoService.CreateDeleteToTrashBatch(undoItems),
                    isPartialCancellation: canceled);
            }

            FileOpExitStatus status = canceled
                ? FileOpExitStatus.Canceled
                : FileOperationPresentationHelper.NormalizeExitStatus(
                    failCount > 0 ? FileOpExitStatus.Error : FileOpExitStatus.Success,
                    successCount,
                    selection.Count,
                    failCount: failCount);

            FileOperationResult deleteResult = !string.IsNullOrEmpty(customCancelMessage)
                ? new FileOperationResult(
                    "Delete",
                    status,
                    successCount,
                    selection.Count,
                    nextFocusTarget: null,
                    destinationDir: null,
                    shouldClearPreview: true,
                    shouldClearMarks: false,
                    customMessage: customCancelMessage,
                    failCount: failCount,
                    presentationCustomMessage: customCancelPresentationMessage)
                : _postOperation.CreateDeleteResult(
                    status,
                    successCount,
                    selection.Count,
                    null,
                    permanent,
                    useManagedTrash && undoItems.Count > 0,
                    failCount);
            RecordCancellationStage("PostOperationStart");
            try
            {
                ApplyOperationResult(deleteResult, ui);
            }
            finally
            {
                RecordCancellationStage("PostOperationEnd");
            }

        }
        finally
        {
            if (!deleteMarksApplied)
            {
                // A failed manifest checkpoint may have rolled physical moves back.
                RemoveMarksAfterFileOperation(deletedPaths.Where(path => !MidFdManagedTrashService.PathExists(path)).ToList());
            }
            try
            {
                RecordCancellationStage("FinalManifestStart");
                try
                {
                    if (manifestBatchStarted)
                    {
                        MidFdManagedTrashService.FlushManifestBatch();
                    }
                    manifestFlushSucceeded = true;
                }
                finally
                {
                    RecordCancellationStage("FinalManifestEnd");
                }
            }
            finally
            {
                try
                {
                    EndOperation(ui, permanent ? "完全削除完了" : "削除完了");
                }
                finally
                {
                    if (useManagedTrash && successCount > 0 && manifestFlushSucceeded)
                    {
                        _ = StartManagedTrashRetentionCleanupAsync("DeleteComplete");
                    }
                    RecordCancellationStage("DeleteComplete");
                    _activeManagedTrashDeleteDiagnostics = null;
                }
            }
        }
    }

    private void ExecuteCut(SelectionResult? snapshot, IFileOperationUiPort ui)
    {
        if (_activeOperationOrigin?.IsReadOnly == true)
        {
            return;
        }

        SelectionResult selection = ResolveSelection(snapshot, ui);
        if (selection.Count == 0)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.cut_targets_missing"));
            return;
        }

        ui.SetClipboardFileTransfer(selection.FullPaths, isCut: true);
        ui.ShowStatus(UiText.Format("application.file_operation.status.clipboard_cut_completed", selection.Count));
    }

    private async Task ExecutePasteAsync(IFileOperationUiPort ui)
    {
        if (_activeOperationOrigin?.IsReadOnly == true)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.readonly_paste_blocked"));
            return;
        }

        string destinationDirectory = CurrentOperationPath;

        if (string.IsNullOrEmpty(destinationDirectory))
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.paste_destination_missing"));
            return;
        }

        bool hasImage = ui.TryGetClipboardImage(out var image);
        FileOperationClipboardTransfer? transfer = ui.ReadClipboardFileTransfer();
        bool hasFileDrop = transfer is { Paths.Count: > 0 };

        if (hasFileDrop && hasImage)
        {
            ClipboardPasteChoice choice = ui.ChooseClipboardPasteMode();
            if (choice == ClipboardPasteChoice.Cancel)
            {
                image?.Dispose();
                ui.ShowStatus(UiText.Get("application.file_operation.status.paste_canceled"));
                return;
            }

            if (choice == ClipboardPasteChoice.ClipboardImage)
            {
                await ExecuteClipboardImagePasteAsync(image!, destinationDirectory, ui).ConfigureAwait(true);
                return;
            }

            image?.Dispose();
        }
        else if (!hasFileDrop && hasImage)
        {
            await ExecuteClipboardImagePasteAsync(image!, destinationDirectory, ui).ConfigureAwait(true);
            return;
        }
        else
        {
            image?.Dispose();
            if (!hasFileDrop)
            {
                if (ui.TryGetClipboardText(out string? text))
                {
                    await ExecuteClipboardTextPasteAsync(text, destinationDirectory, ui).ConfigureAwait(true);
                    return;
                }

                ui.ShowStatus(UiText.Get("application.file_operation.status.paste_files_missing"));
                return;
            }
        }

        FileOperationClipboardTransfer clipboard = transfer!.Value;
        IReadOnlyList<string> validPaths = clipboard.Paths
            .Where(path => !string.IsNullOrEmpty(path)
                && path != ".."
                && (File.Exists(path) || Directory.Exists(path)))
            .ToArray();
        if (validPaths.Count == 0)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.paste_files_missing"));
            return;
        }
        if (clipboard.IsCut
            && validPaths.Count >= 2
            && !ui.ConfirmBulkPasteMove(validPaths, destinationDirectory))
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.paste_canceled"));
            return;
        }

        var actions = new List<PlannedFileOperation>();
        bool renameSameDirectoryToAll = false;
        CopyCollisionDecision? pasteCollisionApplyToAll = null;
        DirectoryMergeDecision? pasteMergeApplyToAll = null;
        foreach (string sourcePath in validPaths)
        {
            string destinationPath = Path.Combine(destinationDirectory, Path.GetFileName(sourcePath));
            if (!TryPlanActionsPaste(
                    sourcePath,
                    destinationPath,
                    clipboard.IsCut,
                    validPaths.Count,
                    ui,
                    ref renameSameDirectoryToAll,
                    ref pasteCollisionApplyToAll,
                    ref pasteMergeApplyToAll,
                    actions))
            {
                return;
            }
        }

        await ExecutePlannedPasteAsync(
            actions,
            clipboard.IsCut,
            destinationDirectory,
            clipboard,
            pasteCollisionApplyToAll,
            ui).ConfigureAwait(true);
    }

    private async Task ExecuteClipboardImagePasteAsync(System.Drawing.Image image, string destinationDirectory, IFileOperationUiPort ui)
    {
        using (image)
        {
            try
            {
                CreatedFileResult created = await Task.Run(() =>
                    ClipboardImagePasteService.SavePngToDirectoryVerified(image, destinationDirectory)).ConfigureAwait(true);

                _undoRedo.RecordBatch(
                    FileOperationUndoRedoOperation.CreateFromPaste,
                    FileOperationUndoRedoService.CreateCreatedFilesBatch(new[] { created }));

                bool selectCreated = _settings.Value.FileOperations?.SelectCreatedItemAfterCreate ?? true;
                string? focusTarget = selectCreated ? Path.GetFileName(created.Path) : null;
                ApplyOperationResult(new FileOperationResult(
                    "Paste",
                    FileOpExitStatus.Success,
                    1,
                    1,
                    focusTarget,
                    destinationDirectory,
                    shouldClearMarks: false,
                    customMessage: "画像を PNG として貼り付けました。Ctrl+Z で元に戻せます。",
                    presentationCustomMessage: UiText.Get("application.file_operation.status.clipboard_image_pasted")), ui);
            }
            catch (Exception ex)
            {
                ui.ShowUnexpectedError(UiText.Get("application.file_operation.error.operation.image_paste"), ex);
            }
        }
    }

    private async Task ExecuteExternalDropImportAsync(
        BrowserExternalDropImportCommandContext? import,
        IFileOperationUiPort ui)
    {
        if (import == null || string.IsNullOrWhiteSpace(import.DestinationDirectory))
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.drop_content_import_failed"));
            return;
        }

        string destinationDirectory = import.DestinationDirectory;
        const string operationName = "ファイル取り込み";
        int totalCount = Math.Max(1, import.TargetCount);
        bool canCancel = import.Kind != BrowserExternalDropImportKind.Image;
        CancellationToken token = BeginOperation(operationName, canCancel);
        string completionMessage = $"{operationName}終了";
        try
        {
            ui.BeginOperation(operationName, totalCount);
            token.ThrowIfCancellationRequested();

            switch (import.Kind)
            {
                case BrowserExternalDropImportKind.OutlookAttachments:
                {
                    if (import.DataObject == null)
                    {
                        completionMessage = $"{operationName}失敗";
                        ui.ShowStatus(UiText.Get("application.file_operation.status.virtual_file_drop_read_failed"));
                        return;
                    }

                    OutlookAttachmentDropResult result = await _externalDropImportExecutionPort.ProcessOutlookAttachmentsAsync(
                        import.DataObject,
                        destinationDirectory,
                        import.ConfirmOverwrite ?? (_ => OverwriteConfirmResult.Cancel),
                        path => InvokeExternalDropUi(import, () => ui.ShowTypeMismatchConflict(path)),
                        (name, exception) => InvokeExternalDropUi(
                            import,
                            () => ui.ShowError(
                                GetFileOperationCommandLabel(FileOperationCommandKind.Copy),
                                name,
                                exception?.Message ?? UiText.Get("application.file_operation.error.outlook_attachment_save_failed"))),
                        token,
                        import.OutlookAttachmentNames,
                        import.InvokeUi).ConfigureAwait(true);

                    if (result.WasCanceled)
                    {
                        completionMessage = $"{operationName}キャンセル";
                    }
                    else if (result.FailureCount > 0)
                    {
                        completionMessage = $"{operationName}失敗";
                    }
                    else
                    {
                        completionMessage = $"{operationName}完了";
                    }

                    FileOperationResult? operationResult = CreateOutlookDropOperationResult(result, destinationDirectory);
                    if (operationResult != null)
                    {
                        ApplyOperationResult(operationResult, ui);
                    }
                    else if (result.WasCanceled)
                    {
                        ui.ShowStatus(UiText.Format(
                            "application.file_operation.status.virtual_file_copy_canceled",
                            result.FailureCount,
                            result.SkippedCount));
                    }
                    else if (result.FailureCount > 0)
                    {
                        ui.ShowStatus(UiText.Format(
                            "application.file_operation.status.virtual_file_copy_failed",
                            result.FailureCount));
                    }
                    break;
                }
                case BrowserExternalDropImportKind.Image:
                {
                    if (import.DataObject == null)
                    {
                        completionMessage = $"{operationName}失敗";
                        ui.ShowStatus(UiText.Get("application.file_operation.status.image_drop_read_failed"));
                        return;
                    }

                    try
                    {
                        string savedPath = await _externalDropImportExecutionPort.SaveImagePngAsync(
                            import.DataObject,
                            destinationDirectory,
                            import.InvokeUi).ConfigureAwait(true);
                        string fileName = Path.GetFileName(savedPath);
                        ApplyOperationResult(new FileOperationResult(
                            "Copy",
                            FileOpExitStatus.Success,
                            1,
                            1,
                            fileName,
                            destinationDirectory,
                            shouldClearMarks: false,
                            customMessage: $"画像を PNG として取り込みました: {fileName}",
                            presentationCustomMessage: UiText.Format(
                                "application.file_operation.status.image_drop_imported",
                                fileName)), ui);
                        completionMessage = $"{operationName}完了";
                        LogService.Info($"Source=BrowserDragImage Saved={savedPath}");
                    }
                    catch (Exception ex)
                    {
                        completionMessage = $"{operationName}失敗";
                        LogService.Error("Browser 画像ドロップ取り込みに失敗しました", ex);
                        ui.ShowStatus(UiText.Format("application.file_operation.status.image_drop_import_failed", ex.Message));
                    }
                    break;
                }
                case BrowserExternalDropImportKind.ImageUrl:
                {
                    if (import.ImageUri is not { } imageUri)
                    {
                        completionMessage = $"{operationName}失敗";
                        ui.ShowStatus(UiText.Get("application.file_operation.status.image_url_unavailable"));
                        return;
                    }

                    try
                    {
                        string savedPath = await _externalDropImportExecutionPort.DownloadImageAsync(
                            imageUri,
                            destinationDirectory,
                            import.SuggestedFileName,
                            token).ConfigureAwait(true);
                        string fileName = Path.GetFileName(savedPath);
                        ApplyOperationResult(new FileOperationResult(
                            "Copy",
                            FileOpExitStatus.Success,
                            1,
                            1,
                            fileName,
                            destinationDirectory,
                            shouldClearMarks: false,
                            customMessage: $"画像URLを保存しました: {fileName}",
                            presentationCustomMessage: UiText.Format(
                                "application.file_operation.status.image_url_saved",
                                fileName)), ui);
                        completionMessage = $"{operationName}完了";
                        LogService.Info($"Source=BrowserDropUrl Url={imageUri} Saved={savedPath}");
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        completionMessage = $"{operationName}キャンセル";
                        throw;
                    }
                    catch (System.Net.Http.HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Forbidden
                        || ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                    {
                        completionMessage = $"{operationName}失敗";
                        LogService.Warn($"Source=BrowserDropUrlUnauthorized Url={imageUri}");
                        ui.ShowStatus(UiText.Get("application.file_operation.status.image_url_auth_unsupported"));
                    }
                    catch (InvalidOperationException ex) when (ex.Message.StartsWith("画像レスポンスではありません", StringComparison.Ordinal))
                    {
                        completionMessage = $"{operationName}失敗";
                        LogService.Warn($"Source=BrowserDropUrlNonImage Url={imageUri} Detail={ex.Message}");
                        ui.ShowStatus(UiText.Get("application.file_operation.status.image_url_not_image"));
                    }
                    catch (Exception ex)
                    {
                        completionMessage = $"{operationName}失敗";
                        LogService.Error($"Browser URLドロップ画像取り込み失敗: {imageUri}", ex);
                        ui.ShowStatus(UiText.Format("application.file_operation.status.image_url_import_failed", ex.Message));
                    }
                    break;
                }
                default:
                    completionMessage = $"{operationName}失敗";
                    ui.ShowStatus(UiText.Get("application.file_operation.status.drop_content_import_failed"));
                    break;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            completionMessage = $"{operationName}キャンセル";
            throw;
        }
        catch
        {
            completionMessage = $"{operationName}失敗";
            throw;
        }
        finally
        {
            EndOperation(ui, completionMessage);
        }
    }

    public bool TryProcessExternalDropInline(
        BrowserExternalDropImportCommandContext import,
        IFileOperationUiPort ui)
    {
        if (_viewerState.Mode != ViewerApplicationMode.Browser)
        {
            return false;
        }
        if (!CommandBusyPolicy.CanStartFileOperation(IsBusy))
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.operation_already_running"));
            return true;
        }

        OperationStartReservation? reservation = TryReserveOperationStart();
        if (reservation == null)
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.operation_already_running"));
            return true;
        }

        try
        {
            FileOperationCommandRequest request = CaptureOperationOrigin(
                new FileOperationCommandRequest(
                    FileOperationCommandKind.ExternalDropImport,
                    ExternalDropImport: import),
                ui);
            reservation.Origin = request.Origin;
            if (IsReadOnlyBlocked(FileOperationCommandKind.ExternalDropImport))
            {
                ui.ShowStatus(BuildReadOnlyBlockedMessage(FileOperationCommandKind.ExternalDropImport));
                return true;
            }

            request = CaptureExternalDropImportDestination(request);
            import = request.ExternalDropImport ?? import;
            if (string.IsNullOrWhiteSpace(import.DestinationDirectory))
            {
                ui.ShowStatus(UiText.Get("application.file_operation.status.drop_destination_unavailable"));
                return true;
            }

            ui.RefreshOperationUi();
            string destinationDirectory = import.DestinationDirectory;
            switch (import.Kind)
            {
                case BrowserExternalDropImportKind.OutlookAttachments:
                {
                    if (import.DataObject == null)
                    {
                        ui.ShowStatus(UiText.Get("application.file_operation.status.virtual_file_drop_read_failed"));
                        return true;
                    }
                    OutlookAttachmentDropResult result = OutlookAttachmentDropService.ProcessDrop(
                        import.DataObject,
                        destinationDirectory,
                        import.ConfirmOverwrite ?? (_ => OverwriteConfirmResult.Cancel),
                        path => ui.ShowTypeMismatchConflict(path),
                        (name, exception) => ui.ShowError(
                            GetFileOperationCommandLabel(FileOperationCommandKind.Copy),
                            name,
                            exception?.Message ?? UiText.Get("application.file_operation.error.outlook_attachment_save_failed")));
                    ApplyOutlookDropResult(result, destinationDirectory, ui);
                    return true;
                }
                case BrowserExternalDropImportKind.Image:
                {
                    if (import.DataObject == null || !BrowserImageDropService.TryGetImage(import.DataObject, out System.Drawing.Image? image) || image == null)
                    {
                        ui.ShowStatus(UiText.Get("application.file_operation.status.browser_image_drop_unsupported"));
                        return true;
                    }
                    using (image)
                    {
                        string savedPath = BrowserImageDropService.SavePngToDirectory(image, destinationDirectory);
                        string fileName = Path.GetFileName(savedPath);
                        ApplyCreatedExternalDropFile(
                            savedPath,
                            destinationDirectory,
                            $"画像を PNG として取り込みました: {fileName}",
                            UiText.Format("application.file_operation.status.image_png_imported", fileName),
                            ui);
                        LogService.Info($"Source=BrowserDragImage Saved={savedPath}");
                    }
                    return true;
                }
                case BrowserExternalDropImportKind.ImageUrl:
                {
                    if (import.ImageUri is not { } imageUri)
                    {
                        ui.ShowStatus(UiText.Get("application.file_operation.status.image_url_unavailable"));
                        return true;
                    }
                    try
                    {
                        string savedPath = BrowserDroppedImageDownloadService.DownloadToDirectory(
                            imageUri,
                            destinationDirectory,
                            import.SuggestedFileName);
                        string fileName = Path.GetFileName(savedPath);
                        ApplyCreatedExternalDropFile(
                            savedPath,
                            destinationDirectory,
                            $"画像URLを保存しました: {fileName}",
                            UiText.Format("application.file_operation.status.image_url_saved", fileName),
                            ui);
                        LogService.Info($"Source=BrowserDropUrl Url={imageUri} Saved={savedPath}");
                    }
                    catch (System.Net.Http.HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Forbidden
                        || ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                    {
                        LogService.Warn($"Source=BrowserDropUrlUnauthorized Url={imageUri}");
                        ui.ShowStatus(UiText.Get("application.file_operation.status.image_url_auth_unsupported"));
                    }
                    catch (InvalidOperationException ex) when (ex.Message.StartsWith("画像レスポンスではありません", StringComparison.Ordinal))
                    {
                        LogService.Warn($"Source=BrowserDropUrlNonImage Url={imageUri} Detail={ex.Message}");
                        ui.ShowStatus(UiText.Get("application.file_operation.status.image_url_not_image"));
                    }
                    catch (Exception ex)
                    {
                        LogService.Error($"Browser URLドロップ画像取り込み失敗: {imageUri}", ex);
                        ui.ShowStatus(UiText.Format("application.file_operation.status.image_url_import_failed", ex.Message));
                    }
                    return true;
                }
                default:
                    return false;
            }
        }
        catch (Exception ex)
        {
            LogService.Error($"Browser external drop import failed: {import.Kind}", ex);
            ui.ShowStatus(import.Kind == BrowserExternalDropImportKind.Image
                ? UiText.Format("application.file_operation.status.image_drop_import_failed", ex.Message)
                : UiText.Format("application.file_operation.status.drop_content_import_failed_with_details", ex.Message));
            return true;
        }
        finally
        {
            ReleaseOperationStartReservation(reservation, ui);
        }
    }

    private void ApplyOutlookDropResult(
        OutlookAttachmentDropResult result,
        string destinationDirectory,
        IFileOperationUiPort ui)
    {
        FileOperationResult? operationResult = CreateOutlookDropOperationResult(result, destinationDirectory);
        if (operationResult == null)
        {
            if (result.WasCanceled)
            {
                ui.ShowStatus(UiText.Format(
                    "application.file_operation.status.virtual_file_copy_canceled",
                    result.FailureCount,
                    result.SkippedCount));
            }
            else if (result.FailureCount > 0)
            {
                ui.ShowStatus(UiText.Format(
                    "application.file_operation.status.virtual_file_copy_failed",
                    result.FailureCount));
            }
            return;
        }

        ApplyOperationResult(operationResult, ui);
    }

    internal static FileOperationResult? CreateOutlookDropOperationResult(
        OutlookAttachmentDropResult result,
        string destinationDirectory)
    {
        if (!result.AnySucceeded)
        {
            return null;
        }

        FileOpExitStatus status = result.WasCanceled
            ? FileOpExitStatus.Canceled
            : result.FailureCount > 0
                ? FileOpExitStatus.PartialSuccess
                : FileOpExitStatus.Success;
        string message = result.WasCanceled
            ? $"仮想ファイルのコピーをキャンセルしました: {result.SuccessCount}件成功、{result.FailureCount}件失敗、{result.SkippedCount}件スキップ。"
            : result.AllSucceeded
                ? "仮想ファイルのコピーが完了しました。"
                : $"仮想ファイルのコピー: {result.SuccessCount}件成功、{result.FailureCount}件失敗、{result.SkippedCount}件スキップ。";
        return new FileOperationResult(
            "Copy",
            status,
            result.SuccessCount,
            result.AttachmentCount,
            result.SuccessfulFileNames.FirstOrDefault(),
            destinationDirectory,
            shouldClearMarks: false,
            customMessage: message,
            skipCount: result.SkippedCount,
            failCount: result.FailureCount,
            presentationCustomMessage: result.WasCanceled
                ? UiText.Format(
                    "application.file_operation.status.virtual_file_copy_canceled_with_counts",
                    result.SuccessCount,
                    result.FailureCount,
                    result.SkippedCount)
                : result.AllSucceeded
                    ? FileOperationPresentationHelper.GetOperationResultStatusMessage(
                        new FileOperationResult(
                            "Copy",
                            status,
                            result.SuccessCount,
                            result.AttachmentCount,
                            skipCount: result.SkippedCount,
                            failCount: result.FailureCount))
                    : UiText.Format(
                        "application.file_operation.status.virtual_file_copy_partial_with_counts",
                        result.SuccessCount,
                        result.FailureCount,
                        result.SkippedCount));
    }

    private void ApplyCreatedExternalDropFile(
        string savedPath,
        string destinationDirectory,
        string message,
        string presentationMessage,
        IFileOperationUiPort ui)
    {
        ApplyOperationResult(new FileOperationResult(
            "Copy",
            FileOpExitStatus.Success,
            1,
            1,
            Path.GetFileName(savedPath),
            destinationDirectory,
            shouldClearMarks: false,
            customMessage: message,
            presentationCustomMessage: presentationMessage), ui);
    }

    private static void InvokeExternalDropUi(
        BrowserExternalDropImportCommandContext import,
        Action action)
    {
        if (import.InvokeUi is { } invokeUi)
        {
            invokeUi(action);
        }
        else
        {
            action();
        }
    }

    private async Task ExecuteClipboardTextPasteAsync(string? text, string destinationDirectory, IFileOperationUiPort ui)
    {
        if (!(_settings.Value.FileOperations?.ClipboardPasteTextAsFileEnabled ?? false))
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.text_paste_file_creation_disabled"));
            return;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            ui.ShowStatus(UiText.Get("application.file_operation.status.empty_text_paste"));
            return;
        }

        try
        {
            CreatedFileResult created = await Task.Run(() =>
            {
                Directory.CreateDirectory(destinationDirectory);
                string defaultName = $"clipboard_text_{DateTime.Now:yyyyMMdd_HHmmss}.txt";
                string fullPath = Path.Combine(destinationDirectory, defaultName);
                byte[] utf8Bytes = new System.Text.UTF8Encoding(false).GetBytes(text);
                return CreateNewTextFileExclusive(fullPath, utf8Bytes);
            }).ConfigureAwait(true);

            _undoRedo.RecordBatch(
                FileOperationUndoRedoOperation.CreateFromPaste,
                FileOperationUndoRedoService.CreateCreatedFilesBatch(new[] { created }));

            bool selectCreated = _settings.Value.FileOperations?.SelectCreatedItemAfterCreate ?? true;
            string? focusTarget = selectCreated ? Path.GetFileName(created.Path) : null;
            ApplyOperationResult(new FileOperationResult(
                "Paste",
                FileOpExitStatus.Success,
                1,
                1,
                focusTarget,
                destinationDirectory,
                shouldClearMarks: false,
                customMessage: "テキストをファイルとして貼り付けました。Ctrl+Z で元に戻せます。",
                presentationCustomMessage: UiText.Get("application.file_operation.status.clipboard_text_pasted")), ui);
        }
        catch (Exception ex)
        {
            ui.ShowUnexpectedError(UiText.Get("application.file_operation.error.operation.text_paste"), ex);
        }
    }

    private static CreatedFileResult CreateNewTextFileExclusive(string basePath, byte[] utf8Bytes)
    {
        for (int attempt = 0; attempt < 32; attempt++)
        {
            string candidate = FileOperationService.GetUniquePathStartingAtOne(basePath);
            Microsoft.Win32.SafeHandles.SafeFileHandle handle = CreateFileWNative(
                candidate,
                0x40000000u | 0x00010000u, // GENERIC_WRITE | DELETE
                0u,                        // exclusive share
                IntPtr.Zero,
                1u,                        // CREATE_NEW
                0x00000080u,               // FILE_ATTRIBUTE_NORMAL
                IntPtr.Zero);
            if (handle.IsInvalid)
            {
                int win32Error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                handle.Dispose();
                if (win32Error is 80 or 183) // ERROR_FILE_EXISTS or ERROR_ALREADY_EXISTS
                {
                    continue;
                }

                throw new IOException(
                    $"Could not create clipboard text file '{candidate}' (Win32 {win32Error}).",
                    unchecked((int)0x80070000 | (win32Error & 0xFFFF)));
            }

            FileStream stream;
            try
            {
                stream = new FileStream(handle, FileAccess.Write, bufferSize: 4096, isAsync: false);
            }
            catch
            {
                TryMarkHandleDeleteOnClose(handle, candidate);
                handle.Dispose();
                throw;
            }

            try
            {
                stream.Write(utf8Bytes, 0, utf8Bytes.Length);
                stream.Flush(flushToDisk: false);
                VerifiedObjectStamp identity = VerifiedFileSystemOperations.CaptureFromHandle(handle, candidate);
                return new CreatedFileResult(candidate, identity);
            }
            catch
            {
                // Post-creation write/flush failures must NOT retry with new files,
                // and must mark the exact handle (opened with DELETE) for deletion before closing.
                TryMarkHandleDeleteOnClose(stream.SafeFileHandle, candidate);
                throw;
            }
            finally
            {
                stream.Dispose();
            }
        }

        throw new IOException($"Could not create a non-conflicting clipboard text file for '{basePath}'.");
    }

    private static void TryMarkHandleDeleteOnClose(Microsoft.Win32.SafeHandles.SafeFileHandle? handle, string path)
    {
        try
        {
            if (handle is not { IsInvalid: false, IsClosed: false })
            {
                LogService.Warn($"Clipboard text temp cleanup skipped: handle unavailable for '{path}'.");
                return;
            }

            var disposition = new FileDispositionInfoNative { DeleteFile = true };
            if (!SetFileInformationByHandleNative(
                handle,
                4, // FileDispositionInfo
                ref disposition,
                (uint)System.Runtime.InteropServices.Marshal.SizeOf<FileDispositionInfoNative>()))
            {
                int err = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                LogService.Warn($"Clipboard text temp cleanup failed for '{path}' (Win32 {err}).");
            }
        }
        catch (Exception ex)
        {
            LogService.Warn($"Clipboard text temp cleanup exception for '{path}': {ex.Message}");
        }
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

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct FileDispositionInfoNative
    {
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.U1)]
        public bool DeleteFile;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true, EntryPoint = "SetFileInformationByHandle")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandleNative(
        Microsoft.Win32.SafeHandles.SafeFileHandle hFile,
        int fileInformationClass,
        ref FileDispositionInfoNative fileInformation,
        uint bufferSize);

    private static bool IsPathAlreadyExistsError(IOException ex)
    {
        int win32Error = ex.HResult & 0xFFFF;
        return win32Error is 80 or 183; // ERROR_FILE_EXISTS or ERROR_ALREADY_EXISTS
    }

    private static PlannedFileOperation ToPlannedFileOperation(TransferPlanAction action)
        => new(action.SourcePath, action.DestinationPath, action.Skip, action.Overwrite,
            action.IsDirectory, action.IsDirectoryMergeRoot, action.MergeSourceDirectories,
            action.MergeSourceDirectoryCaptureComplete, action.DestinationSnapshot, action.SourceSnapshot);

    private async Task ExecutePlannedPasteAsync(
        IList<PlannedFileOperation> actions,
        bool isMove,
        string destinationDirectory,
        FileOperationClipboardTransfer clipboard,
        CopyCollisionDecision? pasteCollisionApplyToAll,
        IFileOperationUiPort ui,
        TransferQueueTaskState? resumedTask = null)
    {
        CancellationToken operationToken = BeginOperation(isMove ? "貼り付け(移動)" : "貼り付け(コピー)");
        Guid operationId = Guid.NewGuid();
        Guid transferTaskId = resumedTask?.Definition.Id ?? Guid.NewGuid();
        int transferAttempt = resumedTask?.Attempt ?? 0;
        CancellationToken transferCancellation = resumedTask?.Cancellation?.Token ?? CancellationToken.None;
        bool immediateTrackingStarted = false;
        try
        {
        if (resumedTask is null)
        {
            if (!TryStartImmediateTransferTracking(
                    transferTaskId,
                    isMove ? FileOperationCommandKind.Move : FileOperationCommandKind.Copy,
                    new SelectionResult(actions.Select(action => action.SourcePath).Distinct(StringComparer.OrdinalIgnoreCase), hasMarkedSelection: false),
                    destinationDirectory,
                    actions,
                    isMove ? "貼り付け（移動）" : "貼り付け（コピー）",
                    recordDragCopyUndo: false,
                    out transferAttempt,
                    out transferCancellation,
                    pasteClipboard: clipboard))
            {
                EndOperation(ui, "転送状態を開始できなかったため、貼り付けを開始しませんでした。");
                return;
            }

            immediateTrackingStarted = true;
        }

        CancellationToken[] transferCancellationTokens = new[] { operationToken, transferCancellation }
            .Where(candidate => candidate.CanBeCanceled)
            .Distinct()
            .ToArray();
        using CancellationTokenSource? linkedCancellation = transferCancellationTokens.Length > 1
            ? CancellationTokenSource.CreateLinkedTokenSource(transferCancellationTokens)
            : null;
        CancellationToken token = linkedCancellation?.Token ?? operationToken;
        IReadOnlySet<int> priorCompleted = _transferQueue.GetCompletedActionIndexes(transferTaskId);
        IReadOnlySet<int> priorSkipped = _transferQueue.GetExplicitlySkippedActionIndexes(transferTaskId);
        var checkpoints = _transferQueue.GetMoveFinalizationEvidence(transferTaskId);
        int successCount = priorCompleted.Count;
        int skipCount = actions.Select((action, index) => action.Skip || priorSkipped.Contains(index)).Count(skip => skip);
        int failCount = 0;
        string? focusTarget = null;
        bool userAborted = false;
        bool stopAfterUncertainFailure = false;
        bool transferMutationObserved = false;
        string? clipboardClearWarning = null;
        string? clipboardClearFailureDetail = null;
        var successfulActionIndexes = new HashSet<int>(priorCompleted);
        var successfulMoveSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var successfulMoveDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var skipRemainingFailureCategories = new HashSet<FileOperationTransferFailureCategory>();
        var transferUndoItems = new List<FileOperationUndoRedoItem>();
        var transferUndoWarnings = new List<TransferUndoRedoWarning>();
        var finalizationWarnings = new List<TransferUndoRedoWarning>();
        IFileOperationUiPort backgroundTransferUi = CreateTransferQueueUiDispatchProxy(ui);
        TransferDirectoryManifestPrefetcher? manifestPrefetcher = null;
        try
        {
            ui.ObserveTransferOperationStarted(isMove ? "貼り付け(移動)" : "貼り付け(コピー)", actions.Count);
            for (int index = 0; index < actions.Count; index++)
            {
                if (actions[index].Skip)
                {
                    _transferQueue.ReportActionSkipped(
                        transferTaskId,
                        transferAttempt,
                        index,
                        "貼り付け計画で対象外となりました。");
                }
            }
            PublishTransferQueueChanged(ui, force: true);
            IReadOnlyList<TransferDirectoryManifestWorkItem> manifestWorkItems = BuildTransferDirectoryManifestWorkItems(
                actions,
                isMove,
                clipboard.Paths.ToHashSet(StringComparer.OrdinalIgnoreCase),
                linkPreparation: null,
                completedActionIndexes: priorCompleted,
                explicitlySkippedActionIndexes: priorSkipped,
                finalizedMoveActionIndexes: checkpoints.Keys.ToHashSet());
            manifestPrefetcher = new TransferDirectoryManifestPrefetcher(
                manifestWorkItems,
                (path, cancellationToken) => TransferExecutionPort.CaptureFileManifest(path, isDirectory: true, cancellationToken),
                (actionIndex, path, manifest) =>
                {
                    _transferQueue.ReportActionFileManifest(
                        transferTaskId,
                        transferAttempt,
                        actionIndex,
                        TransferExecutionPort.ToAbsoluteFileSizes(path, isDirectory: true, manifest));
                    PublishTransferQueueChanged(backgroundTransferUi);
                },
                token);

            for (int index = 0; index < actions.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                if (priorCompleted.Contains(index) || priorSkipped.Contains(index))
                {
                    continue;
                }
                PlannedFileOperation action = actions[index];
                if (action.Skip)
                {
                    _transferQueue.ReportActionSkipped(
                        transferTaskId,
                        transferAttempt,
                        index,
                        "貼り付け計画で対象外となりました。");
                    ui.ObserveTransferProgress(new FileOperationProgress(index + 1, actions.Count, Path.GetFileName(action.DestinationPath)));
                    _transferQueue.ReportProgress(transferTaskId, index + 1, action.SourcePath, transferAttempt);
                    PublishTransferQueueChanged(ui);
                    continue;
                }

                if (action.IsDirectoryMergeRoot)
                {
                    successfulActionIndexes.Add(index);
                    successCount++;
                    _transferQueue.ReportActionCompleted(transferTaskId, transferAttempt, index);
                    focusTarget ??= Path.GetFileName(action.DestinationPath);
                    ui.ObserveTransferProgress(new FileOperationProgress(index + 1, actions.Count, Path.GetFileName(action.DestinationPath)));
                    _transferQueue.ReportProgress(transferTaskId, index + 1, action.SourcePath, transferAttempt);
                    PublishTransferQueueChanged(ui);
                    continue;
                }

                int retryCount = 0;
                TransferMoveCheckpoint? moveCheckpoint = checkpoints.TryGetValue(index, out TransferMoveFinalizationEvidence? recorded)
                    ? recorded.Checkpoint
                    : null;
                TransferExecutionOutcome? executionOutcome = null;
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        if (moveCheckpoint is null && !TransferActionSnapshotsStillMatch(action))
                        {
                            throw new TransferPlanChangedException(
                                $"計画後に移動元または移動先が変化しました。再確認してください: {action.SourcePath} → {action.DestinationPath}");
                        }

                        bool touchesDirectoryMerge = actions.Any(mergeRoot => mergeRoot.IsDirectoryMergeRoot
                            && !mergeRoot.Skip
                            && FileOperationService.IsSameOrDescendantPath(mergeRoot.DestinationPath, action.DestinationPath));
                        if (action.IsDirectory && touchesDirectoryMerge)
                        {
                            EnsurePlannedDestinationUnchanged(action);
                            FileOperationService.CreateDirectoryForUserMutation(action.DestinationPath);
                            _transferQueue.ReportActionFileManifest(
                                transferTaskId,
                                transferAttempt,
                                index,
                                new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase));
                            PublishTransferQueueChanged(backgroundTransferUi);
                        }
                        else
                        {
                            IReadOnlyDictionary<string, long>? sourceFileManifest = await manifestPrefetcher!.GetManifestAsync(
                                index,
                                action.SourcePath,
                                action.SourceSnapshot,
                                token).ConfigureAwait(true);
                            executionOutcome = await Task.Run(() => _transferExecutionPort.ExecuteAsync(
                                new TransferExecutionRequest(
                                    action.SourcePath,
                                    action.DestinationPath,
                                    IsMove: isMove,
                                    IsDirectory: action.IsDirectory,
                                    Overwrite: action.Overwrite,
                                    ActionIndex: index,
                                    ExpectedDestinationSnapshot: action.DestinationSnapshot,
                                    ResumeCheckpoint: moveCheckpoint,
                                    SourceFileManifest: sourceFileManifest),
                                currentPath =>
                                {
                                    string current = currentPath ?? action.SourcePath;
                                    _transferQueue.ReportProgress(transferTaskId, index, current, transferAttempt);
                                    backgroundTransferUi.ObserveTransferProgress(new FileOperationProgress(index, actions.Count, Path.GetFileName(current)));
                                    PublishTransferQueueChanged(backgroundTransferUi);
                                },
                                message =>
                                {
                                    _transferQueue.AppendLog(transferTaskId, message, transferAttempt);
                                    PublishTransferQueueChanged(backgroundTransferUi);
                                },
                                reportFileManifest: (actionIndex, manifest) =>
                                {
                                    _transferQueue.ReportActionFileManifest(transferTaskId, transferAttempt, actionIndex, manifest);
                                    PublishTransferQueueChanged(backgroundTransferUi);
                                },
                                reportFileBytes: (path, transferred, total) =>
                                {
                                    _transferQueue.ReportFileBytes(transferTaskId, transferAttempt, index, path, transferred, total);
                                    PublishTransferQueueChanged(backgroundTransferUi);
                                },
                                reportFilePercent: progress =>
                                {
                                    _transferQueue.ReportFilePercent(transferTaskId, transferAttempt, index, progress.SourcePath, progress.Percent);
                                    PublishTransferQueueChanged(backgroundTransferUi);
                                },
                                reportPhase: phase =>
                                {
                                    _transferQueue.SetProgressPhase(transferTaskId, transferAttempt, phase, action.SourcePath);
                                    PublishTransferQueueChanged(backgroundTransferUi);
                                },
                                reportMoveCheckpoint: checkpoint =>
                                {
                                    bool accepted = _transferQueue.ReportMoveCheckpoint(transferTaskId, index, transferAttempt, checkpoint);
                                    if (!accepted)
                                    {
                                        if (isMove)
                                        {
                                            throw new InvalidOperationException("移動先確定checkpointを現在の貼り付けtask／attemptへ保存できませんでした。");
                                        }
                                        return;
                                    }
                                    moveCheckpoint = checkpoint;
                                },
                                token), token).ConfigureAwait(true);
                        }

                        successCount++;
                        successfulActionIndexes.Add(index);
                        _transferQueue.ReportActionCompleted(transferTaskId, transferAttempt, index);
                        if (executionOutcome is { Items: not null } completedOutcome)
                        {
                            transferMutationObserved |= HasTransferMutation(completedOutcome);
                            AppendTransferExecutionUndoItems(
                                transferUndoItems,
                                transferUndoWarnings,
                                completedOutcome,
                                isMove,
                                includeDestinationCommittedAsCopy: false,
                                token);
                        }
                        else
                        {
                            bool destinationExisted = action.DestinationSnapshot?.Exists == true;
                            bool wasOverwritten = action.Overwrite && destinationExisted;
                            TryAppendTransferUndoItem(
                                transferUndoItems,
                                transferUndoWarnings,
                                isMove ? FileOperationUndoRedoOperation.TransferMove : FileOperationUndoRedoOperation.TransferCopy,
                                action.SourcePath,
                                action.DestinationPath,
                                action.IsDirectory,
                                createdDirectory: action.IsDirectory && touchesDirectoryMerge && !destinationExisted,
                                wasOverwritten: wasOverwritten,
                                cancellationToken: token,
                                knownDestinationEvidence: executionOutcome?.DestinationEvidence,
                                knownSourceEvidence: executionOutcome?.SourceEvidence,
                                destinationEvidenceCaptureAttempted: executionOutcome?.DestinationEvidenceCaptureAttempted == true,
                                destinationEvidenceCaptureError: executionOutcome?.DestinationEvidenceCaptureError,
                                sourceEvidenceCaptureAttempted: executionOutcome?.SourceEvidenceCaptureAttempted == true,
                                sourceEvidenceCaptureError: executionOutcome?.SourceEvidenceCaptureError);
                        }

                        focusTarget ??= Path.GetFileName(action.DestinationPath);
                        if (isMove)
                        {
                            successfulMoveSources.Add(Path.GetFullPath(action.SourcePath));
                            if (action.IsDirectory && !touchesDirectoryMerge)
                            {
                                successfulMoveDirectories.Add(Path.GetFullPath(action.SourcePath));
                            }
                        }
                        ui.ObserveTransferProgress(new FileOperationProgress(index + 1, actions.Count, Path.GetFileName(action.DestinationPath)));
                        _transferQueue.ReportProgress(transferTaskId, index + 1, action.SourcePath, transferAttempt);
                        PublishTransferQueueChanged(ui);
                        break;
                    }
                    catch (TransferExecutionCanceledException canceledTransfer)
                    {
                        executionOutcome = canceledTransfer.Outcome;
                        transferMutationObserved |= HasTransferMutation(canceledTransfer.Outcome);
                        AppendTransferExecutionUndoItems(
                            transferUndoItems,
                            transferUndoWarnings,
                            canceledTransfer.Outcome,
                            isMove,
                            includeDestinationCommittedAsCopy: false,
                            CancellationToken.None);
                        throw;
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        if (ex is TransferExecutionPartialException partialTransfer)
                        {
                            executionOutcome = partialTransfer.Outcome;
                            transferMutationObserved |= HasTransferMutation(partialTransfer.Outcome);
                        }

                        bool hasPendingSourceDeletion = HasPendingSourceDeletionCheckpoint(moveCheckpoint)
                            || HasPendingSourceDeletionOutcome(executionOutcome)
                            || HasKnownMoveFinalizationFailure(ex);
                        FileOperationTransferFailureCategory category = ClassifyTransferFailure(
                            ex,
                            isMove,
                            action.IsDirectory,
                            hasPreparedLinks: false,
                            action.SourcePath,
                            action.DestinationPath,
                            action.SourceSnapshot,
                            action.DestinationSnapshot,
                            hasPendingSourceDeletion);
                        bool hasResumableMoveCheckpoint = HasResumableTransferCheckpoint(moveCheckpoint)
                            || HasResumableTransferCheckpoint(executionOutcome)
                            || hasPendingSourceDeletion;
                        bool canResumePendingSourceDeletion = CanResumePendingSourceDeletion(moveCheckpoint)
                            || CanResumePendingSourceDeletion(executionOutcome);
                        TransferFailureDecisionOptions failureOptions = GetTransferFailureDecisionOptions(
                            category,
                            hasPendingSourceDeletion,
                            canResumePendingSourceDeletion,
                            hasResumableMoveCheckpoint,
                            category == FileOperationTransferFailureCategory.PlanChanged
                                || hasResumableMoveCheckpoint
                                || TransferActionSnapshotsStillMatch(action));
                        TransferFailureDetails failureDetails = BuildTransferFailureDetails(
                            isMove ? TransferFailureOperation.PasteMove : TransferFailureOperation.PasteCopy,
                            action.SourcePath,
                            action.DestinationPath,
                            ex,
                            executionOutcome,
                            moveCheckpoint);
                        string failureDetail = failureDetails.InternalDetail;
                        string failurePresentationDetail = failureDetails.PresentationDetail;
                        if (skipRemainingFailureCategories.Contains(category)
                            && category == FileOperationTransferFailureCategory.ItemLocal)
                        {
                            if (GetObservedTransferOutcome(executionOutcome, moveCheckpoint) is { } partialOutcome)
                            {
                                AppendTransferExecutionUndoItems(
                                    transferUndoItems,
                                    transferUndoWarnings,
                                    partialOutcome,
                                    isMove,
                                    includeDestinationCommittedAsCopy: true,
                                    CancellationToken.None);
                            }
                            skipCount++;
                            _transferQueue.ReportActionSkipped(transferTaskId, transferAttempt, index, failureDetail);
                    ui.ShowStatus(UiText.Format(
                        "application.file_operation.status.same_category_transfer_items_skipped",
                        action.SourcePath));
                            break;
                        }

                        FileOperationTransferFailurePrompt prompt = new(
                            operationId,
                            TaskId: null,
                            Attempt: retryCount + 1,
                            ActionIndex: index,
                            OperationName: GetTransferFailureOperationDisplayName(isMove
                                ? TransferFailureOperation.PasteMove
                                : TransferFailureOperation.PasteCopy),
                            SourcePath: action.SourcePath,
                            DestinationPath: action.DestinationPath,
                            Detail: failurePresentationDetail,
                            Category: category,
                            CanRetry: failureOptions.CanRetry,
                            CanSkip: failureOptions.CanSkip,
                            CanSkipSameCategory: failureOptions.CanSkipSameCategory);
                        FileOperationTransferFailureResolution resolution = await ui.ResolveTransferFailureAsync(prompt, token).ConfigureAwait(true);
                        token.ThrowIfCancellationRequested();
                        if (resolution.Action == FileOperationTransferFailureAction.Retry && failureOptions.CanRetry)
                        {
                            if (category == FileOperationTransferFailureCategory.PlanChanged)
                            {
                                if (!TryReplanChangedPasteAction(action, isMove, ui, ref pasteCollisionApplyToAll, out PlannedFileOperation replanned))
                                {
                                    failCount++;
                                    break;
                                }
                                if (!_transferQueue.TryReplanAction(
                                        transferTaskId,
                                        transferAttempt,
                                        index,
                                        ToTransferPlanAction(replanned, replanned.SourceSnapshot),
                                        out bool checkpointDiscarded))
                                {
                                    failCount++;
                                    stopAfterUncertainFailure = true;
                                    ui.ShowStatus(UiText.Get("application.file_operation.status.replan_checkpoint_mismatch_stopped"));
                                    break;
                                }
                                if (checkpointDiscarded)
                                {
                                    moveCheckpoint = null;
                                }
                                manifestPrefetcher!.Invalidate(index);
                                PublishTransferQueueChanged(backgroundTransferUi);
                                action = replanned;
                                actions[index] = replanned;
                            if (action.Skip)
                            {
                                skipCount++;
                                _transferQueue.ReportActionSkipped(transferTaskId, transferAttempt, index, "再計画後に対象外となりました。");
                                break;
                            }
                            }
                            retryCount++;
                            continue;
                        }
                        if (resolution.Action == FileOperationTransferFailureAction.Skip && failureOptions.CanSkip)
                        {
                            if (GetObservedTransferOutcome(executionOutcome, moveCheckpoint) is { } partialOutcome)
                            {
                                AppendTransferExecutionUndoItems(
                                    transferUndoItems,
                                    transferUndoWarnings,
                                    partialOutcome,
                                    isMove,
                                    includeDestinationCommittedAsCopy: true,
                                    CancellationToken.None);
                            }
                            skipCount++;
                            _transferQueue.ReportActionSkipped(transferTaskId, transferAttempt, index, failureDetail);
                            if (resolution.SkipSameCategory && category == FileOperationTransferFailureCategory.ItemLocal)
                            {
                                skipRemainingFailureCategories.Add(category);
                            }
                            break;
                        }

                        failCount++;
                        if (GetObservedTransferOutcome(executionOutcome, moveCheckpoint) is { } failedOutcome)
                        {
                            AppendTransferExecutionUndoItems(
                                transferUndoItems,
                                transferUndoWarnings,
                                failedOutcome,
                                isMove,
                                includeDestinationCommittedAsCopy: false,
                                CancellationToken.None);
                        }
                        userAborted = resolution.Action == FileOperationTransferFailureAction.Abort;
                        stopAfterUncertainFailure = !userAborted
                            && category is (FileOperationTransferFailureCategory.FinalizationUncertain
                                or FileOperationTransferFailureCategory.StorageUnavailable);
                        break;
                    }
                }

                if (stopAfterUncertainFailure || userAborted)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            userAborted = true;
        }
        catch (Exception ex)
        {
            failCount++;
            try
            {
                ui.ShowUnexpectedError(UiText.Format(
                    "application.file_operation.feedback.paste_mode",
                    UiText.Get("application.file_operation.command.paste"),
                    UiText.Get(isMove
                        ? "application.file_operation.command.move"
                        : "application.file_operation.command.copy")), ex);
            }
            catch
            {
                // A presentation failure must not bypass queue completion or EndOperation.
            }
        }
        finally
        {
            try
            {
                manifestPrefetcher?.Dispose();
            }
            catch (Exception ex)
            {
                transferUndoWarnings.Add(new TransferUndoRedoWarning(
                    $"進捗計測の終了処理に失敗しました: {ex.Message}",
                    UiText.Format("application.file_operation.transfer_completion.progress_cleanup_failed", ex.Message)));
            }

            try
            {
                if (isMove)
                {
                    var eligibleRoots = new List<PlannedFileOperation>();
                    foreach ((PlannedFileOperation mergeRoot, int rootIndex) in actions
                        .Select((action, index) => (action, index))
                        .Where(pair => pair.action.IsDirectoryMergeRoot && !pair.action.Skip))
                    {
                        int[] descendants = actions
                            .Select((action, index) => (action, index))
                            .Where(pair => pair.index != rootIndex
                                && FileOperationService.IsSameOrDescendantPath(mergeRoot.SourcePath, pair.action.SourcePath))
                            .Select(pair => pair.index)
                            .ToArray();
                        if ((userAborted && !token.IsCancellationRequested)
                            || !successfulActionIndexes.Contains(rootIndex)
                            || descendants.Any(index => !successfulActionIndexes.Contains(index)))
                        {
                            transferUndoWarnings.Add(new TransferUndoRedoWarning(
                                $"移動元merge directoryは未完了項目を保持するため整理しません: {mergeRoot.SourcePath}",
                                UiText.Format("application.file_operation.transfer_completion.merge_source_retained", mergeRoot.SourcePath)));
                            continue;
                        }

                        eligibleRoots.Add(mergeRoot);
                    }
                    failCount += CleanupMergeSourceDirectories(eligibleRoots, transferTaskId, transferAttempt,
                        successfulMoveDirectories, transferUndoItems, transferUndoWarnings, token);

                    successfulMoveSources.UnionWith(actions
                        .Select((action, index) => (action, index))
                        .Where(pair => pair.action.IsDirectoryMergeRoot && successfulActionIndexes.Contains(pair.index))
                        .Select(pair => Path.GetFullPath(pair.action.SourcePath)));
                    RemoveMarksAfterFileOperation(successfulMoveSources.Where(path => !ReparsePointHelper.Exists(path)));
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                userAborted = true;
            }
            catch (Exception ex)
            {
                failCount++;
                transferUndoWarnings.Add(new TransferUndoRedoWarning(
                    $"移動後の整理に失敗しました。コピー先は維持されています: {ex.Message}",
                    UiText.Format("application.file_operation.transfer_completion.post_move_cleanup_failed", ex.Message)));
            }

            bool historyUpdateFailed = false;
            try
            {
                historyUpdateFailed = FinalizeTransferHistory(
                    isMove,
                    transferUndoItems,
                    operationId,
                    isPartialCancellation: userAborted || failCount > 0 || skipCount > 0 || transferUndoItems.Count > 0 && successCount == 0,
                    mutationObserved: transferMutationObserved,
                    successCount: successCount,
                    finalizationWarnings: finalizationWarnings);
            }
            catch (Exception ex)
            {
                historyUpdateFailed = true;
                finalizationWarnings.Add(new TransferUndoRedoWarning(
                    "Undo/Redo履歴を確定できませんでした。",
                    UiText.Get("application.file_operation.transfer_completion.undo_history_commit_failed")));
                TryLogTransferFinalizationError("FileOperation paste history finalization failed.", ex);
                if (transferMutationObserved || successCount > 0)
                {
                    try
                    {
                        _undoRedo.InvalidateRedoForTransferMutation();
                    }
                    catch (Exception redoException)
                    {
                        TryLogTransferFinalizationError("FileOperation paste Redo invalidation failed.", redoException);
                    }
                }
            }

            foreach (TransferUndoRedoWarning warning in transferUndoWarnings.DistinctBy(item => item.ResultMessage, StringComparer.Ordinal))
            {
                try
                {
                    ui.ShowStatus(warning.PresentationMessage);
                }
                catch
                {
                    // Keep processing the transfer's terminal and busy-state cleanup.
                }
            }

            bool allActionsSucceeded = !userAborted
                && failCount == 0
                && skipCount == 0
                && successCount == actions.Count;
            if (isMove && allActionsSucceeded)
            {
                try
                {
                    if (ui.ClearClipboardFileTransferIfMatches(clipboard))
                    {
                        ui.ShowStatus(UiText.Get("application.file_operation.status.paste_completed_cut_clipboard_cleared"));
                    }
                }
                catch (Exception ex)
                {
                    clipboardClearWarning = $"貼り付けは完了しましたが、切り取りclipboardを解除できませんでした: {ex.Message}";
                    clipboardClearFailureDetail = ex.Message;
                    try
                    {
                        LogService.Error("Cut paste clipboard cleanup failed after the file transfer completed.", ex);
                    }
                    catch
                    {
                    }
                    try
                    {
                        ui.ShowStatus(UiText.Format(
                            "application.file_operation.status.paste_cut_clipboard_clear_failed",
                            ex.Message), StatusKind.Normal);
                    }
                    catch
                    {
                        // Clipboard cleanup reporting must not bypass queue completion or busy-state reset.
                    }
                }
            }

            FileOpExitStatus status = userAborted
                ? FileOpExitStatus.Canceled
                : FileOperationPresentationHelper.NormalizeExitStatus(
                    failCount > 0 ? FileOpExitStatus.Error : FileOpExitStatus.Success,
                    successCount,
                    actions.Count,
                    skipCount,
                    failCount);
            bool selectCreated = _settings.Value.FileOperations?.SelectCreatedItemAfterCreate ?? true;
            if (!isMove && !selectCreated)
            {
                focusTarget = null;
            }
            string completionMessage = status switch
            {
                FileOpExitStatus.Success => "貼り付け完了",
                FileOpExitStatus.PartialSuccess => "貼り付けは一部完了しました",
                FileOpExitStatus.Canceled => "貼り付けを中断しました",
                FileOpExitStatus.Skipped => "貼り付け対象をすべてスキップしました",
                _ => "貼り付けに失敗しました"
            };
            if (!string.IsNullOrWhiteSpace(clipboardClearWarning))
            {
                completionMessage = $"{completionMessage}。{clipboardClearWarning}";
            }
            FileOperationResult pasteResult = new(
                "Paste",
                status,
                successCount,
                actions.Count,
                focusTarget,
                destinationDirectory,
                shouldClearMarks: false,
                skipCount: skipCount,
                failCount: failCount,
                customMessage: clipboardClearWarning is null ? null : completionMessage,
                presentationCustomMessage: clipboardClearWarning is null
                    ? null
                    : UiText.Format(
                        "application.file_operation.status.paste_cut_clipboard_clear_failed",
                        clipboardClearFailureDetail));
            completionMessage = BuildTransferCompletionMessage(
                pasteResult,
                transferUndoItems,
                operationId,
                historyUpdateFailed,
                transferUndoWarnings,
                finalizationWarnings);
            string completionPresentationMessage = BuildTransferCompletionPresentationMessage(
                pasteResult,
                transferUndoItems,
                operationId,
                historyUpdateFailed,
                transferUndoWarnings,
                finalizationWarnings);
            pasteResult = WithTransferCompletionMessage(pasteResult, completionMessage, completionPresentationMessage);
            StatusKind pasteStatusKind = clipboardClearWarning is not null
                ? StatusKind.Normal
                : status switch
                {
                    FileOpExitStatus.Success => StatusKind.Result,
                    FileOpExitStatus.Canceled or FileOpExitStatus.Skipped => StatusKind.Normal,
                    FileOpExitStatus.PartialSuccess when failCount == 0 => StatusKind.Normal,
                    _ => StatusKind.Error
                };
            try
            {
                _transferQueue.RecordCancellationWorkerStopped(transferTaskId, transferAttempt, verificationCompleted: true);
                _transferQueue.Complete(transferTaskId, pasteResult, completionMessage, completionPresentationMessage);
            }
            catch (Exception ex)
            {
                try { ui.ShowUnexpectedError(UiText.Get("application.file_operation.error.operation.paste_state_commit"), ex); }
                catch { }
            }
            finally
            {
                try
                {
                    PublishTransferQueueChanged(ui, force: true);
                }
                catch (Exception ex)
                {
                    try { ui.ShowUnexpectedError(UiText.Get("application.file_operation.error.operation.paste_state_presentation_refresh"), ex); }
                    catch { }
                }
                finally
                {
                    try
                    {
                        ApplyOperationResult(pasteResult, ui, pasteStatusKind);
                    }
                    catch (Exception ex)
                    {
                        try { ui.ShowUnexpectedError(UiText.Get("application.file_operation.error.operation.post_paste_view_refresh"), ex); }
                        catch { }
                    }
                    finally
                    {
                        try
                        {
                            EndOperation(ui, completionMessage, transferQueueOperation: true);
                        }
                        catch
                        {
                            // EndOperation resets FileOperationState in its own finally.
                        }
                    }
                }
            }
        }
        }
        finally
        {
            if (immediateTrackingStarted)
            {
                CompleteImmediateTransferCompletion(transferTaskId);
            }
        }
    }

    private bool TryReplanChangedPasteAction(
        PlannedFileOperation action,
        bool isMove,
        IFileOperationUiPort ui,
        ref CopyCollisionDecision? pasteCollisionApplyToAll,
        out PlannedFileOperation replanned)
    {
        replanned = action;
        if (!ReparsePointHelper.Exists(action.SourcePath))
        {
                ui.ShowStatus(UiText.Format(
                    "application.file_operation.status.transfer_source_missing_continue",
                    action.SourcePath));
            return false;
        }

        string destinationPath = action.DestinationPath;
        if (!TryPlanActionPaste(
                action.SourcePath,
                ref destinationPath,
                isMove,
                ui,
                ref pasteCollisionApplyToAll,
                out replanned,
                allowDirectoryMerge: false))
        {
            return false;
        }

        replanned = replanned with
        {
            SourceSnapshot = TransferPathSnapshot.Capture(replanned.SourcePath),
            DestinationSnapshot = TransferPathSnapshot.Capture(replanned.DestinationPath)
        };
        return true;
    }

    private async Task ExecuteUndoRedoAsync(bool undo, IFileOperationUiPort ui)
    {
        bool available = undo
            ? _undoRedo.TryPeekUndo(out FileOperationUndoRedoBatch batch)
            : _undoRedo.TryPeekRedo(out batch);
        if (!available || batch.Items.Count == 0)
        {
            ui.ShowStatus(UiText.Get(undo
                ? "application.file_operation.status.undo_unavailable"
                : "application.file_operation.status.redo_unavailable"), StatusKind.Normal);
            return;
        }

        bool isManagedTrashUndoRedo = batch.Operation == FileOperationUndoRedoOperation.DeleteToMidFdTrash;
        bool isTransferUndoRedo = batch.Operation is FileOperationUndoRedoOperation.TransferCopy or FileOperationUndoRedoOperation.TransferMove;
        bool[] transferUndoStateBefore = batch.Operation is FileOperationUndoRedoOperation.TransferCopy or FileOperationUndoRedoOperation.TransferMove
            ? batch.Items.Select(item => item.TransferIsUndone).ToArray()
            : Array.Empty<bool>();
        bool[] transferSkipStateBefore = isTransferUndoRedo
            ? batch.Items.Select(item => item.TransferUndoSkipped).ToArray()
            : Array.Empty<bool>();
        DateTimeOffset transferStartedAt = DateTimeOffset.UtcNow;
        var transferAttemptLog = new TransferUndoRedoAttemptLog();
        int transferOverwrittenCount = isTransferUndoRedo
            ? batch.Items.Count(item => item.TransferWasOverwritten)
            : 0;
        int transferUnavailableCount = isTransferUndoRedo
            ? batch.Items.Count(item => !item.TransferWasOverwritten && item.TransferUndoUnavailable)
            : 0;
        int transferSkippedBeforeCount = isTransferUndoRedo
            ? batch.Items.Count(item => item.TransferUndoSkipped)
            : 0;
        int transferExcludedCount = transferOverwrittenCount + transferUnavailableCount + transferSkippedBeforeCount;
        int transferAlreadySatisfiedCount = isTransferUndoRedo
            ? batch.Items.Count(item => !item.TransferWasOverwritten
                && !item.TransferUndoUnavailable
                && !item.TransferUndoSkipped
                && item.TransferIsUndone == undo)
            : 0;
        int transferRequestedCount = isTransferUndoRedo
            ? Math.Max(0, batch.Items.Count - transferExcludedCount - transferAlreadySatisfiedCount)
            : 0;
        string? operationResultMessage = null;
        string? operationResultPresentationMessage = null;
        if (isTransferUndoRedo
            && transferRequestedCount == 0
            && transferExcludedCount > 0
            && transferAlreadySatisfiedCount == 0)
        {
            bool hasPendingMoveCheckpoint = _transferUndoRedoCheckpoints.Keys
                .Any(checkpoint => checkpoint.OperationId == batch.OperationId);
            string detail;
            string presentationDetail;
            if (_undoRedo.TryDiscardTopPermanentlyUnavailableTransferBatch(
                    undo,
                    batch.OperationId,
                    hasPendingMoveCheckpoint,
                    out _,
                    out _))
            {
                bool hasEarlierOperation = undo
                    ? _undoRedo.TryPeekUndo(out _)
                    : _undoRedo.TryPeekRedo(out _);
                detail = hasEarlierOperation
                    ? $"実行できない転送履歴を除外しました。次の{(undo ? "Undo" : "Redo")}は以前の操作です。"
                    : $"実行できない転送履歴を除外しました。他に{(undo ? "元に戻せる" : "やり直せる")}操作はありません。";
                presentationDetail = hasEarlierOperation
                    ? UiText.Format(
                        "application.file_operation.undo_redo.detail.excluded_previous_next",
                        UiText.Get(undo
                            ? "application.file_operation.undo_redo.verb.undo"
                            : "application.file_operation.undo_redo.verb.redo"))
                    : UiText.Get(undo
                        ? "application.file_operation.undo_redo.detail.excluded_no_undoable"
                        : "application.file_operation.undo_redo.detail.excluded_no_redoable");
            }
            else if (hasPendingMoveCheckpoint)
            {
                detail = "移動先の確定前に止まった項目があるため、この履歴を保持しました。";
                presentationDetail = UiText.Get("application.file_operation.undo_redo.detail.pending_move_checkpoint");
            }
            else
            {
                detail = "転送結果を確認できないため、この履歴を保持しました。";
                presentationDetail = UiText.Get("application.file_operation.undo_redo.detail.transfer_result_unverified");
            }

            operationResultMessage = FormatTransferUndoRedoResult(
                0,
                0,
                transferOverwrittenCount,
                transferUnavailableCount,
                transferAlreadySatisfiedCount,
                detail,
                transferSkippedBeforeCount,
                failedCount: 0,
                unattemptedCount: 0,
                canceled: false,
                undo: undo,
                operation: batch.Operation);
            operationResultPresentationMessage = FormatTransferUndoRedoPresentation(
                0,
                0,
                transferOverwrittenCount,
                transferUnavailableCount,
                transferAlreadySatisfiedCount,
                detail,
                transferSkippedBeforeCount,
                failedCount: 0,
                unattemptedCount: 0,
                canceled: false,
                undo: undo,
                operation: batch.Operation,
                presentationDetail: presentationDetail);
            ui.ShowStatus(operationResultPresentationMessage!, StatusKind.Normal);
            transferAttemptLog.Lines.Add(detail);
            RecordTransferUndoRedoHistory(
                batch,
                undo,
                transferStartedAt,
                transferRequestedCount,
                appliedCount: 0,
                skippedCount: transferSkippedBeforeCount,
                failedCount: 0,
                unattemptedCount: 0,
                canceled: false,
                operationResultMessage,
                transferAttemptLog,
                _undoRedo.ContainsOperation(batch.OperationId)
                    ? TransferQueueTaskStatus.Failed
                    : TransferQueueTaskStatus.Skipped,
                ui);
            return;
        }

        string operationName = isTransferUndoRedo
            ? BuildTransferUndoRedoOperationName(batch, undo, transferRequestedCount)
            : undo ? "元に戻す" : "やり直し";
        CancellationToken token = BeginOperation(operationName, canCancel: !isManagedTrashUndoRedo);
        ui.BeginOperation(operationName, isTransferUndoRedo ? transferRequestedCount : batch.Items.Count);
        bool completed = false;
        try
        {
            IFileOperationUiPort backgroundUndoRedoUi = CreateTransferQueueUiDispatchProxy(ui);
            (bool success, string? focusTarget, string? error, string? presentationError) = await Task.Run(
                async () => await TryApplyUndoRedoBatch(batch, undo, token, backgroundUndoRedoUi, transferAttemptLog).ConfigureAwait(false),
                token).ConfigureAwait(true);
            if (!success)
            {
                int appliedCount = 0;
                int skippedCount = transferAttemptLog.SkippedItemIndexes.Count;
                int failedCount = transferAttemptLog.FailedItemIndexes.Count;
                int unattemptedCount = Math.Max(0, transferRequestedCount - skippedCount - failedCount);
                if (transferUndoStateBefore.Length == batch.Items.Count)
                {
                    appliedCount = batch.Items
                        .Select((item, index) => item.TransferIsUndone != transferUndoStateBefore[index])
                        .Count(changed => changed);
                    unattemptedCount = Math.Max(0, transferRequestedCount - appliedCount - skippedCount - failedCount);
                    if (appliedCount > 0)
                    {
                        string partialResultMessage = FormatTransferUndoRedoResult(
                            appliedCount,
                            transferRequestedCount,
                            transferOverwrittenCount,
                            transferUnavailableCount,
                            transferAlreadySatisfiedCount,
                            error,
                            skippedCount,
                            failedCount,
                            unattemptedCount,
                            canceled: false,
                            undo: undo,
                            operation: batch.Operation);
                        string partialPresentationMessage = FormatTransferUndoRedoPresentation(
                            appliedCount,
                            transferRequestedCount,
                            transferOverwrittenCount,
                            transferUnavailableCount,
                            transferAlreadySatisfiedCount,
                            presentationError ?? error,
                            skippedCount,
                            failedCount,
                            unattemptedCount,
                            canceled: false,
                            undo: undo,
                            operation: batch.Operation,
                            presentationDetail: presentationError);
                        ApplyOperationResult(new FileOperationResult(
                            undo ? "Undo" : "Redo",
                            FileOpExitStatus.PartialSuccess,
                            appliedCount,
                            transferRequestedCount,
                            focusTarget,
                            shouldClearMarks: false,
                            customMessage: partialResultMessage,
                            skipCount: transferExcludedCount + transferAttemptLog.SkippedItemIndexes.Count,
                            failCount: transferAttemptLog.FailedItemIndexes.Count,
                            presentationCustomMessage: partialPresentationMessage),
                            ui,
                            ResolveTransferUndoRedoStatusKind(
                                appliedCount,
                                skippedCount,
                                failedCount,
                                unattemptedCount,
                                canceled: false));
                    }
                }
                operationResultMessage = isTransferUndoRedo
                    ? FormatTransferUndoRedoResult(
                        appliedCount,
                        transferRequestedCount,
                        transferOverwrittenCount,
                        transferUnavailableCount,
                        transferAlreadySatisfiedCount,
                        error,
                        skippedCount,
                        failedCount,
                        unattemptedCount,
                        canceled: false,
                        undo: undo,
                        operation: batch.Operation)
                    : error ?? (undo ? "ファイル操作を元に戻せませんでした。" : "ファイル操作をやり直せませんでした。");
                operationResultPresentationMessage = isTransferUndoRedo
                    ? FormatTransferUndoRedoPresentation(
                        appliedCount,
                        transferRequestedCount,
                        transferOverwrittenCount,
                        transferUnavailableCount,
                        transferAlreadySatisfiedCount,
                        presentationError ?? error,
                        skippedCount,
                        failedCount,
                        unattemptedCount,
                        canceled: false,
                        undo: undo,
                        operation: batch.Operation,
                        presentationDetail: presentationError)
                    : error ?? UiText.Format(
                        "application.file_operation.result.failed",
                        UiText.Get(undo
                            ? "application.file_operation.command.undo"
                            : "application.file_operation.command.redo"),
                        string.Empty).Trim();
                ui.ShowStatus(
                    operationResultPresentationMessage,
                    isTransferUndoRedo
                        ? ResolveTransferUndoRedoStatusKind(appliedCount, skippedCount, failedCount, unattemptedCount, canceled: false)
                        : StatusKind.Error);
                if (isTransferUndoRedo)
                {
                    RecordTransferUndoRedoHistory(
                        batch,
                        undo,
                        transferStartedAt,
                        transferRequestedCount,
                        appliedCount,
                        skippedCount,
                        failedCount,
                        unattemptedCount,
                        canceled: false,
                        operationResultMessage,
                        transferAttemptLog,
                        ResolveTransferUndoRedoHistoryStatus(
                            appliedCount,
                            skippedCount,
                            failedCount,
                            unattemptedCount,
                            transferExcludedCount,
                            canceled: false),
                        ui);
                }
                return;
            }

            if (undo) _undoRedo.CommitUndo(); else _undoRedo.CommitRedo();
            completed = true;
            if (isTransferUndoRedo)
            {
                int appliedCount = batch.Items
                    .Select((item, index) => item.TransferIsUndone != transferUndoStateBefore[index])
                    .Count(changed => changed);
                int failedCount = transferAttemptLog.FailedItemIndexes.Count;
                int unattemptedCount = Math.Max(0, transferRequestedCount - appliedCount
                    - transferAttemptLog.SkippedItemIndexes.Count - failedCount);
                operationResultMessage = FormatTransferUndoRedoResult(
                    appliedCount,
                    transferRequestedCount,
                    transferOverwrittenCount,
                    transferUnavailableCount,
                    transferAlreadySatisfiedCount,
                    error,
                    transferAttemptLog.SkippedItemIndexes.Count,
                    failedCount,
                    unattemptedCount,
                    canceled: false,
                    undo: undo,
                    operation: batch.Operation);
                operationResultPresentationMessage = FormatTransferUndoRedoPresentation(
                    appliedCount,
                    transferRequestedCount,
                    transferOverwrittenCount,
                    transferUnavailableCount,
                    transferAlreadySatisfiedCount,
                    error,
                    transferAttemptLog.SkippedItemIndexes.Count,
                    failedCount,
                    unattemptedCount,
                    canceled: false,
                    undo: undo,
                    operation: batch.Operation);
                ApplyOperationResult(new FileOperationResult(
                    undo ? "Undo" : "Redo",
                    transferExcludedCount > 0 || transferAttemptLog.SkippedItemIndexes.Count > 0
                        ? FileOpExitStatus.PartialSuccess
                        : FileOpExitStatus.Success,
                    appliedCount,
                    transferRequestedCount,
                    focusTarget ?? batch.Items.FirstOrDefault()?.BeforeName,
                    shouldClearMarks: false,
                    customMessage: operationResultMessage,
                    skipCount: transferExcludedCount + transferAttemptLog.SkippedItemIndexes.Count,
                    presentationCustomMessage: operationResultPresentationMessage),
                    ui,
                    ResolveTransferUndoRedoStatusKind(
                        appliedCount,
                        transferAttemptLog.SkippedItemIndexes.Count,
                        failedCount,
                        unattemptedCount,
                        canceled: false));
                ui.ShowStatus(
                    operationResultPresentationMessage,
                    ResolveTransferUndoRedoStatusKind(
                        appliedCount,
                        transferAttemptLog.SkippedItemIndexes.Count,
                        failedCount,
                        unattemptedCount,
                        canceled: false));
                RecordTransferUndoRedoHistory(
                    batch,
                    undo,
                    transferStartedAt,
                    transferRequestedCount,
                    appliedCount,
                    transferAttemptLog.SkippedItemIndexes.Count,
                    failedCount,
                    unattemptedCount,
                    canceled: false,
                    operationResultMessage,
                    transferAttemptLog,
                    ResolveTransferUndoRedoHistoryStatus(
                        appliedCount,
                        transferAttemptLog.SkippedItemIndexes.Count,
                        failedCount,
                        unattemptedCount,
                        transferExcludedCount,
                        canceled: false),
                    ui);
                return;
            }
            ApplyOperationResult(new FileOperationResult(
                undo ? "Undo" : "Redo",
                FileOpExitStatus.Success,
                batch.Items.Count,
                batch.Items.Count,
                focusTarget ?? batch.Items.FirstOrDefault()?.BeforeName), ui, StatusKind.Result);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (isTransferUndoRedo && transferUndoStateBefore.Length == batch.Items.Count)
            {
                int appliedCount = batch.Items
                    .Select((item, index) => item.TransferIsUndone != transferUndoStateBefore[index])
                    .Count(changed => changed);
                transferAttemptLog.WasCanceled = true;
                int skippedCount = transferAttemptLog.SkippedItemIndexes.Count;
                int failedCount = transferAttemptLog.FailedItemIndexes.Count;
                int unattemptedCount = Math.Max(0, transferRequestedCount - appliedCount - skippedCount - failedCount);
                string message = FormatTransferUndoRedoResult(
                    appliedCount,
                    transferRequestedCount,
                    transferOverwrittenCount,
                    transferUnavailableCount,
                    transferAlreadySatisfiedCount,
                    "中断しました。成立済み項目は反映済みで、未成立の履歴は同じ位置に残しています。",
                    skippedCount,
                    failedCount,
                    unattemptedCount,
                    canceled: true,
                    undo: undo,
                    operation: batch.Operation);
                string presentationMessage = FormatTransferUndoRedoPresentation(
                    appliedCount,
                    transferRequestedCount,
                    transferOverwrittenCount,
                    transferUnavailableCount,
                    transferAlreadySatisfiedCount,
                    "中断しました。成立済み項目は反映済みで、未成立の履歴は同じ位置に残しています。",
                    skippedCount,
                    failedCount,
                    unattemptedCount,
                    canceled: true,
                    undo: undo,
                    operation: batch.Operation,
                    presentationDetail: UiText.Get("application.file_operation.undo_redo.detail.canceled_partial_retained"));
                operationResultMessage = message;
                if (appliedCount > 0)
                {
                    ApplyOperationResult(new FileOperationResult(
                        undo ? "Undo" : "Redo",
                        FileOpExitStatus.PartialSuccess,
                        appliedCount,
                        transferRequestedCount,
                        null,
                        shouldClearMarks: false,
                        customMessage: message,
                        skipCount: transferExcludedCount + skippedCount,
                        failCount: failedCount,
                        presentationCustomMessage: presentationMessage), ui, StatusKind.Normal);
                    ui.ShowStatus(presentationMessage, StatusKind.Normal);
                }
                else
                {
                    ui.ShowStatus(presentationMessage, StatusKind.Normal);
                }
                operationResultMessage = message;
                RecordTransferUndoRedoHistory(
                    batch,
                    undo,
                    transferStartedAt,
                    transferRequestedCount,
                    appliedCount,
                    skippedCount,
                    failedCount,
                    unattemptedCount,
                    canceled: true,
                    message,
                    transferAttemptLog,
                    ResolveTransferUndoRedoHistoryStatus(
                        appliedCount,
                        skippedCount,
                        failedCount,
                        unattemptedCount,
                        transferExcludedCount,
                        canceled: true),
                    ui);
            }
            else
            {
                ui.ShowStatus(UiText.Get(undo
                    ? "application.file_operation.status.undo_canceled"
                    : "application.file_operation.status.redo_canceled"), StatusKind.Normal);
            }
        }
        catch (Exception ex)
        {
            operationResultMessage = ex.Message;
            ui.ShowUnexpectedError(GetFileOperationCommandLabel(undo
                ? FileOperationCommandKind.Undo
                : FileOperationCommandKind.Redo), ex);
            ui.ShowStatus(UiText.Format(
                undo
                    ? "application.file_operation.status.undo_failed_with_details"
                    : "application.file_operation.status.redo_failed_with_details",
                ex.Message),
                StatusKind.Error);
            if (isTransferUndoRedo)
            {
                int appliedCount = transferUndoStateBefore.Select((state, index) => batch.Items[index].TransferIsUndone != state).Count(changed => changed);
                int skippedCount = transferAttemptLog.SkippedItemIndexes.Count;
                int failedCount = Math.Max(1, transferAttemptLog.FailedItemIndexes.Count);
                int unattemptedCount = Math.Max(0, transferRequestedCount - appliedCount - skippedCount - failedCount);
                RecordTransferUndoRedoHistory(
                    batch,
                    undo,
                    transferStartedAt,
                    transferRequestedCount,
                    appliedCount,
                    skippedCount,
                    failedCount,
                    unattemptedCount,
                    canceled: false,
                    operationResultMessage,
                    transferAttemptLog,
                    ResolveTransferUndoRedoHistoryStatus(
                        appliedCount,
                        skippedCount,
                        failedCount,
                        unattemptedCount,
                        transferExcludedCount,
                        canceled: false),
                    ui);
            }
        }
        finally
        {
            EndOperation(ui, operationResultMessage ?? (completed
                ? (undo ? "元に戻しました" : "やり直しました")
                : (undo ? "元に戻す処理は未完了です" : "やり直し処理は未完了です")));
        }
    }

    private static string FormatTransferUndoRedoResult(
        int appliedCount,
        int requestedCount,
        int overwrittenCount,
        int unavailableCount,
        int alreadySatisfiedCount,
        string? detail,
        int explicitlySkippedCount,
        int failedCount,
        int unattemptedCount,
        bool canceled,
        bool undo,
        FileOperationUndoRedoOperation operation)
    {
        string operationName = operation == FileOperationUndoRedoOperation.TransferMove ? "移動" : "コピー";
        string verb = undo ? "元に戻す" : "やり直す";
        string heading = canceled
            ? $"{operationName}を{verb}処理を中断しました"
            : failedCount > 0 || unattemptedCount > 0
                ? $"{operationName}を{verb}処理は一部失敗しました"
                : requestedCount == 0
                    ? $"{operationName}を{verb}対象はありませんでした"
                    : $"{operationName}を{(undo ? "元に戻しました" : "やり直しました")}";
        var parts = new List<string>
        {
            $"{heading}：成立 {appliedCount}件／対象 {requestedCount}件"
        };
        if (explicitlySkippedCount > 0)
        {
            parts.Add($"明示スキップ {explicitlySkippedCount}件");
        }
        if (failedCount > 0)
        {
            parts.Add($"失敗 {failedCount}件");
        }
        if (unattemptedCount > 0)
        {
            parts.Add($"未実行 {unattemptedCount}件");
        }
        if (overwrittenCount > 0)
        {
            parts.Add($"上書き済みのため対象外 {overwrittenCount}件");
        }
        if (unavailableCount > 0)
        {
            parts.Add($"安全な逆操作情報がないため対象外 {unavailableCount}件");
        }
        if (alreadySatisfiedCount > 0)
        {
            parts.Add($"既に反映済み {alreadySatisfiedCount}件");
        }
        if (!string.IsNullOrWhiteSpace(detail))
        {
            parts.Add(detail);
        }
        return string.Join("。", parts);
    }

    private static string FormatTransferUndoRedoPresentation(
        int appliedCount,
        int requestedCount,
        int overwrittenCount,
        int unavailableCount,
        int alreadySatisfiedCount,
        string? detail,
        int explicitlySkippedCount,
        int failedCount,
        int unattemptedCount,
        bool canceled,
        bool undo,
        FileOperationUndoRedoOperation operation,
        string? presentationDetail = null)
    {
        string operationName = UiText.Get(operation == FileOperationUndoRedoOperation.TransferMove
            ? "application.file_operation.command.move"
            : "application.file_operation.command.copy");
        string headingKey = canceled
            ? undo
                ? "application.file_operation.undo_redo.heading.canceled.undo"
                : "application.file_operation.undo_redo.heading.canceled.redo"
            : failedCount > 0 || unattemptedCount > 0
                ? undo
                    ? "application.file_operation.undo_redo.heading.partial_failure.undo"
                    : "application.file_operation.undo_redo.heading.partial_failure.redo"
                : requestedCount == 0
                    ? undo
                        ? "application.file_operation.undo_redo.heading.no_targets.undo"
                        : "application.file_operation.undo_redo.heading.no_targets.redo"
                    : undo
                        ? "application.file_operation.undo_redo.heading.completed.undo"
                        : "application.file_operation.undo_redo.heading.completed.redo";
        string heading = UiText.Format(headingKey, operationName);
        var parts = new List<string>
        {
            UiText.Format(
                "application.file_operation.undo_redo.result_summary",
                heading,
                appliedCount,
                requestedCount)
        };
        if (explicitlySkippedCount > 0)
        {
            parts.Add(UiText.Format("application.file_operation.undo_redo.count.explicitly_skipped", explicitlySkippedCount));
        }
        if (failedCount > 0)
        {
            parts.Add(UiText.Format("application.file_operation.undo_redo.count.failed", failedCount));
        }
        if (unattemptedCount > 0)
        {
            parts.Add(UiText.Format("application.file_operation.undo_redo.count.unattempted", unattemptedCount));
        }
        if (overwrittenCount > 0)
        {
            parts.Add(UiText.Format("application.file_operation.undo_redo.count.overwritten_excluded", overwrittenCount));
        }
        if (unavailableCount > 0)
        {
            parts.Add(UiText.Format("application.file_operation.undo_redo.count.unavailable_excluded", unavailableCount));
        }
        if (alreadySatisfiedCount > 0)
        {
            parts.Add(UiText.Format("application.file_operation.undo_redo.count.already_satisfied", alreadySatisfiedCount));
        }
        string? detailText = string.IsNullOrWhiteSpace(presentationDetail) ? detail : presentationDetail;
        if (!string.IsNullOrWhiteSpace(detailText))
        {
            parts.Add(detailText);
        }
        return string.Join(UiText.Get("application.file_operation.undo_redo.detail_separator"), parts);
    }

    private static TransferQueueTaskStatus ResolveTransferUndoRedoHistoryStatus(
        int appliedCount,
        int skippedCount,
        int failedCount,
        int unattemptedCount,
        int previouslyExcludedCount,
        bool canceled)
    {
        if (canceled)
        {
            return appliedCount + skippedCount > 0
                ? TransferQueueTaskStatus.Partial
                : TransferQueueTaskStatus.Canceled;
        }
        if (failedCount > 0 || unattemptedCount > 0)
        {
            return appliedCount + skippedCount > 0
                ? TransferQueueTaskStatus.Partial
                : TransferQueueTaskStatus.Failed;
        }
        if (skippedCount > 0 || previouslyExcludedCount > 0)
        {
            return appliedCount > 0 ? TransferQueueTaskStatus.Partial : TransferQueueTaskStatus.Skipped;
        }
        return TransferQueueTaskStatus.Succeeded;
    }

    private static StatusKind ResolveTransferUndoRedoStatusKind(
        int appliedCount,
        int skippedCount,
        int failedCount,
        int unattemptedCount,
        bool canceled)
    {
        if (canceled)
        {
            return StatusKind.Normal;
        }
        if (failedCount > 0 || unattemptedCount > 0)
        {
            return StatusKind.Error;
        }
        return appliedCount > 0 && skippedCount == 0
            ? StatusKind.Result
            : StatusKind.Normal;
    }

    private void RecordTransferUndoRedoHistory(
        FileOperationUndoRedoBatch batch,
        bool undo,
        DateTimeOffset startedAt,
        int requestedCount,
        int appliedCount,
        int skippedCount,
        int failedCount,
        int unattemptedCount,
        bool canceled,
        string resultMessage,
        TransferUndoRedoAttemptLog attemptLog,
        TransferQueueTaskStatus status,
        IFileOperationUiPort ui)
    {
        string operationName = $"{(undo ? "Undo" : "Redo")}（{(batch.Operation == FileOperationUndoRedoOperation.TransferMove ? "移動" : "コピー")}）";
        string summary = $"要求 {requestedCount}件／成立 {appliedCount}件／スキップ {skippedCount}件／失敗 {failedCount}件／未実行 {unattemptedCount}件／中断 {(canceled ? 1 : 0)}件";
        string detail = $"{resultMessage}。{summary}";
        DateTimeOffset completedAt = DateTimeOffset.UtcNow;
        var logLines = new List<string>
        {
            $"{completedAt.ToLocalTime():yyyy-MM-dd HH:mm:ss.fff} {operationName}: {summary}",
            $"元転送OperationId: {batch.OperationId}"
        };
        var appliedIndexes = attemptLog.AppliedItemIndexes;
        var skippedIndexes = attemptLog.SkippedItemIndexes;
        var failedIndexes = attemptLog.FailedItemIndexes;
        int logLength = logLines.Sum(line => line.Length + Environment.NewLine.Length);
        int includedItemCount = 0;
        foreach ((FileOperationUndoRedoItem item, int index) in batch.Items.Select((item, index) => (item, index)))
        {
            string itemState = appliedIndexes.Contains(index)
                ? "成立"
                : skippedIndexes.Contains(index)
                    ? $"明示スキップ: {item.TransferUndoSkipReason ?? "逆操作を適用しませんでした"}"
                    : failedIndexes.Contains(index)
                        ? "失敗（詳細は試行ログ）"
                        : item.TransferWasOverwritten
                            ? "U対象外"
                            : item.TransferUndoUnavailable
                                ? "Evidence不足で対象外"
                                : item.TransferUndoSkipped
                                    ? $"以前の明示スキップ: {item.TransferUndoSkipReason ?? "理由未記録"}"
                                    : item.TransferIsUndone == undo
                                        ? "要求時点で既に対象状態"
                                        : "未実行";
            string itemLine = $"対象 {index + 1}: {item.BeforePath} → {item.AfterPath} / {itemState}";
            if (logLength + itemLine.Length + Environment.NewLine.Length > 48 * 1024)
            {
                logLines.Add($"対象詳細は上限に達したため残り {batch.Items.Count - includedItemCount} 件を省略しました。");
                break;
            }
            logLines.Add(itemLine);
            logLength += itemLine.Length + Environment.NewLine.Length;
            includedItemCount++;
        }
        foreach (string attemptLine in attemptLog.Lines)
        {
            if (logLength + attemptLine.Length + Environment.NewLine.Length > 48 * 1024)
            {
                logLines.Add("試行ログは上限に達したため残りを省略しました。");
                break;
            }
            logLines.Add(attemptLine);
            logLength += attemptLine.Length + Environment.NewLine.Length;
        }
        string executionLog = string.Join(Environment.NewLine, logLines) + Environment.NewLine;
        _transferQueue.RecordUndoRedoResult(
            operationName,
            status,
            batch.Items.Select(item => item.BeforePath).ToArray(),
            appliedCount + skippedCount + failedCount,
            batch.Items.Count,
            startedAt,
            completedAt,
            detail,
            executionLog,
            successfulItems: appliedCount);
        PublishTransferQueueChanged(ui, force: true);
    }

    private static TransferPathSnapshot? TryCaptureUndoRedoPathSnapshot(string path)
    {
        try
        {
            return TransferPathSnapshot.Capture(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private async Task<(bool Success, string? FocusTargetName, string? ErrorMessage, string? PresentationErrorMessage)> TryApplyUndoRedoBatch(
        FileOperationUndoRedoBatch batch,
        bool undo,
        CancellationToken token,
        IFileOperationUiPort ui,
        TransferUndoRedoAttemptLog? transferAttemptLog = null)
    {
        if (batch.Items.Count == 0)
        {
            return (false, null, "Undo/Redo 履歴が空です。", "Undo/Redo 履歴が空です。");
        }

        if (batch.Operation is FileOperationUndoRedoOperation.TransferCopy or FileOperationUndoRedoOperation.TransferMove)
        {
            return await TryApplyTransferUndoRedoBatch(
                batch,
                undo,
                token,
                ui,
                transferAttemptLog ?? new TransferUndoRedoAttemptLog()).ConfigureAwait(false);
        }

        if (batch.Operation == FileOperationUndoRedoOperation.CreateFromPaste)
        {
            if (!undo)
            {
                return (false, null, "この貼り付けUndoはやり直しに対応していません。", "この貼り付けUndoはやり直しに対応していません。");
            }

            try
            {
                foreach (FileOperationUndoRedoItem item in batch.Items)
                {
                    token.ThrowIfCancellationRequested();
                    if (item.ExpectedCurrentObject is not { } expectedObject)
                    {
                        return (false, null, $"対象identityが記録されていないため安全に削除できません: {item.BeforePath}", $"対象identityが記録されていないため安全に削除できません: {item.BeforePath}");
                    }

                    FileOperationService.DeleteVerified(item.BeforePath, expectedObject, token, ObjectMatchMode.UnchangedObject);
                }
            }
            catch (Exception ex)
            {
                _undoRedo.Reset();
                return (false, null, $"{ex.Message} (履歴は安全側で破棄しました)", $"{ex.Message} (履歴は安全側で破棄しました)");
            }

            return (true, null, null, null);
        }

        if (batch.Operation == FileOperationUndoRedoOperation.DeleteToMidFdTrash)
        {
            return TryApplyManagedTrashUndoRedoBatch(batch, undo, token);
        }

        var operations = batch.Items
            .Select(item => undo
                ? (Item: item, CurrentPath: item.AfterPath, TargetPath: item.BeforePath, TargetName: item.BeforeName)
                : (Item: item, CurrentPath: item.BeforePath, TargetPath: item.AfterPath, TargetName: item.AfterName))
            .ToList();

        foreach (var operation in operations)
        {
            token.ThrowIfCancellationRequested();
            if (!ReparsePointHelper.Exists(operation.CurrentPath))
            {
                return (false, null, $"対象が見つからないため続行できません: {operation.CurrentPath}", $"対象が見つからないため続行できません: {operation.CurrentPath}");
            }
            if (ReparsePointHelper.Exists(operation.TargetPath))
            {
                return (false, null, $"同名の項目があるため続行できません: {operation.TargetPath}", $"同名の項目があるため続行できません: {operation.TargetPath}");
            }
            if (batch.Operation == FileOperationUndoRedoOperation.Rename)
            {
                if (operation.Item.ExpectedCurrentObject is not { } expectedRenameStamp)
                {
                    return (false, null, $"Rename対象identityが記録されていないため続行できません: {operation.CurrentPath}", $"Rename対象identityが記録されていないため続行できません: {operation.CurrentPath}");
                }
                ObjectProbeResult currentProbe = VerifiedFileSystemOperations.Probe(operation.CurrentPath);
                if (currentProbe.Presence != ObjectPresence.Present
                    || currentProbe.Stamp is not { } actualRenameStamp
                    || !VerifiedFileSystemOperations.Matches(actualRenameStamp, expectedRenameStamp, ObjectMatchMode.SameObject))
                {
                    return (false, null, $"Rename後に別objectへ置換されたため続行できません: {operation.CurrentPath}", $"Rename後に別objectへ置換されたため続行できません: {operation.CurrentPath}");
                }
            }
        }

        try
        {
            foreach (var operation in Enumerable.Reverse(operations))
            {
                token.ThrowIfCancellationRequested();
                if (batch.Operation == FileOperationUndoRedoOperation.Rename)
                {
                    VerifiedObjectStamp expectedRenameStamp = operation.Item.ExpectedCurrentObject!.Value;
                    VerifiedObjectStamp movedStamp = FileOperationService.RenameVerified(
                        operation.CurrentPath,
                        operation.TargetPath,
                        expectedRenameStamp,
                        ObjectMatchMode.SameObject);
                    operation.Item.ExpectedCurrentObject = movedStamp;
                }
                else
                {
                    FileOperationService.Move(operation.CurrentPath, operation.TargetPath, overwrite: false);
                }
            }
        }
        catch (Exception ex)
        {
            _undoRedo.Reset();
            return (false, null, $"{ex.Message} (履歴は安全側で破棄しました)", $"{ex.Message} (履歴は安全側で破棄しました)");
        }

        string? focusTargetName = operations
            .Select(operation => operation.TargetPath)
            .FirstOrDefault(path => string.Equals(
                NavigationService.NormalizeDirectoryForCompare(Path.GetDirectoryName(path) ?? string.Empty),
                NavigationService.NormalizeDirectoryForCompare(CurrentOperationPath),
                StringComparison.OrdinalIgnoreCase)) is string focusPath
                ? Path.GetFileName(focusPath)
                : null;

        return (true, focusTargetName, null, null);
    }

    private static (int Stage, int PathLength, int Index) GetTransferUndoRedoItemOrder(
        FileOperationUndoRedoItem item,
        bool undo,
        int index)
    {
        int stage = undo
            ? item.TransferIsRemovedSourceDirectory ? 0 : item.TransferIsCreatedDirectory ? 2 : 1
            : item.TransferIsCreatedDirectory ? 0 : item.TransferIsRemovedSourceDirectory ? 2 : 1;
        int pathLength = item.TransferIsCreatedDirectory
            ? (undo ? -item.AfterPath.Length : item.AfterPath.Length)
            : item.TransferIsRemovedSourceDirectory
                ? (undo ? item.BeforePath.Length : -item.BeforePath.Length)
                : index;
        return (stage, pathLength, index);
    }

    private async Task<(bool Success, string? FocusTargetName, string? ErrorMessage, string? PresentationErrorMessage)> TryApplyTransferUndoRedoBatch(
        FileOperationUndoRedoBatch batch,
        bool undo,
        CancellationToken token,
        IFileOperationUiPort ui,
        TransferUndoRedoAttemptLog attemptLog)
    {
        var pending = batch.Items
            .Select((item, index) => (Item: item, Index: index))
            .Where(pair => !pair.Item.TransferWasOverwritten
                && !pair.Item.TransferUndoUnavailable
                && !pair.Item.TransferUndoSkipped
                && (undo ? !pair.Item.TransferIsUndone : pair.Item.TransferIsUndone))
            .OrderBy(pair => GetTransferUndoRedoItemOrder(pair.Item, undo, pair.Index))
            .ToList();
        if (pending.Count == 0)
        {
            return (true, null, null, null);
        }

        int completed = 0;
        string? firstError = null;
        string? firstPresentationError = null;
        string? evidenceWarning = null;
        string? focusTarget = null;
        bool abortRemaining = false;
        int retryCount = 0;
        var skipRemainingCategories = new HashSet<FileOperationTransferFailureCategory>();
        foreach ((FileOperationUndoRedoItem item, int index) in pending)
        {
            bool isCopy = item.TransferKind == TransferItemKind.Copy
                || item.TransferKind == TransferItemKind.Unspecified
                    && batch.Operation == FileOperationUndoRedoOperation.TransferCopy;
            var checkpointKey = (batch.OperationId, index, undo);
            bool itemHandled = false;
            retryCount = 0;
            while (!itemHandled)
            {
                token.ThrowIfCancellationRequested();
                _transferUndoRedoCheckpoints.TryGetValue(checkpointKey, out TransferMoveCheckpoint? moveCheckpoint);
                string currentPath = undo ? item.AfterPath : item.BeforePath;
                string targetPath = undo ? item.BeforePath : item.AfterPath;
                bool mutationStarted = false;
                TransferPathSnapshot? expectedCurrentSnapshot = TryCaptureUndoRedoPathSnapshot(currentPath);
                TransferPathSnapshot? expectedTargetSnapshot = TryCaptureUndoRedoPathSnapshot(targetPath);
                try
                {
                    if (item.TransferIsRemovedSourceDirectory)
                    {
                        string? warning = ApplyRemovedSourceDirectoryUndoRedo(item, undo, token, () => mutationStarted = true);
                        evidenceWarning ??= warning;
                        completed++;
                        attemptLog.AppliedItemIndexes.Add(index);
                        focusTarget ??= Path.GetFileName(item.BeforePath);
                        itemHandled = true;
                        continue;
                    }

                    if (item.TransferIsCreatedDirectory)
                    {
                        string? warning = ApplyCreatedDestinationDirectoryUndoRedo(item, undo, token, () => mutationStarted = true);
                        evidenceWarning ??= warning;
                        completed++;
                        attemptLog.AppliedItemIndexes.Add(index);
                        focusTarget ??= Path.GetFileName(item.AfterPath);
                        itemHandled = true;
                        continue;
                    }

                    FileOperationTransferUndoEvidence? resultingEvidence = null;
                    string? resultingEvidenceCaptureError = null;
                    FileOperationTransferUndoEvidence? expectedCurrent = item.TransferExpectedEvidence;
                    string? verifyError = null;
                    bool isResumingMove = !isCopy && HasPendingSourceDeletionCheckpoint(moveCheckpoint);
                    if (!isResumingMove
                        && !(isCopy && !undo)
                        && !(isCopy && undo)
                        && (expectedCurrent is null
                            || !ReparsePointHelper.Exists(currentPath)
                            || !TryEvidenceMatches(currentPath, item.TransferIsDirectory, expectedCurrent, token, out verifyError)))
                    {
                        throw new IOException($"転送後のobjectが記録状態と一致しません: {currentPath} — {verifyError ?? "Evidenceがありません"}");
                    }
                    if (isCopy && undo && expectedCurrent is null)
                    {
                        throw new IOException($"転送後のobjectを安全に照合できません: {currentPath} — Evidenceがありません");
                    }

                    if (isCopy)
                    {
                        string? sourceError = null;
                        if (item.TransferSourceEvidence is null
                            || !ReparsePointHelper.Exists(item.BeforePath)
                            || !TryEvidenceMatches(item.BeforePath, item.TransferIsDirectory, item.TransferSourceEvidence, token, out sourceError))
                        {
                            throw new IOException($"元sourceを安全に照合できません: {item.BeforePath} — {sourceError ?? "Evidenceがありません"}");
                        }

                        if (undo)
                        {
                            if (!TransferExecutionPort.TryDeleteTransferUndoEvidence(
                                    item.AfterPath,
                                    item.TransferIsDirectory,
                                    expectedCurrent!,
                                    token,
                                    out IReadOnlyList<string> deletedPaths,
                                    out FileOperationTransferUndoEvidence? remainingEvidence,
                                    out bool deleteMutationAttempted,
                                    out string? deleteError))
                            {
                                mutationStarted = deleteMutationAttempted;
                                if (deletedPaths.Count > 0)
                                {
                                    item.TransferExpectedEvidence = remainingEvidence;
                                    item.TransferUndoUnavailable = remainingEvidence is null;
                                }
                                throw new IOException(deleteError ?? $"作成した転送先を安全に削除できません: {item.AfterPath}");
                            }

                            mutationStarted = true;
                            item.TransferExpectedEvidence = null;
                            item.TransferIsUndone = true;
                            completed++;
                            attemptLog.AppliedItemIndexes.Add(index);
                            focusTarget ??= Path.GetFileName(item.BeforePath);
                            itemHandled = true;
                            continue;
                        }
                    }

                    string? parent = Path.GetDirectoryName(Path.GetFullPath(targetPath));
                    if (string.IsNullOrWhiteSpace(parent) || !Directory.Exists(parent))
                    {
                        throw new IOException($"逆操作先の親directoryがありません: {parent}");
                    }
                    if (moveCheckpoint is null && ReparsePointHelper.Exists(targetPath))
                    {
                        throw new IOException($"逆操作先が使用中のため上書きしません: {targetPath}");
                    }
                    mutationStarted = ReparsePointHelper.Exists(currentPath) || ReparsePointHelper.Exists(targetPath);
                    TransferExecutionOutcome outcome = await _transferExecutionPort.ExecuteAsync(
                        new TransferExecutionRequest(
                            currentPath,
                            targetPath,
                            IsMove: !isCopy,
                            IsDirectory: item.TransferIsDirectory,
                            Overwrite: false,
                            ActionIndex: index,
                            ExpectedDestinationSnapshot: TransferPathSnapshot.Capture(targetPath),
                            ResumeCheckpoint: moveCheckpoint),
                        current => ui.ReportProgress(new FileOperationProgress(index + 1, pending.Count, Path.GetFileName(current ?? currentPath))),
                        line => attemptLog.Lines.Add(line),
                        reportFileManifest: null,
                        reportFileBytes: null,
                        reportFilePercent: null,
                        reportPhase: null,
                        reportMoveCheckpoint: checkpoint => _transferUndoRedoCheckpoints[checkpointKey] = checkpoint,
                        token).ConfigureAwait(false);
                    if (!outcome.Succeeded)
                    {
                        throw new IOException($"逆操作が成立しませんでした: {currentPath} → {targetPath}");
                    }
                    _transferUndoRedoCheckpoints.Remove(checkpointKey);
                    resultingEvidence = item.TransferIsDirectory && outcome.Items?.Count > 1
                        ? null
                        : outcome.DestinationEvidence;
                    resultingEvidenceCaptureError = outcome.DestinationEvidenceCaptureError;

                    // The transfer is committed at this point. Evidence capture may only affect a future inverse action.
                    item.TransferIsUndone = undo;
                    item.TransferUndoSkipped = false;
                    item.TransferUndoSkipReason = null;
                    item.TransferExpectedEvidence = null;
                    try
                    {
                        item.TransferExpectedEvidence = resultingEvidence
                            ?? (string.IsNullOrWhiteSpace(resultingEvidenceCaptureError)
                                ? TransferExecutionPort.CaptureTransferUndoEvidence(targetPath, item.TransferIsDirectory, token)
                                : throw new IOException(resultingEvidenceCaptureError));
                        item.TransferUndoUnavailable = false;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or ArgumentException)
                    {
                        item.TransferUndoUnavailable = true;
                        evidenceWarning ??= $"操作は成立しましたが、次回の逆操作用Evidenceを取得できません。この項目は以後のUndo/Redo対象外です: {targetPath} — {ex.Message}";
                    }
                    completed++;
                    attemptLog.AppliedItemIndexes.Add(index);
                    focusTarget ??= Path.GetFileName(targetPath);
                    itemHandled = true;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    TransferFailureOperation failureOperation = undo
                            ? isCopy ? TransferFailureOperation.UndoCopy : TransferFailureOperation.UndoMove
                            : isCopy ? TransferFailureOperation.RedoCopy : TransferFailureOperation.RedoMove;
                    TransferFailureDetails failureDetails = BuildTransferFailureDetails(
                        failureOperation,
                        currentPath,
                        targetPath,
                        ex,
                        ex is TransferExecutionPartialException partialFailure ? partialFailure.Outcome : null,
                        moveCheckpoint);
                    string detail = failureDetails.InternalDetail;
                    string presentationDetail = failureDetails.PresentationDetail;
                    attemptLog.Lines.Add($"失敗試行: {detail}");
                    bool hasPendingSourceDeletion = HasPendingSourceDeletionCheckpoint(moveCheckpoint)
                        || _transferUndoRedoCheckpoints.TryGetValue(checkpointKey, out TransferMoveCheckpoint? savedCheckpoint)
                            && HasPendingSourceDeletionCheckpoint(savedCheckpoint)
                        || HasPendingSourceDeletionOutcome(ex is TransferExecutionPartialException partialOutcome ? partialOutcome.Outcome : null)
                        || HasKnownMoveFinalizationFailure(ex);
                    FileOperationTransferFailureCategory category = ClassifyTransferFailure(
                        ex,
                        isMove: !isCopy,
                        item.TransferIsDirectory,
                        hasPreparedLinks: false,
                        currentPath,
                        targetPath,
                        expectedCurrentSnapshot,
                        expectedTargetSnapshot,
                        hasPendingSourceDeletion);
                    bool hasPendingMoveCheckpoint = hasPendingSourceDeletion;
                    bool canResumePendingSourceDeletion = CanResumePendingSourceDeletion(moveCheckpoint)
                        || _transferUndoRedoCheckpoints.TryGetValue(checkpointKey, out TransferMoveCheckpoint? resumeCheckpoint)
                            && CanResumePendingSourceDeletion(resumeCheckpoint);
                    bool canRetry = category is FileOperationTransferFailureCategory.ItemLocal
                            or FileOperationTransferFailureCategory.PlanChanged
                            or FileOperationTransferFailureCategory.StorageUnavailable
                            || category == FileOperationTransferFailureCategory.FinalizationUncertain
                                && (hasPendingMoveCheckpoint || HasUncertainTransferCheckpoint(moveCheckpoint));
                    if (hasPendingMoveCheckpoint && !canResumePendingSourceDeletion)
                    {
                        canRetry = false;
                    }
                    bool canSkip = !hasPendingMoveCheckpoint
                        && (category is FileOperationTransferFailureCategory.ItemLocal or FileOperationTransferFailureCategory.PlanChanged)
                        && (!mutationStarted
                            || TransferUndoRedoStateStillMatches(
                                item,
                                isCopy,
                                undo,
                                currentPath,
                                targetPath,
                                expectedCurrentSnapshot,
                                expectedTargetSnapshot,
                                token));
                    if (canSkip && skipRemainingCategories.Contains(category))
                    {
                        item.TransferUndoSkipped = true;
                        item.TransferUndoSkipReason = detail;
                        attemptLog.SkippedItemIndexes.Add(index);
                        attemptLog.Lines.Add($"明示スキップ: {detail}");
                        itemHandled = true;
                        continue;
                    }

                    FileOperationTransferFailurePrompt prompt = new(
                        batch.OperationId,
                        TaskId: null,
                        Attempt: retryCount + 1,
                        ActionIndex: index,
                        OperationName: GetTransferFailureOperationDisplayName(failureOperation),
                        SourcePath: currentPath,
                        DestinationPath: targetPath,
                        Detail: presentationDetail,
                        Category: category,
                        CanRetry: canRetry,
                        CanSkip: canSkip,
                        CanSkipSameCategory: canSkip && category == FileOperationTransferFailureCategory.ItemLocal);
                    FileOperationTransferFailureResolution resolution = await ui.ResolveTransferFailureAsync(prompt, token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    if (resolution.Action == FileOperationTransferFailureAction.Retry && canRetry)
                    {
                        retryCount++;
                        attemptLog.Lines.Add($"再試行: {detail}");
                        continue;
                    }
                    if (resolution.Action == FileOperationTransferFailureAction.Skip && canSkip)
                    {
                        if (resolution.SkipSameCategory)
                        {
                            skipRemainingCategories.Add(category);
                        }
                        item.TransferUndoSkipped = true;
                        item.TransferUndoSkipReason = detail;
                        attemptLog.SkippedItemIndexes.Add(index);
                        attemptLog.Lines.Add($"明示スキップ: {detail}");
                        itemHandled = true;
                        continue;
                    }

                    firstError = detail;
                    firstPresentationError = presentationDetail;
                    attemptLog.FailedItemIndexes.Add(index);
                    abortRemaining = true;
                    break;
                }
            }
            if (abortRemaining) break;
        }

        if (firstError is not null)
        {
            string error = $"一部のUndo/Redoを実行できませんでした（今回成立 {completed}/{pending.Count} 件）。未成立項目は履歴に残っています: {firstError}";
            if (!string.IsNullOrWhiteSpace(evidenceWarning))
            {
                error += $" 次回の逆操作に関する注意: {evidenceWarning}";
            }
            return (false, focusTarget, error, firstPresentationError);
        }
        return (true, focusTarget, evidenceWarning, evidenceWarning);
    }

    private static bool TransferUndoRedoStateStillMatches(
        FileOperationUndoRedoItem item,
        bool isCopy,
        bool undo,
        string currentPath,
        string targetPath,
        TransferPathSnapshot? expectedCurrentSnapshot,
        TransferPathSnapshot? expectedTargetSnapshot,
        CancellationToken token)
    {
        if (expectedCurrentSnapshot is not { } expectedCurrent
            || expectedTargetSnapshot is not { } expectedTarget
            || TryCaptureUndoRedoPathSnapshot(currentPath) is not { } currentAfter
            || TryCaptureUndoRedoPathSnapshot(targetPath) is not { } targetAfter
            || currentAfter != expectedCurrent
            || targetAfter != expectedTarget)
        {
            return false;
        }

        if (item.TransferIsRemovedSourceDirectory)
        {
            if (undo)
            {
                return !ReparsePointHelper.Exists(item.BeforePath);
            }

            return item.TransferExpectedEvidence is { } removedDirectoryEvidence
                && TryEvidenceMatches(item.BeforePath, isDirectory: true, removedDirectoryEvidence, token, out _);
        }

        if (item.TransferIsCreatedDirectory)
        {
            if (!undo)
            {
                return !ReparsePointHelper.Exists(item.AfterPath);
            }

            return item.TransferExpectedEvidence is { } createdDirectoryEvidence
                && TryEvidenceMatches(item.AfterPath, isDirectory: true, createdDirectoryEvidence, token, out _);
        }

        FileOperationTransferUndoEvidence? expectedEvidence = isCopy && !undo
            ? item.TransferSourceEvidence
            : item.TransferExpectedEvidence;
        return expectedEvidence is not null
            && ReparsePointHelper.Exists(currentPath)
            && TryEvidenceMatches(currentPath, item.TransferIsDirectory, expectedEvidence, token, out _);
    }

    private static string? ApplyRemovedSourceDirectoryUndoRedo(
        FileOperationUndoRedoItem item,
        bool undo,
        CancellationToken token,
        Action beforeMutation)
    {
        string path = Path.GetFullPath(item.BeforePath);
        token.ThrowIfCancellationRequested();
        if (undo)
        {
            if (ReparsePointHelper.Exists(path))
            {
                if (Directory.Exists(path) && !ReparsePointHelper.IsReparsePoint(path))
                {
                    item.TransferIsUndone = true;
                    item.TransferExpectedEvidence = null;
                    item.TransferUndoUnavailable = true;
                    return $"Undo時点で移動元directoryが既に存在するため、外部のdirectoryを保持しました。Redoでも削除しません: {path}";
                }
                throw new IOException($"復元対象directoryのpathが既に使用されています: {path}");
            }
            string? parent = Path.GetDirectoryName(path);
            if (string.IsNullOrWhiteSpace(parent) || !Directory.Exists(parent))
            {
                throw new IOException($"復元対象directoryの親がありません: {parent}");
            }
            beforeMutation();
            Directory.CreateDirectory(path);
            item.TransferIsUndone = true;
            item.TransferExpectedEvidence = null;
            item.TransferUndoUnavailable = false;
            var warnings = new List<string>();
            if (item.TransferRemovedSourceDirectoryLastWriteUtcTicks > 0)
            {
                try { Directory.SetLastWriteTimeUtc(path, new DateTime(item.TransferRemovedSourceDirectoryLastWriteUtcTicks, DateTimeKind.Utc)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { warnings.Add($"元directoryの日時を復元できませんでした: {ex.Message}"); }
            }
            if (item.TransferRemovedSourceDirectoryAttributes != 0)
            {
                try { File.SetAttributes(path, item.TransferRemovedSourceDirectoryAttributes); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { warnings.Add($"元directoryの属性を復元できませんでした: {ex.Message}"); }
            }
            try
            {
                item.TransferExpectedEvidence = TransferExecutionPort.CaptureTransferUndoEvidence(path, isDirectory: true, token);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or ArgumentException)
            {
                item.TransferUndoUnavailable = true;
                warnings.Add($"directoryは再作成済みですが、次回の逆操作用Evidenceを取得できません: {ex.Message}");
            }
            return warnings.Count == 0 ? null : string.Join(" ", warnings);
        }

        if (!Directory.Exists(path) || ReparsePointHelper.IsReparsePoint(path))
        {
            throw new IOException($"Redo対象の空directoryがありません: {path}");
        }
        string? verifyError = null;
        if (item.TransferExpectedEvidence is null
            || !TransferExecutionPort.TransferUndoRootIdentityMatches(path, isDirectory: true, item.TransferExpectedEvidence, out verifyError))
        {
            throw new IOException($"Redo対象directoryのidentityがUndo後の状態と一致しません: {path} — {verifyError ?? "Evidenceがありません"}");
        }
        if (Directory.EnumerateFileSystemEntries(path).Any())
        {
            throw new IOException($"Redo対象directoryに未記録項目があるため削除しません: {path}");
        }
        beforeMutation();
        Directory.Delete(path, recursive: false);
        item.TransferIsUndone = false;
        item.TransferExpectedEvidence = null;
        item.TransferUndoUnavailable = false;
        return null;
    }

    private static string? ApplyCreatedDestinationDirectoryUndoRedo(
        FileOperationUndoRedoItem item,
        bool undo,
        CancellationToken token,
        Action beforeMutation)
    {
        string path = Path.GetFullPath(item.AfterPath);
        token.ThrowIfCancellationRequested();
        if (undo)
        {
            string? verifyError = null;
            if (!Directory.Exists(path)
                || ReparsePointHelper.IsReparsePoint(path)
                || item.TransferExpectedEvidence is null
                || !TransferExecutionPort.TransferUndoRootIdentityMatches(path, isDirectory: true, item.TransferExpectedEvidence, out verifyError))
            {
                throw new IOException($"作成した転送先directoryのidentityを確認できません: {path} — {verifyError ?? "Evidenceがありません"}");
            }
            if (Directory.EnumerateFileSystemEntries(path).Any())
            {
                throw new IOException($"転送先directoryに未記録の内容があるため削除しません: {path}");
            }
            beforeMutation();
            Directory.Delete(path, recursive: false);
            item.TransferIsUndone = true;
            item.TransferExpectedEvidence = null;
            item.TransferUndoUnavailable = false;
            return null;
        }

        if (ReparsePointHelper.Exists(path))
        {
            throw new IOException($"Redo先directoryが既に存在するため上書きしません: {path}");
        }
        string? parent = Path.GetDirectoryName(path);
        if (string.IsNullOrWhiteSpace(parent) || !Directory.Exists(parent))
        {
            throw new IOException($"Redo先directoryの親がありません: {parent}");
        }
        beforeMutation();
        Directory.CreateDirectory(path);
        item.TransferIsUndone = false;
        item.TransferExpectedEvidence = null;
        try
        {
            item.TransferExpectedEvidence = TransferExecutionPort.CaptureTransferUndoEvidence(path, isDirectory: true, token);
            item.TransferUndoUnavailable = false;
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or ArgumentException)
        {
            item.TransferUndoUnavailable = true;
            return $"directoryは再作成済みですが、次回の逆操作用Evidenceを取得できません: {ex.Message}";
        }
    }
    private static bool TryEvidenceMatches(
        string path,
        bool isDirectory,
        FileOperationTransferUndoEvidence expected,
        CancellationToken token,
        out string? error)
    {
        try
        {
            FileOperationTransferUndoEvidence actual = TransferExecutionPort.CaptureTransferUndoEvidence(path, isDirectory, token);
            bool matches = TransferExecutionPort.TransferUndoEvidenceEquals(expected, actual);
            error = matches ? null : "object identity／属性／ADS構成が記録時と異なります";
            return matches;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private (bool Success, string? FocusTargetName, string? ErrorMessage, string? PresentationErrorMessage) TryApplyManagedTrashUndoRedoBatch(
        FileOperationUndoRedoBatch batch,
        bool undo,
        CancellationToken token)
    {
            if (undo)
            {
                foreach (FileOperationUndoRedoItem item in batch.Items)
                {
                    token.ThrowIfCancellationRequested();
                    if (string.IsNullOrWhiteSpace(item.BeforePath) || string.IsNullOrWhiteSpace(item.RecycleBinPath))
                    {
                        return (false, null,
                            "管理ゴミ箱の復元情報が不完全です。",
                            UiText.Get("application.file_operation.managed_trash.undo_redo.incomplete_restore_metadata"));
                    }
                    if (ReparsePointHelper.Exists(item.BeforePath))
                    {
                        return (false, null,
                            $"復元先に同名項目があるため続行できません: {item.BeforePath}",
                            UiText.Format("application.file_operation.managed_trash.undo_redo.restore_target_exists", item.BeforePath));
                    }
                    if (!ReparsePointHelper.Exists(item.RecycleBinPath))
                    {
                        return (false, null,
                            $"管理ゴミ箱内の項目が見つからないため続行できません: {item.RecycleBinPath}",
                            UiText.Format("application.file_operation.managed_trash.undo_redo.item_missing", item.RecycleBinPath));
                    }
                }
            }
            else
            {
                foreach (FileOperationUndoRedoItem item in batch.Items)
                {
                    token.ThrowIfCancellationRequested();
                    if (!ReparsePointHelper.Exists(item.BeforePath))
                    {
                        return (false, null,
                            $"再削除対象が見つからないため続行できません: {item.BeforePath}",
                            UiText.Format("application.file_operation.managed_trash.undo_redo.redo_target_missing", item.BeforePath));
                    }
                    if (item.ExpectedCurrentObject is not { } expectedIdentity)
                    {
                        return (false, null,
                            $"再削除対象のidentityが記録されていないため続行できません: {item.BeforePath}",
                            $"再削除対象のidentityが記録されていないため続行できません: {item.BeforePath}");
                    }
                    ObjectProbeResult redoProbe = VerifiedFileSystemOperations.Probe(item.BeforePath);
                    if (redoProbe.Presence != ObjectPresence.Present
                        || redoProbe.Stamp is not { } actualStamp
                        || !VerifiedFileSystemOperations.Matches(actualStamp, expectedIdentity, ObjectMatchMode.SameObject))
                    {
                        return (false, null,
                            $"再削除対象が復元時から別objectへ変更されているため中止しました: {item.BeforePath}",
                            $"再削除対象が復元時から別objectへ変更されているため中止しました: {item.BeforePath}");
                    }
                }
            }

        var restoredTrashPaths = new List<string>();
        var reDeletedRecords = new List<TrashManifestRecord>();
        var reDeletedItemByTrashPath = new Dictionary<string, FileOperationUndoRedoItem>(StringComparer.OrdinalIgnoreCase);
        bool manifestBatchStarted = false;
        bool success = false;
        string? errorMessage = null;
        string? presentationErrorMessage = null;
        try
        {
            token.ThrowIfCancellationRequested();
            MidFdManagedTrashService.BeginManifestBatch();
            manifestBatchStarted = true;
            MidFdManagedTrashService.SetLoggingSuppression(true);
            ManagedTrashRestoreLookup? restoreLookup = undo
                ? MidFdManagedTrashService.CreateRestoreLookup(_managedTrashRestoreDiagnostics)
                : null;

            foreach (FileOperationUndoRedoItem item in batch.Items)
            {
                if (undo)
                {
                    if (_managedTrashRestoreDiagnostics is ManagedTrashRestoreDiagnostics diagnostics)
                    {
                        MidFdManagedTrashService.RestoreFromTrashWithDiagnostics(
                            item,
                            skipStatusUpdate: true,
                            suppressLogging: true,
                            diagnostics,
                            restoreLookup);
                    }
                    else
                    {
                        MidFdManagedTrashService.RestoreFromTrashWithLookup(
                            item,
                            skipStatusUpdate: true,
                            suppressLogging: true,
                            restoreLookup!);
                    }
                    ObjectProbeResult restoredProbe = VerifiedFileSystemOperations.Probe(item.BeforePath);
                    item.ExpectedCurrentObject = restoredProbe.Presence == ObjectPresence.Present ? restoredProbe.Stamp : null;
                    restoredTrashPaths.Add(item.RecycleBinPath);
                }
                else
                {
                    MidFdManagedTrashService.RedoDeleteToTrash(
                        item,
                        out TrashManifestRecord? record,
                        skipRegistration: true,
                        suppressLogging: true,
                        expectedObject: item.ExpectedCurrentObject);
                    if (record == null)
                    {
                        throw new InvalidOperationException("管理ゴミ箱の再削除manifest recordを生成できませんでした。");
                    }
                    reDeletedRecords.Add(record);
                    reDeletedItemByTrashPath[record.TrashPath] = item;
                }
            }
            success = true;
        }
        catch (OperationCanceledException ex)
        {
            errorMessage = ex.Message;
            presentationErrorMessage = ex.Message;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            presentationErrorMessage = ex.Message;
        }
        finally
        {
            if (manifestBatchStarted)
            {
                try
                {
                    if (restoredTrashPaths.Count > 0)
                    {
                        int updated = 0;
                        var batchStatusSw = Stopwatch.StartNew();
                        try
                        {
                            updated = MidFdManagedTrashService.UpdateRecordStatuses(
                                restoredTrashPaths,
                                TrashRecordStatus.Restored);
                            if (updated != restoredTrashPaths.Count)
                            {
                                success = false;
                                errorMessage ??= $"管理ゴミ箱status更新数が一致しません。expected={restoredTrashPaths.Count}, actual={updated}";
                                presentationErrorMessage ??= UiText.Format(
                                    "application.file_operation.managed_trash.undo_redo.status_count_mismatch",
                                    restoredTrashPaths.Count,
                                    updated);
                            }
                        }
                        finally
                        {
                            batchStatusSw.Stop();
                            _managedTrashRestoreDiagnostics?.RecordBatchStatusUpdate(
                                batchStatusSw.ElapsedMilliseconds,
                                updated);
                        }
                    }

                    if (reDeletedRecords.Count > 0)
                    {
                        ManagedTrashRegistrationResult regResult = MidFdManagedTrashService.RegisterNewTrashRecordsWithResultPublic(reDeletedRecords);
                        foreach (ManagedTrashRegistrationItemResult regItem in regResult.Items)
                        {
                            if (regItem.Outcome == ManagedTrashRegistrationOutcome.Registered &&
                                reDeletedItemByTrashPath.TryGetValue(regItem.Record.TrashPath, out FileOperationUndoRedoItem? undoItem))
                            {
                                // Only update the Undo item's TrashPath when registration is verified in persistent storage.
                                undoItem.RecycleBinPath = regItem.Record.TrashPath;
                                undoItem.RecycleBinDeletedAtUtc = regItem.Record.DeletedAtUtc;
                            }
                        }

                        if (regResult.HasNonRegistered)
                        {
                            success = false;
                            string summary =
                                $"再削除の台帳登録が一部完了しませんでした（登録済 {regResult.RegisteredCount} / 復旧済 {regResult.RolledBackCount} / 復旧保留 {regResult.RecoveryPendingCount}）。";
                            string detail = string.Join(" | ", regResult.Items
                                .Where(i => !string.IsNullOrWhiteSpace(i.ErrorMessage))
                                .Select(i => i.ErrorMessage));
                            string combined = string.IsNullOrWhiteSpace(detail) ? summary : $"{summary} {detail}";
                            errorMessage ??= combined;
                            presentationErrorMessage ??= combined;
                        }
                    }

                    if (success)
                    {
                        MidFdManagedTrashService.SaveActiveBatch();
                    }
                }
                catch (Exception ex)
                {
                    success = false;
                    errorMessage ??= ex.Message;
                    presentationErrorMessage ??= ex.Message;
                }

                try
                {
                    if (success)
                    {
                        MidFdManagedTrashService.FlushManifestBatch();
                    }
                    else
                    {
                        // Do not overwrite persistent manifest or discard recovery journal on partial/failed batch.
                        MidFdManagedTrashService.AbandonManifestBatch();
                    }
                }
                catch (Exception ex)
                {
                    if (success)
                    {
                        success = false;
                        errorMessage ??= ex.Message;
                        presentationErrorMessage ??= ex.Message;
                    }
                }
            }

            MidFdManagedTrashService.SetLoggingSuppression(false);
        }

        if (!success)
        {
            _undoRedo.Reset();
            string internalError = errorMessage ?? "管理ゴミ箱のUndo/Redoに失敗しました。";
            string presentationError = presentationErrorMessage
                ?? UiText.Get("application.file_operation.managed_trash.undo_redo.failed");
            return (
                false,
                null,
                $"{internalError} (履歴は安全側で破棄しました)",
                UiText.Format("application.file_operation.managed_trash.undo_redo.failure_history_reset", presentationError));
        }

        string? trashFocusTarget = batch.Items
            .Select(item => item.BeforePath)
            .FirstOrDefault(path => string.Equals(
                NavigationService.NormalizeDirectoryForCompare(Path.GetDirectoryName(path) ?? string.Empty),
                NavigationService.NormalizeDirectoryForCompare(CurrentOperationPath),
                StringComparison.OrdinalIgnoreCase)) is string focusPath
                ? Path.GetFileName(focusPath)
                : null;

        return (true, trashFocusTarget, null, null);
    }

    private bool TryPlanActions(
        string sourcePath,
        string destinationPath,
        bool isMove,
        int selectionCount,
        IFileOperationUiPort ui,
        ref bool renameSameDirectoryToAll,
        ref CopyCollisionDecision? copyCollisionApplyToAll,
        ref DirectoryMergeDecision? directoryMergeApplyToAll,
        ICollection<PlannedFileOperation> actions,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (isMove
            && string.Equals(
                Path.GetFullPath(sourcePath),
                Path.GetFullPath(destinationPath),
                StringComparison.OrdinalIgnoreCase))
        {
            actions.Add(new PlannedFileOperation(
                sourcePath,
                destinationPath,
                Skip: true,
                Overwrite: false,
                IsDirectory: FileOperationService.IsDirectoryContainerPath(sourcePath)));
            return true;
        }
        if (!isMove
            && string.Equals(
                NavigationService.NormalizeDirectoryForCompare(Path.GetDirectoryName(sourcePath) ?? string.Empty),
                NavigationService.NormalizeDirectoryForCompare(Path.GetDirectoryName(destinationPath) ?? string.Empty),
                StringComparison.OrdinalIgnoreCase))
        {
            string? suggestedPath = null;
            if (!renameSameDirectoryToAll)
            {
                suggestedPath = FileOperationService.GetUniquePath(destinationPath);
                FileOperationSameDirectoryCopyDecision decision = ui.ChooseSameDirectoryCopy(
                    sourcePath,
                    suggestedPath,
                    showApplyToAll: selectionCount > 1) switch
                {
                    FileOperationSameDirectoryCopyAnswer.CopyWithUniqueName => FileOperationSameDirectoryCopyDecision.CopyWithUniqueName,
                    FileOperationSameDirectoryCopyAnswer.CopyWithUniqueNameForAll => FileOperationSameDirectoryCopyDecision.CopyWithUniqueNameForAll,
                    FileOperationSameDirectoryCopyAnswer.Skip => FileOperationSameDirectoryCopyDecision.Skip,
                    _ => FileOperationSameDirectoryCopyDecision.Cancel
                };
                if (decision == FileOperationSameDirectoryCopyDecision.Cancel)
                {
                    return false;
                }
                if (decision == FileOperationSameDirectoryCopyDecision.Skip)
                {
                    actions.Add(new PlannedFileOperation(
                        sourcePath,
                        destinationPath,
                        Skip: true,
                        Overwrite: false));
                    return true;
                }
                renameSameDirectoryToAll = decision == FileOperationSameDirectoryCopyDecision.CopyWithUniqueNameForAll;
            }

            actions.Add(new PlannedFileOperation(
                sourcePath,
                suggestedPath ?? FileOperationService.GetUniquePath(destinationPath),
                Skip: false,
                Overwrite: false));
            return true;
        }

        if (ReparsePointHelper.Exists(destinationPath)
            && FileOperationService.IsDirectoryContainerPath(sourcePath)
            && FileOperationService.IsDirectoryContainerPath(destinationPath))
        {
            FileOperationDirectoryMergePolicy merge = ui.ChooseDirectoryMerge(sourcePath, destinationPath, isMove, ref directoryMergeApplyToAll) switch
            {
                FileOperationDirectoryMergeAnswer.Merge => FileOperationDirectoryMergePolicy.Merge,
                FileOperationDirectoryMergeAnswer.Skip => FileOperationDirectoryMergePolicy.Skip,
                _ => FileOperationDirectoryMergePolicy.Cancel
            };
            if (merge == FileOperationDirectoryMergePolicy.Cancel)
            {
                return false;
            }
            if (merge == FileOperationDirectoryMergePolicy.Skip)
            {
                actions.Add(new PlannedFileOperation(
                    sourcePath,
                    destinationPath,
                    Skip: true,
                    Overwrite: false,
                    IsDirectory: true,
                    IsDirectoryMergeRoot: true));
                return true;
            }

            // Directory merge is expanded into typed child actions so each existing
            // file still receives the current collision decision and partial result.
            IReadOnlyList<DirectoryCopyPlanEntry> mergePlan = FileOperationService.BuildDirectoryCopyPlan(sourcePath, destinationPath, cancellationToken);
            var plannedSourceDirectories = new List<TransferSourceDirectoryIdentity>();
            bool sourceDirectoryCaptureComplete = true;
            if (isMove)
            {
                try
                {
                    plannedSourceDirectories.Add(new TransferSourceDirectoryIdentity(
                        Path.GetFullPath(sourcePath),
                        TransferExecutionPort.CaptureTransferDirectoryObjectIdentity(sourcePath)));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    sourceDirectoryCaptureComplete = false;
                }
                foreach (DirectoryCopyPlanEntry directoryEntry in mergePlan.Where(entry => entry.IsDirectory))
                {
                    if (directoryEntry.SourceDirectoryIdentity is null)
                    {
                        sourceDirectoryCaptureComplete = false;
                        continue;
                    }
                    plannedSourceDirectories.Add(new TransferSourceDirectoryIdentity(
                        Path.GetFullPath(directoryEntry.SourcePath),
                        directoryEntry.SourceDirectoryIdentity));
                }
            }

            actions.Add(new PlannedFileOperation(
                sourcePath,
                destinationPath,
                Skip: false,
                Overwrite: false,
                IsDirectory: true,
                IsDirectoryMergeRoot: true,
                MergeSourceDirectories: plannedSourceDirectories,
                MergeSourceDirectoryCaptureComplete: sourceDirectoryCaptureComplete));
            foreach (DirectoryCopyPlanEntry entry in mergePlan)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (entry.IsDirectory)
                {
                    actions.Add(new PlannedFileOperation(
                        entry.SourcePath,
                        entry.DestinationPath,
                        Skip: false,
                        Overwrite: false,
                        IsDirectory: true,
                        IsDirectoryMergeRoot: false));
                    continue;
                }

                string childDestination = entry.DestinationPath;
                if (!TryPlanAction(
                        entry.SourcePath,
                        ref childDestination,
                        isMove,
                        ui,
                        ref copyCollisionApplyToAll,
                        ref directoryMergeApplyToAll,
                        out PlannedFileOperation childAction,
                        allowDirectoryMerge: false,
                        cancellationToken: cancellationToken))
                {
                    return false;
                }
                actions.Add(childAction);
            }
            return true;
        }

        string effectiveDestination = destinationPath;
        if (!TryPlanAction(
                sourcePath,
                ref effectiveDestination,
                isMove,
                ui,
                ref copyCollisionApplyToAll,
                ref directoryMergeApplyToAll,
                out PlannedFileOperation action,
                cancellationToken: cancellationToken))
        {
            return false;
        }
        actions.Add(action);
        return true;
    }

    /// <summary>
    /// Paste専用のaction planニング。旧TryBuildPasteFinalPlanの契約を復元し、
    /// PasteCollisionDialog / PasteFolderMergeDialogを使用してApplyToAll情報を保持する。
    /// </summary>
    private bool TryPlanActionsPaste(
        string sourcePath,
        string destinationPath,
        bool isCut,
        int selectionCount,
        IFileOperationUiPort ui,
        ref bool renameSameDirectoryToAll,
        ref CopyCollisionDecision? pasteCollisionApplyToAll,
        ref DirectoryMergeDecision? pasteMergeApplyToAll,
        ICollection<PlannedFileOperation> actions)
    {
        TransferPathSnapshot sourceSnapshot = TransferPathSnapshot.Capture(sourcePath);
        TransferPathSnapshot destinationSnapshot = TransferPathSnapshot.Capture(destinationPath);
        // 同ディレクトリへの貼り付けはChooseSameDirectoryCopy（共通ダイアログ）
        if (!isCut
            && string.Equals(
                NavigationService.NormalizeDirectoryForCompare(Path.GetDirectoryName(sourcePath) ?? string.Empty),
                NavigationService.NormalizeDirectoryForCompare(Path.GetDirectoryName(destinationPath) ?? string.Empty),
                StringComparison.OrdinalIgnoreCase))
        {
            string suggestedPath = FileOperationService.GetUniquePath(destinationPath);
            if (!renameSameDirectoryToAll)
            {
                FileOperationSameDirectoryCopyDecision decision = ui.ChooseSameDirectoryCopy(
                    sourcePath,
                    suggestedPath,
                    showApplyToAll: selectionCount > 1) switch
                {
                    FileOperationSameDirectoryCopyAnswer.CopyWithUniqueName => FileOperationSameDirectoryCopyDecision.CopyWithUniqueName,
                    FileOperationSameDirectoryCopyAnswer.CopyWithUniqueNameForAll => FileOperationSameDirectoryCopyDecision.CopyWithUniqueNameForAll,
                    FileOperationSameDirectoryCopyAnswer.Skip => FileOperationSameDirectoryCopyDecision.Skip,
                    _ => FileOperationSameDirectoryCopyDecision.Cancel
                };
                if (decision == FileOperationSameDirectoryCopyDecision.Cancel)
                {
                    return false;
                }
                if (decision == FileOperationSameDirectoryCopyDecision.Skip)
                {
                    actions.Add(new PlannedFileOperation(
                        sourcePath,
                        destinationPath,
                        Skip: true,
                        Overwrite: false,
                        SourceSnapshot: sourceSnapshot,
                        DestinationSnapshot: destinationSnapshot));
                    return true;
                }
                renameSameDirectoryToAll = decision == FileOperationSameDirectoryCopyDecision.CopyWithUniqueNameForAll;
            }

            string uniquePath = FileOperationService.GetUniquePath(destinationPath);
            actions.Add(new PlannedFileOperation(
                sourcePath,
                uniquePath,
                Skip: false,
                Overwrite: false,
                SourceSnapshot: sourceSnapshot,
                DestinationSnapshot: TransferPathSnapshot.Capture(uniquePath)));
            return true;
        }

        // 既存directory mergeはPaste専用dialog（isCut文言 + ApplyToAll）
        if (ReparsePointHelper.Exists(destinationPath)
            && FileOperationService.IsDirectoryContainerPath(sourcePath)
            && FileOperationService.IsDirectoryContainerPath(destinationPath))
        {
            FileOperationDirectoryMergePolicy merge;
            if (pasteMergeApplyToAll != null)
            {
                merge = pasteMergeApplyToAll.Policy switch
                {
                    DirectoryMergePolicy.Merge => FileOperationDirectoryMergePolicy.Merge,
                    DirectoryMergePolicy.Skip => FileOperationDirectoryMergePolicy.Skip,
                    _ => FileOperationDirectoryMergePolicy.Cancel
                };
            }
            else
            {
                FileOperationPasteDirectoryMergeAnswer mergeAnswer =
                    ui.ChoosePasteDirectoryMerge(sourcePath, destinationPath, isCut, ref pasteMergeApplyToAll);
                merge = mergeAnswer.Policy switch
                {
                    FileOperationDirectoryMergeAnswer.Merge => FileOperationDirectoryMergePolicy.Merge,
                    FileOperationDirectoryMergeAnswer.Skip => FileOperationDirectoryMergePolicy.Skip,
                    _ => FileOperationDirectoryMergePolicy.Cancel
                };
            }

            if (merge == FileOperationDirectoryMergePolicy.Cancel)
            {
                return false;
            }
            if (merge == FileOperationDirectoryMergePolicy.Skip)
            {
                actions.Add(new PlannedFileOperation(
                    sourcePath,
                    destinationPath,
                    Skip: true,
                    Overwrite: false,
                    IsDirectory: true,
                    IsDirectoryMergeRoot: true,
                    SourceSnapshot: sourceSnapshot,
                    DestinationSnapshot: destinationSnapshot));
                return true;
            }

            IReadOnlyList<DirectoryCopyPlanEntry> mergePlan = FileOperationService.BuildDirectoryCopyPlan(sourcePath, destinationPath);
            var sourceDirectories = new List<TransferSourceDirectoryIdentity>();
            bool sourceDirectoryCaptureComplete = true;
            if (isCut)
            {
                try
                {
                    sourceDirectories.Add(new TransferSourceDirectoryIdentity(
                        Path.GetFullPath(sourcePath),
                        TransferExecutionPort.CaptureTransferDirectoryObjectIdentity(sourcePath)));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    sourceDirectoryCaptureComplete = false;
                }
                foreach (DirectoryCopyPlanEntry directoryEntry in mergePlan.Where(entry => entry.IsDirectory))
                {
                    if (directoryEntry.SourceDirectoryIdentity is null)
                    {
                        sourceDirectoryCaptureComplete = false;
                        continue;
                    }
                    sourceDirectories.Add(new TransferSourceDirectoryIdentity(
                        Path.GetFullPath(directoryEntry.SourcePath),
                        directoryEntry.SourceDirectoryIdentity));
                }
            }
            actions.Add(new PlannedFileOperation(
                sourcePath,
                destinationPath,
                Skip: false,
                Overwrite: false,
                IsDirectory: true,
                IsDirectoryMergeRoot: true,
                MergeSourceDirectories: sourceDirectories,
                MergeSourceDirectoryCaptureComplete: sourceDirectoryCaptureComplete,
                SourceSnapshot: sourceSnapshot,
                DestinationSnapshot: destinationSnapshot));
            foreach (DirectoryCopyPlanEntry entry in mergePlan)
            {
                if (entry.IsDirectory)
                {
                    actions.Add(new PlannedFileOperation(
                        entry.SourcePath,
                        entry.DestinationPath,
                        Skip: false,
                        Overwrite: false,
                        IsDirectory: true,
                        IsDirectoryMergeRoot: false,
                        SourceSnapshot: TransferPathSnapshot.Capture(entry.SourcePath),
                        DestinationSnapshot: TransferPathSnapshot.Capture(entry.DestinationPath)));
                    continue;
                }

                string childDestination = entry.DestinationPath;
                if (!TryPlanActionPaste(
                        entry.SourcePath,
                        ref childDestination,
                        isCut,
                        ui,
                        ref pasteCollisionApplyToAll,
                        out PlannedFileOperation childAction,
                        allowDirectoryMerge: false))
                {
                    return false;
                }
                actions.Add(childAction);
            }
            return true;
        }

        string effectiveDestination2 = destinationPath;
        if (!TryPlanActionPaste(sourcePath, ref effectiveDestination2, isCut, ui, ref pasteCollisionApplyToAll, out PlannedFileOperation action2))
        {
            return false;
        }
        actions.Add(action2);
        return true;
    }

    /// <summary>
    /// Paste専用のsingle action planニング。PasteCollisionDialogを使用してisCut文言とApplyToAll情報を保持する。
    /// </summary>
    private bool TryPlanActionPaste(
        string sourcePath,
        ref string destinationPath,
        bool isCut,
        IFileOperationUiPort ui,
        ref CopyCollisionDecision? applyToAllDecision,
        out PlannedFileOperation action,
        bool allowDirectoryMerge = true)
    {
        action = new PlannedFileOperation(
            sourcePath,
            destinationPath,
            Skip: false,
            Overwrite: false,
            IsDirectory: FileOperationService.IsDirectoryContainerPath(sourcePath),
            SourceSnapshot: TransferPathSnapshot.Capture(sourcePath),
            DestinationSnapshot: TransferPathSnapshot.Capture(destinationPath));
        if (string.Equals(
                Path.GetFullPath(sourcePath),
                Path.GetFullPath(destinationPath),
                StringComparison.OrdinalIgnoreCase))
        {
            action = action with { Skip = true };
            return true;
        }
        if (!ReparsePointHelper.Exists(destinationPath))
        {
            return true;
        }

        bool sourceIsDirectory = FileOperationService.IsDirectoryContainerPath(sourcePath);
        bool destinationIsDirectory = FileOperationService.IsDirectoryContainerPath(destinationPath);
        if (sourceIsDirectory != destinationIsDirectory)
        {
            ui.ShowTypeMismatchConflict(destinationPath);
            action = action with { Skip = true };
            return true;
        }

        if (allowDirectoryMerge && sourceIsDirectory && destinationIsDirectory)
        {
            // directoryはTryPlanActionsPasteで既に処理済みのため、ここではSkipとして扱う
            action = action with { Skip = true };
            return true;
        }

        // Paste専用collision dialog（PasteCollisionDialog）を使用
        FileOperationCollisionPolicy policy;
        if (applyToAllDecision != null)
        {
            policy = applyToAllDecision.Policy switch
            {
                CopyCollisionPolicy.Skip => FileOperationCollisionPolicy.Skip,
                CopyCollisionPolicy.Overwrite => FileOperationCollisionPolicy.Overwrite,
                CopyCollisionPolicy.RenameCopy => FileOperationCollisionPolicy.RenameCopy,
                CopyCollisionPolicy.NewerOnly => FileOperationCollisionPolicy.NewerOnly,
                _ => FileOperationCollisionPolicy.Cancel
            };
        }
        else
        {
            bool allowRename = !isCut;
            FileOperationPasteCollisionAnswer pasteAnswer =
                ui.ChoosePasteCollision(sourcePath, destinationPath, allowRename, isCut, ref applyToAllDecision);
            policy = pasteAnswer.Policy switch
            {
                FileOperationCollisionAnswer.Skip => FileOperationCollisionPolicy.Skip,
                FileOperationCollisionAnswer.Overwrite => FileOperationCollisionPolicy.Overwrite,
                FileOperationCollisionAnswer.RenameCopy => FileOperationCollisionPolicy.RenameCopy,
                FileOperationCollisionAnswer.NewerOnly => FileOperationCollisionPolicy.NewerOnly,
                _ => FileOperationCollisionPolicy.Cancel
            };
        }

        switch (policy)
        {
            case FileOperationCollisionPolicy.Skip:
                action = action with { Skip = true };
                return true;
            case FileOperationCollisionPolicy.Overwrite:
                action = action with { Overwrite = true };
                return true;
            case FileOperationCollisionPolicy.RenameCopy:
                destinationPath = FileOperationService.GetUniquePath(destinationPath);
                action = action with
                {
                    DestinationPath = destinationPath,
                    DestinationSnapshot = TransferPathSnapshot.Capture(destinationPath)
                };
                return true;
            case FileOperationCollisionPolicy.NewerOnly:
                if (File.GetLastWriteTimeUtc(sourcePath) <= File.GetLastWriteTimeUtc(destinationPath))
                {
                    action = action with { Skip = true };
                }
                else
                {
                    action = action with { Overwrite = true };
                }
                return true;
            default:
                return false;
        }
    }

    private bool TryPlanAction(
        string sourcePath,
        ref string destinationPath,
        bool isMove,
        IFileOperationUiPort ui,
        ref CopyCollisionDecision? applyToAllDecision,
        ref DirectoryMergeDecision? directoryMergeApplyToAll,
        out PlannedFileOperation action,
        bool allowDirectoryMerge = true,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        bool sourceIsDirectory = FileOperationService.IsDirectoryContainerPath(sourcePath);
        action = new PlannedFileOperation(
            sourcePath,
            destinationPath,
            Skip: false,
            Overwrite: false,
            IsDirectory: sourceIsDirectory);
        if (string.Equals(
                Path.GetFullPath(sourcePath),
                Path.GetFullPath(destinationPath),
                StringComparison.OrdinalIgnoreCase))
        {
            action = action with { Skip = true };
            return true;
        }
        if (!ReparsePointHelper.Exists(destinationPath))
        {
            return true;
        }

        bool destinationIsDirectory = FileOperationService.IsDirectoryContainerPath(destinationPath);
        if (sourceIsDirectory != destinationIsDirectory)
        {
            ui.ShowTypeMismatchConflict(destinationPath);
            action = action with { Skip = true };
            return true;
        }

        if (allowDirectoryMerge && sourceIsDirectory && destinationIsDirectory)
        {
            FileOperationDirectoryMergePolicy merge = ui.ChooseDirectoryMerge(sourcePath, destinationPath, isMove, ref directoryMergeApplyToAll) switch
            {
                FileOperationDirectoryMergeAnswer.Skip => FileOperationDirectoryMergePolicy.Skip,
                FileOperationDirectoryMergeAnswer.Merge => FileOperationDirectoryMergePolicy.Merge,
                _ => FileOperationDirectoryMergePolicy.Cancel
            };
            if (merge == FileOperationDirectoryMergePolicy.Cancel)
            {
                return false;
            }
            action = action with { Skip = merge == FileOperationDirectoryMergePolicy.Skip };
            return true;
        }

        FileOperationCollisionPolicy policy;
        if (applyToAllDecision != null)
        {
            policy = applyToAllDecision.Policy switch
            {
                CopyCollisionPolicy.Skip => FileOperationCollisionPolicy.Skip,
                CopyCollisionPolicy.Overwrite => FileOperationCollisionPolicy.Overwrite,
                CopyCollisionPolicy.RenameCopy when !isMove => FileOperationCollisionPolicy.RenameCopy,
                CopyCollisionPolicy.NewerOnly => FileOperationCollisionPolicy.NewerOnly,
                _ => FileOperationCollisionPolicy.Cancel
            };
        }
        else
        {
            cancellationToken.ThrowIfCancellationRequested();
            FileOperationCollisionAnswer answer = ui.ChooseCollision(sourcePath, destinationPath, allowRename: !isMove, isMove, ref applyToAllDecision);
            policy = answer switch
            {
                FileOperationCollisionAnswer.Skip => FileOperationCollisionPolicy.Skip,
                FileOperationCollisionAnswer.Overwrite => FileOperationCollisionPolicy.Overwrite,
                FileOperationCollisionAnswer.RenameCopy => FileOperationCollisionPolicy.RenameCopy,
                FileOperationCollisionAnswer.NewerOnly => FileOperationCollisionPolicy.NewerOnly,
                _ => FileOperationCollisionPolicy.Cancel
            };
        }
        switch (policy)
        {
            case FileOperationCollisionPolicy.Skip:
                action = action with { Skip = true };
                return true;
            case FileOperationCollisionPolicy.Overwrite:
                action = action with { Overwrite = true };
                return true;
            case FileOperationCollisionPolicy.RenameCopy:
                destinationPath = FileOperationService.GetUniquePath(destinationPath);
                action = action with { DestinationPath = destinationPath };
                return true;
            case FileOperationCollisionPolicy.NewerOnly:
                cancellationToken.ThrowIfCancellationRequested();
                if (File.GetLastWriteTimeUtc(sourcePath) <= File.GetLastWriteTimeUtc(destinationPath))
                {
                    action = action with { Skip = true };
                }
                else
                {
                    action = action with { Overwrite = true };
                }
                return true;
            default:
                return false;
        }
    }

    private OperationStartReservation? TryReserveOperationStart(
        Guid? transferTaskId = null,
        TransferQueueTaskOrigin? transferTaskOrigin = null)
    {
        if (_fileState.IsBusy)
        {
            return null;
        }

        var reservation = new OperationStartReservation
        {
            TransferTaskId = transferTaskId,
            TransferTaskOrigin = transferTaskOrigin
        };
        if (Interlocked.CompareExchange(ref _operationStartReservation, reservation, null) != null)
        {
            return null;
        }

        if (_fileState.IsBusy)
        {
            Interlocked.CompareExchange(ref _operationStartReservation, null, reservation);
            return null;
        }

        return reservation;
    }

    private void ReleaseOperationStartReservation(
        OperationStartReservation reservation,
        IFileOperationUiPort ui)
    {
        if (!ReferenceEquals(
            Interlocked.CompareExchange(ref _operationStartReservation, null, reservation),
            reservation))
        {
            return;
        }

        TryRefreshOperationUi(ui);
        reservation.Completion.TrySetResult(null);
    }

    private static void TryRefreshOperationUi(IFileOperationUiPort ui)
    {
        try { ui.RefreshOperationUi(); }
        catch (Exception ex) { LogService.Error("File operation UI refresh failed.", ex); }
    }

    private static void TryClearOperationProgress(IFileOperationUiPort ui)
    {
        try { ui.ClearOperationProgress(); }
        catch (Exception ex) { LogService.Error("File operation progress clear failed.", ex); }
    }

    private static void TryShowUnexpectedError(IFileOperationUiPort ui, string operation, Exception ex)
    {
        try { ui.ShowUnexpectedError(operation, ex); }
        catch (Exception uiException) { LogService.Error("File operation error dialog failed.", uiException); }
    }

    private CancellationToken BeginOperation(string operationName, bool canCancel = true)
    {
        _fileState.Ui.Reset();
        _fileState.IsClipboardBusy = true;
        _fileState.Ui.Cts = new CancellationTokenSource();
        _fileState.Ui.CanCancel = canCancel;
        _fileState.Ui.ActiveOperationName = operationName;
        return _fileState.Ui.Cts.Token;
    }

    private void EndOperation(IFileOperationUiPort ui, string message, bool transferQueueOperation = false)
    {
        try
        {
            if (transferQueueOperation)
            {
                ui.ObserveTransferOperationCompleted(message);
            }
            else
            {
                ui.CompleteOperation(message);
            }
        }
        finally
        {
            _fileState.Ui.Reset();
            _fileState.IsClipboardBusy = false;
            ui.RefreshOperationUi();
        }
    }

    private void NotifyTransferQueueCompletion(Guid taskId, int attempt)
    {
        if (_transferQueue.TryTakeCompletionCallback(taskId, attempt, out Action? callback))
        {
            NotifyCompletion(callback);
        }
    }

    private static void NotifyCompletion(Action? completionCallback)
    {
        if (completionCallback == null)
        {
            return;
        }

        try
        {
            completionCallback();
        }
        catch (Exception ex)
        {
            LogService.Error("FileOperation completion callback failed.", ex);
        }
    }

    private SelectionResult ResolveSelection(SelectionResult? snapshot, IFileOperationUiPort ui)
    {
        if (snapshot != null)
        {
            return snapshot;
        }

        FileOperationSelectionContext context = ui.ReadSelectionContext();
        return _selection.Resolve(context.CurrentPath, context.IsParentEntry);
    }

    private FileOperationCommandRequest CaptureOperationOrigin(
        FileOperationCommandRequest request,
        IFileOperationUiPort ui)
    {
        if (request.Origin.HasValue)
        {
            return request;
        }

        BrowserTabState? activeTab = _browser.Workspace.ActiveTabSnapshot;
        FileOperationSelectionContext selectionContext = ui.ReadSelectionContext();
        SelectionResult resolvedSelection = request.SelectionSnapshot ?? ResolveSelection(null, ui);
        var selectionSnapshot = new SelectionResult(
            resolvedSelection.FullPaths,
            resolvedSelection.HasMarkedSelection);
        IReadOnlyList<string> markedPaths = _selection.Snapshot().ToList();
        var origin = new FileOperationOriginSnapshot(
            _browser.Workspace.ActiveCategoryId,
            activeTab?.Id ?? Guid.Empty,
            activeTab?.CurrentPath ?? _browser.CurrentPath,
            activeTab?.IsReadOnly == true,
            selectionSnapshot,
            markedPaths,
            selectionContext);
        return request with
        {
            SelectionSnapshot = selectionSnapshot,
            Origin = origin
        };
    }

    private static FileOperationOriginSnapshot CloneOrigin(FileOperationOriginSnapshot origin)
        => origin with
        {
            Selection = new SelectionResult(origin.Selection.FullPaths.ToArray(), origin.Selection.HasMarkedSelection),
            MarkedPaths = Array.AsReadOnly(origin.MarkedPaths.ToArray())
        };

    private static FileOperationCommandRequest CaptureExternalDropImportDestination(
        FileOperationCommandRequest request)
    {
        if (request.Kind != FileOperationCommandKind.ExternalDropImport || request.ExternalDropImport is not { } import)
        {
            return request;
        }

        string? destinationDirectory = request.Origin?.CurrentPath;
        return request with
        {
            DestinationDirectory = destinationDirectory,
            ExternalDropImport = import with { DestinationDirectory = destinationDirectory }
        };
    }

    private string CurrentOperationPath =>
        _activeOperationOrigin?.CurrentPath ?? _browser.CurrentPath;

    private bool IsOperationOriginCurrentTab()
    {
        if (_activeOperationOrigin is not { } origin || origin.TabId == Guid.Empty)
        {
            return true;
        }

        BrowserTabState? activeTab = _browser.Workspace.ActiveTabSnapshot;
        return activeTab?.Id == origin.TabId &&
            string.Equals(
                _browser.Workspace.ActiveCategoryId,
                origin.CategoryId,
                StringComparison.OrdinalIgnoreCase);
    }

    private bool IsOperationOriginCurrentView()
    {
        if (!IsOperationOriginCurrentTab() || _activeOperationOrigin is not { } origin || origin.TabId == Guid.Empty)
        {
            return IsOperationOriginCurrentTab();
        }

        BrowserTabState? activeTab = _browser.Workspace.ActiveTabSnapshot;
        return activeTab != null && string.Equals(
            NavigationService.NormalizeDirectoryForCompare(activeTab.CurrentPath),
            NavigationService.NormalizeDirectoryForCompare(origin.CurrentPath),
            StringComparison.OrdinalIgnoreCase);
    }

    private bool TryResolveMultiMarkSelectionAction(
        string operationName,
        string cancelStatusMessage,
        SelectionResult selection,
        IFileOperationUiPort ui,
        out SelectionResult effectiveSelection,
        FileOperationOriginSnapshot? originOverride = null)
    {
        effectiveSelection = selection;
        if (!selection.HasMarkedSelection || selection.Count <= 1)
        {
            return true;
        }

        FileOperationOriginSnapshot? origin = originOverride ?? _activeOperationOrigin;
        FileOperationSelectionContext context = origin?.SelectionContext ?? ui.ReadSelectionContext();
        IReadOnlyList<string> markedPaths = origin?.MarkedPaths ?? _selection.Snapshot();
        if (markedPaths.Count <= 1 ||
            context.IsParentEntry ||
            string.IsNullOrWhiteSpace(context.CurrentPath) ||
            markedPaths.Contains(context.CurrentPath, StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        string currentDirectory = origin?.CurrentPath ?? _browser.CurrentPath;
        if (string.IsNullOrWhiteSpace(currentDirectory))
        {
            currentDirectory = Path.GetDirectoryName(context.CurrentPath) ?? string.Empty;
        }

        string normalizedCurrentDirectory = NavigationService.NormalizeDirectoryForCompare(currentDirectory);
        bool hasMarkedPathOutsideCurrentDirectory = markedPaths.Any(path =>
        {
            string? parentDirectory = Path.GetDirectoryName(path);
            return !string.Equals(
                NavigationService.NormalizeDirectoryForCompare(parentDirectory ?? string.Empty),
                normalizedCurrentDirectory,
                StringComparison.OrdinalIgnoreCase);
        });
        if (!string.IsNullOrWhiteSpace(currentDirectory) && !hasMarkedPathOutsideCurrentDirectory)
        {
            _ = ShouldBypassRecentMultiMarkIntent();
            return true;
        }

        string currentName = string.IsNullOrWhiteSpace(context.CurrentName)
            ? Path.GetFileName(context.CurrentPath)
            : context.CurrentName;
        FileOperationMultiMarkSelectionAction action = ui.ChooseMultiMarkSelection(
            operationName,
            currentName,
            selection.Count);
        switch (action)
        {
            case FileOperationMultiMarkSelectionAction.CurrentOnly:
                effectiveSelection = new SelectionResult(new[] { context.CurrentPath }, false);
                return true;
            case FileOperationMultiMarkSelectionAction.MarkedAll:
                return true;
            default:
                ui.ShowStatus(cancelStatusMessage);
                return false;
        }
    }

    private bool ShouldBypassRecentMultiMarkIntent()
    {
        if (!_selection.RecentMultiMarkIntentActive ||
            string.IsNullOrWhiteSpace(_browser.CurrentPath) ||
            !string.Equals(
                _selection.RecentMultiMarkIntentDirectory,
                NavigationService.NormalizeDirectoryForCompare(_browser.CurrentPath),
                StringComparison.OrdinalIgnoreCase) ||
            _selection.RecentMultiMarkIntentCursorIndex != _browser.CursorIndex)
        {
            if (_selection.RecentMultiMarkIntentActive)
            {
                _selection.ClearRecentMultiMarkIntent();
            }
            return false;
        }

        IReadOnlyList<string> currentMarks = _selection.Snapshot()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(static path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (!currentMarks.SequenceEqual(
                _selection.RecentMultiMarkIntentMarkedPaths,
                StringComparer.OrdinalIgnoreCase))
        {
            _selection.ClearRecentMultiMarkIntent();
            return false;
        }

        return true;
    }

    private int RemoveMarksAfterFileOperation(IEnumerable<string> paths)
    {
        if (_activeTransferQueueOriginTargets is { Count: > 0 } originTargets)
        {
            HashSet<string> successful = paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
            int totalRemoved = 0;
            bool currentTabChanged = false;
            foreach (IGrouping<(string CategoryId, Guid TabId), (TransferQueueDraftTarget Target, FileOperationOriginSnapshot Origin)> group in originTargets
                .Where(target => successful.Contains(target.SourcePath))
                .SelectMany(target => target.AllOrigins()
                    .Where(origin => origin.IsMarked && origin.Origin is not null)
                    .Select(origin => (Target: target, Origin: origin.Origin!.Value)))
                .GroupBy(value => (value.Origin.CategoryId, value.Origin.TabId)))
            {
                FileOperationOriginSnapshot draftOrigin = group.First().Origin;
                string[] draftMarkedTargets = group.Select(value => value.Target.SourcePath)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if (draftMarkedTargets.Length == 0 || draftOrigin.TabId == Guid.Empty)
                {
                    continue;
                }

                BrowserTabState? activeTab = _browser.Workspace.ActiveTabSnapshot;
                bool isCurrentTab = activeTab?.Id == draftOrigin.TabId
                    && string.Equals(_browser.Workspace.ActiveCategoryId, draftOrigin.CategoryId, StringComparison.OrdinalIgnoreCase);
                int draftRemoved = isCurrentTab
                    ? _selection.RemoveRange(draftMarkedTargets)
                    : _browser.Workspace.RemoveMarksFromTab(_settings.Value.Session, draftOrigin.CategoryId, draftOrigin.TabId, draftMarkedTargets);
                totalRemoved += draftRemoved;
                currentTabChanged |= isCurrentTab && draftRemoved > 0;
            }

            if (currentTabChanged)
            {
                InvalidateBrowserMarkState();
            }
            return totalRemoved;
        }

        string[] markedTargets = paths
            .Where(path => _activeOperationOrigin == null ||
                _activeOperationOrigin.Value.MarkedPaths.Contains(path, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (markedTargets.Length == 0)
        {
            return 0;
        }

        int removed = IsOperationOriginCurrentTab()
            ? _selection.RemoveRange(markedTargets)
            : _activeOperationOrigin is { } origin
                ? _browser.Workspace.RemoveMarksFromTab(
                    _settings.Value.Session,
                    origin.CategoryId,
                    origin.TabId,
                    markedTargets)
                : 0;
        if (removed == 0)
        {
            return 0;
        }

        if (IsOperationOriginCurrentTab())
        {
            InvalidateBrowserMarkState();
        }
        return removed;
    }

    private int ClearMarksAfterFileOperation()
    {
        IEnumerable<string> paths = _activeOperationOrigin?.MarkedPaths ?? _selection.Snapshot();
        return RemoveMarksAfterFileOperation(paths);
    }

    private void InvalidateBrowserMarkState()
    {
        _selection.InvalidateMarkSummaryCache();
        _selection.ClearRecentMultiMarkIntent();
        _selection.SetPendingEscExitPersistedMarks(null);
        if (ReferenceEquals(_browser.Selection, _selection))
        {
            _browser.Workspace.SyncActiveTabMarks(_selection.Snapshot());
        }
    }

    private readonly record struct PlannedFileOperation(
        string SourcePath,
        string DestinationPath,
        bool Skip,
        bool Overwrite,
        bool IsDirectory = false,
        bool IsDirectoryMergeRoot = false,
        IReadOnlyList<TransferSourceDirectoryIdentity>? MergeSourceDirectories = null,
        bool MergeSourceDirectoryCaptureComplete = true,
        TransferPathSnapshot? DestinationSnapshot = null,
        TransferPathSnapshot? SourceSnapshot = null);
}
