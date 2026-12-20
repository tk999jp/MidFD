using System.Drawing;
using System.Windows.Forms;
using MidFD.Commands;
using MidFD.Helpers;
using MidFD.Runtime;
using MidFD.Services;

namespace MidFD.Dialogs;

internal sealed class TransferRegistrationEditorControl : UserControl
{
    private Guid _draftId;
    private TransferRegistrationInputSession? _registrationSession;
    private readonly List<TransferQueueDraftTarget> _inputTargets = new();
    private readonly Action<string, TransferQueueDraftCommandContext> _executeDraftCommand;
    private readonly Func<IWin32Window, string, string?> _selectDestination;
    private readonly Action _returnFocusToBrowser;
    private readonly Action _returnFocusToTransferQueueManager;
    private readonly Action<Guid>? _returnFocusToTransferQueueManagerWithTaskId;
    private readonly Func<IReadOnlyList<TransferQueueTaskView>> _readQueue;
    private readonly Func<TransferQueueDraftCommandContext, bool>? _deleteRegisteredDrafts;
    private readonly Func<string, TransferQueueDraftCommandContext, bool>? _executeDraftCommandWithResult;
    private readonly Func<IWin32Window, IReadOnlyList<string>?>? _selectFiles;
    private readonly Func<IWin32Window, string?>? _selectFolder;
    private readonly Func<IWin32Window, string, string?>? _browseDestinationFolder;
    private readonly Label _heading = new();
    private readonly Button _addFilesButton = new();
    private readonly Button _addFolderButton = new();
    private readonly RadioButton _copyKindRadio = new();
    private readonly RadioButton _moveKindRadio = new();
    private readonly ListBox _sources = new();
    private readonly TextBox _destination = new();
    private readonly Label _status = new();
    private readonly Label _keyboardHint = new();
    private readonly Button _browseDestinationButton = new();
    private readonly Button _quickAccess = new();
    private readonly ToolTip _toolTip = new();
    private readonly Func<Guid, TransferRegistrationReturnTarget, TransferRegistrationInputSession?>? _tryGetDraftSession;
    private string? _commonSourceParent;
    private bool _destinationEditingStarted;
    private bool _bindingDestination;
    private bool _bindingDraft;
    private bool _hasInvalidPendingDestination;
    private int _inputRevision;
    private TransferRegistrationReturnTarget _returnTarget;
    private DirectoryPathCompletionController? _completionController;
    private bool _disposeStarted;

    internal event EventHandler<Guid>? DraftCreated;

