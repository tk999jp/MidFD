extern alias MidPlayerLite;
extern alias MidPlayerPlayback;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using MidFD.Configuration;
using MidFD.Services;
using MidFD.Dialogs;
using MidFD.Commands;
using MidFD.Models;
using MidFD.Runtime;
using MidPlayerRuntimeFeatures = MidPlayerLite::MidFD.MidPlayerRuntimeFeatures;
using SusiePluginInspectionApi = MidPlayerLite::MidFD.SusiePluginInspectionApi;
using SusiePluginInspectionResult = MidPlayerLite::MidFD.SusiePluginInspectionResult;
using MidPlayerPlaybackSettingsEditor = MidPlayerPlayback::MidFD.Standalone.StandalonePlaybackSettingsEditor;

namespace MidFD;

/// <summary>
/// 設定フォーム。既存設定を壊さず、OK 押下時のみ AppSettings を保存する。
/// </summary>
public class SettingsForm : Form, IMessageFilter
{
    private const int WmMouseWheel = 0x020A;
    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeComboBoxInfo
    {
        public uint Size;
        public NativeRect ItemRect;
        public NativeRect ButtonRect;
        public uint ButtonState;
        public IntPtr ComboWindow;
        public IntPtr ItemWindow;
        public IntPtr ListWindow;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(NativePoint point);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetComboBoxInfo(IntPtr comboWindow, ref NativeComboBoxInfo info);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsChild(IntPtr parentWindow, IntPtr childWindow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr windowHandle);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr windowHandle, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr windowHandle, int message, IntPtr wParam, IntPtr lParam);

    private sealed class SettingsPageContext(string categoryId, string pageId, string title)
    {
        public string CategoryId { get; } = categoryId;
        public string PageId { get; } = pageId;
        public string Title { get; } = title;
        public Panel Root { get; } = new() { Dock = DockStyle.Fill, Visible = false };
        public Panel Content { get; } = new() { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(8) };
        public int InitialContentExtent { get; set; }
    }

