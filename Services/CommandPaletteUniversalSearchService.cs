using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using MidFD.Commands;
using MidFD.Configuration;
using MidFD.Dialogs;
using MidFD.Helpers;
using MidFD.Models;

namespace MidFD.Services;

public static class CommandPaletteUniversalSearchService
{
    private const int EmptyQueryLimitPerGroup = 10;
    private const int SearchQueryLimitPerGroup = 20;

    public enum UniversalSearchScope
    {
        All,
        Tabs,
        Destinations,
        Functions,
        Settings
    }

    public sealed record UniversalSearchScopeResult(
        UniversalSearchScope Scope,
        string NormalizedTail,
        bool IsCompact);

    private sealed record CommandPaletteCatalog(
        IReadOnlyList<CommandLauncherCommand> Functions,
        IReadOnlyList<CommandLauncherCommand> Settings);

    public static CommandPalettePresentation BuildPresentation(
        CommandPaletteSearchContext context,
        FeatureGateService featureGate,
        CommandPaletteUsageState usageState,
        string rawQuery,
        IReadOnlySet<string>? expandedSections = null)
    {
        _ = featureGate;
        _ = usageState;

        CommandPaletteCatalog catalog = BuildCatalog(context);
        bool isEmptyQuery = string.IsNullOrWhiteSpace(rawQuery);
        string normalizedQuery = NormalizeText(rawQuery);
        bool useSearchLimit = !isEmptyQuery;
        int limitPerGroup = useSearchLimit ? SearchQueryLimitPerGroup : EmptyQueryLimitPerGroup;

        var sections = new List<CommandPaletteSection>();
        AddSectionIfAny(
            sections,
            "functions",
            UiText.Get("palette.section.functions"),
            RankAndFilter(catalog.Functions, normalizedQuery, isEmptyQuery),
            limitPerGroup,
            expandedSections);
        AddSectionIfAny(
            sections,
            "settings",
            UiText.Get("palette.section.settings"),
            RankAndFilter(catalog.Settings.Where(x => x.KindKey == "settings" || x.Kind == "設定").ToList(), normalizedQuery, isEmptyQuery),
            limitPerGroup,
            expandedSections);
        AddSectionIfAny(
            sections,
            "management",
            UiText.Get("palette.section.management"),
            RankAndFilter(catalog.Settings.Where(x => x.KindKey == "management" || x.Kind == "管理").ToList(), normalizedQuery, isEmptyQuery),
            limitPerGroup,
            expandedSections);

        string statusText = UiText.Get(isEmptyQuery ? "palette.search.prompt" : "palette.search.inProgress");

        return CommandPalettePresentation.Sectioned(sections, statusText);
    }

    internal static bool TryParseScope(string rawQuery, out UniversalSearchScopeResult? scopeResult)
    {
        scopeResult = null;
        _ = rawQuery;
        return false;
    }

    private static CommandPaletteCatalog BuildCatalog(CommandPaletteSearchContext context)
    {
        CommandRegistry registry = context.GetCommandRegistry();
        Dictionary<string, CommandDefinition> definitions = registry.GetMouseGestureAssignableCommands()
            .ToDictionary(static x => x.Id, StringComparer.OrdinalIgnoreCase);

        var functions = new List<CommandLauncherCommand>();
        var settings = new List<CommandLauncherCommand>();

        AddFunctionCandidates(context, definitions, functions);
        AddSettingsCandidates(context, definitions, settings);
        AddArchiveCandidates(context, functions);
        AddFileOperationCandidates(context, registry, definitions, functions);

        return new CommandPaletteCatalog(functions, settings);
    }

