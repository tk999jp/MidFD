using MidFD.Models;
using MidFD.Services;

namespace MidFD.Dialogs;

public sealed class MarkSlotImportResultDialog : Form
{
    private readonly ListView _paths;
    private readonly Label _summary;
    private readonly Button _okButton;
    private int _registeredPathCount;

    public MarkSlotImportResultDialog(MarkSlotClipboardActionResult result)
    {
        Text = UiText.Get("dialog.mark_slot_import_result.title");
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.Sizable;
        ClientSize = new Size(760, 480);
        MinimumSize = new Size(620, 360);
        AutoScaleMode = AutoScaleMode.Font;
        KeyPreview = true;

        _summary = new Label
        {
            Dock = DockStyle.Top,
            Height = 82,
            Padding = new Padding(10, 8, 10, 4),
            AutoEllipsis = true,
            Text = BuildSummary(result)
        };
        _paths = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            HideSelection = false,
            MultiSelect = false,
            ShowItemToolTips = true,
            BackColor = MidFDColors.ListNormalBack,
            ForeColor = MidFDColors.ListNormalFore
        };
        _paths.Columns.Add(UiText.Get("dialog.mark_slot_import_result.column.type"), 62);
        _paths.Columns.Add(UiText.Get("dialog.mark_slot_import_result.column.relative_path"), 300);
        _paths.Columns.Add(UiText.Get("dialog.mark_slot_import_result.column.location"), 300);
        _paths.Columns.Add(UiText.Get("dialog.mark_slot_import_result.column.status_reason"), 220);
        AddPaths(result);
        AddDiagnostics(result);

