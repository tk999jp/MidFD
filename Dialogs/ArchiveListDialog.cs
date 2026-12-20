using MidFD.Models;
using MidFD.Services;
using MidFD.Commands;
using MidFD.Runtime;
using System.Threading.Tasks;

namespace MidFD.Dialogs;

public sealed class ArchiveListDialog : Form
{
    private const int MarkColumnIndex = 0;
    private const int TypeColumnIndex = 1;
    private const int NameColumnIndex = 2;
    private const int SizeColumnIndex = 3;
    private const int ModifiedColumnIndex = 4;
    private const int LocationColumnIndex = 5;

    private readonly string _archivePath;
    private readonly string _initialExtractDirectory;
    private readonly IReadOnlyList<ArchiveEntry> _allEntries;
    private readonly ListView _listView;
    private readonly Label _summaryLabel;
    private readonly Label _actionHintLabel;
    private readonly Button _extractSelectedButton;
    private readonly Button _extractAllButton;
    private readonly Button _closeButton;
    private readonly HashSet<string> _markedEntryPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly bool _isReadOnly;
    private readonly Label _statusLabel;
    private readonly Label _currentPathLabel;
    private string _currentPath = string.Empty;
    private ArchiveListSortColumn _sortColumn = ArchiveListSortColumn.Name;
    private SortOrder _sortOrder = SortOrder.Ascending;
    private ArchiveTextPreviewForm? _activeTextPreviewForm;
    private long _navigationVersion;
    private bool _suppressPreviewRefresh;
    private readonly Action? _beforeNavigationRender;

    public ArchiveExtractRequest? PendingExtractRequest { get; private set; }

    private readonly string? _dateFormat;
    private readonly string? _sizeFormat;
    private readonly string? _sevenZipPath;
    private readonly Func<string, ExternalUrlLaunchResult>? _launchExternalUrl;
    private readonly Func<string, bool>? _dispatchCopySelection;
    private readonly Action<IWin32Window?, string>? _showCopyErrorDialogHandler;
    private readonly Guid _navigationSessionId;
    private readonly Func<ArchiveListNavigationCommandContext, bool>? _dispatchNavigation;
    private readonly Func<ArchiveTextPreviewCommandContext, bool>? _dispatchTextPreview;
    private readonly QuickAccessStore? _quickAccessStore;

    public ArchiveListDialog(
        string archivePath,
        IReadOnlyList<ArchiveEntry> entries,
        string initialExtractDirectory,
        bool isReadOnly = false,
        string? dateFormat = null,
        string? sizeFormat = null,
        string? sevenZipPath = null,
        QuickAccessStore? quickAccessStore = null)
        : this(archivePath, entries, initialExtractDirectory, isReadOnly, dateFormat, sizeFormat, sevenZipPath, null, null, quickAccessStore: quickAccessStore)
    {
    }

    internal ArchiveListDialog(
        string archivePath,
        IReadOnlyList<ArchiveEntry> entries,
        string initialExtractDirectory,
        bool isReadOnly,
        string? dateFormat,
        string? sizeFormat,
        string? sevenZipPath,
        Func<string, ExternalUrlLaunchResult>? launchExternalUrl,
        Func<string, bool>? dispatchCopySelection = null,
        Action<IWin32Window?, string>? showCopyErrorDialogHandler = null,
        Guid navigationSessionId = default,
        Func<ArchiveListNavigationCommandContext, bool>? dispatchNavigation = null,
        Func<ArchiveTextPreviewCommandContext, bool>? dispatchTextPreview = null,
        Action? beforeNavigationRender = null,
        QuickAccessStore? quickAccessStore = null)
    {
        _archivePath = archivePath;
        _initialExtractDirectory = initialExtractDirectory;
        _allEntries = entries;
        _isReadOnly = isReadOnly;
        _dateFormat = dateFormat;
        _sizeFormat = sizeFormat;
        _sevenZipPath = sevenZipPath;
        _launchExternalUrl = launchExternalUrl;
        _dispatchCopySelection = dispatchCopySelection;
        _showCopyErrorDialogHandler = showCopyErrorDialogHandler;
        _navigationSessionId = navigationSessionId;
        _dispatchNavigation = dispatchNavigation;
        _dispatchTextPreview = dispatchTextPreview;
        _beforeNavigationRender = beforeNavigationRender;
        _quickAccessStore = quickAccessStore;

        Text = UiText.Format("dialog.archive_list.title", Path.GetFileName(archivePath));
        ClientSize = new Size(800, 650);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        KeyPreview = true;
        AutoScaleMode = AutoScaleMode.Font;

        var titleLabel = new Label
        {
            Text = UiText.Format("dialog.archive_list.archive_path", archivePath),
            Location = new Point(10, 10),
            Size = new Size(500, 20),
            AutoEllipsis = true,
            Anchor = AnchorStyles.Top | AnchorStyles.Left
        };

        _statusLabel = new Label
        {
            Text = isReadOnly ? UiText.Get("dialog.archive_list.read_only_status") : UiText.Get("dialog.archive_list.normal_status"),
            Location = new Point(520, 10),
            Size = new Size(270, 20),
            ForeColor = isReadOnly ? Color.Tomato : Color.LightGreen,
            Font = new Font(Font, FontStyle.Bold),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            TextAlign = ContentAlignment.TopRight
        };

        _currentPathLabel = new Label
        {
            Location = new Point(10, 32),
            Size = new Size(780, 20),
            ForeColor = SystemColors.GrayText,
            AutoEllipsis = true,
            Anchor = AnchorStyles.Top | AnchorStyles.Left
        };

        _summaryLabel = new Label
        {
            Location = new Point(10, 54),
            Size = new Size(400, 20),
            ForeColor = SystemColors.GrayText,
            Anchor = AnchorStyles.Top | AnchorStyles.Left
        };

        _actionHintLabel = new Label
        {
            Location = new Point(420, 54),
            Size = new Size(370, 20),
            ForeColor = SystemColors.GrayText,
            Text = UiText.Get("dialog.archive_list.action_hint"),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            TextAlign = ContentAlignment.TopRight
        };

        _listView = new ListView
        {
            Location = new Point(10, 80),
            Size = new Size(780, 505),
            View = View.Details,
            FullRowSelect = true,
            GridLines = false,
            HideSelection = false,
            MultiSelect = true,
            ShowItemToolTips = true,
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            BackColor = MidFDColors.ListNormalBack,
            ForeColor = MidFDColors.ListNormalFore
        };
        _listView.Columns.Add(UiText.Get("dialog.archive_list.column.mark"), 52, HorizontalAlignment.Center);
        _listView.Columns.Add(UiText.Get("dialog.archive_list.column.type"), 68);
        _listView.Columns.Add(UiText.Get("dialog.archive_list.column.name"), 200);
        _listView.Columns.Add(UiText.Get("dialog.archive_list.column.size"), 90, HorizontalAlignment.Right);
        _listView.Columns.Add(UiText.Get("dialog.archive_list.column.modified"), 130);
        _listView.Columns.Add(UiText.Get("dialog.archive_list.column.location"), 150);
        _listView.ColumnClick += ListView_ColumnClick;
        _listView.SelectedIndexChanged += (_, _) => SyncCurrentRowFocus();
        _listView.KeyDown += ListView_KeyDown;
        _listView.DoubleClick += (_, _) => HandleNavigation();

        _listView.TabIndex = 0;
        _listView.TabStop = true;

        PopulateItems();

        var buttonPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 50,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(10, 5, 10, 10),
            WrapContents = false,
            TabStop = false
        };

