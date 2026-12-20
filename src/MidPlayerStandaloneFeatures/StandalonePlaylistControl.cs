using System.Drawing;
using MidFD.Localization;
using System.Runtime.InteropServices;

namespace MidFD.Standalone;

internal sealed class StandalonePlaylistControl : UserControl, MidFD.IStandalonePlaylistDetachedState
{
    private readonly ListBox _items = new()
    {
        Dock = DockStyle.Fill,
        IntegralHeight = false,
        DrawMode = DrawMode.OwnerDrawFixed,
        HorizontalScrollbar = true,
        BorderStyle = BorderStyle.None,
        SelectionMode = SelectionMode.One
    };
    private readonly Button _showOrder = new() { Text = AppLocalization.Current.Get("player.playlist.order"), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
    private readonly Button _showPlaylist = new() { Text = AppLocalization.Current.Get("player.menu.playlist"), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
    private readonly Button _more = new() { Text = "⋯", AccessibleName = AppLocalization.Current.Get("player.playlist.actions"), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
    private readonly Button _close = new() { Text = "×", AccessibleName = AppLocalization.Current.Get("player.playlist.close"), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
    private readonly ToolStripSplitButton _add = new(AppLocalization.Current.Get("mainForm.dialog.archiveAdd"));
    private readonly ToolStripButton _remove = new(AppLocalization.Current.Get("common.remove"));
    private readonly ToolStripButton _open = new(AppLocalization.Current.Get("player.chrome.open"));
    private readonly ToolStripButton _save = new(AppLocalization.Current.Get("common.save"));
    private readonly Label _editHint = new() { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(4, 1, 0, 1) };
    private readonly ContextMenuStrip _headerMenu = new();
    private readonly ContextMenuStrip _listMenu = new();
    private readonly List<RenderedRow> _renderedRows = [];
    private IReadOnlyList<StandaloneMediaItem> _playlistItems = [];
    private IReadOnlyList<StandalonePlaybackQueue.QueueEntry> _queueItems = [];
    private int _playlistSelectedIndex = -1;
    private int _queueSelectedIndex = -1;
    private int _queueActiveIndex = -1;
    private Guid? _activePlaylistEntryId;
    private string? _failurePath;
    private bool _showingPlaylist;
    private bool _synchronizing;
    private bool _hasRenderedRows;
    private bool _renderedPlaylist;
    private Guid[] _selectedPlaylistEntryIds = [];
    private Guid? _playlistTopEntryId;
    private (Guid EntryId, PlaybackQueueSource Source)? _selectedQueueRow;
    private (Guid EntryId, PlaybackQueueSource Source)? _queueTopRow;
    private Point? _dragStartPoint;
    private int _dropInsertionIndex = -1;
    private ToolStripMenuItem? _addMenuItem;
    private ToolStripMenuItem? _addFolderMenuItem;
    private ToolStripMenuItem? _addFolderRecursiveMenuItem;
    private ToolStripMenuItem? _cancelAddMenuItem;
    private ToolStripMenuItem? _saveMenuItem;
    private ToolStripMenuItem? _loadMenuItem;
    private ToolStripMenuItem? _detachMenuItem;
    private ToolStripMenuItem? _removeSelectedMenuItem;
    private ToolStripMenuItem? _removeAllMenuItem;
    private ToolStripMenuItem? _moveUpMenuItem;
    private ToolStripMenuItem? _moveDownMenuItem;
    private ToolStripSeparator? _editMenuSeparator;
    private ToolStripMenuItem? _playMenuItem;
    private ToolStripMenuItem? _rowRemoveSelectedMenuItem;
    private ToolStripMenuItem? _rowRemoveAllMenuItem;
    private ToolStripMenuItem? _rowMoveUpMenuItem;
    private ToolStripMenuItem? _rowMoveDownMenuItem;
    private (Color Background, Color SecondaryBackground, Color PrimaryText, Color SecondaryText,
        Color Separator, Color Accent, Color DisabledText, bool HighContrast)? _palette;

    public event Action<int>? SelectionChanged;
    public event Action<int>? QueueSelectionChanged;
    public event Action<int, bool>? PlaybackRequested;
    public event Action? AddRequested;
    public event Action? AddFolderRequested;
    public event Action? AddFolderRecursiveRequested;
    public event Action? CancelAddRequested;
    public event Action<Guid[]>? RemoveEntriesRequested;
    public event Action? ClearRequested;
    public event Action<int, int>? MoveRequested;
    public event Action<Guid, int>? MoveEntryRequested;
    public event Action<string[], bool>? PathsDropped;
    public event Action? SaveRequested;
    public event Action? LoadRequested;
    public event Action? DetachRequested;
    public event Action? CloseRequested;

    public int SelectedIndex => _items.SelectedIndex;
    internal bool ShowingPlaylist => _showingPlaylist;
    internal int MinimumReadableWidth => ScaleLogical(210);
    internal int MinimumReadableHeight
    {
        get
        {
            int width = Math.Max(MinimumReadableWidth, ClientSize.Width);
            int headerHeight = _items.Parent?.Parent?.GetPreferredSize(new Size(width, 0)).Height ?? ScaleLogical(30);
            int visibleRows = Math.Max(5, (int)Math.Ceiling(ScaleLogical(88) / (double)Math.Max(1, _items.ItemHeight)));
            return headerHeight + visibleRows * _items.ItemHeight + ScaleLogical(8);
        }
    }

    public StandalonePlaylistControl()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(4),
            Margin = Padding.Empty
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 4,
            RowCount = 1,
            Padding = new Padding(4, 2, 2, 2),
            Margin = Padding.Empty
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        foreach (Button button in new[] { _showOrder, _showPlaylist })
        {
            button.Margin = new Padding(0, 0, 4, 0);
            button.Padding = new Padding(2, 1, 2, 1);
            button.FlatStyle = FlatStyle.Flat;
        }
        _more.Margin = new Padding(0, 0, 4, 0);
        _more.Padding = new Padding(5, 1, 5, 1);
        _more.FlatStyle = FlatStyle.Flat;
        _close.Margin = Padding.Empty;
        _close.Padding = new Padding(6, 1, 6, 1);
        _close.FlatStyle = FlatStyle.Flat;
        header.Controls.Add(_showOrder, 0, 0);
        header.Controls.Add(_showPlaylist, 1, 0);
        header.Controls.Add(_more, 2, 0);
        header.Controls.Add(_close, 3, 0);

        var tools = new ToolStrip
        {
            Dock = DockStyle.Fill, GripStyle = ToolStripGripStyle.Hidden, CanOverflow = false,
            LayoutStyle = ToolStripLayoutStyle.Flow, Margin = Padding.Empty, Padding = Padding.Empty,
            RenderMode = ToolStripRenderMode.System, BackColor = SystemColors.Control, ForeColor = SystemColors.ControlText
        };
        _add.ButtonClick += (_, _) => RequestAdd();
        _add.DropDownItems.Add(AppLocalization.Current.Get("player.playlist.addFolder"), null, (_, _) => RequestAddFolder(false));
        _add.DropDownItems.Add(AppLocalization.Current.Get("player.playlist.addFolderRecursive"), null, (_, _) => RequestAddFolder(true));
        _remove.Click += (_, _) => RequestRemoveSelected();
        _open.Click += (_, _) => RequestLoad();
        _save.Click += (_, _) => RequestSave();
        _add.ToolTipText = AppLocalization.Current.Get("player.playlist.add");
        _remove.ToolTipText = AppLocalization.Current.Get("player.playlist.removeHint");
        _open.ToolTipText = AppLocalization.Current.Get("player.playlist.load");
        _save.ToolTipText = AppLocalization.Current.Get("player.playlist.save");
        tools.Items.AddRange([_add, _remove, _open, _save]);
        root.Controls.Add(header, 0, 0);
        root.Controls.Add(_editHint, 0, 1);
        root.Controls.Add(tools, 0, 2);
        root.Controls.Add(_items, 0, 3);
        Controls.Add(root);

        _items.ItemHeight = Math.Max(ScaleLogical(18), Font.Height + ScaleLogical(4));
        _items.SelectedIndexChanged += (_, _) => HandleSelectionChanged();
        _items.DrawItem += DrawItem;
        _items.DoubleClick += (_, _) => RequestPlayback();
        _items.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && _items.SelectedIndex >= 0)
            {
                RequestPlayback();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            else if (_showingPlaylist && e.KeyCode == Keys.Delete)
            {
                RequestRemoveSelected();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        };
        _showOrder.Click += (_, _) => ShowPlaylistView(false);
        _showPlaylist.Click += (_, _) => ShowPlaylistView(true);
        _more.Click += (_, _) => _headerMenu.Show(_more, new Point(0, _more.Height));
        _close.Click += (_, _) => CloseRequested?.Invoke();
        BuildHeaderMenu();
        BuildListContextMenu();
        _items.AllowDrop = true;
        _items.DragEnter += HandleDragEnter;
        _items.DragOver += HandleDragOver;
        _items.DragLeave += (_, _) => SetDropInsertionIndex(-1);
        _items.DragDrop += HandleDragDrop;
        _items.MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) _dragStartPoint = e.Location;
            if (e.Button != MouseButtons.Right) return;
            int index = _items.IndexFromPoint(e.Location);
            if (index < 0) return;
            if (!_items.SelectedIndices.Contains(index))
            {
                _synchronizing = true;
                try
                {
                    _items.ClearSelected();
                    _items.SetSelected(index, true);
                }
                finally { _synchronizing = false; }
                HandleSelectionChanged();
            }
        };
        _items.MouseMove += HandleMouseMove;
        _items.MouseUp += (_, e) => { if (e.Button == MouseButtons.Left) _dragStartPoint = null; };
        ShowPlaylistView(false);
    }

    public void SetItems(IReadOnlyList<StandaloneMediaItem> items, int selectedIndex,
        Guid? activeEntryId = null, string? failurePath = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        Guid[] selectedIds = _showingPlaylist ? GetSelectedPlaylistEntryIds() : _selectedPlaylistEntryIds;
        if (selectedIds.Length == 0) selectedIds = _selectedPlaylistEntryIds;
        if (_showingPlaylist) _playlistTopEntryId = GetPlaylistTopEntryId();

        _playlistItems = items;
        _playlistSelectedIndex = selectedIndex;
        _activePlaylistEntryId = activeEntryId;
        _failurePath = failurePath;
        selectedIds = selectedIds.Where(id => items.Any(item => item.EntryId == id)).Distinct().ToArray();
        if (selectedIds.Length == 0 && IsValidIndex(selectedIndex, items.Count))
            selectedIds = [items[selectedIndex].EntryId];
        _selectedPlaylistEntryIds = selectedIds;

        if (_showingPlaylist) RenderVisibleList();
        else UpdateEditCommands();
    }

    public void SetQueueItems(IReadOnlyList<StandalonePlaybackQueue.QueueEntry> entries, int selectedIndex, int activeIndex)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (!_showingPlaylist)
        {
            _selectedQueueRow = GetSelectedQueueRow() ?? _selectedQueueRow;
            _queueTopRow = GetQueueTopRow() ?? _queueTopRow;
        }
        _queueItems = entries;
        _queueSelectedIndex = selectedIndex;
        _queueActiveIndex = activeIndex;
        if (_selectedQueueRow is { } selected && !entries.Any(entry => entry.Item.EntryId == selected.EntryId && entry.Source == selected.Source))
            _selectedQueueRow = null;
        if (_selectedQueueRow is null && IsValidIndex(selectedIndex, entries.Count))
            _selectedQueueRow = (entries[selectedIndex].Item.EntryId, entries[selectedIndex].Source);
        if (_queueTopRow is { } top && !entries.Any(entry => entry.Item.EntryId == top.EntryId && entry.Source == top.Source))
            _queueTopRow = null;
        if (!_showingPlaylist) RenderVisibleList();
    }