    private static void AddFunctionCandidates(
        CommandPaletteSearchContext context,
        IReadOnlyDictionary<string, CommandDefinition> definitions,
        ICollection<CommandLauncherCommand> commands)
    {
        TryAddCommand(definitions, CommandIds.BrowserExecute, definition => commands.Add(CreateFunctionCommand(
            definition, context, "開く", "カーソル項目をMidFDの対象別動作で開きます。", "open 開く 入る 対象別open",
            useSelectionSnapshot: false)));
        TryAddCommand(definitions, CommandIds.BrowserDefaultOpen, definition => commands.Add(CreateFunctionCommand(
            definition, context, "既定アプリで開く", "カーソル項目を既定アプリで開きます。", "default open 既定アプリ 関連付け 開く",
            useSelectionSnapshot: false)));
        TryAddCommand(definitions, CommandIds.BrowserDefaultOpenMarked, definition => commands.Add(CreateFunctionCommand(
            definition, context, "マークしたファイルを既定アプリで開く", "マークした複数ファイルをWindowsの関連付けでまとめて開きます。", "default open marked 既定アプリ マーク 関連付け 開く",
            useSelectionSnapshot: true,
            canExecuteOverride: CanExecuteMarkedDefaultOpen(context),
            nonExecutableMessage: "2件以上のファイルをマークしてください。")));
        TryAddCommand(definitions, CommandIds.BrowserReload, definition => commands.Add(CreateFunctionCommand(
            definition, context, "再読込", "現在ディレクトリを再読込します。", "reload refresh update 更新 再読込")));
        TryAddCommand(definitions, CommandIds.BrowserOpenExplorer, definition => commands.Add(CreateFunctionCommand(
            definition, context, "Explorerで開く", "現在ディレクトリをExplorerで開きます。", "explorer open folder current directory 表示 開く")));
        TryAddCommand(definitions, CommandIds.BrowserOpenShell, definition => commands.Add(CreateFunctionCommand(
            definition, context, "PowerShellをここで開く", "現在ディレクトリでPowerShellを開きます。", "powershell ps shell terminal ターミナル 開く")));
        TryAddCommand(definitions, CommandIds.BrowserOpenExternalEditor, definition => commands.Add(CreateFunctionCommand(
            definition, context, "外部エディタで開く", "選択ファイルを外部エディタで開きます。", "external editor edit エディタ 開く")));
        TryAddCommand(definitions, CommandIds.BrowserOpenCommandPrompt, definition => commands.Add(CreateFunctionCommand(
            definition, context, "コマンドプロンプトをここで開く", "現在ディレクトリでコマンドプロンプトを開きます。", "command prompt cmd shell terminal コマンドプロンプト")));
        TryAddCommand(definitions, CommandIds.BrowserPreview, definition => commands.Add(CreateFunctionCommand(
            definition, context, "プレビュー", "選択項目をプレビュー表示します。", "preview プレビュー 表示", CommandPaletteActionKind.OpenDialog)));
        TryAddCommand(definitions, CommandIds.BrowserSort, definition => commands.Add(CreateFunctionCommand(
            definition, context, "ソート", "ソート設定を開きます。", "sort ソート 順序", CommandPaletteActionKind.OpenDialog)));
        TryAddCommand(definitions, CommandIds.BrowserFilter, definition => commands.Add(CreateFunctionCommand(
            definition, context, "フィルタ", "現在の一覧を絞り込みます。", "filter フィルタ 絞り込み", CommandPaletteActionKind.OpenDialog)));
        TryAddCommand(definitions, CommandIds.BrowserSearch, definition => commands.Add(CreateFunctionCommand(
            definition, context, "検索", "現在のBrowserタブから再帰的に名前・内容を検索します。", "search find grep 検索 名前 内容", CommandPaletteActionKind.OpenDialog)));
        TryAddCommand(definitions, CommandIds.BrowserTabGroupCreate, definition => commands.Add(CreateFunctionCommand(
            definition, context, "タブグループを作成", "Browserタブを新しいグループへ移動します。", "tab group browser group タブグループ グループ 作成", CommandPaletteActionKind.OpenDialog)));
        TryAddCommand(definitions, CommandIds.BrowserTabGroupAdd, definition => commands.Add(CreateFunctionCommand(
            definition, context, "タブをグループへ移動", "Browserタブを同じカテゴリのタブグループへ移動します。", "tab group browser group タブ グループ 追加 移動", CommandPaletteActionKind.OpenDialog)));
        TryAddCommand(definitions, CommandIds.BrowserTabGroupRemove, definition => commands.Add(CreateFunctionCommand(
            definition, context, "タブをグループから外す", "Browserタブをタブグループから外します。", "tab group browser group タブ グループ 解除 外す")));
        TryAddCommand(definitions, CommandIds.BrowserTabGroupRename, definition => commands.Add(CreateFunctionCommand(
            definition, context, "タブグループ名を変更", "タブグループの表示名を変更します。", "tab group browser group タブグループ グループ 名前 変更", CommandPaletteActionKind.OpenDialog)));
        TryAddCommand(definitions, CommandIds.BrowserTree, definition => commands.Add(CreateFunctionCommand(
            definition, context, "ツリー", "ツリーダイアログを開きます。", "tree ツリー", CommandPaletteActionKind.OpenDialog)));
        TryAddCommand(definitions, CommandIds.BrowserLogdisk, definition => commands.Add(CreateFunctionCommand(
            definition, context, "Logdisk", "Logdiskを実行します。", "logdisk ログディスク")));
        TryAddCommand(definitions, CommandIds.BrowserCopyFullPath, definition => commands.Add(CreateFunctionCommand(
            definition, context, "フルパスコピー", "選択またはマーク項目のフルパスをコピーします。", "copy path パス clipboard クリップボード コピー", CommandPaletteActionKind.Copy)));
        TryAddCommand(definitions, CommandIds.BrowserPathEntryOpen, definition => commands.Add(CreateFunctionCommand(
            definition, context, "パス入力", "現在パスの入力欄を開きます。", "path entry パス入力 入力欄", CommandPaletteActionKind.OpenDialog)));
        TryAddCommand(definitions, CommandIds.BrowserShowHelp, definition => commands.Add(CreateFunctionCommand(
            definition, context, "ヘルプ", "ヘルプ表示を開きます。", "help ヘルプ 説明", CommandPaletteActionKind.OpenDialog)));
    }

    private static void AddSettingsCandidates(
        CommandPaletteSearchContext context,
        IReadOnlyDictionary<string, CommandDefinition> definitions,
        ICollection<CommandLauncherCommand> commands)
    {
        TryAddCommand(definitions, CommandIds.AppOpenSettings, definition => commands.Add(CreateSettingsCommand(
            context, definition, "設定", "設定を開く", "設定ダイアログを開きます。", "setting settings config option preferences 設定", CommandPaletteActionKind.OpenSettings)));
        TryAddCommand(definitions, CommandIds.BrowserQuickAccess, definition => commands.Add(CreateSettingsCommand(
            context, definition, "管理", "QuickAccess設定を開く", "QuickAccess の管理画面を開きます。", "quick access qa 移動先 お気に入り 登録先 管理", CommandPaletteActionKind.OpenDialog)));
        TryAddCommand(definitions, CommandIds.BrowserOpenMarkSlot, definition => commands.Add(CreateSettingsCommand(
            context, definition, "管理", "Mark Slot管理を開く", "Mark Slot の管理画面を開きます。", "mark slot マーク スロット 保存枠 管理", CommandPaletteActionKind.OpenDialog)));
        TryAddCommand(definitions, CommandIds.AppOpenCommandList, definition => commands.Add(CreateSettingsCommand(
            context, definition, "管理", "コマンド一覧を開く", "コマンド一覧を開きます。", "command list コマンド一覧 list commands 管理", CommandPaletteActionKind.OpenDialog)));
        TryAddCommand(definitions, CommandIds.AppOpenSystemInformation, definition => commands.Add(CreateSettingsCommand(
            context, definition, "管理", "システム情報を開く", "ドライブ、メモリ、システム情報を表示します。", "system information 情報 drive memory system 管理", CommandPaletteActionKind.OpenDialog)));
        TryAddCommand(definitions, CommandIds.AppOpenControlPanel, definition => commands.Add(CreateSettingsCommand(
            context, definition, "管理", "コントロールパネルを開く", "Windows のコントロールパネルを開きます。", "control panel コントロールパネル windows 管理", CommandPaletteActionKind.OpenDialog)));

        CommandDefinition? settingsDefinition = FindDefinition(definitions, CommandIds.AppOpenSettings);
        if (settingsDefinition is null)
        {
            return;
        }

        commands.Add(CreateSyntheticSettingsCommand(
            settingsDefinition,
            "設定",
            "表示設定を開く",
            "設定ダイアログの表示タブを開きます。",
            "表示 display view font フォント 設定",
            CommandPaletteActionKind.OpenSettings,
            () => context.OpenSettingsForm(SettingsForm.InitialTab.Display)));
        commands.Add(CreateSyntheticSettingsCommand(
            settingsDefinition,
            "設定",
            "配色設定を開く",
            "設定ダイアログの配色タブを開きます。",
            "color theme 配色 色 テーマ 設定",
            CommandPaletteActionKind.OpenSettings,
            () => context.OpenSettingsForm(SettingsForm.InitialTab.Color)));
        commands.Add(CreateSyntheticSettingsCommand(
            settingsDefinition,
            "設定",
            "操作設定を開く",
            "設定ダイアログの操作タブを開きます。",
            "operation 操作 settings option 設定",
            CommandPaletteActionKind.OpenSettings,
            () => context.OpenSettingsForm(SettingsForm.InitialTab.Operation)));
        commands.Add(CreateSyntheticSettingsCommand(
            settingsDefinition,
            "設定",
            "キー割り当て設定を開く",
            "設定ダイアログの入力割り当てタブを開きます。",
            "input assignment keybind shortcut キー 割り当て ショートカット 設定",
            CommandPaletteActionKind.OpenSettings,
            () => context.OpenSettingsForm(SettingsForm.InitialTab.InputAssignment)));
        commands.Add(CreateSyntheticSettingsCommand(
            settingsDefinition,
            "設定",
            "外部連携設定を開く",
            "設定ダイアログの外部連携タブを開きます。",
            "external integration 外部 連携 editor sevenzip 設定",
            CommandPaletteActionKind.OpenSettings,
            () => context.OpenSettingsForm(SettingsForm.InitialTab.External)));
    }