        _closeButton = new Button
        {
            Text = UiText.Get("dialog.archive_list.close"),
            DialogResult = DialogResult.OK,
            AutoSize = true,
            MinimumSize = new Size(110, 30),
            Margin = new Padding(5, 0, 0, 0),
            TabIndex = 3,
            TabStop = true
        };

        _extractAllButton = new Button
        {
            Text = UiText.Get("dialog.archive_list.extract_all"),
            AutoSize = true,
            MinimumSize = new Size(110, 30),
            Margin = new Padding(5, 0, 0, 0),
            TabIndex = 2,
            TabStop = true
        };
        _extractAllButton.Click += (_, _) => BeginExtractAll();

        _extractSelectedButton = new Button
        {
            Text = UiText.Get("dialog.archive_list.extract_marked"),
            AutoSize = true,
            MinimumSize = new Size(110, 30),
            Margin = new Padding(5, 0, 0, 0),
            TabIndex = 1,
            TabStop = true
        };
        _extractSelectedButton.Click += (_, _) => BeginExtractMarked();

        buttonPanel.Controls.Add(_closeButton);
        buttonPanel.Controls.Add(_extractAllButton);
        buttonPanel.Controls.Add(_extractSelectedButton);

        Controls.Add(_listView);
        Controls.Add(buttonPanel);
        Controls.Add(_actionHintLabel);
        Controls.Add(_summaryLabel);
        Controls.Add(_currentPathLabel);
        Controls.Add(_statusLabel);
        Controls.Add(titleLabel);

        AcceptButton = _extractSelectedButton;
        CancelButton = _closeButton;

        Shown += (_, _) =>
        {
            if (_listView.Items.Count > 0)
            {
                _listView.Items[0].Selected = true;
                _listView.Items[0].Focused = true;
            }
            UpdateExtractButtonState();
            _listView.Focus();
        };

