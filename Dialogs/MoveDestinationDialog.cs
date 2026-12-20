using System.Drawing;
using System.Linq;
using MidFD.Helpers;
using MidFD.Models;
using MidFD.Runtime;
using MidFD.Services;
using System.Runtime.InteropServices;

namespace MidFD.Dialogs;

public static class MoveDestinationDialog
{
    public static string? Show(
        IWin32Window owner,
        string prompt,
        string title,
        string defaultPath,
        IReadOnlyList<string>? history,
        string? summaryText,
        string? warningText,
        QuickAccessStore? quickAccessStore = null,
        IReadOnlyList<string>? sourcePaths = null)
        => ShowCore(
            owner,
            prompt,
            title,
            defaultPath,
            history,
            summaryText,
            warningText,
            quickAccessStore,
            sourcePaths,
            allowSourceExclusion: false,
            browseDestinationFolder: null)?.DestinationDirectory;

    internal static string? Show(
        IWin32Window owner,
        string prompt,
        string title,
        string defaultPath,
        IReadOnlyList<string>? history,
        string? summaryText,
        string? warningText,
        QuickAccessStore? quickAccessStore,
        IReadOnlyList<string>? sourcePaths,
        Func<IWin32Window, string, string?>? browseDestinationFolder)
        => ShowCore(
            owner,
            prompt,
            title,
            defaultPath,
            history,
            summaryText,
            warningText,
            quickAccessStore,
            sourcePaths,
            allowSourceExclusion: false,
            browseDestinationFolder)?.DestinationDirectory;

    internal static FileOperationDestinationDialogResult? ShowSelection(
        IWin32Window owner,
        string prompt,
        string title,
        string defaultPath,
        IReadOnlyList<string>? history,
        string? summaryText,
        string? warningText,
        QuickAccessStore? quickAccessStore,
        IReadOnlyList<string>? sourcePaths,
        bool allowSourceExclusion,
        Func<IWin32Window, string, string?>? browseDestinationFolder = null)
        => ShowCore(
            owner,
            prompt,
            title,
            defaultPath,
            history,
            summaryText,
            warningText,
            quickAccessStore,
            sourcePaths,
            allowSourceExclusion,
            browseDestinationFolder);

