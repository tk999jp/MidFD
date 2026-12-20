using System.Drawing;
using MidFD.Commands;
using System.Windows.Forms;
using MidFD.Models;
using MidFD.Services;

namespace MidFD.Dialogs;

public sealed class HashResultDialog : Form
{
    private const int CompactClientHeight = 420;
    private const int ExpandedClientHeight = 600;
    private const int LogTextBoxHeight = 150;

    private readonly string _targetSummary;
    private readonly SevenZipHashAlgorithm _algorithm;
    private readonly string _output;
    private readonly IReadOnlyList<HashResultItem> _hashItems;

    private readonly ListView _hashListView;
    private readonly TextBox _outputTextBox;
    private readonly Button _toggleLogButton;
    private readonly Button _copyCsvButton;
    private readonly ContextMenuStrip _hashListContextMenu;
    private readonly ToolStripMenuItem _copyHashMenuItem;
    private readonly Control? _bottomActionRow;
    private readonly int _logTop;
    private readonly Func<string, CommandExecutionContext, bool>? _executeCommand;

    public HashResultDialog(string targetSummary, SevenZipHashAlgorithm algorithm, string output,
        Func<string, CommandExecutionContext, bool>? executeCommand = null)
    {
        _targetSummary = targetSummary;
        _algorithm = algorithm;
        _output = output;
        _executeCommand = executeCommand;
        _hashItems = HashResultParser.Parse(output, algorithm);

        Text = UiText.Get("dialog.hash_result.title");
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = true;
        ClientSize = new Size(720, CompactClientHeight);
        MinimumSize = new Size(520, 320);
        AutoScaleMode = AutoScaleMode.Font;

        int currentTop = 16;
        int contentWidth = ClientSize.Width - 32;

        var targetLabel = new Label
        {
            Text = UiText.Format("dialog.hash_result.target", _targetSummary),
            Left = 16,
            Top = currentTop,
            Width = contentWidth,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            AutoSize = false
        };
        targetLabel.Height = FileOperationDialogLayoutHelper.MeasureLabelHeight(targetLabel, targetLabel.Width, 24);
        Controls.Add(targetLabel);
        currentTop = targetLabel.Bottom + 4;

        var algoLabel = new Label
        {
            Text = UiText.Format("dialog.hash_result.algorithm", GetAlgorithmLabel(_algorithm)),
            Left = 16,
            Top = currentTop,
            Width = contentWidth,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            AutoSize = false,
            Height = 20
        };
        Controls.Add(algoLabel);
        currentTop = algoLabel.Bottom + 8;

        var listLabel = new Label
        {
            Text = UiText.Get("dialog.hash_result.list_label"),
            Left = 16,
            Top = currentTop,
            Width = 120,
            Height = 20
        };
        Controls.Add(listLabel);
        currentTop = listLabel.Bottom + 4;

        _hashListView = new ListView
        {
            Left = 16,
            Top = currentTop,
            Width = contentWidth,
            Height = 170,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
            HideSelection = false,
            MultiSelect = false
        };
        _hashListView.Columns.Add(UiText.Get("dialog.hash_result.column_target"), 220);
        _hashListView.Columns.Add(UiText.Get("dialog.hash_result.column_algorithm"), 100);
        _hashListView.Columns.Add(UiText.Get("dialog.hash_result.column_hash"), Math.Max(260, contentWidth - 324));
        _hashListView.SelectedIndexChanged += (_, _) => UpdateCopyCommandsState();
        _hashListView.DoubleClick += (_, _) => CopySelectedHashOrShowInfo();
        _hashListView.KeyDown += HashListView_KeyDown;
        _hashListView.MouseUp += HashListView_MouseUp;

        if (_hashItems.Count > 0)
        {
            foreach (var item in _hashItems)
            {
                var row = new ListViewItem(item.Target);
                row.SubItems.Add(item.Algorithm);
                row.SubItems.Add(item.HashValue);
                _hashListView.Items.Add(row);
            }

            _hashListView.Items[0].Selected = true;
            _hashListView.Items[0].Focused = true;
        }
        else
        {
            var row = new ListViewItem(UiText.Get("dialog.hash_result.no_hashes"));
            row.SubItems.Add("-");
            row.SubItems.Add("-");
            _hashListView.Items.Add(row);
        }

        Controls.Add(_hashListView);
        currentTop = _hashListView.Bottom + 8;

        _copyCsvButton = new Button
        {
            Text = UiText.Get("dialog.hash_result.copy_all_csv"),
            Width = 130,
            Height = 30,
            Left = 16,
            Top = currentTop,
            Anchor = AnchorStyles.Top | AnchorStyles.Left
        };
        _copyCsvButton.Click += (_, _) => CopyAllAsCsvOrShowInfo();
        Controls.Add(_copyCsvButton);

        _toggleLogButton = new Button
        {
            Text = UiText.Get("dialog.hash_result.show_details"),
            Width = 120,
            Height = 30,
            Left = ClientSize.Width - 136,
            Top = currentTop,
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        _toggleLogButton.Click += (_, _) => ToggleLogVisibility();
        Controls.Add(_toggleLogButton);
        currentTop = _copyCsvButton.Bottom + 8;
        _logTop = currentTop;

        _outputTextBox = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            Font = new Font("Consolas", 9f),
            Left = 16,
            Top = _logTop,
            Width = contentWidth,
            Height = LogTextBoxHeight,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            Text = _output.Replace("\r\n", "\n").Replace("\n", Environment.NewLine),
            Visible = false
        };
        Controls.Add(_outputTextBox);

        var copyAllButton = new Button
        {
            Text = UiText.Get("dialog.hash_result.copy_result"),
            Width = 120,
            Height = 30
        };
        copyAllButton.Click += (_, _) =>
        {
            if (!string.IsNullOrEmpty(_outputTextBox.Text))
            {
                DispatchCopy(HashResultCopyFormat.Log);
            }
        };

        var closeButton = new Button
        {
            Text = UiText.Get("dialog.hash_result.close"),
            Width = 100,
            Height = 30,
            DialogResult = DialogResult.OK
        };

        Controls.Add(copyAllButton);
        Controls.Add(closeButton);

        _copyHashMenuItem = new ToolStripMenuItem(UiText.Get("dialog.hash_result.copy_hash"));
        _copyHashMenuItem.Click += (_, _) => CopySelectedHashOrShowInfo();
        _hashListContextMenu = new ContextMenuStrip();
        _hashListContextMenu.Items.Add(_copyHashMenuItem);

        _bottomActionRow = FileOperationDialogLayoutHelper.ApplyModernBottomActionRow(
            this,
            new[] { copyAllButton, closeButton },
            currentTop,
            buttonGap: 10,
            contentGap: 16);

        AcceptButton = closeButton;
        CancelButton = closeButton;

        Shown += (_, _) =>
        {
            _outputTextBox.SelectionStart = 0;
            _outputTextBox.SelectionLength = 0;
            _hashListView.Focus();
        };

        UpdateCopyCommandsState();
    }

