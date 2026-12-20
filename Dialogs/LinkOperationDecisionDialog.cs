using MidFD.Services;

namespace MidFD.Dialogs;

internal enum LinkOperationDecision
{
    Preserve,
    Skip,
    Cancel
}

internal static class LinkOperationDecisionDialog
{
    public static LinkOperationDecision Show(IWin32Window owner, LinkOperationPlan plan)
    {
        string message = UiText.Format(
            "dialog.link_operation_decision.message",
            plan.FileSymbolicLinkCount,
            plan.DirectorySymbolicLinkCount,
            plan.JunctionCount,
            plan.UnsupportedCount);
        return MessageBox.Show(owner, message, UiText.Get("dialog.link_operation_decision.title"), MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning) switch
        {
            DialogResult.Yes => LinkOperationDecision.Preserve,
            DialogResult.No => LinkOperationDecision.Skip,
            _ => LinkOperationDecision.Cancel
        };
    }
}
