using MidFD.Models;
using MidFD.ViewerIpc;

namespace MidFD.Configuration;

public class AppSettings
{
    public string Profile { get; set; } = string.Empty;
    public string UiLanguage { get; set; } = "auto";
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? WorkspaceSnapshotEnabledOverride { get; set; }
    public InputSettings Input { get; set; } = new InputSettings();
    public SevenZipSettings SevenZip { get; set; } = new SevenZipSettings();
    public ExternalToolsSettings ExternalTools { get; set; } = new ExternalToolsSettings();
    public FileOperationsSettings FileOperations { get; set; } = new FileOperationsSettings();
    public AppearanceSettings Appearance { get; set; } = new AppearanceSettings();
    public LoggingSettings Logging { get; set; } = new LoggingSettings();
    public PreviewSettings Preview { get; set; } = new PreviewSettings();
    public RenameSettings Rename { get; set; } = new RenameSettings();
    public List<string> QuickAccess { get; set; } = new();
    public BrowserTabSettings BrowserTabs { get; set; } = new BrowserTabSettings();
    public FontSettings Fonts { get; set; } = new FontSettings();
    public WindowSettings Window { get; set; } = new WindowSettings();
    public SessionSettings Session { get; set; } = new SessionSettings();
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public System.Text.Json.JsonElement? MidPlayerPlayback { get; set; }

    public AppSettings Clone()
    {
        return new AppSettings
        {
            Profile = Profile ?? string.Empty,
            UiLanguage = string.IsNullOrWhiteSpace(UiLanguage) ? "auto" : UiLanguage.Trim(),
            WorkspaceSnapshotEnabledOverride = WorkspaceSnapshotEnabledOverride,
            Input = (Input ?? new InputSettings()).Clone(),
            SevenZip = (SevenZip ?? new SevenZipSettings()).Clone(),
            ExternalTools = (ExternalTools ?? new ExternalToolsSettings()).Clone(),
            FileOperations = (FileOperations ?? new FileOperationsSettings()).Clone(),
            Appearance = (Appearance ?? new AppearanceSettings()).Clone(),
            Logging = (Logging ?? new LoggingSettings()).Clone(),
            Preview = (Preview ?? new PreviewSettings()).Clone(),
            Rename = (Rename ?? new RenameSettings()).Clone(),
            QuickAccess = new List<string>(QuickAccess ?? []),
            BrowserTabs = (BrowserTabs ?? new BrowserTabSettings()).Clone(),
            Fonts = (Fonts ?? new FontSettings()).Clone(),
            Window = (Window ?? new WindowSettings()).Clone(),
            Session = (Session ?? new SessionSettings()).Clone(),
            MidPlayerPlayback = MidPlayerPlayback?.Clone()
        };
    }

