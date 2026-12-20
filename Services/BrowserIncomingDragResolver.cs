using MidFD.Models;

namespace MidFD.Services;

internal static class BrowserIncomingDragResolver
{
    private const int LeftMouseButtonMask = 1;
    private const int RightMouseButtonMask = 2;
    private const int ShiftMask = 4;
    private const int ControlMask = 8;

    public static bool IsSameVolume(IReadOnlyList<string>? sourcePaths, string? destinationDirectory)
    {
        if (sourcePaths == null || sourcePaths.Count == 0 || string.IsNullOrWhiteSpace(destinationDirectory))
        {
            return false;
        }

        string destinationRoot = NetworkPathResolutionPolicy.GetPathRoot(destinationDirectory);
        if (!IsComparableVolumeRoot(destinationRoot))
        {
            return false;
        }

        foreach (string sourcePath in sourcePaths)
        {
            if (string.IsNullOrWhiteSpace(sourcePath))
            {
                return false;
            }

            string sourceRoot = NetworkPathResolutionPolicy.GetPathRoot(sourcePath);
            if (!IsComparableVolumeRoot(sourceRoot)
                || !string.Equals(sourceRoot, destinationRoot, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsComparableVolumeRoot(string root)
        => !string.IsNullOrWhiteSpace(root)
           && !string.Equals(root, "<empty>", StringComparison.Ordinal)
           && !string.Equals(root, "<none>", StringComparison.Ordinal)
           && !string.Equals(root, "<invalid>", StringComparison.Ordinal);

    public static BrowserIncomingDragDecision Resolve(
        bool isBrowserMode,
        bool isReadOnly,
        bool isClipboardBusy,
        bool hasInternalDragArchiveMarker,
        bool hasFileDrop,
        bool hasImageData,
        bool hasPotentialUrlData,
        bool hasOutlookAttachmentDrop,
        int keyState,
        bool isSameVolume = false)
    {
        if (!isBrowserMode)
        {
            return Blocked("uiModeNotBrowser");
        }

        if (isReadOnly)
        {
            return Blocked("readOnlyBlocked");
        }

        if (hasInternalDragArchiveMarker)
        {
            return Blocked("internalMarkerBlocked");
        }

        if (isClipboardBusy)
        {
            return Blocked("clipboardBusyBlocked");
        }

        bool isFileLikeDrop = hasFileDrop || hasOutlookAttachmentDrop;
        if (!isFileLikeDrop && !hasImageData && !hasPotentialUrlData)
        {
            return Blocked("unsupportedFormat");
        }

        if (!isFileLikeDrop)
        {
            return new BrowserIncomingDragDecision
            {
                Effect = BrowserDragDropEffect.Copy,
                Intent = BrowserDragDropIntent.Copy,
                Reason = hasImageData ? "imageAccepted" : "imageUrlAccepted",
                StatusText = "Drag: Copy"
            };
        }

        bool isRightDrag = (keyState & RightMouseButtonMask) != 0;
        if (isRightDrag)
        {
            return new BrowserIncomingDragDecision
            {
                Effect = BrowserDragDropEffect.Copy | BrowserDragDropEffect.Move,
                Intent = BrowserDragDropIntent.Prompt,
                Reason = "rightDragPrompt",
                StatusText = "Drag: 操作を選択",
                IsFileDrop = true
            };
        }

        if ((keyState & ControlMask) != 0 || hasOutlookAttachmentDrop)
        {
            return new BrowserIncomingDragDecision
            {
                Effect = BrowserDragDropEffect.Copy,
                Intent = BrowserDragDropIntent.Copy,
                Reason = (keyState & ControlMask) != 0 ? "ctrlCopy" : "defaultCopy",
                StatusText = "Drag: Copy",
                IsFileDrop = true
            };
        }

        if ((keyState & ShiftMask) != 0)
        {
            return new BrowserIncomingDragDecision
            {
                Effect = BrowserDragDropEffect.Move,
                Intent = BrowserDragDropIntent.Move,
                Reason = "shiftMove",
                StatusText = "Drag: Move",
                IsFileDrop = true
            };
        }

        if (isSameVolume)
        {
            return new BrowserIncomingDragDecision
            {
                Effect = BrowserDragDropEffect.Move,
                Intent = BrowserDragDropIntent.Move,
                Reason = "sameVolumeMove",
                StatusText = "Drag: Move",
                IsFileDrop = true
            };
        }

        return new BrowserIncomingDragDecision
        {
            Effect = BrowserDragDropEffect.Copy,
            Intent = BrowserDragDropIntent.Copy,
            Reason = "defaultCopy",
            StatusText = "Drag: Copy",
            IsFileDrop = true
        };
    }

    private static BrowserIncomingDragDecision Blocked(string reason)
    {
        return new BrowserIncomingDragDecision
        {
            Effect = BrowserDragDropEffect.None,
            Intent = BrowserDragDropIntent.None,
            Reason = reason,
            StatusText = "Drag: Drop不可"
        };
    }
}
