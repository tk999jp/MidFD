using System.Drawing;
using System.Windows.Forms;
using MidFD.Commands;
using MidFD.Helpers;
using MidFD.Models;
using MidFD.Runtime;
using MidFD.Services;

namespace MidFD;

public partial class MainForm
{
    /// <summary>
    /// 最上段ヘッダ (titleHeaderPanel) 専用：文字描画
    /// Phase 36Z: 枠線は contentFramePanel が描くため、ここでは文字の上書きのみ。
    /// </summary>
    private void titleHeaderPanel_Paint(object sender, PaintEventArgs e)
    {
        // Title header is now compact/hidden in Browser mode.
        // No text drawing here.
    }
    /// <summary>
    /// コンテンツ・フレーム (contentFramePanel) 専用：アプリケーション全体の 1px 枠線描画 (オーナー)
    /// </summary>
    private void contentFramePanel_Paint(object sender, PaintEventArgs e)
    {
        var panel = sender as Panel;
        if (panel == null) return;
        int right = Math.Max(0, panel.ClientSize.Width - 1);
        int bottom = Math.Max(0, panel.ClientSize.Height - 1);
        int top = Math.Clamp(headerPanel.Top, 0, bottom);
        if (FileListColorResolver.NormalizeCoreTheme(_settingsCoordinator.Value.Appearance?.ColorTheme) == "Light")
        {
            // Light テーマ: 左右線はスキップ、下辺は構造境界として BorderLine で描画
            using (var pen = new Pen(MidFDColors.BorderLine, 1))
            {
                // 下辺 (一覧領域の外枠として描画)
                e.Graphics.DrawLine(pen, 0, bottom, right, bottom);
            }
        }
        else
        {
            // 既存どおり: BorderLine で左辺/右辺/下辺を描く
            using (var pen = new Pen(MidFDColors.BorderLine, 1))
            {
                // 左辺
                e.Graphics.DrawLine(pen, 0, top, 0, bottom);
                // 右辺
                e.Graphics.DrawLine(pen, right, top, right, bottom);
                // 下辺 (一覧領域の外枠として描画)
                e.Graphics.DrawLine(pen, 0, bottom, right, bottom);
            }
        }
    }
    // ─── Phase 2g-fix3a: Row 1 時計更新ロジック ──────────────────────────
    private void StartHeaderClockTimer()
    {
        _headerClockTimer?.Stop();
        _headerClockTimer?.Dispose();
        _headerClockTimer = new System.Windows.Forms.Timer();
        _headerClockTimer.Interval = 1000; // 1秒周期
        _headerClockTimer.Tick += (s, e) => UpdateTitleHeaderClock();
        _headerClockTimer.Start();
    }
    private void UpdateTitleHeaderClock()
    {
        // 秒単位の時計文字列を更新
        lblClock.Text = FormatHeaderClockText(DateTime.Now);
        // Px1 diag note: UpdateTitleHeaderClock は LayoutHeaderZones のみ呼び、
        //   ResolveAdaptiveHeaderStatusFont は呼ばない (font は ApplyFontSettings 後そのまま)。
        LayoutHeaderZones();
        LogHeaderRightDiag("UpdateTitleHeaderClock");
        // 再描画を要求
        lblClock.Invalidate();
        contentFramePanel.Invalidate();
        // 必要ならデバッグログ (最終的に削除可能)
        // Debug.WriteLine($"[Clock] {lblClock.Text}");
    }

    internal static string FormatHeaderClockText(DateTime value)
        => value.ToString("yyyy-MM-dd(ddd) HH:mm:ss", System.Globalization.CultureInfo.CurrentCulture);