    public void NormalizeChildren()
    {
        UiLanguage = string.IsNullOrWhiteSpace(UiLanguage) ? "auto" : UiLanguage.Trim();
        Input ??= new InputSettings();
        Input.MouseGestureCommandMap ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Input.BrowserKeyCommandOverrides ??= new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        Input.FunctionBarCommandOverridesStandard ??= new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        Input.FunctionBarCommandOverridesFdCompatible ??= new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        Input.FunctionBarCommandOverridesShiftStandard ??= new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        Input.FunctionBarCommandOverridesShiftFdCompatible ??= new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        Input.FunctionBarCommandOverridesCtrlStandard ??= new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        Input.FunctionBarCommandOverridesCtrlFdCompatible ??= new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        Input.FunctionBarCommandOverridesAltStandard ??= new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        Input.FunctionBarCommandOverridesAltFdCompatible ??= new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        Input.FunctionBarLabelOverridesStandard ??= new Dictionary<string, FunctionBarLabelOverride>(StringComparer.OrdinalIgnoreCase);
        Input.FunctionBarLabelOverridesFdCompatible ??= new Dictionary<string, FunctionBarLabelOverride>(StringComparer.OrdinalIgnoreCase);
        Input.FunctionBarLabelOverridesShiftStandard ??= new Dictionary<string, FunctionBarLabelOverride>(StringComparer.OrdinalIgnoreCase);
        Input.FunctionBarLabelOverridesShiftFdCompatible ??= new Dictionary<string, FunctionBarLabelOverride>(StringComparer.OrdinalIgnoreCase);
        Input.FunctionBarLabelOverridesCtrlStandard ??= new Dictionary<string, FunctionBarLabelOverride>(StringComparer.OrdinalIgnoreCase);
        Input.FunctionBarLabelOverridesCtrlFdCompatible ??= new Dictionary<string, FunctionBarLabelOverride>(StringComparer.OrdinalIgnoreCase);
        Input.FunctionBarLabelOverridesAltStandard ??= new Dictionary<string, FunctionBarLabelOverride>(StringComparer.OrdinalIgnoreCase);
        Input.FunctionBarLabelOverridesAltFdCompatible ??= new Dictionary<string, FunctionBarLabelOverride>(StringComparer.OrdinalIgnoreCase);
        Input.NormalizeCommandReferences();
        SevenZip ??= new SevenZipSettings();
        if (!Enum.IsDefined(SevenZip.PackDialogMode))
        {
            SevenZip.PackDialogMode = PackDialogMode.Auto;
        }
        ExternalTools ??= new ExternalToolsSettings();
        FileOperations ??= new FileOperationsSettings();
        FileOperations.NewFileExtensions ??= FileOperationsSettings.CreateDefaultNewFileExtensions();
        Appearance ??= new AppearanceSettings();
        Appearance.CustomFileListColors ??= new CustomFileListColorSettings();
        Appearance.CustomFileListColorPresets ??= new List<CustomFileListColorPreset>();
        Appearance.NormalizeAutoProfileColors();
        Appearance.NormalizeColorSelection(Input.FunctionKeyProfile);
        Appearance.MigrateLegacyProfileColors(Input.FunctionKeyProfile);
        Logging ??= new LoggingSettings();
        Preview ??= new PreviewSettings();
        if (!Enum.IsDefined(Preview.DefaultMediaViewerPresentationMode))
        {
            Preview.DefaultMediaViewerPresentationMode = ViewerPresentationMode.PreviewFollow;
        }
        Preview.SusiePlugins ??= new SusiePluginSettings();
        Preview.SusiePlugins.Normalize();
        Rename ??= new RenameSettings();
        QuickAccess ??= new List<string>();
        BrowserTabs ??= new BrowserTabSettings();
        BrowserTabs.MultiDirectoryOpenConfirmationThreshold = Math.Max(
            BrowserTabSettings.MinimumMultiDirectoryOpenConfirmationThreshold,
            BrowserTabs.MultiDirectoryOpenConfirmationThreshold);
        BrowserTabs.Categories ??= new List<BrowserTabCategoryDefinition>();
        Fonts ??= new FontSettings();
        Window ??= new WindowSettings();
        Session ??= new SessionSettings();
        Session.OpenTabs ??= new List<BrowserTabSessionState>();
        Session.BrowserTabCategories ??= new List<BrowserTabCategorySessionState>();
        Session.PersistedMarkedPaths ??= new List<string>();
        Session.DirectoryMoveHistory ??= new List<string>();
        Session.MoveDestinationHistory ??= new List<string>();
        if (Session.BrowserTabRestoreSnapshot != null)
        {
            Session.BrowserTabRestoreSnapshot.Categories ??= new List<BrowserTabRestoreCategoryState>();
            Session.BrowserTabRestoreSnapshot.UserTabGroups ??= new List<BrowserTabGroupRestoreState>();
            foreach (BrowserTabRestoreCategoryState category in Session.BrowserTabRestoreSnapshot.Categories.Where(static category => category != null))
            {
                category.OpenTabs ??= new List<BrowserTabSessionState>();
            }
        }
    }
}

public class AppearanceSettings
{
    public const string SystemDefaultDateFormat = "SystemDefault";
    public const string AutoColorSelectionMode = "AutoFromInputProfile";
    public const string ExplicitColorSelectionMode = "ExplicitPreset";