    private static void AddArchiveCandidates(CommandPaletteSearchContext context, ICollection<CommandLauncherCommand> commands)
    {
        SelectionResult selection = context.ResolveSelection();
        BrowserPassiveSelectionFacts facts = BrowserPassiveSelectionFacts.Resolve(
            selection,
            context.GetPassiveSelectionPathKinds(),
            allowFileSystemFallback: false);
        bool hasArchiveSelection = facts.HasArchiveSelection;
        bool hasHashableSelection = facts.HasHashableSelection;

        if (hasArchiveSelection)
        {
            string archiveTarget = BuildSelectionTargetText(selection);
            commands.Add(CreateSyntheticFunctionCommand(
                "function.archive.list",
                "アーカイブ情報を表示",
                "選択中アーカイブの内容を表示します。",
                $"7zip 7-zip zip archive アーカイブ list 一覧 情報 表示 {archiveTarget}",
                CommandPaletteActionKind.OpenDialog,
                () => context.ShowArchiveContents(selection.FirstPath!),
                canExecute: () => CommandBusyPolicy.CanExecute(
                    CommandBusyBehavior.Block,
                    context.IsFileOperationBusy,
                    context.CanQueueTransferRequests,
                    context.HasActiveTransferTasks),
                nonExecutableMessage: context.IsFileOperationBusy && !context.HasActiveTransferTasks
                    ? "ファイル操作中は実行できません。"
                    : null));
        }

        if (!hasHashableSelection)
        {
            return;
        }

        string hashTarget = BuildSelectionTargetText(selection);
        commands.Add(CreateSyntheticFunctionCommand(
            "function.archive.hash.sha256",
            "SHA256を計算",
            "選択ファイルの SHA256 を計算します。",
            $"7zip 7-zip zip archive アーカイブ hash sha sha256 checksum チェックサム 検査 {hashTarget}",
            CommandPaletteActionKind.Execute,
            () => context.ExecuteCommandFromUi(CommandIds.ArchiveHash, CommandScope.Browser, "CommandPalette.UniversalSearch.ArchiveHash", selection, SevenZipHashAlgorithm.Sha256),
            canExecute: () => CommandBusyPolicy.CanStartFileOperation(context.IsFileOperationBusy),
            nonExecutableMessageProvider: () => context.IsFileOperationBusy ? "ファイル操作中は実行できません。" : null));
        commands.Add(CreateSyntheticFunctionCommand(
            "function.archive.hash.crc32",
            "CRC32を計算",
            "選択ファイルの CRC32 を計算します。",
            $"7zip 7-zip zip archive アーカイブ hash crc crc32 checksum チェックサム 検査 {hashTarget}",
            CommandPaletteActionKind.Execute,
            () => context.ExecuteCommandFromUi(CommandIds.ArchiveHash, CommandScope.Browser, "CommandPalette.UniversalSearch.ArchiveHash", selection, SevenZipHashAlgorithm.Crc32),
            canExecute: () => CommandBusyPolicy.CanStartFileOperation(context.IsFileOperationBusy),
            nonExecutableMessageProvider: () => context.IsFileOperationBusy ? "ファイル操作中は実行できません。" : null));
        commands.Add(CreateSyntheticFunctionCommand(
            "function.archive.hash.sha1",
            "SHA1を計算",
            "選択ファイルの SHA1 を計算します。",
            $"7zip 7-zip zip archive アーカイブ hash sha sha1 checksum チェックサム 検査 {hashTarget}",
            CommandPaletteActionKind.Execute,
            () => context.ExecuteCommandFromUi(CommandIds.ArchiveHash, CommandScope.Browser, "CommandPalette.UniversalSearch.ArchiveHash", selection, SevenZipHashAlgorithm.Sha1),
            canExecute: () => CommandBusyPolicy.CanStartFileOperation(context.IsFileOperationBusy),
            nonExecutableMessageProvider: () => context.IsFileOperationBusy ? "ファイル操作中は実行できません。" : null));
        commands.Add(CreateSyntheticFunctionCommand(
            "function.archive.hash.all",
            "ハッシュをまとめて計算",
            "選択ファイルの主要ハッシュをまとめて計算します。",
            $"7zip 7-zip zip archive アーカイブ hash sha sha256 sha1 crc all checksum チェックサム 検査 {hashTarget}",
            CommandPaletteActionKind.Execute,
            () => context.ExecuteCommandFromUi(CommandIds.ArchiveHash, CommandScope.Browser, "CommandPalette.UniversalSearch.ArchiveHash", selection, SevenZipHashAlgorithm.All),
            canExecute: () => CommandBusyPolicy.CanStartFileOperation(context.IsFileOperationBusy),
            nonExecutableMessageProvider: () => context.IsFileOperationBusy ? "ファイル操作中は実行できません。" : null));
    }

