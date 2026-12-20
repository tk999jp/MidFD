using System.Drawing;
using System.Text.RegularExpressions;
using MidFD.Helpers;
using MidFD.Models;
using MidFD.Services;

namespace MidFD.Dialogs;

public enum PackExistingArchiveAction
{
    Add,
    Overwrite,
    Cancel
}

public enum PackIndividualTargetMode
{
    FoldersOnly,
    FoldersAndFiles,
    FilesOnly
}

public sealed record PackDialogSubmission(
    PackRequest Request,
    PackIndividualTargetMode IndividualTargetMode);

public sealed class PackDialog : Form
{
    private const string CustomSplitValue = "__custom__";
    private static PackArchiveFormat _lastFormat = PackArchiveFormat.Zip;
    private static PackCompressionLevel _lastCompressionLevel = PackCompressionLevel.Normal;

    private readonly TextBox _outputDirectoryTextBox;
    private readonly TextBox _outputFileNameTextBox;
    private readonly ComboBox _formatComboBox;
    private readonly ComboBox _compressionComboBox;
    private readonly ComboBox _splitComboBox;
    private readonly TextBox _customSplitTextBox;
    private readonly ListBox _targetListBox;
    private readonly Label _targetSummaryLabel;
    private readonly TextBox _outputPreviewTextBox;
    private readonly Label _hintLabel;
    private readonly string _baseHintText;
    private readonly Label _outputFileNameLabel;
    private readonly Label _outputExtensionLabel;
    private readonly RadioButton _packTogetherRadio;
    private readonly RadioButton _packIndividuallyRadio;
    private readonly RadioButton _includeFilesRadio;
    private readonly RadioButton _foldersOnlyRadio;
    private readonly RadioButton _filesOnlyRadio;
    private readonly FlowLayoutPanel _individualTargetsPanel;
    private readonly string _initialDirectory;
    private readonly QuickAccessStore? _quickAccessStore;
    private readonly IReadOnlyList<string>? _targetPaths;
    private readonly Func<IWin32Window, string, PackExistingArchiveAction>? _confirmExistingArchiveOverwrite;
    private readonly bool _supportsAdvancedOptions;
    private readonly bool _hasMixedIndividualTargetTypes;
    private readonly PackIndividualTargetMode _defaultIndividualTargetMode;

    public PackRequest? Result { get; private set; }
    public PackDialogSubmission? Submission { get; private set; }

    public PackDialog(
        string initialDirectory,
        string defaultArchiveName,
        string targetSummary,
        bool canPackEachFolderIndividually,
        bool defaultPackEachFolderIndividually,
        IReadOnlyList<PackArchiveFormat> availableFormats,
        string hintText,
        Func<IWin32Window, string, PackExistingArchiveAction>? confirmExistingArchiveOverwrite = null,
        QuickAccessStore? quickAccessStore = null,
        IReadOnlyList<string>? targetPaths = null,
        bool supportsAdvancedOptions = true)
    {
        _initialDirectory = initialDirectory;
        _quickAccessStore = quickAccessStore;
        _targetPaths = targetPaths;
        _confirmExistingArchiveOverwrite = confirmExistingArchiveOverwrite;
        _supportsAdvancedOptions = supportsAdvancedOptions;
        _baseHintText = hintText;
        (bool hasFiles, bool hasFolders) = ClassifyTargets(_targetPaths);
        _hasMixedIndividualTargetTypes = hasFiles && hasFolders;
        _defaultIndividualTargetMode = hasFolders && !hasFiles
            ? PackIndividualTargetMode.FoldersOnly
            : hasFiles && !hasFolders
                ? PackIndividualTargetMode.FilesOnly
                : PackIndividualTargetMode.FoldersAndFiles;

        Text = UiText.Get("dialog.pack.title");
        ClientSize = new Size(900, 660);
        MinimumSize = new Size(720, 620);
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = true;
        AutoScaleMode = AutoScaleMode.Font;

        string initialOutputDirectory = initialDirectory;

        var root = new TableLayoutPanel
        {
            Name = "PackDialogRoot",
            Dock = DockStyle.Fill,
            Padding = new Padding(12),
            ColumnCount = 1,
            RowCount = 5
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, Math.Max(52, Font.Height + 28)));
        Controls.Add(root);