    #region Browser Header Interaction Polish
    private void InitializeHeaderInteractionPolish()
    {
        if (_headerInteractionInitialized) return;
        _headerInteractionInitialized = true;
        _headerToolTip = new ToolTip
        {
            ShowAlways = true,
            InitialDelay = 400,
            ReshowDelay = 100,
            AutoPopDelay = 8000
        };
        InitializeHeaderContextMenus();
        InitializeHeaderSortContextMenu();
        WireHeaderCopyInteractions();
    }
    private void InitializeHeaderSortContextMenu()
    {
        _headerSortContextMenu = new ContextMenuStrip();
        AddHeaderSortKeyItem(UiText.Get("browser.header.sort.name") + "(&N)", SortKind.Name);
        AddHeaderSortKeyItem(UiText.Get("browser.header.sort.extension") + "(&E)", SortKind.Ext);
        AddHeaderSortKeyItem(UiText.Get("browser.header.sort.size") + "(&S)", SortKind.Size);
        AddHeaderSortKeyItem(UiText.Get("browser.header.sort.date") + "(&T)", SortKind.Date);
        _headerSortContextMenu.Items.Add(new ToolStripSeparator());
        _headerSortAscendingItem = new ToolStripMenuItem(UiText.Get("browser.header.sort.ascending") + "(&A)");
        _headerSortAscendingItem.Click += (_, _) => ApplyHeaderSortDirection(ascending: true);
        _headerSortContextMenu.Items.Add(_headerSortAscendingItem);
        _headerSortDescendingItem = new ToolStripMenuItem(UiText.Get("browser.header.sort.descending") + "(&D)");
        _headerSortDescendingItem.Click += (_, _) => ApplyHeaderSortDirection(ascending: false);
        _headerSortContextMenu.Items.Add(_headerSortDescendingItem);
        _headerSortContextMenu.Opening += (_, e) =>
        {
            if (!lblSort.Visible || string.IsNullOrWhiteSpace(lblSort.Text))
            {
                e.Cancel = true;
                return;
            }
            foreach (var pair in _headerSortKeyItems)
            {
                pair.Value.Checked = pair.Key == _browserApplicationCoordinator.CurrentSort;
            }
            if (_headerSortAscendingItem != null)
            {
                _headerSortAscendingItem.Checked = _browserApplicationCoordinator.SortAscending;
            }
            if (_headerSortDescendingItem != null)
            {
                _headerSortDescendingItem.Checked = !_browserApplicationCoordinator.SortAscending;
            }
        };
        lblSort.MouseClick += HeaderSort_MouseClick;
    }
    private void AddHeaderSortKeyItem(string text, SortKind sortKind)
    {
        if (_headerSortContextMenu == null)
        {
            return;
        }
        var item = new ToolStripMenuItem(text)
        {
            Tag = sortKind
        };
        item.Click += HeaderSortKeyItem_Click;
        _headerSortKeyItems[sortKind] = item;
        _headerSortContextMenu.Items.Add(item);
    }
    private void HeaderSort_MouseClick(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || !lblSort.Visible || string.IsNullOrWhiteSpace(lblSort.Text) || _headerSortContextMenu == null)
        {
            return;
        }
        _headerSortContextMenu.Show(lblSort, new Point(0, lblSort.Height));
    }
    private void HeaderSortKeyItem_Click(object? sender, EventArgs e)
    {
        if (GuardClipboardBusy() || sender is not ToolStripMenuItem item || item.Tag is not SortKind sortKind)
        {
            return;
        }
        bool ascending = sortKind == _browserApplicationCoordinator.CurrentSort ? !_browserApplicationCoordinator.SortAscending : _browserApplicationCoordinator.SortAscending;
        ExecuteCommandFromUi(CommandIds.BrowserSort, new CommandExecutionContext
        {
            Scope = CommandScope.Browser,
            Source = "Header.Sort.Selection",
            SortKind = sortKind,
            SortAscending = ascending
        });
    }
    private void ApplyHeaderSortDirection(bool ascending)
    {
        if (!GuardClipboardBusy())
        {
            ExecuteCommandFromUi(CommandIds.BrowserSort, new CommandExecutionContext
            {
                Scope = CommandScope.Browser,
                Source = "Header.Sort.Direction",
                SortKind = _browserApplicationCoordinator.CurrentSort,
                SortAscending = ascending
            });
        }
    }
    private static bool IsHeaderSortText(string text)
    {
        return text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Any(static part => part.StartsWith("S:", StringComparison.Ordinal));
    }
    private void InitializeHeaderContextMenus()
    {
        // Path 行用メニュー
        _headerPathContextMenu = new ContextMenuStrip();
        _headerPathContextMenu.Opening += (_, e) => e.Cancel = TryConsumeHeaderContextMenuSuppress();
        var copyPathItem = new ToolStripMenuItem(UiText.Get("browser.header.menu.copyPath"));
        copyPathItem.Click += (_, _) => ExecuteCommandFromUi(CommandIds.BrowserCopyCurrentPath, CommandScope.Browser, "HeaderContextMenu.CopyCurrentPath");
        _headerPathContextMenu.Items.Add(copyPathItem);
        // Item 行用メニュー
        _headerItemContextMenu = new ContextMenuStrip();
        _headerItemContextMenu.Opening += (_, e) => e.Cancel = TryConsumeHeaderContextMenuSuppress();
        var copyFullPathItem = new ToolStripMenuItem(UiText.Get("browser.header.menu.copyFullPath"));
        copyFullPathItem.Click += (_, _) => CopySelectedItemFullPathFromHeader();
        var copyFileNameItem = new ToolStripMenuItem(UiText.Get("browser.header.menu.copyFileName"));
        copyFileNameItem.Click += (_, _) => CopySelectedItemNameFromHeader();
        _headerItemContextMenu.Items.Add(copyFullPathItem);
        _headerItemContextMenu.Items.Add(copyFileNameItem);
        _headerItemContextMenu.Opening += (s, e) =>
        {
            bool hasItem = !string.IsNullOrWhiteSpace(GetSelectedItemFullPathForHeaderCopy());
            copyFullPathItem.Enabled = hasItem;
            copyFileNameItem.Enabled = hasItem;
            e.Cancel = false;
        };
    }
    private void WireHeaderCopyInteractions()
    {
        // Cursor
        lblPath.Cursor = Cursors.Hand;
        lblName.Cursor = Cursors.Hand;
        // MouseClick
        lblPath.MouseClick += HeaderPath_MouseClick;
        infoRow2Panel.MouseClick += HeaderPath_MouseClick;
        lblName.MouseClick += HeaderItem_MouseClick;
        infoRow4Panel.MouseClick += HeaderItem_MouseClick;
        // ContextMenuStrip
        lblPath.ContextMenuStrip = _headerPathContextMenu;
        infoRow2Panel.ContextMenuStrip = _headerPathContextMenu;
        lblName.ContextMenuStrip = _headerItemContextMenu;
        infoRow4Panel.ContextMenuStrip = _headerItemContextMenu;
    }
    private void HeaderPath_MouseClick(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && !_suppressBrowserPathEntryPanelClick)
        {
            _ = ExecuteCommandFromUi(CommandIds.BrowserPathEntryOpen, CommandScope.Browser, "Header.PathEntry.Mouse");
        }
    }
    private void HeaderItem_MouseClick(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            CopySelectedItemFullPathFromHeader();
        }
    }
    private void CopySelectedItemFullPathFromHeader()
    {
        string? fullPath = GetSelectedItemFullPathForHeaderCopy();
        if (string.IsNullOrWhiteSpace(fullPath))
        {
            CopyTextToClipboardWithStatus(
                null,
                UiText.Get("browser.header.copy.fullPathCompleted"),
                "フルパスをコピーしました。");
            return;
        }
        _ = ExecuteCommandFromUi(CommandIds.BrowserCopyFullPath, new CommandExecutionContext
        {
            Scope = CommandScope.Browser,
            Source = "Header.Item.CopyFullPath",
            SelectionSnapshot = new SelectionResult(new[] { fullPath }, hasMarkedSelection: false)
        });
    }
    private bool CopySelectedOrMarkedFullPathsToClipboard(SelectionResult? selectionSnapshot = null)
    {
        SelectionResult selection = selectionSnapshot is { Count: > 0 } ? selectionSnapshot : ResolveSelection();
        if (!selection.FullPaths.Any())
        {
            ShowLocalizedStatusMessage(
                UiText.Get("browser.header.copy.noPaths"),
                "コピーできるパスがありません。");
            return false;
        }

        return CopyTextToClipboardWithStatus(
            string.Join(Environment.NewLine, selection.FullPaths),
            UiText.Format("browser.header.copy.pathsCompleted", selection.FullPaths.Count),
            $"{selection.FullPaths.Count} 件のパスをクリップボードにコピーしました。");
    }
    private void CopySelectedItemNameFromHeader()
    {
        string? fileName = GetSelectedItemNameForHeaderCopy();
        _ = ExecuteCommandFromUi(CommandIds.BrowserCopyItemName, new CommandExecutionContext
        {
            Scope = CommandScope.Browser,
            Source = "Header.Item.CopyName",
            HeaderCopy = new HeaderCopyCommandContext(GetSelectedItemFullPathForHeaderCopy(), fileName)
        });
    }
    private bool CopyTextToClipboardWithStatus(
        string? text,
        string successMessage,
        string? sourceSuccessMessage = null,
        bool allowWhitespace = false)
    {
        if (allowWhitespace ? string.IsNullOrEmpty(text) : string.IsNullOrWhiteSpace(text))
        {
            ShowLocalizedStatusMessage(
                UiText.Get("browser.header.copy.noContent"),
                "コピーできる内容がありません。");
            return false;
        }
        try
        {
            bool copied;
            if (_integrationSeam?.ClipboardTextWriter is { } clipboardTextWriter)
            {
                copied = clipboardTextWriter(text);
            }
            else
            {
                Clipboard.SetText(text, TextDataFormat.UnicodeText);
                copied = true;
            }
            if (!copied)
            {
                ShowLocalizedStatusMessage(
                    UiText.Get("browser.header.copy.clipboardFailed"),
                    "クリップボードへコピーできませんでした。");
                return false;
            }
            ShowLocalizedStatusMessage(successMessage, sourceSuccessMessage ?? successMessage);
            return true;
        }
        catch (Exception ex)
        {
            ShowLocalizedStatusMessage(
                UiText.Get("browser.header.copy.clipboardFailed"),
                "クリップボードへコピーできませんでした。");
            LogService.Info($"[HeaderCopy] Clipboard copy failed: {ex}");
            return false;
        }
    }
    private string? GetCurrentDirectoryForHeaderCopy()
    {
        string path = _browserApplicationCoordinator.CurrentPath;
        return string.IsNullOrWhiteSpace(path) ? null : path;
    }
    private string? GetSelectedItemFullPathForHeaderCopy()
    {
        string currentPath = _browserApplicationCoordinator.CurrentPath;
        var item = GetCurrentBrowserItem();
        if (item == null) return null;
        string name = item.Text;
        if (string.IsNullOrWhiteSpace(name)) return null;
        if (name == "..")
        {
            try
            {
                return Directory.GetParent(currentPath)?.FullName;
            }
            catch { return null; }
        }
        // item.Tag にフルパスが入っている場合はそれを使う
        if (item.Tag is string tagPath && !string.IsNullOrWhiteSpace(tagPath))
        {
            return tagPath;
        }
        try
        {
            return Path.Combine(currentPath, name);
        }
        catch { return null; }
    }
    private string? GetSelectedItemNameForHeaderCopy()
    {
        var item = GetCurrentBrowserItem();
        if (item == null) return null;
        string name = item.Text;
        if (string.IsNullOrWhiteSpace(name)) return null;
        return name;
    }
    private void UpdateHeaderInteractionTooltips()
    {
        if (_headerToolTip == null) return;
        string? path = GetCurrentDirectoryForHeaderCopy();
        string? fullPath = GetSelectedItemFullPathForHeaderCopy();
        string pathShortcut = ResolveBrowserCommandShortcutHint(CommandIds.BrowserPathEntryOpen);
        _headerToolTip.SetToolTip(lblPath, string.IsNullOrWhiteSpace(path) ? null : UiText.Format("browser.header.tooltip.pathEntry", pathShortcut, path));
        _headerToolTip.SetToolTip(infoRow2Panel, string.IsNullOrWhiteSpace(path) ? null : UiText.Format("browser.header.tooltip.pathEntry", pathShortcut, path));
        _headerToolTip.SetToolTip(lblName, string.IsNullOrWhiteSpace(fullPath) ? null : UiText.Format("browser.header.tooltip.copyFullPath", fullPath));
        _headerToolTip.SetToolTip(infoRow4Panel, string.IsNullOrWhiteSpace(fullPath) ? null : UiText.Format("browser.header.tooltip.copyFullPath", fullPath));
        // アイテムがない場合のカーソル調整
        lblName.Cursor = string.IsNullOrWhiteSpace(fullPath) ? Cursors.Default : Cursors.Hand;
    }
    #endregion
    private Font? _incrementalSearchIndicatorFont;
    private string? _incrementalSearchIndicatorText;

    private Font ResolveIncrementalSearchIndicatorFont()
    {
        Font listFont = fileListView?.Font ?? SystemFonts.DefaultFont;
        float targetSize = Math.Max(1f, listFont.Size - 1f);
        if (_incrementalSearchIndicatorFont != null &&
            string.Equals(_incrementalSearchIndicatorFont.FontFamily.Name, listFont.FontFamily.Name, StringComparison.Ordinal) &&
            Math.Abs(_incrementalSearchIndicatorFont.Size - targetSize) < 0.01f &&
            _incrementalSearchIndicatorFont.Style == listFont.Style)
        {
            return _incrementalSearchIndicatorFont;
        }

        _incrementalSearchIndicatorFont?.Dispose();
        _incrementalSearchIndicatorFont = new Font(listFont.FontFamily, targetSize, listFont.Style);
        return _incrementalSearchIndicatorFont;
    }

    private void DisposeIncrementalSearchIndicatorFont()
    {
        _incrementalSearchIndicatorFont?.Dispose();
        _incrementalSearchIndicatorFont = null;
    }

    private int GetTargetHeaderSeparatorHeight()
    {
        if (_viewerApplicationCoordinator.Mode == ViewerApplicationMode.Viewer)
        {
            return 1;
        }

        int paddingY = Math.Max(1, LogicalToDeviceUnits(1));
        return BrowserIncrementalSearchBorderPresentation.MeasureBorderHeight(
            ResolveIncrementalSearchIndicatorFont(),
            paddingY);
    }

    private void SyncHeaderSeparatorHeightForCurrentMode(Font? resolvedHeaderFont = null)
    {
        int sepHeight = GetTargetHeaderSeparatorHeight();
        Font headerFont = resolvedHeaderFont ?? lblPath?.Font ?? _headerPaintFont ?? SystemFonts.DefaultFont;
        var headerMetrics = HeaderLayoutHelper.CalculateMetrics(headerFont, 4, sepHeight);
        if (sepAfterRow4.Height != sepHeight)
        {
            sepAfterRow4.Height = sepHeight;
        }
        if (topPanel.Height != headerMetrics.TopPanelHeight)
        {
            topPanel.Height = headerMetrics.TopPanelHeight;
        }
        sepAfterRow4.Invalidate();
    }

    private void SetIncrementalSearchIndicatorText(string? text)
    {
        if (string.Equals(_incrementalSearchIndicatorText, text, StringComparison.Ordinal))
        {
            return;
        }

        _incrementalSearchIndicatorText = text;
        sepAfterRow4.Invalidate();
    }

    private void sepAfterRow4_Paint(object? sender, PaintEventArgs e)
    {
        int width = sepAfterRow4.ClientSize.Width;
        int height = sepAfterRow4.ClientSize.Height;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        if (height <= 1 || _viewerApplicationCoordinator.Mode == ViewerApplicationMode.Viewer)
        {
            e.Graphics.Clear(MidFDColors.BorderLine);
            return;
        }

        int lineY = Math.Max(0, (height - 1) / 2);
        using (var topBrush = new SolidBrush(topPanel.BackColor))
        {
            e.Graphics.FillRectangle(topBrush, 0, 0, width, lineY);
        }

        using (var bottomBrush = new SolidBrush(browserPanel.BackColor))
        {
            e.Graphics.FillRectangle(bottomBrush, 0, lineY, width, Math.Max(0, height - lineY));
        }

        using (var borderPen = new Pen(MidFDColors.BorderLine, 1))
        {
            e.Graphics.DrawLine(borderPen, 0, lineY, Math.Max(0, width - 1), lineY);
        }

        if (string.IsNullOrEmpty(_incrementalSearchIndicatorText))
        {
            return;
        }

        Font indicatorFont = ResolveIncrementalSearchIndicatorFont();
        int padX = Math.Max(4, LogicalToDeviceUnits(4));
        int rightMargin = Math.Max(4, LogicalToDeviceUnits(4));
        int measuredWidth = TextRenderer.MeasureText(
            e.Graphics,
            _incrementalSearchIndicatorText,
            indicatorFont,
            new Size(int.MaxValue, int.MaxValue),
            TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
        var layout = BrowserIncrementalSearchBorderPresentation.CalculateBadgeLayout(
            width,
            height,
            measuredWidth,
            padX,
            rightMargin);
        if (layout.BoxRect.Width <= 0 || layout.BoxRect.Height <= 0)
        {
            return;
        }

        string effectivePresetKey = FileListColorResolver.ResolveEffectiveColorPresetKey(_settingsCoordinator.Value);
        Color accentColor = BrowserIncrementalSearchBorderPresentation.ResolveIndicatorBackColor(
            effectivePresetKey,
            UiThemeResolver.Resolve(_settingsCoordinator.Value.Appearance).AccentColor);
        Color foreColor = BrowserIncrementalSearchBorderPresentation.ResolveContrastForegroundColor(accentColor);
        using (var accentBrush = new SolidBrush(accentColor))
        {
            e.Graphics.FillRectangle(accentBrush, layout.BoxRect);
        }

        if (layout.TextRect.Width > 0)
        {
            TextRenderer.DrawText(
                e.Graphics,
                _incrementalSearchIndicatorText,
                indicatorFont,
                layout.TextRect,
                foreColor,
                TextFormatFlags.NoPrefix |
                TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.Left);
        }
    }
}

