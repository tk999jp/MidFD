using System.Diagnostics;
using System.Globalization;
using MidFD.Runtime;
using MidFD.Services;

namespace MidFD.Dialogs;

/// <summary>
/// Small, non-activating view of one transfer task. The owner supplies snapshots and
/// callbacks; this form does not own queue state or start a refresh timer.
/// </summary>
internal sealed class TransferCompactProgressDialog : Form
{
    private const int WsExToolWindow = 0x00000080;
    private const int ClientWidth = 520;
    private const int ClientHeight = 232;
    private static readonly long MinimumSpeedSampleIntervalTicks = Stopwatch.Frequency / 8;

    private readonly Action<Guid, int> _cancelTask;
    private readonly Action<Guid, int> _stopForEscape;
    private readonly Action _showDetails;
    private readonly Action _suppressAndReturnFocus;
    private readonly Font _operationFont;
    private readonly Label _operationLabel;
    private readonly Label _sourceLabel;
    private readonly Label _destinationLabel;
    private readonly Label _phaseLabel;
    private readonly Label _progressLabel;
    private readonly Label _currentFileProgressLabel;
    private readonly Label _queueCountsLabel;
    private readonly ProgressBar _progressBar;
    private readonly ProgressBar _currentFileProgressBar;
    private readonly Button _detailsButton;
    private readonly Button _hideButton;
    private readonly Button _cancelButton;
    private TransferQueueTaskView? _visibleTask;
    private bool _initialActivationSuppressionPending = true;
    private Guid? _speedTaskId;
    private int _speedAttempt;
    private long? _lastSpeedBytes;
    private long _lastSpeedTimestamp;
    private double? _measuredBytesPerSecond;
    internal Guid? VisibleTaskId => _visibleTask?.Id;
    internal int? VisibleAttempt => _visibleTask?.Attempt;
    private bool _allowPermanentClose;
    private bool _hideInProgress;

    internal TransferCompactProgressDialog(
        Action<Guid, int> cancelTask,
        Action<Guid, int> stopForEscape,
        Action showDetails,
        Action suppressAndReturnFocus)
    {
        _cancelTask = cancelTask ?? throw new ArgumentNullException(nameof(cancelTask));
        _stopForEscape = stopForEscape ?? throw new ArgumentNullException(nameof(stopForEscape));
        _showDetails = showDetails ?? throw new ArgumentNullException(nameof(showDetails));
        _suppressAndReturnFocus = suppressAndReturnFocus ?? throw new ArgumentNullException(nameof(suppressAndReturnFocus));

        Text = UiText.Get("dialog.transfer_progress.title");
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        MinimizeBox = true;
        MaximizeBox = false;
        ControlBox = true;
        KeyPreview = true;
        ClientSize = new Size(ClientWidth, ClientHeight);
        MinimumSize = Size;

        _operationFont = new Font(SystemFonts.MessageBoxFont!, FontStyle.Bold);
        _operationLabel = CreateLabel(12, 8, 496, 22, UiText.Get("dialog.transfer_progress.no_active_operation"), _operationFont);
        _sourceLabel = CreateLabel(12, 32, 496, 20, UiText.Get("dialog.transfer_progress.source_empty"));
        _destinationLabel = CreateLabel(12, 53, 496, 20, UiText.Get("dialog.transfer_progress.destination_empty"));
        _phaseLabel = CreateLabel(12, 74, 496, 28, UiText.Get("dialog.transfer_progress.phase_empty"));
        _progressLabel = CreateLabel(12, 104, 496, 18, UiText.Get("dialog.transfer_progress.progress_empty"));
        _progressBar = new ProgressBar
        {
            Left = 12,
            Top = 124,
            Width = 496,
            Height = 14,
            Minimum = 0,
            Maximum = 1000,
            Value = 0,
            Style = ProgressBarStyle.Continuous
        };
        _currentFileProgressLabel = CreateLabel(12, 143, 496, 18, UiText.Get("dialog.transfer_progress.current_file_empty"));
        _currentFileProgressBar = new ProgressBar
        {
            Left = 12,
            Top = 163,
            Width = 496,
            Height = 14,
            Minimum = 0,
            Maximum = 1000,
            Value = 0,
            Style = ProgressBarStyle.Continuous,
            Visible = false
        };
        _queueCountsLabel = CreateLabel(12, 181, 230, 18, UiText.Format("dialog.transfer_progress.queue_counts", 0, 0));

        _detailsButton = CreateButton(UiText.Get("dialog.transfer_progress.details"), 252, 198, 76);
        _hideButton = CreateButton(UiText.Get("dialog.transfer_progress.hide"), 334, 198, 76);
        _cancelButton = CreateButton(UiText.Get("dialog.transfer_progress.cancel"), 416, 198, 92);
        _detailsButton.Click += (_, _) => _showDetails();
        _hideButton.Click += (_, _) => HideAndReturnFocus();
        _cancelButton.Click += (_, _) => CancelVisibleTask();
        Resize += (_, _) =>
        {
            if (WindowState == FormWindowState.Minimized)
            {
                HideAndReturnFocus();
            }
        };

        Controls.AddRange(
        [
            _operationLabel,
            _sourceLabel,
            _destinationLabel,
            _phaseLabel,
            _progressLabel,
            _progressBar,
            _currentFileProgressLabel,
            _currentFileProgressBar,
            _queueCountsLabel,
            _detailsButton,
            _hideButton,
            _cancelButton
        ]);
    }

