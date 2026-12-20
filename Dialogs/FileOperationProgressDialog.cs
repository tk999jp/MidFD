using MidFD.Models;
using MidFD.Runtime;
using MidFD.Commands;
using MidFD.Services;
using System.Runtime.InteropServices;

namespace MidFD.Dialogs;

public sealed class TransferQueueManagerExternalTargetsDroppedEventArgs : EventArgs
{
    public TransferQueueManagerExternalTargetsDroppedEventArgs(
        IEnumerable<string> paths,
        Guid? taskId = null,
        int? draftGeneration = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        Paths = Array.AsReadOnly(paths.ToArray());
        TaskId = taskId;
        DraftGeneration = draftGeneration;
    }

    public IReadOnlyList<string> Paths { get; }
    public Guid? TaskId { get; }
    public int? DraftGeneration { get; }
}

public sealed class FileOperationProgressDialog : Form
{
    private const int EmGetFirstVisibleLine = 0x00CE;
    private const int EmLineScroll = 0x00B6;
    private const int DialogClientWidth = 880;
    private const int DialogClientHeight = 620;
    private const int PaddingSize = 14;
    private const int ButtonWidth = 112;
    private const int ButtonHeight = 30;
    private const int ControlGap = 10;

    private readonly Label _titleLabel;
    private readonly Label _operationLabel;
    private readonly Label _currentFileProgressLabel;
    private readonly Label _hintLabel;
    private readonly Label _detailsLabel;
    private readonly Label _logLabel;
    private readonly TextBox _taskOverviewTextBox;
    private readonly TextBox _detailsTextBox;
    private readonly ToolTip _taskOverviewToolTip = new();
    private readonly Panel _registrationEditorHost;
    private readonly Label _registrationEditorPlaceholder;
    private readonly ListView _historySourcesList;
    private readonly ProgressBar _progressBar;
    private readonly ProgressBar _currentFileProgressBar;
    private readonly ListView _queueList;
    private readonly Label _historyFilterLabel;
    private readonly ComboBox _historyFilterCombo;
    private readonly ListView _historyList;
    private readonly Panel _historyDetailPanel;
    private readonly Button _historyBackButton;
    private readonly TabControl _historyDetailTabs;
    private readonly TextBox _historySummaryTextBox;
    private readonly TextBox _historyLogTextBox;
    private readonly TabControl _sectionTabs;
    private readonly Button _newDraftButton;
    private readonly Button _executeSelectedDraftsButton;
    private readonly Button _cancelButton;
    private readonly Button _cancelTaskButton;
    private readonly Button _retryTaskButton;
    private readonly Button _discardStoppedButton;
    private readonly Button _backgroundButton;
    private readonly Func<bool>? _requestCancel;
    private readonly Action<Guid, int>? _cancelTask;
    private readonly Action<Guid, int>? _requestStopForEscape;
    private readonly Func<Guid, int, bool>? _requestEscapeAbort;
    private readonly Action<Guid, int>? _retryTask;
    private readonly Action<string, TransferQueueDraftCommandContext>? _executeDraftCommand;
    private readonly Func<string, TransferQueueDraftCommandContext, bool>? _executeDraftCommandWithResult;
    private readonly Func<TransferQueueDraftCommandContext, bool>? _deleteRegisteredDrafts;
    private readonly Func<int, DialogResult> _confirmRegisteredClose;
    private readonly Func<Guid, int, DialogResult> _confirmRunningEscapeAbort;
    private bool _managerClosePending;
    private Button _deleteDraftsButton = null!;
    private readonly Func<IWin32Window, string, string?>? _selectTransferDestination;
    private readonly Func<IReadOnlyList<TransferQueueTaskView>>? _readTransferQueue;
    private readonly Func<Guid, TransferRegistrationReturnTarget, TransferRegistrationInputSession?>? _tryGetDraftSession;
    private readonly Action? _returnFocusToBrowser;
    private TransferRegistrationEditorControl? _registrationEditor;
    private readonly Action? _sendToBackground;
    private readonly bool _canCancel;
    private readonly Dictionary<Guid, ListViewItem> _queueRows = new();
    private readonly Dictionary<Guid, ListViewItem> _historyRows = new();
    private bool _suppressQueueSelectionChanged;
    private bool _suppressDefaultSelectionOnEmptyQueueSelection;
    private readonly Dictionary<Guid, TransferQueueTaskView> _queueTasks = new();
    private bool _cancelRequested;
    private (Guid Id, int Attempt)? _pendingEscapeAbortConfirmation;
    private bool _showingPendingEscapeAbortConfirmation;
    private bool _completed;
    private bool _transferQueueMode;
    private bool _allowPermanentClose;
    private bool _backgroundRequested;
    private bool _sectionExplicitlyPinned;
    private bool _suppressSectionSelectionChanged;
    private TransferQueueInitialSection _activeSection = TransferQueueInitialSection.Registered;
    private IReadOnlyList<TransferQueueTaskView> _latestTasks = Array.Empty<TransferQueueTaskView>();
    private Guid? _detailsTaskId;
    private int? _detailsTaskAttempt;
    private string _detailsExecutionLog = string.Empty;
    private Guid? _historySourceTaskId;
    private IReadOnlyList<string> _historySourcePaths = Array.Empty<string>();
    private Guid? _historyDetailTaskId;
    private Guid? _pendingHistorySelectionId;
    private Guid? _pendingRegisteredSelectionId;
    private Guid? _pendingQueueSelectionId;
    private Guid? _registeredEditorSuppressedTaskId;
    private string? _lastManagerLayoutKey;
    private TableLayoutPanel? _managerRoot;
    private bool _updatingResponsiveManagerLayout;
    private bool _responsiveManagerLayoutPostPending;
    private Panel _sectionContent = null!;
    private TableLayoutPanel _registeredContent = null!;
    private TableLayoutPanel _runningContent = null!;
    private Panel _historyContent = null!;
    private TableLayoutPanel _historyListContent = null!;
    private Button _historyDetailsButton = null!;
    private Label _historyDetailHeading = null!;
    private Label _historyCountLabel = null!;
    private (Guid Id, int Attempt)? _lastRunningIdentity;

    private sealed class BufferedListView : ListView
    {
        internal BufferedListView() => DoubleBuffered = true;
    }

    private enum TransferHistoryFilter
    {
        All,
        Succeeded,
        CanceledOrFailed
    }

    private TransferHistoryFilter _historyFilter = TransferHistoryFilter.All;