    private static FileOperationDestinationDialogResult? ShowCore(
        IWin32Window owner,
        string prompt,
        string title,
        string defaultPath,
        IReadOnlyList<string>? history,
        string? summaryText,
        string? warningText,
        QuickAccessStore? quickAccessStore,
        IReadOnlyList<string>? sourcePaths,
        bool allowSourceExclusion,
        Func<IWin32Window, string, string?>? browseDestinationFolder)
    {
        bool canOpenQuickAccess = quickAccessStore is not null;
        using Form form = new Form
        {
            FormBorderStyle = FormBorderStyle.Sizable,
            Text = title,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            AutoScaleMode = AutoScaleMode.Font,
            ClientSize = new Size(680, 320)
        };

        int contentWidth = form.ClientSize.Width - 32;
        int currentTop = 16;
        Label? summaryLabel = null;
        Label? sourceLabel = null;
        ListBox? sourceList = null;
        List<string>? remainingSources = null;
        bool canExcludeSources = false;

        if (!string.IsNullOrWhiteSpace(summaryText))
        {
            summaryLabel = new Label
            {
                Left = 16,
                Top = currentTop,
                Width = contentWidth,
                Text = summaryText
            };
            summaryLabel.Height = FileOperationDialogLayoutHelper.MeasureLabelHeight(summaryLabel, summaryLabel.Width, 42);
            form.Controls.Add(summaryLabel);
            currentTop = summaryLabel.Bottom + 10;
        }

        if (sourcePaths is { Count: > 0 })
        {
            string[] normalizedSources = sourcePaths
                .Where(static path => !string.IsNullOrWhiteSpace(path))
                .Select(Path.GetFullPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (normalizedSources.Length > 0)
            {
                remainingSources = normalizedSources.ToList();
                canExcludeSources = allowSourceExclusion;
                sourceLabel = new()
                {
                    Left = 16,
                    Top = currentTop,
                    Width = contentWidth,
                    Height = 22,
                    Text = BuildSourceLocationText(remainingSources),
                    AutoEllipsis = true
                };
                currentTop = sourceLabel.Bottom + 2;
                sourceList = new()
                {
                    Name = "MoveDestinationTargetsList",
                    Left = 16,
                    Top = currentTop,
                    Width = contentWidth,
                    HorizontalScrollbar = true,
                    IntegralHeight = false,
                    SelectionMode = canExcludeSources ? SelectionMode.MultiExtended : SelectionMode.None,
                    AccessibleName = UiText.Get("dialog.move_destination.targets_accessible_name")
                };
                sourceList.Items.AddRange(BuildSourceDisplayPaths(remainingSources));
                int itemRowHeight = sourceList.ItemHeight > 0
                    ? sourceList.ItemHeight
                    : Math.Max(16, sourceList.Font.Height + 2);
                int visibleRows = remainingSources.Count == 1
                    ? 2
                    : Math.Clamp(remainingSources.Count, 2, 5);
                sourceList.Height = (visibleRows * itemRowHeight) + (SystemInformation.BorderSize.Height * 2) + 4;
                form.Controls.Add(sourceLabel);
                form.Controls.Add(sourceList);
                currentTop = sourceList.Bottom + 10;
            }
        }

        Label textLabel = new Label
        {
            Left = 16,
            Top = currentTop,
            Width = contentWidth,
            Text = prompt
        };
        textLabel.Height = FileOperationDialogLayoutHelper.MeasureLabelHeight(textLabel, textLabel.Width, 24);
        currentTop = textLabel.Bottom + 8;

        ComboBox inputBox = new ComboBox
        {
            Left = 16,
            Top = currentTop,
            Width = contentWidth - 190,
            DropDownStyle = ComboBoxStyle.DropDown,
            Text = defaultPath
        };

        Button browseButton = new Button
        {
            Left = inputBox.Right + 6,
            Top = inputBox.Top,
            AutoSize = true,
            Text = UiText.Get("dialog.move_destination.browse"),
            DialogResult = DialogResult.None,
            AccessibleName = UiText.Get("dialog.move_destination.browse_accessible_name"),
            AccessibleDescription = UiText.Get("dialog.move_destination.browse_accessible_description")
        };

        Button quickAccessButton = new Button
        {
            Left = browseButton.Right + 6,
            Top = inputBox.Top,
            Width = 96,
            AutoSize = true,
            Text = "QuickAccess",
            DialogResult = DialogResult.None,
            Enabled = canOpenQuickAccess,
            AccessibleName = UiText.Get("dialog.move_destination.quick_access_accessible_name"),
            AccessibleDescription = UiText.Get("dialog.move_destination.quick_access_accessible_description")
        };
        Label quickAccessHint = new()
        {
            Left = 16,
            Top = inputBox.Bottom + 4,
            Width = contentWidth,
            Height = 20,
            Text = UiText.Get("dialog.move_destination.keyboard_hint"),
            ForeColor = SystemColors.GrayText
        };
        currentTop = quickAccessHint.Bottom + 8;

        var normalizedHistory = new List<string>();
        int filteredEmpty = 0;
        int filteredNotExists = 0;
        int filteredDuplicate = 0;
        int keptSameAsDefault = 0;
        if (history != null)
        {
            string normDefault = (defaultPath ?? string.Empty).TrimEnd('\\', '/');
            foreach (var h in history)
            {
                if (string.IsNullOrWhiteSpace(h))
                {
                    filteredEmpty++;
                    continue;
                }

                string normalized = h.Trim();
                if (!Directory.Exists(normalized))
                {
                    filteredNotExists++;
                    continue;
                }

                string normH = normalized.TrimEnd('\\', '/');
                if (string.Equals(normH, normDefault, StringComparison.OrdinalIgnoreCase))
                {
                    keptSameAsDefault++;
                }

                if (normalizedHistory.Any(x => string.Equals(x.TrimEnd('\\', '/'), normH, StringComparison.OrdinalIgnoreCase)))
                {
                    filteredDuplicate++;
                    continue;
                }

                normalizedHistory.Add(normalized);
            }
        }

        LogService.Info(
            $"[DirectoryMoveHistory] source=MoveDestinationDialog rawCount={history?.Count ?? 0} visibleCount={normalizedHistory.Count} " +
            $"filteredEmpty={filteredEmpty} filteredNotExists={filteredNotExists} filteredDuplicate={filteredDuplicate} " +
            $"keptSameAsDefault={keptSameAsDefault} defaultPath='{defaultPath ?? string.Empty}'");

        foreach (var path in normalizedHistory)
        {
            inputBox.Items.Add(path);
        }

        Label? warningLabel = null;
        if (!string.IsNullOrWhiteSpace(warningText))
        {
            warningLabel = new Label
            {
                Left = 16,
                Top = currentTop,
                Width = contentWidth,
                Text = warningText,
                ForeColor = Color.Firebrick
            };
            warningLabel.Height = FileOperationDialogLayoutHelper.MeasureLabelHeight(warningLabel, warningLabel.Width, 32);
            currentTop = warningLabel.Bottom;
        }

        Button btnOk = new Button
        {
            Name = "MoveDestinationOkButton",
            Text = UiText.Get("dialog.move_destination.ok"),
            MinimumSize = new Size(80, 30),
            DialogResult = DialogResult.OK
        };
        Button btnCancel = new Button
        {
            Name = "MoveDestinationCancelButton",
            Text = UiText.Get("dialog.move_destination.cancel"),
            MinimumSize = new Size(80, 30),
            DialogResult = DialogResult.Cancel
        };

        form.Controls.Add(textLabel);
        form.Controls.Add(inputBox);
        form.Controls.Add(browseButton);
        form.Controls.Add(quickAccessButton);
        form.Controls.Add(quickAccessHint);
        if (warningLabel != null)
        {
            form.Controls.Add(warningLabel);
        }
        form.Controls.Add(btnOk);
        form.Controls.Add(btnCancel);

        (int InputHeight, int ButtonHeight, int BrowseWidth, int QuickWidth, int RowHeight) MeasureDestinationRowMetrics()
        {
            int inputHeight = Math.Max(inputBox.PreferredHeight, 24);
            Size browsePreferred = browseButton.GetPreferredSize(Size.Empty);
            Size quickPreferred = quickAccessButton.GetPreferredSize(Size.Empty);
            int buttonHeight = Math.Max(Math.Max(browsePreferred.Height, quickPreferred.Height), inputHeight);
            int browseWidth = browsePreferred.Width;
            int quickWidth = Math.Max(96, quickPreferred.Width);
            int rowHeight = Math.Max(inputHeight, buttonHeight);
            return (inputHeight, buttonHeight, browseWidth, quickWidth, rowHeight);
        }

        int MeasureSourceListHeight(int desiredRows)
        {
            if (sourceList is null)
            {
                return 0;
            }
            int itemRowHeight = sourceList.ItemHeight > 0
                ? sourceList.ItemHeight
                : Math.Max(16, sourceList.Font.Height + 2);
            return (desiredRows * itemRowHeight) + (SystemInformation.BorderSize.Height * 2) + 4;
        }

        int MeasureContentHeightForWidth(int clientWidth, int listHeight)
        {
            int width = Math.Max(1, clientWidth - 32);
            int top = 16;
            if (summaryLabel is not null)
            {
                top += FileOperationDialogLayoutHelper.MeasureLabelHeight(summaryLabel, width, 42) + 10;
            }
            if (sourceLabel is not null && sourceList is not null)
            {
                top += 22 + 2 + listHeight + 10;
            }
            top += FileOperationDialogLayoutHelper.MeasureLabelHeight(textLabel, width, 24) + 8;
            var rowMetrics = MeasureDestinationRowMetrics();
            top += rowMetrics.RowHeight + 4;
            top += quickAccessHint.Height + 8;
            if (warningLabel is not null && !string.IsNullOrWhiteSpace(warningLabel.Text))
            {
                top += FileOperationDialogLayoutHelper.MeasureLabelHeight(warningLabel, width, 32) + 8;
            }
            return top;
        }

        int initialRows = sourceList is null
            ? 0
            : sourceList.Items.Count == 1
                ? 2
                : Math.Clamp(sourceList.Items.Count, 2, 5);
        int initialContentBottom = MeasureContentHeightForWidth(680, MeasureSourceListHeight(initialRows));
        Control? actionRow = FileOperationDialogLayoutHelper.ApplyModernBottomActionRow(
            form,
            new[] { btnOk, btnCancel },
            initialContentBottom,
            buttonGap: 10,
            contentGap: 16);

        void UpdateMinimumSize()
        {
            var rowMetrics = MeasureDestinationRowMetrics();
            int minClientWidth = Math.Max(600, 32 + 120 + rowMetrics.BrowseWidth + rowMetrics.QuickWidth + 12);
            int minimumListHeight = sourceList is null ? 0 : MeasureSourceListHeight(2);
            int actionHeight = actionRow?.Height ?? 52;
            int minContentHeight = MeasureContentHeightForWidth(minClientWidth, minimumListHeight) + actionHeight;
            Size nonClient = form.Size - form.ClientSize;
            form.MinimumSize = new Size(minClientWidth + nonClient.Width, minContentHeight + nonClient.Height);
        }

        void ApplyInitialAndMinimumSizes()
        {
            var rowMetrics = MeasureDestinationRowMetrics();
            int minClientWidth = Math.Max(600, 32 + 120 + rowMetrics.BrowseWidth + rowMetrics.QuickWidth + 12);
            int initialClientWidth = Math.Max(680, minClientWidth);
            int initialListHeight = MeasureSourceListHeight(initialRows);
            int minimumListHeight = sourceList is null ? 0 : MeasureSourceListHeight(2);
            int actionHeight = actionRow?.Height ?? 52;
            int initialHeight = MeasureContentHeightForWidth(initialClientWidth, initialListHeight) + actionHeight;
            int minContentHeight = MeasureContentHeightForWidth(minClientWidth, minimumListHeight) + actionHeight;
            Size nonClient = form.Size - form.ClientSize;
            form.MinimumSize = new Size(minClientWidth + nonClient.Width, minContentHeight + nonClient.Height);
            form.ClientSize = new Size(initialClientWidth, Math.Max(minContentHeight, initialHeight));
        }

        void LayoutControls()
        {
            int width = Math.Max(1, form.ClientSize.Width - 32);
            form.PerformLayout();
            int top = 16;
            if (summaryLabel is not null)
            {
                summaryLabel.SetBounds(16, top, width, FileOperationDialogLayoutHelper.MeasureLabelHeight(summaryLabel, width, 42));
                top = summaryLabel.Bottom + 10;
            }

            if (sourceLabel is not null && sourceList is not null)
            {
                sourceLabel.SetBounds(16, top, width, 22);
                sourceList.SetBounds(16, sourceLabel.Bottom + 2, width, sourceList.Height);
                top = sourceList.Top;
            }

            textLabel.SetBounds(16, 0, width,
                FileOperationDialogLayoutHelper.MeasureLabelHeight(textLabel, width, 24));
            var rowMetrics = MeasureDestinationRowMetrics();
            quickAccessHint.SetBounds(16, 0, width, quickAccessHint.Height);
            bool hasWarning = warningLabel is not null && !string.IsNullOrWhiteSpace(warningLabel.Text);
            int warningHeight = hasWarning
                ? FileOperationDialogLayoutHelper.MeasureLabelHeight(warningLabel!, width, 32)
                : 0;
            int afterListHeight = textLabel.Height + 8 + rowMetrics.RowHeight + 4 + quickAccessHint.Height + 8
                + (hasWarning ? warningHeight + 8 : 0);

            int actionTop = actionRow?.Top ?? form.ClientSize.Height - 72;
            if (sourceList is not null)
            {
                int minimumListHeight = MeasureSourceListHeight(2);
                int listHeight = Math.Max(minimumListHeight, actionTop - top - afterListHeight - 10);
                sourceList.Height = listHeight;
                top = sourceList.Bottom + 10;
            }

            textLabel.Top = top;
            int rowTop = textLabel.Bottom + 8;
            int inputWidth = Math.Max(120, width - rowMetrics.BrowseWidth - rowMetrics.QuickWidth - 12);
            inputBox.SetBounds(16, rowTop + ((rowMetrics.RowHeight - rowMetrics.InputHeight) / 2), inputWidth, rowMetrics.InputHeight);
            int buttonTop = rowTop + ((rowMetrics.RowHeight - rowMetrics.ButtonHeight) / 2);
            browseButton.SetBounds(inputBox.Right + 6, buttonTop, rowMetrics.BrowseWidth, rowMetrics.ButtonHeight);
            quickAccessButton.SetBounds(browseButton.Right + 6, buttonTop, rowMetrics.QuickWidth, rowMetrics.ButtonHeight);
            quickAccessHint.Top = rowTop + rowMetrics.RowHeight + 4;
            if (warningLabel is not null)
            {
                warningLabel.Visible = hasWarning;
                if (hasWarning)
                {
                    warningLabel.SetBounds(16, quickAccessHint.Bottom + 8, width, warningHeight);
                }
            }
        }

        ApplyInitialAndMinimumSizes();
        form.Load += (_, _) =>
        {
            ApplyInitialAndMinimumSizes();
            LayoutControls();
        };
        form.Resize += (_, _) => LayoutControls();
        LayoutControls();

        ContextMenuStrip? sourceContextMenu = null;
        if (canExcludeSources && sourceList is not null && remainingSources is not null)
        {
            void RemoveSelectedSources()
            {
                if (sourceList.SelectedIndices.Count == 0)
                {
                    return;
                }

                int[] indicesDescending = sourceList.SelectedIndices
                    .Cast<int>()
                    .OrderByDescending(static index => index)
                    .ToArray();
                foreach (int index in indicesDescending)
                {
                    if (index >= 0 && index < remainingSources.Count)
                    {
                        remainingSources.RemoveAt(index);
                    }
                }

                if (sourceLabel is not null)
                {
                    sourceLabel.Text = BuildSourceLocationText(remainingSources);
                }

                sourceList.BeginUpdate();
                try
                {
                    sourceList.Items.Clear();
                    sourceList.Items.AddRange(BuildSourceDisplayPaths(remainingSources));
                }
                finally
                {
                    sourceList.EndUpdate();
                }

                var updatedSelection = new SelectionResult(remainingSources, hasMarkedSelection: false);
                if (summaryLabel is not null)
                {
                    summaryLabel.Text = FileOperationPresentationHelper.BuildSelectionSummaryText(updatedSelection);
                }

                if (warningLabel is not null)
                {
                    string? updatedWarning = FileOperationPresentationHelper.BuildSelectionOutsideCurrentDirectoryWarning(
                        updatedSelection,
                        defaultPath ?? string.Empty);
                    warningLabel.Text = updatedWarning ?? string.Empty;
                    warningLabel.Visible = !string.IsNullOrWhiteSpace(updatedWarning);
                }

                btnOk.Enabled = remainingSources.Count > 0;
                UpdateMinimumSize();
                LayoutControls();
            }

            sourceContextMenu = new ContextMenuStrip();
            var removeMenuItem = new ToolStripMenuItem(UiText.Get("dialog.move_destination.remove_selected"))
            {
                Name = "MoveDestinationRemoveSelectedMenuItem",
                ShortcutKeyDisplayString = "Del"
            };
            removeMenuItem.Click += (_, _) => RemoveSelectedSources();
            sourceContextMenu.Items.Add(removeMenuItem);
            sourceContextMenu.Opening += (_, _) =>
            {
                removeMenuItem.Enabled = sourceList.SelectedIndices.Count > 0;
            };
            sourceList.ContextMenuStrip = sourceContextMenu;

            sourceList.MouseDown += (_, e) =>
            {
                if (e.Button != MouseButtons.Right)
                {
                    return;
                }

                int index = sourceList.IndexFromPoint(e.Location);
                if (index < 0 || index >= sourceList.Items.Count)
                {
                    return;
                }

                if (!sourceList.GetSelected(index))
                {
                    sourceList.ClearSelected();
                    sourceList.SetSelected(index, true);
                }
            };

            sourceList.KeyDown += (_, e) =>
            {
                if (e.KeyData == (Keys.Control | Keys.A))
                {
                    sourceList.BeginUpdate();
                    try
                    {
                        for (int i = 0; i < sourceList.Items.Count; i++)
                        {
                            sourceList.SetSelected(i, true);
                        }
                    }
                    finally
                    {
                        sourceList.EndUpdate();
                    }
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return;
                }

                if (e.KeyData == Keys.Delete)
                {
                    RemoveSelectedSources();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
            };
        }

        form.FormClosing += (_, e) =>
        {
            if (form.DialogResult == DialogResult.OK && canExcludeSources && remainingSources is { Count: 0 })
            {
                e.Cancel = true;
            }
        };

        form.AcceptButton = btnOk;
        form.CancelButton = btnCancel;

        var historySelection = new Helpers.DirectoryHistorySelection(inputBox, normalizedHistory);
        Helpers.DirectoryPathCompletionController? completionController = null;
        bool pathEditingStarted = false;

        void OpenQuickAccess()
        {
            if (quickAccessStore is null || !quickAccessButton.Enabled)
            {
                return;
            }

            string? selectedPath = QuickAccessDialog.SelectDestination(form, quickAccessStore, inputBox.Text);
            if (selectedPath is not null)
            {
                inputBox.Text = selectedPath;
                inputBox.SelectionStart = inputBox.Text.Length;
                inputBox.SelectionLength = 0;
                pathEditingStarted = true;
            }

            if (!form.IsDisposed && form.Visible)
            {
                inputBox.Focus();
            }
        }

        void OpenBrowse()
        {
            string currentPath = inputBox.Text.Trim();
            string? selectedPath;
            if (browseDestinationFolder is not null)
            {
                selectedPath = browseDestinationFolder(form, currentPath);
            }
            else
            {
                using FolderBrowserDialog dialog = new()
                {
                    Description = UiText.Get("dialog.move_destination.select_folder_description"),
                    UseDescriptionForTitle = true,
                    ShowNewFolderButton = true
                };
                if (!string.IsNullOrWhiteSpace(currentPath) && Directory.Exists(currentPath))
                {
                    dialog.InitialDirectory = currentPath;
                    dialog.SelectedPath = currentPath;
                }
                selectedPath = dialog.ShowDialog(form) == DialogResult.OK ? dialog.SelectedPath : null;
            }

            if (!string.IsNullOrWhiteSpace(selectedPath))
            {
                inputBox.Text = selectedPath;
                inputBox.SelectionStart = inputBox.Text.Length;
                inputBox.SelectionLength = 0;
                pathEditingStarted = true;
            }

            if (!form.IsDisposed && form.Visible)
            {
                inputBox.Focus();
            }
        }

        browseButton.Click += (_, _) => OpenBrowse();
        quickAccessButton.Click += (_, _) => OpenQuickAccess();

        inputBox.DropDown += (_, _) => historySelection.SynchronizeIndexFromText();

        inputBox.SelectionChangeCommitted += (_, _) =>
        {
            historySelection.RecordSelectionChangeCommitted();
        };

        try
        {
            completionController = Helpers.DirectoryPathCompletionController.Attach(
                inputBox,
                new Helpers.DirectoryPathCompletionOptions
                {
                    ShowOnTextChanged = false
                });

            inputBox.KeyDown += (_, e) =>
            {
                bool fullPathSelected = inputBox.SelectionStart == 0
                    && inputBox.SelectionLength == inputBox.Text.Length;
                if (quickAccessButton.Enabled && MoveDestinationQuickAccessKeyPolicy.ShouldOpenSelector(
                        e.KeyData,
                        pathEditingStarted,
                        fullPathSelected,
                        completionController?.IsCompletionPopupVisible == true,
                        inputBox.DroppedDown,
                        IsImeCompositionActive()))
                {
                    OpenQuickAccess();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return;
                }

                if (!e.Alt && !e.Control && !e.Shift)
                {
                    pathEditingStarted = true;
                }

                if (MoveDestinationHistoryKeyPolicy.ShouldOpenHistoryDropDown(
                        e.KeyData,
                        hasHistory: normalizedHistory.Count > 0,
                        completionPopupVisible: completionController?.IsCompletionPopupVisible == true,
                        dropDownOpen: inputBox.DroppedDown,
                        selectionStart: inputBox.SelectionStart,
                        selectionLength: inputBox.SelectionLength,
                        textLength: inputBox.Text.Length,
                        handled: e.Handled,
                        suppressKeyPress: e.SuppressKeyPress))
                {
                    inputBox.DroppedDown = true;
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return;
                }

                if (e.Handled || e.SuppressKeyPress)
                {
                    return;
                }

                if (completionController?.IsCompletionPopupVisible == true)
                {
                    return;
                }

                if (!historySelection.MoveSelection(e.KeyCode))
                {
                    return;
                }
                e.Handled = true;
                e.SuppressKeyPress = true;
            };

            form.Shown += (_, _) =>
            {
                pathEditingStarted = false;
                inputBox.SelectAll();
                inputBox.Focus();
            };

            inputBox.MouseDown += (_, _) => pathEditingStarted = true;

            form.FormClosed += (_, _) =>
            {
                completionController?.Dispose();
                completionController = null;
            };

            return form.ShowDialog(owner) == DialogResult.OK
                && (!canExcludeSources || remainingSources is { Count: > 0 })
                ? new FileOperationDestinationDialogResult(
                    inputBox.Text,
                    canExcludeSources ? remainingSources!.ToArray() : null)
                : null;
        }
        finally
        {
            sourceContextMenu?.Dispose();
            completionController?.Dispose();
        }
    }

    internal static bool IsImeCompositionActive()
    {
        IntPtr focus = GetFocus();
        if (focus == IntPtr.Zero)
        {
            return false;
        }

        IntPtr context = ImmGetContext(focus);
        if (context == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            return ImmGetCompositionStringW(context, 0x0008, IntPtr.Zero, 0) > 0;
        }
        finally
        {
            ImmReleaseContext(focus, context);
        }
    }

    internal static string BuildSourceLocationText(IReadOnlyList<string> sourcePaths)
    {
        ArgumentNullException.ThrowIfNull(sourcePaths);
        if (sourcePaths.Count == 0)
        {
            return UiText.Get("dialog.move_destination.no_targets");
        }
        string? commonParent = FindCommonParent(sourcePaths);
        if (commonParent is null)
        {
            return UiText.Format(
                sourcePaths.Count == 1
                    ? "dialog.move_destination.targets_full_paths_single"
                    : "dialog.move_destination.targets_full_paths",
                sourcePaths.Count);
        }

        return sourcePaths.Count == 1
            ? UiText.Format("dialog.move_destination.targets_common_parent_single", commonParent)
            : UiText.Format("dialog.move_destination.targets_common_parent", sourcePaths.Count, commonParent);
    }

    internal static object[] BuildSourceDisplayPaths(IReadOnlyList<string> sourcePaths)
    {
        ArgumentNullException.ThrowIfNull(sourcePaths);
        string? commonParent = FindCommonParent(sourcePaths);
        return sourcePaths.Select(path => (object)(commonParent is null
                ? path
                : Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } name
                    ? name
                    : path))
            .ToArray();
    }

    private static string? FindCommonParent(IReadOnlyList<string> sourcePaths)
    {
        if (sourcePaths.Count == 0)
        {
            return null;
        }
        string? parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(sourcePaths[0]));
        if (string.IsNullOrWhiteSpace(parent))
        {
            return null;
        }
        return sourcePaths.All(path => string.Equals(
            Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path)),
            parent,
            StringComparison.OrdinalIgnoreCase))
            ? parent
            : null;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetFocus();

    [DllImport("imm32.dll")]
    private static extern IntPtr ImmGetContext(IntPtr hWnd);

    [DllImport("imm32.dll", CharSet = CharSet.Unicode)]
    private static extern int ImmGetCompositionStringW(IntPtr hImc, int index, IntPtr buffer, int bufferLength);

    [DllImport("imm32.dll")]
    private static extern bool ImmReleaseContext(IntPtr hWnd, IntPtr hImc);
}