    private static void AddFileOperationCandidates(
        CommandPaletteSearchContext context,
        CommandRegistry registry,
        IReadOnlyDictionary<string, CommandDefinition> definitions,
        ICollection<CommandLauncherCommand> commands)
    {
        SelectionResult selection = context.ResolveSelection();
        string currentBrowserPath = context.GetCurrentBrowserPath();
        bool hasSelection = selection.Count > 0;
        bool hasSingleSelection = selection.Count == 1;
        string representativePath = selection.FirstPath ?? currentBrowserPath;
        string targetKindText = selection.HasMarkedSelection ? "マーク中" : "現在選択";
        string targetCountText = hasSelection ? $"{selection.Count}件" : "0件";
        string currentDirectoryText = string.IsNullOrWhiteSpace(currentBrowserPath) ? "現在ディレクトリ" : currentBrowserPath;
        string? noSelectionReason = hasSelection ? null : "選択項目がありません。";
        string? renameReason = hasSelection
            ? (hasSingleSelection ? null : "名前変更は単一対象のみです。")
            : "選択項目がありません。";

        AddConfirmedCommand(
            registry,
            definitions,
            commands,
            context,
            selection,
            CommandIds.FileCopy,
            "コピー",
            "選択項目をコピー登録画面で確認します。",
            "copy clipboard クリップボード copy move rename delete",
            CommandPaletteActionKind.Copy,
            hasSelection,
            noSelectionReason,
            new CommandPaletteSafetyInfo
            {
                TargetKindText = targetKindText,
                TargetCountText = targetCountText,
                RepresentativePath = representativePath,
                ImpactText = "共通のコピー・移動登録画面をコピーで開きます。確定するまでファイルは変更しません。",
                IsDestructive = false,
                ReasonText = noSelectionReason
            });

        AddConfirmedCommand(
            registry,
            definitions,
            commands,
            context,
            selection,
            CommandIds.FileMove,
            "移動",
            "選択項目を移動登録画面で確認します。",
            "move 移動 clipboard クリップボード copy rename delete",
            CommandPaletteActionKind.Execute,
            hasSelection,
            noSelectionReason,
            new CommandPaletteSafetyInfo
            {
                TargetKindText = targetKindText,
                TargetCountText = targetCountText,
                RepresentativePath = representativePath,
                ImpactText = "共通のコピー・移動登録画面を移動で開きます。確定するまでファイルは変更しません。",
                IsDestructive = false,
                ReasonText = noSelectionReason
            });

        AddConfirmedCommand(
            registry,
            definitions,
            commands,
            context,
            selection,
            CommandIds.FileCopyRegister,
            "コピー・移動リストに追加",
            "選択項目を共通の未実行リストへ追加します。",
            "copy コピー move 移動 登録 未実行 list queue",
            CommandPaletteActionKind.Execute,
            hasSelection,
            noSelectionReason,
            new CommandPaletteSafetyInfo
            {
                TargetKindText = targetKindText,
                TargetCountText = targetCountText,
                RepresentativePath = representativePath,
                ImpactText = "登録のみ行い、ファイル操作は開始しません。",
                IsDestructive = false,
                ReasonText = noSelectionReason
            });

        AddConfirmedCommand(
            registry,
            definitions,
            commands,
            context,
            selection,
            CommandIds.FileRename,
            "名前変更",
            "選択項目を名前変更します。",
            "rename 名前変更 ren リネーム copy move delete",
            CommandPaletteActionKind.Execute,
            hasSingleSelection,
            renameReason,
            new CommandPaletteSafetyInfo
            {
                TargetKindText = targetKindText,
                TargetCountText = targetCountText,
                RepresentativePath = representativePath,
                ImpactText = "既存のリネーム経路を実行します。",
                IsDestructive = true,
                ReasonText = renameReason
            });

        AddConfirmedCommand(
            registry,
            definitions,
            commands,
            context,
            selection,
            CommandIds.FileDelete,
            "削除",
            "選択項目を削除します。",
            "delete 削除 remove trash recycle bin コピー 移動 名前変更",
            CommandPaletteActionKind.Execute,
            hasSelection,
            noSelectionReason,
            new CommandPaletteSafetyInfo
            {
                TargetKindText = targetKindText,
                TargetCountText = targetCountText,
                RepresentativePath = representativePath,
                ImpactText = "既存の削除経路を実行します。",
                IsDestructive = true,
                ReasonText = noSelectionReason
            });

        AddConfirmedCommand(
            registry,
            definitions,
            commands,
            context,
            selection,
            CommandIds.ClipboardPaste,
            "貼り付け",
            "クリップボード内容を貼り付けます。",
            "paste 貼り付け clipboard クリップボード current directory",
            CommandPaletteActionKind.Execute,
            true,
            null,
            new CommandPaletteSafetyInfo
            {
                TargetKindText = "現在ディレクトリ",
                TargetCountText = string.Empty,
                RepresentativePath = currentDirectoryText,
                DestinationOrOutputText = currentDirectoryText,
                ImpactText = "既存の貼り付け経路を実行します。",
                IsDestructive = true
            });

        AddConfirmedCommand(
            registry,
            definitions,
            commands,
            context,
            selection,
            CommandIds.BrowserCreateDirectory,
            "新規フォルダ",
            "現在ディレクトリに新しいフォルダを作成します。",
            "mkdir create folder 新規フォルダ current directory",
            CommandPaletteActionKind.OpenDialog,
            true,
            null,
            new CommandPaletteSafetyInfo
            {
                TargetKindText = "現在ディレクトリ",
                TargetCountText = "1件",
                RepresentativePath = currentDirectoryText,
                DestinationOrOutputText = currentDirectoryText,
                ImpactText = "既存のフォルダ作成経路を実行します。",
                IsDestructive = true
            });

        BrowserPassiveSelectionFacts passiveFacts = BrowserPassiveSelectionFacts.Resolve(
            selection,
            context.GetPassiveSelectionPathKinds(),
            allowFileSystemFallback: false);
        bool archiveSelection = passiveFacts.HasArchiveSelection;
        bool archiveOperands = passiveFacts.HasSelection &&
            passiveFacts.OpenSelectionKind is not BrowserOpenSelectionKind.Invalid and not BrowserOpenSelectionKind.None;

        AddConfirmedCommand(
            registry,
            definitions,
            commands,
            context,
            selection,
            CommandIds.ArchivePack,
            "圧縮",
            "選択項目を圧縮します。",
            "pack compress 圧縮 archive zip sevenzip",
            CommandPaletteActionKind.Execute,
            archiveOperands,
            archiveOperands ? null : "圧縮対象がありません。",
            new CommandPaletteSafetyInfo
            {
                TargetKindText = targetKindText,
                TargetCountText = archiveOperands ? targetCountText : "0件",
                RepresentativePath = representativePath,
                ImpactText = "既存の圧縮経路を実行します。",
                IsDestructive = true,
                ReasonText = archiveOperands ? null : "圧縮対象がありません。"
            });

        AddConfirmedCommand(
            registry,
            definitions,
            commands,
            context,
            selection,
            CommandIds.ArchiveUnpack,
            "解凍",
            "選択ファイルを解凍します。",
            "unpack extract 解凍 archive zip sevenzip",
            CommandPaletteActionKind.Execute,
            archiveSelection,
            archiveSelection ? null : "解凍対象のアーカイブがありません。",
            new CommandPaletteSafetyInfo
            {
                TargetKindText = targetKindText,
                TargetCountText = archiveSelection ? targetCountText : "0件",
                RepresentativePath = representativePath,
                ImpactText = "既存の解凍経路を実行します。",
                IsDestructive = true,
                ReasonText = archiveSelection ? null : "解凍対象のアーカイブがありません。"
            });
    }