    internal void FocusEditablePlaylist() => ShowPlaylistView(true);
    internal void RequestAdd()
    {
        FocusEditablePlaylist();
        AddRequested?.Invoke();
    }

    private void RequestAddFolder(bool recursive)
    {
        FocusEditablePlaylist();
        if (recursive) AddFolderRecursiveRequested?.Invoke();
        else AddFolderRequested?.Invoke();
    }

    internal void RequestLoad()
    {
        FocusEditablePlaylist();
        LoadRequested?.Invoke();
    }

    internal void RequestSave()
    {
        FocusEditablePlaylist();
        SaveRequested?.Invoke();
    }

    internal void ShowPlaylistView(bool showPlaylist)
    {
        if (_showingPlaylist == showPlaylist && _hasRenderedRows) return;
        if (_showingPlaylist)
        {
            _selectedPlaylistEntryIds = GetSelectedPlaylistEntryIds();
            _playlistTopEntryId = GetPlaylistTopEntryId();
        }
        else
        {
            _selectedQueueRow = GetSelectedQueueRow() ?? _selectedQueueRow;
            _queueTopRow = GetQueueTopRow() ?? _queueTopRow;
        }
        _showingPlaylist = showPlaylist;
        UpdateEditCommands();
        RenderVisibleList();
        if (_palette is { } palette) ApplyPalette(palette);
    }

