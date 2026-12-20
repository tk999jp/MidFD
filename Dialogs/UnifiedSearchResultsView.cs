using MidFD.Models;
using MidFD.Commands;
using MidFD.Services;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MidFD.Dialogs;

public sealed class UnifiedSearchResultsView : UserControl
{
    private readonly record struct VisibleContentFile(
        UnifiedSearchResultFile Source,
        int FirstFilteredHit,
        int FilteredHitCount,
        bool UsesOriginalMatches)
    {
        public int HitCount => UsesOriginalMatches ? Source.Matches.Count : FilteredHitCount;
    }

    private sealed record VisibleProjection(
        IReadOnlyList<UnifiedSearchNameResult> Names,
        VisibleContentFile[] Files,
        UnifiedSearchMatch[] FilteredMatches,
        int MatchCount)
    {
        public int ResultCount(bool isContent) => isContent ? Files.Length : Names.Count;
    }

    private sealed record SelectionIdentity(string FullPath, UnifiedSearchMatch? Hit);
    private sealed record HitEditorTarget(string FullPath, UnifiedSearchMatch Hit);

    private readonly string _rootPath;
    private readonly UnifiedFilterFindMode _mode;
    private readonly Func<string, bool, UnifiedSearchMatch?, UnifiedSearchResultActivationOrigin, string?> _activate;
    private readonly Func<string, bool, UnifiedSearchMatch?, UnifiedSearchResultActivationOrigin, string?>? _activateInNewTab;
    private readonly Func<string, UnifiedSearchMatch?, string?>? _openHitInEditor;
    private readonly Func<string>? _getOpenHitEditorMenuText;
    private readonly Func<UnifiedFilterFindSearchResult, string?> _export;
    private readonly Func<UnifiedSearchResultAppearance>? _appearanceFactory;
    private readonly string _queryDescription;
    private readonly Label _header = new() { Dock = DockStyle.Top, Height = 48, AutoEllipsis = true, Padding = new Padding(8, 5, 8, 2) };
    private readonly Label _progressText = new() { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 4, 0) };
    private readonly Label _currentPathText = new() { Dock = DockStyle.Fill, Height = 18, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 4, 0) };
    private readonly Panel _progressLocationRow = new() { Dock = DockStyle.Fill };
    private readonly LinkLabel _qualityDetailsLink = new() { Dock = DockStyle.Right, AutoSize = true, TextAlign = ContentAlignment.MiddleRight, LinkBehavior = LinkBehavior.AlwaysUnderline, TabStop = true, Visible = false };
    private readonly ToolTip _qualityDetailsToolTip = new() { ShowAlways = true, InitialDelay = 250, ReshowDelay = 100, AutoPopDelay = 30_000 };
    private readonly Panel _progressCountsRow = new() { Dock = DockStyle.Top, Height = 22 };
    private readonly Panel _progressPanel = new() { Dock = DockStyle.Top, Height = 42, Padding = new Padding(0, 0, 8, 0) };
    private readonly IndeterminateProgressRing _progressRing = new() { Dock = DockStyle.Right, Width = 20, Visible = false };
    private readonly Panel _filterPanel = new() { Dock = DockStyle.Top, Height = 30, Padding = new Padding(8, 2, 8, 2), Visible = false };
    private readonly Label _filterLabel = new() { Dock = DockStyle.Left, Text = UiText.Get("dialog.search_results.filter_label"), TextAlign = ContentAlignment.MiddleLeft };
    private readonly TextBox _filterInput = new() { Dock = DockStyle.Fill, PlaceholderText = UiText.Get("dialog.search_results.filter_placeholder"), Enabled = false };
    private readonly Label _filterCount = new() { Dock = DockStyle.Right, Width = 280, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleRight, Visible = false };
    private readonly BufferedResultsListView _list = new() { Dock = DockStyle.Fill, View = View.Details, VirtualMode = true, MultiSelect = false, FullRowSelect = true, HideSelection = false };
    private ContextMenuStrip? _hitEditorContextMenu;
    private ToolStripMenuItem? _openHitEditorMenuItem;
    private HitEditorTarget? _contextHitEditorTarget;
    private bool _contextMenuInvokedByMouse;
    private readonly Panel _bottomPanel = new() { Dock = DockStyle.Bottom, Height = 22 };
    private readonly Label _status = new() { Dock = DockStyle.Fill, AutoEllipsis = true, Padding = new Padding(8, 0, 8, 0), Visible = false };
    private readonly Label _position = new() { Dock = DockStyle.Right, Width = 230, AutoEllipsis = true, Padding = new Padding(4, 0, 8, 0), TextAlign = ContentAlignment.MiddleRight, Visible = false };
    private UnifiedFilterFindSearchResult? _snapshot;
    private VisibleProjection _visibleProjection = new([], [], [], 0);
    private SelectionIdentity? _filterClearSelection;
    private string _lastFilter = string.Empty;
    private bool _completed;
    private string _backendDescription = string.Empty;
    internal void UpdateBackend(ContentSearchBackendInfo info)
    {
        if (IsDisposed || !IsContent) return;
        if (_backendDescription.Length > 0) _header.Text = _header.Text.Replace(_backendDescription, string.Empty, StringComparison.Ordinal).TrimEnd();
        _backendDescription = UiText.Format("dialog.search_results.backend", info.DisplayName, info.Version == null ? string.Empty : " " + info.Version);
        _header.Text += _backendDescription;
    }
    private bool _updatingProjection;
    private bool _updatingSelection;
    private int _streamedMatchCount;
    private int _selected = -1;
    private int _hitIndex;
    private readonly Dictionary<string, List<UnifiedSearchMatch>> _streamedMatches = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<VisibleContentFile> _streamedFiles = [];
    private readonly HashSet<UnifiedSearchMatch> _streamedIdentities = [];
    private readonly Dictionary<string, int> _streamedRowIndexes = new(StringComparer.OrdinalIgnoreCase);

    internal ListView ResultList => _list;
    internal ContextMenuStrip? HitEditorContextMenu => _hitEditorContextMenu;
    internal ToolStripMenuItem? OpenHitEditorMenuItem => _openHitEditorMenuItem;
    internal bool HasHitEditorContextTarget => _contextHitEditorTarget != null;
    internal TextBox ResultFilterInput => _filterInput;
    internal int SelectedResultIndex => _selected;
    internal int CurrentHitIndex => _hitIndex;
    internal string HitPosition => IsContent && _selected >= 0 ? $"{_hitIndex + 1} / {_visibleProjection.Files[_selected].HitCount}" : string.Empty;
    internal int VisibleResultCount => _visibleProjection.ResultCount(IsContent);
    internal int VisibleMatchCount => _visibleProjection.MatchCount;
    internal bool HasResults => _snapshot?.ResultCount > 0 || (!_completed && VisibleResultCount > 0);
    internal bool CanExport => _snapshot is { } snapshot && (snapshot.ResultCount > 0 || snapshot.IsPartial);
    internal bool CanOpenSelectedInExternalEditor
    {
        get
        {
            if (_selected < 0 || _selected >= VisibleResultCount || _openHitInEditor == null) return false;
            if (IsContent) return CreateHitEditorTarget(_selected, _hitIndex) != null;
            return _completed && _snapshot != null && !_visibleProjection.Names[_selected].IsDirectory;
        }
    }
    internal string ActionStatus => _status.Text;
    internal string StatusText => _status.Text;
    internal string HeaderText => _header.Text;
    internal string ProgressText => _progressText.Text;
    internal string CurrentPathText => _currentPathText.Text;
    internal LinkLabel QualityDetailsLink => _qualityDetailsLink;
    internal string QualityDetailsToolTipText => _qualityDetailsToolTip.GetToolTip(_qualityDetailsLink) ?? string.Empty;
    internal string FilterCountText => _filterCount.Text;
    internal string PositionText => _position.Text;
    internal string ResultFilterText => _filterInput.Text;
    internal bool ResultFilterEnabled => _filterInput.Enabled;
    internal bool ResultFilterFocused => _filterInput.Focused;
    internal bool ProgressIndicatorVisible => _progressRing.Visible && _progressRing.IsRunning && _progressRing.SurfaceActive;
    internal bool ProgressAnimationEnabled => _progressRing.AnimationEnabled;
    internal int ProgressAnimationTickCount => _progressRing.AnimationTickCount;
    internal int ProgressRingInvalidationCount => _progressRing.InvalidationCount;
    internal int ProgressRingWidth => _progressRing.Width;
    internal bool CurrentPathUsesEllipsis => _currentPathText.AutoEllipsis;
    internal bool ProgressShowsPercentage => _progressText.Text.Contains("%", StringComparison.Ordinal);
    internal int ProjectionVisitedFileCount { get; private set; }
    internal int ProjectionVisitedMatchCount { get; private set; }
    internal int MaterializedRowCount { get; private set; }
    internal int ProgressUpdateCount { get; private set; }
    internal IReadOnlyList<int> ColumnWidths => _list.Columns.Cast<ColumnHeader>().Select(column => column.Width).ToArray();
    internal UnifiedSearchUiDiagnostics? UiDiagnostics;
    public event EventHandler? CloseRequested;
    internal event Action<string>? ResultFilterChanged;
    internal event Action<int>? StreamingListSizeChanged;
    internal event Action<int, bool>? StreamingRowRedrawn;
    internal event Action<int, bool>? HitSelectionRowRedrawn;

    public UnifiedSearchResultsView(
        string rootPath,
        UnifiedFilterFindMode mode,
        UnifiedFilterFindCriteria criteria,
        Func<string, bool, UnifiedSearchMatch?, string?> activate,
        Func<UnifiedFilterFindSearchResult, string?> export,
        Func<UnifiedSearchResultAppearance>? appearanceFactory = null)
        : this(
            rootPath,
            mode,
            criteria,
            (path, directory, hit, _) => activate(path, directory, hit),
            export,
            appearanceFactory)
    {
    }

    public UnifiedSearchResultsView(
        string rootPath,
        UnifiedFilterFindMode mode,
        UnifiedFilterFindCriteria criteria,
        Func<string, bool, UnifiedSearchMatch?, UnifiedSearchResultActivationOrigin, string?> activate,
        Func<UnifiedFilterFindSearchResult, string?> export,
        Func<UnifiedSearchResultAppearance>? appearanceFactory = null,
        Func<string, bool, UnifiedSearchMatch?, UnifiedSearchResultActivationOrigin, string?>? activateInNewTab = null,
        Func<string, UnifiedSearchMatch?, string?>? openHitInEditor = null,
        Func<string>? getOpenHitEditorMenuText = null)
    {
        _rootPath = rootPath;
        _mode = mode;
        _activate = activate;
        _activateInNewTab = activateInNewTab;
        _openHitInEditor = openHitInEditor;
        _getOpenHitEditorMenuText = getOpenHitEditorMenuText;
        _export = export;
        _appearanceFactory = appearanceFactory;
        AutoScaleMode = AutoScaleMode.Font;
        Dock = DockStyle.Fill;
        Name = "unifiedSearchResultsView";
        string query = string.IsNullOrWhiteSpace(criteria.ContentPattern) ? criteria.NamePattern : criteria.ContentPattern;
        _queryDescription = UiText.Format(IsContent ? "dialog.search_results.content_query" : "dialog.search_results.name_query", query);
        _header.Text = UiText.Format("dialog.search_results.searching_header", rootPath, _queryDescription);
        _progressCountsRow.Controls.Add(_progressText);
        _progressCountsRow.Controls.Add(_progressRing);
        _progressLocationRow.Controls.Add(_currentPathText);
        _progressLocationRow.Controls.Add(_qualityDetailsLink);
        _progressPanel.Controls.Add(_progressLocationRow);
        _progressPanel.Controls.Add(_progressCountsRow);
        _qualityDetailsLink.LinkClicked += (_, _) => ShowQualityDetails();
        _qualityDetailsLink.KeyDown += QualityDetailsLink_KeyDown;
        Disposed += (_, _) => _qualityDetailsToolTip.Dispose();
        _filterPanel.Controls.Add(_filterInput);
        _filterPanel.Controls.Add(_filterCount);
        _filterPanel.Controls.Add(_filterLabel);
        _bottomPanel.Controls.Add(_status);
        _bottomPanel.Controls.Add(_position);
        _list.OwnerDraw = true;
        _list.GridLines = false;
        _list.Columns.Add(UiText.Get("dialog.search_results.file"), 400);
        if (IsContent)
        {
            _list.Columns.Add(UiText.Get("dialog.search_results.hit_count"), 58);
            _list.Columns.Add(UiText.Get("dialog.search_results.line"), 64);
            _list.Columns.Add(UiText.Get("dialog.search_results.column"), 64);
            _list.Columns.Add(UiText.Get("dialog.search_results.content"), 160);
        }
        else _list.Columns.Add(UiText.Get("dialog.search_results.type"), 72);
        _list.ClientSizeChanged += (_, _) => LayoutColumnsToClientWidth();
        FontChanged += (_, _) => UpdateFontAwareLayout();
        _list.RetrieveVirtualItem += RetrieveVirtualItem;
        _list.DrawColumnHeader += DrawColumnHeader;
        _list.DrawItem += (_, e) => e.DrawDefault = false;
        _list.DrawSubItem += DrawSubItem;
        _filterInput.TextChanged += (_, _) => HandleResultFilterInputChanged();
        _list.SelectedIndexChanged += (_, _) =>
        {
            if (_updatingSelection || _updatingProjection) return;
            if (_list.SelectedIndices.Count > 0) SelectResult(_list.SelectedIndices[0], userInitiated: true);
            else
            {
                int previousSelection = _selected;
                _selected = -1;
                _hitIndex = 0;
                RefreshHit(previousSelection);
                UpdatePosition();
            }
        };
        _list.DoubleClick += (_, _) => ActivateSelected(UnifiedSearchResultActivationOrigin.DoubleClick);
        if (IsContent && _openHitInEditor != null)
        {
            _hitEditorContextMenu = new ContextMenuStrip();
            _openHitEditorMenuItem = new ToolStripMenuItem(GetOpenHitEditorMenuText());
            _openHitEditorMenuItem.Click += (_, _) =>
            {
                HitEditorTarget? target = _openHitEditorMenuItem.Tag as HitEditorTarget ?? _contextHitEditorTarget;
                _openHitEditorMenuItem.Tag = null;
                _contextHitEditorTarget = null;
                if (target != null) RunAction(() => _openHitInEditor(target.FullPath, target.Hit));
            };
            _hitEditorContextMenu.Items.Add(_openHitEditorMenuItem);
            _hitEditorContextMenu.Opening += (_, e) =>
            {
                _openHitEditorMenuItem.Text = GetOpenHitEditorMenuText();
                if (!_contextMenuInvokedByMouse) _contextHitEditorTarget = CaptureSelectedHitEditorTarget();
                if (_contextHitEditorTarget == null)
                {
                    _contextMenuInvokedByMouse = false;
                    e.Cancel = true;
                }
                else
                {
                    _openHitEditorMenuItem.Tag = _contextHitEditorTarget;
                }
            };
            _hitEditorContextMenu.Closed += (_, _) =>
            {
                _contextHitEditorTarget = null;
                _contextMenuInvokedByMouse = false;
            };
            _list.MouseDown += (_, e) =>
            {
                if (e.Button == MouseButtons.Right) CaptureHitEditorTargetAt(e.Location);
            };
            _list.ContextMenuStrip = _hitEditorContextMenu;
            Disposed += (_, _) => _hitEditorContextMenu.Dispose();
        }
        Controls.Add(_list);
        Controls.Add(_bottomPanel);
        Controls.Add(_filterPanel);
        Controls.Add(_progressPanel);
        Controls.Add(_header);
        ApplyCurrentAppearance();
        _progressRing.SetRunning(true);
        _progressRing.SetSurfaceActive(Visible);
        UpdateProgress(new UnifiedSearchProgress(0, 0, 0, 0, 0, rootPath));
        VisibleChanged += (_, _) =>
        {
            _progressRing.SetSurfaceActive(Visible);
            if (Visible && _list.CanFocus) BeginInvoke(new Action(() => { if (Visible && _list.CanFocus) _list.Focus(); }));
        };
    }

    private string GetOpenHitEditorMenuText()
    {
        try
        {
            return _getOpenHitEditorMenuText?.Invoke() ?? UiText.Get("dialog.search_results.open_external_editor");
        }
        catch
        {
            return UiText.Get("dialog.search_results.open_external_editor");
        }
    }

    private bool IsContent => _mode == UnifiedFilterFindMode.SearchContentsRecursively;

    internal void UpdateProgress(UnifiedSearchProgress progress)
    {
        if (IsDisposed || _completed) return;
        ProgressUpdateCount++;
        UnifiedSearchUiDiagnostics? diagnostics = UiDiagnostics;
        if (diagnostics == null)
        {
            string progressText = IsContent
                ? UiText.Format("dialog.search_results.content_progress", progress.ScannedFileCount, progress.HitCount, progress.SkippedCount)
                : UiText.Format("dialog.search_results.name_progress", progress.ScannedEntryCount, progress.MatchedEntryCount, progress.SkippedCount);
            string currentPathText = string.IsNullOrWhiteSpace(progress.CurrentPath) ? string.Empty : UiText.Format("dialog.search_results.current_path", progress.CurrentPath);
            if (!string.Equals(_progressText.Text, progressText, StringComparison.Ordinal)) _progressText.Text = progressText;
            if (!string.Equals(_currentPathText.Text, currentPathText, StringComparison.Ordinal)) _currentPathText.Text = currentPathText;
            _progressRing.SetRunning(true);
            return;
        }

        long updateStartedAt = diagnostics.BeginSpan();
        try
        {
            string progressText = IsContent
                ? UiText.Format("dialog.search_results.content_progress", progress.ScannedFileCount, progress.HitCount, progress.SkippedCount)
                : UiText.Format("dialog.search_results.name_progress", progress.ScannedEntryCount, progress.MatchedEntryCount, progress.SkippedCount);
            long progressTextStartedAt = diagnostics.BeginSpan();
            try
            {
                if (!string.Equals(_progressText.Text, progressText, StringComparison.Ordinal)) _progressText.Text = progressText;
            }
            finally { diagnostics.RecordSpan(UnifiedSearchUiDiagnosticMetric.ProgressText, progressTextStartedAt); }

            string currentPathText = string.IsNullOrWhiteSpace(progress.CurrentPath) ? string.Empty : UiText.Format("dialog.search_results.current_path", progress.CurrentPath);
            long currentPathTextStartedAt = diagnostics.BeginSpan();
            try
            {
                if (!string.Equals(_currentPathText.Text, currentPathText, StringComparison.Ordinal)) _currentPathText.Text = currentPathText;
            }
            finally { diagnostics.RecordSpan(UnifiedSearchUiDiagnosticMetric.CurrentPathText, currentPathTextStartedAt); }

            long progressRingStartedAt = diagnostics.BeginSpan();
            try { _progressRing.SetRunning(true); }
            finally { diagnostics.RecordSpan(UnifiedSearchUiDiagnosticMetric.ProgressRing, progressRingStartedAt); }
        }
        finally { diagnostics.RecordSpan(UnifiedSearchUiDiagnosticMetric.UpdateProgress, updateStartedAt); }
    }

    internal void AppendBatch(ContentSearchBatch batch)
    {
        UnifiedSearchUiDiagnostics? diagnostics = UiDiagnostics;
        long diagnosticStartedAt = diagnostics?.BeginSpan() ?? 0;
        long? hitProcessingTicks = null;
        long? filesSnapshotTicks = null;
        long? virtualListSizeTicks = null;
        long? initialSelectionTicks = null;
        long? changedRowsRedrawTicks = null;
        long? headerUpdateTicks = null;
        long? positionUpdateTicks = null;
        int addedFileCount = 0;
        int addedHitCount = 0;
        int changedRowCount = 0;
        try
        {
            if (IsDisposed || _completed || !IsContent) return;
            diagnostics?.MarkMilestone(UnifiedSearchUiMilestone.FirstAppendStarted);
            int visibleFileCountBefore = VisibleResultCount;
            var changedExistingRows = new HashSet<int>();

            long hitProcessingStartedAt = diagnostics?.BeginSpan() ?? 0;
            try
            {
                foreach (UnifiedSearchMatch hit in batch.Matches)
                {
                    if (!_streamedIdentities.Add(hit)) continue;
                    addedHitCount++;
                    if (!_streamedMatches.TryGetValue(hit.FullPath, out var matches))
                    {
                        _streamedMatches[hit.FullPath] = matches = [];
                        _streamedRowIndexes[hit.FullPath] = _streamedFiles.Count;
                        _streamedFiles.Add(new(new UnifiedSearchResultFile(hit.FullPath, matches, live: true), 0, 0, true));
                        addedFileCount++;
                    }
                    int rowIndex = _streamedRowIndexes[hit.FullPath];
                    if (rowIndex < visibleFileCountBefore) changedExistingRows.Add(rowIndex);
                    matches.Add(hit);
                    _streamedMatchCount++;
                }
            }
            finally
            {
                if (diagnostics != null) hitProcessingTicks = diagnostics.EndSpan(hitProcessingStartedAt);
            }

            if (addedHitCount == 0) return;

            if (addedFileCount > 0)
            {
                long filesSnapshotStartedAt = diagnostics?.BeginSpan() ?? 0;
                try { _visibleProjection = _visibleProjection with { Files = _streamedFiles.ToArray(), MatchCount = _streamedMatchCount }; }
                finally
                {
                    if (diagnostics != null) filesSnapshotTicks = diagnostics.EndSpan(filesSnapshotStartedAt);
                }
            }
            else
            {
                _visibleProjection = _visibleProjection with { MatchCount = _streamedMatchCount };
            }

            if (VisibleResultCount != visibleFileCountBefore)
            {
                long listSizeStartedAt = diagnostics?.BeginSpan() ?? 0;
                try
                {
                    _updatingProjection = true;
                    try { _list.VirtualListSize = VisibleResultCount; }
                    finally { _updatingProjection = false; }
                    StreamingListSizeChanged?.Invoke(VisibleResultCount);
                }
                finally
                {
                    if (diagnostics != null) virtualListSizeTicks = diagnostics.EndSpan(listSizeStartedAt);
                }
            }

            bool selectedFirstResult = _selected < 0 && VisibleResultCount > 0;
            if (selectedFirstResult)
            {
                long selectionStartedAt = diagnostics?.BeginSpan() ?? 0;
                try { SelectResult(0); }
                finally
                {
                    if (diagnostics != null) initialSelectionTicks = diagnostics.EndSpan(selectionStartedAt);
                }
            }
            if (selectedFirstResult) changedExistingRows.Remove(_selected);

            changedRowCount = changedExistingRows.Count;
            if (changedRowCount > 0)
            {
                long redrawStartedAt = diagnostics?.BeginSpan() ?? 0;
                try
                {
                    foreach (int rowIndex in changedExistingRows.Order())
                    {
                        const bool invalidateOnly = true;
                        _list.RedrawItems(rowIndex, rowIndex, invalidateOnly);
                        StreamingRowRedrawn?.Invoke(rowIndex, invalidateOnly);
                    }
                }
                finally
                {
                    if (diagnostics != null) changedRowsRedrawTicks = diagnostics.EndSpan(redrawStartedAt);
                }
            }

            long headerStartedAt = diagnostics?.BeginSpan() ?? 0;
            try
            {
                _header.Text = UiText.Format("dialog.search_results.streaming_header", _rootPath, _queryDescription, VisibleResultCount, _visibleProjection.MatchCount) + _backendDescription;
            }
            finally
            {
                if (diagnostics != null) headerUpdateTicks = diagnostics.EndSpan(headerStartedAt);
            }

            long positionStartedAt = diagnostics?.BeginSpan() ?? 0;
            try
            {
                _position.Visible = VisibleResultCount > 0;
                UpdatePosition();
            }
            finally
            {
                if (diagnostics != null) positionUpdateTicks = diagnostics.EndSpan(positionStartedAt);
            }

            diagnostics?.MarkMilestone(UnifiedSearchUiMilestone.FirstRowsApplied);
        }
        finally
        {
            if (diagnostics != null)
            {
                diagnostics.RecordAppendMeasurements(
                    diagnostics.EndSpan(diagnosticStartedAt),
                    hitProcessingTicks,
                    filesSnapshotTicks,
                    virtualListSizeTicks,
                    initialSelectionTicks,
                    changedRowsRedrawTicks,
                    headerUpdateTicks,
                    positionUpdateTicks,
                    addedHitCount,
                    addedFileCount,
                    changedRowCount);
            }
        }
    }

    internal void Complete(UnifiedFilterFindSearchResult snapshot)
    {
        if (snapshot.Mode != _mode) throw new ArgumentException("Search result mode does not match this view.", nameof(snapshot));
        SelectionIdentity? selection = CaptureSelection();
        var projection = new VisibleProjection(
            snapshot.NameResults,
            IsContent
                ? snapshot.Files.Select(file => new VisibleContentFile(file, 0, 0, UsesOriginalMatches: true)).ToArray()
                : [],
            [],
            snapshot.MatchCount);
        _snapshot = snapshot;
        UpdateQualityDetailsPresentation();
        _completed = true;
        _filterClearSelection = null;
        _lastFilter = string.Empty;
        _filterInput.Enabled = true;
        _filterPanel.Visible = true;
        _filterCount.Text = string.Empty;
        _filterCount.Visible = false;
        string summary = IsContent
            ? UiText.Format("dialog.search_results.content_summary", snapshot.FileCount, snapshot.MatchCount, snapshot.SkippedCount)
            : UiText.Format("dialog.search_results.name_summary", snapshot.ResultCount, snapshot.SkippedCount);
        string quality = snapshot.IsScanCompleteWithExclusions
            ? UiText.Format("dialog.search_results.excluded_summary", snapshot.ExcludedRecordCount)
            : snapshot.IsPartial ? UiText.Get("dialog.search_results.partial_summary") : string.Empty;
        _header.Text = UiText.Format("dialog.search_results.completed_header", _rootPath, _queryDescription, summary, quality) + _backendDescription;
        _status.Text = snapshot.ResultCount == 0
            ? UiText.Get(IsContent ? "dialog.search_results.no_content_results" : "dialog.search_results.no_name_results")
            : string.Empty;
        _status.Visible = snapshot.ResultCount == 0;
        _progressText.Text = snapshot.IsScanCompleteWithExclusions
            ? UiText.Get("dialog.search_results.completed_with_exclusions")
            : snapshot.IsPartial ? UiText.Get("dialog.search_results.search_incomplete") : UiText.Get("dialog.search_results.search_completed");
        _currentPathText.Text = string.Empty;
        _progressRing.SetRunning(false);
        PublishVisibleProjection(projection, selection);
        _position.Visible = true;
        _streamedMatches.Clear();
        _streamedFiles.Clear();
        _streamedIdentities.Clear();
        _streamedRowIndexes.Clear();
        UpdateFilterCount();
        UpdatePosition();
        LayoutColumnsToClientWidth();
        ApplyCurrentAppearance();
    }

    private UnifiedFilterFindSearchResult CreateStreamingPartial(string reason)
        => new(
            UnifiedFilterFindMode.SearchContentsRecursively,
            [],
            _streamedMatches.Select(file => new UnifiedSearchResultFile(file.Key, file.Value, live: true)),
            0,
            [],
            isPartial: true,
            incompleteReason: reason);

    internal void CompleteCanceled()
    {
        if (IsContent && _visibleProjection.MatchCount > 0)
        {
            Complete(CreateStreamingPartial(UiText.Get("dialog.search_results.canceled_partial")));
            return;
        }
        _snapshot = null;
        UpdateQualityDetailsPresentation();
        _completed = true;
        _progressText.Text = UiText.Get("dialog.search_results.search_canceled");
        _currentPathText.Text = string.Empty;
        _progressRing.SetRunning(false);
    }

    internal void CompleteFailed(string message)
    {
        if (IsContent && _visibleProjection.MatchCount > 0)
        {
            Complete(CreateStreamingPartial(UiText.Format("dialog.search_results.failed_partial", message)));
            return;
        }
        _snapshot = null;
        UpdateQualityDetailsPresentation();
        _completed = true;
        _progressText.Text = UiText.Format("dialog.search_results.search_failed", message);
        _currentPathText.Text = string.Empty;
        _progressRing.SetRunning(false);
    }

    internal ListViewItem CreateRow(int index)
    {
        VisibleProjection projection = _visibleProjection;
        if (index < 0 || index >= projection.ResultCount(IsContent)) return new ListViewItem(string.Empty);
        MaterializedRowCount++;
        string path = IsContent ? projection.Files[index].Source.FullPath : projection.Names[index].FullPath;
        string display = Path.GetRelativePath(_rootPath, path);
        if (!IsContent) return new ListViewItem([display, UiText.Get(projection.Names[index].IsDirectory ? "dialog.search_results.folder" : "dialog.search_results.file_type")]);
        VisibleContentFile file = projection.Files[index];
        UnifiedSearchMatch match = GetVisibleHit(projection, index, index == _selected ? _hitIndex : 0);
        string text = match.LineText.Length > 512 ? match.LineText[..512] + "…" : match.LineText;
        return new ListViewItem([display, file.HitCount.ToString(), match.LineNumber.ToString(), match.ColumnNumber.ToString(), text]);
    }

    internal void SelectResult(int index)
        => SelectResult(index, userInitiated: false);

    private void SelectResult(int index, bool userInitiated, int requestedHitIndex = 0)
    {
        long diagnosticStartedAt = UiDiagnostics?.BeginSpan() ?? 0;
        try
        {
        if (index < 0 || index >= VisibleResultCount) return;
        int previousSelection = _selected;
        if (_selected != index)
        {
            _selected = index;
            _hitIndex = IsContent ? Math.Clamp(requestedHitIndex, 0, _visibleProjection.Files[index].HitCount - 1) : 0;
        }
        _updatingSelection = true;
        try
        {
            if (!_list.SelectedIndices.Contains(index))
            {
                _list.SelectedIndices.Clear();
                _list.Items[index].Selected = true;
            }
            _list.Items[index].Focused = true;
            _list.EnsureVisible(index);
        }
        finally { _updatingSelection = false; }
        RefreshHit(previousSelection);
        if (userInitiated && _lastFilter.Length > 0) _filterClearSelection = CaptureSelection();
        UpdatePosition();
        }
        finally { UiDiagnostics?.RecordSpan(UnifiedSearchUiDiagnosticMetric.SelectResult, diagnosticStartedAt); }
    }

    internal bool CaptureHitEditorTargetAt(Point location)
    {
        _contextMenuInvokedByMouse = true;
        _contextHitEditorTarget = null;
        if (_hitEditorContextMenu == null) return false;

        ListViewHitTestInfo hitTest = _list.HitTest(location);
        int index = hitTest.Item?.Index ?? -1;
        if (index < 0 || index >= VisibleResultCount) return false;
        _contextHitEditorTarget = CreateHitEditorTarget(index, index == _selected ? _hitIndex : 0);
        return _contextHitEditorTarget != null;
    }

    internal void ActivateSelected(bool inNewTab) => ActivateSelected(
        inNewTab ? UnifiedSearchResultActivationOrigin.CtrlEnter : UnifiedSearchResultActivationOrigin.Enter);

    internal void ActivateSelected(UnifiedSearchResultActivationOrigin origin = UnifiedSearchResultActivationOrigin.Enter)
    {
        if ((!IsContent && (!_completed || _snapshot == null)) || (IsContent && _completed && _snapshot == null)
            || _selected < 0 || _selected >= VisibleResultCount) return;
        string path = IsContent ? _visibleProjection.Files[_selected].Source.FullPath : _visibleProjection.Names[_selected].FullPath;
        bool directory = !IsContent && _visibleProjection.Names[_selected].IsDirectory;
        UnifiedSearchMatch? hit = IsContent ? GetVisibleHit(_selected, _hitIndex) : null;
        Func<string, bool, UnifiedSearchMatch?, UnifiedSearchResultActivationOrigin, string?> activate = origin == UnifiedSearchResultActivationOrigin.CtrlEnter && _activateInNewTab != null
            ? _activateInNewTab
            : _activate;
        RunAction(() => activate(path, directory, hit, origin));
    }

    internal void ExportResults()
    {
        if (_snapshot == null || (_snapshot.ResultCount == 0 && !_snapshot.IsPartial)) return;
        RunAction(() => _export(_snapshot));
    }

    internal void OpenSelectedInExternalEditor()
    {
        if (!CanOpenSelectedInExternalEditor || _openHitInEditor == null) return;
        if (IsContent)
        {
            HitEditorTarget? target = CreateHitEditorTarget(_selected, _hitIndex);
            if (target != null) RunAction(() => _openHitInEditor(target.FullPath, target.Hit));
            return;
        }

        UnifiedSearchNameResult selected = _visibleProjection.Names[_selected];
        RunAction(() => _openHitInEditor(selected.FullPath, null));
    }

    internal bool HandleResultKey(Keys key)
    {
        long diagnosticStartedAt = UiDiagnostics?.BeginSpan() ?? 0;
        try
        {
        if (_filterInput.Focused)
        {
            if (key == Keys.Escape)
            {
                if (_filterInput.Text.Length > 0) _filterInput.Clear();
                FocusResultList();
                return true;
            }
            if (key == Keys.Enter)
            {
                FocusResultList();
                if (_selected < 0 && VisibleResultCount > 0) SelectResult(0);
                return true;
            }
            return false;
        }
        if (key == Keys.Escape) { CloseRequested?.Invoke(this, EventArgs.Empty); return true; }
        if (key == Keys.Enter) { ActivateSelected(UnifiedSearchResultActivationOrigin.Enter); return true; }
        if (key == Keys.E) { OpenSelectedInExternalEditor(); return true; }
        if (VisibleResultCount == 0) return key is Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown;
        if (IsContent && _selected >= 0 && key is Keys.Left or Keys.Right)
        {
            _hitIndex = Math.Clamp(_hitIndex + (key == Keys.Left ? -1 : 1), 0, _visibleProjection.Files[_selected].HitCount - 1);
            if (_lastFilter.Length > 0) _filterClearSelection = CaptureSelection();
            RefreshHit();
            UpdatePosition();
            return true;
        }
        int page = Math.Max(1, (_list.ClientSize.Height - 25) / Math.Max(1, _list.Font.Height + 4));
        int index = key switch
        {
            Keys.Up => _selected - 1, Keys.Down => _selected + 1,
            Keys.PageUp => _selected - page, Keys.PageDown => _selected + page,
            Keys.Home => 0, Keys.End => VisibleResultCount - 1, _ => int.MinValue
        };
        if (index == int.MinValue) return false;
        if (VisibleResultCount > 0) SelectResult(Math.Clamp(index, 0, VisibleResultCount - 1), userInitiated: true);
        return true;
        }
        finally { UiDiagnostics?.RecordSpan(UnifiedSearchUiDiagnosticMetric.HandleResultKey, diagnosticStartedAt); }
    }

    internal bool FocusResultFilter()
    {
        if (!_completed || !_filterInput.Enabled || !_filterInput.CanFocus) return false;
        return _filterInput.Focus();
    }

    internal void FocusResultList()
    {
        if (_list.CanFocus) _list.Focus();
    }

    internal void SetResultFilter(string value)
    {
        if (_filterInput.Text != value) _filterInput.Text = value;
    }

    private void HandleResultFilterInputChanged()
    {
        if (!_completed || _snapshot == null) return;
        if (ResultFilterChanged is { } handler)
        {
            handler(_filterInput.Text);
            return;
        }

        // Standalone view tests exercise the projection without a MainForm dispatcher host.
        ApplyResultFilterFromCommand(_filterInput.Text);
    }

    internal void ApplyResultFilterFromCommand(string filter)
    {
        if (!_completed || _snapshot == null ||
            !string.Equals(_filterInput.Text, filter, StringComparison.Ordinal) ||
            string.Equals(_lastFilter, filter, StringComparison.Ordinal)) return;
        SelectionIdentity? currentSelection = CaptureSelection();
        bool clearing = filter.Length == 0 && _lastFilter.Length > 0;
        if (_lastFilter.Length == 0 && filter.Length > 0) _filterClearSelection = currentSelection;
        SelectionIdentity? desiredSelection = clearing ? _filterClearSelection ?? currentSelection : currentSelection;
        _lastFilter = filter;
        PublishVisibleProjection(BuildVisibleProjection(filter), desiredSelection);

        if (clearing) _filterClearSelection = null;
        UpdateFilterCount();
        UpdatePosition();
        _list.Invalidate();
    }

    private VisibleProjection BuildVisibleProjection(string filter)
    {
        ProjectionVisitedFileCount = 0;
        ProjectionVisitedMatchCount = 0;
        if (!IsContent)
        {
            if (filter.Length == 0) return new(_snapshot!.NameResults, [], [], 0);
            var visibleNames = new List<UnifiedSearchNameResult>();
            foreach (UnifiedSearchNameResult item in _snapshot!.NameResults)
            {
                ProjectionVisitedFileCount++;
                if (PathMatchesFilter(item.FullPath, filter)) visibleNames.Add(item);
            }
            return new(visibleNames.ToArray(), [], [], 0);
        }

        if (filter.Length == 0)
        {
            return new(
                [],
                _snapshot!.Files.Select(file => new VisibleContentFile(file, 0, 0, UsesOriginalMatches: true)).ToArray(),
                [],
                _snapshot.MatchCount);
        }

        var visibleFiles = new List<VisibleContentFile>();
        var filteredMatches = new List<UnifiedSearchMatch>();
        int matchCount = 0;
        foreach (UnifiedSearchResultFile file in _snapshot!.Files)
        {
            ProjectionVisitedFileCount++;
            if (PathMatchesFilter(file.FullPath, filter))
            {
                visibleFiles.Add(new VisibleContentFile(file, 0, 0, UsesOriginalMatches: true));
                matchCount += file.Matches.Count;
                continue;
            }

            int firstFilteredHit = filteredMatches.Count;
            foreach (UnifiedSearchMatch match in file.Matches)
            {
                ProjectionVisitedMatchCount++;
                if (match.LineText.Contains(filter, StringComparison.OrdinalIgnoreCase)) filteredMatches.Add(match);
            }
            int filteredHitCount = filteredMatches.Count - firstFilteredHit;
            if (filteredHitCount == 0) continue;
            visibleFiles.Add(new VisibleContentFile(file, firstFilteredHit, filteredHitCount, UsesOriginalMatches: false));
            matchCount += filteredHitCount;
        }
        return new([], visibleFiles.ToArray(), filteredMatches.ToArray(), matchCount);
    }

    private void PublishVisibleProjection(VisibleProjection projection, SelectionIdentity? selection)
    {
        int newCount = projection.ResultCount(IsContent);
        bool shrinking = newCount < _list.VirtualListSize;
        _updatingProjection = true;
        try
        {
            _selected = -1;
            _hitIndex = 0;

            // During a shrink, ListView can synchronously retrieve rows while its size changes.
            // Keep the old projection available until every requested index fits the new size.
            if (shrinking) _list.VirtualListSize = newCount;

            _visibleProjection = projection;

            // For a grow (or equal-size replacement), publish the matching rows before ListView
            // can request an index from the larger/new virtual range.
            if (!shrinking) _list.VirtualListSize = newCount;

            _list.SelectedIndices.Clear();
            int selected = FindVisibleSelection(selection, out int hitIndex);
            if (newCount > 0) SelectResult(selected >= 0 ? selected : 0, userInitiated: false, requestedHitIndex: hitIndex);
        }
        finally { _updatingProjection = false; }

        _list.Invalidate();
    }

    private bool PathMatchesFilter(string fullPath, string filter)
    {
        string relativePath = Path.GetRelativePath(_rootPath, fullPath);
        return relativePath.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || Path.GetFileName(fullPath).Contains(filter, StringComparison.OrdinalIgnoreCase);
    }

    private UnifiedSearchMatch GetVisibleHit(int fileIndex, int hitIndex)
    {
        return GetVisibleHit(_visibleProjection, fileIndex, hitIndex);
    }

    private static UnifiedSearchMatch GetVisibleHit(VisibleProjection projection, int fileIndex, int hitIndex)
    {
        VisibleContentFile file = projection.Files[fileIndex];
        return file.UsesOriginalMatches
            ? file.Source.Matches[hitIndex]
            : projection.FilteredMatches[file.FirstFilteredHit + hitIndex];
    }

    private HitEditorTarget? CaptureSelectedHitEditorTarget() =>
        _selected >= 0 && _selected < VisibleResultCount
            ? CreateHitEditorTarget(_selected, _hitIndex)
            : null;

    private HitEditorTarget? CreateHitEditorTarget(int fileIndex, int hitIndex)
    {
        VisibleProjection projection = _visibleProjection;
        if (!IsContent || fileIndex < 0 || fileIndex >= projection.Files.Length ||
            hitIndex < 0 || hitIndex >= projection.Files[fileIndex].HitCount)
        {
            return null;
        }

        UnifiedSearchMatch hit = GetVisibleHit(fileIndex, hitIndex);
        if (hit.LineNumber < 1 || hit.ColumnNumber < 1 || hit.ColumnNumber > hit.LineText.Length + 1)
        {
            return null;
        }
        int offset = hit.ColumnNumber - 1;
        if (!string.IsNullOrEmpty(hit.MatchText) &&
            (offset + hit.MatchText.Length > hit.LineText.Length ||
             !hit.LineText.AsSpan(offset, hit.MatchText.Length).SequenceEqual(hit.MatchText.AsSpan())))
        {
            return null;
        }

        return new HitEditorTarget(projection.Files[fileIndex].Source.FullPath, hit);
    }

    private SelectionIdentity? CaptureSelection()
    {
        VisibleProjection projection = _visibleProjection;
        if (_selected < 0 || _selected >= projection.ResultCount(IsContent)) return null;
        return IsContent
            ? new SelectionIdentity(projection.Files[_selected].Source.FullPath, GetVisibleHit(projection, _selected, _hitIndex))
            : new SelectionIdentity(projection.Names[_selected].FullPath, null);
    }

    private int FindVisibleSelection(SelectionIdentity? identity, out int hitIndex)
    {
        hitIndex = 0;
        if (identity == null) return -1;
        if (!IsContent)
        {
            IReadOnlyList<UnifiedSearchNameResult> names = _visibleProjection.Names;
            for (int index = 0; index < names.Count; index++)
                if (string.Equals(names[index].FullPath, identity.FullPath, StringComparison.OrdinalIgnoreCase)) return index;
            return -1;
        }

        VisibleProjection projection = _visibleProjection;
        for (int index = 0; index < projection.Files.Length; index++)
        {
            VisibleContentFile file = projection.Files[index];
            if (!string.Equals(file.Source.FullPath, identity.FullPath, StringComparison.OrdinalIgnoreCase)) continue;
            if (identity.Hit != null)
            {
                for (int currentHit = 0; currentHit < file.HitCount; currentHit++)
                {
                    if (GetVisibleHit(projection, index, currentHit).Equals(identity.Hit))
                    {
                        hitIndex = currentHit;
                        return index;
                    }
                }
            }
            return index;
        }
        return -1;
    }

    private void UpdateFilterCount()
    {
        bool filtering = _lastFilter.Length > 0 && _snapshot != null;
        _filterCount.Visible = filtering;
        if (!filtering)
        {
            _filterCount.Text = string.Empty;
            return;
        }
        _filterCount.Text = IsContent
            ? UiText.Format("dialog.search_results.filtered_content_count", _visibleProjection.Files.Length, _snapshot!.FileCount, _visibleProjection.MatchCount, _snapshot.MatchCount)
            : UiText.Format("dialog.search_results.filtered_name_count", _visibleProjection.Names.Count, _snapshot!.ResultCount);
    }

    private void UpdatePosition()
    {
        if (VisibleResultCount == 0 && _snapshot == null) return;
        string position = $"{(_selected >= 0 ? _selected + 1 : 0):N0} / {VisibleResultCount:N0}";
        if (IsContent && _selected >= 0)
            position += $" Hit {_hitIndex + 1:N0} / {_visibleProjection.Files[_selected].HitCount:N0}";
        _position.Text = position;
    }

    internal void SetActionStatus(string message)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke(new Action<string>(SetActionStatus), message); return; }
        _status.Text = message;
        _status.Visible = !string.IsNullOrWhiteSpace(message);
    }

    private void UpdateQualityDetailsPresentation()
    {
        _qualityDetailsToolTip.Hide(_qualityDetailsLink);
        if (_snapshot is not { IsPartial: true } snapshot)
        {
            _qualityDetailsLink.Visible = false;
            _qualityDetailsLink.Text = string.Empty;
            _qualityDetailsLink.LinkArea = new LinkArea(0, 0);
            _qualityDetailsLink.AccessibleName = string.Empty;
            _qualityDetailsLink.AccessibleDescription = string.Empty;
            _qualityDetailsToolTip.SetToolTip(_qualityDetailsLink, string.Empty);
            return;
        }

        string label = UiText.Get(snapshot.IsScanCompleteWithExclusions ? "dialog.search_results.exclusion_details" : "dialog.search_results.incomplete_reason");
        string details = GetQualityDetailsText()!;
        _qualityDetailsLink.Text = label;
        _qualityDetailsLink.LinkArea = new LinkArea(0, label.Length);
        _qualityDetailsLink.AccessibleName = label;
        _qualityDetailsLink.AccessibleDescription = details;
        _qualityDetailsToolTip.SetToolTip(_qualityDetailsLink, details);
        _qualityDetailsLink.Visible = true;
    }

    private string? GetQualityDetailsText()
    {
        if (_snapshot is not { IsPartial: true } snapshot) return null;
        return !string.IsNullOrWhiteSpace(snapshot.IncompleteReason)
            ? snapshot.IncompleteReason
            : snapshot.IsScanCompleteWithExclusions
                ? UiText.Format("dialog.search_results.exclusion_details_text", snapshot.ExcludedRecordCount)
                : UiText.Get("dialog.search_results.incomplete_details");
    }

    private void ShowQualityDetails()
    {
        string? details = GetQualityDetailsText();
        if (string.IsNullOrWhiteSpace(details)) return;
        _qualityDetailsToolTip.SetToolTip(_qualityDetailsLink, details);
        _qualityDetailsToolTip.Hide(_qualityDetailsLink);
        _qualityDetailsToolTip.Show(details, _qualityDetailsLink, 0, _qualityDetailsLink.Height, 10_000);
    }

    private void QualityDetailsLink_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode != Keys.Space) return;
        ShowQualityDetails();
        e.Handled = true;
        e.SuppressKeyPress = true;
    }

    private void RefreshHit(int previousSelection = -1)
    {
        long diagnosticStartedAt = UiDiagnostics?.BeginSpan() ?? 0;
        try
        {
        if (previousSelection >= 0 && previousSelection < _list.VirtualListSize && previousSelection != _selected)
        {
            _list.RedrawItems(previousSelection, previousSelection, invalidateOnly: true);
            HitSelectionRowRedrawn?.Invoke(previousSelection, true);
        }
        if (_selected >= 0 && _list.VirtualListSize > _selected)
        {
            _list.RedrawItems(_selected, _selected, invalidateOnly: true);
            HitSelectionRowRedrawn?.Invoke(_selected, true);
        }
        }
        finally { UiDiagnostics?.RecordSpan(UnifiedSearchUiDiagnosticMetric.RefreshHit, diagnosticStartedAt); }
    }

    private sealed class BufferedResultsListView : ListView
    {
        internal BufferedResultsListView() => DoubleBuffered = true;
    }

    private void LayoutColumnsToClientWidth()
    {
        if (_list.Columns.Count == 0 || _list.ClientSize.Width <= 0) return;
        int available = _list.ClientSize.Width;
        if (!IsContent)
        {
            const int kindWidth = 72;
            _list.Columns[0].Width = Math.Max(1, available - kindWidth);
            _list.Columns[1].Width = Math.Min(kindWidth, Math.Max(1, available - 1));
            return;
        }
        if (available < _list.Columns.Count)
        {
            for (int i = 0; i < _list.Columns.Count; i++) _list.Columns[i].Width = i < available ? 1 : 0;
            return;
        }
        int renderedHitTextWidth;
        using (Graphics graphics = _list.CreateGraphics())
        {
            renderedHitTextWidth = (int)Math.Ceiling(graphics.MeasureString(_list.Columns[1].Text, Font).Width);
        }
        int requiredHitWidth = Math.Max(58, renderedHitTextWidth + 10);
        int hitWidth = Math.Min(requiredHitWidth, available - 4);
        int lineWidth = Math.Min(64, available - hitWidth - 3);
        int columnWidth = Math.Min(64, available - hitWidth - lineWidth - 2);
        int flexible = available - hitWidth - lineWidth - columnWidth;
        int fileWidth = flexible >= 236 ? Math.Clamp((int)Math.Round(flexible * 0.43), 136, flexible - 100) : flexible / 2;
        _list.Columns[0].Width = fileWidth;
        _list.Columns[1].Width = hitWidth;
        _list.Columns[2].Width = lineWidth;
        _list.Columns[3].Width = columnWidth;
        _list.Columns[4].Width = flexible - fileWidth;
    }

    private void UpdateFontAwareLayout()
    {
        Size labelText = TextRenderer.MeasureText(_filterLabel.Text, _filterLabel.Font,
            new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        _filterLabel.Width = labelText.Width + _filterLabel.Padding.Horizontal;
        LayoutColumnsToClientWidth();
    }

    private void ApplyCurrentAppearance()
    {
        if (_appearanceFactory == null) return;
        UnifiedSearchResultAppearance appearance = _appearanceFactory();
        BackColor = appearance.Background;
        ForeColor = appearance.Foreground;
        Font = appearance.Font ?? SystemFonts.MessageBoxFont;
        _header.BackColor = appearance.HeaderBackground;
        _header.ForeColor = appearance.HeaderForeground;
        _progressPanel.BackColor = appearance.Background;
        _progressCountsRow.BackColor = appearance.Background;
        _progressText.BackColor = appearance.Background;
        _progressText.ForeColor = appearance.Foreground;
        _currentPathText.BackColor = appearance.Background;
        _currentPathText.ForeColor = appearance.Foreground;
        _progressLocationRow.BackColor = appearance.Background;
        _qualityDetailsLink.BackColor = appearance.Background;
        _qualityDetailsLink.ForeColor = appearance.Foreground;
        _qualityDetailsLink.LinkColor = appearance.Foreground;
        _qualityDetailsLink.ActiveLinkColor = appearance.HeaderForeground;
        _qualityDetailsLink.VisitedLinkColor = appearance.Foreground;
        _progressRing.BackColor = appearance.Background;
        _progressRing.ForeColor = appearance.Foreground;
        _filterPanel.BackColor = appearance.Background;
        _filterLabel.BackColor = appearance.Background;
        _filterLabel.ForeColor = appearance.Foreground;
        _filterInput.BackColor = appearance.Background;
        _filterInput.ForeColor = appearance.Foreground;
        _filterCount.BackColor = appearance.Background;
        _filterCount.ForeColor = appearance.Foreground;
        _bottomPanel.BackColor = appearance.Background;
        _status.BackColor = appearance.Background;
        _status.ForeColor = appearance.Foreground;
        _position.BackColor = appearance.Background;
        _position.ForeColor = appearance.Foreground;
        _progressRing.Invalidate();
        _list.BackColor = appearance.Background;
        _list.ForeColor = appearance.Foreground;
        _list.Tag = appearance;
        UpdateFontAwareLayout();
        _list.Invalidate();
    }

    private void RetrieveVirtualItem(object? sender, RetrieveVirtualItemEventArgs e)
    {
        UnifiedSearchUiDiagnostics? diagnostics = UiDiagnostics;
        long startedAt = diagnostics?.BeginPaintSample(UnifiedSearchUiDiagnosticCounter.RetrieveVirtualItemCalls) ?? 0;
        try { e.Item = CreateRow(e.ItemIndex); }
        finally
        {
            if (startedAt != 0) diagnostics?.RecordSpan(UnifiedSearchUiDiagnosticMetric.RetrieveVirtualItemSample, startedAt);
        }
    }

    private void DrawColumnHeader(object? sender, DrawListViewColumnHeaderEventArgs e)
    {
        UnifiedSearchResultAppearance appearance = _list.Tag as UnifiedSearchResultAppearance ?? UnifiedSearchResultAppearance.Default;
        using var background = new SolidBrush(appearance.HeaderBackground);
        using var foreground = new SolidBrush(appearance.HeaderForeground);
        using var border = new Pen(appearance.Border);
        e.Graphics.FillRectangle(background, e.Bounds);
        e.Graphics.DrawString(e.Header?.Text ?? string.Empty, Font, foreground, Rectangle.Inflate(e.Bounds, -5, -2), StringFormat.GenericDefault);
        e.Graphics.DrawRectangle(border, e.Bounds.Left, e.Bounds.Top, Math.Max(0, e.Bounds.Width - 1), Math.Max(0, e.Bounds.Height - 1));
    }

    private void DrawSubItem(object? sender, DrawListViewSubItemEventArgs e)
    {
        UnifiedSearchUiDiagnostics? diagnostics = UiDiagnostics;
        long startedAt = diagnostics?.BeginPaintSample(UnifiedSearchUiDiagnosticCounter.DrawSubItemCalls) ?? 0;
        try
        {
            UnifiedSearchResultAppearance appearance = _list.Tag as UnifiedSearchResultAppearance ?? UnifiedSearchResultAppearance.Default;
            bool selected = e.Item?.Selected ?? false;
            Color background = selected ? appearance.SelectedBackground : appearance.Background;
            Color foreground = selected ? appearance.SelectedForeground :
                _snapshot != null && !IsContent && e.ItemIndex < _visibleProjection.Names.Count && _visibleProjection.Names[e.ItemIndex].IsDirectory
                    ? appearance.DirectoryForeground : appearance.Foreground;
            using var backBrush = new SolidBrush(background);
            e.Graphics.FillRectangle(backBrush, e.Bounds);
            TextRenderer.DrawText(e.Graphics, e.SubItem?.Text ?? string.Empty, Font, Rectangle.Inflate(e.Bounds, -5, -1), foreground,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if (e.ColumnIndex == _list.Columns.Count - 1 && selected && _list.Focused)
                ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(e.Bounds, -1, -1), foreground, background);

            if (e.Bounds.Width > 0 && e.Bounds.Height > 0)
            {
                using var border = new Pen(appearance.Border);
                int right = e.Bounds.Right - 1;
                int bottom = e.Bounds.Bottom - 1;
                e.Graphics.DrawLine(border, e.Bounds.Left, bottom, right, bottom);
                e.Graphics.DrawLine(border, right, e.Bounds.Top, right, bottom);
            }

            if (diagnostics != null && IsContent && e.ItemIndex >= 0 && e.ItemIndex < VisibleResultCount &&
                e.Bounds.Width > 0 && e.Bounds.Height > 0 && e.Bounds.IntersectsWith(_list.ClientRectangle))
            {
                diagnostics.MarkMilestone(UnifiedSearchUiMilestone.FirstVisibleRowDrawn);
            }
        }
        finally
        {
            if (startedAt != 0) diagnostics?.RecordSpan(UnifiedSearchUiDiagnosticMetric.DrawSubItemSample, startedAt);
        }
    }

    private void RunAction(Func<string?> action)
    {
        try { string? message = action(); if (!string.IsNullOrWhiteSpace(message)) SetActionStatus(message); }
        catch (Exception ex) { SetActionStatus(UiText.Format("dialog.search_results.action_failed", ex.Message)); }
    }

    private sealed class IndeterminateProgressRing : Control
    {
        private const int SpokeCount = 8;
        private readonly System.Windows.Forms.Timer _timer = new() { Interval = 90 };
        private bool _isRunning;
        private bool _surfaceActive;
        private bool _timerDisposed;
        private int _phase;
        private int _animationTickCount;

        internal bool IsRunning => _isRunning;
        internal bool SurfaceActive => _surfaceActive;
        internal bool AnimationEnabled => !_timerDisposed && _timer.Enabled;
        internal int InvalidationCount { get; private set; }
        internal int AnimationTickCount => _animationTickCount;

        internal IndeterminateProgressRing()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
            Size = new Size(20, 20);
            Margin = new Padding(2, 1, 2, 1);
            TabStop = false;
            _timer.Tick += Timer_Tick;
        }

        internal void SetRunning(bool value)
        {
            if (_isRunning == value) return;
            _isRunning = value;
            Visible = value;
            if (!value) _phase = 0;
            UpdateTimerState();
            Invalidate();
        }

        internal void SetSurfaceActive(bool value)
        {
            _surfaceActive = value;
            UpdateTimerState();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UpdateTimerState();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            UpdateTimerState();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            UpdateTimerState();
        }

        protected override void OnInvalidated(InvalidateEventArgs e)
        {
            InvalidationCount++;
            base.OnInvalidated(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using var background = new SolidBrush(BackColor);
            e.Graphics.FillRectangle(background, ClientRectangle);
            if (!_isRunning) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float centerX = ClientSize.Width / 2f;
            float centerY = ClientSize.Height / 2f;
            for (int spoke = 0; spoke < SpokeCount; spoke++)
            {
                int age = (spoke - _phase + SpokeCount) % SpokeCount;
                int alpha = 52 + (SpokeCount - age) * 24;
                double angle = (spoke * 360.0 / SpokeCount - 90) * Math.PI / 180.0;
                float inner = Math.Min(ClientSize.Width, ClientSize.Height) * 0.20f;
                float outer = Math.Min(ClientSize.Width, ClientSize.Height) * 0.40f;
                var color = Color.FromArgb(Math.Min(255, alpha), ForeColor.R, ForeColor.G, ForeColor.B);
                using var pen = new Pen(color, 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                e.Graphics.DrawLine(pen,
                    centerX + (float)Math.Cos(angle) * inner,
                    centerY + (float)Math.Sin(angle) * inner,
                    centerX + (float)Math.Cos(angle) * outer,
                    centerY + (float)Math.Sin(angle) * outer);
            }
        }

        private void Timer_Tick(object? sender, EventArgs e)
        {
            if (!_isRunning || !_surfaceActive || IsDisposed) return;
            _phase = (_phase + 1) % SpokeCount;
            _animationTickCount++;
            Invalidate();
        }

        private void UpdateTimerState()
        {
            if (_timerDisposed || IsDisposed) return;
            bool shouldRun = _isRunning && _surfaceActive && Visible && Enabled && IsHandleCreated;
            if (_timer.Enabled != shouldRun) _timer.Enabled = shouldRun;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_timerDisposed)
            {
                _timerDisposed = true;
                _isRunning = false;
                _surfaceActive = false;
                _timer.Tick -= Timer_Tick;
                _timer.Stop();
                _timer.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

public sealed record UnifiedSearchResultAppearance(
    Color Background, Color Foreground, Color DirectoryForeground, Color SelectedBackground,
    Color SelectedForeground, Color HeaderBackground, Color HeaderForeground, Color Border, Font? Font)
{
    public static UnifiedSearchResultAppearance Default { get; } = new(
        SystemColors.Window, SystemColors.WindowText, SystemColors.WindowText,
        SystemColors.Highlight, SystemColors.HighlightText, SystemColors.Control,
        SystemColors.ControlText, SystemColors.ActiveBorder, SystemFonts.MessageBoxFont);
}
