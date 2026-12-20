using MidFD.Models;
using MidFD.Services;
using MidFD.Commands;

namespace MidFD.Dialogs;

public class QuickAccessDialog : Form
{
    private enum CategoryFilterKind
    {
        AllCategories,
        Uncategorized,
        NamedCategory
    }

    private sealed record CategoryFilterOption(CategoryFilterKind Kind, string? CategoryName);

    private static readonly CategoryFilterOption AllCategoriesFilterOption = new(CategoryFilterKind.AllCategories, null);
    private static readonly CategoryFilterOption UncategorizedFilterOption = new(CategoryFilterKind.Uncategorized, null);

    private readonly TabControl _tabControl;
    private readonly TextBox _queryTextBox;
    private readonly ComboBox _categoryFilterComboBox;
    private readonly ListView _registeredListView;
    private readonly ListView _recentListView;
    private readonly ListView _historyListView;
    private readonly Button _okButton;
    private readonly Button _saveButton;
    private readonly Button _cancelButton;
    private readonly Button _addButton;
    private readonly Button _editButton;
    private readonly Button _deleteButton;
    private readonly Button _moveUpButton;
    private readonly Button _moveDownButton;
    private readonly Label _tabDescriptionLabel;
    private readonly Label _summaryLabel;
    private readonly Label _hintLabel;
    private readonly string _currentPath;
    private QuickAccessStore _workingStore;
    private readonly IReadOnlyList<QuickAccessEntry> _historyEntries;
    private readonly Func<string, CommandExecutionContext, BrowserQuickAccessDraftMutationResult?> _executeDraftCommand;
    private readonly QuickAccessOpenDiagnostics? _diagnostics;
    private readonly bool _destinationSelectionMode;
    private readonly Font _registeredHeaderFont;
    private readonly HashSet<string> _collapsedRegisteredCategories = new(StringComparer.OrdinalIgnoreCase);
    private bool _openCompletionLogged;
    private bool _suppressCategoryFilterChanged;

    public string? SelectedPath { get; private set; }
    public QuickAccessEntry? SelectedEntry { get; private set; }
    public QuickAccessStore UpdatedStore => _workingStore.Clone();
    public QuickAccessDialogCloseAction CloseAction { get; private set; } = QuickAccessDialogCloseAction.Cancel;

