using System.Drawing;
using MidFD.Commands;
using MidFD.Dialogs;
using MidFD.Runtime;
using MidFD.Services;

namespace MidFD;

public partial class MainForm
{
    private enum TransferPresentationRecoveryTarget
    {
        None,
        Manager,
        Compact,
        History
    }

    private enum TransferQueuePresentationIntent
    {
        Automatic,
        Manager,
        ManagerHidden,
        Compact,
        CompactHidden
    }

    private enum TransferQueueStatusAction
    {
        None,
        RestoreManager,
        RestoreCompact,
        OpenManager,
        OpenHistory
    }

    private readonly record struct TransferQueueStatusPresentation(
        bool Visible,
        string Text,
        string ToolTipText,
        bool IsLink,
        Color LinkColor,
        TransferQueueStatusAction Action,
        TransferQueueInitialSection? Section = null,
        Guid? TaskId = null,
        bool OpenHistoryDetails = false);

    private FileOperationProgressDialog? _transferQueueManagerDialog;
    private TransferCompactProgressDialog? _transferCompactProgressDialog;
    private System.Windows.Forms.Timer? _transferCompactPresentationTimer;
    private bool _transferQueueWasActive;
    private long _transferCompactPresentationGeneration;
    private TransferQueuePresentationIntent _transferPresentationIntent;
    private Guid? _hiddenCompactTaskId;
    private int? _hiddenCompactTaskAttempt;
    private TransferQueueInitialSection? _hiddenManagerSection;
    private Guid? _hiddenManagerTaskId;
    private int? _hiddenManagerTaskAttempt;
    private bool _hiddenManagerTaskWasActive;
    private readonly HashSet<Guid> _handledCompactStartRequests = new();
    private TransferQueueTaskView? _lastTransferResult;
    private DateTimeOffset _lastTransferResultCompletedAt;
    private (Guid TaskId, int Attempt)? _pendingOrdinaryTransferEscapeConfirmation;
    private bool _showingOrdinaryTransferEscapeConfirmation;
    private int _activeTransferConfirmationDialogDepth;

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;

    internal IWin32Window ResolveTransferConfirmationOwner()
    {
        if (_transferCompactProgressDialog is { IsDisposed: false, Visible: true } compact
            && compact.WindowState != FormWindowState.Minimized)
        {
            return compact;
        }

        return this;
    }

    private T RunWithTransferConfirmationDialog<T>(Func<IWin32Window, T> showDialog)
    {
        _activeTransferConfirmationDialogDepth++;
        try
        {
            return showDialog(ResolveTransferConfirmationOwner());
        }
        finally
        {
            _activeTransferConfirmationDialogDepth--;
        }
    }

