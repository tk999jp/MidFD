using MidFD.Commands;
using System.Globalization;
using System.IO;
using MidFD.Configuration;
using MidFD.Helpers;
using MidFD.Models;
using MidFD.Presentation;
using MidFD.Services;

using System.ComponentModel;

namespace MidFD.Dialogs;

public sealed class InputAssignmentDialog : Form
{
    private const int FunctionBarLabelMaxDisplayCells = 6;
    private const int FunctionBarLabelTextBoxMaxLength = 12;
    private const string ReservedFunctionSlotCommandId = "__reserved_altf4__";
    internal enum FunctionLayer
    {
        Normal,
        Shift,
        Ctrl,
        Alt
    }

    private sealed record ProfileOption(string DisplayName, string Value)
    {
        public override string ToString() => DisplayName;
    }

    private sealed record CommandOption(string DisplayText, string CommandId)
    {
        public override string ToString() => DisplayText;
    }

    private sealed class BufferedDataGridView : DataGridView
    {
        public BufferedDataGridView() => DoubleBuffered = true;
    }

    private sealed class FunctionCommandComboBoxCell : DataGridViewComboBoxCell
    {
        public override Type EditType => typeof(FunctionCommandComboBoxEditingControl);
    }

    private sealed class FunctionCommandComboBoxEditingControl : DataGridViewComboBoxEditingControl
    {
        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Action? DeletePressed { get; set; }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if ((keyData & Keys.KeyCode) == Keys.Delete)
            {
                DeletePressed?.Invoke();
                return true;
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    private readonly InputSettings _settingsDraft;
    private readonly CommandRegistry _registry;
    private readonly ComboBox _profileCombo;

    private readonly TabControl _tabs;
    private readonly TabPage _featureTab = new(UiText.Get("dialog.input_assignment.feature_tab"));
    private readonly TabPage _keyTab = new(UiText.Get("dialog.input_assignment.key_tab"));
    private readonly TabPage _functionTab = new(UiText.Get("dialog.input_assignment.function_tab"));
    private readonly TabPage _gestureTab = new(UiText.Get("dialog.input_assignment.gesture_tab"));
    private readonly DataGridView _featureGrid;
    private readonly DataGridView _keyGrid;
    private readonly Label _featureDescriptionValueLabel;
    private readonly TabControl _functionLayerTabs;
    private readonly DataGridView _functionGrid;
    private readonly DataGridView _gestureGrid;
    private readonly Dictionary<string, CommandDefinition> _commandById;
    private bool _refreshing;
    private readonly bool _deferInitialProjection;
    private bool _viewsInitialized;
    private bool _initializingViews;
    private sealed record ViewProjection(Dictionary<string, List<string>> Shortcuts, Dictionary<string, List<string>> Functions, Dictionary<string, List<string>> Gestures, IReadOnlyDictionary<string, string> EffectiveKeys);

    private ViewProjection CreateViewProjection()
    {
        var shortcuts = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var functions = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var gestures = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        static void Add(Dictionary<string, List<string>> map, string? id, string value)
        {
            if (string.IsNullOrWhiteSpace(id)) return;
            if (!map.TryGetValue(id, out var values)) map[id] = values = new List<string>();
            values.Add(value);
        }
        var overrides = InputSettings.NormalizeBrowserKeyCommandOverrides(_settingsDraft.BrowserKeyCommandOverrides);
        var effective = BrowserCommandBindingResolver.ResolveEffectiveKeyCommandMap(ResolveProfileValue(), overrides, _registry, _settingsDraft.CommandLauncherShortcut);
        foreach (var pair in effective)
            Add(shortcuts, pair.Value, _settingsDraft.EnableShiftIncrementalSearch && BrowserCommandBindingResolver.IsStrictShiftLetterGesture(pair.Key) ? UiText.Format("dialog.input_assignment.search_priority_disabled_key", pair.Key) : pair.Key);
        foreach (var values in shortcuts.Values) values.Sort(StringComparer.OrdinalIgnoreCase);
        var profile = string.Equals(ResolveProfileValue(), InputSettings.FdCompatibleProfileValue, StringComparison.OrdinalIgnoreCase) ? FunctionKeyProfile.FDCompatible : FunctionKeyProfile.Standard;
        for (int slot = 1; slot <= 12; slot++)
            foreach (var layer in new[] { FunctionLayer.Normal, FunctionLayer.Shift, FunctionLayer.Ctrl, FunctionLayer.Alt })
                Add(functions, ResolveFunctionCommandId(profile, slot, layer), layer == FunctionLayer.Normal ? $"F{slot}" : $"{layer}+F{slot}");
        foreach (var pair in GetEffectiveMouseGestureCommandMap()) Add(gestures, pair.Value, pair.Key);
        foreach (var values in gestures.Values) values.Sort(StringComparer.OrdinalIgnoreCase);
        return new ViewProjection(shortcuts, functions, gestures, effective);
    }

    private static List<string> Projected(Dictionary<string, List<string>> map, string id, string fallback)
        => map.TryGetValue(id, out var values) && values.Count > 0 ? values : new List<string> { fallback };
    private bool _functionGridCommandDeleteDialogScheduled;
    private bool _openingFunctionDropdown;
    private bool _openingGestureDropdown;

    public InputSettings ResultSettings => _settingsDraft.Clone();

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    [Browsable(false)]
    public string SelectedProfileValue
    {
        get => ResolveProfileValue();
        set
        {
            int index = string.Equals(value, InputSettings.FdCompatibleProfileValue, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            if (_profileCombo.SelectedIndex != index)
            {
                _profileCombo.SelectedIndex = index;
            }
        }
    }

    public event EventHandler? ProfileChanged;

    public InputAssignmentDialog(InputSettings currentSettings, CommandRegistry registry, bool deferInitialProjection = false)
    {
        _deferInitialProjection = deferInitialProjection;
        _settingsDraft = currentSettings.Clone();
        InputSettings.NormalizeAndMigrateFunctionKeyChords(_settingsDraft);
        _registry = registry;
        _commandById = _registry.GetAll().ToDictionary(static x => x.Id, StringComparer.OrdinalIgnoreCase);

        Text = UiText.Get("dialog.input_assignment.title");
        TopLevel = false;
        FormBorderStyle = FormBorderStyle.None;
        Dock = DockStyle.Fill;

        var profilePanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 36,
            Padding = new Padding(8, 6, 8, 4),
            FlowDirection = FlowDirection.LeftToRight
        };
        profilePanel.Controls.Add(new Label
        {
            Text = UiText.Get("dialog.input_assignment.profile"),
            AutoSize = true,
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(0, 6, 8, 0)
        });
        _profileCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 180
        };
        _profileCombo.Items.Add(new ProfileOption(UiText.Get("dialog.input_assignment.profile_standard"), InputSettings.StandardProfileValue));
        _profileCombo.Items.Add(new ProfileOption(UiText.Get("dialog.input_assignment.profile_compatible"), InputSettings.FdCompatibleProfileValue));
        _profileCombo.SelectedIndex = string.Equals(_settingsDraft.FunctionKeyProfile, InputSettings.FdCompatibleProfileValue, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        _profileCombo.SelectedIndexChanged += (_, _) =>
        {
            _settingsDraft.FunctionKeyProfile = ResolveProfileValue();
            RefreshAllViews();
            ProfileChanged?.Invoke(this, EventArgs.Empty);
        };
        profilePanel.Controls.Add(_profileCombo);




        _tabs = new TabControl { Dock = DockStyle.Fill };
        _tabs.TabPages.AddRange(new[] { _featureTab, _keyTab, _functionTab, _gestureTab });
        ConfigureTabControlStyle(_tabs);

        _featureGrid = CreateReadOnlyGrid();
        _featureGrid.Margin = Padding.Empty;
        _featureGrid.BorderStyle = BorderStyle.FixedSingle;
        _featureGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Category", HeaderText = UiText.Get("dialog.input_assignment.category"), Width = 124, ReadOnly = true });
        _featureGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Name", HeaderText = UiText.Get("dialog.input_assignment.feature_name"), Width = 180, ReadOnly = true });
        _featureGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Shortcut", HeaderText = UiText.Get("dialog.input_assignment.normal_key"), Width = 158, ReadOnly = true });
        _featureGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Function", HeaderText = UiText.Get("dialog.input_assignment.function_key_assignment"), Width = 135, ReadOnly = true });
        _featureGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Gesture", HeaderText = UiText.Get("dialog.input_assignment.gesture"), Width = 88, ReadOnly = true });
        _featureGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Description", HeaderText = UiText.Get("dialog.input_assignment.description"), AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 260, ReadOnly = true });
        ApplyReadOnlyColumnStyle(_featureGrid.Columns["Category"]);
        ApplyReadOnlyColumnStyle(_featureGrid.Columns["Name"]);
        ApplyReadOnlyColumnStyle(_featureGrid.Columns["Description"]);
        _featureGrid.CellDoubleClick += FeatureGrid_CellDoubleClick;
        _featureGrid.KeyDown += FeatureGrid_KeyDown;
        _featureGrid.SelectionChanged += FeatureGrid_SelectionChanged;

        _keyGrid = CreateReadOnlyGrid();
        _keyGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Key", HeaderText = UiText.Get("dialog.input_assignment.key"), Width = 130, ReadOnly = true });
        _keyGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Feature", HeaderText = UiText.Get("dialog.input_assignment.feature_name"), Width = 190, ReadOnly = true });
        _keyGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Category", HeaderText = UiText.Get("dialog.input_assignment.category"), Width = 124, ReadOnly = true });
        _keyGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "State", HeaderText = UiText.Get("dialog.input_assignment.state"), Width = 76, ReadOnly = true });
        _keyGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Description", HeaderText = UiText.Get("dialog.input_assignment.description"), AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 220, ReadOnly = true });
        ApplyReadOnlyColumnStyle(_keyGrid.Columns["Feature"]);
        ApplyReadOnlyColumnStyle(_keyGrid.Columns["Category"]);
        ApplyReadOnlyColumnStyle(_keyGrid.Columns["State"]);
        ApplyReadOnlyColumnStyle(_keyGrid.Columns["Description"]);
        _keyGrid.CellDoubleClick += KeyGrid_CellDoubleClick;
        _keyGrid.KeyDown += KeyGrid_KeyDown;
        var keyFooter = new Panel { Dock = DockStyle.Bottom, Height = 70 };
        var keyButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 38,
            Padding = new Padding(8, 4, 8, 4),
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false
        };
        var addKey = new Button { Text = UiText.Get("dialog.input_assignment.add_key"), Width = 108, Height = 28 };
        addKey.Click += (_, _) => AddKeyAssignment();
        var changeKey = new Button { Text = UiText.Get("dialog.input_assignment.change_selected_key"), Width = 176, Height = 28 };
        changeKey.Click += (_, _) => ChangeSelectedKeyAssignment();
        keyButtons.Controls.Add(addKey);
        keyButtons.Controls.Add(changeKey);
        keyFooter.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(8, 0, 8, 0),
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true,
            ForeColor = Color.DarkSlateGray,
            Font = new Font(Font.SystemFontName, 9F),
            Text = UiText.Get("dialog.input_assignment.key_conflict_note")
        });
        keyFooter.Controls.Add(keyButtons);
        _keyTab.Padding = Padding.Empty;
        _keyTab.Controls.Add(_keyGrid);
        _keyTab.Controls.Add(keyFooter);

        var featureDescriptionPanel = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 44,
            Padding = new Padding(8, 6, 8, 6),
            Margin = Padding.Empty
        };
        var featureDescriptionLabel = new Label
        {
            Text = UiText.Get("dialog.input_assignment.description_label"),
            AutoSize = true,
            Location = new Point(0, 10)
        };
        _featureDescriptionValueLabel = new Label
        {
            AutoEllipsis = true,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            Location = new Point(38, 10),
            Size = new Size(920, 20),
            Text = UiText.Get("dialog.input_assignment.select_item_description")
        };
        featureDescriptionPanel.Controls.Add(featureDescriptionLabel);
        featureDescriptionPanel.Controls.Add(_featureDescriptionValueLabel);

        var assignmentButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 36,
            Padding = new Padding(8, 4, 8, 4),
            FlowDirection = FlowDirection.LeftToRight
        };
        var resetSelected = new Button { Text = UiText.Get("dialog.input_assignment.reset_selected"), Width = 180, Height = 28 };
        resetSelected.Click += (_, _) => ResetSelectedAssignment();
        var resetAll = new Button { Text = UiText.Get("dialog.input_assignment.reset_all"), Width = 220, Height = 28 };
        resetAll.Click += (_, _) => ResetAllAssignments();
        assignmentButtons.Controls.Add(resetSelected);
        assignmentButtons.Controls.Add(resetAll);

        _featureTab.Padding = Padding.Empty;
        _featureTab.Controls.Add(_featureGrid);
        _featureTab.Controls.Add(featureDescriptionPanel);

        _functionLayerTabs = new TabControl { Dock = DockStyle.Top, Height = 52 };
        _functionLayerTabs.TabPages.Add(UiText.Get("dialog.input_assignment.layer_normal"));
        _functionLayerTabs.TabPages.Add(UiText.Get("dialog.input_assignment.layer_shift"));
        _functionLayerTabs.TabPages.Add(UiText.Get("dialog.input_assignment.layer_ctrl"));
        _functionLayerTabs.TabPages.Add(UiText.Get("dialog.input_assignment.layer_alt"));
        _functionLayerTabs.SelectedIndexChanged += (_, _) => RefreshFunctionGrid();
        ConfigureTabControlStyle(_functionLayerTabs);

        _functionGrid = CreateReadOnlyGrid();
        _functionGrid.ReadOnly = false;
        _functionGrid.SelectionMode = DataGridViewSelectionMode.CellSelect;
        _functionGrid.EditMode = DataGridViewEditMode.EditOnEnter;
        _functionGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Slot", HeaderText = UiText.Get("dialog.input_assignment.key"), Width = 90, ReadOnly = true });
        var labelColumn = new DataGridViewTextBoxColumn
        {
            Name = "Label",
            HeaderText = UiText.Get("dialog.input_assignment.display_name"),
            Width = 130,
            ReadOnly = false,
            ToolTipText = UiText.Get("dialog.input_assignment.display_name_tooltip")
        };
        if (labelColumn.CellTemplate is not null)
        {
            labelColumn.CellTemplate.Style.BackColor = Color.White;
            labelColumn.CellTemplate.Style.ForeColor = Color.Black;
        }
        _functionGrid.Columns.Add(labelColumn);
        _functionGrid.Columns.Add(CreateCommandComboColumn("Command", UiText.Get("dialog.input_assignment.feature_name"), 290, includeDefault: true, includeUnassigned: true, interceptDeleteBeforeNative: true));
        _functionGrid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "NormalKey",
            HeaderText = UiText.Get("dialog.input_assignment.normal_key"),
            Width = 158,
            ReadOnly = true,
            ToolTipText = UiText.Get("dialog.input_assignment.normal_key_tooltip")
        });
        _functionGrid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Description",
            HeaderText = UiText.Get("dialog.input_assignment.description"),
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
            MinimumWidth = 260,
            ReadOnly = true
        });
        ApplyReadOnlyColumnStyle(_functionGrid.Columns["Slot"]);
        ApplyReadOnlyColumnStyle(_functionGrid.Columns["NormalKey"]);
        ApplyReadOnlyColumnStyle(_functionGrid.Columns["Description"]);
        _functionGrid.CellClick += FunctionGrid_CellClick;
        _functionGrid.CellBeginEdit += FunctionGrid_CellBeginEdit;
        _functionGrid.CellDoubleClick += FunctionGrid_CellDoubleClick;
        _functionGrid.CellEndEdit += FunctionGrid_CellEndEdit;
        _functionGrid.CellValidating += FunctionGrid_CellValidating;
        _functionGrid.CellValueChanged += FunctionGrid_CellValueChanged;
        _functionGrid.CurrentCellDirtyStateChanged += FunctionGrid_CurrentCellDirtyStateChanged;
        _functionGrid.DataError += (_, e) => e.ThrowException = false;
        _functionGrid.EditingControlShowing += FunctionGrid_EditingControlShowing;
        _functionGrid.KeyDown += FunctionGrid_KeyDown;
        _functionTab.Controls.Add(_functionGrid);
        _functionTab.Controls.Add(_functionLayerTabs);

        _gestureGrid = CreateReadOnlyGrid();
        _gestureGrid.ReadOnly = false;
        _gestureGrid.SelectionMode = DataGridViewSelectionMode.CellSelect;
        _gestureGrid.EditMode = DataGridViewEditMode.EditOnEnter;
        _gestureGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Gesture", HeaderText = UiText.Get("dialog.input_assignment.gesture"), Width = 130, ReadOnly = true });
        _gestureGrid.Columns.Add(CreateCommandComboColumn(
            "Command",
            UiText.Get("dialog.input_assignment.feature_name"),
            220,
            includeDefault: false,
            includeUnassigned: true,
            commands: GetMouseGestureAssignableCommandsForDialog()));
        _gestureGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Description", HeaderText = UiText.Get("dialog.input_assignment.description"), AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, ReadOnly = true });
        ApplyReadOnlyColumnStyle(_gestureGrid.Columns["Gesture"]);
        ApplyReadOnlyColumnStyle(_gestureGrid.Columns["Description"]);
        _gestureGrid.CellClick += GestureGrid_CellClick;
        _gestureGrid.CellValueChanged += GestureGrid_CellValueChanged;
        _gestureGrid.CurrentCellDirtyStateChanged += GestureGrid_CurrentCellDirtyStateChanged;
        _gestureGrid.DataError += (_, e) => e.ThrowException = false;
        _gestureGrid.KeyDown += GestureGrid_KeyDown;
        var gestureHintLabel = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 34,
            Padding = new Padding(8, 6, 8, 4),
            Text = UiText.Get("dialog.input_assignment.gesture_safety_note"),
            ForeColor = Color.DimGray,
            TextAlign = ContentAlignment.MiddleLeft
        };
        _gestureTab.Controls.Add(gestureHintLabel);
        _gestureTab.Controls.Add(_gestureGrid);

        Controls.Add(_tabs);
        Controls.Add(assignmentButtons);

        Controls.Add(profilePanel);
        if (!_deferInitialProjection) EnsureViewsInitialized();
    }

    internal void EnsureViewsInitialized()
    {
        if (_viewsInitialized || _initializingViews) return;
        _initializingViews = true;
        try { RefreshAllViews(); _viewsInitialized = true; }
        finally { _initializingViews = false; }
    }

    public void SetEnableShiftIncrementalSearch(bool enabled)
    {
        if (_settingsDraft.EnableShiftIncrementalSearch == enabled)
        {
            return;
        }

        _settingsDraft.EnableShiftIncrementalSearch = enabled;
        RefreshAllViews();
    }

    public void FocusShortcutTab() => _tabs.SelectedTab = _featureTab;
    public void FocusFunctionBarTab() => _tabs.SelectedTab = _functionTab;
    public void FocusMouseGestureTab() => _tabs.SelectedTab = _gestureTab;

    private static DataGridView CreateReadOnlyGrid()
    {
        var grid = new BufferedDataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoGenerateColumns = false,
            BackgroundColor = SystemColors.Window
        };
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(216, 232, 245);
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.Black;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Color.FromArgb(176, 208, 232);
        grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = Color.Black;
        return grid;
    }

    private static void ApplyReadOnlyColumnStyle(DataGridViewColumn? column)
    {
        if (column == null)
        {
            return;
        }

        column.DefaultCellStyle.BackColor = Color.FromArgb(240, 244, 248);
        column.DefaultCellStyle.ForeColor = Color.Black;
    }

    private static void ConfigureTabControlStyle(TabControl tabs)
    {
        tabs.DrawMode = TabDrawMode.OwnerDrawFixed;
        tabs.DrawItem += (_, e) =>
        {
            if (e.Index < 0 || e.Index >= tabs.TabPages.Count)
            {
                return;
            }

            bool isActive = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            Color backColor = isActive ? Color.FromArgb(172, 205, 232) : Color.FromArgb(235, 239, 243);
            using var background = new SolidBrush(backColor);
            e.Graphics.FillRectangle(background, e.Bounds);
            TextRenderer.DrawText(
                e.Graphics,
                tabs.TabPages[e.Index].Text,
                tabs.Font,
                e.Bounds,
                Color.Black,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        };
    }

    private DataGridViewComboBoxColumn CreateCommandComboColumn(
        string name,
        string headerText,
        int width,
        bool includeDefault,
        bool includeUnassigned,
        IReadOnlyList<CommandDefinition>? commands = null,
        bool interceptDeleteBeforeNative = false)
    {
        var column = new DataGridViewComboBoxColumn();
        if (interceptDeleteBeforeNative)
        {
            column.CellTemplate = new FunctionCommandComboBoxCell();
        }

        column.Name = name;
        column.HeaderText = headerText;
        column.Width = width;
        column.ReadOnly = false;
        column.DisplayMember = nameof(CommandOption.DisplayText);
        column.ValueMember = nameof(CommandOption.CommandId);
        column.DataSource = CreateCommandOptions(includeDefault, includeUnassigned, commands);
        column.DisplayStyle = DataGridViewComboBoxDisplayStyle.DropDownButton;
        column.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;

        return column;
    }

    private CommandOption[] CreateCommandOptions(bool includeDefault, bool includeUnassigned, IReadOnlyList<CommandDefinition>? commands = null)
    {
        var options = new List<CommandOption>();
        if (includeDefault)
        {
            options.Add(new CommandOption(UiText.Get("dialog.input_assignment.default"), "__default__"));
        }
        if (includeUnassigned)
        {
            options.Add(new CommandOption(UiText.Get("dialog.input_assignment.unassigned"), InputSettings.MouseGestureUnassignedCommandId));
        }

        IReadOnlyList<CommandDefinition> sourceCommands = commands ?? GetAssignableCommands();
        options.AddRange(sourceCommands
            .OrderBy(static x => x.DisplayName, StringComparer.Ordinal)
            .Select(static x => new CommandOption(FunctionKeyProfileService.ResolveCommandDisplayText(x), x.Id)));
        return options.ToArray();
    }

    private string ResolveProfileValue()
    {
        return _profileCombo.SelectedItem is ProfileOption option
            ? option.Value
            : InputSettings.StandardProfileValue;
    }

    private void RefreshAllViews()
    {
        if (_deferInitialProjection && !_viewsInitialized && !_initializingViews) return;
        bool previous = _refreshing;
        _refreshing = true;
        _featureGrid.SuspendLayout();
        _keyGrid.SuspendLayout();
        _functionGrid.SuspendLayout();
        _gestureGrid.SuspendLayout();
        try
        {
            var projection = CreateViewProjection();
            RefreshFeatureGridProjected(projection);
            RefreshKeyGrid(projection);
            RefreshFunctionGridPreservingSelection(true, projection);
            RefreshGestureGrid();
        }
        finally
        {
            _gestureGrid.ResumeLayout(true);
            _functionGrid.ResumeLayout(true);
            _keyGrid.ResumeLayout(true);
            _featureGrid.ResumeLayout(true);
            _refreshing = previous;
        }
    }

    private void RefreshKeyGrid(ViewProjection? projection = null)
    {
        string? selectedGesture = (_keyGrid.CurrentRow?.Tag as BrowserKeyAssignmentRow)?.Gesture;
        _keyGrid.Rows.Clear();
        IReadOnlyList<BrowserKeyAssignmentRow> rows = BrowserKeyAssignmentProjection.CreateRows(
            ResolveProfileValue(),
            _registry,
            (projection ?? CreateViewProjection()).EffectiveKeys,
            _settingsDraft.EnableShiftIncrementalSearch);
        var newRows = new List<DataGridViewRow>();
        foreach (BrowserKeyAssignmentRow binding in rows)
        {
            var row = new DataGridViewRow();
            string categoryText = TranslateCommandCategory(binding.Category);
            string stateText = TranslateAssignmentState(binding.State);
            CommandDefinition? command = _registry.Find(binding.CommandId);
            row.CreateCells(_keyGrid,
                binding.Gesture,
                command is null ? binding.FeatureName : CommandLocalization.ResolveDisplayName(command),
                categoryText,
                stateText,
                command is null ? binding.Description : CommandLocalization.ResolveDescription(command));
            row.Tag = binding;
            row.Cells[3].Style.ForeColor = binding.State.Contains("検索優先で無効", StringComparison.Ordinal)
                ? SystemColors.GrayText
                : binding.State == "カスタム"
                ? SystemColors.HotTrack
                : SystemColors.WindowText;
            newRows.Add(row);
        }
        if (newRows.Count > 0) _keyGrid.Rows.AddRange(newRows.ToArray());

        if (_keyGrid.Rows.Count == 0)
        {
            return;
        }

        int selectedIndex = selectedGesture == null
            ? -1
            : rows.ToList().FindIndex(row => string.Equals(row.Gesture, selectedGesture, StringComparison.OrdinalIgnoreCase));
        int rowToSelect = selectedIndex >= 0 ? selectedIndex : 0;
        _keyGrid.ClearSelection();
        _keyGrid.Rows[rowToSelect].Selected = true;
        _keyGrid.CurrentCell = _keyGrid.Rows[rowToSelect].Cells[0];
    }

    private void RefreshFeatureGrid()
        => RefreshFeatureGridProjected(CreateViewProjection());

    private void RefreshFeatureGridProjected(ViewProjection projection)
    {
        string? selectedCommand = _featureGrid.CurrentRow?.Tag as string;
        _featureGrid.Rows.Clear();
        IEnumerable<CommandDefinition> sortedCommands = GetFeatureCommands()
            .OrderBy(static x => GetCommandCategoryOrder(GetCommandCategoryForDisplay(x)))
            .ThenBy(static x => GetCommandDisplayOrder(x))
            .ThenBy(static x => x.DisplayName, StringComparer.Ordinal);
        var newRows = new List<DataGridViewRow>();
        foreach (CommandDefinition command in sortedCommands)
        {
            string category = UiText.Get(GetCommandCategoryForDisplay(command));
            string shortcuts = string.Join(", ", Projected(projection.Shortcuts, command.Id, UiText.Get("dialog.input_assignment.unassigned")));
            string functionSlots = string.Join(", ", Projected(projection.Functions, command.Id, UiText.Get("dialog.input_assignment.none")));
            string gestures = string.Join(", ", Projected(projection.Gestures, command.Id, UiText.Get("dialog.input_assignment.none")));
            var row = new DataGridViewRow();
            row.CreateCells(
                _featureGrid,
                category,
                CommandLocalization.ResolveDisplayName(command),
                shortcuts,
                functionSlots,
                gestures,
                CommandLocalization.ResolveDescription(command));
            row.Tag = command.Id;
            if (!IsEditableCommand(command.Id))
            {
                for (int col = 2; col <= 4; col++)
                {
                    DataGridViewCell cell = row.Cells[col];
                    cell.ReadOnly = true;
                    cell.Style.BackColor = Color.FromArgb(240, 244, 248);
                    cell.Style.ForeColor = Color.DimGray;
                }
            }
            else if (!IsMouseGestureAssignableCommand(command.Id))
            {
                DataGridViewCell gestureCell = row.Cells[4];
                gestureCell.ReadOnly = true;
                gestureCell.Style.BackColor = Color.FromArgb(240, 244, 248);
                gestureCell.Style.ForeColor = Color.DimGray;
            }
            newRows.Add(row);
        }
        if (newRows.Count > 0) _featureGrid.Rows.AddRange(newRows.ToArray());

        if (_featureGrid.Rows.Count > 0)
        {
            var selectedRow = _featureGrid.Rows.Cast<DataGridViewRow>().FirstOrDefault(row => string.Equals(row.Tag as string, selectedCommand, StringComparison.OrdinalIgnoreCase)) ?? _featureGrid.Rows[0];
            _featureGrid.ClearSelection();
            selectedRow.Selected = true;
            _featureGrid.CurrentCell = selectedRow.Cells[0];
            UpdateFeatureDescriptionLabel(selectedRow);
            return;
        }

        _featureDescriptionValueLabel.Text = UiText.Get("dialog.input_assignment.select_item_description");
    }

    private void FeatureGrid_SelectionChanged(object? sender, EventArgs e)
    {
        if (_refreshing) return;
        if (_featureGrid.SelectedRows.Count > 0)
        {
            UpdateFeatureDescriptionLabel(_featureGrid.SelectedRows[0]);
            return;
        }

        if (_featureGrid.CurrentRow != null)
        {
            UpdateFeatureDescriptionLabel(_featureGrid.CurrentRow);
            return;
        }

        _featureDescriptionValueLabel.Text = UiText.Get("dialog.input_assignment.select_item_description");
    }

    private void KeyGrid_CellDoubleClick(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex >= 0)
        {
            ChangeSelectedKeyAssignment();
        }
    }

    private void KeyGrid_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.F2)
        {
            ChangeSelectedKeyAssignment();
            e.Handled = true;
            e.SuppressKeyPress = true;
        }
        else if (e.KeyCode == Keys.Delete)
        {
            DeleteSelectedKeyAssignment();
            e.Handled = true;
            e.SuppressKeyPress = true;
        }
    }

    private void AddKeyAssignment()
    {
        using var dialog = new KeyCaptureDialog();
        if (dialog.ShowDialog(this) != DialogResult.OK ||
            !TryNormalizeCapturedShortcutGesture(dialog.CapturedKeyData, out string normalizedGesture))
        {
            return;
        }

        CommandDefinition? command = SelectCommandForAssignment(GetKeyboardAssignableCommands());
        if (command == null || !AssignShortcutGestureToCommand(command.Id, normalizedGesture, UiText.Get("dialog.input_assignment.key_conflict")))
        {
            return;
        }

        RefreshAllViews();
    }

    private void ChangeSelectedKeyAssignment()
    {
        if (_keyGrid.CurrentRow?.Tag is not BrowserKeyAssignmentRow binding)
        {
            return;
        }

        CommandDefinition? command = SelectCommandForAssignment(GetKeyboardAssignableCommands());
        if (command == null || string.Equals(command.Id, binding.CommandId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        AssignShortcutGestureToCommand(command.Id, binding.Gesture, UiText.Get("dialog.input_assignment.change_key_title"));
        RefreshAllViews();
    }

    private void DeleteSelectedKeyAssignment()
    {
        if (_keyGrid.CurrentRow?.Tag is not BrowserKeyAssignmentRow binding)
        {
            return;
        }

        if (ClearShortcutGesture(binding.Gesture, UiText.Get("dialog.input_assignment.remove_key_title")))
        {
            RefreshAllViews();
        }
    }

    private void UpdateFeatureDescriptionLabel(DataGridViewRow row)
    {
        string text = Convert.ToString(row.Cells["Description"].Value) ?? string.Empty;
        _featureDescriptionValueLabel.Text = string.IsNullOrWhiteSpace(text)
            ? UiText.Get("dialog.input_assignment.no_description")
            : text;
    }

    private static string TranslateCommandCategory(string category)
    {
        string key = category switch
        {
            "ファイル操作" => "dialog.input_assignment.category_file_operations",
            "マーク" => "dialog.input_assignment.category_mark",
            "移動 / 履歴" => "dialog.input_assignment.category_navigation_history",
            "表示 / 一覧" => "dialog.input_assignment.category_view_list",
            "マークスロット" => "dialog.input_assignment.category_mark_slots",
            "外部連携" => "dialog.input_assignment.category_integrations",
            "アプリ / ヘルプ" => "dialog.input_assignment.category_app_help",
            "その他" => "dialog.input_assignment.category_other",
            _ => string.Empty
        };
        return string.IsNullOrEmpty(key) ? category : UiText.Get(key);
    }

    private static string TranslateAssignmentState(string state)
    {
        if (state.Contains("検索優先で無効", StringComparison.Ordinal))
        {
            string gesture = state.Replace(" (検索優先で無効)", string.Empty, StringComparison.Ordinal);
            return UiText.Format("dialog.input_assignment.search_priority_disabled_key", gesture);
        }

        return state switch
        {
            "カスタム" => UiText.Get("dialog.input_assignment.custom"),
            _ => state
        };
    }

    private static string GetCommandCategoryForDisplay(CommandDefinition command)
    {
        string id = command.Id;
        if (CommandIds.TryGetBrowserDriveNumber(id, out _))
        {
            return "dialog.input_assignment.category_drive";
        }

        if (id.Equals(CommandIds.FileCopy, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.FileMove, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.FileRename, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.FileDelete, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.FileDeletePermanent, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserExecute, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserDefaultOpen, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserDefaultOpenMarked, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserOpenCommandDialog, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserChangeAttributes, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserCreateDirectory, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserCreateFile, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserCopyFullPath, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.ClipboardPaste, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.EditUndo, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.EditRedo, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.ArchivePack, StringComparison.OrdinalIgnoreCase))
        {
            return "dialog.input_assignment.category_file_operations";
        }

        if (id.Equals(CommandIds.BrowserMarkAllFiles, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserMarkAllItems, StringComparison.OrdinalIgnoreCase))
        {
            return "dialog.input_assignment.category_mark";
        }

        if (id.Equals(CommandIds.BrowserNavigateParent, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserNavigateBack, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserNavigateForward, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserCursorTop, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserCursorBottom, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserTabNext, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserTabPrevious, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserTabCategoryAdd, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserTabCategoryRename, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserTabCategoryDelete, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserTabCategoryMoveLeft, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserTabCategoryMoveRight, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserPathEntryOpen, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserTabCategoryNext, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserTabCategoryPrevious, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserTabClose, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserTabRestoreClosed, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserTabNew, StringComparison.OrdinalIgnoreCase))
        {
            return "dialog.input_assignment.category_navigation_history";
        }

        if (id.Equals(CommandIds.BrowserReload, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserSort, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserFilter, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserTree, StringComparison.OrdinalIgnoreCase))
        {
            return "dialog.input_assignment.category_view_list";
        }

        if (id.Equals(CommandIds.BrowserOpenMarkSlot, StringComparison.OrdinalIgnoreCase))
        {
            return "dialog.input_assignment.category_mark_slots";
        }

        if (id.Equals(CommandIds.BrowserOpenExplorer, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserOpenShell, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserOpenExternalEditor, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserOpenCommandPrompt, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserQuickAccess, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserLogdisk, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.BrowserPreview, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.ArchiveUnpack, StringComparison.OrdinalIgnoreCase))
        {
            return "dialog.input_assignment.category_integrations";
        }

        if (id.Equals(CommandIds.BrowserShowHelp, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.AppOpenSystemInformation, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.AppOpenNewInstance, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.AppOpenControlPanel, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.AppOpenSettings, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.AppOpenCommandLauncher, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.AppOpenCommandList, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(CommandIds.AppOpenManagedTrash, StringComparison.OrdinalIgnoreCase))
        {
            return "dialog.input_assignment.category_app_help";
        }

        return "dialog.input_assignment.category_other";
    }

    private static int GetCommandCategoryOrder(string category)
    {
        return category switch
        {
            "dialog.input_assignment.category_file_operations" => 0,
            "dialog.input_assignment.category_mark" => 1,
            "dialog.input_assignment.category_navigation_history" => 2,
            "dialog.input_assignment.category_view_list" => 3,
            "dialog.input_assignment.category_mark_slots" => 4,
            "dialog.input_assignment.category_integrations" => 5,
            "dialog.input_assignment.category_app_help" => 6,
            _ => 9
        };
    }

    private static int GetCommandDisplayOrder(CommandDefinition command)
    {
        string id = command.Id;
        if (id.Equals(CommandIds.FileCopy, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (id.Equals(CommandIds.BrowserExecute, StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        if (id.Equals(CommandIds.BrowserDefaultOpen, StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        if (id.Equals(CommandIds.BrowserDefaultOpenMarked, StringComparison.OrdinalIgnoreCase))
        {
            return 3;
        }

        if (id.Equals(CommandIds.BrowserOpenCommandDialog, StringComparison.OrdinalIgnoreCase))
        {
            return 4;
        }

        if (id.Equals(CommandIds.FileMove, StringComparison.OrdinalIgnoreCase))
        {
            return 5;
        }

        if (id.Equals(CommandIds.FileRename, StringComparison.OrdinalIgnoreCase))
        {
            return 6;
        }

        if (id.Equals(CommandIds.FileDelete, StringComparison.OrdinalIgnoreCase))
        {
            return 7;
        }

        if (id.Equals(CommandIds.FileDeletePermanent, StringComparison.OrdinalIgnoreCase))
        {
            return 7;
        }

        if (id.Equals(CommandIds.BrowserChangeAttributes, StringComparison.OrdinalIgnoreCase))
        {
            return 8;
        }

        if (id.Equals(CommandIds.ClipboardPaste, StringComparison.OrdinalIgnoreCase))
        {
            return 20;
        }

        if (id.Equals(CommandIds.BrowserCopyFullPath, StringComparison.OrdinalIgnoreCase))
        {
            return 30;
        }

        if (id.Equals(CommandIds.BrowserMarkAllFiles, StringComparison.OrdinalIgnoreCase))
        {
            return 40;
        }

        if (id.Equals(CommandIds.BrowserMarkAllItems, StringComparison.OrdinalIgnoreCase))
        {
            return 41;
        }

        if (id.Equals(CommandIds.EditUndo, StringComparison.OrdinalIgnoreCase))
        {
            return 50;
        }

        if (id.Equals(CommandIds.EditRedo, StringComparison.OrdinalIgnoreCase))
        {
            return 51;
        }

        if (id.Equals(CommandIds.BrowserCreateDirectory, StringComparison.OrdinalIgnoreCase))
        {
            return 60;
        }

        if (id.Equals(CommandIds.BrowserCreateFile, StringComparison.OrdinalIgnoreCase))
        {
            return 61;
        }

        if (id.Equals(CommandIds.BrowserPreview, StringComparison.OrdinalIgnoreCase))
        {
            return 62;
        }

        if (id.Equals(CommandIds.BrowserPathEntryOpen, StringComparison.OrdinalIgnoreCase))
        {
            return 63;
        }

        if (id.Equals(CommandIds.BrowserOpenCommandPrompt, StringComparison.OrdinalIgnoreCase))
        {
            return 64;
        }

        if (id.Equals(CommandIds.BrowserTabCategoryAdd, StringComparison.OrdinalIgnoreCase))
        {
            return 65;
        }

        if (id.Equals(CommandIds.BrowserTabCategoryRename, StringComparison.OrdinalIgnoreCase))
        {
            return 66;
        }

        if (id.Equals(CommandIds.BrowserTabCategoryDelete, StringComparison.OrdinalIgnoreCase))
        {
            return 67;
        }

        if (id.Equals(CommandIds.BrowserTabCategoryMoveLeft, StringComparison.OrdinalIgnoreCase))
        {
            return 68;
        }

        if (id.Equals(CommandIds.BrowserTabCategoryMoveRight, StringComparison.OrdinalIgnoreCase))
        {
            return 69;
        }

        if (id.Equals(CommandIds.ArchivePack, StringComparison.OrdinalIgnoreCase))
        {
            return 70;
        }

        return 100;
    }

    private IReadOnlyList<CommandDefinition> GetAssignableCommands()
    {
        return GetFeatureCommands()
            .Where(static c => (c.InputSurfaces & (CommandInputSurface.Keyboard | CommandInputSurface.FunctionBar)) != 0)
            .ToArray();
    }

    private IReadOnlyList<CommandDefinition> GetKeyboardAssignableCommands()
    {
        return GetFeatureCommands()
            .Where(command =>
                IsEditableCommand(command.Id) &&
                (command.InputSurfaces & CommandInputSurface.Keyboard) != 0)
            .ToArray();
    }

    private IReadOnlyList<CommandDefinition> GetMouseGestureAssignableCommandsForDialog()
    {
        return _registry.GetMouseGestureAssignableCommands();
    }

    private IReadOnlyList<CommandDefinition> GetFeatureCommands()
    {
        var baseCommands = _registry.GetAll()
            .Where(static c =>
                c.Scope == CommandScope.Browser || c.Scope == CommandScope.Global)
            .ToDictionary(static c => c.Id, StringComparer.OrdinalIgnoreCase);

        foreach (string commandId in _settingsDraft.BrowserKeyCommandOverrides.Keys)
        {
            if (baseCommands.ContainsKey(commandId))
            {
                continue;
            }

            CommandDefinition? found = _registry.Find(commandId);
            if (found != null && !found.IsDangerous)
            {
                baseCommands[commandId] = found;
            }
        }

        foreach (string commandId in InputSettings.DefaultMouseGestureCommandMap.Values)
        {
            if (string.Equals(commandId, InputSettings.MouseGestureUnassignedCommandId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (baseCommands.ContainsKey(commandId))
            {
                continue;
            }

            CommandDefinition? found = _registry.Find(commandId);
            if (found != null && !found.IsDangerous)
            {
                baseCommands[commandId] = found;
            }
        }

        foreach (string? commandId in GetAllFunctionAssignments())
        {
            if (string.IsNullOrWhiteSpace(commandId))
            {
                continue;
            }

            if (baseCommands.ContainsKey(commandId))
            {
                continue;
            }

            CommandDefinition? found = _registry.Find(commandId);
            if (found != null && !found.IsDangerous)
            {
                baseCommands[commandId] = found;
            }
        }

        return baseCommands.Values.ToArray();
    }

    private IEnumerable<string?> GetAllFunctionAssignments()
    {
        foreach (string? commandId in _settingsDraft.FunctionBarCommandOverridesStandard.Values) yield return commandId;
        foreach (string? commandId in _settingsDraft.FunctionBarCommandOverridesFdCompatible.Values) yield return commandId;
        foreach (string? commandId in _settingsDraft.FunctionBarCommandOverridesShiftStandard.Values) yield return commandId;
        foreach (string? commandId in _settingsDraft.FunctionBarCommandOverridesShiftFdCompatible.Values) yield return commandId;
        foreach (string? commandId in _settingsDraft.FunctionBarCommandOverridesCtrlStandard.Values) yield return commandId;
        foreach (string? commandId in _settingsDraft.FunctionBarCommandOverridesCtrlFdCompatible.Values) yield return commandId;
        foreach (string? commandId in _settingsDraft.FunctionBarCommandOverridesAltStandard.Values) yield return commandId;
        foreach (string? commandId in _settingsDraft.FunctionBarCommandOverridesAltFdCompatible.Values) yield return commandId;
    }

    private void RefreshFunctionGrid()
    {
        if (_deferInitialProjection && !_viewsInitialized && !_initializingViews) return;
        RefreshFunctionGridPreservingSelection(preserveSelection: true);
    }

    private void RefreshFunctionGridPreservingSelection(bool preserveSelection, ViewProjection? projection = null)
    {
        projection ??= CreateViewProjection();
        int? selectedSlot = null;
        int selectedColumnIndex = 0;
        if (preserveSelection && _functionGrid.CurrentRow?.Tag is ValueTuple<int, FunctionLayer, bool, bool> currentTag)
        {
            selectedSlot = currentTag.Item1;
            selectedColumnIndex = _functionGrid.CurrentCell?.ColumnIndex ?? 0;
        }

        _functionGrid.Rows.Clear();
        bool isFdCompatible = string.Equals(ResolveProfileValue(), InputSettings.FdCompatibleProfileValue, StringComparison.OrdinalIgnoreCase);
        FunctionKeyProfile profile = isFdCompatible ? FunctionKeyProfile.FDCompatible : FunctionKeyProfile.Standard;
        FunctionLayer layer = GetSelectedFunctionLayer();
        Dictionary<string, FunctionBarLabelOverride> labelOverrides = GetFunctionBarLabelOverrideMap(layer, isFdCompatible);
        bool supportsLabelOverride = true;
        if (_functionGrid.Columns["Command"] is DataGridViewComboBoxColumn comboColumn)
        {
            comboColumn.ReadOnly = false;
        }

        for (int slot = 1; slot <= 12; slot++)
        {
            string slotKey = $"F{slot}";
            string slotDisplay = layer switch
            {
                FunctionLayer.Shift => $"Shift+F{slot}",
                FunctionLayer.Ctrl => $"Ctrl+F{slot}",
                FunctionLayer.Alt => $"Alt+F{slot}",
                _ => $"F{slot}"
            };
            string? effectiveCommandId = ResolveFunctionCommandId(profile, slot, layer);
            Dictionary<string, string?> layerMap = GetOverrideMap(layer, isFdCompatible);
            bool hasOverride = layerMap.ContainsKey(slotKey);
            string? commandValue;
            if (!hasOverride && !string.IsNullOrWhiteSpace(effectiveCommandId))
            {
                commandValue = effectiveCommandId;
            }
            else if (hasOverride && layerMap.TryGetValue(slotKey, out string? overridden))
            {
                commandValue = string.IsNullOrWhiteSpace(overridden) ? InputSettings.MouseGestureUnassignedCommandId : overridden;
            }
            else
            {
                commandValue = InputSettings.MouseGestureUnassignedCommandId;
            }

            bool isReserved = layer == FunctionLayer.Alt && slot == 4;
            string? activeCommandId = isReserved
                ? ReservedFunctionSlotCommandId
                : ResolveFunctionGridActiveCommandId(commandValue, effectiveCommandId);
            string baseDisplayLabel = isReserved
                ? UiText.Get("dialog.input_assignment.windows_close")
                : ResolveFunctionBarBaseDisplayLabel(profile, slot, layer);
            string displayLabel = ResolveFunctionBarDisplayLabel(profile, slot, layer, activeCommandId, labelOverrides);
            string normalKeyText = isReserved || string.IsNullOrWhiteSpace(activeCommandId) || string.Equals(activeCommandId, InputSettings.MouseGestureUnassignedCommandId, StringComparison.OrdinalIgnoreCase) ? UiText.Get("dialog.input_assignment.none") : string.Join(", ", Projected(projection.Shortcuts, activeCommandId, UiText.Get("dialog.input_assignment.unassigned")));
            string descriptionText = isReserved
                ? UiText.Get("dialog.input_assignment.windows_close_description")
                : ResolveFunctionBarDescriptionText(activeCommandId);
            bool hasLabelOverride = !isReserved && HasFunctionBarLabelOverride(slotKey, activeCommandId, baseDisplayLabel, labelOverrides);
            int row = _functionGrid.Rows.Add(
                slotDisplay,
                displayLabel,
                isReserved ? ReservedFunctionSlotCommandId : commandValue,
                normalKeyText,
                descriptionText);
            if (isReserved && _functionGrid.Rows[row].Cells["Command"] is DataGridViewComboBoxCell reservedCell)
            {
                reservedCell.DataSource = new[]
                {
                    new CommandOption(UiText.Get("dialog.input_assignment.reserved_unavailable"), ReservedFunctionSlotCommandId)
                };
                reservedCell.Value = ReservedFunctionSlotCommandId;
            }
            _functionGrid.Rows[row].Tag = (slot, layer, hasOverride, isReserved);
            DataGridViewCell labelCell = _functionGrid.Rows[row].Cells["Label"];
            labelCell.ReadOnly = !supportsLabelOverride || isReserved;
            if (!supportsLabelOverride || isReserved)
            {
                labelCell.Style.BackColor = Color.FromArgb(240, 244, 248);
                labelCell.Style.ForeColor = Color.DimGray;
            }
            else if (hasLabelOverride)
            {
                labelCell.Style.ForeColor = SystemColors.HotTrack;
            }
            else
            {
                labelCell.Style.ForeColor = SystemColors.WindowText;
            }
            if (isReserved)
            {
                DataGridViewCell commandCell = _functionGrid.Rows[row].Cells[2];
                commandCell.ReadOnly = true;
                commandCell.Style.BackColor = Color.FromArgb(240, 244, 248);
                commandCell.Style.ForeColor = Color.DimGray;
            }
            else
            {
                _functionGrid.Rows[row].DefaultCellStyle.ForeColor = SystemColors.WindowText;
            }
            _functionGrid.Rows[row].Cells["Command"].Style.ForeColor = hasOverride ? SystemColors.HotTrack : SystemColors.WindowText;
        }

        if (selectedSlot.HasValue)
        {
            RestoreFunctionGridSelection(selectedSlot.Value, selectedColumnIndex);
        }
        else if (_functionGrid.Rows.Count > 0 && _functionGrid.CurrentCell == null)
        {
            _functionGrid.CurrentCell = _functionGrid.Rows[0].Cells[0];
        }
    }

    private void RestoreFunctionGridSelection(int slot, int columnIndex)
    {
        foreach (DataGridViewRow row in _functionGrid.Rows)
        {
            if (row.Tag is not ValueTuple<int, FunctionLayer, bool, bool> rowTag || rowTag.Item1 != slot)
            {
                continue;
            }

            int safeColumnIndex = Math.Max(0, Math.Min(columnIndex, row.Cells.Count - 1));
            _functionGrid.CurrentCell = row.Cells[safeColumnIndex];
            row.Selected = true;
            return;
        }
    }

    private string ResolveFunctionCommandDisplayLabel(string? commandId)
    {
        if (string.IsNullOrWhiteSpace(commandId) || string.Equals(commandId, InputSettings.MouseGestureUnassignedCommandId, StringComparison.OrdinalIgnoreCase))
        {
            return UiText.Get("dialog.input_assignment.unassigned");
        }

        if (_commandById.ContainsKey(commandId))
        {
            return FunctionKeyProfileService.ResolveFunctionBarShortLabel(commandId);
        }

        return commandId;
    }

    private string? GetFunctionGridActiveCommandIdForRow(int rowIndex)
    {
        if (rowIndex < 0 || rowIndex >= _functionGrid.Rows.Count)
        {
            return null;
        }

        if (_functionGrid.Rows[rowIndex].Tag is not ValueTuple<int, FunctionLayer, bool, bool> rowTag)
        {
            return null;
        }

        int slot = rowTag.Item1;
        FunctionLayer layer = rowTag.Item2;
        bool isFdCompatible = string.Equals(ResolveProfileValue(), InputSettings.FdCompatibleProfileValue, StringComparison.OrdinalIgnoreCase);
        string? currentCommandValue = _functionGrid.Rows[rowIndex].Cells["Command"].Value?.ToString();
        string? defaultCommandId = ResolveFunctionCommandId(
            isFdCompatible ? FunctionKeyProfile.FDCompatible : FunctionKeyProfile.Standard,
            slot,
            layer);
        return ResolveFunctionGridActiveCommandId(currentCommandValue, defaultCommandId);
    }

    private bool CanEditFunctionGridLabel(int rowIndex)
    {
        if (rowIndex < 0 || rowIndex >= _functionGrid.Rows.Count)
        {
            return false;
        }

        if (_functionGrid.Rows[rowIndex].Tag is not ValueTuple<int, FunctionLayer, bool, bool> rowTag || rowTag.Item4)
        {
            return false;
        }

        string? activeCommandId = GetFunctionGridActiveCommandIdForRow(rowIndex);
        if (string.IsNullOrWhiteSpace(activeCommandId) ||
            string.Equals(activeCommandId, InputSettings.MouseGestureUnassignedCommandId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    private void CommitFunctionGridLabelEdit(int rowIndex)
    {
        if (!CanEditFunctionGridLabel(rowIndex) ||
            _functionGrid.Rows[rowIndex].Tag is not ValueTuple<int, FunctionLayer, bool, bool> rowTag)
        {
            return;
        }

        bool isFdCompatible = string.Equals(ResolveProfileValue(), InputSettings.FdCompatibleProfileValue, StringComparison.OrdinalIgnoreCase);
        string slotKey = $"F{rowTag.Item1}";
        string? activeCommandId = GetFunctionGridActiveCommandIdForRow(rowIndex);
        FunctionLayer layer = rowTag.Item2;
        FunctionKeyProfile profile = isFdCompatible ? FunctionKeyProfile.FDCompatible : FunctionKeyProfile.Standard;
        Dictionary<string, FunctionBarLabelOverride> labelOverrides = GetFunctionBarLabelOverrideMap(layer, isFdCompatible);
        string input = _functionGrid.Rows[rowIndex].Cells["Label"].Value?.ToString() ?? string.Empty;

        if (string.Equals(input, _functionLabelEditingOriginalText, StringComparison.Ordinal))
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(input) && !ValidateFunctionBarLabel(input, out _))
        {
            RestoreFunctionGridLabelCell(rowIndex, rowTag.Item1, rowTag.Item2, rowTag.Item4, activeCommandId, isFdCompatible, labelOverrides);
            return;
        }

        if (string.IsNullOrWhiteSpace(input))
        {
            labelOverrides.Remove(slotKey);
            SetFunctionBarLabelOverrideMap(layer, isFdCompatible, labelOverrides);
            RestoreFunctionGridLabelCell(rowIndex, rowTag.Item1, rowTag.Item2, rowTag.Item4, activeCommandId, isFdCompatible, labelOverrides);
            return;
        }

        string normalized = InputSettings.NormalizeFunctionBarLabelText(input);
        string defaultShortLabel = ResolveFunctionBarBaseDisplayLabel(profile, rowTag.Item1, layer);
        if (string.Equals(normalized, defaultShortLabel, StringComparison.OrdinalIgnoreCase))
        {
            labelOverrides.Remove(slotKey);
        }
        else
        {
            labelOverrides[slotKey] = new FunctionBarLabelOverride
            {
                CommandId = activeCommandId!,
                Label = normalized
            };
        }

        SetFunctionBarLabelOverrideMap(layer, isFdCompatible, labelOverrides);
        RestoreFunctionGridLabelCell(rowIndex, rowTag.Item1, rowTag.Item2, rowTag.Item4, activeCommandId, isFdCompatible, labelOverrides);
    }

    private void RestoreFunctionGridLabelCell(
        int rowIndex,
        int slot,
        FunctionLayer layer,
        bool isReserved,
        string? activeCommandId,
        bool isFdCompatible,
        Dictionary<string, FunctionBarLabelOverride> labelOverrides)
    {
        if (rowIndex < 0 || rowIndex >= _functionGrid.Rows.Count)
        {
            return;
        }

        string slotKey = $"F{slot}";
        DataGridViewRow row = _functionGrid.Rows[rowIndex];
        DataGridViewCell labelCell = row.Cells["Label"];
        bool supportsLabelOverride = true;
        bool hasCommandOverride = GetOverrideMap(layer, isFdCompatible).ContainsKey(slotKey);
        FunctionKeyProfile profile = string.Equals(ResolveProfileValue(), InputSettings.FdCompatibleProfileValue, StringComparison.OrdinalIgnoreCase)
            ? FunctionKeyProfile.FDCompatible
            : FunctionKeyProfile.Standard;
        string baseDisplayLabel = isReserved
            ? UiText.Get("dialog.input_assignment.windows_close")
            : ResolveFunctionBarBaseDisplayLabel(profile, slot, layer);
        bool hasLabelOverride = !isReserved && HasFunctionBarLabelOverride(slotKey, activeCommandId, baseDisplayLabel, labelOverrides);

        labelCell.Value = ResolveFunctionBarDisplayLabel(profile, slot, layer, activeCommandId, labelOverrides);
        labelCell.ReadOnly = !supportsLabelOverride || isReserved;
        labelCell.ErrorText = string.Empty;

        if (!supportsLabelOverride || isReserved)
        {
            labelCell.Style.BackColor = Color.FromArgb(240, 244, 248);
            labelCell.Style.ForeColor = Color.DimGray;
        }
        else if (hasLabelOverride)
        {
            labelCell.Style.BackColor = Color.White;
            labelCell.Style.ForeColor = SystemColors.HotTrack;
        }
        else
        {
            labelCell.Style.BackColor = Color.White;
            labelCell.Style.ForeColor = SystemColors.WindowText;
        }

        row.Tag = (slot, layer, hasCommandOverride, isReserved);
        row.DefaultCellStyle.ForeColor = hasLabelOverride
            ? SystemColors.HotTrack
            : SystemColors.WindowText;
        row.Cells["Command"].Style.ForeColor = hasCommandOverride ? SystemColors.HotTrack : SystemColors.WindowText;
    }

    internal static bool ValidateFunctionBarLabel(string input, out string errorMessage)
    {
        errorMessage = string.Empty;
        string normalized = InputSettings.NormalizeFunctionBarLabelText(input);

        if (normalized.Contains(":") || normalized.Contains("："))
        {
            errorMessage = UiText.Get("dialog.input_assignment.label_colon_invalid");
            return false;
        }

        if (normalized.Contains("\n") || normalized.Contains("\r") || normalized.Contains("\t"))
        {
            errorMessage = UiText.Get("dialog.input_assignment.label_whitespace_invalid");
            return false;
        }

        if (GetFunctionBarLabelDisplayCellCount(normalized) > FunctionBarLabelMaxDisplayCells)
        {
            errorMessage = UiText.Get("dialog.input_assignment.label_too_long");
            return false;
        }

        if (System.Text.RegularExpressions.Regex.IsMatch(normalized, @"^(F\d+|Shift\+F\d+)\s*:?", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            errorMessage = UiText.Get("dialog.input_assignment.label_key_notation_invalid");
            return false;
        }

        return true;
    }

    private static int GetFunctionBarLabelDisplayCellCount(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return 0;
        }

        int cells = 0;
        TextElementEnumerator enumerator = StringInfo.GetTextElementEnumerator(value);
        while (enumerator.MoveNext())
        {
            cells += IsFunctionBarLabelSingleCell(enumerator.GetTextElement()) ? 1 : 2;
        }

        return cells;
    }

    private static bool IsFunctionBarLabelSingleCell(string textElement)
    {
        if (string.IsNullOrEmpty(textElement))
        {
            return true;
        }

        if (!System.Text.Rune.TryGetRuneAt(textElement, 0, out System.Text.Rune rune))
        {
            return false;
        }

        int scalar = rune.Value;
        return (scalar >= 0x0020 && scalar <= 0x007E) || (scalar >= 0xFF61 && scalar <= 0xFF9F);
    }

    private Dictionary<string, FunctionBarLabelOverride> GetFunctionBarLabelOverrideMap(FunctionLayer layer, bool isFdCompatible)
    {
        Dictionary<string, FunctionBarLabelOverride> source = layer switch
        {
            FunctionLayer.Shift => isFdCompatible ? _settingsDraft.FunctionBarLabelOverridesShiftFdCompatible : _settingsDraft.FunctionBarLabelOverridesShiftStandard,
            FunctionLayer.Ctrl => isFdCompatible ? _settingsDraft.FunctionBarLabelOverridesCtrlFdCompatible : _settingsDraft.FunctionBarLabelOverridesCtrlStandard,
            FunctionLayer.Alt => isFdCompatible ? _settingsDraft.FunctionBarLabelOverridesAltFdCompatible : _settingsDraft.FunctionBarLabelOverridesAltStandard,
            _ => isFdCompatible ? _settingsDraft.FunctionBarLabelOverridesFdCompatible : _settingsDraft.FunctionBarLabelOverridesStandard
        };
        return new Dictionary<string, FunctionBarLabelOverride>(source ?? new Dictionary<string, FunctionBarLabelOverride>(), StringComparer.OrdinalIgnoreCase);
    }

    private void SetFunctionBarLabelOverrideMap(FunctionLayer layer, bool isFdCompatible, Dictionary<string, FunctionBarLabelOverride> map)
    {
        if (layer == FunctionLayer.Shift)
        {
            if (isFdCompatible) _settingsDraft.FunctionBarLabelOverridesShiftFdCompatible = map;
            else _settingsDraft.FunctionBarLabelOverridesShiftStandard = map;
        }
        else if (layer == FunctionLayer.Ctrl)
        {
            if (isFdCompatible) _settingsDraft.FunctionBarLabelOverridesCtrlFdCompatible = map;
            else _settingsDraft.FunctionBarLabelOverridesCtrlStandard = map;
        }
        else if (layer == FunctionLayer.Alt)
        {
            if (isFdCompatible) _settingsDraft.FunctionBarLabelOverridesAltFdCompatible = map;
            else _settingsDraft.FunctionBarLabelOverridesAltStandard = map;
        }
        else
        {
            if (isFdCompatible) _settingsDraft.FunctionBarLabelOverridesFdCompatible = map;
            else _settingsDraft.FunctionBarLabelOverridesStandard = map;
        }
    }

    private string ResolveFunctionBarDisplayLabel(
        FunctionKeyProfile profile,
        int slot,
        FunctionLayer layer,
        string? commandId,
        Dictionary<string, FunctionBarLabelOverride> labelOverrides)
    {
        if (string.IsNullOrWhiteSpace(commandId) ||
            string.Equals(commandId, InputSettings.MouseGestureUnassignedCommandId, StringComparison.OrdinalIgnoreCase))
        {
            return UiText.Get("dialog.input_assignment.unassigned");
        }

        if (string.Equals(commandId, ReservedFunctionSlotCommandId, StringComparison.OrdinalIgnoreCase))
        {
            return UiText.Get("dialog.input_assignment.windows_close");
        }

        return FunctionKeyProfileService.ResolveFunctionBarDisplayLabel(
            profile,
            slot,
            layer == FunctionLayer.Shift,
            layer == FunctionLayer.Ctrl,
            layer == FunctionLayer.Alt,
            commandId,
            labelOverrides);
    }

    private string ResolveFunctionBarBaseDisplayLabel(FunctionKeyProfile profile, int slot, FunctionLayer layer)
    {
        return FunctionKeyProfileService.ResolveFunctionBarDefaultDisplayLabel(
            profile,
            slot,
            layer == FunctionLayer.Shift,
            layer == FunctionLayer.Ctrl,
            layer == FunctionLayer.Alt);
    }

    private static bool HasFunctionBarLabelOverride(string slotKey, string? commandId, string baseDisplayLabel, Dictionary<string, FunctionBarLabelOverride> labelOverrides)
    {
        return !string.IsNullOrWhiteSpace(commandId) &&
               !string.Equals(commandId, InputSettings.MouseGestureUnassignedCommandId, StringComparison.OrdinalIgnoreCase) &&
               labelOverrides.TryGetValue(slotKey, out FunctionBarLabelOverride? labelOverride) &&
               labelOverride != null &&
               string.Equals(labelOverride.CommandId, commandId, StringComparison.OrdinalIgnoreCase) &&
               !string.IsNullOrWhiteSpace(labelOverride.Label) &&
               !string.Equals(InputSettings.NormalizeFunctionBarLabelText(labelOverride.Label), InputSettings.NormalizeFunctionBarLabelText(baseDisplayLabel), StringComparison.OrdinalIgnoreCase);
    }

    private string ResolveFunctionBarNormalKeyText(string? commandId)
    {
        if (string.IsNullOrWhiteSpace(commandId) || string.Equals(commandId, InputSettings.MouseGestureUnassignedCommandId, StringComparison.OrdinalIgnoreCase))
        {
            return UiText.Get("dialog.input_assignment.none");
        }

        List<string> shortcuts = GetEffectiveShortcutKeys(commandId);
        return shortcuts.Count == 0 ? UiText.Get("dialog.input_assignment.none") : string.Join(", ", shortcuts);
    }

    private string ResolveFunctionBarDescriptionText(string? commandId)
    {
        if (string.IsNullOrWhiteSpace(commandId) || string.Equals(commandId, InputSettings.MouseGestureUnassignedCommandId, StringComparison.OrdinalIgnoreCase))
        {
            return UiText.Get("dialog.input_assignment.slot_unassigned_description");
        }

        if (string.Equals(commandId, ReservedFunctionSlotCommandId, StringComparison.OrdinalIgnoreCase))
        {
            return UiText.Get("dialog.input_assignment.windows_close_description");
        }

        if (_commandById.TryGetValue(commandId, out CommandDefinition? command))
        {
            return CommandLocalization.ResolveDescription(command);
        }

        return UiText.Format("dialog.input_assignment.unknown_command_id", commandId);
    }

    private string? ResolveFunctionGridActiveCommandId(string? commandValue, string? defaultCommandId)
    {
        if (string.IsNullOrWhiteSpace(commandValue) ||
            string.Equals(commandValue, "__default__", StringComparison.OrdinalIgnoreCase))
        {
            return defaultCommandId;
        }

        return commandValue;
    }

    private FunctionLayer GetSelectedFunctionLayer()
    {
        return _functionLayerTabs.SelectedIndex switch
        {
            1 => FunctionLayer.Shift,
            2 => FunctionLayer.Ctrl,
            3 => FunctionLayer.Alt,
            _ => FunctionLayer.Normal
        };
    }

    private string? ResolveFunctionCommandId(FunctionKeyProfile profile, int slot, FunctionLayer layer)
    {
        return FunctionKeyProfileService.ResolveFunctionBarCommandId(
            profile,
            slot,
            _settingsDraft.FunctionBarCommandOverridesStandard,
            _settingsDraft.FunctionBarCommandOverridesFdCompatible,
            _settingsDraft.FunctionBarCommandOverridesShiftStandard,
            _settingsDraft.FunctionBarCommandOverridesShiftFdCompatible,
            layer == FunctionLayer.Shift,
            _settingsDraft.FunctionBarCommandOverridesCtrlStandard,
            _settingsDraft.FunctionBarCommandOverridesCtrlFdCompatible,
            _settingsDraft.FunctionBarCommandOverridesAltStandard,
            _settingsDraft.FunctionBarCommandOverridesAltFdCompatible,
            layer == FunctionLayer.Ctrl,
            layer == FunctionLayer.Alt);
    }

    private void RefreshGestureGrid()
    {
        _gestureGrid.Rows.Clear();
        var map = GetEffectiveMouseGestureCommandMap();
        foreach (string gesture in GetGestureDisplayOrder())
        {
            string commandId = map.TryGetValue(gesture, out string? mapped)
                ? mapped
                : (InputSettings.DefaultMouseGestureCommandMap.TryGetValue(gesture, out string? defaultCommandId)
                    ? defaultCommandId
                    : InputSettings.MouseGestureUnassignedCommandId);
            _commandById.TryGetValue(commandId, out CommandDefinition? command);
            bool isUnassigned = string.Equals(commandId, InputSettings.MouseGestureUnassignedCommandId, StringComparison.OrdinalIgnoreCase);
            string gestureDisplay = ToGestureDirectionLabel(gesture);
            string description = isUnassigned
                ? UiText.Get("dialog.input_assignment.gesture_disabled")
                : command is null ? string.Empty : CommandLocalization.ResolveDescription(command);
            int row = _gestureGrid.Rows.Add(
                gestureDisplay,
                isUnassigned ? InputSettings.MouseGestureUnassignedCommandId : commandId,
                description);
            _gestureGrid.Rows[row].Tag = (gesture, commandId);
        }
    }

    private List<string> GetEffectiveShortcutKeys(string commandId)
    {
        var overrides = InputSettings.NormalizeBrowserKeyCommandOverrides(_settingsDraft.BrowserKeyCommandOverrides);
        List<string> effective = BrowserCommandBindingResolver
            .ResolveEffectiveKeyCommandMap(
                ResolveProfileValue(),
                overrides,
                _registry,
                _settingsDraft.CommandLauncherShortcut)
            .Where(pair => string.Equals(pair.Value, commandId, StringComparison.OrdinalIgnoreCase))
            .Select(pair => _settingsDraft.EnableShiftIncrementalSearch && BrowserCommandBindingResolver.IsStrictShiftLetterGesture(pair.Key)
                ? UiText.Format("dialog.input_assignment.search_priority_disabled_key", pair.Key)
                : pair.Key)
            .OrderBy(static key => key, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return effective.Count == 0 ? new List<string> { UiText.Get("dialog.input_assignment.unassigned") } : effective;
    }

    private List<string> GetFunctionSlotsForCommand(string commandId)
    {
        bool isFdCompatible = string.Equals(ResolveProfileValue(), InputSettings.FdCompatibleProfileValue, StringComparison.OrdinalIgnoreCase);
        FunctionKeyProfile profile = isFdCompatible ? FunctionKeyProfile.FDCompatible : FunctionKeyProfile.Standard;
        var slots = new List<string>();
        for (int slot = 1; slot <= 12; slot++)
        {
            string? normalId = ResolveFunctionCommandId(profile, slot, FunctionLayer.Normal);
            if (string.Equals(normalId, commandId, StringComparison.OrdinalIgnoreCase))
            {
                slots.Add($"F{slot}");
            }

            string? shiftId = ResolveFunctionCommandId(profile, slot, FunctionLayer.Shift);
            if (string.Equals(shiftId, commandId, StringComparison.OrdinalIgnoreCase))
            {
                slots.Add($"Shift+F{slot}");
            }
            string? ctrlId = ResolveFunctionCommandId(profile, slot, FunctionLayer.Ctrl);
            if (string.Equals(ctrlId, commandId, StringComparison.OrdinalIgnoreCase))
            {
                slots.Add($"Ctrl+F{slot}");
            }
            string? altId = ResolveFunctionCommandId(profile, slot, FunctionLayer.Alt);
            if (string.Equals(altId, commandId, StringComparison.OrdinalIgnoreCase))
            {
                slots.Add($"Alt+F{slot}");
            }
        }

        return slots.Count == 0 ? new List<string> { "(なし)" } : slots;
    }

    private List<string> GetGesturesForCommand(string commandId)
    {
        var map = GetEffectiveMouseGestureCommandMap();
        List<string> gestures = map
            .Where(kv => string.Equals(kv.Value, commandId, StringComparison.OrdinalIgnoreCase))
            .Select(kv => kv.Key)
            .OrderBy(static x => x, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return gestures.Count == 0 ? new List<string> { UiText.Get("dialog.input_assignment.none") } : gestures;
    }

    private Dictionary<string, string> GetEffectiveMouseGestureCommandMap()
    {
        var map = new Dictionary<string, string>(InputSettings.DefaultMouseGestureCommandMap, StringComparer.OrdinalIgnoreCase);
        foreach ((string gesture, string commandId) in InputSettings.NormalizeMouseGestureCommandMap(_settingsDraft.MouseGestureCommandMap))
        {
            map[gesture] = commandId;
        }

        return map;
    }

    private static string ToGestureDirectionLabel(string gesture)
    {
        return gesture.Replace("L", UiText.Get("dialog.input_assignment.direction_left"))
            .Replace("R", UiText.Get("dialog.input_assignment.direction_right"))
            .Replace("U", UiText.Get("dialog.input_assignment.direction_up"))
            .Replace("D", UiText.Get("dialog.input_assignment.direction_down"));
    }

    private static IReadOnlyList<string> GetGestureDisplayOrder()
    {
        return new[]
        {
            "U", "UR", "UL", "UD",
            "R", "RU", "RL", "RD",
            "D", "DU", "DL", "DR",
            "L", "LU", "LR", "LD"
        };
    }

    private void FeatureGrid_KeyDown(object? sender, KeyEventArgs e)
    {
        if (_featureGrid.CurrentRow?.Tag is not string commandId || _featureGrid.CurrentCell == null)
        {
            return;
        }

        if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.F2)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            OpenFeatureEditorByColumn(commandId, _featureGrid.CurrentCell.ColumnIndex);
        }
        else if (e.KeyCode == Keys.Delete)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            DeleteFeatureAssignment(commandId, _featureGrid.CurrentCell.ColumnIndex);
        }
    }

    private void FeatureGrid_CellDoubleClick(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0 || _featureGrid.Rows[e.RowIndex].Tag is not string commandId)
        {
            return;
        }

        OpenFeatureEditorByColumn(commandId, e.ColumnIndex);
    }

    private void OpenFeatureEditorByColumn(string commandId, int col)
    {
        if (!IsEditableCommand(commandId))
        {
            MessageBox.Show(this, UiText.Get("dialog.input_assignment.read_only_feature"), UiText.Get("dialog.input_assignment.edit_unavailable"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (col == 2)
        {
            OpenShortcutEditor(commandId);
        }
        else if (col == 3)
        {
            OpenFunctionEditor(commandId);
        }
        else if (col == 4)
        {
            if (!IsMouseGestureAssignableCommand(commandId))
            {
                MessageBox.Show(this, UiText.Get("dialog.input_assignment.gesture_safety_restricted"), UiText.Get("dialog.input_assignment.assignment_unavailable"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            OpenGestureEditor(commandId);
        }
    }

    private void DeleteFeatureAssignment(string commandId, int col)
    {
        if (!IsEditableCommand(commandId))
        {
            return;
        }

        if (col == 2)
        {
            var overrides = InputSettings.NormalizeBrowserKeyCommandOverrides(_settingsDraft.BrowserKeyCommandOverrides);
            bool hasOverride = overrides.TryGetValue(commandId, out List<string>? existing);
            List<string> working = InputSettings.NormalizeBrowserKeyGestures(existing ?? new List<string>());
            IReadOnlyDictionary<string, IReadOnlyList<string>> defaults = InputSettings.GetDefaultBrowserKeyCommandMap(ResolveProfileValue());
            List<string> current = hasOverride
                ? working
                : (defaults.TryGetValue(commandId, out IReadOnlyList<string>? defaultForCurrent)
                    ? InputSettings.NormalizeBrowserKeyGestures(defaultForCurrent)
                    : new List<string>());

            if (!_commandById.TryGetValue(commandId, out CommandDefinition? command))
            {
                return;
            }

            if (current.Count > 1)
            {
                if (!TryDeleteShortcutGesture(CommandLocalization.ResolveDisplayName(command), current, out List<string> remainingAfterDelete))
                {
                    return;
                }
                overrides[commandId] = remainingAfterDelete;
                _settingsDraft.BrowserKeyCommandOverrides = InputSettings.NormalizeBrowserKeyCommandOverrides(overrides);
            }
            else
            {
                if (MessageBox.Show(this, UiText.Get("dialog.input_assignment.confirm_remove_shortcut"), UiText.Get("dialog.input_assignment.confirm"), MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                {
                    return;
                }
                _settingsDraft.BrowserKeyCommandOverrides[commandId] = new List<string>();
            }
        }
        else if (col == 3)
        {
            if (MessageBox.Show(this, UiText.Get("dialog.input_assignment.confirm_remove_function_bar"), UiText.Get("dialog.input_assignment.confirm"), MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                return;
            }
            UnassignFunctionAssignmentsForCommand(commandId);
        }
        else if (col == 4)
        {
            if (!IsMouseGestureAssignableCommand(commandId))
            {
                return;
            }
            if (MessageBox.Show(this, UiText.Get("dialog.input_assignment.confirm_remove_gesture"), UiText.Get("dialog.input_assignment.confirm"), MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                return;
            }
            ResetGestureAssignmentForCommand(commandId);
        }
        else
        {
            return;
        }

        RefreshAllViews();
    }

    private void OpenShortcutEditor(string commandId)
    {
        var overrides = InputSettings.NormalizeBrowserKeyCommandOverrides(_settingsDraft.BrowserKeyCommandOverrides);
        bool hasOverride = overrides.TryGetValue(commandId, out List<string>? existing);
        List<string> working = InputSettings.NormalizeBrowserKeyGestures(existing ?? new List<string>());
        IReadOnlyDictionary<string, IReadOnlyList<string>> defaults = InputSettings.GetDefaultBrowserKeyCommandMap(ResolveProfileValue());
        List<string> current = hasOverride
            ? working
            : (defaults.TryGetValue(commandId, out IReadOnlyList<string>? defaultForCurrent)
                ? InputSettings.NormalizeBrowserKeyGestures(defaultForCurrent)
                : new List<string>());
        string currentText = current.Count == 0 ? UiText.Get("dialog.input_assignment.unassigned") : string.Join(", ", current);

        if (!_commandById.TryGetValue(commandId, out CommandDefinition? command))
        {
            return;
        }

        string commandDisplayName = CommandLocalization.ResolveDisplayName(command);
        using var dialog = new KeyCaptureDialog(commandDisplayName, currentText);
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        if (dialog.IsDeleted)
        {
            List<string> deleteSource = current;
            if (!TryDeleteShortcutGesture(commandDisplayName, deleteSource, out List<string> remainingAfterDelete))
            {
                return;
            }
            overrides[commandId] = remainingAfterDelete;
            _settingsDraft.BrowserKeyCommandOverrides = InputSettings.NormalizeBrowserKeyCommandOverrides(overrides);
            RefreshAllViews();
            return;
        }

        if (!TryNormalizeCapturedShortcutGesture(dialog.CapturedKeyData, out string normalizedGesture))
        {
            return;
        }

        bool hasExisting = current.Any();
        string mode = hasExisting ? ChooseShortcutInsertMode(commandDisplayName, current, normalizedGesture) : "add";
        if (mode == "cancel")
        {
            return;
        }

        if (!AssignShortcutGestureToCommand(commandId, normalizedGesture, UiText.Get("dialog.input_assignment.key_conflict"), mode == "replace"))
        {
            return;
        }
        RefreshAllViews();
    }

    private bool TryNormalizeCapturedShortcutGesture(Keys keyData, out string normalizedGesture)
    {
        normalizedGesture = InputSettings.NormalizeKeyGestureText(InputSettings.ToKeyGestureText(keyData));
        if (string.IsNullOrWhiteSpace(normalizedGesture))
        {
            return false;
        }
        if (InputSettings.IsFunctionKeyChordGesture(normalizedGesture))
        {
            MessageBox.Show(this, UiText.Get("dialog.input_assignment.use_function_assignment"), UiText.Get("dialog.input_assignment.input_type"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }
        if (InputSettings.IsBrowserStructuralReservedGesture(normalizedGesture))
        {
            MessageBox.Show(this, UiText.Get("dialog.input_assignment.browser_reserved_key"), UiText.Get("dialog.input_assignment.reserved_key"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        return true;
    }

    private bool AssignShortcutGestureToCommand(string targetCommandId, string gesture, string confirmTitle, bool replaceExistingForTarget = false)
    {
        string normalizedGesture = InputSettings.NormalizeKeyGestureText(gesture);
        if (string.IsNullOrWhiteSpace(normalizedGesture) || InputSettings.IsFunctionKeyChordGesture(normalizedGesture))
        {
            MessageBox.Show(this, UiText.Get("dialog.input_assignment.use_function_assignment"), UiText.Get("dialog.input_assignment.input_type"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }
        if (InputSettings.IsBrowserStructuralReservedGesture(normalizedGesture))
        {
            MessageBox.Show(this, UiText.Get("dialog.input_assignment.browser_reserved_key"), UiText.Get("dialog.input_assignment.reserved_key"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }
        if (!_commandById.TryGetValue(targetCommandId, out CommandDefinition? targetCommand) || !IsEditableCommand(targetCommandId))
        {
            MessageBox.Show(this, UiText.Get("dialog.input_assignment.read_only_feature"), UiText.Get("dialog.input_assignment.edit_unavailable"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        var overrides = InputSettings.NormalizeBrowserKeyCommandOverrides(_settingsDraft.BrowserKeyCommandOverrides);
        var effective = BrowserCommandBindingResolver.ResolveEffectiveKeyCommandMap(
            ResolveProfileValue(),
            overrides,
            _registry,
            _settingsDraft.CommandLauncherShortcut);

        if (effective.TryGetValue(normalizedGesture, out string? existingCommandId) &&
            !string.IsNullOrWhiteSpace(existingCommandId) &&
            !string.Equals(existingCommandId, InputSettings.MouseGestureUnassignedCommandId, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(existingCommandId, targetCommandId, StringComparison.OrdinalIgnoreCase))
        {
            if (!IsEditableCommand(existingCommandId))
            {
                MessageBox.Show(this, UiText.Get("dialog.input_assignment.assigned_to_protected_feature"), UiText.Get("dialog.input_assignment.edit_unavailable"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }

            string existingName = _commandById.TryGetValue(existingCommandId, out CommandDefinition? existing)
                ? CommandLocalization.ResolveDisplayName(existing)
                : existingCommandId;
            string existingDescription = _commandById.TryGetValue(existingCommandId, out CommandDefinition? existingDef)
                ? CommandLocalization.ResolveDescription(existingDef)
                : string.Empty;
            using var conflict = new AssignmentConflictDialog(
                confirmTitle,
                UiText.Format("dialog.input_assignment.shortcut_conflict", normalizedGesture, CommandLocalization.ResolveDisplayName(targetCommand)),
                existingName,
                existingDescription);
            if (conflict.ShowDialog(this) != DialogResult.Yes)
            {
                return false;
            }
        }

        if (replaceExistingForTarget)
        {
            overrides[targetCommandId] = new List<string>();
        }
        try
        {
            _settingsDraft.BrowserKeyCommandOverrides = BrowserKeyAssignmentProjection.SetGestureOwner(
                ResolveProfileValue(),
                overrides,
                _registry,
                _settingsDraft.CommandLauncherShortcut,
                normalizedGesture,
                targetCommandId);
        }
        catch (ArgumentException)
        {
            MessageBox.Show(this, UiText.Get("dialog.input_assignment.shortcut_not_allowed"), UiText.Get("dialog.input_assignment.input_unavailable"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        return true;
    }

    private bool ClearShortcutGesture(string gesture, string confirmTitle)
    {
        if (InputSettings.IsBrowserStructuralReservedGesture(gesture))
        {
            MessageBox.Show(this, UiText.Get("dialog.input_assignment.browser_reserved_key"), UiText.Get("dialog.input_assignment.reserved_key"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        string normalizedGesture = InputSettings.NormalizeKeyGestureText(gesture);
        var overrides = InputSettings.NormalizeBrowserKeyCommandOverrides(_settingsDraft.BrowserKeyCommandOverrides);
        var effective = BrowserCommandBindingResolver.ResolveEffectiveKeyCommandMap(
            ResolveProfileValue(),
            overrides,
            _registry,
            _settingsDraft.CommandLauncherShortcut);
        if (!effective.TryGetValue(normalizedGesture, out string? existingCommandId) ||
            string.IsNullOrWhiteSpace(existingCommandId) ||
            string.Equals(existingCommandId, InputSettings.MouseGestureUnassignedCommandId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (!IsEditableCommand(existingCommandId))
        {
            MessageBox.Show(this, UiText.Get("dialog.input_assignment.assigned_to_protected_feature"), UiText.Get("dialog.input_assignment.edit_unavailable"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        string existingName = _commandById.TryGetValue(existingCommandId, out CommandDefinition? existing)
            ? CommandLocalization.ResolveDisplayName(existing)
            : existingCommandId;
        string existingDescription = _commandById.TryGetValue(existingCommandId, out CommandDefinition? existingDef)
            ? CommandLocalization.ResolveDescription(existingDef)
            : string.Empty;
        using var conflict = new AssignmentConflictDialog(
            confirmTitle,
            UiText.Format("dialog.input_assignment.remove_shortcut_confirmation", normalizedGesture, existingName),
            existingName,
            existingDescription,
            showOverwrite: false,
            overwriteText: UiText.Get("dialog.input_assignment.remove"));
        if (conflict.ShowDialog(this) != DialogResult.Yes)
        {
            return false;
        }

        try
        {
            _settingsDraft.BrowserKeyCommandOverrides = BrowserKeyAssignmentProjection.SetGestureOwner(
                ResolveProfileValue(),
                overrides,
                _registry,
                _settingsDraft.CommandLauncherShortcut,
                normalizedGesture,
                targetCommandId: null);
        }
        catch (ArgumentException)
        {
            MessageBox.Show(this, UiText.Get("dialog.input_assignment.shortcut_not_allowed"), UiText.Get("dialog.input_assignment.input_unavailable"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        return true;
    }

    private string ChooseShortcutInsertMode(string commandDisplayName, IReadOnlyList<string> currentKeys, string capturedGesture)
    {
        using var dialog = new ShortcutInsertModeDialog(commandDisplayName, currentKeys, capturedGesture);
        return dialog.ShowDialog(this) == DialogResult.OK ? dialog.SelectedMode : "cancel";
    }

    private bool TryDeleteShortcutGesture(string commandDisplayName, IReadOnlyList<string> currentKeys, out List<string> remaining)
    {
        remaining = new List<string>(currentKeys);
        if (currentKeys.Count == 0)
        {
            remaining.Clear();
            return true;
        }

        using var dialog = new ShortcutDeleteDialog(commandDisplayName, currentKeys);
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return false;
        }

        if (dialog.DeleteAll)
        {
            remaining.Clear();
            return true;
        }

        if (!string.IsNullOrWhiteSpace(dialog.SelectedGesture))
        {
            remaining = currentKeys
                .Where(k => !string.Equals(k, dialog.SelectedGesture, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        return true;
    }

    private void OpenFunctionEditor(string commandId)
    {
        if (!_commandById.TryGetValue(commandId, out CommandDefinition? command))
        {
            return;
        }

        bool isFdCompatible = string.Equals(ResolveProfileValue(), InputSettings.FdCompatibleProfileValue, StringComparison.OrdinalIgnoreCase);
        Dictionary<string, string?> normal = GetOverrideMap(FunctionLayer.Normal, isFdCompatible);
        Dictionary<string, string?> shift = GetOverrideMap(FunctionLayer.Shift, isFdCompatible);
        Dictionary<string, string?> ctrl = GetOverrideMap(FunctionLayer.Ctrl, isFdCompatible);
        Dictionary<string, string?> alt = GetOverrideMap(FunctionLayer.Alt, isFdCompatible);
        List<string> currentAssignments = GetFunctionSlotsForCommand(commandId).Where(static x => x != "(なし)").ToList();
        string currentAssignmentsText = string.Join(", ", currentAssignments);
        if (string.IsNullOrWhiteSpace(currentAssignmentsText))
        {
            currentAssignmentsText = UiText.Get("dialog.input_assignment.none_label");
        }

        using var dialog = new FunctionKeyCaptureDialog(CommandLocalization.ResolveDisplayName(command), currentAssignmentsText);
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        if (dialog.IsDeleted)
        {
            FunctionKeyProfile profile = isFdCompatible ? FunctionKeyProfile.FDCompatible : FunctionKeyProfile.Standard;
            foreach ((Dictionary<string, string?> map, FunctionLayer layer) in new[]
                     {
                         (normal, FunctionLayer.Normal),
                         (shift, FunctionLayer.Shift),
                         (ctrl, FunctionLayer.Ctrl),
                         (alt, FunctionLayer.Alt)
                     })
            {
                foreach (int slot in Enumerable.Range(1, 12))
                {
                    string key = $"F{slot}";
                    string? effectiveCommandId = map.TryGetValue(key, out string? overridden)
                        ? overridden
                        : ResolveFunctionCommandId(profile, slot, layer);
                    if (string.Equals(effectiveCommandId, commandId, StringComparison.OrdinalIgnoreCase))
                    {
                        map[key] = "none";
                    }
                }
            }
        }
        else
        {
            string slotKey = $"F{(dialog.CapturedFKey & Keys.KeyCode) - Keys.F1 + 1}";
            Keys modifier = dialog.CapturedFKey & Keys.Modifiers;
            FunctionLayer selectedLayer = modifier switch
            {
                Keys.Shift => FunctionLayer.Shift,
                Keys.Control => FunctionLayer.Ctrl,
                Keys.Alt => FunctionLayer.Alt,
                _ => FunctionLayer.Normal
            };
            Dictionary<string, string?> selectedMap = selectedLayer switch
            {
                FunctionLayer.Shift => shift,
                FunctionLayer.Ctrl => ctrl,
                FunctionLayer.Alt => alt,
                _ => normal
            };
            string? existingOnSlot = selectedMap.TryGetValue(slotKey, out string? currentLayerValue)
                ? currentLayerValue
                : ResolveFunctionCommandId(
                    isFdCompatible ? FunctionKeyProfile.FDCompatible : FunctionKeyProfile.Standard,
                    (dialog.CapturedFKey & Keys.KeyCode) - Keys.F1 + 1,
                    selectedLayer);
            if (!string.IsNullOrWhiteSpace(existingOnSlot) &&
                !string.Equals(existingOnSlot, commandId, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(existingOnSlot, "none", StringComparison.OrdinalIgnoreCase))
            {
                string existingName = _commandById.TryGetValue(existingOnSlot, out CommandDefinition? existing)
                    ? CommandLocalization.ResolveDisplayName(existing)
                    : existingOnSlot;
                string existingDescription = _commandById.TryGetValue(existingOnSlot, out CommandDefinition? existingDef)
                    ? CommandLocalization.ResolveDescription(existingDef)
                    : string.Empty;
                string conflictKey = selectedLayer switch
                {
                    FunctionLayer.Shift => $"Shift+{slotKey}",
                    FunctionLayer.Ctrl => $"Ctrl+{slotKey}",
                    FunctionLayer.Alt => $"Alt+{slotKey}",
                    _ => slotKey
                };
                using var conflict = new AssignmentConflictDialog(
                    UiText.Get("dialog.input_assignment.key_conflict"),
                    UiText.Format("dialog.input_assignment.function_key_conflict", conflictKey),
                    existingName,
                    existingDescription);
                if (conflict.ShowDialog(this) != DialogResult.Yes)
                {
                    return;
                }
            }
            string mode = "add";
            bool commandAlreadyAssigned = currentAssignments.Any();
            string newSlotDisplay = selectedLayer switch
            {
                FunctionLayer.Shift => $"Shift+{slotKey}",
                FunctionLayer.Ctrl => $"Ctrl+{slotKey}",
                FunctionLayer.Alt => $"Alt+{slotKey}",
                _ => slotKey
            };
            bool sameSlotAlreadyAssignedToTarget = selectedMap.Any(x =>
                string.Equals(x.Value, commandId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(x.Key, slotKey, StringComparison.OrdinalIgnoreCase));
            if (commandAlreadyAssigned && !sameSlotAlreadyAssignedToTarget)
            {
                using var modeDialog = new FunctionAssignModeDialog(
                    CommandLocalization.ResolveDisplayName(command),
                    currentAssignments,
                    newSlotDisplay);
                if (modeDialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                mode = modeDialog.SelectedMode;
            }

            if (mode == "replace")
            {
                FunctionKeyProfileService.RemoveCommandAssignments(
                    commandId,
                    isFdCompatible ? FunctionKeyProfile.FDCompatible : FunctionKeyProfile.Standard,
                    normal,
                    shift,
                    ctrl,
                    alt);
            }

            selectedMap[slotKey] = commandId;
        }

        SetOverrideMap(FunctionLayer.Normal, isFdCompatible, normal);
        SetOverrideMap(FunctionLayer.Shift, isFdCompatible, shift);
        SetOverrideMap(FunctionLayer.Ctrl, isFdCompatible, ctrl);
        SetOverrideMap(FunctionLayer.Alt, isFdCompatible, alt);
        RefreshAllViews();
    }

    private void OpenGestureEditor(string commandId)
    {
        if (!IsMouseGestureAssignableCommand(commandId))
        {
            MessageBox.Show(this, UiText.Get("dialog.input_assignment.gesture_safety_restricted"), UiText.Get("dialog.input_assignment.assignment_unavailable"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        Dictionary<string, string> map = InputSettings.NormalizeMouseGestureCommandMap(_settingsDraft.MouseGestureCommandMap);
        string commandName = _commandById.TryGetValue(commandId, out CommandDefinition? command)
            ? CommandLocalization.ResolveDisplayName(command)
            : commandId;
        using var dialog = new GestureCaptureOverlay(commandName);
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        if (dialog.IsDeleted)
        {
            foreach (string gesture in map.Where(x => string.Equals(x.Value, commandId, StringComparison.OrdinalIgnoreCase)).Select(x => x.Key).ToArray())
            {
                map[gesture] = InputSettings.MouseGestureUnassignedCommandId;
            }
            _settingsDraft.MouseGestureCommandMap = InputSettings.NormalizeMouseGestureCommandMap(map);
            RefreshAllViews();
            return;
        }

        if (!string.IsNullOrWhiteSpace(dialog.ResultGesture))
        {
            if (map.TryGetValue(dialog.ResultGesture, out string? existingCommandId) &&
                !string.Equals(existingCommandId, commandId, StringComparison.OrdinalIgnoreCase))
            {
                string existingName = _commandById.TryGetValue(existingCommandId, out CommandDefinition? existing)
                    ? CommandLocalization.ResolveDisplayName(existing)
                    : existingCommandId;
                string existingDescription = _commandById.TryGetValue(existingCommandId, out CommandDefinition? existingDef)
                    ? CommandLocalization.ResolveDescription(existingDef)
                    : string.Empty;
                using var conflict = new AssignmentConflictDialog(
                    UiText.Get("dialog.input_assignment.gesture_conflict_title"),
                    UiText.Format("dialog.input_assignment.gesture_conflict", dialog.ResultGesture),
                    existingName,
                    existingDescription);
                if (conflict.ShowDialog(this) != DialogResult.Yes)
                {
                    return;
                }
            }
            map[dialog.ResultGesture] = commandId;
        }
        _settingsDraft.MouseGestureCommandMap = InputSettings.NormalizeMouseGestureCommandMap(map);
        RefreshAllViews();
    }

    private Dictionary<string, string?> GetOverrideMap(FunctionLayer layer, bool isFdCompatible)
    {
        Dictionary<string, string?> source = layer switch
        {
            FunctionLayer.Shift => isFdCompatible ? _settingsDraft.FunctionBarCommandOverridesShiftFdCompatible : _settingsDraft.FunctionBarCommandOverridesShiftStandard,
            FunctionLayer.Ctrl => isFdCompatible ? _settingsDraft.FunctionBarCommandOverridesCtrlFdCompatible : _settingsDraft.FunctionBarCommandOverridesCtrlStandard,
            FunctionLayer.Alt => isFdCompatible ? _settingsDraft.FunctionBarCommandOverridesAltFdCompatible : _settingsDraft.FunctionBarCommandOverridesAltStandard,
            _ => isFdCompatible ? _settingsDraft.FunctionBarCommandOverridesFdCompatible : _settingsDraft.FunctionBarCommandOverridesStandard
        };
        return new Dictionary<string, string?>(source ?? new Dictionary<string, string?>(), StringComparer.OrdinalIgnoreCase);
    }

    private bool IsEditableCommand(string commandId)
    {
        if (!_commandById.TryGetValue(commandId, out CommandDefinition? command))
        {
            return false;
        }

        return (command.InputSurfaces & (CommandInputSurface.Keyboard | CommandInputSurface.FunctionBar)) != 0;
    }

    private bool IsMouseGestureAssignableCommand(string commandId)
    {
        return _commandById.TryGetValue(commandId, out CommandDefinition? command)
               && (command.InputSurfaces & CommandInputSurface.MouseGesture) != 0;
    }

    private void SetOverrideMap(FunctionLayer layer, bool isFdCompatible, Dictionary<string, string?> map)
    {
        if (layer == FunctionLayer.Shift)
        {
            if (isFdCompatible)
            {
                _settingsDraft.FunctionBarCommandOverridesShiftFdCompatible = map;
            }
            else
            {
                _settingsDraft.FunctionBarCommandOverridesShiftStandard = map;
            }
        }
        else if (layer == FunctionLayer.Ctrl)
        {
            if (isFdCompatible)
            {
                _settingsDraft.FunctionBarCommandOverridesCtrlFdCompatible = map;
            }
            else
            {
                _settingsDraft.FunctionBarCommandOverridesCtrlStandard = map;
            }
        }
        else if (layer == FunctionLayer.Alt)
        {
            if (isFdCompatible)
            {
                _settingsDraft.FunctionBarCommandOverridesAltFdCompatible = map;
            }
            else
            {
                _settingsDraft.FunctionBarCommandOverridesAltStandard = map;
            }
        }
        else
        {
            if (isFdCompatible)
            {
                _settingsDraft.FunctionBarCommandOverridesFdCompatible = map;
            }
            else
            {
                _settingsDraft.FunctionBarCommandOverridesStandard = map;
            }
        }
    }

    private void FunctionGrid_CellClick(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex >= 0 && _functionGrid.Rows[e.RowIndex].Tag is ValueTuple<int, FunctionLayer, bool, bool> rowTag && rowTag.Item4)
        {
            return;
        }
        if (_refreshing || e.RowIndex < 0 || _openingFunctionDropdown)
        {
            return;
        }
        if (e.ColumnIndex == 2)
        {
            _openingFunctionDropdown = true;
            _functionGrid.CurrentCell = _functionGrid.Rows[e.RowIndex].Cells[e.ColumnIndex];
            _functionGrid.BeginEdit(true);
            if (_functionGrid.EditingControl is ComboBox combo)
            {
                combo.DroppedDown = true;
            }
            _openingFunctionDropdown = false;
        }
    }

    private void FunctionGrid_CellDoubleClick(object? sender, DataGridViewCellEventArgs e)
    {
        if (_refreshing || e.RowIndex < 0)
        {
            return;
        }

        if (_functionGrid.Rows[e.RowIndex].Tag is ValueTuple<int, FunctionLayer, bool, bool> rowTag && rowTag.Item4)
        {
            return;
        }

        if (e.ColumnIndex == 1)
        {
            if (CanEditFunctionGridLabel(e.RowIndex))
            {
                _functionGrid.CurrentCell = _functionGrid.Rows[e.RowIndex].Cells[e.ColumnIndex];
                _functionGrid.BeginEdit(true);
            }
        }
        else if (e.ColumnIndex == 3)
        {
            string? commandId = GetFunctionGridActiveCommandIdForRow(e.RowIndex);
            if (!string.IsNullOrWhiteSpace(commandId) &&
                !string.Equals(commandId, InputSettings.MouseGestureUnassignedCommandId, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(commandId, ReservedFunctionSlotCommandId, StringComparison.OrdinalIgnoreCase))
            {
                OpenShortcutEditor(commandId);
            }
        }
    }

    private void FunctionGrid_CurrentCellDirtyStateChanged(object? sender, EventArgs e)
    {
        if (_functionGrid.IsCurrentCellDirty && _functionGrid.CurrentCell?.ColumnIndex == 2)
        {
            _functionGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        }
    }

    private void FunctionGrid_CellBeginEdit(object? sender, DataGridViewCellCancelEventArgs e)
    {
        if (_refreshing || e.RowIndex < 0 || e.ColumnIndex != 1)
        {
            return;
        }

        if (!CanEditFunctionGridLabel(e.RowIndex))
        {
            e.Cancel = true;
            ClearFunctionLabelEditingState();
            return;
        }

        BeginFunctionLabelEditingState(e.RowIndex, e.ColumnIndex);
    }

    private int _functionLabelEditingRowIndex = -1;
    private int _functionLabelEditingColumnIndex = -1;
    private string _functionLabelEditingOriginalText = string.Empty;
    private int _functionLabelEditingOriginalSelectionStart = 0;
    private bool _functionLabelEditingInitializing = false;
    private bool _functionLabelEditingSuppressTextChanged = false;

    private void BeginFunctionLabelEditingState(int rowIndex, int columnIndex)
    {
        _functionLabelEditingRowIndex = rowIndex;
        _functionLabelEditingColumnIndex = columnIndex;
        _functionLabelEditingOriginalText = _functionGrid.Rows[rowIndex].Cells[columnIndex].Value?.ToString() ?? string.Empty;
        _functionLabelEditingOriginalSelectionStart = _functionLabelEditingOriginalText.Length;
        _functionLabelEditingInitializing = true;
        _functionLabelEditingSuppressTextChanged = false;
    }

    private void ClearFunctionLabelEditingState()
    {
        _functionLabelEditingRowIndex = -1;
        _functionLabelEditingColumnIndex = -1;
        _functionLabelEditingOriginalText = string.Empty;
        _functionLabelEditingOriginalSelectionStart = 0;
        _functionLabelEditingInitializing = false;
        _functionLabelEditingSuppressTextChanged = false;
    }

    private void FunctionGrid_EditingControlShowing(object? sender, DataGridViewEditingControlShowingEventArgs e)
    {
        if (_functionGrid.CurrentCell?.ColumnIndex == 2 && e.Control is FunctionCommandComboBoxEditingControl commandComboBox)
        {
            commandComboBox.DeletePressed = RequestFunctionSlotDelete;
            return;
        }

        if (_functionGrid.CurrentCell?.ColumnIndex != 1 || e.Control is not TextBox textBox)
        {
            return;
        }

        textBox.MaxLength = FunctionBarLabelTextBoxMaxLength;
        textBox.BorderStyle = BorderStyle.FixedSingle;

        textBox.KeyPress -= FunctionGridLabelTextBox_KeyPress;
        textBox.TextChanged -= FunctionGridLabelTextBox_TextChanged;

        if (_functionGrid.CurrentCell.RowIndex == _functionLabelEditingRowIndex &&
            _functionGrid.CurrentCell.ColumnIndex == _functionLabelEditingColumnIndex)
        {
            _functionLabelEditingSuppressTextChanged = true;
            textBox.Text = _functionLabelEditingOriginalText;
            textBox.SelectionStart = Math.Min(_functionLabelEditingOriginalSelectionStart, textBox.Text.Length);
            textBox.SelectionLength = 0;
            _functionLabelEditingSuppressTextChanged = false;
        }

        textBox.KeyPress += FunctionGridLabelTextBox_KeyPress;
        textBox.TextChanged += FunctionGridLabelTextBox_TextChanged;
        _functionLabelEditingInitializing = false;
    }

    private void RequestFunctionSlotDelete()
    {
        if (_functionGridCommandDeleteDialogScheduled ||
            _functionGrid.CurrentCell?.ColumnIndex != 2 ||
            _functionGrid.CurrentRow?.Tag is not ValueTuple<int, FunctionLayer, bool, bool> rowTag ||
            rowTag.Item4)
        {
            return;
        }

        int slot = rowTag.Item1;
        FunctionLayer layer = rowTag.Item2;
        bool isFdCompatible = string.Equals(ResolveProfileValue(), InputSettings.FdCompatibleProfileValue, StringComparison.OrdinalIgnoreCase);
        _functionGridCommandDeleteDialogScheduled = true;
        BeginInvoke(new Action(() =>
        {
            try
            {
                ConfirmFunctionSlotDelete(slot, layer, isFdCompatible);
            }
            finally
            {
                _functionGridCommandDeleteDialogScheduled = false;
            }
        }));
    }

    private void FunctionGridLabelTextBox_KeyPress(object? sender, KeyPressEventArgs e)
    {
        if (sender is not TextBox tb)
        {
            return;
        }

        if (char.IsControl(e.KeyChar))
        {
            return;
        }

        if (e.KeyChar == '\r' || e.KeyChar == '\n' || e.KeyChar == '\t' || e.KeyChar == ':' || e.KeyChar == '：')
        {
            e.Handled = true;
            return;
        }

        string currentText = tb.Text;
        int selStart = tb.SelectionStart;
        int selLength = tb.SelectionLength;

        string newText = currentText.Remove(selStart, selLength).Insert(selStart, e.KeyChar.ToString());
        if (!ValidateFunctionBarLabel(newText, out _))
        {
            e.Handled = true;
        }
    }

    private void FunctionGridLabelTextBox_TextChanged(object? sender, EventArgs e)
    {
        if (_functionLabelEditingSuppressTextChanged || _functionLabelEditingInitializing)
        {
            return;
        }

        if (sender is not TextBox tb ||
            _functionGrid.CurrentCell == null ||
            _functionGrid.CurrentCell.RowIndex != _functionLabelEditingRowIndex ||
            _functionGrid.CurrentCell.ColumnIndex != _functionLabelEditingColumnIndex)
        {
            return;
        }

        string text = tb.Text;
        bool invalid = false;

        if (text.Contains("\n") || text.Contains("\r") || text.Contains("\t") || text.Contains(":") || text.Contains("："))
        {
            invalid = true;
        }

        if (!ValidateFunctionBarLabel(text, out _))
        {
            invalid = true;
        }

        if (invalid)
        {
            _functionLabelEditingSuppressTextChanged = true;
            tb.Text = _functionLabelEditingOriginalText;
            tb.SelectionStart = Math.Min(_functionLabelEditingOriginalSelectionStart, tb.Text.Length);
            tb.SelectionLength = 0;
            _functionLabelEditingSuppressTextChanged = false;
        }
    }

    private void FunctionGrid_CellValidating(object? sender, DataGridViewCellValidatingEventArgs e)
    {
        if (_refreshing || e.RowIndex < 0 || e.ColumnIndex != 1)
        {
            return;
        }

        string input = e.FormattedValue?.ToString() ?? string.Empty;
        DataGridViewCell cell = _functionGrid.Rows[e.RowIndex].Cells[e.ColumnIndex];
        cell.ErrorText = string.Empty;

        if (string.IsNullOrWhiteSpace(input))
        {
            return;
        }

        if (string.Equals(input, _functionLabelEditingOriginalText, StringComparison.Ordinal))
        {
            return;
        }

        if (CanEditFunctionGridLabel(e.RowIndex) && !ValidateFunctionBarLabel(input, out string errorMessage))
        {
            cell.ErrorText = errorMessage;
        }
    }

    private void FunctionGrid_CellEndEdit(object? sender, DataGridViewCellEventArgs e)
    {
        if (_refreshing || e.RowIndex < 0 || e.ColumnIndex != 1)
        {
            return;
        }

        _functionGrid.Rows[e.RowIndex].Cells[e.ColumnIndex].ErrorText = string.Empty;
        CommitFunctionGridLabelEdit(e.RowIndex);
        ClearFunctionLabelEditingState();
    }

    private void FunctionGrid_CellValueChanged(object? sender, DataGridViewCellEventArgs e)
    {
        if (_refreshing || e.RowIndex < 0)
        {
            return;
        }
        if (_functionGrid.Rows[e.RowIndex].Tag is ValueTuple<int, FunctionLayer, bool, bool> rowTag && rowTag.Item4)
        {
            return;
        }

        FunctionLayer layer = GetSelectedFunctionLayer();
        bool isFdCompatible = string.Equals(ResolveProfileValue(), InputSettings.FdCompatibleProfileValue, StringComparison.OrdinalIgnoreCase);
        if (e.ColumnIndex != 2)
        {
            return;
        }

        int slot = e.RowIndex + 1;
        string? selected = _functionGrid.Rows[e.RowIndex].Cells[2].Value?.ToString();
        if (string.IsNullOrWhiteSpace(selected))
        {
            return;
        }

        if (string.Equals(selected, ReservedFunctionSlotCommandId, StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, UiText.Get("dialog.input_assignment.reserved_value_alt_f4_only"), UiText.Get("dialog.input_assignment.input_unavailable"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            RefreshFunctionGrid();
            return;
        }
        ApplyFunctionSlotCommandSelection(
            GetOverrideMap(layer, isFdCompatible),
            GetFunctionBarLabelOverrideMap(layer, isFdCompatible),
            $"F{slot}",
            selected,
            out Dictionary<string, string?> updatedCommandMap,
            out Dictionary<string, FunctionBarLabelOverride> updatedLabelMap);
        SetOverrideMap(layer, isFdCompatible, updatedCommandMap);
        SetFunctionBarLabelOverrideMap(layer, isFdCompatible, updatedLabelMap);
        RefreshAllViews();
    }

    internal static void ApplyFunctionSlotCommandSelection(
        Dictionary<string, string?> commandMap,
        Dictionary<string, FunctionBarLabelOverride> labelOverrides,
        string slotKey,
        string selectedCommandId,
        out Dictionary<string, string?> updatedCommandMap,
        out Dictionary<string, FunctionBarLabelOverride> updatedLabelOverrides)
    {
        updatedCommandMap = new Dictionary<string, string?>(commandMap, StringComparer.OrdinalIgnoreCase);
        updatedLabelOverrides = new Dictionary<string, FunctionBarLabelOverride>(labelOverrides, StringComparer.OrdinalIgnoreCase);

        if (string.Equals(selectedCommandId, "__default__", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(selectedCommandId, InputSettings.MouseGestureUnassignedCommandId, StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(selectedCommandId, InputSettings.MouseGestureUnassignedCommandId, StringComparison.OrdinalIgnoreCase))
            {
                updatedCommandMap[slotKey] = InputSettings.MouseGestureUnassignedCommandId;
            }
            else
            {
                updatedCommandMap.Remove(slotKey);
            }

            updatedLabelOverrides.Remove(slotKey);
            return;
        }

        updatedCommandMap[slotKey] = selectedCommandId;
    }

    private void FunctionGrid_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode != Keys.Delete || _functionGrid.CurrentCell == null || _functionGrid.CurrentRow == null)
        {
            if ((e.KeyCode != Keys.Enter && e.KeyCode != Keys.F2) || _functionGrid.CurrentCell == null || _functionGrid.CurrentRow == null)
            {
                return;
            }
        }
        if (_functionGrid.CurrentRow.Tag is ValueTuple<int, FunctionLayer, bool, bool> rowTag && rowTag.Item4)
        {
            return;
        }

        int slotNumber = _functionGrid.CurrentRow.Index + 1;
        int columnIndex = _functionGrid.CurrentCell.ColumnIndex;

        if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.F2)
        {
            if (columnIndex == 1)
            {
                if (!_functionGrid.IsCurrentCellInEditMode && CanEditFunctionGridLabel(_functionGrid.CurrentRow.Index))
                {
                    _functionGrid.BeginEdit(true);
                }
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }

            if (columnIndex == 3)
            {
                string? commandId = GetFunctionGridActiveCommandIdForRow(_functionGrid.CurrentRow.Index);
                if (!string.IsNullOrWhiteSpace(commandId) &&
                    !string.Equals(commandId, InputSettings.MouseGestureUnassignedCommandId, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(commandId, ReservedFunctionSlotCommandId, StringComparison.OrdinalIgnoreCase))
                {
                    OpenShortcutEditor(commandId);
                }
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
        }

        if (e.KeyCode != Keys.Delete)
        {
            return;
        }

        if (columnIndex == 1)
        {
            FunctionLayer layer = GetSelectedFunctionLayer();
            if (layer == FunctionLayer.Ctrl || layer == FunctionLayer.Alt)
            {
                return;
            }

            bool isFdCompatible = string.Equals(ResolveProfileValue(), InputSettings.FdCompatibleProfileValue, StringComparison.OrdinalIgnoreCase);
            Dictionary<string, FunctionBarLabelOverride> labelOverrides = GetFunctionBarLabelOverrideMap(layer, isFdCompatible);
            labelOverrides.Remove($"F{slotNumber}");
            SetFunctionBarLabelOverrideMap(layer, isFdCompatible, labelOverrides);
            RefreshFunctionGrid();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }

        if (_functionGrid.CurrentCell.ColumnIndex != 2)
        {
            return;
        }

        RequestFunctionSlotDelete();
        e.Handled = true;
        e.SuppressKeyPress = true;
    }

    private void ConfirmFunctionSlotDelete(int slotNumber, FunctionLayer commandLayer, bool commandIsFdCompatible)
    {
        string commandSlotKey = $"F{slotNumber}";
        string targetLabel = commandLayer switch
        {
            FunctionLayer.Shift => $"Shift+{commandSlotKey}",
            FunctionLayer.Ctrl => $"Ctrl+{commandSlotKey}",
            FunctionLayer.Alt => $"Alt+{commandSlotKey}",
            _ => commandSlotKey
        };

        DialogResult result = MessageBox.Show(this, UiText.Format("dialog.input_assignment.confirm_remove_function_slot", targetLabel), UiText.Get("dialog.input_assignment.confirm"), MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (result != DialogResult.Yes)
        {
            return;
        }

        ApplyFunctionSlotCommandSelection(
            GetOverrideMap(commandLayer, commandIsFdCompatible),
            GetFunctionBarLabelOverrideMap(commandLayer, commandIsFdCompatible),
            commandSlotKey,
            InputSettings.MouseGestureUnassignedCommandId,
            out Dictionary<string, string?> updatedCommandMap,
            out Dictionary<string, FunctionBarLabelOverride> updatedLabelMap);
        SetOverrideMap(commandLayer, commandIsFdCompatible, updatedCommandMap);
        SetFunctionBarLabelOverrideMap(commandLayer, commandIsFdCompatible, updatedLabelMap);
        RefreshAllViews();
    }

    private void GestureGrid_CellClick(object? sender, DataGridViewCellEventArgs e)
    {
        if (_refreshing || e.RowIndex < 0 || e.ColumnIndex != 1 || _openingGestureDropdown)
        {
            return;
        }
        _openingGestureDropdown = true;
        _gestureGrid.CurrentCell = _gestureGrid.Rows[e.RowIndex].Cells[e.ColumnIndex];
        _gestureGrid.BeginEdit(true);
        if (_gestureGrid.EditingControl is ComboBox combo)
        {
            combo.DroppedDown = true;
        }
        _openingGestureDropdown = false;
    }

    private void GestureGrid_CurrentCellDirtyStateChanged(object? sender, EventArgs e)
    {
        if (_gestureGrid.IsCurrentCellDirty)
        {
            _gestureGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        }
    }

    private void GestureGrid_CellValueChanged(object? sender, DataGridViewCellEventArgs e)
    {
        if (_refreshing || e.RowIndex < 0 || e.ColumnIndex != 1)
        {
            return;
        }

        if (_gestureGrid.Rows[e.RowIndex].Tag is not ValueTuple<string, string> rowTag)
        {
            return;
        }

        string gesture = rowTag.Item1;
        string? selected = _gestureGrid.Rows[e.RowIndex].Cells[e.ColumnIndex].Value?.ToString();
        if (string.IsNullOrWhiteSpace(selected))
        {
            return;
        }
        if (!string.Equals(selected, InputSettings.MouseGestureUnassignedCommandId, StringComparison.OrdinalIgnoreCase))
        {
            CommandDefinition? definition = _registry.Find(selected);
            if (definition == null || (definition.InputSurfaces & CommandInputSurface.MouseGesture) == 0)
            {
                MessageBox.Show(this, UiText.Get("dialog.input_assignment.gesture_assignment_not_allowed"), UiText.Get("dialog.input_assignment.assignment_unavailable"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                RefreshGestureGrid();
                return;
            }
        }

        Dictionary<string, string> map = InputSettings.NormalizeMouseGestureCommandMap(_settingsDraft.MouseGestureCommandMap);
        map[gesture] = string.Equals(selected, InputSettings.MouseGestureUnassignedCommandId, StringComparison.OrdinalIgnoreCase)
            ? InputSettings.MouseGestureUnassignedCommandId
            : selected;
        _settingsDraft.MouseGestureCommandMap = InputSettings.NormalizeMouseGestureCommandMap(map);
        RefreshAllViews();
    }

    private void GestureGrid_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode != Keys.Delete || _gestureGrid.CurrentRow == null)
        {
            return;
        }

        if (_gestureGrid.CurrentRow.Tag is not ValueTuple<string, string> rowTag)
        {
            return;
        }

        string gesture = rowTag.Item1;
        string gestureLabel = ToGestureDirectionLabel(gesture);
        if (MessageBox.Show(this, UiText.Format("dialog.input_assignment.confirm_remove_gesture_label", gestureLabel), UiText.Get("dialog.input_assignment.confirm"), MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
        {
            return;
        }

        Dictionary<string, string> map = InputSettings.NormalizeMouseGestureCommandMap(_settingsDraft.MouseGestureCommandMap);
        map[gesture] = InputSettings.MouseGestureUnassignedCommandId;
        _settingsDraft.MouseGestureCommandMap = InputSettings.NormalizeMouseGestureCommandMap(map);
        RefreshAllViews();
        e.Handled = true;
        e.SuppressKeyPress = true;
    }

    private CommandDefinition? SelectCommandForAssignment(IReadOnlyList<CommandDefinition>? candidateCommands = null)
    {
        using var dialog = new Form
        {
            Text = UiText.Get("dialog.input_assignment.choose_feature_title"),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
            ClientSize = new Size(820, 560)
        };
        var list = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = false,
            HideSelection = false,
            HeaderStyle = ColumnHeaderStyle.Nonclickable
        };
        const int commandNameColumnWidth = 220;
        const int minimumDescriptionColumnWidth = 240;
        list.Columns.Add(UiText.Get("dialog.input_assignment.feature_name"), commandNameColumnWidth, HorizontalAlignment.Left);
        list.Columns.Add(UiText.Get("dialog.input_assignment.description"), minimumDescriptionColumnWidth, HorizontalAlignment.Left);
        void ResizeDescriptionColumn()
        {
            int availableWidth = list.ClientSize.Width - commandNameColumnWidth -
                SystemInformation.VerticalScrollBarWidth - 8;
            list.Columns[1].Width = Math.Max(minimumDescriptionColumnWidth, availableWidth);
        }
        list.ClientSizeChanged += (_, _) => ResizeDescriptionColumn();

        CommandDefinition[] commands = (candidateCommands ?? GetAssignableCommands())
            .DistinctBy(static command => command.Id, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        IGrouping<string, CommandDefinition>[] categories = commands
            .GroupBy(GetCommandCategoryForDisplay)
            .OrderBy(static group => GetCommandCategoryOrder(group.Key))
            .ThenBy(static group => group.Key, StringComparer.Ordinal)
            .ToArray();
        foreach (IGrouping<string, CommandDefinition> category in categories)
        {
            var group = new ListViewGroup(UiText.Get(category.Key), HorizontalAlignment.Left);
            list.Groups.Add(group);
            foreach (CommandDefinition command in category
                         .OrderBy(GetCommandDisplayOrder)
                         .ThenBy(static item => item.DisplayName, StringComparer.Ordinal))
            {
                var item = new ListViewItem(CommandLocalization.ResolveDisplayName(command))
                {
                    Tag = command,
                    Group = group
                };
                item.SubItems.Add(CommandLocalization.ResolveDescription(command));
                list.Items.Add(item);
            }
        }

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Padding = new Padding(8, 6, 8, 6)
        };
        var ok = new Button { Text = UiText.Get("dialog.input_assignment.ok"), DialogResult = DialogResult.OK, Enabled = false, Width = 88 };
        var cancel = new Button { Text = UiText.Get("dialog.input_assignment.cancel"), DialogResult = DialogResult.Cancel, Width = 88 };
        buttons.Controls.Add(ok);
        buttons.Controls.Add(cancel);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(10)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        layout.Controls.Add(list, 0, 0);
        layout.Controls.Add(buttons, 0, 1);
        dialog.Controls.Add(layout);

        list.SelectedIndexChanged += (_, _) => ok.Enabled = list.SelectedItems.Count == 1;
        list.MouseDoubleClick += (_, e) =>
        {
            if (list.GetItemAt(e.X, e.Y)?.Tag is CommandDefinition)
            {
                dialog.DialogResult = DialogResult.OK;
            }
        };
        dialog.Shown += (_, _) =>
        {
            ResizeDescriptionColumn();
            list.Focus();
        };
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;

        if (dialog.ShowDialog(this) != DialogResult.OK ||
            list.SelectedItems.Count != 1 ||
            list.SelectedItems[0].Tag is not CommandDefinition selectedCommand)
        {
            return null;
        }
        return selectedCommand;
    }

    private void ResetSelectedAssignment()
    {
        if (_tabs.SelectedTab == _featureTab)
        {
            ResetSelectedFeature();
            return;
        }

        if (_tabs.SelectedTab == _keyTab)
        {
            ResetSelectedKeyAssignment();
            return;
        }

        if (_tabs.SelectedTab == _functionTab)
        {
            ResetSelectedFunctionSlot();
            return;
        }

        ResetSelectedGesture();
    }

    private void ResetSelectedFeature()
    {
        if (_featureGrid.CurrentRow?.Tag is not string commandId)
        {
            return;
        }
        if (!IsEditableCommand(commandId))
        {
            MessageBox.Show(this, UiText.Get("dialog.input_assignment.read_only_feature"), UiText.Get("dialog.input_assignment.edit_unavailable"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        _settingsDraft.BrowserKeyCommandOverrides.Remove(commandId);
        ResetFunctionAssignmentsForCommandToDefault(commandId);
        ResetGestureAssignmentForCommand(commandId);
        RefreshAllViews();
    }

    private void ResetSelectedKeyAssignment()
    {
        if (_keyGrid.CurrentRow?.Tag is not BrowserKeyAssignmentRow binding)
        {
            return;
        }

        string? defaultOwner = BrowserKeyAssignmentProjection.FindDefaultOwner(ResolveProfileValue(), binding.Gesture);
        try
        {
            _settingsDraft.BrowserKeyCommandOverrides = BrowserKeyAssignmentProjection.SetGestureOwner(
                ResolveProfileValue(),
                _settingsDraft.BrowserKeyCommandOverrides,
                _registry,
                _settingsDraft.CommandLauncherShortcut,
                binding.Gesture,
                defaultOwner);
        }
        catch (ArgumentException)
        {
            return;
        }

        RefreshAllViews();
    }

    private void ResetSelectedFunctionSlot()
    {
        if (_functionGrid.CurrentRow == null)
        {
            return;
        }
        if (_functionGrid.CurrentRow.Tag is not ValueTuple<int, FunctionLayer, bool, bool> rowTag || rowTag.Item4)
        {
            return;
        }

        FunctionLayer layer = rowTag.Item2;
        bool isFdCompatible = string.Equals(ResolveProfileValue(), InputSettings.FdCompatibleProfileValue, StringComparison.OrdinalIgnoreCase);
        int slot = rowTag.Item1;
        string slotKey = $"F{slot}";
        Dictionary<string, string?> commandMap = GetOverrideMap(layer, isFdCompatible);
        commandMap.Remove(slotKey);
        SetOverrideMap(layer, isFdCompatible, commandMap);
        Dictionary<string, FunctionBarLabelOverride> labelMap = GetFunctionBarLabelOverrideMap(layer, isFdCompatible);
        labelMap.Remove(slotKey);
        SetFunctionBarLabelOverrideMap(layer, isFdCompatible, labelMap);
        RefreshAllViews();
    }

    private void ResetSelectedGesture()
    {
        if (_gestureGrid.CurrentRow?.Tag is not ValueTuple<string, string> rowTag)
        {
            return;
        }

        string gesture = rowTag.Item1;
        Dictionary<string, string> map = InputSettings.NormalizeMouseGestureCommandMap(_settingsDraft.MouseGestureCommandMap);
        map[gesture] = InputSettings.DefaultMouseGestureCommandMap.TryGetValue(gesture, out string? defaultCommandId)
            ? defaultCommandId
            : InputSettings.MouseGestureUnassignedCommandId;
        _settingsDraft.MouseGestureCommandMap = InputSettings.NormalizeMouseGestureCommandMap(map);
        RefreshAllViews();
    }

    private void ResetAllAssignments()
    {
        if (MessageBox.Show(this, UiText.Get("dialog.input_assignment.confirm_reset_tab_assignments"), UiText.Get("dialog.input_assignment.confirm"), MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
        {
            return;
        }

        if (_tabs.SelectedTab == _keyTab)
        {
            _settingsDraft.BrowserKeyCommandOverrides.Clear();
            RefreshAllViews();
            return;
        }

        if (_tabs.SelectedTab == _functionTab)
        {
            _settingsDraft.FunctionBarCommandOverridesStandard.Clear();
            _settingsDraft.FunctionBarCommandOverridesFdCompatible.Clear();
            _settingsDraft.FunctionBarCommandOverridesShiftStandard.Clear();
            _settingsDraft.FunctionBarCommandOverridesShiftFdCompatible.Clear();
            _settingsDraft.FunctionBarCommandOverridesCtrlStandard.Clear();
            _settingsDraft.FunctionBarCommandOverridesCtrlFdCompatible.Clear();
            _settingsDraft.FunctionBarCommandOverridesAltStandard.Clear();
            _settingsDraft.FunctionBarCommandOverridesAltFdCompatible.Clear();
            _settingsDraft.FunctionBarLabelOverridesStandard.Clear();
            _settingsDraft.FunctionBarLabelOverridesFdCompatible.Clear();
            _settingsDraft.FunctionBarLabelOverridesShiftStandard.Clear();
            _settingsDraft.FunctionBarLabelOverridesShiftFdCompatible.Clear();
            _settingsDraft.FunctionBarLabelOverridesCtrlStandard.Clear();
            _settingsDraft.FunctionBarLabelOverridesCtrlFdCompatible.Clear();
            _settingsDraft.FunctionBarLabelOverridesAltStandard.Clear();
            _settingsDraft.FunctionBarLabelOverridesAltFdCompatible.Clear();
            RefreshAllViews();
            return;
        }

        if (_tabs.SelectedTab == _gestureTab)
        {
            _settingsDraft.MouseGestureCommandMap = new Dictionary<string, string>(InputSettings.DefaultMouseGestureCommandMap, StringComparer.OrdinalIgnoreCase);
            RefreshAllViews();
            return;
        }

        _settingsDraft.BrowserKeyCommandOverrides.Clear();
        _settingsDraft.FunctionBarCommandOverridesStandard.Clear();
        _settingsDraft.FunctionBarCommandOverridesFdCompatible.Clear();
        _settingsDraft.FunctionBarCommandOverridesShiftStandard.Clear();
        _settingsDraft.FunctionBarCommandOverridesShiftFdCompatible.Clear();
        _settingsDraft.FunctionBarCommandOverridesCtrlStandard.Clear();
        _settingsDraft.FunctionBarCommandOverridesCtrlFdCompatible.Clear();
        _settingsDraft.FunctionBarCommandOverridesAltStandard.Clear();
        _settingsDraft.FunctionBarCommandOverridesAltFdCompatible.Clear();
        _settingsDraft.FunctionBarLabelOverridesStandard.Clear();
        _settingsDraft.FunctionBarLabelOverridesFdCompatible.Clear();
        _settingsDraft.FunctionBarLabelOverridesShiftStandard.Clear();
        _settingsDraft.FunctionBarLabelOverridesShiftFdCompatible.Clear();
        _settingsDraft.FunctionBarLabelOverridesCtrlStandard.Clear();
        _settingsDraft.FunctionBarLabelOverridesCtrlFdCompatible.Clear();
        _settingsDraft.FunctionBarLabelOverridesAltStandard.Clear();
        _settingsDraft.FunctionBarLabelOverridesAltFdCompatible.Clear();
        _settingsDraft.MouseGestureCommandMap = new Dictionary<string, string>(InputSettings.DefaultMouseGestureCommandMap, StringComparer.OrdinalIgnoreCase);
        RefreshAllViews();
    }

    private void UnassignFunctionAssignmentsForCommand(string commandId)
    {
        bool isFdCompatible = string.Equals(ResolveProfileValue(), InputSettings.FdCompatibleProfileValue, StringComparison.OrdinalIgnoreCase);
        FunctionKeyProfile profile = isFdCompatible ? FunctionKeyProfile.FDCompatible : FunctionKeyProfile.Standard;
        Dictionary<string, string?> normal = GetOverrideMap(FunctionLayer.Normal, isFdCompatible);
        Dictionary<string, string?> shift = GetOverrideMap(FunctionLayer.Shift, isFdCompatible);
        Dictionary<string, string?> ctrl = GetOverrideMap(FunctionLayer.Ctrl, isFdCompatible);
        Dictionary<string, string?> alt = GetOverrideMap(FunctionLayer.Alt, isFdCompatible);
        IReadOnlyList<(FunctionLayer Layer, int Slot)> changed = UnassignEffectiveFunctionAssignments(
            profile,
            commandId,
            normal,
            shift,
            ctrl,
            alt);

        foreach (FunctionLayer layer in Enum.GetValues<FunctionLayer>())
        {
            Dictionary<string, FunctionBarLabelOverride> labelOverrides = GetFunctionBarLabelOverrideMap(layer, isFdCompatible);
            foreach ((FunctionLayer changedLayer, int slot) in changed.Where(item => item.Layer == layer))
            {
                labelOverrides.Remove($"F{slot}");
            }

            Dictionary<string, string?> map = layer switch
            {
                FunctionLayer.Shift => shift,
                FunctionLayer.Ctrl => ctrl,
                FunctionLayer.Alt => alt,
                _ => normal
            };
            SetOverrideMap(layer, isFdCompatible, map);
            SetFunctionBarLabelOverrideMap(layer, isFdCompatible, labelOverrides);
        }
    }

    internal static IReadOnlyList<(FunctionLayer Layer, int Slot)> UnassignEffectiveFunctionAssignments(
        FunctionKeyProfile profile,
        string commandId,
        Dictionary<string, string?> normal,
        Dictionary<string, string?> shift,
        Dictionary<string, string?> ctrl,
        Dictionary<string, string?> alt)
    {
        var changed = new List<(FunctionLayer Layer, int Slot)>();
        foreach ((FunctionLayer layer, Dictionary<string, string?> map) in new[]
                 {
                     (FunctionLayer.Normal, normal),
                     (FunctionLayer.Shift, shift),
                     (FunctionLayer.Ctrl, ctrl),
                     (FunctionLayer.Alt, alt)
                 })
        {
            for (int slot = 1; slot <= 12; slot++)
            {
                if (layer == FunctionLayer.Alt && slot == 4)
                {
                    continue;
                }

                string? effectiveCommandId = FunctionKeyProfileService.ResolveFunctionBarCommandId(
                    profile,
                    slot,
                    profile == FunctionKeyProfile.Standard ? normal : null,
                    profile == FunctionKeyProfile.FDCompatible ? normal : null,
                    profile == FunctionKeyProfile.Standard ? shift : null,
                    profile == FunctionKeyProfile.FDCompatible ? shift : null,
                    layer == FunctionLayer.Shift,
                    profile == FunctionKeyProfile.Standard ? ctrl : null,
                    profile == FunctionKeyProfile.FDCompatible ? ctrl : null,
                    profile == FunctionKeyProfile.Standard ? alt : null,
                    profile == FunctionKeyProfile.FDCompatible ? alt : null,
                    layer == FunctionLayer.Ctrl,
                    layer == FunctionLayer.Alt);
                if (!string.Equals(effectiveCommandId, commandId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                map[$"F{slot}"] = InputSettings.MouseGestureUnassignedCommandId;
                changed.Add((layer, slot));
            }
        }

        return changed;
    }

    private void ResetFunctionAssignmentsForCommandToDefault(string commandId)
    {
        bool isFdCompatible = string.Equals(ResolveProfileValue(), InputSettings.FdCompatibleProfileValue, StringComparison.OrdinalIgnoreCase);
        FunctionKeyProfile profile = isFdCompatible ? FunctionKeyProfile.FDCompatible : FunctionKeyProfile.Standard;
        var layerMaps = new[]
        {
            (FunctionLayer.Normal, GetOverrideMap(FunctionLayer.Normal, isFdCompatible)),
            (FunctionLayer.Shift, GetOverrideMap(FunctionLayer.Shift, isFdCompatible)),
            (FunctionLayer.Ctrl, GetOverrideMap(FunctionLayer.Ctrl, isFdCompatible)),
            (FunctionLayer.Alt, GetOverrideMap(FunctionLayer.Alt, isFdCompatible))
        };

        foreach ((FunctionLayer layer, Dictionary<string, string?> map) in layerMaps)
        {
            Dictionary<string, FunctionBarLabelOverride> labelOverrides = GetFunctionBarLabelOverrideMap(layer, isFdCompatible);
            for (int slot = 1; slot <= 12; slot++)
            {
                string slotKey = $"F{slot}";
                string? defaultCommandId = FunctionKeyProfileService.ResolveDefinition(
                    profile,
                    slot,
                    layer == FunctionLayer.Shift,
                    layer == FunctionLayer.Ctrl,
                    layer == FunctionLayer.Alt)?.CommandId;
                bool defaultMatches = string.Equals(defaultCommandId, commandId, StringComparison.OrdinalIgnoreCase);
                bool overrideMatches = map.TryGetValue(slotKey, out string? overrideCommandId) &&
                                        string.Equals(overrideCommandId, commandId, StringComparison.OrdinalIgnoreCase);
                bool tombstoneForDefault = defaultMatches && FunctionKeyProfileService.IsExplicitUnassigned(overrideCommandId);
                if (overrideMatches || tombstoneForDefault)
                {
                    map.Remove(slotKey);
                    labelOverrides.Remove(slotKey);
                }
            }

            SetOverrideMap(layer, isFdCompatible, map);
            SetFunctionBarLabelOverrideMap(layer, isFdCompatible, labelOverrides);
        }
    }

    private void ResetGestureAssignmentForCommand(string commandId)
    {
        Dictionary<string, string> map = InputSettings.NormalizeMouseGestureCommandMap(_settingsDraft.MouseGestureCommandMap);
        foreach (string gesture in map.Where(x => string.Equals(x.Value, commandId, StringComparison.OrdinalIgnoreCase)).Select(x => x.Key).ToArray())
        {
            if (InputSettings.DefaultMouseGestureCommandMap.TryGetValue(gesture, out string? defaultCommand))
            {
                map[gesture] = defaultCommand;
            }
            else
            {
                map[gesture] = InputSettings.MouseGestureUnassignedCommandId;
            }
        }
        _settingsDraft.MouseGestureCommandMap = InputSettings.NormalizeMouseGestureCommandMap(map);
    }
}

public sealed class KeyCaptureDialog : Form
{
    public Keys CapturedKeyData { get; private set; } = Keys.None;
    public bool IsDeleted { get; private set; }
    private readonly bool _deleteOrBackspaceRemovesAssignment;

    public KeyCaptureDialog(string commandDisplayName, string currentKeyText)
        : this(
            UiText.Get("dialog.input_assignment.change_key_title"),
            UiText.Format("dialog.input_assignment.change_key_prompt", commandDisplayName),
            string.IsNullOrEmpty(currentKeyText) ? UiText.Get("dialog.input_assignment.unassigned") : currentKeyText,
            deleteOrBackspaceRemovesAssignment: true)
    {
    }

    public KeyCaptureDialog()
        : this(
            UiText.Get("dialog.input_assignment.add_key_title"),
            UiText.Get("dialog.input_assignment.add_key_prompt"),
            UiText.Get("dialog.input_assignment.select_feature_after_key"),
            deleteOrBackspaceRemovesAssignment: false)
    {
    }

    private KeyCaptureDialog(
        string title,
        string promptText,
        string currentKeyText,
        bool deleteOrBackspaceRemovesAssignment)
    {
        _deleteOrBackspaceRemovesAssignment = deleteOrBackspaceRemovesAssignment;
        Text = title;
        Size = new Size(580, 320);
        MinimumSize = new Size(560, 300);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        KeyPreview = true;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(24)
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 44F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 34F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 22F));
        Controls.Add(layout);

        var promptLabel = new Label
        {
            Text = promptText,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font(Font.SystemFontName, 10.5F)
        };
        layout.Controls.Add(promptLabel, 0, 0);

        var currentKeyLabel = new Label
        {
            Text = currentKeyText,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font(Font.SystemFontName, 17F, FontStyle.Bold),
            ForeColor = Color.DarkBlue
        };
        layout.Controls.Add(currentKeyLabel, 0, 1);

        var helpLabel = new Label
        {
            Text = UiText.Get("dialog.input_assignment.key_capture_help"),
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font(Font.SystemFontName, 9.5F),
            ForeColor = Color.Gray
        };
        layout.Controls.Add(helpLabel, 0, 2);

        KeyDown += (_, e) =>
        {
            e.Handled = true;
            e.SuppressKeyPress = true;

            Keys keyCode = e.KeyCode;
            Keys modifiers = e.Modifiers;
            if (keyCode is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin)
            {
                return;
            }

            if (keyCode == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }

            if (_deleteOrBackspaceRemovesAssignment && (keyCode == Keys.Delete || keyCode == Keys.Back))
            {
                IsDeleted = true;
                DialogResult = DialogResult.OK;
                Close();
                return;
            }

            if (IsForbiddenShortcutKey(keyCode, modifiers))
            {
                return;
            }

            CapturedKeyData = keyCode | modifiers;
            DialogResult = DialogResult.OK;
            Close();
        };
    }

    private static bool IsForbiddenShortcutKey(Keys keyCode, Keys modifiers)
    {
        bool hasModifier = modifiers != Keys.None;

        if (keyCode == Keys.Enter || keyCode == Keys.Tab)
        {
            return true;
        }

        return keyCode == Keys.Escape
            || keyCode == Keys.CapsLock
            || keyCode == Keys.PrintScreen
            || keyCode == Keys.Pause;
    }
}

public sealed class FunctionKeyCaptureDialog : Form
{
    public Keys CapturedFKey { get; private set; } = Keys.None;
    public bool IsDeleted { get; private set; }

    public FunctionKeyCaptureDialog(string commandDisplayName, string currentAssignmentsText)
    {
        Text = UiText.Get("dialog.input_assignment.function_capture_title");
        Size = new Size(700, 400);
        MinimumSize = new Size(680, 380);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        KeyPreview = true;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(24)
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 48F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 24F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 14F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 14F));
        Controls.Add(layout);

        var promptLabel = new Label
        {
            Text = UiText.Format("dialog.input_assignment.function_capture_prompt", commandDisplayName, currentAssignmentsText),
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font(Font.SystemFontName, 10.5F)
        };
        layout.Controls.Add(promptLabel, 0, 0);

        var captureLabel = new Label
        {
            Text = UiText.Get("dialog.input_assignment.waiting_key"),
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font(Font.SystemFontName, 17F, FontStyle.Bold),
            ForeColor = Color.DarkBlue
        };
        layout.Controls.Add(captureLabel, 0, 1);

        var helpLabel = new Label
        {
            Text = UiText.Get("dialog.input_assignment.function_capture_help"),
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font(Font.SystemFontName, 9.5F),
            ForeColor = Color.Gray
        };
        layout.Controls.Add(helpLabel, 0, 2);

        var buttonPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoSize = false
        };
        buttonPanel.Padding = new Padding(0);
        buttonPanel.Margin = new Padding(0);
        buttonPanel.Anchor = AnchorStyles.None;
        var cancelButton = new Button { Text = UiText.Get("dialog.input_assignment.cancel"), Width = 126, Height = 34 };
        cancelButton.Margin = new Padding(8, 0, 8, 0);
        cancelButton.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        buttonPanel.Controls.Add(cancelButton);
        layout.Controls.Add(buttonPanel, 0, 3);

        KeyDown += (_, e) =>
        {
            e.Handled = true;
            e.SuppressKeyPress = true;

            if (e.KeyCode == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }

            if (e.KeyCode == Keys.Delete || e.KeyCode == Keys.Back)
            {
                IsDeleted = true;
                DialogResult = DialogResult.OK;
                Close();
                return;
            }

            if (e.KeyCode < Keys.F1 || e.KeyCode > Keys.F12)
            {
                return;
            }

            Keys modifier = e.Modifiers & (Keys.Control | Keys.Shift | Keys.Alt);
            if (modifier != Keys.None && modifier != Keys.Control && modifier != Keys.Shift && modifier != Keys.Alt)
            {
                return;
            }
            if (modifier == Keys.Alt && e.KeyCode == Keys.F4)
            {
                MessageBox.Show(this, UiText.Get("dialog.input_assignment.alt_f4_reserved"), UiText.Get("dialog.input_assignment.input_unavailable"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            CapturedFKey = e.KeyCode | modifier;
            string prefix = modifier switch
            {
                Keys.Control => "Ctrl+",
                Keys.Shift => "Shift+",
                Keys.Alt => "Alt+",
                _ => string.Empty
            };
            captureLabel.Text = UiText.Format("dialog.input_assignment.captured_key", $"{prefix}{e.KeyCode}");
            captureLabel.ForeColor = Color.Crimson;
            DialogResult = DialogResult.OK;
            Close();
        };
    }
}

public sealed class FunctionAssignModeDialog : Form
{
    public string SelectedMode { get; private set; } = "add";

    public FunctionAssignModeDialog(string commandDisplayName, IReadOnlyList<string> currentSlots, string newSlot)
    {
        Text = UiText.Get("dialog.input_assignment.function_assignment_mode_title");
        Size = new Size(560, 280);
        MinimumSize = new Size(540, 260);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(16)
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 58F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 18F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 24F));
        Controls.Add(layout);

        layout.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font(Font.SystemFontName, 10F),
            Text = UiText.Format("dialog.input_assignment.function_assignment_mode_prompt", commandDisplayName, string.Join(", ", currentSlots), newSlot)
        }, 0, 0);

        layout.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Color.DimGray,
            Text = UiText.Get("dialog.input_assignment.function_assignment_mode_note")
        }, 0, 1);

        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        var cancel = new Button { Text = UiText.Get("dialog.input_assignment.cancel"), Width = 112, Height = 32 };
        var replace = new Button { Text = UiText.Get("dialog.input_assignment.replace"), Width = 112, Height = 32 };
        var add = new Button { Text = UiText.Get("dialog.input_assignment.add"), Width = 112, Height = 32 };
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        replace.Click += (_, _) => { SelectedMode = "replace"; DialogResult = DialogResult.OK; Close(); };
        add.Click += (_, _) => { SelectedMode = "add"; DialogResult = DialogResult.OK; Close(); };
        panel.Controls.Add(cancel);
        panel.Controls.Add(replace);
        panel.Controls.Add(add);
        layout.Controls.Add(panel, 0, 2);
    }
}

public sealed class AssignmentConflictDialog : Form
{
    public AssignmentConflictDialog(
        string title,
        string message,
        string assignedFeatureName,
        string assignedFeatureDescription,
        bool showOverwrite = true,
        string overwriteText = "")
    {
        Text = title;
        Size = new Size(560, 300);
        MinimumSize = new Size(540, 280);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(16)
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 56F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 24F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 20F));
        Controls.Add(layout);

        var messageLabel = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font(Font.SystemFontName, 10F),
            Text = UiText.Format("dialog.input_assignment.conflict_detail", message, assignedFeatureName, assignedFeatureDescription)
        };
        layout.Controls.Add(messageLabel, 0, 0);

        var noteLabel = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Color.DimGray,
            Font = new Font(Font.SystemFontName, 9.5F),
            Text = UiText.Get(showOverwrite ? "dialog.input_assignment.conflict_overwrite_note" : "dialog.input_assignment.conflict_remove_note")
        };
        layout.Controls.Add(noteLabel, 0, 1);

        var buttonPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false
        };
        var cancel = new Button { Text = UiText.Get("dialog.input_assignment.cancel"), DialogResult = DialogResult.Cancel, Width = 112, Height = 32 };
        buttonPanel.Controls.Add(cancel);
        if (showOverwrite)
        {
            var overwrite = new Button { Text = string.IsNullOrWhiteSpace(overwriteText) ? UiText.Get("dialog.input_assignment.overwrite") : overwriteText, DialogResult = DialogResult.Yes, Width = 112, Height = 32 };
            buttonPanel.Controls.Add(overwrite);
            AcceptButton = overwrite;
        }
        else
        {
            var apply = new Button { Text = string.IsNullOrWhiteSpace(overwriteText) ? UiText.Get("dialog.input_assignment.overwrite") : overwriteText, DialogResult = DialogResult.Yes, Width = 112, Height = 32 };
            buttonPanel.Controls.Add(apply);
            AcceptButton = apply;
        }
        CancelButton = cancel;
        layout.Controls.Add(buttonPanel, 0, 2);
    }
}

public sealed class ShortcutInsertModeDialog : Form
{
    public string SelectedMode { get; private set; } = "cancel";

    public ShortcutInsertModeDialog(string commandDisplayName, IReadOnlyList<string> currentKeys, string newGesture)
    {
        Text = UiText.Get("dialog.input_assignment.shortcut_assignment_mode_title");
        Size = new Size(560, 280);
        MinimumSize = new Size(540, 260);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(16)
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 58F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 20F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 22F));
        Controls.Add(layout);

        var text = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font(Font.SystemFontName, 10F),
            Text = UiText.Format("dialog.input_assignment.shortcut_assignment_mode_prompt", commandDisplayName, string.Join(", ", currentKeys), newGesture)
        };
        layout.Controls.Add(text, 0, 0);

        layout.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Color.DimGray,
            Text = UiText.Get("dialog.input_assignment.shortcut_assignment_mode_note")
        }, 0, 1);

        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        var cancel = new Button { Text = UiText.Get("dialog.input_assignment.cancel"), Width = 112, Height = 32 };
        var replace = new Button { Text = UiText.Get("dialog.input_assignment.overwrite"), Width = 112, Height = 32 };
        var add = new Button { Text = UiText.Get("dialog.input_assignment.add"), Width = 112, Height = 32 };
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        replace.Click += (_, _) => { SelectedMode = "replace"; DialogResult = DialogResult.OK; Close(); };
        add.Click += (_, _) => { SelectedMode = "add"; DialogResult = DialogResult.OK; Close(); };
        panel.Controls.Add(cancel);
        panel.Controls.Add(replace);
        panel.Controls.Add(add);
        layout.Controls.Add(panel, 0, 2);
    }
}

public sealed class ShortcutDeleteDialog : Form
{
    public bool DeleteAll { get; private set; }
    public string? SelectedGesture { get; private set; }

    public ShortcutDeleteDialog(string commandDisplayName, IReadOnlyList<string> currentKeys)
    {
        Text = UiText.Get("dialog.input_assignment.shortcut_delete_title");
        Size = new Size(500, 340);
        MinimumSize = new Size(480, 320);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(16)
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 64F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52F));
        Controls.Add(layout);

        layout.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Text = UiText.Format("dialog.input_assignment.shortcut_delete_prompt", commandDisplayName)
        }, 0, 0);

        var list = new ListBox { Dock = DockStyle.Fill };
        foreach (string key in currentKeys)
        {
            list.Items.Add(key);
        }
        if (list.Items.Count > 0) list.SelectedIndex = 0;
        layout.Controls.Add(list, 0, 1);

        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        var cancel = new Button { Text = UiText.Get("dialog.input_assignment.cancel"), Width = 112, Height = 32 };
        var removeAll = new Button { Text = UiText.Get("dialog.input_assignment.remove_all"), Width = 112, Height = 32 };
        var removeOne = new Button { Text = UiText.Get("dialog.input_assignment.remove_selected"), Width = 112, Height = 32 };
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        removeAll.Click += (_, _) => { DeleteAll = true; DialogResult = DialogResult.OK; Close(); };
        removeOne.Click += (_, _) =>
        {
            if (list.SelectedItem is string gesture)
            {
                SelectedGesture = gesture;
                DialogResult = DialogResult.OK;
                Close();
            }
        };
        panel.Controls.Add(cancel);
        panel.Controls.Add(removeAll);
        panel.Controls.Add(removeOne);
        layout.Controls.Add(panel, 0, 2);
    }
}

public sealed class GestureCaptureOverlay : Form
{
    private readonly MouseGestureRecognizer _recognizer = new();
    private bool _isRightDragging;
    private readonly Label _gestureLabel;

    public string? ResultGesture { get; private set; }
    public bool IsDeleted { get; private set; }

    public GestureCaptureOverlay(string commandName)
    {
        Text = UiText.Get("dialog.input_assignment.gesture_capture_title");
        Size = new Size(740, 420);
        MinimumSize = new Size(700, 390);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        BackColor = Color.FromArgb(245, 245, 245);
        KeyPreview = true;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(24)
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 48F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 28F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 24F));
        Controls.Add(layout);

        var statusLabel = new Label
        {
            Text = UiText.Format("dialog.input_assignment.gesture_capture_prompt", commandName),
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font(Font.SystemFontName, 11F),
            AutoEllipsis = false
        };
        layout.Controls.Add(statusLabel, 0, 0);

        _gestureLabel = new Label
        {
            Text = UiText.Get("dialog.input_assignment.start_right_drag"),
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font(Font.SystemFontName, 17F, FontStyle.Bold),
            ForeColor = Color.DarkBlue
        };
        layout.Controls.Add(_gestureLabel, 0, 1);

        var helpLabel = new Label
        {
            Text = UiText.Get("dialog.input_assignment.gesture_capture_help"),
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font(Font.SystemFontName, 9.5F),
            ForeColor = Color.Gray
        };
        layout.Controls.Add(helpLabel, 0, 2);

        MouseDown += Overlay_MouseDown;
        MouseMove += Overlay_MouseMove;
        MouseUp += Overlay_MouseUp;
        foreach (Control c in layout.Controls)
        {
            c.MouseDown += Overlay_MouseDown;
            c.MouseMove += Overlay_MouseMove;
            c.MouseUp += Overlay_MouseUp;
        }

        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
            else if (e.KeyCode == Keys.Delete || e.KeyCode == Keys.Back)
            {
                IsDeleted = true;
                DialogResult = DialogResult.OK;
                Close();
            }
        };
    }

    private void Overlay_MouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Right)
        {
            return;
        }

        _recognizer.Begin(PointToClient(Cursor.Position));
        _isRightDragging = true;
        _gestureLabel.Text = UiText.Get("dialog.input_assignment.right_dragging");
        _gestureLabel.ForeColor = Color.Crimson;
    }

    private void Overlay_MouseMove(object? sender, MouseEventArgs e)
    {
        if (!_isRightDragging)
        {
            return;
        }

        _recognizer.Update(PointToClient(Cursor.Position));
        string text = _recognizer.GestureText;
        if (!string.IsNullOrEmpty(text))
        {
            _gestureLabel.Text = UiText.Format("dialog.input_assignment.gesture_input", text);
        }
    }

    private void Overlay_MouseUp(object? sender, MouseEventArgs e)
    {
        if (!_isRightDragging || e.Button != MouseButtons.Right)
        {
            return;
        }

        _isRightDragging = false;
        string gestureId = _recognizer.End(PointToClient(Cursor.Position));
        if (!string.IsNullOrEmpty(gestureId))
        {
            ResultGesture = gestureId;
            DialogResult = DialogResult.OK;
            Close();
            return;
        }

        _gestureLabel.Text = UiText.Get("dialog.input_assignment.start_right_drag");
        _gestureLabel.ForeColor = Color.DarkBlue;
    }
}