    public QuickAccessDialog(
        QuickAccessStore store,
        string currentPath,
        IReadOnlyList<QuickAccessEntry> historyEntries,
        Func<string, CommandExecutionContext, BrowserQuickAccessDraftMutationResult?> executeDraftCommand,
        QuickAccessOpenDiagnostics? diagnostics = null,
        bool destinationSelectionMode = false)
    {
        const int sideMargin = 16;
        const int topMargin = 8;
        _diagnostics = diagnostics;
        _destinationSelectionMode = destinationSelectionMode;
        _executeDraftCommand = executeDraftCommand ?? throw new ArgumentNullException(nameof(executeDraftCommand));
        _workingStore = _diagnostics?.MeasureStep(
            "QuickAccess.LoadConfig",
            store.Clone,
            cloned => $"itemCount={cloned.Bookmarks.Count + cloned.Aliases.Count + cloned.Recents.Count} source=in-memory-store success=success")
            ?? store.Clone();
        _registeredHeaderFont = new Font(Font, FontStyle.Bold);
        _currentPath = currentPath;
        _historyEntries = historyEntries;

        Text = UiText.Get("dialog.quick_access.title");
        ClientSize = new Size(920, 690);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        KeyPreview = true;
        AutoScaleMode = AutoScaleMode.Font;
        MinimumSize = new Size(820, 600);

        int contentWidth = ClientSize.Width - (sideMargin * 2);
        int currentTop = topMargin;

        _tabDescriptionLabel = new Label
        {
            Left = sideMargin,
            Top = currentTop,
            Width = contentWidth,
            Height = 20,
            ForeColor = SystemColors.ControlText,
            AutoEllipsis = true,
            TabStop = false
        };
        Controls.Add(_tabDescriptionLabel);
        currentTop = _tabDescriptionLabel.Bottom + 2;

        var queryLabel = new Label
        {
            Left = sideMargin,
            Top = currentTop,
            Width = contentWidth,
            Height = 20,
            Text = UiText.Get("dialog.quick_access.filter_label"),
            AutoSize = true
        };
        Controls.Add(queryLabel);
        currentTop = queryLabel.Bottom + 1;

        int filterLabelWidth = 96;
        int filterGap = 8;
        int filterComboWidth = 190;
        int queryWidth = contentWidth - filterLabelWidth - filterGap - filterComboWidth - filterGap;
        _queryTextBox = new TextBox
        {
            Left = sideMargin,
            Top = currentTop,
            Width = queryWidth,
            Height = 24
        };
        _queryTextBox.TabIndex = 0;
        Controls.Add(_queryTextBox);

        var categoryFilterLabel = new Label
        {
            Left = _queryTextBox.Right + filterGap,
            Top = currentTop + 4,
            Width = filterLabelWidth,
            Height = 20,
            Text = UiText.Get("dialog.quick_access.category"),
            AutoSize = false
        };
        Controls.Add(categoryFilterLabel);

        _categoryFilterComboBox = new ComboBox
        {
            Left = categoryFilterLabel.Right + filterGap,
            Top = currentTop,
            Width = filterComboWidth,
            Height = 24,
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        _categoryFilterComboBox.FormattingEnabled = true;
        _categoryFilterComboBox.Format += (_, e) =>
        {
            if (e.ListItem is CategoryFilterOption option)
            {
                e.Value = GetCategoryFilterDisplayLabel(option);
            }
        };
        _categoryFilterComboBox.TabIndex = 1;
        Controls.Add(_categoryFilterComboBox);
        currentTop = _queryTextBox.Bottom + 6;

        _tabControl = new TabControl
        {
            Left = sideMargin,
            Top = currentTop,
            Width = contentWidth,
            Height = 332,
            TabIndex = 0,
            TabStop = false
        };
        _tabControl.TabPages.Add(UiText.Get("dialog.quick_access.tab.registered"));
        _tabControl.TabPages.Add(UiText.Get("dialog.quick_access.tab.recent"));
        _tabControl.TabPages.Add(UiText.Get("dialog.quick_access.tab.history"));
        _tabControl.SelectedIndexChanged += (_, _) =>
        {
            EnsureSelection(GetActiveListView());
            BeginInvoke(new Action(FocusActiveListView));
            UpdateContextText();
            UpdateButtonState();
            UpdateSummaryText();
        };
        Controls.Add(_tabControl);
        currentTop = _tabControl.Bottom + 6;

        _registeredListView = CreateListView(includeCategoryColumn: true);
        _recentListView = CreateListView(includeCategoryColumn: false);
        _historyListView = CreateListView(includeCategoryColumn: false);

        _tabControl.TabPages[0].Controls.Add(_registeredListView);
        _tabControl.TabPages[1].Controls.Add(_recentListView);
        _tabControl.TabPages[2].Controls.Add(_historyListView);

        // 中段ボタン (FlowLayoutPanel で管理して見切れ防止)
        var middleButtonPanel = new FlowLayoutPanel
        {
            Left = sideMargin,
            Top = currentTop,
            Width = contentWidth,
            Height = 30,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false
        };

        _addButton = new Button
        {
            Text = UiText.Get("dialog.quick_access.add_entry"),
            Width = 120,
            Height = 30,
            Margin = new Padding(0, 0, 4, 0)
        };
        _addButton.TabIndex = 0;
        _addButton.Click += AddEntry;

        _editButton = new Button
        {
            Text = UiText.Get("dialog.quick_access.edit_selected"),
            Width = 104,
            Height = 30,
            Margin = new Padding(0, 0, 4, 0)
        };
        _editButton.TabIndex = 1;
        _editButton.Click += EditSelected;

        _deleteButton = new Button
        {
            Text = UiText.Get("dialog.quick_access.delete_registered"),
            Width = 110,
            Height = 30,
            Margin = new Padding(0, 0, 4, 0)
        };
        _deleteButton.TabIndex = 2;
        _deleteButton.Click += DeleteSelected;

        _moveUpButton = new Button
        {
            Text = UiText.Get("dialog.quick_access.move_up"),
            Width = 100,
            Height = 30,
            Margin = new Padding(0, 0, 4, 0)
        };
        _moveUpButton.TabIndex = 3;
        _moveUpButton.Click += MoveSelectedUp;

        _moveDownButton = new Button
        {
            Text = UiText.Get("dialog.quick_access.move_down"),
            Width = 100,
            Height = 30,
            Margin = new Padding(0, 0, 0, 0)
        };
        _moveDownButton.TabIndex = 4;
        _moveDownButton.Click += MoveSelectedDown;

        middleButtonPanel.Controls.Add(_addButton);
        middleButtonPanel.Controls.Add(_editButton);
        middleButtonPanel.Controls.Add(_deleteButton);
        middleButtonPanel.Controls.Add(_moveUpButton);
        middleButtonPanel.Controls.Add(_moveDownButton);
        middleButtonPanel.TabIndex = 3;
        middleButtonPanel.TabStop = false;
        Controls.Add(middleButtonPanel);
        currentTop = middleButtonPanel.Bottom + 6;

        _hintLabel = new Label
        {
            Text = GetBottomHintText(),
            Left = sideMargin,
            Top = currentTop,
            Width = contentWidth,
            Height = 40,
            ForeColor = SystemColors.GrayText,
            AutoEllipsis = true,
            TabStop = false
        };
        Controls.Add(_hintLabel);
        currentTop = _hintLabel.Bottom + 1;

        _summaryLabel = new Label
        {
            Left = sideMargin,
            Top = currentTop,
            Width = contentWidth,
            Height = 20,
            ForeColor = SystemColors.GrayText,
            AutoEllipsis = true,
            TabStop = false
        };
        Controls.Add(_summaryLabel);
        currentTop = _summaryLabel.Bottom + 1;

        _okButton = new Button
        {
            Text = UiText.Get("dialog.quick_access.move"),
            DialogResult = DialogResult.OK,
            MinimumSize = new Size(80, 30)
        };
        _okButton.TabIndex = 4;
        _okButton.Click += (_, _) => ConfirmSelection();

        _saveButton = new Button
        {
            Text = UiText.Get("dialog.quick_access.close"),
            DialogResult = DialogResult.OK,
            MinimumSize = new Size(80, 30)
        };
        _saveButton.TabIndex = 5;
        _saveButton.Click += (_, _) => ConfirmSaveOnly();

        _cancelButton = new Button
        {
            Text = UiText.Get("dialog.quick_access.cancel"),
            DialogResult = DialogResult.Cancel,
            MinimumSize = new Size(80, 30)
        };
        _cancelButton.TabIndex = 6;
        _cancelButton.Click += (_, _) => CancelDialog();

        Controls.Add(_okButton);
        Controls.Add(_saveButton);
        Controls.Add(_cancelButton);

        FileOperationDialogLayoutHelper.ApplyModernBottomActionRow(
            this,
            new[] { _okButton, _saveButton, _cancelButton },
            currentTop,
            buttonGap: 12,
            contentGap: 12);

        if (_destinationSelectionMode)
        {
            Text = UiText.Get("dialog.quick_access.destination_title");
            _saveButton.Visible = false;
            _addButton.Visible = false;
            _editButton.Visible = false;
            _deleteButton.Visible = false;
            _moveUpButton.Visible = false;
            _moveDownButton.Visible = false;
            _okButton.Text = UiText.Get("dialog.quick_access.select_destination");
        }

        AcceptButton = _okButton;
        CancelButton = _cancelButton;

        KeyDown += QuickAccessDialog_KeyDown;
        _queryTextBox.TextChanged += (_, _) => RefreshItems("QueryChanged");
        _categoryFilterComboBox.SelectedIndexChanged += (_, _) =>
        {
            if (_suppressCategoryFilterChanged)
            {
                return;
            }

            RefreshItems("CategoryChanged");
        };
        _queryTextBox.KeyDown += QueryTextBox_KeyDown;

        RefreshItems("Initial");
        _tabControl.SelectedIndex = 0;
        EnsureSelection(_registeredListView);
        _diagnostics?.MeasureStep("QuickAccess.ApplyUi", () =>
        {
            UpdateContextText();
            UpdateButtonState();
        }, $"itemCount={GetActiveListView().Items.Count} success=success");
        if (_diagnostics == null)
        {
            UpdateContextText();
            UpdateButtonState();
        }

        Shown += (_, _) =>
        {
            BeginInvoke(new Action(FocusActiveListView));
            if (_openCompletionLogged)
            {
                return;
            }

            _openCompletionLogged = true;
            _diagnostics?.LogOpenEnd(GetActiveTabName(), GetActiveListView().Items.Count);
        };
    }

    private ListView CreateListView(bool includeCategoryColumn)
    {
        var listView = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            HideSelection = false,
            MultiSelect = false,
            ShowItemToolTips = true,
            BackColor = Color.Black,
            ForeColor = Color.Cyan,
            TabIndex = 0
        };
        listView.Columns.Add(UiText.Get("dialog.quick_access.column.number"), 52);
        listView.Columns.Add(UiText.Get("dialog.quick_access.column.display_name"), includeCategoryColumn ? 170 : 190);
        if (includeCategoryColumn)
        {
            listView.Columns.Add(UiText.Get("dialog.quick_access.column.category"), 120);
        }

        listView.Columns.Add(UiText.Get("dialog.quick_access.column.destination"), includeCategoryColumn ? 220 : 300);
        listView.Columns.Add(UiText.Get("dialog.quick_access.column.kind"), 80);
        listView.Columns.Add(UiText.Get("dialog.quick_access.column.status"), 170);
        listView.DoubleClick += (_, _) =>
        {
            if (includeCategoryColumn && GetSelectedRegisteredHeaderCategory() != null)
            {
                return;
            }

            ConfirmSelection();
        };
        if (includeCategoryColumn)
        {
            listView.MouseClick += RegisteredListView_MouseClick;
        }
        listView.KeyDown += ListView_KeyDown;

        listView.SelectedIndexChanged += (_, _) => UpdateButtonState();
        return listView;
    }