internal readonly record struct BrowserIncrementalSearchBadgeLayout(
    int LineY,
    Rectangle BoxRect,
    Rectangle TextRect);

internal static class BrowserIncrementalSearchBorderPresentation
{
    private const string MeasurementSample = "AgjQy|漢/";

    public static string FormatIndicatorText(BrowserIncrementalSearchExecution execution)
    {
        if (execution.Mode == BrowserIncrementalSearchMode.AtSign)
        {
            if (string.IsNullOrEmpty(execution.Buffer))
            {
                return UiText.Get("browser.incrementalSearch.atSign.waiting");
            }

            if (!execution.Matched)
            {
                return UiText.Format("browser.incrementalSearch.atSign.noMatch", execution.Buffer);
            }

            if (execution.IsCycle)
            {
                return UiText.Format("browser.incrementalSearch.atSign.cycled", execution.Buffer);
            }

            return UiText.Format("browser.incrementalSearch.atSign.query", execution.Buffer);
        }

        return UiText.Format("browser.incrementalSearch.shift.query", execution.Buffer);
    }

    public static int MeasureBorderHeight(Font indicatorFont, int paddingY)
    {
        int clampedPaddingY = Math.Max(1, paddingY);
        int textHeight = TextRenderer.MeasureText(
            MeasurementSample,
            indicatorFont,
            new Size(int.MaxValue, int.MaxValue),
            TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Height;
        return textHeight + (clampedPaddingY * 2);
    }

    public static BrowserIncrementalSearchBadgeLayout CalculateBadgeLayout(
        int clientWidth,
        int clientHeight,
        int measuredTextWidth,
        int paddingX,
        int rightMargin)
    {
        int clampedPaddingX = Math.Max(0, paddingX);
        int clampedRightMargin = Math.Max(0, rightMargin);
        int lineY = Math.Max(0, (clientHeight - 1) / 2);
        int maxBoxWidth = Math.Max(0, clientWidth - (clampedRightMargin * 2));
        int desiredBoxWidth = Math.Max(0, measuredTextWidth) + (clampedPaddingX * 2);
        int boxWidth = Math.Min(desiredBoxWidth, maxBoxWidth);
        int boxX = Math.Max(clampedRightMargin, clientWidth - clampedRightMargin - boxWidth);
        var boxRect = new Rectangle(boxX, 0, boxWidth, Math.Max(0, clientHeight));
        var textRect = new Rectangle(
            boxX + clampedPaddingX,
            0,
            Math.Max(0, boxWidth - (clampedPaddingX * 2)),
            Math.Max(0, clientHeight));
        return new BrowserIncrementalSearchBadgeLayout(lineY, boxRect, textRect);
    }

    public static Color ResolveIndicatorBackColor(string? effectivePresetKey, Color fallbackAccentColor)
    {
        if (string.Equals(effectivePresetKey, "MidFdStandard", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(effectivePresetKey, "WinFdCompatible", StringComparison.OrdinalIgnoreCase))
        {
            return Color.Yellow;
        }

        return fallbackAccentColor;
    }

    public static Color ResolveContrastForegroundColor(Color background)
    {
        double luminance = ComputeRelativeLuminance(background);
        double whiteContrast = (1.0 + 0.05) / (luminance + 0.05);
        double blackContrast = (luminance + 0.05) / 0.05;
        return whiteContrast >= blackContrast ? Color.White : Color.Black;
    }

    private static double ComputeRelativeLuminance(Color color)
    {
        static double Linearize(byte channel)
        {
            double srgb = channel / 255.0;
            return srgb <= 0.03928
                ? srgb / 12.92
                : Math.Pow((srgb + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Linearize(color.R)) +
               (0.7152 * Linearize(color.G)) +
               (0.0722 * Linearize(color.B));
    }
}

internal readonly record struct BrowserFilterFrameGeometry(
    int OuterLeft,
    int OuterTop,
    int OuterRight,
    int OuterBottom,
    int InnerLeft,
    int InnerTop,
    int InnerRight,
    int InnerBottom);

internal static class BrowserFramePresentation
{
    public static bool IsFilterFrameEmphasized(string? filterPattern) =>
        !string.IsNullOrEmpty(filterPattern) &&
        !string.Equals(filterPattern, "None", StringComparison.Ordinal);

    public static bool IsFilterFrameEmphasized(string? filterPattern, TabFilterLockState? filterLock) =>
        TabFilterLockService.IsActive(filterPattern, filterLock);

    public static BrowserFilterFrameGeometry CalculateGeometry(Size clientSize)
    {
        int right = Math.Max(0, clientSize.Width - 1);
        int bottom = Math.Max(0, clientSize.Height - 1);
        int horizontalInset = Math.Min(2, right / 2);
        int verticalInset = Math.Min(2, bottom / 2);

        return new BrowserFilterFrameGeometry(
            0,
            0,
            right,
            bottom,
            horizontalInset,
            verticalInset,
            right - horizontalInset,
            bottom - verticalInset);
    }
}
