using System;
using System.Drawing;
using System.Windows.Forms;
using MidFD.Helpers;
using MidFD.Models;
using MidFD.Services;

namespace MidFD.Dialogs;

public sealed class ArchiveTextPreviewForm : Form
{
    private readonly RichTextBox _textBox;

    public ArchiveTextPreviewForm(string title, string content)
        : this(title, content, null, null, null)
    {
    }

    internal ArchiveTextPreviewForm(
        string title,
        string content,
        Func<string, ExternalUrlLaunchResult>? launchExternalUrl,
        Func<string, bool>? dispatchCopySelection,
        Action<IWin32Window?, string>? showCopyErrorDialogHandler = null)
    {
        Text = UiText.Format("dialog.archive_text_preview.title", title);
        ClientSize = new Size(720, 560);
        MinimumSize = new Size(480, 320);
        StartPosition = FormStartPosition.Manual;
        MinimizeBox = false;
        ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.Sizable;

        _textBox = new RichTextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            DetectUrls = true,
            ShortcutsEnabled = true,
            WordWrap = false,
            ScrollBars = RichTextBoxScrollBars.Both,
            BackColor = MidFDColors.ViewerBack,
            ForeColor = MidFDColors.ViewerFore,
            Font = new Font("Consolas", 10F),
            Text = NormalizeNewlinesForTextBox(content),
            BorderStyle = BorderStyle.None
        };

        // テキスト選択が青くハイライトされるのを抑止
        _textBox.SelectionStart = 0;
        _textBox.SelectionLength = 0;
        _textBox.TabStop = true;
        _textBox.TabIndex = 0;

        Controls.Add(_textBox);
        TextPreviewInteractionHelper.Attach(
            _textBox,
            dialogOwner: this,
            showErrorDialog: true,
            launchExternalUrl: launchExternalUrl,
            dispatchCopySelection: dispatchCopySelection,
            showErrorDialogHandler: showCopyErrorDialogHandler);

        // Esc, Q, Enter キーでフォームを閉じる。Tab, F6 キーは閉じることなく一覧へフォーカスを戻す。
        KeyDown += (sender, e) =>
        {
            if (e.KeyCode == Keys.Escape || e.KeyCode == Keys.Q || e.KeyCode == Keys.Enter)
            {
                Close();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.F6 || e.KeyCode == Keys.Tab)
            {
                if (Owner is ArchiveListDialog dialog)
                {
                    dialog.FocusListView();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
            }
        };

        _textBox.KeyDown += (sender, e) =>
        {
            if (e.KeyCode == Keys.Escape || e.KeyCode == Keys.Q || e.KeyCode == Keys.Enter)
            {
                Close();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.F6 || e.KeyCode == Keys.Tab)
            {
                if (Owner is ArchiveListDialog dialog)
                {
                    dialog.FocusListView();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
            }
        };

        KeyPreview = true;
    }

    public RichTextBox TextBox => _textBox;

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if ((keyData & Keys.KeyCode) == Keys.Tab)
        {
            if (Owner is ArchiveListDialog dialog)
            {
                dialog.FocusListView();
                return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    public void SetContent(string title, string text)
    {
        Text = UiText.Format("dialog.archive_text_preview.title", title);
        _textBox.Text = NormalizeNewlinesForTextBox(text);
        _textBox.SelectionStart = 0;
        _textBox.SelectionLength = 0;
    }

    private static string NormalizeNewlinesForTextBox(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return text
            .Replace("\r\n", "\n")
            .Replace("\r", "\n")
            .Replace("\n", Environment.NewLine);
    }
}
