using MidFD.Models;
using MidFD.Services;

namespace MidFD.Presentation;

/// <summary>
/// Browser status summaryの表示モデルを組み立てるapplication/presentation境界。
/// Clipboardなどのshell状態は呼び出し側で解決し、ここでは表示意味だけを確定する。
/// </summary>
internal static class BrowserStatusSummaryProjection
{
    public static BrowserStatusSummaryState Build(
        int markCount,
        SelectionResult selection,
        BrowserClipboardStatusMode clipboardMode,
        int clipboardCount,
        bool canPaste,
        string? dragStatusText)
    {
        string targetText = selection.Count == 0
            ? UiText.Get("browser.status.target.none")
            : selection.HasMarkedSelection
                ? UiText.Get("browser.status.target.mark")
                : UiText.Get("browser.status.target.select");

        return new BrowserStatusSummaryState
        {
            MarkCount = markCount,
            SelectionCount = selection.Count,
            TargetText = targetText,
            ClipboardMode = clipboardMode,
            ClipboardCount = clipboardCount,
            CanPaste = canPaste,
            DragStatusText = dragStatusText
        };
    }
}
