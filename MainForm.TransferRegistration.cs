using MidFD.Commands;
using MidFD.Dialogs;
using MidFD.Runtime;

namespace MidFD;

public partial class MainForm
{
    void IFileOperationUiPort.ShowTransferRegistration(Guid taskId, TransferRegistrationReturnTarget returnTarget)
        => ShowTransferRegistration(taskId, returnTarget);

    void IFileOperationUiPort.ShowTransferRegistration(
        Guid taskId,
        TransferRegistrationReturnTarget returnTarget,
        TransferRegistrationIntent intent)
        => ShowTransferRegistration(taskId, returnTarget, intent);

    void IFileOperationUiPort.ShowTransferRegistration(TransferRegistrationInputSession session)
        => ShowTransferRegistration(session);

    void IFileOperationUiPort.RefreshTransferRegistration(Guid taskId)
        => RefreshTransferRegistration(taskId);

    void IFileOperationUiPort.CloseTransferRegistration(Guid taskId)
        => CloseTransferRegistration(taskId);

    void IFileOperationUiPort.CancelTransferRegistration(TransferRegistrationInputSession session)
    {
        if (_transferQueueManagerDialog is { IsDisposed: false } manager)
        {
            manager.CloseEmbeddedRegistration(session.SessionId, returnFocus: session.TaskId is not null);
        }
        if (session.TaskId is null)
        {
            ReturnFocusToBrowserAfterTransferRegistration();
        }
    }

    private void ShowTransferRegistration(TransferRegistrationInputSession session)
    {
        ShowTransferQueueDialog(
            explicitRestore: true,
            initialSection: TransferQueueInitialSection.Registered,
            selectedTaskId: session.TaskId);
        _transferQueueManagerDialog?.ShowEmbeddedRegistration(session);
    }

    private void ShowTransferRegistration(
        Guid taskId,
        TransferRegistrationReturnTarget returnTarget = TransferRegistrationReturnTarget.Browser,
        TransferRegistrationIntent? intent = null)
    {
        if (_fileOperationApplicationCoordinator.TryGetDraftSession(
                taskId,
                returnTarget,
                out TransferRegistrationInputSession? session)
            && session is not null)
        {
            ShowTransferRegistration(session);
            return;
        }
        TransferQueueTaskView? draft = FindRegisteredDraftView(taskId);
        if (draft is null)
        {
            return;
        }

        ShowTransferQueueDialog(
            explicitRestore: true,
            initialSection: TransferQueueInitialSection.Registered,
            selectedTaskId: taskId);
        _transferQueueManagerDialog?.ShowEmbeddedRegistration(draft, returnTarget, intent);
    }

    private void RefreshTransferRegistration(Guid taskId)
    {
        if (_transferQueueManagerDialog is not { IsDisposed: false } manager)
        {
            return;
        }
        TransferQueueTaskView? draft = FindRegisteredDraftView(taskId);
        if (draft is not null)
        {
            manager.RefreshEmbeddedRegistration(draft);
        }
    }

    private void RefreshTransferRegistrationDialogs(IReadOnlyList<TransferQueueTaskView> tasks)
        => _transferQueueManagerDialog?.RefreshEmbeddedRegistration(tasks);

    private TransferQueueTaskView? FindRegisteredDraftView(Guid taskId)
        => _fileOperationApplicationCoordinator.TransferQueueSnapshot.FirstOrDefault(task =>
            task.Id == taskId && task.Status == TransferQueueTaskStatus.Registered);

    private void CloseTransferRegistration(Guid taskId)
        => _transferQueueManagerDialog?.CloseEmbeddedRegistration(taskId, returnFocus: false);

    private void CloseAllTransferRegistrationDialogs()
        => _transferQueueManagerDialog?.ClearEmbeddedRegistration();

    private void ReturnFocusToBrowserAfterTransferRegistration()
    {
        if (IsDisposed || Disposing || WindowState == FormWindowState.Minimized)
        {
            return;
        }

        _transferQueueManagerDialog?.Hide();
        bool managerWasSentToBackground = _transferPresentationIntent == TransferQueuePresentationIntent.ManagerHidden;
        IReadOnlyList<TransferQueueTaskView> tasks = _fileOperationApplicationCoordinator.TransferQueueSnapshot;
        if (managerWasSentToBackground)
        {
            TransferQueueTaskView? ordinaryTask = tasks.FirstOrDefault(task =>
                task.RequestCompactPresentationOnStart
                && task.OriginKind != TransferQueueTaskOrigin.ManagerRegistration
                && task.Status is TransferQueueTaskStatus.Running or TransferQueueTaskStatus.Queued);
            if (ordinaryTask is not null && !IsCompactPresentationSuppressedFor(ordinaryTask))
            {
                UpdateOrScheduleCompactTransferProgress(tasks);
            }
        }
        else if (_fileOperationApplicationCoordinator.HasActiveTransferTasks)
        {
            _transferPresentationIntent = TransferQueuePresentationIntent.Compact;
            _hiddenCompactTaskId = null;
            _hiddenCompactTaskAttempt = null;
            UpdateOrScheduleCompactTransferProgress(tasks);
        }
        else
        {
            _transferPresentationIntent = TransferQueuePresentationIntent.Automatic;
            _hiddenCompactTaskId = null;
            _hiddenCompactTaskAttempt = null;
        }
        Activate();
        if (_viewerApplicationCoordinator.Mode == ViewerApplicationMode.Browser
            && fileListView is { IsDisposed: false, IsHandleCreated: true })
        {
            fileListView.Focus();
        }
    }
}