    internal TransferRegistrationEditorControl(
        Action<string, TransferQueueDraftCommandContext> executeDraftCommand,
        Func<IWin32Window, string, string?> selectDestination,
        Action returnFocusToBrowser,
        Func<IReadOnlyList<TransferQueueTaskView>> readQueue,
        Action returnFocusToTransferQueueManager,
        Func<TransferQueueDraftCommandContext, bool>? deleteRegisteredDrafts = null,
        Func<string, TransferQueueDraftCommandContext, bool>? executeDraftCommandWithResult = null,
        Func<IWin32Window, IReadOnlyList<string>?>? selectFiles = null,
        Func<IWin32Window, string?>? selectFolder = null,
        Func<Guid, TransferRegistrationReturnTarget, TransferRegistrationInputSession?>? tryGetDraftSession = null,
        Action<Guid>? returnFocusToTransferQueueManagerWithTaskId = null,
        Func<IWin32Window, string, string?>? browseDestinationFolder = null)
    {
        _executeDraftCommand = executeDraftCommand;
        _selectDestination = selectDestination;
        _returnFocusToBrowser = returnFocusToBrowser;
        _returnFocusToTransferQueueManager = returnFocusToTransferQueueManager;
        _returnFocusToTransferQueueManagerWithTaskId = returnFocusToTransferQueueManagerWithTaskId;
        _readQueue = readQueue;
        _deleteRegisteredDrafts = deleteRegisteredDrafts;
        _executeDraftCommandWithResult = executeDraftCommandWithResult;
        _selectFiles = selectFiles;
        _selectFolder = selectFolder;
        _browseDestinationFolder = browseDestinationFolder;
        _tryGetDraftSession = tryGetDraftSession;

        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(520, 0);
        Size = new Size(780, 360);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(4),
            ColumnCount = 1,
            RowCount = 6,
            AllowDrop = true
        };
        root.DragEnter += HandleDragEnter;
        root.DragDrop += HandleDragDrop;
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var sourceHeader = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0)
        };
        sourceHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        sourceHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        sourceHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _heading.AutoSize = true;
        _heading.Font = new Font(Font, FontStyle.Bold);
        _heading.Padding = new Padding(0, 0, 0, 2);
        _heading.Text = UiText.Get("dialog.transfer_registration.sources");
        _addFilesButton.Text = UiText.Get("dialog.transfer_registration.add_files");
        _addFilesButton.AutoSize = true;
        _addFilesButton.Anchor = AnchorStyles.Right;
        _addFilesButton.Margin = new Padding(6, 0, 0, 2);
        _addFilesButton.Click += (_, _) => AddFilesFromDialog();
        _addFolderButton.Text = UiText.Get("dialog.transfer_registration.add_folder");
        _addFolderButton.AutoSize = true;
        _addFolderButton.Anchor = AnchorStyles.Right;
        _addFolderButton.Margin = new Padding(6, 0, 0, 2);
        _addFolderButton.Click += (_, _) => AddFolderFromDialog();
        sourceHeader.Controls.Add(_heading, 0, 0);
        sourceHeader.Controls.Add(_addFilesButton, 1, 0);
        sourceHeader.Controls.Add(_addFolderButton, 2, 0);

        _sources.Dock = DockStyle.Fill;
        _sources.SelectionMode = SelectionMode.MultiExtended;
        _sources.HorizontalScrollbar = true;
        _sources.FormattingEnabled = true;
        _sources.IntegralHeight = false;
        _sources.AllowDrop = true;
        _sources.TabIndex = 0;
        _sources.DragEnter += HandleDragEnter;
        _sources.DragDrop += HandleDragDrop;
        _sources.KeyDown += HandleSourceListKeyDown;
        _sources.MouseDown += HandleSourceListMouseDown;
        _sources.Format += (_, e) =>
        {
            if (e.ListItem is string path)
            {
                e.Value = GetSourceDisplayText(path);
            }
        };

        var sourceMenu = new ContextMenuStrip();
        var selectAllSources = new ToolStripMenuItem(UiText.Get("dialog.transfer_registration.select_all"));
        selectAllSources.Click += (_, _) => SelectAllSources();
        var removeSelected = new ToolStripMenuItem(UiText.Get("dialog.transfer_registration.remove_selected"));
        removeSelected.Click += (_, _) => RemoveSelectedSources();
        sourceMenu.Items.Add(selectAllSources);
        sourceMenu.Items.Add(removeSelected);
        sourceMenu.Opening += (_, e) =>
        {
            selectAllSources.Enabled = _sources.Items.Count > 0;
            removeSelected.Enabled = _sources.SelectedItems.Count > 0;
            e.Cancel = _sources.Items.Count == 0;
        };
        _sources.ContextMenuStrip = sourceMenu;

        var operationRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0, 3, 0, 2)
        };
        var operationLabel = new Label
        {
            Text = UiText.Get("dialog.transfer_registration.operation"),
            AutoSize = true,
            Margin = new Padding(0, 4, 6, 0)
        };
        _copyKindRadio.Name = "CopyKindRadio";
        _copyKindRadio.Text = UiText.Get("dialog.transfer_registration.copy");
        _copyKindRadio.AutoSize = true;
        _copyKindRadio.TabIndex = 1;
        _copyKindRadio.CheckedChanged += (_, _) =>
        {
            if (_copyKindRadio.Checked) ApplySelectedKind(FileOperationCommandKind.Copy);
        };
        _moveKindRadio.Name = "MoveKindRadio";
        _moveKindRadio.Text = UiText.Get("dialog.transfer_registration.move");
        _moveKindRadio.AutoSize = true;
        _moveKindRadio.TabIndex = 2;
        _moveKindRadio.CheckedChanged += (_, _) =>
        {
            if (_moveKindRadio.Checked) ApplySelectedKind(FileOperationCommandKind.Move);
        };
        operationRow.Controls.AddRange([operationLabel, _copyKindRadio, _moveKindRadio]);

        var destinationRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 4,
            RowCount = 1,
            Margin = new Padding(0, 1, 0, 3)
        };
        destinationRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        destinationRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        destinationRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        destinationRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var destinationLabel = new Label
        {
            Text = UiText.Get("dialog.transfer_registration.destination"),
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 2, 8, 2)
        };
        _destination.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _destination.AutoCompleteMode = AutoCompleteMode.None;
        _destination.AutoCompleteSource = AutoCompleteSource.None;
        _destination.TabIndex = 3;
        _destination.Margin = new Padding(0, 2, 8, 2);
        _destination.TextChanged += (_, _) =>
        {
            if (_bindingDestination)
            {
                return;
            }
            _destinationEditingStarted = true;
            _hasInvalidPendingDestination = false;
            SaveCurrentDestinationBuffer();
        };
        _destination.Leave += (_, _) =>
        {
            if (_bindingDestination || _disposeStarted || IsDisposed || !Visible || _registrationSession is null)
            {
                return;
            }
            CommitDestinationIfNeeded();
        };
        _destination.MouseDown += (_, _) =>
        {
            _destinationEditingStarted = true;
            SaveCurrentDestinationBuffer();
        };
        _destination.Enter += (_, _) =>
        {
            if (!_destinationEditingStarted)
            {
                _destination.SelectAll();
            }
        };
        _destination.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                if (_completionController?.IsCompletionPopupVisible == true)
                {
                    return;
                }
                ExecuteCurrentDraft();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        };
        _browseDestinationButton.Text = UiText.Get("dialog.transfer_registration.browse");
        _browseDestinationButton.AutoSize = true;
        _browseDestinationButton.Anchor = AnchorStyles.None;
        _browseDestinationButton.TabIndex = 4;
        _browseDestinationButton.Margin = new Padding(0, 0, 6, 0);
        _browseDestinationButton.Click += (_, _) => SelectDestinationFolder();
        _quickAccess.Text = "QuickAccess";
        _quickAccess.AutoSize = true;
        _quickAccess.Anchor = AnchorStyles.None;
        _quickAccess.TabIndex = 5;
        _quickAccess.Margin = new Padding(0);
        _quickAccess.Click += (_, _) => SelectQuickAccessDestination();
        destinationRow.Controls.Add(destinationLabel, 0, 0);
        destinationRow.Controls.Add(_destination, 1, 0);
        destinationRow.Controls.Add(_browseDestinationButton, 2, 0);
        destinationRow.Controls.Add(_quickAccess, 3, 0);

        _status.AutoSize = false;
        _status.Dock = DockStyle.Fill;
        _status.Padding = new Padding(0, 0, 4, 0);
        _status.TabIndex = 0;
        _status.TextAlign = ContentAlignment.MiddleLeft;

        _keyboardHint.AutoSize = false;
        _keyboardHint.Dock = DockStyle.Fill;
        _keyboardHint.Height = 18;
        _keyboardHint.Margin = new Padding(0, 1, 0, 0);
        _keyboardHint.AutoEllipsis = true;

        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 1,
            RowCount = 1,
            Margin = new Padding(0, 1, 0, 0)
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        footer.Controls.Add(_status, 0, 0);
        _toolTip.SetToolTip(_keyboardHint, UiText.Get("dialog.transfer_registration.keyboard_tooltip"));
        _toolTip.SetToolTip(_sources, UiText.Get("dialog.transfer_registration.sources_tooltip"));

        root.Controls.Add(sourceHeader, 0, 0);
        root.Controls.Add(_sources, 0, 1);
        root.Controls.Add(operationRow, 0, 2);
        root.Controls.Add(destinationRow, 0, 3);
        root.Controls.Add(_keyboardHint, 0, 4);
        root.Controls.Add(footer, 0, 5);
        Controls.Add(root);

        _completionController = DirectoryPathCompletionController.Attach(
            _destination,
            new DirectoryPathCompletionOptions { ShowOnTextChanged = false });
        _sources.FontChanged += (_, _) => RefreshSourcePresentationMetrics();
        _sources.DpiChangedAfterParent += (_, _) => RefreshSourcePresentationMetrics();
        SetReturnTarget(TransferRegistrationReturnTarget.Browser);
    }

    internal TransferRegistrationEditorControl(
        Guid draftId,
        TransferQueueTaskView initialDraft,
        Action<string, TransferQueueDraftCommandContext> executeDraftCommand,
        Func<IWin32Window, string, string?> selectDestination,
        Action returnFocusToBrowser,
        Func<IReadOnlyList<TransferQueueTaskView>> readQueue,
        Action? returnFocusToTransferQueueManager = null,
        TransferRegistrationReturnTarget returnTarget = TransferRegistrationReturnTarget.Browser,
        Func<TransferQueueDraftCommandContext, bool>? deleteRegisteredDrafts = null,
        TransferRegistrationIntent registrationIntent = TransferRegistrationIntent.Explicit,
        Func<string, TransferQueueDraftCommandContext, bool>? executeDraftCommandWithResult = null,
        Func<IWin32Window, IReadOnlyList<string>?>? selectFiles = null,
        Func<IWin32Window, string?>? selectFolder = null,
        Func<Guid, TransferRegistrationReturnTarget, TransferRegistrationInputSession?>? tryGetDraftSession = null,
        Action<Guid>? returnFocusToTransferQueueManagerWithTaskId = null,
        Func<IWin32Window, string, string?>? browseDestinationFolder = null)
        : this(
            executeDraftCommand,
            selectDestination,
            returnFocusToBrowser,
            readQueue,
            returnFocusToTransferQueueManager ?? returnFocusToBrowser,
            deleteRegisteredDrafts,
            executeDraftCommandWithResult,
            selectFiles,
            selectFolder,
            tryGetDraftSession,
            returnFocusToTransferQueueManagerWithTaskId,
            browseDestinationFolder)
    {
        if (draftId != initialDraft.Id)
        {
            throw new ArgumentException("The initial draft must match the requested draft ID.", nameof(initialDraft));
        }
        BindDraft(initialDraft, focusDestination: false, returnTarget: returnTarget);
        SetRegistrationIntent(registrationIntent);
    }
    internal Guid DraftId => _draftId;
    internal TransferRegistrationInputSession? RegistrationSession => _registrationSession;
    internal bool HasActiveInputSession => _registrationSession is not null;

    internal Size GetMinimumLayoutSize(int requestedWidth)
    {
        if (Controls.Count == 0 || Controls[0] is not TableLayoutPanel root)
        {
            return new Size(Math.Max(520, requestedWidth), Font.Height * 2 + 48);
        }

        root.PerformLayout();
        int requiredWidth = Math.Max(520, requestedWidth);
        int requiredHeight = root.Padding.Vertical;
        for (int row = 0; row < root.RowCount; row++)
        {
            Control? child = root.GetControlFromPosition(0, row);
            if (child is null)
            {
                continue;
            }

            if (row == 1)
            {
                int minimumListHeight = Math.Max(
                    _sources.MinimumSize.Height,
                    (_sources.Font.Height * 2) + (SystemInformation.BorderSize.Height * 2) + 4);
                requiredHeight += minimumListHeight + _sources.Margin.Vertical;
                continue;
            }

            int availableWidth = Math.Max(1, requestedWidth - root.Padding.Horizontal - child.Margin.Horizontal);
            Size preferred = child.GetPreferredSize(new Size(availableWidth, 0));
            Size preferredWithoutConstraint = child.GetPreferredSize(Size.Empty);
            requiredHeight += Math.Max(child.MinimumSize.Height, preferred.Height) + child.Margin.Vertical;
            requiredWidth = Math.Max(requiredWidth, preferredWithoutConstraint.Width + root.Padding.Horizontal + child.Margin.Horizontal);
        }

        return new Size(requiredWidth, requiredHeight);
    }

    internal bool IsBoundTo(Guid taskId)
        => taskId != Guid.Empty
            && _registrationSession is { } session
            && (session.SessionId == taskId || session.TaskId == taskId);

    internal bool TryAppendExternalTargets(Guid taskId, int? draftGeneration, IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (_disposeStarted
            || IsDisposed
            || Disposing
            || !Visible
            || _registrationSession is not { } session
            || (session.TaskId ?? session.SessionId) != taskId
            || session.DraftGeneration != draftGeneration)
        {
            return false;
        }

        AddLocalTargets(paths);
        return true;
    }

    internal IReadOnlyList<TransferQueueDraftExecutionInput> GetExecutionInputs(IEnumerable<Guid> taskIds)
    {
        return TryPrepareDraftExecutionInputs(taskIds, out IReadOnlyList<TransferQueueDraftExecutionInput> inputs)
            ? inputs
            : Array.Empty<TransferQueueDraftExecutionInput>();
    }

    internal bool TryPrepareDraftExecutionInputs(
        IEnumerable<Guid> taskIds,
        out IReadOnlyList<TransferQueueDraftExecutionInput> inputs)
    {
        ArgumentNullException.ThrowIfNull(taskIds);
        inputs = Array.Empty<TransferQueueDraftExecutionInput>();
        if (_disposeStarted
            || IsDisposed
            || !Visible
            || _registrationSession is not { TaskId: { } taskId } session)
        {
            return true;
        }

        if (!taskIds.Contains(taskId))
        {
            return true;
        }

        string currentDestination = _destination.Text.Trim();
        TransferQueueTaskView? current = _readQueue().FirstOrDefault(task =>
            task.Id == taskId && task.Status == TransferQueueTaskStatus.Registered);
        string savedDestination = current is null || current.DestinationDirectory == "宛先未設定"
            ? string.Empty
            : current.DestinationDirectory;
        bool destinationDirty = !string.Equals(savedDestination, currentDestination, StringComparison.OrdinalIgnoreCase);

        if (_hasInvalidPendingDestination || destinationDirty)
        {
            if (!CommitInput() || _hasInvalidPendingDestination)
            {
                return false;
            }
        }

        if (_registrationSession is not { TaskId: { } latestTaskId, DraftGeneration: { } generation } latest
            || latestTaskId != taskId)
        {
            return false;
        }

        inputs = string.IsNullOrWhiteSpace(latest.DestinationDirectory)
            ? Array.Empty<TransferQueueDraftExecutionInput>()
            : [new TransferQueueDraftExecutionInput(latestTaskId, generation, latest.DestinationDirectory)];
        return true;
    }

    internal void BindDraft(
        TransferQueueTaskView draft,
        bool focusDestination = false,
        TransferRegistrationReturnTarget? returnTarget = null)
    {
        ArgumentNullException.ThrowIfNull(draft);
        TransferQueueDraftTarget[] targets = (draft.SourcePaths ?? Array.Empty<string>())
            .Select(path => new TransferQueueDraftTarget(path, null, false))
            .ToArray();
        BindSession(new TransferRegistrationInputSession(
            Guid.NewGuid(), draft.Id, draft.DraftGeneration,
            draft.OperationName == "移動" ? FileOperationCommandKind.Move : FileOperationCommandKind.Copy,
            targets,
            draft.DestinationDirectory == "宛先未設定" ? string.Empty : draft.DestinationDirectory,
            draft.DestinationNeedsCreate,
            RecordDragCopyUndo: false,
            returnTarget ?? _returnTarget), focusDestination);
    }

    internal void BindSession(TransferRegistrationInputSession session, bool focusDestination = false)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.SessionId == Guid.Empty
            || session.Kind is not (FileOperationCommandKind.Copy or FileOperationCommandKind.Move))
        {
            throw new ArgumentException("Registration input session is invalid.", nameof(session));
        }
        _registrationSession = session with { Targets = Array.AsReadOnly(session.Targets.ToArray()) };
        _hasInvalidPendingDestination = false;
        _inputRevision++;
        _draftId = session.TaskId ?? session.SessionId;
        _inputTargets.Clear();
        _inputTargets.AddRange(session.Targets);
        SetReturnTarget(session.ReturnTarget);
        _bindingDraft = true;
        try
        {
            _copyKindRadio.Checked = session.Kind == FileOperationCommandKind.Copy;
            _moveKindRadio.Checked = session.Kind == FileOperationCommandKind.Move;
        }
        finally
        {
            _bindingDraft = false;
        }
        _bindingDestination = true;
        try
        {
            _destination.Text = session.DestinationDirectory;
            _destination.SelectionStart = _destination.TextLength;
            _destination.SelectionLength = 0;
            _destinationEditingStarted = false;
        }
        finally
        {
            _bindingDestination = false;
        }
        RenderInputTargets(preserveSelection: false);
        IReadOnlyList<TransferQueueTaskView> queue = _readQueue();
        int waiting = queue.Count(task => task.Status == TransferQueueTaskStatus.Queued);
        int running = queue.Count(task => task.Status == TransferQueueTaskStatus.Running);
        _status.Text = session.Targets.Count == 0
            ? UiText.Get("dialog.transfer_registration.no_sources_status")
            : UiText.Format("dialog.transfer_registration.queue_status", GetOperationDisplayText(session.Kind), running, waiting);
        if (focusDestination)
        {
            FocusDestination();
        }
    }

    internal void RefreshSessionState(TransferQueueTaskView? currentDraft)
    {
        if (_registrationSession?.TaskId is not { } taskId)
        {
            return;
        }
        if (currentDraft is null || currentDraft.Id != taskId
            || currentDraft.DraftGeneration != _registrationSession.DraftGeneration)
        {
            _status.Text = UiText.Get("dialog.transfer_registration.registration_changed_status");
        }
    }

    private void RenderInputTargets(bool preserveSelection)
    {
        string[] selected = preserveSelection ? _sources.SelectedItems.Cast<string>().ToArray() : Array.Empty<string>();
        string[] paths = _inputTargets.Select(target => target.SourcePath).ToArray();
        UpdateSourcePresentation(paths, paths.Length, sourcesChanged: true);
        _sources.BeginUpdate();
        try
        {
            _sources.Items.Clear();
            _sources.Items.AddRange(paths.Cast<object>().ToArray());
            for (int index = 0; index < paths.Length; index++)
            {
                if (selected.Contains(paths[index], StringComparer.OrdinalIgnoreCase))
                {
                    _sources.SetSelected(index, true);
                }
            }
        }
        finally
        {
            _sources.EndUpdate();
        }
    }

    internal void FocusDestination()
    {
        if (_destination.CanFocus)
        {
            _destination.Focus();
        }
    }

    internal void FocusSourceList()
    {
        if (_sources.CanFocus)
        {
            _sources.Focus();
        }
    }

    internal bool HandleEscapeKey()
    {
        if (!Visible)
        {
            return false;
        }
        _hasInvalidPendingDestination = false;
        if (_registrationSession is { TaskId: null })
        {
            ClearBinding(returnFocus: true, discardCurrentBuffer: true);
        }
        else
        {
            // Restore the committed registration state before clearing and returning
            // so any failed/uncommitted destination buffer is discarded.
            RestoreBoundInputFromQueue();
            ClearBinding(returnFocus: true, discardCurrentBuffer: true);
        }
        return true;
    }

    internal bool CancelsPendingCopyMoveOnEscape => false;

    internal void SetRegistrationIntent(TransferRegistrationIntent intent) { }

    internal void ClearBinding(bool returnFocus = false, bool discardCurrentBuffer = false)
    {
        TransferRegistrationReturnTarget returnTarget = _returnTarget;
        Guid returnDraftId = _registrationSession?.TaskId ?? Guid.Empty;
        _hasInvalidPendingDestination = false;
        _registrationSession = null;
        _inputTargets.Clear();
        Visible = false;
        _draftId = Guid.Empty;
        _bindingDestination = true;
        try
        {
            _destination.Clear();
            _sources.Items.Clear();
            UpdateSourcePresentation(Array.Empty<string>(), 0);
        }
        finally
        {
            _bindingDestination = false;
        }
        _destinationEditingStarted = false;
        if (returnFocus)
        {
            ReturnFocusToCaller(returnTarget, returnDraftId);
        }
    }

    internal void SetReturnTarget(TransferRegistrationReturnTarget returnTarget)
    {
        _returnTarget = returnTarget;
        if (_registrationSession is { } session)
        {
            _registrationSession = session with { ReturnTarget = returnTarget };
        }
        UpdateKeyboardHint();
    }

    private void UpdateKeyboardHint()
    {
        string returnDestination = _returnTarget == TransferRegistrationReturnTarget.TransferQueueManager
            ? UiText.Get("dialog.transfer_registration.return_to_queue")
            : UiText.Get("dialog.transfer_registration.return_to_browser");
        string escapeDestination = _registrationSession?.TaskId is null
            ? UiText.Get("dialog.transfer_registration.return_to_browser")
            : returnDestination;
        _keyboardHint.Text = UiText.Format("dialog.transfer_registration.keyboard_hint", escapeDestination);
        _toolTip.SetToolTip(_keyboardHint, UiText.Get("dialog.transfer_registration.keyboard_details"));
    }

    private Font? _sourcePresentationFont;
    private int _sourcePresentationDpi;

    private void UpdateSourcePresentation(IReadOnlyList<string> paths, int itemCount, bool sourcesChanged = true)
    {
        _sourceItemCount = itemCount;
        if (sourcesChanged) _commonSourceParent = TryGetCommonParent(paths);
        string? commonParent = _commonSourceParent;
        string heading = commonParent is null
            ? UiText.Format("dialog.transfer_registration.sources_heading", itemCount)
            : UiText.Format("dialog.transfer_registration.sources_heading_with_parent", itemCount, commonParent);
        if (!string.Equals(_heading.Text, heading, StringComparison.Ordinal))
        {
            _heading.Text = heading;
        }

        if (!sourcesChanged && Equals(_sourcePresentationFont, _sources.Font) && _sourcePresentationDpi == _sources.DeviceDpi)
        {
            return;
        }
        _sourcePresentationFont = _sources.Font;
        _sourcePresentationDpi = _sources.DeviceDpi;
        int extent = paths.Count == 0
            ? 0
            : paths.Max(path => TextRenderer.MeasureText(GetSourceDisplayText(path), _sources.Font).Width) + 12;
        if (_sources.HorizontalExtent != extent)
        {
            _sources.HorizontalExtent = extent;
        }
    }

    private void RefreshSourcePresentationMetrics()
    {
        UpdateSourcePresentation(_sources.Items.Cast<string>().ToArray(), _sourceItemCount, sourcesChanged: false);
    }

    private int _sourceItemCount;

    private string GetSourceDisplayText(string path)
    {
        if (_commonSourceParent is null || !string.Equals(
                TryGetParentDirectory(path), _commonSourceParent, StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        string normalized = NormalizeSourcePath(path);
        string name = Path.GetFileName(normalized);
        return string.IsNullOrWhiteSpace(name) ? path : name;
    }

    private static string? TryGetCommonParent(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            return null;
        }

        string? first = TryGetParentDirectory(paths[0]);
        if (string.IsNullOrWhiteSpace(first))
        {
            return null;
        }

        return paths.All(path => string.Equals(
                TryGetParentDirectory(path), first, StringComparison.OrdinalIgnoreCase))
            ? first
            : null;
    }

    private static string? TryGetParentDirectory(string path)
    {
        try
        {
            return Path.GetDirectoryName(NormalizeSourcePath(path));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static string NormalizeSourcePath(string path)
    {
        string fullPath = Path.GetFullPath(path);
        return Path.TrimEndingDirectorySeparator(fullPath);
    }

    internal void CloseForCompletion(bool returnFocusToBrowser = true)
    {
        ClearBinding(returnFocus: returnFocusToBrowser, discardCurrentBuffer: true);
    }

    internal void HideAfterHold(TransferQueueTaskView heldDraft, bool returnFocus = true)
    {
        ArgumentNullException.ThrowIfNull(heldDraft);
        if (!IsBoundTo(heldDraft.Id))
        {
            return;
        }
        CloseForCompletion(returnFocus);
    }

    internal void PruneDestinationBuffers(IReadOnlySet<Guid> registeredTaskIds)
    {
        ArgumentNullException.ThrowIfNull(registeredTaskIds);
        if (_registrationSession?.TaskId is { } taskId && !registeredTaskIds.Contains(taskId))
        {
            _status.Text = UiText.Get("dialog.transfer_registration.draft_removed_status");
        }
    }

    private bool ExecuteDraftCommand(string commandId, TransferQueueDraftCommandContext context)
    {
        if (_executeDraftCommandWithResult is not null)
        {
            return _executeDraftCommandWithResult(commandId, context);
        }

        _executeDraftCommand(commandId, context);
        return true;
    }

    private void SelectQuickAccessDestination()
    {
        string? selectedPath = _selectDestination((IWin32Window?)FindForm() ?? this, _destination.Text);
        if (selectedPath is null)
        {
            _destination.Focus();
            return;
        }

        _destination.Text = selectedPath;
        _destination.SelectionStart = _destination.Text.Length;
        _destination.SelectionLength = 0;
        _destinationEditingStarted = false;
        SaveCurrentDestinationBuffer();
        CommitInput();
        _destination.Focus();
    }

    private void SelectDestinationFolder()
    {
        if (_disposeStarted || IsDisposed || Disposing || !Visible || _registrationSession is not { } session)
        {
            return;
        }

        Guid sessionId = session.SessionId;
        int revision = _inputRevision;
        IWin32Window owner = (IWin32Window?)FindForm() ?? this;
        string currentPath = _destination.Text.Trim();
        string? selectedPath;
        if (_browseDestinationFolder is not null)
        {
            selectedPath = _browseDestinationFolder(owner, currentPath);
        }
        else
        {
            using FolderBrowserDialog dialog = new()
            {
                Description = UiText.Get("dialog.transfer_registration.select_destination_folder"),
                UseDescriptionForTitle = true,
                ShowNewFolderButton = true
            };
            if (!string.IsNullOrWhiteSpace(currentPath) && Directory.Exists(currentPath))
            {
                dialog.InitialDirectory = currentPath;
                dialog.SelectedPath = currentPath;
            }
            selectedPath = dialog.ShowDialog(owner) == DialogResult.OK ? dialog.SelectedPath : null;
        }

        if (_disposeStarted || IsDisposed || Disposing || !Visible
            || _registrationSession?.SessionId != sessionId
            || _inputRevision != revision)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            _destination.Focus();
            return;
        }

        _destination.Text = selectedPath;
        _destination.SelectionStart = _destination.Text.Length;
        _destination.SelectionLength = 0;
        _destinationEditingStarted = false;
        SaveCurrentDestinationBuffer();
        CommitInput();
        _destination.Focus();
    }

    private void CommitDestinationIfNeeded()
        => _ = TryCommitDestinationIfNeeded();

    internal bool TryCommitDestinationIfNeeded()
    {
        if (_registrationSession is not { } session)
        {
            return true;
        }
        if (session.TaskId is not { } taskId)
        {
            SaveCurrentDestinationBuffer();
            return true;
        }
        TransferQueueTaskView? current = _readQueue().FirstOrDefault(task =>
            task.Id == taskId && task.Status == TransferQueueTaskStatus.Registered);
        if (current is not null)
        {
            string currentDestination = current.DestinationDirectory == "宛先未設定"
                ? string.Empty
                : current.DestinationDirectory;
            if (string.Equals(currentDestination, _destination.Text.Trim(), StringComparison.OrdinalIgnoreCase)
                && !_hasInvalidPendingDestination)
            {
                return true;
            }
        }
        return CommitInput();
    }

    private void ExecuteCurrentDraft()
    {
        if (_registrationSession is null)
        {
            return;
        }
        if (_inputTargets.Count == 0 || string.IsNullOrWhiteSpace(_destination.Text))
        {
            _ = CommitInput();
            return;
        }
        if (!CommitInput() || _hasInvalidPendingDestination)
        {
            return;
        }
        if (_registrationSession is not { TaskId: { } taskId, DraftGeneration: { } generation } latest
            || string.IsNullOrWhiteSpace(latest.DestinationDirectory)
            || latest.Targets.Count == 0)
        {
            return;
        }

        _ = ExecuteDraftCommand(
            CommandIds.AppTransferQueueDraftExecute,
            new TransferQueueDraftCommandContext(
                TaskId: taskId,
                TaskIds: [taskId],
                DraftGeneration: generation,
                DestinationDirectory: latest.DestinationDirectory,
                DraftExecutionInputs:
                [
                    new TransferQueueDraftExecutionInput(taskId, generation, latest.DestinationDirectory)
                ]));
    }

    private bool CommitInput()
    {
        if (_registrationSession is not { } session)
        {
            return false;
        }
        TransferRegistrationInputSession input = session with
        {
            Kind = _moveKindRadio.Checked ? FileOperationCommandKind.Move : FileOperationCommandKind.Copy,
            Targets = Array.AsReadOnly(_inputTargets.ToArray()),
            DestinationDirectory = _destination.Text.Trim(),
            DestinationNeedsCreate = false
        };
        if (input.TaskId is null && input.Targets.Count == 0)
        {
            _hasInvalidPendingDestination = false;
            _registrationSession = input;
            _status.Text = UiText.Get("dialog.transfer_registration.destination_entered_status");
            return true;
        }
        if (input.TaskId is { } taskId)
        {
            TransferQueueTaskView? current = _readQueue().FirstOrDefault(task =>
                task.Id == taskId && task.Status == TransferQueueTaskStatus.Registered);
            if (current is null || current.DraftGeneration != input.DraftGeneration)
            {
                _hasInvalidPendingDestination = true;
                _status.Text = UiText.Get("dialog.transfer_registration.registration_changed_reopen_status");
                return false;
            }
            string currentDestination = current.DestinationDirectory == "宛先未設定" ? string.Empty : current.DestinationDirectory;
            bool unchanged = string.Equals(current.OperationName, input.Kind == FileOperationCommandKind.Move ? "移動" : "コピー", StringComparison.Ordinal)
                && (current.SourcePaths ?? Array.Empty<string>()).SequenceEqual(
                    input.Targets.Select(target => target.SourcePath), StringComparer.OrdinalIgnoreCase)
                && string.Equals(currentDestination, input.DestinationDirectory.Trim(), StringComparison.OrdinalIgnoreCase);
            if (unchanged)
            {
                _hasInvalidPendingDestination = false;
                return true;
            }
        }

        bool accepted = ExecuteDraftCommand(CommandIds.AppTransferQueueDraftCommit,
            new TransferQueueDraftCommandContext(RegistrationInput: input));
        if (!accepted)
        {
            _hasInvalidPendingDestination = true;
            _status.Text = UiText.Get("dialog.transfer_registration.save_failed_status");
            return false;
        }

        _hasInvalidPendingDestination = false;
        Guid expectedTaskId = input.TaskId ?? input.SessionId;
        TransferRegistrationInputSession? refreshed = _tryGetDraftSession?.Invoke(expectedTaskId, input.ReturnTarget);
        if (refreshed is not null)
        {
            BindSession(refreshed, focusDestination: false);
            _status.Text = input.TaskId is null ? UiText.Get("dialog.transfer_registration.task_registered_status") : UiText.Get("dialog.transfer_registration.registration_applied_status");
        }
        else
        {
            TransferQueueTaskView? updated = _readQueue().FirstOrDefault(task =>
                task.Id == expectedTaskId && task.Status == TransferQueueTaskStatus.Registered);
            if (updated is not null)
            {
                TransferRegistrationInputSession preservedSession = new(
                    input.SessionId,
                    updated.Id,
                    updated.DraftGeneration,
                    input.Kind,
                    input.Targets,
                    updated.DestinationDirectory == "宛先未設定" ? string.Empty : updated.DestinationDirectory,
                    updated.DestinationNeedsCreate,
                    input.RecordDragCopyUndo,
                    input.ReturnTarget);
                BindSession(preservedSession, focusDestination: false);
                _status.Text = input.TaskId is null ? UiText.Get("dialog.transfer_registration.task_registered_status") : UiText.Get("dialog.transfer_registration.registration_applied_status");
            }
            else
            {
                _registrationSession = input;
                _status.Text = UiText.Get("dialog.transfer_registration.saved_state_unknown_status");
            }
        }

        if (input.TaskId is null && _registrationSession?.TaskId is { } createdTaskId)
        {
            DraftCreated?.Invoke(this, createdTaskId);
        }
        return true;
    }

    private void RestoreBoundInputFromQueue()
    {
        if (_registrationSession is not { } session)
        {
            return;
        }
        Guid taskId = session.TaskId ?? session.SessionId;
        TransferRegistrationInputSession? refreshed = _tryGetDraftSession?.Invoke(taskId, session.ReturnTarget);
        if (refreshed is not null)
        {
            BindSession(refreshed, focusDestination: false);
            return;
        }
        TransferQueueTaskView? current = _readQueue().FirstOrDefault(task =>
            task.Id == taskId && task.Status == TransferQueueTaskStatus.Registered);
        if (current is not null)
        {
            BindDraft(current, focusDestination: false, returnTarget: session.ReturnTarget);
            return;
        }
        BindSession(new TransferRegistrationInputSession(
            session.SessionId,
            null,
            null,
            session.Kind,
            Array.Empty<TransferQueueDraftTarget>(),
            string.Empty,
            false,
            session.RecordDragCopyUndo,
            session.ReturnTarget));
    }

    private void ApplySelectedKind(FileOperationCommandKind requested)
    {
        if (_bindingDraft || _registrationSession is not { } session || session.Kind == requested)
        {
            return;
        }
        _registrationSession = session with { Kind = requested };
        _inputRevision++;
        UpdateKeyboardHint();
        if (session.TaskId is not null)
        {
            CommitInput();
        }
        else
        {
            _status.Text = UiText.Format("dialog.transfer_registration.kind_changed_status", GetOperationDisplayText(requested));
        }
    }

    private static string GetOperationDisplayText(FileOperationCommandKind kind)
        => UiText.Get(kind == FileOperationCommandKind.Move ? "dialog.transfer_registration.move_name" : "dialog.transfer_registration.copy_name");

    private void HandleSourceListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Control && e.KeyCode == Keys.A)
        {
            for (int index = 0; index < _sources.Items.Count; index++)
            {
                _sources.SetSelected(index, true);
            }
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }

        if (e.KeyCode == Keys.Delete)
        {
            RemoveSelectedSources();
            e.Handled = true;
            e.SuppressKeyPress = true;
        }
    }

    private void SelectAllSources()
    {
        for (int index = 0; index < _sources.Items.Count; index++)
        {
            _sources.SetSelected(index, true);
        }
    }

    private void HandleSourceListMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Right)
        {
            return;
        }

        int index = _sources.IndexFromPoint(e.Location);
        if (index == ListBox.NoMatches || _sources.GetSelected(index))
        {
            return;
        }

        _sources.ClearSelected();
        _sources.SetSelected(index, true);
    }

    private void RemoveSelectedSources()
    {
        string[] selected = _sources.SelectedItems.Cast<string>().ToArray();
        if (selected.Length > 0)
        {
            HashSet<string> remove = selected.ToHashSet(StringComparer.OrdinalIgnoreCase);
            _inputTargets.RemoveAll(target => remove.Contains(target.SourcePath));
            _inputRevision++;
            if (_registrationSession is { } session)
            {
                _registrationSession = session with { Targets = Array.AsReadOnly(_inputTargets.ToArray()) };
            }
            RenderInputTargets(preserveSelection: false);
            if (_registrationSession?.TaskId is not null)
            {
                CommitInput();
            }
        }
    }

    private void AddLocalTargets(IEnumerable<string> paths)
    {
        if (_registrationSession is null)
        {
            return;
        }
        var incoming = new List<TransferQueueDraftTarget>();
        foreach (string rawPath in paths.Where(static path => !string.IsNullOrWhiteSpace(path)))
        {
            try
            {
                incoming.Add(new TransferQueueDraftTarget(Path.GetFullPath(rawPath.Trim()), null, false));
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                _status.Text = UiText.Format("dialog.transfer_registration.invalid_source_path_status", rawPath);
                return;
            }
        }
        if (incoming.Count == 0)
        {
            return;
        }
        if (!TransferQueueApplicationCoordinator.TryNormalizeDraftTargets(
                _inputTargets.Concat(incoming), out TransferQueueDraftTarget[] normalized))
        {
            _status.Text = UiText.Get("dialog.transfer_registration.source_validation_failed_status");
            return;
        }
        if (_inputTargets.SequenceEqual(normalized))
        {
            return;
        }
        _inputTargets.Clear();
        _inputTargets.AddRange(normalized);
        _inputRevision++;
        _registrationSession = _registrationSession with { Targets = Array.AsReadOnly(normalized) };
        RenderInputTargets(preserveSelection: true);
        if (!CommitInput() && _registrationSession?.TaskId is null)
        {
            _status.Text = UiText.Format("dialog.transfer_registration.source_count_updated_status", normalized.Length);
        }
    }

    private bool IsCurrentPickerSession(Guid sessionId, int revision)
        => !_disposeStarted
            && !IsDisposed
            && !Disposing
            && Visible
            && _registrationSession?.SessionId == sessionId
            && _inputRevision == revision;

    private void AddFilesFromDialog()
    {
        if (_disposeStarted || IsDisposed || Disposing || !Visible || _registrationSession is not { } session)
        {
            return;
        }

        Guid sessionId = session.SessionId;
        int revision = _inputRevision;
        IWin32Window owner = (IWin32Window?)FindForm() ?? this;
        IReadOnlyList<string>? selectedPaths;
        if (_selectFiles is not null)
        {
            selectedPaths = _selectFiles(owner);
        }
        else
        {
            using OpenFileDialog dialog = new()
            {
                CheckFileExists = true,
                Multiselect = true,
                Title = UiText.Get("dialog.transfer_registration.select_files_title")
            };
            selectedPaths = dialog.ShowDialog(owner) == DialogResult.OK ? dialog.FileNames : null;
        }

        if (selectedPaths is { Count: > 0 } && IsCurrentPickerSession(sessionId, revision))
        {
            AddLocalTargets(selectedPaths);
        }
    }

    private void AddFolderFromDialog()
    {
        if (_disposeStarted || IsDisposed || Disposing || !Visible || _registrationSession is not { } session)
        {
            return;
        }

        Guid sessionId = session.SessionId;
        int revision = _inputRevision;
        IWin32Window owner = (IWin32Window?)FindForm() ?? this;
        string? selectedPath;
        if (_selectFolder is not null)
        {
            selectedPath = _selectFolder(owner);
        }
        else
        {
            using FolderBrowserDialog dialog = new()
            {
                Description = UiText.Get("dialog.transfer_registration.select_folder_description"),
                UseDescriptionForTitle = true,
                ShowNewFolderButton = false
            };
            selectedPath = dialog.ShowDialog(owner) == DialogResult.OK ? dialog.SelectedPath : null;
        }

        if (!string.IsNullOrWhiteSpace(selectedPath) && IsCurrentPickerSession(sessionId, revision))
        {
            AddLocalTargets([selectedPath]);
        }
    }

    private void HandleDragEnter(object? sender, DragEventArgs e)
    {
        e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private void HandleDragDrop(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
        {
            AddLocalTargets(paths);
        }
    }

    private void HideAndReturnToCaller()
    {
        if (!Visible) return;
        Visible = false;
        ReturnFocusToCaller(_returnTarget, _registrationSession?.TaskId ?? Guid.Empty);
    }

    private void SaveCurrentDestinationBuffer()
    {
        if (_registrationSession is not { } session)
        {
            return;
        }
        bool changed = !string.Equals(session.DestinationDirectory, _destination.Text, StringComparison.Ordinal)
            || session.Kind != (_moveKindRadio.Checked ? FileOperationCommandKind.Move : FileOperationCommandKind.Copy)
            || !session.Targets.SequenceEqual(_inputTargets);
        _registrationSession = session with
        {
            Kind = _moveKindRadio.Checked ? FileOperationCommandKind.Move : FileOperationCommandKind.Copy,
            Targets = Array.AsReadOnly(_inputTargets.ToArray()),
            DestinationDirectory = _destination.Text
        };
        if (changed)
        {
            _inputRevision++;
        }
    }

    private void ReturnFocusToCaller(TransferRegistrationReturnTarget returnTarget, Guid taskId)
    {
        if (returnTarget == TransferRegistrationReturnTarget.TransferQueueManager)
        {
            if (_returnFocusToTransferQueueManagerWithTaskId is not null)
            {
                _returnFocusToTransferQueueManagerWithTaskId(taskId);
            }
            else
            {
                _returnFocusToTransferQueueManager();
            }
        }
        else
        {
            _returnFocusToBrowser();
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            return HandleEscapeKey();
        }
        bool sourceListFocused = _sources.Focused;
        bool destinationSelected = _destination.Focused
            && _destination.SelectionStart == 0
            && _destination.SelectionLength == _destination.TextLength;
        if (MoveDestinationQuickAccessKeyPolicy.ShouldOpenSelector(
            keyData,
            pathEditingStarted: _destinationEditingStarted,
            fullPathSelected: sourceListFocused || destinationSelected,
            completionPopupVisible: _completionController?.IsCompletionPopupVisible == true,
            dropDownOpen: false,
            imeCompositionActive: MoveDestinationDialog.IsImeCompositionActive()))
        {
            SelectQuickAccessDestination();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (!_disposeStarted)
            {
                _disposeStarted = true;
                _completionController?.Dispose();
                _completionController = null;
            }
        }
        base.Dispose(disposing);
    }
}
