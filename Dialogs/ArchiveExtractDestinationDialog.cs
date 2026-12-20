using System.Drawing;
using MidFD.Helpers;
using MidFD.Models;
using MidFD.Services;

namespace MidFD.Dialogs;

public sealed class ArchiveExtractDestinationDialog : Form
{
    private readonly string _resolveBaseDirectory;
    private readonly string _archiveDisplayName;
    private readonly IReadOnlyList<string>? _archivePaths;
    private readonly string? _targetSummary;
    private readonly QuickAccessStore? _quickAccessStore;
    private readonly TextBox _pathTextBox;
    private readonly RadioButton _createFolderRadio;
    private readonly RadioButton _directExtractRadio;
    private readonly TextBox _destinationPreviewTextBox;

    public ArchiveExtractDestinationOptions? Result { get; private set; }

    public ArchiveExtractDestinationDialog(
        string defaultDirectory,
        string archiveDisplayName,
        bool allowCreateFolder,
        QuickAccessStore? quickAccessStore = null,
        IReadOnlyList<string>? archivePaths = null,
        string? targetSummary = null)
    {
        _resolveBaseDirectory = defaultDirectory;
        _archiveDisplayName = archiveDisplayName;
        _archivePaths = archivePaths;
        _targetSummary = targetSummary;
        _quickAccessStore = quickAccessStore;

        Text = UiText.Get("dialog.archive_extract_destination.title");
        ClientSize = new Size(760, 430);
        MinimumSize = new Size(640, 400);
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = true;
        AutoScaleMode = AutoScaleMode.Font;

        var root = new TableLayoutPanel
        {
            Name = "ArchiveExtractDestinationRoot",
            Dock = DockStyle.Fill,
            Padding = new Padding(14),
            ColumnCount = 1,
            RowCount = 4
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 52));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 48));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 96));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        Controls.Add(root);

        var archiveGroup = new GroupBox
        {
            Text = UiText.Get("dialog.archive_extract_destination.archive_group"),
            Dock = DockStyle.Fill,
            Padding = new Padding(10)
        };
        var archiveSummary = new Label
        {
            Name = "ArchiveSummaryLabel",
            Dock = DockStyle.Fill,
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft,
            Text = BuildArchiveSummary(archiveDisplayName, _archivePaths, _targetSummary)
        };
        archiveGroup.Controls.Add(archiveSummary);
        root.Controls.Add(archiveGroup, 0, 0);

        var destinationGroup = new GroupBox
        {
            Text = UiText.Get("dialog.archive_extract_destination.destination_group"),
            Dock = DockStyle.Fill,
            Padding = new Padding(10)
        };
        var destinationLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 3
        };
        destinationLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        destinationLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108));
        destinationLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108));
        destinationLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108));
        destinationLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        destinationLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        destinationLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var pathLabel = new Label
        {
            Text = UiText.Get("dialog.archive_extract_destination.parent_folder"),
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };
        destinationLayout.Controls.Add(pathLabel, 0, 0);
        destinationLayout.SetColumnSpan(pathLabel, 4);
        _pathTextBox = new TextBox
        {
            Name = "DestinationPathTextBox",
            Dock = DockStyle.Fill,
            Text = defaultDirectory,
            TabIndex = 0
        };
        destinationLayout.Controls.Add(_pathTextBox, 0, 1);
        var quickAccessButton = CreateButton("QuickAccessButton", UiText.Get("dialog.archive_extract_destination.quick_access"), _quickAccessStore is not null);
        quickAccessButton.Click += (_, _) => SelectQuickAccessDestination();
        destinationLayout.Controls.Add(quickAccessButton, 1, 1);
        var browseButton = CreateButton("BrowseFolderButton", UiText.Get("dialog.archive_extract_destination.browse"), true);
        browseButton.Click += (_, _) => BrowseDestinationDirectory();
        destinationLayout.Controls.Add(browseButton, 2, 1);
        var treeButton = CreateButton("BrowseTreeButton", UiText.Get("dialog.archive_extract_destination.tree"), true);
        treeButton.Click += (_, _) => BrowseDestinationDirectoryFromTree();
        destinationLayout.Controls.Add(treeButton, 3, 1);
        _destinationPreviewTextBox = new TextBox
        {
            Name = "DestinationPreviewTextBox",
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = false,
            BorderStyle = BorderStyle.None,
            TabStop = false,
            ForeColor = SystemColors.GrayText,
            BackColor = SystemColors.Control
        };
        destinationLayout.Controls.Add(_destinationPreviewTextBox, 0, 2);
        destinationLayout.SetColumnSpan(_destinationPreviewTextBox, 4);
        destinationGroup.Controls.Add(destinationLayout);
        root.Controls.Add(destinationGroup, 0, 1);

        var modeGroup = new GroupBox
        {
            Text = UiText.Get("dialog.archive_extract_destination.extract_mode"),
            Dock = DockStyle.Fill,
            Padding = new Padding(10)
        };
        var modeLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2
        };
        modeLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        modeLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        _createFolderRadio = new RadioButton
        {
            Name = "CreateArchiveFolderRadio",
            Dock = DockStyle.Fill,
            Text = UiText.Format("dialog.archive_extract_destination.create_archive_folder", archiveDisplayName),
            Checked = allowCreateFolder,
            AutoEllipsis = true,
            TabIndex = 1
        };
        _directExtractRadio = new RadioButton
        {
            Name = "DirectExtractRadio",
            Dock = DockStyle.Fill,
            Text = UiText.Get("dialog.archive_extract_destination.extract_directly"),
            Checked = !allowCreateFolder,
            TabIndex = 2
        };
        modeLayout.Controls.Add(_createFolderRadio, 0, 0);
        modeLayout.Controls.Add(_directExtractRadio, 0, 1);
        modeGroup.Controls.Add(modeLayout);
        root.Controls.Add(modeGroup, 0, 2);

        var actionPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Padding = new Padding(0, 8, 0, 0)
        };
        var cancelButton = new Button
        {
            Name = "CancelButton",
            Text = UiText.Get("dialog.archive_extract_destination.cancel"),
            AutoSize = true,
            MinimumSize = new Size(96, 32),
            DialogResult = DialogResult.Cancel,
            TabIndex = 4
        };
        var okButton = new Button
        {
            Name = "ConfirmButton",
            Text = UiText.Get("dialog.archive_extract_destination.confirm"),
            AutoSize = true,
            MinimumSize = new Size(136, 32),
            DialogResult = DialogResult.None,
            TabIndex = 3
        };
        okButton.Click += (_, _) => Confirm();
        actionPanel.Controls.Add(cancelButton);
        actionPanel.Controls.Add(okButton);
        root.Controls.Add(actionPanel, 0, 3);

        _pathTextBox.TextChanged += (_, _) => UpdateDestinationPreview();
        _createFolderRadio.CheckedChanged += (_, _) => UpdateDestinationPreview();
        _directExtractRadio.CheckedChanged += (_, _) => UpdateDestinationPreview();
        UpdateDestinationPreview();

        AcceptButton = okButton;
        CancelButton = cancelButton;
        DialogKeyboardHelper.AttachOkCancelBindings(this, okButton, cancelButton);
        Shown += (_, _) => _pathTextBox.SelectAll();
        var completionController = Helpers.DirectoryPathCompletionController.Attach(_pathTextBox);
        Disposed += (_, _) => completionController.Dispose();
    }

    public static ArchiveExtractDestinationOptions? Show(
        IWin32Window owner,
        string defaultDirectory,
        string archiveDisplayName,
        bool allowCreateFolder = true,
        QuickAccessStore? quickAccessStore = null,
        IReadOnlyList<string>? archivePaths = null,
        string? targetSummary = null)
    {
        using var dialog = new ArchiveExtractDestinationDialog(defaultDirectory, archiveDisplayName, allowCreateFolder, quickAccessStore, archivePaths, targetSummary);
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.Result : null;
    }

    internal static string BuildDestinationPreview(
        string baseDirectory,
        string archiveDisplayName,
        bool createArchiveRootDirectory,
        IReadOnlyList<string>? archivePaths = null)
    {
        string normalizedBase = Path.GetFullPath(baseDirectory.Trim().Trim('"'));
        string[] archives = archivePaths is { Count: > 0 }
            ? archivePaths.ToArray()
            : [archiveDisplayName];
        return string.Join(Environment.NewLine, archives.Select(archive =>
        {
            string destination = ArchiveExtractService.ResolveDestinationDirectory(normalizedBase, archive, createArchiveRootDirectory);
            string name = Path.GetFileName(archive);
            return string.IsNullOrWhiteSpace(name) ? destination : $"{name} → {destination}";
        }));
    }

    private static Button CreateButton(string name, string text, bool enabled) => new()
    {
        Name = name,
        Text = text,
        Dock = DockStyle.Fill,
        Margin = new Padding(3, 2, 0, 2),
        Enabled = enabled,
        AccessibleName = text,
        TabStop = true
    };

    private static string BuildArchiveSummary(string archiveDisplayName, IReadOnlyList<string>? archivePaths, string? targetSummary)
    {
        string archiveText = archivePaths switch
        {
            { Count: 1 } => archivePaths[0],
            { Count: > 1 } => UiText.Format(
                "dialog.archive_extract_destination.archive_summary_multiple",
                archivePaths.Count,
                string.Join(UiText.Get("dialog.archive_extract_destination.list_separator"), archivePaths.Take(3).Select(path => Path.GetFileName(path))),
                archivePaths.Count > 3 ? " …" : string.Empty),
            _ => archiveDisplayName
        };
        return string.IsNullOrWhiteSpace(targetSummary)
            ? UiText.Format("dialog.archive_extract_destination.archive_summary", archiveText)
            : UiText.Format("dialog.archive_extract_destination.archive_summary_with_target", archiveText, targetSummary);
    }

    private void SelectQuickAccessDestination()
    {
        if (_quickAccessStore is null) return;
        string? selected = QuickAccessDialog.SelectDestination(this, _quickAccessStore, ResolveCurrentDirectory());
        if (selected is not null) _pathTextBox.Text = selected;
    }

    private void BrowseDestinationDirectory()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = UiText.Get("dialog.archive_extract_destination.select_parent_folder"),
            SelectedPath = ResolveCurrentDirectory(),
            ShowNewFolderButton = true
        };
        if (dialog.ShowDialog(this) == DialogResult.OK) _pathTextBox.Text = dialog.SelectedPath;
    }

    private void BrowseDestinationDirectoryFromTree()
    {
        string? selected = TreeDialog.Show(ResolveCurrentDirectory());
        if (!string.IsNullOrWhiteSpace(selected)) _pathTextBox.Text = selected;
    }

    private string ResolveCurrentDirectory()
    {
        string path = _pathTextBox.Text.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(path)) return _resolveBaseDirectory;
        try { return Path.GetFullPath(path); }
        catch { return _resolveBaseDirectory; }
    }

    private void UpdateDestinationPreview()
    {
        string path = _pathTextBox.Text.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(path))
        {
            _destinationPreviewTextBox.Text = UiText.Get("dialog.archive_extract_destination.enter_destination_folder");
            return;
        }

        try
        {
            string baseDirectory = Path.IsPathRooted(path)
                ? Path.GetFullPath(path)
                : Path.GetFullPath(Path.Combine(_resolveBaseDirectory, path));
            string destinations = BuildDestinationPreview(baseDirectory, _archiveDisplayName, _createFolderRadio.Checked, _archivePaths);
            _destinationPreviewTextBox.Text = UiText.Format("dialog.archive_extract_destination.destination_candidates", destinations);
        }
        catch
        {
            _destinationPreviewTextBox.Text = UiText.Get("dialog.archive_extract_destination.check_destination_path");
        }
    }

    private void Confirm()
    {
        string trimmed = _pathTextBox.Text.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            System.Media.SystemSounds.Beep.Play();
            _pathTextBox.Focus();
            return;
        }

        try
        {
            string resolvedBase = Path.IsPathRooted(trimmed)
                ? Path.GetFullPath(trimmed)
                : Path.GetFullPath(Path.Combine(_resolveBaseDirectory, trimmed));
            Result = new ArchiveExtractDestinationOptions
            {
                BaseDirectory = resolvedBase,
                CreateArchiveRootDirectory = _createFolderRadio.Checked
            };
            DialogResult = DialogResult.OK;
            Close();
        }
        catch
        {
            System.Media.SystemSounds.Beep.Play();
            _pathTextBox.Focus();
        }
    }
}
