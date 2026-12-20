using MidFD.Runtime;
using MidFD.Dialogs;
using MidFD.Models;
using MidFD.Services;

namespace MidFD.Helpers;

/// <summary>
/// file operation の dialog / confirm / progress 接続だけを扱う。
/// 実行可否の入口判定や service 実行本体は持たず、MainForm から UI 接続責務だけを薄く分離する。
/// </summary>
public sealed class FileOperationDialogCoordinator
{
    public string? RequestDestinationDirectory(
        IWin32Window owner,
        string operationName,
        string currentPath,
        string? summaryText,
        string? warningText,
        IReadOnlyList<string>? directoryHistory,
        QuickAccessStore? quickAccessStore = null,
        IReadOnlyList<string>? sourcePaths = null)
    {
        return RequestDestinationSelection(
            owner,
            operationName,
            currentPath,
            summaryText,
            warningText,
            directoryHistory,
            quickAccessStore,
            sourcePaths,
            allowSourceExclusion: false)?.DestinationDirectory;






    }

    internal FileOperationDestinationDialogResult? RequestDestinationSelection(
        IWin32Window owner,
        string operationName,
        string currentPath,
        string? summaryText,
        string? warningText,
        IReadOnlyList<string>? directoryHistory,
        QuickAccessStore? quickAccessStore = null,
        IReadOnlyList<string>? sourcePaths = null,
        bool allowSourceExclusion = false)
    {
        string displayOperationName = ResolveDestinationOperationDisplayName(operationName);
        string prompt = UiText.Format("dialog.move_destination.operation_prompt", displayOperationName);
        if (directoryHistory != null || quickAccessStore is not null || sourcePaths is { Count: > 0 })
        {
            return MoveDestinationDialog.ShowSelection(
                owner,
                prompt,
                displayOperationName,
                currentPath,
                directoryHistory,
                summaryText,
                warningText,
                quickAccessStore,
                sourcePaths,
                allowSourceExclusion);
        }

        string? input = SimpleInputDialog.ShowNullable(
            prompt,
            displayOperationName,
            currentPath,
            new SimpleInputDialog.DisplayOptions(
                summaryText,
                warningText,
                EnableDirectoryCompletion: true));
        return input is null
            ? null
            : new FileOperationDestinationDialogResult(input, SourcePaths: null);
    }

    private static string ResolveDestinationOperationDisplayName(string operationName)
    {
        return operationName switch
        {
            "コピー" or "Copy" => UiText.Get("application.file_operation.command.copy"),
            "移動" or "Move" => UiText.Get("application.file_operation.command.move"),
            _ => operationName
        };
    }

    public bool ConfirmCreateDirectory(
        IWin32Window owner,
        string destinationDirectory)
    {
        string message = FileOperationPresentationHelper.GetCreateDirectoryConfirmationMessage(destinationDirectory);
        DialogResult result = ShowCreateDirectoryConfirmationDialog(owner, message);
        return result == DialogResult.Yes;
    }

    private DialogResult ShowCreateDirectoryConfirmationDialog(IWin32Window owner, string message)
    {
        (string title, string yesButton, string noButton) = GetCreateDirectoryConfirmationLabels();
        using (var form = new System.Windows.Forms.Form())
        {
            form.Text = title;
            form.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
            form.MaximizeBox = false;
            form.MinimizeBox = false;
            form.ShowInTaskbar = false;
            form.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            form.ClientSize = new System.Drawing.Size(420, 140);

            var label = new System.Windows.Forms.Label
            {
                Text = message,
                Location = new System.Drawing.Point(15, 15),
                Size = new System.Drawing.Size(390, 60),
                TextAlign = System.Drawing.ContentAlignment.MiddleLeft
            };

            var btnYes = new System.Windows.Forms.Button
            {
                Text = yesButton,
                DialogResult = System.Windows.Forms.DialogResult.Yes,
                Location = new System.Drawing.Point(210, 90),
                Size = new System.Drawing.Size(90, 30)
            };

            var btnNo = new System.Windows.Forms.Button
            {
                Text = noButton,
                DialogResult = System.Windows.Forms.DialogResult.No,
                Location = new System.Drawing.Point(310, 90),
                Size = new System.Drawing.Size(90, 30)
            };

            form.Controls.Add(label);
            form.Controls.Add(btnYes);
            form.Controls.Add(btnNo);

            form.AcceptButton = btnYes;
            form.CancelButton = btnNo;

            return form.ShowDialog(owner);
        }
    }

    internal static (string Title, string YesButton, string NoButton) GetCreateDirectoryConfirmationLabels()
        => (
            UiText.Get("common.confirm"),
            UiText.Get("dialog.file_operation.create_directory.button_yes"),
            UiText.Get("dialog.file_operation.create_directory.button_no"));

    public bool ConfirmDelete(
        IWin32Window owner,
        SelectionResult selection,
        bool usePermanentDelete,
        string? currentPath,
        Action<string> showStatusMessage)
    {
        var dialog = FileOperationPresentationHelper.GetDeleteConfirmation(selection, usePermanentDelete);
        string? summaryText = FileOperationPresentationHelper.GetSelectionSummaryText(selection);
        string? warningText = FileOperationPresentationHelper.GetSelectionOutsideCurrentDirectoryWarning(selection, currentPath);

        bool requireAltYes = RequiresAltYes(usePermanentDelete, selection.Count, warningText);

        DialogResult result = DeleteConfirmDialog.Show(
            owner,
            dialog.Title,
            dialog.Message,
            dialog.Icon,
            summaryText,
            warningText,
            requireAltYes,
            usePermanentDelete);
        if (IsDeleteConfirmationAccepted(result))
        {
            return true;
        }

        showStatusMessage(GetDeleteCancellationStatusMessage());
        return false;
    }

