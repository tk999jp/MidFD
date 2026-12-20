using MidFD.Models;
using MidFD.Services;

namespace MidFD.Dialogs;

public sealed class QuickAccessLocationDialog : Form
{
    private readonly TextBox _displayNameTextBox;
    private readonly ComboBox _categoryComboBox;
    private readonly TextBox _pathTextBox;
    private readonly CheckBox _useForTabTitleCheckBox;
    private readonly Label _summaryLabel;
    private readonly string _currentPath;
    private bool _displayNameTouched;

    public string DisplayNameValue => _displayNameTextBox.Text.Trim();
    public string? CategoryNameValue => QuickAccessService.NormalizeCategoryName(_categoryComboBox.Text);
    public string PathValue => _pathTextBox.Text.Trim();
    public bool UseForTabTitle => _useForTabTitleCheckBox.Checked;

    public QuickAccessLocationDialog(
        string title,
        string currentPath,
        string initialPath,
        string initialDisplayName,
        string? initialCategoryName,
        IReadOnlyList<string>? categoryOptions,
        bool initialUseForTabTitle)
    {
        const int horizontalMargin = 16;
        const int verticalMargin = 16;
        const int controlSpacing = 8;
        const int rowGap = 12;
        const int buttonHeight = 30;

        _currentPath = currentPath;

        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        AutoScaleMode = AutoScaleMode.Font;
        KeyPreview = true;

        int contentWidth = 720;
        int dialogWidth = contentWidth + (horizontalMargin * 2);
        int buttonHorizontalPadding = 18;
        int currentPathButtonWidth = Math.Max(96, TextRenderer.MeasureText(UiText.Get("dialog.quick_access_location.use_current_path"), Font).Width + buttonHorizontalPadding);
        int browseButtonWidth = Math.Max(128, TextRenderer.MeasureText(UiText.Get("dialog.quick_access_location.browse_folder"), Font).Width + buttonHorizontalPadding);
        int okButtonWidth = Math.Max(88, TextRenderer.MeasureText(UiText.Get("dialog.quick_access_location.save"), Font).Width + buttonHorizontalPadding);
        int cancelButtonWidth = Math.Max(96, TextRenderer.MeasureText(UiText.Get("dialog.quick_access_location.cancel"), Font).Width + buttonHorizontalPadding);
        int pathTextWidth = contentWidth - currentPathButtonWidth - browseButtonWidth - (controlSpacing * 2);
        int bottomButtonsWidth = okButtonWidth + cancelButtonWidth + controlSpacing;

        var displayNameLabel = new Label
        {
            Left = horizontalMargin,
            Top = verticalMargin,
            Width = contentWidth,
            Text = UiText.Get("dialog.quick_access_location.display_name")
        };
        _displayNameTextBox = new TextBox
        {
            Left = horizontalMargin,
            Top = displayNameLabel.Bottom + 4,
            Width = contentWidth,
            Text = initialDisplayName
        };

        var categoryLabel = new Label
        {
            Left = horizontalMargin,
            Top = _displayNameTextBox.Bottom + rowGap,
            Width = contentWidth,
            Text = UiText.Get("dialog.quick_access_location.category")
        };
        _categoryComboBox = new ComboBox
        {
            Left = horizontalMargin,
            Top = categoryLabel.Bottom + 4,
            Width = contentWidth,
            DropDownStyle = ComboBoxStyle.DropDown,
            AutoCompleteMode = AutoCompleteMode.SuggestAppend,
            AutoCompleteSource = AutoCompleteSource.ListItems,
            Text = string.IsNullOrWhiteSpace(initialCategoryName) ? string.Empty : initialCategoryName.Trim()
        };

        var pathLabel = new Label
        {
            Left = horizontalMargin,
            Top = _categoryComboBox.Bottom + rowGap,
            Width = contentWidth,
            Text = UiText.Get("dialog.quick_access_location.destination_folder")
        };
        _pathTextBox = new TextBox
        {
            Left = horizontalMargin,
            Top = pathLabel.Bottom + 4,
            Width = pathTextWidth,
            Text = initialPath
        };
        var currentPathButton = new Button
        {
            Left = _pathTextBox.Right + 8,
            Top = _pathTextBox.Top - 1,
            Width = currentPathButtonWidth,
            Height = 27,
            Text = UiText.Get("dialog.quick_access_location.use_current_path")
        };
        var browseButton = new Button
        {
            Left = currentPathButton.Right + 8,
            Top = currentPathButton.Top,
            Width = browseButtonWidth,
            Height = 27,
            Text = UiText.Get("dialog.quick_access_location.browse_folder")
        };

        _useForTabTitleCheckBox = new CheckBox
        {
            Left = horizontalMargin,
            Top = _pathTextBox.Bottom + rowGap + 4,
            Width = contentWidth,
            Text = UiText.Get("dialog.quick_access_location.use_display_name_for_tab"),
            Checked = initialUseForTabTitle
        };

        _summaryLabel = new Label
        {
            Left = horizontalMargin,
            Top = _useForTabTitleCheckBox.Bottom + 12,
            Width = contentWidth,
            Height = 48,
            ForeColor = SystemColors.GrayText
        };

        var okButton = new Button
        {
            Text = UiText.Get("dialog.quick_access_location.save"),
            Left = dialogWidth - horizontalMargin - bottomButtonsWidth,
            Width = okButtonWidth,
            Top = _summaryLabel.Bottom + 12,
            Height = buttonHeight,
            DialogResult = DialogResult.OK
        };
        var cancelButton = new Button
        {
            Text = UiText.Get("dialog.quick_access_location.cancel"),
            Left = okButton.Right + controlSpacing,
            Width = cancelButtonWidth,
            Top = okButton.Top,
            Height = buttonHeight,
            DialogResult = DialogResult.Cancel
        };

        Controls.Add(displayNameLabel);
        Controls.Add(_displayNameTextBox);
        Controls.Add(categoryLabel);
        Controls.Add(_categoryComboBox);
        Controls.Add(pathLabel);
        Controls.Add(_pathTextBox);
        Controls.Add(currentPathButton);
        Controls.Add(browseButton);
        Controls.Add(_useForTabTitleCheckBox);
        Controls.Add(_summaryLabel);
        Controls.Add(okButton);
        Controls.Add(cancelButton);

        AcceptButton = okButton;
        CancelButton = cancelButton;
        ClientSize = new Size(dialogWidth, okButton.Bottom + verticalMargin);

        _displayNameTextBox.TextChanged += (_, _) =>
        {
            _displayNameTouched = true;
            UpdateSummaryText();
        };
        _categoryComboBox.TextChanged += (_, _) => UpdateSummaryText();
        _pathTextBox.TextChanged += (_, _) =>
        {
            ApplySuggestedDisplayName();
            UpdateSummaryText();
        };
        _useForTabTitleCheckBox.CheckedChanged += (_, _) => UpdateSummaryText();
        currentPathButton.Click += (_, _) =>
        {
            _pathTextBox.Text = _currentPath;
        };
        browseButton.Click += (_, _) => BrowsePath();

        Shown += (_, _) =>
        {
            _displayNameTouched = false;
            _categoryComboBox.SelectAll();
            _displayNameTextBox.SelectAll();
        };

        UpdateSummaryText();
        PopulateCategorySuggestions(initialCategoryName, categoryOptions);
        var completionController = Helpers.DirectoryPathCompletionController.Attach(_pathTextBox);
        Disposed += (_, _) => completionController.Dispose();
    }