        var targetGroup = new GroupBox
        {
            Text = UiText.Get("dialog.pack.targets"),
            Dock = DockStyle.Fill,
            TabIndex = 0,
            Padding = new Padding(10)
        };
        var targetLayout = new TableLayoutPanel
        {
            Name = "PackTargetLayout",
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2
        };
        targetLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        targetLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        targetLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        string normalizedSummary = NormalizeTargetSummary(targetSummary);
        _targetSummaryLabel = new Label
        {
            Name = "TargetSummaryLabel",
            Dock = DockStyle.Fill,
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft,
            Text = normalizedSummary
        };
        _targetListBox = new ListBox
        {
            Name = "TargetPathsListBox",
            Dock = DockStyle.Fill,
            HorizontalScrollbar = true,
            IntegralHeight = false,
            SelectionMode = SelectionMode.None,
            TabStop = false,
            MinimumSize = new Size(0, Math.Max(Font.Height, 1) * 3 + SystemInformation.BorderSize.Height * 2 + 4)
        };
        if (_targetPaths is { Count: > 0 })
        {
            string[] normalizedPaths = _targetPaths.Select(Path.GetFullPath).ToArray();
            string? commonParent = GetCommonParentDirectory(normalizedPaths);
            bool duplicateNames = normalizedPaths
                .Select(Path.GetFileName)
                .GroupBy(static name => name, StringComparer.OrdinalIgnoreCase)
                .Any(static group => group.Count() > 1);
            if (commonParent is not null)
            {
                _targetSummaryLabel.Text = UiText.Format("dialog.pack.target_summary_common_parent", normalizedPaths.Length, commonParent);
                foreach (string path in normalizedPaths)
                {
                    _targetListBox.Items.Add(duplicateNames ? path : Path.GetFileName(path));
                }
            }
            else
            {
                _targetSummaryLabel.Text = UiText.Format("dialog.pack.target_summary", normalizedPaths.Length, normalizedSummary);
                foreach (string path in normalizedPaths)
                {
                    _targetListBox.Items.Add(path);
                }
            }
        }
        else if (!string.IsNullOrWhiteSpace(normalizedSummary))
        {
            _targetListBox.Items.Add(normalizedSummary);
        }
        else
        {
            _targetSummaryLabel.Text = UiText.Get("dialog.pack.target_info_missing");
        }
        targetLayout.Controls.Add(_targetSummaryLabel, 0, 0);
        targetLayout.Controls.Add(_targetListBox, 0, 1);
        targetGroup.MinimumSize = new Size(
            0,
            _targetListBox.MinimumSize.Height
                + Math.Max(_targetSummaryLabel.Font.Height, 18)
                + targetLayout.Margin.Vertical
                + targetGroup.Padding.Vertical
                + targetGroup.Font.Height
                + SystemInformation.BorderSize.Height * 2);
        targetGroup.Controls.Add(targetLayout);
        root.Controls.Add(targetGroup, 0, 0);