    private void QuickAccessDialog_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            CancelDialog();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }

        if (e.Control && e.KeyCode == Keys.F)
        {
            FocusSearchBox();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }

        if (IsTextInputControlActive(ActiveControl))
        {
            return;
        }

        if (_destinationSelectionMode)
        {
            return;
        }

        if (e.KeyCode == Keys.Insert)
        {
            AddEntry(null, EventArgs.Empty);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.N)
        {
            AddEntry(null, EventArgs.Empty);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.F4)
        {
            EditSelected(null, EventArgs.Empty);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Delete)
        {
            DeleteSelected(null, EventArgs.Empty);
            e.Handled = true;
        }
    }

    private void QueryTextBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Down && GetActiveListView().Items.Count > 0)
        {
            FocusActiveListView();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }

        if (e.KeyCode == Keys.Enter)
        {
            ConfirmSelection();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }

    }

    private void RefreshItems(string reason)
    {
        if (_diagnostics != null)
        {
            _diagnostics.MeasureStep(
                "QuickAccess.BuildItems",
                () =>
                {
                    RefreshItemsCore();
                    return GetActiveListView().Items.Count;
                },
                itemCount => $"reason={reason} itemCount={itemCount} success=success");
            return;
        }

        RefreshItemsCore();
    }

    private void RefreshItemsCore()
    {
        string selectedPath = GetSelectedEntry()?.Path ?? string.Empty;
        string? selectedHeaderCategory = GetSelectedRegisteredHeaderCategory();
        RefreshCategoryFilterOptions();
        string query = _queryTextBox.Text;

        IReadOnlyList<QuickAccessEntry> registeredEntries = QuickAccessService.GetRegisteredEntries(_workingStore);
        registeredEntries = FilterRegisteredEntries(registeredEntries, query);
        IReadOnlyList<QuickAccessEntry> recentEntries = QuickAccessService.FilterEntries(QuickAccessService.GetRecentEntries(_workingStore), query, _diagnostics);
        IReadOnlyList<QuickAccessEntry> historyEntries = QuickAccessService.FilterEntries(QuickAccessService.GetHistoryEntries(_historyEntries), query, _diagnostics);

        RefreshRegisteredList(registeredEntries);
        RefreshList(_recentListView, recentEntries);
        RefreshList(_historyListView, historyEntries);

        UpdateTabText(registeredEntries.Count, recentEntries.Count, historyEntries.Count);
        if (!string.IsNullOrWhiteSpace(selectedPath))
        {
            SelectPath(GetActiveListView(), selectedPath);
        }
        else if (!string.IsNullOrWhiteSpace(selectedHeaderCategory))
        {
            SelectRegisteredCategoryHeader(selectedHeaderCategory);
        }

        UpdateSummaryText();
    }

    private void RefreshRegisteredList(IReadOnlyList<QuickAccessEntry> entries)
    {
        int visibleOrdinal = 0;
        _registeredListView.BeginUpdate();
        _registeredListView.Items.Clear();
        foreach (string category in QuickAccessService.GetRegisteredCategoryOrder(entries))
        {
            List<QuickAccessEntry> categoryEntries = entries
                .Where(entry => string.Equals(QuickAccessService.GetEntryCategoryLabel(entry), category, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (categoryEntries.Count == 0)
            {
                continue;
            }

            bool collapsed = _collapsedRegisteredCategories.Contains(category);
            string categoryDisplayName = GetCategoryHeaderDisplayLabel(category, categoryEntries);
            var headerItem = new ListViewItem(string.Empty)
            {
                Tag = new RegisteredCategoryHeaderRow(category),
                BackColor = Color.FromArgb(24, 48, 96),
                ForeColor = Color.White,
                Font = _registeredHeaderFont,
                ToolTipText = UiText.Format(
                    "dialog.quick_access.category_header_tooltip",
                    categoryDisplayName,
                    UiText.Get(collapsed ? "dialog.quick_access.collapsed" : "dialog.quick_access.expanded"))
            };
            headerItem.SubItems.Add(UiText.Format(
                "dialog.quick_access.category_header",
                collapsed ? "▶" : "▼",
                categoryDisplayName,
                categoryEntries.Count));
            headerItem.SubItems.Add(string.Empty);
            headerItem.SubItems.Add(string.Empty);
            headerItem.SubItems.Add(string.Empty);
            headerItem.SubItems.Add(string.Empty);
            headerItem.SubItems.Add(string.Empty);
            _registeredListView.Items.Add(headerItem);

            if (collapsed)
            {
                continue;
            }

            foreach (QuickAccessEntry entry in categoryEntries)
            {
                visibleOrdinal++;
                string rawStatus = QuickAccessService.GetEntryStatusLabel(entry, _currentPath, _diagnostics);
                string status = GetLocalizedStatus(rawStatus);
                string categoryLabel = GetLocalizedEntryCategoryLabel(entry);
                var item = new ListViewItem(GetVisibleNumberText(visibleOrdinal));
                item.SubItems.Add(entry.DisplayName);
                item.SubItems.Add(categoryLabel);
                item.SubItems.Add(QuickAccessService.GetEntryValueLabel(entry));
                item.SubItems.Add(GetEntryKindDisplayLabel(entry));
                item.SubItems.Add(status);
                item.ToolTipText = GetEntryTooltipDisplayText(entry, categoryLabel, GetEntryKindDisplayLabel(entry), status);
                item.Tag = entry;
                if (rawStatus.StartsWith("見つからない", StringComparison.Ordinal))
                {
                    item.ForeColor = Color.DarkSalmon;
                }
                else if (rawStatus.StartsWith("現在地", StringComparison.Ordinal))
                {
                    item.ForeColor = Color.LightGreen;
                }

                _registeredListView.Items.Add(item);
            }
        }

        _registeredListView.EndUpdate();
    }

    private void RefreshList(ListView listView, IReadOnlyList<QuickAccessEntry> entries)
    {
        int visibleOrdinal = 0;
        listView.BeginUpdate();
        listView.Items.Clear();

        foreach (QuickAccessEntry entry in entries)
        {
            visibleOrdinal++;
            string rawStatus = QuickAccessService.GetEntryStatusLabel(entry, _currentPath, _diagnostics);
            string status = GetLocalizedStatus(rawStatus);
            var item = new ListViewItem(GetVisibleNumberText(visibleOrdinal));
            item.SubItems.Add(entry.DisplayName);
            item.SubItems.Add(QuickAccessService.GetEntryValueLabel(entry));
            item.SubItems.Add(GetEntryKindDisplayLabel(entry));
            item.SubItems.Add(status);
            item.ToolTipText = GetEntryTooltipDisplayText(entry, GetLocalizedEntryCategoryLabel(entry), GetEntryKindDisplayLabel(entry), status);
            item.Tag = entry;
            if (rawStatus.StartsWith("見つからない", StringComparison.Ordinal))
            {
                item.ForeColor = Color.DarkSalmon;
            }
            else if (rawStatus.StartsWith("現在地", StringComparison.Ordinal))
            {
                item.ForeColor = Color.LightGreen;
            }

            listView.Items.Add(item);
        }

        listView.EndUpdate();
    }

    private IReadOnlyList<QuickAccessEntry> FilterRegisteredEntries(IReadOnlyList<QuickAccessEntry> entries, string query)
    {
        CategoryFilterOption categoryFilter = GetSelectedCategoryFilter();
        IEnumerable<QuickAccessEntry> filtered = entries;
        if (categoryFilter.Kind == CategoryFilterKind.Uncategorized)
        {
            filtered = filtered.Where(entry =>
                string.IsNullOrWhiteSpace(QuickAccessService.NormalizeCategoryName(entry.CategoryName)));
        }
        else if (categoryFilter.Kind == CategoryFilterKind.NamedCategory &&
                 !string.IsNullOrWhiteSpace(categoryFilter.CategoryName))
        {
            filtered = filtered.Where(entry =>
                string.Equals(
                    QuickAccessService.NormalizeCategoryName(entry.CategoryName),
                    categoryFilter.CategoryName,
                    StringComparison.OrdinalIgnoreCase));
        }

        return QuickAccessService.FilterEntries(filtered, query, _diagnostics);
    }

    private void RefreshCategoryFilterOptions()
    {
        CategoryFilterOption previous = GetSelectedCategoryFilter();
        var categories = QuickAccessService.GetKnownCategoryNames(_workingStore);
        _suppressCategoryFilterChanged = true;
        _categoryFilterComboBox.BeginUpdate();
        _categoryFilterComboBox.Items.Clear();
        _categoryFilterComboBox.Items.Add(AllCategoriesFilterOption);
        _categoryFilterComboBox.Items.Add(UncategorizedFilterOption);
        foreach (string category in categories)
        {
            _categoryFilterComboBox.Items.Add(new CategoryFilterOption(CategoryFilterKind.NamedCategory, category));
        }

        int index = _categoryFilterComboBox.Items.IndexOf(previous);
        _categoryFilterComboBox.SelectedIndex = index >= 0 ? index : 0;
        _categoryFilterComboBox.EndUpdate();
        _suppressCategoryFilterChanged = false;
    }

    private CategoryFilterOption GetSelectedCategoryFilter()
        => _categoryFilterComboBox.SelectedItem as CategoryFilterOption ?? AllCategoriesFilterOption;

    private static string GetCategoryFilterDisplayLabel(CategoryFilterOption option)
        => option.Kind switch
        {
            CategoryFilterKind.AllCategories => UiText.Get("dialog.quick_access.all_categories"),
            CategoryFilterKind.Uncategorized => UiText.Get("dialog.quick_access.uncategorized"),
            CategoryFilterKind.NamedCategory => option.CategoryName ?? string.Empty,
            _ => string.Empty
        };

    private static string GetLocalizedEntryCategoryLabel(QuickAccessEntry entry)
        => string.IsNullOrWhiteSpace(QuickAccessService.NormalizeCategoryName(entry.CategoryName))
            ? UiText.Get("dialog.quick_access.uncategorized")
            : QuickAccessService.NormalizeCategoryName(entry.CategoryName) ?? string.Empty;

    private static string GetCategoryHeaderDisplayLabel(string category, IReadOnlyList<QuickAccessEntry> entries)
        => entries.All(entry => string.IsNullOrWhiteSpace(QuickAccessService.NormalizeCategoryName(entry.CategoryName)))
            ? UiText.Get("dialog.quick_access.uncategorized")
            : category;

    private static string GetLocalizedStatus(string status) => status switch
    {
        "現在地" => UiText.Get("dialog.quick_access.status.current_location"),
        "戻る候補" => UiText.Get("dialog.quick_access.status.back_candidate"),
        "進む候補" => UiText.Get("dialog.quick_access.status.forward_candidate"),
        "移動可" => UiText.Get("dialog.quick_access.status.navigable"),
        "見つからない" => UiText.Get("dialog.quick_access.status.not_found"),
        _ => status
    };

    private static string GetEntryKindDisplayLabel(QuickAccessEntry entry) => entry.Kind switch
    {
        QuickAccessEntryKind.Bookmark => UiText.Get("dialog.quick_access.kind.bookmark"),
        QuickAccessEntryKind.Alias => UiText.Get("dialog.quick_access.kind.alias"),
        QuickAccessEntryKind.Recent => UiText.Get("dialog.quick_access.kind.recent"),
        QuickAccessEntryKind.History => UiText.Get(entry.DisplayName.StartsWith("進む:", StringComparison.Ordinal)
            ? "dialog.quick_access.kind.forward_history"
            : "dialog.quick_access.kind.back_history"),
        _ => string.Empty
    };

    private static string GetEntryTooltipDisplayText(QuickAccessEntry entry, string category, string kind, string status)
        => UiText.Format("dialog.quick_access.entry_tooltip", entry.DisplayName, category, entry.Path, kind, status);

    private bool HasActiveRegisteredFilter()
    {
        return !string.IsNullOrWhiteSpace(_queryTextBox.Text) ||
               GetSelectedCategoryFilter().Kind != CategoryFilterKind.AllCategories;
    }

    private ListView GetActiveListView()
    {
        return _tabControl.SelectedIndex switch
        {
            1 => _recentListView,
            2 => _historyListView,
            _ => _registeredListView
        };
    }

    private void FocusActiveListView()
    {
        ListView listView = GetActiveListView();
        EnsureSelection(listView);
        listView.Select();
        listView.Focus();
    }

    private void FocusSearchBox()
    {
        _queryTextBox.Focus();
        _queryTextBox.SelectAll();
    }

    protected override bool ProcessDialogKey(Keys keyData)
    {
        bool isCtrlTab = (keyData & Keys.Control) == Keys.Control && (keyData & Keys.KeyCode) == Keys.Tab;
        if (isCtrlTab)
        {
            int nextIndex = (keyData & Keys.Shift) == Keys.Shift
                ? (_tabControl.SelectedIndex + _tabControl.TabPages.Count - 1) % _tabControl.TabPages.Count
                : (_tabControl.SelectedIndex + 1) % _tabControl.TabPages.Count;
            _tabControl.SelectedIndex = nextIndex;
            return true;
        }

        if ((keyData & Keys.KeyCode) != Keys.Tab)
        {
            return base.ProcessDialogKey(keyData);
        }

        bool reverse = (keyData & Keys.Shift) == Keys.Shift;
        return HandleQuickAccessTabNavigation(reverse) || base.ProcessDialogKey(keyData);
    }

    private bool HandleQuickAccessTabNavigation(bool reverse)
    {
        Control? active = ActiveControl;
        if (_destinationSelectionMode)
        {
            if (ReferenceEquals(active, _queryTextBox))
            {
                if (reverse) FocusActiveListView();
                else _categoryFilterComboBox.Focus();
                return true;
            }

            if (ReferenceEquals(active, _categoryFilterComboBox))
            {
                if (reverse) _queryTextBox.Focus();
                else FocusActiveListView();
                return true;
            }

            if (active is ListView)
            {
                if (reverse) _categoryFilterComboBox.Focus();
                else _queryTextBox.Focus();
                return true;
            }

            if (ReferenceEquals(active, _okButton))
            {
                if (reverse) FocusActiveListView();
                else _cancelButton.Focus();
                return true;
            }

            if (ReferenceEquals(active, _cancelButton))
            {
                if (reverse) _okButton.Focus();
                else _queryTextBox.Focus();
                return true;
            }

            FocusActiveListView();
            return true;
        }

        if (ReferenceEquals(active, _queryTextBox))
        {
            if (reverse)
            {
                FocusActiveListView();
            }
            else
            {
                _categoryFilterComboBox.Focus();
            }

            return true;
        }

        if (ReferenceEquals(active, _categoryFilterComboBox))
        {
            if (reverse)
            {
                _queryTextBox.Focus();
            }
            else
            {
                _addButton.Focus();
            }

            return true;
        }

        if (ReferenceEquals(active, _addButton))
        {
            if (reverse)
            {
                _categoryFilterComboBox.Focus();
            }
            else
            {
                _editButton.Focus();
            }

            return true;
        }

        if (ReferenceEquals(active, _editButton))
        {
            if (reverse)
            {
                _addButton.Focus();
            }
            else
            {
                _deleteButton.Focus();
            }

            return true;
        }

        if (ReferenceEquals(active, _deleteButton))
        {
            if (reverse)
            {
                _editButton.Focus();
            }
            else
            {
                _moveUpButton.Focus();
            }

            return true;
        }

        if (ReferenceEquals(active, _moveUpButton))
        {
            if (reverse)
            {
                _deleteButton.Focus();
            }
            else
            {
                _moveDownButton.Focus();
            }

            return true;
        }

        if (ReferenceEquals(active, _moveDownButton))
        {
            if (reverse)
            {
                _moveUpButton.Focus();
            }
            else
            {
                _okButton.Focus();
            }

            return true;
        }

        if (ReferenceEquals(active, _okButton))
        {
            if (reverse)
            {
                _moveDownButton.Focus();
            }
            else
            {
                _saveButton.Focus();
            }

            return true;
        }

        if (ReferenceEquals(active, _saveButton))
        {
            if (reverse)
            {
                _okButton.Focus();
            }
            else
            {
                _cancelButton.Focus();
            }

            return true;
        }

        if (ReferenceEquals(active, _cancelButton))
        {
            if (reverse)
            {
                _saveButton.Focus();
            }
            else
            {
                FocusActiveListView();
            }

            return true;
        }

        if (active is ListView)
        {
            if (reverse)
            {
                _cancelButton.Focus();
            }
            else
            {
                _queryTextBox.Focus();
                _queryTextBox.SelectAll();
            }

            return true;
        }

        FocusActiveListView();
        return true;
    }

    private void ListView_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Control && e.KeyCode == Keys.F)
        {
            FocusSearchBox();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }

        if (e.KeyCode == Keys.OemQuestion || e.KeyCode == Keys.Oem2)
        {
            FocusSearchBox();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }

        if (TryHandleDigitSelectionShortcut(e.KeyData))
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }

        if (!ReferenceEquals(sender, _registeredListView))
        {
            return;
        }

        if (e.KeyCode == Keys.Left)
        {
            if (SetSelectedRegisteredCategoryCollapsed(collapse: true))
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
            }

            return;
        }

        if (e.KeyCode == Keys.Right)
        {
            if (SetSelectedRegisteredCategoryCollapsed(collapse: false))
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
            }

            return;
        }

        if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
        {
            if (ToggleRegisteredHeaderIfSelected())
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }
    }

    private void RegisteredListView_MouseClick(object? sender, MouseEventArgs e)
    {
        ListViewHitTestInfo hit = _registeredListView.HitTest(e.Location);
        if (hit.Item?.Tag is not RegisteredCategoryHeaderRow header)
        {
            return;
        }

        hit.Item.Selected = true;
        hit.Item.Focused = true;
        hit.Item.EnsureVisible();
        ToggleRegisteredHeaderIfSelected();
        RestoreRegisteredHeaderFocus(header.CategoryLabel);
    }

    private void EnsureSelection(ListView listView)
    {
        if (listView.Items.Count == 0 || listView.SelectedItems.Count > 0)
        {
            return;
        }

        ListViewItem targetItem = listView.Items
            .Cast<ListViewItem>()
            .FirstOrDefault(item => item.Tag is QuickAccessEntry)
            ?? listView.Items[0];
        targetItem.Selected = true;
        targetItem.Focused = true;
        targetItem.EnsureVisible();
    }

    internal static bool IsTextInputControlActive(Control? activeControl)
    {
        if (activeControl is TextBoxBase)
        {
            return true;
        }

        return activeControl is ComboBox comboBox &&
               comboBox.DropDownStyle != ComboBoxStyle.DropDownList;
    }

    internal static bool TryGetPlainDigitShortcutOrdinal(Keys keyData, out int ordinal)
    {
        bool hasModifier = (keyData & Keys.Control) == Keys.Control ||
                           (keyData & Keys.Shift) == Keys.Shift ||
                           (keyData & Keys.Alt) == Keys.Alt;
        if (hasModifier)
        {
            ordinal = 0;
            return false;
        }

        ordinal = (keyData & Keys.KeyCode) switch
        {
            Keys.D1 or Keys.NumPad1 => 1,
            Keys.D2 or Keys.NumPad2 => 2,
            Keys.D3 or Keys.NumPad3 => 3,
            Keys.D4 or Keys.NumPad4 => 4,
            Keys.D5 or Keys.NumPad5 => 5,
            Keys.D6 or Keys.NumPad6 => 6,
            Keys.D7 or Keys.NumPad7 => 7,
            Keys.D8 or Keys.NumPad8 => 8,
            Keys.D9 or Keys.NumPad9 => 9,
            _ => 0
        };

        return ordinal != 0;
    }

    private bool TryHandleDigitSelectionShortcut(Keys keyData)
    {
        if (!TryGetPlainDigitShortcutOrdinal(keyData, out int ordinal))
        {
            return false;
        }

        NumberedQuickAccessItem? targetItem = GetVisibleNumberedItems()
            .FirstOrDefault(item => item.Ordinal == ordinal);
        if (targetItem == null)
        {
            return false;
        }

        SelectPath(GetActiveListView(), targetItem.Entry.Path);
        ConfirmSelection();
        return true;
    }

    private IReadOnlyList<NumberedQuickAccessItem> GetVisibleNumberedItems()
    {
        return GetVisibleNumberedItemsFor(GetActiveListView());
    }

    private static IReadOnlyList<NumberedQuickAccessItem> GetVisibleNumberedItemsFor(ListView listView)
    {
        int ordinal = 0;
        return listView.Items
            .Cast<ListViewItem>()
            .Select(item => new { item, entry = item.Tag as QuickAccessEntry })
            .Where(x => x.entry != null)
            .Select(x =>
            {
                ordinal++;
                return new NumberedQuickAccessItem(ordinal, x.entry!, x.item);
            })
            .ToList();
    }

    private IEnumerable<QuickAccessEntry> GetVisibleNumberedEntries()
    {
        return GetVisibleNumberedItems().Select(item => item.Entry);
    }

    private static string GetVisibleNumberText(int ordinal)
    {
        return ordinal is >= 1 and <= 9 ? ordinal.ToString() : string.Empty;
    }

    private bool ToggleRegisteredHeaderIfSelected()
    {
        string? category = GetSelectedRegisteredHeaderCategory();
        if (string.IsNullOrWhiteSpace(category))
        {
            return false;
        }

        bool collapse = !_collapsedRegisteredCategories.Contains(category);
        return SetRegisteredCategoryCollapsed(category, collapse);
    }

    private bool SetSelectedRegisteredCategoryCollapsed(bool collapse)
    {
        string? category = GetSelectedRegisteredCategoryLabel();
        if (string.IsNullOrWhiteSpace(category))
        {
            return false;
        }

        return SetRegisteredCategoryCollapsed(category, collapse);
    }

    private bool SetRegisteredCategoryCollapsed(string category, bool collapse)
    {
        bool changed = collapse
            ? _collapsedRegisteredCategories.Add(category)
            : _collapsedRegisteredCategories.Remove(category);
        if (!changed)
        {
            return false;
        }

        RefreshItems(collapse ? "CollapseCategory" : "ExpandCategory");
        SelectRegisteredCategoryHeader(category);
        RestoreRegisteredHeaderFocus(category);
        return true;
    }

    private void RestoreRegisteredHeaderFocus(string category)
    {
        BeginInvoke(new Action(() =>
        {
            SelectRegisteredCategoryHeader(category);
            ActiveControl = _registeredListView;
            _registeredListView.Select();
            _registeredListView.Focus();
        }));
    }

    private string? GetSelectedRegisteredCategoryLabel()
    {
        ListViewItem? item = GetSelectedRegisteredListViewItem();
        if (item == null)
        {
            return null;
        }

        if (item.Tag is RegisteredCategoryHeaderRow header)
        {
            return header.CategoryLabel;
        }

        if (item.Tag is QuickAccessEntry entry)
        {
            return QuickAccessService.GetEntryCategoryLabel(entry);
        }

        return null;
    }

    private string? GetSelectedRegisteredHeaderCategory()
    {
        ListViewItem? item = GetSelectedRegisteredListViewItem();
        return item?.Tag is RegisteredCategoryHeaderRow header ? header.CategoryLabel : null;
    }

    private ListViewItem? GetSelectedRegisteredListViewItem()
    {
        if (_registeredListView.SelectedItems.Count == 0)
        {
            return null;
        }

        return _registeredListView.SelectedItems[0];
    }

    private void SelectRegisteredCategoryHeader(string category)
    {
        foreach (ListViewItem item in _registeredListView.Items)
        {
            if (item.Tag is RegisteredCategoryHeaderRow header &&
                string.Equals(header.CategoryLabel, category, StringComparison.OrdinalIgnoreCase))
            {
                item.Selected = true;
                item.Focused = true;
                item.EnsureVisible();
                break;
            }
        }
    }

    private void UpdateButtonState()
    {
        QuickAccessEntry? entry = GetSelectedEntry();
        string? selectedHeaderCategory = GetSelectedRegisteredHeaderCategory();
        bool headerSelected = !string.IsNullOrWhiteSpace(selectedHeaderCategory);
        _okButton.Enabled = entry != null;
        _saveButton.Enabled = true;
        bool canEdit = !headerSelected &&
                       (entry?.Kind == QuickAccessEntryKind.Bookmark || entry?.Kind == QuickAccessEntryKind.Alias);
        _editButton.Enabled = canEdit;
        _deleteButton.Enabled = canEdit;
        _categoryFilterComboBox.Enabled = _tabControl.SelectedIndex == 0;
        bool canReorderItems = canEdit &&
                               _tabControl.SelectedIndex == 0 &&
                               !HasActiveRegisteredFilter();
        bool canReorderCategory = headerSelected &&
                                  _tabControl.SelectedIndex == 0 &&
                                  !HasActiveRegisteredFilter();
        _moveUpButton.Enabled = canReorderCategory
            ? QuickAccessService.CanMoveRegisteredCategory(_workingStore, selectedHeaderCategory!, moveUp: true)
            : canReorderItems && QuickAccessService.CanMoveManagedEntry(_workingStore, entry!, moveUp: true);
        _moveDownButton.Enabled = canReorderCategory
            ? QuickAccessService.CanMoveRegisteredCategory(_workingStore, selectedHeaderCategory!, moveUp: false)
            : canReorderItems && QuickAccessService.CanMoveManagedEntry(_workingStore, entry!, moveUp: false);
        _okButton.Text = _destinationSelectionMode ? UiText.Get("dialog.quick_access.select_destination") : UiText.Get("dialog.quick_access.move");
        _addButton.Text = _tabControl.SelectedIndex == 0 ? UiText.Get("dialog.quick_access.add_entry") : UiText.Get("dialog.quick_access.register_selected");
        UpdateContextText();
        UpdateSummaryText();
    }

    private void UpdateContextText()
    {
        _hintLabel.Text = GetBottomHintText();
        _tabDescriptionLabel.Text = _tabControl.SelectedIndex switch
        {
            1 => UiText.Get("dialog.quick_access.recent_tab_help"),
            2 => UiText.Get("dialog.quick_access.history_tab_help"),
            _ => UiText.Get("dialog.quick_access.registered_tab_help")
        };
    }

    private void UpdateSummaryText()
    {
        ListView listView = GetActiveListView();
        int visibleCount = listView.Items.Count;
        string tabName = _tabControl.SelectedIndex switch
        {
            1 => UiText.Get("dialog.quick_access.tab.recent"),
            2 => UiText.Get("dialog.quick_access.tab.history"),
            _ => UiText.Get("dialog.quick_access.tab.registered")
        };
        string stateGuide = _tabControl.SelectedIndex == 2
            ? UiText.Get("dialog.quick_access.history_state_guide")
            : UiText.Get("dialog.quick_access.registered_state_guide");
        string categoryGuide = _tabControl.SelectedIndex == 0
            ? UiText.Format("dialog.quick_access.category_filter_suffix", GetCategoryFilterDisplayLabel(GetSelectedCategoryFilter()))
            : string.Empty;
        string baseSummary = UiText.Format("dialog.quick_access.summary", visibleCount, tabName, categoryGuide, stateGuide);
        _summaryLabel.Text = baseSummary;
    }

    private string GetBottomHintText()
    {
        if (_destinationSelectionMode)
        {
            return UiText.Get("dialog.quick_access.destination_shortcuts");
        }

        return _tabControl.SelectedIndex switch
        {
            1 => UiText.Get("dialog.quick_access.recent_shortcuts"),
            2 => UiText.Get("dialog.quick_access.history_shortcuts"),
            _ => GetRegisteredBottomHintText()
        };
    }

    private string GetRegisteredBottomHintText()
    {
        string shortcuts = UiText.Format("dialog.quick_access.registered_shortcuts", string.Empty);
        if (string.IsNullOrWhiteSpace(GetSelectedRegisteredHeaderCategory()))
        {
            return shortcuts;
        }

        string categoryShortcuts = UiText.Get("dialog.quick_access.category_header_shortcuts").Trim(' ', '/');
        return $"{categoryShortcuts} / {shortcuts}";
    }

    private void UpdateTabText(int registeredCount, int recentCount, int historyCount)
    {
        _tabControl.TabPages[0].Text = UiText.Format("dialog.quick_access.tab.registered_count", registeredCount);
        _tabControl.TabPages[1].Text = UiText.Format("dialog.quick_access.tab.recent_count", recentCount);
        _tabControl.TabPages[2].Text = UiText.Format("dialog.quick_access.tab.history_count", historyCount);
    }

    private QuickAccessEntry? GetSelectedEntry()
    {
        ListView listView = GetActiveListView();
        if (listView.SelectedItems.Count == 0)
        {
            return null;
        }

        return listView.SelectedItems[0].Tag as QuickAccessEntry;
    }

    private void AddEntry(object? sender, EventArgs e)
    {
        QuickAccessEntry? seedEntry = GetSelectedEntry();
        string initialPath = _currentPath;
        string initialDisplayName = QuickAccessService.CreateDisplayName(_currentPath);
        string? initialCategoryName = null;
        if (_tabControl.SelectedIndex != 0 && seedEntry != null && !string.IsNullOrWhiteSpace(seedEntry.Path))
        {
            initialPath = seedEntry.Path;
            initialDisplayName = QuickAccessService.CreateDisplayName(seedEntry.Path);
            initialCategoryName = seedEntry.CategoryName;
        }

        QuickAccessLocationDialogResult? dialogResult = QuickAccessLocationDialog.ShowEditor(
            this,
            UiText.Get("dialog.quick_access.add_title"),
            _currentPath,
            initialPath,
            initialDisplayName,
            initialCategoryName,
            QuickAccessService.GetKnownCategoryNames(_workingStore),
            initialUseForTabTitle: false);
        if (dialogResult == null)
        {
            return;
        }

        BrowserQuickAccessDraftMutationResult? mutation = _executeDraftCommand(
            CommandIds.BrowserQuickAccessEntryAdd,
            new CommandExecutionContext
            {
                Scope = CommandScope.Browser,
                Source = "QuickAccessDialog.AddEntry",
                BrowserQuickAccessDraft = new BrowserQuickAccessDraftCommandContext(
                    _workingStore.Clone(),
                    _currentPath,
                    DisplayName: dialogResult.DisplayName,
                    Path: dialogResult.Path,
                    CategoryName: dialogResult.CategoryName,
                    UseAlias: dialogResult.UseForTabTitle)
            });
        if (mutation is { Succeeded: true })
        {
            _workingStore = mutation.UpdatedStore;
            RefreshItems("AddEntry");
            _tabControl.SelectedIndex = 0;
            SelectPath(_registeredListView, mutation.NormalizedPath ?? dialogResult.Path);
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(mutation?.Message))
            {
                MessageBox.Show(this, mutation.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
    }

    private void EditSelected(object? sender, EventArgs e)
    {
        QuickAccessEntry? entry = GetSelectedEntry();
        if (entry == null)
        {
            return;
        }

        if (entry.Kind != QuickAccessEntryKind.Bookmark && entry.Kind != QuickAccessEntryKind.Alias)
        {
            MessageBox.Show(this, UiText.Get("dialog.quick_access.registered_only_editable"), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        QuickAccessLocationDialogResult? dialogResult = QuickAccessLocationDialog.ShowEditor(
            this,
            UiText.Get("dialog.quick_access.edit_title"),
            _currentPath,
            entry.Path,
            entry.DisplayName,
            entry.CategoryName,
            QuickAccessService.GetKnownCategoryNames(_workingStore),
            initialUseForTabTitle: entry.Kind == QuickAccessEntryKind.Alias);
        if (dialogResult == null)
        {
            return;
        }

        BrowserQuickAccessDraftMutationResult? mutation = _executeDraftCommand(
            CommandIds.BrowserQuickAccessEntryUpdate,
            new CommandExecutionContext
            {
                Scope = CommandScope.Browser,
                Source = "QuickAccessDialog.EditEntry",
                BrowserQuickAccessDraft = new BrowserQuickAccessDraftCommandContext(
                    _workingStore.Clone(),
                    _currentPath,
                    Entry: entry.Clone(),
                    DisplayName: dialogResult.DisplayName,
                    Path: dialogResult.Path,
                    CategoryName: dialogResult.CategoryName,
                    UseAlias: dialogResult.UseForTabTitle)
            });
        if (mutation is { Succeeded: true })
        {
            _workingStore = mutation.UpdatedStore;
            RefreshItems("EditSelected");
            _tabControl.SelectedIndex = 0;
            SelectPath(_registeredListView, mutation.NormalizedPath ?? dialogResult.Path);
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(mutation?.Message))
            {
                MessageBox.Show(this, mutation.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
    }

    private void DeleteSelected(object? sender, EventArgs e)
    {
        QuickAccessEntry? entry = GetSelectedEntry();
        if (entry == null)
        {
            return;
        }

        if (entry.Kind != QuickAccessEntryKind.Bookmark && entry.Kind != QuickAccessEntryKind.Alias)
        {
            MessageBox.Show(this, UiText.Get("dialog.quick_access.runtime_entries_not_deletable"), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        BrowserQuickAccessDraftMutationResult? mutation = _executeDraftCommand(
            CommandIds.BrowserQuickAccessEntryDelete,
            new CommandExecutionContext
            {
                Scope = CommandScope.Browser,
                Source = "QuickAccessDialog.DeleteEntry",
                BrowserQuickAccessDraft = new BrowserQuickAccessDraftCommandContext(
                    _workingStore.Clone(),
                    Entry: entry.Clone())
            });
        if (mutation is { Succeeded: true })
        {
            _workingStore = mutation.UpdatedStore;
            RefreshItems("DeleteSelected");
            _tabControl.SelectedIndex = 0;
            EnsureSelection(_registeredListView);
            UpdateButtonState();
        }
    }

    private void MoveSelectedUp(object? sender, EventArgs e)
    {
        MoveSelectedEntry(moveUp: true);
    }

    private void MoveSelectedDown(object? sender, EventArgs e)
    {
        MoveSelectedEntry(moveUp: false);
    }

    private void MoveSelectedEntry(bool moveUp)
    {
        if (HasActiveRegisteredFilter())
        {
            return;
        }

        string? selectedHeaderCategory = GetSelectedRegisteredHeaderCategory();
        BrowserQuickAccessDraftOrderTarget? orderTarget;
        if (!string.IsNullOrWhiteSpace(selectedHeaderCategory))
        {
            orderTarget = new BrowserQuickAccessCategoryOrderTarget(selectedHeaderCategory);
        }
        else
        {
            QuickAccessEntry? entry = GetSelectedEntry();
            if (entry == null)
            {
                return;
            }
            orderTarget = new BrowserQuickAccessEntryOrderTarget(entry.Clone());
        }

        BrowserQuickAccessDraftMutationResult? mutation = _executeDraftCommand(
            CommandIds.BrowserQuickAccessReorder,
            new CommandExecutionContext
            {
                Scope = CommandScope.Browser,
                Source = "QuickAccessDialog.Reorder",
                BrowserQuickAccessDraft = new BrowserQuickAccessDraftCommandContext(
                    _workingStore.Clone(),
                    MoveUp: moveUp,
                    OrderTarget: orderTarget)
            });
        if (mutation is not { Succeeded: true })
        {
            return;
        }

        _workingStore = mutation.UpdatedStore;
        if (orderTarget is BrowserQuickAccessCategoryOrderTarget categoryTarget)
        {
            RefreshItems(moveUp ? "MoveCategoryUp" : "MoveCategoryDown");
            _tabControl.SelectedIndex = 0;
            RestoreRegisteredHeaderFocus(categoryTarget.CategoryName);
            return;
        }

        QuickAccessEntry movedEntry = ((BrowserQuickAccessEntryOrderTarget)orderTarget).Entry;
        RefreshItems(moveUp ? "MoveUp" : "MoveDown");
        _tabControl.SelectedIndex = 0;
        SelectPath(_registeredListView, movedEntry.Path);
    }

    private void SelectPath(ListView listView, string path)
    {
        bool matched = false;
        foreach (ListViewItem item in listView.Items)
        {
            if (item.Tag is QuickAccessEntry entry && QuickAccessService.PathsEqual(entry.Path, path))
            {
                item.Selected = true;
                item.Focused = true;
                item.EnsureVisible();
                matched = true;
                break;
            }
        }

        if (!matched)
        {
            EnsureSelection(listView);
        }

        UpdateButtonState();
    }

    private void ConfirmSelection()
    {
        QuickAccessEntry? entry = GetSelectedEntry();
        if (entry == null)
        {
            return;
        }

        CloseAction = _destinationSelectionMode
            ? QuickAccessDialogCloseAction.SelectDestination
            : QuickAccessDialogCloseAction.Navigate;
        SelectedEntry = entry.Clone();
        SelectedPath = entry.Path;
        DialogResult = DialogResult.OK;
        Close();
    }

    private void ConfirmSaveOnly()
    {
        if (_destinationSelectionMode)
        {
            return;
        }

        CloseAction = QuickAccessDialogCloseAction.SaveOnly;
        SelectedEntry = null;
        SelectedPath = null;
        DialogResult = DialogResult.OK;
        Close();
    }

    private void CancelDialog()
    {
        CloseAction = QuickAccessDialogCloseAction.Cancel;
        SelectedEntry = null;
        SelectedPath = null;
        DialogResult = DialogResult.Cancel;
        Close();
    }

    public static QuickAccessDialogResult Show(
        IWin32Window owner,
        QuickAccessStore store,
        string currentPath,
        IReadOnlyList<QuickAccessEntry> historyEntries,
        Func<string, CommandExecutionContext, BrowserQuickAccessDraftMutationResult?> executeDraftCommand,
        QuickAccessOpenDiagnostics? diagnostics = null)
    {
        using var dialog = new QuickAccessDialog(store, currentPath, historyEntries, executeDraftCommand, diagnostics);
        if (dialog.ShowDialog(owner) == DialogResult.OK)
        {
            diagnostics?.LogDialogClose(dialog.CloseAction.ToString(), dialog.SelectedEntry?.Path);
            return new QuickAccessDialogResult(dialog.CloseAction, dialog.SelectedEntry, dialog.UpdatedStore);
        }

        diagnostics?.LogDialogClose(QuickAccessDialogCloseAction.Cancel.ToString(), null);
        return new QuickAccessDialogResult(QuickAccessDialogCloseAction.Cancel, null, null);
    }

    public static string? SelectDestination(
        IWin32Window owner,
        QuickAccessStore store,
        string currentPath)
    {
        using var dialog = new QuickAccessDialog(
            store,
            currentPath,
            Array.Empty<QuickAccessEntry>(),
            static (_, _) => null,
            destinationSelectionMode: true);
        if (dialog.ShowDialog(owner) != DialogResult.OK
            || dialog.CloseAction != QuickAccessDialogCloseAction.SelectDestination)
        {
            return null;
        }

        return dialog.SelectedPath;
    }

    private string GetActiveTabName()
    {
        return _tabControl.SelectedIndex switch
        {
            1 => "Recent",
            2 => "History",
            _ => "Registered"
        };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _registeredHeaderFont.Dispose();
        }

        base.Dispose(disposing);
    }

    private sealed record NumberedQuickAccessItem(int Ordinal, QuickAccessEntry Entry, ListViewItem Item);
}

public enum QuickAccessDialogCloseAction
{
    Cancel,
    SaveOnly,
    Navigate,
    SelectDestination
}

public sealed record QuickAccessDialogResult(
    QuickAccessDialogCloseAction Action,
    QuickAccessEntry? SelectedEntry,
    QuickAccessStore? UpdatedStore);

file sealed record RegisteredCategoryHeaderRow(string CategoryLabel);