    private void PlaceCompactBelowActiveConfirmationIfNeeded(TransferCompactProgressDialog compact)
    {
        if (_activeTransferConfirmationDialogDepth <= 0
            || compact.IsDisposed
            || !compact.Visible
            || !compact.IsHandleCreated)
        {
            return;
        }

        Form? activeModal = Form.ActiveForm;
        if (activeModal is not null
            && !ReferenceEquals(activeModal, this)
            && !ReferenceEquals(activeModal, compact)
            && !activeModal.IsDisposed
            && activeModal.Visible
            && activeModal.IsHandleCreated)
        {
            SetWindowPos(compact.Handle, activeModal.Handle, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
        }
    }

    private bool IsCompactPresentationSuppressed => _transferPresentationIntent is
        TransferQueuePresentationIntent.Manager or
        TransferQueuePresentationIntent.ManagerHidden or
        TransferQueuePresentationIntent.CompactHidden;

    IReadOnlyList<TransferQueueDraftExecutionInput> IFileOperationUiPort.ReadTransferQueueDraftExecutionInputs(
        IReadOnlyList<Guid> taskIds)
        => _transferQueueManagerDialog?.GetDraftExecutionInputs(taskIds)
            ?? Array.Empty<TransferQueueDraftExecutionInput>();

    bool IFileOperationUiPort.TryReadTransferQueueDraftExecutionInputs(
        IReadOnlyList<Guid> taskIds,
        out IReadOnlyList<TransferQueueDraftExecutionInput> inputs)
    {
        if (_transferQueueManagerDialog is { IsDisposed: false } manager)
        {
            return manager.TryGetDraftExecutionInputs(taskIds, out inputs);
        }
        inputs = Array.Empty<TransferQueueDraftExecutionInput>();
        return true;
    }

    private void ShowTransferQueueDialog(
        bool explicitRestore,
        TransferQueueInitialSection? initialSection = null,
        Guid? selectedTaskId = null,
        bool openHistoryDetails = false,
        bool preserveExistingView = false)
    {
        IReadOnlyList<TransferQueueTaskView> tasks = _fileOperationApplicationCoordinator.TransferQueueManagerSnapshot;
        FileOperationProgressDialog dialog = EnsureTransferQueueManagerDialog();
        bool alreadyVisible = dialog.Visible;
        bool hasTargetedOpen = initialSection.HasValue || selectedTaskId.HasValue || openHistoryDetails;

        _transferPresentationIntent = TransferQueuePresentationIntent.Manager;
        _hiddenManagerSection = null;
        _hiddenManagerTaskId = null;
        _hiddenManagerTaskAttempt = null;
        _hiddenManagerTaskWasActive = false;
        _hiddenCompactTaskId = null;
        _hiddenCompactTaskAttempt = null;
        if (_fileOperationApplicationCoordinator.HasActiveManagerTransferTasks)
        {
            _transferQueueWasActive = true;
            StopTransferCompactPresentationTimer();
            _transferCompactProgressDialog?.Hide();
        }

        // Apply the same snapshot that determines the initial section before the dialog consumes
        // a pending task selection. This avoids rendering against the previous snapshot.
        dialog.UpdateTransferQueue(tasks);
        if ((!alreadyVisible && !preserveExistingView) || hasTargetedOpen)
        {
            TransferQueueInitialSection selectedSection = initialSection ?? ResolveTransferQueueInitialSection(tasks);
            Guid? initialTaskId = openHistoryDetails ? null : selectedTaskId;
            TransferQueueTaskView[] stoppedTasks = tasks
                .Where(task => task.Status == TransferQueueTaskStatus.Stopped)
                .ToArray();
            if (!hasTargetedOpen && selectedSection == TransferQueueInitialSection.Running && stoppedTasks.Length == 1)
            {
                initialTaskId = stoppedTasks[0].Id;
            }

            dialog.SetInitialSection(
                selectedSection,
                initialTaskId,
                explicitlySelected: true,
                preserveSelection: !hasTargetedOpen);
            if (openHistoryDetails && selectedTaskId is { } historyId)
            {
                dialog.TryOpenHistoryDetails(historyId);
            }
        }
        if (dialog.WindowState == FormWindowState.Minimized)
        {
            dialog.WindowState = FormWindowState.Normal;
        }
        if (!dialog.Visible)
        {
            PositionFileOperationProgressDialog(dialog);
            dialog.Show(this);
        }
        // A transfer Manager minimized into the recovery status is hidden by its size-change
        // handler. Restore again after Show, because the native minimized placement can be
        // reapplied when a hidden minimized form is shown.
        if (dialog.WindowState == FormWindowState.Minimized)
        {
            dialog.WindowState = FormWindowState.Normal;
        }
        if (explicitRestore)
        {
            if (_fileOperationApplicationCoordinator.HasActiveTransferTasks)
            {
                _transferQueueWasActive = true;
                StopTransferCompactPresentationTimer();
                _transferCompactProgressDialog?.Hide();
            }
            dialog.BringToFront();
            dialog.Activate();
            if (dialog.Visible && dialog.WindowState != FormWindowState.Minimized)
            {
                _transferPresentationIntent = TransferQueuePresentationIntent.Manager;
                _hiddenCompactTaskId = null;
                _hiddenCompactTaskAttempt = null;
            }
        }
        ApplyTransferQueueSnapshot(_fileOperationApplicationCoordinator.TransferQueueSnapshot, alreadyUpdatedManager: dialog);
    }

    internal static TransferQueueInitialSection ResolveTransferQueueInitialSection(
        IReadOnlyList<TransferQueueTaskView> tasks)
    {
        if (tasks.Any(task => task.Status == TransferQueueTaskStatus.Stopped)
            || tasks.Any(task => task.Status is TransferQueueTaskStatus.Running or TransferQueueTaskStatus.Queued))
        {
            return TransferQueueInitialSection.Running;
        }
        if (tasks.Any(task => task.Status == TransferQueueTaskStatus.Registered))
        {
            return TransferQueueInitialSection.Registered;
        }
        return tasks.Any(IsTransferTerminal)
            ? TransferQueueInitialSection.History
            : TransferQueueInitialSection.Registered;
    }

    private FileOperationProgressDialog EnsureTransferQueueManagerDialog()
    {
        if (_transferQueueManagerDialog is { IsDisposed: false } existing)
        {
            return existing;
        }

        FileOperationProgressDialog dialog = new(
            requestCancel: null,
            canCancel: false,
            cancelTask: (taskId, attempt) => _ = ExecuteCommandFromUi(
                CommandIds.AppCancelTransferQueueTask,
                new CommandExecutionContext
                {
                    Scope = CommandScope.Global,
                    Source = "TransferQueue.Manager.Cancel",
                    TransferQueueTaskId = taskId,
                    TransferQueueAttempt = attempt
                }),
            requestStopForEscape: (taskId, attempt) => _ = ExecuteCommandFromUi(
                CommandIds.AppCancelTransferQueueTask,
                new CommandExecutionContext
                {
                    Scope = CommandScope.Global,
                    Source = "TransferQueue.Manager.EscapeStop",
                    TransferQueueTaskId = taskId,
                    TransferQueueAttempt = attempt,
                    TransferQueueStopRequiresDecision = true
                }),
            requestEscapeAbort: (taskId, attempt) => ExecuteCommandFromUi(
                CommandIds.AppAbortTransferQueueTask,
                new CommandExecutionContext
                {
                    Scope = CommandScope.Global,
                    Source = "TransferQueue.Manager.EscapeAbort",
                    TransferQueueTaskId = taskId,
                    TransferQueueAttempt = attempt
                }),
            retryTask: (taskId, attempt) => _ = ExecuteCommandFromUi(
                CommandIds.AppRetryTransferQueueTask,
                new CommandExecutionContext
                {
                    Scope = CommandScope.Global,
                    Source = "TransferQueue.Manager.Retry",
                    TransferQueueTaskId = taskId,
                    TransferQueueAttempt = attempt
                }),
            sendToBackground: SuppressTransferQueuePresentation,
            executeDraftCommand: (commandId, draftContext) => _ = ExecuteCommandFromUi(
                commandId,
                new CommandExecutionContext
                {
                    Scope = CommandScope.Global,
                    Source = "TransferQueue.Manager.Registered",
                    TransferQueueDraft = draftContext
                }),
            executeDraftCommandWithResult: (commandId, draftContext) => ExecuteCommandFromUi(
                commandId,
                new CommandExecutionContext
                {
                    Scope = CommandScope.Global,
                    Source = "TransferQueue.Manager.Registered",
                    TransferQueueDraft = draftContext
                }),
            selectTransferDestination: (owner, currentPath) => QuickAccessDialog.SelectDestination(
                owner,
                _browserApplicationCoordinator.Workspace.QuickAccessSnapshot,
                currentPath),
            readTransferQueue: () => _fileOperationApplicationCoordinator.TransferQueueSnapshot,
            deleteRegisteredDrafts: draftContext => ExecuteCommandFromUi(
                draftContext.StoppedAttempts is { Count: > 0 }
                    ? CommandIds.AppDiscardStoppedTransfers
                    : CommandIds.AppTransferQueueDraftDelete,
                new CommandExecutionContext
                {
                    Scope = CommandScope.Global,
                    Source = "TransferQueue.Manager.Registered",
                    TransferQueueDraft = draftContext
                }),
            returnFocusToBrowser: ReturnFocusToBrowserAfterTransferRegistration,
            tryGetDraftSession: (taskId, returnTarget) =>
                _fileOperationApplicationCoordinator.TryGetDraftSession(
                    taskId,
                    returnTarget,
                    out TransferRegistrationInputSession? session)
                    ? session
                    : null);
        dialog.SetTransferQueueMode(enabled: true);
        dialog.NewRegistrationRequested += (_, _) => _ = ExecuteCommandFromUi(
            CommandIds.FileCopyRegister,
            new CommandExecutionContext
            {
                Scope = CommandScope.Global,
                Source = "TransferQueue.NewRegistration",
                TransferQueueDraft = new TransferQueueDraftCommandContext(
                    CreateNewDraft: true,
                    ReturnTarget: TransferRegistrationReturnTarget.TransferQueueManager)
            });
        dialog.ExternalTargetsDropped += (_, args) =>
        {
            if (args.TaskId is { } activeEditTaskId
                && dialog.TryAppendExternalTargetsToActiveEditor(activeEditTaskId, args.DraftGeneration, args.Paths))
            {
                return;
            }

            bool addToExisting = args.TaskId is { };
            _ = ExecuteCommandFromUi(
                addToExisting
                    ? CommandIds.AppTransferQueueDraftAddExternalTargets
                    : CommandIds.FileCopyRegister,
                new CommandExecutionContext
                {
                    Scope = CommandScope.Global,
                    Source = "TransferQueue.ExternalDrop",
                    TransferQueueDraft = addToExisting
                        ? new TransferQueueDraftCommandContext(
                            TaskId: args.TaskId,
                            Paths: args.Paths,
                            DraftGeneration: args.DraftGeneration,
                            ReturnTarget: TransferRegistrationReturnTarget.TransferQueueManager)
                        : new TransferQueueDraftCommandContext(
                            Paths: args.Paths,
                            CreateNewDraft: true,
                            ReturnTarget: TransferRegistrationReturnTarget.TransferQueueManager)
                });
        };
        dialog.FormClosed += (_, _) =>
        {
            if (ReferenceEquals(_transferQueueManagerDialog, dialog))
            {
                _transferQueueManagerDialog = null;
                _hiddenManagerSection = null;
                _hiddenManagerTaskId = null;
                _hiddenManagerTaskAttempt = null;
                _hiddenManagerTaskWasActive = false;
                if (_transferPresentationIntent == TransferQueuePresentationIntent.Manager)
                {
                    _transferPresentationIntent = TransferQueuePresentationIntent.Automatic;
                }
                UpdateTransferQueueStatusLabel(_fileOperationApplicationCoordinator.TransferQueueSnapshot);
            }
        };
        dialog.VisibleChanged += (_, _) =>
        {
            if (dialog.Visible
                && dialog.WindowState != FormWindowState.Minimized
                && _transferPresentationIntent == TransferQueuePresentationIntent.ManagerHidden)
            {
                _transferPresentationIntent = TransferQueuePresentationIntent.Manager;
                _hiddenCompactTaskId = null;
                _hiddenCompactTaskAttempt = null;
                _hiddenManagerSection = null;
                _hiddenManagerTaskId = null;
                _hiddenManagerTaskAttempt = null;
                _hiddenManagerTaskWasActive = false;
            }
            UpdateTransferQueueStatusLabel(_fileOperationApplicationCoordinator.TransferQueueSnapshot);
        };
        _transferQueueManagerDialog = dialog;
        return dialog;
    }

    private void SuppressTransferQueuePresentation()
    {
        StopTransferCompactPresentationTimer();
        if (_transferQueueManagerDialog is { IsDisposed: false } manager)
        {
            if (manager.Visible || _hiddenManagerSection is null)
            {
                _hiddenManagerSection = manager.ActiveSection;
                _hiddenManagerTaskId = manager.SelectedTaskIdForRestore;
                TransferQueueTaskView? selected = _hiddenManagerTaskId is { } selectedId
                    ? _fileOperationApplicationCoordinator.TransferQueueSnapshot.FirstOrDefault(task => task.Id == selectedId)
                    : null;
                _hiddenManagerTaskAttempt = selected?.Attempt;
                _hiddenManagerTaskWasActive = manager.ActiveSection == TransferQueueInitialSection.Running
                    && selected is { Status: TransferQueueTaskStatus.Queued or TransferQueueTaskStatus.Running or TransferQueueTaskStatus.Stopped };
            }
            _transferPresentationIntent = TransferQueuePresentationIntent.ManagerHidden;
            _hiddenCompactTaskId = null;
            _hiddenCompactTaskAttempt = null;
        }
        _transferQueueManagerDialog?.Hide();
        UpdateTransferQueueStatusLabel(_fileOperationApplicationCoordinator.TransferQueueSnapshot);
    }

    private void ApplyTransferQueueSnapshot(IReadOnlyList<TransferQueueTaskView> tasks, FileOperationProgressDialog? alreadyUpdatedManager = null)
    {
        if (alreadyUpdatedManager is null) tasks = _fileOperationApplicationCoordinator.TransferQueueSnapshot;
        IReadOnlyList<TransferQueueTaskView> managerTasks = _fileOperationApplicationCoordinator.TransferQueueManagerSnapshot;
        RefreshTransferRegistrationDialogs(tasks);
        UpdateLatestTransferResult(tasks);
        ApplyNewCompactStartRequests(tasks);
        UpdateTransferQueueStatusLabel(tasks);

        bool active = tasks.Any(task => task.Status is TransferQueueTaskStatus.Queued or TransferQueueTaskStatus.Running);
        if (!active)
        {
            _transferQueueWasActive = false;
            if (_transferPresentationIntent == TransferQueuePresentationIntent.Compact)
            {
                _transferPresentationIntent = TransferQueuePresentationIntent.Automatic;
                _hiddenCompactTaskId = null;
                _hiddenCompactTaskAttempt = null;
            }
            StopTransferCompactPresentationTimer();
            if (_transferCompactProgressDialog is { IsDisposed: false } compact)
            {
                compact.CloseForQueueFinished();
            }
            _transferCompactProgressDialog = null;
        }
        else
        {
            if (!_transferQueueWasActive)
            {
                _transferQueueWasActive = true;
            }

            TransferQueueTaskView? compactTask = tasks.FirstOrDefault(task => task.RequestCompactPresentationOnStart
                    && task.Status == TransferQueueTaskStatus.Running)
                ?? tasks.FirstOrDefault(task => task.RequestCompactPresentationOnStart
                    && task.Status == TransferQueueTaskStatus.Queued);
            bool ordinaryCopyMoveActive = tasks.Any(task => task.OriginKind == TransferQueueTaskOrigin.OrdinaryCopyMove
                && task.Status is TransferQueueTaskStatus.Queued or TransferQueueTaskStatus.Running);

            if (WindowState == FormWindowState.Minimized)
            {
                CaptureCompactTransferPresentationForRecovery();
                StopTransferCompactPresentationTimer();
                _transferCompactProgressDialog?.Hide();
                if (_transferPresentationIntent == TransferQueuePresentationIntent.Manager)
                {
                    SuppressTransferQueuePresentation();
                }
            }
            else if (_transferQueueManagerDialog is { IsDisposed: false, Visible: true, WindowState: not FormWindowState.Minimized }
                && ordinaryCopyMoveActive)
            {
                SuppressTransferQueuePresentation();
                if (compactTask is not null && !IsCompactPresentationSuppressedFor(compactTask))
                {
                    UpdateOrScheduleCompactTransferProgress(tasks);
                }
            }
            else if (_transferQueueManagerDialog is { IsDisposed: false, Visible: true, WindowState: not FormWindowState.Minimized }
                && tasks.FirstOrDefault(task => task.Status == TransferQueueTaskStatus.Running)?.OriginKind
                    == TransferQueueTaskOrigin.ManagerRegistration)
            {
                _transferPresentationIntent = TransferQueuePresentationIntent.Manager;
                _hiddenCompactTaskId = null;
                _hiddenCompactTaskAttempt = null;
                StopTransferCompactPresentationTimer();
                _transferCompactProgressDialog?.Hide();
            }
            else if (compactTask is not null
                && !IsCompactPresentationSuppressedFor(compactTask)
                && (_transferPresentationIntent != TransferQueuePresentationIntent.Manager || ordinaryCopyMoveActive))
            {
                UpdateOrScheduleCompactTransferProgress(tasks);
            }
        }

        if (_transferQueueManagerDialog is { IsDisposed: false } manager
            && !ReferenceEquals(manager, alreadyUpdatedManager)
            && ((_transferPresentationIntent == TransferQueuePresentationIntent.Manager
                    && manager.Visible
                    && manager.WindowState != FormWindowState.Minimized)
                || manager.HasPendingEscapeAbortConfirmation))
        {
            manager.UpdateTransferQueue(managerTasks);
        }

        TransferQueueTaskView[] finalizedAttempts = tasks.Where(task => IsTransferTerminal(task)
            || task.Status == TransferQueueTaskStatus.Stopped).ToArray();
        foreach (TransferQueueTaskView task in finalizedAttempts)
        {
            _fileOperationApplicationCoordinator.RecordTransferQueueUiTerminalApplied(task.Id, task.Attempt);
        }
        if (finalizedAttempts.Length > 0)
        {
            IReadOnlyList<TransferQueueTaskView> current = _fileOperationApplicationCoordinator.TransferQueueSnapshot;
            (Guid Id, int Attempt)[] changedTerminalLogs = FindChangedTerminalLogs(finalizedAttempts, current);
            if (changedTerminalLogs.Length > 0)
            {
                UpdateLatestTransferResult(current);
                UpdateTransferQueueStatusLabel(current);
                if (_transferQueueManagerDialog is { IsDisposed: false, Visible: true } visibleManager)
                {
                    visibleManager.UpdateTerminalUiLogRecords(current, changedTerminalLogs);
                }
            }
        }

        ResolvePendingOrdinaryTransferEscapeConfirmation(tasks);

        if (_transferPresentationIntent == TransferQueuePresentationIntent.CompactHidden
            && (_hiddenCompactTaskId is not { } hiddenTaskId
                || _hiddenCompactTaskAttempt is not { } hiddenAttempt
                || !tasks.Any(task => task.Id == hiddenTaskId && task.Attempt == hiddenAttempt)))
        {
            _transferPresentationIntent = TransferQueuePresentationIntent.Automatic;
            _hiddenCompactTaskId = null;
            _hiddenCompactTaskAttempt = null;
        }
        UpdateTransferQueueStatusLabel(tasks);
    }

    private void ApplyNewCompactStartRequests(IReadOnlyList<TransferQueueTaskView> tasks)
    {
        foreach (TransferQueueTaskView task in tasks)
        {
            if (!task.RequestCompactPresentationOnStart
                || task.OriginKind == TransferQueueTaskOrigin.ManagerRegistration
                || task.Status is not (TransferQueueTaskStatus.Queued or TransferQueueTaskStatus.Running)
                || !_handledCompactStartRequests.Add(task.Id))
            {
                continue;
            }

            if (WindowState == FormWindowState.Minimized)
            {
                continue;
            }

            // Ordinary C/M owns its independent Compact view. Preserve a visible Manager's
            // section and selection, then move it aside before the ordinary view is shown.
            if (_transferQueueManagerDialog is { IsDisposed: false, Visible: true })
            {
                SuppressTransferQueuePresentation();
            }
            else
            {
                bool preserveHiddenManagerForActiveManagerTask = _transferPresentationIntent == TransferQueuePresentationIntent.ManagerHidden
                    && _fileOperationApplicationCoordinator.HasActiveManagerTransferTasks;
                if (!preserveHiddenManagerForActiveManagerTask)
                {
                    _transferPresentationIntent = TransferQueuePresentationIntent.Compact;
                }
            }
            _hiddenCompactTaskId = null;
            _hiddenCompactTaskAttempt = null;
        }
    }

    private void UpdateOrScheduleCompactTransferProgress(IReadOnlyList<TransferQueueTaskView> tasks)
    {
        TransferQueueTaskView? activeTask = tasks.FirstOrDefault(task => task.RequestCompactPresentationOnStart
                && task.Status == TransferQueueTaskStatus.Running)
            ?? tasks.FirstOrDefault(task => task.RequestCompactPresentationOnStart
                && task.Status == TransferQueueTaskStatus.Queued);
        if (activeTask is null)
        {
            StopTransferCompactPresentationTimer();
            if (_transferCompactProgressDialog is { IsDisposed: false, Visible: true } completedCompact)
            {
                completedCompact.CloseForQueueFinished();
                _transferCompactProgressDialog = null;
            }
            return;
        }

        bool hasCompactRequest = activeTask.RequestCompactPresentationOnStart
            && activeTask.OriginKind != TransferQueueTaskOrigin.ManagerRegistration;
        if (_transferQueueManagerDialog is { IsDisposed: false, Visible: true, WindowState: not FormWindowState.Minimized }
            && activeTask.OriginKind == TransferQueueTaskOrigin.OrdinaryCopyMove)
        {
            SuppressTransferQueuePresentation();
        }
        else if (_transferQueueManagerDialog is { IsDisposed: false, Visible: true, WindowState: not FormWindowState.Minimized }
            && activeTask.OriginKind == TransferQueueTaskOrigin.ManagerRegistration)
        {
            _transferPresentationIntent = TransferQueuePresentationIntent.Manager;
            StopTransferCompactPresentationTimer();
            _transferCompactProgressDialog?.Hide();
            return;
        }

        int waiting = tasks.Count(task => task.Status == TransferQueueTaskStatus.Queued);
        int running = tasks.Count(task => task.Status == TransferQueueTaskStatus.Running);
        if (_transferCompactProgressDialog is { IsDisposed: false } visibleCompact && visibleCompact.Visible)
        {
            TransferQueueTaskView? sameTask = visibleCompact.VisibleTaskId is { } visibleTaskId
                ? tasks.FirstOrDefault(task => task.Id == visibleTaskId
                    && task.RequestCompactPresentationOnStart
                    && task.Status is TransferQueueTaskStatus.Running or TransferQueueTaskStatus.Queued)
                : null;
            if (sameTask is null)
            {
                visibleCompact.CloseForQueueFinished();
                _transferCompactProgressDialog = null;
            }
            else
            {
                if (!(_transferQueueManagerDialog is { IsDisposed: false, Visible: true }
                        && sameTask.OriginKind == TransferQueueTaskOrigin.OrdinaryCopyMove)
                    && !(_transferPresentationIntent == TransferQueuePresentationIntent.ManagerHidden
                        && sameTask.OriginKind == TransferQueueTaskOrigin.OrdinaryCopyMove))
                {
                    _transferPresentationIntent = TransferQueuePresentationIntent.Compact;
                }
                visibleCompact.UpdateTask(sameTask, waiting, running);
                return;
            }
        }
        if (_transferCompactPresentationTimer is not null)
        {
            return;
        }

        long generation = ++_transferCompactPresentationGeneration;
        Guid requestedTaskId = activeTask.Id;
        int requestedAttempt = activeTask.Attempt;
        bool activateOnShow = activeTask.RequestCompactPresentationOnStart;
        System.Windows.Forms.Timer timer = new() { Interval = 300 };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            timer.Dispose();
            if (!ReferenceEquals(_transferCompactPresentationTimer, timer))
            {
                return;
            }
            _transferCompactPresentationTimer = null;
            if (generation != _transferCompactPresentationGeneration
                || IsCompactPresentationSuppressedFor(activeTask)
                || (_transferPresentationIntent == TransferQueuePresentationIntent.Manager && !hasCompactRequest)
                || (_transferQueueManagerDialog is { IsDisposed: false, Visible: true }
                    && !hasCompactRequest)
                || IsDisposed || Disposing || WindowState == FormWindowState.Minimized)
            {
                return;
            }
            IReadOnlyList<TransferQueueTaskView> latest = _fileOperationApplicationCoordinator.TransferQueueSnapshot;
            TransferQueueTaskView? current = latest.FirstOrDefault(task => task.Id == requestedTaskId
                && task.Attempt == requestedAttempt
                && task.Status is TransferQueueTaskStatus.Running or TransferQueueTaskStatus.Queued);
            if (current is null)
            {
                return;
            }
            TransferCompactProgressDialog compact = EnsureCompactTransferProgressDialog();
            compact.UpdateTask(
                current,
                latest.Count(task => task.Status == TransferQueueTaskStatus.Queued),
                latest.Count(task => task.Status == TransferQueueTaskStatus.Running));
            PositionCompactTransferProgressDialog(compact);
            if (!compact.Visible)
            {
                bool ownerForeground = activateOnShow
                    && _activeTransferConfirmationDialogDepth == 0
                    && GetForegroundWindow() == Handle;
                compact.ShowOwned(this, ownerForeground);
                PlaceCompactBelowActiveConfirmationIfNeeded(compact);
            }
            if (!(_transferQueueManagerDialog is { IsDisposed: false, Visible: true }
                    && current.OriginKind == TransferQueueTaskOrigin.OrdinaryCopyMove)
                && !(_transferPresentationIntent == TransferQueuePresentationIntent.ManagerHidden
                    && current.OriginKind == TransferQueueTaskOrigin.OrdinaryCopyMove))
            {
                _transferPresentationIntent = TransferQueuePresentationIntent.Compact;
            }
            _hiddenCompactTaskId = null;
            _hiddenCompactTaskAttempt = null;
        };
        _transferCompactPresentationTimer = timer;
        timer.Start();
    }