    private static CommandLauncherCommand CreateFunctionCommand(
        CommandDefinition definition,
        CommandPaletteSearchContext context,
        string title,
        string subtitle,
        string keywords,
        CommandPaletteActionKind actionKind = CommandPaletteActionKind.Execute,
        bool useSelectionSnapshot = true,
        bool canExecuteOverride = true,
        string? nonExecutableMessage = null)
    {
        bool available = canExecuteOverride && CommandBusyPolicy.CanExecute(
            definition.Id,
            CommandBusyPolicy.GetBehavior(definition.Id),
            context.IsFileOperationBusy,
            context.CanQueueTransferRequests,
            context.HasActiveTransferTasks);
        string? unavailableMessage = available
            ? null
            : context.IsFileOperationBusy && !context.HasActiveTransferTasks && canExecuteOverride
                ? "ファイル操作中は実行できません。"
                : nonExecutableMessage;

        return CreateCommand(
            definition,
            "機能",
            "機能",
            title,
            subtitle,
            keywords,
            actionKind,
            () => context.ExecuteCommandFromUi(
                definition.Id,
                definition.Scope,
                "CommandPaletteFunctionalSearch",
                useSelectionSnapshot ? context.ResolveSelection() : null),
            context.ResolveKeyBindingText(definition.Id),
            safetyLevel: canExecuteOverride ? CommandPaletteSafetyLevel.Safe : CommandPaletteSafetyLevel.Unsupported,
            canExecute: () => available,
            nonExecutableMessage: unavailableMessage);
    }

    private static bool CanExecuteMarkedDefaultOpen(CommandPaletteSearchContext context)
    {
        SelectionResult selection = context.ResolveSelection();
        BrowserPassiveSelectionFacts facts = BrowserPassiveSelectionFacts.Resolve(
            selection,
            context.GetPassiveSelectionPathKinds(),
            allowFileSystemFallback: false);
        return selection.HasMarkedSelection
            && selection.Count >= 2
            && facts.OpenSelectionKind == BrowserOpenSelectionKind.MultipleFiles;
    }

    private static CommandLauncherCommand CreateSettingsCommand(
        CommandPaletteSearchContext context,
        CommandDefinition definition,
        string kind,
        string title,
        string subtitle,
        string keywords,
        CommandPaletteActionKind actionKind)
    {
        Action execute = () => context.ExecuteCommandFromUi(
            definition.Id,
            definition.Scope,
            "CommandPaletteFunctionalSearch");
        bool available = CommandBusyPolicy.CanExecute(
            definition.Id,
            CommandBusyPolicy.GetBehavior(definition.Id),
            context.IsFileOperationBusy,
            context.CanQueueTransferRequests,
            context.HasActiveTransferTasks);

        return CreateCommand(
            definition,
            kind,
            kind,
            title,
            subtitle,
            keywords,
            actionKind,
            execute,
            context.ResolveKeyBindingText(definition.Id),
            canExecute: () => available,
            nonExecutableMessage: available ? null : "ファイル操作中は実行できません。");
    }

    private static CommandLauncherCommand CreateSyntheticSettingsCommand(
        CommandDefinition definition,
        string kind,
        string title,
        string subtitle,
        string keywords,
        CommandPaletteActionKind actionKind,
        Action execute)
    {
        string variant = title switch
        {
            "表示設定を開く" => "display",
            "配色設定を開く" => "color",
            "操作設定を開く" => "operation",
            "キー割り当て設定を開く" => "inputAssignment",
            "外部連携設定を開く" => "external",
            _ => string.Empty
        };

        return CreateCommand(
            definition,
            kind,
            kind,
            title,
            subtitle,
            keywords,
            actionKind,
            execute,
            "未割り当て",
            localizedTitleOverride: string.IsNullOrWhiteSpace(variant) ? null : UiText.Get($"palette.synthetic.settings.{variant}.name"),
            localizedDescriptionOverride: string.IsNullOrWhiteSpace(variant) ? null : UiText.Get($"palette.synthetic.settings.{variant}.description"));
    }