    private void PopulateCategorySuggestions(string? initialCategoryName, IReadOnlyList<string>? categoryOptions)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (categoryOptions != null)
        {
            foreach (string category in categoryOptions)
            {
                string? normalized = QuickAccessService.NormalizeCategoryName(category);
                if (string.IsNullOrWhiteSpace(normalized) || !seen.Add(normalized))
                {
                    continue;
                }

                _categoryComboBox.Items.Add(normalized);
            }
        }

        string? initialCategory = QuickAccessService.NormalizeCategoryName(initialCategoryName);
        if (!string.IsNullOrWhiteSpace(initialCategory) && seen.Add(initialCategory))
        {
            _categoryComboBox.Items.Add(initialCategory);
        }

        if (!string.IsNullOrWhiteSpace(initialCategory))
        {
            _categoryComboBox.Text = initialCategory;
        }
    }

    private void BrowsePath()
    {
        string seed = string.IsNullOrWhiteSpace(_currentPath) ? _pathTextBox.Text : _currentPath;
        string? selected = TreeDialog.Show(seed);
        if (!string.IsNullOrWhiteSpace(selected))
        {
            _pathTextBox.Text = selected;
        }
    }

    private void ApplySuggestedDisplayName()
    {
        if (_displayNameTouched && !string.IsNullOrWhiteSpace(_displayNameTextBox.Text))
        {
            return;
        }

        string normalized = QuickAccessService.NormalizePath(_pathTextBox.Text, _currentPath) ?? _pathTextBox.Text;
        _displayNameTextBox.Text = QuickAccessService.CreateDisplayName(normalized);
        _displayNameTouched = false;
        _displayNameTextBox.SelectionStart = _displayNameTextBox.Text.Length;
    }

    private void UpdateSummaryText()
    {
        string pathSummary = string.IsNullOrWhiteSpace(_pathTextBox.Text)
            ? UiText.Get("dialog.quick_access_location.path_empty")
            : _pathTextBox.Text.Trim();
        string displayNameSummary = _displayNameTextBox.Text.Trim().Length == 0
            ? UiText.Get("dialog.quick_access_location.display_name_empty")
            : _displayNameTextBox.Text.Trim();
        string categorySummary = string.IsNullOrWhiteSpace(CategoryNameValue) ? UiText.Get("dialog.quick_access.uncategorized") : CategoryNameValue;
        string tabTitleText = UiText.Get(_useForTabTitleCheckBox.Checked ? "dialog.quick_access_location.yes" : "dialog.quick_access_location.no");
        _summaryLabel.Text = UiText.Format("dialog.quick_access_location.summary", displayNameSummary, categorySummary, tabTitleText, pathSummary);
    }

    public static QuickAccessLocationDialogResult? ShowEditor(
        IWin32Window owner,
        string title,
        string currentPath,
        string initialPath,
        string initialDisplayName,
        string? initialCategoryName,
        IReadOnlyList<string>? categoryOptions,
        bool initialUseForTabTitle)
    {
        using var dialog = new QuickAccessLocationDialog(title, currentPath, initialPath, initialDisplayName, initialCategoryName, categoryOptions, initialUseForTabTitle);
        if (dialog.ShowDialog(owner) != DialogResult.OK)
        {
            return null;
        }

        return new QuickAccessLocationDialogResult(
            dialog.DisplayNameValue,
            dialog.CategoryNameValue,
            dialog.PathValue,
            dialog.UseForTabTitle);
    }
}

public sealed record QuickAccessLocationDialogResult(
    string DisplayName,
    string? CategoryName,
    string Path,
    bool UseForTabTitle);