    private bool IsCompactPresentationSuppressedFor(TransferQueueTaskView task)
    {
        if (task.RequestCompactPresentationOnStart
            && task.OriginKind != TransferQueueTaskOrigin.ManagerRegistration)
        {
            return _transferPresentationIntent == TransferQueuePresentationIntent.CompactHidden
                && _hiddenCompactTaskId == task.Id
                && _hiddenCompactTaskAttempt == task.Attempt;
        }
        return IsCompactPresentationSuppressed;
    }

    private TransferCompactProgressDialog EnsureCompactTransferProgressDialog()
    {
        if (_transferCompactProgressDialog is { IsDisposed: false } existing)
        {
            return existing;
        }
        TransferCompactProgressDialog compact = new(
            cancelTask: RequestCompactTransferStop,
            stopForEscape: RequestCompactTransferStop,
            showDetails: OpenCompactTransferDetails,
            suppressAndReturnFocus: () => SuppressCompactTransferPresentation(returnFocus: true));
        compact.FormClosed += (_, _) =>
        {
            if (ReferenceEquals(_transferCompactProgressDialog, compact))
            {
                _transferCompactProgressDialog = null;
                IReadOnlyList<TransferQueueTaskView> tasks = _fileOperationApplicationCoordinator.TransferQueueSnapshot;
                if (_transferPresentationIntent == TransferQueuePresentationIntent.CompactHidden
                    && (_hiddenCompactTaskId is not { } hiddenTaskId
                        || _hiddenCompactTaskAttempt is not { } hiddenAttempt
                        || !tasks.Any(task => task.Id == hiddenTaskId && task.Attempt == hiddenAttempt)))
                {
                    _transferPresentationIntent = TransferQueuePresentationIntent.Automatic;
                    _hiddenCompactTaskId = null;
                    _hiddenCompactTaskAttempt = null;
                }
                UpdateTransferQueueStatusLabel(tasks);
            }
        };
        compact.VisibleChanged += (_, _) =>
        {
            UpdateTransferQueueStatusLabel(_fileOperationApplicationCoordinator.TransferQueueSnapshot);
        };
        _transferCompactProgressDialog = compact;
        return compact;
    }