    private static CommandLauncherCommand CreateSyntheticFunctionCommand(
        string id,
        string title,
        string subtitle,
        string keywords,
        CommandPaletteActionKind actionKind,
        Action execute,
        CommandPaletteSafetyLevel safetyLevel = CommandPaletteSafetyLevel.Safe,
        CommandPaletteSafetyInfo? safetyInfo = null,
        Func<bool>? canExecute = null,
        string? nonExecutableMessage = null,
        Func<string?>? nonExecutableMessageProvider = null)
    {
        bool useLocalizedDisplay = !string.Equals(UiText.EffectiveLanguage, "ja-JP", StringComparison.OrdinalIgnoreCase);
        string displayName = useLocalizedDisplay ? UiText.Get($"command.{id}.name") : title;
        string displayDescription = useLocalizedDisplay ? UiText.Get($"command.{id}.description") : subtitle;
        string searchText = string.Join(" ", new[] { keywords, title, subtitle, displayName, displayDescription, id }
            .Where(text => !string.IsNullOrWhiteSpace(text)));
        string? localizedNonExecutableMessage = nonExecutableMessage is null
            ? null
            : ResolvePaletteStatus(nonExecutableMessage);

        return new CommandLauncherCommand
        {
            Id = id,
            DisplayName = displayName,
            Group = "機能",
            Kind = "機能",
            Title = displayName,
            Subtitle = displayDescription,
            Keywords = searchText,
            Description = displayDescription,
            SearchText = searchText,
            SecondaryText = displayDescription,
            ActionKind = actionKind,
            SafetyLevel = safetyLevel,
            SafetyInfo = useLocalizedDisplay ? ResolveSafetyInfo(id, safetyInfo) : safetyInfo ?? new CommandPaletteSafetyInfo(),
            CanExecute = canExecute ?? (() => true),
            NonExecutableMessage = localizedNonExecutableMessage,
            NonExecutableMessageProvider = nonExecutableMessageProvider is null
                ? null
                : () => nonExecutableMessageProvider() is { } message ? ResolvePaletteStatus(message) : null,
            Execute = execute,
            Category = "Archive",
            CategoryKey = "archive",
            KindKey = "functions",
            LayerKind = useLocalizedDisplay ? UiText.Get("palette.section.functions") : "機能",
            LayerBadge = useLocalizedDisplay ? UiText.Get("palette.section.functions") : "機能",
            KeyBindingText = "未割り当て"
        };
    }

    private static CommandLauncherCommand CreateCommand(
        CommandDefinition definition,
        string group,
        string kind,
        string title,
        string subtitle,
        string keywords,
        CommandPaletteActionKind actionKind,
        Action execute,
        string keyBindingText,
        CommandPaletteSafetyLevel safetyLevel = CommandPaletteSafetyLevel.Safe,
        CommandPaletteSafetyInfo? safetyInfo = null,
        Func<bool>? canExecute = null,
        string? nonExecutableMessage = null,
        string? localizedTitleOverride = null,
        string? localizedDescriptionOverride = null)
    {
        bool useLocalizedDisplay = !string.Equals(UiText.EffectiveLanguage, "ja-JP", StringComparison.OrdinalIgnoreCase);
        string localizedDefinitionName = CommandLocalization.ResolveDisplayName(definition);
        string localizedDefinitionDescription = CommandLocalization.ResolveDescription(definition);
        string displayTitle = useLocalizedDisplay
            ? localizedTitleOverride ?? localizedDefinitionName
            : title;
        string displayDescription = useLocalizedDisplay
            ? localizedDescriptionOverride ?? localizedDefinitionDescription
            : subtitle;
        string localizedUnavailableMessage = useLocalizedDisplay
            ? ResolvePaletteStatus(nonExecutableMessage)
            : nonExecutableMessage ?? string.Empty;
        string classificationKey = ResolvePaletteClassificationKey(group);
        string localizedClassification = UiText.Get($"palette.section.{classificationKey}");
        string localizedKind = UiText.Get($"palette.section.{ResolvePaletteClassificationKey(kind)}");
        string mergedKeywords = string.Join(" ", new[]
        {
            keywords,
            title,
            subtitle,
            displayTitle,
            displayDescription,
            definition.DisplayName,
            definition.Description,
            CommandLocalization.ResolveSearchTerms(definition),
            CommandLocalization.ResolveCategory(definition),
            definition.Id,
            group,
            kind,
            localizedClassification,
            localizedKind
        }.Where(text => !string.IsNullOrWhiteSpace(text)));

        return new CommandLauncherCommand
        {
            Id = definition.Id,
            DisplayName = displayTitle,
            Group = group,
            Kind = kind,
            Title = displayTitle,
            Subtitle = displayDescription,
            Keywords = mergedKeywords,
            Description = useLocalizedDisplay
                ? localizedDescriptionOverride ?? localizedDefinitionDescription
                : definition.Description,
            SearchText = mergedKeywords,
            SecondaryText = displayDescription,
            ActionKind = actionKind,
            SafetyLevel = safetyLevel,
            SafetyInfo = useLocalizedDisplay ? ResolveSafetyInfo(definition.Id, safetyInfo) : safetyInfo ?? new CommandPaletteSafetyInfo(),
            CanExecute = canExecute ?? (() => true),
            NonExecutableMessage = string.IsNullOrWhiteSpace(nonExecutableMessage) ? null : localizedUnavailableMessage,
            Execute = execute,
            KeyBindingText = keyBindingText,
            Category = localizedClassification,
            CategoryKey = classificationKey,
            KindKey = ResolvePaletteClassificationKey(kind),
            LayerKind = localizedKind,
            LayerBadge = localizedKind
        };
    }

