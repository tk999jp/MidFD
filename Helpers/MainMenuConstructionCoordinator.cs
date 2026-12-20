using MidFD.Commands;
using MidFD.Configuration;
using MidFD.Models;

namespace MidFD.Helpers;

internal sealed class MainMenuConstructionCoordinator
{
    internal delegate ToolStripMenuItem MenuItemFactory(
        string text,
        EventHandler onClick,
        bool browserOnly = false,
        bool requiresIdle = false,
        bool requiresSelection = false,
        bool requiresFile = false,
        bool requiresEditorTarget = false,
        bool requiresExactlyTwoSelection = false,
        bool requiresTwoFiles = false,
        string? shortcutHint = null,
        string? commandId = null);

    internal sealed class BuildContext
    {
        public required MenuItemFactory CreateMenuItem { get; init; }
        public required Func<string, string> GetBrowserCommandShortcutHint { get; init; }
        public required Func<BrowserFileDisplayMode, string> GetBrowserFileDisplayModeShortcutHint { get; init; }
        public required Func<bool> IsWorkspaceSnapshotEnabled { get; init; }

        public required Action ExecuteBrowserOpen { get; init; }
        public required Action ExecuteBrowserDefaultOpenMarked { get; init; }
        public required Action ExecuteAttribute { get; init; }
        public required Action ExecuteCopy { get; init; }
        public required Action ExecuteMove { get; init; }
        public required Action ExecuteRename { get; init; }
        public required Action ExecuteDelete { get; init; }
        public required Action EmptyMidFdManagedTrash { get; init; }
        public required Action ExecuteCreateDirectory { get; init; }
        public required Action ExecuteCreateFile { get; init; }
        public required Action CloseMainForm { get; init; }
        public required Action ExecuteSort { get; init; }
        public required Action ExecuteFilter { get; init; }
        public required Action ExecuteSearch { get; init; }
        public required Action ClearFilter { get; init; }
        public required Action SetFileDisplayModeNameOnly { get; init; }
        public required Action SetFileDisplayModeNameSize { get; init; }
        public required Action SetFileDisplayModeNameSizeDate { get; init; }
        public required Action SetFileDisplayModeNameExtensionAligned { get; init; }
        public required Action UpdateFileDisplayModeMenuChecks { get; init; }
        public required Action ReloadCurrentDirectory { get; init; }
        public required Action ExecutePreviewLaunch { get; init; }
        public required Action ExecuteLogdisk { get; init; }
        public required Action OpenFileListColorSettings { get; init; }
        public required Action NavigateParent { get; init; }
        public required Action ExecuteDriveRoot { get; init; }
        public required Action OpenExplorer { get; init; }
        public required Action ExecuteTop { get; init; }
        public required Action ExecuteBottom { get; init; }
        public required Action ExecuteTreeDialog { get; init; }
        public required Action ExecuteQuickAccess { get; init; }
        public required Action NavigateBack { get; init; }
        public required Action NavigateForward { get; init; }
        public required Action NavigateTabHistoryBack { get; init; }
        public required Action NavigateTabHistoryForward { get; init; }
        public required Action OpenTabHistoryDialog { get; init; }
        public required Action CreateNewBrowserTab { get; init; }
        public required Action ToggleActiveBrowserTabLock { get; init; }
        public required Action ToggleActiveBrowserTabReadOnly { get; init; }
        public required Action SelectNextBrowserTab { get; init; }
        public required Action SelectPreviousBrowserTab { get; init; }
        public required Action CloseCurrentBrowserTab { get; init; }
        public required Action ExecutePack { get; init; }
        public required Action ExecuteUnpack { get; init; }
        public required Action ExecuteOpenWithEditor { get; init; }
        public required Action ExecuteOpenWithDiff { get; init; }
        public required Action OpenPowerShell { get; init; }
        public required Action CopyFullPath { get; init; }
        public required Action OpenMarkSlotDialog { get; init; }
        public required Action OpenWorkspaceSnapshotDialog { get; init; }
        public required Action ShowSystemInformation { get; init; }
        public required Action OpenSettings { get; init; }
        public required string LanguageMenuText { get; init; }
        public required string AutomaticLanguageMenuText { get; init; }
        public required string EnglishLanguageMenuText { get; init; }
        public required string JapaneseLanguageMenuText { get; init; }
        public required Func<string?> GetRequestedUiLanguage { get; init; }
        public required Action<string> SelectUiLanguage { get; init; }
        public Action? OpenTransferQueue { get; init; }
        public Action? OpenTransferHistory { get; init; }
        public required Action OpenManagedTrashDialog { get; init; }
        public required Action ShowMenuKeyHint { get; init; }
        public required Action ShowCommandList { get; init; }
        public required Action ShowVersionInfo { get; init; }
    }

