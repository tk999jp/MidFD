using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using MidFD.Commands;
using MidFD.Configuration;
using MidFD.Models;
using MidFD.Runtime;
using MidFD.Services;
using MidFD.Services.TrashManifestStore;

namespace MidFD.Dialogs;

public sealed class ManagedTrashDialog : Form
{
    private readonly AppSettings _settings;
    private readonly Func<string, CommandExecutionContext, CommandApplicationResult> _executeCommand;
    private readonly DataGridView _grid;
    private readonly Label _summaryLabel;
    private readonly List<Button> _mutationButtons = new();
    private readonly Button _restoreButton;
    private readonly Button _deleteButton;
    private readonly Button _recoverPendingButton;

    internal ManagedTrashDialog(
        AppSettings settings,
        Func<string, CommandExecutionContext, CommandApplicationResult> executeCommand)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _executeCommand = executeCommand ?? throw new ArgumentNullException(nameof(executeCommand));

        Text = UiText.Get("dialog.managed_trash.title");
        Size = new Size(1000, 600);
        MinimumSize = new Size(800, 450);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        KeyPreview = true;

        var rootLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(12)
        };
        rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32F));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48F));
        Controls.Add(rootLayout);

        var topPanel = new Panel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0)
        };
        rootLayout.Controls.Add(topPanel, 0, 0);

        _summaryLabel = new Label
        {
            Text = UiText.Get("dialog.managed_trash.loading"),
            Location = new Point(0, 4),
            AutoSize = true,
            Font = new Font(Font, FontStyle.Bold)
        };
        topPanel.Controls.Add(_summaryLabel);

        _grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            RowHeadersVisible = false,
            ColumnHeadersVisible = true,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
            ColumnHeadersHeight = 28,
            MultiSelect = true,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
            AutoGenerateColumns = false,
            EditMode = DataGridViewEditMode.EditProgrammatically,
            StandardTab = true,
            BackgroundColor = SystemColors.Window,
            BorderStyle = BorderStyle.Fixed3D,
            EnableHeadersVisualStyles = false
        };

        _grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(31, 78, 121);
        _grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
        _grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Color.FromArgb(31, 78, 121);
        _grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = Color.White;
        _grid.ColumnHeadersDefaultCellStyle.Font = new Font(_grid.Font, FontStyle.Bold);

        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = UiText.Get("dialog.managed_trash.column.status"),
            Name = "Availability",
            Width = 90,
            SortMode = DataGridViewColumnSortMode.NotSortable
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = UiText.Get("dialog.managed_trash.column.original_path"),
            Name = "OriginalPath",
            Width = 320,
            SortMode = DataGridViewColumnSortMode.NotSortable
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = UiText.Get("dialog.managed_trash.column.trash_path"),
            Name = "TrashPath",
            Width = 320,
            SortMode = DataGridViewColumnSortMode.NotSortable
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = UiText.Get("dialog.managed_trash.column.deleted_at"),
            Name = "DeletedTime",
            Width = 140,
            SortMode = DataGridViewColumnSortMode.NotSortable
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = UiText.Get("dialog.managed_trash.column.expires_at"),
            Name = "ExpireTime",
            Width = 140,
            SortMode = DataGridViewColumnSortMode.NotSortable
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = UiText.Get("dialog.managed_trash.column.remaining"),
            Name = "Remaining",
            Width = 80,
            SortMode = DataGridViewColumnSortMode.NotSortable
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = UiText.Get("dialog.managed_trash.column.size"),
            Name = "Size",
            Width = 90,
            SortMode = DataGridViewColumnSortMode.NotSortable
        });

        rootLayout.Controls.Add(_grid, 0, 1);

        var bottomPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            Padding = new Padding(0, 8, 0, 0)
        };
        rootLayout.Controls.Add(bottomPanel, 0, 2);

        _restoreButton = new Button { Text = UiText.Get("dialog.managed_trash.restore_selected"), Width = 110, Height = 30 };
        _restoreButton.Click += (s, e) => ExecuteSelectedRestore();
        bottomPanel.Controls.Add(_restoreButton);
        _mutationButtons.Add(_restoreButton);

        _deleteButton = new Button { Text = UiText.Get("dialog.managed_trash.delete_selected"), Width = 110, Height = 30 };
        _deleteButton.Click += (s, e) => ExecuteSelectedDelete();
        bottomPanel.Controls.Add(_deleteButton);
        _mutationButtons.Add(_deleteButton);

        var btnEmpty = new Button { Text = UiText.Get("dialog.managed_trash.empty"), Width = 110, Height = 30 };
        btnEmpty.Click += (s, e) => ExecuteEmptyTrash();
        bottomPanel.Controls.Add(btnEmpty);
        _mutationButtons.Add(btnEmpty);

        var btnCleanMissing = new Button { Text = UiText.Get("dialog.managed_trash.clean_missing"), Width = 120, Height = 30 };
        btnCleanMissing.Click += (s, e) => ExecuteCleanMissing();
        bottomPanel.Controls.Add(btnCleanMissing);
        _mutationButtons.Add(btnCleanMissing);

        _recoverPendingButton = new Button { Text = "復旧保留 (0)", Width = 130, Height = 30, Enabled = false };
        _recoverPendingButton.Click += (s, e) => ExecuteRecoverPending();
        bottomPanel.Controls.Add(_recoverPendingButton);

        var btnRefresh = new Button { Text = UiText.Get("dialog.managed_trash.refresh"), Width = 80, Height = 30 };
        btnRefresh.Click += (s, e) => LoadTrashRecords();
        bottomPanel.Controls.Add(btnRefresh);

        var btnClose = new Button { Text = UiText.Get("dialog.managed_trash.close"), DialogResult = DialogResult.Cancel, Width = 80, Height = 30 };
        btnClose.Click += (s, e) => Close();
        bottomPanel.Controls.Add(btnClose);

        CancelButton = btnClose;

        _grid.SelectionChanged += (_, _) => UpdateSelectionActions();
        Shown += (_, _) => LoadTrashRecords();
    }

    private void LoadTrashRecords()
    {
        bool available = MidFdManagedTrashService.IsAvailable;
        foreach (Button button in _mutationButtons) button.Enabled = available;
        if (!available)
        {
            _grid.Rows.Clear();
            _summaryLabel.Text = MidFdManagedTrashService.AvailabilityMessage;
            return;
        }

        try
        {
            _grid.Rows.Clear();
            var manifest = MidFdManagedTrashService.LoadManifest();
            int retentionDays = _settings.FileOperations.ManagedTrashUndoRetentionDays;

            int activeCount = 0;
            int missingCount = 0;
            int invalidCount = 0;
            long totalSize = 0;

            foreach (TrashManifestRecord record in manifest.Records)
            {
                if (record.Status != TrashRecordStatus.InTrash) continue;
                ManagedTrashRecordView view = MidFdManagedTrashService.GetRecordView(record);

                if (view.Availability == ManagedTrashRecordAvailability.Available)
                {
                    activeCount++;
                    if (!record.IsDirectory) totalSize += record.Size;
                }
                else if (view.Availability == ManagedTrashRecordAvailability.Missing) missingCount++;
                else invalidCount++;

                string sizeStr = record.IsDirectory ? UiText.Get("dialog.managed_trash.directory_size") : FormatSize(record.Size);
                string deletedTime = record.DeletedAtUtc == default || record.DeletedAtUtc == DateTime.MinValue
                    ? "-"
                    : record.DeletedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");

                string expireTimeStr = "-";
                string remainingDaysStr = "-";

                if (retentionDays > 0 && record.DeletedAtUtc != default && record.DeletedAtUtc != DateTime.MinValue)
                {
                    DateTime expireTime = record.DeletedAtUtc.ToLocalTime().AddDays(retentionDays);
                    expireTimeStr = expireTime.ToString("yyyy-MM-dd HH:mm:ss");
                    double remaining = (expireTime - DateTime.Now).TotalDays;
                    if (remaining < 0)
                    {
                        remainingDaysStr = UiText.Get("dialog.managed_trash.expired");
                    }
                    else
                    {
                        remainingDaysStr = UiText.Format("dialog.managed_trash.remaining_days", (int)Math.Ceiling(remaining));
                    }
                }
                else if (retentionDays <= 0)
                {
                    expireTimeStr = UiText.Get("dialog.managed_trash.no_expiration");
                    remainingDaysStr = UiText.Get("dialog.managed_trash.no_expiration");
                }

                int rowIndex = _grid.Rows.Add(
                    view.AvailabilityText,
                    record.OriginalPath,
                    record.TrashPath,
                    deletedTime,
                    expireTimeStr,
                    remainingDaysStr,
                    sizeStr
                );

                _grid.Rows[rowIndex].Tag = view;
            }

            string retentionText = retentionDays > 0
                ? UiText.Format("dialog.managed_trash.retention_days", retentionDays)
                : UiText.Get("dialog.managed_trash.no_expiration");
            _summaryLabel.Text = UiText.Format("dialog.managed_trash.summary", activeCount, missingCount, invalidCount, FormatSize(totalSize), retentionText);
            IReadOnlyList<ManagedTrashRecoveryRecord> pendingRecovery = MidFdManagedTrashService.GetPendingRecoveryRecords();
            _recoverPendingButton.Text = $"復旧保留 ({pendingRecovery.Count})";
            _recoverPendingButton.Enabled = available && pendingRecovery.Count > 0;
            if (pendingRecovery.Count > 0)
            {
                _summaryLabel.Text += $" / 復旧保留: {pendingRecovery.Count}";
            }
            UpdateSelectionActions();
        }
        catch (Exception ex)
        {
            MessageBox.Show(UiText.Format("dialog.managed_trash.load_failed", ex.Message), UiText.Get("dialog.managed_trash.error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void UpdateSelectionActions()
    {
        bool storeAvailable = MidFdManagedTrashService.IsAvailable;
        List<ManagedTrashRecordView> selected = _grid.SelectedRows.Cast<DataGridViewRow>()
            .Select(static row => row.Tag)
            .OfType<ManagedTrashRecordView>()
            .ToList();
        _restoreButton.Enabled = storeAvailable && selected.Count > 0 && selected.All(static view => view.CanRestore);
        _deleteButton.Enabled = storeAvailable && selected.Count > 0 && selected.All(static view => view.CanDeletePhysicalItem);
    }

    private void ExecuteSelectedRestore()
    {
        var selectedRows = _grid.SelectedRows.Cast<DataGridViewRow>().ToList();
        if (selectedRows.Count == 0)
        {
            MessageBox.Show(UiText.Get("dialog.managed_trash.select_to_restore"), UiText.Get("dialog.managed_trash.information"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var selected = selectedRows
            .Select(static row => row.Tag)
            .OfType<ManagedTrashRecordView>()
            .ToList();
        RunManagedTrashCommand(
            CommandIds.AppRestoreManagedTrash,
            ManagedTrashCommandAction.RestoreSelected,
            selected,
            "ManagedTrashDialog.Restore");
    }

    private void ExecuteSelectedDelete()
    {
        var selectedRows = _grid.SelectedRows.Cast<DataGridViewRow>().ToList();
        if (selectedRows.Count == 0)
        {
            MessageBox.Show(UiText.Get("dialog.managed_trash.select_to_delete"), UiText.Get("dialog.managed_trash.information"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var result = MessageBox.Show(
            UiText.Format("dialog.managed_trash.confirm_delete_selected", selectedRows.Count),
            UiText.Get("dialog.managed_trash.confirm_delete_title"),
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning
        );

        if (result != DialogResult.Yes) return;

        var selected = selectedRows
            .Select(static row => row.Tag)
            .OfType<ManagedTrashRecordView>()
            .ToList();
        RunManagedTrashCommand(
            CommandIds.AppDeleteManagedTrashForever,
            ManagedTrashCommandAction.DeleteSelectedForever,
            selected,
            "ManagedTrashDialog.DeleteForever");
    }

    private void ExecuteEmptyTrash()
    {
        var result = MessageBox.Show(
            UiText.Get("dialog.managed_trash.confirm_empty"),
            UiText.Get("dialog.managed_trash.confirm_empty_title"),
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning
        );

        if (result != DialogResult.Yes) return;

        RunManagedTrashCommand(
            CommandIds.AppEmptyManagedTrash,
            ManagedTrashCommandAction.Empty,
            null,
            "ManagedTrashDialog.Empty");
    }

    private void ExecuteCleanMissing()
    {
        RunManagedTrashCommand(
            CommandIds.AppCleanMissingManagedTrash,
            ManagedTrashCommandAction.CleanMissing,
            null,
            "ManagedTrashDialog.CleanMissing");
    }

    private void ExecuteRecoverPending()
    {
        IReadOnlyList<ManagedTrashRecoveryRecord> pending = MidFdManagedTrashService.GetPendingRecoveryRecords();
        if (pending.Count == 0)
        {
            MessageBox.Show("未解決の復旧保留項目はありません。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var picker = new Form
        {
            Text = "復旧保留項目の復元",
            Size = new Size(860, 400),
            MinimumSize = new Size(640, 280),
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false
        };
        var list = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = false
        };
        list.Columns.Add("状態", 90);
        list.Columns.Add("元パス", 260);
        list.Columns.Add("退避先パス", 260);
        list.Columns.Add("理由", 210);
        foreach (ManagedTrashRecoveryRecord rec in pending)
        {
            var item = new ListViewItem(rec.State.ToString()) { Tag = rec };
            item.SubItems.Add(rec.OriginalPath);
            item.SubItems.Add(rec.TrashPath);
            item.SubItems.Add(rec.LastError ?? string.Empty);
            list.Items.Add(item);
        }
        if (list.Items.Count > 0) list.Items[0].Selected = true;

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
        var closeBtn = new Button { Text = "閉じる", DialogResult = DialogResult.Cancel, Width = 80, Height = 28 };
        var recoverBtn = new Button { Text = "復元先を選んで復元...", Width = 160, Height = 28 };
        recoverBtn.Click += (_, _) =>
        {
            if (list.SelectedItems.Count == 0 || list.SelectedItems[0].Tag is not ManagedTrashRecoveryRecord selected) return;
            using var folderDialog = new FolderBrowserDialog
            {
                Description = $"復元先フォルダを選択してください。\r\n元パス: {selected.OriginalPath}\r\n退避先: {selected.TrashPath}",
                UseDescriptionForTitle = true,
                SelectedPath = Path.GetDirectoryName(selected.OriginalPath) ?? string.Empty
            };
            if (folderDialog.ShowDialog(picker) != DialogResult.OK || string.IsNullOrWhiteSpace(folderDialog.SelectedPath)) return;

            string destPath = Path.Combine(folderDialog.SelectedPath, selected.OriginalName);
            try
            {
                MidFdManagedTrashService.RecoverPendingItemToPath(selected.AttemptId, destPath);
                MessageBox.Show($"復元しました:\r\n{destPath}", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                list.Items.Remove(list.SelectedItems[0]);
                LoadTrashRecords();
                if (list.Items.Count == 0) picker.Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"復元に失敗しました（実体と記録は保持されています）:\r\n{ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        buttons.Controls.Add(closeBtn);
        buttons.Controls.Add(recoverBtn);
        picker.Controls.Add(list);
        picker.Controls.Add(buttons);
        picker.CancelButton = closeBtn;
        picker.ShowDialog(this);
    }

    private void RunManagedTrashCommand(
        string commandId,
        ManagedTrashCommandAction action,
        IReadOnlyList<ManagedTrashRecordView>? selected,
        string source)
    {
        CommandApplicationResult routed = _executeCommand(commandId, new CommandExecutionContext
        {
            Scope = CommandScope.Global,
            Source = source,
            ManagedTrash = new ManagedTrashCommandContext(action, selected)
        });
        if (!routed.Handled || routed.Effect?.ManagedTrashOperation is not { } operation)
        {
            MessageBox.Show(UiText.Get("dialog.managed_trash.command_unavailable"), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (operation.ExitStatus != FileOpExitStatus.Error)
        {
            LoadTrashRecords();
        }

        ShowManagedTrashOperationResult(action, operation);
    }

    private void ShowManagedTrashOperationResult(
        ManagedTrashCommandAction action,
        ManagedTrashOperationResult operation)
    {
        if (operation.ExitStatus != FileOpExitStatus.Success || operation.Failures.Count > 0)
        {
            string details = operation.Failures.Count == 0
                ? operation.ErrorMessage ?? UiText.Get("dialog.managed_trash.unknown_error")
                : string.Join("\r\n\r\n", operation.Failures.Take(5)
                    .Select(failure => UiText.Format("dialog.managed_trash.failure_detail", failure.ItemName, failure.Detail)));
            if (operation.Failures.Count > 5)
            {
                details += UiText.Format("dialog.managed_trash.more_failures", operation.Failures.Count - 5);
            }
            MessageBox.Show(
                UiText.Format("dialog.managed_trash.operation_partial_failure", operation.SuccessCount, operation.TotalCount, details),
                UiText.Get("dialog.managed_trash.partial_failure_title"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        string message = action switch
        {
            ManagedTrashCommandAction.RestoreSelected => UiText.Format("dialog.managed_trash.restored_count", operation.SuccessCount),
            ManagedTrashCommandAction.DeleteSelectedForever => UiText.Format("dialog.managed_trash.deleted_count", operation.SuccessCount),
            ManagedTrashCommandAction.Empty => UiText.Get("dialog.managed_trash.emptied"),
            ManagedTrashCommandAction.CleanMissing => UiText.Format("dialog.managed_trash.cleaned_count", operation.SuccessCount),
            _ => UiText.Get("dialog.managed_trash.completed")
        };
        MessageBox.Show(message, UiText.Get("dialog.managed_trash.completed_title"), MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{(bytes / 1024.0):F1} KB";
        if (bytes < 1024 * 1024 * 1024) return $"{(bytes / (1024.0 * 1024.0)):F1} MB";
        return $"{(bytes / (1024.0 * 1024.0 * 1024.0)):F1} GB";
    }
}