    public void SetDetached(bool detached)
    {
        if (_detachMenuItem is not { } item) return;
        item.Text = AppLocalization.Current.Get(detached ? "player.playlist.redock" : "player.playlist.detach");
        item.AccessibleDescription = AppLocalization.Current.Get(detached ? "player.playlist.redockDescription" : "player.playlist.detachDescription");
    }

    private void BuildHeaderMenu()
    {
        _addMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.playlist.add"), null, (_, _) => RequestAdd());
        _addFolderMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.playlist.addFolder"), null, (_, _) => RequestAddFolder(false));
        _addFolderRecursiveMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.playlist.addFolderRecursive"), null,
            (_, _) => RequestAddFolder(true));
        _cancelAddMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.playlist.cancelAdd"), null, (_, _) => CancelAddRequested?.Invoke()) { Enabled = false };
        _saveMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.playlist.save"), null, (_, _) => RequestSave());
        _loadMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.playlist.load"), null, (_, _) => RequestLoad());
        _detachMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.playlist.detach"), null, (_, _) => DetachRequested?.Invoke());
        _removeSelectedMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.playlist.removeSelected"), null, (_, _) => RequestRemoveSelected());
        _removeAllMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.playlist.removeAll"), null, (_, _) => ClearRequested?.Invoke());
        _moveUpMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.playlist.moveUp"), null, (_, _) => MoveSelected(-1));
        _moveDownMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.playlist.moveDown"), null, (_, _) => MoveSelected(1));
        _editMenuSeparator = new ToolStripSeparator();
        _headerMenu.Items.AddRange([
            _addMenuItem, _addFolderMenuItem, _addFolderRecursiveMenuItem, _cancelAddMenuItem,
            _saveMenuItem, _loadMenuItem,
            new ToolStripSeparator(), _detachMenuItem, _editMenuSeparator,
            _removeSelectedMenuItem, _removeAllMenuItem, _moveUpMenuItem, _moveDownMenuItem
        ]);
        _headerMenu.Opening += (_, _) => UpdateListCommands();
    }

    private void BuildListContextMenu()
    {
        _playMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.playlist.playOrShow"), null, (_, _) => RequestPlayback());
        _rowRemoveSelectedMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.playlist.removeSelected"), null, (_, _) => RequestRemoveSelected());
        _rowRemoveAllMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.playlist.removeAll"), null, (_, _) => ClearRequested?.Invoke());
        _rowMoveUpMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.playlist.moveUp"), null, (_, _) => MoveSelected(-1));
        _rowMoveDownMenuItem = new ToolStripMenuItem(AppLocalization.Current.Get("player.playlist.moveDown"), null, (_, _) => MoveSelected(1));
        _listMenu.Items.AddRange([
            _playMenuItem, new ToolStripSeparator(), _rowRemoveSelectedMenuItem,
            _rowRemoveAllMenuItem, _rowMoveUpMenuItem, _rowMoveDownMenuItem
        ]);
        _listMenu.Opening += (_, _) => UpdateListCommands();
        _items.ContextMenuStrip = _listMenu;
    }

    private void HandleSelectionChanged()
    {
        if (_synchronizing || _items.SelectedIndex < 0) return;
        if (_showingPlaylist)
        {
            _selectedPlaylistEntryIds = GetSelectedPlaylistEntryIds();
            if (_selectedPlaylistEntryIds.Length == 1)
            {
                _playlistSelectedIndex = _items.SelectedIndex;
                SelectionChanged?.Invoke(_playlistSelectedIndex);
            }
        }
        else
        {
            _queueSelectedIndex = _items.SelectedIndex;
            _selectedQueueRow = GetSelectedQueueRow();
            if (_queueSelectedIndex >= 0) QueueSelectionChanged?.Invoke(_queueSelectedIndex);
        }
        UpdateListCommands();
    }

    private void RenderVisibleList()
    {
        RenderedRow[] rows = _showingPlaylist ? BuildPlaylistRows() : BuildQueueRows();
        bool sameRows = _hasRenderedRows && _renderedPlaylist == _showingPlaylist
            && _renderedRows.Select(row => row.Key).SequenceEqual(rows.Select(row => row.Key));
        Guid? previousTopId = _showingPlaylist ? _playlistTopEntryId : _queueTopRow?.EntryId;
        int[] changedIndexes = [];
        int[] selectedIndexes = [];
        int topIndex = -1;

        if (!sameRows)
        {
            if (_showingPlaylist)
            {
                selectedIndexes = _selectedPlaylistEntryIds
                    .Select(id => Array.FindIndex(rows, row => row.Key.EntryId == id))
                    .Where(index => index >= 0)
                    .Distinct()
                    .ToArray();
                if (selectedIndexes.Length == 0 && IsValidIndex(_playlistSelectedIndex, rows.Length))
                    selectedIndexes = [_playlistSelectedIndex];
                if (selectedIndexes.Length == 0) _playlistSelectedIndex = -1;
            }
            else
            {
                int selectedIndex = _selectedQueueRow is { } selected
                    ? Array.FindIndex(rows, row => row.Key.EntryId == selected.EntryId && row.Key.Source == selected.Source)
                    : -1;
                if (selectedIndex < 0 && IsValidIndex(_queueSelectedIndex, rows.Length)) selectedIndex = _queueSelectedIndex;
                selectedIndexes = selectedIndex >= 0 ? [selectedIndex] : [];
            }

            topIndex = previousTopId is { } top
                ? Array.FindIndex(rows, row => row.Key.EntryId == top)
                : -1;
            if (topIndex < 0)
            {
                int selectedIndex = _showingPlaylist ? _playlistSelectedIndex : _queueSelectedIndex;
                topIndex = IsValidIndex(selectedIndex, rows.Length) ? selectedIndex : 0;
            }
            if (rows.Length > 0) topIndex = Math.Clamp(topIndex, 0, rows.Length - 1);
        }
        else
        {
            var changed = new List<int>();
            for (int index = 0; index < rows.Length; index++)
            {
                if (string.Equals(_renderedRows[index].Text, rows[index].Text, StringComparison.Ordinal)) continue;
                _renderedRows[index].Text = rows[index].Text;
                changed.Add(index);
            }
            changedIndexes = changed.ToArray();
        }

        _synchronizing = true;
        bool beganUpdate = false;
        try
        {
            if (!sameRows)
            {
                _items.BeginUpdate();
                beganUpdate = true;
                _items.SelectionMode = _showingPlaylist ? SelectionMode.MultiExtended : SelectionMode.One;
                _items.Items.Clear();
                _renderedRows.Clear();
                foreach (RenderedRow row in rows)
                {
                    _renderedRows.Add(row);
                    _items.Items.Add(row);
                }
                _renderedPlaylist = _showingPlaylist;
                _hasRenderedRows = true;

                int[] currentSelectedIndexes = _items.SelectedIndices.Cast<int>().OrderBy(index => index).ToArray();
                if (!currentSelectedIndexes.SequenceEqual(selectedIndexes.OrderBy(index => index)))
                {
                    _items.ClearSelected();
                    foreach (int index in selectedIndexes) _items.SetSelected(index, true);
                }

                if (rows.Length > 0 && _items.TopIndex != topIndex) _items.TopIndex = topIndex;
            }
            _dropInsertionIndex = -1;
            UpdateListCommands();
        }
        finally
        {
            if (beganUpdate) _items.EndUpdate();
            _synchronizing = false;
        }

        if (sameRows)
        {
            foreach (int index in changedIndexes)
                InvalidateVisibleItemWithoutErasing(index);
        }
        else
        {
            _items.Invalidate();
        }
    }

    private void InvalidateVisibleItemWithoutErasing(int index)
    {
        if (!_items.IsHandleCreated || !IsValidIndex(index, _items.Items.Count)) return;

        Rectangle itemBounds = _items.GetItemRectangle(index);
        Rectangle visibleBounds = Rectangle.Intersect(itemBounds, _items.ClientRectangle);
        if (visibleBounds.Width <= 0 || visibleBounds.Height <= 0) return;

        var bounds = new NativeRect(visibleBounds);
        InvalidateRect(_items.Handle, ref bounds, erase: false);
    }

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InvalidateRect(IntPtr hWnd, ref NativeRect lpRect, bool erase);

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct NativeRect
    {
        public NativeRect(Rectangle rectangle)
        {
            Left = rectangle.Left;
            Top = rectangle.Top;
            Right = rectangle.Right;
            Bottom = rectangle.Bottom;
        }

        public readonly int Left;
        public readonly int Top;
        public readonly int Right;
        public readonly int Bottom;
    }

    private RenderedRow[] BuildPlaylistRows()
    {
        var rows = new RenderedRow[_playlistItems.Count];
        for (int index = 0; index < _playlistItems.Count; index++)
        {
            StandaloneMediaItem item = _playlistItems[index];
            bool failed = string.Equals(item.Path, _failurePath, StringComparison.OrdinalIgnoreCase);
            string prefix = item.EntryId == _activePlaylistEntryId ? "▶ " : index == _playlistSelectedIndex ? "● " : "  ";
            string failure = failed ? $"  [{AppLocalization.Current.Get("player.playlist.loadFailed")}]" : string.Empty;
            rows[index] = new RenderedRow(
                new RenderedRowKey(item.EntryId, null, item.DisplayName, item.Kind),
                $"{prefix}{index + 1:00}. {item.DisplayName}{failure}  ({GetMediaKindLabel(item.Kind)})");
        }
        return rows;
    }

    private RenderedRow[] BuildQueueRows()
    {
        var rows = new RenderedRow[_queueItems.Count];
        for (int index = 0; index < _queueItems.Count; index++)
        {
            StandalonePlaybackQueue.QueueEntry entry = _queueItems[index];
            string prefix = index == _queueActiveIndex ? "▶ " : index == _queueSelectedIndex ? "● " : "  ";
            rows[index] = new RenderedRow(
                new RenderedRowKey(entry.Item.EntryId, entry.Source, entry.Item.DisplayName, entry.Item.Kind),
                $"{prefix}{index + 1:00}. {entry.Item.DisplayName}  ({GetMediaKindLabel(entry.Item.Kind)})");
        }
        return rows;
    }

    private static string GetMediaKindLabel(StandaloneMediaKind kind)
        => AppLocalization.Current.Get(kind switch
        {
            StandaloneMediaKind.Image => "player.mediaKind.image",
            StandaloneMediaKind.Video => "player.mediaKind.video",
            StandaloneMediaKind.Audio => "player.mediaKind.audio",
            StandaloneMediaKind.Midi => "player.mediaKind.midi",
            _ => "player.mediaKind.cueSheet"
        });

    private void HandleDragEnter(object? sender, DragEventArgs e)
    {
        if (TryGetPlaylistRowPayload(e.Data, out _))
            e.Effect = _showingPlaylist ? DragDropEffects.Move : DragDropEffects.None;
        else
            e.Effect = _showingPlaylist && e.Data?.GetDataPresent(DataFormats.FileDrop) == true
                ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private void HandleDragOver(object? sender, DragEventArgs e)
    {
        if (!_showingPlaylist)
        {
            SetDropInsertionIndex(-1);
            e.Effect = DragDropEffects.None;
            return;
        }
        if (TryGetPlaylistRowPayload(e.Data, out _))
        {
            e.Effect = DragDropEffects.Move;
            SetDropInsertionIndex(GetInsertionIndex(_items.PointToClient(new Point(e.X, e.Y)).Y));
        }
        else
        {
            SetDropInsertionIndex(-1);
            e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true
                ? DragDropEffects.Copy : DragDropEffects.None;
        }
    }

    private void HandleDragDrop(object? sender, DragEventArgs e)
    {
        if (!_showingPlaylist) return;
        if (TryGetPlaylistRowPayload(e.Data, out PlaylistRowDragPayload? payload) && payload is not null)
        {
            int sourceIndex = _playlistItems.ToList().FindIndex(item => item.EntryId == payload.EntryId);
            int insertionIndex = _dropInsertionIndex >= 0 ? _dropInsertionIndex
                : GetInsertionIndex(_items.PointToClient(new Point(e.X, e.Y)).Y);
            int destinationIndex = insertionIndex - (sourceIndex >= 0 && sourceIndex < insertionIndex ? 1 : 0);
            if (sourceIndex >= 0) MoveEntryRequested?.Invoke(payload.EntryId, destinationIndex);
        }
        else if (e.Data?.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
        {
            PathsDropped?.Invoke(paths, true);
        }
        SetDropInsertionIndex(-1);
    }

    private void HandleMouseMove(object? sender, MouseEventArgs e)
    {
        if (!_showingPlaylist || e.Button != MouseButtons.Left || _dragStartPoint is not { } start) return;
        Size dragSize = SystemInformation.DragSize;
        if (Math.Abs(e.X - start.X) < dragSize.Width / 2 && Math.Abs(e.Y - start.Y) < dragSize.Height / 2) return;
        int index = _items.IndexFromPoint(start);
        if (!IsValidIndex(index, _playlistItems.Count)) return;
        if (!_items.SelectedIndices.Contains(index))
        {
            _synchronizing = true;
            try
            {
                _items.ClearSelected();
                _items.SetSelected(index, true);
            }
            finally { _synchronizing = false; }
            _selectedPlaylistEntryIds = [ _playlistItems[index].EntryId ];
        }
        Guid entryId = _playlistItems[index].EntryId;
        _dragStartPoint = null;
        _items.DoDragDrop(new PlaylistRowDragPayload(entryId), DragDropEffects.Move);
        SetDropInsertionIndex(-1);
    }

    private int GetInsertionIndex(int y)
    {
        if (_playlistItems.Count == 0) return 0;
        int index = _items.IndexFromPoint(new Point(Math.Max(0, _items.ClientSize.Width / 2), y));
        if (index < 0) return y < 0 ? 0 : _playlistItems.Count;
        Rectangle bounds = _items.GetItemRectangle(index);
        return y >= bounds.Top + bounds.Height / 2 ? index + 1 : index;
    }

    private void SetDropInsertionIndex(int index)
    {
        if (_dropInsertionIndex == index) return;
        int previous = _dropInsertionIndex;
        _dropInsertionIndex = index;
        if (previous >= 0 && previous < _items.Items.Count) _items.Invalidate(_items.GetItemRectangle(previous));
        if (index >= 0 && index < _items.Items.Count) _items.Invalidate(_items.GetItemRectangle(index));
        if (index == _items.Items.Count && index > 0) _items.Invalidate(_items.GetItemRectangle(index - 1));
    }

    private void RequestRemoveSelected()
    {
        if (!_showingPlaylist) return;
        Guid[] selected = GetSelectedPlaylistEntryIds();
        if (selected.Length > 0) RemoveEntriesRequested?.Invoke(selected);
    }

    private void MoveSelected(int direction)
    {
        if (!_showingPlaylist || _items.SelectedIndices.Count != 1) return;
        int sourceIndex = _items.SelectedIndex;
        int destinationIndex = sourceIndex + direction;
        if (IsValidIndex(destinationIndex, _playlistItems.Count))
            MoveRequested?.Invoke(sourceIndex, destinationIndex);
    }

    private Guid[] GetSelectedPlaylistEntryIds()
        => _items.SelectedIndices.Cast<int>()
            .Where(index => IsValidIndex(index, _playlistItems.Count))
            .Select(index => _playlistItems[index].EntryId)
            .Distinct()
            .ToArray();

    private Guid? GetPlaylistTopEntryId()
        => IsValidIndex(_items.TopIndex, _playlistItems.Count) ? _playlistItems[_items.TopIndex].EntryId : null;

    private (Guid EntryId, PlaybackQueueSource Source)? GetSelectedQueueRow()
        => IsValidIndex(_items.SelectedIndex, _queueItems.Count)
            ? (_queueItems[_items.SelectedIndex].Item.EntryId, _queueItems[_items.SelectedIndex].Source)
            : null;

    private (Guid EntryId, PlaybackQueueSource Source)? GetQueueTopRow()
        => IsValidIndex(_items.TopIndex, _queueItems.Count)
            ? (_queueItems[_items.TopIndex].Item.EntryId, _queueItems[_items.TopIndex].Source)
            : null;

    private static bool TryGetPlaylistRowPayload(IDataObject? data, out PlaylistRowDragPayload? payload)
    {
        payload = data?.GetData(typeof(PlaylistRowDragPayload)) as PlaylistRowDragPayload;
        return payload is not null;
    }

    private void RequestPlayback()
    {
        if (_items.SelectedIndex >= 0) PlaybackRequested?.Invoke(_items.SelectedIndex, !_showingPlaylist);
    }

    private void UpdateEditCommands()
    {
        _showOrder.AccessibleName = AppLocalization.Current.Get(_showingPlaylist ? "player.playlist.showOrder" : "player.playlist.orderShown");
        _showPlaylist.AccessibleName = AppLocalization.Current.Get(_showingPlaylist ? "player.playlist.playlistShown" : "player.playlist.showPlaylist");
        _more.AccessibleName = AppLocalization.Current.Get(_showingPlaylist ? "player.playlist.actions" : "player.playlist.orderActions");
        _editHint.Text = AppLocalization.Current.Get(_showingPlaylist ? "player.playlist.editHint" : "player.playlist.removeHint");
        UpdateListCommands();
    }

    private void UpdateListCommands()
    {
        bool hasSelection = _items.SelectedIndices.Count > 0;
        bool oneSelection = _items.SelectedIndices.Count == 1;
        foreach (ToolStripMenuItem? item in new[] { _saveMenuItem, _loadMenuItem,
                     _removeSelectedMenuItem, _removeAllMenuItem, _moveUpMenuItem, _moveDownMenuItem,
                     _rowRemoveSelectedMenuItem, _rowRemoveAllMenuItem, _rowMoveUpMenuItem, _rowMoveDownMenuItem })
        {
            if (item is not null) item.Visible = _showingPlaylist;
        }
        if (_addMenuItem is not null) _addMenuItem.Visible = true;
        if (_addFolderMenuItem is not null) _addFolderMenuItem.Visible = true;
        if (_addFolderRecursiveMenuItem is not null) _addFolderRecursiveMenuItem.Visible = true;
        if (_cancelAddMenuItem is not null) _cancelAddMenuItem.Visible = true;
        if (_editMenuSeparator is not null) _editMenuSeparator.Visible = _showingPlaylist;
        bool canRemove = _showingPlaylist && hasSelection;
        _remove.Enabled = canRemove;
        bool canClear = _showingPlaylist && _playlistItems.Count > 0;
        if (_removeSelectedMenuItem is not null) _removeSelectedMenuItem.Enabled = canRemove;
        if (_rowRemoveSelectedMenuItem is not null) _rowRemoveSelectedMenuItem.Enabled = canRemove;
        if (_removeAllMenuItem is not null) _removeAllMenuItem.Enabled = canClear;
        if (_rowRemoveAllMenuItem is not null) _rowRemoveAllMenuItem.Enabled = canClear;
        if (_playMenuItem is not null) _playMenuItem.Enabled = _items.SelectedIndex >= 0;
        int selectedIndex = _items.SelectedIndex;
        bool canMove = _showingPlaylist && oneSelection && selectedIndex >= 0;
        if (_moveUpMenuItem is not null) _moveUpMenuItem.Enabled = canMove && selectedIndex > 0;
        if (_rowMoveUpMenuItem is not null) _rowMoveUpMenuItem.Enabled = canMove && selectedIndex > 0;
        if (_moveDownMenuItem is not null) _moveDownMenuItem.Enabled = canMove && selectedIndex < _playlistItems.Count - 1;
        if (_rowMoveDownMenuItem is not null) _rowMoveDownMenuItem.Enabled = canMove && selectedIndex < _playlistItems.Count - 1;
    }

    internal void SetPlaylistAddInProgress(bool inProgress)
    {
        if (_cancelAddMenuItem is null) return;
        _cancelAddMenuItem.Enabled = inProgress;
        _cancelAddMenuItem.Text = AppLocalization.Current.Get(inProgress ? "player.playlist.cancelAddSearching" : "player.playlist.cancelAdd");
    }

    private void DrawItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _items.Items.Count) return;
        var palette = _palette;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        Color background = selected
            ? palette is { HighContrast: true } ? SystemColors.Highlight : palette?.Accent ?? SystemColors.Highlight
            : palette is { HighContrast: true } ? SystemColors.Window : palette?.SecondaryBackground ?? _items.BackColor;
        Color foreground = selected
            ? palette is { HighContrast: true } ? SystemColors.HighlightText : Color.White
            : palette is { HighContrast: true } ? SystemColors.WindowText : palette?.PrimaryText ?? _items.ForeColor;
        using (var brush = new SolidBrush(background)) e.Graphics.FillRectangle(brush, e.Bounds);
        string text = _items.Items[e.Index] is RenderedRow row ? row.Text : _items.Items[e.Index]?.ToString() ?? string.Empty;
        TextRenderer.DrawText(e.Graphics, text, e.Font, Rectangle.Inflate(e.Bounds, -4, 0),
            foreground, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        if ((e.State & DrawItemState.Focus) != 0) e.DrawFocusRectangle();
        if (_showingPlaylist && IsInsertionLineBefore(e.Index)) DrawInsertionLine(e.Graphics, e.Bounds.Top);
        if (_showingPlaylist && _dropInsertionIndex == e.Index + 1) DrawInsertionLine(e.Graphics, e.Bounds.Bottom - 1);
    }

    private bool IsInsertionLineBefore(int index) => _dropInsertionIndex == index;

    private void DrawInsertionLine(Graphics graphics, int y)
    {
        Color color = _palette?.Accent ?? SystemColors.Highlight;
        using var pen = new Pen(color, Math.Max(1, ScaleLogical(2)));
        graphics.DrawLine(pen, 2, y, Math.Max(2, _items.ClientSize.Width - 2), y);
    }

    internal void ApplyPalette(
        (Color Background, Color SecondaryBackground, Color PrimaryText, Color SecondaryText,
         Color Separator, Color Accent, Color DisabledText, bool HighContrast) palette)
    {
        _palette = palette;
        BackColor = palette.Background;
        ForeColor = palette.PrimaryText;
        _items.BackColor = palette.HighContrast ? SystemColors.Window : palette.SecondaryBackground;
        _items.ForeColor = palette.HighContrast ? SystemColors.WindowText : palette.PrimaryText;
        foreach (Button button in new[] { _showOrder, _showPlaylist, _more, _close })
        {
            bool activeView = ReferenceEquals(button, _showPlaylist) ? _showingPlaylist
                : ReferenceEquals(button, _showOrder) && !_showingPlaylist;
            button.BackColor = activeView && !palette.HighContrast ? palette.Accent
                : palette.HighContrast ? SystemColors.Control : palette.SecondaryBackground;
            button.ForeColor = activeView && !palette.HighContrast ? Color.White
                : palette.HighContrast ? SystemColors.ControlText : palette.PrimaryText;
            button.UseVisualStyleBackColor = palette.HighContrast;
            button.FlatStyle = palette.HighContrast ? FlatStyle.Standard : FlatStyle.Flat;
            if (!palette.HighContrast) button.FlatAppearance.BorderColor = palette.Separator;
        }
        _items.Invalidate();
        Invalidate(invalidateChildren: true);
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        _items.ItemHeight = Math.Max(ScaleLogical(18), Font.Height + ScaleLogical(4));
        PerformLayout();
        if (_palette is { } palette) ApplyPalette(palette);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        _items.ItemHeight = Math.Max(ScaleLogical(18), Font.Height + ScaleLogical(4));
        PerformLayout();
    }

    private static bool IsValidIndex(int index, int count) => index >= 0 && index < count;
    private int ScaleLogical(int value) => Math.Max(1, (int)Math.Round(value * Math.Max(1, DeviceDpi) / 96d));

    private sealed record PlaylistRowDragPayload(Guid EntryId);
    private sealed class RenderedRow(RenderedRowKey key, string text)
    {
        public RenderedRowKey Key { get; } = key;
        public string Text { get; set; } = text;

        public override string ToString() => Text;
    }
    private sealed record RenderedRowKey(Guid EntryId, PlaybackQueueSource? Source, string DisplayName, StandaloneMediaKind Kind);
}