    private static string? ResolvePaletteStatus(string? source)
    {
        if (source is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(source))
        {
            return source;
        }

        if (string.Equals(source, "ファイル操作中は実行できません。", StringComparison.Ordinal))
        {
            return UiText.Get("palette.status.fileOperationBusy");
        }

        if (string.Equals(source, "2件以上のファイルをマークしてください。", StringComparison.Ordinal))
        {
            return UiText.Get("palette.status.markTwoFiles");
        }

        if (string.Equals(source, "選択項目がありません。", StringComparison.Ordinal))
        {
            return UiText.Get("palette.status.noSelection");
        }

        if (string.Equals(source, "名前変更は単一対象のみです。", StringComparison.Ordinal))
        {
            return UiText.Get("palette.status.renameSingleOnly");
        }

        if (string.Equals(source, "圧縮対象がありません。", StringComparison.Ordinal))
        {
            return UiText.Get("palette.status.noCompressTarget");
        }

        if (string.Equals(source, "解凍対象のアーカイブがありません。", StringComparison.Ordinal))
        {
            return UiText.Get("palette.status.noArchiveTarget");
        }

        if (string.Equals(source, "アーカイブ一覧を開くには、ZIPなどのアーカイブファイルを選択してください。", StringComparison.Ordinal))
        {
            return UiText.Get("palette.layer.archive.listUnavailable");
        }

        if (string.Equals(source, "ハッシュを計算するファイルが選択されていません。", StringComparison.Ordinal))
        {
            return UiText.Get("palette.layer.archive.hashUnavailable");
        }

        if (string.Equals(source, "現在は実行できません。", StringComparison.Ordinal))
        {
            return UiText.Get("palette.status.notExecutable");
        }

        return source;
    }

    private static CommandPaletteSafetyInfo ResolveSafetyInfo(string commandId, CommandPaletteSafetyInfo? source)
    {
        if (source is null)
        {
            return new CommandPaletteSafetyInfo();
        }

        string? targetKind = source.TargetKindText switch
        {
            "マーク中" => UiText.Get("palette.safety.markedItems"),
            "現在選択" => UiText.Get("palette.safety.currentSelection"),
            _ => source.TargetKindText
        };
        string? targetCount = source.TargetCountText;
        if (!string.IsNullOrWhiteSpace(targetCount) && targetCount.EndsWith("件", StringComparison.Ordinal) &&
            int.TryParse(targetCount[..^1], out int count))
        {
            targetCount = UiText.Format("palette.safety.itemCount", count);
        }

        string? destination = string.Equals(source.DestinationOrOutputText, "現在ディレクトリ", StringComparison.Ordinal)
            ? UiText.Get("palette.safety.currentDirectory")
            : source.DestinationOrOutputText;

        string? impact = commandId switch
        {
            "file.copy" => UiText.Get("palette.safety.impact.fileCopy"),
            "file.move" => UiText.Get("palette.safety.impact.fileMove"),
            "file.copy.register" => UiText.Get("palette.safety.impact.fileCopyRegister"),
            "file.rename" => UiText.Get("palette.safety.impact.fileRename"),
            "file.delete" => UiText.Get("palette.safety.impact.fileDelete"),
            "clipboard.paste" => UiText.Get("palette.safety.impact.paste"),
            "browser.create_directory" => UiText.Get("palette.safety.impact.createDirectory"),
            "archive.pack" => UiText.Get("palette.safety.impact.archivePack"),
            "archive.unpack" => UiText.Get("palette.safety.impact.archiveUnpack"),
            _ => source.ImpactText
        };

        return source with
        {
            TargetKindText = targetKind,
            TargetCountText = targetCount,
            DestinationOrOutputText = destination,
            ImpactText = impact,
            ReasonText = ResolvePaletteStatus(source.ReasonText)
        };
    }

    private static string ResolvePaletteClassificationKey(string value)
    {
        return value switch
        {
            "機能" => "functions",
            "設定" => "settings",
            "管理" => "management",
            _ => value.ToLowerInvariant()
        };
    }

    private static void AddConfirmedCommand(
        CommandRegistry registry,
        IReadOnlyDictionary<string, CommandDefinition> definitions,
        ICollection<CommandLauncherCommand> commands,
        CommandPaletteSearchContext context,
        SelectionResult selectionSnapshot,
        string commandId,
        string title,
        string subtitle,
        string keywords,
        CommandPaletteActionKind actionKind,
        bool canExecute,
        string? nonExecutableMessage,
        CommandPaletteSafetyInfo safetyInfo)
    {
        TryAddCommand(registry, definitions, commandId, definition =>
        {
            bool available = canExecute && CommandBusyPolicy.CanExecute(
                definition.Id,
            CommandBusyPolicy.GetBehavior(definition.Id),
                context.IsFileOperationBusy,
                context.CanQueueTransferRequests,
                context.HasActiveTransferTasks);
            string? unavailableMessage = available
                ? null
                : context.IsFileOperationBusy && !context.HasActiveTransferTasks && canExecute
                    ? "ファイル操作中は実行できません。"
                    : nonExecutableMessage;

            commands.Add(CreateCommand(
                definition,
                "機能",
                "機能",
                title,
                subtitle,
                keywords,
                actionKind,
                () => context.ExecuteCommandFromUi(definition.Id, definition.Scope, "CommandPaletteFunctionalSearch", selectionSnapshot),
                context.ResolveKeyBindingText(definition.Id),
                canExecute ? CommandPaletteSafetyLevel.Confirm : CommandPaletteSafetyLevel.Unsupported,
                safetyInfo,
                () => available,
                unavailableMessage));
        });
    }

    private static IReadOnlyList<CommandLauncherCommand> RankAndFilter(
        IReadOnlyList<CommandLauncherCommand> source,
        string normalizedQuery,
        bool isEmptyQuery)
    {
        IEnumerable<CommandLauncherCommand> candidates = source
            .Where(command => command.SafetyLevel != CommandPaletteSafetyLevel.Deferred);

        if (!isEmptyQuery)
        {
            candidates = candidates
                .Select(command => (command, score: ScoreCandidate(command, normalizedQuery)))
                .Where(item => item.score >= 0)
                .OrderByDescending(item => item.score)
                .ThenBy(item => GetSafetyOrder(item.command.SafetyLevel))
                .ThenBy(item => GetGroupOrder(item.command.Group))
                .ThenBy(item => item.command.Title, StringComparer.OrdinalIgnoreCase)
                .Select(item =>
                {
                    item.command.Score = item.score;
                    return item.command;
                });
        }
        else
        {
            candidates = candidates
                .OrderByDescending(GetEmptyQueryBoost)
                .ThenBy(item => GetSafetyOrder(item.SafetyLevel))
                .ThenBy(item => GetGroupOrder(item.Group))
                .ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
                .Select(command =>
                {
                    command.Score = 0;
                    return command;
                });
        }

        return candidates.ToList();
    }