    public string ColorTheme { get; set; } = "ClassicCyan";
    public string? ColorSelectionMode { get; set; }
    public string? ExplicitColorPresetKey { get; set; }
    public bool ShowBrowserTabCategoryRow { get; set; } = true;
    public bool ShowExtensions { get; set; } = true;
    public bool ShowDirectoryMarker { get; set; } = true;
    public bool ShowHiddenFiles { get; set; } = false;
    public bool ShowItemIcons { get; set; } = true;
    public bool UseUnderlineCursor { get; set; } = false;
    public bool ShowFileSizeAndDateInBrowser { get; set; } = false;
    public BrowserFileDisplayMode FileDisplayMode { get; set; } = BrowserFileDisplayMode.NameOnly;
    public bool ShowSystemInfo { get; set; } = true;
    public bool ShowLightweightInfo { get; set; } = true;
    public string DateFormat { get; set; } = "yyyy-MM-dd HH:mm";
    public string SizeFormat { get; set; } = "HumanReadable";
    public bool ShowFunctionBar { get; set; } = true;
    public bool ShowBrowserToolbar { get; set; } = true;
    public bool ShowPathAsBreadcrumb { get; set; } = false;

    public bool UseCustomFileListColors { get; set; } = false;
    public bool EnableSemanticColorAssist { get; set; } = true;
    public CustomFileListColorSettings CustomFileListColors { get; set; } = new();
    public List<CustomFileListColorPreset> CustomFileListColorPresets { get; set; } = new();
    public AutoProfileColorSettings? MidFdStandardProfileColors { get; set; }
    public AutoProfileColorSettings? WinFdCompatibleProfileColors { get; set; }
    public bool LegacyProfileColorsMigrated { get; set; }

    public bool CustomUiThemeColorsEnabled { get; set; } = false;
    public string? CustomFilerBackColor { get; set; }
    public string? CustomFilerForeColor { get; set; }
    public string? CustomViewerBackColor { get; set; }
    public string? CustomViewerForeColor { get; set; }
    public string? CustomFunctionBarBackColor { get; set; }
    public string? CustomFunctionBarForeColor { get; set; }


    public AppearanceSettings Clone()
    {
        var clone = (AppearanceSettings)MemberwiseClone();
        clone.CustomFileListColors = (CustomFileListColors ?? new CustomFileListColorSettings()).Clone();
        clone.CustomFileListColorPresets = (CustomFileListColorPresets ?? []).Where(static preset => preset != null).Select(static preset => preset.Clone()).ToList();
        clone.MidFdStandardProfileColors = MidFdStandardProfileColors?.Clone();
        clone.WinFdCompatibleProfileColors = WinFdCompatibleProfileColors?.Clone();
        return clone;
    }

    public AutoProfileColorSettings? GetAutoProfileColors(string? inputProfile)
    {
        return IsFdCompatibleInputProfile(inputProfile)
            ? WinFdCompatibleProfileColors
            : IsStandardInputProfile(inputProfile)
                ? MidFdStandardProfileColors
                : null;
    }

    public AutoProfileColorSettings GetOrCreateAutoProfileColors(string inputProfile)
    {
        if (IsFdCompatibleInputProfile(inputProfile))
        {
            return WinFdCompatibleProfileColors ??= new AutoProfileColorSettings();
        }

        if (IsStandardInputProfile(inputProfile))
        {
            return MidFdStandardProfileColors ??= new AutoProfileColorSettings();
        }

        throw new ArgumentException($"Unsupported input profile: {inputProfile}", nameof(inputProfile));
    }

    internal void NormalizeAutoProfileColors()
    {
        MidFdStandardProfileColors?.Normalize();
        WinFdCompatibleProfileColors?.Normalize();
    }