    private void RequestCompactTransferStop(Guid taskId, int attempt)
    {
        IReadOnlyList<TransferQueueTaskView> tasks = _fileOperationApplicationCoordinator.TransferQueueSnapshot;
        TransferQueueTaskView? task = tasks.FirstOrDefault(item => item.Id == taskId
            && item.Attempt == attempt
            && (item.Status is TransferQueueTaskStatus.Queued or TransferQueueTaskStatus.Running
                || item.Status == TransferQueueTaskStatus.Stopped
                    && item.StopReason == TransferQueueStopReason.AwaitingDecision));
        if (task is null)
        {
            SuppressCompactTransferPresentation(returnFocus: true);
            return;
        }

        if (task.Status == TransferQueueTaskStatus.Stopped
            && task.StopReason == TransferQueueStopReason.AwaitingDecision)
        {
            if (task.RequestCompactPresentationOnStart
                && task.OriginKind != TransferQueueTaskOrigin.ManagerRegistration)
            {
                _pendingOrdinaryTransferEscapeConfirmation = (task.Id, task.Attempt);
                ResolvePendingOrdinaryTransferEscapeConfirmation(tasks);
                return;
            }

            ShowTransferQueueDialog(
                explicitRestore: true,
                initialSection: TransferQueueInitialSection.Running,
                selectedTaskId: task.Id);
            if (_transferQueueManagerDialog?.RequestEscapeAbortForTask(task.Id, task.Attempt) != true)
            {
                ShowLocalizedStatusMessage(
                    UiText.Get("transferQueue.status.stopConfirmationUnavailable"),
                    "停止後の確認を開けませんでした。最新のtask状態を確認してください。");
            }
            return;
        }

        if (task.RequestCompactPresentationOnStart
            && task.OriginKind != TransferQueueTaskOrigin.ManagerRegistration)
        {
            _pendingOrdinaryTransferEscapeConfirmation = (taskId, attempt);
            bool accepted = ExecuteCommandFromUi(CommandIds.AppCancelTransferQueueTask, new CommandExecutionContext
            {
                Scope = CommandScope.Global,
                Source = "TransferQueue.Compact.Stop",
                TransferQueueTaskId = taskId,
                TransferQueueAttempt = attempt,
                TransferQueueStopRequiresDecision = true
            });
            if (!accepted)
            {
                _pendingOrdinaryTransferEscapeConfirmation = null;
                ShowLocalizedStatusMessage(
                    UiText.Get("transferQueue.status.stopRequestRejected"),
                    "停止要求を受け付けられませんでした。現在の状態を確認してください。");
                return;
            }
            ResolvePendingOrdinaryTransferEscapeConfirmation(_fileOperationApplicationCoordinator.TransferQueueSnapshot);
            return;
        }

        ShowTransferQueueDialog(
            explicitRestore: true,
            initialSection: TransferQueueInitialSection.Running,
            selectedTaskId: task.Id);
        if (_transferQueueManagerDialog?.RequestEscapeAbortForTask(task.Id, task.Attempt) != true
            && task.Phase != TransferQueueProgressPhase.Canceling)
        {
            ShowLocalizedStatusMessage(
                UiText.Get("transferQueue.status.abortRequestRejected"),
                "中止要求を受け付けられませんでした。管理画面で現在の状態を確認してください。");
        }
    }

