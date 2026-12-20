using MidFD.Configuration;
using MidFD.Models;
using MidFD.Services;

namespace MidFD.Dialogs;

public sealed class FeatureProfileSelectionDialog : Form
{
    private readonly CheckBox _restoreStartupStateCheckBox;
    private readonly CheckBox _enableMouseGesturesCheckBox;
    private readonly CheckBox _showFunctionBarTooltipsCheckBox;
    private readonly CheckBox _showBrowserToolbarCheckBox;
    private readonly CheckBox _showFunctionBarCheckBox;
    private readonly CheckBox _showPathAsBreadcrumbCheckBox;
    private readonly CheckBox _useMidFdManagedTrashCheckBox;
    private readonly CheckBox _enableDragArchiveHandoffCheckBox;
    private readonly CheckBox _includeDragZipManifestCheckBox;
    private readonly CheckBox _clipboardPasteTextAsFileCheckBox;
    private readonly CheckBox _workspaceSnapshotCheckBox;
    private readonly RadioButton _standardInputRadioButton;
    private readonly RadioButton _fdCompatibleInputRadioButton;
    private readonly ComboBox _searchModeComboBox;
    private readonly Label _searchModeHintLabel;
    private readonly RadioButton _verticalTabLayoutRadioButton;
    private readonly RadioButton _horizontalTabLayoutRadioButton;
    private readonly ComboBox _fileDisplayModeComboBox;
    private readonly RadioButton _basicRangeRadioButton;
    private readonly RadioButton _convenientRangeRadioButton;
    private readonly RadioButton _allRangeRadioButton;
    private readonly TextBox _sevenZipPathBox;
    private readonly TextBox _externalEditorPathBox;
    private readonly ComboBox _colorThemeComboBox;
    private readonly ComboBox _uiLanguageComboBox;
    private readonly Label _rangeStateLabel;
    private readonly Label _sevenZipStatusLabel;
    private readonly Label _externalEditorStatusLabel;
    private string? _externalEditorSearchHitArgumentTemplate;
    private string? _lastPresetEditorPath;
    private readonly bool _externalEditorSearchHitArgumentTemplateManuallyEdited;
    private bool _updatingRange;
    private bool _initializingControls;
    private readonly bool? _initialWorkspaceSnapshotOverride;
    private bool _workspaceSnapshotPresetSelected;
    private bool _workspaceSnapshotManuallyChanged;
    private readonly bool _initialRestoreStartupState;
    private bool _restoreStartupStateChanged;

    public FeatureProfile SelectedProfile { get; private set; } = FeatureProfile.PracticalStable;
    public bool UseFdCompatibleFunctionKeys => _fdCompatibleInputRadioButton.Checked;
    public bool RestoreStartupState => _restoreStartupStateCheckBox.Checked;
    public bool RestoreStartupStateChanged => _restoreStartupStateChanged;
    public bool EnableMouseGestures => _enableMouseGesturesCheckBox.Checked;
    public bool ShowFunctionBarTooltips => _showFunctionBarTooltipsCheckBox.Checked;
    public bool ShowBrowserToolbar => _showBrowserToolbarCheckBox.Checked;
    public bool ShowFunctionBar => _showFunctionBarCheckBox.Checked;
    public bool EnableDragArchiveHandoff => _enableDragArchiveHandoffCheckBox.Checked;
    public bool IncludeDragZipManifest => _includeDragZipManifestCheckBox.Checked;
    public bool ShowPathAsBreadcrumb => _showPathAsBreadcrumbCheckBox.Checked;
    public bool UseMidFdManagedTrash => _useMidFdManagedTrashCheckBox.Checked;
    public bool ClipboardPasteTextAsFileEnabled => _clipboardPasteTextAsFileCheckBox.Checked;
    public bool WorkspaceSnapshotEnabled => _workspaceSnapshotCheckBox.Checked;
    public bool? WorkspaceSnapshotEnabledOverride => _workspaceSnapshotManuallyChanged
        ? _workspaceSnapshotCheckBox.Checked
        : _workspaceSnapshotPresetSelected
            ? null
            : _initialWorkspaceSnapshotOverride;
    public string ColorTheme => _colorThemeComboBox.SelectedItem is ColorPresetOption option
        ? option.Key
        : FileListColorResolver.GetPresetKeyFromDisplayName(_colorThemeComboBox.Text);
    public bool IsAutoColorSelection => string.Equals(ColorTheme, FileListColorResolver.AutoColorSelectionKey, StringComparison.OrdinalIgnoreCase);
    public string UiLanguage => _uiLanguageComboBox.SelectedItem is UiLanguageOption option
        ? option.Language
        : "auto";
    public bool EnableShiftIncrementalSearch => _searchModeComboBox.SelectedItem is SearchModeOption option && option.EnableShiftSearch;
    public BrowserTabLayoutMode LayoutMode => _verticalTabLayoutRadioButton.Checked
        ? BrowserTabLayoutMode.Vertical
        : BrowserTabLayoutMode.Horizontal;
    public BrowserFileDisplayMode FileDisplayMode => _fileDisplayModeComboBox.SelectedItem is FileDisplayModeOption option
        ? option.Mode
        : BrowserFileDisplayMode.NameOnly;
    public string? SevenZipPath => NullIfEmpty(_sevenZipPathBox.Text);
    public string? ExternalEditorPath => NullIfEmpty(_externalEditorPathBox.Text);
    public string? ExternalEditorSearchHitArgumentTemplate => NullIfEmpty(_externalEditorSearchHitArgumentTemplate);