    private void ToggleLogVisibility()
    {
        ApplyLogVisibility(!_outputTextBox.Visible);
    }

    private void ApplyLogVisibility(bool visible)
    {
        SuspendLayout();
        try
        {
            _outputTextBox.Visible = visible;
            _toggleLogButton.Text = UiText.Get(visible ? "dialog.hash_result.hide_details" : "dialog.hash_result.show_details");

            if (_bottomActionRow != null)
            {
                int contentBottom = _logTop + (visible ? _outputTextBox.Height : 0);
                ClientSize = new Size(ClientSize.Width, visible ? ExpandedClientHeight : CompactClientHeight);
                _bottomActionRow.Height = _bottomActionRow.PreferredSize.Height;
                _bottomActionRow.Top = contentBottom;
            }
            else
            {
                ClientSize = new Size(ClientSize.Width, visible ? ExpandedClientHeight : CompactClientHeight);
            }
        }
        finally
        {
            ResumeLayout(performLayout: true);
        }
    }

    private void UpdateCopyCommandsState()
    {
        bool canCopyHash = GetSelectedHashItem() != null;
        bool canCopyCsv = _hashItems.Count > 0;
        _copyHashMenuItem.Enabled = canCopyHash;
        _copyCsvButton.Enabled = canCopyCsv;
    }

    private void HashListView_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Control && e.Shift && e.KeyCode == Keys.C)
        {
            CopyAllAsCsvOrShowInfo();
            e.SuppressKeyPress = true;
            e.Handled = true;
            return;
        }

        if (e.Control && e.KeyCode == Keys.C)
        {
            CopySelectedHashOrShowInfo();
            e.SuppressKeyPress = true;
            e.Handled = true;
        }
    }

    private void HashListView_MouseUp(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Right)
        {
            return;
        }

        ListViewItem? hitItem = _hashListView.GetItemAt(e.X, e.Y);
        if (hitItem != null)
        {
            _hashListView.SelectedIndices.Clear();
            hitItem.Selected = true;
            hitItem.Focused = true;
        }

        UpdateCopyCommandsState();
        _hashListContextMenu.Show(_hashListView, e.Location);
    }

    private void CopySelectedHashOrShowInfo()
    {
        HashResultItem? item = GetSelectedHashItem();
        if (item != null)
        {
            DispatchCopy(HashResultCopyFormat.SelectedHash);
            return;
        }

        MessageBox.Show(this, UiText.Get("dialog.hash_result.copy_hash_unavailable"), UiText.Get("dialog.hash_result.title"), MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void CopyAllAsCsvOrShowInfo()
    {
        if (_hashItems.Count == 0)
        {
            MessageBox.Show(this, UiText.Get("dialog.hash_result.csv_unavailable"), UiText.Get("dialog.hash_result.title"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        DispatchCopy(HashResultCopyFormat.Csv);
    }

    private bool DispatchCopy(HashResultCopyFormat format)
    {
        return _executeCommand?.Invoke(CommandIds.ArchiveHashResultCopy, new CommandExecutionContext
        {
            Scope = CommandScope.Global,
            Source = "HashResultDialog.Copy",
            HashResultCopy = new HashResultCopyContext(format,
                _hashItems.Select(item => new HashResultCopyItem(item.Target, item.Algorithm, item.HashValue)).ToArray(),
                _hashListView.SelectedIndices.Count > 0 ? _hashListView.SelectedIndices[0] : -1,
                _outputTextBox.Text)
        }) == true;
    }

    private HashResultItem? GetSelectedHashItem()
    {
        if (_hashListView.SelectedIndices.Count == 0)
        {
            return null;
        }

        int index = _hashListView.SelectedIndices[0];
        return index >= 0 && index < _hashItems.Count
            ? _hashItems[index]
            : null;
    }

    private static string GetAlgorithmLabel(SevenZipHashAlgorithm algorithm)
    {
        return algorithm switch
        {
            SevenZipHashAlgorithm.Crc32 => "CRC-32",
            SevenZipHashAlgorithm.Crc64 => "CRC-64",
            SevenZipHashAlgorithm.Sha1 => "SHA-1",
            SevenZipHashAlgorithm.Sha256 => "SHA-256",
            SevenZipHashAlgorithm.All => UiText.Get("dialog.hash_result.algorithm_all"),
            _ => algorithm.ToString()
        };
    }

}