        var outputGroup = new GroupBox
        {
            Name = "PackOutputGroup",
            Text = UiText.Get("dialog.pack.output_group"),
            Dock = DockStyle.Fill,
            TabIndex = 0,
            Padding = new Padding(10)
        };
        var outputLayout = new TableLayoutPanel
        {
            Name = "PackOutputLayout",
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 6
        };
        outputLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        outputLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108));
        outputLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
        outputLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 118));
        outputLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        outputLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        outputLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        outputLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        outputLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        outputLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var directoryLabel = new Label
        {
            Text = UiText.Get("dialog.pack.output_directory"),
            AutoSize = true,
            TextAlign = ContentAlignment.MiddleLeft
        };
        outputLayout.Controls.Add(directoryLabel, 0, 0);
        outputLayout.SetColumnSpan(directoryLabel, 4);
        _outputDirectoryTextBox = new TextBox
        {
            Name = "OutputDirectoryTextBox",
            Dock = DockStyle.Fill,
            Text = initialOutputDirectory,
            TabIndex = 0,
            MinimumSize = new Size(0, Math.Max(24, Font.Height + SystemInformation.BorderSize.Height * 2))
        };
        outputLayout.Controls.Add(_outputDirectoryTextBox, 0, 1);
        outputLayout.SetColumnSpan(_outputDirectoryTextBox, 1);
        var quickAccessButton = CreateButton("QuickAccessButton", UiText.Get("dialog.pack.quick_access"), UiText.Get("dialog.pack.quick_access_description"), _quickAccessStore is not null);
        quickAccessButton.Click += (_, _) => SelectQuickAccessDestination();
        outputLayout.Controls.Add(quickAccessButton, 1, 1);
        var browseButton = CreateButton("BrowseFolderButton", UiText.Get("dialog.pack.browse"), UiText.Get("dialog.pack.browse_description"), true);
        browseButton.Click += (_, _) => BrowseOutputDirectory();
        outputLayout.Controls.Add(browseButton, 2, 1);
        var treeButton = CreateButton("BrowseTreeButton", UiText.Get("dialog.pack.tree"), UiText.Get("dialog.pack.tree_description"), true);
        treeButton.Click += (_, _) => BrowseOutputDirectoryFromTree();
        outputLayout.Controls.Add(treeButton, 3, 1);

        _outputFileNameLabel = new Label
        {
            Text = UiText.Get("dialog.pack.archive_name"),
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };
        outputLayout.Controls.Add(_outputFileNameLabel, 0, 2);
        outputLayout.SetColumnSpan(_outputFileNameLabel, 4);
        _outputFileNameTextBox = new TextBox
        {
            Name = "OutputFileNameTextBox",
            Dock = DockStyle.Fill,
            Text = BuildInitialBaseName(defaultArchiveName),
            TabIndex = 1
        };
        outputLayout.Controls.Add(_outputFileNameTextBox, 0, 3);
        outputLayout.SetColumnSpan(_outputFileNameTextBox, 3);
        _outputExtensionLabel = new Label
        {
            Name = "OutputExtensionLabel",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = SystemColors.GrayText
        };
        outputLayout.Controls.Add(_outputExtensionLabel, 3, 3);
        var previewCaption = new Label
        {
            Name = "OutputPreviewCaption",
            Text = UiText.Get("dialog.pack.output_preview"),
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };
        outputLayout.Controls.Add(previewCaption, 0, 4);
        outputLayout.SetColumnSpan(previewCaption, 4);
        _outputPreviewTextBox = new TextBox
        {
            Name = "OutputPreviewTextBox",
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = true,
            BorderStyle = BorderStyle.None,
            TabStop = false,
            ForeColor = SystemColors.GrayText,
            BackColor = SystemColors.Control,
            MinimumSize = new Size(0, Math.Max(Font.Height * 3 + 8, SystemInformation.BorderSize.Height * 2 + Font.Height))
        };
        outputLayout.Controls.Add(_outputPreviewTextBox, 0, 5);
        outputLayout.SetColumnSpan(_outputPreviewTextBox, 4);
        outputGroup.Controls.Add(outputLayout);
        root.Controls.Add(outputGroup, 0, 1);

        var optionsGroup = new GroupBox
        {
            Name = "PackOptionsGroup",
            Text = UiText.Get("dialog.pack.compression_group"),
            Dock = DockStyle.Fill,
            TabIndex = 1,
            Padding = new Padding(10)
        };
        var optionsLayout = new TableLayoutPanel
        {
            Name = "PackOptionsLayout",
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 4
        };
        for (int i = 0; i < 3; i++)
        {
            optionsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.333f));
        }
        optionsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        optionsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        optionsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        optionsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _formatComboBox = CreateComboBox("FormatComboBox", 0);
        foreach (PackArchiveFormat format in availableFormats)
        {
            string label = format switch
            {
                PackArchiveFormat.SevenZip => "7z",
                PackArchiveFormat.GZip => "GZip",
                PackArchiveFormat.BZip2 => "BZip2",
                _ => format.ToString()
            };
            _formatComboBox.Items.Add(new ComboItem<PackArchiveFormat>(label, format));
        }
        SelectPreviousFormat();
        _formatComboBox.SelectedIndexChanged += (_, _) =>
        {
            UpdateFormatCapabilities();
            UpdateOutputPreview();
        };
        Control formatInput = CreateLabeledControl(UiText.Get("dialog.pack.format"), _formatComboBox);
        formatInput.TabIndex = 0;
        optionsLayout.Controls.Add(formatInput, 0, 0);

        _compressionComboBox = CreateComboBox("CompressionComboBox", 1);
        _compressionComboBox.Items.Add(new ComboItem<PackCompressionLevel>(UiText.Get("dialog.pack.level_store"), PackCompressionLevel.Store));
        _compressionComboBox.Items.Add(new ComboItem<PackCompressionLevel>(UiText.Get("dialog.pack.level_fast"), PackCompressionLevel.Fast));
        _compressionComboBox.Items.Add(new ComboItem<PackCompressionLevel>(UiText.Get("dialog.pack.level_normal"), PackCompressionLevel.Normal));
        _compressionComboBox.Items.Add(new ComboItem<PackCompressionLevel>(UiText.Get("dialog.pack.level_maximum"), PackCompressionLevel.Maximum));
        _compressionComboBox.SelectedIndex = !supportsAdvancedOptions ? 2 : _lastCompressionLevel switch
        {
            PackCompressionLevel.Store => 0,
            PackCompressionLevel.Fast => 1,
            PackCompressionLevel.Maximum => 3,
            _ => 2
        };
        _compressionComboBox.Enabled = supportsAdvancedOptions;
        Control compressionInput = CreateLabeledControl(UiText.Get("dialog.pack.compression_level"), _compressionComboBox);
        compressionInput.TabIndex = 1;
        optionsLayout.Controls.Add(compressionInput, 1, 0);

        _splitComboBox = CreateComboBox("SplitComboBox", 2);
        _splitComboBox.Items.Add(new SplitComboItem(UiText.Get("dialog.pack.split_none"), null));
        _splitComboBox.Items.Add(new SplitComboItem("10 MB", "10m"));
        _splitComboBox.Items.Add(new SplitComboItem("100 MB", "100m"));
        _splitComboBox.Items.Add(new SplitComboItem("700 MB", "700m"));
        _splitComboBox.Items.Add(new SplitComboItem(UiText.Get("dialog.pack.split_custom"), CustomSplitValue));
        _splitComboBox.SelectedIndex = 0;
        _splitComboBox.Enabled = supportsAdvancedOptions;
        _splitComboBox.SelectedIndexChanged += (_, _) =>
        {
            UpdateCustomSplitState();
            UpdateOutputPreview();
        };
        Control splitInput = CreateLabeledControl(UiText.Get("dialog.pack.split_size"), _splitComboBox);
        splitInput.TabIndex = 2;
        optionsLayout.Controls.Add(splitInput, 2, 0);

        _customSplitTextBox = new TextBox
        {
            Name = "CustomSplitTextBox",
            Dock = DockStyle.Fill,
            Enabled = false,
            PlaceholderText = UiText.Get("dialog.pack.split_example"),
            TabIndex = 3,
            TabStop = false
        };
        optionsLayout.Controls.Add(_customSplitTextBox, 2, 1);

        var packModePanel = new FlowLayoutPanel
        {
            Name = "PackModePanel",
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            AutoScroll = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            TabIndex = 4,
            Margin = Padding.Empty
        };
        var packModeLabel = new Label { Text = UiText.Get("dialog.pack.output_unit"), AutoSize = true, Margin = new Padding(0, 7, 10, 0), TabStop = false };
        _packTogetherRadio = new RadioButton
        {
            Name = "PackTogetherRadio",
            Text = UiText.Get("dialog.pack.pack_together"),
            AutoSize = true,
            Checked = !defaultPackEachFolderIndividually,
            TabIndex = 0
        };
        _packIndividuallyRadio = new RadioButton
        {
            Name = "PackIndividuallyRadio",
            Text = UiText.Get("dialog.pack.pack_individually"),
            AutoSize = true,
            Enabled = canPackEachFolderIndividually,
            Checked = canPackEachFolderIndividually && defaultPackEachFolderIndividually,
            TabIndex = 1
        };
        packModePanel.Controls.AddRange([packModeLabel, _packTogetherRadio, _packIndividuallyRadio]);
        optionsLayout.Controls.Add(packModePanel, 0, 2);
        optionsLayout.SetColumnSpan(packModePanel, 3);

        _individualTargetsPanel = new FlowLayoutPanel
        {
            Name = "IndividualTargetsPanel",
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            AutoScroll = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            TabIndex = 5,
            Margin = Padding.Empty
        };
        var individualTargetsLabel = new Label { Text = UiText.Get("dialog.pack.individual_targets"), AutoSize = true, Margin = new Padding(0, 7, 10, 0), TabStop = false };
        _includeFilesRadio = new RadioButton
        {
            Name = "IncludeFilesRadio",
            Text = UiText.Get("dialog.pack.all_selected_items"),
            AutoSize = true,
            Checked = _defaultIndividualTargetMode == PackIndividualTargetMode.FoldersAndFiles,
            TabIndex = 0
        };
        _foldersOnlyRadio = new RadioButton
        {
            Name = "FoldersOnlyRadio",
            Text = UiText.Get("dialog.pack.folders_only"),
            AutoSize = true,
            Checked = _defaultIndividualTargetMode == PackIndividualTargetMode.FoldersOnly,
            TabIndex = 2
        };
        _filesOnlyRadio = new RadioButton
        {
            Name = "FilesOnlyRadio",
            Text = UiText.Get("dialog.pack.files_only"),
            AutoSize = true,
            Checked = _defaultIndividualTargetMode == PackIndividualTargetMode.FilesOnly,
            TabIndex = 1
        };
        _individualTargetsPanel.Controls.AddRange([individualTargetsLabel, _includeFilesRadio, _filesOnlyRadio, _foldersOnlyRadio]);
        optionsLayout.Controls.Add(_individualTargetsPanel, 0, 3);
        optionsLayout.SetColumnSpan(_individualTargetsPanel, 3);
        optionsGroup.Controls.Add(optionsLayout);
        root.Controls.Add(optionsGroup, 0, 2);

        var hintLabel = new Label
        {
            Name = "PackHintLabel",
            Dock = DockStyle.Fill,
            ForeColor = SystemColors.GrayText,
            TextAlign = ContentAlignment.MiddleLeft,
            Text = hintText,
            MinimumSize = new Size(0, Math.Max(Font.Height, 18))
        };
        _hintLabel = hintLabel;
        root.Controls.Add(hintLabel, 0, 3);

        var actionPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            TabIndex = 2,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Padding = new Padding(0, 8, 0, 0)
        };
        var cancelButton = new Button
        {
            Name = "CancelButton",
            Text = UiText.Get("dialog.pack.cancel"),
            AutoSize = true,
            MinimumSize = new Size(96, 32),
            DialogResult = DialogResult.Cancel,
            TabIndex = 1
        };
        var okButton = new Button
        {
            Name = "ConfirmButton",
            Text = UiText.Get("dialog.pack.start"),
            AutoSize = true,
            MinimumSize = new Size(112, 32),
            DialogResult = DialogResult.None,
            TabIndex = 0
        };
        okButton.Click += (_, _) => Confirm();
        actionPanel.Controls.Add(cancelButton);
        actionPanel.Controls.Add(okButton);
        root.Controls.Add(actionPanel, 0, 4);

        root.PerformLayout();
        outputGroup.MinimumSize = new Size(0, GetMinimumGroupHeight(outputGroup, outputLayout, root.ClientSize.Width));
        optionsGroup.MinimumSize = new Size(0, GetMinimumGroupHeight(optionsGroup, optionsLayout, root.ClientSize.Width));
        int minimumRootHeight = root.Padding.Vertical
            + targetGroup.MinimumSize.Height + targetGroup.Margin.Vertical
            + outputGroup.MinimumSize.Height + outputGroup.Margin.Vertical
            + optionsGroup.MinimumSize.Height + optionsGroup.Margin.Vertical
            + Math.Max(hintLabel.PreferredSize.Height, Font.Height) + hintLabel.Margin.Vertical
            + Math.Max(actionPanel.PreferredSize.Height, Math.Max(52, Font.Height + 28)) + actionPanel.Margin.Vertical;
        Size minimumOuterSize = SizeFromClientSize(new Size(ClientSize.Width, minimumRootHeight));
        MinimumSize = new Size(MinimumSize.Width, Math.Max(MinimumSize.Height, minimumOuterSize.Height));

        _outputDirectoryTextBox.TextChanged += (_, _) => UpdateOutputPreview();
        _outputFileNameTextBox.TextChanged += (_, _) => UpdateOutputPreview();
        _packTogetherRadio.CheckedChanged += (_, _) =>
        {
            UpdatePackModeControls();
            UpdateOutputPreview();
        };
        _packIndividuallyRadio.CheckedChanged += (_, _) =>
        {
            UpdatePackModeControls();
            UpdateOutputPreview();
        };
        _includeFilesRadio.CheckedChanged += (_, _) => UpdateOutputPreview();
        _filesOnlyRadio.CheckedChanged += (_, _) => UpdateOutputPreview();
        _foldersOnlyRadio.CheckedChanged += (_, _) => UpdateOutputPreview();
        UpdateFormatCapabilities();
        UpdatePackModeControls();
        UpdateCustomSplitState();
        UpdateOutputPreview();

        AcceptButton = okButton;
        CancelButton = cancelButton;
        DialogKeyboardHelper.AttachOkCancelBindings(this, okButton, cancelButton);
        var completionController = Helpers.DirectoryPathCompletionController.Attach(_outputDirectoryTextBox);
        Disposed += (_, _) => completionController.Dispose();
        Shown += (_, _) => BeginInvoke(new Action(FocusInitialControl));
    }

    public static PackRequest? Show(
        IWin32Window owner,
        string initialDirectory,
        string defaultArchiveName,
        string targetSummary,
        bool canPackEachFolderIndividually,
        bool defaultPackEachFolderIndividually,
        IReadOnlyList<PackArchiveFormat> availableFormats,
        string hintText,
        Func<IWin32Window, string, PackExistingArchiveAction>? confirmExistingArchiveOverwrite = null,
        QuickAccessStore? quickAccessStore = null,
        IReadOnlyList<string>? targetPaths = null,
        bool supportsAdvancedOptions = true)
        => ShowWithSelection(owner, initialDirectory, defaultArchiveName, targetSummary,
            canPackEachFolderIndividually, defaultPackEachFolderIndividually, availableFormats,
            hintText, confirmExistingArchiveOverwrite, quickAccessStore, targetPaths, supportsAdvancedOptions)?.Request;

    public static PackDialogSubmission? ShowWithSelection(
        IWin32Window owner,
        string initialDirectory,
        string defaultArchiveName,
        string targetSummary,
        bool canPackEachFolderIndividually,
        bool defaultPackEachFolderIndividually,
        IReadOnlyList<PackArchiveFormat> availableFormats,
        string hintText,
        Func<IWin32Window, string, PackExistingArchiveAction>? confirmExistingArchiveOverwrite = null,
        QuickAccessStore? quickAccessStore = null,
        IReadOnlyList<string>? targetPaths = null,
        bool supportsAdvancedOptions = true)
    {
        using var dialog = new PackDialog(
            initialDirectory,
            defaultArchiveName,
            targetSummary,
            canPackEachFolderIndividually,
            defaultPackEachFolderIndividually,
            availableFormats,
            hintText,
            confirmExistingArchiveOverwrite,
            quickAccessStore,
            targetPaths,
            supportsAdvancedOptions);
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.Submission : null;
    }

    internal static string ApplyFormatExtension(string archiveName, PackArchiveFormat format)
        => PackOutputPathService.ApplyFormatExtension(archiveName, format);

    internal static string StripKnownArchiveSuffix(string fileName)
    {
        return PackOutputPathService.StripKnownArchiveSuffix(fileName);
    }

    private static string GetFormatExtension(PackArchiveFormat format) => PackOutputPathService.GetFormatExtension(format);

    private static string NormalizeTargetSummary(string? summary)
    {
        string value = (summary ?? string.Empty).Trim();
        if (value.StartsWith("対象:", StringComparison.Ordinal)) return value[3..].Trim();
        if (value.StartsWith("対象：", StringComparison.Ordinal)) return value[3..].Trim();
        return value;
    }

    private static Button CreateButton(string name, string text, string description, bool enabled) => new()
    {
        Name = name,
        Text = text,
        Dock = DockStyle.Fill,
        Margin = new Padding(3, 2, 0, 2),
        Enabled = enabled,
        AccessibleName = text,
        AccessibleDescription = description,
        TabStop = false
    };

    private static ComboBox CreateComboBox(string name, int tabIndex) => new()
    {
        Name = name,
        Dock = DockStyle.Fill,
        DropDownStyle = ComboBoxStyle.DropDownList,
        TabIndex = tabIndex,
        IntegralHeight = false,
        MinimumSize = new Size(0, 24),
        Margin = new Padding(3, 2, 3, 2)
    };

    private static Control CreateLabeledControl(string label, Control control)
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(3),
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            TabStop = false
        };
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.Controls.Add(new Label { Text = label, AutoSize = true, TextAlign = ContentAlignment.MiddleLeft, TabStop = false }, 0, 0);
        panel.Controls.Add(control, 0, 1);
        return panel;
    }

    private static (bool HasFiles, bool HasFolders) ClassifyTargets(IReadOnlyList<string>? paths)
    {
        bool hasFiles = false;
        bool hasFolders = false;
        if (paths is null) return (false, false);
        foreach (string path in paths)
        {
            if (File.Exists(path)) hasFiles = true;
            else if (Directory.Exists(path)) hasFolders = true;
        }
        return (hasFiles, hasFolders);
    }

    private static string? GetCommonParentDirectory(IReadOnlyList<string> paths)
    {
        string? commonParent = null;
        foreach (string path in paths)
        {
            string? parent = Path.GetDirectoryName(path);
            if (string.IsNullOrWhiteSpace(parent))
            {
                return null;
            }

            if (commonParent is null)
            {
                commonParent = parent;
                continue;
            }

            if (!string.Equals(commonParent, parent, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
        }

        return commonParent;
    }

    private static int GetMinimumGroupHeight(GroupBox group, Control content, int availableWidth)
    {
        int width = Math.Max(1, availableWidth - group.Padding.Horizontal - SystemInformation.BorderSize.Width * 2);
        int contentHeight = content.GetPreferredSize(new Size(width, 0)).Height;
        return contentHeight
            + content.Margin.Vertical
            + group.Padding.Vertical
            + group.Font.Height
            + SystemInformation.BorderSize.Height * 2;
    }

    private void SelectPreviousFormat()
    {
        for (int i = 0; i < _formatComboBox.Items.Count; i++)
        {
            if (_formatComboBox.Items[i] is ComboItem<PackArchiveFormat> item && item.Value == _lastFormat)
            {
                _formatComboBox.SelectedIndex = i;
                return;
            }
        }

        if (_formatComboBox.Items.Count > 0) _formatComboBox.SelectedIndex = 0;
    }

    private void SelectQuickAccessDestination()
    {
        if (_quickAccessStore is null) return;
        string? selectedPath = QuickAccessDialog.SelectDestination(this, _quickAccessStore, ResolveOutputDirectoryForDialog());
        if (selectedPath is not null) _outputDirectoryTextBox.Text = selectedPath;
    }

    private void BrowseOutputDirectory()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = UiText.Get("dialog.pack.folder_picker_description"),
            SelectedPath = ResolveOutputDirectoryForDialog(),
            ShowNewFolderButton = true
        };
        if (dialog.ShowDialog(this) == DialogResult.OK) _outputDirectoryTextBox.Text = dialog.SelectedPath;
    }

    private void BrowseOutputDirectoryFromTree()
    {
        string? selected = TreeDialog.Show(ResolveOutputDirectoryForDialog());
        if (!string.IsNullOrWhiteSpace(selected)) _outputDirectoryTextBox.Text = selected;
    }

    private void UpdateCustomSplitState()
    {
        bool isCustom = _splitComboBox.Enabled
            && _splitComboBox.SelectedItem is SplitComboItem item
            && item.Value == CustomSplitValue;
        _customSplitTextBox.Enabled = isCustom;
        _customSplitTextBox.TabStop = isCustom;
        if (!isCustom) return;

        if (IsHandleCreated)
        {
            BeginInvoke(new Action(() =>
            {
                if (!IsDisposed && !_customSplitTextBox.Focused) FocusAndSelect(_customSplitTextBox);
            }));
        }
    }

    private void UpdateOutputPreview()
    {
        string directory = _outputDirectoryTextBox.Text.Trim().Trim('"');
        string fileName = _outputFileNameTextBox.Text.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(directory))
        {
            _outputPreviewTextBox.Text = UiText.Get("dialog.pack.preview_enter_output_directory");
            return;
        }

        try
        {
            string normalizedDirectory = Path.GetFullPath(directory);
            PackArchiveFormat format = GetSelectedFormat();
            _outputExtensionLabel.Text = PackOutputPathService.GetFormatExtension(format);
            if (_packIndividuallyRadio.Checked && _packIndividuallyRadio.Enabled)
            {
                string[] targets = GetSelectedIndividualTargets();
                if (targets.Length == 0)
                {
                    _outputPreviewTextBox.Text = UiText.Get("dialog.pack.preview_no_individual_targets");
                    return;
                }
                IReadOnlyList<string> outputs = PackOutputPathService.ResolveIndividualArchivePaths(normalizedDirectory, targets, format);
                HashSet<string> duplicated = outputs
                    .GroupBy(path => path, StringComparer.OrdinalIgnoreCase)
                    .Where(group => group.Count() > 1)
                    .Select(group => group.Key)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                string[] outputLines = outputs.Select(path =>
                {
                    string note = duplicated.Contains(path)
                        ? UiText.Get("dialog.pack.preview_same_output")
                        : PackOutputPathService.FindExistingOutputArtifact([path]) is { } existingArtifact
                            ? existingArtifact.Equals(path, StringComparison.OrdinalIgnoreCase)
                                ? UiText.Get("dialog.pack.preview_existing")
                                : UiText.Format("dialog.pack.preview_existing_path", existingArtifact)
                            : string.Empty;
                    return path + note;
                }).ToArray();
                string splitNote = BuildSplitPreviewNote();
                _outputPreviewTextBox.Text = string.Join(
                    Environment.NewLine,
                    string.IsNullOrWhiteSpace(splitNote) ? outputLines : outputLines.Append(splitNote));
                return;
            }

            if (string.IsNullOrWhiteSpace(fileName))
            {
                _outputPreviewTextBox.Text = UiText.Get("dialog.pack.preview_enter_archive_name");
                return;
            }
            string outputPath = PackOutputPathService.ResolveArchivePath(normalizedDirectory, fileName, format);
            string? existingOutputArtifact = PackOutputPathService.FindExistingOutputArtifact([outputPath]);
            string existingNote = existingOutputArtifact is null
                ? string.Empty
                : existingOutputArtifact.Equals(outputPath, StringComparison.OrdinalIgnoreCase)
                ? UiText.Get("dialog.pack.preview_existing")
                : UiText.Format("dialog.pack.preview_existing_path", existingOutputArtifact);
            string splitPreviewNote = BuildSplitPreviewNote();
            _outputPreviewTextBox.Text = outputPath + existingNote
                + (string.IsNullOrWhiteSpace(splitPreviewNote) ? string.Empty : Environment.NewLine + splitPreviewNote);
        }
        catch
        {
            _outputPreviewTextBox.Text = UiText.Get("dialog.pack.preview_check_output_path");
        }
    }

    private string BuildSplitPreviewNote()
    {
        string? splitSize = ResolveSplitSize();
        return splitSize is null
            ? string.Empty
            : UiText.Format("dialog.pack.split_preview_note", splitSize);
    }

    private string[] GetSelectedIndividualTargets()
    {
        string[] candidates = _targetPaths?.ToArray() ?? Array.Empty<string>();
        if (_foldersOnlyRadio.Checked)
        {
            candidates = candidates.Where(Directory.Exists).ToArray();
        }
        else if (_filesOnlyRadio.Checked)
        {
            candidates = candidates.Where(File.Exists).ToArray();
        }
        return candidates.Where(path => File.Exists(path) || Directory.Exists(path)).ToArray();
    }

    private void UpdatePackModeControls()
    {
        bool individual = _packIndividuallyRadio.Checked && _packIndividuallyRadio.Enabled;
        _outputFileNameTextBox.Enabled = !individual;
        _outputFileNameLabel.Text = UiText.Get(individual ? "dialog.pack.individual_output_name" : "dialog.pack.archive_name");
        _individualTargetsPanel.Visible = individual && _hasMixedIndividualTargetTypes;
    }

    private void UpdateFormatCapabilities()
    {
        PackArchiveFormat format = GetSelectedFormat();
        _compressionComboBox.Enabled = PackCapabilityService.SupportsCompressionLevel(_supportsAdvancedOptions, format);
        _splitComboBox.Enabled = PackCapabilityService.SupportsSplit(_supportsAdvancedOptions, format);
        var capabilityReasons = new List<string>();
        if (_supportsAdvancedOptions)
        {
            if (!_compressionComboBox.Enabled)
            {
                capabilityReasons.Add(UiText.Format("dialog.pack.format_no_compression_level", format));
            }
            if (!_splitComboBox.Enabled)
            {
                capabilityReasons.Add(UiText.Format("dialog.pack.format_no_split", format));
            }
        }
        _hintLabel.Text = string.Join(" ", new[] { _baseHintText.Trim() }
            .Concat(capabilityReasons)
            .Where(static text => !string.IsNullOrWhiteSpace(text)));
        _outputExtensionLabel.Text = PackOutputPathService.GetFormatExtension(format);
        UpdateCustomSplitState();
    }

    private void Confirm()
    {
        string outputDirectory = _outputDirectoryTextBox.Text.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(outputDirectory))
        {
            ShowValidationError(UiText.Get("dialog.pack.validation_output_directory_required"), _outputDirectoryTextBox);
            return;
        }

        bool packIndividually = _packIndividuallyRadio.Checked && _packIndividuallyRadio.Enabled;
        string outputFileName = _outputFileNameTextBox.Text.Trim().Trim('"');
        if (!packIndividually && string.IsNullOrWhiteSpace(outputFileName))
        {
            ShowValidationError(UiText.Get("dialog.pack.validation_archive_name_required"), _outputFileNameTextBox);
            return;
        }

        string normalizedDirectory;
        try { normalizedDirectory = Path.GetFullPath(outputDirectory); }
        catch
        {
            ShowValidationError(UiText.Get("dialog.pack.validation_output_directory_invalid"), _outputDirectoryTextBox);
            return;
        }

        string[] individualTargets = packIndividually ? GetSelectedIndividualTargets() : Array.Empty<string>();
        if (packIndividually && individualTargets.Length == 0)
        {
            ShowValidationError(UiText.Get("dialog.pack.validation_individual_targets_empty"), _targetListBox, selectAll: false);
            return;
        }

        string effectiveOutputPath;
        try
        {
            PackArchiveFormat selectedFormat = GetSelectedFormat();
            if (packIndividually)
            {
                IReadOnlyList<string> individualOutputPaths = PackOutputPathService.ResolveIndividualArchivePaths(
                    normalizedDirectory,
                    individualTargets,
                    selectedFormat);
                if (PackOutputPathService.HasDuplicateOutputPaths(individualOutputPaths))
                {
                    ShowValidationError(UiText.Get("dialog.pack.validation_duplicate_output_paths"), _targetListBox, selectAll: false);
                    return;
                }
                effectiveOutputPath = individualOutputPaths[0];
            }
            else
            {
                effectiveOutputPath = PackOutputPathService.ResolveArchivePath(normalizedDirectory, outputFileName, selectedFormat);
            }
        }
        catch
        {
            ShowValidationError(UiText.Get("dialog.pack.validation_archive_path_invalid"), packIndividually ? _outputDirectoryTextBox : _outputFileNameTextBox);
            return;
        }

        string? archiveParentDirectory = Path.GetDirectoryName(effectiveOutputPath);
        if (string.IsNullOrWhiteSpace(archiveParentDirectory) || !Directory.Exists(archiveParentDirectory))
        {
            ShowValidationError(UiText.Get("dialog.pack.validation_output_directory_missing"), _outputDirectoryTextBox);
            return;
        }

        string? splitSize = ResolveSplitSize();
        if (_splitComboBox.Enabled
            && _splitComboBox.SelectedItem is SplitComboItem selectedSplit
            && selectedSplit.Value == CustomSplitValue
            && splitSize == null)
        {
            ShowValidationError(UiText.Get("dialog.pack.validation_split_size_invalid"), _customSplitTextBox, selectAll: true);
            return;
        }

        if (!packIndividually
            && _confirmExistingArchiveOverwrite is not null
            && SevenZipService.GetPackOutputArtifacts(effectiveOutputPath).FirstOrDefault(File.Exists) is { } existingPath)
        {
            PackExistingArchiveAction action = _confirmExistingArchiveOverwrite(this, existingPath);
            if (action == PackExistingArchiveAction.Cancel)
            {
                FocusAndSelect(_outputFileNameTextBox);
                return;
            }
        }

        Result = new PackRequest
        {
            OutputArchivePath = effectiveOutputPath,
            Format = GetSelectedFormat(),
            CompressionLevel = _compressionComboBox.Enabled ? GetSelectedCompressionLevel() : PackCompressionLevel.Normal,
            SplitSize = _splitComboBox.Enabled ? splitSize : null,
            PackEachFolderIndividually = packIndividually
        };
        Submission = new PackDialogSubmission(Result, GetSelectedIndividualTargetMode());

        _lastFormat = Result.Format;
        if (_supportsAdvancedOptions)
        {
            _lastCompressionLevel = Result.CompressionLevel;
        }
        DialogResult = DialogResult.OK;
        Close();
    }

    internal static string ResolveEffectiveOutputArchivePath(string normalizedDirectory, string outputFileName, PackArchiveFormat format)
        => PackOutputPathService.ResolveArchivePath(normalizedDirectory, outputFileName, format);

    private static string BuildInitialBaseName(string defaultArchiveName)
        => PackOutputPathService.StripKnownArchiveSuffix(Path.GetFileName(defaultArchiveName));

    private string ResolveOutputDirectoryForDialog()
    {
        string raw = _outputDirectoryTextBox.Text.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(raw)) return _initialDirectory;
        try { return Path.GetFullPath(raw); }
        catch { return _initialDirectory; }
    }

    private PackArchiveFormat GetSelectedFormat()
        => (_formatComboBox.SelectedItem as ComboItem<PackArchiveFormat>)?.Value ?? PackArchiveFormat.Zip;

    private PackIndividualTargetMode GetSelectedIndividualTargetMode()
        => _foldersOnlyRadio.Checked
            ? PackIndividualTargetMode.FoldersOnly
            : _filesOnlyRadio.Checked
                ? PackIndividualTargetMode.FilesOnly
                : PackIndividualTargetMode.FoldersAndFiles;

    private PackCompressionLevel GetSelectedCompressionLevel()
        => (_compressionComboBox.SelectedItem as ComboItem<PackCompressionLevel>)?.Value ?? PackCompressionLevel.Normal;

    private string? ResolveSplitSize()
    {
        if (!_splitComboBox.Enabled) return null;
        if (_splitComboBox.SelectedItem is not SplitComboItem item || item.Value is null) return null;
        if (item.Value != CustomSplitValue) return PackCapabilityService.IsValidSplitSize(item.Value) ? item.Value : null;
        string raw = _customSplitTextBox.Text.Trim().ToLowerInvariant().Replace(" ", string.Empty);
        if (string.IsNullOrWhiteSpace(raw)) return null;
        if (raw.EndsWith("kb", StringComparison.Ordinal)) raw = raw[..^2] + "k";
        else if (raw.EndsWith("mb", StringComparison.Ordinal)) raw = raw[..^2] + "m";
        else if (raw.EndsWith("gb", StringComparison.Ordinal)) raw = raw[..^2] + "g";
        else if (Regex.IsMatch(raw, @"^\d+$")) raw += "m";
        return PackCapabilityService.IsValidSplitSize(raw) ? raw : null;
    }

    private void FocusInitialControl()
        => FocusAndSelect(_packIndividuallyRadio.Checked && _packIndividuallyRadio.Enabled
            ? _outputDirectoryTextBox
            : _outputFileNameTextBox);

    private void FocusAndSelect(Control control, bool selectAll = true)
    {
        ActiveControl = control;
        control.Focus();
        if (selectAll && control is TextBox textBox) textBox.SelectAll();
    }

    private void ShowValidationError(string message, Control focusTarget, bool selectAll = true)
    {
        MessageBox.Show(this, message, UiText.Get("dialog.pack.title"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        FocusAndSelect(focusTarget, selectAll);
    }

    private sealed class ComboItem<T>(string text, T value)
    {
        public string Text { get; } = text;
        public T Value { get; } = value;
        public override string ToString() => Text;
    }

    private sealed class SplitComboItem(string text, string? value)
    {
        public string Text { get; } = text;
        public string? Value { get; } = value;
        public override string ToString() => Text;
    }
}