internal static class MoveDestinationQuickAccessKeyPolicy
{
    internal static bool ShouldOpenSelector(
        Keys keyData,
        bool pathEditingStarted,
        bool fullPathSelected,
        bool completionPopupVisible,
        bool dropDownOpen,
        bool imeCompositionActive)
    {
        if ((keyData & Keys.KeyCode) != Keys.Q
            || completionPopupVisible
            || dropDownOpen
            || imeCompositionActive)
        {
            return false;
        }

        if ((keyData & Keys.Alt) == Keys.Alt)
        {
            return true;
        }

        if ((keyData & (Keys.Control | Keys.Shift)) != Keys.None)
        {
            return false;
        }

        return !pathEditingStarted && fullPathSelected;
    }
}

internal static class MoveDestinationHistoryKeyPolicy
{
    internal static bool ShouldOpenHistoryDropDown(
        Keys keyData,
        bool hasHistory,
        bool completionPopupVisible,
        bool dropDownOpen,
        int selectionStart,
        int selectionLength,
        int textLength,
        bool handled = false,
        bool suppressKeyPress = false)
    {
        return keyData == Keys.Right
            && hasHistory
            && !completionPopupVisible
            && !dropDownOpen
            && !handled
            && !suppressKeyPress
            && textLength > 0
            && selectionStart == 0
            && selectionLength == textLength;
    }
}