        KeyDown += ArchiveListDialog_KeyDown;
        FormClosed += (_, _) => _activeTextPreviewForm?.Close();
    }

    public void FocusListView()
    {
        Activate();
        _listView.Focus();
    }

    internal bool ApplyNavigation(ArchiveListNavigationExecution navigation)
    {
        if (navigation.SessionId != _navigationSessionId || IsDisposed || Disposing ||
            navigation.ExpectedVersion != _navigationVersion ||
            !string.Equals(_currentPath, navigation.PreviousPath, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return TryApplyPath(navigation.CurrentPath, navigation.ExpectedVersion + 1);
    }

    internal bool RollbackNavigation(ArchiveListNavigationExecution navigation)
    {
        if (navigation.SessionId != _navigationSessionId || IsDisposed || Disposing ||
            _navigationVersion != navigation.ExpectedVersion + 1 ||
            !string.Equals(_currentPath, navigation.CurrentPath, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return TryApplyPath(navigation.PreviousPath, navigation.ExpectedVersion);
    }

    internal bool CompleteNavigation(ArchiveListNavigationExecution navigation)
    {
        if (navigation.SessionId != _navigationSessionId || IsDisposed || Disposing ||
            _navigationVersion != navigation.ExpectedVersion + 1 ||
            !string.Equals(_currentPath, navigation.CurrentPath, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        UpdatePreviewIfFormOpen();
        return true;
    }

    private bool TryApplyPath(string path, long version)
    {
        string previousPath = _currentPath;
        long previousVersion = _navigationVersion;
        string? previousSelection = GetSelectedArchiveEntry()?.EntryPath;
        bool previousSuppressPreviewRefresh = _suppressPreviewRefresh;
        _suppressPreviewRefresh = true;
        try
        {
            _currentPath = path;
            _beforeNavigationRender?.Invoke();
            PopulateItems();
            FocusFirstVisibleItem();
            _navigationVersion = version;
            return true;
        }
        catch
        {
            _currentPath = previousPath;
            _navigationVersion = previousVersion;
            try
            {
                PopulateItems();
                RestoreSelection(previousSelection);
                UpdateDialogState();
            }
            catch
            {
                // The navigation is rejected even if a broken control prevents restoring its previous rows.
            }
            return false;
        }
        finally
        {
            _suppressPreviewRefresh = previousSuppressPreviewRefresh;
        }
    }

    private void RestoreSelection(string? entryPath)
    {
        if (string.IsNullOrEmpty(entryPath))
        {
            return;
        }

        foreach (ListViewItem item in _listView.Items)
        {
            if (item.Tag is ArchiveEntry entry &&
                string.Equals(entry.EntryPath, entryPath, StringComparison.OrdinalIgnoreCase))
            {
                item.Selected = true;
                item.Focused = true;
                item.EnsureVisible();
                return;
            }
        }
    }

    public void FocusPreviewText()
    {
        if (_activeTextPreviewForm != null && !_activeTextPreviewForm.IsDisposed && _activeTextPreviewForm.Visible)
        {
            _activeTextPreviewForm.Activate();
            _activeTextPreviewForm.TextBox.Focus();
        }
    }

    private void PopulateItems()
    {
        _listView.BeginUpdate();
        _listView.Items.Clear();

        if (!string.IsNullOrEmpty(_currentPath))
        {
            var upItem = new ListViewItem(string.Empty);
            upItem.SubItems.Add("UP");
            upItem.SubItems.Add("..");
            upItem.SubItems.Add(string.Empty);
            upItem.SubItems.Add(string.Empty);
            upItem.SubItems.Add(string.Empty);
            upItem.Tag = "UP";
            upItem.ForeColor = MidFDColors.ListDirectoryFore;
            _listView.Items.Add(upItem);
        }

        foreach (ArchiveEntry entry in BuildVisibleEntries(_allEntries, _currentPath))
        {
            var item = CreateItem(entry);
            _listView.Items.Add(item);
        }

        _listView.ListViewItemSorter = new ArchiveListItemComparer(_sortColumn, _sortOrder);
        _listView.Sort();
        _listView.EndUpdate();
        UpdateDialogState();
    }

    internal static IReadOnlyList<ArchiveEntry> BuildVisibleEntries(
        IReadOnlyList<ArchiveEntry> allEntries,
        string currentPath)
    {
        var visibleMap = new Dictionary<string, ArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (ArchiveEntry entry in allEntries)
        {
            string path = entry.EntryPath;
            if (!string.IsNullOrEmpty(currentPath))
            {
                if (!path.StartsWith(currentPath, StringComparison.OrdinalIgnoreCase)) continue;
                if (path.Length <= currentPath.Length) continue;
            }

            string relativePath = string.IsNullOrEmpty(currentPath) ? path : path[currentPath.Length..];
            if (entry.IsDirectory) relativePath = relativePath.TrimEnd('/');
            int firstSlash = relativePath.IndexOf('/');
            if (firstSlash < 0)
            {
                string key = entry.IsDirectory && !entry.EntryPath.EndsWith('/')
                    ? entry.EntryPath + "/"
                    : entry.EntryPath;
                visibleMap[key] = entry;
                continue;
            }

            string subDirRelative = relativePath[..(firstSlash + 1)];
            string subDirAbsolute = currentPath + subDirRelative;
            if (visibleMap.TryGetValue(subDirAbsolute, out ArchiveEntry? existing) && !existing.IsSyntheticDirectory)
            {
                continue;
            }

            visibleMap[subDirAbsolute] = new ArchiveEntry
            {
                EntryPath = subDirAbsolute,
                RawEntryPath = subDirAbsolute,
                Name = subDirRelative.TrimEnd('/'),
                IsDirectory = true,
                IsSyntheticDirectory = true
            };
        }

        return visibleMap.Values.ToArray();
    }

    private ListViewItem CreateItem(ArchiveEntry entry)
    {
        string sizeText = entry.IsDirectory
            ? string.Empty
            : (entry.Size != null
                ? FileSystemItemFactory.FormatDisplaySize(entry.Size.Value, _sizeFormat)
                : string.Empty);
        string modifiedText = entry.ModifiedAt != null
            ? FileSystemItemFactory.FormatDisplayDate(entry.ModifiedAt.Value, _dateFormat)
            : string.Empty;
        string nameText = string.IsNullOrWhiteSpace(entry.Name) ? entry.EntryPath : entry.Name;
        string locationText = BuildLocationText(entry);
        var item = new ListViewItem(string.Empty)
        {
            Tag = entry,
            ToolTipText = BuildEntryToolTip(entry, nameText, locationText, sizeText, modifiedText)
        };
        item.SubItems.Add(UiText.Get(entry.IsDirectory ? "dialog.archive_list.type.directory" : "dialog.archive_list.type.file"));
        item.SubItems.Add(nameText);
        item.SubItems.Add(sizeText);
        item.SubItems.Add(modifiedText);
        item.SubItems.Add(locationText);
        ApplyMarkIndicator(item);
        item.ForeColor = entry.IsDirectory ? MidFDColors.ListDirectoryFore : MidFDColors.ListFileFore;
        return item;
    }

    private static string BuildSummaryText(IReadOnlyList<ArchiveEntry> entries, string currentPath)
    {
        string pathText = string.IsNullOrEmpty(currentPath) ? "/" : "/" + currentPath.TrimEnd('/');
        int directoryCount = entries.Count(static entry => entry.IsDirectory);
        int fileCount = entries.Count - directoryCount;
        return entries.Count == 0
            ? $"[{pathText}] items: 0 (empty archive)"
            : $"[{pathText}] items: {entries.Count}  dirs: {directoryCount}  files: {fileCount}";
    }

    private void ListView_ColumnClick(object? sender, ColumnClickEventArgs e)
    {
        ArchiveListSortColumn clickedColumn = e.Column switch
        {
            TypeColumnIndex => ArchiveListSortColumn.Type,
            NameColumnIndex => ArchiveListSortColumn.Name,
            SizeColumnIndex => ArchiveListSortColumn.Size,
            ModifiedColumnIndex => ArchiveListSortColumn.ModifiedAt,
            LocationColumnIndex => ArchiveListSortColumn.Path,
            _ => ArchiveListSortColumn.Name
        };

        if (_sortColumn == clickedColumn)
        {
            _sortOrder = _sortOrder == SortOrder.Ascending
                ? SortOrder.Descending
                : SortOrder.Ascending;
        }
        else
        {
            _sortColumn = clickedColumn;
            _sortOrder = SortOrder.Ascending;
        }

        _listView.ListViewItemSorter = new ArchiveListItemComparer(_sortColumn, _sortOrder);
        _listView.Sort();

        if (_listView.Items.Count > 0 && _listView.SelectedIndices.Count == 0)
        {
            _listView.Items[0].Selected = true;
        }

        SyncCurrentRowFocus();
    }

    private void ArchiveListDialog_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            DialogResult = DialogResult.OK;
            Close();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }

        if (e.KeyCode == Keys.Back)
        {
            NavigateUp();
            e.Handled = true;
            e.SuppressKeyPress = true;
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.F6)
        {
            if (_activeTextPreviewForm != null && !_activeTextPreviewForm.IsDisposed && _activeTextPreviewForm.Visible)
            {
                if (_listView.ContainsFocus)
                {
                    FocusPreviewText();
                }
                else
                {
                    FocusListView();
                }
                return true;
            }
        }

        if (_listView.ContainsFocus)
        {
            if (keyData == Keys.Tab)
            {
                if (_activeTextPreviewForm != null && !_activeTextPreviewForm.IsDisposed && _activeTextPreviewForm.Visible)
                {
                    FocusPreviewText();
                    return true;
                }
            }

            if (keyData == Keys.Space)
            {
                ToggleFocusedItemMark(moveNext: true);
                return true;
            }

            if (keyData == Keys.U)
            {
                if (BlockReadOnlyArchiveOperation())
                {
                    return true;
                }
                QueueExtractMarked();
                return true;
            }

            if (keyData == Keys.Enter)
            {
                HandleNavigation();
                return true;
            }
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void ListView_KeyDown(object? sender, KeyEventArgs e)
    {
        if (_listView.Items.Count == 0)
        {
            return;
        }

        if (e.KeyCode == Keys.Space)
        {
            ToggleFocusedItemMark(moveNext: true);
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }

        if (e.KeyCode == Keys.U)
        {
            if (BlockReadOnlyArchiveOperation())
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            QueueExtractMarked();
            e.Handled = true;
            e.SuppressKeyPress = true;
        }
    }

    private void HandleNavigation()
    {
        ListViewItem? item = _listView.SelectedItems.Count > 0 ? _listView.SelectedItems[0] : _listView.FocusedItem;
        if (item == null) return;

        if (item.Tag is string s && s == "UP")
        {
            NavigateUp();
            return;
        }

        if (item.Tag is not ArchiveEntry entry) return;

        if (entry.IsDirectory)
        {
            NavigateDown(entry.EntryPath);
            return;
        }

        if (!DispatchTextPreview(entry, ArchiveTextPreviewOperation.Open))
        {
            System.Media.SystemSounds.Beep.Play();
        }
    }

    internal bool ApplyTextPreview(ArchiveTextPreviewExecution execution)
    {
        if (execution.SessionId != _navigationSessionId || execution.NavigationVersion != _navigationVersion ||
            IsDisposed || Disposing)
        {
            return false;
        }

        ArchiveEntry? selected = GetSelectedArchiveEntry();
        if (execution.EntryPath == null)
        {
            if (selected != null)
            {
                return false;
            }
        }
        else if (selected == null ||
                 !string.Equals(selected.EntryPath, execution.EntryPath, StringComparison.OrdinalIgnoreCase) ||
                 (execution.Operation == ArchiveTextPreviewOperation.Open &&
                  (selected.IsDirectory || selected.IsSyntheticDirectory)))
        {
            return false;
        }

        if (execution.Operation == ArchiveTextPreviewOperation.RefreshExisting)
        {
            if (_activeTextPreviewForm == null || _activeTextPreviewForm.IsDisposed || !_activeTextPreviewForm.Visible)
            {
                return false;
            }

            try
            {
                _activeTextPreviewForm.SetContent(execution.DisplayName, execution.Result.Text);
                return true;
            }
            catch
            {
                return false;
            }
        }

        if (execution.EntryPath == null)
        {
            return false;
        }

        ArchiveTextPreviewForm? previousPreview = _activeTextPreviewForm;
        if (previousPreview is { IsDisposed: false, Visible: true })
        {
            try
            {
                previousPreview.SetContent(execution.DisplayName, execution.Result.Text);
                previousPreview.Activate();
                Activate();
                _listView.Focus();
                return true;
            }
            catch
            {
                return false;
            }
        }

        ArchiveTextPreviewForm nextPreview;
        try
        {
            nextPreview = new ArchiveTextPreviewForm(
                execution.DisplayName,
                execution.Result.Text,
                _launchExternalUrl,
                _dispatchCopySelection,
                _showCopyErrorDialogHandler);
            PositionTextPreviewForm(nextPreview);
        }
        catch
        {
            return false;
        }

        try
        {
            nextPreview.FormClosed += (_, _) =>
            {
                if (ReferenceEquals(_activeTextPreviewForm, nextPreview))
                {
                    _activeTextPreviewForm = null;
                }
            };
            nextPreview.Show(this);
            nextPreview.Activate();
            _activeTextPreviewForm = nextPreview;
            previousPreview?.Close();
            previousPreview?.Dispose();
            Activate();
            _listView.Focus();
            return true;
        }
        catch
        {
            if (!nextPreview.IsDisposed)
            {
                nextPreview.Dispose();
            }
            _activeTextPreviewForm = previousPreview is { IsDisposed: false } ? previousPreview : null;
            return false;
        }
    }

    private bool DispatchTextPreview(ArchiveEntry entry, ArchiveTextPreviewOperation operation)
        => _dispatchTextPreview?.Invoke(new ArchiveTextPreviewCommandContext(
            _navigationSessionId,
            _navigationVersion,
            operation,
            entry.EntryPath,
            entry.RawEntryPath,
            entry.Name)) == true;

    private void PositionTextPreviewForm(ArchiveTextPreviewForm previewForm)
    {
        const int margin = 8;
        Rectangle workingArea = Screen.FromControl(this).WorkingArea;

        int x = Right + margin;
        int y = Top + 32;

        // 右側に入らない場合は左側へ
        if (x + previewForm.Width > workingArea.Right)
        {
            x = Left - previewForm.Width - margin;
        }

        // 左側にも入らない場合は親の中央へ
        if (x < workingArea.Left)
        {
            x = Left + (Width - previewForm.Width) / 2;
        }

        if (y + previewForm.Height > workingArea.Bottom)
        {
            y = workingArea.Bottom - previewForm.Height - margin;
        }

        x = Math.Max(workingArea.Left + margin, Math.Min(x, workingArea.Right - previewForm.Width - margin));
        y = Math.Max(workingArea.Top + margin, Math.Min(y, workingArea.Bottom - previewForm.Height - margin));

        previewForm.Location = new Point(x, y);
    }

    private void NavigateUp()
    {
        DispatchNavigation(ArchiveListNavigationAction.Parent);
    }

    private void NavigateDown(string entryPath)
    {
        DispatchNavigation(ArchiveListNavigationAction.EnterDirectory, entryPath);
    }

    private void DispatchNavigation(ArchiveListNavigationAction action, string? targetEntryPath = null)
    {
        if (_navigationSessionId == Guid.Empty || _dispatchNavigation == null)
        {
            return;
        }

        _dispatchNavigation(new ArchiveListNavigationCommandContext(
            _navigationSessionId,
            action,
            targetEntryPath));
    }

    private void FocusFirstVisibleItem()
    {
        if (_listView.Items.Count == 0)
        {
            return;
        }

        _listView.Items[0].Selected = true;
        _listView.Items[0].Focused = true;
    }

    private void QueueExtractMarked()
    {
        if (BlockReadOnlyArchiveOperation())
        {
            return;
        }
        if (!IsHandleCreated)
        {
            BeginExtractMarked();
            return;
        }

        BeginInvoke(new Action(BeginExtractMarked));
    }

    private void BeginExtractMarked()
    {
        if (BlockReadOnlyArchiveOperation())
        {
            return;
        }
        IReadOnlyList<string> entryPaths = GetExtractionEntryPathsForU();
        if (entryPaths.Count == 0)
        {
            System.Media.SystemSounds.Beep.Play();
            MessageBox.Show(this, UiText.Get("dialog.archive_list.select_items_to_extract"), UiText.Get("dialog.archive_list.warning"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        ArchiveExtractDestinationOptions? destination = SelectDestinationOptions(UiText.Format("dialog.archive_list.selected_entries_summary", entryPaths.Count));
        if (destination == null)
        {
            return;
        }

        PendingExtractRequest = new ArchiveExtractRequest
        {
            ArchivePath = _archivePath,
            DestinationDirectory = ArchiveExtractService.ResolveDestinationDirectory(destination.BaseDirectory, _archivePath, destination.CreateArchiveRootDirectory),
            EntryPaths = entryPaths,
            ExtractAll = false
        };

        DialogResult = DialogResult.OK;
        Close();
    }

    private void BeginExtractAll()
    {
        if (BlockReadOnlyArchiveOperation())
        {
            return;
        }
        ArchiveExtractDestinationOptions? destination = SelectDestinationOptions(UiText.Format("dialog.archive_list.all_entries_summary", _allEntries.Count));
        if (destination == null)
        {
            return;
        }

        PendingExtractRequest = new ArchiveExtractRequest
        {
            ArchivePath = _archivePath,
            DestinationDirectory = ArchiveExtractService.ResolveDestinationDirectory(destination.BaseDirectory, _archivePath, destination.CreateArchiveRootDirectory),
            EntryPaths = Array.Empty<string>(),
            ExtractAll = true
        };

        DialogResult = DialogResult.OK;
        Close();
    }

    private ArchiveExtractDestinationOptions? SelectDestinationOptions(string targetSummary)
    {
        string archiveDisplayName = Path.GetFileNameWithoutExtension(_archivePath);
        return ArchiveExtractDestinationDialog.Show(
            this,
            _initialExtractDirectory,
            archiveDisplayName,
            quickAccessStore: _quickAccessStore,
            archivePaths: new[] { _archivePath },
            targetSummary: targetSummary);
    }

    private IReadOnlyList<ArchiveEntry> GetMarkedEntries()
    {
        if (_markedEntryPaths.Count == 0)
        {
            return Array.Empty<ArchiveEntry>();
        }

        return _allEntries
            .Where(entry => !entry.IsSyntheticDirectory)
            .Where(entry => _markedEntryPaths.Contains(entry.EntryPath))
            .ToArray();
    }

    private bool BlockReadOnlyArchiveOperation()
    {
        if (!_isReadOnly)
        {
            return false;
        }

        System.Media.SystemSounds.Beep.Play();
        UpdateActionHintText();
        return true;
    }

    private void ToggleFocusedItemMark(bool moveNext)
    {
        ListViewItem? item = _listView.SelectedItems.Count > 0 ? _listView.SelectedItems[0] : _listView.FocusedItem;
        if (item == null)
        {
            if (_listView.Items.Count == 0)
            {
                return;
            }

            item = _listView.Items[0];
        }

        ToggleMark(item);
        item.Focused = true;
        item.Selected = true;

        if (moveNext)
        {
            MoveFocusToNextItem(item);
        }

        _listView.Focus();
        UpdateDialogState();
    }

    private void ToggleMark(ListViewItem item)
    {
        if (item.Tag is string s && s == "UP")
        {
            return;
        }

        if (item.Tag is not ArchiveEntry entry)
        {
            return;
        }

        if (!IsEntryMarkable(entry))
        {
            return;
        }

        if (!_markedEntryPaths.Add(entry.EntryPath))
        {
            _markedEntryPaths.Remove(entry.EntryPath);
        }

        ApplyMarkIndicator(item);
    }

    private bool IsMarked(ListViewItem item)
    {
        return item.Tag is ArchiveEntry entry && _markedEntryPaths.Contains(entry.EntryPath);
    }

    private void ApplyMarkIndicator(ListViewItem item)
    {
        if (item.SubItems.Count > 0)
        {
            item.SubItems[0].Text = IsMarked(item) ? "*" : string.Empty;
        }
    }

    private void MoveFocusToNextItem(ListViewItem currentItem)
    {
        if (_listView.Items.Count == 0)
        {
            return;
        }

        int nextIndex = Math.Min(currentItem.Index + 1, _listView.Items.Count - 1);
        ListViewItem nextItem = _listView.Items[nextIndex];
        currentItem.Selected = false;
        nextItem.Selected = true;
        nextItem.Focused = true;
        nextItem.EnsureVisible();
    }

    private void SyncCurrentRowFocus()
    {
        if (_listView.SelectedItems.Count == 0)
        {
            return;
        }

        ListViewItem item = _listView.SelectedItems[0];
        item.Focused = true;
        UpdateDialogState();
        UpdatePreviewIfFormOpen();
    }

    private void UpdatePreviewIfFormOpen()
    {
        if (_suppressPreviewRefresh || _activeTextPreviewForm == null ||
            _activeTextPreviewForm.IsDisposed || !_activeTextPreviewForm.Visible)
        {
            return;
        }

        ArchiveEntry? entry = GetSelectedArchiveEntry();
        _dispatchTextPreview?.Invoke(new ArchiveTextPreviewCommandContext(
            _navigationSessionId,
            _navigationVersion,
            ArchiveTextPreviewOperation.RefreshExisting,
            entry?.EntryPath,
            entry?.RawEntryPath,
            entry?.Name));
    }

    private ArchiveEntry? GetSelectedArchiveEntry()
    {
        ListViewItem? item = _listView.SelectedItems.Count > 0 ? _listView.SelectedItems[0] : _listView.FocusedItem;
        if (item == null || item.Tag is not ArchiveEntry entry)
        {
            return null;
        }
        return entry;
    }

    internal static bool IsEntryMarkable(ArchiveEntry entry)
        => !entry.IsSyntheticDirectory;

    internal static IReadOnlyList<string> ResolveRealExtractionEntryPaths(
        IReadOnlyList<ArchiveEntry> archiveEntries,
        IEnumerable<ArchiveEntry> selectedOrMarkedEntries)
    {
        var targets = new Dictionary<string, (string SortKey, string BackendPath)>(StringComparer.OrdinalIgnoreCase);

        static string GetBackendPath(ArchiveEntry entry)
        {
            return string.IsNullOrWhiteSpace(entry.RawEntryPath) ? entry.EntryPath : entry.RawEntryPath;
        }

        static string NormalizeEntryIdentity(string path)
            => path.Replace('\\', '/');

        void AddRealEntry(ArchiveEntry entry)
        {
            if (entry.IsSyntheticDirectory) return;
            string backendPath = GetBackendPath(entry);
            if (string.IsNullOrWhiteSpace(backendPath)) return;
            string sortKey = NormalizeEntryIdentity(backendPath);
            targets.TryAdd(sortKey, (sortKey, backendPath));
        }

        foreach (ArchiveEntry selected in selectedOrMarkedEntries
                     .OrderBy(entry => NormalizeEntryIdentity(entry.EntryPath), StringComparer.OrdinalIgnoreCase)
                     .ThenBy(entry => NormalizeEntryIdentity(entry.EntryPath), StringComparer.Ordinal))
        {
            string selectedPath = string.IsNullOrWhiteSpace(selected.EntryPath)
                ? GetBackendPath(selected)
                : selected.EntryPath;
            string normalizedSelectedPath = NormalizeEntryIdentity(selectedPath);
            if (!selected.IsSyntheticDirectory) AddRealEntry(selected);

            if (!selected.IsDirectory && !selected.IsSyntheticDirectory) continue;

            string descendantPrefix = normalizedSelectedPath.TrimEnd('/') + "/";
            foreach (ArchiveEntry candidate in archiveEntries
                         .Where(entry => !entry.IsSyntheticDirectory)
                         .OrderBy(entry => NormalizeEntryIdentity(entry.EntryPath), StringComparer.OrdinalIgnoreCase)
                         .ThenBy(entry => NormalizeEntryIdentity(entry.EntryPath), StringComparer.Ordinal))
            {
                string candidatePath = string.IsNullOrWhiteSpace(candidate.EntryPath)
                    ? GetBackendPath(candidate)
                    : candidate.EntryPath;
                if (NormalizeEntryIdentity(candidatePath).StartsWith(descendantPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    AddRealEntry(candidate);
                }
            }
        }

        return targets.Values
            .OrderBy(target => target.SortKey, StringComparer.OrdinalIgnoreCase)
            .ThenBy(target => target.SortKey, StringComparer.Ordinal)
            .Select(target => target.BackendPath)
            .ToArray();
    }

    private IReadOnlyList<string> GetExtractionEntryPathsForU()
    {
        IReadOnlyList<ArchiveEntry> marked = GetMarkedEntries();
        if (_markedEntryPaths.Count > 0)
        {
            return ResolveRealExtractionEntryPaths(_allEntries, marked);
        }

        ArchiveEntry? selected = GetSelectedArchiveEntry();
        return selected == null
            ? Array.Empty<string>()
            : ResolveRealExtractionEntryPaths(_allEntries, new[] { selected });
    }

    private void UpdateDialogState()
    {
        UpdateSummaryText();
        UpdateActionHintText();
        UpdateExtractButtonState();
    }

    private void UpdateSummaryText()
    {
        string pathText = string.IsNullOrEmpty(_currentPath) ? "/" : "/" + _currentPath.TrimEnd('/');
        _currentPathLabel.Text = UiText.Format("dialog.archive_list.current_path", pathText);

        int directoryCount = _allEntries.Count(entry => entry.IsDirectory);
        int itemCount = _allEntries.Count;
        int fileCount = itemCount - directoryCount;
        int markedCount = _markedEntryPaths.Count;

        int currentDirItemCount = _listView.Items.Cast<ListViewItem>().Count(item => item.Tag is ArchiveEntry);
        
        string selectionText = _listView.SelectedItems.Count > 0
            ? UiText.Format("dialog.archive_list.selection_suffix", BuildCurrentSelectionSummary(_listView.SelectedItems[0], currentDirItemCount))
            : string.Empty;

        _summaryLabel.Text = itemCount == 0
            ? UiText.Get("dialog.archive_list.empty_summary")
            : markedCount > 0
                ? UiText.Format("dialog.archive_list.summary_with_marks", itemCount, currentDirItemCount, markedCount, selectionText)
                : UiText.Format("dialog.archive_list.summary", itemCount, currentDirItemCount, selectionText);
    }

    private void UpdateActionHintText()
    {
        int markedCount = _markedEntryPaths.Count;
        string extractHint = _isReadOnly
            ? UiText.Get("dialog.archive_list.extract_read_only")
            : markedCount > 0
                ? UiText.Format("dialog.archive_list.extract_hint_with_count", markedCount)
                : UiText.Get("dialog.archive_list.extract_hint");

        _actionHintLabel.Text = UiText.Format("dialog.archive_list.action_hint_dynamic", extractHint);
    }

    private void UpdateExtractButtonState()
    {
        if (_extractSelectedButton == null || _extractAllButton == null)
        {
            return;
        }

        if (_isReadOnly)
        {
            _extractSelectedButton.Enabled = false;
            _extractAllButton.Enabled = false;
            _extractSelectedButton.Text = UiText.Get("dialog.archive_list.extract_marked");
            return;
        }

        int markedCount = _markedEntryPaths.Count;
        _extractSelectedButton.Enabled = markedCount > 0;
        _extractSelectedButton.Text = markedCount > 0
            ? UiText.Format("dialog.archive_list.extract_marked_with_count", markedCount)
            : UiText.Get("dialog.archive_list.extract_marked");
        _extractAllButton.Enabled = _listView.Items.Count > 0;
    }

    private enum ArchiveListSortColumn
    {
        Type,
        Name,
        Size,
        ModifiedAt,
        Path
    }

    private static string BuildLocationText(ArchiveEntry entry)
    {
        string normalizedPath = entry.EntryPath.TrimEnd('/');
        int separatorIndex = normalizedPath.LastIndexOf('/');
        if (separatorIndex <= 0)
        {
            return UiText.Get("dialog.archive_list.root_location");
        }

        string location = normalizedPath[..separatorIndex];
        return string.IsNullOrWhiteSpace(location) ? UiText.Get("dialog.archive_list.root_location") : location;
    }

    private static string BuildEntryToolTip(ArchiveEntry entry, string nameText, string locationText, string sizeText, string modifiedText)
    {
        string typeText = UiText.Get(entry.IsDirectory ? "dialog.archive_list.type.directory" : "dialog.archive_list.type.file");
        string displaySize = string.IsNullOrWhiteSpace(sizeText) ? "—" : sizeText;
        string displayModified = string.IsNullOrWhiteSpace(modifiedText) ? "—" : modifiedText;
        return string.Join(
            Environment.NewLine,
            UiText.Format("dialog.archive_list.tooltip.name", nameText),
            UiText.Format("dialog.archive_list.tooltip.type", typeText),
            UiText.Format("dialog.archive_list.tooltip.location", locationText),
            UiText.Format("dialog.archive_list.tooltip.size", displaySize),
            UiText.Format("dialog.archive_list.tooltip.modified", displayModified),
            UiText.Format("dialog.archive_list.tooltip.full_path", entry.EntryPath));
    }

    private string BuildCurrentSelectionSummary(ListViewItem item, int itemCount)
    {
        if (item.Tag is not ArchiveEntry entry)
        {
            return "—";
        }

        string nameText = item.SubItems.Count > NameColumnIndex ? item.SubItems[NameColumnIndex].Text : entry.Name;
        string typeText = UiText.Get(entry.IsDirectory ? "dialog.archive_list.type.directory" : "dialog.archive_list.type.file");
        string markText = IsMarked(item) ? "*" : "-";
        return UiText.Format("dialog.archive_list.current_selection_summary", item.Index + 1, itemCount, markText, typeText, nameText);
    }

    private string BuildCurrentRowHint(ListViewItem item)
    {
        if (item.Tag is not ArchiveEntry entry)
        {
            return UiText.Get("dialog.archive_list.no_current_item");
        }

        string nameText = item.SubItems.Count > NameColumnIndex ? item.SubItems[NameColumnIndex].Text : entry.Name;
        string markText = IsMarked(item) ? "*" : UiText.Get("dialog.archive_list.unmarked");
        return UiText.Format("dialog.archive_list.current_row_hint", markText, nameText);
    }

    private sealed class ArchiveListItemComparer : System.Collections.IComparer
    {
        private readonly ArchiveListSortColumn _column;
        private readonly SortOrder _sortOrder;

        public ArchiveListItemComparer(ArchiveListSortColumn column, SortOrder sortOrder)
        {
            _column = column;
            _sortOrder = sortOrder;
        }

        public int Compare(object? x, object? y)
        {
            if (x is not ListViewItem leftItem || y is not ListViewItem rightItem)
            {
                return 0;
            }

            // "UP" item always comes first
            if (leftItem.Tag is string s1 && s1 == "UP") return -1;
            if (rightItem.Tag is string s2 && s2 == "UP") return 1;

            ArchiveEntry? left = leftItem.Tag as ArchiveEntry;
            ArchiveEntry? right = rightItem.Tag as ArchiveEntry;

            // Grouping: DIR first (always, regardless of sort order)
            int groupResult = Comparer<int>.Default.Compare(left?.IsDirectory == true ? 0 : 1, right?.IsDirectory == true ? 0 : 1);
            if (groupResult != 0)
            {
                return groupResult;
            }

            // Within the same group (DIRs or FILEs), apply sort column and order
            int result = _column switch
            {
                ArchiveListSortColumn.Type => 0, // Already grouped by type
                ArchiveListSortColumn.Name => CompareText(left?.Name, right?.Name, left?.EntryPath, right?.EntryPath),
                ArchiveListSortColumn.Size => Nullable.Compare(left?.Size, right?.Size),
                ArchiveListSortColumn.ModifiedAt => Nullable.Compare(left?.ModifiedAt, right?.ModifiedAt),
                ArchiveListSortColumn.Path => CompareText(left?.EntryPath, right?.EntryPath),
                _ => 0
            };

            if (result == 0)
            {
                result = CompareText(left?.EntryPath, right?.EntryPath);
            }

            return _sortOrder == SortOrder.Descending ? -result : result;
        }

        private static int CompareText(string? primaryLeft, string? primaryRight, string? fallbackLeft = null, string? fallbackRight = null)
        {
            string left = string.IsNullOrWhiteSpace(primaryLeft) ? (fallbackLeft ?? string.Empty) : primaryLeft;
            string right = string.IsNullOrWhiteSpace(primaryRight) ? (fallbackRight ?? string.Empty) : primaryRight;
            return StringComparer.CurrentCultureIgnoreCase.Compare(left, right);
        }
    }
}
