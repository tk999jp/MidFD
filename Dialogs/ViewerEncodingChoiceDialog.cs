using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using MidFD.Runtime;
using MidFD.Services;

namespace MidFD.Dialogs;

/// <summary>Compact explicit encoding choice for the text viewer. L-key cycling remains a separate legacy shortcut.</summary>
internal sealed class ViewerEncodingChoiceDialog : Form
{
    private sealed record EncodingOption(ViewerEncodingPreference Preference, string Label)
    {
        public override string ToString() => Label;
    }

    private readonly ComboBox _encoding = new() { DropDownStyle = ComboBoxStyle.DropDownList };

    public ViewerEncodingPreference SelectedPreference
        => (_encoding.SelectedItem as EncodingOption)?.Preference ?? ViewerEncodingPreference.Auto;

    public ViewerEncodingChoiceDialog(ViewerEncodingPreference selected)
    {
        Text = UiText.Get("dialog.viewer_encoding.title");
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(340, 112);

        var label = new Label
        {
            Text = UiText.Get("dialog.viewer_encoding.label"),
            AutoSize = true,
            Location = new Point(12, 16)
        };
        _encoding.SetBounds(112, 12, 214, 25);
        _encoding.Items.AddRange(BuildOptions());
        _encoding.SelectedItem = _encoding.Items.Cast<EncodingOption>()
            .FirstOrDefault(option => option.Preference == selected)
            ?? _encoding.Items.Cast<EncodingOption>().First();

        var accept = new Button
        {
            Text = UiText.Get("common.ok"),
            DialogResult = DialogResult.OK,
            AutoSize = true
        };
        accept.SetBounds(158, 66, 78, 28);
        var cancel = new Button
        {
            Text = UiText.Get("common.cancel"),
            DialogResult = DialogResult.Cancel,
            AutoSize = true
        };
        cancel.SetBounds(244, 66, 82, 28);

        Controls.AddRange([label, _encoding, accept, cancel]);
        AcceptButton = accept;
        CancelButton = cancel;
    }

    public static bool TryChoose(
        IWin32Window owner,
        ViewerEncodingPreference current,
        out ViewerEncodingPreference selected)
    {
        using var dialog = new ViewerEncodingChoiceDialog(current);
        if (dialog.ShowDialog(owner) == DialogResult.OK)
        {
            selected = dialog.SelectedPreference;
            return true;
        }
        selected = current;
        return false;
    }

    private static EncodingOption[] BuildOptions() =>
    [
        new(ViewerEncodingPreference.Auto, UiText.Get("dialog.viewer_encoding.auto")),
        new(ViewerEncodingPreference.Utf8, "UTF-8"),
        new(ViewerEncodingPreference.ShiftJis, UiText.Get("dialog.viewer_encoding.cp932")),
        new(ViewerEncodingPreference.Utf16Le, UiText.Get("dialog.viewer_encoding.utf16_le")),
        new(ViewerEncodingPreference.Utf16Be, UiText.Get("dialog.viewer_encoding.utf16_be")),
        new(ViewerEncodingPreference.Windows1252, UiText.Get("dialog.viewer_encoding.windows1252")),
        new(ViewerEncodingPreference.Windows1251, UiText.Get("dialog.viewer_encoding.windows1251")),
        new(ViewerEncodingPreference.Gbk, UiText.Get("dialog.viewer_encoding.gbk")),
        new(ViewerEncodingPreference.Gb18030, UiText.Get("dialog.viewer_encoding.gb18030")),
        new(ViewerEncodingPreference.Big5, UiText.Get("dialog.viewer_encoding.big5")),
        new(ViewerEncodingPreference.Cp949, UiText.Get("dialog.viewer_encoding.cp949"))
    ];
}