    public FeatureProfileSelectionDialog(
        AppSettings? settings = null,
        bool isFirstLaunch = true,
        bool externalEditorSearchHitArgumentTemplateManuallyEdited = false)
    {
        Text = isFirstLaunch
            ? UiText.Get("dialog.feature_profile.title.first_launch")
            : UiText.Get("dialog.feature_profile.title.basic_setup");
        StartPosition = isFirstLaunch ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        AutoScaleMode = AutoScaleMode.Font;
        MinimumSize = new Size(680, 440);
        ClientSize = new Size(800, 560);
        Padding = new Padding(0);

        SelectedProfile = ResolveInitialProfile(settings);
        _initialWorkspaceSnapshotOverride = settings?.WorkspaceSnapshotEnabledOverride;
        _initialRestoreStartupState = isFirstLaunch ? true : settings?.Session?.RestoreStartupState ?? true;
        InputSettings? input = settings?.Input;
        FileOperationsSettings? fileOperations = settings?.FileOperations;
        AppearanceSettings? appearance = settings?.Appearance;
        BrowserTabSettings? browserTabs = settings?.BrowserTabs;
        SevenZipSettings? sevenZip = settings?.SevenZip;
        ExternalToolsSettings? externalTools = settings?.ExternalTools;
        _externalEditorSearchHitArgumentTemplate = externalTools?.ExternalEditorSearchHitArgumentTemplate;
        _externalEditorSearchHitArgumentTemplateManuallyEdited = externalEditorSearchHitArgumentTemplateManuallyEdited;

        var contentLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(16, 12, 16, 8),
            Margin = Padding.Empty
        };
        contentLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        contentLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        contentLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        contentLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        contentLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // 上段1: 表示言語（重複ラベルなしの横1行）
        var langRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 10),
            Padding = Padding.Empty
        };
        langRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        langRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        langRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var langLabel = new Label
        {
            Text = UiText.Get("settings.language.label"),
            Font = new Font(Font, FontStyle.Bold),
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 5, 10, 2)
        };
        _uiLanguageComboBox = new ComboBox
        {
            Name = "SetupUiLanguageCombo",
            DropDownStyle = ComboBoxStyle.DropDownList,
            DisplayMember = nameof(UiLanguageOption.DisplayName),
            Width = 220,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 2, 0, 2)
        };
        List<UiLanguageOption> languageOptions = BuildUiLanguageOptions(settings?.UiLanguage);
        _uiLanguageComboBox.Items.AddRange(languageOptions.Cast<object>().ToArray());
        string requestedLanguage = string.IsNullOrWhiteSpace(settings?.UiLanguage) ? "auto" : settings.UiLanguage.Trim();
        int langIndex = languageOptions.FindIndex(option =>
            string.Equals(option.Language, requestedLanguage, StringComparison.OrdinalIgnoreCase));
        _uiLanguageComboBox.SelectedIndex = langIndex >= 0 ? langIndex : 0;
        langRow.Controls.Add(langLabel, 0, 0);
        langRow.Controls.Add(_uiLanguageComboBox, 1, 0);
        contentLayout.Controls.Add(langRow, 0, 0);

        // 上段2: 機能範囲（原則横一列）
        var rangeSection = CreateSection(UiText.Get("dialog.feature_profile.feature_range"), bottomMargin: 8);
        var rangeRadios = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 4,
            RowCount = 1,
            Margin = new Padding(0, 2, 0, 2),
            Padding = Padding.Empty
        };
        rangeRadios.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        rangeRadios.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        rangeRadios.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        rangeRadios.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        rangeRadios.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _basicRangeRadioButton = new RadioButton { Text = UiText.Get("dialog.feature_profile.range.basic"), AutoSize = true, Margin = new Padding(0, 0, 18, 0) };
        _convenientRangeRadioButton = new RadioButton { Text = UiText.Get("dialog.feature_profile.range.convenient"), AutoSize = true, Margin = new Padding(0, 0, 18, 0) };
        _allRangeRadioButton = new RadioButton { Text = UiText.Get("dialog.feature_profile.range.all"), AutoSize = true, Margin = new Padding(0, 0, 4, 0) };
        rangeRadios.Controls.Add(_basicRangeRadioButton, 0, 0);
        rangeRadios.Controls.Add(_convenientRangeRadioButton, 1, 0);
        rangeRadios.Controls.Add(_allRangeRadioButton, 2, 0);
        AddSectionControl(rangeSection, rangeRadios);

        var basicSummary = new Label
        {
            Text = UiText.Get("dialog.feature_profile.basic_features_summary"),
            Dock = DockStyle.Top,
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(2, 2, 2, 0)
        };
        AddSectionControl(rangeSection, basicSummary);
        contentLayout.Controls.Add(rangeSection, 0, 1);

        // 中央2列（左: 操作方式 + 検索方式 + 表示 / 右: 便利機能 + ファイル管理）
        var middleGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 6),
            Padding = Padding.Empty
        };
        middleGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        middleGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        middleGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // 左列
        var leftCol = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(0, 0, 12, 0),
            Padding = Padding.Empty
        };
        leftCol.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        leftCol.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        leftCol.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        leftCol.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // 左-1: 操作方式
        var opSection = CreateSection(UiText.Get("dialog.feature_profile.operation_mode"), bottomMargin: 6);
        var opRadios = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0, 2, 0, 0),
            Padding = Padding.Empty
        };
        opRadios.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        opRadios.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        opRadios.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        opRadios.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _standardInputRadioButton = new RadioButton { Text = UiText.Get("dialog.feature_profile.input_mode.standard"), AutoSize = true, Margin = new Padding(0, 0, 14, 0) };
        _fdCompatibleInputRadioButton = new RadioButton { Text = UiText.Get("dialog.feature_profile.input_mode.fd_compatible"), AutoSize = true, Margin = Padding.Empty };
        _fdCompatibleInputRadioButton.Checked = string.Equals(input?.FunctionKeyProfile, InputSettings.FdCompatibleProfileValue, StringComparison.OrdinalIgnoreCase);
        _standardInputRadioButton.Checked = !_fdCompatibleInputRadioButton.Checked;
        opRadios.Controls.Add(_standardInputRadioButton, 0, 0);
        opRadios.Controls.Add(_fdCompatibleInputRadioButton, 1, 0);
        AddSectionControl(opSection, opRadios);
        leftCol.Controls.Add(opSection, 0, 0);

        // 左-2: 検索方式
        var searchSection = CreateSection(UiText.Get("dialog.feature_profile.search_mode.title"), bottomMargin: 8);
        _searchModeComboBox = new ComboBox
        {
            Name = "IncrementalSearchModeComboBox",
            DropDownStyle = ComboBoxStyle.DropDownList,
            Dock = DockStyle.Top,
            Margin = new Padding(0, 2, 0, 2)
        };
        _searchModeComboBox.Items.AddRange(new object[]
        {
            new SearchModeOption(false, UiText.Get("dialog.feature_profile.search_mode.fd")),
            new SearchModeOption(true, UiText.Get("dialog.feature_profile.search_mode.takku"))
        });
        _searchModeComboBox.SelectedIndex = input?.EnableShiftIncrementalSearch == true ? 1 : 0;
        AddSectionControl(searchSection, _searchModeComboBox);
        _searchModeHintLabel = new Label
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            MaximumSize = new Size(340, 0),
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(2, 2, 2, 0)
        };
        AddSectionControl(searchSection, _searchModeHintLabel);
        leftCol.Controls.Add(searchSection, 0, 1);

        // 左-3: 表示
        var displaySection = CreateSection(UiText.Get("dialog.feature_profile.display"), bottomMargin: 0);
        var dispLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 6,
            Margin = new Padding(0, 2, 0, 0),
            Padding = Padding.Empty
        };
        dispLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        dispLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        for (int r = 0; r < 6; r++) dispLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var tabLabel = new Label { Text = UiText.Get("dialog.feature_profile.tab_display"), AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 3, 8, 2) };
        var tabRadios = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        tabRadios.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        tabRadios.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        tabRadios.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _verticalTabLayoutRadioButton = new RadioButton { Text = UiText.Get("dialog.feature_profile.tab_layout.vertical"), AutoSize = true, Margin = new Padding(0, 0, 10, 0) };
        _horizontalTabLayoutRadioButton = new RadioButton { Text = UiText.Get("dialog.feature_profile.tab_layout.horizontal"), AutoSize = true, Margin = Padding.Empty };
        bool useVerticalTabs = isFirstLaunch
            ? true
            : browserTabs?.LayoutMode == BrowserTabLayoutMode.Vertical;
        _verticalTabLayoutRadioButton.Checked = useVerticalTabs;
        _horizontalTabLayoutRadioButton.Checked = !useVerticalTabs;
        tabRadios.Controls.Add(_verticalTabLayoutRadioButton, 0, 0);
        tabRadios.Controls.Add(_horizontalTabLayoutRadioButton, 1, 0);
        dispLayout.Controls.Add(tabLabel, 0, 0);
        dispLayout.Controls.Add(tabRadios, 1, 0);

        var colorLabel = new Label { Text = UiText.Get("dialog.feature_profile.color_preset"), AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 8, 2) };
        _colorThemeComboBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, DisplayMember = nameof(ColorPresetOption.DisplayName), Margin = new Padding(0, 2, 0, 2) };
        _colorThemeComboBox.Items.Add(new ColorPresetOption(
            FileListColorResolver.AutoColorSelectionKey,
            GetColorPresetDisplayName(FileListColorResolver.AutoColorSelectionKey)));
        foreach (string key in FileListColorResolver.BuiltInPresetKeys)
        {
            _colorThemeComboBox.Items.Add(new ColorPresetOption(key, GetColorPresetDisplayName(key)));
        }
        foreach (CustomFileListColorPreset preset in appearance?.CustomFileListColorPresets ?? new List<CustomFileListColorPreset>())
        {
            string key = FileListColorResolver.MakeUserPresetKey(preset.Name);
            _colorThemeComboBox.Items.Add(new ColorPresetOption(key, GetColorPresetDisplayName(key)));
        }
        bool autoColor = settings == null || FileListColorResolver.IsAutoColorSelection(settings);
        string currentTheme = autoColor
            ? FileListColorResolver.AutoColorSelectionKey
            : FileListColorResolver.CanonicalizePresetKey(appearance?.ExplicitColorPresetKey ?? appearance?.ColorTheme);
        int themeIndex = _colorThemeComboBox.Items.Cast<ColorPresetOption>()
            .Select((option, index) => (option, index))
            .Where(pair => string.Equals(pair.option.Key, currentTheme, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.index)
            .DefaultIfEmpty(-1)
            .First();
        _colorThemeComboBox.SelectedIndex = themeIndex >= 0 ? themeIndex : 0;
        dispLayout.Controls.Add(colorLabel, 0, 1);
        dispLayout.Controls.Add(_colorThemeComboBox, 1, 1);

        var modeLabel = new Label { Text = UiText.Get("dialog.feature_profile.file_display_mode"), AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 8, 2) };
        _fileDisplayModeComboBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 2) };
        _fileDisplayModeComboBox.Items.AddRange(new object[]
        {
            new FileDisplayModeOption(BrowserFileDisplayMode.NameOnly, UiText.Get("dialog.feature_profile.file_display_mode.name_only")),
            new FileDisplayModeOption(BrowserFileDisplayMode.NameSize, UiText.Get("dialog.feature_profile.file_display_mode.name_size")),
            new FileDisplayModeOption(BrowserFileDisplayMode.NameSizeDate, UiText.Get("dialog.feature_profile.file_display_mode.name_size_date")),
            new FileDisplayModeOption(BrowserFileDisplayMode.NameExtensionAligned, UiText.Get("dialog.feature_profile.file_display_mode.name_extension_aligned"))
        });
        BrowserFileDisplayMode currentMode = appearance?.FileDisplayMode ?? BrowserFileDisplayMode.NameOnly;
        int modeIndex = _fileDisplayModeComboBox.Items.Cast<FileDisplayModeOption>()
            .Select((opt, idx) => (opt, idx))
            .Where(p => p.opt.Mode == currentMode)
            .Select(p => p.idx)
            .DefaultIfEmpty(0)
            .First();
        _fileDisplayModeComboBox.SelectedIndex = modeIndex;
        dispLayout.Controls.Add(modeLabel, 0, 2);
        dispLayout.Controls.Add(_fileDisplayModeComboBox, 1, 2);

        _showBrowserToolbarCheckBox = new CheckBox
        {
            Text = UiText.Get("dialog.feature_profile.show_toolbar"),
            AutoSize = true,
            Checked = isFirstLaunch ? true : appearance?.ShowBrowserToolbar ?? true,
            Margin = new Padding(0, 4, 0, 1)
        };
        _showFunctionBarCheckBox = new CheckBox
        {
            Text = UiText.Get("dialog.feature_profile.show_function_bar"),
            AutoSize = true,
            Checked = isFirstLaunch ? true : appearance?.ShowFunctionBar ?? true,
            Margin = new Padding(0, 1, 0, 1)
        };
        _showPathAsBreadcrumbCheckBox = new CheckBox
        {
            Text = UiText.Get("dialog.feature_profile.path_as_breadcrumb"),
            AutoSize = true,
            Checked = isFirstLaunch ? true : appearance?.ShowPathAsBreadcrumb ?? false,
            Margin = new Padding(0, 1, 0, 0)
        };
        dispLayout.Controls.Add(_showBrowserToolbarCheckBox, 0, 3);
        dispLayout.SetColumnSpan(_showBrowserToolbarCheckBox, 2);
        dispLayout.Controls.Add(_showFunctionBarCheckBox, 0, 4);
        dispLayout.SetColumnSpan(_showFunctionBarCheckBox, 2);
        dispLayout.Controls.Add(_showPathAsBreadcrumbCheckBox, 0, 5);
        dispLayout.SetColumnSpan(_showPathAsBreadcrumbCheckBox, 2);
        AddSectionControl(displaySection, dispLayout);
        leftCol.Controls.Add(displaySection, 0, 2);

        // 右列
        var rightCol = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(12, 0, 0, 0),
            Padding = Padding.Empty
        };
        rightCol.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        rightCol.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rightCol.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // 右-1: 便利機能（「注意が必要な機能」廃止）
        var convenientSection = CreateSection(UiText.Get("dialog.feature_profile.convenient_features"), bottomMargin: 8);
        _restoreStartupStateCheckBox = new CheckBox { Text = UiText.Get("dialog.feature_profile.restore_previous_state"), AutoSize = true, Checked = _initialRestoreStartupState, Margin = new Padding(0, 2, 0, 1) };
        _enableMouseGesturesCheckBox = new CheckBox { Text = UiText.Get("dialog.feature_profile.mouse_gestures"), AutoSize = true, Checked = isFirstLaunch ? true : input?.EnableMouseGestures ?? true, Margin = new Padding(0, 1, 0, 1) };
        _showFunctionBarTooltipsCheckBox = new CheckBox { Text = UiText.Get("dialog.feature_profile.function_bar_tooltips"), AutoSize = true, Checked = isFirstLaunch ? true : input?.ShowFunctionBarTooltips ?? true, Margin = new Padding(0, 1, 0, 1) };
        _workspaceSnapshotCheckBox = new CheckBox
        {
            Text = UiText.Get("dialog.feature_profile.workspace_snapshot"),
            AutoSize = true,
            Checked = isFirstLaunch
                ? false
                : new FeatureGateService(SelectedProfile, _initialWorkspaceSnapshotOverride).IsEnabled(FeatureId.WorkspaceSnapshot),
            Margin = new Padding(0, 1, 0, 1)
        };
        _clipboardPasteTextAsFileCheckBox = new CheckBox
        {
            Text = UiText.Get("dialog.feature_profile.clipboard_text_as_file"),
            AutoSize = true,
            Checked = isFirstLaunch ? true : fileOperations?.ClipboardPasteTextAsFileEnabled ?? false,
            Margin = new Padding(0, 1, 0, 1)
        };
        _enableDragArchiveHandoffCheckBox = new CheckBox
        {
            Text = UiText.Get("dialog.feature_profile.drag_zip"),
            AutoSize = true,
            Checked = isFirstLaunch ? true : fileOperations?.EnableDragArchiveHandoff ?? false,
            Margin = new Padding(0, 1, 0, 1)
        };
        _includeDragZipManifestCheckBox = new CheckBox
        {
            Text = UiText.Get("dialog.feature_profile.zip_manifest"),
            AutoSize = true,
            Checked = isFirstLaunch ? false : fileOperations?.IncludeDragZipManifest ?? false,
            Margin = new Padding(0, 1, 0, 0)
        };
        var manifestHint = new Label
        {
            Text = UiText.Get("dialog.feature_profile.zip_manifest_hint"),
            Dock = DockStyle.Top,
            AutoSize = true,
            MaximumSize = new Size(340, 0),
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(18, 0, 0, 2)
        };
        AddSectionControl(convenientSection, _restoreStartupStateCheckBox);
        AddSectionControl(convenientSection, _enableMouseGesturesCheckBox);
        AddSectionControl(convenientSection, _showFunctionBarTooltipsCheckBox);
        AddSectionControl(convenientSection, _workspaceSnapshotCheckBox);
        AddSectionControl(convenientSection, _clipboardPasteTextAsFileCheckBox);
        AddSectionControl(convenientSection, _enableDragArchiveHandoffCheckBox);
        AddSectionControl(convenientSection, _includeDragZipManifestCheckBox);
        AddSectionControl(convenientSection, manifestHint);
        rightCol.Controls.Add(convenientSection, 0, 0);

        // 右-2: ファイル管理設定
        var fileMgmtSection = CreateSection(UiText.Get("dialog.feature_profile.file_management"), bottomMargin: 0);
        _useMidFdManagedTrashCheckBox = new CheckBox
        {
            Text = UiText.Get("dialog.feature_profile.managed_trash"),
            AutoSize = true,
            Checked = fileOperations?.UseMidFdManagedTrash ?? false,
            Margin = new Padding(0, 2, 0, 0)
        };
        AddSectionControl(fileMgmtSection, _useMidFdManagedTrashCheckBox);
        rightCol.Controls.Add(fileMgmtSection, 0, 1);

        middleGrid.Controls.Add(leftCol, 0, 0);
        middleGrid.Controls.Add(rightCol, 1, 0);
        contentLayout.Controls.Add(middleGrid, 0, 2);

        // 下段: 外部アプリ（高さを縮約）
        var externalSection = CreateSection(UiText.Get("dialog.feature_profile.external_apps"), bottomMargin: 0);
        var extLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 4,
            RowCount = 2,
            Margin = new Padding(0, 2, 0, 0),
            Padding = Padding.Empty
        };
        extLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        extLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        extLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        extLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        extLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        extLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        extLayout.Controls.Add(new Label { Text = "7-Zip", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 3, 8, 2) }, 0, 0);
        _sevenZipPathBox = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Text = sevenZip?.ExePath ?? string.Empty, Margin = new Padding(0, 1, 6, 1) };
        extLayout.Controls.Add(_sevenZipPathBox, 1, 0);
        extLayout.Controls.Add(CreateBrowseFileButton(_sevenZipPathBox, UiText.Get("dialog.feature_profile.select_seven_zip")), 2, 0);
        _sevenZipStatusLabel = new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Color.DimGray, Margin = new Padding(6, 3, 0, 2) };
        extLayout.Controls.Add(_sevenZipStatusLabel, 3, 0);

        extLayout.Controls.Add(new Label { Text = UiText.Get("dialog.feature_profile.external_editor"), AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 3, 8, 2) }, 0, 1);
        _externalEditorPathBox = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Text = externalTools?.ExternalEditorPath ?? string.Empty, Margin = new Padding(0, 1, 6, 1) };
        _lastPresetEditorPath = NullIfEmpty(_externalEditorPathBox.Text);
        extLayout.Controls.Add(_externalEditorPathBox, 1, 1);
        extLayout.Controls.Add(CreateBrowseFileButton(_externalEditorPathBox, UiText.Get("dialog.feature_profile.select_external_editor"), ApplyExternalEditorPresetForSelection), 2, 1);
        _externalEditorStatusLabel = new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Color.DimGray, Margin = new Padding(6, 3, 0, 2) };
        extLayout.Controls.Add(_externalEditorStatusLabel, 3, 1);

        var extHelp = new Label
        {
            Text = UiText.Get("dialog.feature_profile.external_editor_help"),
            Dock = DockStyle.Top,
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0, 2, 0, 0)
        };
        AddSectionControl(externalSection, extLayout);
        AddSectionControl(externalSection, extHelp);
        contentLayout.Controls.Add(externalSection, 0, 3);

        var bodyPanel = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Padding = Padding.Empty,
            Margin = Padding.Empty
        };
        bodyPanel.Controls.Add(contentLayout);

        // 最下段: 確定/取消（下端固定・AutoSizeでDPI/文字高に応じた余白を確保）
        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(16, 8, 16, 12),
            Margin = Padding.Empty
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _rangeStateLabel = new Label
        {
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, 12, 0),
            Text = string.Empty
        };
        var footerButtons = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Anchor = AnchorStyles.Right,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        var cancelButton = new Button
        {
            Text = UiText.Get("dialog.feature_profile.cancel"),
            AutoSize = true,
            MinimumSize = new Size(96, 30),
            Margin = new Padding(0, 0, 8, 0),
            DialogResult = DialogResult.Cancel
        };
        var okButton = new Button
        {
            Text = isFirstLaunch
                ? UiText.Get("dialog.feature_profile.start_with_settings")
                : UiText.Get("dialog.feature_profile.apply_to_settings"),
            AutoSize = true,
            MinimumSize = new Size(156, 30),
            Margin = Padding.Empty,
            DialogResult = DialogResult.OK
        };
        footerButtons.Controls.Add(cancelButton);
        footerButtons.Controls.Add(okButton);
        footer.Controls.Add(_rangeStateLabel, 0, 0);
        footer.Controls.Add(footerButtons, 1, 0);

        var footerRule = new Panel
        {
            Dock = DockStyle.Fill,
            Height = 1,
            BackColor = SystemColors.ControlLight,
            Margin = Padding.Empty
        };

        var rootLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        rootLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 1F));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rootLayout.Controls.Add(bodyPanel, 0, 0);
        rootLayout.Controls.Add(footerRule, 0, 1);
        rootLayout.Controls.Add(footer, 0, 2);
        Controls.Add(rootLayout);
        AcceptButton = okButton;
        CancelButton = cancelButton;

        _initializingControls = true;
        _basicRangeRadioButton.CheckedChanged += (_, _) => ApplyRangeFromRadio(0);
        _convenientRangeRadioButton.CheckedChanged += (_, _) => ApplyRangeFromRadio(1);
        _allRangeRadioButton.CheckedChanged += (_, _) => ApplyRangeFromRadio(2);
        foreach (CheckBox checkBox in new[]
        {
            _enableMouseGesturesCheckBox,
            _showFunctionBarTooltipsCheckBox,
            _useMidFdManagedTrashCheckBox,
            _enableDragArchiveHandoffCheckBox,
            _includeDragZipManifestCheckBox,
            _clipboardPasteTextAsFileCheckBox
        })
        {
            checkBox.CheckedChanged += (_, _) => RefreshRangeState();
        }
        _restoreStartupStateCheckBox.CheckedChanged += (_, _) =>
        {
            if (!_initializingControls && !_updatingRange)
            {
                _restoreStartupStateChanged = true;
            }
            RefreshRangeState();
        };
        _workspaceSnapshotCheckBox.CheckedChanged += (_, _) =>
        {
            if (!_initializingControls && !_updatingRange)
            {
                _workspaceSnapshotManuallyChanged = true;
            }
            RefreshRangeState();
        };
        _searchModeComboBox.SelectedIndexChanged += (_, _) => RefreshSearchModeHint();
        _sevenZipPathBox.TextChanged += (_, _) => RefreshExternalStatuses();
        _externalEditorPathBox.TextChanged += (_, _) =>
        {
            ApplyExternalEditorPresetForSelection();
            RefreshExternalStatuses();
        };

        int rangeIndex = ResolveRangeIndex();
        _updatingRange = true;
        if (rangeIndex == 0) _basicRangeRadioButton.Checked = true;
        else if (rangeIndex == 1) _convenientRangeRadioButton.Checked = true;
        else if (rangeIndex == 2) _allRangeRadioButton.Checked = true;
        _updatingRange = false;
        RefreshSearchModeHint();
        RefreshRangeState();
        RefreshExternalStatuses();
        _initializingControls = false;

        Rectangle workingArea = Screen.FromPoint(Cursor.Position).WorkingArea;
        rootLayout.PerformLayout();
        int desiredHeight = contentLayout.GetPreferredSize(new Size(ClientSize.Width, 0)).Height
            + footer.GetPreferredSize(new Size(ClientSize.Width, 0)).Height
            + 4;
        ClientSize = new Size(ClientSize.Width, CalculateClientHeightForWorkingArea(desiredHeight, workingArea.Height));
        Shown += (_, _) => { Activate(); BringToFront(); };
    }

    internal static int CalculateClientHeightForWorkingArea(int desiredClientHeight, int workingAreaHeight)
    {
        int maxClientHeight = Math.Max(480, workingAreaHeight - 80);
        return Math.Min(desiredClientHeight, maxClientHeight);
    }

    private void RefreshSearchModeHint()
    {
        bool isShift = _searchModeComboBox.SelectedItem is SearchModeOption opt && opt.EnableShiftSearch;
        _searchModeHintLabel.Text = UiText.Get(isShift
            ? "dialog.feature_profile.search_mode.hint_shift"
            : "dialog.feature_profile.search_mode.hint_at");
    }

    private int ResolveRangeIndex()
    {
        bool basic = !_restoreStartupStateCheckBox.Checked
            && !_enableMouseGesturesCheckBox.Checked
            && _showFunctionBarTooltipsCheckBox.Checked
            && !_useMidFdManagedTrashCheckBox.Checked
            && !_enableDragArchiveHandoffCheckBox.Checked
            && !_includeDragZipManifestCheckBox.Checked
            && !_clipboardPasteTextAsFileCheckBox.Checked
            && !_workspaceSnapshotCheckBox.Checked;
        bool convenient = _restoreStartupStateCheckBox.Checked
            && _enableMouseGesturesCheckBox.Checked
            && _showFunctionBarTooltipsCheckBox.Checked
            && !_useMidFdManagedTrashCheckBox.Checked
            && _enableDragArchiveHandoffCheckBox.Checked
            && !_includeDragZipManifestCheckBox.Checked
            && _clipboardPasteTextAsFileCheckBox.Checked
            && !_workspaceSnapshotCheckBox.Checked;
        bool all = _restoreStartupStateCheckBox.Checked
            && _enableMouseGesturesCheckBox.Checked
            && _showFunctionBarTooltipsCheckBox.Checked
            && _useMidFdManagedTrashCheckBox.Checked
            && _enableDragArchiveHandoffCheckBox.Checked
            && _includeDragZipManifestCheckBox.Checked
            && _clipboardPasteTextAsFileCheckBox.Checked
            && _workspaceSnapshotCheckBox.Checked;
        return basic ? 0 : convenient ? 1 : all ? 2 : -1;
    }

    private void ApplyRangeFromRadio(int index)
    {
        if (_updatingRange) return;
        if ((index == 0 && !_basicRangeRadioButton.Checked)
            || (index == 1 && !_convenientRangeRadioButton.Checked)
            || (index == 2 && !_allRangeRadioButton.Checked))
        {
            return;
        }
        SyncSelectedProfile(index);
        _workspaceSnapshotPresetSelected = true;
        _workspaceSnapshotManuallyChanged = false;
        bool nextRestore = index > 0;
        if (nextRestore != _restoreStartupStateCheckBox.Checked)
        {
            _restoreStartupStateChanged = true;
        }
        _updatingRange = true;
        _restoreStartupStateCheckBox.Checked = nextRestore;
        _enableMouseGesturesCheckBox.Checked = index > 0;
        _showFunctionBarTooltipsCheckBox.Checked = true;
        _useMidFdManagedTrashCheckBox.Checked = index == 2;
        _enableDragArchiveHandoffCheckBox.Checked = index >= 1;
        _includeDragZipManifestCheckBox.Checked = index == 2;
        _clipboardPasteTextAsFileCheckBox.Checked = index >= 1;
        _workspaceSnapshotCheckBox.Checked = index == 2;
        _updatingRange = false;
        RefreshRangeState();
    }

    private void RefreshRangeState()
    {
        if (_updatingRange) return;
        int index = ResolveRangeIndex();
        _updatingRange = true;
        if (index < 0)
        {
            _basicRangeRadioButton.Checked = false;
            _convenientRangeRadioButton.Checked = false;
            _allRangeRadioButton.Checked = false;
        }
        else if (index == 0) _basicRangeRadioButton.Checked = true;
        else if (index == 1) _convenientRangeRadioButton.Checked = true;
        else _allRangeRadioButton.Checked = true;
        _updatingRange = false;
        if (!_initializingControls && index >= 0) SyncSelectedProfile(index);
        _rangeStateLabel.Text = index < 0 ? UiText.Get("dialog.feature_profile.individual_settings") : string.Empty;
    }

    private void SyncSelectedProfile(int index)
    {
        SelectedProfile = index switch
        {
            0 => FeatureProfile.MinimalCore,
            1 => FeatureProfile.PracticalStable,
            2 => FeatureProfile.Full,
            _ => SelectedProfile
        };
    }

    private void RefreshExternalStatuses()
    {
        string? configuredSevenZip = NullIfEmpty(_sevenZipPathBox.Text);
        string? resolvedSevenZip = SevenZipService.ResolveExecutable(configuredSevenZip);
        if (resolvedSevenZip == null)
        {
            _sevenZipStatusLabel.Text = UiText.Get("dialog.feature_profile.seven_zip_not_found");
        }
        else if (configuredSevenZip != null)
        {
            _sevenZipStatusLabel.Text = UiText.Format("dialog.feature_profile.configured_file", Path.GetFileName(resolvedSevenZip));
        }
        else
        {
            _sevenZipStatusLabel.Text = UiText.Format("dialog.feature_profile.detected_file", Path.GetFileName(resolvedSevenZip));
        }

        string? editorPath = NullIfEmpty(_externalEditorPathBox.Text);
        if (!string.IsNullOrEmpty(editorPath) && File.Exists(editorPath))
        {
            _externalEditorStatusLabel.Text = UiText.Format("dialog.feature_profile.configured_file", Path.GetFileName(editorPath));
        }
        else
        {
            _externalEditorStatusLabel.Text = UiText.Get("dialog.feature_profile.editor_not_found");
        }
    }

    private void ApplyExternalEditorPresetForSelection()
    {
        string? selectedPath = NullIfEmpty(_externalEditorPathBox.Text);
        _externalEditorSearchHitArgumentTemplate = KnownEditorSearchHitArgumentPresetService.GetTemplateAfterEditorSelection(
            _lastPresetEditorPath,
            selectedPath,
            _externalEditorSearchHitArgumentTemplate,
            _externalEditorSearchHitArgumentTemplateManuallyEdited);
        _lastPresetEditorPath = selectedPath;
    }

    /// <summary>通常Settingsと同じ「見出し＋罫線」のAutoSizeセクションを作成する。</summary>
    private TableLayoutPanel CreateSection(string title, int bottomMargin = 8)
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0, 0, 0, bottomMargin),
            Padding = Padding.Empty
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 1F));
        var header = new Label
        {
            Text = title,
            Font = new Font(Font, FontStyle.Bold),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 2)
        };
        var rule = new Panel
        {
            Dock = DockStyle.Fill,
            Height = 1,
            BackColor = SystemColors.ControlDark,
            Margin = Padding.Empty
        };
        panel.Controls.Add(header, 0, 0);
        panel.Controls.Add(rule, 0, 1);
        return panel;
    }

    private static void AddSectionControl(TableLayoutPanel section, Control control)
    {
        int row = section.RowCount;
        section.RowCount = row + 1;
        section.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        section.Controls.Add(control, 0, row);
    }

    private Button CreateBrowseFileButton(TextBox target, string title, Action? onPathSelected = null)
    {
        var button = new Button
        {
            Text = UiText.Get("dialog.feature_profile.change"),
            AutoSize = true,
            MinimumSize = new Size(72, 23),
            Margin = new Padding(0, 0, 0, 0)
        };
        button.Click += (_, _) =>
        {
            using var dialog = new OpenFileDialog
            {
                Title = title,
                Filter = UiText.Get("dialog.feature_profile.executable_file_filter"),
                CheckFileExists = true
            };
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                target.Text = dialog.FileName;
                onPathSelected?.Invoke();
            }
        };
        return button;
    }

    private sealed record ColorPresetOption(string Key, string DisplayName)
    {
        public override string ToString() => DisplayName;
    }

    private sealed record SearchModeOption(bool EnableShiftSearch, string DisplayName)
    {
        public override string ToString() => DisplayName;
    }

    private sealed record FileDisplayModeOption(BrowserFileDisplayMode Mode, string DisplayName)
    {
        public override string ToString() => DisplayName;
    }

    private static string GetColorPresetDisplayName(string presetKey)
    {
        string canonical = FileListColorResolver.CanonicalizePresetKey(presetKey);
        if (FileListColorResolver.TryGetUserPresetName(canonical, out string? userPresetName))
        {
            return UiText.Get("settings.text.ed0f59229d1ac5cd") + userPresetName;
        }

        return canonical switch
        {
            FileListColorResolver.AutoColorSelectionKey => UiText.Get("settings.text.9ca4025dd3b30fe8"),
            "MidFdStandard" => UiText.Get("settings.text.d14913248f208f3e"),
            "WinFdCompatible" => UiText.Get("settings.text.02b2c8d9677a8430"),
            _ => FileListColorResolver.GetPresetDisplayName(canonical)
        };
    }

    private static List<UiLanguageOption> BuildUiLanguageOptions(string? requestedLanguage)
    {
        List<UiLanguageOption> available = UiText.DiscoverAvailableLanguages()
            .Where(option => !string.Equals(option.Language, "auto", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (!available.Any(option => string.Equals(option.Language, "en-US", StringComparison.OrdinalIgnoreCase)))
        {
            available.Add(new UiLanguageOption("en-US", UiText.Get("settings.language.english")));
        }

        available = available
            .OrderBy(option => option.Language, StringComparer.OrdinalIgnoreCase)
            .ThenBy(option => option.Language, StringComparer.Ordinal)
            .ToList();
        var options = new List<UiLanguageOption>(available.Count + 2)
        {
            new("auto", UiText.Get("settings.language.auto"))
        };
        options.AddRange(available);

        string requested = string.IsNullOrWhiteSpace(requestedLanguage) ? "auto" : requestedLanguage.Trim();
        if (!options.Any(option => string.Equals(option.Language, requested, StringComparison.OrdinalIgnoreCase)))
        {
            options.Add(new UiLanguageOption(requested, UiText.Format("settings.language.unavailable", requested)));
        }
        return options;
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static FeatureProfile ResolveInitialProfile(AppSettings? settings)
        => FeatureProfileService.TryResolveProfile(settings?.Profile, out FeatureProfile profile)
            ? profile
            : FeatureProfile.PracticalStable;
}