    private void ResolvePendingOrdinaryTransferEscapeConfirmation(IReadOnlyList<TransferQueueTaskView> tasks)
    {
        if (_showingOrdinaryTransferEscapeConfirmation
            || _pendingOrdinaryTransferEscapeConfirmation is not { } pending)
        {
            return;
        }

        TransferQueueTaskView? task = tasks.FirstOrDefault(item => item.Id == pending.TaskId);
        if (task is null || task.Attempt != pending.Attempt
            || task.Status is TransferQueueTaskStatus.Succeeded or TransferQueueTaskStatus.Partial
                or TransferQueueTaskStatus.Failed or TransferQueueTaskStatus.Canceled or TransferQueueTaskStatus.Skipped)
        {
            _pendingOrdinaryTransferEscapeConfirmation = null;
            return;
        }
        if (task.Status != TransferQueueTaskStatus.Stopped)
        {
            return;
        }

        _showingOrdinaryTransferEscapeConfirmation = true;
        try
        {
            DialogResult choice = RunWithTransferConfirmationDialog(
                owner => FileOperationProgressDialog.ShowRunningEscapeAbortConfirmation(owner));
            TransferQueueTaskView? current = _fileOperationApplicationCoordinator.TransferQueueSnapshot
                .FirstOrDefault(item => item.Id == pending.TaskId
                    && item.Attempt == pending.Attempt
                    && item.Status == TransferQueueTaskStatus.Stopped);
            if (current is null)
            {
                return;
            }

            string command = choice == DialogResult.Yes
                ? CommandIds.AppAbortTransferQueueTask
                : CommandIds.AppRetryTransferQueueTask;
            bool accepted = ExecuteCommandFromUi(command, new CommandExecutionContext
            {
                Scope = CommandScope.Global,
                Source = choice == DialogResult.Yes
                    ? "TransferQueue.Compact.EscapeAbortConfirmed"
                    : "TransferQueue.Compact.EscapeContinue",
                TransferQueueTaskId = current.Id,
                TransferQueueAttempt = current.Attempt
            });
            if (!accepted)
            {
                string sourceMessage = choice == DialogResult.Yes
                    ? "安全に破棄できない残作業は停止状態で保持しました。"
                    : "再開要求を受け付けられませんでした。停止状態を保持しています。";
                ShowLocalizedStatusMessage(
                    UiText.Get(choice == DialogResult.Yes
                        ? "transferQueue.status.pendingWorkKeptStopped"
                        : "transferQueue.status.retryRequestRejected"),
                    sourceMessage);
            }
        }
        finally
        {
            _pendingOrdinaryTransferEscapeConfirmation = null;
            _showingOrdinaryTransferEscapeConfirmation = false;
        }
    }

    private bool TryRouteRunningTransferEscape()
    {
        if (_viewerApplicationCoordinator.Mode != ViewerApplicationMode.Browser)
        {
            return false;
        }

        if (TryGetVisibleCompactEscapeStopTarget(out Guid compactTaskId, out int compactAttempt))
        {
            RequestCompactTransferStop(compactTaskId, compactAttempt);
            return true;
        }

        TransferQueueTaskView[] running = _fileOperationApplicationCoordinator.TransferQueueSnapshot
            .Where(task => task.Status == TransferQueueTaskStatus.Running)
            .ToArray();
        if (running.Length == 0)
        {
            return false;
        }

        if (running.Length == 1)
        {
            RequestCompactTransferStop(running[0].Id, running[0].Attempt);
            return true;
        }

        // Do not choose arbitrarily when several transfers are active. Bring up the
        // existing Running section so the next Escape can target the selected task.
        ShowTransferQueueDialog(
            explicitRestore: true,
            initialSection: TransferQueueInitialSection.Running);
        return true;
    }

    private bool ShouldDeferActiveCancelToTransferEscape()
        => _viewerApplicationCoordinator.Mode == ViewerApplicationMode.Browser
            && _fileOperationApplicationCoordinator.TransferQueueSnapshot.Any(task =>
                task.Status == TransferQueueTaskStatus.Running);

    private bool TryGetVisibleCompactEscapeStopTarget(out Guid taskId, out int attempt)
    {
        taskId = Guid.Empty;
        attempt = 0;
        if (IsCompactPresentationSuppressed
            || _transferCompactProgressDialog is not { IsDisposed: false, Visible: true } compact
            || compact.VisibleTaskId is not { } visibleTaskId
            || compact.VisibleAttempt is not { } visibleAttempt)
        {
            return false;
        }

        TransferQueueTaskView? task = _fileOperationApplicationCoordinator.TransferQueueSnapshot.FirstOrDefault(item =>
            item.Id == visibleTaskId
            && item.Attempt == visibleAttempt
            && item.Status == TransferQueueTaskStatus.Running);
        if (task is null)
        {
            return false;
        }

        taskId = task.Id;
        attempt = task.Attempt;
        return true;
    }

    private void OpenCompactTransferDetails()
    {
        TransferQueueTaskView? task = _transferCompactProgressDialog is { IsDisposed: false } compact
            ? _fileOperationApplicationCoordinator.TransferQueueSnapshot.FirstOrDefault(item => item.Id == compact.VisibleTaskId)
            : null;
        task ??= _fileOperationApplicationCoordinator.TransferQueueSnapshot.FirstOrDefault(item => item.Status == TransferQueueTaskStatus.Running)
            ?? _fileOperationApplicationCoordinator.TransferQueueSnapshot.FirstOrDefault(item => item.Status == TransferQueueTaskStatus.Queued);
        StopTransferCompactPresentationTimer();
        _transferCompactProgressDialog?.Hide();
        ShowTransferQueueDialog(
            explicitRestore: true,
            initialSection: TransferQueueInitialSection.Running,
            selectedTaskId: task?.Id);
    }

    private void RestoreCompactTransferProgressFromStatus()
        => RestoreCompactTransferProgressFromStatus(preferredTaskId: null);

    private void RestoreCompactTransferProgressFromStatus(Guid? preferredTaskId)
    {
        IReadOnlyList<TransferQueueTaskView> tasks = _fileOperationApplicationCoordinator.TransferQueueSnapshot;
        TransferQueueTaskView? activeTask = preferredTaskId is { } requestedTaskId
            ? tasks.FirstOrDefault(task => task.Id == requestedTaskId
                && task.RequestCompactPresentationOnStart
                && task.OriginKind != TransferQueueTaskOrigin.ManagerRegistration
                && (task.Status is TransferQueueTaskStatus.Running or TransferQueueTaskStatus.Queued
                    or TransferQueueTaskStatus.Stopped))
            : tasks.FirstOrDefault(task => task.RequestCompactPresentationOnStart
                    && task.OriginKind != TransferQueueTaskOrigin.ManagerRegistration
                    && task.Status == TransferQueueTaskStatus.Running)
                ?? tasks.FirstOrDefault(task => task.RequestCompactPresentationOnStart
                    && task.OriginKind != TransferQueueTaskOrigin.ManagerRegistration
                    && task.Status == TransferQueueTaskStatus.Queued);
        if (activeTask is null)
        {
            UpdateTransferQueueStatusLabel(tasks);
            return;
        }

        _transferPresentationIntent = TransferQueuePresentationIntent.Compact;
        _hiddenCompactTaskId = null;
        _hiddenCompactTaskAttempt = null;
        StopTransferCompactPresentationTimer();
        _transferQueueManagerDialog?.Hide();
        int waiting = tasks.Count(task => task.Status == TransferQueueTaskStatus.Queued);
        int running = tasks.Count(task => task.Status == TransferQueueTaskStatus.Running);
        TransferCompactProgressDialog compact = EnsureCompactTransferProgressDialog();
        compact.UpdateTask(activeTask, waiting, running);
        if (compact.WindowState == FormWindowState.Minimized)
        {
            compact.WindowState = FormWindowState.Normal;
        }
        if (!compact.Visible)
        {
            bool shouldActivate = _activeTransferConfirmationDialogDepth == 0
                && GetForegroundWindow() == Handle;
            compact.ShowOwned(this, activate: shouldActivate);
        }
        if (compact.WindowState == FormWindowState.Minimized)
        {
            compact.WindowState = FormWindowState.Normal;
        }
        if (_activeTransferConfirmationDialogDepth > 0)
        {
            PlaceCompactBelowActiveConfirmationIfNeeded(compact);
        }
        else
        {
            compact.BringToFront();
            compact.Activate();
        }
        bool restored = compact.Visible
            && compact.WindowState != FormWindowState.Minimized
            && compact.VisibleTaskId == activeTask.Id;
        if (restored)
        {
            _transferPresentationIntent = TransferQueuePresentationIntent.Compact;
            _hiddenCompactTaskId = null;
            _hiddenCompactTaskAttempt = null;
        }
        UpdateTransferQueueStatusLabel(tasks);
    }