        var footer = new Panel { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(0, 6, 10, 6) };
        _okButton = new Button
        {
            Text = UiText.Get("dialog.mark_slot_import_result.ok"),
            DialogResult = DialogResult.OK,
            AutoSize = true,
            Dock = DockStyle.Right
        };
        footer.Controls.Add(_okButton);
        Controls.Add(_paths);
        Controls.Add(_summary);
        Controls.Add(footer);
        AcceptButton = _okButton;
        CancelButton = _okButton;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode is Keys.Enter or Keys.Escape)
            {
                DialogResult = DialogResult.OK;
                Close();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        };
        Resize += (_, _) => ResizeColumns();
        ResizeColumns();
    }

    private void AddPaths(MarkSlotClipboardActionResult result)
    {
        if (result.Success)
        {
            foreach (string fullPath in result.Paths)
            {
                string relativePath = GetRelativePath(result.RepositoryRoot, fullPath);
                var row = new ListViewItem(GetPathType(fullPath));
                row.SubItems.Add(relativePath);
                row.SubItems.Add(fullPath);
                row.SubItems.Add(UiText.Get("dialog.mark_slot_import_result.exists"));
                row.Tag = fullPath;
                row.ToolTipText = fullPath;
                _paths.Items.Add(row);
            }
        }

        _registeredPathCount = result.Success ? result.Paths.Count : 0;
        foreach (string unresolvedPath in result.UnresolvedPaths ?? Array.Empty<string>())
        {
            var row = new ListViewItem("-");
            row.SubItems.Add(unresolvedPath);
            row.SubItems.Add(unresolvedPath);
            row.SubItems.Add(UiText.Get("dialog.mark_slot_import_result.unresolved"));
            row.ForeColor = MidFDColors.ListArchiveFore;
            row.Tag = unresolvedPath;
            row.ToolTipText = unresolvedPath;
            _paths.Items.Add(row);
        }
    }

    private void AddDiagnostics(MarkSlotClipboardActionResult result)
    {
        if (result.Success && !result.CountMismatch)
        {
            return;
        }

        IReadOnlyList<MarkSlotClipboardEntryDiagnostic> diagnostics = result.EntryDiagnostics
            ?? Array.Empty<MarkSlotClipboardEntryDiagnostic>();
        foreach (MarkSlotClipboardEntryDiagnostic diagnostic in diagnostics)
        {
            string location = diagnostic.CandidatePath ?? string.Empty;
            string source = diagnostic.LineNumber is int lineNumber
                ? UiText.Format("dialog.mark_slot_import_result.source_line", lineNumber, diagnostic.RawEntry)
                : diagnostic.RawEntry;
            string message = GetDiagnosticMessage(diagnostic.Kind);
            var row = new ListViewItem(GetDiagnosticKindText(diagnostic.Kind));
            row.SubItems.Add(source);
            row.SubItems.Add(location);
            row.SubItems.Add(message);
            row.ForeColor = MidFDColors.ListArchiveFore;
            row.Tag = diagnostic;
            row.ToolTipText = UiText.Format("dialog.mark_slot_import_result.diagnostic_tooltip", source, location, message);
            _paths.Items.Add(row);
        }

        if (result.CountMismatch && !diagnostics.Any(static diagnostic =>
                diagnostic.Kind == MarkSlotClipboardEntryDiagnosticKind.CountMismatch))
        {
            var row = new ListViewItem(UiText.Get("dialog.mark_slot_import_result.diagnostic.count_mismatch"));
            row.SubItems.Add(UiText.Format("dialog.mark_slot_import_result.count_mismatch_summary", result.DeclaredCount, result.ListedEntryCount));
            row.SubItems.Add(string.Empty);
            row.SubItems.Add(UiText.Get("dialog.mark_slot_import_result.check_change_file_list"));
            row.ForeColor = MidFDColors.ListArchiveFore;
            _paths.Items.Add(row);
        }
    }

    private static string BuildSummary(MarkSlotClipboardActionResult result)
    {
        string countSummary = BuildCountSummary(result);
        string ignored = result.IgnoredEarlierResultCount > 0
            ? UiText.Format("dialog.mark_slot_import_result.ignored_earlier_results", result.IgnoredEarlierResultCount)
            : string.Empty;
        int unresolvedCount = result.UnresolvedPaths?.Count ?? 0;
        int reportedCount = result.RegisteredCount
            + result.MissingFileCount
            + result.DirectoryPathCount
            + result.DuplicatePathCount;
        string outcome = result.Success
            ? UiText.Format("dialog.mark_slot_import_result.applied", result.RegisteredCount, reportedCount)
            : UiText.Format("dialog.mark_slot_import_result.not_applied", result.Message);
        string countMismatch = result.CountMismatch
            ? UiText.Format("dialog.mark_slot_import_result.count_mismatch", result.DeclaredCount, result.ListedEntryCount)
            : string.Empty;
        return UiText.Format("dialog.mark_slot_import_result.summary", countSummary, outcome, result.RecoveredEntryCount, unresolvedCount, result.MissingFileCount, result.DirectoryPathCount, result.DuplicatePathCount, countMismatch, ignored);
    }

    private static string BuildCountSummary(MarkSlotClipboardActionResult result)
        => result.DeclaredCount.HasValue
            ? UiText.Format("dialog.mark_slot_import_result.count_summary", result.DeclaredCount.Value, result.ListedEntryCount, result.RegisteredCount)
            : string.Empty;

    private static string GetRelativePath(string? repositoryRoot, string fullPath)
    {
        if (string.IsNullOrWhiteSpace(repositoryRoot)) return Path.GetFileName(fullPath) + $" ({fullPath})";
        try
        {
            string root = Path.GetFullPath(repositoryRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string candidate = Path.GetFullPath(fullPath);
            if (candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return Path.GetRelativePath(root, candidate);
        }
        catch (Exception)
        {
            // Full path remains available in the 場所 column.
        }
        return Path.GetFileName(fullPath) + $" ({fullPath})";
    }

    private static string GetPathType(string fullPath) => UiText.Get(Directory.Exists(fullPath)
        ? "dialog.mark_slot.type.directory"
        : "dialog.mark_slot.type.file");

    private static string GetDiagnosticKindText(MarkSlotClipboardEntryDiagnosticKind kind) => UiText.Get(kind switch
    {
        MarkSlotClipboardEntryDiagnosticKind.RecoveredDescription => "dialog.mark_slot_import_result.diagnostic.recovered_description",
        MarkSlotClipboardEntryDiagnosticKind.MissingFile => "dialog.mark_slot_import_result.diagnostic.missing_file",
        MarkSlotClipboardEntryDiagnosticKind.Directory => "dialog.mark_slot_import_result.diagnostic.directory",
        MarkSlotClipboardEntryDiagnosticKind.Duplicate => "dialog.mark_slot_import_result.diagnostic.duplicate",
        MarkSlotClipboardEntryDiagnosticKind.SyntaxInvalid => "dialog.mark_slot_import_result.diagnostic.syntax_invalid",
        MarkSlotClipboardEntryDiagnosticKind.OutsideRepository => "dialog.mark_slot_import_result.diagnostic.outside_repository",
        MarkSlotClipboardEntryDiagnosticKind.Ambiguous => "dialog.mark_slot_import_result.diagnostic.ambiguous",
        MarkSlotClipboardEntryDiagnosticKind.ResultNotFound => "dialog.mark_slot_import_result.diagnostic.result_not_found",
        MarkSlotClipboardEntryDiagnosticKind.ResultFenceUnclosed => "dialog.mark_slot_import_result.diagnostic.result_fence_unclosed",
        MarkSlotClipboardEntryDiagnosticKind.ChangeSectionNotFound => "dialog.mark_slot_import_result.diagnostic.change_section_not_found",
        MarkSlotClipboardEntryDiagnosticKind.MalformedChangeSection => "dialog.mark_slot_import_result.diagnostic.malformed_change_section",
        MarkSlotClipboardEntryDiagnosticKind.NoFilesListed => "dialog.mark_slot_import_result.diagnostic.no_files_listed",
        MarkSlotClipboardEntryDiagnosticKind.RepositoryRootUnavailable => "dialog.mark_slot_import_result.diagnostic.repository_root_unavailable",
        MarkSlotClipboardEntryDiagnosticKind.CountMismatch => "dialog.mark_slot_import_result.diagnostic.count_mismatch",
        _ => "dialog.mark_slot_import_result.diagnostic.review"
    });

    private static string GetDiagnosticMessage(MarkSlotClipboardEntryDiagnosticKind kind) => UiText.Get(kind switch
    {
        MarkSlotClipboardEntryDiagnosticKind.RecoveredDescription => "dialog.mark_slot_import_result.message.recovered_description",
        MarkSlotClipboardEntryDiagnosticKind.MissingFile => "dialog.mark_slot_import_result.message.missing_file",
        MarkSlotClipboardEntryDiagnosticKind.Directory => "dialog.mark_slot_import_result.message.directory",
        MarkSlotClipboardEntryDiagnosticKind.Duplicate => "dialog.mark_slot_import_result.message.duplicate",
        MarkSlotClipboardEntryDiagnosticKind.SyntaxInvalid => "dialog.mark_slot_import_result.message.syntax_invalid",
        MarkSlotClipboardEntryDiagnosticKind.OutsideRepository => "dialog.mark_slot_import_result.message.outside_repository",
        MarkSlotClipboardEntryDiagnosticKind.Ambiguous => "dialog.mark_slot_import_result.message.ambiguous",
        MarkSlotClipboardEntryDiagnosticKind.CountMismatch => "dialog.mark_slot_import_result.message.count_mismatch",
        _ => "dialog.mark_slot_import_result.message.review"
    });

    private void ResizeColumns()
    {
        if (_paths.Columns.Count != 4) return;
        int width = Math.Max(280, _paths.ClientSize.Width - 4);
        _paths.Columns[0].Width = 86;
        _paths.Columns[1].Width = Math.Max(150, (int)(width * 0.34));
        _paths.Columns[2].Width = Math.Max(130, (int)(width * 0.24));
        _paths.Columns[3].Width = Math.Max(180, width - _paths.Columns[0].Width - _paths.Columns[1].Width - _paths.Columns[2].Width);
    }

    internal int RegisteredPathCountForTest => _registeredPathCount;
    internal IReadOnlyList<string> RelativePathsForTest => _paths.Items.Cast<ListViewItem>().Select(item => item.SubItems[1].Text).ToList();
    internal IReadOnlyList<string> FullPathsForTest => _paths.Items.Cast<ListViewItem>().Select(item => item.Tag as string ?? string.Empty).ToList();
    internal IReadOnlyList<string> DiagnosticRowsForTest => _paths.Items.Cast<ListViewItem>()
        .Where(item => item.Tag is MarkSlotClipboardEntryDiagnostic)
        .Select(item => string.Join(" | ", item.SubItems.Cast<ListViewItem.ListViewSubItem>().Select(subItem => subItem.Text)))
        .ToList();
    internal string SummaryTextForTest => _summary.Text;
    internal string ApplyButtonTextForTest => _okButton.Text;
    internal void ApplyForTest() => _okButton.PerformClick();
    internal void HandleKeyForTest(Keys key) => OnKeyDown(new KeyEventArgs(key));
}
