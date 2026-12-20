using MidFD.Models;
using MidFD.Services;

namespace MidFD.Presentation;

internal static class BrowserStatusSummaryFormatter
{
    public static string Format(BrowserStatusSummaryState state)
    {
        var parts = new List<string>
        {
            UiText.Format("browser.status.mark", state.MarkCount),
            UiText.Format("browser.status.select", state.SelectionCount)
        };

        if (!string.IsNullOrWhiteSpace(state.TargetText))
        {
            parts.Add(state.TargetText);
        }

        if (state.ClipboardMode != BrowserClipboardStatusMode.None && state.ClipboardCount > 0)
        {
            string clipboardKey = state.ClipboardMode == BrowserClipboardStatusMode.Cut
                ? "browser.status.clipboard.cut"
                : "browser.status.clipboard.copy";
            parts.Add(UiText.Format(clipboardKey, state.ClipboardCount));
        }
        else if (state.CanPaste)
        {
            parts.Add(UiText.Get("browser.status.clipboard.pasteAvailable"));
        }

        if (!string.IsNullOrWhiteSpace(state.DragStatusText))
        {
            parts.Add(state.DragStatusText!);
        }

        return string.Join(" / ", parts);
    }
}