    private void SuppressCompactTransferPresentation(bool returnFocus)
    {
        CaptureCompactTransferPresentationForRecovery();
        StopTransferCompactPresentationTimer();
        _transferCompactProgressDialog?.Hide();
        UpdateTransferQueueStatusLabel(_fileOperationApplicationCoordinator.TransferQueueSnapshot);
        if (!returnFocus || IsDisposed || Disposing || WindowState == FormWindowState.Minimized)
        {
            return;
        }
        Activate();
        if (_viewerApplicationCoordinator.Mode == ViewerApplicationMode.Browser
            && fileListView is { IsDisposed: false, IsHandleCreated: true })
        {
            fileListView.Focus();
        }
    }

    private void CaptureCompactTransferPresentationForRecovery()
    {
        if (_transferPresentationIntent is TransferQueuePresentationIntent.Manager or TransferQueuePresentationIntent.ManagerHidden
            || _transferQueueManagerDialog is { IsDisposed: false, Visible: true })
        {
            return;
        }

        IReadOnlyList<TransferQueueTaskView> tasks = _fileOperationApplicationCoordinator.TransferQueueSnapshot;
        TransferCompactProgressDialog? compact = _transferCompactProgressDialog is { IsDisposed: false } current
            ? current
            : null;
        TransferQueueTaskView? task = compact?.VisibleTaskId is { } visibleTaskId
            ? tasks.FirstOrDefault(item => item.Id == visibleTaskId
                && item.Attempt == compact.VisibleAttempt
                && item.RequestCompactPresentationOnStart
                && item.Status is TransferQueueTaskStatus.Running or TransferQueueTaskStatus.Queued)
            : null;
        task ??= _transferPresentationIntent is TransferQueuePresentationIntent.Automatic or TransferQueuePresentationIntent.Compact
            ? tasks.FirstOrDefault(item => item.RequestCompactPresentationOnStart
                    && item.Status == TransferQueueTaskStatus.Running)
                ?? tasks.FirstOrDefault(item => item.RequestCompactPresentationOnStart
                    && item.Status == TransferQueueTaskStatus.Queued)
            : null;
        if (task is null)
        {
            return;
        }

        _transferPresentationIntent = TransferQueuePresentationIntent.CompactHidden;
        _hiddenCompactTaskId = task.Id;
        _hiddenCompactTaskAttempt = task.Attempt;
    }

    private void StopTransferCompactPresentationTimer()
    {
        _transferCompactPresentationGeneration++;
        if (_transferCompactPresentationTimer is not { } timer)
        {
            return;
        }
        _transferCompactPresentationTimer = null;
        timer.Stop();
        timer.Dispose();
    }

    private void PositionCompactTransferProgressDialog(Form dialog)
    {
        Rectangle ownerBounds = RectangleToScreen(ClientRectangle);
        Rectangle workingArea = Screen.FromRectangle(ownerBounds).WorkingArea;
        int x = ownerBounds.Left + (ownerBounds.Width - dialog.Width) / 2;
        int y = ownerBounds.Top + (ownerBounds.Height - dialog.Height) / 2;
        x = Math.Clamp(x, workingArea.Left, workingArea.Right - dialog.Width);
        y = Math.Clamp(y, workingArea.Top, workingArea.Bottom - dialog.Height);
        dialog.Location = new Point(x, y);
    }

    private void CloseTransferQueueUi()
    {
        StopTransferCompactPresentationTimer();
        if (_transferCompactProgressDialog is { IsDisposed: false } compact)
        {
            _transferCompactProgressDialog = null;
            compact.CloseForQueueFinished();
        }
        if (_transferQueueManagerDialog is { IsDisposed: false } manager)
        {
            _transferQueueManagerDialog = null;
            manager.ClosePermanently();
        }
    }

    private void UpdateLatestTransferResult(IReadOnlyList<TransferQueueTaskView> tasks)
    {
        foreach (TransferQueueTaskView task in tasks.Where(IsTransferTerminal))
        {
            TransferQueueAttemptView? attempt = task.Attempts?.LastOrDefault(item => item.Attempt == task.Attempt);
            if (attempt is null || attempt.CompletedAt <= _lastTransferResultCompletedAt)
            {
                continue;
            }
            _lastTransferResultCompletedAt = attempt.CompletedAt;
            _lastTransferResult = task;
        }
    }

    private void WireTransferQueueStatusLabel(ToolStripStatusLabel label)
    {
        label.Click += (_, _) => ActivateTransferQueueStatus();
    }

    private void OpenTransferQueueFromStatus(
        string source,
        TransferQueueInitialSection? section = null,
        Guid? taskId = null,
        bool openHistoryDetails = false)
        => ExecuteCommandFromUi(CommandIds.AppOpenTransferQueue, new CommandExecutionContext
        {
            Scope = CommandScope.Global,
            Source = source,
            TransferQueueInitialSection = section,
            TransferQueueTaskId = taskId,
            OpenTransferHistoryDetails = openHistoryDetails
        });

    private void ActivateTransferQueueStatus()
    {
        IReadOnlyList<TransferQueueTaskView> tasks = _fileOperationApplicationCoordinator.TransferQueueSnapshot;
        TransferQueueStatusPresentation presentation = ResolveTransferQueueStatusPresentation(tasks);
        switch (presentation.Action)
        {
            case TransferQueueStatusAction.RestoreManager:
                ShowTransferQueueDialog(
                    explicitRestore: true,
                    initialSection: presentation.Section,
                    selectedTaskId: presentation.TaskId,
                    preserveExistingView: !presentation.Section.HasValue);
                break;
            case TransferQueueStatusAction.RestoreCompact when presentation.TaskId is { } compactTaskId:
                RestoreCompactTransferProgressFromStatus(compactTaskId);
                break;
            case TransferQueueStatusAction.OpenManager:
            case TransferQueueStatusAction.OpenHistory:
                OpenTransferQueueFromStatus(
                    "StatusStrip.TransferQueue",
                    presentation.Section,
                    presentation.TaskId,
                    presentation.OpenHistoryDetails);
                break;
        }
    }

    private static bool OpensTransferHistoryDetails(TransferQueueTaskView task) =>
        task.Status is TransferQueueTaskStatus.Failed or TransferQueueTaskStatus.Canceled;

    private void UpdateTransferQueueStatusLabel(IReadOnlyList<TransferQueueTaskView> tasks)
    {
        ToolStripStatusLabel? label = _transferQueueStatusLabel;
        if (label is null || label.IsDisposed)
        {
            return;
        }

        TransferQueueStatusPresentation presentation = ResolveTransferQueueStatusPresentation(tasks);
        label.Available = true;
        label.Text = presentation.Text;
        label.ToolTipText = presentation.ToolTipText;
        label.IsLink = presentation.IsLink;
        label.LinkColor = presentation.LinkColor;
        label.Visible = presentation.Visible;
    }