    internal static string GetDeleteCancellationStatusMessage()
        => UiText.Get("application.file_operation.status.delete_cancelled");

    internal static bool IsDeleteConfirmationAccepted(DialogResult result)
        => result == DialogResult.Yes;

    public static bool RequiresAltYes(bool usePermanentDelete, int selectionCount, string? warningText)
    {
        return (usePermanentDelete && selectionCount > 1) || warningText != null;
    }

    public DeleteCancelResolution ShowDeleteCancelResolution(
        IWin32Window owner,
        int successCount,
        int pendingCount,
        int failedCount)
    {
        return DeleteCancelResolutionDialog.Show(owner, successCount, pendingCount, failedCount);
    }

    public ClipboardPasteChoice ChooseClipboardPasteMode(IWin32Window owner)
    {
        return ClipboardPasteChoiceDialog.ShowChoice(owner);
    }

    public PasteSameDirectoryConfirmAction ConfirmPasteSameDirectory(
        IWin32Window owner,
        string fileName,
        string suggestedName,
        bool showApplyToAll)
    {
        return PasteSameDirectoryConfirmDialog.Show(owner, fileName, suggestedName, showApplyToAll);
    }

    public CopyCollisionDecision ShowCopyCollision(
        IWin32Window owner,
        string sourcePath,
        string destPath)
    {
        return CopyCollisionDialog.Show(owner, sourcePath, destPath);
    }

    public DirectoryMergeDecision ShowCopyDirectoryMerge(
        IWin32Window owner,
        string sourcePath,
        string destPath)
    {
        return FolderMergeDialog.Show(owner, sourcePath, destPath);
    }

    public DirectoryMergeDecision ShowMoveDirectoryMerge(
        IWin32Window owner,
        string sourcePath,
        string destPath)
    {
        return FolderMergeDialog.Show(owner, sourcePath, destPath, "移動");
    }

    public DirectoryMergeDecision ShowPasteDirectoryMerge(
        IWin32Window owner,
        string sourcePath,
        string destPath,
        bool isCut)
    {
        return PasteFolderMergeDialog.Show(owner, sourcePath, destPath, isCut);
    }

    public PasteCollisionResolution ResolvePasteCollision(
        IWin32Window owner,
        string sourcePath,
        string destPath,
        bool allowRename,
        bool isCut,
        ref CopyCollisionDecision? applyToAllDecision)
    {
        return PasteCollisionResolver.Resolve(owner, sourcePath, destPath, allowRename, isCut, ref applyToAllDecision);
    }

    public IProgress<FileOperationProgress> CreateOperationProgress(
        string operationName,
        Action<string> showStatusMessage,
        Action<FileOperationProgress>? showProgress = null)
    {
        return new Progress<FileOperationProgress>(p =>
        {
            showProgress?.Invoke(p);
            showStatusMessage(FileOperationPresentationHelper.GetOperationProgressMessage(
                operationName,
                p.ProcessedCount,
                p.TotalCount,
                p.CurrentFileName));
        });
    }

    public IProgress<FileOperationProgress> CreatePasteProgress(
        bool isCut,
        Action<string> showStatusMessage,
        Action<FileOperationProgress>? showProgress = null)
    {
        return new Progress<FileOperationProgress>(p =>
        {
            showProgress?.Invoke(p);
            showStatusMessage(FileOperationPresentationHelper.GetPasteProgressMessage(
                isCut,
                p.ProcessedCount,
                p.TotalCount,
                p.CurrentFileName));
        });
    }

    public void ShowTypeMismatchConflict(IWin32Window owner, string conflictPath)
    {
        (string title, string message) = GetTypeMismatchConflictText(conflictPath);
        MessageBox.Show(
            message,
            title,
            MessageBoxButtons.OK,
            MessageBoxIcon.Error);
    }

    internal static (string Title, string Message) GetTypeMismatchConflictText(string conflictPath)
        => (
            UiText.Get("application.file_operation.destination.overwrite_error_title"),
            UiText.Format("application.file_operation.destination.type_mismatch", conflictPath));

    public void ShowInformationDialog(IWin32Window owner, string message, string title)
    {
        MessageBox.Show(message, title, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    public void ShowOperationError(IWin32Window owner, string operationDisplayName, string targetName, string detail)
    {
        MessageBox.Show(
            UiText.Format(
                "application.file_operation.dialog.operation_error",
                operationDisplayName,
                targetName,
                detail),
            UiText.Get("common.error"),
            MessageBoxButtons.OK,
            MessageBoxIcon.Error);
    }

    public void ShowUnexpectedOperationError(IWin32Window owner, string operationDisplayName, Exception ex)
    {
        MessageBox.Show(
            UiText.Format(
                "application.file_operation.dialog.unexpected_operation_error",
                operationDisplayName,
                ex.Message),
            UiText.Get("common.error"),
            MessageBoxButtons.OK,
            MessageBoxIcon.Error);
    }
}