    protected override bool ShowWithoutActivation => _initialActivationSuppressionPending;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams parameters = base.CreateParams;
            parameters.ExStyle |= WsExToolWindow;
            return parameters;
        }
    }

    protected override void OnShown(EventArgs e)
    {
        _initialActivationSuppressionPending = false;
        base.OnShown(e);
    }

    internal void ShowOwned(IWin32Window owner, bool activate)
    {
        ArgumentNullException.ThrowIfNull(owner);
        _initialActivationSuppressionPending = !activate;
        if (!Visible)
        {
            Show(owner);
        }

        if (activate && Visible && WindowState != FormWindowState.Minimized)
        {
            BringToFront();
            Activate();
            _detailsButton.Focus();
        }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible)
        {
            ResetMeasuredTransferRate();
        }
    }

    /// <summary>Refreshes the displayed task. Call from the UI thread with the newest snapshot.</summary>
    internal void UpdateTask(TransferQueueTaskView task, int waitingCount, int runningCount)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (waitingCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(waitingCount));
        }
        if (runningCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(runningCount));
        }
        if (InvokeRequired)
        {
            if (IsHandleCreated && !IsDisposed && !Disposing)
            {
                try
                {
                    BeginInvoke((Action)(() => UpdateTask(task, waitingCount, runningCount)));
                }
                catch (InvalidOperationException)
                {
                    // The owner may close the compact view between the snapshot and this post.
                }
            }
            return;
        }
        if (_allowPermanentClose || IsDisposed || Disposing)
        {
            return;
        }

        _visibleTask = task;
        _operationLabel.Text = UiText.Format("dialog.transfer_progress.operation_status", GetOperationDisplayName(task.OperationName), GetStatusText(task.Status));
        _sourceLabel.Text = UiText.Format("dialog.transfer_progress.source", task.SourceSummary);
        _sourceLabel.Tag = task.SourceSummary;
        _destinationLabel.Text = UiText.Format("dialog.transfer_progress.destination", task.DestinationDirectory);
        _destinationLabel.Tag = task.DestinationDirectory;
        string currentPath = string.IsNullOrWhiteSpace(task.CurrentPath) ? UiText.Get("dialog.transfer_progress.preparing_next_item") : task.CurrentPath;
        _phaseLabel.Text = UiText.Format("dialog.transfer_progress.phase", GetPhaseText(task.Phase));
        _phaseLabel.Tag = task.Phase;
        UpdateCurrentFileProgress(task, currentPath);
        _queueCountsLabel.Text = UiText.Format("dialog.transfer_progress.queue_counts", runningCount, waitingCount);
        UpdateMeasuredTransferRate(task);
        UpdateProgress(task);

        _cancelButton.Enabled = task.Status is TransferQueueTaskStatus.Queued or TransferQueueTaskStatus.Running
            && task.Phase != TransferQueueProgressPhase.Canceling;
    }

    /// <summary>Closes this transient view after the queue finishes, without suppressing presentation.</summary>
    internal void CloseForQueueFinished()
    {
        if (IsDisposed)
        {
            return;
        }
        _allowPermanentClose = true;
        Close();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            if (_visibleTask is { Status: TransferQueueTaskStatus.Running } task
                && task.Phase != TransferQueueProgressPhase.Canceling)
            {
                _stopForEscape(task.Id, task.Attempt);
                return true;
            }
            HideAndReturnFocus();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_allowPermanentClose)
        {
            e.Cancel = true;
            HideAndReturnFocus();
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _operationFont.Dispose();
        }
        base.Dispose(disposing);
    }

    private void UpdateProgress(TransferQueueTaskView task)
    {
        if (task.TaskTotalBytes is > 0 && task.TaskBytes is { } taskBytes)
        {
            long total = task.TaskTotalBytes.Value;
            long current = Math.Clamp(taskBytes, 0, total);
            double percent = Math.Clamp((double)current * 100d / total, 0d, 100d);
            _progressLabel.Text = AppendMeasuredSpeed(
                UiText.Format("dialog.transfer_progress.transferred_amount", FormatBytes(current), FormatBytes(total), percent));
            _progressBar.Visible = true;
            _progressBar.Style = ProgressBarStyle.Continuous;
            _progressBar.MarqueeAnimationSpeed = 0;
            _progressBar.Value = (int)Math.Clamp(Math.Round((double)current * _progressBar.Maximum / total), 0d, _progressBar.Maximum);
            return;
        }

        if (task.TaskBytes is { } acquiredBytes)
        {
            string totalText = task.TaskTotalBytes is > 0
                ? FormatBytes(task.TaskTotalBytes.Value)
                : UiText.Get("dialog.transfer_progress.total_unknown");
            _progressLabel.Text = AppendMeasuredSpeed(
                UiText.Format("dialog.transfer_progress.verified_transferred_amount", FormatBytes(acquiredBytes), totalText));
            SetIndeterminateProgress();
            return;
        }

        string unknownTotalText = task.TaskTotalBytes is > 0
            ? UiText.Format("dialog.transfer_progress.total_known_unmeasured", FormatBytes(task.TaskTotalBytes.Value))
            : UiText.Get("dialog.transfer_progress.amounts_unmeasured");
        _progressLabel.Text = AppendMeasuredSpeed(unknownTotalText);
        SetIndeterminateProgress();
    }

    private void UpdateCurrentFileProgress(TransferQueueTaskView task, string currentPath)
    {
        bool hasCurrentFile = task.CurrentPath is not null && !string.IsNullOrWhiteSpace(task.CurrentPath);
        _currentFileProgressLabel.Visible = hasCurrentFile;
        _currentFileProgressBar.Visible = false;
        _currentFileProgressLabel.Text = hasCurrentFile ? UiText.Format("dialog.transfer_progress.current_file", currentPath) : UiText.Get("dialog.transfer_progress.current_file_empty");
        _currentFileProgressLabel.Tag = hasCurrentFile ? currentPath : null;
        _currentFileProgressBar.Style = ProgressBarStyle.Continuous;
        _currentFileProgressBar.MarqueeAnimationSpeed = 0;
        _currentFileProgressBar.Value = 0;

        if (!hasCurrentFile || task.Status != TransferQueueTaskStatus.Running)
        {
            return;
        }

        if (task.CurrentFileTotalBytes is > 0 && task.CurrentFileBytes is { } currentBytes)
        {
            long total = task.CurrentFileTotalBytes.Value;
            long current = Math.Clamp(currentBytes, 0, total);
            int progress = (int)Math.Clamp(Math.Round((double)current * _currentFileProgressBar.Maximum / total), 0d, _currentFileProgressBar.Maximum);
            int percent = Math.Clamp((int)Math.Round((double)current * 100d / total), 0, 100);
            _currentFileProgressLabel.Text = UiText.Format("dialog.transfer_progress.current_file_amount", currentPath, FormatBytes(current), FormatBytes(total), percent);
            _currentFileProgressBar.Value = progress;
            _currentFileProgressBar.Visible = true;
            return;
        }

        if (task.CurrentFilePercent is { } reportedPercent)
        {
            int percent = Math.Clamp(reportedPercent, 0, 100);
            _currentFileProgressLabel.Text = UiText.Format("dialog.transfer_progress.current_file_percent", currentPath, percent);
            _currentFileProgressBar.Value = percent * _currentFileProgressBar.Maximum / 100;
            _currentFileProgressBar.Visible = true;
            return;
        }

        if (task.CurrentFileBytes is { } knownBytes)
        {
            _currentFileProgressLabel.Text = UiText.Format("dialog.transfer_progress.current_file_total_unknown", currentPath, FormatBytes(knownBytes));
            _currentFileProgressBar.Style = ProgressBarStyle.Marquee;
            _currentFileProgressBar.MarqueeAnimationSpeed = 30;
            _currentFileProgressBar.Visible = true;
        }
    }

    private void SetIndeterminateProgress()
    {
        _progressBar.Visible = true;
        _progressBar.Style = ProgressBarStyle.Marquee;
        _progressBar.MarqueeAnimationSpeed = 30;
        _progressBar.Value = 0;
    }

    private void UpdateMeasuredTransferRate(TransferQueueTaskView task)
    {
        if (task.Status != TransferQueueTaskStatus.Running
            || task.Phase != TransferQueueProgressPhase.Copying
            || task.TaskBytes is not { } currentBytes
            || currentBytes < 0)
        {
            ResetMeasuredTransferRate();
            return;
        }

        long now = Stopwatch.GetTimestamp();
        if (_speedTaskId != task.Id
            || _speedAttempt != task.Attempt
            || _lastSpeedBytes is not { } previousBytes
            || currentBytes < previousBytes)
        {
            _speedTaskId = task.Id;
            _speedAttempt = task.Attempt;
            _lastSpeedBytes = currentBytes;
            _lastSpeedTimestamp = now;
            _measuredBytesPerSecond = null;
            return;
        }

        long elapsedTicks = now - _lastSpeedTimestamp;
        if (elapsedTicks < MinimumSpeedSampleIntervalTicks)
        {
            return;
        }

        _measuredBytesPerSecond = (currentBytes - previousBytes) * (double)Stopwatch.Frequency / elapsedTicks;
        _lastSpeedBytes = currentBytes;
        _lastSpeedTimestamp = now;
    }

    private string AppendMeasuredSpeed(string text)
        => _measuredBytesPerSecond is { } bytesPerSecond
            ? UiText.Format("dialog.transfer_progress.speed_suffix", text, FormatBytesPerSecond(bytesPerSecond))
            : text;

    private void ResetMeasuredTransferRate()
    {
        _speedTaskId = null;
        _speedAttempt = 0;
        _lastSpeedBytes = null;
        _lastSpeedTimestamp = 0;
        _measuredBytesPerSecond = null;
    }

    private void CancelVisibleTask()
    {
        TransferQueueTaskView? task = _visibleTask;
        if (task is null
            || task.Status is not (TransferQueueTaskStatus.Queued or TransferQueueTaskStatus.Running)
            || task.Phase == TransferQueueProgressPhase.Canceling)
        {
            return;
        }

        _cancelButton.Enabled = false;
        _cancelTask(task.Id, task.Attempt);
    }

    private void HideAndReturnFocus()
    {
        if (_hideInProgress || IsDisposed || Disposing)
        {
            return;
        }
        _hideInProgress = true;
        try
        {
            _suppressAndReturnFocus();
            Hide();
        }
        finally
        {
            _hideInProgress = false;
        }
    }

    private static Label CreateLabel(int left, int top, int width, int height, string text, Font? font = null)
        => new()
        {
            AutoSize = false,
            AutoEllipsis = true,
            Left = left,
            Top = top,
            Width = width,
            Height = height,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            Text = text,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = font ?? Control.DefaultFont
        };

    private static Button CreateButton(string text, int left, int top, int width)
        => new()
        {
            Text = text,
            Left = left,
            Top = top,
            Width = width,
            Height = 28,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            TabStop = true
        };

    private static string FormatBytes(long bytes) => FormatBinarySize(bytes);

    private static string FormatBytesPerSecond(double bytesPerSecond)
        => $"{FormatBinarySize(Math.Max(0d, bytesPerSecond))}/s";

    private static string FormatBinarySize(double bytes)
    {
        string[] units = ["B", "KiB", "MiB", "GiB", "TiB"];
        double value = Math.Max(0d, bytes);
        int unit = 0;
        while (value >= 1024d && unit < units.Length - 1)
        {
            value /= 1024d;
            unit++;
        }
        string format = unit == 0 ? "N0" : "N1";
        return $"{value.ToString(format, CultureInfo.CurrentCulture)} {units[unit]}";
    }

    private static string GetStatusText(TransferQueueTaskStatus status) => UiText.Get(status switch
    {
        TransferQueueTaskStatus.Registered => "dialog.transfer_progress.status.registered",
        TransferQueueTaskStatus.Queued => "dialog.transfer_progress.status.queued",
        TransferQueueTaskStatus.Running => "dialog.transfer_progress.status.running",
        TransferQueueTaskStatus.Succeeded => "dialog.transfer_progress.status.succeeded",
        TransferQueueTaskStatus.Partial => "dialog.transfer_progress.status.partial",
        TransferQueueTaskStatus.Failed => "dialog.transfer_progress.status.failed",
        TransferQueueTaskStatus.Canceled => "dialog.transfer_progress.status.canceled",
        TransferQueueTaskStatus.Skipped => "dialog.transfer_progress.status.skipped",
        _ => "dialog.transfer_progress.status.unknown"
    });

    private static string GetPhaseText(TransferQueueProgressPhase phase) => UiText.Get(phase switch
    {
        TransferQueueProgressPhase.Registered => "dialog.transfer_progress.phase.registered",
        TransferQueueProgressPhase.Queued => "dialog.transfer_progress.phase.queued",
        TransferQueueProgressPhase.Preparing => "dialog.transfer_progress.phase.preparing",
        TransferQueueProgressPhase.Copying => "dialog.transfer_progress.phase.transferring",
        TransferQueueProgressPhase.Verifying => "dialog.transfer_progress.phase.verifying",
        TransferQueueProgressPhase.Finalizing => "dialog.transfer_progress.phase.finalizing",
        TransferQueueProgressPhase.FinalizingMove => "dialog.transfer_progress.phase.finalizing_move",
        TransferQueueProgressPhase.Canceling => "dialog.transfer_progress.phase.canceling",
        TransferQueueProgressPhase.Completed => "dialog.transfer_progress.phase.completed",
        TransferQueueProgressPhase.Canceled => "dialog.transfer_progress.phase.canceled",
        _ => "dialog.transfer_progress.phase.processing"
    });

    private static string GetOperationDisplayName(string operationName) => operationName switch
    {
        "移動" => UiText.Get("dialog.transfer_registration.move_name"),
        "コピー" => UiText.Get("dialog.transfer_registration.copy_name"),
        _ => operationName
    };
}
