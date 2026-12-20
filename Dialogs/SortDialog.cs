using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

using MidFD.Services;

namespace MidFD.Dialogs;

public static class SortDialog
{
    private enum SortKey
    {
        Name,
        Ext,
        Size,
        Date
    }

    public record SortResult(string Kind, bool Ascending);

    public static SortResult? Show(string currentKind, bool currentAscending)
    {
        using Form form = new()
        {
            ClientSize = new Size(420, 290),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            Text = UiText.Get("dialog.sort.title"),
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            KeyPreview = true,
            AutoScaleMode = AutoScaleMode.Font
        };

        Label lblHeader = new()
        {
            Text = UiText.Get("dialog.sort.choose_criteria"),
            TextAlign = ContentAlignment.MiddleCenter,
            Dock = DockStyle.Top,
            Height = 40,
            Font = new Font("Meiryo UI", 9F, FontStyle.Bold)
        };
        Panel pnlLine = new() { Dock = DockStyle.Top, Height = 1, BackColor = Color.LightGray };

        int outerMargin = 12;
        GroupBox grpKind = new()
        {
            Text = UiText.Get("dialog.sort.criteria"),
            Left = outerMargin,
            Top = lblHeader.Bottom + 12,
            Width = 240,
            Height = 100,
            Font = new Font("Meiryo UI", 9F)
        };

        RadioButton rbName = new() { Text = UiText.Get("dialog.sort.name"), Left = 12, Top = 24, Width = 100, AutoSize = true };
        RadioButton rbExt = new() { Text = UiText.Get("dialog.sort.extension"), Left = 120, Top = 24, Width = 100, AutoSize = true };
        RadioButton rbSize = new() { Text = UiText.Get("dialog.sort.size"), Left = 12, Top = 56, Width = 100, AutoSize = true };
        RadioButton rbDate = new() { Text = UiText.Get("dialog.sort.date"), Left = 120, Top = 56, Width = 100, AutoSize = true };
        grpKind.Controls.AddRange(new Control[] { rbName, rbExt, rbSize, rbDate });

        GroupBox grpOrder = new()
        {
            Text = UiText.Get("dialog.sort.order"),
            Left = grpKind.Right + 12,
            Top = grpKind.Top,
            Width = 144,
            Height = grpKind.Height,
            Font = new Font("Meiryo UI", 9F)
        };

        RadioButton rbAsc = new() { Text = UiText.Get("dialog.sort.ascending"), Left = 12, Top = 24, Width = 120, AutoSize = true };
        RadioButton rbDesc = new() { Text = UiText.Get("dialog.sort.descending"), Left = 12, Top = 56, Width = 120, AutoSize = true };
        grpOrder.Controls.AddRange(new Control[] { rbAsc, rbDesc });

        GroupBox grpDateKind = new()
        {
            Text = UiText.Get("dialog.sort.date_type"),
            Left = outerMargin,
            Top = grpKind.Bottom + 10,
            Width = form.ClientSize.Width - (outerMargin * 2),
            Height = 68,
            Font = new Font("Meiryo UI", 9F)
        };

        ComboBox cmbDateKind = new()
        {
            Left = 14,
            Top = 28,
            Width = grpDateKind.Width - 28,
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        cmbDateKind.Items.AddRange(new object[]
        {
            UiText.Get("dialog.sort.date_type.modified"),
            UiText.Get("dialog.sort.date_type.created"),
            UiText.Get("dialog.sort.date_type.accessed")
        });
        grpDateKind.Controls.Add(cmbDateKind);

        Button btnOk = new() { Text = UiText.Get("dialog.sort.ok"), DialogResult = DialogResult.OK };
        Button btnCancel = new() { Text = UiText.Get("dialog.sort.cancel"), DialogResult = DialogResult.Cancel };

        form.Controls.AddRange(new Control[] { grpKind, grpOrder, grpDateKind, btnOk, btnCancel, pnlLine, lblHeader });

        FileOperationDialogLayoutHelper.ApplyModernBottomActionRow(
            form,
            new[] { btnOk, btnCancel },
            grpDateKind.Bottom,
            buttonGap: 8,
            contentGap: 16);

        form.AcceptButton = btnOk;
        form.CancelButton = btnCancel;

        bool updatingSelection = false;

        SortKey currentKey = currentKind switch
        {
            "Ext" => SortKey.Ext,
            "Size" => SortKey.Size,
            "Date" or "DateCreated" or "DateAccessed" => SortKey.Date,
            _ => SortKey.Name
        };

        cmbDateKind.SelectedIndex = currentKind switch
        {
            "DateCreated" => 1,
            "DateAccessed" => 2,
            _ => 0
        };

        void UpdateDateKindEnabled()
        {
            cmbDateKind.Enabled = rbDate.Checked;
        }

        void SelectSortKey(SortKey key)
        {
            if (updatingSelection)
                return;

            try
            {
                updatingSelection = true;
                rbName.Checked = key == SortKey.Name;
                rbExt.Checked = key == SortKey.Ext;
                rbSize.Checked = key == SortKey.Size;
                rbDate.Checked = key == SortKey.Date;
                UpdateDateKindEnabled();
            }
            finally
            {
                updatingSelection = false;
            }
        }

        void SelectOrder(bool ascending)
        {
            if (updatingSelection)
                return;

            try
            {
                updatingSelection = true;
                rbAsc.Checked = ascending;
                rbDesc.Checked = !ascending;
            }
            finally
            {
                updatingSelection = false;
            }
        }

        string GetSelectedSortKind()
        {
            if (rbExt.Checked)
                return "Ext";
            if (rbSize.Checked)
                return "Size";
            if (rbDate.Checked)
            {
                return cmbDateKind.SelectedIndex switch
                {
                    1 => "DateCreated",
                    2 => "DateAccessed",
                    _ => "Date"
                };
            }

            return "Name";
        }

        void SortKeyRadio_CheckedChanged(object? sender, EventArgs e)
        {
            if (updatingSelection)
                return;

            if (sender is not RadioButton radio || !radio.Checked)
                return;

            if (radio == rbExt)
                SelectSortKey(SortKey.Ext);
            else if (radio == rbSize)
                SelectSortKey(SortKey.Size);
            else if (radio == rbDate)
                SelectSortKey(SortKey.Date);
            else
                SelectSortKey(SortKey.Name);
        }

        void OrderRadio_CheckedChanged(object? sender, EventArgs e)
        {
            if (updatingSelection)
                return;

            if (sender is not RadioButton radio || !radio.Checked)
                return;

            SelectOrder(radio == rbAsc);
        }

        rbName.CheckedChanged += SortKeyRadio_CheckedChanged;
        rbExt.CheckedChanged += SortKeyRadio_CheckedChanged;
        rbSize.CheckedChanged += SortKeyRadio_CheckedChanged;
        rbDate.CheckedChanged += SortKeyRadio_CheckedChanged;
        rbAsc.CheckedChanged += OrderRadio_CheckedChanged;
        rbDesc.CheckedChanged += OrderRadio_CheckedChanged;

        SelectSortKey(currentKey);
        SelectOrder(currentAscending);
        UpdateDateKindEnabled();

        form.KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                btnOk.PerformClick();
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Escape)
            {
                btnCancel.PerformClick();
                e.Handled = true;
            }
        };

        form.Shown += (s, e) =>
        {
            RadioButton? focused = new[] { rbName, rbExt, rbSize, rbDate }.FirstOrDefault(r => r.Checked) ?? rbName;
            focused.Focus();
        };

        if (form.ShowDialog() == DialogResult.OK)
        {
            return new SortResult(GetSelectedSortKind(), rbAsc.Checked);
        }

        return null;
    }
}