    private static int ScoreCandidate(CommandLauncherCommand command, string normalizedQuery)
    {
        if (string.IsNullOrWhiteSpace(normalizedQuery))
        {
            return 0;
        }

        string[] tokens = normalizedQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
        {
            return 0;
        }

        int total = 0;
        foreach (string token in tokens)
        {
            int best = -1;
            foreach ((string? value, int weight) in GetSearchFields(command))
            {
                int score = ScoreField(value, token, weight);
                if (score > best)
                {
                    best = score;
                }
            }

            if (best < 0)
            {
                return -1;
            }

            total += best;
        }

        return total;
    }

    private static IEnumerable<(string? Value, int Weight)> GetSearchFields(CommandLauncherCommand command)
    {
        yield return (command.Title, 600);
        yield return (command.DisplayName, 600);
        yield return (command.Keywords, 500);
        yield return (command.SearchText, 500);
        yield return (command.Subtitle, 320);
        yield return (command.SecondaryText, 320);
        yield return (command.Description, 180);
        yield return (command.Group, 240);
        yield return (command.Kind, 240);
        yield return (command.Category, 220);
        yield return (command.LayerKind, 160);
        yield return (command.LayerBadge, 140);
        yield return (command.SafetyInfo.TargetKindText, 200);
        yield return (command.SafetyInfo.TargetCountText, 180);
        yield return (command.SafetyInfo.RepresentativePath, 120);
        yield return (command.SafetyInfo.DestinationOrOutputText, 180);
        yield return (command.SafetyInfo.ImpactText, 160);
        yield return (command.SafetyInfo.ReasonText, 220);
        yield return (command.Id, 80);
    }

    private static int GetSafetyOrder(CommandPaletteSafetyLevel safetyLevel)
    {
        return safetyLevel switch
        {
            CommandPaletteSafetyLevel.Safe => 0,
            CommandPaletteSafetyLevel.Confirm => 1,
            CommandPaletteSafetyLevel.Unsupported => 2,
            CommandPaletteSafetyLevel.Deferred => 3,
            _ => 4
        };
    }

    private static int ScoreField(string? value, string token, int weight)
    {
        string normalizedValue = NormalizeText(value);
        if (string.IsNullOrWhiteSpace(normalizedValue))
        {
            return -1;
        }

        if (string.Equals(normalizedValue, token, StringComparison.OrdinalIgnoreCase))
        {
            return weight * 4;
        }

        if (normalizedValue.StartsWith(token, StringComparison.OrdinalIgnoreCase))
        {
            return weight * 3;
        }

        if (normalizedValue.Contains(token, StringComparison.OrdinalIgnoreCase))
        {
            return weight;
        }

        return -1;
    }

    private static int GetEmptyQueryBoost(CommandLauncherCommand command)
    {
        int boost = 0;
        if (!string.IsNullOrWhiteSpace(command.Subtitle))
        {
            boost += 1;
        }

        if (!string.IsNullOrWhiteSpace(command.Keywords))
        {
            boost += 1;
        }

        return boost;
    }

    private static int GetGroupOrder(string? group)
    {
        return group switch
        {
            "機能" => 0,
            "設定・管理" => 1,
            "Functions" => 0,
            "Settings" => 1,
            "Management" => 1,
            _ => 2
        };
    }

    private static void AddSectionIfAny(
        List<CommandPaletteSection> sections,
        string key,
        string title,
        IReadOnlyList<CommandLauncherCommand> commands,
        int visibleLimit,
        IReadOnlySet<string>? expandedSections)
    {
        if (commands.Count == 0)
        {
            return;
        }

        bool isExpanded = expandedSections != null && expandedSections.Contains(key);
        int limit = isExpanded ? commands.Count : visibleLimit;

        sections.Add(new CommandPaletteSection(key, title, commands.Take(limit).ToList(), commands.Count));
    }

    private static CommandDefinition? FindDefinition(IReadOnlyDictionary<string, CommandDefinition> definitions, string commandId)
    {
        return definitions.TryGetValue(commandId, out CommandDefinition? definition) ? definition : null;
    }

    private static void TryAddCommand(
        IReadOnlyDictionary<string, CommandDefinition> definitions,
        string commandId,
        Action<CommandDefinition> addAction)
    {
        if (definitions.TryGetValue(commandId, out CommandDefinition? definition))
        {
            addAction(definition);
        }
    }

    private static void TryAddCommand(
        CommandRegistry registry,
        IReadOnlyDictionary<string, CommandDefinition> definitions,
        string commandId,
        Action<CommandDefinition> addAction)
    {
        if (definitions.TryGetValue(commandId, out CommandDefinition? definition))
        {
            addAction(definition);
            return;
        }

        CommandDefinition? fallbackDefinition = registry.Find(commandId);
        if (fallbackDefinition is not null)
        {
            addAction(fallbackDefinition);
        }
    }

    private static string BuildSelectionTargetText(SelectionResult selection)
    {
        if (selection.Count <= 0)
        {
            return string.Empty;
        }

        return selection.Count == 1
            ? selection.FirstFileName ?? selection.FirstPath ?? string.Empty
            : $"{selection.Count}件";
    }

    private static string NormalizeText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        string normalized = text.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        var builder = new StringBuilder(normalized.Length);
        bool lastWasSpace = false;

        foreach (char ch in normalized)
        {
            char mapped = ch switch
            {
                '\\' or '/' or '-' or '_' or '.' or ':' or ';' or ',' or '|' or '(' or ')' or '[' or ']' or '{' or '}' or '+' or '=' => ' ',
                _ when char.IsWhiteSpace(ch) => ' ',
                _ => ch
            };

            if (mapped == ' ')
            {
                if (!lastWasSpace)
                {
                    builder.Append(' ');
                    lastWasSpace = true;
                }

                continue;
            }

            builder.Append(mapped);
            lastWasSpace = false;
        }

        return builder.ToString().Trim();
    }
}
