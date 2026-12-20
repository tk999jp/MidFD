using System.Drawing;
using MidFD.Runtime;
using MidFD.Services;

namespace MidFD.Dialogs;

internal sealed class TransferFailureDecisionDialog : Form
{
    private readonly CheckBox _skipSameCategory;
    private bool _completed;

    internal event EventHandler<TransferFailureDecisionEventArgs>? DecisionSelected;

    internal TransferFailureDecisionDialog(FileOperationTransferFailurePrompt prompt)
    {
        Text = UiText.Format("dialog.transfer_failure.title", GetOperationDisplayName(prompt.OperationName));
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ControlBox = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(620, 245);
        MinimumSize = Size;
        KeyPreview = true;

        Label summary = new()
        {
            Left = 14,
            Top = 12,
            Width = 590,
            Height = 24,
            Text = UiText.Format("dialog.transfer_failure.summary", GetOperationDisplayName(prompt.OperationName), Path.GetFileName(prompt.SourcePath)),
            Font = new Font(SystemFonts.MessageBoxFont!, FontStyle.Bold),
            AutoEllipsis = true
        };
        TextBox details = new()
        {
            Name = "FailureDetails",
            Left = 14,
            Top = 40,
            Width = 590,
            Height = 74,
            Text = UiText.Format("dialog.transfer_failure.details", prompt.Detail, prompt.SourcePath, prompt.DestinationPath, Environment.NewLine),
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = true,
            HideSelection = false,
            BorderStyle = BorderStyle.FixedSingle
        };
        details.KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.A)
            {
                details.SelectAll();
                e.SuppressKeyPress = true;
                e.Handled = true;
            }
        };
        Label task = new()
        {
            Left = 14,
            Top = 116,
            Width = 590,
            Height = 22,
            Text = UiText.Format("dialog.transfer_failure.task_details", prompt.TaskId?.ToString("N") ?? UiText.Get("dialog.transfer_failure.normal_operation"), prompt.Attempt, prompt.Category),
            ForeColor = SystemColors.GrayText,
            AutoEllipsis = true
        };
        _skipSameCategory = new CheckBox
        {
            Left = 14,
            Top = 144,
            Width = 590,
            Height = 24,
            Text = UiText.Get("dialog.transfer_failure.skip_same_category"),
            Visible = prompt.CanSkipSameCategory,
            Enabled = prompt.CanSkipSameCategory
        };

        FlowLayoutPanel buttons = new()
        {
            Left = 14,
            Top = 184,
            Width = 590,
            Height = 42,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom
        };
        Button abort = CreateButton(UiText.Get("dialog.transfer_failure.abort"), () => Complete(FileOperationTransferFailureAction.Abort));
        Button skip = CreateButton(UiText.Get("dialog.transfer_failure.skip"), () => Complete(FileOperationTransferFailureAction.Skip));
        Button retry = CreateButton(UiText.Get("dialog.transfer_failure.retry"), () => Complete(FileOperationTransferFailureAction.Retry));
        abort.DialogResult = DialogResult.None;
        skip.Enabled = prompt.CanSkip;
        retry.Enabled = prompt.CanRetry;
        buttons.Controls.AddRange([abort, skip, retry]);
        Controls.AddRange([summary, details, task, _skipSameCategory, buttons]);
        AcceptButton = retry.Enabled ? retry : skip.Enabled ? skip : abort;
        CancelButton = abort;
        FormClosing += (_, _) => Complete(FileOperationTransferFailureAction.Abort);
        KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Escape)
            {
                return;
            }
            Complete(FileOperationTransferFailureAction.Abort);
            e.Handled = true;
            e.SuppressKeyPress = true;
        };
    }

    internal void CloseForCancellation()
    {
        Complete(FileOperationTransferFailureAction.Abort);
        if (!IsDisposed)
        {
            Close();
        }
    }

    private static Button CreateButton(string text, Action click)
    {
        Button button = new() { Text = text, AutoSize = true, Height = 30 };
        button.Click += (_, _) => click();
        return button;
    }

    private static string GetOperationDisplayName(string operationName) => operationName switch
    {
        "移動" => UiText.Get("dialog.transfer_registration.move_name"),
        "コピー" => UiText.Get("dialog.transfer_registration.copy_name"),
        _ => operationName
    };

    private void Complete(FileOperationTransferFailureAction action)
    {
        if (_completed)
        {
            return;
        }
        _completed = true;
        DecisionSelected?.Invoke(this, new TransferFailureDecisionEventArgs(
            new FileOperationTransferFailureResolution(action, _skipSameCategory.Checked)));
    }
}

internal sealed class TransferFailureDecisionEventArgs(FileOperationTransferFailureResolution resolution) : EventArgs
{
    internal FileOperationTransferFailureResolution Resolution { get; } = resolution;
}