    private TransferQueueStatusPresentation ResolveTransferQueueStatusPresentation(IReadOnlyList<TransferQueueTaskView> tasks)
    {
        UpdateLatestTransferResult(tasks);
        int waiting = tasks.Count(task => task.Status == TransferQueueTaskStatus.Queued);
        if (TryResolveTransferPresentationRecovery(tasks, out TransferPresentationRecoveryTarget target,
                out Guid? recoveryTaskId, out TransferQueueTaskView? recoveryTask))
        {
            if (target == TransferPresentationRecoveryTarget.Manager)
            {
                TransferQueueStatusPresentation current = ResolveTransferQueueStatePresentation(tasks, waiting);
                bool ordinaryCopyMoveActive = tasks.Any(task =>
                    task.OriginKind == TransferQueueTaskOrigin.OrdinaryCopyMove
                    && task.Status is (TransferQueueTaskStatus.Queued or TransferQueueTaskStatus.Running));
                string text = current.Visible
                    ? ordinaryCopyMoveActive
                        ? UiText.Format("transferQueue.presentation.managerReopenAfterTransfer", current.Text)
                        : UiText.Format("transferQueue.presentation.managerReopen", current.Text)
                    : ordinaryCopyMoveActive
                        ? UiText.Get("transferQueue.presentation.managerHiddenAfterTransfer")
                        : UiText.Get("transferQueue.presentation.managerHiddenClickToRestore");
                string toolTip = current.Visible
                    ? ordinaryCopyMoveActive
                        ? UiText.Format("transferQueue.presentation.tooltipManagerReopenAfterTransfer", current.ToolTipText)
                        : UiText.Format("transferQueue.presentation.tooltipManagerReopen", current.ToolTipText)
                    : ordinaryCopyMoveActive
                        ? UiText.Get("transferQueue.presentation.tooltipManagerHiddenAfterTransfer")
                        : UiText.Get("transferQueue.presentation.tooltipManagerHiddenClickToRestore");
                return new(true, text, toolTip, !ordinaryCopyMoveActive,
                    current.Visible ? current.LinkColor : SystemColors.HotTrack,
                    ordinaryCopyMoveActive ? TransferQueueStatusAction.None : TransferQueueStatusAction.RestoreManager,
                    _hiddenManagerSection,
                    _hiddenManagerTaskId);
            }
            if (target == TransferPresentationRecoveryTarget.History
                && recoveryTask is { } hiddenTerminalTask)
            {
                string result = FormatTransferResult(hiddenTerminalTask);
                return new(true, result, UiText.Format("transferQueue.presentation.tooltipOpenDeferredHistory", result), true,
                    GetTransferResultColor(hiddenTerminalTask), TransferQueueStatusAction.OpenHistory,
                    TransferQueueInitialSection.History, hiddenTerminalTask.Id,
                    OpensTransferHistoryDetails(hiddenTerminalTask));
            }
            if (target == TransferPresentationRecoveryTarget.Compact
                && recoveryTask is { Status: TransferQueueTaskStatus.Running or TransferQueueTaskStatus.Queued }
                && recoveryTaskId is { } activeTaskId)
            {
                string phase = recoveryTask.Phase == TransferQueueProgressPhase.Canceling
                    ? UiText.Get("transferQueue.phase.canceling")
                    : UiText.Format("transferQueue.phase.operationInProgress", LocalizeTransferOperationName(recoveryTask.OperationName));
                string progress = FormatTransferProgress(recoveryTask);
                return new(true, UiText.Format("transferQueue.presentation.compactRunning", phase, progress),
                    UiText.Get("transferQueue.presentation.tooltipRestoreCompactProgress"), true, SystemColors.HotTrack,
                    TransferQueueStatusAction.RestoreCompact, TaskId: activeTaskId);
            }
            if (target == TransferPresentationRecoveryTarget.Compact
                && recoveryTask is { Status: TransferQueueTaskStatus.Stopped } stoppedTask)
            {
                string text = UiText.Format(
                    "transferQueue.presentation.compactStopped",
                    LocalizeTransferOperationName(stoppedTask.OperationName),
                    stoppedTask.SuccessfulItems ?? 0,
                    stoppedTask.TotalItems)
                    + (waiting > 0 ? UiText.Format("transferQueue.presentation.waitingSuffix", waiting) : string.Empty)
                    + UiText.Get("transferQueue.presentation.compactStoppedActionSuffix");
                return new(true, text, UiText.Get("transferQueue.presentation.tooltipRestoreStoppedProgress"), true,
                    GetTransferResultColor(stoppedTask), TransferQueueStatusAction.RestoreCompact,
                    TaskId: stoppedTask.Id);
            }
            if (target == TransferPresentationRecoveryTarget.Compact
                && recoveryTask is { } terminalTask
                && IsTransferTerminal(terminalTask))
            {
                string result = FormatTransferResult(terminalTask);
                return new(true, result, UiText.Format("transferQueue.presentation.tooltipOpenHistory", result), true,
                    GetTransferResultColor(terminalTask), TransferQueueStatusAction.OpenHistory,
                    TransferQueueInitialSection.History, terminalTask.Id,
                    OpensTransferHistoryDetails(terminalTask));
            }
        }

        return ResolveTransferQueueStatePresentation(tasks, waiting);
    }

    private TransferQueueStatusPresentation ResolveTransferQueueStatePresentation(
        IReadOnlyList<TransferQueueTaskView> tasks,
        int waiting)
    {
        bool hasVisibleTransferPresentation = _transferQueueManagerDialog is { IsDisposed: false, Visible: true, WindowState: not FormWindowState.Minimized }
            || _transferCompactProgressDialog is { IsDisposed: false, Visible: true, WindowState: not FormWindowState.Minimized };
        TransferQueueTaskView? running = tasks.FirstOrDefault(task => task.Status == TransferQueueTaskStatus.Running);
        if (running is not null)
        {
            string phase = running.Phase == TransferQueueProgressPhase.Canceling
                ? UiText.Get("transferQueue.phase.canceling")
                : UiText.Format("transferQueue.phase.operationInProgress", LocalizeTransferOperationName(running.OperationName));
            string text = UiText.Format("transferQueue.presentation.running", phase, FormatTransferProgress(running), waiting);
            return hasVisibleTransferPresentation
                ? new(true, text, UiText.Format("transferQueue.presentation.tooltipTransferInProgress", LocalizeTransferOperationName(running.OperationName)), false, SystemColors.ControlText,
                    TransferQueueStatusAction.None)
                : new(true, text, UiText.Get("transferQueue.presentation.tooltipOpenManager"), true, SystemColors.HotTrack,
                    TransferQueueStatusAction.OpenManager, TransferQueueInitialSection.Running);
        }

        if (waiting > 0)
        {
            return hasVisibleTransferPresentation
                ? new(true, UiText.Format("transferQueue.presentation.waiting", waiting), UiText.Get("transferQueue.presentation.tooltipTasksWaiting"), false, SystemColors.ControlText,
                    TransferQueueStatusAction.None)
                : new(true, UiText.Format("transferQueue.presentation.waiting", waiting), UiText.Get("transferQueue.presentation.tooltipOpenManager"), true, SystemColors.HotTrack,
                    TransferQueueStatusAction.OpenManager, TransferQueueInitialSection.Running);
        }

        if (tasks.FirstOrDefault(task => task.Status == TransferQueueTaskStatus.Stopped
            && task.OriginKind == TransferQueueTaskOrigin.OrdinaryCopyMove) is { } stoppedOrdinary)
        {
            string text = UiText.Format(
                "transferQueue.presentation.stopped",
                LocalizeTransferOperationName(stoppedOrdinary.OperationName),
                stoppedOrdinary.SuccessfulItems ?? 0,
                stoppedOrdinary.TotalItems);
            return new(true, text, UiText.Get("transferQueue.presentation.tooltipOrdinaryTransferStopped"), false, SystemColors.ControlText,
                TransferQueueStatusAction.None);
        }

        if (tasks.FirstOrDefault(task => task.Status == TransferQueueTaskStatus.Stopped
            && task.OriginKind == TransferQueueTaskOrigin.ManagerRegistration) is { } stopped)
        {
            int stoppedCount = tasks.Count(task => task.Status == TransferQueueTaskStatus.Stopped);
            string text = UiText.Format(
                stoppedCount > 1 ? "transferQueue.presentation.stoppedMultiple" : "transferQueue.presentation.stopped",
                LocalizeTransferOperationName(stopped.OperationName),
                stopped.SuccessfulItems ?? 0,
                stopped.TotalItems,
                stoppedCount);
            return new(true, text, UiText.Get("transferQueue.presentation.tooltipOpenStoppedManager"), true, SystemColors.HotTrack,
                TransferQueueStatusAction.OpenManager, TransferQueueInitialSection.Running, stopped.Id);
        }

        int registered = tasks.Count(task => task.Status == TransferQueueTaskStatus.Registered);
        if (registered > 0)
        {
            return new(true, UiText.Format("transferQueue.presentation.registered", registered), UiText.Get("transferQueue.presentation.tooltipOpenRegistered"), true,
                SystemColors.HotTrack, TransferQueueStatusAction.OpenManager,
                TransferQueueInitialSection.Registered);
        }

        if (_lastTransferResult is { } latestResult)
        {
            string result = FormatTransferResult(latestResult);
            return new(true, result,
                UiText.Format(
                    OpensTransferHistoryDetails(latestResult)
                        ? "transferQueue.presentation.tooltipLatestResultWithDetails"
                        : "transferQueue.presentation.tooltipLatestResult",
                    result,
                    latestResult.ResultMessage),
                true, GetTransferResultColor(latestResult), TransferQueueStatusAction.OpenHistory,
                TransferQueueInitialSection.History, latestResult.Id,
                OpensTransferHistoryDetails(latestResult));
        }

        return new(false, string.Empty, string.Empty, false, SystemColors.ControlText,
            TransferQueueStatusAction.None);
    }