    internal void NormalizeColorSelection(string? inputProfile)
    {
        if (string.Equals(ColorSelectionMode, ExplicitColorSelectionMode, StringComparison.OrdinalIgnoreCase))
        {
            ExplicitColorPresetKey ??= ColorTheme;
            return;
        }

        if (string.Equals(ColorSelectionMode, AutoColorSelectionMode, StringComparison.OrdinalIgnoreCase))
        {
            ExplicitColorPresetKey = null;
            ColorTheme = string.Equals(inputProfile, InputSettings.FdCompatibleProfileValue, StringComparison.OrdinalIgnoreCase)
                ? "WinFdCompatible"
                : "MidFdStandard";
            return;
        }

        string theme = ColorTheme ?? string.Empty;
        bool hasInterimAutoColors = MidFdStandardProfileColors != null || WinFdCompatibleProfileColors != null;
        bool isLegacyAutoTheme = string.IsNullOrWhiteSpace(theme) ||
            string.Equals(theme, "ClassicCyan", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(theme, "AutoFromInputProfile", StringComparison.OrdinalIgnoreCase) ||
            hasInterimAutoColors;

        if (isLegacyAutoTheme)
        {
            ColorSelectionMode = AutoColorSelectionMode;
            ExplicitColorPresetKey = null;
            ColorTheme = string.Equals(inputProfile, InputSettings.FdCompatibleProfileValue, StringComparison.OrdinalIgnoreCase)
                ? "WinFdCompatible"
                : "MidFdStandard";
        }
        else
        {
            ColorSelectionMode = ExplicitColorSelectionMode;
            ExplicitColorPresetKey = theme;
        }
    }

    internal void MigrateLegacyProfileColors(string? inputProfileKey)
    {
        if (LegacyProfileColorsMigrated)
        {
            return;
        }

        if (string.Equals(ColorSelectionMode, ExplicitColorSelectionMode, StringComparison.OrdinalIgnoreCase))
        {
            LegacyProfileColorsMigrated = true;
            return;
        }

        if (GetAutoProfileColors(inputProfileKey) != null || !HasLegacyCustomColors())
        {
            LegacyProfileColorsMigrated = true;
            return;
        }

        AutoProfileColorSettings linked = GetOrCreateAutoProfileColors(inputProfileKey ?? InputSettings.StandardProfileValue);
        linked.UseCustomFileListColors = UseCustomFileListColors;
        linked.FileListColors = (CustomFileListColors ?? new CustomFileListColorSettings()).Clone();
        linked.CustomFunctionBarBackColor = CustomFunctionBarBackColor;
        linked.CustomFunctionBarForeColor = CustomFunctionBarForeColor;
        LegacyProfileColorsMigrated = true;
    }

    private bool HasLegacyCustomColors()
    {
        return UseCustomFileListColors ||
            !string.IsNullOrWhiteSpace(CustomFunctionBarBackColor) ||
            !string.IsNullOrWhiteSpace(CustomFunctionBarForeColor);
    }

    private static bool IsFdCompatibleInputProfile(string? inputProfile)
    {
        return string.Equals(inputProfile, InputSettings.FdCompatibleProfileValue, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsStandardInputProfile(string? inputProfile)
    {
        return string.Equals(inputProfile, InputSettings.StandardProfileValue, StringComparison.OrdinalIgnoreCase);
    }

    public BrowserFileDisplayMode ResolveFileDisplayMode()
    {
        if (FileDisplayMode == BrowserFileDisplayMode.NameOnly && ShowFileSizeAndDateInBrowser)
        {
            return BrowserFileDisplayMode.NameSizeDate;
        }

        return FileDisplayMode;
    }
}

public class AutoProfileColorSettings
{
    public bool UseCustomFileListColors { get; set; }
    public CustomFileListColorSettings FileListColors { get; set; } = new();
    public string? CustomFunctionBarBackColor { get; set; }
    public string? CustomFunctionBarForeColor { get; set; }

    public AutoProfileColorSettings Clone()
    {
        return new AutoProfileColorSettings
        {
            UseCustomFileListColors = UseCustomFileListColors,
            FileListColors = (FileListColors ?? new CustomFileListColorSettings()).Clone(),
            CustomFunctionBarBackColor = CustomFunctionBarBackColor,
            CustomFunctionBarForeColor = CustomFunctionBarForeColor
        };
    }

    internal void Normalize()
    {
        FileListColors ??= new CustomFileListColorSettings();
    }
}

public enum BrowserFileDisplayMode
{
    NameOnly = 0,
    NameSize = 1,
    NameSizeDate = 2,
    NameExtensionAligned = 3
}

public class LoggingSettings
{
    public bool IsEnabled { get; set; } = false;
    public bool IsDetailedEnabled { get; set; } = false;
    public bool DefaultOffMigrationApplied { get; set; } = false;
    public long MaxFileSizeBytes { get; set; } = 5 * 1024 * 1024;
    public int RetentionDays { get; set; } = 14;

    public LoggingSettings Clone() => (LoggingSettings)MemberwiseClone();
}

public class WindowSettings
{
    public const int DefaultWidth = 1280;
    public const int DefaultHeight = 800;

    public int X { get; set; } = -1;
    public int Y { get; set; } = -1;
    public int Width { get; set; } = DefaultWidth;
    public int Height { get; set; } = DefaultHeight;
    public FormWindowState State { get; set; } = FormWindowState.Normal;

    public void SetState(int value)
    {
        State = (FormWindowState)value;
    }

    public WindowSettings Clone() => (WindowSettings)MemberwiseClone();
}

public class SessionSettings
{
    public string? LastPath { get; set; }
    public bool RestoreLastPath { get; set; } = true;
    public bool RestoreTabsOnStartup { get; set; } = false;
    public bool RestoreStartupState { get; set; } = true;
    // Browser tab restore の永続化正本。通常 save ではこの snapshot のみを保存対象にする。
    public BrowserTabRestoreSnapshot? BrowserTabRestoreSnapshot { get; set; }
    // 互換 mirror。古い設定の取り込みと load 後の互換参照用で、通常 save では永続化しない。
    public List<BrowserTabSessionState> OpenTabs { get; set; } = new();
    public int ActiveTabIndex { get; set; }
    public string ActiveBrowserTabCategoryId { get; set; } = BrowserTabSettings.DefaultCategoryId;
    public List<BrowserTabCategorySessionState> BrowserTabCategories { get; set; } = new();
    public bool PersistMarksAcrossRestart { get; set; } = true;
    public List<string> PersistedMarkedPaths { get; set; } = new();
    public bool RestoreWindowBounds { get; set; } = true;
    public bool RestoreColumnCount { get; set; } = true;
    public bool RestoreSort { get; set; } = true;
    public bool RestoreDisplayState { get; set; } = true;
    public int LastColumnCount { get; set; } = 3;
    public SortKind LastSortKind { get; set; } = SortKind.Name;
    public bool LastSortAscending { get; set; } = true;
    public List<string> DirectoryMoveHistory { get; set; } = new();
    public List<string> MoveDestinationHistory { get; set; } = new();

    public SessionSettings Clone()
    {
        var clone = (SessionSettings)MemberwiseClone();
        clone.BrowserTabRestoreSnapshot = BrowserTabRestoreSnapshot?.Clone();
        clone.OpenTabs = (OpenTabs ?? []).Where(static tab => tab != null).Select(static tab => tab.Clone()).ToList();
        clone.BrowserTabCategories = (BrowserTabCategories ?? []).Where(static category => category != null).Select(static category => category.Clone()).ToList();
        clone.PersistedMarkedPaths = new List<string>(PersistedMarkedPaths ?? []);
        clone.DirectoryMoveHistory = new List<string>(DirectoryMoveHistory ?? []);
        clone.MoveDestinationHistory = new List<string>(MoveDestinationHistory ?? []);
        return clone;
    }

    public void ClearBrowserTabRestoreState()
    {
        BrowserTabRestoreSnapshot = null;
        ClearBrowserTabRestoreLegacyMirror();
    }

    public void ClearBrowserTabRestoreLegacyMirror()
    {
        OpenTabs = new List<BrowserTabSessionState>();
        ActiveTabIndex = 0;
        ActiveBrowserTabCategoryId = BrowserTabSettings.DefaultCategoryId;
        BrowserTabCategories = new List<BrowserTabCategorySessionState>();
    }
}

public class BrowserTabRestoreSnapshot
{
    public string ActiveCategoryId { get; set; } = BrowserTabSettings.DefaultCategoryId;
    public List<BrowserTabRestoreCategoryState> Categories { get; set; } = new();
    [System.Text.Json.Serialization.JsonConverter(typeof(BrowserTabGroupRestoreStateListConverter))]
    public List<BrowserTabGroupRestoreState> UserTabGroups { get; set; } = new();

    public BrowserTabRestoreSnapshot Clone()
    {
        return new BrowserTabRestoreSnapshot
        {
            ActiveCategoryId = ActiveCategoryId,
            Categories = (Categories ?? []).Where(static category => category != null).Select(static category => category.Clone()).ToList(),
            UserTabGroups = (UserTabGroups ?? []).Where(static group => group != null).Select(static group => group.Clone()).ToList()
        };
    }
}

public class BrowserTabRestoreCategoryState
{
    public string Id { get; set; } = BrowserTabSettings.DefaultCategoryId;
    public string DisplayName { get; set; } = "既定";
    public int ActiveTabIndex { get; set; }
    public List<BrowserTabSessionState> OpenTabs { get; set; } = new();

    public BrowserTabRestoreCategoryState Clone()
    {
        return new BrowserTabRestoreCategoryState
        {
            Id = Id,
            DisplayName = DisplayName,
            ActiveTabIndex = ActiveTabIndex,
            OpenTabs = (OpenTabs ?? []).Where(static tab => tab != null).Select(static tab => tab.Clone()).ToList()
        };
    }
}

public class BrowserTabSettings
{
    public const string DefaultCategoryId = "default";
    public const int DefaultMaxTabsPerCategory = 30;
    public const int SafetyMaxTabsPerCategory = 100;
    public const float DefaultTabFontSize = 9.0f;
    public const int DefaultTabWidth = 140;
    public const int DefaultNavigationWidth = 220;
    public const int DefaultMultiDirectoryOpenConfirmationThreshold = 2;
    public const int MinimumMultiDirectoryOpenConfirmationThreshold = 2;

    public int MaxTabsPerCategory { get; set; } = DefaultMaxTabsPerCategory;
    public int MultiDirectoryOpenConfirmationThreshold { get; set; } = DefaultMultiDirectoryOpenConfirmationThreshold;
    private float _tabFontSize = DefaultTabFontSize;
    public float TabFontSize
    {
        get => _tabFontSize;
        set => _tabFontSize = value;
    }

    private int _tabWidth = DefaultTabWidth;
    public int TabWidth
    {
        get => _tabWidth;
        set => _tabWidth = value;
    }
    public BrowserTabLayoutMode LayoutMode { get; set; } = BrowserTabLayoutMode.Horizontal;
    public BrowserTabNewPosition NewTabPosition { get; set; } = BrowserTabNewPosition.NextToActive;
    public int NavigationWidth { get; set; } = DefaultNavigationWidth;
    public List<BrowserTabCategoryDefinition> Categories { get; set; } = new();

    public BrowserTabSettings Clone()
    {
        return new BrowserTabSettings
        {
            MaxTabsPerCategory = MaxTabsPerCategory,
            MultiDirectoryOpenConfirmationThreshold = MultiDirectoryOpenConfirmationThreshold,
            TabFontSize = TabFontSize,
            TabWidth = TabWidth,
            LayoutMode = LayoutMode,
            NewTabPosition = NewTabPosition,
            NavigationWidth = NavigationWidth,
            Categories = (Categories ?? []).Where(static category => category != null).Select(static category => category.Clone()).ToList()
        };
    }
}

public class BrowserTabCategoryDefinition
{
    public string Id { get; set; } = BrowserTabSettings.DefaultCategoryId;
    public string DisplayName { get; set; } = "既定";

    public BrowserTabCategoryDefinition Clone()
    {
        return new BrowserTabCategoryDefinition
        {
            Id = Id,
            DisplayName = DisplayName
        };
    }
}

public class BrowserTabCategorySessionState
{
    public string CategoryId { get; set; } = BrowserTabSettings.DefaultCategoryId;
    public List<BrowserTabSessionState> OpenTabs { get; set; } = new();
    public int ActiveTabIndex { get; set; }

    public BrowserTabCategorySessionState Clone()
    {
        return new BrowserTabCategorySessionState
        {
            CategoryId = CategoryId,
            OpenTabs = OpenTabs.Select(static tab => tab.Clone()).ToList(),
            ActiveTabIndex = ActiveTabIndex
        };
    }
}

public class BrowserTabSessionState
{
    public Guid TabId { get; set; }
    public string CurrentPath { get; set; } = string.Empty;
    public bool IsLocked { get; set; }
    public string StartupPath { get; set; } = string.Empty;
    public bool IsReadOnly { get; set; }
    public TabFilterLockState FilterLock { get; set; } = new();
    [System.Text.Json.Serialization.JsonIgnore]
    public string FilterPattern { get; set; } = string.Empty;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool FilterUseRegex { get; set; }
    public List<string> MarkedPaths { get; set; } = new();
    public List<string> BackHistory { get; set; } = new();
    public List<string> ForwardHistory { get; set; } = new();
    public Dictionary<string, string> LastVisitedPathByDrive { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string? FocusTargetName { get; set; }
    public int CursorIndex { get; set; }
    public int ColumnCount { get; set; } = 3;
    public SortKind SortKind { get; set; } = SortKind.Name;
    public bool SortAscending { get; set; } = true;

    public BrowserTabSessionState Clone()
    {
        return new BrowserTabSessionState
        {
            TabId = TabId,
            CurrentPath = CurrentPath,
            IsLocked = IsLocked,
            StartupPath = StartupPath,
            IsReadOnly = IsReadOnly,
            FilterLock = FilterLock?.Clone() ?? new TabFilterLockState(),
            FilterPattern = FilterPattern,
            FilterUseRegex = FilterUseRegex,
            MarkedPaths = new List<string>(MarkedPaths ?? new List<string>()),
            BackHistory = new List<string>(BackHistory ?? new List<string>()),
            ForwardHistory = new List<string>(ForwardHistory ?? new List<string>()),
            LastVisitedPathByDrive = new Dictionary<string, string>(LastVisitedPathByDrive ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase),
            FocusTargetName = FocusTargetName,
            CursorIndex = CursorIndex,
            ColumnCount = ColumnCount,
            SortKind = SortKind,
            SortAscending = SortAscending
        };
    }
}

public class FontSettings
{
    public string FileListFontFamily { get; set; } = MidFD.Helpers.FontResolver.SystemDefaultFontFamily;
    public float FileListFontSize { get; set; } = 11.0f;
    public string ViewerFontFamily { get; set; } = MidFD.Helpers.FontResolver.SystemDefaultFontFamily;
    public float ViewerFontSize { get; set; } = 10.0f;

    public FontSettings Clone() => (FontSettings)MemberwiseClone();
}

public class PreviewSettings
{
    public bool IsVisible { get; set; } = false;
    public int X { get; set; } = -1;
    public int Y { get; set; } = -1;
    public int Width { get; set; } = 400;
    public int Height { get; set; } = 400;
    public bool IsManuallyPositioned { get; set; } = false;
    public bool ViewerWordWrap { get; set; } = false;
    public MarkdownViewerMode MarkdownViewerMode { get; set; } = MarkdownViewerMode.Rendered;
    public bool ReuseImageViewer { get; set; } = true;
    public bool CloseImageViewerOnNonImageSelection { get; set; } = false;
    public bool RememberImageViewerBounds { get; set; } = true;
    [System.Text.Json.Serialization.JsonConverter(typeof(ViewerPresentationModeJsonConverter))]
    public ViewerPresentationMode DefaultMediaViewerPresentationMode { get; set; } = ViewerPresentationMode.PreviewFollow;
    public int ImageViewerX { get; set; } = -1;
    public int ImageViewerY { get; set; } = -1;
    public int ImageViewerWidth { get; set; } = 960;
    public int ImageViewerHeight { get; set; } = 720;
    public int InitialFitLimitWidth { get; set; } = 1920;
    public int InitialFitLimitHeight { get; set; } = 1080;
    public int VideoSkipSeconds { get; set; } = 0;
    private int _videoSeekStepSeconds = 10;
    public int VideoSeekStepSeconds
    {
        get => _videoSeekStepSeconds;
        set => _videoSeekStepSeconds = Math.Clamp(value, 1, 600);
    }
    public bool VideoStillInitialSecondsMigratedToZero { get; set; } = false;
    public bool VideoStillPreviewEnabled { get; set; } = true;
    // Retained for reading legacy settings payloads only; these values have no runtime consumer.
    public string? VideoToolDirectory { get; set; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? VideoStillPreviewFfmpegPath { get; set; }
    public int VideoPlaybackVolumePercent { get; set; } = 100;
    private string _videoPlaybackBackend = VideoPlaybackBackendKind.Auto;
    [System.Text.Json.Serialization.JsonConverter(typeof(VideoPlaybackBackendNameConverter))]
    public string VideoPlaybackBackend
    {
        get => _videoPlaybackBackend;
        set => _videoPlaybackBackend = VideoPlaybackBackendKind.Normalize(value);
    }
    public bool VideoEnterPlaysExternal { get; set; } = false;
    public SusiePluginSettings SusiePlugins { get; set; } = new();

    public PreviewSettings Clone()
    {
        var clone = (PreviewSettings)MemberwiseClone();
        clone.SusiePlugins = (SusiePlugins ?? new SusiePluginSettings()).Clone();
        return clone;
    }
}

public class RenameSettings
{
    public bool RememberLastTemplate { get; set; }
    public string? LastTemplate { get; set; }

    public RenameSettings Clone() => (RenameSettings)MemberwiseClone();
}

public class SevenZipSettings
{
    public string? ExePath { get; set; }
    public PackDialogMode PackDialogMode { get; set; } = PackDialogMode.Auto;
    public SevenZipSettings Clone() => (SevenZipSettings)MemberwiseClone();
}

public enum MarkdownViewerMode
{
    Rendered = 0,
    Raw = 1
}

public enum BrowserTabLayoutMode
{
    Horizontal = 0,
    Vertical = 1
}

public enum BrowserTabNewPosition
{
    NextToActive = 0,
    End = 1
}

public class ExternalToolsSettings
{
    /// <summary>外部 Viewer の実行ファイルパス。未設定の場合は null。</summary>
    public string? ExternalViewerPath { get; set; }

    /// <summary>外部 Editor の実行ファイルパス。未設定の場合は null。</summary>
    public string? ExternalEditorPath { get; set; }

    /// <summary>Grep検索hitから外部Editorを開く際の任意引数テンプレート。</summary>
    public string? ExternalEditorSearchHitArgumentTemplate { get; set; }

    /// <summary>外部 Diff ツールの実行ファイルパス。未設定の場合は null。</summary>
    public string? ExternalDiffPath { get; set; }

    public bool FallbackToShellWhenViewerMissing { get; set; } = true;
    public bool FallbackToShellWhenEditorMissing { get; set; } = true;

    public ExternalToolsSettings Clone() => (ExternalToolsSettings)MemberwiseClone();
}

public enum ManagedTrashStoreMode
{
    Json,
    Sqlite
}

public class FileOperationsSettings
{
    public static IReadOnlyList<string> DefaultNewFileExtensions { get; } =
        Array.AsReadOnly(new[] { ".txt", ".md", ".json" });

    public bool ConfirmDelete { get; set; } = true;
    public bool ConfirmPermanentDelete { get; set; } = true;
    public bool UseRecycleBinByDefault { get; set; } = true;
    public bool UseMidFdManagedTrash { get; set; } = false;
    public bool ManagedTrashAutoHandoffEnabled { get; set; } = true;
    public int ManagedTrashUndoRetentionDays { get; set; } = 7;
    public ManagedTrashStoreMode ManagedTrashStoreMode { get; set; } = ManagedTrashStoreMode.Json;
    public bool ReloadAfterFileOperation { get; set; } = true;
    public bool SelectCreatedItemAfterCreate { get; set; } = true;
    public bool ClipboardPasteTextAsFileEnabled { get; set; } = false;
    public bool EnableDragArchiveHandoff { get; set; } = false;
    public bool IncludeDragZipManifest { get; set; } = false;
    public bool CascadeMidFdContextMenu { get; set; } = true;
    public List<string> NewFileExtensions { get; set; } = CreateDefaultNewFileExtensions();

    public static List<string> CreateDefaultNewFileExtensions()
        => new(DefaultNewFileExtensions);

    public FileOperationsSettings Clone()
    {
        var clone = (FileOperationsSettings)MemberwiseClone();
        clone.NewFileExtensions = new List<string>(NewFileExtensions ?? DefaultNewFileExtensions);
        return clone;
    }
}

public class CustomFileListColorSettings
{
    public string? Background { get; set; }
    public string? NormalFile { get; set; }
    public string? Directory { get; set; }
    public string? ReadOnly { get; set; }
    public string? Hidden { get; set; }
    public string? System { get; set; }
    public string? Marked { get; set; }
    public string? SelectedBackground { get; set; }
    public string? SelectedForeground { get; set; }
    public string? StatusNormal { get; set; }
    public string? StatusResult { get; set; }
    public string? StatusError { get; set; }

    public CustomFileListColorSettings Clone() => (CustomFileListColorSettings)MemberwiseClone();
}

public class CustomFileListColorPreset
{
    public string Name { get; set; } = string.Empty;
    public CustomFileListColorSettings Colors { get; set; } = new();

    public CustomFileListColorPreset Clone()
    {
        return new CustomFileListColorPreset
        {
            Name = Name,
            Colors = Colors.Clone()
        };
    }
}
