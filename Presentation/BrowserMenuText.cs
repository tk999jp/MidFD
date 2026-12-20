using System.Collections.Generic;
using System.Windows.Forms;
using MidFD.Services;

namespace MidFD.Presentation;

internal static class BrowserMenuText
{
    private static readonly IReadOnlyDictionary<string, string> KeysByJapaneseText = new Dictionary<string, string>(System.StringComparer.Ordinal)
    {
        ["ファイル(&F)"] = "menu.file.title",
        ["開く(&O)"] = "menu.file.open",
        ["マークしたファイルを既定アプリで開く(&B)"] = "menu.file.openMarked",
        ["属性変更(&A)"] = "menu.file.changeAttributes",
        ["コピー(&C)"] = "menu.file.copy",
        ["移動(&M)"] = "menu.file.move",
        ["コピー・移動管理(&Q)..."] = "menu.file.transferQueue",
        ["コピー・移動履歴"] = "menu.file.transferHistory",
        ["名前変更(&R)"] = "menu.file.rename",
        ["削除(&D)"] = "menu.file.delete",
        ["MidFD管理ゴミ箱を空にする(&T)"] = "menu.file.emptyManagedTrash",
        ["MidFD管理ゴミ箱を確認(&G)..."] = "menu.file.reviewManagedTrash",
        ["新規フォルダ(&K)"] = "menu.file.newFolder",
        ["新規ファイル(&N)"] = "menu.file.newFile",
        ["終了(&X)"] = "menu.file.exit",
        ["表示(&V)"] = "menu.view.title",
        ["ソート(&S)"] = "menu.view.sort",
        ["フィルタ...(&F)"] = "menu.view.filter",
        ["検索...(&S)"] = "menu.view.search",
        ["現在のフィルタを解除"] = "menu.view.clearFilter",
        ["一覧表示"] = "menu.view.listDisplay",
        ["ファイル名のみ"] = "menu.view.nameOnly",
        ["サイズ"] = "menu.view.size",
        ["サイズ・更新日時"] = "menu.view.sizeAndDate",
        ["拡張子整列"] = "menu.view.alignExtension",
        ["現在ディレクトリを再読込(&R)"] = "menu.view.reload",
        ["内蔵Viewer / 内容プレビュー(&P)"] = "menu.view.preview",
        ["Logdisk(&L)"] = "menu.view.logdisk",
        ["配色設定...(&A)"] = "menu.view.colors",
        ["移動(&G)"] = "menu.navigate.title",
        ["親へ(&U)"] = "menu.navigate.parent",
        ["ルートへ(&R)"] = "menu.navigate.root",
        ["エクスプローラーで開く(&X)"] = "menu.navigate.explorer",
        ["ディレクトリ履歴: 戻る(&A)"] = "menu.navigate.directoryBack",
        ["ディレクトリ履歴: 進む(&D)"] = "menu.navigate.directoryForward",
        ["タブ履歴: 戻る(&H)"] = "menu.navigate.tabBack",
        ["タブ履歴: 進む(&J)"] = "menu.navigate.tabForward",
        ["タブ移動履歴..."] = "menu.navigate.tabHistory",
        ["新しいタブを作る(&N)"] = "menu.navigate.newTab",
        ["現在のタブを固定(&K)"] = "menu.navigate.lockTab",
        ["現在のタブ固定を解除(&K)"] = "menu.navigate.unlockTab",
        ["現在のタブを ReadOnly にする(&Y)"] = "menu.navigate.makeTabReadOnly",
        ["現在のタブの ReadOnly を解除(&Y)"] = "menu.navigate.makeTabWritable",
        ["次のタブへ(&X)"] = "menu.navigate.nextTab",
        ["前のタブへ(&P)"] = "menu.navigate.previousTab",
        ["現在のタブを閉じる(&W)"] = "menu.navigate.closeTab",
        ["ツール(&T)"] = "menu.tools.title",
        ["圧縮(&P)"] = "menu.tools.compress",
        ["解凍(&U)"] = "menu.tools.extract",
        ["ここに展開"] = "menu.tools.sevenZip.extractHere",
        ["7-Zip File Manager で開く"] = "menu.tools.sevenZip.openFileManager",
        ["すべて (*)"] = "menu.tools.sevenZip.hashAll",
        ["圧縮..."] = "menu.tools.sevenZip.compress",
        ["解凍..."] = "menu.tools.sevenZip.extract",
        ["フォルダーごとに圧縮..."] = "menu.tools.sevenZip.compressEachFolder",
        ["既存アーカイブに追加..."] = "menu.tools.sevenZip.addToArchive",
        ["外部エディタで開く(&E)"] = "menu.tools.externalEditor",
        ["外部 Diff (2件比較専用)(&D)"] = "menu.tools.externalDiff",
        ["PowerShellをここで開く(&P)"] = "menu.tools.openPowerShell",
        ["フルパスをコピー(&Y)"] = "menu.tools.copyFullPath",
        ["マーク一覧 / スロット(&M)"] = "menu.tools.markSlots",
        ["Workspace スナップショット...(&W)"] = "menu.tools.workspaceSnapshots",
        ["MidFD管理ゴミ箱(&T)..."] = "menu.tools.managedTrash",
        ["情報(&I)..."] = "menu.tools.systemInformation",
        ["設定(&O)"] = "menu.tools.settings",
        ["ヘルプ(&H)"] = "menu.help.title",
        ["主なキー操作ヒント(&K)"] = "menu.help.keyHints",
        ["コマンド一覧(&C)..."] = "menu.help.commandList",
        ["バージョン情報(&A)"] = "menu.help.about",
        ["タブ表示位置"] = "menu.view.tabLayout",
        ["横型"] = "menu.view.tabLayoutHorizontal",
        ["縦側"] = "menu.view.tabLayoutVertical",
        ["お気に入り(&A)"] = "menu.favorites.title",
        ["戻る・進む・上へ・更新ボタンを非表示にする"] = "menu.toolbar.hideNavigation",
        ["←戻る"] = "menu.navigation.back",
        ["→進む"] = "menu.navigation.forward",
        ["↑上へ"] = "menu.navigation.parent",
        ["↻更新"] = "menu.navigation.reload",
        ["戻る (Alt+Left)"] = "menu.navigation.backTooltip",
        ["進む (Alt+Right)"] = "menu.navigation.forwardTooltip",
        ["親フォルダへ (Backspace / Alt+Up)"] = "menu.navigation.parentTooltip",
        ["再読込 (Ctrl+R / F5)"] = "menu.navigation.reloadTooltip"
    };

    internal static IReadOnlyCollection<string> ResourceKeys => KeysByJapaneseText.Values.Distinct(StringComparer.Ordinal).ToArray();

    public static string Translate(string text)
    {
        return KeysByJapaneseText.TryGetValue(text, out string? key)
            ? UiText.Get(key)
            : text;
    }

    public static void TranslateTree(ToolStripItemCollection items)
    {
        foreach (ToolStripItem item in items)
        {
            item.Text = Translate(item.Text);
            if (!string.IsNullOrWhiteSpace(item.ToolTipText))
            {
                item.ToolTipText = Translate(item.ToolTipText);
            }

            if (item is ToolStripDropDownItem dropDownItem)
            {
                TranslateTree(dropDownItem.DropDownItems);
            }
        }
    }
}