    private static string FormatTransferProgress(TransferQueueTaskView task)
        => task.TaskTotalBytes is > 0 && task.TaskBytes is { } bytes
            ? $"{Math.Clamp((double)bytes * 100d / task.TaskTotalBytes.Value, 0d, 100d):F0}%"
            : task.TaskBytes is { } known ? FormatTransferBytes(known) : UiText.Get("transferQueue.progress.bytesMeasuring");

    private static Color GetTransferResultColor(TransferQueueTaskView task)
        => task.Status switch
        {
            TransferQueueTaskStatus.Failed => Color.Firebrick,
            TransferQueueTaskStatus.Canceled or TransferQueueTaskStatus.Partial => Color.SaddleBrown,
            _ => SystemColors.HotTrack
        };

    private bool TryResolveTransferPresentationRecovery(
        IReadOnlyList<TransferQueueTaskView> tasks,
        out TransferPresentationRecoveryTarget target,
        out Guid? taskId,
        out TransferQueueTaskView? task)
    {
        target = TransferPresentationRecoveryTarget.None;
        taskId = null;
        task = null;
        if (_transferPresentationIntent == TransferQueuePresentationIntent.ManagerHidden
            && _transferQueueManagerDialog is { IsDisposed: false } manager
            && (!manager.Visible || manager.WindowState == FormWindowState.Minimized))
        {
            if (_hiddenManagerSection is null)
            {
                _hiddenManagerSection = manager.ActiveSection;
                _hiddenManagerTaskId = manager.SelectedTaskIdForRestore;
                TransferQueueTaskView? selected = _hiddenManagerTaskId is { } selectedId
                    ? tasks.FirstOrDefault(item => item.Id == selectedId)
                    : null;
                _hiddenManagerTaskAttempt = selected?.Attempt;
                _hiddenManagerTaskWasActive = manager.ActiveSection == TransferQueueInitialSection.Running
                    && selected is { Status: TransferQueueTaskStatus.Queued or TransferQueueTaskStatus.Running or TransferQueueTaskStatus.Stopped };
            }
            TransferQueueTaskView? hiddenManagerTask = _hiddenManagerTaskId is { } managerTaskId
                ? tasks.FirstOrDefault(item => item.Id == managerTaskId)
                : null;
            bool capturedAttemptStillKnown = _hiddenManagerTaskAttempt is { } managerAttempt
                && hiddenManagerTask is { } attemptTask
                && (attemptTask.Attempt == managerAttempt
                    || attemptTask.Attempts?.Any(attempt => attempt.Attempt == managerAttempt) == true);
            if (_hiddenManagerTaskWasActive
                && capturedAttemptStillKnown
                && hiddenManagerTask is { } completedManagerTask
                && IsTransferTerminal(completedManagerTask))
            {
                target = TransferPresentationRecoveryTarget.History;
                taskId = completedManagerTask.Id;
                task = completedManagerTask;
                return true;
            }
            target = TransferPresentationRecoveryTarget.Manager;
            taskId = _hiddenManagerTaskId;
            task = hiddenManagerTask;
            return true;
        }

        if (_transferPresentationIntent == TransferQueuePresentationIntent.CompactHidden
            && _hiddenCompactTaskId is { } hiddenTaskId
            && _hiddenCompactTaskAttempt is { } hiddenAttempt
            && tasks.FirstOrDefault(item => item.Id == hiddenTaskId
                && item.Attempt == hiddenAttempt
                && item.RequestCompactPresentationOnStart) is { } hiddenTask)
        {
            if (IsTransferTerminal(hiddenTask) || hiddenTask.Status == TransferQueueTaskStatus.Stopped)
            {
                target = TransferPresentationRecoveryTarget.Compact;
                taskId = hiddenTaskId;
                task = hiddenTask;
                return true;
            }

            if (IsCompactPresentationSuppressed
                && _transferCompactProgressDialog is { IsDisposed: false } compact
                && (!compact.Visible || compact.WindowState == FormWindowState.Minimized)
                && hiddenTask.Status is TransferQueueTaskStatus.Running or TransferQueueTaskStatus.Queued)
            {
                target = TransferPresentationRecoveryTarget.Compact;
                taskId = hiddenTaskId;
                task = hiddenTask;
                return true;
            }
        }

        return false;
    }

    private static bool IsTransferTerminal(TransferQueueTaskView task)
        => task.Status is TransferQueueTaskStatus.Succeeded
            or TransferQueueTaskStatus.Partial
            or TransferQueueTaskStatus.Failed
            or TransferQueueTaskStatus.Canceled
            or TransferQueueTaskStatus.Skipped;

    private static string FormatTransferResult(TransferQueueTaskView task)
    {
        string result = task.Status switch
        {
            TransferQueueTaskStatus.Registered => UiText.Get("transferQueue.result.registered"),
            TransferQueueTaskStatus.Queued => UiText.Get("transferQueue.result.queued"),
            TransferQueueTaskStatus.Running => UiText.Get("transferQueue.result.running"),
            TransferQueueTaskStatus.Stopped => UiText.Get("transferQueue.result.stopped"),
            TransferQueueTaskStatus.Succeeded => UiText.Get("transferQueue.result.succeeded"),
            TransferQueueTaskStatus.Canceled => UiText.Get("transferQueue.result.canceled"),
            TransferQueueTaskStatus.Partial => UiText.Get("transferQueue.result.partial"),
            TransferQueueTaskStatus.Failed => UiText.Get("transferQueue.result.failed"),
            TransferQueueTaskStatus.Skipped => UiText.Get("transferQueue.result.skipped"),
            _ => task.Status.ToString()
        };
        int? successful = task.SuccessfulItems ?? (task.Status == TransferQueueTaskStatus.Succeeded ? task.TotalItems : null);
        string count = task.TotalItems > 0
            ? UiText.Format("transferQueue.result.itemCount", successful?.ToString() ?? UiText.Get("transferQueue.common.unknown"), task.TotalItems)
            : string.Empty;
        string bytes = task.TaskBytes is { } actual && task.TaskTotalBytes is { } total && total > 0
            ? UiText.Format("transferQueue.result.byteCount", FormatTransferBytes(actual), FormatTransferBytes(total))
            : task.TaskBytes is { } known ? UiText.Format("transferQueue.result.bytes", FormatTransferBytes(known)) : string.Empty;
        return UiText.Format("transferQueue.result.summary", LocalizeTransferOperationName(task.OperationName), result, count, bytes).TrimEnd();
    }

    private static string LocalizeTransferOperationName(string? operationName) => operationName switch
    {
        "コピー" => UiText.Get("transferQueue.operation.copy"),
        "移動" => UiText.Get("transferQueue.operation.move"),
        "ファイル操作" => UiText.Get("transferQueue.operation.fileOperation"),
        "ファイル取り込み" => UiText.Get("transferQueue.operation.fileImport"),
        "元に戻す" => UiText.Get("transferQueue.operation.undo"),
        "やり直す" => UiText.Get("transferQueue.operation.redo"),
        _ => operationName ?? string.Empty
    };

    private static string FormatTransferBytes(long bytes)
        => bytes >= 1024L * 1024 * 1024
            ? $"{bytes / (1024d * 1024 * 1024):F1} GB"
            : bytes >= 1024L * 1024 ? $"{bytes / (1024d * 1024):F1} MB"
            : bytes >= 1024 ? $"{bytes / 1024d:F1} KB" : $"{bytes} B";

    internal static (Guid Id, int Attempt)[] FindChangedTerminalLogs(
        IReadOnlyList<TransferQueueTaskView> finalizedAttempts,
        IReadOnlyList<TransferQueueTaskView> current)
    {
        if (finalizedAttempts.Count == 0 || current.Count == 0)
        {
            return Array.Empty<(Guid Id, int Attempt)>();
        }

        var currentByAttempt = new Dictionary<(Guid Id, int Attempt), TransferQueueTaskView>(current.Count);
        for (int i = 0; i < current.Count; i++)
        {
            TransferQueueTaskView task = current[i];
            currentByAttempt.TryAdd((task.Id, task.Attempt), task);
        }

        List<(Guid Id, int Attempt)>? changed = null;
        for (int i = 0; i < finalizedAttempts.Count; i++)
        {
            TransferQueueTaskView previous = finalizedAttempts[i];
            if (currentByAttempt.TryGetValue((previous.Id, previous.Attempt), out TransferQueueTaskView? updated)
                && !string.Equals(previous.ExecutionLog, updated.ExecutionLog, StringComparison.Ordinal))
            {
                changed ??= new List<(Guid Id, int Attempt)>();
                changed.Add((previous.Id, previous.Attempt));
            }
        }

        return changed is null ? Array.Empty<(Guid Id, int Attempt)>() : changed.ToArray();
    }
}