    private sealed class SettingsScrollHostPanel : Panel
    {
        public SettingsScrollHostPanel()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = false;
        }
    }

    private sealed record SettingsNavigationCategory(string Id, string TextKey, string Fallback);

    private sealed class SettingsCategoryContext(string id)
    {
        public string Id { get; } = id;
        public Panel Root { get; } = new() { Dock = DockStyle.Fill };
        public SettingsScrollHostPanel ScrollHost { get; } = new() { Dock = DockStyle.Fill, AutoScroll = true };
        public Panel Stack { get; } = new() { Location = Point.Empty };
        public List<SettingsPageContext> Sections { get; } = new();
        public bool IsLayingOut { get; set; }
        public bool WheelControlsTracked { get; set; }
        public int DesiredScrollOffset { get; set; }
    }

    private sealed class LayoutBatch : IDisposable
    {
        private readonly Control _control;
        private bool _resumed;
        public LayoutBatch(Control control) { _control = control; _control.SuspendLayout(); }
        public void Dispose()
        {
            if (_resumed) return;
            _resumed = true;
            _control.ResumeLayout(true);
        }
    }
    private const int FontPreviewSampleMinimumHeightLogical = 44;
    private const int FontPreviewSampleMaximumHeightLogical = 240;
    private const int FontPreviewSampleBottomPaddingLogical = 20;
    private const int FontPreviewSampleInnerPaddingLogical = 6;
    private const int FontPreviewSampleRightMarginLogical = 12;
    private const int FontPreviewSampleControlGapLogical = 12;

    private readonly AppSettings _settings;
    private readonly ISettingsApplicationPort _settingsApplication;
    private readonly Func<string, CommandExecutionContext, bool>? _executeCommand;
    private readonly Func<bool> _isFileOperationBusy;
    private readonly Func<System.Text.Json.JsonElement?, string?, MidPlayerPlaybackSettingsEditor>? _mediaPlaybackEditorFactory;
    private readonly Func<System.Text.Json.JsonElement?>? _latestMidPlayerPayload;
    private readonly Func<bool>? _confirmLanguageRestart;
    private MidPlayerPlaybackSettingsEditor? _mediaPlaybackEditor;
    private bool _externalStatusEnabled;
    private readonly System.Windows.Forms.Timer _busyAvailabilityTimer = new() { Interval = 200 };
    private Button? _settingsSaveButton;
    private Button? _settingsApplyButton;
    private Button? _settingsExportButton;
    private Button? _settingsImportButton;
    private Configuration.SettingsSqliteStore.SettingsSaveResult? _lastSettingsSaveResult;
    private string _lastPersistedUiLanguage = "auto";

    private readonly TextBox _sevenZipPathBox;
    private readonly ComboBox _packDialogModeCombo;
    private readonly TextBox _diffPathBox;
    private readonly TextBox _editorPathBox;
    private readonly TextBox _editorSearchHitArgumentTemplateBox;
    private readonly Button _applyEditorArgumentPresetButton;
    private readonly Label _editorArgumentPresetStatusLabel;
    private readonly Label _sevenZipStatusLabel;
    private readonly Label _diffStatusLabel;
    private readonly Label _editorStatusLabel;
    private readonly ComboBox _filerFontCombo;
    private readonly NumericUpDown _filerFontSizeBox;
    private readonly NumericUpDown _browserTabFontSizeBox;
    private readonly NumericUpDown _browserTabWidthBox;
    private ComboBox _browserTabLayoutModeCombo = null!;
    private ComboBox _browserTabNewPositionCombo = null!;
    private NumericUpDown _browserTabNavigationWidthBox = null!;
    private NumericUpDown _browserTabMultiDirectoryOpenThresholdBox = null!;
    private readonly ComboBox _viewerFontCombo;
    private readonly NumericUpDown _viewerFontSizeBox;
    private TextBox _fileListFontSample = null!;
    private TextBox _viewerFontSample = null!;
    private readonly ComboBox _colorThemeCombo;
    private readonly CheckBox _showExtensionsCheckBox;
    private readonly CheckBox _showBrowserTabCategoryRowCheckBox;
    private readonly CheckBox _showDirectoryMarkerCheckBox;
    private readonly CheckBox _showHiddenFilesCheckBox;
    private readonly CheckBox _showItemIconsCheckBox;
    private readonly CheckBox _useUnderlineCursorCheckBox;
    private readonly CheckBox _showFunctionBarCheckBox;
    private readonly CheckBox _showBrowserToolbarCheckBox;
    private readonly CheckBox _showPathAsBreadcrumbCheckBox;
    private CheckBox _workspaceSnapshotEnabledCheckBox = null!;
    private readonly ComboBox _fileDisplayModeCombo;
    private readonly ComboBox _dateFormatCombo;
    private readonly ComboBox _sizeFormatCombo;
    private ComboBox _uiLanguageCombo = null!;
    private readonly CheckBox _viewerWordWrapCheckBox;
    private ComboBox _markdownViewerModeCombo = null!;
    private readonly CheckBox _reuseImageViewerCheckBox;
    private readonly CheckBox _closeImageViewerOnNonImageCheckBox;
    private readonly CheckBox _rememberImageViewerBoundsCheckBox;
    private readonly CheckBox _defaultMediaViewerPlaybackLockedCheckBox;
    private readonly ComboBox _videoSeekStepSecondsCombo;
    private readonly ComboBox _videoPlaybackVolumeCombo;
    private readonly CheckBox _useCustomColorsCheckBox;
    private readonly CheckBox _enableColorAssistCheckBox;
    private readonly DataGridView _susiePluginsGrid;
    private readonly DataGridView _decoderSelectionGrid;
    private readonly TextBox _disabledStandardExtensionsBox;
    private readonly Dictionary<string, SusiePluginInspection> _susiePluginMetadata = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _susieDecoderRepairOriginals = new(StringComparer.OrdinalIgnoreCase);
    private readonly CheckBox _confirmDeleteCheckBox;
    private readonly CheckBox _confirmPermanentDeleteCheckBox;
    private readonly CheckBox _useMidFdManagedTrashCheckBox;
    private readonly CheckBox _managedTrashAutoHandoffCheckBox;
    private readonly NumericUpDown _managedTrashUndoRetentionDaysBox;
    private readonly ComboBox _managedTrashRetentionPresetBox;
    private readonly CheckBox _reloadAfterFileOperationCheckBox;
    private readonly CheckBox _selectCreatedItemCheckBox;
    private readonly CheckBox _clipboardPasteTextAsFileCheckBox;
    private CheckBox _enableDragArchiveHandoffCheckBox = null!;
    private CheckBox _includeDragZipManifestCheckBox = null!;
    private CheckBox _cascadeMidFdContextMenuCheckBox = null!;
    private readonly CheckBox _restoreStartupStateCheckBox;
    private readonly CheckBox _restoreTabsOnStartupCheckBox;
    private readonly CheckBox _restoreLastPathCheckBox;
    private readonly CheckBox _restoreDisplayStateCheckBox;
    private readonly CheckBox _restoreWindowBoundsCheckBox;
    private readonly CheckBox _restoreColumnCountCheckBox;
    private readonly CheckBox _restoreSortCheckBox;
    private readonly CheckBox _enableMouseGesturesCheckBox;
    private readonly InputAssignmentDialog _embeddedInputAssignmentView;
    private readonly CheckBox _enableLogCheckBox;
    private readonly CheckBox _enableDetailedLogCheckBox;
    private readonly ToolTip _statusToolTip = new();
    private readonly CommandRegistry _commandRegistry = new();
    private readonly Dictionary<string, string> _installedFontNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<Control> _externalLocalizationRoots = new();
    private readonly TreeView _settingsNavigationTree = new()
    {
        Dock = DockStyle.Fill,
        HideSelection = false,
        FullRowSelect = true,
        ShowLines = true,
        ShowPlusMinus = true,
        ShowRootLines = false,
        BorderStyle = BorderStyle.None,
        TabStop = true
    };
    private readonly Panel _settingsPageHost = new() { Dock = DockStyle.Fill };
    private readonly Dictionary<string, SettingsPageContext> _settingsPages = new(StringComparer.Ordinal);
    private readonly List<SettingsPageContext> _settingsPageOrder = new();
    private readonly Dictionary<string, SettingsCategoryContext> _settingsCategoryPages = new(StringComparer.Ordinal);
    private readonly Dictionary<Control, Rectangle> _settingsInitialBounds = new();
    private SettingsCategoryContext? _selectedSettingsCategory;
    private readonly HashSet<Control> _settingsWheelTrackedControls = new();
    private ComboBox? _expandedSettingsComboBox;
    private int _settingsWheelDeltaRemainder;
    private bool _settingsNavigationReady;
    private Panel? _hostedVideoSettingsSupplement;
    private bool _mediaPlaybackSectionsInitialized;
    private bool _suppressFontPreviewEvents;
    private FileListColorResolver.ResolvedColors? _drawPreviewColors;
    private FunctionPreviewPalette _functionPreviewPalette = new(Color.Black, Color.Gray, Color.White, Color.Black);
    private Color[]? _fieldSwatchColors;
    private Dictionary<string, string> _mouseGestureCommandMapDraft;
    private Dictionary<string, List<string>> _browserKeyCommandOverridesDraft;
    private Dictionary<string, string?> _functionBarCommandOverridesStandardDraft;
    private Dictionary<string, string?> _functionBarCommandOverridesFdCompatibleDraft;
    private Dictionary<string, string?> _functionBarCommandOverridesShiftStandardDraft = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string?> _functionBarCommandOverridesShiftFdCompatibleDraft = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string?> _functionBarCommandOverridesCtrlStandardDraft = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string?> _functionBarCommandOverridesCtrlFdCompatibleDraft = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string?> _functionBarCommandOverridesAltStandardDraft = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string?> _functionBarCommandOverridesAltFdCompatibleDraft = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, FunctionBarLabelOverride> _functionBarLabelOverridesStandardDraft;
    private Dictionary<string, FunctionBarLabelOverride> _functionBarLabelOverridesFdCompatibleDraft;
    private Dictionary<string, FunctionBarLabelOverride> _functionBarLabelOverridesShiftStandardDraft;
    private Dictionary<string, FunctionBarLabelOverride> _functionBarLabelOverridesShiftFdCompatibleDraft;
    private Dictionary<string, FunctionBarLabelOverride> _functionBarLabelOverridesCtrlStandardDraft = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, FunctionBarLabelOverride> _functionBarLabelOverridesCtrlFdCompatibleDraft = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, FunctionBarLabelOverride> _functionBarLabelOverridesAltStandardDraft = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, FunctionBarLabelOverride> _functionBarLabelOverridesAltFdCompatibleDraft = new(StringComparer.OrdinalIgnoreCase);
    private CheckBox? _showFunctionBarTooltipsCheckBox;
    private ComboBox? _incrementalSearchModeCombo;

    // 配色タブ用の新規追加フィールド
    private readonly Button _deleteColorPresetButton;
    private readonly ListBox _fileListColorFieldListBox;
    private readonly TextBox _fileListColorHexTextBox;
    private readonly NumericUpDown _fileListColorRedBox;
    private readonly NumericUpDown _fileListColorGreenBox;
    private readonly NumericUpDown _fileListColorBlueBox;
    private readonly Button _fileListColorPickerButton;
    private readonly Panel _fileListColorCurrentPreviewPanel;
    private readonly ListView _fileListColorPreviewPanel;
    private readonly Label _fileListColorWarningLabel;
    private readonly Panel _functionBarPreviewPanel;
    private bool _updatingColorFromUi;
    private bool _suppressColorUiEvents;
    private bool _suppressWorkspaceSnapshotSettingEvents;
    private bool _workspaceSnapshotOverrideEdited;
    private bool _fileListCustomColorsEnabledForSave;
    private string? _lastPresetEditorPath;
    private bool _editorArgumentTemplateWasManuallyEdited;
    private bool _updatingEditorArgumentTemplate;

    public enum InitialTab
    {
        Display = 0,
        Color = 1,
        Operation = 2,
        InputAssignment = 3,
        External = 4,
        StartupAndLog = 5,
        MediaPlayback = 6,
        MediaPlaybackMidi = 7,
        Language = 8
    }

    public event EventHandler? SettingsApplied;
    public bool ImportedSettingsApplied { get; private set; }
    internal bool RestartRequested { get; private set; }
    internal bool ClosedByApplyingRestart { get; private set; }

    public SettingsForm(
        AppSettings settings,
        FeatureProfile effectiveProfile,
        InitialTab initialTab = InitialTab.Display)
        : this(settings, effectiveProfile, initialTab, new SettingsApplicationCoordinator())
    {
    }

    internal SettingsForm(
        AppSettings settings,
        FeatureProfile effectiveProfile,
        InitialTab initialTab,
        ISettingsApplicationPort? settingsApplication = null,
        Func<string, CommandExecutionContext, bool>? executeCommand = null,
        Func<bool>? isFileOperationBusy = null,
        Func<System.Text.Json.JsonElement?, string?, MidPlayerPlaybackSettingsEditor>? mediaPlaybackEditorFactory = null,
        Func<System.Text.Json.JsonElement?>? latestMidPlayerPayload = null,
        Func<bool>? confirmLanguageRestart = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        using var formLayout = new LayoutBatch(this);
        DoubleBuffered = true;
        _settingsApplication = settingsApplication ?? new SettingsApplicationCoordinator();
        _executeCommand = executeCommand;
        _isFileOperationBusy = isFileOperationBusy ?? (() => false);
        _mediaPlaybackEditorFactory = mediaPlaybackEditorFactory;
        _latestMidPlayerPayload = latestMidPlayerPayload;
        _confirmLanguageRestart = confirmLanguageRestart;
        _settings = _settingsApplication.CreateSettingsDraft(settings, effectiveProfile);
        _lastPersistedUiLanguage = NormalizeUiLanguageForComparison(settings.UiLanguage);

        _mouseGestureCommandMapDraft = new Dictionary<string, string>(_settings.Input.MouseGestureCommandMap, StringComparer.OrdinalIgnoreCase);
        _browserKeyCommandOverridesDraft = new Dictionary<string, List<string>>(_settings.Input.BrowserKeyCommandOverrides, StringComparer.OrdinalIgnoreCase);
        _functionBarCommandOverridesStandardDraft = new Dictionary<string, string?>(_settings.Input.FunctionBarCommandOverridesStandard, StringComparer.OrdinalIgnoreCase);
        _functionBarCommandOverridesFdCompatibleDraft = new Dictionary<string, string?>(_settings.Input.FunctionBarCommandOverridesFdCompatible, StringComparer.OrdinalIgnoreCase);
        _functionBarLabelOverridesStandardDraft = _settings.Input.FunctionBarLabelOverridesStandard.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _functionBarLabelOverridesFdCompatibleDraft = _settings.Input.FunctionBarLabelOverridesFdCompatible.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _functionBarLabelOverridesShiftStandardDraft = _settings.Input.FunctionBarLabelOverridesShiftStandard.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _functionBarLabelOverridesShiftFdCompatibleDraft = _settings.Input.FunctionBarLabelOverridesShiftFdCompatible.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _functionBarLabelOverridesCtrlStandardDraft = _settings.Input.FunctionBarLabelOverridesCtrlStandard.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _functionBarLabelOverridesCtrlFdCompatibleDraft = _settings.Input.FunctionBarLabelOverridesCtrlFdCompatible.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _functionBarLabelOverridesAltStandardDraft = _settings.Input.FunctionBarLabelOverridesAltStandard.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _functionBarLabelOverridesAltFdCompatibleDraft = _settings.Input.FunctionBarLabelOverridesAltFdCompatible.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _fileListCustomColorsEnabledForSave = _settings.Appearance.UseCustomFileListColors;
        _suppressColorUiEvents = true;

        // 不要になったカスタム色チェックボックスのダミー初期化
        _useCustomColorsCheckBox = new CheckBox { Checked = _settings.Appearance.UseCustomFileListColors };

        Text = "設定";
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        Padding = new Padding(12);
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Rectangle workArea = Screen.FromPoint(Cursor.Position).WorkingArea;
        int initialWidth = Math.Min(880, Math.Max(560, workArea.Width - 80));
        int initialHeight = Math.Min(620, Math.Max(460, workArea.Height - 100));
        ClientSize = new Size(initialWidth, initialHeight);
        MinimumSize = new Size(Math.Min(720, initialWidth), Math.Min(500, initialHeight));

        var navigationSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            FixedPanel = FixedPanel.Panel1,
            IsSplitterFixed = false
        };
        navigationSplit.Panel1.Padding = new Padding(2, 4, 4, 4);
        navigationSplit.Panel2.Padding = new Padding(4);
        navigationSplit.Panel1.Controls.Add(_settingsNavigationTree);
        navigationSplit.Panel2.Controls.Add(_settingsPageHost);

        var bottomPanel = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 52
        };

        Controls.Add(navigationSplit);
        Controls.Add(bottomPanel);

        string[] fonts = GetInstalledFontNames();
        foreach (string font in fonts) _installedFontNames[font] = font;
        string[] fontOptions = [MidFD.Helpers.FontResolver.SystemDefaultFontFamily, .. fonts];
        string[] dateFormats = { "yyyy-MM-dd HH:mm", "yyyy/MM/dd HH:mm:ss", "yyyy-MM-dd(ddd) HH:mm", AppearanceSettings.SystemDefaultDateFormat };
        string[] sizeFormats = { "HumanReadable", "Bytes", "KB/MB" };

        SettingsPageContext fileListPage = CreateSettingsPage("display", "display.file-list", "settings.navigation.page.fileList");
        SettingsPageContext tabsNavigationPage = CreateSettingsPage("display", "display.tabs-navigation", "settings.navigation.page.tabsNavigation");
        SettingsPageContext colorPage = CreateSettingsPage("display", "display.colors", "settings.navigation.page.colors");
        SettingsPageContext viewerPage = CreateSettingsPage("viewer", "viewer.display-behavior", "settings.navigation.page.viewerDisplay");
        SettingsPageContext decoderPage = CreateSettingsPage("viewer", "viewer.image-decoders", "settings.navigation.page.imageDecoders");
        SettingsPageContext fileOperationsPage = CreateSettingsPage("operations", "operations.file-operations", "settings.navigation.page.fileOperations");
        SettingsPageContext deleteTrashPage = CreateSettingsPage("operations", "operations.delete-trash", "settings.navigation.page.deleteTrash");
        SettingsPageContext searchInputPage = CreateSettingsPage("operations", "operations.search-input", "settings.navigation.page.searchInput");
        CreateSettingsPage("operations", "operations.input-assignments", "settings.navigation.page.inputAssignments");
        SettingsPageContext dragZipPage = CreateSettingsPage("operations", "operations.drag-zip", "settings.navigation.page.dragZip");
        CreateSettingsPage("media", "media.player", "settings.navigation.page.player");
        SettingsPageContext videoPage = CreateSettingsPage("media", "media.video", "settings.navigation.page.video");
        CreateSettingsPage("media", "media.keyboard-mouse", "settings.navigation.page.keyboardMouse");
        CreateSettingsPage("media", "media.audio", "settings.navigation.page.audio");
        CreateSettingsPage("media", "media.midi", "settings.navigation.page.midi");
        CreateSettingsPage("media", "media.playlist", "settings.navigation.page.playlist");
        SettingsPageContext externalToolsPage = CreateSettingsPage("external", "external.apps-tools", "settings.navigation.page.externalTools");
        SettingsPageContext externalEditorPage = CreateSettingsPage("external", "external.editor", "settings.navigation.page.externalEditor");
        SettingsPageContext generalPage = CreateSettingsPage("general", "general.basic", "settings.navigation.page.general");
        SettingsPageContext startupPage = CreateSettingsPage("general", "general.startup", "settings.navigation.page.startupRestore");
        SettingsPageContext loggingPage = CreateSettingsPage("general", "general.logging", "settings.navigation.page.logging");

        (_filerFontCombo, _filerFontSizeBox, _browserTabFontSizeBox, _browserTabWidthBox, _showBrowserTabCategoryRowCheckBox, _showExtensionsCheckBox, _showDirectoryMarkerCheckBox, _showHiddenFilesCheckBox, _showItemIconsCheckBox, _useUnderlineCursorCheckBox, _showFunctionBarCheckBox, _showBrowserToolbarCheckBox, _showPathAsBreadcrumbCheckBox, _fileDisplayModeCombo, _dateFormatCombo, _sizeFormatCombo,
         _viewerFontCombo, _viewerFontSizeBox, _viewerWordWrapCheckBox, _markdownViewerModeCombo, _reuseImageViewerCheckBox, _closeImageViewerOnNonImageCheckBox, _rememberImageViewerBoundsCheckBox, _defaultMediaViewerPlaybackLockedCheckBox)
            = BuildDisplayAndPreviewTab(fileListPage.Content, tabsNavigationPage.Content, viewerPage.Content, generalPage.Content, fontOptions, dateFormats, sizeFormats);
        _workspaceSnapshotEnabledCheckBox.CheckedChanged += (_, _) =>
        {
            if (!_suppressWorkspaceSnapshotSettingEvents)
            {
                _workspaceSnapshotOverrideEdited = true;
            }
        };

        ColorTabResult colorTabResult = BuildColorTab(colorPage.Content);
        _enableColorAssistCheckBox = colorTabResult.EnableColorAssistCheckBox;
        _colorThemeCombo = colorTabResult.ColorThemeCombo;
        _deleteColorPresetButton = colorTabResult.DeleteColorPresetButton;
        _fileListColorFieldListBox = colorTabResult.FileListColorFieldListBox;
        _fileListColorHexTextBox = colorTabResult.FileListColorHexTextBox;
        _fileListColorRedBox = colorTabResult.FileListColorRedBox;
        _fileListColorGreenBox = colorTabResult.FileListColorGreenBox;
        _fileListColorBlueBox = colorTabResult.FileListColorBlueBox;
        _fileListColorPickerButton = colorTabResult.FileListColorPickerButton;
        _fileListColorCurrentPreviewPanel = colorTabResult.FileListColorCurrentPreviewPanel;
        _fileListColorPreviewPanel = colorTabResult.FileListColorPreviewPanel;
        _fileListColorWarningLabel = colorTabResult.FileListColorWarningLabel;
        _functionBarPreviewPanel = colorTabResult.FunctionBarPreviewPanel;

        (_confirmDeleteCheckBox, _confirmPermanentDeleteCheckBox, _useMidFdManagedTrashCheckBox, _managedTrashAutoHandoffCheckBox, _managedTrashUndoRetentionDaysBox, _managedTrashRetentionPresetBox, _reloadAfterFileOperationCheckBox, _selectCreatedItemCheckBox, _clipboardPasteTextAsFileCheckBox,
         _enableMouseGesturesCheckBox, _videoSeekStepSecondsCombo, _videoPlaybackVolumeCombo)
            = BuildOperationAndInputTab(deleteTrashPage.Content, fileOperationsPage.Content, searchInputPage.Content, videoPage.Content, dragZipPage.Content);

        _embeddedInputAssignmentView = BuildInputAssignmentTab();
        if (_incrementalSearchModeCombo is not null)
        {
            _incrementalSearchModeCombo.SelectedValueChanged += (_, _) => SyncShiftSearchModeFromControls();
        }

        (_restoreStartupStateCheckBox, _restoreTabsOnStartupCheckBox, _restoreLastPathCheckBox, _restoreDisplayStateCheckBox, _restoreWindowBoundsCheckBox, _restoreColumnCountCheckBox, _restoreSortCheckBox)
            = BuildLaunchAndRestoreTab(startupPage.Content);

        (_sevenZipPathBox, _packDialogModeCombo, _diffPathBox, _editorPathBox, _editorSearchHitArgumentTemplateBox, _applyEditorArgumentPresetButton, _editorArgumentPresetStatusLabel, _sevenZipStatusLabel, _diffStatusLabel, _editorStatusLabel)
            = BuildExternalTab(externalToolsPage.Content, externalEditorPage.Content);
        _lastPresetEditorPath = NullIfEmpty(_editorPathBox.Text);
        _editorSearchHitArgumentTemplateBox.TextChanged += (_, _) =>
        {
            if (!_updatingEditorArgumentTemplate)
            {
                _editorArgumentTemplateWasManuallyEdited = true;
            }
        };
        _editorPathBox.Leave += (_, _) => CommitExternalEditorPathSelection(force: false);
        RefreshExternalEditorPresetStatus();

        (_susiePluginsGrid, _decoderSelectionGrid, _disabledStandardExtensionsBox) = BuildImageDecoderTab(decoderPage.Content);

        (_enableLogCheckBox, _enableDetailedLogCheckBox) = BuildLogTab(loggingPage.Content);

        InitializeColorTabState();
        _suppressColorUiEvents = false;

        BuildSettingsCategoryPages();

        var btnOk = new Button
        {
            Text = "OK",
            DialogResult = DialogResult.OK,
            Size = new Size(80, 32),
            Location = new Point(bottomPanel.Width - 176, 10),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
        };
        btnOk.Click += BtnOk_Click;
        _settingsSaveButton = btnOk;

        var btnCancel = new Button
        {
            Text = "キャンセル",
            DialogResult = DialogResult.Cancel,
            Size = new Size(80, 32),
            Location = new Point(bottomPanel.Width - 88, 10),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
        };

        var btnApply = new Button
        {
            Text = "適用",
            Size = new Size(80, 32),
            Location = new Point(bottomPanel.Width - 264, 10),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
        };
        btnApply.Click += BtnApply_Click;
        _settingsApplyButton = btnApply;

        var btnExport = new Button
        {
            Text = "設定をエクスポート",
            Size = new Size(124, 32),
            Location = new Point(0, 10),
            Anchor = AnchorStyles.Top | AnchorStyles.Left,
        };
        btnExport.Click += (_, _) => ExportSettings();
        _settingsExportButton = btnExport;

        var btnImport = new Button
        {
            Text = "設定をインポート",
            Size = new Size(124, 32),
            Location = new Point(132, 10),
            Anchor = AnchorStyles.Top | AnchorStyles.Left,
        };
        btnImport.Click += (_, _) => ImportSettings();
        _settingsImportButton = btnImport;

        bottomPanel.Controls.Add(btnOk);
        bottomPanel.Controls.Add(btnCancel);
        bottomPanel.Controls.Add(btnApply);
        bottomPanel.Controls.Add(btnExport);
        bottomPanel.Controls.Add(btnImport);

        LocalizeOwnSettingsControls(this);
        foreach (SettingsPageContext page in _settingsPageOrder)
        {
            LocalizeOwnSettingsControls(page.Root);
        }

        BuildSettingsNavigation(MapInitialTabToPage(initialTab));

        AcceptButton = btnOk;
        CancelButton = btnCancel;

        _busyAvailabilityTimer.Tick += (_, _) => UpdateBusyCommandAvailability();
        Shown += (_, _) =>
        {
            Application.AddMessageFilter(this);
            PerformLayout();
            navigationSplit.PerformLayout();
            ConfigureSettingsNavigationSplit(navigationSplit, Math.Clamp(initialWidth / 5, 180, 230));
            if (_selectedSettingsCategory is not null)
                ConfigureSettingsCategoryLayout(_selectedSettingsCategory);
            UpdateBusyCommandAvailability();
            _busyAvailabilityTimer.Start();
        };
        VisibleChanged += (_, _) =>
        {
            if (Visible && IsHandleCreated)
            {
                UpdateBusyCommandAvailability();
                _busyAvailabilityTimer.Start();
            }
            else
            {
                _busyAvailabilityTimer.Stop();
            }
        };
        FormClosed += (_, _) =>
        {
            Application.RemoveMessageFilter(this);
            _busyAvailabilityTimer.Stop();
            _busyAvailabilityTimer.Dispose();
            _mediaPlaybackEditor?.Dispose();
        };
        Disposed += (_, _) => _mediaPlaybackEditor?.Dispose();
        Disposed += (_, _) => { if (!_embeddedInputAssignmentView.IsDisposed) _embeddedInputAssignmentView.Dispose(); };
    }

    private static string GetSettingsLiteralKey(string sourceText)
    {
        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(sourceText));
        return $"settings.text.{Convert.ToHexString(digest)[..16].ToLowerInvariant()}";
    }

    private static string LocalizeSettingsText(string sourceText)
    {
        string key = GetSettingsLiteralKey(sourceText);
        string translated = UiText.Get(key);
        return string.Equals(translated, key, StringComparison.Ordinal) ? sourceText : translated;
    }

    private static string FormatSettingsText(string key, params object?[] arguments)
        => UiText.Format($"settings.{key}", arguments);

    private static string LocalizeSettingsTransferMessage(SettingsSqliteStore.SettingsTransferResult result)
    {
        if (result.PayloadStatus is SettingsSqliteStore.SettingsPayloadVersionStatus.UnsupportedOlder
            or SettingsSqliteStore.SettingsPayloadVersionStatus.UnsupportedFuture)
        {
            return FormatSettingsText(
                "transfer.unsupportedPayload",
                result.PayloadVersion ?? 0,
                result.SupportedPayloadVersion);
        }

        return LocalizeSettingsText(result.UserMessage);
    }

    private static string LocalizeEditorArgumentTemplateError(string? error)
    {
        if (string.IsNullOrEmpty(error))
        {
            return string.Empty;
        }

        const string unknownPlaceholderPrefix = "未定義のplaceholderです: ";
        if (error.StartsWith(unknownPlaceholderPrefix, StringComparison.Ordinal))
        {
            return FormatSettingsText(
                "validation.editorTemplate.unknownPlaceholder",
                error[unknownPlaceholderPrefix.Length..]);
        }

        string? key = error switch
        {
            "引数テンプレートが空です。" => "validation.editorTemplate.empty",
            "引数テンプレートにNULまたは改行を含めることはできません。" => "validation.editorTemplate.lineBreak",
            "引数テンプレートの引用符が閉じていません。" => "validation.editorTemplate.unclosedQuote",
            "引数テンプレートには {file} が必要です。" => "validation.editorTemplate.fileRequired",
            "引数テンプレートに対応しない '}' があります。" => "validation.editorTemplate.unexpectedClosingBrace",
            "引数テンプレートのplaceholderが閉じていません。" => "validation.editorTemplate.unclosedPlaceholder",
            _ => null
        };

        return key is null ? error : UiText.Get($"settings.{key}");
    }

    private void LocalizeOwnSettingsControls(Control root)
        => LocalizeSettingsControls(root, _externalLocalizationRoots);

    private SettingsPageContext CreateSettingsPage(string categoryId, string pageId, string titleKey)
    {
        string pageTitle = UiText.Get(titleKey);
        if (string.Equals(pageTitle, titleKey, StringComparison.Ordinal))
            pageTitle = pageId;
        var page = new SettingsPageContext(categoryId, pageId, pageTitle);
        page.Root.Name = $"SettingsPage_{pageId.Replace('.', '_').Replace('-', '_')}";
        page.Root.Size = new Size(880, 680);
        page.Content.Name = $"SettingsContent_{pageId.Replace('.', '_').Replace('-', '_')}";
        page.Content.Size = new Size(860, 632);

        var header = new Panel { Dock = DockStyle.Top, Height = 38, Padding = new Padding(8, 4, 8, 6) };
        var title = new Label
        {
            Text = page.Title,
            Dock = DockStyle.Fill,
            Font = new Font(Font, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true
        };
        title.Disposed += (_, _) => title.Font.Dispose();
        header.Controls.Add(title);
        header.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = SystemColors.ControlDark });
        page.Root.Controls.Add(page.Content);
        page.Root.Controls.Add(header);

        _settingsPages.Add(pageId, page);
        _settingsPageOrder.Add(page);
        return page;
    }

    public bool PreFilterMessage(ref Message m)
    {
        if (m.Msg != WmMouseWheel)
            return false;

        long lParam = m.LParam.ToInt64();
        NativePoint wheelPoint = new()
        {
            X = unchecked((short)(lParam & 0xFFFF)),
            Y = unchecked((short)((lParam >> 16) & 0xFFFF))
        };

        if (!Visible || _selectedSettingsCategory is not { } category)
        {
            return false;
        }

        if (TryForwardMouseWheelToExpandedComboBox(ref m, wheelPoint))
        {
            return true;
        }

        if (!category.ScrollHost.IsHandleCreated || !category.ScrollHost.Visible)
        {
            return false;
        }

        Rectangle visibleViewport = category.ScrollHost.RectangleToScreen(category.ScrollHost.ClientRectangle);
        if (!visibleViewport.Contains(wheelPoint.X, wheelPoint.Y))
        {
            return false;
        }

        if (!IsHandleCreated)
        {
            return false;
        }
        IntPtr settingsWindow = Handle;
        if (m.HWnd != settingsWindow && !IsChild(settingsWindow, m.HWnd))
        {
            return false;
        }

        IntPtr hoveredWindow = WindowFromPoint(wheelPoint);
        bool belongsToSelectedCategory = false;
        DataGridView? hoveredDataGridView = null;
        Control? hoveredControl = null;
        if (hoveredWindow != IntPtr.Zero)
        {
            if (hoveredWindow != settingsWindow && !IsChild(settingsWindow, hoveredWindow))
            {
                return false;
            }

            hoveredControl = Control.FromChildHandle(hoveredWindow);
            for (Control? current = hoveredControl; current is not null; current = current.Parent)
            {
                if (hoveredDataGridView is null && current is DataGridView grid)
                    hoveredDataGridView = grid;

                if (ReferenceEquals(current, category.Root))
                {
                    belongsToSelectedCategory = true;
                    break;
                }
            }
        }
        if (belongsToSelectedCategory
            && hoveredDataGridView is { ContainsFocus: true, IsHandleCreated: true } focusedGrid)
        {
            _settingsWheelDeltaRemainder = 0;
            SendMessage(focusedGrid.Handle, m.Msg, m.WParam, m.LParam);
            return true;
        }

        int wheelDelta = unchecked((short)((m.WParam.ToInt64() >> 16) & 0xFFFF));
        if (wheelDelta == 0)
        {
            return true;
        }

        _settingsWheelDeltaRemainder += wheelDelta;
        int deltaPerNotch = Math.Max(1, SystemInformation.MouseWheelScrollDelta);
        int notches = _settingsWheelDeltaRemainder / deltaPerNotch;
        _settingsWheelDeltaRemainder -= notches * deltaPerNotch;
        if (notches == 0)
        {
            return true;
        }

        int lines = SystemInformation.MouseWheelScrollLines;
        int scrollAmount = lines == -1
            ? Math.Max(1, category.ScrollHost.ClientSize.Height)
            : Math.Max(0, lines) * Math.Max(20, category.Stack.Font.Height);
        int currentOffset = Math.Max(0, -category.ScrollHost.AutoScrollPosition.Y);
        int maximumOffset = GetMaximumScrollOffset(category.ScrollHost, category.Stack.Height);
        int nextOffset = Math.Clamp(currentOffset - notches * scrollAmount, 0, maximumOffset);
        if (maximumOffset > 0)
            category.DesiredScrollOffset = nextOffset;
        category.ScrollHost.AutoScrollPosition = new Point(0, nextOffset);
        return true;
    }

    private bool TryForwardMouseWheelToExpandedComboBox(ref Message message, NativePoint wheelPoint)
    {
        ComboBox? combo = _expandedSettingsComboBox;
        if (combo is null || combo.IsDisposed || !combo.DroppedDown || !combo.IsHandleCreated)
        {
            if (combo is null || combo.IsDisposed || !combo.DroppedDown)
                _expandedSettingsComboBox = null;
            return false;
        }

        var info = new NativeComboBoxInfo
        {
            Size = (uint)Marshal.SizeOf<NativeComboBoxInfo>()
        };
        if (!GetComboBoxInfo(combo.Handle, ref info)
            || info.ListWindow == IntPtr.Zero
            || !IsWindowVisible(info.ListWindow))
            return false;

        bool pointerOverList = GetWindowRect(info.ListWindow, out NativeRect listRect)
            && wheelPoint.X >= listRect.Left && wheelPoint.X < listRect.Right
            && wheelPoint.Y >= listRect.Top && wheelPoint.Y < listRect.Bottom;
        IntPtr hoveredWindow = WindowFromPoint(wheelPoint);
        bool pointerTargetsList = IsNativeChildOrSelf(hoveredWindow, info.ListWindow);
        if (!pointerOverList || !pointerTargetsList)
            return false;
        SendMessage(info.ListWindow, message.Msg, message.WParam, message.LParam);
        return true;
    }

    private void TrackSettingsWheelControls(Control root)
    {
        if (!_settingsWheelTrackedControls.Add(root))
            return;

        root.ControlAdded += SettingsWheelControlAdded;
        root.MouseDown += SettingsPageControl_MouseDown;
        if (root is ComboBox combo)
        {
            combo.DropDown += (_, _) => _expandedSettingsComboBox = combo;
            combo.DropDownClosed += (_, _) =>
            {
                if (ReferenceEquals(_expandedSettingsComboBox, combo))
                    _expandedSettingsComboBox = null;
            };
            combo.Disposed += (_, _) =>
            {
                if (ReferenceEquals(_expandedSettingsComboBox, combo))
                    _expandedSettingsComboBox = null;
            };
        }

        foreach (Control child in root.Controls)
            TrackSettingsWheelControls(child);
    }

    private static void SettingsPageControl_MouseDown(object? sender, MouseEventArgs e)
    {
        if (sender is not Control clickedControl)
            return;

        SettingsScrollHostPanel? scrollHost = null;
        for (Control? current = clickedControl; current is not null; current = current.Parent)
        {
            if (current is SettingsScrollHostPanel candidate)
            {
                scrollHost = candidate;
                break;
            }

            if (current is DataGridView or ComboBox)
                return;
        }

        if (scrollHost is null)
            return;

        // Focusable controls (including the grid) keep their normal click behavior.
        // Clicking a non-selectable label/panel moves focus to the page so a prior
        // grid selection no longer remains the keyboard/wheel focus target.
        if (ReferenceEquals(clickedControl, scrollHost) || !clickedControl.CanSelect)
            scrollHost.Focus();
    }

    private void SettingsWheelControlAdded(object? sender, ControlEventArgs e)
    {
        if (e.Control is Control addedControl)
            TrackSettingsWheelControls(addedControl);
    }

    private static bool IsNativeChildOrSelf(IntPtr window, IntPtr parentWindow)
    {
        return parentWindow != IntPtr.Zero
            && (window == parentWindow || IsChild(parentWindow, window));
    }

    private static int GetMaximumScrollOffset(ScrollableControl scrollable, int contentHeight)
    {
        int virtualHeight = Math.Max(contentHeight, scrollable.DisplayRectangle.Height);
        return Math.Max(0, virtualHeight - scrollable.ClientSize.Height);
    }

    private static void ConfigureSettingsNavigationSplit(SplitContainer split, int preferredDistance)
    {
        int availableWidth = split.ClientSize.Width - split.SplitterWidth;
        if (availableWidth < 40) return;

        int panel1Minimum = Math.Min(160, Math.Max(25, availableWidth / 3));
        int panel2Minimum = Math.Min(520, availableWidth - panel1Minimum);
        int maximumDistance = Math.Max(panel1Minimum, availableWidth - panel2Minimum);
        split.SplitterDistance = Math.Clamp(preferredDistance, panel1Minimum, maximumDistance);
        split.Panel1MinSize = panel1Minimum;
        split.Panel2MinSize = panel2Minimum;
    }

    private static readonly SettingsNavigationCategory[] SettingsNavigationCategories =
    [
        new("display", "settings.navigation.category.display", "表示"),
        new("operations", "settings.navigation.category.operations", "操作"),
        new("viewer", "settings.navigation.category.viewer", "ビューア"),
        new("media", "settings.navigation.category.media", "メディア再生"),
        new("external", "settings.navigation.category.external", "外部連携"),
        new("general", "settings.navigation.category.general", "全般")
    ];

    private void BuildSettingsCategoryPages()
    {
        if (_hostedVideoSettingsSupplement?.Parent is Control parent)
        {
            parent.Controls.Remove(_hostedVideoSettingsSupplement);
        }

        foreach (SettingsNavigationCategory category in SettingsNavigationCategories)
        {
            var categoryPage = new SettingsCategoryContext(category.Id);
            categoryPage.Root.Controls.Add(categoryPage.ScrollHost);
            categoryPage.ScrollHost.Controls.Add(categoryPage.Stack);
            categoryPage.ScrollHost.SizeChanged += (_, _) =>
            {
                if (ReferenceEquals(_selectedSettingsCategory, categoryPage))
                    ConfigureSettingsCategoryLayout(categoryPage);
            };
            categoryPage.ScrollHost.Scroll += (_, _) =>
            {
                if (!categoryPage.IsLayingOut)
                {
                    int maximumOffset = GetMaximumScrollOffset(categoryPage.ScrollHost, categoryPage.Stack.Height);
                    if (maximumOffset > 0)
                        categoryPage.DesiredScrollOffset = Math.Max(0, -categoryPage.ScrollHost.AutoScrollPosition.Y);
                }
            };

            foreach (SettingsPageContext section in _settingsPageOrder.Where(page => page.CategoryId == category.Id))
            {
                section.Content.PerformLayout();
                CaptureSettingsInitialBounds(section.Content);
                section.InitialContentExtent = GetSettingsContentExtent(section.Content);
                section.Content.AutoScroll = false;
                section.Content.AutoScrollMinSize = Size.Empty;
                section.Root.Dock = DockStyle.None;
                section.Root.Visible = true;
                section.Root.Margin = new Padding(0, 0, 0, 10);
                categoryPage.Sections.Add(section);
                categoryPage.Stack.Controls.Add(section.Root);
            }

            _settingsCategoryPages.Add(category.Id, categoryPage);
        }
    }

    private void ConfigureSettingsCategoryLayout(
        SettingsCategoryContext category,
        bool retryForScrollbar = true,
        int? widthOverride = null)
    {
        if (category.IsLayingOut || category.Sections.Count == 0) return;
        int width = Math.Min(widthOverride ?? category.ScrollHost.ClientSize.Width, category.ScrollHost.ClientSize.Width);
        if (width <= 0) return;

        int previousScrollOffset = category.DesiredScrollOffset;

        category.IsLayingOut = true;
        category.ScrollHost.SuspendLayout();
        category.Stack.SuspendLayout();
        try
        {
            int y = 0;
            category.ScrollHost.AutoScrollPosition = Point.Empty;
            category.Stack.Location = Point.Empty;
            category.Stack.Width = width;

            foreach (SettingsPageContext section in category.Sections)
            {
                section.Root.SuspendLayout();
                try
                {
                    section.Root.Width = width;
                    section.Content.AutoScroll = false;
                    section.Content.AutoScrollMinSize = Size.Empty;
                    section.Content.PerformLayout();
                    FitSettingsContentWidth(section.Content);

                    int contentHeight = Math.Max(
                        section.InitialContentExtent,
                        GetSettingsContentExtent(section.Content));
                    int headerHeight = section.Root.Controls
                        .Cast<Control>()
                        .Where(control => control.Dock == DockStyle.Top)
                        .Select(control => control.Height)
                        .DefaultIfEmpty(38)
                        .Max();
                    section.Root.Location = new Point(0, y);
                    section.Root.Height = Math.Max(headerHeight + 34, headerHeight + contentHeight);
                    section.Content.PerformLayout();
                }
                finally
                {
                    section.Root.ResumeLayout(true);
                }
                y += section.Root.Height + section.Root.Margin.Bottom;
            }

            category.Stack.Height = Math.Max(1, y);
            category.ScrollHost.AutoScrollMinSize = new Size(0, category.Stack.Height);
        }
        finally
        {
            category.Stack.ResumeLayout(true);
            category.ScrollHost.ResumeLayout(true);
            category.IsLayingOut = false;
        }

        int maximumScrollOffset = GetMaximumScrollOffset(category.ScrollHost, category.Stack.Height);
        category.ScrollHost.AutoScrollPosition = new Point(0, Math.Clamp(previousScrollOffset, 0, maximumScrollOffset));

        // AutoScroll may reserve the vertical scrollbar only after layout resumes.
        // Reflow once at the resulting client width so sections do not retain a
        // width that forces an unnecessary horizontal scrollbar.
        int settledWidth = category.ScrollHost.ClientSize.Width;
        if (retryForScrollbar && settledWidth > 0 && category.ScrollHost.HorizontalScroll.Visible)
        {
            int scrollSafeWidth = Math.Max(1, settledWidth - SystemInformation.VerticalScrollBarWidth);
            if (scrollSafeWidth < width)
                ConfigureSettingsCategoryLayout(category, retryForScrollbar: false, widthOverride: scrollSafeWidth);
        }
    }

    private void RefreshSettingsCategoryLayoutForContent(Control content)
    {
        if (!_settingsNavigationReady)
            return;

        SettingsPageContext? page = _settingsPageOrder.FirstOrDefault(candidate => ReferenceEquals(candidate.Content, content));
        if (page is null
            || !_settingsCategoryPages.TryGetValue(page.CategoryId, out SettingsCategoryContext? category)
            || !ReferenceEquals(_selectedSettingsCategory, category))
        {
            return;
        }

        ConfigureSettingsCategoryLayout(category);
    }

    private void CaptureSettingsInitialBounds(Control root)
    {
        if (!_settingsInitialBounds.ContainsKey(root)) _settingsInitialBounds[root] = root.Bounds;
        foreach (Control child in root.Controls)
            CaptureSettingsInitialBounds(child);
    }

    private static int GetSettingsContentExtent(Control root)
    {
        root.PerformLayout();
        int extent = root is ScrollableControl scrollable
            ? scrollable.AutoScrollMinSize.Height
            : 0;

        foreach (Control child in root.Controls)
        {
            child.PerformLayout();
            int childHeight = child.Height;
            if (child.Controls.Count > 0)
            {
                int nestedExtent = GetSettingsContentExtent(child);
                if (child.Dock == DockStyle.Top && childHeight < nestedExtent)
                {
                    child.Height = nestedExtent;
                    root.PerformLayout();
                    childHeight = child.Height;
                }
                childHeight = Math.Max(childHeight, nestedExtent);
            }
            extent = Math.Max(extent, child.Top + childHeight);
        }

        return Math.Max(extent, root.Padding.Top + root.Padding.Bottom);
    }

    private void FitSettingsContentWidth(Control parent)
    {
        parent.PerformLayout();
        int availableRight = Math.Max(parent.Padding.Left + 80, parent.ClientSize.Width - parent.Padding.Right - 4);
        foreach (Control child in parent.Controls)
        {
            if (child is TextBox { Name: "FileListFontPreviewSample" or "ViewerFontPreviewSample" })
                continue;

            if (!_settingsInitialBounds.TryGetValue(child, out Rectangle initialBounds))
            {
                initialBounds = child.Bounds;
                _settingsInitialBounds[child] = initialBounds;
            }

            if (child.Dock == DockStyle.Fill || child.Dock == DockStyle.Top)
            {
                FitSettingsContentWidth(child);
                continue;
            }

            if (child is Label { AutoSize: true } label)
            {
                int labelWidth = Math.Max(80, availableRight - label.Left);
                if (label.MaximumSize.Width == 0 || label.MaximumSize.Width > labelWidth)
                    label.MaximumSize = new Size(labelWidth, label.MaximumSize.Height);
            }
            else if (child.Left < availableRight && initialBounds.Right > availableRight
                && child.Anchor.HasFlag(AnchorStyles.Left)
                && !child.Anchor.HasFlag(AnchorStyles.Right))
            {
                child.Width = Math.Max(40, Math.Min(initialBounds.Width, availableRight - initialBounds.Left));
            }
            else if (child.Anchor.HasFlag(AnchorStyles.Left)
                && !child.Anchor.HasFlag(AnchorStyles.Right)
                && child.Width < initialBounds.Width
                && initialBounds.Right <= availableRight)
                child.Width = initialBounds.Width;

            FitSettingsContentWidth(child);
        }
    }

    private void BuildSettingsNavigation(string initialPageId)
    {
        _settingsNavigationTree.BeginUpdate();
        try
        {
            _settingsNavigationTree.Nodes.Clear();
            foreach (SettingsNavigationCategory category in SettingsNavigationCategories)
            {
                string categoryText = UiText.Get(category.TextKey);
                if (string.Equals(categoryText, category.TextKey, StringComparison.Ordinal))
                    categoryText = category.Fallback;
                var categoryNode = new TreeNode(categoryText) { Tag = category.Id };
                foreach (SettingsPageContext page in _settingsPageOrder.Where(page => page.CategoryId == category.Id))
                {
                    categoryNode.Nodes.Add(new TreeNode(page.Title) { Tag = page.PageId });
                }
                if (categoryNode.Nodes.Count > 0)
                {
                    categoryNode.Expand();
                    _settingsNavigationTree.Nodes.Add(categoryNode);
                }
            }

            _settingsNavigationReady = true;
            _settingsNavigationTree.AfterSelect += SettingsNavigationTree_AfterSelect;
            TreeNode? initialNode = FindSettingsPageNode(initialPageId);
            if (initialNode is not null) _settingsNavigationTree.SelectedNode = initialNode;
            else SelectSettingsPage("display.file-list");
        }
        finally
        {
            _settingsNavigationTree.EndUpdate();
        }
    }

    private void SettingsNavigationTree_AfterSelect(object? sender, TreeViewEventArgs e)
    {
        TreeNode? selectedNode = e.Node;
        if (selectedNode is null) return;
        if (selectedNode.Tag is string pageId && _settingsPages.ContainsKey(pageId))
        {
            SelectSettingsPage(pageId);
        }
        else if (selectedNode.Tag is string categoryId && _settingsCategoryPages.ContainsKey(categoryId))
        {
            SelectSettingsCategory(categoryId, anchorPageId: null);
            selectedNode.Expand();
        }
        else if (selectedNode.Nodes.Count > 0)
        {
            selectedNode.Expand();
        }
    }

    private TreeNode? FindSettingsPageNode(string pageId)
        => _settingsNavigationTree.Nodes
            .Cast<TreeNode>()
            .SelectMany(category => category.Nodes.Cast<TreeNode>())
            .FirstOrDefault(node => string.Equals(node.Tag as string, pageId, StringComparison.Ordinal));

    private static string MapInitialTabToPage(InitialTab initialTab)
        => initialTab switch
        {
            InitialTab.Display => "display.file-list",
            InitialTab.Color => "display.colors",
            InitialTab.Operation => "operations.file-operations",
            InitialTab.InputAssignment => "operations.input-assignments",
            InitialTab.External => "external.apps-tools",
            InitialTab.StartupAndLog => "general.startup",
            InitialTab.MediaPlayback => "media.player",
            InitialTab.MediaPlaybackMidi => "media.midi",
            InitialTab.Language => "general.basic",
            _ => "display.file-list"
        };

    private void SelectSettingsPage(string pageId)
    {
        if (!_settingsNavigationReady || !_settingsPages.TryGetValue(pageId, out SettingsPageContext? page)) return;
        _externalStatusEnabled = page.CategoryId == "external";
        if (pageId == "operations.input-assignments") EnsureInputAssignmentPage(page);
        if (pageId.StartsWith("media.", StringComparison.Ordinal)) EnsureMediaPlaybackPage(pageId);

        SelectSettingsCategory(page.CategoryId, page.PageId);
        if (_externalStatusEnabled) RefreshExternalStatus();
    }

    private void SelectSettingsCategory(string categoryId, string? anchorPageId)
    {
        if (!_settingsNavigationReady || !_settingsCategoryPages.TryGetValue(categoryId, out SettingsCategoryContext? category)) return;
        if (categoryId == "operations")
            EnsureInputAssignmentPage(_settingsPages["operations.input-assignments"]);
        else if (categoryId == "media")
            EnsureMediaPlaybackPage("media.player");

        if (!category.WheelControlsTracked)
        {
            TrackSettingsWheelControls(category.Root);
            category.WheelControlsTracked = true;
        }

        bool isSameCategory = ReferenceEquals(_selectedSettingsCategory, category);
        if (!isSameCategory)
        {
            _settingsPageHost.SuspendLayout();
            try
            {
                _settingsPageHost.Controls.Clear();
                category.Root.Dock = DockStyle.Fill;
                _settingsPageHost.Controls.Add(category.Root);
                _selectedSettingsCategory = category;
            }
            finally
            {
                _settingsPageHost.ResumeLayout(true);
            }
        }

        if (!isSameCategory)
            ConfigureSettingsCategoryLayout(category);
        if (anchorPageId is null)
        {
            category.DesiredScrollOffset = 0;
            category.ScrollHost.AutoScrollPosition = Point.Empty;
            return;
        }

        SettingsPageContext? anchor = category.Sections.FirstOrDefault(section => section.PageId == anchorPageId);
        if (anchor is null) return;
        category.ScrollHost.PerformLayout();
        category.Stack.PerformLayout();
        int maximumScroll = GetMaximumScrollOffset(category.ScrollHost, category.Stack.Height);
        category.DesiredScrollOffset = Math.Max(0, anchor.Root.Top);
        int target = Math.Clamp(category.DesiredScrollOffset, 0, maximumScroll);
        category.ScrollHost.AutoScrollPosition = new Point(0, target);
    }

    private void EnsureInputAssignmentPage(SettingsPageContext page)
    {
        if (ReferenceEquals(_embeddedInputAssignmentView.Parent, page.Content))
        {
            _embeddedInputAssignmentView.EnsureViewsInitialized();
            return;
        }
        _embeddedInputAssignmentView.EnsureViewsInitialized();
        page.Content.Controls.Clear();
        _embeddedInputAssignmentView.Dock = DockStyle.Top;
        _embeddedInputAssignmentView.Height = 390;
        _embeddedInputAssignmentView.Width = Math.Max(320, page.Content.ClientSize.Width - page.Content.Padding.Horizontal);
        page.Content.Controls.Add(_embeddedInputAssignmentView);
        _externalLocalizationRoots.Add(_embeddedInputAssignmentView);
        _embeddedInputAssignmentView.Show();
    }

    private void EnsureMediaPlaybackPage(string pageId)
    {
        if (_mediaPlaybackEditor is null)
        {
            string categoryKey = GetMediaSettingsCategoryKey(pageId);
            _mediaPlaybackEditor = _mediaPlaybackEditorFactory?.Invoke(_settings.MidPlayerPlayback?.Clone(), categoryKey);
            if (_mediaPlaybackEditor is null)
            {
                SettingsPageContext unavailablePage = _settingsPages[pageId];
                unavailablePage.Content.Controls.Clear();
                unavailablePage.Content.Controls.Add(new Label
                {
                    Text = LocalizeSettingsText("メディア再生設定を開けません。"),
                    Dock = DockStyle.Fill,
                    TextAlign = ContentAlignment.MiddleCenter
                });
                return;
            }
            if (_hostedVideoSettingsSupplement is not null)
            {
                LocalizeOwnSettingsControls(_hostedVideoSettingsSupplement);
                _mediaPlaybackEditor.AttachHostedVideoSettings(_hostedVideoSettingsSupplement);
            }
        }

        if (_mediaPlaybackSectionsInitialized) return;

        var mediaSections = _mediaPlaybackEditor.GetEmbeddedSettingsSections();
        foreach ((string categoryKey, Control content) in mediaSections)
        {
            string targetPageId = GetMediaPageId(categoryKey);
            SettingsPageContext targetPage = _settingsPages[targetPageId];
            targetPage.Content.Controls.Clear();
            content.Dock = DockStyle.Top;
            content.AutoSize = false;
            if (content is ScrollableControl scrollableContent)
            {
                scrollableContent.AutoScroll = false;
                scrollableContent.AutoScrollMinSize = Size.Empty;
            }
            content.Width = Math.Max(320, targetPage.Content.ClientSize.Width - targetPage.Content.Padding.Horizontal);
            targetPage.Content.Controls.Add(content);
            _externalLocalizationRoots.Add(content);
        }

        if (!_mediaPlaybackEditor.CanWrite)
        {
            var readError = new Label
            {
                Text = FormatSettingsText("media.readError", _mediaPlaybackEditor.ReadError),
                AutoSize = true,
                ForeColor = Color.DarkRed,
                Padding = new Padding(8)
            };
            _settingsPages["media.player"].Content.Controls.Add(readError);
            _externalLocalizationRoots.Add(readError);
        }

        _mediaPlaybackSectionsInitialized = true;
    }

    private static string GetMediaPageId(string categoryKey) => categoryKey switch
    {
        "video" => "media.video",
        "input" => "media.keyboard-mouse",
        "audio" => "media.audio",
        "MIDI" => "media.midi",
        "Playlist" => "media.playlist",
        _ => "media.player"
    };

    private static string GetMediaSettingsCategoryKey(string pageId)
        => pageId switch
        {
            "media.video" => "video",
            "media.keyboard-mouse" => "input",
            "media.audio" => "audio",
            "media.midi" => "MIDI",
            "media.playlist" => "Playlist",
            _ => "player"
        };

    private static void LocalizeSettingsControls(Control root, ISet<Control>? excludedRoots = null)
    {
        if (excludedRoots?.Contains(root) == true)
        {
            return;
        }

        if (root is Form or TabPage or GroupBox or Label or Button or CheckBox or RadioButton or LinkLabel)
        {
            root.Text = LocalizeSettingsText(root.Text);
        }

        if (root is DataGridView grid)
        {
            foreach (DataGridViewColumn column in grid.Columns)
            {
                column.HeaderText = LocalizeSettingsText(column.HeaderText);
                column.ToolTipText = LocalizeSettingsText(column.ToolTipText);
            }
        }

        foreach (Control child in root.Controls)
        {
            LocalizeSettingsControls(child, excludedRoots);
        }
    }

    private void ExportSettings()
    {
        using var dialog = new SaveFileDialog
        {
            Title = LocalizeSettingsText("設定をエクスポート"),
            Filter = LocalizeSettingsText("MidFD設定 (*.json)|*.json|JSONファイル (*.json)|*.json"),
            FileName = "midfd-settings.json",
            AddExtension = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        DispatchSettingsTransfer(
            CommandIds.AppSettingsExport,
            new SettingsTransferCommandContext(SettingsTransferAction.Export, dialog.FileName, _settings));
    }

    private void ImportSettings()
    {
        using var dialog = new OpenFileDialog
        {
            Title = LocalizeSettingsText("設定をインポート"),
            Filter = LocalizeSettingsText("MidFD設定 (*.json)|*.json|JSONファイル (*.json)|*.json"),
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        DispatchSettingsTransfer(
            CommandIds.AppSettingsImport,
            new SettingsTransferCommandContext(SettingsTransferAction.ReadImport, dialog.FileName));
    }

    internal void HandleSettingsTransferResult(
        SettingsTransferCommandContext command,
        SettingsSqliteStore.SettingsTransferResult result)
    {
        switch (command.Action)
        {
            case SettingsTransferAction.Export:
                if (!result.Succeeded)
                {
                    MessageBox.Show(this, LocalizeSettingsText(result.UserMessage), LocalizeSettingsText("設定エクスポート"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                return;
            case SettingsTransferAction.ReadImport:
                if (!result.Succeeded || result.Settings == null)
                {
                    MessageBox.Show(this, LocalizeSettingsTransferMessage(result), LocalizeSettingsText("設定インポート"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                DialogResult confirmation = MessageBox.Show(
                    this,
                    LocalizeSettingsText("選択した設定を現在の設定へ適用しますか？"),
                    LocalizeSettingsText("設定インポート"),
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (confirmation != DialogResult.Yes || !ConfirmPayloadReplacement()) return;

                DispatchSettingsTransfer(
                    CommandIds.AppSettingsImport,
                    new SettingsTransferCommandContext(SettingsTransferAction.ApplyImport, command.FilePath, result.Settings));
                return;
            case SettingsTransferAction.ApplyImport:
                if (!result.Succeeded)
                {
                    MessageBox.Show(this, LocalizeSettingsText(result.UserMessage), LocalizeSettingsText("設定インポート"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                if (!result.BackupSucceeded)
                {
                    MessageBox.Show(this, LocalizeSettingsText("設定は保存されましたが、バックアップ更新に失敗しました。"), LocalizeSettingsText("設定インポート"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }

                if (result.Settings is { } importedSettings)
                {
                    RecordSuccessfulUiLanguage(importedSettings.UiLanguage);
                }

                ImportedSettingsApplied = true;
                DialogResult = DialogResult.OK;
                Close();
                return;
        }
    }

    internal void HandleSettingsSaveResult(Configuration.SettingsSqliteStore.SettingsSaveResult result)
    {
        _lastSettingsSaveResult = result;
    }

    private void DispatchSettingsTransfer(string commandId, SettingsTransferCommandContext transfer)
    {
        if (_executeCommand == null)
        {
            MessageBox.Show(this, LocalizeSettingsText("設定の入出力Commandを実行できません。"), LocalizeSettingsText("設定"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        bool handled = _executeCommand(commandId, new CommandExecutionContext
        {
            Scope = CommandScope.Global,
            Source = "SettingsForm." + transfer.Action,
            SettingsTransfer = transfer
        });
        if (!handled)
        {
            MessageBox.Show(
                this,
                _isFileOperationBusy()
                    ? LocalizeSettingsText("ファイル操作中のため設定の読込・書出し・適用を実行できません。設定内容は変更されていません。")
                    : LocalizeSettingsText("設定の読込・書出し・適用Commandを実行できませんでした。"),
                LocalizeSettingsText("設定"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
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
            options.Add(new UiLanguageOption(
                requested,
                UiText.Format("settings.language.unavailable", requested)));
        }

        return options;
    }

    private (DataGridView Plugins, DataGridView DecoderSelections, TextBox DisabledStandardExtensions) BuildImageDecoderTab(Panel tab)
    {
        var pluginGroup = new GroupBox
        {
            Text = "Susie 画像Import Plugin (.spi / .sph)",
            Location = new Point(8, 8),
            Size = new Size(1000, 300),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        var plugins = new DataGridView
        {
            Location = new Point(16, 28),
            Size = new Size(960, 205),
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AutoGenerateColumns = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = true,
            EditMode = DataGridViewEditMode.EditOnEnter,
            BackgroundColor = SystemColors.Window
        };
        plugins.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Enabled", HeaderText = "使用", Width = 58 });
        plugins.Columns.Add(new DataGridViewTextBoxColumn { Name = "DisplayName", HeaderText = "Plugin / 名称", Width = 220, ReadOnly = true });
        plugins.Columns.Add(new DataGridViewTextBoxColumn { Name = "Version", HeaderText = "版", Width = 76, ReadOnly = true });
        plugins.Columns.Add(new DataGridViewTextBoxColumn { Name = "Extensions", HeaderText = "対応拡張子", Width = 190, ReadOnly = true });
        plugins.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "状態", Width = 132, ReadOnly = true });
        plugins.Columns.Add(new DataGridViewTextBoxColumn { Name = "Path", HeaderText = "パス", Width = 250, ReadOnly = true });
        foreach (SusiePluginRegistration plugin in _settings.Preview.SusiePlugins.Plugins)
        {
            string path = plugin.PluginPath;
            bool exists;
            try { path = Path.GetFullPath(path); exists = File.Exists(path); }
            catch { exists = false; }
            SusiePluginInspection? inspection = null;
            bool restored = exists && TryRestoreSusiePluginInspection(plugin.InspectionMetadata, out inspection);
            if (restored && inspection != null)
            {
                _susiePluginMetadata[path] = inspection;
                string displayName = string.IsNullOrWhiteSpace(inspection.DisplayName)
                    ? Path.GetFileNameWithoutExtension(path)
                    : inspection.DisplayName;
                int rowIndex = plugins.Rows.Add(plugin.IsEnabled, displayName, ValueOrDash(inspection.VersionInfo),
                    JoinOrDash(inspection.Extensions), string.Empty, path);
                plugins.Rows[rowIndex].Cells["Path"].ToolTipText = path;
                plugins.Rows[rowIndex].Cells["Status"].Tag = "inspected";
                RefreshSusiePluginRow(plugins.Rows[rowIndex]);
            }
            else
            {
                int rowIndex = plugins.Rows.Add(plugin.IsEnabled, Path.GetFileNameWithoutExtension(path), "-", "-", string.Empty, path);
                plugins.Rows[rowIndex].Cells["Path"].ToolTipText = path;
                plugins.Rows[rowIndex].Cells["Status"].Tag = exists ? "not-inspected" : "missing";
                RefreshSusiePluginRow(plugins.Rows[rowIndex]);
            }
        }

        var selectionGroup = new GroupBox
        {
            Text = "拡張子ごとのdecoder選択",
            Location = new Point(8, 320),
            Size = new Size(1000, 220),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        var decoderSelections = new DataGridView
        {
            Location = new Point(16, 28),
            Size = new Size(960, 140),
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AutoGenerateColumns = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            BackgroundColor = SystemColors.Window
        };
        decoderSelections.Columns.Add(new DataGridViewTextBoxColumn { Name = "Extension", HeaderText = "拡張子", Width = 140, ReadOnly = true });
        decoderSelections.Columns.Add(new DataGridViewComboBoxColumn { Name = "Decoder", HeaderText = "使用decoder", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FlatStyle = FlatStyle.Flat });
        decoderSelections.DataError += (_, e) => e.ThrowException = false;

        var addPlugin = new Button { Text = "追加・検査...", Location = new Point(16, 244), Size = new Size(116, 28) };
        addPlugin.Click += async (_, _) =>
        {
            using var dialog = new OpenFileDialog
            {
                Filter = LocalizeSettingsText("Susie画像Plugin (*.spi;*.sph)|*.spi;*.sph|すべてのファイル (*.*)|*.*"),
                CheckFileExists = true,
                Multiselect = true,
                Title = LocalizeSettingsText("Susie画像Pluginを登録")
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            var failures = new List<string>();
            foreach (string fileName in dialog.FileNames)
            {
                try { await AddSusiePluginAsync(plugins, decoderSelections, fileName); }
                catch (Exception ex) { failures.Add($"{fileName}: {ex.Message}"); }
            }
            if (failures.Count > 0)
                MessageBox.Show(this, string.Join(Environment.NewLine, failures), LocalizeSettingsText("Plugin検査失敗"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        };
        var removePlugin = new Button { Text = "選択を解除", Location = new Point(140, 244), Size = new Size(100, 28) };
        removePlugin.Click += (_, _) =>
        {
            foreach (DataGridViewRow row in plugins.SelectedRows.Cast<DataGridViewRow>().OrderByDescending(row => row.Index).ToArray())
            {
                if (row.Cells["Path"].Value is string path) _susiePluginMetadata.Remove(path);
                plugins.Rows.Remove(row);
            }
            RefreshDecoderSelectionGrid(plugins, decoderSelections);
        };
        var inspectPlugins = new Button { Text = "登録済みを検査", Location = new Point(248, 244), Size = new Size(120, 28) };
        inspectPlugins.Click += async (_, _) => await InspectRegisteredSusiePluginsAsync(plugins, decoderSelections);
        plugins.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (plugins.IsCurrentCellDirty) plugins.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        plugins.CellValueChanged += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex >= 0 && plugins.Columns[e.ColumnIndex].Name == "Enabled")
            {
                RefreshSusiePluginRow(plugins.Rows[e.RowIndex]);
                RefreshDecoderSelectionGrid(plugins, decoderSelections);
            }
        };
        decoderSelections.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (decoderSelections.IsCurrentCellDirty)
                decoderSelections.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        decoderSelections.CellValueChanged += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0 || decoderSelections.Columns[e.ColumnIndex].Name != "Decoder") return;
            string extension = decoderSelections.Rows[e.RowIndex].Cells["Extension"].Value?.ToString() ?? string.Empty;
            string? decoder = decoderSelections.Rows[e.RowIndex].Cells["Decoder"].Value?.ToString();
            if (extension.Length > 1 && !string.IsNullOrWhiteSpace(decoder)
                && !decoder.Equals("standard", StringComparison.OrdinalIgnoreCase))
            {
                _susieDecoderRepairOriginals.Remove(extension);
                decoderSelections.Rows[e.RowIndex].Cells[e.ColumnIndex].ToolTipText = decoder;
            }
        };
        var pluginHint = new Label
        {
            Text = "登録・検査はMidPlayer経由の制限Hostで行います。失敗した既存登録は保持し、標準decoderを選べます。",
            Location = new Point(380, 248),
            Size = new Size(596, 22),
            AutoEllipsis = true
        };
        var pluginSummary = new Label
        {
            Name = "SusiePluginSummary",
            Location = new Point(16, 276),
            Size = new Size(960, 20),
            ForeColor = SystemColors.ControlText,
            TextAlign = ContentAlignment.MiddleLeft
        };
        pluginGroup.Controls.AddRange(new Control[] { plugins, addPlugin, removePlugin, inspectPlugins, pluginHint, pluginSummary });
        tab.Controls.Add(pluginGroup);

        var selectionHint = new Label
        {
            Text = "検査済Pluginが対応する拡張子を候補表示します。複数候補はここで選び、標準decoderも明示選択できます。",
            Location = new Point(16, 174),
            Size = new Size(960, 34)
        };
        selectionGroup.Controls.AddRange(new Control[] { decoderSelections, selectionHint });
        tab.Controls.Add(selectionGroup);

        var standardGroup = new GroupBox
        {
            Text = "標準decoderを無効にする拡張子",
            Location = new Point(8, 548),
            Size = new Size(1000, 150),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        var disabledStandard = new TextBox
        {
            Location = new Point(16, 28),
            Size = new Size(960, 70),
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            Text = string.Join(Environment.NewLine, _settings.Preview.SusiePlugins.DisabledStandardExtensions
                .OrderBy(extension => extension, StringComparer.OrdinalIgnoreCase))
        };
        var standardHint = new Label
        {
            Text = "1行に拡張子を指定します。登録Pluginと標準decoderのどちらも利用できない場合、画像読込は失敗します。",
            Location = new Point(16, 104),
            Size = new Size(960, 22)
        };
        standardGroup.Controls.AddRange(new Control[] { disabledStandard, standardHint });
        tab.Controls.Add(standardGroup);

        RefreshDecoderSelectionGrid(plugins, decoderSelections);
        return (plugins, decoderSelections, disabledStandard);
    }

    private async Task AddSusiePluginAsync(DataGridView plugins, DataGridView decoderSelections, string pluginPath)
    {
        string fullPath = Path.GetFullPath(pluginPath);
        string extension = Path.GetExtension(fullPath);
        if (!extension.Equals(".spi", StringComparison.OrdinalIgnoreCase)
            && !extension.Equals(".sph", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(LocalizeSettingsText("登録できる拡張子は .spi または .sph です。"));
        if (plugins.Rows.Cast<DataGridViewRow>().Any(row =>
                string.Equals(row.Cells["Path"].Value?.ToString(), fullPath, StringComparison.OrdinalIgnoreCase)))
            return;

        SusiePluginInspection inspection = await InspectSusiePluginAsync(fullPath);
        _susiePluginMetadata[fullPath] = inspection;
        string displayName = string.IsNullOrWhiteSpace(inspection.DisplayName)
            ? Path.GetFileNameWithoutExtension(fullPath)
            : inspection.DisplayName;
        int rowIndex = plugins.Rows.Add(true, displayName, ValueOrDash(inspection.VersionInfo),
            JoinOrDash(inspection.Extensions), string.Empty, fullPath);
        plugins.Rows[rowIndex].Cells["Path"].ToolTipText = fullPath;
        plugins.Rows[rowIndex].Cells["Status"].Tag = "inspected";
        RefreshSusiePluginRow(plugins.Rows[rowIndex]);
        RefreshDecoderSelectionGrid(plugins, decoderSelections);
    }

    private async Task InspectRegisteredSusiePluginsAsync(DataGridView plugins, DataGridView decoderSelections)
    {
        var failures = new List<string>();
        foreach (DataGridViewRow row in plugins.Rows)
        {
            string path = row.Cells["Path"].Value?.ToString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(path)) continue;
            try
            {
                SusiePluginInspection inspection = await InspectSusiePluginAsync(path);
                _susiePluginMetadata[Path.GetFullPath(path)] = inspection;
                row.Cells["DisplayName"].Value = string.IsNullOrWhiteSpace(inspection.DisplayName)
                    ? Path.GetFileNameWithoutExtension(path)
                    : inspection.DisplayName;
                row.Cells["Version"].Value = ValueOrDash(inspection.VersionInfo);
                row.Cells["Extensions"].Value = JoinOrDash(inspection.Extensions);
                row.Cells["Status"].Tag = "inspected";
                RefreshSusiePluginRow(row);
            }
            catch (Exception ex)
            {
                row.Cells["Status"].Tag = File.Exists(path) ? "failed" : "missing";
                RefreshSusiePluginRow(row);
                failures.Add($"{path}: {ex.Message}");
            }
        }
        RefreshDecoderSelectionGrid(plugins, decoderSelections);
        if (failures.Count > 0)
            MessageBox.Show(this, string.Join(Environment.NewLine, failures), LocalizeSettingsText("Plugin検査結果"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private async Task<SusiePluginInspection> InspectSusiePluginAsync(string pluginPath)
    {
        SusiePluginInspectionResult result = await SusiePluginInspectionApi.InspectAsync(
            Path.GetFullPath(pluginPath),
            CancellationToken.None);
        var inspection = new SusiePluginInspection
        {
            Success = true,
            DisplayName = result.DisplayName,
            VersionInfo = result.VersionInfo,
            Extensions = result.Extensions,
            FormatNames = result.FormatNames
        };
        if (inspection.Extensions.Length == 0 || inspection.Extensions.Any(value => SusiePluginSettings.NormalizeExtension(value).Length < 2))
            throw new InvalidDataException(LocalizeSettingsText("Pluginの対応拡張子が空または不正です。"));
        return inspection;
    }

    private static bool TryRestoreSusiePluginInspection(
        SusiePluginInspectionMetadata? metadata,
        out SusiePluginInspection? inspection)
    {
        inspection = null;
        if (metadata == null) return false;

        string[] extensions = (metadata.Extensions ?? Array.Empty<string>())
            .Select(SusiePluginSettings.NormalizeExtension)
            .Where(extension => extension.Length > 1)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (extensions.Length == 0) return false;

        inspection = new SusiePluginInspection
        {
            Success = true,
            DisplayName = metadata.DisplayName ?? string.Empty,
            VersionInfo = metadata.VersionInfo ?? string.Empty,
            Extensions = extensions,
            FormatNames = (metadata.FormatNames ?? Array.Empty<string>()).ToArray()
        };
        return true;
    }

    private static string? SafeGetFullPath(string path)
    {
        try { return Path.GetFullPath(path); }
        catch { return null; }
    }

    private void RefreshDecoderSelectionGrid(DataGridView plugins, DataGridView decoderSelections)
    {
        foreach (DataGridViewRow pluginRow in plugins.Rows)
        {
            RefreshSusiePluginRow(pluginRow);
        }
        RefreshSusiePluginSummary(plugins);
        var selections = new Dictionary<string, string>(_settings.Preview.SusiePlugins.DecoderByExtension, StringComparer.OrdinalIgnoreCase);
        foreach (DataGridViewRow row in decoderSelections.Rows)
        {
            string extension = row.Cells["Extension"].Value?.ToString() ?? string.Empty;
            string? decoder = row.Cells["Decoder"].Value?.ToString();
            if (extension.Length > 1 && !string.IsNullOrWhiteSpace(decoder)) selections[extension] = decoder;
        }

        var registered = plugins.Rows.Cast<DataGridViewRow>()
            .Select(row => new SusiePluginChoice(
                row.Cells["Path"].Value?.ToString() ?? string.Empty,
                Convert.ToBoolean(row.Cells["Enabled"].Value ?? false)))
            .Where(plugin => plugin.Path.Length > 0)
            .ToArray();
        var registeredPaths = registered
            .Select(plugin => (plugin.Path, FullPath: SafeGetFullPath(plugin.Path)))
            .Where(item => item.FullPath != null)
            .GroupBy(item => item.FullPath!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last().Path, StringComparer.OrdinalIgnoreCase);
        var confirmedExtensionsByPath = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (SusiePluginChoice plugin in registered)
        {
            string? fullPath = SafeGetFullPath(plugin.Path);
            if (fullPath == null || !_susiePluginMetadata.TryGetValue(fullPath, out SusiePluginInspection? metadata)) continue;
            confirmedExtensionsByPath[fullPath] = metadata.Extensions
                .Select(SusiePluginSettings.NormalizeExtension)
                .Where(extension => extension.Length > 1)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        string[] extensions = confirmedExtensionsByPath.Values.SelectMany(supported => supported)
            .Where(extension => extension.Length > 1)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(extension => extension, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var visibleExtensions = extensions.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string staleExtension in _susieDecoderRepairOriginals.Keys
                     .Where(extension => !visibleExtensions.Contains(extension))
                     .ToArray())
            _susieDecoderRepairOriginals.Remove(staleExtension);

        decoderSelections.Rows.Clear();
        foreach (string extension in extensions)
        {
            SusiePluginChoice[] candidates = registered
                .Where(plugin => plugin.Enabled
                    && File.Exists(plugin.Path)
                    && SafeGetFullPath(plugin.Path) is string fullPath
                    && confirmedExtensionsByPath.TryGetValue(fullPath, out HashSet<string>? supportedExtensions)
                    && supportedExtensions.Contains(extension))
                .ToArray();
            string? selected = selections.GetValueOrDefault(extension);
            if (!string.IsNullOrWhiteSpace(selected)
                && !selected.Equals("standard", StringComparison.OrdinalIgnoreCase))
            {
                string? selectedPath = SafeGetFullPath(selected);
                if (selectedPath == null || !registeredPaths.TryGetValue(selectedPath, out string? registeredPath))
                {
                    _susieDecoderRepairOriginals[extension] = selected;
                    selected = "standard";
                }
                else
                {
                    selected = registeredPath;
                    _susieDecoderRepairOriginals.Remove(extension);
                }
            }

            var options = new List<DecoderChoice> { new("standard", LocalizeSettingsText("標準decoder")) };
            var candidateLabels = candidates
                .Select(plugin => (Plugin: plugin, Name: _susiePluginMetadata[plugin.Path].DisplayName.Trim()))
                .Select(item => (item.Plugin, Name: item.Name.Length == 0 ? Path.GetFileNameWithoutExtension(item.Plugin.Path) : item.Name))
                .ToArray();
            var duplicateNames = candidateLabels
                .GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach ((SusiePluginChoice plugin, string name) in candidateLabels)
            {
                string label = duplicateNames.Contains(name)
                    ? $"{name} ({Path.GetFileName(plugin.Path)})"
                    : name;
                options.Add(new(plugin.Path, label));
            }

            if (string.IsNullOrWhiteSpace(selected))
                selected = candidates.Length switch { 0 => "standard", 1 => candidates[0].Path, _ => null };
            if (!string.IsNullOrWhiteSpace(selected) && !options.Any(option => option.Value.Equals(selected, StringComparison.OrdinalIgnoreCase)))
            {
                string label = registered.Any(plugin => plugin.Path.Equals(selected, StringComparison.OrdinalIgnoreCase))
                    ? FormatSettingsText("plugins.decoderUnavailable", Path.GetFileName(selected))
                    : FormatSettingsText("plugins.decoderUnregistered", Path.GetFileName(selected));
                options.Add(new(selected, label));
            }

            int rowIndex = decoderSelections.Rows.Add(extension);
            var comboCell = new DataGridViewComboBoxCell
            {
                DataSource = options,
                DisplayMember = nameof(DecoderChoice.Label),
                ValueMember = nameof(DecoderChoice.Value),
                FlatStyle = FlatStyle.Flat
            };
            decoderSelections.Rows[rowIndex].Cells["Decoder"] = comboCell;
            comboCell.Value = selected;
            comboCell.ToolTipText = _susieDecoderRepairOriginals.TryGetValue(extension, out string? orphanedPath)
                ? FormatSettingsText("plugins.decoderRepairTooltip", orphanedPath)
                : string.Equals(selected, "standard", StringComparison.OrdinalIgnoreCase)
                    ? LocalizeSettingsText("標準decoder")
                    : selected ?? string.Empty;
        }
    }

    private static void RefreshSusiePluginRow(DataGridViewRow row)
    {
        if (row.IsNewRow) return;
        bool enabled = Convert.ToBoolean(row.Cells["Enabled"].Value ?? false);
        string inspectionStatus = row.Cells["Status"].Tag?.ToString() ?? "not-inspected";
        string localizedStatus = UiText.Get($"settings.plugins.status.{inspectionStatus}");
        row.Cells["Status"].Value = string.Equals(inspectionStatus, "missing", StringComparison.Ordinal)
            ? localizedStatus
            : FormatSettingsText("plugins.enabledStatus", LocalizeSettingsText(enabled ? "有効" : "無効"), localizedStatus);
        foreach (DataGridViewCell cell in row.Cells)
        {
            bool enabledCell = cell.OwningColumn?.Name == "Enabled";
            cell.Style.BackColor = enabled || enabledCell ? SystemColors.Window : SystemColors.Control;
            cell.Style.ForeColor = enabled || enabledCell ? SystemColors.ControlText : SystemColors.GrayText;
        }
    }

    private static string ValueOrDash(string? value)
        => string.IsNullOrWhiteSpace(value) ? "-" : value.Trim();

    private static string JoinOrDash(IEnumerable<string> values)
    {
        string joined = string.Join("; ", values.Where(value => !string.IsNullOrWhiteSpace(value)));
        return joined.Length == 0 ? "-" : joined;
    }

    private static void RefreshSusiePluginSummary(DataGridView plugins)
    {
        Label? summary = plugins.Parent?.Controls.Find("SusiePluginSummary", searchAllChildren: false).OfType<Label>().FirstOrDefault();
        if (summary == null) return;
        int registered = plugins.Rows.Cast<DataGridViewRow>().Count(row => !row.IsNewRow);
        int enabled = plugins.Rows.Cast<DataGridViewRow>().Count(row => !row.IsNewRow && Convert.ToBoolean(row.Cells["Enabled"].Value ?? false));
        int inspected = plugins.Rows.Cast<DataGridViewRow>().Count(row => !row.IsNewRow && string.Equals(row.Cells["Status"].Tag?.ToString(), "inspected", StringComparison.Ordinal));
        summary.Text = FormatSettingsText("plugins.summary", registered, enabled, inspected);
    }

    private sealed record DecoderChoice(string Value, string Label);
    private sealed record SusiePluginChoice(string Path, bool Enabled);
    private sealed record RetentionPresetOption(string Value, int? Days, string DisplayName);
    private sealed record IncrementalSearchModeOption(bool EnableShiftSearch, string DisplayName)
    {
        public override string ToString() => DisplayName;
    }

    private sealed record ColorPresetOption(string Key, string DisplayName)
    {
        public override string ToString() => DisplayName;
    }

    private string SelectedColorPresetKey
        => _colorThemeCombo?.SelectedItem is ColorPresetOption option
            ? option.Key
            : FileListColorResolver.GetPresetKeyFromDisplayName(_colorThemeCombo?.Text ?? string.Empty);

    private static string GetColorPresetDisplayName(string presetKey)
    {
        string canonical = FileListColorResolver.CanonicalizePresetKey(presetKey);
        if (FileListColorResolver.TryGetUserPresetName(canonical, out string? userPresetName))
        {
            return LocalizeSettingsText("ユーザー: ") + userPresetName;
        }

        return canonical switch
        {
            FileListColorResolver.AutoColorSelectionKey => LocalizeSettingsText(FileListColorResolver.AutoColorSelectionDisplayName),
            "MidFdStandard" => LocalizeSettingsText("MidFD標準"),
            "WinFdCompatible" => LocalizeSettingsText("FD/WinFD互換"),
            _ => FileListColorResolver.GetPresetDisplayName(canonical)
        };
    }

    private sealed class SusiePluginInspection
    {
        public bool Success { get; set; }
        public string DisplayName { get; set; } = string.Empty;
        public string VersionInfo { get; set; } = string.Empty;
        public string[] Extensions { get; set; } = Array.Empty<string>();
        public string[] FormatNames { get; set; } = Array.Empty<string>();
        public string? Error { get; set; }
    }

    private (ComboBox filerFont, NumericUpDown filerSize, NumericUpDown browserTabFontSize, NumericUpDown browserTabWidth, CheckBox showBrowserTabCategoryRow, CheckBox showExtensions, CheckBox showDirectoryMarker, CheckBox showHiddenFiles, CheckBox showItemIcons, CheckBox useUnderlineCursor, CheckBox showFunctionBar, CheckBox showBrowserToolbar, CheckBox showPathAsBreadcrumb, ComboBox fileDisplayMode, ComboBox dateFormat, ComboBox sizeFormat,
             ComboBox viewerFont, NumericUpDown viewerSize, CheckBox viewerWordWrap, ComboBox markdownViewerMode, CheckBox reuseImageViewer, CheckBox closeOnNonImage, CheckBox rememberBounds, CheckBox defaultMediaViewerPlaybackLocked)
        BuildDisplayAndPreviewTab(Panel fileListPage, Panel tabsPage, Panel viewerPage, Panel generalPage, string[] fontOptions, string[] dateFormats, string[] sizeFormats)
    {
        using var fileListLayout = new LayoutBatch(fileListPage);
        using var tabsLayout = new LayoutBatch(tabsPage);
        using var viewerLayout = new LayoutBatch(viewerPage);
        using var generalLayout = new LayoutBatch(generalPage);
        const int rowH = 30;
        const int labelWidth = 176;
        const int inputX = 190;

        int top = 8;
        AddLabel(fileListPage, "一覧表示フォント:", top, 136);
        var filerFont = AddFontComboBox(fileListPage, 148, top, 230, fontOptions, _settings.Fonts.FileListFontFamily);
        var resetFileListFontButton = new Button { Name = "FileListFontDefaultButton", Text = "初期値", Location = new Point(386, top - 1), Size = new Size(78, 26) };
        resetFileListFontButton.Click += (_, _) => SetFontComboSettingValue(filerFont, MidFD.Helpers.FontResolver.SystemDefaultFontFamily);
        fileListPage.Controls.Add(resetFileListFontButton);
        var fileListEffectiveFontLabel = new Label
        {
            Name = "FileListEffectiveFontLabel",
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Location = new Point(478, top + 4),
            Text = string.Empty
        };
        fileListPage.Controls.Add(fileListEffectiveFontLabel);
        int fileListFontRowBottom = Math.Max(filerFont.Bottom, Math.Max(resetFileListFontButton.Bottom, fileListEffectiveFontLabel.Bottom));
        top = fileListFontRowBottom + ScaleFontSampleLogicalSize(8, filerFont.DeviceDpi > 0 ? filerFont.DeviceDpi : 96);
        AddLabel(fileListPage, UiText.Get("settings.font.sizeLabel"), top, 136);
        var filerSize = AddNumericUpDown(fileListPage, 148, top, 64, (decimal)_settings.Fonts.FileListFontSize, min: 0.1m, max: 999m);
        var resetFileListFontSizeButton = new Button { Name = "FileListFontSizeDefaultButton", Text = "初期値", Location = new Point(220, top - 1), Size = new Size(78, 26) };
        resetFileListFontSizeButton.Click += (_, _) => filerSize.Value = 11.0m;
        fileListPage.Controls.Add(resetFileListFontSizeButton);
        int fileListSizeRowBottom = Math.Max(filerSize.Bottom, resetFileListFontSizeButton.Bottom);
        top = fileListSizeRowBottom + ScaleFontSampleLogicalSize(10, filerSize.DeviceDpi > 0 ? filerSize.DeviceDpi : 96);
        _fileListFontSample = CreateFontSampleTextBox(new Point(8, top), new Size(484, 78), UiText.Get("settings.font.sampleText"));
        _fileListFontSample.Name = "FileListFontPreviewSample";
        fileListPage.Controls.Add(_fileListFontSample);
        TextBox fileListFontSample = _fileListFontSample;
        top = fileListFontSample.Bottom + ScaleFontSampleLogicalSize(FontPreviewSampleControlGapLogical, fileListFontSample.DeviceDpi);

        var showHiddenFiles = AddCheckBox(fileListPage, "隠しファイルを表示する", 8, top, _settings.Appearance.ShowHiddenFiles); top += 26;
        var showExtensions = AddCheckBox(fileListPage, "拡張子を表示する", 8, top, _settings.Appearance.ShowExtensions); top += 26;
        var showItemIcons = AddCheckBox(fileListPage, "一覧にアイコンを表示する", 8, top, _settings.Appearance.ShowItemIcons); top += 26;
        var showDirectoryMarker = AddCheckBox(fileListPage, "ディレクトリに <DIR> を表示", 8, top, _settings.Appearance.ShowDirectoryMarker); top += 26;
        var useUnderlineCursor = AddCheckBox(fileListPage, "カーソル行をアンダーライン表示", 8, top, _settings.Appearance.UseUnderlineCursor); top += 34;
        AddLabel(fileListPage, "一覧表示:", top, labelWidth);
        var fileDisplayMode = AddFileDisplayModeCombo(fileListPage, inputX, top, 276, _settings.Appearance.ResolveFileDisplayMode()); top += rowH;
        AddLabel(fileListPage, "日付形式:", top, labelWidth);
        var dateFormat = AddComboBox(
            fileListPage,
            inputX,
            top,
            276,
            dateFormats,
            _settings.Appearance.DateFormat,
            value => string.Equals(value, AppearanceSettings.SystemDefaultDateFormat, StringComparison.Ordinal)
                ? UiText.Get("settings.dateFormat.systemDefault")
                : LocalizeSettingsText(value)); top += rowH;
        AddLabel(fileListPage, "サイズ形式:", top, labelWidth);
        var sizeFormat = AddComboBox(fileListPage, inputX, top, 276, sizeFormats, _settings.Appearance.SizeFormat);

        top = 8;
        AddLabel(tabsPage, "タブ文字サイズ:", top, labelWidth);
        var browserTabFontSize = AddNumericUpDown(tabsPage, inputX, top, 80, (decimal)_settings.BrowserTabs.TabFontSize, min: 0.1m, max: 9999m, decimalPlaces: 1, increment: 0.5m);
        var resetTabFontSizeButton = new Button { Text = "初期値", Location = new Point(inputX + 88, top - 1), Size = new Size(86, 26) };
        resetTabFontSizeButton.Click += (_, _) => _browserTabFontSizeBox.Value = (decimal)BrowserTabSettings.DefaultTabFontSize;
        tabsPage.Controls.Add(resetTabFontSizeButton); top += rowH;
        AddLabel(tabsPage, "タブ幅:", top, labelWidth);
        var browserTabWidth = AddNumericUpDown(tabsPage, inputX, top, 80, _settings.BrowserTabs.TabWidth, min: 0m, max: 99999m, decimalPlaces: 0, increment: 10m);
        var resetTabWidthButton = new Button { Text = "初期値", Location = new Point(inputX + 88, top - 1), Size = new Size(86, 26) };
        resetTabWidthButton.Click += (_, _) => _browserTabWidthBox.Value = BrowserTabSettings.DefaultTabWidth;
        tabsPage.Controls.Add(resetTabWidthButton); top += rowH;
        AddLabel(tabsPage, "タブ表示:", top, labelWidth);
        _browserTabLayoutModeCombo = AddComboBox(tabsPage, inputX, top, 190, new[] { "横型", "縦側" }, _settings.BrowserTabs.LayoutMode == BrowserTabLayoutMode.Vertical ? "縦側" : "横型"); top += rowH;
        AddLabel(tabsPage, "縦navigation幅:", top, labelWidth);
        _browserTabNavigationWidthBox = AddNumericUpDown(tabsPage, inputX, top, 80, _settings.BrowserTabs.NavigationWidth, min: 120m, max: 600m, decimalPlaces: 0, increment: 10m); top += rowH;
        AddLabel(tabsPage, "新しいタブを開く位置:", top, labelWidth);
        _browserTabNewPositionCombo = AddComboBox(tabsPage, inputX, top, 240, new[] { "現在のタブの隣", "タブ列の末尾" }, _settings.BrowserTabs.NewTabPosition == BrowserTabNewPosition.End ? "タブ列の末尾" : "現在のタブの隣"); top += rowH + 8;
        var showBrowserTabCategoryRow = AddCheckBox(tabsPage, "上段のカテゴリタブを表示する", 8, top, _settings.Appearance.ShowBrowserTabCategoryRow); top += 26;
        var showBrowserToolbar = AddCheckBox(tabsPage, "上部の戻る・進む・上へ・更新ボタンを表示する", 8, top, _settings.Appearance.ShowBrowserToolbar); top += 26;
        var showPathAsBreadcrumb = AddCheckBox(tabsPage, "パスをパンくず形式で表示", 8, top, _settings.Appearance.ShowPathAsBreadcrumb); top += 26;
        var showFunctionBar = AddCheckBox(tabsPage, "下部のファンクションバーを表示する", 8, top, _settings.Appearance.ShowFunctionBar);

        top = 8;
        AddLabel(viewerPage, "Viewer フォント:", top, 136);
        var viewerFont = AddFontComboBox(viewerPage, 148, top, 230, fontOptions, _settings.Fonts.ViewerFontFamily);
        var resetViewerFontButton = new Button { Name = "ViewerFontDefaultButton", Text = "初期値", Location = new Point(386, top - 1), Size = new Size(78, 26) };
        resetViewerFontButton.Click += (_, _) => SetFontComboSettingValue(viewerFont, MidFD.Helpers.FontResolver.SystemDefaultFontFamily);
        viewerPage.Controls.Add(resetViewerFontButton);
        var viewerEffectiveFontLabel = new Label
        {
            Name = "ViewerEffectiveFontLabel",
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Location = new Point(478, top + 4),
            Text = string.Empty
        };
        viewerPage.Controls.Add(viewerEffectiveFontLabel);
        int viewerFontRowBottom = Math.Max(viewerFont.Bottom, Math.Max(resetViewerFontButton.Bottom, viewerEffectiveFontLabel.Bottom));
        top = viewerFontRowBottom + ScaleFontSampleLogicalSize(8, viewerFont.DeviceDpi > 0 ? viewerFont.DeviceDpi : 96);
        AddLabel(viewerPage, UiText.Get("settings.font.sizeLabel"), top, 136);
        var viewerSize = AddNumericUpDown(viewerPage, 148, top, 64, (decimal)_settings.Fonts.ViewerFontSize, min: 0.1m, max: 999m, decimalPlaces: 1, increment: 0.5m);
        var resetViewerFontSizeButton = new Button { Name = "ViewerFontSizeDefaultButton", Text = "初期値", Location = new Point(220, top - 1), Size = new Size(78, 26) };
        resetViewerFontSizeButton.Click += (_, _) => viewerSize.Value = 10.0m;
        viewerPage.Controls.Add(resetViewerFontSizeButton);
        int viewerSizeRowBottom = Math.Max(viewerSize.Bottom, resetViewerFontSizeButton.Bottom);
        top = viewerSizeRowBottom + ScaleFontSampleLogicalSize(10, viewerSize.DeviceDpi > 0 ? viewerSize.DeviceDpi : 96);
        _viewerFontSample = CreateFontSampleTextBox(new Point(8, top), new Size(620, 100), UiText.Get("settings.font.sampleText"));
        _viewerFontSample.Name = "ViewerFontPreviewSample";
        TextBox viewerFontSample = _viewerFontSample;
        viewerPage.Controls.Add(viewerFontSample);

        Font? fileListFontSampleOwnedFont = null;
        Font? viewerFontSampleOwnedFont = null;
        Disposed += (_, _) =>
        {
            fileListFontSampleOwnedFont?.Dispose();
            viewerFontSampleOwnedFont?.Dispose();
        };

        var reflowingFontSamples = new HashSet<TextBox>();

        void ReflowFontSample(TextBox sample)
        {
            if (sample.IsDisposed || sample.Parent is not Control parent || !reflowingFontSamples.Add(sample))
                return;

            try
            {
                int dpi = sample.DeviceDpi > 0 ? sample.DeviceDpi : 96;
                int margin = ScaleFontSampleLogicalSize(FontPreviewSampleRightMarginLogical, dpi);
                int nextWidth = Math.Max(80, parent.ClientSize.Width - sample.Left - parent.Padding.Right - margin);
                int nextHeight = CalculateFontPreviewSampleHeight(sample, nextWidth, dpi);
                int previousBottom = sample.Bottom;
                int heightDelta = nextHeight - sample.Height;
                int nextGap = ScaleFontSampleLogicalSize(FontPreviewSampleControlGapLogical, dpi);
                int previousGap = parent.Controls.Cast<Control>()
                    .Where(control => !ReferenceEquals(control, sample) && control.Top >= previousBottom)
                    .Select(control => control.Top - previousBottom)
                    .DefaultIfEmpty(nextGap)
                    .Min();
                int layoutDelta = heightDelta + nextGap - previousGap;
                bool boundsChanged = sample.Width != nextWidth || heightDelta != 0 || layoutDelta != 0;
                if (!boundsChanged)
                {
                    ApplyFontSampleInnerPadding(sample, dpi);
                    return;
                }

                sample.SetBounds(sample.Left, sample.Top, nextWidth, nextHeight);
                ApplyFontSampleInnerPadding(sample, dpi);
                if (layoutDelta != 0)
                {
                    int nextControlTop = previousBottom + previousGap;
                    foreach (Control control in parent.Controls.Cast<Control>().Where(control => !ReferenceEquals(control, sample) && control.Top >= nextControlTop).ToArray())
                        control.Top += layoutDelta;
                }

                parent.PerformLayout();
                if (layoutDelta != 0)
                    RefreshSettingsCategoryLayoutForContent(parent);
            }
            finally
            {
                reflowingFontSamples.Remove(sample);
            }
        }

        void ApplyEffectiveFontLabel(Label label, string requestedFamilyName, string activeFontName)
        {
            if (MidFD.Helpers.FontResolver.IsSystemDefaultFontFamily(requestedFamilyName))
            {
                label.Text = UiText.Format("settings.font.effectiveFont", activeFontName);
                label.Visible = true;
                return;
            }

            string trimmedRequested = requestedFamilyName.Trim();
            string expectedName = _installedFontNames.TryGetValue(trimmedRequested, out string? normalizedName)
                ? normalizedName
                : MidFD.Helpers.FontResolver.IsFontInstalled(trimmedRequested, out string localizedResolved)
                    ? localizedResolved
                    : trimmedRequested;
            if (string.Equals(expectedName, activeFontName, StringComparison.OrdinalIgnoreCase))
            {
                label.Text = string.Empty;
                label.Visible = false;
                return;
            }

            label.Text = UiText.Format("settings.font.fallbackFont", activeFontName);
            label.Visible = true;
        }

        void UpdateFontSample(TextBox sample, Label effectiveFontLabel, ref Font? ownedFont, string familyName, float size, bool viewerSample)
        {
            string effectiveFamilyName = MidFD.Helpers.FontResolver.IsSystemDefaultFontFamily(familyName)
                ? MidFD.Helpers.FontResolver.ResolveMonospaceFontFamily()
                : _installedFontNames.TryGetValue(familyName.Trim(), out string? normalizedName)
                    ? normalizedName
                    : MidFD.Helpers.FontResolver.IsFontInstalled(familyName, out string localizedResolved)
                        ? localizedResolved
                        : MidFD.Helpers.FontResolver.ResolveMonospaceFontFamily();
            if (ownedFont != null && string.Equals(ownedFont.Name, effectiveFamilyName, StringComparison.OrdinalIgnoreCase) && ownedFont.SizeInPoints == size)
            {
                ApplyEffectiveFontLabel(effectiveFontLabel, familyName, ownedFont.Name);
                return;
            }

            Font? nextFont = MidFD.Helpers.FontResolver.IsSystemDefaultFontFamily(familyName)
                ? viewerSample
                    ? MidFD.Helpers.FontResolver.CreateViewerFont(familyName, size)
                    : MidFD.Helpers.FontResolver.CreateFileListFont(familyName, size)
                : CreatePreviewFont(familyName, size) ?? MidFD.Helpers.FontResolver.CreateMonospaceFont(size);
            if (nextFont == null)
            {
                ownedFont?.Dispose();
                ownedFont = null;
                Font fallbackFont = sample.Parent?.Font ?? SystemFonts.DefaultFont;
                sample.Font = fallbackFont;
                ApplyEffectiveFontLabel(effectiveFontLabel, familyName, fallbackFont.Name);
                ReflowFontSample(sample);
                return;
            }

            ownedFont?.Dispose();
            ownedFont = nextFont;
            sample.Font = nextFont;
            ApplyEffectiveFontLabel(effectiveFontLabel, familyName, nextFont.Name);
            ReflowFontSample(sample);
        }

        void UpdateFileListFontSample() => UpdateFontSample(fileListFontSample, fileListEffectiveFontLabel, ref fileListFontSampleOwnedFont, GetFontComboSettingValue(filerFont), (float)filerSize.Value, viewerSample: false);
        void UpdateViewerFontSample() => UpdateFontSample(viewerFontSample, viewerEffectiveFontLabel, ref viewerFontSampleOwnedFont, GetFontComboSettingValue(viewerFont), (float)viewerSize.Value, viewerSample: true);

        filerFont.SelectedIndexChanged += (_, _) =>
        {
            if (!_suppressFontPreviewEvents) UpdateFileListFontSample();
        };
        filerFont.TextChanged += (_, _) =>
        {
            if (!_suppressFontPreviewEvents) UpdateFileListFontSample();
        };
        filerSize.ValueChanged += (_, _) => UpdateFileListFontSample();
        viewerFont.SelectedIndexChanged += (_, _) =>
        {
            if (!_suppressFontPreviewEvents) UpdateViewerFontSample();
        };
        viewerFont.TextChanged += (_, _) =>
        {
            if (!_suppressFontPreviewEvents) UpdateViewerFontSample();
        };
        viewerSize.ValueChanged += (_, _) => UpdateViewerFontSample();
        fileListFontSample.TextChanged += (_, _) => ReflowFontSample(fileListFontSample);
        viewerFontSample.TextChanged += (_, _) => ReflowFontSample(viewerFontSample);
        fileListPage.SizeChanged += (_, _) => ReflowFontSample(fileListFontSample);
        viewerPage.SizeChanged += (_, _) => ReflowFontSample(viewerFontSample);
        fileListFontSample.DpiChangedAfterParent += (_, _) => ReflowFontSample(fileListFontSample);
        viewerFontSample.DpiChangedAfterParent += (_, _) => ReflowFontSample(viewerFontSample);
        UpdateFileListFontSample();
        UpdateViewerFontSample();
        ReflowFontSample(fileListFontSample);
        ReflowFontSample(viewerFontSample);

        top = viewerFontSample.Bottom + ScaleFontSampleLogicalSize(FontPreviewSampleControlGapLogical, viewerFontSample.DeviceDpi);
        var viewerWordWrap = AddCheckBox(viewerPage, "折り返しを既定で ON にする", 8, top, _settings.Preview.ViewerWordWrap);
        top += rowH;
        AddLabel(viewerPage, "Markdown表示:", top, 136);
        var markdownViewerMode = AddComboBox(viewerPage, 148, top, 190, new[] { "Rendered", "Raw" },
            _settings.Preview.MarkdownViewerMode == MarkdownViewerMode.Raw ? "Raw" : "Rendered");
        top += rowH;
        var reuseImageViewer = AddCheckBox(viewerPage, "画像ビューアを再利用する", 8, top, _settings.Preview.ReuseImageViewer);
        top += rowH;
        var closeOnNonImage = AddCheckBox(viewerPage, "非画像時にビューアを閉じる", 8, top, _settings.Preview.CloseImageViewerOnNonImageSelection);
        top += rowH;
        var rememberBounds = AddCheckBox(viewerPage, "ビューアのサイズを記憶する", 8, top, _settings.Preview.RememberImageViewerBounds);
        top = rememberBounds.Bottom + 4;
        var defaultMediaViewerPlaybackLocked = AddCheckBox(
            viewerPage,
            "通常のメディアOpenを再生モードで開く",
            8,
            top,
            _settings.Preview.DefaultMediaViewerPresentationMode == MidFD.ViewerIpc.ViewerPresentationMode.PlaybackLocked);
        top += rowH;
        Label defaultModeHint = AddWrappedHintLabel(
            viewerPage,
            24,
            top,
            620,
            "次回の通常Openから適用します。Viewer内の一時的な固定/解除では設定を変更しません。");

        top = 8;
        var uiLanguageLabel = new Label { Name = "UiLanguageLabel", Text = UiText.Get("settings.language.label"), Location = new Point(8, top + 3), Size = new Size(132, 24), TextAlign = ContentAlignment.MiddleLeft };
        generalPage.Controls.Add(uiLanguageLabel);
        _uiLanguageCombo = new ComboBox { Name = "UiLanguageCombo", Location = new Point(148, top), Size = new Size(340, 26), DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = nameof(UiLanguageOption.DisplayName) };
        List<UiLanguageOption> languageOptions = BuildUiLanguageOptions(_settings.UiLanguage);
        _uiLanguageCombo.Items.AddRange(languageOptions.Cast<object>().ToArray());
        string requestedLanguage = string.IsNullOrWhiteSpace(_settings.UiLanguage) ? "auto" : _settings.UiLanguage.Trim();
        _uiLanguageCombo.SelectedIndex = languageOptions.FindIndex(option => string.Equals(option.Language, requestedLanguage, StringComparison.OrdinalIgnoreCase));
        generalPage.Controls.Add(_uiLanguageCombo);
        Label uiLanguageRestartHint = AddWrappedHintLabel(generalPage, 8, 38, 620, UiText.Get("settings.language.restartRequired"));
        _workspaceSnapshotEnabledCheckBox = AddCheckBox(
            generalPage,
            "Workspace Snapshotを有効にする",
            8,
            uiLanguageRestartHint.Bottom + 20,
            new FeatureGateService(
                FeatureProfileService.ResolveProfile(_settings.Profile),
                _settings.WorkspaceSnapshotEnabledOverride).IsEnabled(FeatureId.WorkspaceSnapshot));
        AddHintLabel(generalPage, 300, _workspaceSnapshotEnabledCheckBox.Top + 1, 380, "現在のWorkspace全体を保存", 24);
        var btnOpenFirstSetup = new Button { Text = "基本セットアップを開く...", Location = new Point(8, _workspaceSnapshotEnabledCheckBox.Bottom + 12), Size = new Size(204, 32) };
        btnOpenFirstSetup.Click += (_, _) => OpenFirstLaunchSetupDialog();
        generalPage.Controls.Add(btnOpenFirstSetup);
        AddWrappedHintLabel(generalPage, 8, btnOpenFirstSetup.Bottom + 8, 620, "初回オプション、Fキー配置、メディアEnter動作、外部連携の基本設定を再設定できます。初期化ではありません。");

        return (filerFont, filerSize, browserTabFontSize, browserTabWidth, showBrowserTabCategoryRow, showExtensions, showDirectoryMarker, showHiddenFiles, showItemIcons, useUnderlineCursor, showFunctionBar, showBrowserToolbar, showPathAsBreadcrumb, fileDisplayMode, dateFormat, sizeFormat,
                viewerFont, viewerSize, viewerWordWrap, markdownViewerMode, reuseImageViewer, closeOnNonImage, rememberBounds, defaultMediaViewerPlaybackLocked);
    }

    private (CheckBox confirmDelete, CheckBox confirmPermanentDelete, CheckBox useMidFdManagedTrash, CheckBox managedTrashAutoHandoff, NumericUpDown managedTrashUndoRetentionDays, ComboBox managedTrashRetentionPreset, CheckBox reloadAfterFileOperation, CheckBox selectCreatedItem, CheckBox clipboardPasteTextAsFile,
             CheckBox enableMouseGestures, ComboBox videoSeekStepSeconds, ComboBox videoPlaybackVolume)
        BuildOperationAndInputTab(Panel deleteTrashPage, Panel fileOperationsPage, Panel searchInputPage, Panel videoPage, Panel dragZipPage)
    {
        const int rowH = 30;
        int top = 8;
        var confirmDelete = AddCheckBox(deleteTrashPage, "削除前に確認する", 8, top, _settings.FileOperations.ConfirmDelete); top = confirmDelete.Bottom + 4;
        var confirmPermanentDelete = AddCheckBox(deleteTrashPage, "完全削除前に確認する", 8, top, _settings.FileOperations.ConfirmPermanentDelete); top = confirmPermanentDelete.Bottom + 4;
        Label confirmPermanentDeleteHint = AddWrappedHintLabel(deleteTrashPage, 24, top, 610, "OFFにすると、Shift+Dなどによる完全削除を確認なしで実行します。ゴミ箱へ移動せず、通常の復元はできません。"); top = confirmPermanentDeleteHint.Bottom + 8;
        var useMidFdManagedTrash = AddCheckBox(deleteTrashPage, "削除時に MidFD管理ゴミ箱を使う", 8, top, _settings.FileOperations.UseMidFdManagedTrash); top = useMidFdManagedTrash.Bottom + 4;
        Label managedTrashHint = AddWrappedHintLabel(deleteTrashPage, 24, top, 610, "ON: Ctrl+Z による復元が可能になります。環境に応じ SQLite / JSON を自動選択します。"); top = managedTrashHint.Bottom + 8;
        var managedTrashAutoHandoff = AddCheckBox(deleteTrashPage, "期限切れ退避ファイルを自動整理する", 8, top, _settings.FileOperations.ManagedTrashAutoHandoffEnabled); top = managedTrashAutoHandoff.Bottom + 4;
        AddLabel(deleteTrashPage, "保持期限:", top, 112);
        var managedTrashRetentionPreset = new ComboBox { Location = new Point(130, top), Size = new Size(120, 26), DropDownStyle = ComboBoxStyle.DropDownList };
        var retentionOptions = new[]
        {
            new RetentionPresetOption("days-1", 1, LocalizeSettingsText("1日")),
            new RetentionPresetOption("days-3", 3, LocalizeSettingsText("3日")),
            new RetentionPresetOption("days-7", 7, LocalizeSettingsText("7日")),
            new RetentionPresetOption("days-14", 14, LocalizeSettingsText("14日")),
            new RetentionPresetOption("days-30", 30, LocalizeSettingsText("30日")),
            new RetentionPresetOption("unlimited", 0, LocalizeSettingsText("無期限")),
            new RetentionPresetOption("custom", null, LocalizeSettingsText("カスタム"))
        };
        managedTrashRetentionPreset.DisplayMember = nameof(RetentionPresetOption.DisplayName);
        managedTrashRetentionPreset.Items.AddRange(retentionOptions);
        deleteTrashPage.Controls.Add(managedTrashRetentionPreset);
        var managedTrashUndoRetentionDays = AddNumericUpDown(deleteTrashPage, 262, top, 72, _settings.FileOperations.ManagedTrashUndoRetentionDays, min: 1m, max: 365m, decimalPlaces: 0, increment: 1m);
        managedTrashRetentionPreset.SelectedIndexChanged += (_, _) =>
        {
            if (managedTrashRetentionPreset.SelectedItem is not RetentionPresetOption selectedOption) return;
            if (selectedOption.Days is int days)
            {
                managedTrashUndoRetentionDays.Value = days == 0 ? 1 : days;
                managedTrashUndoRetentionDays.Enabled = false;
            }
            else managedTrashUndoRetentionDays.Enabled = true;
        };
        int currentDays = _settings.FileOperations.ManagedTrashUndoRetentionDays;
        if (currentDays <= 0) managedTrashRetentionPreset.SelectedItem = retentionOptions.Single(option => option.Value == "unlimited");
        else if (currentDays is 1 or 3 or 7 or 14 or 30) managedTrashRetentionPreset.SelectedItem = retentionOptions.Single(option => option.Value == $"days-{currentDays}");
        else
        {
            managedTrashRetentionPreset.SelectedItem = retentionOptions.Single(option => option.Value == "custom");
            managedTrashUndoRetentionDays.Value = Math.Clamp(currentDays, 1, 365);
        }
        top = Math.Max(managedTrashRetentionPreset.Bottom, managedTrashUndoRetentionDays.Bottom) + 4;
        var managedTrashRetentionHint = AddWrappedHintLabel(deleteTrashPage, 24, top, 610, "指定期間を過ぎるとMidFD管理ゴミ箱から完全削除します。無期限では自動削除しません。"); top = managedTrashRetentionHint.Bottom + 8;
        var btnEmptyTrash = new Button { Text = "MidFD管理ゴミ箱を確認...", Location = new Point(24, top), Size = new Size(240, 30) };
        btnEmptyTrash.Click += (_, _) => _ = _executeCommand?.Invoke(CommandIds.AppOpenManagedTrash, new CommandExecutionContext { Scope = CommandScope.Global, Source = "SettingsForm.ManagedTrash" });
        deleteTrashPage.Controls.Add(btnEmptyTrash);

        top = 8;
        _browserTabMultiDirectoryOpenThresholdBox = AddNumericUpDown(fileOperationsPage, 244, top, 88, Math.Max(BrowserTabSettings.MinimumMultiDirectoryOpenConfirmationThreshold, _settings.BrowserTabs.MultiDirectoryOpenConfirmationThreshold), min: BrowserTabSettings.MinimumMultiDirectoryOpenConfirmationThreshold, max: int.MaxValue, decimalPlaces: 0, increment: 1m);
        AddLabel(fileOperationsPage, "一括Open確認:", top, 224);
        AddHintLabel(fileOperationsPage, 344, top - 1, 260, "指定件数以上で確認", 28); top += rowH;
        var reloadAfterFileOperation = AddCheckBox(fileOperationsPage, "操作後に一覧を再読込する", 8, top, _settings.FileOperations.ReloadAfterFileOperation); top = reloadAfterFileOperation.Bottom + 4;
        var selectCreatedItem = AddCheckBox(fileOperationsPage, "新規作成後に自動選択する", 8, top, _settings.FileOperations.SelectCreatedItemAfterCreate); top = selectCreatedItem.Bottom + 4;
        var clipboardPasteTextAsFile = AddCheckBox(fileOperationsPage, "テキストクリップボードをファイルとして貼り付ける", 8, top, _settings.FileOperations.ClipboardPasteTextAsFileEnabled); top = clipboardPasteTextAsFile.Bottom + 4;
        Label clipboardHint = AddWrappedHintLabel(fileOperationsPage, 24, top, 610, "Ctrl+Vで .txt ファイルを作成します。誤作成防止のため通常はOFF推奨です。"); top = clipboardHint.Bottom + 8;
        var newFileExtensionsButton = new Button { Text = "新規作成の拡張子...", Location = new Point(24, top), Size = new Size(220, 30) };
        newFileExtensionsButton.Click += (_, _) => OpenNewFileExtensionsDialog();
        fileOperationsPage.Controls.Add(newFileExtensionsButton); top = newFileExtensionsButton.Bottom + 4;
        AddWrappedHintLabel(fileOperationsPage, 24, top, 610, "右クリックの「新規作成」に表示する拡張子を管理します。ファイル内容のtemplateは設定しません。");

        int videoTop = 8;
        AddLabel(videoPage, "送り/戻し秒数:", videoTop, 160);
        var videoSeekStepSeconds = AddEditableComboBox(videoPage, 174, videoTop, 112, new[] { "5", "10", "15", "30", "60" }, _settings.Preview.VideoSeekStepSeconds.ToString()); videoTop += rowH;
        AddLabel(videoPage, "初期音量(%):", videoTop, 160);
        var videoPlaybackVolume = AddEditableComboBox(videoPage, 174, videoTop, 112, new[] { "0", "30", "50", "70", "100" }, _settings.Preview.VideoPlaybackVolumePercent.ToString()); videoTop += rowH;
        _hostedVideoSettingsSupplement = new Panel { Name = "HostedVideoSettingsSupplement", Size = new Size(660, videoTop + 8), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        _hostedVideoSettingsSupplement.Controls.AddRange(videoPage.Controls.Cast<Control>().ToArray());
        videoPage.Controls.Clear();

        int searchTop = 8;
        var enableMouseGestures = AddCheckBox(searchInputPage, "マウスジェスチャーを使う", 8, searchTop, _settings.Input.EnableMouseGestures);
        var mouseHint = AddWrappedHintLabel(searchInputPage, 24, searchTop + 24, 610, "右ドラッグで戻る/進む等の操作を行います。"); searchTop = mouseHint.Bottom + 10;
        _showFunctionBarTooltipsCheckBox = AddCheckBox(searchInputPage, "Functionバーの詳細説明を表示する", 8, searchTop, _settings.Input.ShowFunctionBarTooltips);
        var tooltipHint = AddWrappedHintLabel(searchInputPage, 24, searchTop + 24, 610, "Functionバーのマウスオーバー時に説明とキーヒントを表示します。"); searchTop = tooltipHint.Bottom + 12;
        searchInputPage.Controls.Add(new Label { Text = UiText.Get("settings.input.searchMode.title"), Location = new Point(8, searchTop + 3), Size = new Size(178, 24), TextAlign = ContentAlignment.MiddleLeft });
        _incrementalSearchModeCombo = new ComboBox { Name = "IncrementalSearchModeCombo", Location = new Point(194, searchTop), Size = new Size(300, 26), DropDownStyle = ComboBoxStyle.DropDownList };
        _incrementalSearchModeCombo.Items.AddRange(new object[] { new IncrementalSearchModeOption(false, UiText.Get("settings.input.searchMode.fd")), new IncrementalSearchModeOption(true, UiText.Get("settings.input.searchMode.takku")) });
        _incrementalSearchModeCombo.SelectedItem = _incrementalSearchModeCombo.Items.Cast<IncrementalSearchModeOption>().Single(option => option.EnableShiftSearch == _settings.Input.EnableShiftIncrementalSearch);
        searchInputPage.Controls.Add(_incrementalSearchModeCombo); searchTop += rowH;
        var shiftIncrementalSearchHint = AddWrappedHintLabel(searchInputPage, 24, searchTop, 610, UiText.Get("settings.input.searchMode.hint")); searchTop = shiftIncrementalSearchHint.Bottom + 12;
        searchTop = AddSettingsSubsectionHeading(searchInputPage, UiText.Get("settings.operation.menuAssist"), 8, searchTop, 620);
        _cascadeMidFdContextMenuCheckBox = AddCheckBox(searchInputPage, "MidFDをサブメニュー化", 8, searchTop, _settings.FileOperations.CascadeMidFdContextMenu);
        AddWrappedHintLabel(searchInputPage, 24, searchTop + 24, 610, "OFFにするとMidFD固有項目をメニュー上部へ展開します。");

        int dragZipTop = 8;
        _enableDragArchiveHandoffCheckBox = AddCheckBox(dragZipPage, "Shift/Ctrl+ドラッグでマーク対象をZIP化して渡す", 8, dragZipTop, _settings.FileOperations.EnableDragArchiveHandoff);
        _enableDragArchiveHandoffCheckBox.CheckedChanged += (_, _) => UpdateDragArchiveManifestCheckboxEnabledState(); dragZipTop = _enableDragArchiveHandoffCheckBox.Bottom + 4;
        Label dragHint = AddWrappedHintLabel(dragZipPage, 24, dragZipTop, 610, "ChatGPT等へ複数ソースをまとめて渡す場合に便利です。通常のドラッグ操作と挙動が変わります。"); dragZipTop = dragHint.Bottom + 8;
        _includeDragZipManifestCheckBox = AddCheckBox(dragZipPage, "ZIP manifestを同梱（両操作共通）", 24, dragZipTop, _settings.FileOperations.IncludeDragZipManifest); dragZipTop = _includeDragZipManifestCheckBox.Bottom + 4;
        AddWrappedHintLabel(dragZipPage, 40, dragZipTop, 594, "対象ファイル一覧を確認しやすくします。ローカルパス情報を含む場合があります。");
        UpdateDragArchiveManifestCheckboxEnabledState();

        return (confirmDelete, confirmPermanentDelete, useMidFdManagedTrash, managedTrashAutoHandoff, managedTrashUndoRetentionDays, managedTrashRetentionPreset, reloadAfterFileOperation, selectCreatedItem, clipboardPasteTextAsFile, enableMouseGestures, videoSeekStepSeconds, videoPlaybackVolume);
    }

    private (CheckBox restoreStartupState, CheckBox restoreTabsOnStartup, CheckBox restoreLastPath, CheckBox restoreDisplayState, CheckBox restoreWindowBounds, CheckBox restoreColumnCount, CheckBox restoreSort)
        BuildLaunchAndRestoreTab(Panel startupPage)
    {
        const int rowH = 32;
        int top = AddSettingsSubsectionHeading(startupPage, "起動時に復元する内容", 8, 8, 680) + 2;
        var restoreStartupState = AddCheckBox(startupPage, "起動時に前回の状態を復元する", 8, top, _settings.Session.RestoreStartupState);
        top = restoreStartupState.Bottom + 4;
        var hint1 = AddWrappedHintLabel(startupPage, 24, top, 660, "下の項目を使って、前回終了時の状態を復元します。\nOFFにすると復元は行いませんが、下のチェック状態は保持します。");
        top = hint1.Bottom + 10;

        var restoreTabsOnStartup = AddCheckBox(startupPage, "前回のカテゴリ・タブ構成を復元する", 24, top, _settings.Session.RestoreTabsOnStartup);
        top += rowH - 4;
        var hint2 = AddWrappedHintLabel(startupPage, 44, top, 640, "カテゴリ、タブ、タブごとの場所、固定状態などを復元します。");
        top = hint2.Bottom + 8;

        var restoreLastPath = AddCheckBox(startupPage, "前回開いていたフォルダを初期表示する", 24, top, _settings.Session.RestoreLastPath);
        top += rowH - 4;
        var hint3 = AddWrappedHintLabel(startupPage, 44, top, 640, "カテゴリ・タブ構成を復元しない場合に、最後に開いていたフォルダを開きます。");
        top = hint3.Bottom + 8;

        var restoreWindowBounds = AddCheckBox(startupPage, "ウィンドウ位置/サイズを復元する", 24, top, _settings.Session.RestoreWindowBounds);
        top += rowH - 4;
        var restoreColumnCount = AddCheckBox(startupPage, "前回の列数を復元する", 24, top, _settings.Session.RestoreColumnCount);
        top += rowH - 4;
        var restoreSort = AddCheckBox(startupPage, "前回のソートを復元する", 24, top, _settings.Session.RestoreSort);

        void UpdateStartupRestoreControlsEnabledStateLocal()
        {
            bool enabled = restoreStartupState.Checked;
            restoreTabsOnStartup.Enabled = enabled;
            restoreLastPath.Enabled = enabled;
            restoreWindowBounds.Enabled = enabled;
            restoreColumnCount.Enabled = enabled;
            restoreSort.Enabled = enabled;
        }

        restoreStartupState.CheckedChanged += (_, _) => UpdateStartupRestoreControlsEnabledStateLocal();
        UpdateStartupRestoreControlsEnabledStateLocal();

        var restoreDisplayState = new CheckBox
        {
            Visible = false,
            Checked = _settings.Session.RestoreDisplayState
        };

        return (restoreStartupState, restoreTabsOnStartup, restoreLastPath, restoreDisplayState, restoreWindowBounds, restoreColumnCount, restoreSort);
    }

    private InputAssignmentDialog BuildInputAssignmentTab()
    {
        var embedded = new InputAssignmentDialog(_settings.Input, _commandRegistry, deferInitialProjection: true)
        {
            TopLevel = false,
            FormBorderStyle = FormBorderStyle.None,
            Dock = DockStyle.Fill
        };

        embedded.ProfileChanged += HandleInputProfileChanged;

        return embedded;
    }

    private void HandleInputProfileChanged(object? sender, EventArgs e)
    {
        if (_embeddedInputAssignmentView == null || _colorThemeCombo == null)
        {
            return;
        }

        _fileListCustomColorsEnabledForSave = GetCurrentAutoProfileColors()?.UseCustomFileListColors == true;
        UpdateColorTabUiFromModel();
        UpdatePreview();
        ForceRefreshColorTabControls();
    }

    private bool IsCurrentAutoColorSelection()
    {
        return FileListColorResolver.IsAutoColorSelection(_settings);
    }

    private string GetCurrentInputProfileValue()
    {
        return _embeddedInputAssignmentView?.SelectedProfileValue ?? _settings.Input.FunctionKeyProfile;
    }

    private AutoProfileColorSettings? GetCurrentAutoProfileColors()
    {
        return IsCurrentAutoColorSelection()
            ? _settings.Appearance.GetAutoProfileColors(GetCurrentInputProfileValue())
            : null;
    }

    private CustomFileListColorSettings? GetCurrentCustomFileListColors()
    {
        AutoProfileColorSettings? autoColors = GetCurrentAutoProfileColors();
        return autoColors?.FileListColors ?? (!IsCurrentAutoColorSelection() ? _settings.Appearance.CustomFileListColors : null);
    }

    private CustomFileListColorSettings GetOrCreateCurrentCustomFileListColors()
    {
        return IsCurrentAutoColorSelection()
            ? _settings.Appearance.GetOrCreateAutoProfileColors(GetCurrentInputProfileValue()).FileListColors
            : _settings.Appearance.CustomFileListColors;
    }

    private void SyncInputAssignmentDraftFromEmbeddedView()
    {
        if (_embeddedInputAssignmentView == null)
        {
            return;
        }

        InputSettings result = _embeddedInputAssignmentView.ResultSettings;
        _settings.Input.EnableShiftIncrementalSearch = GetShiftSearchModeFromControl();
        _settings.Input.BrowserKeyCommandOverrides = result.BrowserKeyCommandOverrides;
        _settings.Input.MouseGestureCommandMap = result.MouseGestureCommandMap;
        _settings.Input.FunctionBarCommandOverridesStandard = new Dictionary<string, string?>(result.FunctionBarCommandOverridesStandard, StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarCommandOverridesFdCompatible = new Dictionary<string, string?>(result.FunctionBarCommandOverridesFdCompatible, StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarCommandOverridesShiftStandard = new Dictionary<string, string?>(result.FunctionBarCommandOverridesShiftStandard, StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarCommandOverridesShiftFdCompatible = new Dictionary<string, string?>(result.FunctionBarCommandOverridesShiftFdCompatible, StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarCommandOverridesCtrlStandard = new Dictionary<string, string?>(result.FunctionBarCommandOverridesCtrlStandard, StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarCommandOverridesCtrlFdCompatible = new Dictionary<string, string?>(result.FunctionBarCommandOverridesCtrlFdCompatible, StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarCommandOverridesAltStandard = new Dictionary<string, string?>(result.FunctionBarCommandOverridesAltStandard, StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarCommandOverridesAltFdCompatible = new Dictionary<string, string?>(result.FunctionBarCommandOverridesAltFdCompatible, StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarLabelOverridesStandard = result.FunctionBarLabelOverridesStandard.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarLabelOverridesFdCompatible = result.FunctionBarLabelOverridesFdCompatible.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarLabelOverridesShiftStandard = result.FunctionBarLabelOverridesShiftStandard.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarLabelOverridesShiftFdCompatible = result.FunctionBarLabelOverridesShiftFdCompatible.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarLabelOverridesCtrlStandard = result.FunctionBarLabelOverridesCtrlStandard.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarLabelOverridesCtrlFdCompatible = result.FunctionBarLabelOverridesCtrlFdCompatible.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarLabelOverridesAltStandard = result.FunctionBarLabelOverridesAltStandard.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarLabelOverridesAltFdCompatible = result.FunctionBarLabelOverridesAltFdCompatible.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);

        _settingsApplication.NormalizeSettingsDraft(_settings);

        _browserKeyCommandOverridesDraft = new Dictionary<string, List<string>>(_settings.Input.BrowserKeyCommandOverrides, StringComparer.OrdinalIgnoreCase);
        _mouseGestureCommandMapDraft = new Dictionary<string, string>(_settings.Input.MouseGestureCommandMap, StringComparer.OrdinalIgnoreCase);
        _functionBarCommandOverridesStandardDraft = new Dictionary<string, string?>(_settings.Input.FunctionBarCommandOverridesStandard, StringComparer.OrdinalIgnoreCase);
        _functionBarCommandOverridesFdCompatibleDraft = new Dictionary<string, string?>(_settings.Input.FunctionBarCommandOverridesFdCompatible, StringComparer.OrdinalIgnoreCase);
        _functionBarCommandOverridesShiftStandardDraft = new Dictionary<string, string?>(_settings.Input.FunctionBarCommandOverridesShiftStandard, StringComparer.OrdinalIgnoreCase);
        _functionBarCommandOverridesShiftFdCompatibleDraft = new Dictionary<string, string?>(_settings.Input.FunctionBarCommandOverridesShiftFdCompatible, StringComparer.OrdinalIgnoreCase);
        _functionBarCommandOverridesCtrlStandardDraft = new Dictionary<string, string?>(_settings.Input.FunctionBarCommandOverridesCtrlStandard, StringComparer.OrdinalIgnoreCase);
        _functionBarCommandOverridesCtrlFdCompatibleDraft = new Dictionary<string, string?>(_settings.Input.FunctionBarCommandOverridesCtrlFdCompatible, StringComparer.OrdinalIgnoreCase);
        _functionBarCommandOverridesAltStandardDraft = new Dictionary<string, string?>(_settings.Input.FunctionBarCommandOverridesAltStandard, StringComparer.OrdinalIgnoreCase);
        _functionBarCommandOverridesAltFdCompatibleDraft = new Dictionary<string, string?>(_settings.Input.FunctionBarCommandOverridesAltFdCompatible, StringComparer.OrdinalIgnoreCase);

        _functionBarLabelOverridesStandardDraft = _settings.Input.FunctionBarLabelOverridesStandard.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _functionBarLabelOverridesFdCompatibleDraft = _settings.Input.FunctionBarLabelOverridesFdCompatible.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _functionBarLabelOverridesShiftStandardDraft = _settings.Input.FunctionBarLabelOverridesShiftStandard.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _functionBarLabelOverridesShiftFdCompatibleDraft = _settings.Input.FunctionBarLabelOverridesShiftFdCompatible.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _functionBarLabelOverridesCtrlStandardDraft = _settings.Input.FunctionBarLabelOverridesCtrlStandard.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _functionBarLabelOverridesCtrlFdCompatibleDraft = _settings.Input.FunctionBarLabelOverridesCtrlFdCompatible.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _functionBarLabelOverridesAltStandardDraft = _settings.Input.FunctionBarLabelOverridesAltStandard.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _functionBarLabelOverridesAltFdCompatibleDraft = _settings.Input.FunctionBarLabelOverridesAltFdCompatible.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
    }

    private (TextBox sevenZip, ComboBox packDialogMode, TextBox diff, TextBox editor, TextBox editorSearchHitArgumentTemplate, Button applyEditorArgumentPresetButton, Label editorArgumentPresetStatus, Label sevenZipStatus, Label diffStatus, Label editorStatus)
        BuildExternalTab(Panel toolsPage, Panel editorPage)
    {
        toolsPage.AutoScroll = true;
        editorPage.AutoScroll = true;
        int labelWidth = 124;
        int baseX = labelWidth + 12;
        int textBoxWidth = 280;
        int browseButtonWidth = 56;
        int browseButtonX = baseX + textBoxWidth + 8;

        var groupArchive = CreateSettingsSectionPanel(toolsPage, UiText.Get("settings.external.archive"), 8, 6, 540, 248);

        int top = 28;
        AddLabel(groupArchive, "7-Zip パス:", top, labelWidth);
        var sevenZip = AddTextBox(groupArchive, baseX, top, textBoxWidth, _settings.SevenZip.ExePath ?? "");
        AddBrowseButton(groupArchive, browseButtonX, top - 1, browseButtonWidth, sevenZip);
        var sevenZipStatus = AddStatusLabel(groupArchive, baseX, top + 26, 360);
        top += 58;

        groupArchive.Controls.Add(new Label
        {
            Text = "通常の「圧縮...」画面:",
            Location = new Point(8, top + 4),
            Size = new Size(208, 20),
            TextAlign = ContentAlignment.MiddleLeft
        });
        var packDialogMode = new ComboBox
        {
            Location = new Point(220, top),
            Width = 260,
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        packDialogMode.Items.AddRange(new object[]
        {
            LocalizeSettingsText("自動（7-Zip標準を優先）"),
            LocalizeSettingsText("7-Zip標準Dialogを使用"),
            LocalizeSettingsText("MidFD簡易Dialogを使用")
        });
        packDialogMode.SelectedIndex = Math.Clamp((int)_settings.SevenZip.PackDialogMode, 0, 2);
        groupArchive.Controls.Add(packDialogMode);
        Label packDialogModeDescription = AddWrappedHintLabel(
            groupArchive,
            220,
            top + 30,
            260,
            GetPackDialogModeDescription(packDialogMode.SelectedIndex));
        packDialogMode.SelectedIndexChanged += (_, _) =>
        {
            packDialogModeDescription.Text = GetPackDialogModeDescription(packDialogMode.SelectedIndex);
        };
        top = AddSettingsSubsectionHeading(groupArchive, UiText.Get("settings.external.diff"), 16, packDialogModeDescription.Bottom + 8, 460);

        AddLabel(groupArchive, "外部 Diff:", top, labelWidth);
        var diff = AddTextBox(groupArchive, baseX, top, textBoxWidth, _settings.ExternalTools.ExternalDiffPath ?? "");
        AddBrowseButton(groupArchive, browseButtonX, top - 1, browseButtonWidth, diff);
        var diffStatus = AddStatusLabel(groupArchive, baseX, top + 26, 360);
        groupArchive.Height = diffStatus.Bottom + 14;

        // --- Left: External tool management ---
        var groupTools = CreateSettingsSectionPanel(toolsPage, "外部ツール管理", 8, groupArchive.Bottom + 12, 540, 120);
        var btnManageTools = new Button
        {
            Text = "外部ツール定義の編集...",
            Location = new Point(16, 28),
            Size = new Size(180, 32)
        };
        btnManageTools.Click += (_, _) =>
        {
            using var dlg = new ExternalToolDefinitionEditorDialog(_executeCommand, _isFileOperationBusy);
            dlg.ShowDialog(this);
        };
        groupTools.Controls.Add(btnManageTools);
        Label toolsHint = AddWrappedHintLabel(groupTools, 16, 66, 460, "コマンドパレット (Ctrl+Shift+P) や Alt+英数字の外部ツール namespace で起動するツールを管理します。Alt+F1〜F12 の Function layer とは別です。");
        groupTools.Height = toolsHint.Bottom + 14;

        var groupEditor = CreateSettingsSectionPanel(editorPage, UiText.Get("settings.external.editor"), 8, 6, 660, 380);
        top = 28;
        AddLabel(groupEditor, "外部エディタ:", top, labelWidth);
        var editor = AddTextBox(groupEditor, baseX, top, textBoxWidth, _settings.ExternalTools.ExternalEditorPath ?? "");
        AddBrowseButton(groupEditor, browseButtonX, top - 1, browseButtonWidth, editor, CommitExternalEditorPathSelectionFromBrowse);
        var editorStatus = AddStatusLabel(groupEditor, baseX, top + 26, 360);
        top = editorStatus.Bottom + 8;
        Label editorHint = AddWrappedHintLabel(groupEditor, 16, top, 460, "BrowserのEは選択ファイル、検索結果のEは選択中のfileまたはGrep hit、Text ViewerのEは表示中sourceを開きます。未設定時はnotepad.exeを使用します。");
        top = editorHint.Bottom + 8;

        AddLabel(groupEditor, "検索結果Editor引数:", top, labelWidth);
        var editorSearchHitArgumentTemplate = AddTextBox(
            groupEditor,
            baseX,
            top,
            textBoxWidth + 64,
            _settings.ExternalTools.ExternalEditorSearchHitArgumentTemplate ?? string.Empty);
        editorSearchHitArgumentTemplate.Name = "externalEditorSearchHitArgumentTemplate";
        editorSearchHitArgumentTemplate.PlaceholderText = "--open \"{file}\" --line {line} --column {column}";
        top += 30;
        var applyEditorArgumentPresetButton = new Button
        {
            Text = "推奨引数を適用",
            Location = new Point(16, top),
            Size = new Size(138, 26)
        };
        applyEditorArgumentPresetButton.Click += (_, _) => ApplyRecommendedEditorArgumentPreset();
        groupEditor.Controls.Add(applyEditorArgumentPresetButton);
        var editorArgumentPresetStatus = new Label
        {
            Location = new Point(162, top + 2),
            Size = new Size(316, 24),
            ForeColor = SystemColors.GrayText,
            TextAlign = ContentAlignment.MiddleLeft
        };
        groupEditor.Controls.Add(editorArgumentPresetStatus);
        top += 30;
        AddWrappedHintLabel(
            groupEditor,
            16,
            top,
            460,
            "対応Editorを選択するとGrep hit用の推奨引数を提案します。手動編集は優先されます。推奨引数の適用はこの画面で明示できます。");
        top += 42;
        Label editorSearchHitArgumentHint = AddWrappedHintLabel(
            groupEditor,
            16,
            top,
            460,
            "検索結果から設定Editorを開く際だけに適用します。{file}=フルpath（必須）、{line}=1-based行、{column}=1-based UTF-16列です。未設定ならfileのみを開きます。例: --open \"{file}\" --line {line} --column {column}\n引用符は引数の区切りです。Editor側が引数に対応する必要があり、位置移動の成否はMidFDから確認できません。");
        groupEditor.Height = Math.Max(groupEditor.Height, editorSearchHitArgumentHint.Bottom + 16);
        toolsPage.AutoScrollMinSize = new Size(0, groupTools.Bottom + 16);
        editorPage.AutoScrollMinSize = new Size(0, groupEditor.Bottom + 16);

        sevenZip.TextChanged += (_, _) => RefreshExternalStatus();
        diff.TextChanged += (_, _) => RefreshExternalStatus();
        editor.TextChanged += (_, _) =>
        {
            RefreshExternalStatus();
            RefreshExternalEditorPresetStatus();
        };
        return (sevenZip, packDialogMode, diff, editor, editorSearchHitArgumentTemplate, applyEditorArgumentPresetButton, editorArgumentPresetStatus, sevenZipStatus, diffStatus, editorStatus);
    }

    private (CheckBox enableLog, CheckBox enableDetail) BuildLogTab(Panel page)
    {
        int top = AddSettingsSubsectionHeading(page, "ログ設定", 8, 8, 680);
        int rowH = 32;
        var enableLog = AddCheckBox(page, "ログ出力を有効化", 8, top, _settings.Logging.IsEnabled);
        top += rowH;
        var enableDetail = AddCheckBox(page, "詳細ログを有効化（調査用）", 8, top, _settings.Logging.IsDetailedEnabled);
        top += rowH + 8;

        AddWrappedHintLabel(page, 8, top, 680, "通常はOFF推奨です。問題調査時のみONにしてください。\nログはサイズローテーションされ、古いログは自動削除されます。");

        return (enableLog, enableDetail);
    }

    private void RefreshExternalStatus()
    {
        if (!_externalStatusEnabled) return;
        ApplyStatus(_sevenZipStatusLabel, GetSevenZipStatus(_sevenZipPathBox.Text));
        ApplyStatus(_diffStatusLabel, GetToolStatus(_diffPathBox.Text, fallbackToShell: false));
        ApplyStatus(_editorStatusLabel, GetToolStatus(_editorPathBox.Text, fallbackToShell: false));
    }

    private void CommitExternalEditorPathSelectionFromBrowse()
        => CommitExternalEditorPathSelection(force: true);

    private void CommitExternalEditorPathSelection(bool force)
    {
        string? selectedPath = NullIfEmpty(_editorPathBox.Text);
        if (!force && string.Equals(_lastPresetEditorPath, selectedPath, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        string? currentTemplate = _editorSearchHitArgumentTemplateBox.Text;
        string? selectedTemplate = KnownEditorSearchHitArgumentPresetService.GetTemplateAfterEditorSelection(
            _lastPresetEditorPath,
            selectedPath,
            currentTemplate,
            _editorArgumentTemplateWasManuallyEdited);
        _lastPresetEditorPath = selectedPath;

        if (!string.Equals(currentTemplate, selectedTemplate, StringComparison.Ordinal))
        {
            SetEditorSearchHitArgumentTemplate(selectedTemplate);
        }

        RefreshExternalEditorPresetStatus();
    }

    private void ApplyRecommendedEditorArgumentPreset()
    {
        if (!KnownEditorSearchHitArgumentPresetService.TryResolve(
                _editorPathBox.Text,
                out KnownEditorSearchHitArgumentPreset preset))
        {
            RefreshExternalEditorPresetStatus();
            return;
        }

        SetEditorSearchHitArgumentTemplate(preset.ArgumentTemplate);
        _editorArgumentTemplateWasManuallyEdited = false;
        _lastPresetEditorPath = NullIfEmpty(_editorPathBox.Text);
        RefreshExternalEditorPresetStatus();
    }

    private void SetEditorSearchHitArgumentTemplate(string? template)
    {
        _updatingEditorArgumentTemplate = true;
        try
        {
            _editorSearchHitArgumentTemplateBox.Text = template ?? string.Empty;
        }
        finally
        {
            _updatingEditorArgumentTemplate = false;
        }
    }

    private void RefreshExternalEditorPresetStatus()
    {
        if (KnownEditorSearchHitArgumentPresetService.TryResolve(
                _editorPathBox.Text,
                out KnownEditorSearchHitArgumentPreset preset))
        {
            _applyEditorArgumentPresetButton.Enabled = true;
            _editorArgumentPresetStatusLabel.Text = FormatSettingsText("externalEditor.presetReady", preset.EditorName);
            _statusToolTip.SetToolTip(_applyEditorArgumentPresetButton, preset.ArgumentTemplate);
            _statusToolTip.SetToolTip(_editorArgumentPresetStatusLabel, preset.ArgumentTemplate);
        }
        else
        {
            _applyEditorArgumentPresetButton.Enabled = false;
            _editorArgumentPresetStatusLabel.Text = string.IsNullOrWhiteSpace(_editorPathBox.Text)
                ? LocalizeSettingsText("Editorを選択すると候補を確認できます")
                : string.IsNullOrWhiteSpace(_editorSearchHitArgumentTemplateBox.Text)
                    ? LocalizeSettingsText("未対応Editor（推奨引数なし）")
                    : LocalizeSettingsText("未対応Editor（入力済み引数を保持）");
            _statusToolTip.SetToolTip(_applyEditorArgumentPresetButton, string.Empty);
            _statusToolTip.SetToolTip(_editorArgumentPresetStatusLabel, string.Empty);
        }
    }

    private static void ApplyStatus(Label label, (string Text, Color Color) status)
    {
        label.Text = status.Text;
        label.ForeColor = status.Color;
    }

    private static (string Text, Color Color) GetSevenZipStatus(string pathText)
    {
        string? path = NullIfEmpty(pathText);
        if (!string.IsNullOrEmpty(path))
        {
            if (!File.Exists(path))
            {
                return (LocalizeSettingsText("状態: NG（指定パスが見つからない）"), Color.Firebrick);
            }

            string? cliPath = SevenZipService.ResolveCliExecutable(path);
            if (string.IsNullOrWhiteSpace(cliPath) || !File.Exists(cliPath))
            {
                return (LocalizeSettingsText("状態: NG（7z.exe が見つからない）"), Color.Firebrick);
            }

            string? guiPath = SevenZipService.ResolveGuiExecutable(cliPath);
            return string.IsNullOrWhiteSpace(guiPath)
                ? (LocalizeSettingsText("状態: OK（7z.exeあり / 7zG.exeなし）"), Color.DarkOrange)
                : (LocalizeSettingsText("状態: OK（7z.exe / 7zG.exe あり）"), Color.DarkGreen);
        }

        string? autoFound = SevenZipService.FindSevenZip();
        return string.IsNullOrEmpty(autoFound)
            ? (LocalizeSettingsText("状態: 未設定（自動探索でも見つからない）"), Color.DarkOrange)
            : (LocalizeSettingsText("状態: 未設定（自動探索で見つかった）"), Color.DarkGreen);
    }

    private static (string Text, Color Color) GetToolStatus(string pathText, bool fallbackToShell)
    {
        string? path = NullIfEmpty(pathText);
        if (!string.IsNullOrEmpty(path))
        {
            return File.Exists(path)
                ? (LocalizeSettingsText("状態: OK（指定パスあり）"), Color.DarkGreen)
                : (LocalizeSettingsText("状態: NG（指定パスが見つからない）"), Color.Firebrick);
        }

        return fallbackToShell
            ? (LocalizeSettingsText("状態: 未設定（関連付けへフォールバック）"), Color.DarkOrange)
            : (LocalizeSettingsText("状態: 未設定（フォールバックなし）"), Color.Gray);
    }

    private Label AddStatusLabel(Control parent, int x, int y, int width)
    {
        var label = new Label
        {
            Location = new Point(x, y),
            Size = new Size(width, 18),
            ForeColor = SystemColors.GrayText
        };
        parent.Controls.Add(label);
        return label;
    }

    private Label AddHintLabel(Control parent, int x, int y, int width, string text, int height = 36)
    {
        var label = new Label
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(width, height),
            ForeColor = SystemColors.GrayText
        };
        parent.Controls.Add(label);
        return label;
    }

    private Label AddWrappedHintLabel(Control parent, int x, int y, int width, string text)
    {
        var label = new Label
        {
            Text = text,
            Location = new Point(x, y),
            MaximumSize = new Size(width, 0),
            AutoSize = true,
            ForeColor = SystemColors.GrayText
        };
        parent.Controls.Add(label);
        return label;
    }

    private static int AddSettingsSubsectionHeading(Control parent, string text, int x, int y, int width)
    {
        var heading = new Label
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(width, 20),
            Font = new Font(parent.Font, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft
        };
        heading.Disposed += (_, _) => heading.Font.Dispose();
        parent.Controls.Add(heading);
        parent.Controls.Add(new Panel
        {
            Location = new Point(x, y + 23),
            Size = new Size(width, 1),
            BackColor = SystemColors.ControlDark
        });
        return y + 30;
    }

    private void AddLabel(Control parent, string text, int top, int width)
    {
        parent.Controls.Add(new Label
        {
            Text = text,
            Location = new Point(8, top + 4),
            Size = new Size(width, 20),
            TextAlign = ContentAlignment.MiddleRight,
        });
    }

    private TextBox AddTextBox(Control parent, int x, int top, int width, string initial)
    {
        var tb = new TextBox
        {
            Location = new Point(x, top),
            Size = new Size(width, 24),
            Text = initial,
        };
        parent.Controls.Add(tb);
        return tb;
    }

    private void AddBrowseButton(Control parent, int x, int top, int width, TextBox target, Action? onPathSelected = null)
    {
        var btn = new Button
        {
            Text = LocalizeSettingsText("参照"),
            Location = new Point(x, top),
            Size = new Size(width, 26),
        };
        btn.Click += (_, _) =>
        {
            using var dlg = new OpenFileDialog
            {
                Title = LocalizeSettingsText("実行ファイルを選択"),
                Filter = LocalizeSettingsText("実行ファイル (*.exe)|*.exe|すべてのファイル (*.*)|*.*"),
            };

            string cur = target.Text.Trim();
            if (File.Exists(cur))
            {
                dlg.InitialDirectory = Path.GetDirectoryName(cur) ?? "";
            }

            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                target.Text = dlg.FileName;
                onPathSelected?.Invoke();
            }
        };
        parent.Controls.Add(btn);
    }

    private ComboBox AddComboBox(
        Control parent,
        int x,
        int top,
        int width,
        string[] items,
        string current,
        Func<string, string>? displayTextResolver = null)
    {
        var cb = new ComboBox
        {
            Location = new Point(x, top),
            Size = new Size(width, 24),
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        var options = items
            .Select(value => new SettingsComboOption(value, displayTextResolver?.Invoke(value) ?? LocalizeSettingsText(value)))
            .ToArray();
        cb.DisplayMember = nameof(SettingsComboOption.DisplayName);
        cb.ValueMember = nameof(SettingsComboOption.Value);
        cb.Items.AddRange(options);
        int idx = Array.FindIndex(options, option => string.Equals(option.Value, current, StringComparison.Ordinal));
        cb.SelectedIndex = idx >= 0 ? idx : options.Length > 0 ? 0 : -1;
        parent.Controls.Add(cb);
        return cb;
    }

    private static string GetComboOptionValue(ComboBox combo)
        => combo.SelectedItem is SettingsComboOption option ? option.Value : combo.Text;

    private sealed record FontComboOption(string FontFamilyName, string DisplayName)
    {
        public override string ToString() => DisplayName;
    }

    private sealed class DeferredFontComboBox : ComboBox
    {
        private readonly FontComboOption[] _fontCatalog;
        private readonly Action<bool> _setSuppressPreviewEvents;
        private bool _itemsLoaded;

        public DeferredFontComboBox(FontComboOption[] fontCatalog, Action<bool> setSuppressPreviewEvents)
        {
            _fontCatalog = fontCatalog;
            _setSuppressPreviewEvents = setSuppressPreviewEvents;
        }

        public bool IsFontCatalogLoaded => _itemsLoaded;
        public FontComboOption[] FontCatalog => _fontCatalog;

        public void EnsureFontItemsLoaded()
        {
            if (_itemsLoaded || IsDisposed)
                return;

            string text = Text;
            bool hasHandle = IsHandleCreated;
            int selectionStart = hasHandle ? SelectionStart : 0;
            int selectionLength = hasHandle ? SelectionLength : 0;
            _setSuppressPreviewEvents(true);
            BeginUpdate();
            try
            {
                Items.Clear();
                if (_fontCatalog.Length > 0)
                {
                    Items.AddRange(_fontCatalog);
                }

                int idx = FindFontOptionIndexByText(_fontCatalog, text);
                if (idx >= 0)
                {
                    SelectedIndex = idx;
                }
                else
                {
                    SelectedIndex = -1;
                    Text = text;
                }

                if (IsHandleCreated)
                {
                    int safeStart = Math.Clamp(selectionStart, 0, Text.Length);
                    int safeLength = Math.Clamp(selectionLength, 0, Text.Length - safeStart);
                    SelectionStart = safeStart;
                    SelectionLength = safeLength;
                }

                _itemsLoaded = true;
            }
            finally
            {
                EndUpdate();
                _setSuppressPreviewEvents(false);
            }
        }

        protected override void OnDropDown(EventArgs e)
        {
            EnsureFontItemsLoaded();
            base.OnDropDown(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode is Keys.Down or Keys.Up or Keys.PageDown or Keys.PageUp or Keys.F4)
            {
                EnsureFontItemsLoaded();
            }
            base.OnKeyDown(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            EnsureFontItemsLoaded();
            base.OnMouseWheel(e);
        }
    }

    private static string GetFontComboDisplayText(string? fontFamilyName)
    {
        string value = fontFamilyName?.Trim() ?? string.Empty;
        return MidFD.Helpers.FontResolver.IsSystemDefaultFontFamily(value)
            ? UiText.Get("settings.font.systemDefault")
            : value;
    }

    private static bool FontComboOptionMatchesText(FontComboOption option, string text)
    {
        if (MidFD.Helpers.FontResolver.IsSystemDefaultFontFamily(option.FontFamilyName))
        {
            return MidFD.Helpers.FontResolver.IsSystemDefaultFontFamily(text)
                || string.Equals(option.DisplayName, text, StringComparison.CurrentCultureIgnoreCase);
        }

        return string.Equals(option.FontFamilyName, text, StringComparison.CurrentCultureIgnoreCase);
    }

    private static int FindFontOptionIndexByText(FontComboOption[] items, string text)
        => Array.FindIndex(items, option => FontComboOptionMatchesText(option, text));

    private static int FindFontOptionIndexByValue(FontComboOption[] items, string value)
        => Array.FindIndex(items, option => string.Equals(option.FontFamilyName, value, StringComparison.CurrentCultureIgnoreCase));

    private static string GetFontComboSettingValue(ComboBox combo)
    {
        if (combo.SelectedItem is FontComboOption selected
            && string.Equals(combo.Text, selected.DisplayName, StringComparison.CurrentCultureIgnoreCase))
        {
            return selected.FontFamilyName;
        }

        string text = combo.Text.Trim();
        if (MidFD.Helpers.FontResolver.IsSystemDefaultFontFamily(text)
            || string.Equals(text, UiText.Get("settings.font.systemDefault"), StringComparison.CurrentCultureIgnoreCase))
        {
            return MidFD.Helpers.FontResolver.SystemDefaultFontFamily;
        }

        return text;
    }

    private static void SetFontComboSettingValue(ComboBox combo, string? fontFamilyName)
    {
        string value = fontFamilyName?.Trim() ?? string.Empty;
        if (combo is DeferredFontComboBox deferred && deferred.IsFontCatalogLoaded)
        {
            int selectedIndex = FindFontOptionIndexByValue(deferred.FontCatalog, value);
            if (selectedIndex >= 0)
            {
                combo.SelectedIndex = selectedIndex;
                return;
            }
        }

        combo.SelectedIndex = -1;
        combo.Text = GetFontComboDisplayText(value);
    }

    private ComboBox AddFontComboBox(Control parent, int x, int top, int width, string[] items, string current)
    {
        FontComboOption[] fontOptions = items
            .Select(value => new FontComboOption(value, GetFontComboDisplayText(value)))
            .ToArray();
        var autoCompleteSource = new AutoCompleteStringCollection();
        string[] autoCompleteFonts = fontOptions
            .Where(option => !MidFD.Helpers.FontResolver.IsSystemDefaultFontFamily(option.FontFamilyName))
            .Select(option => option.DisplayName)
            .ToArray();
        if (autoCompleteFonts.Length > 0)
            autoCompleteSource.AddRange(autoCompleteFonts);

        var cb = new DeferredFontComboBox(fontOptions, suppress => _suppressFontPreviewEvents = suppress)
        {
            Location = new Point(x, top),
            Size = new Size(width, 24),
            DropDownStyle = ComboBoxStyle.DropDown,
            DisplayMember = nameof(FontComboOption.DisplayName),
            AutoCompleteCustomSource = autoCompleteSource,
            AutoCompleteSource = AutoCompleteSource.CustomSource,
            AutoCompleteMode = AutoCompleteMode.SuggestAppend,
            DrawMode = DrawMode.OwnerDrawFixed,
            IntegralHeight = false
        };
        cb.ItemHeight = Math.Max(20, cb.Font.Height + 6);
        cb.DrawItem += FontCombo_DrawItem;
        SetFontComboSettingValue(cb, current);
        parent.Controls.Add(cb);
        return cb;
    }

    private static int ScaleFontSampleLogicalSize(int logicalSize, int dpi)
        => Math.Max(1, (int)Math.Ceiling(logicalSize * Math.Max(1, dpi) / 96d));

    private static int CalculateFontPreviewSampleHeight(TextBox sample, int width, int dpi)
    {
        int minimumHeight = ScaleFontSampleLogicalSize(FontPreviewSampleMinimumHeightLogical, dpi);
        int maximumHeight = ScaleFontSampleLogicalSize(FontPreviewSampleMaximumHeightLogical, dpi);
        int innerPadding = ScaleFontSampleLogicalSize(FontPreviewSampleInnerPaddingLogical, dpi);
        int borderAndMargin = ScaleFontSampleLogicalSize(4, dpi) + innerPadding * 2;
        int scrollbarWidth = SystemInformation.VerticalScrollBarWidth;
        int padding = ScaleFontSampleLogicalSize(4, dpi) + innerPadding * 2;
        int contentWidth = Math.Max(1, width - borderAndMargin);
        Size MeasureContent(int availableWidth)
            => TextRenderer.MeasureText(
                string.IsNullOrEmpty(sample.Text) ? " " : sample.Text,
                sample.Font,
                new Size(Math.Max(1, availableWidth), int.MaxValue),
                TextFormatFlags.TextBoxControl | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);

        sample.ScrollBars = ScrollBars.None;
        int measuredHeight = MeasureContent(contentWidth).Height + padding;
        if (measuredHeight > maximumHeight)
        {
            sample.ScrollBars = ScrollBars.Vertical;
            measuredHeight = MeasureContent(contentWidth - scrollbarWidth).Height + padding;
        }

        return Math.Clamp(measuredHeight, minimumHeight, maximumHeight);
    }

    private static void ApplyFontSampleInnerPadding(TextBox sample, int dpi)
    {
        if (!sample.IsHandleCreated || sample.IsDisposed)
            return;

        int pad = ScaleFontSampleLogicalSize(FontPreviewSampleInnerPaddingLogical, dpi);
        var rect = new FontSampleRect(
            pad,
            pad,
            Math.Max(pad + 1, sample.ClientSize.Width - pad),
            Math.Max(pad + 1, sample.ClientSize.Height - pad));
        SendMessage(sample.Handle, 0x00B3, IntPtr.Zero, ref rect); // EM_SETRECT
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct FontSampleRect(int left, int top, int right, int bottom)
    {
        public int Left = left;
        public int Top = top;
        public int Right = right;
        public int Bottom = bottom;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref FontSampleRect lParam);

    private static TextBox CreateFontSampleTextBox(Point location, Size size, string text)
    {
        var box = new TextBox
        {
            Text = text,
            Location = location,
            Size = size,
            Anchor = AnchorStyles.Top | AnchorStyles.Left,
            Multiline = true,
            ReadOnly = false,
            ScrollBars = ScrollBars.None,
            WordWrap = true,
            AcceptsReturn = true,
            AcceptsTab = false,
            TabStop = true,
            BorderStyle = BorderStyle.FixedSingle
        };
        box.HandleCreated += (_, _) => ApplyFontSampleInnerPadding(box, box.DeviceDpi > 0 ? box.DeviceDpi : 96);
        return box;
    }

    private ComboBox AddEditableComboBox(Control parent, int x, int top, int width, string[] items, string current)
    {
        var cb = new ComboBox
        {
            Location = new Point(x, top),
            Size = new Size(width, 24),
            DropDownStyle = ComboBoxStyle.DropDown
        };
        cb.Items.AddRange(items);
        cb.Text = current;
        parent.Controls.Add(cb);
        return cb;
    }

    private ComboBox AddFileDisplayModeCombo(Control parent, int x, int top, int width, BrowserFileDisplayMode current)
    {
        var cb = new ComboBox
        {
            Location = new Point(x, top),
            Size = new Size(width, 24),
            DropDownStyle = ComboBoxStyle.DropDownList
        };

        cb.Items.Add(LocalizeSettingsText("ファイル名のみ"));
        cb.Items.Add(LocalizeSettingsText("サイズ"));
        cb.Items.Add(LocalizeSettingsText("サイズ・更新日時"));
        cb.Items.Add(LocalizeSettingsText("拡張子整列"));

        cb.SelectedIndex = ResolveFileDisplayModeSelectionIndex(current);

        parent.Controls.Add(cb);
        return cb;
    }

    internal static int ResolveFileDisplayModeSelectionIndex(BrowserFileDisplayMode mode) => mode switch
    {
        BrowserFileDisplayMode.NameSize => 1,
        BrowserFileDisplayMode.NameSizeDate => 2,
        BrowserFileDisplayMode.NameExtensionAligned => 3,
        _ => 0
    };

    private Panel CreateSettingsSectionPanel(Control parent, string title, int x, int y, int width, int height)
    {
        var section = new Panel
        {
            Name = $"SettingsSection_{GetSettingsLiteralKey(title)[15..]}",
            Location = new Point(x, y),
            Size = new Size(width, height),
            Anchor = AnchorStyles.Top | AnchorStyles.Left
        };
        var heading = new Label
        {
            Text = title,
            Location = new Point(0, 0),
            Size = new Size(width - 8, 18),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            Font = new Font(Font, FontStyle.Bold),
            AutoEllipsis = true
        };
        heading.Disposed += (_, _) => heading.Font.Dispose();
        section.Controls.Add(heading);
        section.Controls.Add(new Panel
        {
            Location = new Point(0, 20),
            Size = new Size(width, 1),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            BackColor = SystemColors.ControlDark
        });
        parent.Controls.Add(section);
        return section;
    }

    internal static BrowserFileDisplayMode ResolveFileDisplayModeSelection(int selectedIndex) => selectedIndex switch
    {
        1 => BrowserFileDisplayMode.NameSize,
        2 => BrowserFileDisplayMode.NameSizeDate,
        3 => BrowserFileDisplayMode.NameExtensionAligned,
        _ => BrowserFileDisplayMode.NameOnly
    };

    private Font? CreatePreviewFont(string familyName, float size)
    {
        if (string.IsNullOrWhiteSpace(familyName))
        {
            return null;
        }

        if (!_installedFontNames.TryGetValue(familyName.Trim(), out string? normalizedName)
            && !MidFD.Helpers.FontResolver.IsFontInstalled(familyName, out normalizedName)) return null;

        try
        {
            return new Font(normalizedName, size, FontStyle.Regular, GraphicsUnit.Point);
        }
        catch
        {
            return null;
        }
    }

    private void FontCombo_DrawItem(object? sender, DrawItemEventArgs e)
    {
        if (sender is not ComboBox combo)
        {
            return;
        }

        e.DrawBackground();

        FontComboOption? option = e.Index >= 0 ? combo.Items[e.Index] as FontComboOption : null;
        string fontName = option?.FontFamilyName ?? GetFontComboSettingValue(combo);

        if (string.IsNullOrWhiteSpace(fontName))
        {
            e.DrawFocusRectangle();
            return;
        }

        bool isSystemDefault = MidFD.Helpers.FontResolver.IsSystemDefaultFontFamily(fontName);
        string displayText = option?.DisplayName ?? GetFontComboDisplayText(fontName);
        Font fallbackFont = e.Font ?? combo.Font;
        Font? drawFont = isSystemDefault ? null : CreatePreviewFont(fontName, fallbackFont.Size);
        bool ownsFont = drawFont != null;
        drawFont ??= fallbackFont;

        try
        {
            var textBounds = new Rectangle(e.Bounds.X + 2, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 4), e.Bounds.Height);
            var textColor = (e.State & DrawItemState.Selected) == DrawItemState.Selected
                ? SystemColors.HighlightText
                : combo.ForeColor;
            TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
            TextRenderer.DrawText(e.Graphics, displayText, drawFont, textBounds, textColor, flags);
        }
        finally
        {
            if (ownsFont)
            {
                drawFont.Dispose();
            }
        }

        e.DrawFocusRectangle();
    }

    private NumericUpDown AddNumericUpDown(Control parent, int x, int top, int width, decimal current, decimal min = 6m, decimal max = 72m, int decimalPlaces = 1, decimal increment = 1m)
    {
        var n = new NumericUpDown
        {
            Location = new Point(x, top),
            Size = new Size(width, 24),
            Minimum = min,
            Maximum = max,
            Value = current,
            DecimalPlaces = decimalPlaces,
            Increment = increment
        };
        parent.Controls.Add(n);
        return n;
    }

    private CheckBox AddCheckBox(Control parent, string text, int x, int y, bool isChecked)
    {
        var checkBox = new CheckBox
        {
            Text = text,
            Checked = isChecked,
            AutoSize = true,
            Location = new Point(x, y)
        };
        parent.Controls.Add(checkBox);
        return checkBox;
    }

    private sealed record SettingsComboOption(string Value, string DisplayName)
    {
        public override string ToString() => DisplayName;
    }

    private sealed record MouseGestureItem(string GestureId, string DisplayName);

    private void OpenNewFileExtensionsDialog()
    {
        var working = new List<string>(_settings.FileOperations.NewFileExtensions ?? FileOperationsSettings.DefaultNewFileExtensions);
        using var dialog = new Form
        {
            Text = "新規作成の拡張子",
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            ClientSize = new Size(520, 430)
        };

        var list = new ListBox
        {
            Location = new Point(16, 16),
            Size = new Size(300, 300)
        };
        dialog.Controls.Add(list);

        var input = new TextBox
        {
            Location = new Point(332, 16),
            Size = new Size(168, 24)
        };
        dialog.Controls.Add(input);

        var error = new Label
        {
            ForeColor = Color.Firebrick,
            Location = new Point(332, 48),
            Size = new Size(168, 96),
            AutoEllipsis = true
        };
        dialog.Controls.Add(error);

        void RefreshList()
        {
            list.Items.Clear();
            list.Items.AddRange(working.Cast<object>().ToArray());
            list.SelectedIndex = working.Count > 0 ? Math.Clamp(list.SelectedIndex, 0, working.Count - 1) : -1;
        }

        var add = new Button { Text = "追加", Location = new Point(332, 160), Size = new Size(80, 28) };
        add.Click += (_, _) =>
        {
            if (!NewFileExtensionHelper.TryNormalize(input.Text, out string normalized, out string errorMessage))
            {
                error.Text = LocalizeSettingsText(errorMessage);
                return;
            }

            if (working.Contains(normalized, StringComparer.OrdinalIgnoreCase))
            {
                error.Text = LocalizeSettingsText("同じ拡張子は追加できません。");
                return;
            }

            working.Add(normalized);
            input.Clear();
            error.Text = string.Empty;
            RefreshList();
            list.SelectedIndex = working.Count - 1;
        };
        dialog.Controls.Add(add);

        var delete = new Button { Text = "削除", Location = new Point(332, 196), Size = new Size(80, 28) };
        delete.Click += (_, _) =>
        {
            if (list.SelectedIndex < 0) return;
            working.RemoveAt(list.SelectedIndex);
            error.Text = string.Empty;
            RefreshList();
        };
        dialog.Controls.Add(delete);

        var up = new Button { Text = "上へ", Location = new Point(420, 160), Size = new Size(80, 28) };
        up.Click += (_, _) =>
        {
            int index = list.SelectedIndex;
            if (index <= 0) return;
            (working[index - 1], working[index]) = (working[index], working[index - 1]);
            RefreshList();
            list.SelectedIndex = index - 1;
        };
        dialog.Controls.Add(up);

        var down = new Button { Text = "下へ", Location = new Point(420, 196), Size = new Size(80, 28) };
        down.Click += (_, _) =>
        {
            int index = list.SelectedIndex;
            if (index < 0 || index >= working.Count - 1) return;
            (working[index], working[index + 1]) = (working[index + 1], working[index]);
            RefreshList();
            list.SelectedIndex = index + 1;
        };
        dialog.Controls.Add(down);

        var hint = new Label
        {
            Text = "txt と入力すると .txt として保存します。\n空欄・「.」・パス区切り・不正な文字は登録できません。",
            Location = new Point(332, 244),
            Size = new Size(168, 70)
        };
        dialog.Controls.Add(hint);

        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(332, 370), Size = new Size(80, 32) };
        var cancel = new Button { Text = "キャンセル", DialogResult = DialogResult.Cancel, Location = new Point(420, 370), Size = new Size(80, 32) };
        dialog.Controls.Add(ok);
        dialog.Controls.Add(cancel);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;

        LocalizeSettingsControls(dialog);
        RefreshList();
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _settings.FileOperations.NewFileExtensions = working;
        }
    }

    private static readonly MouseGestureItem[] MouseGestureItems =
    {
        new("L", "左"),
        new("R", "右"),
        new("U", "上"),
        new("D", "下"),
        new("LR", "左右"),
        new("LU", "左上"),
        new("LD", "左下"),
        new("RL", "右左"),
        new("RU", "右上"),
        new("RD", "右下"),
        new("UL", "上左"),
        new("UR", "上右"),
        new("UD", "上下"),
        new("DL", "下左"),
        new("DR", "下右"),
        new("DU", "下上")
    };

    private void OpenMouseGestureSettingsDialog()
    {
        var workingMap = new Dictionary<string, string>(_mouseGestureCommandMapDraft, StringComparer.OrdinalIgnoreCase);
        var assignableCommands = GetOrderedMouseGestureAssignableCommands();
        var comboBindings = new List<(string GestureId, ComboBox Combo)>();

        using var dialog = new Form
        {
            Text = "マウスジェスチャー割り当て",
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            ClientSize = new Size(560, 500)
        };

        var panel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 420,
            AutoScroll = true
        };
        dialog.Controls.Add(panel);

        int top = 16;
        foreach (MouseGestureItem item in MouseGestureItems)
        {
            string gestureId = item.GestureId;
            var label = new Label
            {
                Text = item.DisplayName,
                Location = new Point(20, top + 4),
                AutoSize = true
            };
            panel.Controls.Add(label);

            var combo = new ComboBox
            {
                Location = new Point(120, top),
                Size = new Size(400, 24),
                DropDownStyle = ComboBoxStyle.DropDownList,
                Tag = item.GestureId
            };
            combo.Items.Add(new CommandOption(InputSettings.MouseGestureUnassignedCommandId, LocalizeSettingsText("無効")));
            foreach (CommandDefinition definition in assignableCommands)
            {
                combo.Items.Add(new CommandOption(definition.Id, CommandLocalization.ResolveDisplayName(definition)));
            }
            string selectedCommandId = ResolveGestureCommandIdForSettings(gestureId, workingMap);
            SelectCommandOption(combo, selectedCommandId);
            int selectedIndexBeforeDropDown = combo.SelectedIndex;
            combo.DropDown += (_, _) =>
            {
                selectedIndexBeforeDropDown = combo.SelectedIndex;
            };
            combo.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Escape && combo.DroppedDown)
                {
                    if (selectedIndexBeforeDropDown >= 0 &&
                        selectedIndexBeforeDropDown < combo.Items.Count)
                    {
                        combo.SelectedIndex = selectedIndexBeforeDropDown;
                    }

                    combo.DroppedDown = false;
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
            };
            combo.MouseWheel += (_, e) =>
            {
                if (!combo.DroppedDown && e is HandledMouseEventArgs handled)
                {
                    handled.Handled = true;
                }
            };
            panel.Controls.Add(combo);
            comboBindings.Add((gestureId, combo));

            top += 34;
        }

        var resetButton = new Button
        {
            Text = "既定に戻す",
            Location = new Point(12, 454),
            Size = new Size(120, 32)
        };
        resetButton.Click += (_, _) =>
        {
            foreach (MouseGestureItem item in MouseGestureItems)
            {
                string defaultCommandId = InputSettings.DefaultMouseGestureCommandMap.TryGetValue(item.GestureId, out string? commandId)
                    ? commandId
                    : InputSettings.MouseGestureUnassignedCommandId;
                workingMap[item.GestureId] = defaultCommandId;
            }

            foreach ((string gestureId, ComboBox combo) in comboBindings)
            {
                string selectedCommandId = ResolveGestureCommandIdForSettings(gestureId, workingMap);
                SelectCommandOption(combo, selectedCommandId);
            }
        };
        dialog.Controls.Add(resetButton);

        var okButton = new Button
        {
            Text = "OK",
            DialogResult = DialogResult.OK,
            Location = new Point(376, 454),
            Size = new Size(80, 32)
        };
        dialog.Controls.Add(okButton);

        var cancelButton = new Button
        {
            Text = "キャンセル",
            DialogResult = DialogResult.Cancel,
            Location = new Point(466, 454),
            Size = new Size(80, 32)
        };
        dialog.Controls.Add(cancelButton);

        dialog.AcceptButton = okButton;
        dialog.CancelButton = cancelButton;

        LocalizeSettingsControls(dialog);

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            foreach ((string gestureId, ComboBox combo) in comboBindings)
            {
                if (combo.SelectedItem is CommandOption option)
                {
                    workingMap[gestureId] = option.Id;
                }
            }

            _mouseGestureCommandMapDraft = new Dictionary<string, string>(workingMap, StringComparer.OrdinalIgnoreCase);
        }
    }

    private void OpenBrowserKeyBindingSettingsDialog()
    {
        string profileValue = _embeddedInputAssignmentView.SelectedProfileValue;
        IReadOnlyDictionary<string, IReadOnlyList<string>> defaults = InputSettings.GetDefaultBrowserKeyCommandMap(profileValue);
        var commands = GetOrderedBrowserKeyBindingCommands();
        var workingOverrides = InputSettings.NormalizeBrowserKeyCommandOverrides(_browserKeyCommandOverridesDraft);
        var gestureOptions = CreateBrowserKeyGestureOptions(defaults, workingOverrides);
        var comboBindings = new List<(CommandDefinition Command, ComboBox Combo)>();

        using var dialog = new Form
        {
            Text = "キーバインド割り当て",
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            ClientSize = new Size(740, 560)
        };

        var panel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 470,
            AutoScroll = true
        };
        dialog.Controls.Add(panel);

        int top = 16;
        foreach (CommandDefinition command in commands)
        {
            var label = new Label
            {
                Text = CommandLocalization.ResolveDisplayName(command),
                Location = new Point(20, top + 4),
                Size = new Size(280, 24)
            };
            panel.Controls.Add(label);

            var combo = new ComboBox
            {
                Location = new Point(320, top),
                Size = new Size(390, 24),
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            foreach (string gesture in gestureOptions)
            {
                combo.Items.Add(new KeyGestureOption(gesture));
            }

            string selectedGesture = ResolveCommandGestureForSettings(command.Id, defaults, workingOverrides);
            SelectKeyGestureOption(combo, selectedGesture);
            panel.Controls.Add(combo);
            comboBindings.Add((command, combo));
            top += 34;
        }

        var resetAllButton = new Button
        {
            Text = "すべて既定に戻す",
            Location = new Point(12, 514),
            Size = new Size(150, 32)
        };
        resetAllButton.Click += (_, _) =>
        {
            workingOverrides.Clear();
            foreach ((CommandDefinition command, ComboBox combo) in comboBindings)
            {
                string selectedGesture = ResolveCommandGestureForSettings(command.Id, defaults, workingOverrides);
                SelectKeyGestureOption(combo, selectedGesture);
            }
        };
        dialog.Controls.Add(resetAllButton);

        var okButton = new Button
        {
            Text = "OK",
            DialogResult = DialogResult.OK,
            Location = new Point(556, 514),
            Size = new Size(80, 32)
        };
        dialog.Controls.Add(okButton);

        var cancelButton = new Button
        {
            Text = "キャンセル",
            DialogResult = DialogResult.Cancel,
            Location = new Point(646, 514),
            Size = new Size(80, 32)
        };
        dialog.Controls.Add(cancelButton);

        dialog.AcceptButton = okButton;
        dialog.CancelButton = cancelButton;

        LocalizeSettingsControls(dialog);

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var nextOverrides = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var keyToCommand = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var conflicts = new List<string>();

        foreach ((CommandDefinition command, ComboBox combo) in comboBindings)
        {
            if (combo.SelectedItem is not KeyGestureOption selected)
            {
                continue;
            }

            string selectedGesture = InputSettings.NormalizeKeyGestureText(selected.Gesture);
            if (string.IsNullOrWhiteSpace(selectedGesture))
            {
                continue;
            }

            string defaultGesture = ResolvePrimaryGesture(defaults.TryGetValue(command.Id, out IReadOnlyList<string>? values) ? values : Array.Empty<string>());
            if (!string.Equals(selectedGesture, InputSettings.MouseGestureUnassignedCommandId, StringComparison.OrdinalIgnoreCase))
            {
                if (keyToCommand.TryGetValue(selectedGesture, out string? conflictCommandId))
                {
                    CommandDefinition? conflictCommand = _commandRegistry.Find(conflictCommandId);
                    string conflictName = conflictCommand == null
                        ? conflictCommandId
                        : CommandLocalization.ResolveDisplayName(conflictCommand);
                    conflicts.Add($"{selectedGesture}: {conflictName} / {CommandLocalization.ResolveDisplayName(command)}");
                }
                else
                {
                    keyToCommand[selectedGesture] = command.Id;
                }
            }

            List<string> existingGestures = workingOverrides.TryGetValue(command.Id, out List<string>? existingRaw)
                ? InputSettings.NormalizeBrowserKeyGestures(existingRaw)
                : new List<string>();

            if (string.Equals(selectedGesture, defaultGesture, StringComparison.OrdinalIgnoreCase) && existingGestures.Count == 0)
            {
                continue;
            }

            if (string.Equals(selectedGesture, InputSettings.MouseGestureUnassignedCommandId, StringComparison.OrdinalIgnoreCase))
            {
                nextOverrides[command.Id] = new List<string>();
                continue;
            }

            var merged = new List<string> { selectedGesture };
            foreach (string gesture in existingGestures)
            {
                if (!merged.Contains(gesture, StringComparer.OrdinalIgnoreCase) &&
                    !string.Equals(gesture, InputSettings.MouseGestureUnassignedCommandId, StringComparison.OrdinalIgnoreCase))
                {
                    merged.Add(gesture);
                }
            }

            nextOverrides[command.Id] = merged;
        }

        if (conflicts.Count > 0)
        {
            MessageBox.Show(
                this,
                FormatSettingsText("validation.keyConflict", string.Join("\r\n", conflicts)),
                LocalizeSettingsText("キーバインド競合"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        _browserKeyCommandOverridesDraft = nextOverrides;
    }

    private IReadOnlyList<CommandDefinition> GetOrderedBrowserKeyBindingCommands()
    {
        string profileValue = _embeddedInputAssignmentView.SelectedProfileValue;
        IReadOnlyDictionary<string, IReadOnlyList<string>> defaults = InputSettings.GetDefaultBrowserKeyCommandMap(profileValue);
        var overrides = InputSettings.NormalizeBrowserKeyCommandOverrides(_settings.Input?.BrowserKeyCommandOverrides);
        var commands = _commandRegistry
            .GetAll()
            .Where(static c =>
                (c.Scope == CommandScope.Browser || c.Scope == CommandScope.Global) &&
                c.IsCustomizable &&
                !c.IsDangerous)
            .Where(c => defaults.ContainsKey(c.Id) || overrides.ContainsKey(c.Id))
            .ToArray();

        var preferredOrder = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            [CommandIds.BrowserNavigateParent] = 10,
            [CommandIds.BrowserNavigateBack] = 11,
            [CommandIds.BrowserNavigateForward] = 12,
            [CommandIds.BrowserReload] = 20,
            [CommandIds.BrowserOpenExplorer] = 30,
            [CommandIds.BrowserOpenShell] = 31,
            [CommandIds.BrowserOpenExternalEditor] = 32,
            [CommandIds.BrowserCopyFullPath] = 40,
            [CommandIds.ClipboardPaste] = 41,
            [CommandIds.BrowserTabNew] = 50,
            [CommandIds.BrowserTabClose] = 51,
            [CommandIds.BrowserTabRestoreClosed] = 52,
            [CommandIds.BrowserTabCategoryPrevious] = 53,
            [CommandIds.BrowserTabCategoryNext] = 54,
            [CommandIds.BrowserQuickAccess] = 60,
            [CommandIds.BrowserTree] = 61,
            [CommandIds.BrowserFilter] = 62,
            [CommandIds.BrowserSort] = 63,
            [CommandIds.BrowserFilter] = 64,
            [CommandIds.BrowserLogdisk] = 65,
            [CommandIds.ArchiveUnpack] = 66,
            [CommandIds.BrowserMarkAllFiles] = 67,
            [CommandIds.BrowserMarkAllItems] = 68,
            [CommandIds.BrowserOpenMarkSlot] = 69,
            [CommandIds.AppOpenCommandLauncher] = 70,
            [CommandIds.AppOpenCommandList] = 71,
            [CommandIds.BrowserShowHelp] = 72,
            [CommandIds.AppOpenManagedTrash] = 73,
            [CommandIds.AppOpenSettings] = 80
        };

        return commands
            .OrderBy(c => preferredOrder.TryGetValue(c.Id, out int order) ? order : 999)
            .ThenBy(c => c.DisplayName, StringComparer.Ordinal)
            .ToArray();
    }

    private static IReadOnlyList<string> CreateBrowserKeyGestureOptions(
        IReadOnlyDictionary<string, IReadOnlyList<string>> defaults,
        IReadOnlyDictionary<string, List<string>> overrides)
    {
        var gestures = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            InputSettings.MouseGestureUnassignedCommandId
        };

        foreach (IReadOnlyList<string> values in defaults.Values)
        {
            foreach (string value in values)
            {
                string normalized = InputSettings.NormalizeKeyGestureText(value);
                if (!string.IsNullOrWhiteSpace(normalized))
                {
                    gestures.Add(normalized);
                }
            }
        }

        foreach (List<string> values in overrides.Values)
        {
            foreach (string value in values)
            {
                string normalized = InputSettings.NormalizeKeyGestureText(value);
                if (!string.IsNullOrWhiteSpace(normalized))
                {
                    gestures.Add(normalized);
                }
            }
        }

        string[] extras =
        {
            "Ctrl+R", "Ctrl+F", "Ctrl+T", "Ctrl+W",
            "Alt+Left", "Alt+Right", "Alt+F2",
            "Ctrl+Shift+C", "Ctrl+V", "Back",
            "Shift+F6", "Alt+F5", "Ctrl+Shift+Left", "Ctrl+Shift+Right",
            "Ctrl+Shift+P", "Ctrl+Shift+L", "Ctrl+H", "Ctrl+M", "E", "S", "F", "T", "H", "Q", "L", "U"
        };

        foreach (string extra in extras)
        {
            gestures.Add(InputSettings.NormalizeKeyGestureText(extra));
        }

        return gestures
            .Where(static x => !string.IsNullOrWhiteSpace(x))
            .OrderBy(static x => x, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string ResolveCommandGestureForSettings(
        string commandId,
        IReadOnlyDictionary<string, IReadOnlyList<string>> defaults,
        IReadOnlyDictionary<string, List<string>> overrides)
    {
        if (overrides.TryGetValue(commandId, out List<string>? configured))
        {
            List<string> normalizedConfigured = InputSettings.NormalizeBrowserKeyGestures(configured);
            if (normalizedConfigured.Count == 0)
            {
                return InputSettings.MouseGestureUnassignedCommandId;
            }

            return ResolvePrimaryGesture(normalizedConfigured);
        }

        if (defaults.TryGetValue(commandId, out IReadOnlyList<string>? defaultGestures))
        {
            return ResolvePrimaryGesture(defaultGestures);
        }

        return InputSettings.MouseGestureUnassignedCommandId;
    }

    private static string ResolvePrimaryGesture(IEnumerable<string> gestures)
    {
        foreach (string gesture in gestures)
        {
            string normalized = InputSettings.NormalizeKeyGestureText(gesture);
            if (!string.IsNullOrWhiteSpace(normalized))
            {
                return normalized;
            }
        }

        return InputSettings.MouseGestureUnassignedCommandId;
    }

    private static void SelectKeyGestureOption(ComboBox combo, string gesture)
    {
        for (int i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is KeyGestureOption option &&
                string.Equals(option.Gesture, gesture, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedIndex = i;
                return;
            }
        }

        combo.SelectedIndex = 0;
    }

    private static void SelectCommandOption(ComboBox combo, string commandId)
    {
        for (int i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is CommandOption option && string.Equals(option.Id, commandId, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedIndex = i;
                return;
            }
        }

        combo.SelectedIndex = 0;
    }

    private string ResolveGestureCommandIdForSettings(string gestureId, IReadOnlyDictionary<string, string> map)
    {
        if (map.TryGetValue(gestureId, out string? configured) && !string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        if (InputSettings.DefaultMouseGestureCommandMap.TryGetValue(gestureId, out string? defaultCommandId))
        {
            return defaultCommandId;
        }

        return InputSettings.MouseGestureUnassignedCommandId;
    }

    private IReadOnlyList<CommandDefinition> GetOrderedMouseGestureAssignableCommands()
    {
        var commands = _commandRegistry.GetMouseGestureAssignableCommands();
        var preferredOrder = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            [CommandIds.BrowserNavigateParent] = 10,
            [CommandIds.BrowserNavigateBack] = 11,
            [CommandIds.BrowserNavigateForward] = 12,
            [CommandIds.BrowserReload] = 20,
            [CommandIds.BrowserOpenExplorer] = 30,
            [CommandIds.BrowserOpenShell] = 31,
            [CommandIds.BrowserCopyFullPath] = 40,
            [CommandIds.BrowserTabNew] = 50,
            [CommandIds.BrowserTabNext] = 51,
            [CommandIds.BrowserTabPrevious] = 52,
            [CommandIds.BrowserTabClose] = 53,
            [CommandIds.BrowserTabRestoreClosed] = 54,
            [CommandIds.BrowserTabCategoryNext] = 55,
            [CommandIds.BrowserTabCategoryPrevious] = 56,
            [CommandIds.BrowserQuickAccess] = 60,
            [CommandIds.BrowserTree] = 61,
            [CommandIds.BrowserFilter] = 62,
            [CommandIds.BrowserSort] = 63,
            [CommandIds.BrowserFilter] = 64,
            [CommandIds.BrowserLogdisk] = 65,
            [CommandIds.ArchiveUnpack] = 66,
            [CommandIds.BrowserMarkAllFiles] = 67,
            [CommandIds.BrowserMarkAllItems] = 68,
            [CommandIds.BrowserOpenMarkSlot] = 69,
            [CommandIds.BrowserOpenExternalEditor] = 70,
            [CommandIds.ClipboardPaste] = 71,
            [CommandIds.AppOpenSettings] = 80,
            [CommandIds.AppOpenCommandLauncher] = 81
        };

        return commands
            .OrderBy(c => preferredOrder.TryGetValue(c.Id, out int order) ? order : 999)
            .ThenBy(c => c.DisplayName, StringComparer.Ordinal)
            .ToArray();
    }

    private sealed class CommandOption
    {
        public string Id { get; }
        public string DisplayName { get; }

        public CommandOption(string id, string displayName)
        {
            Id = id;
            DisplayName = displayName;
        }

        public override string ToString() => DisplayName;
    }

    private sealed class KeyGestureOption
    {
        public string Gesture { get; }

        public KeyGestureOption(string gesture)
        {
            Gesture = gesture;
        }

        public override string ToString()
        {
            return string.Equals(Gesture, InputSettings.MouseGestureUnassignedCommandId, StringComparison.OrdinalIgnoreCase)
                ? LocalizeSettingsText("無効")
                : Gesture;
        }
    }

    private bool SaveCurrentSettings()
    {
        SyncInputAssignmentDraftFromEmbeddedView();
        if (_uiLanguageCombo.SelectedItem is UiLanguageOption selectedUiLanguage)
        {
            _settings.UiLanguage = selectedUiLanguage.Language;
        }

        System.Text.Json.JsonElement? latestMidPlayerPayload = _latestMidPlayerPayload?.Invoke()
            ?? _settings.MidPlayerPlayback?.Clone();
        if (_mediaPlaybackEditor?.CanWrite == true
            && _mediaPlaybackEditor.TryMergeIntoLatest(latestMidPlayerPayload, out System.Text.Json.JsonElement? mergedMidPlayerPayload))
        {
            _settings.MidPlayerPlayback = mergedMidPlayerPayload?.Clone();
        }
        else
        {
            _settings.MidPlayerPlayback = latestMidPlayerPayload?.Clone();
        }

        string? searchHitArgumentTemplate = NullIfEmpty(_editorSearchHitArgumentTemplateBox.Text);
        if (searchHitArgumentTemplate != null &&
            !ConfiguredEditorSearchHitArgumentTemplateService.TryValidate(searchHitArgumentTemplate, out string? templateError))
        {
            MessageBox.Show(
                this,
                FormatSettingsText("validation.editorTemplate", LocalizeEditorArgumentTemplateError(templateError)),
                LocalizeSettingsText("設定値エラー"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            _editorSearchHitArgumentTemplateBox.Focus();
            return false;
        }

        if (!TryParseVideoSeekStepSeconds(_videoSeekStepSecondsCombo.Text, out int videoSeekStepSeconds))
        {
            MessageBox.Show(this, LocalizeSettingsText("動画の移動幅は1～600秒で入力してください。"), LocalizeSettingsText("設定値エラー"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _videoSeekStepSecondsCombo.Focus();
            return false;
        }

        if (_workspaceSnapshotOverrideEdited)
        {
            _settings.WorkspaceSnapshotEnabledOverride = _workspaceSnapshotEnabledCheckBox.Checked;
        }

        _settings.Input.FunctionKeyProfile = _embeddedInputAssignmentView.SelectedProfileValue;
        _settings.Input.EnableMouseGestures = _enableMouseGesturesCheckBox.Checked;
        _settings.Input.MouseGestureCommandMap = new Dictionary<string, string>(_mouseGestureCommandMapDraft, StringComparer.OrdinalIgnoreCase);
        _settings.Input.BrowserKeyCommandOverrides = new Dictionary<string, List<string>>(_browserKeyCommandOverridesDraft, StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarCommandOverridesStandard = new Dictionary<string, string?>(_functionBarCommandOverridesStandardDraft, StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarCommandOverridesFdCompatible = new Dictionary<string, string?>(_functionBarCommandOverridesFdCompatibleDraft, StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarCommandOverridesShiftStandard = new Dictionary<string, string?>(_functionBarCommandOverridesShiftStandardDraft, StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarCommandOverridesShiftFdCompatible = new Dictionary<string, string?>(_functionBarCommandOverridesShiftFdCompatibleDraft, StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarCommandOverridesCtrlStandard = new Dictionary<string, string?>(_functionBarCommandOverridesCtrlStandardDraft, StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarCommandOverridesCtrlFdCompatible = new Dictionary<string, string?>(_functionBarCommandOverridesCtrlFdCompatibleDraft, StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarCommandOverridesAltStandard = new Dictionary<string, string?>(_functionBarCommandOverridesAltStandardDraft, StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarCommandOverridesAltFdCompatible = new Dictionary<string, string?>(_functionBarCommandOverridesAltFdCompatibleDraft, StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarLabelOverridesStandard = _functionBarLabelOverridesStandardDraft.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarLabelOverridesFdCompatible = _functionBarLabelOverridesFdCompatibleDraft.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarLabelOverridesShiftStandard = _functionBarLabelOverridesShiftStandardDraft.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarLabelOverridesShiftFdCompatible = _functionBarLabelOverridesShiftFdCompatibleDraft.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarLabelOverridesCtrlStandard = _functionBarLabelOverridesCtrlStandardDraft.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarLabelOverridesCtrlFdCompatible = _functionBarLabelOverridesCtrlFdCompatibleDraft.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarLabelOverridesAltStandard = _functionBarLabelOverridesAltStandardDraft.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _settings.Input.FunctionBarLabelOverridesAltFdCompatible = _functionBarLabelOverridesAltFdCompatibleDraft.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        _settings.Input.ShowFunctionBarTooltips = _showFunctionBarTooltipsCheckBox?.Checked ?? _settings.Input.ShowFunctionBarTooltips;
        _settings.Input.EnableShiftIncrementalSearch = GetShiftSearchModeFromControl();
        _settings.SevenZip.ExePath = NullIfEmpty(_sevenZipPathBox.Text);
        _settings.SevenZip.PackDialogMode = (PackDialogMode)Math.Clamp(_packDialogModeCombo.SelectedIndex, 0, 2);
        _settings.ExternalTools.ExternalDiffPath = NullIfEmpty(_diffPathBox.Text);
        _settings.ExternalTools.ExternalEditorPath = NullIfEmpty(_editorPathBox.Text);
        _settings.ExternalTools.ExternalEditorSearchHitArgumentTemplate = searchHitArgumentTemplate;

        string? cliPath = SevenZipService.ResolveCliExecutable(_settings.SevenZip.ExePath);
        if (!string.IsNullOrWhiteSpace(cliPath) && File.Exists(cliPath))
        {
            string? guiPath = SevenZipService.ResolveGuiExecutable(cliPath);
            if (string.IsNullOrWhiteSpace(guiPath))
            {
                MessageBox.Show(
                    this,
                    LocalizeSettingsText("7z.exe は確認できましたが、7zG.exe が見つかりません。\n圧縮・解凍は従来どおり実行できますが、7-ZipのGUI進捗表示は使用できません。"),
                    LocalizeSettingsText("7-Zip 設定"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        _settings.Fonts.FileListFontFamily = GetFontComboSettingValue(_filerFontCombo);
        _settings.Fonts.FileListFontSize = (float)_filerFontSizeBox.Value;
        _settings.BrowserTabs.TabFontSize = (float)_browserTabFontSizeBox.Value;
        _settings.BrowserTabs.TabWidth = (int)_browserTabWidthBox.Value;
        _settings.BrowserTabs.LayoutMode = _browserTabLayoutModeCombo.SelectedIndex == 1 ? BrowserTabLayoutMode.Vertical : BrowserTabLayoutMode.Horizontal;
        _settings.BrowserTabs.NewTabPosition = _browserTabNewPositionCombo.SelectedIndex == 1 ? BrowserTabNewPosition.End : BrowserTabNewPosition.NextToActive;
        _settings.BrowserTabs.NavigationWidth = (int)_browserTabNavigationWidthBox.Value;
        _settings.BrowserTabs.MultiDirectoryOpenConfirmationThreshold = Math.Max(
            BrowserTabSettings.MinimumMultiDirectoryOpenConfirmationThreshold,
            (int)_browserTabMultiDirectoryOpenThresholdBox.Value);
        _settings.Fonts.ViewerFontFamily = GetFontComboSettingValue(_viewerFontCombo);
        _settings.Fonts.ViewerFontSize = (float)_viewerFontSizeBox.Value;

        PersistEditedFileListColorsAsPresetIfNeeded();
        string selectedColorKey = SelectedColorPresetKey;
        if (string.Equals(selectedColorKey, FileListColorResolver.AutoColorSelectionKey, StringComparison.OrdinalIgnoreCase))
        {
            _settings.Appearance.ColorSelectionMode = AppearanceSettings.AutoColorSelectionMode;
            _settings.Appearance.ExplicitColorPresetKey = null;
            _settings.Appearance.ColorTheme = FileListColorResolver.ResolveInputProfileDefaultPresetKey(_settings.Input.FunctionKeyProfile);
        }
        else
        {
            string canonicalPresetKey = FileListColorResolver.CanonicalizePresetKey(selectedColorKey);
            _settings.Appearance.ColorSelectionMode = AppearanceSettings.ExplicitColorSelectionMode;
            _settings.Appearance.ExplicitColorPresetKey = canonicalPresetKey;
            _settings.Appearance.ColorTheme = canonicalPresetKey;
            _settings.Appearance.UseCustomFileListColors = _fileListCustomColorsEnabledForSave;
        }
        _settings.Appearance.EnableSemanticColorAssist = _enableColorAssistCheckBox.Checked;
        _settings.Appearance.ShowBrowserTabCategoryRow = _showBrowserTabCategoryRowCheckBox.Checked;
        _settings.Appearance.ShowFunctionBar = _showFunctionBarCheckBox.Checked;
        _settings.Appearance.ShowBrowserToolbar = _showBrowserToolbarCheckBox.Checked;
        _settings.Appearance.ShowPathAsBreadcrumb = _showPathAsBreadcrumbCheckBox.Checked;
        _settings.Appearance.ShowExtensions = _showExtensionsCheckBox.Checked;
        _settings.Appearance.ShowDirectoryMarker = _showDirectoryMarkerCheckBox.Checked;
        _settings.Appearance.ShowHiddenFiles = _showHiddenFilesCheckBox.Checked;
        _settings.Appearance.ShowItemIcons = _showItemIconsCheckBox.Checked;
        _settings.Appearance.UseUnderlineCursor = _useUnderlineCursorCheckBox.Checked;
        _settings.Appearance.FileDisplayMode = ResolveFileDisplayModeSelection(_fileDisplayModeCombo.SelectedIndex);
        _settings.Appearance.ShowFileSizeAndDateInBrowser = _settings.Appearance.FileDisplayMode == BrowserFileDisplayMode.NameSizeDate;
        _settings.Appearance.DateFormat = GetComboOptionValue(_dateFormatCombo);
        _settings.Appearance.SizeFormat = GetComboOptionValue(_sizeFormatCombo);

        _settings.Preview.ViewerWordWrap = _viewerWordWrapCheckBox.Checked;
        _settings.Preview.MarkdownViewerMode = _markdownViewerModeCombo.SelectedItem is SettingsComboOption { Value: "Raw" }
            ? MarkdownViewerMode.Raw
            : MarkdownViewerMode.Rendered;
        _settings.Preview.ReuseImageViewer = _reuseImageViewerCheckBox.Checked;
        _settings.Preview.CloseImageViewerOnNonImageSelection = _closeImageViewerOnNonImageCheckBox.Checked;
        _settings.Preview.RememberImageViewerBounds = _rememberImageViewerBoundsCheckBox.Checked;
        _settings.Preview.DefaultMediaViewerPresentationMode = _defaultMediaViewerPlaybackLockedCheckBox.Checked
            ? MidFD.ViewerIpc.ViewerPresentationMode.PlaybackLocked
            : MidFD.ViewerIpc.ViewerPresentationMode.PreviewFollow;
        _settings.Preview.VideoSeekStepSeconds = videoSeekStepSeconds;
        if (!int.TryParse(_videoPlaybackVolumeCombo.Text, out int videoPlaybackVolume))
        {
            videoPlaybackVolume = 100;
        }
        _settings.Preview.VideoPlaybackVolumePercent = Math.Clamp(videoPlaybackVolume, 0, 100);
        _settings.Preview.VideoPlaybackBackend = VideoPlaybackBackendKind.MediaFoundation;
        _susiePluginsGrid.EndEdit();
        _decoderSelectionGrid.EndEdit();
        var existingRegistrations = _settings.Preview.SusiePlugins.Plugins
            .Where(plugin => !string.IsNullOrWhiteSpace(plugin.PluginPath))
            .Select(plugin => (Path: SafeGetFullPath(plugin.PluginPath), Registration: plugin))
            .Where(item => item.Path != null)
            .GroupBy(item => item.Path!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last().Registration, StringComparer.OrdinalIgnoreCase);
        var pluginRegistrations = new List<SusiePluginRegistration>();
        var registeredPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (DataGridViewRow row in _susiePluginsGrid.Rows)
        {
            string line = row.Cells["Path"].Value?.ToString()?.Trim() ?? string.Empty;
            if (line.Length == 0) continue;
            string fullPath;
            try { fullPath = Path.GetFullPath(line); }
            catch (Exception ex)
            {
                MessageBox.Show(this, FormatSettingsText("validation.pluginPath", line, ex.Message), LocalizeSettingsText("画像デコーダー設定"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }

            if (!registeredPaths.Add(fullPath)) continue;
            string extension = Path.GetExtension(fullPath);
            if (!extension.Equals(".spi", StringComparison.OrdinalIgnoreCase)
                && !extension.Equals(".sph", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, FormatSettingsText("validation.pluginExtension", line), LocalizeSettingsText("画像デコーダー設定"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }

            pluginRegistrations.Add(new SusiePluginRegistration
            {
                PluginPath = fullPath,
                IsEnabled = Convert.ToBoolean(row.Cells["Enabled"].Value ?? false),
                InspectionMetadata = _susiePluginMetadata.TryGetValue(fullPath, out SusiePluginInspection? inspection)
                    ? new SusiePluginInspectionMetadata
                    {
                        DisplayName = inspection.DisplayName,
                        VersionInfo = inspection.VersionInfo,
                        Extensions = inspection.Extensions.ToArray(),
                        FormatNames = inspection.FormatNames.ToArray()
                    }
                    : existingRegistrations.TryGetValue(fullPath, out SusiePluginRegistration? existing)
                        ? existing.InspectionMetadata?.Clone()
                        : null
            });
        }

        var decoderSelections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var registeredDecoderExtensions = pluginRegistrations
            .Where(plugin => plugin.InspectionMetadata != null)
            .SelectMany(plugin => plugin.InspectionMetadata!.Extensions)
            .Select(SusiePluginSettings.NormalizeExtension)
            .Where(extension => extension.Length > 1)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (DataGridViewRow row in _decoderSelectionGrid.Rows)
        {
            string extension = SusiePluginSettings.NormalizeExtension(row.Cells["Extension"].Value?.ToString());
            if (!registeredDecoderExtensions.Contains(extension)) continue;
            string? decoder = row.Cells["Decoder"].Value?.ToString();
            if (extension.Length < 2)
            {
                MessageBox.Show(this, LocalizeSettingsText("拡張子decoder一覧に不正な行があります。"), LocalizeSettingsText("画像デコーダー設定"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            if (string.IsNullOrWhiteSpace(decoder))
            {
                MessageBox.Show(this, FormatSettingsText("validation.decoderAmbiguous", extension), LocalizeSettingsText("画像デコーダー設定"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            if (!decoder.Equals("standard", StringComparison.OrdinalIgnoreCase))
            {
                try { decoder = Path.GetFullPath(decoder); }
                catch (Exception ex)
                {
                    MessageBox.Show(this, FormatSettingsText("validation.decoderPath", decoder, ex.Message), LocalizeSettingsText("画像デコーダー設定"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return false;
                }
                if (!pluginRegistrations.Any(plugin => string.Equals(plugin.PluginPath, decoder, StringComparison.OrdinalIgnoreCase)))
                {
                    MessageBox.Show(this, FormatSettingsText("validation.decoderNotRegistered", decoder), LocalizeSettingsText("画像デコーダー設定"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return false;
                }
            }
            decoderSelections[extension] = decoder;
        }

        _settings.Preview.SusiePlugins = new SusiePluginSettings
        {
            Plugins = pluginRegistrations,
            DecoderByExtension = decoderSelections,
            DisabledStandardExtensions = _disabledStandardExtensionsBox.Lines
                .Select(SusiePluginSettings.NormalizeExtension)
                .Where(extension => extension.Length > 1)
                .ToHashSet(StringComparer.OrdinalIgnoreCase)
        };
        _settings.Preview.SusiePlugins.Normalize();

        _settings.FileOperations.ConfirmDelete = _confirmDeleteCheckBox.Checked;
        _settings.FileOperations.ConfirmPermanentDelete = _confirmPermanentDeleteCheckBox.Checked;
        _settings.FileOperations.UseMidFdManagedTrash = _useMidFdManagedTrashCheckBox.Checked;
        _settings.FileOperations.ManagedTrashAutoHandoffEnabled = _managedTrashAutoHandoffCheckBox.Checked;
        RetentionPresetOption? selectedRetention = _managedTrashRetentionPresetBox.SelectedItem as RetentionPresetOption;
        if (selectedRetention?.Value == "unlimited")
        {
            _settings.FileOperations.ManagedTrashUndoRetentionDays = 0;
        }
        else if (selectedRetention?.Value == "custom" || selectedRetention?.Days is null)
        {
            _settings.FileOperations.ManagedTrashUndoRetentionDays = (int)_managedTrashUndoRetentionDaysBox.Value;
        }
        else if (selectedRetention?.Days is int selectedDays)
        {
            _settings.FileOperations.ManagedTrashUndoRetentionDays = selectedDays;
        }
        else
        {
            _settings.FileOperations.ManagedTrashUndoRetentionDays = (int)_managedTrashUndoRetentionDaysBox.Value;
        }
        // _settings.FileOperations.ManagedTrashStoreMode は Initialize 時に自動決定するためUIからは変更しない

        _settings.FileOperations.ReloadAfterFileOperation = _reloadAfterFileOperationCheckBox.Checked;
        _settings.FileOperations.SelectCreatedItemAfterCreate = _selectCreatedItemCheckBox.Checked;
        _settings.FileOperations.ClipboardPasteTextAsFileEnabled = _clipboardPasteTextAsFileCheckBox.Checked;
        _settings.FileOperations.EnableDragArchiveHandoff = _enableDragArchiveHandoffCheckBox.Checked;
        _settings.FileOperations.IncludeDragZipManifest = _includeDragZipManifestCheckBox.Checked;
        _settings.FileOperations.CascadeMidFdContextMenu = _cascadeMidFdContextMenuCheckBox.Checked;

        _settings.Session.RestoreStartupState = _restoreStartupStateCheckBox.Checked;
        _settings.Session.RestoreTabsOnStartup = _restoreTabsOnStartupCheckBox.Checked;
        _settings.Session.RestoreLastPath = _restoreLastPathCheckBox.Checked;
        _settings.Session.RestoreDisplayState = _restoreDisplayStateCheckBox.Checked;
        _settings.Session.RestoreWindowBounds = _restoreWindowBoundsCheckBox.Checked;
        _settings.Session.RestoreColumnCount = _restoreColumnCountCheckBox.Checked;
        _settings.Session.RestoreSort = _restoreSortCheckBox.Checked;

        _settings.Logging.IsEnabled = _enableLogCheckBox.Checked;
        _settings.Logging.IsDetailedEnabled = _enableDetailedLogCheckBox.Checked;

        if (!ConfirmPayloadReplacement())
        {
            return false;
        }

        _lastSettingsSaveResult = null;
        bool handled = _executeCommand?.Invoke(
            CommandIds.AppSettingsSave,
            new CommandExecutionContext
            {
                Scope = CommandScope.Global,
                Source = "SettingsForm.Save",
                SettingsSave = new SettingsSaveCommandContext(_settings)
            }) == true;
        Configuration.SettingsSqliteStore.SettingsSaveResult? saveResult = _lastSettingsSaveResult;
        if (handled && saveResult?.PrimarySaved == true)
        {
            _mediaPlaybackEditor?.AcceptSavedPayload(_settings.MidPlayerPlayback);
            ClearSusieDecoderRepairNotes();
            if (!saveResult.BackupSucceeded)
            {
                MessageBox.Show(this, LocalizeSettingsText(saveResult.UserMessage), LocalizeSettingsText("設定バックアップ警告"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            RecordSuccessfulUiLanguage(_settings.UiLanguage);
            return true;
        }
        MessageBox.Show(
            this,
            saveResult?.UserMessage is string userMessage
                ? LocalizeSettingsText(userMessage)
                : (_isFileOperationBusy()
                    ? LocalizeSettingsText("ファイル操作中のため設定を保存できません。設定画面を開いたまま、操作の完了後に再度保存してください。")
                    : LocalizeSettingsText("設定保存Commandを実行できませんでした。設定は保存されていません。")),
            LocalizeSettingsText("設定保存エラー"),
            MessageBoxButtons.OK,
            MessageBoxIcon.Error);
        return false;
    }

    private bool GetShiftSearchModeFromControl()
        => _incrementalSearchModeCombo?.SelectedItem is IncrementalSearchModeOption option
            ? option.EnableShiftSearch
            : _settings.Input.EnableShiftIncrementalSearch;

    private void SetShiftSearchModeControl(bool enabled)
    {
        if (_incrementalSearchModeCombo == null) return;
        _incrementalSearchModeCombo.SelectedItem = _incrementalSearchModeCombo.Items
            .Cast<IncrementalSearchModeOption>()
            .FirstOrDefault(option => option.EnableShiftSearch == enabled);
    }

    private void SyncShiftSearchModeFromControls()
    {
        bool enabled = GetShiftSearchModeFromControl();
        _settings.Input.EnableShiftIncrementalSearch = enabled;
        _embeddedInputAssignmentView?.SetEnableShiftIncrementalSearch(enabled);
    }

    private void RecordSuccessfulUiLanguage(string? savedLanguage)
    {
        string normalizedLanguage = NormalizeUiLanguageForComparison(savedLanguage);
        bool changed = !string.Equals(
            _lastPersistedUiLanguage,
            normalizedLanguage,
            StringComparison.OrdinalIgnoreCase);
        _lastPersistedUiLanguage = normalizedLanguage;
        if (changed && ConfirmLanguageRestart())
        {
            RestartRequested = true;
        }
    }

    internal static bool ConfirmLanguageRestart(IWin32Window owner)
        => ShowLanguageRestartConfirmation(owner);

    private bool ConfirmLanguageRestart()
        => _confirmLanguageRestart?.Invoke() ?? ConfirmLanguageRestart(this);

    private static bool ShowLanguageRestartConfirmation(IWin32Window owner)
    {
        using var dialog = new Form
        {
            Text = UiText.Get("settings.language.restartPrompt.title"),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            ClientSize = new Size(470, 160)
        };
        var message = new Label
        {
            Text = UiText.Get("settings.language.restartPrompt.message"),
            Dock = DockStyle.Fill,
            Padding = new Padding(12, 12, 12, 4),
            TextAlign = ContentAlignment.MiddleLeft
        };
        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 48,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(8, 4, 8, 8),
            WrapContents = false
        };
        var later = new Button
        {
            Text = UiText.Get("settings.language.restartPrompt.later"),
            DialogResult = DialogResult.No,
            AutoSize = true,
            MinimumSize = new Size(120, 28)
        };
        var now = new Button
        {
            Text = UiText.Get("settings.language.restartPrompt.now"),
            DialogResult = DialogResult.Yes,
            AutoSize = true,
            MinimumSize = new Size(140, 28)
        };
        actions.Controls.Add(later);
        actions.Controls.Add(now);
        dialog.Controls.Add(message);
        dialog.Controls.Add(actions);
        dialog.AcceptButton = later;
        dialog.CancelButton = later;
        dialog.Shown += (_, _) => later.Select();
        return dialog.ShowDialog(owner) == DialogResult.Yes;
    }

    private static string NormalizeUiLanguageForComparison(string? language)
        => string.IsNullOrWhiteSpace(language) ? "auto" : language.Trim();

    private void ClearSusieDecoderRepairNotes()
    {
        foreach (DataGridViewRow row in _decoderSelectionGrid.Rows)
        {
            string? decoder = row.Cells["Decoder"].Value?.ToString();
            row.Cells["Decoder"].ToolTipText = string.Equals(decoder, "standard", StringComparison.OrdinalIgnoreCase)
                ? LocalizeSettingsText("標準decoder")
                : decoder ?? string.Empty;
        }
        _susieDecoderRepairOriginals.Clear();
    }

    private void UpdateBusyCommandAvailability()
    {
        bool busy = _isFileOperationBusy();
        if (_settingsSaveButton != null) _settingsSaveButton.Enabled = !busy;
        if (_settingsApplyButton != null) _settingsApplyButton.Enabled = !busy;
        if (_settingsExportButton != null) _settingsExportButton.Enabled = !busy;
        if (_settingsImportButton != null) _settingsImportButton.Enabled = true;
    }

    private static string GetPackDialogModeDescription(int selectedIndex)
    {
        return selectedIndex switch
        {
            (int)PackDialogMode.SevenZipNative => LocalizeSettingsText("7zG.exeを使用します。利用できない場合は圧縮を開始できません。"),
            (int)PackDialogMode.MidFd => LocalizeSettingsText("MidFD簡易Dialogを使用します。実処理は7z.exeまたはWindows標準機能です。"),
            _ => LocalizeSettingsText("7zG.exeが利用可能なら7-Zip標準Dialog、利用できない場合はMidFD簡易Dialogを使用します。")
        };
    }

    internal static bool ConfirmPayloadReplacement(
        IWin32Window owner,
        ISettingsApplicationPort settingsApplication)
    {
        SettingsPayloadProtectionInfo? protection = settingsApplication.CurrentPayloadProtection;
        if (protection == null)
        {
            return true;
        }

        string detected = protection.PayloadVersion?.ToString() ?? LocalizeSettingsText("不明");
        return MessageBox.Show(
            owner,
            FormatSettingsText("confirmation.payloadReplacement", detected, settingsApplication.CurrentPayloadVersion),
            LocalizeSettingsText("設定形式の置換確認"),
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    private bool ConfirmPayloadReplacement()
        => ConfirmPayloadReplacement(this, _settingsApplication);

    internal static void ShowUiLanguageSaveResult(
        IWin32Window owner,
        Configuration.SettingsSqliteStore.SettingsSaveResult result)
    {
        if (result.PrimarySaved)
        {
            if (!result.BackupSucceeded)
            {
                MessageBox.Show(owner, LocalizeSettingsText(result.UserMessage), LocalizeSettingsText("設定バックアップ警告"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            return;
        }

        MessageBox.Show(owner, LocalizeSettingsText(result.UserMessage), LocalizeSettingsText("設定保存エラー"), MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private void UpdateDragArchiveManifestCheckboxEnabledState()
    {
        if (_includeDragZipManifestCheckBox != null)
        {
            _includeDragZipManifestCheckBox.Enabled = true;
        }
    }

    private void UpdateStartupRestoreControlsEnabledState()
    {
        bool enabled = _restoreStartupStateCheckBox.Checked;
        _restoreTabsOnStartupCheckBox.Enabled = enabled;
        _restoreLastPathCheckBox.Enabled = enabled;
        _restoreWindowBoundsCheckBox.Enabled = enabled;
        _restoreColumnCountCheckBox.Enabled = enabled;
        _restoreSortCheckBox.Enabled = enabled;
    }

    private void ApplyFirstLaunchRestoreStartupState(bool enabled)
    {
        _restoreStartupStateCheckBox.Checked = enabled;
        _restoreTabsOnStartupCheckBox.Checked = enabled;
        _restoreLastPathCheckBox.Checked = enabled;
        _restoreDisplayStateCheckBox.Checked = enabled;
        _restoreWindowBoundsCheckBox.Checked = enabled;
        _restoreColumnCountCheckBox.Checked = enabled;
        _restoreSortCheckBox.Checked = enabled;
        UpdateStartupRestoreControlsEnabledState();
    }

    private void PersistEditedFileListColorsAsPresetIfNeeded()
    {
        if (!_fileListCustomColorsEnabledForSave || _colorThemeCombo == null)
        {
            return;
        }

        if (IsCurrentAutoColorSelection())
        {
            return;
        }
        string currentThemeKey = SelectedColorPresetKey;
        string targetPresetName;

        if (FileListColorResolver.TryGetUserPresetName(currentThemeKey, out string? userPresetName) &&
            !string.IsNullOrWhiteSpace(userPresetName))
        {
            targetPresetName = userPresetName;
        }
        else
        {
            targetPresetName = GenerateNextColorPresetName();
            string targetKey = FileListColorResolver.MakeUserPresetKey(targetPresetName);
            _settings.Appearance.ColorTheme = targetKey;
            _suppressColorUiEvents = true;
            try
            {
                ReloadPresetsCombo(targetKey);
            }
            finally
            {
                _suppressColorUiEvents = false;
            }
        }

        var existing = _settings.Appearance.CustomFileListColorPresets
            .FirstOrDefault(p => string.Equals(p.Name, targetPresetName, StringComparison.OrdinalIgnoreCase));

        if (existing != null)
        {
            existing.Colors = _settings.Appearance.CustomFileListColors.Clone();
        }
        else
        {
            _settings.Appearance.CustomFileListColorPresets.Add(new CustomFileListColorPreset
            {
                Name = targetPresetName,
                Colors = _settings.Appearance.CustomFileListColors.Clone()
            });
        }

        string resolvedKey = FileListColorResolver.MakeUserPresetKey(targetPresetName);
        _settings.Appearance.ColorTheme = resolvedKey;
        _fileListCustomColorsEnabledForSave = false;
        _suppressColorUiEvents = true;
        try
        {
            ReloadPresetsCombo(resolvedKey);
        }
        finally
        {
            _suppressColorUiEvents = false;
        }
    }

    private string GenerateNextColorPresetName()
    {
        var names = _settings.Appearance.CustomFileListColorPresets
            .Select(p => p.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        for (int i = 1; i <= 9999; i++)
        {
            string candidate = $"color {i}";
            if (!names.Contains(candidate))
            {
                return candidate;
            }
        }

        return $"color {DateTime.Now:yyyyMMddHHmmss}";
    }

    private bool ValidateFontSettings()
    {
        string filerFamily = GetFontComboSettingValue(_filerFontCombo).Trim();
        bool filerSystemDefault = MidFD.Helpers.FontResolver.IsSystemDefaultFontFamily(filerFamily);
        if (string.IsNullOrWhiteSpace(filerFamily))
        {
            MessageBox.Show(this, LocalizeSettingsText("一覧表示フォント名を入力してください。"), LocalizeSettingsText("設定エラー"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            _filerFontCombo.Focus();
            return false;
        }
        bool filerUnchanged = string.Equals(filerFamily, (_settings.Fonts.FileListFontFamily ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);
        if (!filerSystemDefault && !filerUnchanged && !MidFD.Helpers.FontResolver.IsFontInstalled(filerFamily, out _))
        {
            MessageBox.Show(this, FormatSettingsText("validation.fileListFont", filerFamily), LocalizeSettingsText("設定エラー"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            _filerFontCombo.Focus();
            return false;
        }

        string viewerFamily = GetFontComboSettingValue(_viewerFontCombo).Trim();
        bool viewerSystemDefault = MidFD.Helpers.FontResolver.IsSystemDefaultFontFamily(viewerFamily);
        if (string.IsNullOrWhiteSpace(viewerFamily))
        {
            MessageBox.Show(this, LocalizeSettingsText("Viewerフォント名を入力してください。"), LocalizeSettingsText("設定エラー"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            _viewerFontCombo.Focus();
            return false;
        }
        bool viewerUnchanged = string.Equals(viewerFamily, (_settings.Fonts.ViewerFontFamily ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);
        if (!viewerSystemDefault && !viewerUnchanged && !MidFD.Helpers.FontResolver.IsFontInstalled(viewerFamily, out _))
        {
            MessageBox.Show(this, FormatSettingsText("validation.viewerFont", viewerFamily), LocalizeSettingsText("設定エラー"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            _viewerFontCombo.Focus();
            return false;
        }

        return true;
    }

    internal static bool TryParseVideoSeekStepSeconds(string? text, out int seconds)
        => int.TryParse(text, out seconds) && seconds is >= 1 and <= 600;

    private void BtnOk_Click(object? sender, EventArgs e)
    {
        if (!ValidateFontSettings())
        {
            this.DialogResult = DialogResult.None;
            return;
        }
        if (!SaveCurrentSettings())
        {
            DialogResult = DialogResult.None;
        }
    }

    private void BtnApply_Click(object? sender, EventArgs e)
    {
        if (!ValidateFontSettings())
        {
            return;
        }
        if (!SaveCurrentSettings()) return;
        SettingsApplied?.Invoke(this, EventArgs.Empty);
        if (RestartRequested)
        {
            ClosedByApplyingRestart = true;
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    private void OpenFirstLaunchSetupDialog()
    {
        var setupSettings = _settings.Clone();
        setupSettings.Input.FunctionKeyProfile = _embeddedInputAssignmentView.SelectedProfileValue;
        setupSettings.Input.EnableShiftIncrementalSearch = GetShiftSearchModeFromControl();
        setupSettings.Input.EnableMouseGestures = _enableMouseGesturesCheckBox.Checked;
        setupSettings.Input.ShowFunctionBarTooltips = _showFunctionBarTooltipsCheckBox?.Checked ?? setupSettings.Input.ShowFunctionBarTooltips;
        setupSettings.UiLanguage = _uiLanguageCombo.SelectedItem is UiLanguageOption languageOption
            ? languageOption.Language
            : setupSettings.UiLanguage;
        setupSettings.Appearance.ShowPathAsBreadcrumb = _showPathAsBreadcrumbCheckBox.Checked;
        setupSettings.Appearance.ShowBrowserToolbar = _showBrowserToolbarCheckBox.Checked;
        setupSettings.Appearance.ShowFunctionBar = _showFunctionBarCheckBox.Checked;
        setupSettings.Appearance.FileDisplayMode = ResolveFileDisplayModeSelection(_fileDisplayModeCombo.SelectedIndex);
        string selectedDraftColorKey = SelectedColorPresetKey;
        if (string.Equals(selectedDraftColorKey, FileListColorResolver.AutoColorSelectionKey, StringComparison.OrdinalIgnoreCase))
        {
            setupSettings.Appearance.ColorSelectionMode = AppearanceSettings.AutoColorSelectionMode;
            setupSettings.Appearance.ExplicitColorPresetKey = null;
            setupSettings.Appearance.ColorTheme = FileListColorResolver.ResolveInputProfileDefaultPresetKey(setupSettings.Input.FunctionKeyProfile);
        }
        else
        {
            string canonicalDraftColorKey = FileListColorResolver.CanonicalizePresetKey(selectedDraftColorKey);
            setupSettings.Appearance.ColorSelectionMode = AppearanceSettings.ExplicitColorSelectionMode;
            setupSettings.Appearance.ExplicitColorPresetKey = canonicalDraftColorKey;
            setupSettings.Appearance.ColorTheme = canonicalDraftColorKey;
        }
        setupSettings.BrowserTabs.LayoutMode = _browserTabLayoutModeCombo.SelectedIndex == 1
            ? BrowserTabLayoutMode.Vertical
            : BrowserTabLayoutMode.Horizontal;
        setupSettings.FileOperations.UseMidFdManagedTrash = _useMidFdManagedTrashCheckBox.Checked;
        setupSettings.FileOperations.ClipboardPasteTextAsFileEnabled = _clipboardPasteTextAsFileCheckBox.Checked;
        setupSettings.FileOperations.EnableDragArchiveHandoff = _enableDragArchiveHandoffCheckBox.Checked;
        setupSettings.FileOperations.IncludeDragZipManifest = _includeDragZipManifestCheckBox.Checked;
        setupSettings.SevenZip.ExePath = NullIfEmpty(_sevenZipPathBox.Text);
        setupSettings.ExternalTools.ExternalEditorPath = NullIfEmpty(_editorPathBox.Text);
        setupSettings.ExternalTools.ExternalEditorSearchHitArgumentTemplate = NullIfEmpty(_editorSearchHitArgumentTemplateBox.Text);
        setupSettings.Session.RestoreStartupState = _restoreStartupStateCheckBox.Checked;
        setupSettings.Session.RestoreTabsOnStartup = _restoreTabsOnStartupCheckBox.Checked;
        setupSettings.Session.RestoreLastPath = _restoreLastPathCheckBox.Checked;
        setupSettings.Session.RestoreDisplayState = _restoreDisplayStateCheckBox.Checked;
        setupSettings.Session.RestoreWindowBounds = _restoreWindowBoundsCheckBox.Checked;
        setupSettings.Session.RestoreColumnCount = _restoreColumnCountCheckBox.Checked;
        setupSettings.Session.RestoreSort = _restoreSortCheckBox.Checked;
        setupSettings.WorkspaceSnapshotEnabledOverride = _workspaceSnapshotOverrideEdited
            ? _workspaceSnapshotEnabledCheckBox.Checked
            : _settings.WorkspaceSnapshotEnabledOverride;

        using var dialog = new FeatureProfileSelectionDialog(
            setupSettings,
            isFirstLaunch: false,
            externalEditorSearchHitArgumentTemplateManuallyEdited: _editorArgumentTemplateWasManuallyEdited);
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        _settings.Profile = FeatureProfileService.ToSettingValue(dialog.SelectedProfile);
        _settings.WorkspaceSnapshotEnabledOverride = dialog.WorkspaceSnapshotEnabledOverride;
        _suppressWorkspaceSnapshotSettingEvents = true;
        _workspaceSnapshotEnabledCheckBox.Checked = dialog.WorkspaceSnapshotEnabled;
        _suppressWorkspaceSnapshotSettingEvents = false;
        _workspaceSnapshotOverrideEdited = false;
        _embeddedInputAssignmentView.SelectedProfileValue = dialog.UseFdCompatibleFunctionKeys ? InputSettings.FdCompatibleProfileValue : InputSettings.StandardProfileValue;
        SetShiftSearchModeControl(dialog.EnableShiftIncrementalSearch);
        _settings.Input.EnableShiftIncrementalSearch = dialog.EnableShiftIncrementalSearch;
        _embeddedInputAssignmentView.SetEnableShiftIncrementalSearch(dialog.EnableShiftIncrementalSearch);
        int languageIndex = _uiLanguageCombo.Items
            .Cast<UiLanguageOption>()
            .Select((option, index) => (option, index))
            .Where(pair => string.Equals(pair.option.Language, dialog.UiLanguage, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.index)
            .DefaultIfEmpty(-1)
            .First();
        if (languageIndex >= 0)
        {
            _uiLanguageCombo.SelectedIndex = languageIndex;
        }
        _showPathAsBreadcrumbCheckBox.Checked = dialog.ShowPathAsBreadcrumb;
        _showBrowserToolbarCheckBox.Checked = dialog.ShowBrowserToolbar;
        _showFunctionBarCheckBox.Checked = dialog.ShowFunctionBar;
        _fileDisplayModeCombo.SelectedIndex = ResolveFileDisplayModeSelectionIndex(dialog.FileDisplayMode);
        string setupThemeKey = FileListColorResolver.CanonicalizePresetKey(dialog.ColorTheme);
        int setupThemeIndex = _colorThemeCombo.Items.Cast<object>()
            .Select((item, index) => (item, index))
            .Where(pair => pair.item is ColorPresetOption)
            .Select(pair => ((ColorPresetOption)pair.item, pair.index))
            .Where(pair => string.Equals(pair.Item1.Key, setupThemeKey, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.index)
            .DefaultIfEmpty(-1)
            .First();
        if (setupThemeIndex >= 0)
        {
            _colorThemeCombo.SelectedIndex = setupThemeIndex;
        }
        _browserTabLayoutModeCombo.SelectedIndex = dialog.LayoutMode == BrowserTabLayoutMode.Vertical ? 1 : 0;
        _useMidFdManagedTrashCheckBox.Checked = dialog.UseMidFdManagedTrash;
        _clipboardPasteTextAsFileCheckBox.Checked = dialog.ClipboardPasteTextAsFileEnabled;
        _enableMouseGesturesCheckBox.Checked = dialog.EnableMouseGestures;
        _showFunctionBarTooltipsCheckBox!.Checked = dialog.ShowFunctionBarTooltips;
        _enableDragArchiveHandoffCheckBox.Checked = dialog.EnableDragArchiveHandoff;
        _includeDragZipManifestCheckBox.Checked = dialog.IncludeDragZipManifest;
        if (dialog.RestoreStartupStateChanged)
        {
            ApplyFirstLaunchRestoreStartupState(dialog.RestoreStartupState);
        }
        _sevenZipPathBox.Text = dialog.SevenZipPath ?? string.Empty;
        _editorPathBox.Text = dialog.ExternalEditorPath ?? string.Empty;
        _lastPresetEditorPath = NullIfEmpty(_editorPathBox.Text);
        SetEditorSearchHitArgumentTemplate(dialog.ExternalEditorSearchHitArgumentTemplate);
        RefreshExternalStatus();
        RefreshExternalEditorPresetStatus();
    }

    private string[] GetInstalledFontNames()
    {
        using var installedFonts = new InstalledFontCollection();
        return installedFonts.Families.Select(f => f.Name).ToArray();
    }

    private static string? NullIfEmpty(string s)
    {
        var t = s.Trim();
        return string.IsNullOrEmpty(t) ? null : t;
    }



    private sealed class ColorTabResult
    {
        public required CheckBox EnableColorAssistCheckBox;
        public required ComboBox ColorThemeCombo;
        public required Button DeleteColorPresetButton;
        public required ListBox FileListColorFieldListBox;
        public required TextBox FileListColorHexTextBox;
        public required NumericUpDown FileListColorRedBox;
        public required NumericUpDown FileListColorGreenBox;
        public required NumericUpDown FileListColorBlueBox;
        public required Button FileListColorPickerButton;
        public required Panel FileListColorCurrentPreviewPanel;
        public required ListView FileListColorPreviewPanel;
        public required Label FileListColorWarningLabel;
        public required Panel FunctionBarPreviewPanel;
    }

    private ColorTabResult BuildColorTab(Panel page)
    {
        bool compactLayout = page.ClientSize.Width < 1080;
        var groupCustom = CreateSettingsSectionPanel(page, "一覧配色カスタマイズ", 8, 6, 540, 372);
        int previewX = compactLayout ? 8 : 556;
        var groupPreview = CreateSettingsSectionPanel(page, "プレビュー", previewX, 6, 492, 372);

        int top = 22;
        var lblTheme = new Label
        {
            Text = "表示色:",
            Location = new Point(16, top + 4),
            Size = new Size(60, 20),
            TextAlign = ContentAlignment.MiddleRight
        };
        var colorThemeCombo = new ComboBox
        {
            Name = "ColorThemeCombo",
            Location = new Point(82, top),
            Size = new Size(150, 24),
            DropDownStyle = ComboBoxStyle.DropDownList
        };

        var btnRegister = new Button
        {
            Text = "登録",
            Location = new Point(248, top - 1),
            Size = new Size(65, 26)
        };

        var deleteColorPresetButton = new Button
        {
            Text = "削除",
            Location = new Point(319, top - 1),
            Size = new Size(65, 26)
        };

        groupCustom.Controls.Add(lblTheme);
        groupCustom.Controls.Add(colorThemeCombo);
        groupCustom.Controls.Add(btnRegister);
        groupCustom.Controls.Add(deleteColorPresetButton);

        top += 30;
        var btnReset = new Button
        {
            Text = "選択表示色へ戻す",
            Location = new Point(12, top),
            Size = new Size(152, 26)
        };

        var enableColorAssistCheckBox = new CheckBox
        {
            Text = "見えにくい色を自動補正",
            Location = new Point(184, top + 3),
            AutoSize = true,
            Checked = _settings.Appearance.EnableSemanticColorAssist
        };

        groupCustom.Controls.Add(btnReset);
        groupCustom.Controls.Add(enableColorAssistCheckBox);

        top += 34;
        var fileListColorFieldListBox = new ListBox
        {
            Location = new Point(12, top),
            Size = new Size(255, 120),
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = 22,
            IntegralHeight = false
        };
        fileListColorFieldListBox.Items.AddRange(ColorFieldItems.Select(x => x.DisplayName).ToArray());
        int fileListColorListHeight = (fileListColorFieldListBox.ItemHeight * fileListColorFieldListBox.Items.Count) + 10;
        fileListColorFieldListBox.Size = new Size(255, fileListColorListHeight);
        groupCustom.Controls.Add(fileListColorFieldListBox);

        int adjX = 278;
        var fileListColorCurrentPreviewPanel = new Panel
        {
            Location = new Point(adjX, top),
            Size = new Size(148, 36),
            BorderStyle = BorderStyle.FixedSingle
        };

        var fileListColorPickerButton = new Button
        {
            Text = "色選択...",
            Location = new Point(adjX, top + 42),
            Size = new Size(146, 28)
        };

        var lblHex = new Label
        {
            Text = "HEX:",
            Location = new Point(adjX, top + 78),
            Size = new Size(40, 20),
            TextAlign = ContentAlignment.MiddleRight
        };
        var fileListColorHexTextBox = new TextBox
        {
            Location = new Point(adjX + 44, top + 75),
            Size = new Size(102, 24)
        };

        var lblR = new Label
        {
            Text = "R:",
            Location = new Point(adjX, top + 108),
            Size = new Size(40, 20),
            TextAlign = ContentAlignment.MiddleRight
        };
        var fileListColorRedBox = new NumericUpDown
        {
            Location = new Point(adjX + 44, top + 105),
            Size = new Size(102, 24),
            Minimum = 0,
            Maximum = 255
        };

        var lblG = new Label
        {
            Text = "G:",
            Location = new Point(adjX, top + 138),
            Size = new Size(40, 20),
            TextAlign = ContentAlignment.MiddleRight
        };
        var fileListColorGreenBox = new NumericUpDown
        {
            Location = new Point(adjX + 44, top + 135),
            Size = new Size(102, 24),
            Minimum = 0,
            Maximum = 255
        };

        var lblB = new Label
        {
            Text = "B:",
            Location = new Point(adjX, top + 168),
            Size = new Size(40, 20),
            TextAlign = ContentAlignment.MiddleRight
        };
        var fileListColorBlueBox = new NumericUpDown
        {
            Location = new Point(adjX + 44, top + 165),
            Size = new Size(102, 24),
            Minimum = 0,
            Maximum = 255
        };

        groupCustom.Controls.Add(fileListColorCurrentPreviewPanel);
        groupCustom.Controls.Add(fileListColorPickerButton);
        groupCustom.Controls.Add(lblHex);
        groupCustom.Controls.Add(fileListColorHexTextBox);
        groupCustom.Controls.Add(lblR);
        groupCustom.Controls.Add(fileListColorRedBox);
        groupCustom.Controls.Add(lblG);
        groupCustom.Controls.Add(fileListColorGreenBox);
        groupCustom.Controls.Add(lblB);
        groupCustom.Controls.Add(fileListColorBlueBox);

        top += fileListColorListHeight;
        var warningLabelLocal = new Label
        {
            Location = new Point(12, top),
            Size = new Size(370, 24),
            Font = new Font(page.Font, FontStyle.Bold)
        };
        groupCustom.Controls.Add(warningLabelLocal);

        int colorGroupBottomPadding = 16;
        groupCustom.ClientSize = new Size(
            groupCustom.ClientSize.Width,
            warningLabelLocal.Bottom + colorGroupBottomPadding);
        groupPreview.Height = groupCustom.Height;
        if (compactLayout)
            groupPreview.Location = new Point(8, groupCustom.Bottom + 12);
        page.AutoScrollMinSize = new Size(0, groupPreview.Bottom + 12);

        var fileListColorPreviewPanel = new ListView
        {
            Location = new Point(10, 20),
            Size = new Size(472, 220),
            View = View.Details,
            FullRowSelect = true,
            HeaderStyle = ColumnHeaderStyle.None,
            OwnerDraw = true,
            MultiSelect = false
        };
        fileListColorPreviewPanel.Columns.Add("Name", 468);

        var previewItems = new[]
        {
            new ListViewItem("normal.txt") { Tag = "normal" },
            new ListViewItem("folder <DIR>") { Tag = "directory" },
            new ListViewItem("readonly.txt") { Tag = "readonly" },
            new ListViewItem("hidden.txt") { Tag = "hidden" },
            new ListViewItem("system.dat") { Tag = "system" },
            new ListViewItem("marked.png") { Tag = "marked" },
            new ListViewItem("selected-file.txt") { Tag = "selected" },
            new ListViewItem("selected-folder <DIR>") { Tag = "selected-directory" }
        };
        fileListColorPreviewPanel.Items.AddRange(previewItems);
        groupPreview.Controls.Add(fileListColorPreviewPanel);
        int functionPreviewTop = fileListColorPreviewPanel.Bottom - 1;
        var functionPreviewPanel = new Panel
        {
            Location = new Point(10, functionPreviewTop),
            Size = new Size(472, 24),
            BorderStyle = BorderStyle.None
        };
        string[] functionSampleLabels = { "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10" };
        int functionLabelX = 8;
        FunctionPreviewPalette functionPalette = _functionPreviewPalette = ResolveFunctionPreviewPalette();
        foreach (string sampleLabel in functionSampleLabels)
        {
            int sampleWidth = sampleLabel.Length >= 3 ? 44 : 38;
            var sample = new Label
            {
                Text = sampleLabel,
                Location = new Point(functionLabelX, 2),
                Size = new Size(sampleWidth, 20),
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = functionPalette.ButtonBackColor,
                ForeColor = functionPalette.ButtonForeColor
            };
            sample.Paint += (_, e) =>
            {
                FunctionPreviewPalette currentPalette = _functionPreviewPalette;
                Color borderColor = BlendColors(sample.BackColor, currentPalette.PanelBackColor, 0.22);
                using var pen = new Pen(borderColor);
                e.Graphics.DrawRectangle(pen, 0, 0, sample.Width - 1, sample.Height - 1);
            };
            functionPreviewPanel.Controls.Add(sample);
            functionLabelX += sampleWidth + 5;
        }

        groupPreview.Controls.Add(functionPreviewPanel);

        fileListColorFieldListBox.DrawItem += FileListColorFieldListBox_DrawItem;
        fileListColorFieldListBox.SelectedIndexChanged += (s, e) => UpdateColorTabUiFromModel();

        fileListColorHexTextBox.TextChanged += FileListColorHexTextBox_TextChanged;
        fileListColorRedBox.ValueChanged += FileListColorRgbBox_ValueChanged;
        fileListColorGreenBox.ValueChanged += FileListColorRgbBox_ValueChanged;
        fileListColorBlueBox.ValueChanged += FileListColorRgbBox_ValueChanged;

        fileListColorPickerButton.Click += FileListColorPickerButton_Click;

        btnRegister.Click += RegisterPresetButton_Click;
        deleteColorPresetButton.Click += DeletePresetButton_Click;
        btnReset.Click += ResetPresetButton_Click;

        enableColorAssistCheckBox.CheckedChanged += (s, e) =>
        {
            if (_suppressColorUiEvents) return;
            _settings.Appearance.EnableSemanticColorAssist = enableColorAssistCheckBox.Checked;
            UpdatePreview();
        };

        colorThemeCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_suppressColorUiEvents || _updatingColorFromUi || colorThemeCombo.SelectedIndex < 0) return;
            ApplySelectedColorPresetToEditor(forceRefresh: true);
        };
        fileListColorPreviewPanel.DrawSubItem += PreviewListView_DrawSubItem;
        fileListColorPreviewPanel.SelectedIndexChanged += (s, e) => fileListColorPreviewPanel.Invalidate();

        return new ColorTabResult
        {
            EnableColorAssistCheckBox = enableColorAssistCheckBox,
            ColorThemeCombo = colorThemeCombo,
            DeleteColorPresetButton = deleteColorPresetButton,
            FileListColorFieldListBox = fileListColorFieldListBox,
            FileListColorHexTextBox = fileListColorHexTextBox,
            FileListColorRedBox = fileListColorRedBox,
            FileListColorGreenBox = fileListColorGreenBox,
            FileListColorBlueBox = fileListColorBlueBox,
            FileListColorPickerButton = fileListColorPickerButton,
            FileListColorCurrentPreviewPanel = fileListColorCurrentPreviewPanel,
            FileListColorPreviewPanel = fileListColorPreviewPanel,
            FileListColorWarningLabel = warningLabelLocal,
            FunctionBarPreviewPanel = functionPreviewPanel
        };
    }

    private static Panel CreateColorPreview(int x, int y, Color color)
    {
        return new Panel
        {
            Location = new Point(x, y),
            Size = new Size(36, 22),
            BackColor = color,
            BorderStyle = BorderStyle.FixedSingle
        };
    }

    private static Color TryLoadColor(string? hex, Color fallback)
        => UiThemeResolver.TryParseColor(hex) ?? fallback;

    private static Color BlendColors(Color baseColor, Color targetColor, double targetWeight)
    {
        double clampedWeight = Math.Clamp(targetWeight, 0.0, 1.0);
        double sourceWeight = 1.0 - clampedWeight;
        int r = (int)Math.Round((baseColor.R * sourceWeight) + (targetColor.R * clampedWeight));
        int g = (int)Math.Round((baseColor.G * sourceWeight) + (targetColor.G * clampedWeight));
        int b = (int)Math.Round((baseColor.B * sourceWeight) + (targetColor.B * clampedWeight));
        return Color.FromArgb(r, g, b);
    }

    private AppSettings BuildColorTabPreviewSettings()
    {
        var previewSettings = _settings.Clone();
        if (_embeddedInputAssignmentView != null)
        {
            previewSettings.Input.FunctionKeyProfile = _embeddedInputAssignmentView.SelectedProfileValue;
        }
        bool enableColorAssist = _enableColorAssistCheckBox != null
            ? _enableColorAssistCheckBox.Checked
            : _settings.Appearance.EnableSemanticColorAssist;
        previewSettings.Appearance.EnableSemanticColorAssist = enableColorAssist;
        string selectedColorKey = SelectedColorPresetKey;
        if (string.Equals(selectedColorKey, FileListColorResolver.AutoColorSelectionKey, StringComparison.OrdinalIgnoreCase))
        {
            previewSettings.Appearance.ColorSelectionMode = AppearanceSettings.AutoColorSelectionMode;
            previewSettings.Appearance.ExplicitColorPresetKey = null;
            previewSettings.Appearance.ColorTheme = FileListColorResolver.ResolveInputProfileDefaultPresetKey(previewSettings.Input.FunctionKeyProfile);
        }
        else
        {
            previewSettings.Appearance.ColorSelectionMode = AppearanceSettings.ExplicitColorSelectionMode;
            previewSettings.Appearance.ExplicitColorPresetKey = FileListColorResolver.CanonicalizePresetKey(selectedColorKey);
            previewSettings.Appearance.ColorTheme = previewSettings.Appearance.ExplicitColorPresetKey;
            previewSettings.Appearance.UseCustomFileListColors = _fileListCustomColorsEnabledForSave;
        }
        return previewSettings;
    }

    private sealed record FunctionPreviewPalette(
        Color PanelBackColor,
        Color ButtonBackColor,
        Color ButtonForeColor,
        Color ButtonBorderColor);

    private (Color ButtonBackColor, Color ButtonForeColor, Color ButtonBorderColor) ResolveDarkStandardFunctionPreviewColors(
        string presetKey,
        FileListColorResolver.ResolvedColors resolved)
    {
        presetKey = FileListColorResolver.CanonicalizePresetKey(presetKey);

        if (string.Equals(presetKey, "Slate", StringComparison.OrdinalIgnoreCase))
        {
            Color buttonBack = BlendColors(resolved.Background, resolved.Directory, 0.42);
            Color buttonFore = FileListColorResolver.GetContrastRatio(buttonBack, resolved.NormalFile)
                >= FileListColorResolver.GetContrastRatio(buttonBack, Color.White)
                ? resolved.NormalFile
                : Color.White;
            return (buttonBack, buttonFore, resolved.Directory);
        }

        if (string.Equals(presetKey, "Violet", StringComparison.OrdinalIgnoreCase))
        {
            Color buttonBack = BlendColors(resolved.Background, resolved.Directory, 0.44);
            Color buttonFore = FileListColorResolver.GetContrastRatio(buttonBack, resolved.NormalFile)
                >= FileListColorResolver.GetContrastRatio(buttonBack, Color.White)
                ? resolved.NormalFile
                : Color.White;
            return (buttonBack, buttonFore, resolved.Directory);
        }

        if (string.Equals(presetKey, "Sepia", StringComparison.OrdinalIgnoreCase))
        {
            Color buttonBack = BlendColors(resolved.Background, resolved.Directory, 0.46);
            Color buttonFore = FileListColorResolver.GetContrastRatio(buttonBack, resolved.NormalFile)
                >= FileListColorResolver.GetContrastRatio(buttonBack, Color.White)
                ? resolved.NormalFile
                : Color.White;
            return (buttonBack, buttonFore, resolved.Directory);
        }

        if (string.Equals(presetKey, "Mono Dark", StringComparison.OrdinalIgnoreCase))
        {
            Color buttonBack = BlendColors(resolved.Background, resolved.Directory, 0.40);
            Color buttonFore = FileListColorResolver.GetContrastRatio(buttonBack, resolved.NormalFile)
                >= FileListColorResolver.GetContrastRatio(buttonBack, Color.White)
                ? resolved.NormalFile
                : Color.White;
            return (buttonBack, buttonFore, resolved.Directory);
        }

        if (string.Equals(presetKey, "Cyber", StringComparison.OrdinalIgnoreCase))
        {
            Color buttonBack = BlendColors(resolved.Background, resolved.Directory, 0.52);
            Color buttonFore = FileListColorResolver.GetContrastRatio(buttonBack, resolved.NormalFile)
                >= FileListColorResolver.GetContrastRatio(buttonBack, Color.White)
                ? resolved.NormalFile
                : Color.White;
            return (buttonBack, buttonFore, resolved.Directory);
        }

        if (string.Equals(presetKey, "Green", StringComparison.OrdinalIgnoreCase))
        {
            Color buttonBack = BlendColors(resolved.Background, resolved.Directory, 0.36);
            Color buttonFore = FileListColorResolver.GetContrastRatio(buttonBack, resolved.NormalFile)
                >= FileListColorResolver.GetContrastRatio(buttonBack, Color.White)
                ? resolved.NormalFile
                : Color.White;
            return (buttonBack, buttonFore, resolved.Directory);
        }

        if (string.Equals(presetKey, "Amber", StringComparison.OrdinalIgnoreCase))
        {
            Color buttonBack = BlendColors(resolved.Background, resolved.Directory, 0.38);
            Color buttonFore = FileListColorResolver.GetContrastRatio(buttonBack, resolved.NormalFile)
                >= FileListColorResolver.GetContrastRatio(buttonBack, Color.White)
                ? resolved.NormalFile
                : Color.White;
            return (buttonBack, buttonFore, resolved.Directory);
        }

        return (
            Color.FromArgb(60, 120, 180),
            Color.FromArgb(220, 238, 255),
            Color.FromArgb(70, 100, 120));
    }

    private FunctionPreviewPalette ResolveFunctionPreviewPalette()
    {
        return ResolveFunctionPreviewPalette(BuildColorTabPreviewSettings());
    }

    private FunctionPreviewPalette ResolveFunctionPreviewPalette(AppSettings previewSettings)
    {
        var resolved = FileListColorResolver.ResolveColors(previewSettings);
        string themeNormalized = FileListColorResolver.NormalizeCoreTheme(previewSettings.Appearance.ColorTheme, previewSettings);
        bool isLightTheme = themeNormalized == "Light";
        string effectivePresetKey = FileListColorResolver.ResolveEffectiveColorPresetKey(previewSettings);

        Color? customBackColor;
        Color? customForeColor;
        if (FileListColorResolver.IsAutoColorSelection(previewSettings))
        {
            AutoProfileColorSettings? autoColors = previewSettings.Appearance.GetAutoProfileColors(previewSettings.Input.FunctionKeyProfile);
            customBackColor = UiThemeResolver.TryParseColor(autoColors?.CustomFunctionBarBackColor);
            customForeColor = UiThemeResolver.TryParseColor(autoColors?.CustomFunctionBarForeColor);
        }
        else
        {
            customBackColor = UiThemeResolver.TryParseColor(previewSettings.Appearance.CustomFunctionBarBackColor);
            customForeColor = UiThemeResolver.TryParseColor(previewSettings.Appearance.CustomFunctionBarForeColor);
        }
        bool hasCustomFunctionBarColors = customBackColor.HasValue || customForeColor.HasValue;

        if (hasCustomFunctionBarColors)
        {
            FunctionPreviewPalette defaults = ResolveDefaultFunctionPreviewPalette(previewSettings);
            Color buttonBack = customBackColor ?? defaults.ButtonBackColor;
            Color buttonFore = customForeColor ?? defaults.ButtonForeColor;
            Color panelBack = defaults.PanelBackColor;
            Color borderColor = isLightTheme ? Color.FromArgb(200, 200, 200) : Color.FromArgb(70, 100, 120);
            return new FunctionPreviewPalette(panelBack, buttonBack, buttonFore, borderColor);
        }

        return ResolveDefaultFunctionPreviewPalette(previewSettings);
    }

    private FunctionPreviewPalette ResolveDefaultFunctionPreviewPalette(AppSettings previewSettings)
    {
        if (previewSettings.Appearance == null)
        {
            return new FunctionPreviewPalette(Color.Black, Color.Gray, Color.White, Color.Black);
        }
        var resolved = FileListColorResolver.ResolveColors(previewSettings);
        string effectivePresetKey = FileListColorResolver.ResolveEffectiveColorPresetKey(previewSettings);
        string themeNormalized = FileListColorResolver.NormalizeCoreTheme(effectivePresetKey, previewSettings);
        bool isLightTheme = themeNormalized == "Light";
        bool isWinFdCompatible = string.Equals(effectivePresetKey, "WinFdCompatible", StringComparison.OrdinalIgnoreCase);

        Color accentColor = resolved.Directory;

        if (isWinFdCompatible &&
            !isLightTheme &&
            string.Equals(effectivePresetKey, "WinFdCompatible", StringComparison.OrdinalIgnoreCase))
        {
            FunctionBarColorPalette palette = FunctionBarColorResolver.ResolveFdCompatibleDarkDefault(resolved.Background, resolved.Directory);
            return new FunctionPreviewPalette(
                palette.BackColor,
                palette.EnabledBackColor,
                palette.EnabledTextColor,
                palette.BorderColor);
        }

        if (isWinFdCompatible)
        {
            if (isLightTheme)
            {
                Color panelBack = Color.FromArgb(235, 235, 235);
                Color buttonBack = BlendColors(Color.White, accentColor, 0.25);
                if (FileListColorResolver.GetRelativeLuminance(buttonBack) < 0.6)
                {
                    buttonBack = Color.FromArgb(200, 240, 240);
                }

                return new FunctionPreviewPalette(
                    panelBack,
                    buttonBack,
                    Color.Black,
                    Color.FromArgb(200, 200, 200));
            }

            Color darkPanelBack = resolved.Background;
            Color darkButtonBack = accentColor;
            if (FileListColorResolver.GetRelativeLuminance(darkButtonBack) < 0.25)
            {
                darkButtonBack = BlendColors(darkButtonBack, Color.White, 0.5);
            }

            return new FunctionPreviewPalette(
                darkPanelBack,
                darkButtonBack,
                Color.Black,
                darkPanelBack);
        }

        if (isLightTheme)
        {
            return new FunctionPreviewPalette(
                resolved.Background,
                Color.FromArgb(228, 228, 228),
                Color.FromArgb(32, 32, 32),
                Color.FromArgb(198, 198, 198));
        }

        (Color previewButtonBack, Color previewButtonFore, Color previewButtonBorder) = ResolveDarkStandardFunctionPreviewColors(effectivePresetKey, resolved);
        return new FunctionPreviewPalette(
            resolved.Background,
            previewButtonBack,
            previewButtonFore,
            previewButtonBorder);
    }

    private void InitializeColorTabState()
    {
        _suppressColorUiEvents = true;
        _updatingColorFromUi = true;
        try
        {
            ReloadPresetsCombo();
            _enableColorAssistCheckBox.Checked = _settings.Appearance.EnableSemanticColorAssist;
            if (_fileListColorFieldListBox.Items.Count > 0)
            {
                _fileListColorFieldListBox.SelectedIndex = 0;
            }
        }
        finally
        {
            _updatingColorFromUi = false;
            _suppressColorUiEvents = false;
        }

        UpdateDeleteButtonState();
        UpdateColorTabUiFromModel();
        UpdatePreview();
    }

    private void FileListColorFieldListBox_DrawItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= ColorFieldItems.Length) return;
        e.DrawBackground();

        var item = ColorFieldItems[e.Index];
        int boxSize = e.Bounds.Height - 4;
        Color[]? swatches = _fieldSwatchColors;
        if (swatches != null && e.Index < swatches.Length)
        {
            Rectangle colorBox = new Rectangle(e.Bounds.X + 2, e.Bounds.Y + 2, boxSize, boxSize);
            using (var brush = new SolidBrush(swatches[e.Index]))
            {
                e.Graphics.FillRectangle(brush, colorBox);
            }
            using (var pen = new Pen(Color.FromArgb(128, 128, 128)))
            {
                e.Graphics.DrawRectangle(pen, colorBox);
            }
        }

        var font = e.Font ?? SystemFonts.DefaultFont;
        var textBrush = (e.State & DrawItemState.Selected) == DrawItemState.Selected
            ? SystemBrushes.HighlightText
            : SystemBrushes.ControlText;

        e.Graphics.DrawString(item.DisplayName, font, textBrush, e.Bounds.X + boxSize + 6, e.Bounds.Y + 2);
        e.DrawFocusRectangle();
    }

    private Color GetCurrentFieldColor(ColorFieldItem item)
    {
        if (item.IsFunctionColor)
        {
            return GetFunctionFieldColor(item.PropertyName);
        }

        CustomFileListColorSettings? customColors = GetCurrentCustomFileListColors();
        string? hex = customColors == null ? null : GetPropertyValue(customColors, item.PropertyName);
        if (FileListColorResolver.ParseHexColor(hex) is Color c)
        {
            return c;
        }

        AppSettings previewSettings = BuildColorTabPreviewSettings();
        var defaultColors = FileListColorResolver.ResolvePresetColors(
            FileListColorResolver.ResolveEffectiveColorPresetKey(previewSettings),
            previewSettings.Appearance.CustomFileListColorPresets);
        return item.PropertyName switch
        {
            nameof(CustomFileListColorSettings.Background) => defaultColors.Background,
            nameof(CustomFileListColorSettings.NormalFile) => defaultColors.NormalFile,
            nameof(CustomFileListColorSettings.Directory) => defaultColors.Directory,
            nameof(CustomFileListColorSettings.ReadOnly) => defaultColors.ReadOnly,
            nameof(CustomFileListColorSettings.Hidden) => defaultColors.Hidden,
            nameof(CustomFileListColorSettings.System) => defaultColors.System,
            nameof(CustomFileListColorSettings.Marked) => defaultColors.Marked,
            nameof(CustomFileListColorSettings.SelectedBackground) => defaultColors.SelectedBackground,
            nameof(CustomFileListColorSettings.SelectedForeground) => defaultColors.SelectedForeground,
            nameof(CustomFileListColorSettings.StatusNormal) => defaultColors.StatusNormal,
            nameof(CustomFileListColorSettings.StatusResult) => defaultColors.StatusResult,
            nameof(CustomFileListColorSettings.StatusError) => defaultColors.StatusError,
            _ => Color.White
        };
    }

    private Color GetFunctionFieldColor(string propertyName)
    {
        FunctionPreviewPalette palette = ResolveDefaultFunctionPreviewPalette(BuildColorTabPreviewSettings());
        AutoProfileColorSettings? autoColors = GetCurrentAutoProfileColors();
        string? customColor = propertyName == nameof(AppearanceSettings.CustomFunctionBarBackColor)
            ? autoColors?.CustomFunctionBarBackColor ?? (!IsCurrentAutoColorSelection() ? _settings.Appearance.CustomFunctionBarBackColor : null)
            : propertyName == nameof(AppearanceSettings.CustomFunctionBarForeColor)
                ? autoColors?.CustomFunctionBarForeColor ?? (!IsCurrentAutoColorSelection() ? _settings.Appearance.CustomFunctionBarForeColor : null)
                : null;
        return propertyName switch
        {
            nameof(AppearanceSettings.CustomFunctionBarBackColor) =>
                UiThemeResolver.TryParseColor(customColor) ?? palette.ButtonBackColor,
            nameof(AppearanceSettings.CustomFunctionBarForeColor) =>
                UiThemeResolver.TryParseColor(customColor) ?? palette.ButtonForeColor,
            _ => palette.ButtonBackColor
        };
    }

    private static string? GetPropertyValue(CustomFileListColorSettings target, string propertyName)
    {
        return target.GetType().GetProperty(propertyName)?.GetValue(target) as string;
    }

    private static void SetPropertyValue(CustomFileListColorSettings target, string propertyName, string? value)
    {
        target.GetType().GetProperty(propertyName)?.SetValue(target, value);
    }

    private CustomFileListColorSettings GetCurrentFileListColorsForPreset()
    {
        AutoProfileColorSettings? autoColors = GetCurrentAutoProfileColors();
        if (autoColors == null)
        {
            return _settings.Appearance.CustomFileListColors.Clone();
        }

        if (autoColors.UseCustomFileListColors)
        {
            return autoColors.FileListColors.Clone();
        }

        var resolved = FileListColorResolver.ResolvePresetColors(
            FileListColorResolver.ResolveInputProfileDefaultPresetKey(GetCurrentInputProfileValue()),
            _settings.Appearance.CustomFileListColorPresets);
        return new CustomFileListColorSettings
        {
            Background = FileListColorResolver.ToHexColor(resolved.Background),
            NormalFile = FileListColorResolver.ToHexColor(resolved.NormalFile),
            Directory = FileListColorResolver.ToHexColor(resolved.Directory),
            ReadOnly = FileListColorResolver.ToHexColor(resolved.ReadOnly),
            Hidden = FileListColorResolver.ToHexColor(resolved.Hidden),
            System = FileListColorResolver.ToHexColor(resolved.System),
            Marked = FileListColorResolver.ToHexColor(resolved.Marked),
            SelectedBackground = FileListColorResolver.ToHexColor(resolved.SelectedBackground),
            SelectedForeground = FileListColorResolver.ToHexColor(resolved.SelectedForeground),
            StatusNormal = FileListColorResolver.ToHexColor(resolved.StatusNormal),
            StatusResult = FileListColorResolver.ToHexColor(resolved.StatusResult),
            StatusError = FileListColorResolver.ToHexColor(resolved.StatusError)
        };
    }

    private void SetCurrentFieldColor(ColorFieldItem item, Color color)
    {
        if (item.IsFunctionColor)
        {
            AutoProfileColorSettings? autoFunctionColors = IsCurrentAutoColorSelection()
                ? _settings.Appearance.GetOrCreateAutoProfileColors(GetCurrentInputProfileValue())
                : null;
            if (item.PropertyName == nameof(AppearanceSettings.CustomFunctionBarBackColor))
            {
                if (autoFunctionColors != null)
                {
                    autoFunctionColors.CustomFunctionBarBackColor = UiThemeResolver.ToHexString(color);
                }
                else
                {
                    _settings.Appearance.CustomFunctionBarBackColor = UiThemeResolver.ToHexString(color);
                }
            }
            else if (item.PropertyName == nameof(AppearanceSettings.CustomFunctionBarForeColor))
            {
                if (autoFunctionColors != null)
                {
                    autoFunctionColors.CustomFunctionBarForeColor = UiThemeResolver.ToHexString(color);
                }
                else
                {
                    _settings.Appearance.CustomFunctionBarForeColor = UiThemeResolver.ToHexString(color);
                }
            }
            return;
        }

        CustomFileListColorSettings customColors = GetOrCreateCurrentCustomFileListColors();
        SetPropertyValue(customColors, item.PropertyName, FileListColorResolver.ToHexColor(color));
        AutoProfileColorSettings? autoColors = GetCurrentAutoProfileColors();
        if (autoColors != null)
        {
            autoColors.UseCustomFileListColors = true;
        }
    }

    private void ReloadPresetsCombo(string? selectPresetKey = null)
    {
        if (_colorThemeCombo == null)
        {
            return;
        }

        string target = selectPresetKey ?? (IsCurrentAutoColorSelection()
            ? FileListColorResolver.AutoColorSelectionKey
            : _settings.Appearance.ExplicitColorPresetKey ?? _settings.Appearance.ColorTheme);
        target = FileListColorResolver.CanonicalizePresetKey(target);

        bool prevSuppress = _suppressColorUiEvents;
        bool prevUpdating = _updatingColorFromUi;
        _suppressColorUiEvents = true;
        _updatingColorFromUi = true;
        _colorThemeCombo.BeginUpdate();
        try
        {
            _colorThemeCombo.Items.Clear();
            _colorThemeCombo.Items.Add(new ColorPresetOption(
                FileListColorResolver.AutoColorSelectionKey,
                GetColorPresetDisplayName(FileListColorResolver.AutoColorSelectionKey)));

            foreach (var key in FileListColorResolver.BuiltInPresetKeys)
            {
                _colorThemeCombo.Items.Add(new ColorPresetOption(key, GetColorPresetDisplayName(key)));
            }

            foreach (var preset in _settings.Appearance.CustomFileListColorPresets)
            {
                string key = FileListColorResolver.MakeUserPresetKey(preset.Name);
                _colorThemeCombo.Items.Add(new ColorPresetOption(key, GetColorPresetDisplayName(key)));
            }

            int idx = _colorThemeCombo.Items.Cast<object>()
                .Select((item, index) => (item, index))
                .Where(pair => pair.item is ColorPresetOption)
                .Select(pair => ((ColorPresetOption)pair.item, pair.index))
                .Where(pair => string.Equals(pair.Item1.Key, target, StringComparison.OrdinalIgnoreCase))
                .Select(pair => pair.index)
                .DefaultIfEmpty(-1)
                .First();
            _colorThemeCombo.SelectedIndex = idx >= 0 ? idx : 0;
        }
        finally
        {
            _colorThemeCombo.EndUpdate();
            _updatingColorFromUi = prevUpdating;
            _suppressColorUiEvents = prevSuppress;
        }
        UpdateDeleteButtonState();
    }

    private void UpdateDeleteButtonState()
    {
        string current = SelectedColorPresetKey;
        _deleteColorPresetButton.Enabled = FileListColorResolver.TryGetUserPresetName(current, out _);
    }

    private void ApplyDefaultFunctionColorsFromCurrentTheme()
    {
        if (_settings?.Appearance == null)
        {
            return;
        }
        if (FileListColorResolver.IsAutoColorSelection(_settings))
        {
            return;
        }
        string theme = FileListColorResolver.ResolveEffectiveColorPresetKey(_settings);
        if (string.Equals(theme, "MidFdStandard", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(theme, "WinFdCompatible", StringComparison.OrdinalIgnoreCase))
        {
            _settings.Appearance.CustomFunctionBarBackColor = null;
            _settings.Appearance.CustomFunctionBarForeColor = null;
            return;
        }

        FunctionPreviewPalette palette = ResolveDefaultFunctionPreviewPalette(BuildColorTabPreviewSettings());
        _settings.Appearance.CustomFunctionBarBackColor = UiThemeResolver.ToHexString(palette.ButtonBackColor);
        _settings.Appearance.CustomFunctionBarForeColor = UiThemeResolver.ToHexString(palette.ButtonForeColor);
    }

    private void ApplySelectedColorPresetToEditor(bool forceRefresh = true)
    {
        if (_suppressColorUiEvents || _colorThemeCombo == null) return;

        string presetKey = SelectedColorPresetKey;
        if (string.Equals(presetKey, FileListColorResolver.AutoColorSelectionKey, StringComparison.OrdinalIgnoreCase))
        {
            _settings.Appearance.ColorSelectionMode = AppearanceSettings.AutoColorSelectionMode;
            _settings.Appearance.ExplicitColorPresetKey = null;
            _fileListCustomColorsEnabledForSave = GetCurrentAutoProfileColors()?.UseCustomFileListColors == true;
            UpdateDeleteButtonState();
            UpdateColorTabUiFromModel();
            UpdatePreview();

            if (forceRefresh)
            {
                ForceRefreshColorTabControls();
            }
            return;
        }

        _settings.Appearance.ColorSelectionMode = AppearanceSettings.ExplicitColorSelectionMode;
        _settings.Appearance.ExplicitColorPresetKey = FileListColorResolver.CanonicalizePresetKey(presetKey);
        _settings.Appearance.ColorTheme = _settings.Appearance.ExplicitColorPresetKey;
        _fileListCustomColorsEnabledForSave = false;

        var resolved = FileListColorResolver.ResolvePresetColors(presetKey, _settings.Appearance.CustomFileListColorPresets);

        _settings.Appearance.CustomFileListColors.Background = FileListColorResolver.ToHexColor(resolved.Background);
        _settings.Appearance.CustomFileListColors.NormalFile = FileListColorResolver.ToHexColor(resolved.NormalFile);
        _settings.Appearance.CustomFileListColors.Directory = FileListColorResolver.ToHexColor(resolved.Directory);
        _settings.Appearance.CustomFileListColors.ReadOnly = FileListColorResolver.ToHexColor(resolved.ReadOnly);
        _settings.Appearance.CustomFileListColors.Hidden = FileListColorResolver.ToHexColor(resolved.Hidden);
        _settings.Appearance.CustomFileListColors.System = FileListColorResolver.ToHexColor(resolved.System);
        _settings.Appearance.CustomFileListColors.Marked = FileListColorResolver.ToHexColor(resolved.Marked);
        _settings.Appearance.CustomFileListColors.SelectedBackground = FileListColorResolver.ToHexColor(resolved.SelectedBackground);
        _settings.Appearance.CustomFileListColors.SelectedForeground = FileListColorResolver.ToHexColor(resolved.SelectedForeground);
        _settings.Appearance.CustomFileListColors.StatusNormal = FileListColorResolver.ToHexColor(resolved.StatusNormal);
        _settings.Appearance.CustomFileListColors.StatusResult = FileListColorResolver.ToHexColor(resolved.StatusResult);
        _settings.Appearance.CustomFileListColors.StatusError = FileListColorResolver.ToHexColor(resolved.StatusError);
        ApplyDefaultFunctionColorsFromCurrentTheme();

        UpdateDeleteButtonState();
        UpdateColorTabUiFromModel();
        UpdatePreview();

        if (forceRefresh)
        {
            ForceRefreshColorTabControls();
        }
    }

    private void ForceRefreshColorTabControls()
    {
        _fileListColorFieldListBox?.Invalidate();
        _fileListColorCurrentPreviewPanel?.Invalidate();
        _fileListColorPreviewPanel?.Invalidate();
        _fileListColorWarningLabel?.Invalidate();
    }

    private void UpdateColorTabUiFromModel()
    {
        if (_suppressColorUiEvents || _fileListColorFieldListBox == null)
        {
            return;
        }
        if (_fileListColorFieldListBox.SelectedIndex < 0) return;
        var item = ColorFieldItems[_fileListColorFieldListBox.SelectedIndex];
        Color color = GetCurrentFieldColor(item);

        _updatingColorFromUi = true;
        _fileListColorHexTextBox.Text = FileListColorResolver.ToHexColor(color);
        _fileListColorRedBox.Value = color.R;
        _fileListColorGreenBox.Value = color.G;
        _fileListColorBlueBox.Value = color.B;
        _fileListColorCurrentPreviewPanel.BackColor = color;
        _updatingColorFromUi = false;
    }

    private void FileListColorHexTextBox_TextChanged(object? sender, EventArgs e)
    {
        if (_suppressColorUiEvents || _updatingColorFromUi) return;
        if (_fileListColorFieldListBox.SelectedIndex < 0) return;

        string hexText = _fileListColorHexTextBox.Text.Trim();
        Color? color = FileListColorResolver.ParseHexColor(hexText);
        if (color == null) return;

        var item = ColorFieldItems[_fileListColorFieldListBox.SelectedIndex];

        _updatingColorFromUi = true;
        _fileListColorRedBox.Value = color.Value.R;
        _fileListColorGreenBox.Value = color.Value.G;
        _fileListColorBlueBox.Value = color.Value.B;
        _fileListColorCurrentPreviewPanel.BackColor = color.Value;
        _updatingColorFromUi = false;

        SetCurrentFieldColor(item, color.Value);
        _fileListCustomColorsEnabledForSave = true;
        _fileListColorFieldListBox.Invalidate();
        UpdatePreview();
    }

    private void FileListColorRgbBox_ValueChanged(object? sender, EventArgs e)
    {
        if (_suppressColorUiEvents || _updatingColorFromUi) return;
        if (_fileListColorFieldListBox.SelectedIndex < 0) return;

        Color color = Color.FromArgb(
            (int)_fileListColorRedBox.Value,
            (int)_fileListColorGreenBox.Value,
            (int)_fileListColorBlueBox.Value
        );

        var item = ColorFieldItems[_fileListColorFieldListBox.SelectedIndex];

        _updatingColorFromUi = true;
        _fileListColorHexTextBox.Text = FileListColorResolver.ToHexColor(color);
        _fileListColorCurrentPreviewPanel.BackColor = color;
        _updatingColorFromUi = false;

        SetCurrentFieldColor(item, color);
        _fileListCustomColorsEnabledForSave = true;
        _fileListColorFieldListBox.Invalidate();
        UpdatePreview();
    }

    private void FileListColorPickerButton_Click(object? sender, EventArgs e)
    {
        if (_suppressColorUiEvents)
        {
            return;
        }
        if (_fileListColorFieldListBox.SelectedIndex < 0) return;
        var item = ColorFieldItems[_fileListColorFieldListBox.SelectedIndex];
        Color curColor = GetCurrentFieldColor(item);

        using var cd = new ColorDialog
        {
            Color = curColor,
            FullOpen = true
        };

        if (cd.ShowDialog(this) == DialogResult.OK)
        {
            _updatingColorFromUi = true;
            _fileListColorHexTextBox.Text = FileListColorResolver.ToHexColor(cd.Color);
            _fileListColorRedBox.Value = cd.Color.R;
            _fileListColorGreenBox.Value = cd.Color.G;
            _fileListColorBlueBox.Value = cd.Color.B;
            _fileListColorCurrentPreviewPanel.BackColor = cd.Color;
            _updatingColorFromUi = false;

            SetCurrentFieldColor(item, cd.Color);
            _fileListCustomColorsEnabledForSave = true;
            _fileListColorFieldListBox.Invalidate();
            UpdatePreview();
        }
    }

    private void RegisterPresetButton_Click(object? sender, EventArgs e)
    {
        if (_suppressColorUiEvents)
        {
            return;
        }

        string currentTheme = SelectedColorPresetKey;
        string? initialPresetName = null;
        FileListColorResolver.TryGetUserPresetName(currentTheme, out initialPresetName);

        var userPresetNames = _settings.Appearance.CustomFileListColorPresets
            .Select(p => p.Name)
            .ToList();

        using var dlg = new PresetSaveDialog(initialPresetName ?? "", userPresetNames);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        string targetName;
        bool isOverwrite = false;

        if (dlg.IsNewPreset)
        {
            targetName = dlg.NewPresetName;

            if (FileListColorResolver.IsBuiltInPreset(targetName))
            {
                MessageBox.Show(this, LocalizeSettingsText("組み込みプリセット名は使用できません。別名を指定してください。"), LocalizeSettingsText("エラー"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            if (_settings.Appearance.CustomFileListColorPresets.Any(p => string.Equals(p.Name, targetName, StringComparison.OrdinalIgnoreCase)))
            {
                isOverwrite = true;
            }
        }
        else
        {
            targetName = dlg.SelectedPresetName;
            isOverwrite = true;
        }

        string presetKey = FileListColorResolver.MakeUserPresetKey(targetName);

        if (isOverwrite)
        {
            var confirm = ShowColorPresetOverwriteConfirmationDialog(targetName);

            if (confirm != DialogResult.Yes) return;

            var target = _settings.Appearance.CustomFileListColorPresets.FirstOrDefault(p => string.Equals(p.Name, targetName, StringComparison.OrdinalIgnoreCase));
            if (target != null)
            {
                target.Colors = GetCurrentFileListColorsForPreset();
            }
            else
            {
                var newPreset = new CustomFileListColorPreset
                {
                    Name = targetName,
                    Colors = GetCurrentFileListColorsForPreset()
                };
                _settings.Appearance.CustomFileListColorPresets.Add(newPreset);
            }
        }
        else
        {
            var newPreset = new CustomFileListColorPreset
            {
                Name = targetName,
                Colors = GetCurrentFileListColorsForPreset()
            };
            _settings.Appearance.CustomFileListColorPresets.Add(newPreset);
        }

        _settings.Appearance.ColorTheme = presetKey;
        _fileListCustomColorsEnabledForSave = false;

        ReloadPresetsCombo(presetKey);
        ApplySelectedColorPresetToEditor(forceRefresh: true);
    }

    private DialogResult ShowColorPresetOverwriteConfirmationDialog(string targetName)
    {
        using (var form = new Form())
        {
            form.Text = LocalizeSettingsText("プリセット上書きの確認");
            form.FormBorderStyle = FormBorderStyle.FixedDialog;
            form.MaximizeBox = false;
            form.MinimizeBox = false;
            form.ShowInTaskbar = false;
            form.StartPosition = FormStartPosition.CenterParent;
            form.ClientSize = new Size(400, 140);

            var label = new Label
            {
                Text = FormatSettingsText("colorPreset.overwriteConfirm", targetName),
                Location = new Point(15, 20),
                Size = new Size(370, 50),
                TextAlign = ContentAlignment.MiddleLeft
            };

            var btnYes = new Button
            {
                Text = "はい(&Y)",
                DialogResult = DialogResult.Yes,
                Location = new Point(190, 90),
                Size = new Size(90, 30)
            };

            var btnNo = new Button
            {
                Text = "いいえ(&N)",
                DialogResult = DialogResult.No,
                Location = new Point(290, 90),
                Size = new Size(90, 30)
            };

            form.Controls.Add(label);
            form.Controls.Add(btnYes);
            form.Controls.Add(btnNo);

            LocalizeSettingsControls(form);

            form.AcceptButton = btnYes;
            form.CancelButton = btnNo;

            return form.ShowDialog(this);
        }
    }

    private DialogResult ShowColorPresetDeleteConfirmationDialog(string userName)
    {
        using (var form = new Form())
        {
            form.Text = LocalizeSettingsText("プリセット削除の確認");
            form.FormBorderStyle = FormBorderStyle.FixedDialog;
            form.MaximizeBox = false;
            form.MinimizeBox = false;
            form.ShowInTaskbar = false;
            form.StartPosition = FormStartPosition.CenterParent;
            form.ClientSize = new Size(400, 140);

            var label = new Label
            {
                Text = FormatSettingsText("colorPreset.deleteConfirm", userName),
                Location = new Point(15, 20),
                Size = new Size(370, 50),
                TextAlign = ContentAlignment.MiddleLeft
            };

            var btnYes = new Button
            {
                Text = "はい(&Y)",
                DialogResult = DialogResult.Yes,
                Location = new Point(190, 90),
                Size = new Size(90, 30)
            };

            var btnNo = new Button
            {
                Text = "いいえ(&N)",
                DialogResult = DialogResult.No,
                Location = new Point(290, 90),
                Size = new Size(90, 30)
            };

            form.Controls.Add(label);
            form.Controls.Add(btnYes);
            form.Controls.Add(btnNo);

            LocalizeSettingsControls(form);

            form.AcceptButton = btnYes;
            form.CancelButton = btnNo;

            return form.ShowDialog(this);
        }
    }

    private void DeletePresetButton_Click(object? sender, EventArgs e)
    {
        if (_suppressColorUiEvents)
        {
            return;
        }
        string current = SelectedColorPresetKey;
        if (!FileListColorResolver.TryGetUserPresetName(current, out string? userName) || userName == null) return;

        var confirm = ShowColorPresetDeleteConfirmationDialog(userName);

        if (confirm != DialogResult.Yes) return;

        var target = _settings.Appearance.CustomFileListColorPresets.FirstOrDefault(p => string.Equals(p.Name, userName, StringComparison.OrdinalIgnoreCase));
        if (target != null)
        {
            _settings.Appearance.CustomFileListColorPresets.Remove(target);
        }

        _settings.Appearance.ColorSelectionMode = AppearanceSettings.AutoColorSelectionMode;
        _settings.Appearance.ExplicitColorPresetKey = null;
        _settings.Appearance.ColorTheme = FileListColorResolver.ResolveInputProfileDefaultPresetKey(GetCurrentInputProfileValue());
        _fileListCustomColorsEnabledForSave = false;

        ReloadPresetsCombo(FileListColorResolver.AutoColorSelectionKey);
        ApplySelectedColorPresetToEditor(forceRefresh: true);
    }

    private void ResetPresetButton_Click(object? sender, EventArgs e)
    {
        if (_suppressColorUiEvents)
        {
            return;
        }
        if (IsCurrentAutoColorSelection())
        {
            AutoProfileColorSettings? autoColors = _settings.Appearance.GetAutoProfileColors(GetCurrentInputProfileValue());
            if (autoColors != null)
            {
                autoColors.UseCustomFileListColors = false;
                autoColors.FileListColors = new CustomFileListColorSettings();
                autoColors.CustomFunctionBarBackColor = null;
                autoColors.CustomFunctionBarForeColor = null;
            }
            _fileListCustomColorsEnabledForSave = false;
            UpdateColorTabUiFromModel();
            UpdatePreview();
            ForceRefreshColorTabControls();
            return;
        }
        string currentTheme = FileListColorResolver.CanonicalizePresetKey(SelectedColorPresetKey);
        var resolved = FileListColorResolver.ResolvePresetColors(currentTheme, _settings.Appearance.CustomFileListColorPresets);

        _settings.Appearance.CustomFileListColors.Background = FileListColorResolver.ToHexColor(resolved.Background);
        _settings.Appearance.CustomFileListColors.NormalFile = FileListColorResolver.ToHexColor(resolved.NormalFile);
        _settings.Appearance.CustomFileListColors.Directory = FileListColorResolver.ToHexColor(resolved.Directory);
        _settings.Appearance.CustomFileListColors.ReadOnly = FileListColorResolver.ToHexColor(resolved.ReadOnly);
        _settings.Appearance.CustomFileListColors.Hidden = FileListColorResolver.ToHexColor(resolved.Hidden);
        _settings.Appearance.CustomFileListColors.System = FileListColorResolver.ToHexColor(resolved.System);
        _settings.Appearance.CustomFileListColors.Marked = FileListColorResolver.ToHexColor(resolved.Marked);
        _settings.Appearance.CustomFileListColors.SelectedBackground = FileListColorResolver.ToHexColor(resolved.SelectedBackground);
        _settings.Appearance.CustomFileListColors.SelectedForeground = FileListColorResolver.ToHexColor(resolved.SelectedForeground);
        _settings.Appearance.CustomFileListColors.StatusNormal = FileListColorResolver.ToHexColor(resolved.StatusNormal);
        _settings.Appearance.CustomFileListColors.StatusResult = FileListColorResolver.ToHexColor(resolved.StatusResult);
        _settings.Appearance.CustomFileListColors.StatusError = FileListColorResolver.ToHexColor(resolved.StatusError);
        ApplyDefaultFunctionColorsFromCurrentTheme();
        _fileListCustomColorsEnabledForSave = false;

        UpdateColorTabUiFromModel();
        UpdatePreview();
        ForceRefreshColorTabControls(); // リスト色見本を即時再描画 (OwnerDraw Invalidate漏れ修正)
    }

    private Color[] BuildFieldSwatchColors(AppSettings previewSettings)
    {
        var defaultColors = FileListColorResolver.ResolvePresetColors(
            FileListColorResolver.ResolveEffectiveColorPresetKey(previewSettings),
            previewSettings.Appearance.CustomFileListColorPresets);
        FunctionPreviewPalette defaultFunctionPalette = ResolveDefaultFunctionPreviewPalette(previewSettings);
        CustomFileListColorSettings? customColors = GetCurrentCustomFileListColors();
        AutoProfileColorSettings? autoColors = GetCurrentAutoProfileColors();
        bool isAuto = IsCurrentAutoColorSelection();

        var swatches = new Color[ColorFieldItems.Length];
        for (int i = 0; i < ColorFieldItems.Length; i++)
        {
            ColorFieldItem item = ColorFieldItems[i];
            if (item.IsFunctionColor)
            {
                string? customFuncColor = item.PropertyName == nameof(AppearanceSettings.CustomFunctionBarBackColor)
                    ? autoColors?.CustomFunctionBarBackColor ?? (!isAuto ? _settings.Appearance.CustomFunctionBarBackColor : null)
                    : item.PropertyName == nameof(AppearanceSettings.CustomFunctionBarForeColor)
                        ? autoColors?.CustomFunctionBarForeColor ?? (!isAuto ? _settings.Appearance.CustomFunctionBarForeColor : null)
                        : null;
                swatches[i] = item.PropertyName switch
                {
                    nameof(AppearanceSettings.CustomFunctionBarBackColor) =>
                        UiThemeResolver.TryParseColor(customFuncColor) ?? defaultFunctionPalette.ButtonBackColor,
                    nameof(AppearanceSettings.CustomFunctionBarForeColor) =>
                        UiThemeResolver.TryParseColor(customFuncColor) ?? defaultFunctionPalette.ButtonForeColor,
                    _ => defaultFunctionPalette.ButtonBackColor
                };
                continue;
            }

            string? hex = customColors == null ? null : GetFileListColorHex(customColors, item.PropertyName);
            if (FileListColorResolver.ParseHexColor(hex) is Color parsed)
            {
                swatches[i] = parsed;
                continue;
            }

            swatches[i] = item.PropertyName switch
            {
                nameof(CustomFileListColorSettings.Background) => defaultColors.Background,
                nameof(CustomFileListColorSettings.NormalFile) => defaultColors.NormalFile,
                nameof(CustomFileListColorSettings.Directory) => defaultColors.Directory,
                nameof(CustomFileListColorSettings.ReadOnly) => defaultColors.ReadOnly,
                nameof(CustomFileListColorSettings.Hidden) => defaultColors.Hidden,
                nameof(CustomFileListColorSettings.System) => defaultColors.System,
                nameof(CustomFileListColorSettings.Marked) => defaultColors.Marked,
                nameof(CustomFileListColorSettings.SelectedBackground) => defaultColors.SelectedBackground,
                nameof(CustomFileListColorSettings.SelectedForeground) => defaultColors.SelectedForeground,
                nameof(CustomFileListColorSettings.StatusNormal) => defaultColors.StatusNormal,
                nameof(CustomFileListColorSettings.StatusResult) => defaultColors.StatusResult,
                nameof(CustomFileListColorSettings.StatusError) => defaultColors.StatusError,
                _ => Color.White
            };
        }
        return swatches;
    }

    private static string? GetFileListColorHex(CustomFileListColorSettings target, string propertyName) => propertyName switch
    {
        nameof(CustomFileListColorSettings.Background) => target.Background,
        nameof(CustomFileListColorSettings.NormalFile) => target.NormalFile,
        nameof(CustomFileListColorSettings.Directory) => target.Directory,
        nameof(CustomFileListColorSettings.ReadOnly) => target.ReadOnly,
        nameof(CustomFileListColorSettings.Hidden) => target.Hidden,
        nameof(CustomFileListColorSettings.System) => target.System,
        nameof(CustomFileListColorSettings.Marked) => target.Marked,
        nameof(CustomFileListColorSettings.SelectedBackground) => target.SelectedBackground,
        nameof(CustomFileListColorSettings.SelectedForeground) => target.SelectedForeground,
        nameof(CustomFileListColorSettings.StatusNormal) => target.StatusNormal,
        nameof(CustomFileListColorSettings.StatusResult) => target.StatusResult,
        nameof(CustomFileListColorSettings.StatusError) => target.StatusError,
        _ => null
    };

    private void UpdatePreview()
    {
        if (_suppressColorUiEvents || _fileListColorPreviewPanel == null || _colorThemeCombo == null)
        {
            return;
        }

        AppSettings dummySettings = BuildColorTabPreviewSettings();

        var resolved = FileListColorResolver.ResolveColors(dummySettings);
        var drawSettings = _settings.Clone();
        drawSettings.Appearance.UseCustomFileListColors = _fileListCustomColorsEnabledForSave;
        drawSettings.Appearance.EnableSemanticColorAssist = _enableColorAssistCheckBox.Checked;
        drawSettings.Appearance.ColorTheme = FileListColorResolver.CanonicalizePresetKey(SelectedColorPresetKey);
        _drawPreviewColors = FileListColorResolver.ResolveColors(drawSettings);
        _functionPreviewPalette = ResolveFunctionPreviewPalette(dummySettings);
        _fieldSwatchColors = BuildFieldSwatchColors(dummySettings);

        if (_fileListColorPreviewPanel.BackColor != resolved.Background)
        {
            _fileListColorPreviewPanel.BackColor = resolved.Background;
        }
        _fileListColorPreviewPanel.Invalidate();
        _fileListColorFieldListBox?.Invalidate();

        if (_functionBarPreviewPanel != null)
        {
            FunctionPreviewPalette palette = _functionPreviewPalette;
            if (_functionBarPreviewPanel.BackColor != palette.PanelBackColor)
            {
                _functionBarPreviewPanel.BackColor = palette.PanelBackColor;
            }
            foreach (Control sample in _functionBarPreviewPanel.Controls)
            {
                if (sample.BackColor != palette.ButtonBackColor)
                {
                    sample.BackColor = palette.ButtonBackColor;
                }
                if (sample.ForeColor != palette.ButtonForeColor)
                {
                    sample.ForeColor = palette.ButtonForeColor;
                }
                if (sample is Button button && button.FlatAppearance.BorderColor != palette.ButtonBorderColor)
                {
                    button.FlatAppearance.BorderColor = palette.ButtonBorderColor;
                }
            }
            _functionBarPreviewPanel.Invalidate(invalidateChildren: true);
        }

        UpdateWarningLabel(resolved);
    }

    private void UpdateWarningLabel(FileListColorResolver.ResolvedColors resolved)
    {
        var warningText = "";
        var warningColor = Color.DarkGreen;

        double normalContrast = FileListColorResolver.GetContrastRatio(resolved.NormalFile, resolved.Background);
        double dirContrast = FileListColorResolver.GetContrastRatio(resolved.Directory, resolved.Background);

        if (normalContrast < 2.0)
        {
            warningText = LocalizeSettingsText("警告：通常文字色と背景のコントラストが極端に低く、文字が見えません。");
            warningColor = Color.Firebrick;
        }
        else if (dirContrast < 1.8)
        {
            warningText = LocalizeSettingsText("警告：ディレクトリ色と背景のコントラストが低く、視認性が悪いです。");
            warningColor = Color.DarkOrange;
        }
        else if (_enableColorAssistCheckBox.Checked)
        {
            warningText = LocalizeSettingsText("自動補正が有効です。背景と同化する文字色は自動で補正されます。");
            warningColor = Color.DarkGreen;
        }
        else
        {
            warningText = LocalizeSettingsText("コントラスト警告はありません。良好な視認性です。");
            warningColor = Color.DarkGreen;
        }

        if (_fileListColorWarningLabel != null)
        {
            if (_fileListColorWarningLabel.Text != warningText)
            {
                _fileListColorWarningLabel.Text = warningText;
            }
            if (_fileListColorWarningLabel.ForeColor != warningColor)
            {
                _fileListColorWarningLabel.ForeColor = warningColor;
            }
        }
    }

    private void PreviewListView_DrawSubItem(object? sender, DrawListViewSubItemEventArgs e)
    {
        var item = e.Item;
        if (item == null) return;

        var resolved = _drawPreviewColors;
        if (resolved == null) return;

        Color backColor = resolved.Background;
        Color foreColor = resolved.NormalFile;

        string? tag = item.Tag as string;
        bool isSelected = item.Selected || tag == "selected" || tag == "selected-directory";
        bool isMarked = tag == "marked";

        if (isSelected)
        {
            backColor = resolved.SelectedBackground;
        }

        switch (tag)
        {
            case "directory": foreColor = resolved.Directory; break;
            case "readonly": foreColor = resolved.ReadOnly; break;
            case "hidden": foreColor = resolved.Hidden; break;
            case "system": foreColor = resolved.System; break;
            case "selected-directory": foreColor = resolved.Directory; break;
        }

        using (var backBrush = new SolidBrush(backColor))
        {
            e.Graphics.FillRectangle(backBrush, e.Bounds);
        }

        TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;

        if (isMarked)
        {
            const int markSlotWidth = 15;
            Rectangle markRect = new Rectangle(e.Bounds.X, e.Bounds.Y, markSlotWidth, e.Bounds.Height);
            Rectangle textBounds = new Rectangle(
                e.Bounds.X + markSlotWidth,
                e.Bounds.Y,
                Math.Max(0, e.Bounds.Width - markSlotWidth),
                e.Bounds.Height);

            Color markColor = resolved.Marked;
            if (isSelected)
            {
                double bgLuminance = FileListColorResolver.GetRelativeLuminance(backColor);
                markColor = bgLuminance > 0.5 ? Color.Black : Color.White;
            }

            TextRenderer.DrawText(e.Graphics, "*", item.Font, markRect, markColor, flags);
            TextRenderer.DrawText(e.Graphics, item.Text, item.Font, textBounds, foreColor, flags);
        }
        else
        {
            Rectangle textBounds = new Rectangle(e.Bounds.X + 4, e.Bounds.Y, e.Bounds.Width - 8, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, item.Text, item.Font, textBounds, foreColor, flags);
        }
    }

    private sealed class PresetSaveDialog : Form
    {
        private readonly RadioButton _rbNew;
        private readonly RadioButton _rbOverwrite;
        private readonly TextBox _txtNewName;
        private readonly ComboBox _comboUserPresets;

        private sealed record UserPresetChoice(string Name, string DisplayName)
        {
            public override string ToString() => DisplayName;
        }

        public bool IsNewPreset => _rbNew.Checked;
        public string NewPresetName => _txtNewName.Text.Trim();
        public string SelectedPresetName
        {
            get
            {
                return (_comboUserPresets.SelectedItem as UserPresetChoice)?.Name ?? string.Empty;
            }
        }

        public PresetSaveDialog(string initialPresetName, List<string> userPresetNames)
        {
            Text = "配色プリセットの登録";
            ClientSize = new Size(460, 200);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;

            var grp = new GroupBox
            {
                Text = "保存方法",
                Location = new Point(10, 10),
                Size = new Size(440, 140)
            };

            _rbNew = new RadioButton
            {
                Text = "新しいプリセットとして登録",
                Location = new Point(16, 24),
                AutoSize = true
            };

            _txtNewName = new TextBox
            {
                Location = new Point(36, 48),
                Size = new Size(380, 23)
            };

            _rbOverwrite = new RadioButton
            {
                Text = "既存ユーザープリセットを上書き",
                Location = new Point(16, 76),
                AutoSize = true
            };

            _comboUserPresets = new ComboBox
            {
                Location = new Point(36, 102),
                Size = new Size(380, 23),
                DropDownStyle = ComboBoxStyle.DropDownList,
                DisplayMember = nameof(UserPresetChoice.DisplayName)
            };

            foreach (var name in userPresetNames)
            {
                _comboUserPresets.Items.Add(new UserPresetChoice(
                    name,
                    LocalizeSettingsText("ユーザー: ") + name));
            }

            grp.Controls.Add(_rbNew);
            grp.Controls.Add(_txtNewName);
            grp.Controls.Add(_rbOverwrite);
            grp.Controls.Add(_comboUserPresets);

            // ここから初期状態を設定する
            bool canOverwrite = userPresetNames.Count > 0;
            bool selectOverwrite = canOverwrite && userPresetNames.Contains(initialPresetName);

            _rbOverwrite.Enabled = canOverwrite;

            if (selectOverwrite)
            {
                _rbNew.Checked = false;
                _rbOverwrite.Checked = true;
                int idx = _comboUserPresets.Items.Cast<object>()
                    .Select((item, index) => (item, index))
                    .Where(pair => pair.item is UserPresetChoice)
                    .Select(pair => ((UserPresetChoice)pair.item, pair.index))
                    .Where(pair => string.Equals(pair.Item1.Name, initialPresetName, StringComparison.Ordinal))
                    .Select(pair => pair.index)
                    .DefaultIfEmpty(-1)
                    .First();
                if (idx >= 0)
                {
                    _comboUserPresets.SelectedIndex = idx;
                }
            }
            else
            {
                _rbOverwrite.Checked = false;
                _rbNew.Checked = true;
                if (_comboUserPresets.Items.Count > 0)
                {
                    _comboUserPresets.SelectedIndex = 0;
                }
            }

            _rbNew.CheckedChanged += (s, e) => UpdateEnabledStates();
            _rbOverwrite.CheckedChanged += (s, e) => UpdateEnabledStates();

            var btnOk = new Button
            {
                Text = "OK",
                DialogResult = DialogResult.OK,
                Location = new Point(280, 160),
                Size = new Size(80, 28)
            };

            var btnCancel = new Button
            {
                Text = "キャンセル",
                DialogResult = DialogResult.Cancel,
                Location = new Point(370, 160),
                Size = new Size(80, 28)
            };

            Controls.Add(grp);
            Controls.Add(btnOk);
            Controls.Add(btnCancel);

            AcceptButton = btnOk;
            CancelButton = btnCancel;

            UpdateEnabledStates();
            LocalizeSettingsControls(this);

            btnOk.Click += (s, e) =>
            {
                if (IsNewPreset && string.IsNullOrWhiteSpace(NewPresetName))
                {
                    MessageBox.Show(this, LocalizeSettingsText("名前を入力してください。"), LocalizeSettingsText("エラー"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                    DialogResult = DialogResult.None;
                    return;
                }
                if (!IsNewPreset && string.IsNullOrEmpty(SelectedPresetName))
                {
                    MessageBox.Show(this, LocalizeSettingsText("上書きするプリセットを選択してください。"), LocalizeSettingsText("エラー"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                    DialogResult = DialogResult.None;
                    return;
                }
            };
        }

        private void UpdateEnabledStates()
        {
            _txtNewName.Enabled = _rbNew.Checked;
            _comboUserPresets.Enabled = _rbOverwrite.Checked;
        }
    }

    private sealed record ColorFieldItem(string SourceDisplayName, string PropertyName, bool IsFunctionColor = false)
    {
        public string DisplayName => LocalizeSettingsText(SourceDisplayName);
    }
    private static readonly ColorFieldItem[] ColorFieldItems = new[]
    {
        new ColorFieldItem("背景色", nameof(CustomFileListColorSettings.Background)),
        new ColorFieldItem("通常ファイル文字色", nameof(CustomFileListColorSettings.NormalFile)),
        new ColorFieldItem("ディレクトリ文字色", nameof(CustomFileListColorSettings.Directory)),
        new ColorFieldItem("ReadOnly文字色", nameof(CustomFileListColorSettings.ReadOnly)),
        new ColorFieldItem("Hidden文字色", nameof(CustomFileListColorSettings.Hidden)),
        new ColorFieldItem("System文字色", nameof(CustomFileListColorSettings.System)),
        new ColorFieldItem("マーク記号色", nameof(CustomFileListColorSettings.Marked)),
        new ColorFieldItem("選択行背景色", nameof(CustomFileListColorSettings.SelectedBackground)),
        new ColorFieldItem("選択行文字色", nameof(CustomFileListColorSettings.SelectedForeground)),
        new ColorFieldItem("ステータス通常文字色", nameof(CustomFileListColorSettings.StatusNormal)),
        new ColorFieldItem("ステータス操作結果文字色", nameof(CustomFileListColorSettings.StatusResult)),
        new ColorFieldItem("ステータス警告/エラー文字色", nameof(CustomFileListColorSettings.StatusError)),
        new ColorFieldItem("ファンクション背景色", nameof(AppearanceSettings.CustomFunctionBarBackColor), true),
        new ColorFieldItem("ファンクション文字色", nameof(AppearanceSettings.CustomFunctionBarForeColor), true)
    };
}