    internal sealed class BuildResult
    {
        public required ToolStripMenuItem FileMenu { get; init; }
        public required ToolStripMenuItem ViewMenu { get; init; }
        public required ToolStripMenuItem MoveMenu { get; init; }
        public required ToolStripMenuItem ToolsMenu { get; init; }
        public required ToolStripMenuItem HelpMenu { get; init; }
        public required ToolStripMenuItem FileDisplayModeSubMenu { get; init; }
        public required ToolStripMenuItem FileDisplayModeNameOnlyMenuItem { get; init; }
        public required ToolStripMenuItem FileDisplayModeNameSizeMenuItem { get; init; }
        public required ToolStripMenuItem FileDisplayModeNameSizeDateMenuItem { get; init; }
        public required ToolStripMenuItem FileDisplayModeNameExtensionAlignedMenuItem { get; init; }
        public required ToolStripMenuItem ReloadCurrentDirectoryMenuItem { get; init; }
        public required ToolStripMenuItem ToggleBrowserTabLockMenuItem { get; init; }
        public required ToolStripMenuItem ToggleBrowserTabReadOnlyMenuItem { get; init; }
    }

    public BuildResult Build(BuildContext context)
    {
        ToolStripMenuItem fileMenu = new("ファイル(&F)");
        fileMenu.DropDownItems.Add(context.CreateMenuItem("開く(&O)", (s, e) => context.ExecuteBrowserOpen(), browserOnly: true, requiresIdle: true, requiresSelection: true, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserExecute), commandId: CommandIds.BrowserExecute));
        fileMenu.DropDownItems.Add(context.CreateMenuItem("マークしたファイルを既定アプリで開く(&B)", (s, e) => context.ExecuteBrowserDefaultOpenMarked(), browserOnly: true, requiresIdle: true, requiresSelection: true, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: null, commandId: CommandIds.BrowserDefaultOpenMarked));
        fileMenu.DropDownItems.Add(context.CreateMenuItem("属性変更(&A)", (s, e) => context.ExecuteAttribute(), browserOnly: true, requiresIdle: true, requiresSelection: true, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserChangeAttributes)));
        fileMenu.DropDownItems.Add(context.CreateMenuItem("コピー(&C)", (s, e) => context.ExecuteCopy(), browserOnly: true, requiresIdle: false, requiresSelection: true, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.FileCopy), commandId: CommandIds.FileCopy));
        fileMenu.DropDownItems.Add(context.CreateMenuItem("移動(&M)", (s, e) => context.ExecuteMove(), browserOnly: true, requiresIdle: false, requiresSelection: true, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.FileMove), commandId: CommandIds.FileMove));
        fileMenu.DropDownItems.Add(context.CreateMenuItem("コピー・移動管理(&Q)...", (s, e) => context.OpenTransferQueue?.Invoke(), browserOnly: false, requiresIdle: false, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.AppOpenTransferQueue), commandId: CommandIds.AppOpenTransferQueue));
        fileMenu.DropDownItems.Add(context.CreateMenuItem("コピー・移動履歴", (s, e) => context.OpenTransferHistory?.Invoke(), browserOnly: false, requiresIdle: false, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: null, commandId: CommandIds.AppOpenTransferQueue));
        fileMenu.DropDownItems.Add(context.CreateMenuItem("名前変更(&R)", (s, e) => context.ExecuteRename(), browserOnly: true, requiresIdle: true, requiresSelection: true, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.FileRename)));
        fileMenu.DropDownItems.Add(context.CreateMenuItem("削除(&D)", (s, e) => context.ExecuteDelete(), browserOnly: true, requiresIdle: true, requiresSelection: true, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.FileDelete)));
        fileMenu.DropDownItems.Add(context.CreateMenuItem("MidFD管理ゴミ箱を空にする(&T)", (s, e) => context.EmptyMidFdManagedTrash(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: null));
        fileMenu.DropDownItems.Add(context.CreateMenuItem("MidFD管理ゴミ箱を確認(&G)...", (s, e) => context.OpenManagedTrashDialog(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: null));
        fileMenu.DropDownItems.Add(new ToolStripSeparator());
        fileMenu.DropDownItems.Add(context.CreateMenuItem("新規フォルダ(&K)", (s, e) => context.ExecuteCreateDirectory(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserCreateDirectory)));
        fileMenu.DropDownItems.Add(context.CreateMenuItem("新規ファイル(&N)", (s, e) => context.ExecuteCreateFile(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserCreateFile)));
        fileMenu.DropDownItems.Add(new ToolStripSeparator());
        fileMenu.DropDownItems.Add(context.CreateMenuItem("終了(&X)", (s, e) => context.CloseMainForm(), browserOnly: false, requiresIdle: false, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: null, commandId: CommandIds.AppExit));

        ToolStripMenuItem viewMenu = new("表示(&V)");
        viewMenu.DropDownItems.Add(context.CreateMenuItem("ソート(&S)", (s, e) => context.ExecuteSort(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserSort)));
        viewMenu.DropDownItems.Add(context.CreateMenuItem("フィルタ...(&F)", (s, e) => context.ExecuteFilter(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserFilter), commandId: CommandIds.BrowserFilter));
        viewMenu.DropDownItems.Add(context.CreateMenuItem("検索...(&S)", (s, e) => context.ExecuteSearch(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserSearch), commandId: CommandIds.BrowserSearch));
        ToolStripMenuItem clearFilterMenuItem = context.CreateMenuItem("現在のフィルタを解除", (s, e) => context.ClearFilter(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: "Esc", commandId: CommandIds.BrowserFilterClear);
        viewMenu.DropDownItems.Add(clearFilterMenuItem);
        ToolStripMenuItem fileDisplayModeSubMenu = new MidFD.Controls.TightCascadeToolStripMenuItem("一覧表示");
        ToolStripMenuItem fileDisplayModeNameOnlyMenuItem = context.CreateMenuItem("ファイル名のみ", (s, e) => context.SetFileDisplayModeNameOnly(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserFileDisplayModeShortcutHint(BrowserFileDisplayMode.NameOnly));
        ToolStripMenuItem fileDisplayModeNameSizeMenuItem = context.CreateMenuItem("サイズ", (s, e) => context.SetFileDisplayModeNameSize(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserFileDisplayModeShortcutHint(BrowserFileDisplayMode.NameSize));
        ToolStripMenuItem fileDisplayModeNameSizeDateMenuItem = context.CreateMenuItem("サイズ・更新日時", (s, e) => context.SetFileDisplayModeNameSizeDate(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserFileDisplayModeShortcutHint(BrowserFileDisplayMode.NameSizeDate));
        ToolStripMenuItem fileDisplayModeNameExtensionAlignedMenuItem = context.CreateMenuItem("拡張子整列", (s, e) => context.SetFileDisplayModeNameExtensionAligned(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserFileDisplayModeShortcutHint(BrowserFileDisplayMode.NameExtensionAligned));
        fileDisplayModeSubMenu.DropDownItems.Add(fileDisplayModeNameOnlyMenuItem);
        fileDisplayModeSubMenu.DropDownItems.Add(fileDisplayModeNameSizeMenuItem);
        fileDisplayModeSubMenu.DropDownItems.Add(fileDisplayModeNameSizeDateMenuItem);
        fileDisplayModeSubMenu.DropDownItems.Add(fileDisplayModeNameExtensionAlignedMenuItem);
        viewMenu.DropDownItems.Add(fileDisplayModeSubMenu);
        viewMenu.DropDownOpening += (s, e) => context.UpdateFileDisplayModeMenuChecks();
        fileDisplayModeSubMenu.DropDownOpening += (s, e) => context.UpdateFileDisplayModeMenuChecks();

        ToolStripMenuItem reloadCurrentDirectoryMenuItem = context.CreateMenuItem("現在ディレクトリを再読込(&R)", (s, e) => context.ReloadCurrentDirectory(), browserOnly: true, requiresIdle: false, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserReload));
        viewMenu.DropDownItems.Add(reloadCurrentDirectoryMenuItem);
        viewMenu.DropDownItems.Add(context.CreateMenuItem("内蔵Viewer / 内容プレビュー(&P)", (s, e) => context.ExecutePreviewLaunch(), browserOnly: true, requiresIdle: true, requiresSelection: true, requiresFile: true, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserPreview)));
        viewMenu.DropDownItems.Add(context.CreateMenuItem("Logdisk(&L)", (s, e) => context.ExecuteLogdisk(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserLogdisk)));
        viewMenu.DropDownItems.Add(new ToolStripSeparator());
        viewMenu.DropDownItems.Add(context.CreateMenuItem("配色設定...(&A)", (s, e) => context.OpenFileListColorSettings(), browserOnly: false, requiresIdle: false, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: null));
        ToolStripMenuItem languageMenu = new MidFD.Controls.TightCascadeToolStripMenuItem(context.LanguageMenuText);
        if (languageMenu.DropDown is ToolStripDropDownMenu languageDropDown)
        {
            languageDropDown.ShowCheckMargin = true;
        }
        ToolStripMenuItem automaticLanguageMenuItem = context.CreateMenuItem(context.AutomaticLanguageMenuText, (_, _) => context.SelectUiLanguage("auto"), browserOnly: false, requiresIdle: false, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: null);
        ToolStripMenuItem englishLanguageMenuItem = context.CreateMenuItem(context.EnglishLanguageMenuText, (_, _) => context.SelectUiLanguage("en-US"), browserOnly: false, requiresIdle: false, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: null);
        ToolStripMenuItem japaneseLanguageMenuItem = context.CreateMenuItem(context.JapaneseLanguageMenuText, (_, _) => context.SelectUiLanguage("ja-JP"), browserOnly: false, requiresIdle: false, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: null);
        languageMenu.DropDownItems.Add(automaticLanguageMenuItem);
        languageMenu.DropDownItems.Add(englishLanguageMenuItem);
        languageMenu.DropDownItems.Add(japaneseLanguageMenuItem);
        languageMenu.DropDownOpening += (_, _) =>
        {
            if (languageMenu.DropDown is ToolStripDropDownMenu openingDropDown)
            {
                openingDropDown.ShowCheckMargin = true;
            }
            string? requestedValue = context.GetRequestedUiLanguage();
            string requestedLanguage = string.IsNullOrWhiteSpace(requestedValue)
                ? "auto"
                : requestedValue.Trim();
            automaticLanguageMenuItem.Checked = string.Equals(requestedLanguage, "auto", StringComparison.OrdinalIgnoreCase);
            englishLanguageMenuItem.Checked = string.Equals(requestedLanguage, "en-US", StringComparison.OrdinalIgnoreCase);
            japaneseLanguageMenuItem.Checked = string.Equals(requestedLanguage, "ja-JP", StringComparison.OrdinalIgnoreCase);
        };
        viewMenu.DropDownItems.Add(languageMenu);

        ToolStripMenuItem moveMenu = new("移動(&G)");
        moveMenu.DropDownItems.Add(context.CreateMenuItem("親へ(&U)", (s, e) => context.NavigateParent(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserNavigateParent)));
        moveMenu.DropDownItems.Add(context.CreateMenuItem("ルートへ(&R)", (s, e) => context.ExecuteDriveRoot(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: "\\"));
        moveMenu.DropDownItems.Add(context.CreateMenuItem("エクスプローラーで開く(&X)", (s, e) => context.OpenExplorer(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserOpenExplorer)));
        moveMenu.DropDownItems.Add(context.CreateMenuItem("Top(&T)", (s, e) => context.ExecuteTop(), browserOnly: true, requiresIdle: false, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserCursorTop), commandId: CommandIds.BrowserCursorTop));
        moveMenu.DropDownItems.Add(context.CreateMenuItem("Bottom(&B)", (s, e) => context.ExecuteBottom(), browserOnly: true, requiresIdle: false, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserCursorBottom), commandId: CommandIds.BrowserCursorBottom));
        moveMenu.DropDownItems.Add(context.CreateMenuItem("Tree(&E)", (s, e) => context.ExecuteTreeDialog(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserTree)));
        moveMenu.DropDownItems.Add(context.CreateMenuItem("QuickAccess(&Q)", (s, e) => context.ExecuteQuickAccess(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserQuickAccess), commandId: CommandIds.BrowserQuickAccess));
        moveMenu.DropDownItems.Add(context.CreateMenuItem("ディレクトリ履歴: 戻る(&A)", (s, e) => context.NavigateBack(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserNavigateBack)));
        moveMenu.DropDownItems.Add(context.CreateMenuItem("ディレクトリ履歴: 進む(&D)", (s, e) => context.NavigateForward(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserNavigateForward)));
        moveMenu.DropDownItems.Add(context.CreateMenuItem("タブ履歴: 戻る(&H)", (s, e) => context.NavigateTabHistoryBack(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserTabHistoryBack)));
        moveMenu.DropDownItems.Add(context.CreateMenuItem("タブ履歴: 進む(&J)", (s, e) => context.NavigateTabHistoryForward(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserTabHistoryForward)));
        moveMenu.DropDownItems.Add(context.CreateMenuItem("タブ移動履歴...", (s, e) => context.OpenTabHistoryDialog(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserTabHistoryShow)));
        moveMenu.DropDownItems.Add(new ToolStripSeparator());
        moveMenu.DropDownItems.Add(context.CreateMenuItem("新しいタブを作る(&N)", (s, e) => context.CreateNewBrowserTab(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserTabNew)));
        ToolStripMenuItem toggleBrowserTabLockMenuItem = context.CreateMenuItem("現在のタブを固定(&K)", (s, e) => context.ToggleActiveBrowserTabLock(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserTabLock));
        moveMenu.DropDownItems.Add(toggleBrowserTabLockMenuItem);
        ToolStripMenuItem toggleBrowserTabReadOnlyMenuItem = context.CreateMenuItem("現在のタブを ReadOnly にする(&Y)", (s, e) => context.ToggleActiveBrowserTabReadOnly(), browserOnly: true, requiresIdle: false, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: null);
        moveMenu.DropDownItems.Add(toggleBrowserTabReadOnlyMenuItem);
        moveMenu.DropDownItems.Add(context.CreateMenuItem("次のタブへ(&X)", (s, e) => context.SelectNextBrowserTab(), browserOnly: true, requiresIdle: false, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserTabNext)));
        moveMenu.DropDownItems.Add(context.CreateMenuItem("前のタブへ(&P)", (s, e) => context.SelectPreviousBrowserTab(), browserOnly: true, requiresIdle: false, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserTabPrevious)));
        moveMenu.DropDownItems.Add(context.CreateMenuItem("現在のタブを閉じる(&W)", (s, e) => context.CloseCurrentBrowserTab(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserTabClose)));

        ToolStripMenuItem toolsMenu = new("ツール(&T)");
        toolsMenu.DropDownItems.Add(context.CreateMenuItem("圧縮(&P)", (s, e) => context.ExecutePack(), browserOnly: true, requiresIdle: true, requiresSelection: true, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.ArchivePack)));
        toolsMenu.DropDownItems.Add(context.CreateMenuItem("解凍(&U)", (s, e) => context.ExecuteUnpack(), browserOnly: true, requiresIdle: true, requiresSelection: true, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.ArchiveUnpack)));
        toolsMenu.DropDownItems.Add(context.CreateMenuItem("外部エディタで開く(&E)", (s, e) => context.ExecuteOpenWithEditor(), browserOnly: true, requiresIdle: true, requiresSelection: true, requiresFile: true, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserOpenExternalEditor)));
        toolsMenu.DropDownItems.Add(context.CreateMenuItem("外部 Diff (2件比較専用)(&D)", (s, e) => context.ExecuteOpenWithDiff(), browserOnly: true, requiresIdle: true, requiresSelection: true, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: true, requiresTwoFiles: true, shortcutHint: null));
        toolsMenu.DropDownItems.Add(context.CreateMenuItem("PowerShellをここで開く(&P)", (s, e) => context.OpenPowerShell(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserOpenShell)));
        toolsMenu.DropDownItems.Add(context.CreateMenuItem("フルパスをコピー(&Y)", (s, e) => context.CopyFullPath(), browserOnly: true, requiresIdle: true, requiresSelection: true, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserCopyFullPath)));
        toolsMenu.DropDownItems.Add(new ToolStripSeparator());
        toolsMenu.DropDownItems.Add(context.CreateMenuItem("マーク一覧 / スロット(&M)", (s, e) => context.OpenMarkSlotDialog(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.BrowserOpenMarkSlot)));
        if (context.IsWorkspaceSnapshotEnabled())
        {
            toolsMenu.DropDownItems.Add(context.CreateMenuItem("Workspace スナップショット...(&W)", (s, e) => context.OpenWorkspaceSnapshotDialog(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: null));
        }
        toolsMenu.DropDownItems.Add(context.CreateMenuItem("MidFD管理ゴミ箱(&T)...", (s, e) => context.OpenManagedTrashDialog(), browserOnly: true, requiresIdle: true, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: null));
        toolsMenu.DropDownItems.Add(context.CreateMenuItem("情報(&I)...", (s, e) => context.ShowSystemInformation(), browserOnly: true, requiresIdle: false, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: null));
        toolsMenu.DropDownItems.Add(new ToolStripSeparator());
        toolsMenu.DropDownItems.Add(context.CreateMenuItem("設定(&O)", (s, e) => context.OpenSettings(), browserOnly: false, requiresIdle: false, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: context.GetBrowserCommandShortcutHint(CommandIds.AppOpenSettings)));

        ToolStripMenuItem helpMenu = new("ヘルプ(&H)");
        helpMenu.DropDownItems.Add(context.CreateMenuItem("主なキー操作ヒント(&K)", (s, e) => context.ShowMenuKeyHint(), browserOnly: false, requiresIdle: false, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: null));
        helpMenu.DropDownItems.Add(context.CreateMenuItem("コマンド一覧(&C)...", (s, e) => context.ShowCommandList(), browserOnly: false, requiresIdle: false, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: null));
        helpMenu.DropDownItems.Add(context.CreateMenuItem("バージョン情報(&A)", (s, e) => context.ShowVersionInfo(), browserOnly: false, requiresIdle: false, requiresSelection: false, requiresFile: false, requiresEditorTarget: false, requiresExactlyTwoSelection: false, requiresTwoFiles: false, shortcutHint: null));

        return new BuildResult
        {
            FileMenu = fileMenu,
            ViewMenu = viewMenu,
            MoveMenu = moveMenu,
            ToolsMenu = toolsMenu,
            HelpMenu = helpMenu,
            FileDisplayModeSubMenu = fileDisplayModeSubMenu,
            FileDisplayModeNameOnlyMenuItem = fileDisplayModeNameOnlyMenuItem,
            FileDisplayModeNameSizeMenuItem = fileDisplayModeNameSizeMenuItem,
            FileDisplayModeNameSizeDateMenuItem = fileDisplayModeNameSizeDateMenuItem,
            FileDisplayModeNameExtensionAlignedMenuItem = fileDisplayModeNameExtensionAlignedMenuItem,
            ReloadCurrentDirectoryMenuItem = reloadCurrentDirectoryMenuItem,
            ToggleBrowserTabLockMenuItem = toggleBrowserTabLockMenuItem,
            ToggleBrowserTabReadOnlyMenuItem = toggleBrowserTabReadOnlyMenuItem
        };
    }
}