    public event EventHandler? NewRegistrationRequested;
    public event EventHandler<TransferQueueManagerExternalTargetsDroppedEventArgs>? ExternalTargetsDropped;

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int message, IntPtr wParam, IntPtr lParam);

    internal FileOperationProgressDialog(
        Func<bool>? requestCancel,
        bool canCancel = true,
        Action<Guid, int>? cancelTask = null,
        Action<Guid, int>? retryTask = null,
        Action? sendToBackground = null,
        Action<string, TransferQueueDraftCommandContext>? executeDraftCommand = null,
        Func<IWin32Window, string, string?>? selectTransferDestination = null,
        Func<IReadOnlyList<TransferQueueTaskView>>? readTransferQueue = null,
        Action? returnFocusToBrowser = null,
        Func<TransferQueueDraftCommandContext, bool>? deleteRegisteredDrafts = null,
        Func<int, DialogResult>? confirmRegisteredClose = null,
        Func<Guid, int, DialogResult>? confirmRunningEscapeAbort = null,
        Func<Guid, int, bool>? requestEscapeAbort = null,
        Func<string, TransferQueueDraftCommandContext, bool>? executeDraftCommandWithResult = null,
        Action<Guid, int>? requestStopForEscape = null,
        Func<Guid, TransferRegistrationReturnTarget, TransferRegistrationInputSession?>? tryGetDraftSession = null)
    {
        _requestCancel = requestCancel;
        _cancelTask = cancelTask;
        _requestStopForEscape = requestStopForEscape;
        _requestEscapeAbort = requestEscapeAbort;
        _retryTask = retryTask;
        _sendToBackground = sendToBackground;
        _executeDraftCommand = executeDraftCommand;
        _executeDraftCommandWithResult = executeDraftCommandWithResult;
        _deleteRegisteredDrafts = deleteRegisteredDrafts;
        _confirmRegisteredClose = confirmRegisteredClose ?? ShowRegisteredCloseConfirmation;
        _confirmRunningEscapeAbort = confirmRunningEscapeAbort ?? ((_, _) => ShowRunningEscapeAbortConfirmation(this));
        _selectTransferDestination = selectTransferDestination;
        _readTransferQueue = readTransferQueue;
        _tryGetDraftSession = tryGetDraftSession;
        _returnFocusToBrowser = returnFocusToBrowser;
        _canCancel = canCancel;

        Text = UiText.Get("dialog.file_operation.title");
        FormBorderStyle = FormBorderStyle.SizableToolWindow;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        MinimizeBox = true;
        MaximizeBox = true;
        ControlBox = true;
        KeyPreview = true;
        ClientSize = new Size(DialogClientWidth, DialogClientHeight);
        MinimumSize = new Size(760, 560);
        AllowDrop = true;
        DragEnter += HandleExternalTargetsDragEnter;
        DragDrop += HandleExternalTargetsDragDrop;

        int contentWidth = ClientSize.Width - PaddingSize * 2;

        _titleLabel = new Label
        {
            AutoSize = false,
            Left = PaddingSize,
            Top = 10,
            Width = contentWidth,
            Height = 22,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            Text = UiText.Get("dialog.file_operation.heading"),
            TextAlign = ContentAlignment.MiddleLeft
        };

        _operationLabel = new Label
        {
            AutoSize = false,
            Left = PaddingSize,
            Top = 450,
            Width = contentWidth,
            Height = 24,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            Text = UiText.Get("dialog.file_operation.no_tasks"),
            TextAlign = ContentAlignment.MiddleLeft
        };

        _progressBar = new ProgressBar
        {
            Left = PaddingSize,
            Top = 480,
            Width = contentWidth,
            Height = 18,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            Minimum = 0,
            Maximum = 1000,
            Value = 0,
            Style = ProgressBarStyle.Continuous,
            Visible = false
        };

        _currentFileProgressLabel = new Label
        {
            AutoSize = false,
            Left = PaddingSize,
            Top = 502,
            Width = contentWidth,
            Height = 18,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            Text = string.Empty,
            TextAlign = ContentAlignment.MiddleLeft,
            Visible = false
        };
        _currentFileProgressBar = new ProgressBar
        {
            Left = PaddingSize,
            Top = 522,
            Width = contentWidth,
            Height = 18,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            Minimum = 0,
            Maximum = 1000,
            Value = 0,
            Style = ProgressBarStyle.Continuous,
            Visible = false
        };

        _hintLabel = new Label
        {
            AutoSize = false,
            Left = PaddingSize,
            Top = 548,
            Width = contentWidth - ButtonWidth * 3 - ControlGap * 3,
            Height = 24,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            Text = UiText.Get("dialog.file_operation.select_task_hint"),
            TextAlign = ContentAlignment.MiddleLeft
        };

        _queueList = new BufferedListView
        {
            Left = PaddingSize,
            Top = 64,
            Width = contentWidth,
            Height = 130,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            View = View.Details,
            FullRowSelect = true,
            HideSelection = false,
            MultiSelect = false,
            HeaderStyle = ColumnHeaderStyle.Nonclickable
        };
        _queueList.Columns.Add(UiText.Get("dialog.file_operation.operation"), 78);
        _queueList.Columns.Add(UiText.Get("dialog.file_operation.target_files"), 250);
        _queueList.Columns.Add(UiText.Get("dialog.file_operation.destination"), 330);
        _queueList.Columns.Add(UiText.Get("dialog.file_operation.status_progress"), 190);
        _queueList.AllowDrop = true;
        _queueList.DragEnter += HandleExternalTargetsDragEnter;
        _queueList.DragDrop += HandleExternalTargetsDragDrop;
        _historyFilterLabel = new Label
        {
            AutoSize = false,
            Left = PaddingSize,
            Top = 67,
            Width = 82,
            Height = 22,
            Anchor = AnchorStyles.Top | AnchorStyles.Left,
            Text = UiText.Get("dialog.file_operation.filter_results"),
            TextAlign = ContentAlignment.MiddleLeft,
            Visible = false
        };
        _historyFilterCombo = new ComboBox
        {
            Left = PaddingSize + 84,
            Top = 64,
            Width = 190,
            Height = 25,
            Anchor = AnchorStyles.Top | AnchorStyles.Left,
            DropDownStyle = ComboBoxStyle.DropDownList,
            Visible = false
        };
        _historyFilterCombo.Items.AddRange([
            UiText.Get("dialog.file_operation.history_filter_all"),
            UiText.Get("dialog.file_operation.history_filter_succeeded"),
            UiText.Get("dialog.file_operation.history_filter_interrupted_failed")]);
        _historyFilterCombo.SelectedIndex = 0;
        _historyList = new BufferedListView
        {
            Left = PaddingSize,
            Top = 94,
            Width = contentWidth,
            Height = 350,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom,
            View = View.Details,
            FullRowSelect = true,
            HideSelection = false,
            MultiSelect = false,
            HeaderStyle = ColumnHeaderStyle.Nonclickable,
            ShowItemToolTips = true,
            Visible = false
        };
        _historyList.Columns.Add(UiText.Get("dialog.file_operation.date_time"), 132);
        _historyList.Columns.Add(UiText.Get("dialog.file_operation.operation"), 66);
        _historyList.Columns.Add(UiText.Get("dialog.file_operation.result"), 78);
        _historyList.Columns.Add(UiText.Get("dialog.file_operation.target_files"), 180);
        _historyList.Columns.Add(UiText.Get("dialog.file_operation.destination"), 174);
        _historyList.Columns.Add(UiText.Get("dialog.file_operation.success_count"), 78);
        _historyList.Columns.Add(UiText.Get("dialog.file_operation.transferred"), 118);
        _historyList.AllowDrop = true;
        _historyList.DragEnter += HandleExternalTargetsDragEnter;
        _historyList.DragDrop += HandleExternalTargetsDragDrop;
        _historyFilterCombo.SelectedIndexChanged += (_, _) =>
        {
            if (!_pendingHistorySelectionId.HasValue
                && _historyList.SelectedItems.Count > 0
                && _historyList.SelectedItems[0].Tag is Guid selectedId)
            {
                _pendingHistorySelectionId = selectedId;
            }
            _historyFilter = _historyFilterCombo.SelectedIndex switch
            {
                1 => TransferHistoryFilter.Succeeded,
                2 => TransferHistoryFilter.CanceledOrFailed,
                _ => TransferHistoryFilter.All
            };
            Guid? historyTopId = RenderHistoryRows(_latestTasks, preserveSelection: true);
            UpdateQueueActionButtons();
            UpdateQueueSummary(_latestTasks);
            RestoreHistoryTopItem(historyTopId);
        };
        _historyList.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                OpenSelectedHistoryDetails();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        };
        _historyList.DoubleClick += (_, _) => OpenSelectedHistoryDetails();
        _historyList.SelectedIndexChanged += (_, _) =>
        {
            if (!_suppressQueueSelectionChanged && !_historyDetailTaskId.HasValue)
            {
                _pendingHistorySelectionId = null;
                UpdateQueueActionButtons();
                UpdateQueueSummary(_latestTasks);
            }
        };
        _historyDetailPanel = new Panel
        {
            Left = PaddingSize,
            Top = 64,
            Width = contentWidth,
            Height = 380,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom,
            Visible = false
        };
        _historyBackButton = new Button
        {
            Left = 0,
            Top = 0,
            Width = 124,
            Height = 28,
            Text = UiText.Get("dialog.file_operation.back_to_history")
        };
        _historyBackButton.Click += (_, _) => ReturnToHistoryList();
        _historyDetailTabs = new TabControl
        {
            Left = 0,
            Top = 34,
            Width = contentWidth,
            Height = 346,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom
        };
        var summaryPage = new TabPage(UiText.Get("dialog.file_operation.summary"));
        var logPage = new TabPage(UiText.Get("dialog.file_operation.log"));
        var sourcesPage = new TabPage(UiText.Get("dialog.file_operation.targets"));
        _historySummaryTextBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = false,
            BackColor = SystemColors.Window
        };
        _historyLogTextBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            BackColor = SystemColors.Window
        };
        summaryPage.Controls.Add(_historySummaryTextBox);
        logPage.Controls.Add(_historyLogTextBox);
        _historyDetailTabs.TabPages.AddRange([summaryPage, logPage, sourcesPage]);
        _historyDetailPanel.Controls.Add(_historyBackButton);
        _historyDetailPanel.Controls.Add(_historyDetailTabs);
        _sectionTabs = new TabControl
        {
            Left = PaddingSize,
            Top = 34,
            Width = contentWidth,
            Height = 30,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            Appearance = TabAppearance.Normal
        };
        _sectionTabs.TabPages.Add(UiText.Get("dialog.file_operation.tasks"));
        _sectionTabs.TabPages.Add(UiText.Get("dialog.file_operation.history"));
        _sectionTabs.AllowDrop = true;
        _sectionTabs.DragEnter += HandleExternalTargetsDragEnter;
        _sectionTabs.DragDrop += HandleExternalTargetsDragDrop;
        _sectionTabs.SelectedIndexChanged += (_, _) =>
        {
            if (_suppressSectionSelectionChanged)
            {
                return;
            }
            _sectionExplicitlyPinned = true;
            _activeSection = _sectionTabs.SelectedIndex == 1
                ? TransferQueueInitialSection.History
                : ResolveTaskSectionForSelectedRow(ResolveDefaultTaskSection(_latestTasks));
            if (_activeSection != TransferQueueInitialSection.History)
            {
                _historyDetailTaskId = null;
            }
            SetDraftControlsVisible(_transferQueueMode && _activeSection != TransferQueueInitialSection.History);
            RenderVisibleSection(preserveSelection: false);
            UpdateQueueSummary(_latestTasks);
            UpdateSectionHint(_latestTasks, runningCancelAccepted: _latestTasks.Any(task =>
                task.Status == TransferQueueTaskStatus.Running
                && task.Phase == TransferQueueProgressPhase.Canceling));
            UpdateResponsiveManagerLayout();
        };
        _detailsLabel = new Label
        {
            AutoSize = false,
            Left = PaddingSize,
            Top = 198,
            Width = contentWidth,
            Height = 18,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            Text = UiText.Get("dialog.file_operation.selected_task_summary"),
            TextAlign = ContentAlignment.MiddleLeft
        };
        _taskOverviewTextBox = new TextBox
        {
            Left = PaddingSize,
            Top = 218,
            Width = contentWidth,
            Height = 60,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            TabStop = false,
            BackColor = SystemColors.Window
        };
        _logLabel = new Label
        {
            AutoSize = false,
            Left = PaddingSize,
            Top = 284,
            Width = contentWidth,
            Height = 18,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            Text = UiText.Get("dialog.file_operation.execution_log"),
            TextAlign = ContentAlignment.MiddleLeft
        };
        _detailsTextBox = new TextBox
        {
            Left = PaddingSize,
            Top = 304,
            Width = contentWidth,
            Height = 126,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            TabStop = false,
            BackColor = SystemColors.Window
        };
        _taskOverviewToolTip.SetToolTip(_taskOverviewTextBox, string.Empty);
        _registrationEditorPlaceholder = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Text = UiText.Get("dialog.file_operation.edit_registered_hint"),
            ForeColor = SystemColors.GrayText
        };
        _registrationEditorHost = new Panel
        {
            Left = PaddingSize,
            Top = 198,
            Width = contentWidth,
            Height = 342,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom,
            Visible = false
        };
        _registrationEditorHost.Controls.Add(_registrationEditorPlaceholder);
        _historySourcesList = new BufferedListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            HideSelection = false,
            MultiSelect = false,
            HeaderStyle = ColumnHeaderStyle.None,
            VirtualMode = true,
            VirtualListSize = 0,
            UseCompatibleStateImageBehavior = false,
        };
        _historySourcesList.Columns.Add(UiText.Get("dialog.file_operation.target_files"), contentWidth - 4);
        _historySourcesList.RetrieveVirtualItem += (_, e) =>
        {
            string path = e.ItemIndex >= 0 && e.ItemIndex < _historySourcePaths.Count
                ? _historySourcePaths[e.ItemIndex]
                : string.Empty;
            e.Item = new ListViewItem(path);
        };
        sourcesPage.Controls.Add(_historySourcesList);
        _queueList.SelectedIndexChanged += (_, _) =>
        {
            if (_suppressQueueSelectionChanged)
            {
                return;
            }
            UpdateTaskSectionFromQueueSelection();
            if (_activeSection == TransferQueueInitialSection.Registered
                && _registeredEditorSuppressedTaskId is { } suppressedTaskId
                && SelectedRegisteredDrafts().FirstOrDefault()?.Id != suppressedTaskId)
            {
                _registeredEditorSuppressedTaskId = null;
            }
            UpdateQueueActionButtons();
            UpdateSelectedTaskDetails(fromUserQueueSelection: true);
            UpdateQueueSummary(_latestTasks);
            UpdateSectionHint(_latestTasks, runningCancelAccepted: _latestTasks.Any(task =>
                task.Status == TransferQueueTaskStatus.Running
                && task.Phase == TransferQueueProgressPhase.Canceling));
            ScheduleResponsiveManagerLayoutAfterQueueSelection();
        };
        _queueList.KeyDown += HandleQueueListKeyDown;
        _queueList.DoubleClick += (_, _) => OpenSelectedDraftEditor();
        _queueList.MouseDown += HandleQueueListMouseDown;
        var registeredContextMenu = new ContextMenuStrip();
        var selectAllRegisteredMenuItem = new ToolStripMenuItem(UiText.Get("dialog.file_operation.select_all"));
        selectAllRegisteredMenuItem.Click += (_, _) => SelectAllRegisteredDrafts();
        var editRegisteredMenuItem = new ToolStripMenuItem(UiText.Get("dialog.file_operation.edit_selected_registration"));
        editRegisteredMenuItem.Click += (_, _) => OpenSelectedDraftEditor();
        var deleteRegisteredMenuItem = new ToolStripMenuItem(UiText.Get("dialog.file_operation.delete_selected_registration"));
        deleteRegisteredMenuItem.Click += (_, _) => DeleteSelectedDrafts();
        var executeRegisteredMenuItem = new ToolStripMenuItem(UiText.Get("dialog.file_operation.run_selected_registration"));
        executeRegisteredMenuItem.Click += (_, _) => ExecuteSelectedDrafts();
        var moveRegisteredUpMenuItem = new ToolStripMenuItem(UiText.Get("dialog.file_operation.move_registration_up"));
        moveRegisteredUpMenuItem.Click += (_, _) => MoveSelectedDraft(-1);
        var moveRegisteredDownMenuItem = new ToolStripMenuItem(UiText.Get("dialog.file_operation.move_registration_down"));
        moveRegisteredDownMenuItem.Click += (_, _) => MoveSelectedDraft(1);
        registeredContextMenu.Items.AddRange([
            selectAllRegisteredMenuItem,
            editRegisteredMenuItem,
            new ToolStripSeparator(),
            moveRegisteredUpMenuItem,
            moveRegisteredDownMenuItem,
            new ToolStripSeparator(),
            deleteRegisteredMenuItem,
            executeRegisteredMenuItem]);
        registeredContextMenu.Opening += (_, e) =>
        {
            TransferQueueTaskView[] selected = SelectedRegisteredDrafts();
            selectAllRegisteredMenuItem.Enabled = _activeSection == TransferQueueInitialSection.Registered
                && _queueList.Items.Count > 0;
            editRegisteredMenuItem.Enabled = _activeSection == TransferQueueInitialSection.Registered
                && selected.Length == 1;
            deleteRegisteredMenuItem.Enabled = _activeSection == TransferQueueInitialSection.Registered
                && selected.Length > 0;
            executeRegisteredMenuItem.Enabled = _activeSection == TransferQueueInitialSection.Registered
                && selected.Length > 0;
            int selectedIndex = _queueList.SelectedItems.Count == 1
                ? _queueList.SelectedItems[0].Index
                : -1;
            moveRegisteredUpMenuItem.Enabled = _activeSection == TransferQueueInitialSection.Registered
                && selectedIndex > 0;
            moveRegisteredDownMenuItem.Enabled = _activeSection == TransferQueueInitialSection.Registered
                && selectedIndex >= 0
                && selectedIndex < _queueList.Items.Count - 1;
            e.Cancel = _activeSection != TransferQueueInitialSection.Registered;
        };
        _queueList.ContextMenuStrip = registeredContextMenu;

        int toolbarTop = ClientSize.Height - 40;
        _newDraftButton = CreateDraftButton(UiText.Get("dialog.file_operation.add_new"), PaddingSize, toolbarTop, ButtonWidth, (_, _) =>
            NewRegistrationRequested?.Invoke(this, EventArgs.Empty));
        _newDraftButton.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        _executeSelectedDraftsButton = CreateDraftButton(UiText.Get("dialog.file_operation.run"), PaddingSize + ButtonWidth + ControlGap, toolbarTop, ButtonWidth, (_, _) => ExecuteSelectedDrafts());
        _executeSelectedDraftsButton.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;

        int actionLeft = ClientSize.Width - PaddingSize - ButtonWidth;
        _backgroundButton = new Button
        {
            Left = actionLeft - (ButtonWidth + ControlGap) * 3,
            Top = 580,
            Width = ButtonWidth,
            Height = ButtonHeight,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            Text = UiText.Get("dialog.file_operation.to_background"),
            Visible = false
        };
        _backgroundButton.Click += (_, _) => SendToBackground();
        _cancelTaskButton = new Button
        {
            Left = actionLeft - (ButtonWidth + ControlGap) * 2,
            Top = 580,
            Width = ButtonWidth,
            Height = ButtonHeight,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            Text = UiText.Get("dialog.file_operation.cancel"),
            Enabled = false
        };
        _cancelTaskButton.Click += (_, _) =>
        {
            if (GetSelectedTask() is { } task)
            {
                _cancelTask?.Invoke(task.Id, task.Attempt);
            }
        };

        _retryTaskButton = new Button
        {
            Left = actionLeft - ButtonWidth - ControlGap,
            Top = 580,
            Width = ButtonWidth,
            Height = ButtonHeight,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            Text = UiText.Get("dialog.file_operation.retry"),
            Enabled = false
        };
        _retryTaskButton.Click += (_, _) =>
        {
            if (GetSelectedTask() is { CanRetry: true } task)
            {
                _retryTask?.Invoke(task.Id, task.Attempt);
            }
        };

        _discardStoppedButton = new Button { AutoSize = true, Text = UiText.Get("dialog.file_operation.discard_remaining_work"), Visible = false };
        _discardStoppedButton.Click += (_, _) =>
        {
            if (GetSelectedTask() is { Status: TransferQueueTaskStatus.Stopped } task
                && ShowTransferCloseConfirmation(0, 1, discardOnly: true) == DialogResult.No)
            {
                _deleteRegisteredDrafts?.Invoke(new TransferQueueDraftCommandContext(
                    StoppedAttempts: new Dictionary<Guid, int> { [task.Id] = task.Attempt }));
            }
        };

        _cancelButton = new Button
        {
            Left = actionLeft,
            Top = 580,
            Width = ButtonWidth,
            Height = ButtonHeight,
            MinimumSize = new Size(ButtonWidth, ButtonHeight),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            Text = UiText.Get("dialog.file_operation.stop_running")
        };
        _cancelButton.Click += (_, _) => RequestCancel();

        if (!_canCancel || _requestCancel == null)
        {
            _cancelButton.Visible = false;
            _hintLabel.Width = contentWidth - ButtonWidth * 2 - ControlGap * 2;
        }

        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape)
            {
                HandleEscape();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        };

        Controls.AddRange([_titleLabel, _sectionTabs, _queueList, _historyFilterLabel, _historyFilterCombo,
            _historyList, _historyDetailPanel, _detailsLabel, _taskOverviewTextBox, _logLabel, _detailsTextBox, _registrationEditorHost,
            _newDraftButton, _executeSelectedDraftsButton, _operationLabel, _progressBar,
            _currentFileProgressLabel, _currentFileProgressBar, _hintLabel, _backgroundButton, _cancelTaskButton,
            _retryTaskButton, _cancelButton]);
        Shown += (_, _) => UpdateResponsiveManagerLayout();
        SizeChanged += HandleTransferQueueWindowSizeChanged;
        DpiChanged += (_, _) => UpdateResponsiveManagerLayout();
        FontChanged += (_, _) => UpdateResponsiveManagerLayout();
        ConfigureManagerDropTargets(this);
        UpdateResponsiveManagerLayout();
    }

    internal void SetTransferQueueMode(bool enabled)
    {
        if (_transferQueueMode == enabled
            && MinimizeBox == enabled
            && ShowInTaskbar == enabled)
        {
            return;
        }

        _transferQueueMode = enabled;
        if (enabled && _managerRoot is null)
        {
            InitializeManagerLayout();
        }
        if (enabled)
        {
            ClientSize = new Size(840, 420);
            MinimumSize = new Size(760, 360);
            Text = UiText.Get("dialog.file_operation.title");
        }
        if (MinimizeBox != enabled) MinimizeBox = enabled;
        if (ShowInTaskbar != enabled) ShowInTaskbar = enabled;
        SetVisibleIfChanged(_titleLabel, !enabled);
        SetVisibleIfChanged(_sectionTabs, enabled);
        SetDraftControlsVisible(enabled && _activeSection != TransferQueueInitialSection.History);
        SetVisibleIfChanged(_backgroundButton, enabled && _sendToBackground is not null);
        UpdateResponsiveManagerLayout();
    }

    internal void SetInitialSection(
        TransferQueueInitialSection section,
        Guid? selectedTaskId = null,
        bool explicitlySelected = true,
        bool preserveSelection = false)
    {
        _sectionExplicitlyPinned = explicitlySelected;
        _activeSection = section;
        _historyDetailTaskId = null;
        _pendingHistorySelectionId = section == TransferQueueInitialSection.History ? selectedTaskId : null;
        if (section == TransferQueueInitialSection.History && selectedTaskId.HasValue && _historyFilterCombo.SelectedIndex != 0)
        {
            _historyFilterCombo.SelectedIndex = 0;
        }
        _pendingRegisteredSelectionId = section == TransferQueueInitialSection.Registered ? selectedTaskId : null;
        _pendingQueueSelectionId = section == TransferQueueInitialSection.Running ? selectedTaskId : null;
        int targetIndex = section == TransferQueueInitialSection.History ? 1 : 0;
        if (_sectionTabs.SelectedIndex != targetIndex)
        {
            _suppressSectionSelectionChanged = true;
            try
            {
                _sectionTabs.SelectedIndex = targetIndex;
            }
            finally
            {
                _suppressSectionSelectionChanged = false;
            }
        }
        SetDraftControlsVisible(_transferQueueMode && section != TransferQueueInitialSection.History);
        RenderVisibleSection(preserveSelection);
        UpdateQueueSummary(_latestTasks);
        UpdateSectionHint(_latestTasks, runningCancelAccepted: false);
        UpdateResponsiveManagerLayout();
    }

    internal TransferRegistrationEditorControl? RegistrationEditor => _registrationEditor;
    internal TransferQueueInitialSection ActiveSection => _activeSection;
    internal Guid? SelectedTaskIdForRestore => GetSelectedTaskId();
    internal bool HasPendingEscapeAbortConfirmation => _pendingEscapeAbortConfirmation.HasValue;

    internal IReadOnlyList<TransferQueueDraftExecutionInput> GetDraftExecutionInputs(IEnumerable<Guid> taskIds)
        => TryGetDraftExecutionInputs(taskIds, out IReadOnlyList<TransferQueueDraftExecutionInput> inputs)
            ? inputs
            : Array.Empty<TransferQueueDraftExecutionInput>();

    internal bool TryGetDraftExecutionInputs(
        IEnumerable<Guid> taskIds,
        out IReadOnlyList<TransferQueueDraftExecutionInput> inputs)
    {
        if (_registrationEditor is { IsDisposed: false } editor)
        {
            return editor.TryPrepareDraftExecutionInputs(taskIds, out inputs);
        }
        inputs = Array.Empty<TransferQueueDraftExecutionInput>();
        return true;
    }

    internal bool IsRegistrationEditorVisible => _registrationEditor is { IsDisposed: false, Visible: true };

    internal void ShowEmbeddedRegistration(
        TransferQueueTaskView draft,
        TransferRegistrationReturnTarget returnTarget,
        TransferRegistrationIntent? intent = null)
    {
        ArgumentNullException.ThrowIfNull(draft);
        _registeredEditorSuppressedTaskId = null;
        EnsureRegistrationEditor(draft.Id);
        SetInitialSection(TransferQueueInitialSection.Registered, draft.Id);
        TransferRegistrationEditorControl editor = _registrationEditor!;
        editor.BindDraft(draft, focusDestination: true, returnTarget: returnTarget);
        if (intent is { } registrationIntent)
        {
            editor.SetRegistrationIntent(registrationIntent);
        }
        SetVisibleIfChanged(editor, true);
        editor.BringToFront();
        SetVisibleIfChanged(_registrationEditorPlaceholder, false);
        SetTaskDetailsControlsVisible(false);
        SetVisibleIfChanged(_registrationEditorHost, true);
        editor.FocusDestination();
        UpdateResponsiveManagerLayout();
    }

    internal void ShowEmbeddedRegistration(TransferRegistrationInputSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _registeredEditorSuppressedTaskId = null;
        EnsureRegistrationEditor(session.TaskId ?? session.SessionId);
        SetInitialSection(TransferQueueInitialSection.Registered, session.TaskId);
        TransferRegistrationEditorControl editor = _registrationEditor!;
        editor.BindSession(session, focusDestination: true);
        SetVisibleIfChanged(editor, true);
        editor.BringToFront();
        SetVisibleIfChanged(_registrationEditorPlaceholder, false);
        SetTaskDetailsControlsVisible(false);
        SetVisibleIfChanged(_registrationEditorHost, true);
        editor.FocusDestination();
        UpdateResponsiveManagerLayout();
    }

    internal void RefreshEmbeddedRegistration(TransferQueueTaskView draft)
    {
        if (_registrationEditor is { IsDisposed: false } editor && editor.IsBoundTo(draft.Id))
        {
            editor.RefreshSessionState(draft);
        }
    }

    internal void RefreshEmbeddedRegistration(IReadOnlyList<TransferQueueTaskView> tasks)
    {
        if (_registrationEditor is not { IsDisposed: false } editor)
        {
            return;
        }
        if (editor.RegistrationSession is { } session)
        {
            if (session.TaskId is not { } sessionTaskId)
            {
                return;
            }
            TransferQueueTaskView? currentDraft = tasks.FirstOrDefault(task =>
                task.Id == sessionTaskId && task.Status == TransferQueueTaskStatus.Registered);
            editor.RefreshSessionState(currentDraft);
            return;
        }
        HashSet<Guid> registeredIds = tasks
            .Where(task => task.Status == TransferQueueTaskStatus.Registered)
            .Select(task => task.Id)
            .ToHashSet();
        editor.PruneDestinationBuffers(registeredIds);
        if (editor.DraftId == Guid.Empty)
        {
            SetVisibleIfChanged(_registrationEditorPlaceholder, true);
            return;
        }
        TransferQueueTaskView? draft = tasks.FirstOrDefault(task =>
            task.Id == editor.DraftId && task.Status == TransferQueueTaskStatus.Registered);
        if (draft is not null)
        {
            editor.BindDraft(draft);
        }
        else
        {
            editor.ClearBinding(returnFocus: false, discardCurrentBuffer: true);
            SetVisibleIfChanged(_registrationEditorPlaceholder, true);
        }
    }

    internal void CloseEmbeddedRegistration(Guid taskId, bool returnFocus = true)
    {
        if (_registrationEditor is { IsDisposed: false } editor && editor.IsBoundTo(taskId))
        {
            TransferQueueTaskView? heldDraft = (_readTransferQueue?.Invoke() ?? _latestTasks)
                .FirstOrDefault(task => task.Id == taskId
                    && task.Status == TransferQueueTaskStatus.Registered
                    && task.DraftStage == TransferQueueDraftStage.Held);
            if (heldDraft is not null)
            {
                editor.HideAfterHold(heldDraft, returnFocus);
            }
            else
            {
                editor.CloseForCompletion(returnFocus);
            }
            SetVisibleIfChanged(_registrationEditorPlaceholder, true);
        }
    }

    internal void ClearEmbeddedRegistration()
    {
        _registrationEditor?.ClearBinding(returnFocus: false);
        SetVisibleIfChanged(_registrationEditorPlaceholder, true);
    }

    private void EnsureRegistrationEditor(Guid draftId)
    {
        if (_registrationEditor is not null)
        {
            return;
        }
        if (_executeDraftCommand is null || _selectTransferDestination is null)
        {
            throw new InvalidOperationException("The transfer manager was not configured for draft editing.");
        }

        TransferRegistrationEditorControl? editor = null;
        editor = new TransferRegistrationEditorControl(
            _executeDraftCommand,
            _selectTransferDestination,
            _returnFocusToBrowser ?? (() => { }),
            _readTransferQueue ?? (() => _latestTasks),
            () => ReturnToRegisteredDraftList(editor?.DraftId ?? draftId),
            _deleteRegisteredDrafts,
            _executeDraftCommandWithResult,
            tryGetDraftSession: _tryGetDraftSession,
            returnFocusToTransferQueueManagerWithTaskId: ReturnToRegisteredDraftList);
        editor.DraftCreated += (_, createdTaskId) =>
        {
            _pendingRegisteredSelectionId = createdTaskId;
            if (_queueRows.TryGetValue(createdTaskId, out ListViewItem? createdRow))
            {
                _suppressQueueSelectionChanged = true;
                try
                {
                    _queueList.SelectedItems.Clear();
                    createdRow.Selected = true;
                    createdRow.Focused = true;
                }
                finally
                {
                    _suppressQueueSelectionChanged = false;
                }
            }
        };
        editor.Dock = DockStyle.Fill;
        SetVisibleIfChanged(editor, false);
        _registrationEditor = editor;
        _registrationEditorHost.Controls.Add(editor);
    }

    private void ReturnToRegisteredDraftList(Guid taskId)
    {
        _registeredEditorSuppressedTaskId = taskId == Guid.Empty ? null : taskId;
        if (_registrationEditor is { IsDisposed: false } editor)
        {
            SetVisibleIfChanged(editor, false);
        }
        SetVisibleIfChanged(_registrationEditorPlaceholder, true);
        if (WindowState == FormWindowState.Minimized)
        {
            WindowState = FormWindowState.Normal;
        }
        if (!Visible)
        {
            Show();
        }
        bool previousSelectionSuppression = _suppressQueueSelectionChanged;
        _suppressQueueSelectionChanged = true;
        try
        {
            SetInitialSection(TransferQueueInitialSection.Registered);
            _queueList.SelectedItems.Clear();
            ListViewItem? row = taskId == Guid.Empty
                ? null
                : _queueList.Items.Cast<ListViewItem>()
                    .FirstOrDefault(item => item.Tag is Guid id && id == taskId);
            if (row is not null)
            {
                row.Selected = true;
                row.Focused = true;
                row.EnsureVisible();
            }
        }
        finally
        {
            _suppressQueueSelectionChanged = previousSelectionSuppression;
        }
        UpdateSelectedTaskDetails();
        _queueList.Focus();
        BringToFront();
        Activate();
    }

    private void SelectDraftRow(Guid taskId)
    {
        ListViewItem? row = _queueList.Items.Cast<ListViewItem>().FirstOrDefault(item => item.Tag is Guid id && id == taskId);
        if (row is null)
        {
            return;
        }
        row.Selected = true;
        row.Focused = true;
    }

    private Button CreateDraftButton(string text, int left, int top, int width, EventHandler click)
    {
        var button = new Button
        {
            Left = left,
            Top = top,
            Width = width,
            Height = ButtonHeight,
            Anchor = AnchorStyles.Top | AnchorStyles.Left,
            Text = text,
            Visible = false,
            Enabled = false
        };
        button.Click += click;
        return button;
    }

    private void SetDraftControlsVisible(bool visible)
    {
        SetVisibleIfChanged(_newDraftButton, visible);
        SetEnabledIfChanged(_newDraftButton, visible);
        SetVisibleIfChanged(_executeSelectedDraftsButton, visible);
        if (_deleteDraftsButton is not null) SetVisibleIfChanged(_deleteDraftsButton, visible);
        SetEnabledIfChanged(_executeSelectedDraftsButton, visible);
    }

    private static TransferQueueInitialSection ResolveDefaultTaskSection(IReadOnlyList<TransferQueueTaskView> tasks)
        => tasks.Any(task => task.OriginKind == TransferQueueTaskOrigin.ManagerRegistration
            && task.Status is TransferQueueTaskStatus.Queued or TransferQueueTaskStatus.Running or TransferQueueTaskStatus.Stopped)
                ? TransferQueueInitialSection.Running
                : TransferQueueInitialSection.Registered;

    private TransferQueueInitialSection ResolveTaskSectionForSelectedRow(TransferQueueInitialSection fallback)
    {
        ListViewItem? row = _queueList.FocusedItem is { Selected: true } focused
            ? focused
            : _queueList.SelectedItems.Count > 0 ? _queueList.SelectedItems[0] : null;
        if (row?.Tag is not Guid id || !_queueTasks.TryGetValue(id, out TransferQueueTaskView? task))
        {
            return fallback is TransferQueueInitialSection.Registered or TransferQueueInitialSection.Running
                ? fallback
                : ResolveDefaultTaskSection(_latestTasks);
        }

        return task.Status switch
        {
            TransferQueueTaskStatus.Registered => TransferQueueInitialSection.Registered,
            TransferQueueTaskStatus.Queued or TransferQueueTaskStatus.Running or TransferQueueTaskStatus.Stopped
                when task.OriginKind == TransferQueueTaskOrigin.ManagerRegistration => TransferQueueInitialSection.Running,
            _ => fallback is TransferQueueInitialSection.Registered or TransferQueueInitialSection.Running
                ? fallback
                : ResolveDefaultTaskSection(_latestTasks)
        };
    }

    private void UpdateTaskSectionFromQueueSelection()
    {
        if (!_transferQueueMode || _activeSection == TransferQueueInitialSection.History)
        {
            return;
        }

        TransferQueueInitialSection section = ResolveTaskSectionForSelectedRow(_activeSection);
        if (section == _activeSection)
        {
            return;
        }

        ListViewItem? primary = _queueList.FocusedItem is { Selected: true } focused
            ? focused
            : _queueList.SelectedItems.Count > 0 ? _queueList.SelectedItems[0] : null;
        if (section == TransferQueueInitialSection.Running && _queueList.SelectedItems.Count > 1)
        {
            _suppressQueueSelectionChanged = true;
            try
            {
                foreach (ListViewItem selected in _queueList.SelectedItems.Cast<ListViewItem>().ToArray())
                {
                    if (!ReferenceEquals(selected, primary)) selected.Selected = false;
                }
            }
            finally
            {
                _suppressQueueSelectionChanged = false;
            }
        }

        _activeSection = section;
        _queueList.MultiSelect = section == TransferQueueInitialSection.Registered;
        SetDraftControlsVisible(true);
    }

    internal bool TryAppendExternalTargetsToActiveEditor(Guid taskId, int? draftGeneration, IEnumerable<string> paths)
        => _registrationEditor is { IsDisposed: false } editor
            && editor.TryAppendExternalTargets(taskId, draftGeneration, paths);

    private void HandleExternalTargetsDragEnter(object? sender, DragEventArgs e)
    {
        e.Effect = ExternalTargetsDropped is not null && TryReadExternalTargetPaths(e.Data, out _)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
    }

    private void HandleExternalTargetsDragDrop(object? sender, DragEventArgs e)
    {
        if (ExternalTargetsDropped is null || !TryReadExternalTargetPaths(e.Data, out string[] paths))
        {
            e.Effect = DragDropEffects.None;
            return;
        }

        e.Effect = DragDropEffects.Copy;
        TransferQueueTaskView? targetDraft = null;
        if (ReferenceEquals(sender, _queueList)
            && _activeSection == TransferQueueInitialSection.Registered)
        {
            Point dropPoint = _queueList.PointToClient(new Point(e.X, e.Y));
            ListViewItem? row = _queueList.GetItemAt(dropPoint.X, dropPoint.Y);
            if (row?.Tag is Guid taskId)
            {
                targetDraft = _latestTasks.FirstOrDefault(task =>
                    task.Id == taskId && task.Status == TransferQueueTaskStatus.Registered);
            }
        }
        ExternalTargetsDropped.Invoke(this, new TransferQueueManagerExternalTargetsDroppedEventArgs(
            paths,
            targetDraft?.Id,
            targetDraft?.DraftGeneration));
    }

    private static bool TryReadExternalTargetPaths(IDataObject? data, out string[] paths)
    {
        paths = Array.Empty<string>();
        if (data is null || !data.GetDataPresent(DataFormats.FileDrop))
        {
            return false;
        }

        if (data.GetData(DataFormats.FileDrop) is not string[] droppedPaths)
        {
            return false;
        }

        string[] normalized;
        try
        {
            normalized = droppedPaths
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Select(path => Path.GetFullPath(path))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        if (normalized.Length == 0)
        {
            return false;
        }

        paths = normalized;
        return true;
    }

    private TransferQueueTaskView[] SelectedRegisteredDrafts()
        => _queueList.SelectedItems.Cast<ListViewItem>()
            .Select(item => item.Tag)
            .OfType<Guid>()
            .Select(id => _queueTasks.TryGetValue(id, out TransferQueueTaskView? task) ? task : null)
            .Where(task => task?.Status == TransferQueueTaskStatus.Registered)
            .Select(task => task!)
            .ToArray();

    private void ExecuteDraftCommand(string commandId, TransferQueueDraftCommandContext context)
    {
        if (_executeDraftCommandWithResult is not null)
        {
            _ = _executeDraftCommandWithResult(commandId, context);
            return;
        }
        _executeDraftCommand?.Invoke(commandId, context);
    }

    private void SelectAllRegisteredDrafts()
    {
        if (_activeSection != TransferQueueInitialSection.Registered)
        {
            return;
        }
        foreach (ListViewItem row in _queueList.Items)
        {
            row.Selected = true;
        }
        if (_queueList.Items.Count > 0)
        {
            _queueList.Focus();
        }
    }

    private void HandleQueueListKeyDown(object? sender, KeyEventArgs e)
    {
        if (_activeSection != TransferQueueInitialSection.Registered)
        {
            return;
        }

        if (e.Control && e.KeyCode == Keys.A)
        {
            SelectAllRegisteredDrafts();
            e.Handled = true;
            e.SuppressKeyPress = true;
        }
        else if (e.KeyCode == Keys.Delete)
        {
            DeleteSelectedDrafts();
            e.Handled = true;
            e.SuppressKeyPress = true;
        }
        else if (e.KeyCode == Keys.Enter && SelectedRegisteredDrafts().Length == 1)
        {
            OpenSelectedDraftEditor();
            e.Handled = true;
            e.SuppressKeyPress = true;
        }
    }

    private void HandleQueueListMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Right)
        {
            return;
        }

        ListViewItem? hit = _queueList.HitTest(e.Location).Item;
        if (hit is null)
        {
            return;
        }
        if (!hit.Selected)
        {
            foreach (ListViewItem selected in _queueList.SelectedItems.Cast<ListViewItem>().ToArray())
            {
                selected.Selected = false;
            }
            hit.Selected = true;
        }
        hit.Focused = true;
        UpdateTaskSectionFromQueueSelection();
        UpdateQueueActionButtons();
        UpdateSelectedTaskDetails(fromUserQueueSelection: true);
        UpdateResponsiveManagerLayout();
    }

    private void OpenSelectedDraftEditor()
    {
        TransferQueueTaskView[] selected = SelectedRegisteredDrafts();
        if (selected.Length != 1)
        {
            return;
        }
        TransferQueueTaskView task = selected[0];
        _registeredEditorSuppressedTaskId = null;
        ExecuteDraftCommand(CommandIds.AppTransferQueueDraftEdit,
            new TransferQueueDraftCommandContext(
                TaskId: task.Id,
                DraftGeneration: task.DraftGeneration,
                ReturnTarget: TransferRegistrationReturnTarget.TransferQueueManager));
    }

    private void MoveSelectedDraft(int offset)
    {
        TransferQueueTaskView[] selected = SelectedRegisteredDrafts();
        if (selected.Length == 1)
        {
            ExecuteDraftCommand(CommandIds.AppTransferQueueDraftMove,
                new TransferQueueDraftCommandContext(TaskId: selected[0].Id, OrderOffset: offset));
        }
    }

    private void DeleteSelectedDrafts()
    {
        TransferQueueTaskView[] selected = SelectedRegisteredDrafts();
        Guid[] ids = selected.Select(task => task.Id).ToArray();
        if (ids.Length == 0 || MessageBox.Show(this,
                UiText.Format("dialog.file_operation.confirm_delete_selected_registration", ids.Length),
                UiText.Get("dialog.file_operation.delete_from_list"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }
        DeleteRegisteredDrafts(selected);
    }

    private bool DeleteRegisteredDrafts(IReadOnlyList<TransferQueueTaskView> selected)
    {
        Guid[] ids = selected.Select(task => task.Id).ToArray();
        Dictionary<Guid, int> generations = selected
            .Where(task => task.DraftGeneration.HasValue)
            .ToDictionary(task => task.Id, task => task.DraftGeneration!.Value);
        var context = new TransferQueueDraftCommandContext(TaskIds: ids, DraftGenerations: generations);
        return _deleteRegisteredDrafts?.Invoke(context) == true;
    }

    private void RequestCloseManager()
    {
        if (_managerClosePending || _allowPermanentClose) return;

        _managerClosePending = true;
        try
        {
            IReadOnlyList<TransferQueueTaskView> snapshot = _readTransferQueue?.Invoke() ?? _latestTasks;
            TransferQueueTaskView[] drafts = snapshot.Where(task => task.Status == TransferQueueTaskStatus.Registered).ToArray();
            var stoppedAttempts = snapshot.Where(task => task.Status == TransferQueueTaskStatus.Stopped)
                .ToDictionary(task => task.Id, task => task.Attempt);
            if (drafts.Length > 0 || stoppedAttempts.Count > 0)
            {
                DialogResult choice = stoppedAttempts.Count == 0
                    ? _confirmRegisteredClose(drafts.Length)
                    : ShowTransferCloseConfirmation(drafts.Length, stoppedAttempts.Count);
                if (choice == DialogResult.No)
                {
                    var context = new TransferQueueDraftCommandContext(
                        TaskIds: drafts.Select(task => task.Id).ToArray(),
                        DraftGenerations: drafts.Where(task => task.DraftGeneration.HasValue)
                            .ToDictionary(task => task.Id, task => task.DraftGeneration!.Value),
                        StoppedAttempts: stoppedAttempts);
                    if (_deleteRegisteredDrafts?.Invoke(context) != true) return;
                }
                else if (choice != DialogResult.Yes)
                {
                    return;
                }
            }

            SendToBackground();
            _returnFocusToBrowser?.Invoke();
        }
        finally
        {
            _managerClosePending = false;
        }
    }

    private DialogResult ShowRegisteredCloseConfirmation(int count) => ShowTransferCloseConfirmation(count, 0);

    internal static DialogResult ShowRunningEscapeAbortConfirmation(IWin32Window owner)
    {
        using var dialog = new Form
        {
            Text = UiText.Get("dialog.file_operation.confirm_abort_transfer"),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false,
            MinimizeBox = false,
            MaximizeBox = false,
            ClientSize = new Size(480, 170),
            AutoScaleMode = AutoScaleMode.Dpi
        };
        var message = new Label
        {
            AutoSize = false,
            Dock = DockStyle.Top,
            Height = 104,
            Padding = new Padding(16, 12, 16, 8),
            Text = UiText.Get("dialog.file_operation.confirm_abort_stopped_transfer"),
            TextAlign = ContentAlignment.MiddleLeft
        };
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 48,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Padding = new Padding(10, 6, 10, 6)
        };
        var continueButton = new Button
        {
            Text = UiText.Get("dialog.file_operation.continue"),
            DialogResult = DialogResult.No,
            AutoSize = true,
            MinimumSize = new Size(96, 28)
        };
        var abortButton = new Button
        {
            Text = UiText.Get("dialog.file_operation.abort"),
            DialogResult = DialogResult.Yes,
            AutoSize = true,
            MinimumSize = new Size(96, 28)
        };
        buttons.Controls.Add(continueButton);
        buttons.Controls.Add(abortButton);
        dialog.Controls.Add(message);
        dialog.Controls.Add(buttons);
        dialog.CancelButton = continueButton;
        dialog.AcceptButton = abortButton;
        abortButton.Select();
        return dialog.ShowDialog(owner);
    }

    private TransferQueueTaskView? ReadCurrentTask(Guid taskId, int attempt)
        => (_readTransferQueue?.Invoke() ?? _latestTasks)
            .FirstOrDefault(item => item.Id == taskId && item.Attempt == attempt);

    private DialogResult ShowTransferCloseConfirmation(int count, int stopped, bool discardOnly = false)
    {
        string message = UiText.Format("dialog.file_operation.confirm_close_registrations", count);
        if (stopped > 0)
        {
            message = UiText.Format("dialog.file_operation.confirm_close_with_stopped", count, stopped);
        }
        using var dialog = new Form
        {
            Text = UiText.Get("dialog.file_operation.confirm_close_title"),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false,
            MinimizeBox = false,
            MaximizeBox = false,
            AutoSize = false,
            Padding = new Padding(14),
            AutoScaleMode = AutoScaleMode.Dpi,
            AutoScaleDimensions = new SizeF(96F, 96F),
            ClientSize = new Size(460, 210)
        };
        var layout = CreateManagerTable(SizeType.Percent, SizeType.AutoSize);
        layout.AutoSize = false;
        layout.Dock = DockStyle.Fill;
        var body = new Label
        {
            AutoSize = false,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, 14),
            Text = message,
            TextAlign = ContentAlignment.MiddleLeft,
            UseMnemonic = false
        };
        var buttons = CreateManagerFlow(FlowDirection.LeftToRight);
        var keep = new Button { Text = UiText.Get("dialog.file_operation.keep_registrations"), AutoSize = true, DialogResult = DialogResult.Yes };
        var discard = new Button { Text = UiText.Get("dialog.file_operation.discard_registrations"), AutoSize = true, DialogResult = DialogResult.No };
        var cancel = new Button { Text = UiText.Get("dialog.file_operation.cancel"), AutoSize = true, DialogResult = DialogResult.Cancel };
        if (stopped > 0)
        {
            keep.Text = UiText.Get("dialog.file_operation.keep");
            discard.Text = UiText.Get("dialog.file_operation.discard");
        }
        if (!discardOnly) buttons.Controls.Add(keep);
        buttons.Controls.AddRange([discard, cancel]);
        layout.Controls.Add(body, 0, 0);
        layout.Controls.Add(buttons, 0, 1);
        dialog.Controls.Add(layout);
        dialog.AcceptButton = cancel;
        dialog.CancelButton = cancel;
        dialog.ActiveControl = cancel;

        // WinForms first scales the 96-DPI client area and child controls. Measure the
        // resulting font/control sizes in device pixels on Load, then only grow the
        // already-scaled client area; this avoids applying DPI scaling twice.
        dialog.Load += (_, _) =>
        {
            dialog.PerformLayout();
            buttons.PerformLayout();
            int horizontalPadding = dialog.Padding.Horizontal;
            int verticalPadding = dialog.Padding.Vertical;
            int clientWidth = Math.Max(dialog.ClientSize.Width,
                buttons.GetPreferredSize(Size.Empty).Width + horizontalPadding);
            int bodyWidth = Math.Max(1, clientWidth - horizontalPadding);
            Size measuredBody = TextRenderer.MeasureText(
                body.Text,
                body.Font,
                new Size(bodyWidth, 100_000),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding);
            int requiredHeight = verticalPadding + measuredBody.Height + body.Margin.Vertical
                + buttons.GetPreferredSize(Size.Empty).Height;
            int clientHeight = Math.Max(dialog.ClientSize.Height, requiredHeight);
            if (clientWidth != dialog.ClientSize.Width || clientHeight != dialog.ClientSize.Height)
            {
                dialog.ClientSize = new Size(clientWidth, clientHeight);
                dialog.PerformLayout();
            }
        };
        return dialog.ShowDialog(this);
    }

    private void ExecuteSelectedDrafts()
    {
        Guid[] ids = SelectedRegisteredDrafts().Select(task => task.Id).ToArray();
        if (ids.Length > 0)
        {
            if (!TryGetDraftExecutionInputs(ids, out IReadOnlyList<TransferQueueDraftExecutionInput> executionInputs))
            {
                return;
            }
            ExecuteDraftCommand(CommandIds.AppTransferQueueDraftExecute,
                new TransferQueueDraftCommandContext(
                    TaskIds: ids,
                    DraftExecutionInputs: executionInputs.Count > 0 ? executionInputs : null));
        }
    }

    private void UpdateDraftActionButtons()
    {
        TransferQueueTaskView[] selected = SelectedRegisteredDrafts();
        bool any = selected.Length > 0;
        _newDraftButton.Enabled = _transferQueueMode && _activeSection != TransferQueueInitialSection.History;
        _executeSelectedDraftsButton.Enabled = any;
        if (_deleteDraftsButton is not null) _deleteDraftsButton.Enabled = any;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_transferQueueMode && !_allowPermanentClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            RequestCloseManager();
            return;
        }
        base.OnFormClosing(e);
    }

    internal void ClosePermanently()
    {
        _allowPermanentClose = true;
        Close();
    }

    internal void UpdateTransferQueue(IReadOnlyList<TransferQueueTaskView> tasks)
    {
        if (!_transferQueueMode)
        {
            SetTransferQueueMode(enabled: true);
        }
        string layoutBeforeUpdate = BuildManagerLayoutKey();
        _latestTasks = tasks.ToArray();
        bool hasActiveTasks = tasks.Any(task => task.Status is TransferQueueTaskStatus.Queued or TransferQueueTaskStatus.Running);
        int registeredCount = tasks.Count(task => task.Status == TransferQueueTaskStatus.Registered);
        if (!_sectionExplicitlyPinned
            && _activeSection == TransferQueueInitialSection.Registered
            && registeredCount == 0
            && hasActiveTasks
            && _registrationEditor?.HasActiveInputSession != true)
        {
            _activeSection = TransferQueueInitialSection.Running;
            if (_sectionTabs.SelectedIndex != 0)
            {
                _suppressSectionSelectionChanged = true;
                try
                {
                    _sectionTabs.SelectedIndex = 0;
                }
                finally
                {
                    _suppressSectionSelectionChanged = false;
                }
            }
        }
        string localizedHeading = UiText.Get("dialog.file_operation.heading");
        string localizedTitle = UiText.Get("dialog.file_operation.title");
        if (!string.Equals(_titleLabel.Text, localizedHeading, StringComparison.Ordinal)) _titleLabel.Text = localizedHeading;
        if (!string.Equals(Text, localizedTitle, StringComparison.Ordinal)) Text = localizedTitle;
        TransferQueueTaskView? runningTask = tasks.FirstOrDefault(task => task.Status == TransferQueueTaskStatus.Running);
        if (runningTask is not null)
        {
            _lastRunningIdentity = (runningTask.Id, runningTask.Attempt);
        }
        bool runningCancelAccepted = runningTask?.Phase == TransferQueueProgressPhase.Canceling;
        _cancelRequested = runningCancelAccepted;
        SetEnabledIfChanged(_cancelButton, _canCancel && runningTask is not null && !runningCancelAccepted);
        foreach (TransferQueueTaskView task in tasks)
        {
            _queueTasks[task.Id] = task;
        }
        foreach (Guid oldId in _queueTasks.Keys.Where(id => tasks.All(task => task.Id != id)).ToArray())
        {
            _queueTasks.Remove(oldId);
        }

        if (_activeSection != TransferQueueInitialSection.History)
        {
            UpdateTaskSectionFromQueueSelection();
        }
        Guid? historyTopId = RenderVisibleSection(preserveSelection: true);
        if (_activeSection != TransferQueueInitialSection.History)
        {
            TransferQueueInitialSection renderedTaskSection = _activeSection;
            UpdateTaskSectionFromQueueSelection();
            if (_activeSection != renderedTaskSection)
            {
                historyTopId = RenderVisibleSection(preserveSelection: true);
            }
        }
        UpdateQueueSummaryCore(tasks);
        UpdateSectionHint(tasks, runningCancelAccepted);
        if (_activeSection == TransferQueueInitialSection.History)
        {
            RestoreHistoryTopItem(historyTopId);
        }
        if (!string.Equals(layoutBeforeUpdate, BuildManagerLayoutKey(), StringComparison.Ordinal))
        {
            UpdateResponsiveManagerLayout();
        }
        ResolvePendingEscapeAbortConfirmation();
    }

    private void ResolvePendingEscapeAbortConfirmation()
    {
        if (_showingPendingEscapeAbortConfirmation
            || _pendingEscapeAbortConfirmation is not { } pending)
        {
            return;
        }

        TransferQueueTaskView? task = ReadCurrentTask(pending.Id, pending.Attempt);
        if (task is null || task.Status is TransferQueueTaskStatus.Succeeded or TransferQueueTaskStatus.Partial
            or TransferQueueTaskStatus.Failed or TransferQueueTaskStatus.Canceled or TransferQueueTaskStatus.Skipped)
        {
            _pendingEscapeAbortConfirmation = null;
            return;
        }
        if (task.Status != TransferQueueTaskStatus.Stopped
            || task.StopReason != TransferQueueStopReason.AwaitingDecision)
        {
            return;
        }

        _showingPendingEscapeAbortConfirmation = true;
        try
        {
            DialogResult choice = _confirmRunningEscapeAbort(task.Id, task.Attempt);
            TransferQueueTaskView? current = ReadCurrentTask(task.Id, task.Attempt);
            if (current?.Status != TransferQueueTaskStatus.Stopped
                || current.StopReason != TransferQueueStopReason.AwaitingDecision)
            {
                return;
            }

            if (choice == DialogResult.Yes)
            {
                if (_requestEscapeAbort?.Invoke(task.Id, task.Attempt) != true)
                {
                    _hintLabel.Text = UiText.Get("dialog.file_operation.stopped_work_retained");
                }
            }
            else if (choice is DialogResult.No or DialogResult.Cancel)
            {
                if (_retryTask is null || !_retryTaskRequested(task.Id, task.Attempt))
                {
                    _hintLabel.Text = UiText.Get("dialog.file_operation.retry_request_not_accepted");
                }
            }
        }
        finally
        {
            _pendingEscapeAbortConfirmation = null;
            _showingPendingEscapeAbortConfirmation = false;
        }
    }

    private bool _retryTaskRequested(Guid taskId, int attempt)
    {
        _retryTask?.Invoke(taskId, attempt);
        return _readTransferQueue?.Invoke().FirstOrDefault(item => item.Id == taskId)?.Status
            is TransferQueueTaskStatus.Queued or TransferQueueTaskStatus.Running;
    }

    internal void UpdateTerminalUiLogRecords(
        IReadOnlyList<TransferQueueTaskView> tasks,
        IReadOnlyCollection<(Guid TaskId, int Attempt)> changedRecords)
    {
        if (changedRecords.Count == 0)
        {
            return;
        }

        _latestTasks = tasks.ToArray();
        var changedKeys = changedRecords.ToHashSet();
        TransferQueueTaskView[] changedTasks = _latestTasks
            .Where(task => changedKeys.Contains((task.Id, task.Attempt)))
            .ToArray();
        foreach (TransferQueueTaskView task in changedTasks)
        {
            _queueTasks[task.Id] = task;
        }

        Guid? visibleTaskId = _activeSection == TransferQueueInitialSection.History
            ? _historyDetailTaskId
            : _queueList.SelectedItems.Count > 0 && _queueList.SelectedItems[0].Tag is Guid selectedId
                ? selectedId
                : GetRunningDetailsTask()?.Id;
        if (visibleTaskId is not { } taskId
            || changedTasks.FirstOrDefault(task => task.Id == taskId) is not { } visibleTask)
        {
            return;
        }

        if (_activeSection == TransferQueueInitialSection.History && _historyDetailTaskId == taskId)
        {
            UpdateHistoryDetail(visibleTask);
        }
        else
        {
            UpdateSelectedTaskDetails();
        }
    }

    private Guid? RenderVisibleSection(bool preserveSelection)
    {
        Guid? historyTopId = null;
        if (_activeSection == TransferQueueInitialSection.History)
        {
            historyTopId = _historyDetailTaskId.HasValue
                ? _historyList.TopItem?.Tag is Guid topId ? topId : null
                : RenderHistoryRows(_latestTasks, preserveSelection);
        }
        else
        {
            RenderQueueRows(_latestTasks, preserveSelection);
        }
        UpdateQueueActionButtons();
        UpdateSelectedTaskDetails();
        return historyTopId;
    }

    private void UpdateSectionHint(IReadOnlyList<TransferQueueTaskView> tasks, bool runningCancelAccepted)
    {
        bool hasDrafts = tasks.Any(task => task.Status == TransferQueueTaskStatus.Registered);
        int stopped = tasks.Count(task => task.Status == TransferQueueTaskStatus.Stopped);
        string escapeHint = UiText.Get(stopped > 0
            ? "dialog.file_operation.escape_return_keeps_stopped"
            : "dialog.file_operation.escape_return_continues");
        if (_activeSection == TransferQueueInitialSection.Registered)
        {
            SetLabelTextIfChanged(_hintLabel, hasDrafts
                ? UiText.Get("dialog.file_operation.registered_section_hint")
                : UiText.Format("dialog.file_operation.no_registered_items_hint", escapeHint));
            return;
        }

        if (_activeSection == TransferQueueInitialSection.History)
        {
            SetLabelTextIfChanged(_hintLabel, _historyDetailTaskId.HasValue
                ? UiText.Get("dialog.file_operation.history_detail_hint")
                : UiText.Format("dialog.file_operation.history_section_hint", escapeHint));
            return;
        }

        SetLabelTextIfChanged(_hintLabel, runningCancelAccepted
            ? UiText.Get("dialog.file_operation.canceling_escape_hint")
            : stopped > 0 ? UiText.Format("dialog.file_operation.stopped_section_hint", stopped, escapeHint)
            : GetTerminalResult() is not null
                ? UiText.Format("dialog.file_operation.terminal_result_section_hint", escapeHint)
                : UiText.Format("dialog.file_operation.running_section_hint", escapeHint));
    }

    private void RenderQueueRows(IReadOnlyList<TransferQueueTaskView> allTasks, bool preserveSelection)
    {
        if (_transferQueueMode && _activeSection == TransferQueueInitialSection.History)
        {
            return;
        }

        TransferQueueTaskView[] tasks = allTasks
            .Select((task, index) => (Task: task, Index: index))
            .Where(item => item.Task.Status == TransferQueueTaskStatus.Registered
                || item.Task.OriginKind == TransferQueueTaskOrigin.ManagerRegistration
                    && item.Task.Status is (TransferQueueTaskStatus.Queued
                        or TransferQueueTaskStatus.Running
                        or TransferQueueTaskStatus.Stopped))
            .OrderBy(item => item.Task.Status switch
            {
                TransferQueueTaskStatus.Running => 0,
                TransferQueueTaskStatus.Queued => 1,
                TransferQueueTaskStatus.Stopped => 2,
                TransferQueueTaskStatus.Registered => 3,
                _ => 4
            })
            .ThenBy(item => item.Index)
            .Select(item => item.Task)
            .ToArray();
        Guid[] desiredIds = tasks.Select(task => task.Id).ToArray();
        Guid[] currentIds = _queueList.Items.Cast<ListViewItem>().Select(item => item.Tag).OfType<Guid>().ToArray();
        bool orderChanged = !currentIds.SequenceEqual(desiredIds)
            || desiredIds.Any(id => !_queueRows.ContainsKey(id));
        Guid[] previouslySelectedIds = preserveSelection
            ? _queueList.SelectedItems.Cast<ListViewItem>().Select(item => item.Tag).OfType<Guid>().ToArray()
            : Array.Empty<Guid>();
        Guid? previousTopId = preserveSelection && _queueList.TopItem?.Tag is Guid topId
            ? topId
            : null;
        Guid? previousFocusedId = preserveSelection && _queueList.FocusedItem?.Tag is Guid focusedId
            ? focusedId
            : null;
        bool previousSelectionSuppression = _suppressQueueSelectionChanged;
        _suppressQueueSelectionChanged = true;
        bool listUpdatePending = orderChanged;
        if (orderChanged)
        {
            _queueList.BeginUpdate();
        }

        try
        {
            bool multiSelect = _activeSection == TransferQueueInitialSection.Registered;
            if (_queueList.MultiSelect != multiSelect)
            {
                _queueList.MultiSelect = multiSelect;
            }
            if (!preserveSelection)
            {
                foreach (ListViewItem selectedRow in _queueList.SelectedItems.Cast<ListViewItem>().ToArray())
                {
                    selectedRow.Selected = false;
                }
            }
            var ids = desiredIds.ToHashSet();
            foreach (Guid oldId in _queueRows.Keys.Where(id => !ids.Contains(id)).ToArray())
            {
                ListViewItem oldRow = _queueRows[oldId];
                _queueList.Items.Remove(oldRow);
                _queueRows.Remove(oldId);
            }

            Guid? requestedSelection = _activeSection == TransferQueueInitialSection.Registered
                ? _pendingRegisteredSelectionId ?? _pendingQueueSelectionId
                : _pendingQueueSelectionId ?? _pendingRegisteredSelectionId;
            Guid? pendingSelection = requestedSelection is { } pendingId && ids.Contains(pendingId)
                ? pendingId
                : null;
            Guid[] selectedIds = pendingSelection is { } pendingSelectedId
                ? [pendingSelectedId]
                : previouslySelectedIds.Where(ids.Contains).ToArray();
            if (selectedIds.Length == 0 && tasks.Length > 0 && !_suppressDefaultSelectionOnEmptyQueueSelection)
            {
                Guid selectedId = _activeSection == TransferQueueInitialSection.Running
                    ? tasks.FirstOrDefault(task => task.Status == TransferQueueTaskStatus.Running)?.Id
                        ?? tasks.FirstOrDefault(task => task.Status == TransferQueueTaskStatus.Queued)?.Id
                        ?? tasks.FirstOrDefault(task => task.Status == TransferQueueTaskStatus.Stopped)?.Id
                        ?? tasks[0].Id
                    : tasks.FirstOrDefault(task => task.Status == TransferQueueTaskStatus.Registered)?.Id
                        ?? tasks[0].Id;
                selectedIds = [selectedId];
            }
            if (pendingSelection.HasValue)
            {
                _pendingRegisteredSelectionId = null;
                _pendingQueueSelectionId = null;
            }
            foreach (TransferQueueTaskView task in tasks)
            {
                if (!_queueRows.TryGetValue(task.Id, out ListViewItem? row))
                {
                    row = new ListViewItem(TranslateOperationName(task.OperationName)) { Tag = task.Id };
                    row.SubItems.Add(string.Empty);
                    row.SubItems.Add(string.Empty);
                    row.SubItems.Add(string.Empty);
                    _queueRows.Add(task.Id, row);
                }

                SetListViewCellText(row, 0, TranslateOperationName(task.OperationName));
                SetListViewCellText(row, 1, task.Status == TransferQueueTaskStatus.Registered
                    ? UiText.Format("dialog.file_operation.item_count", task.SourcePaths?.Count ?? task.TotalItems)
                    : task.CurrentPath is null
                        ? task.SourceSummary
                        : $"{task.SourceSummary} → {Path.GetFileName(task.CurrentPath)}");
                SetListViewCellText(row, 2, task.DestinationDirectory);
                SetListViewCellText(row, 3, FormatTaskStatus(task));
                string toolTip = task.ResultMessage ?? task.CurrentPath ?? string.Empty;
                if (!string.Equals(row.ToolTipText, toolTip, StringComparison.Ordinal)) row.ToolTipText = toolTip;
                Color rowColor = task.Status switch
                {
                    TransferQueueTaskStatus.Failed or TransferQueueTaskStatus.Partial or TransferQueueTaskStatus.Canceled => Color.Firebrick,
                    TransferQueueTaskStatus.Succeeded => SystemColors.GrayText,
                    _ => SystemColors.ControlText
                };
                if (row.ForeColor != rowColor) row.ForeColor = rowColor;
            }
            if (orderChanged)
            {
                foreach (ListViewItem row in _queueList.Items.Cast<ListViewItem>().ToArray())
                {
                    row.Selected = false;
                    row.Focused = false;
                    _queueList.Items.Remove(row);
                }
                foreach (Guid id in desiredIds)
                {
                    if (_queueRows.TryGetValue(id, out ListViewItem? row))
                    {
                        _queueList.Items.Add(row);
                    }
                }
                _queueList.EndUpdate();
                listUpdatePending = false;
            }

            foreach (Guid selected in selectedIds)
            {
                if (_queueRows.TryGetValue(selected, out ListViewItem? selectedRow) && !selectedRow.Selected)
                {
                    selectedRow.Selected = true;
                }
            }
            if (preserveSelection && previousTopId is { } top && _queueRows.TryGetValue(top, out ListViewItem? topRow)
                && !ReferenceEquals(_queueList.TopItem, topRow))
            {
                _queueList.TopItem = topRow;
            }
            else if ((!preserveSelection || pendingSelection.HasValue) && selectedIds.LastOrDefault() is { } ensureVisible && ensureVisible != Guid.Empty
                && _queueRows.TryGetValue(ensureVisible, out ListViewItem? visibleRow))
            {
                visibleRow.EnsureVisible();
            }
            if (previousFocusedId is { } focused && _queueRows.TryGetValue(focused, out ListViewItem? focusedRow))
            {
                if (!focusedRow.Focused) focusedRow.Focused = true;
            }
        }
        finally
        {
            if (listUpdatePending)
            {
                _queueList.EndUpdate();
            }
            _suppressQueueSelectionChanged = previousSelectionSuppression;
        }
    }

    private Guid? RenderHistoryRows(IReadOnlyList<TransferQueueTaskView> allTasks, bool preserveSelection, bool selectFirst = true)
    {
        if (_transferQueueMode
            && (_activeSection != TransferQueueInitialSection.History || _historyDetailTaskId.HasValue))
        {
            return _historyList.TopItem?.Tag is Guid currentTop ? currentTop : null;
        }

        TransferQueueTaskView[] visibleTasks = allTasks
            .Where(IsVisibleInHistoryFilter)
            .Select((task, index) => (Task: task, Index: index, Timestamp: GetHistoryTimestamp(task)))
            .OrderByDescending(item => item.Timestamp)
            .ThenBy(item => item.Index)
            .Select(item => item.Task)
            .ToArray();
        Guid[] desiredIds = visibleTasks.Select(task => task.Id).ToArray();
        Guid[] currentIds = _historyList.Items.Cast<ListViewItem>().Select(item => item.Tag).OfType<Guid>().ToArray();
        bool orderChanged = !currentIds.SequenceEqual(desiredIds);
        Guid? previousSelectedId = preserveSelection && _historyList.SelectedItems.Count > 0
            && _historyList.SelectedItems[0].Tag is Guid selectedId ? selectedId : null;
        Guid? previousTopId = preserveSelection && _historyList.TopItem?.Tag is Guid topId ? topId : null;
        Guid? previousFocusedId = preserveSelection && _historyList.FocusedItem?.Tag is Guid focusedId ? focusedId : null;
        bool previousSelectionSuppression = _suppressQueueSelectionChanged;
        _suppressQueueSelectionChanged = true;
        bool listUpdatePending = orderChanged;
        if (orderChanged)
        {
            _historyList.BeginUpdate();
        }

        try
        {
            foreach (Guid oldId in _historyRows.Keys.Where(id => allTasks.All(task => task.Id != id)).ToArray())
            {
                _historyRows.Remove(oldId);
            }

            HashSet<Guid> visibleIds = desiredIds.ToHashSet();
            foreach (TransferQueueTaskView task in visibleTasks)
            {
                if (!_historyRows.TryGetValue(task.Id, out ListViewItem? row))
                {
                    row = new ListViewItem(string.Empty) { Tag = task.Id };
                    for (int column = 1; column < _historyList.Columns.Count; column++)
                    {
                        row.SubItems.Add(string.Empty);
                    }
                    _historyRows.Add(task.Id, row);
                }

                DateTimeOffset timestamp = GetHistoryTimestamp(task);
                SetListViewCellText(row, 0, timestamp == DateTimeOffset.MinValue
                    ? UiText.Get("dialog.file_operation.date_unknown")
                    : timestamp.ToLocalTime().ToString(System.Globalization.CultureInfo.CurrentCulture));
                SetListViewCellText(row, 1, HistoryOperationText(task.OperationName));
                SetListViewCellText(row, 2, HistoryStatusText(task.Status));
                SetListViewCellText(row, 3, string.IsNullOrWhiteSpace(task.SourceSummary)
                    ? task.SourcePaths?.FirstOrDefault() ?? string.Empty
                    : task.SourceSummary);
                SetListViewCellText(row, 4, task.DestinationDirectory);
                SetListViewCellText(row, 5, FormatSuccessfulItems(task.SuccessfulItems, task.Status, task.ProcessedItems, task.TotalItems));
                SetListViewCellText(row, 6, task.TaskBytes is { } bytes && task.TaskTotalBytes is { } total
                    ? $"{FormatBytes(bytes)} / {FormatBytes(total)}"
                    : UiText.Get("dialog.file_operation.not_measured"));
                string toolTip = UiText.Format(
                    "dialog.file_operation.history_row_tooltip",
                    TranslateOperationName(task.OperationName),
                    task.ResultMessage ?? HistoryStatusText(task.Status));
                if (!string.Equals(row.ToolTipText, toolTip, StringComparison.Ordinal)) row.ToolTipText = toolTip;
                if (row.UseItemStyleForSubItems) row.UseItemStyleForSubItems = false;
                if (row.ForeColor != SystemColors.WindowText) row.ForeColor = SystemColors.WindowText;
                Color resultColor = task.Status switch
                {
                    TransferQueueTaskStatus.Failed => Color.Firebrick,
                    TransferQueueTaskStatus.Partial or TransferQueueTaskStatus.Canceled => Color.SaddleBrown,
                    _ => SystemColors.WindowText
                };
                if (row.SubItems[2].ForeColor != resultColor) row.SubItems[2].ForeColor = resultColor;
            }

            if (orderChanged)
            {
                foreach (ListViewItem row in _historyList.Items.Cast<ListViewItem>())
                {
                    row.Selected = false;
                    row.Focused = false;
                }
                _historyList.Items.Clear();
                foreach (Guid id in desiredIds)
                {
                    if (_historyRows.TryGetValue(id, out ListViewItem? row))
                    {
                        _historyList.Items.Add(row);
                    }
                }
                _historyList.EndUpdate();
                listUpdatePending = false;
            }

            Guid? selectedToRestore = _pendingHistorySelectionId is { } pending && visibleIds.Contains(pending)
                ? pending
                : previousSelectedId is { } previous && visibleIds.Contains(previous)
                    ? previous
                    : selectFirst && desiredIds.Length > 0 ? desiredIds[0] : null;
            if (selectedToRestore is { } restoreId && _historyRows.TryGetValue(restoreId, out ListViewItem? selectedRow))
            {
                if (!selectedRow.Selected) selectedRow.Selected = true;
                if (!preserveSelection || _pendingHistorySelectionId == restoreId)
                {
                    selectedRow.EnsureVisible();
                }
                if (_pendingHistorySelectionId == restoreId)
                {
                    _pendingHistorySelectionId = null;
                }
            }
            if (preserveSelection && previousFocusedId is { } focused && visibleIds.Contains(focused)
                && _historyRows.TryGetValue(focused, out ListViewItem? focusedRow))
            {
                if (!focusedRow.Focused) focusedRow.Focused = true;
            }
            if (preserveSelection && previousTopId is { } top && visibleIds.Contains(top)
                && _historyRows.TryGetValue(top, out ListViewItem? topRow)
                && !ReferenceEquals(_historyList.TopItem, topRow))
            {
                _historyList.TopItem = topRow;
            }
        }
        finally
        {
            if (listUpdatePending)
            {
                _historyList.EndUpdate();
            }
            _suppressQueueSelectionChanged = previousSelectionSuppression;
        }

        return previousTopId;
    }

    private void RestoreHistoryTopItem(Guid? taskId)
    {
        if (taskId is { } id
            && _historyRows.TryGetValue(id, out ListViewItem? row)
            && _historyList.Items.Contains(row))
        {
            if (!ReferenceEquals(_historyList.TopItem, row))
            {
                row.EnsureVisible();
                _historyList.TopItem = row;
            }
        }
    }

    public void UpdateProgress(FileOperationItemProgressState state, bool cancelRequested)
    {
        if (_completed)
        {
            return;
        }

        string operationText = GetOperationText(state.OperationKind);
        _titleLabel.Text = UiText.Get("dialog.file_operation.in_progress");
        SetVisibleIfChanged(_progressBar, true);
        if (state.IsIndeterminate || state.TotalItems <= 0)
        {
            _operationLabel.Text = UiText.Format("dialog.file_operation.operation_in_progress", operationText);
            SetProgressBar(_progressBar, null, active: true);
        }
        else
        {
            int safeTotal = Math.Max(1, state.TotalItems);
            int safeProcessed = Math.Clamp(state.CurrentItems, 0, safeTotal);
            _operationLabel.Text = UiText.Format("dialog.file_operation.operation_progress", operationText, safeProcessed, safeTotal);
            SetProgressBar(_progressBar, MapProgressToThousandths(safeProcessed, safeTotal, holdAt999: false), active: true);
        }
        SetProgressBar(_currentFileProgressBar, null, active: false);
        SetVisibleIfChanged(_currentFileProgressLabel, false);

        if (!_transferQueueMode && cancelRequested)
        {
            MarkCancelRequested();
        }
        else if (!_transferQueueMode)
        {
            _cancelRequested = false;
            _cancelButton.Enabled = _canCancel && _requestCancel is not null;
            _hintLabel.Text = UiText.Get("dialog.file_operation.escape_to_cancel");
        }
    }

    public void MarkCancelRequested()
    {
        if (_cancelRequested || _completed)
        {
            return;
        }

        _cancelRequested = true;
        _cancelButton.Enabled = false;
        _hintLabel.Text = UiText.Get("dialog.file_operation.cancel_requested");
    }

    public void Complete(string message)
    {
        if (_completed)
        {
            return;
        }

        _completed = true;
        _cancelButton.Enabled = false;
        _titleLabel.Text = UiText.Get("dialog.file_operation.in_progress");
        _operationLabel.Text = message;
        _hintLabel.Text = string.Empty;
        Close();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            HandleEscape();
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void RequestCancel()
    {
        if (!_canCancel || _requestCancel == null || _completed || (!_transferQueueMode && _cancelRequested))
        {
            return;
        }

        bool accepted = _requestCancel();
        if (accepted && !_transferQueueMode)
        {
            MarkCancelRequested();
        }
    }

    private void SendToBackground()
    {
        if (!_transferQueueMode || _backgroundRequested)
        {
            return;
        }
        _backgroundRequested = true;
        _sendToBackground?.Invoke();
        Hide();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible)
        {
            _backgroundRequested = false;
        }
    }

    private void HandleTransferQueueWindowSizeChanged(object? sender, EventArgs e)
    {
        if (_transferQueueMode && WindowState == FormWindowState.Minimized)
        {
            SendToBackground();
            return;
        }
        UpdateResponsiveManagerLayout();
    }

    private void InitializeManagerLayout()
    {
        SuspendLayout();
        _managerRoot = CreateManagerTable(SizeType.AutoSize, SizeType.Percent, SizeType.AutoSize, SizeType.AutoSize);
        _managerRoot.Padding = new Padding(PaddingSize);
        _sectionContent = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 6) };
        _registeredContent = CreateManagerTable(SizeType.Absolute, SizeType.Percent);
        _runningContent = CreateManagerTable(SizeType.Absolute, SizeType.AutoSize, SizeType.AutoSize,
            SizeType.AutoSize, SizeType.Absolute, SizeType.AutoSize, SizeType.Percent);
        _historyContent = new Panel { Dock = DockStyle.Fill };
        _historyListContent = CreateManagerTable(SizeType.AutoSize, SizeType.Percent, SizeType.AutoSize);

        var totalProgress = CreateManagerTable(SizeType.AutoSize, SizeType.AutoSize);
        totalProgress.AutoSize = true;
        Place(totalProgress, _operationLabel, 0);
        Place(totalProgress, _progressBar, 1);
        var fileProgress = CreateManagerTable(SizeType.AutoSize, SizeType.AutoSize);
        fileProgress.AutoSize = true;
        Place(fileProgress, _currentFileProgressLabel, 0);
        Place(fileProgress, _currentFileProgressBar, 1);

        Place(_registeredContent, _registrationEditorHost, 1);
        Place(_runningContent, totalProgress, 1);
        Place(_runningContent, fileProgress, 2);
        Place(_runningContent, _detailsLabel, 3);
        Place(_runningContent, _taskOverviewTextBox, 4);
        Place(_runningContent, _logLabel, 5);
        Place(_runningContent, _detailsTextBox, 6);

        FlowLayoutPanel filter = CreateManagerFlow(FlowDirection.LeftToRight);
        filter.Controls.AddRange([_historyFilterLabel, _historyFilterCombo]);
        var historyCount = new Label { AutoSize = true };
        _historyCountLabel = historyCount;
        Place(_historyListContent, filter, 0);
        Place(_historyListContent, _historyList, 1);
        Place(_historyListContent, historyCount, 2);
        _historyContent.Controls.Add(_historyListContent);

        var historyDetail = CreateManagerTable(SizeType.AutoSize, SizeType.Percent);
        FlowLayoutPanel historyHeader = CreateManagerFlow(FlowDirection.LeftToRight);
        _historyBackButton.AutoSize = true;
        _historyBackButton.Text = UiText.Get("dialog.file_operation.back_to_history");
        _historyDetailHeading = new Label { AutoSize = true, Margin = new Padding(8, 8, 0, 0) };
        historyHeader.Controls.AddRange([_historyBackButton, _historyDetailHeading]);
        Place(historyDetail, historyHeader, 0);
        Place(historyDetail, _historyDetailTabs, 1);
        _historyDetailPanel.Controls.Add(historyDetail);
        _historyDetailPanel.Dock = DockStyle.Fill;
        _historyContent.Controls.Add(_historyDetailPanel);

        _historyDetailsButton = new Button { AutoSize = true, Height = ButtonHeight, Text = UiText.Get("dialog.file_operation.show_details") };
        _historyDetailsButton.Click += (_, _) => OpenSelectedHistoryDetails();
        var footer = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        FlowLayoutPanel left = CreateManagerFlow(FlowDirection.LeftToRight);
        FlowLayoutPanel right = CreateManagerFlow(FlowDirection.RightToLeft);
        _deleteDraftsButton = CreateDraftButton(UiText.Get("dialog.file_operation.delete_from_list"), 0, 0, ButtonWidth, (_, _) => DeleteSelectedDrafts());
        left.Controls.AddRange([_newDraftButton, _deleteDraftsButton, _executeSelectedDraftsButton]);
        right.Controls.AddRange([_backgroundButton, _cancelButton, _cancelTaskButton, _retryTaskButton, _discardStoppedButton, _historyDetailsButton]);
        footer.Controls.Add(left, 0, 0);
        footer.Controls.Add(right, 1, 0);

        foreach (Label label in new[] { _operationLabel, _currentFileProgressLabel, _detailsLabel, _logLabel, _hintLabel })
        {
            label.Height = Math.Max(label.Height, label.Font.Height + 4);
            label.AutoEllipsis = true;
        }

        _sectionContent.Controls.AddRange([_registeredContent, _runningContent, _historyContent]);
        Place(_managerRoot, _sectionTabs, 0);
        Place(_managerRoot, _sectionContent, 1);
        Place(_managerRoot, _hintLabel, 2);
        Place(_managerRoot, footer, 3);
        Controls.Add(_managerRoot);
        _managerRoot.BringToFront();

        foreach (Control container in new Control[] { _managerRoot, _sectionContent, _registeredContent, _runningContent,
                     _historyContent, _historyListContent, totalProgress, fileProgress, filter, historyDetail,
                     historyHeader, historyCount, _historyDetailHeading, footer, left, right, _historyDetailsButton, _deleteDraftsButton })
        {
            container.AllowDrop = true;
            container.DragEnter += HandleExternalTargetsDragEnter;
            container.DragDrop += HandleExternalTargetsDragDrop;
        }
        ResumeLayout(performLayout: true);
    }

    private static TableLayoutPanel CreateManagerTable(params SizeType[] rows)
    {
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = rows.Length, Margin = Padding.Empty };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (SizeType row in rows)
        {
            table.RowStyles.Add(new RowStyle(row, row == SizeType.Percent ? 100 : 0));
        }
        return table;
    }

    private static FlowLayoutPanel CreateManagerFlow(FlowDirection direction) => new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill,
        FlowDirection = direction, WrapContents = false, Margin = Padding.Empty
    };

    private static void Place(TableLayoutPanel table, Control control, int row)
    {
        control.Dock = DockStyle.Fill;
        control.Margin = new Padding(0, 0, 0, 4);
        table.Controls.Add(control, 0, row);
    }

    private void UpdateResponsiveManagerLayout()
    {
        if (_updatingResponsiveManagerLayout)
        {
            return;
        }

        _updatingResponsiveManagerLayout = true;
        try
        {
            UpdateResponsiveManagerLayoutCore();
        }
        finally
        {
            _updatingResponsiveManagerLayout = false;
        }
    }

    private void ScheduleResponsiveManagerLayoutAfterQueueSelection()
    {
        if (!_transferQueueMode || _managerRoot is null || IsDisposed || Disposing)
        {
            return;
        }

        // ListView can raise SelectedIndexChanged while its native handle is still
        // being created. Moving it between TableLayoutPanels from that callback
        // recreates the handle reentrantly and can fail with Win32 error 1400.
        if (!IsHandleCreated)
        {
            UpdateResponsiveManagerLayout();
            return;
        }
        if (_responsiveManagerLayoutPostPending)
        {
            return;
        }

        _responsiveManagerLayoutPostPending = true;
        try
        {
            BeginInvoke((Action)(() =>
            {
                _responsiveManagerLayoutPostPending = false;
                if (!IsDisposed && !Disposing)
                {
                    UpdateResponsiveManagerLayout();
                }
            }));
        }
        catch (InvalidOperationException) when (IsDisposed || Disposing || !IsHandleCreated)
        {
            _responsiveManagerLayoutPostPending = false;
        }
    }

    private void UpdateResponsiveManagerLayoutCore()
    {
        if (!_transferQueueMode || _managerRoot is null || IsDisposed)
        {
            return;
        }

        EnsureMinimumManagerClientSize();
        string layoutKey = BuildManagerLayoutKey();
        if (string.Equals(_lastManagerLayoutKey, layoutKey, StringComparison.Ordinal))
        {
            return;
        }

        _managerRoot.SuspendLayout();
        try
        {
            bool registered = _activeSection == TransferQueueInitialSection.Registered;
            bool running = _activeSection == TransferQueueInitialSection.Running;
            SetVisibleIfChanged(_registeredContent, registered);
            SetVisibleIfChanged(_runningContent, running);
            SetVisibleIfChanged(_historyContent, !registered && !running);
            SetVisibleIfChanged(_historyListContent, !_historyDetailTaskId.HasValue);
            if (registered || running)
            {
                TableLayoutPanel content = registered ? _registeredContent : _runningContent;
                if (!ReferenceEquals(_queueList.Parent, content))
                {
                    Place(content, _queueList, 0);
                }
                int rowHeight = GetQueueRowHeight();
                int header = GetQueueHeaderHeight(rowHeight);
                int desired = header + GetDisplayedQueueRows(_queueList.Items.Count) * rowHeight + 4;
                int width = Math.Max(0, ClientSize.Width - _managerRoot.Padding.Horizontal);
                int[] widths = CalculateQueueColumnWidths(ViewportWidth(_queueList, width));
                if (widths.Sum() > width) desired += SystemInformation.HorizontalScrollBarHeight;
                int overviewLines = ClientSize.Height < 570 * DeviceDpi / 96 ? 4 : 6;
                int overviewHeight = running && GetRunningDetailsTask() is not null
                    ? _taskOverviewTextBox.Font.Height * overviewLines + 12 : 0;
                int editorWidth = Math.Max(520, ClientSize.Width - _managerRoot.Padding.Horizontal - _sectionContent.Margin.Horizontal);
                int editorMinimumHeight = _registrationEditor is { IsDisposed: false } editor
                    ? editor.GetMinimumLayoutSize(editorWidth).Height
                    : _registrationEditorPlaceholder.GetPreferredSize(new Size(editorWidth, 0)).Height + 12;
                int remainingMinimum = running
                    ? overviewHeight + _operationLabel.Height + _progressBar.Height
                        + _currentFileProgressLabel.Height + _currentFileProgressBar.Height
                        + _detailsLabel.Height + _logLabel.Height + _detailsTextBox.Font.Height * 3 + 32
                    : editorMinimumHeight + _registrationEditorHost.Margin.Vertical;
                Control? managerFooter = _managerRoot.GetControlFromPosition(0, 3);
                int chromeHeight = _managerRoot.Padding.Vertical
                    + _sectionTabs.Height + _sectionTabs.Margin.Vertical
                    + _hintLabel.Height + _hintLabel.Margin.Vertical
                    + (managerFooter?.GetPreferredSize(Size.Empty).Height ?? ButtonHeight)
                    + (managerFooter?.Margin.Vertical ?? 4)
                    + _sectionContent.Margin.Vertical;
                int room = Math.Max(header + 2 * rowHeight + 4, ClientSize.Height - chromeHeight - remainingMinimum);
                content.RowStyles[0].Height = Math.Min(desired, room) + _queueList.Margin.Vertical;
                if (running)
                {
                    content.RowStyles[4].Height = overviewHeight;
                }
            }
        }
        finally
        {
            _managerRoot.ResumeLayout(performLayout: true);
        }

        if (_activeSection == TransferQueueInitialSection.History)
        {
            if (!_historyDetailTaskId.HasValue)
                ApplyColumnWidths(_historyList, CalculateHistoryColumnWidths(ViewportWidth(_historyList, _sectionContent.Width)));
            else if (_historySourcesList.Columns.Count > 0 && _historySourcesList.ClientSize.Width > 0)
                ApplyColumnWidths(_historySourcesList, [Math.Max(120, ViewportWidth(_historySourcesList, _sectionContent.Width))]);
        }
        else
        {
            ApplyColumnWidths(_queueList, CalculateQueueColumnWidths(ViewportWidth(_queueList, _sectionContent.Width)));
        }
        _lastManagerLayoutKey = layoutKey;
    }

    private void EnsureMinimumManagerClientSize()
    {
        if (_managerRoot is null)
        {
            return;
        }

        if (_registrationEditor is not { IsDisposed: false } editor)
        {
            MinimumSize = new Size(760, 360);
            return;
        }

        Size editorMinimum = editor.GetMinimumLayoutSize(520);
        int requiredWidth = Math.Max(
            760,
            editorMinimum.Width + _managerRoot.Padding.Horizontal + _sectionContent.Margin.Horizontal);
        int rowHeight = GetQueueRowHeight();
        int queueHeight = GetQueueHeaderHeight(rowHeight) + (2 * rowHeight) + 4 + _queueList.Margin.Vertical;
        int editorWidth = Math.Max(520, requiredWidth - _managerRoot.Padding.Horizontal - _sectionContent.Margin.Horizontal);
        int editorHeight = editor.GetMinimumLayoutSize(editorWidth).Height;
        Control? managerFooter = _managerRoot.GetControlFromPosition(0, 3);
        int chromeHeight = _managerRoot.Padding.Vertical
            + _sectionTabs.Height + _sectionTabs.Margin.Vertical
            + _hintLabel.Height + _hintLabel.Margin.Vertical
            + (managerFooter?.GetPreferredSize(Size.Empty).Height ?? ButtonHeight)
            + (managerFooter?.Margin.Vertical ?? 4)
            + _sectionContent.Margin.Vertical;
        int requiredHeight = Math.Max(360, chromeHeight + queueHeight + editorHeight + _registrationEditorHost.Margin.Vertical);
        Size requiredClient = new(requiredWidth, requiredHeight);
        Size requiredWindow = SizeFromClientSize(requiredClient);
        MinimumSize = new Size(Math.Max(760, requiredWindow.Width), Math.Max(360, requiredWindow.Height));
        if (ClientSize.Width < requiredClient.Width || ClientSize.Height < requiredClient.Height)
        {
            ClientSize = new Size(Math.Max(ClientSize.Width, requiredClient.Width), Math.Max(ClientSize.Height, requiredClient.Height));
        }
    }

    private static int ViewportWidth(ListView list, int fallbackWidth) =>
        Math.Max(1, (list.ClientSize.Width > 0 ? list.ClientSize.Width : fallbackWidth)
            - SystemInformation.VerticalScrollBarWidth);

    private static void ApplyColumnWidths(ListView list, int[] widths)
    {
        for (int index = 0; index < Math.Min(widths.Length, list.Columns.Count); index++)
        {
            if (list.Columns[index].Width != widths[index]) list.Columns[index].Width = widths[index];
        }
    }

    private string BuildManagerLayoutKey()
    {
        bool history = _activeSection == TransferQueueInitialSection.History;
        var running = _activeSection == TransferQueueInitialSection.Running ? GetRunningTask() : null;
        int editorMinimumHeight = _registrationEditor is { IsDisposed: false } editor
            ? editor.GetMinimumLayoutSize(Math.Max(520, ClientSize.Width - _managerRoot!.Padding.Horizontal - _sectionContent.Margin.Horizontal)).Height
            : 0;
        return string.Join('|', ClientSize.Width, ClientSize.Height, DeviceDpi, _activeSection,
            history ? 0 : GetDisplayedQueueRows(_queueList.Items.Count),
            history ? 0 : GetQueueRowHeight(), history ? 0 : GetQueueHeaderHeight(GetQueueRowHeight()),
            _historyDetailTaskId.HasValue, _registrationEditor is { IsDisposed: false, Visible: true }, editorMinimumHeight,
            running is not null, HasCurrentFileProgress(running),
            !history && _activeSection == TransferQueueInitialSection.Running && GetRunningDetailsTask() is not null);
    }

    private int GetQueueRowHeight()
    {
        if (_queueList.IsHandleCreated && _queueList.Items.Count > 0)
        {
            int measured = _queueList.Items[0].Bounds.Height;
            if (measured > 0) return measured;
        }
        return Math.Max(16, _queueList.Font.Height + 2);
    }

    private int GetQueueHeaderHeight(int rowHeight)
    {
        if (_queueList.IsHandleCreated && _queueList.Items.Count > 0)
        {
            int measured = _queueList.TopItem?.Bounds.Top ?? 0;
            if (measured > 0) return measured;
        }
        return Math.Max(rowHeight, _queueList.Font.Height + 8);
    }

    private static int GetDisplayedQueueRows(int itemCount)
        => itemCount switch
        {
            <= 2 => 2,
            <= 5 => itemCount,
            _ => 5
        };

    private int[] CalculateQueueColumnWidths(int width)
    {
        int operation = MeasureColumn(_queueList, UiText.Get("dialog.file_operation.copy"));
        int state = Math.Max(112, width / 5);
        int flexible = Math.Max(240, width - operation - state);
        int source = flexible / 2;
        return [operation, source, flexible - source, state];
    }

    private int[] CalculateHistoryColumnWidths(int width)
    {
        int date = MeasureColumn(_historyList, "12/31 23:59");
        int operation = MeasureColumn(_historyList, UiText.Get("dialog.file_operation.redo"));
        int result = MeasureColumn(_historyList, UiText.Get("dialog.file_operation.partial_success"));
        int success = MeasureColumn(_historyList, "9999/9999");
        int flexible = Math.Max(260, width - date - operation - result - success);
        int source = flexible * 36 / 100;
        int destination = flexible * 39 / 100;
        return [date, operation, result, source, destination, success, flexible - source - destination];
    }

    private static int MeasureColumn(ListView list, string representative) =>
        TextRenderer.MeasureText(representative, list.Font).Width + 14;

    private void ConfigureManagerDropTargets(Control root)
    {
        foreach (Control control in root.Controls)
        {
            if (ReferenceEquals(control, _registrationEditor))
            {
                continue;
            }

            control.AllowDrop = true;
            if (!ReferenceEquals(control, _queueList)
                && !ReferenceEquals(control, _historyList)
                && !ReferenceEquals(control, _sectionTabs))
            {
                control.DragEnter += HandleExternalTargetsDragEnter;
                control.DragDrop += HandleExternalTargetsDragDrop;
            }
            ConfigureManagerDropTargets(control);
        }
    }

    private void UpdateQueueActionButtons()
    {
        bool tasksSection = _transferQueueMode && _activeSection != TransferQueueInitialSection.History;
        SetDraftControlsVisible(tasksSection);
        UpdateDraftActionButtons();
        Guid? taskId = _activeSection == TransferQueueInitialSection.History
            ? _historyDetailTaskId
                ?? (_historyList.SelectedItems.Count > 0 && _historyList.SelectedItems[0].Tag is Guid historyId ? historyId : null)
            : _queueList.SelectedItems.Count > 0 && _queueList.SelectedItems[0].Tag is Guid selectedIdValue
                ? selectedIdValue
                : null;
        TransferQueueTaskView? task = taskId is { } id && _queueTasks.TryGetValue(id, out TransferQueueTaskView? found)
            ? found
            : null;
        bool runningSection = _transferQueueMode && _activeSection == TransferQueueInitialSection.Running;
        SetVisibleIfChanged(_cancelButton, runningSection && _canCancel && _requestCancel is not null && GetRunningTask() is not null);
        SetVisibleIfChanged(_cancelTaskButton, runningSection && task is not null && _cancelTask is not null);
        if (_managerRoot is not null)
        {
            bool showTerminalDetails = runningSection && GetTerminalResult() is not null;
            bool showHistoryDetails = _activeSection == TransferQueueInitialSection.History && !_historyDetailTaskId.HasValue && task is not null;
            string caption = UiText.Get(showTerminalDetails ? "dialog.file_operation.show_history_details" : "dialog.file_operation.show_details");
            if (_historyDetailsButton.Text != caption) _historyDetailsButton.Text = caption;
            SetVisibleIfChanged(_historyDetailsButton, showTerminalDetails || showHistoryDetails);
        }
        bool stopped = _transferQueueMode && _activeSection == TransferQueueInitialSection.Running
            && task?.Status == TransferQueueTaskStatus.Stopped;
        SetVisibleIfChanged(_discardStoppedButton, stopped && _deleteRegisteredDrafts is not null);
        _retryTaskButton.Text = UiText.Get(stopped ? "dialog.file_operation.resume" : "dialog.file_operation.retry");
        SetVisibleIfChanged(_retryTaskButton, _transferQueueMode && (stopped || _activeSection == TransferQueueInitialSection.History)
            && task?.CanRetry == true && _retryTask is not null);
        SetEnabledIfChanged(_cancelTaskButton, task is not null
            && (task.Status is TransferQueueTaskStatus.Queued or TransferQueueTaskStatus.Running)
            && (task.Status != TransferQueueTaskStatus.Running || task.Phase != TransferQueueProgressPhase.Canceling)
            && _cancelTask is not null);
        SetEnabledIfChanged(_retryTaskButton, task is not null
            && task.CanRetry
            && (task.Status is TransferQueueTaskStatus.Stopped or TransferQueueTaskStatus.Failed or TransferQueueTaskStatus.Partial or TransferQueueTaskStatus.Canceled)
            && _retryTask is not null);
        TransferQueueTaskView? runningTask = _queueTasks.Values.FirstOrDefault(item => item.Status == TransferQueueTaskStatus.Running);
        SetEnabledIfChanged(_cancelButton, _canCancel
            && runningTask is not null
            && runningTask.Phase != TransferQueueProgressPhase.Canceling);
    }

    private void UpdateSelectedTaskDetails(bool fromUserQueueSelection = false)
    {
        if (_transferQueueMode && _activeSection == TransferQueueInitialSection.History)
        {
            bool showHistoryDetails = _historyDetailTaskId.HasValue;
            SetVisibleIfChanged(_historyFilterLabel, !showHistoryDetails);
            SetVisibleIfChanged(_historyFilterCombo, !showHistoryDetails);
            SetVisibleIfChanged(_historyList, !showHistoryDetails);
            SetVisibleIfChanged(_historyDetailPanel, showHistoryDetails);
            SetVisibleIfChanged(_queueList, false);
            SetVisibleIfChanged(_registrationEditorHost, false);
            if (_registrationEditor is { Visible: true } historyEditor)
            {
                SetVisibleIfChanged(historyEditor, false);
            }
            SetTaskDetailsControlsVisible(false);
            SetVisibleIfChanged(_historySourcesList, showHistoryDetails);
            if (_historySourcesList.AllowDrop) _historySourcesList.AllowDrop = false;
            if (_historyDetailTaskId is { } historyDetailId
                && _queueTasks.TryGetValue(historyDetailId, out TransferQueueTaskView? historyTask)
                && IsHistoryTask(historyTask))
            {
                UpdateHistoryDetail(historyTask);
            }
            else if (showHistoryDetails)
            {
                _historyDetailTaskId = null;
                SetVisibleIfChanged(_historyFilterLabel, true);
                SetVisibleIfChanged(_historyFilterCombo, true);
                SetVisibleIfChanged(_historyList, true);
                SetVisibleIfChanged(_historyDetailPanel, false);
            }
            UpdateQueueActionButtons();
            return;
        }

        SetVisibleIfChanged(_historyFilterLabel, false);
        SetVisibleIfChanged(_historyFilterCombo, false);
        SetVisibleIfChanged(_historyList, false);
        SetVisibleIfChanged(_historyDetailPanel, false);
        SetVisibleIfChanged(_queueList, !_transferQueueMode || _activeSection != TransferQueueInitialSection.History);
        if (_transferQueueMode && _activeSection == TransferQueueInitialSection.Registered)
        {
            TransferQueueTaskView[] selectedTasks = SelectedRegisteredDrafts();
            if (_registrationEditor is { IsDisposed: false } activeEditor
                && activeEditor.HasActiveInputSession)
            {
                TransferRegistrationInputSession session = activeEditor.RegistrationSession!;
                if (session.TaskId is null)
                {
                    if (!fromUserQueueSelection)
                    {
                        SetTaskDetailsControlsVisible(false);
                        SetVisibleIfChanged(_registrationEditorHost, true);
                        SetVisibleIfChanged(_registrationEditorPlaceholder, false);
                        SetVisibleIfChanged(activeEditor, true);
                        UpdateHistorySourcePaths(null, Array.Empty<string>());
                        UpdateDraftActionButtons();
                        UpdateQueueActionButtons();
                        return;
                    }
                    activeEditor.ClearBinding(returnFocus: false, discardCurrentBuffer: true);
                }
                else
                {
                    Guid boundTaskId = session.TaskId.Value;
                    TransferQueueTaskView? boundDraftInQueue = _latestTasks.FirstOrDefault(task =>
                        task.Id == boundTaskId && task.Status == TransferQueueTaskStatus.Registered);
                    if (selectedTasks.Length == 1
                        && selectedTasks[0].Id == boundTaskId
                        && boundDraftInQueue is not null)
                    {
                        activeEditor.RefreshSessionState(boundDraftInQueue);
                        SetTaskDetailsControlsVisible(false);
                        SetVisibleIfChanged(_registrationEditorHost, true);
                        SetVisibleIfChanged(_registrationEditorPlaceholder, false);
                        SetVisibleIfChanged(activeEditor, true);
                        UpdateHistorySourcePaths(null, Array.Empty<string>());
                        UpdateDraftActionButtons();
                        UpdateQueueActionButtons();
                        return;
                    }

                    if (fromUserQueueSelection && boundDraftInQueue is not null)
                    {
                        bool previousSuppress = _suppressDefaultSelectionOnEmptyQueueSelection;
                        _suppressDefaultSelectionOnEmptyQueueSelection = true;
                        try
                        {
                            _ = activeEditor.TryCommitDestinationIfNeeded();
                        }
                        finally
                        {
                            _suppressDefaultSelectionOnEmptyQueueSelection = previousSuppress;
                        }
                    }
                    if (activeEditor.HasActiveInputSession && activeEditor.RegistrationSession?.TaskId == boundTaskId)
                    {
                        activeEditor.ClearBinding(returnFocus: false, discardCurrentBuffer: true);
                    }
                }
            }
            SetTaskDetailsControlsVisible(false);
            SetVisibleIfChanged(_registrationEditorHost, true);
            UpdateHistorySourcePaths(null, Array.Empty<string>());
            if (selectedTasks.Length > 1)
            {
                _registrationEditorPlaceholder.Text = UiText.Format("dialog.file_operation.multiple_registrations_selected", selectedTasks.Length);
                SetVisibleIfChanged(_registrationEditorPlaceholder, true);
                if (_registrationEditor is { Visible: true } multiEditor)
                {
                    SetVisibleIfChanged(multiEditor, false);
                }
            }
            else if (selectedTasks.Length == 1)
            {
                TransferQueueTaskView selectedDraft = selectedTasks[0];
                if (_registeredEditorSuppressedTaskId == selectedDraft.Id)
                {
                    _registrationEditorPlaceholder.Text = UiText.Get("dialog.file_operation.edit_selected_item_hint");
                    SetVisibleIfChanged(_registrationEditorPlaceholder, true);
                    if (_registrationEditor is { Visible: true } suppressedEditor)
                    {
                        SetVisibleIfChanged(suppressedEditor, false);
                    }
                    UpdateDraftActionButtons();
                    UpdateQueueActionButtons();
                    return;
                }
                if (_registrationEditor is { IsDisposed: false, Visible: true } editor && editor.IsBoundTo(selectedDraft.Id))
                {
                    SetVisibleIfChanged(_registrationEditorPlaceholder, false);
                    SetVisibleIfChanged(editor, true);
                }
                else if (_executeDraftCommand is not null && _selectTransferDestination is not null)
                {
                    EnsureRegistrationEditor(selectedDraft.Id);
                    TransferRegistrationEditorControl directEditor = _registrationEditor!;
                    TransferRegistrationInputSession? session = _tryGetDraftSession?.Invoke(
                        selectedDraft.Id,
                        TransferRegistrationReturnTarget.TransferQueueManager);
                    if (session is not null)
                    {
                        directEditor.BindSession(session, focusDestination: false);
                    }
                    else
                    {
                        directEditor.BindDraft(selectedDraft, focusDestination: false,
                            returnTarget: TransferRegistrationReturnTarget.TransferQueueManager);
                    }
                    SetVisibleIfChanged(directEditor, true);
                    directEditor.BringToFront();
                    SetVisibleIfChanged(_registrationEditorPlaceholder, false);
                }
                else
                {
                    _registrationEditorPlaceholder.Text = UiText.Get("dialog.file_operation.edit_selected_item_hint");
                    SetVisibleIfChanged(_registrationEditorPlaceholder, true);
                    if (_registrationEditor is { Visible: true } otherEditor)
                    {
                        SetVisibleIfChanged(otherEditor, false);
                    }
                }
            }
            else
            {
                _registrationEditorPlaceholder.Text = UiText.Get("dialog.file_operation.add_or_drop_targets_hint");
                SetVisibleIfChanged(_registrationEditorPlaceholder, true);
                if (_registrationEditor is { Visible: true } editor)
                {
                    SetVisibleIfChanged(editor, false);
                }
            }
            UpdateDraftActionButtons();
            UpdateQueueActionButtons();
            return;
        }

        SetVisibleIfChanged(_registrationEditorHost, false);
        if (_registrationEditor is { Visible: true } nonRegisteredEditor)
        {
            SetVisibleIfChanged(nonRegisteredEditor, false);
        }
        SetLabelTextIfChanged(_detailsLabel, UiText.Get(GetTerminalResult() is not null ? "dialog.file_operation.last_transfer_result" : "dialog.file_operation.selected_task_summary"));
        TransferQueueTaskView? task = GetRunningDetailsTask();
        SetTaskDetailsControlsVisible(task is not null);
        if (task is null)
        {
            SetTaskOverviewText(string.Empty, tooltip: string.Empty);
            SetExecutionLog(string.Empty, taskId: null, attempt: null);
            UpdateHistorySourcePaths(null, Array.Empty<string>());
            UpdateDraftActionButtons();
            return;
        }

        UpdateHistorySourcePaths(null, Array.Empty<string>());
        SetTaskOverviewText(BuildTaskOverview(task), BuildTaskOverviewToolTip(task));
        SetExecutionLog(task.ExecutionLog ?? string.Empty, task.Id, task.Attempt);
    }

    private void SetTaskDetailsControlsVisible(bool visible)
    {
        SetVisibleIfChanged(_detailsLabel, visible);
        SetVisibleIfChanged(_taskOverviewTextBox, visible);
        SetVisibleIfChanged(_logLabel, visible);
        SetVisibleIfChanged(_detailsTextBox, visible);
    }

    private void UpdateHistorySourcePaths(Guid? taskId, IReadOnlyList<string> paths)
    {
        if (_historySourceTaskId == taskId
            && _historySourcePaths.SequenceEqual(paths, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }
        _historySourceTaskId = taskId;
        _historySourcePaths = paths;
        _historySourcesList.VirtualListSize = paths.Count;
        _historySourcesList.Invalidate();
    }

    private void SetTaskOverviewText(string text, string tooltip)
    {
        if (!string.Equals(_taskOverviewTextBox.Text, text, StringComparison.Ordinal))
        {
            _taskOverviewTextBox.Text = text;
        }
        if (!string.Equals(_taskOverviewToolTip.GetToolTip(_taskOverviewTextBox), tooltip, StringComparison.Ordinal))
        {
            _taskOverviewToolTip.SetToolTip(_taskOverviewTextBox, tooltip);
        }
    }

    private void SetExecutionLog(string text, Guid? taskId, int? attempt)
    {
        bool sameIdentity = _detailsTaskId == taskId && _detailsTaskAttempt == attempt;
        if (sameIdentity && string.Equals(_detailsExecutionLog, text, StringComparison.Ordinal))
        {
            return;
        }

        if (sameIdentity && text.StartsWith(_detailsExecutionLog, StringComparison.Ordinal))
        {
            string appended = text[_detailsExecutionLog.Length..];
            if (appended.Length == 0)
            {
                return;
            }

            int previousFirstVisibleLine = GetFirstVisibleLine(_detailsTextBox);
            int previousSelectionStart = _detailsTextBox.SelectionStart;
            int previousSelectionLength = _detailsTextBox.SelectionLength;
            bool followTail = previousSelectionLength == 0 && IsTextBoxAtTail(_detailsTextBox, previousFirstVisibleLine);
            _detailsTextBox.AppendText(appended);
            if (followTail)
            {
                _detailsTextBox.SelectionStart = _detailsTextBox.TextLength;
                _detailsTextBox.SelectionLength = 0;
                _detailsTextBox.ScrollToCaret();
            }
            else
            {
                RestoreTextBoxSelectionAndScroll(
                    _detailsTextBox,
                    previousSelectionStart,
                    previousSelectionLength,
                    previousFirstVisibleLine);
            }
        }
        else
        {
            bool preservePosition = sameIdentity;
            int previousFirstVisibleLine = preservePosition ? GetFirstVisibleLine(_detailsTextBox) : 0;
            int previousSelectionStart = preservePosition ? _detailsTextBox.SelectionStart : 0;
            int previousSelectionLength = preservePosition ? _detailsTextBox.SelectionLength : 0;
            _detailsTextBox.Text = text;
            if (preservePosition)
            {
                RestoreTextBoxSelectionAndScroll(
                    _detailsTextBox,
                    previousSelectionStart,
                    previousSelectionLength,
                    previousFirstVisibleLine);
            }
            else
            {
                _detailsTextBox.SelectionStart = 0;
                _detailsTextBox.SelectionLength = 0;
                _detailsTextBox.ScrollToCaret();
            }
        }

        _detailsTaskId = taskId;
        _detailsTaskAttempt = attempt;
        _detailsExecutionLog = text;
    }

    private static int GetFirstVisibleLine(TextBox textBox)
        => textBox.IsHandleCreated
            ? SendMessage(textBox.Handle, EmGetFirstVisibleLine, IntPtr.Zero, IntPtr.Zero).ToInt32()
            : 0;

    private static bool IsTextBoxAtTail(TextBox textBox, int firstVisibleLine)
    {
        int lastLine = textBox.GetLineFromCharIndex(textBox.TextLength);
        int visibleLines = Math.Max(1, textBox.ClientSize.Height / Math.Max(1, textBox.Font.Height));
        return firstVisibleLine + visibleLines >= lastLine + 1;
    }

    private static void RestoreTextBoxSelectionAndScroll(
        TextBox textBox,
        int selectionStart,
        int selectionLength,
        int firstVisibleLine)
    {
        int start = Math.Clamp(selectionStart, 0, textBox.TextLength);
        int length = Math.Clamp(selectionLength, 0, textBox.TextLength - start);
        textBox.Select(start, length);
        if (textBox.IsHandleCreated)
        {
            int currentFirstVisibleLine = GetFirstVisibleLine(textBox);
            int lineCount = Math.Max(1, textBox.GetLineFromCharIndex(textBox.TextLength) + 1);
            int targetFirstVisibleLine = Math.Clamp(firstVisibleLine, 0, lineCount - 1);
            int delta = targetFirstVisibleLine - currentFirstVisibleLine;
            if (delta != 0)
            {
                SendMessage(textBox.Handle, EmLineScroll, IntPtr.Zero, (IntPtr)delta);
            }
        }
    }

    private void UpdateHistoryDetail(TransferQueueTaskView task)
    {
        SetTextBoxTextIfChanged(_historySummaryTextBox, BuildHistorySummary(task));
        SetTextBoxTextIfChanged(_historyLogTextBox, BuildHistoryLog(task));
        UpdateHistorySourcePaths(task.Id, task.SourcePaths ?? Array.Empty<string>());
    }

    private static string BuildHistorySummary(TransferQueueTaskView task)
    {
        DateTimeOffset completedAt = GetHistoryTimestamp(task);
        string completed = completedAt == DateTimeOffset.MinValue
            ? UiText.Get("dialog.file_operation.date_unknown")
            : completedAt.ToLocalTime().ToString(System.Globalization.CultureInfo.CurrentCulture);
        string registered = task.RegisteredAt?.ToLocalTime().ToString(System.Globalization.CultureInfo.CurrentCulture) ?? UiText.Get("dialog.file_operation.unknown");
        string bytes = task.TaskBytes is { } actualBytes && task.TaskTotalBytes is { } totalBytes
            ? $"{FormatBytes(actualBytes)} / {FormatBytes(totalBytes)}"
            : UiText.Get("dialog.file_operation.not_measured");
        return string.Join(Environment.NewLine,
        [
            UiText.Format("dialog.file_operation.history_operation", TranslateOperationName(task.OperationName)),
            UiText.Format("dialog.file_operation.history_result", HistoryStatusText(task.Status)),
            UiText.Format("dialog.file_operation.history_registered", registered),
            UiText.Format("dialog.file_operation.history_completed", completed),
            UiText.Format("dialog.file_operation.history_source", task.SourceSummary),
            UiText.Format("dialog.file_operation.history_destination", task.DestinationDirectory),
            UiText.Format("dialog.file_operation.history_success_count", FormatSuccessfulItems(task.SuccessfulItems, task.Status, task.ProcessedItems, task.TotalItems)),
            UiText.Format("dialog.file_operation.history_processed_count", Math.Clamp(task.ProcessedItems, 0, Math.Max(0, task.TotalItems)), Math.Max(0, task.TotalItems)),
            UiText.Format("dialog.file_operation.history_transferred", bytes),
            UiText.Format("dialog.file_operation.history_retry_count", Math.Max(0, task.Attempt - 1)),
            UiText.Format("dialog.file_operation.history_result_details", task.ResultMessage ?? UiText.Get("dialog.file_operation.none"))
        ]);
    }

    private static string FormatSuccessfulItems(int? successfulItems, TransferQueueTaskStatus status, int processedItems, int totalItems)
    {
        int total = Math.Max(0, totalItems);
        if (successfulItems is { } successful)
        {
            return $"{Math.Clamp(successful, 0, total)}/{total}";
        }
        return status == TransferQueueTaskStatus.Succeeded
            ? $"{Math.Clamp(processedItems, 0, total)}/{total}"
            : UiText.Format("dialog.file_operation.unknown_success_count", total);
    }

    private static string BuildHistoryLog(TransferQueueTaskView task)
    {
        TransferQueueAttemptView[] attempts = task.Attempts?.ToArray() ?? Array.Empty<TransferQueueAttemptView>();
        if (attempts.Length == 0)
        {
            return string.IsNullOrWhiteSpace(task.ExecutionLog) ? UiText.Get("dialog.file_operation.no_log") : task.ExecutionLog.TrimEnd();
        }

        return string.Join(Environment.NewLine + Environment.NewLine, attempts.Select(attempt =>
        {
            string started = attempt.StartedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff") ?? UiText.Get("dialog.file_operation.not_started");
            string completed = attempt.CompletedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff");
            string log = string.IsNullOrWhiteSpace(attempt.ExecutionLog) ? UiText.Get("dialog.file_operation.no_log") : attempt.ExecutionLog.TrimEnd();
            return UiText.Format("dialog.file_operation.history_attempt_log", attempt.Attempt, HistoryStatusText(attempt.Status), started, completed, log);
        }));
    }

    private void OpenSelectedHistoryDetails()
    {
        if (_activeSection == TransferQueueInitialSection.Running && GetTerminalResult() is { } terminal)
        {
            _sectionExplicitlyPinned = true;
            _activeSection = TransferQueueInitialSection.History;
            _suppressSectionSelectionChanged = true;
            try
            {
                _sectionTabs.SelectedIndex = 1;
            }
            finally
            {
                _suppressSectionSelectionChanged = false;
            }
            ShowHistoryDetails(terminal.Id);
            return;
        }

        if (!_transferQueueMode || _activeSection != TransferQueueInitialSection.History
            || GetSelectedTaskId() is not { } taskId
            || !_queueTasks.TryGetValue(taskId, out TransferQueueTaskView? task)
            || !IsHistoryTask(task))
        {
            return;
        }

        ShowHistoryDetails(taskId);
    }

    private void ShowHistoryDetails(Guid taskId)
    {
        _historyDetailTaskId = taskId;
        UpdateSelectedTaskDetails();
        UpdateQueueActionButtons();
        UpdateQueueSummary(_latestTasks);
        UpdateSectionHint(_latestTasks, runningCancelAccepted: false);
        UpdateResponsiveManagerLayout();
        _historyBackButton.Focus();
    }

    internal bool TryOpenHistoryDetails(Guid taskId)
    {
        if (_activeSection != TransferQueueInitialSection.History
            || !_queueTasks.TryGetValue(taskId, out var task) || !IsHistoryTask(task))
        {
            return false;
        }
        ShowHistoryDetails(taskId);
        return true;
    }

    private void ReturnToHistoryList()
    {
        _historyDetailTaskId = null;
        Guid? top = RenderHistoryRows(_latestTasks, preserveSelection: true, selectFirst: false);
        SetVisibleIfChanged(_historyDetailPanel, false);
        bool showHistoryList = _transferQueueMode && _activeSection == TransferQueueInitialSection.History;
        SetVisibleIfChanged(_historyList, showHistoryList);
        SetVisibleIfChanged(_historyFilterLabel, showHistoryList);
        SetVisibleIfChanged(_historyFilterCombo, showHistoryList);
        UpdateQueueActionButtons();
        UpdateQueueSummary(_latestTasks);
        UpdateSectionHint(_latestTasks, runningCancelAccepted: false);
        UpdateResponsiveManagerLayout();
        if (showHistoryList)
        {
            RestoreHistoryTopItem(top);
            _historyList.Focus();
        }
    }

    private void HandleEscape()
    {
        if (_transferQueueMode
            && _activeSection == TransferQueueInitialSection.Registered
            && _registrationEditor is { Visible: true } editor
            && editor.HasActiveInputSession
            && (editor.ContainsFocus || editor.RegistrationSession?.TaskId is null)
            && editor.HandleEscapeKey())
        {
            return;
        }
        if (_transferQueueMode && _activeSection == TransferQueueInitialSection.History && _historyDetailTaskId.HasValue)
        {
            ReturnToHistoryList();
            return;
        }
        if (_transferQueueMode)
        {
            if (_activeSection == TransferQueueInitialSection.Running)
            {
                if (ResolveEscapeRunningTask() is { } task
                    && RequestEscapeAbortForTask(task.Id, task.Attempt))
                {
                    return;
                }

                // Keep the Manager available when the Running section has an ambiguous
                // target, an already-canceling task, or an unresolved stop decision.
                // Never silently background the Manager while a stop choice is pending.
                if (_latestTasks.Any(task => task.Status == TransferQueueTaskStatus.Running
                    || task.Status == TransferQueueTaskStatus.Stopped
                        && task.StopReason == TransferQueueStopReason.AwaitingDecision))
                {
                    return;
                }
            }
            SendToBackground();
            _returnFocusToBrowser?.Invoke();
            return;
        }
        RequestCancel();
    }

    internal bool RequestEscapeAbortForTask(Guid taskId, int attempt)
    {
        if (!_transferQueueMode
            || _activeSection != TransferQueueInitialSection.Running
            || _requestEscapeAbort is null)
        {
            return false;
        }

        if (_pendingEscapeAbortConfirmation is { } pending)
        {
            return pending.Id == taskId && pending.Attempt == attempt;
        }

        TransferQueueTaskView? task = ReadCurrentTask(taskId, attempt);
        if (task is { Status: TransferQueueTaskStatus.Stopped, StopReason: TransferQueueStopReason.AwaitingDecision })
        {
            _pendingEscapeAbortConfirmation = (task.Id, task.Attempt);
            ResolvePendingEscapeAbortConfirmation();
            return true;
        }
        if (task?.Status != TransferQueueTaskStatus.Running)
        {
            return false;
        }
        if (task.Phase == TransferQueueProgressPhase.Canceling)
        {
            return true;
        }

        _pendingEscapeAbortConfirmation = (task.Id, task.Attempt);
        (_requestStopForEscape ?? _cancelTask)?.Invoke(task.Id, task.Attempt);
        TransferQueueTaskView? afterStopRequest = ReadCurrentTask(task.Id, task.Attempt);
        if (afterStopRequest?.Status == TransferQueueTaskStatus.Running
            && afterStopRequest.Phase != TransferQueueProgressPhase.Canceling)
        {
            _pendingEscapeAbortConfirmation = null;
            _hintLabel.Text = UiText.Get("dialog.file_operation.stop_request_not_accepted");
            return false;
        }
        if (afterStopRequest is { Status: TransferQueueTaskStatus.Stopped }
            && afterStopRequest.StopReason != TransferQueueStopReason.AwaitingDecision)
        {
            _pendingEscapeAbortConfirmation = null;
            _hintLabel.Text = UiText.Get("dialog.file_operation.stop_confirmation_state_changed");
            return false;
        }
        ResolvePendingEscapeAbortConfirmation();
        return true;
    }

    private TransferQueueTaskView? ResolveEscapeRunningTask()
    {
        IReadOnlyList<TransferQueueTaskView> currentTasks = _readTransferQueue?.Invoke() ?? _latestTasks;
        Guid? selectedId = GetSelectedTaskId();
        if (selectedId is { } id)
        {
            TransferQueueTaskView? selectedTask = currentTasks.FirstOrDefault(task => task.Id == id
                && (task.Status == TransferQueueTaskStatus.Running
                    && task.Phase != TransferQueueProgressPhase.Canceling
                    || task.Status == TransferQueueTaskStatus.Stopped
                        && task.StopReason == TransferQueueStopReason.AwaitingDecision));
            if (selectedTask is not null)
            {
                return selectedTask;
            }
        }

        TransferQueueTaskView[] running = currentTasks
            .Where(task => task.Status == TransferQueueTaskStatus.Running
                && task.Phase != TransferQueueProgressPhase.Canceling)
            .ToArray();
        if (running.Length == 1)
        {
            return running[0];
        }
        if (running.Length > 0)
        {
            return null;
        }

        TransferQueueTaskView[] awaitingDecision = currentTasks
            .Where(task => task.Status == TransferQueueTaskStatus.Stopped
                && task.StopReason == TransferQueueStopReason.AwaitingDecision)
            .ToArray();
        return awaitingDecision.Length == 1 ? awaitingDecision[0] : null;
    }

    private Guid? GetSelectedTaskId()
    {
        if (_activeSection == TransferQueueInitialSection.History)
        {
            return _historyDetailTaskId
                ?? (_historyList.SelectedItems.Count > 0 && _historyList.SelectedItems[0].Tag is Guid historyId ? historyId : null);
        }
        return _queueList.SelectedItems.Count > 0 && _queueList.SelectedItems[0].Tag is Guid queueId ? queueId : null;
    }

    private TransferQueueTaskView? GetSelectedTask()
        => GetSelectedTaskId() is { } id && _queueTasks.TryGetValue(id, out TransferQueueTaskView? task)
            ? task
            : null;

    private bool IsVisibleInHistoryFilter(TransferQueueTaskView task)
    {
        if (!IsHistoryTask(task))
        {
            return false;
        }
        return _historyFilter switch
        {
            TransferHistoryFilter.Succeeded => task.Status == TransferQueueTaskStatus.Succeeded,
            TransferHistoryFilter.CanceledOrFailed => task.Status is TransferQueueTaskStatus.Canceled
                or TransferQueueTaskStatus.Partial or TransferQueueTaskStatus.Failed,
            _ => true
        };
    }

    private static bool IsHistoryTask(TransferQueueTaskView task)
        => task.Status is not (TransferQueueTaskStatus.Registered or TransferQueueTaskStatus.Queued or TransferQueueTaskStatus.Running or TransferQueueTaskStatus.Stopped);

    private static DateTimeOffset GetHistoryTimestamp(TransferQueueTaskView task)
        => task.Attempts?.LastOrDefault()?.CompletedAt ?? task.RegisteredAt ?? DateTimeOffset.MinValue;

    private static string HistoryOperationText(string operation)
    {
        if (operation.EndsWith("元に戻す", StringComparison.Ordinal)) return UiText.Get("dialog.file_operation.undo");
        if (operation.EndsWith("やり直す", StringComparison.Ordinal)
            || operation.EndsWith("やり直し", StringComparison.Ordinal)) return UiText.Get("dialog.file_operation.redo");
        return TranslateOperationName(operation);
    }

    private static string TranslateOperationName(string operation) => operation switch
    {
        "コピー" or "Copy" => UiText.Get("dialog.file_operation.copy"),
        "移動" or "Move" => UiText.Get("dialog.file_operation.move"),
        "削除" or "Delete" => UiText.Get("dialog.file_operation.delete"),
        "復元" or "Restore" => UiText.Get("dialog.file_operation.restore"),
        "元に戻す" or "Undo" => UiText.Get("dialog.file_operation.undo"),
        "やり直す" or "やり直し" or "Redo" => UiText.Get("dialog.file_operation.redo"),
        "Undo（コピー）" or "Undo (Copy)" => UiText.Format("dialog.file_operation.undo_operation", UiText.Get("dialog.file_operation.copy")),
        "Undo（移動）" or "Undo (Move)" => UiText.Format("dialog.file_operation.undo_operation", UiText.Get("dialog.file_operation.move")),
        "Redo（コピー）" or "Redo (Copy)" => UiText.Format("dialog.file_operation.redo_operation", UiText.Get("dialog.file_operation.copy")),
        "Redo（移動）" or "Redo (Move)" => UiText.Format("dialog.file_operation.redo_operation", UiText.Get("dialog.file_operation.move")),
        "貼り付け（コピー）" or "貼り付け(コピー)" or "Paste (Copy)" => UiText.Format("dialog.file_operation.paste_operation", UiText.Get("dialog.file_operation.copy")),
        "貼り付け（移動）" or "貼り付け(移動)" or "Paste (Move)" => UiText.Format("dialog.file_operation.paste_operation", UiText.Get("dialog.file_operation.move")),
        _ => operation
    };

    private static string HistoryStatusText(TransferQueueTaskStatus status) => status switch
    {
        TransferQueueTaskStatus.Succeeded => UiText.Get("dialog.file_operation.state_succeeded"),
        TransferQueueTaskStatus.Partial => UiText.Get("dialog.file_operation.state_partial_success"),
        TransferQueueTaskStatus.Failed => UiText.Get("dialog.file_operation.state_failed"),
        TransferQueueTaskStatus.Canceled => UiText.Get("dialog.file_operation.state_canceled"),
        TransferQueueTaskStatus.Skipped => UiText.Get("dialog.file_operation.state_skipped"),
        _ => status.ToString()
    };

    private static string BuildTaskOverview(TransferQueueTaskView task)
    {
        static string FormatTime(DateTimeOffset? value) => value.HasValue ? value.Value.ToLocalTime().ToString(System.Globalization.CultureInfo.CurrentCulture) : UiText.Get("dialog.file_operation.not_started");
        static string StatusText(TransferQueueTaskStatus status) => status switch
        {
            TransferQueueTaskStatus.Succeeded => UiText.Get("dialog.file_operation.state_succeeded"),
            TransferQueueTaskStatus.Partial => UiText.Get("dialog.file_operation.state_partial_success"),
            TransferQueueTaskStatus.Failed => UiText.Get("dialog.file_operation.state_failed"),
            TransferQueueTaskStatus.Canceled => UiText.Get("dialog.file_operation.state_canceled"),
            TransferQueueTaskStatus.Skipped => UiText.Get("dialog.file_operation.state_skipped"),
            TransferQueueTaskStatus.Running => UiText.Get("dialog.file_operation.state_running"),
            TransferQueueTaskStatus.Stopped => UiText.Get("dialog.file_operation.state_stopped"),
            TransferQueueTaskStatus.Queued => UiText.Get("dialog.file_operation.state_queued"),
            _ => UiText.Get("dialog.file_operation.state_not_run")
        };

        string source = task.SourcePaths is { Count: 1 } paths
            ? paths[0]
            : string.IsNullOrWhiteSpace(task.SourceSummary)
                ? UiText.Format("dialog.file_operation.item_count", task.SourcePaths?.Count ?? task.TotalItems)
                : task.SourceSummary;
        var lines = new List<string>
        {
            UiText.Format("dialog.file_operation.task_overview_header", TranslateOperationName(task.OperationName), StatusText(task.Status), task.Attempt),
            UiText.Format("dialog.file_operation.task_registered_started", FormatTime(task.RegisteredAt), FormatTime(task.CurrentAttemptStartedAt)),
            UiText.Format("dialog.file_operation.task_source", source),
            UiText.Format("dialog.file_operation.task_destination", task.DestinationDirectory)
        };
        if (!string.IsNullOrWhiteSpace(task.ResultMessage))
        {
            lines.Add(UiText.Format("dialog.file_operation.task_result", task.ResultMessage));
        }
        if (IsHistoryTask(task))
        {
            string bytes = task.TaskBytes is { } completed ? FormatBytes(completed) : UiText.Get("dialog.file_operation.not_measured");
            lines.Add(UiText.Format("dialog.file_operation.task_success_bytes", FormatSuccessfulItems(task.SuccessfulItems, task.Status, task.ProcessedItems, task.TotalItems), bytes));
        }
        return string.Join(Environment.NewLine, lines);
    }

    private static string BuildTaskOverviewToolTip(TransferQueueTaskView task)
    {
        string sources = task.SourcePaths is { Count: > 0 } paths
            ? string.Join(Environment.NewLine, paths)
            : task.SourceSummary;
        return UiText.Format("dialog.file_operation.task_overview_tooltip", sources, task.DestinationDirectory);
    }

    private void UpdateQueueSummary(IReadOnlyList<TransferQueueTaskView> tasks)
    {
        string? previousLayoutKey = _transferQueueMode ? BuildManagerLayoutKey() : null;
        UpdateQueueSummaryCore(tasks);
        if (_transferQueueMode && !IsDisposed
            && !string.Equals(previousLayoutKey, BuildManagerLayoutKey(), StringComparison.Ordinal))
        {
            UpdateResponsiveManagerLayout();
        }
    }

    private TransferQueueTaskView? GetRunningTask() =>
        _latestTasks.FirstOrDefault(task => task.Status == TransferQueueTaskStatus.Running);

    private TransferQueueTaskView? GetTerminalResult()
    {
        if (_latestTasks.Any(task => task.Status is TransferQueueTaskStatus.Running or TransferQueueTaskStatus.Queued))
        {
            return null;
        }

        return (_lastRunningIdentity is { } identity
                ? _latestTasks.FirstOrDefault(task => task.Id == identity.Id && task.Attempt == identity.Attempt && IsHistoryTask(task))
                : null)
            ?? _latestTasks.Where(IsHistoryTask).MaxBy(GetHistoryTimestamp);
    }

    private TransferQueueTaskView? GetRunningDetailsTask() =>
        (_queueList.SelectedItems.Count > 0 && _queueList.SelectedItems[0].Tag is Guid id
            && _queueTasks.TryGetValue(id, out var selected)
            && selected.Status is TransferQueueTaskStatus.Queued or TransferQueueTaskStatus.Running or TransferQueueTaskStatus.Stopped
                ? selected : null)
        ?? GetRunningTask()
        ?? _latestTasks.FirstOrDefault(task => task.Status == TransferQueueTaskStatus.Queued)
        ?? _latestTasks.FirstOrDefault(task => task.Status == TransferQueueTaskStatus.Stopped)
        ?? GetTerminalResult();

    private static bool HasCurrentFileProgress(TransferQueueTaskView? task) =>
        task is not null && !string.IsNullOrWhiteSpace(task.CurrentPath)
        && (task.Phase == TransferQueueProgressPhase.Copying || task.CurrentFileBytes.HasValue || task.CurrentFilePercent.HasValue);

    private void UpdateQueueSummaryCore(IReadOnlyList<TransferQueueTaskView> tasks)
    {
        bool runningSection = _activeSection == TransferQueueInitialSection.Running;
        SetVisibleIfChanged(_operationLabel, runningSection);
        if (!runningSection)
        {
            HideProgressBars();
            if (_activeSection == TransferQueueInitialSection.History)
            {
                int count = tasks.Count(IsHistoryTask);
                int filtered = tasks.Count(IsVisibleInHistoryFilter);
                if (_historyCountLabel is { } countLabel)
                SetLabelTextIfChanged(countLabel, filtered == count
                    ? UiText.Format("dialog.file_operation.history_count", count)
                    : UiText.Format("dialog.file_operation.history_filtered_count", filtered, count));
                if (_historyDetailTaskId is { } detailId && _queueTasks.TryGetValue(detailId, out var detail))
                    SetLabelTextIfChanged(_historyDetailHeading, UiText.Format(
                        "dialog.file_operation.history_detail_heading",
                        TranslateOperationName(detail.OperationName),
                        HistoryStatusText(detail.Status)));
            }
            return;
        }

        TransferQueueTaskView? running = GetRunningTask();
        if (running is null)
        {
            int queued = tasks.Count(task => task.Status == TransferQueueTaskStatus.Queued);
            int stopped = tasks.Count(task => task.Status == TransferQueueTaskStatus.Stopped);
            TransferQueueTaskView? terminal = queued == 0 && stopped == 0 ? GetTerminalResult() : null;
            SetLabelTextIfChanged(_operationLabel, queued > 0
                ? UiText.Format("dialog.file_operation.queued_count", queued)
                : stopped > 0
                    ? UiText.Format("dialog.file_operation.stopped_count", stopped)
                    : terminal is null
                        ? UiText.Get("dialog.file_operation.no_active_tasks")
                        : UiText.Format(
                            "dialog.file_operation.no_active_tasks_terminal",
                            TranslateOperationName(terminal.OperationName),
                            HistoryStatusText(terminal.Status)));
            int? completedProgress = terminal?.Status == TransferQueueTaskStatus.Succeeded ? 1000
                : MapProgressToThousandths(terminal?.TaskBytes, terminal?.TaskTotalBytes, holdAt999: true);
            SetProgressBar(_progressBar, completedProgress, active: completedProgress.HasValue);
            SetVisibleIfChanged(_currentFileProgressLabel, false);
            SetProgressBar(_currentFileProgressBar, null, active: false);
            return;
        }

        int? overall = MapProgressToThousandths(running.TaskBytes, running.TaskTotalBytes, holdAt999: true);
        string separate = GetRunningDetailsTask()?.Id == running.Id ? string.Empty : UiText.Get("dialog.file_operation.running_task_prefix");
        string percent = overall is { } progress ? $"  {progress / 10.0:0.#}%" : string.Empty;
        SetLabelTextIfChanged(_operationLabel, separate + BuildRunningSummary(running) + percent);
        SetProgressBar(_progressBar, overall, active: true);
        bool showFile = HasCurrentFileProgress(running);
        SetVisibleIfChanged(_currentFileProgressLabel, showFile);
        if (showFile)
        {
            string path = running.CurrentPath!;
            string name = Path.GetFileName(path);
            string detail = running.CurrentFileBytes is { } bytes && running.CurrentFileTotalBytes is { } total
                ? $"{FormatBytes(bytes)} / {FormatBytes(total)}"
                : running.CurrentFilePercent is { } filePercent ? UiText.Format("dialog.file_operation.robocopy_file_percent", filePercent) : UiText.Get("dialog.file_operation.progress_unavailable");
            SetLabelTextIfChanged(_currentFileProgressLabel, UiText.Format("dialog.file_operation.current_target_progress", name.Length > 0 ? name : path, detail));
        }
        int? fileProgress = MapProgressToThousandths(running.CurrentFileBytes, running.CurrentFileTotalBytes, holdAt999: true)
            ?? (running.CurrentFilePercent is { } measured ? MapPercentToThousandths(measured, holdAt999: true) : null);
        SetProgressBar(_currentFileProgressBar, fileProgress, active: showFile);
    }

    internal static int? MapProgressToThousandths(long? completed, long? total, bool holdAt999)
    {
        if (completed is null || total is null || completed.Value < 0 || total.Value < 0)
        {
            return null;
        }

        int mapped = total.Value == 0
            ? 1000
            : (int)Math.Clamp(decimal.Floor((decimal)Math.Min(completed.Value, total.Value) * 1000m / total.Value), 0m, 1000m);
        return holdAt999 && mapped >= 1000 ? 999 : mapped;
    }

    internal static int? MapTaskProgressToThousandths(
        long? completedBytes,
        long? totalBytes,
        int processedItems,
        int totalItems,
        bool holdAt999)
    {
        if (completedBytes is not null && totalBytes is not null)
        {
            return MapProgressToThousandths(completedBytes, totalBytes, holdAt999);
        }
        return null;
    }

    private static int MapPercentToThousandths(int percent, bool holdAt999)
    {
        int mapped = Math.Clamp(percent, 0, 100) * 10;
        return holdAt999 && mapped >= 1000 ? 999 : mapped;
    }

    private void SetProgressBar(ProgressBar bar, int? progress, bool active)
    {
        SetVisibleIfChanged(bar, active);
        if (!active)
        {
            if (bar.MarqueeAnimationSpeed != 0) bar.MarqueeAnimationSpeed = 0;
            if (bar.Style != ProgressBarStyle.Continuous) bar.Style = ProgressBarStyle.Continuous;
            if (bar.Value != 0) bar.Value = 0;
            return;
        }

        if (progress is null)
        {
            if (bar.Style != ProgressBarStyle.Marquee) bar.Style = ProgressBarStyle.Marquee;
            if (bar.MarqueeAnimationSpeed != 30) bar.MarqueeAnimationSpeed = 30;
            if (bar.Value != 0) bar.Value = 0;
            return;
        }

        if (bar.Style != ProgressBarStyle.Continuous) bar.Style = ProgressBarStyle.Continuous;
        if (bar.MarqueeAnimationSpeed != 0) bar.MarqueeAnimationSpeed = 0;
        int value = Math.Clamp(progress.Value, 0, 1000);
        if (bar.Value != value) bar.Value = value;
    }

    private void HideProgressBars()
    {
        SetVisibleIfChanged(_currentFileProgressLabel, false);
        SetProgressBar(_progressBar, null, active: false);
        SetProgressBar(_currentFileProgressBar, null, active: false);
    }

    private void SetVisibleIfChanged(Control control, bool visible)
    {
        bool parentIsHidden = control.Parent is { Visible: false };
        if (parentIsHidden || control.Visible != visible)
        {
            control.Visible = visible;
        }
    }

    private static void SetEnabledIfChanged(Control control, bool enabled)
    {
        if (control.Enabled != enabled) control.Enabled = enabled;
    }

    private static void SetLabelTextIfChanged(Label label, string text)
    {
        if (!string.Equals(label.Text, text, StringComparison.Ordinal)) label.Text = text;
    }

    private static void SetTextBoxTextIfChanged(TextBox textBox, string text)
    {
        if (!string.Equals(textBox.Text, text, StringComparison.Ordinal)) textBox.Text = text;
    }

    private static void SetListViewCellText(ListViewItem row, int subItemIndex, string text)
    {
        if (subItemIndex < 0 || subItemIndex >= row.SubItems.Count)
        {
            return;
        }
        if (!string.Equals(row.SubItems[subItemIndex].Text, text, StringComparison.Ordinal))
        {
            row.SubItems[subItemIndex].Text = text;
        }
    }

    private static string FormatTaskStatus(TransferQueueTaskView task)
    {
        string state = task.Status switch
        {
            TransferQueueTaskStatus.Registered => task.DraftStage switch
            {
                TransferQueueDraftStage.Editing => UiText.Get("dialog.file_operation.state_editing"),
                TransferQueueDraftStage.Held => UiText.Get("dialog.file_operation.state_held"),
                _ => UiText.Get("dialog.file_operation.state_not_run")
            },
            TransferQueueTaskStatus.Queued => UiText.Get("dialog.file_operation.state_queued"),
            TransferQueueTaskStatus.Running => UiText.Get("dialog.file_operation.state_running"),
            TransferQueueTaskStatus.Stopped => UiText.Get("dialog.file_operation.state_stopped"),
            TransferQueueTaskStatus.Succeeded => UiText.Get("dialog.file_operation.state_completed"),
            TransferQueueTaskStatus.Partial => UiText.Get("dialog.file_operation.state_partial"),
            TransferQueueTaskStatus.Failed => UiText.Get("dialog.file_operation.state_failed"),
            TransferQueueTaskStatus.Canceled => UiText.Get("dialog.file_operation.state_canceled"),
            TransferQueueTaskStatus.Skipped => UiText.Get("dialog.file_operation.state_skipped"),
            _ => task.Status.ToString()
        };
        string progress = task.TotalItems > 0 ? UiText.Format("dialog.file_operation.item_count_progress", task.ProcessedItems, task.TotalItems) : string.Empty;
        string bytes = task.TaskBytes is { } transferred && task.TaskTotalBytes is { } total
            ? $"{FormatBytes(transferred)}/{FormatBytes(total)}"
            : string.Empty;
        string fileProgress = task.CurrentFileBytes is { } fileBytes && task.CurrentFileTotalBytes is { } fileTotal
            ? UiText.Format("dialog.file_operation.file_bytes_progress", FormatBytes(fileBytes), FormatBytes(fileTotal))
            : task.CurrentFilePercent is { } percent ? UiText.Format("dialog.file_operation.file_percent_progress", percent) : string.Empty;
        string attempt = task.Attempt > 1 ? UiText.Format("dialog.file_operation.retry_count_suffix", task.Attempt - 1) : string.Empty;
        return string.Join(" ", new[] { state, progress, bytes, fileProgress }.Where(value => !string.IsNullOrWhiteSpace(value))) + attempt;
    }

    private static string BuildRunningSummary(TransferQueueTaskView task)
    {
        string items = task.TotalItems > 0
            ? UiText.Format("dialog.file_operation.item_count_progress", Math.Clamp(task.ProcessedItems, 0, task.TotalItems), task.TotalItems)
            : UiText.Get("dialog.file_operation.item_count_unknown");
        string taskBytes = task.TaskBytes is { } transferred && task.TaskTotalBytes is { } total
            ? UiText.Format("dialog.file_operation.total_bytes_progress", FormatBytes(transferred), FormatBytes(total))
            : UiText.Get("dialog.file_operation.total_bytes_unknown");
        string phase = task.Phase switch
        {
            TransferQueueProgressPhase.Preparing => UiText.Get("dialog.file_operation.phase_preparing"),
            TransferQueueProgressPhase.Copying => UiText.Get("dialog.file_operation.phase_transferring"),
            TransferQueueProgressPhase.Verifying => UiText.Get("dialog.file_operation.phase_verifying"),
            TransferQueueProgressPhase.Finalizing => UiText.Get("dialog.file_operation.phase_finalizing"),
            TransferQueueProgressPhase.FinalizingMove => UiText.Get("dialog.file_operation.phase_finalizing_move"),
            TransferQueueProgressPhase.Canceling => UiText.Get("dialog.file_operation.phase_canceling"),
            _ => UiText.Get("dialog.file_operation.phase_processing")
        };
        return string.Join("  ", new[] { $"{TranslateOperationName(task.OperationName)} {phase}", items, taskBytes }
            .Where(value => !string.IsNullOrWhiteSpace(value)));
    }

    private static string FormatBytes(long value)
    {
        double amount = Math.Max(0, value);
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        int unit = 0;
        while (amount >= 1024 && unit < units.Length - 1)
        {
            amount /= 1024;
            unit++;
        }
        return unit == 0 ? $"{amount:0} {units[unit]}" : $"{amount:0.0} {units[unit]}";
    }

    private static string GetOperationText(FileOperationItemProgressKind kind)
    {
        return kind switch
        {
            FileOperationItemProgressKind.Copy => UiText.Get("dialog.file_operation.copy"),
            FileOperationItemProgressKind.Move => UiText.Get("dialog.file_operation.move"),
            FileOperationItemProgressKind.Delete => UiText.Get("dialog.file_operation.delete"),
            FileOperationItemProgressKind.Restore => UiText.Get("dialog.file_operation.restore"),
            _ => UiText.Get("dialog.file_operation.process")
        };
    }
}
