# 使い方ガイド

[English](en/USER_GUIDE.md) · [トップ](../README.md)

MidFDは、FDライクな操作感を参考にしつつ、現在のWindows環境向けに設計した軽量ファイラーです。

この文書では、初回セットアップ、Browser操作、Mark／MarkSlot、ファイル操作、圧縮、Viewer、設定管理を説明します。詳しいキー一覧は [KEYBINDINGS.md](KEYBINDINGS.md) を参照してください。

## 導入・更新

配布形式、必要Runtime、旧版更新、バックアップ、アンインストールは [INSTALL.md](INSTALL.md) を参照してください。

## 初回起動

初めて起動すると「MidFD 初回セットアップ」を表示します。

新規設定の初期ウィンドウは1280×800を基本とし、画面の作業領域に合わせて縮小します。既存の保存済みサイズと復元設定は維持されます。新規設定ではツールバーとFunctionバーを表示します。フォントの詳細設定は通常の設定画面で行います。

![初回セットアップ](images/screenshot-first-setup-tabs.png)

「表示」ではタブ表示を「縦型（推奨）」または「横型」から選べます。縦型は左側にcategory／tabを並べ、横型は従来どおり上部にcategory／tabを表示します。どちらのmodeでもtab／category機能を利用できます。

### 機能範囲

| 選択 | 主な内容 |
|---|---|
| 基本機能のみ | 閲覧、コピー、移動、名前変更、Mark、標準キー操作、内蔵Viewer |
| 便利機能まで使う（推奨） | 基本機能＋前回状態復元、mouse gesture、Functionバー説明、パンくず表示、Drag ZIP、テキストをファイルとして貼り付け |
| すべての機能を使う | 便利機能＋Workspace Snapshot（Fullで既定有効、個別override可）、MarkSlot集合演算／Backup Transfer、Image Quantization、SVG Clipboard、Command PaletteのFavorite／Recent利用情報保存、MidFD管理ゴミ箱、ZIP manifest同梱 |

各項目は個別に変更できます。既知の組み合わせと一致しない場合は「個別設定」と表示されます。

Browserの動画Enter／Ctrl+Enterは機能範囲presetにかかわらず内蔵MidPlayerで再生します。Vは内容probeによる明示Previewで、通常動画はBinary表示です。ZはWindowsの関連付けで開きます。BrowserのEnterは対応する音楽・MIDI・CUEを内蔵MidPlayerで開きます。内蔵対象外の対応音声（OGG／Opus等）はEnterでWindowsの関連付けを使います。音声のCtrl+Enterは未割当です。

Command Paletteの基本検索・実行はどの機能範囲でも利用できます。機能範囲で切り替わるのはFavorite／Recent利用情報の保存です。

### 操作方式・配色

操作方式は「MidFD標準」または「FD／WinFD互換」から選びます。

配色が「既定色」の場合は、操作方式に応じた既定配色を使用します。「MidFD標準」「FD／WinFD互換」「Green」などの配色プリセットを明示選択した場合は、操作方式を変更しても選択した配色を維持します。

### インクリメンタルサーチ

初回／基本セットアップで「@ キー」または「Shift＋英字」を選びます。操作方式とは独立しています。由来と設定方法は [PROFILES.md](PROFILES.md)、具体的な操作はこの文書の「インクリメンタルサーチの操作」を参照してください。

### 外部アプリ

7-Zip、外部editorを指定できます。未設定でも基本操作は可能で、自動探索または既存fallbackを使用します。

### 後から開き直す

設定画面の「全般 → 基本設定」から「MidFD 基本セットアップ」を再表示できます。

- 再表示時は保存済みのタブ表示を含む現在値を表示します。
- ［設定画面へ反映］: 外側の設定UIへ値を反映
- ［適用］／［OK］: 永続保存
- ［キャンセル］: 外側UIと保存済み設定を変更しない

詳しくは [PROFILES.md](PROFILES.md) を参照してください。

## Browser画面

Browser画面では、ファイルやフォルダを選択し、Mark、コピー、移動、削除、圧縮などを実行します。

![MidFD Browser（日本語UI）](images/screenshot-browser-ja.png)

### 基本操作

| 操作 | キー |
|---|---|
| 選択移動 | ↑ / ↓ / ← / → |
| ページ移動 | PageUp / PageDown |
| 開く（対象別open） | Enter |
| 明示Preview | V |
| OSの関連付け／Explorerで開く | Z |
| コマンド実行Dialog | X |
| コマンド実行Dialog（FD／WinFD互換） | F2 |
| 親directory | Backspace / Alt+↑ |
| ディレクトリ履歴を戻る／進む | Alt+← / Alt+→ |
| タブ履歴を戻る／進む | Alt+Shift+Left / Alt+Shift+Right |
| QuickAccess | Q |
| Logdsk | L |
| パス入力 | Ctrl+L |
| 再読込 | Ctrl+R / Shift+R |
| 設定 | O |
| Command Palette | Ctrl+Shift+P |

Enterは`..`で親directoryへ移動し、directoryはMidFD内で開き、fileは対象別openを行います。有効登録かつ検査済みSusie plugin metadataが拡張子を示す画像は、内蔵MidPlayerで開きます。Ctrl+Enterなら固定ONで開き、PreviewFollow中はBrowserの画像選択に追従します。Vは明示Preview、XはCommand・Arguments・Working Directoryを指定するコマンド実行Dialogです。Working Directoryを空欄にすると現在のBrowser directoryを使います。ZはfileをOSの関連付けで、directoryをExplorerで開きます。ファイル一覧のdouble-clickはfileをOS既定openしますが、directoryはMidFD内で開くため、Zとはdirectoryの結果が異なります。

Susie pluginの登録、bitness別runtime、拡張子ごとのdecoder選択は[PROFILES.md](PROFILES.md)の「Susie画像decoder」を参照してください。

単一fileのContextMenuから「プログラムから開く...」を選ぶと、Windowsのアプリ選択画面で起動先を選べます。

ContextMenuの空白部分にある「新規作成」には、設定の「ファイル操作」→「新規作成の拡張子...」で追加・並べ替えた拡張子が表示されます。項目を選ぶと空のfileを作成します。file内容のtemplateを設定する機能ではありません。

「移動 -> タブ移動履歴...」では、タブ履歴のBack／現在／Forwardを一覧で確認できます。BackまたはForwardの項目をEnter／DoubleClickで選ぶと、その履歴位置へ直接移動します。これはAlt+Shift+Left／Rightと同じruntime-onlyの履歴を使い、カテゴリをまたいで移動できます。表示されるpathは過去訪問時のsnapshotではなく、対象Tabが現在保持しているstateです。

## パス表示と移動

### パンくず表示

設定でパンくず表示を有効にすると、現在pathを階層ごとのbuttonとして表示します。各segmentを選択して上位directoryへ移動できます。

直接入力へ切り替えた場合は、path文字列を編集して移動できます。

![パンくず表示と縦型タブ](images/screenshot-vertical-tabs.png)

### 環境変数

パス入力では、Windowsの環境変数を展開します。

```text
%TEMP%
%USERPROFILE%\Downloads
```

引用符やbacktickで囲まれたpathも取り込めます。

### UNCパス

パス入力（Ctrl+L）に `\\server` のようにサーバー名だけを指定すると、共有フォルダーの一覧を非同期で取得します。結果から共有をEnterで開くか、新しいタブで開けます。取得できない場合は状態表示を確認し、必要に応じてReloadしてください。サーバールートは共有一覧であり、通常のファイル保存先ではありません。作成、コピー・移動、圧縮、D&D等は共有を開いてから行います。共有一覧は名前による絞り込みを利用できます。

UNC pathではUsed／Free情報を同期取得せず、操作が落ち着いてからbackgroundで取得します。取得中または取得不能時はplaceholderのままになる場合があります。

### ディレクトリ履歴

Logdsk（L／F9）とコピー・移動先入力では、入力欄の上下キーで履歴候補を選択できます。ドロップダウンからの選択とも連動し、移動・転送はEnter／実行で確定します。

## 表示

設定の「表示」では、一覧表示mode、date形式、size形式、fontなどを変更できます。

一覧表示modeは「ファイル名のみ」「サイズ」「サイズ・更新日時」「拡張子整列」から選べます。「拡張子整列」は同じ表示列のfileで拡張子の開始位置を揃える表示専用modeです。file名、sort、selection、Mark、file operationの対象は変わりません。Standard profileではCtrl+4またはCtrl+NumPad4でも切り替えられます。FDCompatible profileではこれらのキーでDrive Dへ移動します。「拡張子を表示」をOFFにすると拡張子は表示されません。

### size形式

- HumanReadable
- KB／MB
- Bytes

`Bytes` は実byte数を表示します。桁数が多い場合は3桁区切りを使用します。

テキストpreviewはUTF-16 LE／BE等に対応し、CP932（WindowsのShift_JIS）の厳密判定でText／Binaryの誤分類を抑えます。内容検索の文字コード選択とは別の処理です。

## Mark

MidFDでは、複数項目をMarkしてまとめて操作できます。

| 操作 | キー |
|---|---|
| Mark切り替え | Space / Insert |
| fileのみ全選択／解除 | Home |
| directoryを含む全選択／解除 | End / Ctrl+A |
| mouseで切り替え | Ctrl+左click |
| 範囲Mark | Shift+左click |
| MarkSlot | Ctrl+M |

大量folderでは一覧がページ分割される場合がありますが、全選択は現在表示ページだけでなく、読み込み済みの現在dataset全体を対象にします。

コピー、移動、圧縮、解凍などの後も、実体が残っているMarkは維持されます。削除または移動済みで存在しない項目は結果に応じて除外されます。cancel／error時は元のMarkを維持します。

Mark数と合計sizeは操作直後に更新され、Mark解除やdirectory移動後に残留表示が出ないよう補正されます。

## MarkSlot

MarkSlotは、現在Markを名前付きslotへ保存し、後から復元・管理する機能です。

### 通常画面

`Ctrl+M`で開きます。

- slotを選び、現在タブのMarkを保存できます。
- 選択slotから現在のMarkへ復元できます。
- 「管理...」の「保存範囲」から、現在カテゴリ全タブまたはWorkspace全体のMarkを選択slotへ保存できます。これらのscope保存は通常機能です。

保存または復元後は、keyboard中心でBrowserへ戻れるよう画面遷移を整理しています。

### 管理画面

管理画面ではslot一覧と内容を確認し、slotのrename／deleteや保存済みmark項目の管理ができます。現在カテゴリ／Workspaceのscope保存も利用できます。

### Full限定機能

機能範囲が「すべての機能を使う (Full)」の場合、以下を利用できます。
- **集合演算 (Set Operations)**: OR（和集合）、AND（積集合）、A-B、B-A、XORを選択し、プレビュー後に結果を現在タブへ適用するか指定スロットへ保存
- **Backup Transfer**: 選択slotまたは全slotをJSONへimport／export

## フィルタ / 検索

Fは現在の一覧を絞り込むFilter、Ctrl+FまたはF7は現在のBrowser tabをrootとして配下を再帰検索するSearchを開きます。FilterとSearchは別pageで、条件のdraftを共有しません。Ctrl+Gは既定未割当です。

### 使い分け

| やりたいこと | 開き方 | 対象 | Search content |
|---|---|---|---|
| 今見えている一覧を絞る | `F` | 現在の一覧 | - |
| 配下からfile／folder名を探す | `Ctrl+F` / `F7` | 現在tab配下を再帰 | 空 |
| 配下fileの中身を探す | `Ctrl+F` / `F7` | 現在tab配下のfileを再帰 | 検索文字列を入力 |

Filterはfilesystemを再帰検索しません。Searchの検索rootは現在のBrowser tabです。内容検索では、必要に応じてfilename条件も併用できます。

### 基本的な検索手順

1. `Ctrl+F`または`F7`でSearchを開きます。
2. 名前検索ではfilename条件を指定し、content欄を空にします。
3. 内容検索ではcontent欄へ検索文字列を入力します。必要ならfilename条件も指定します。
4. 必要に応じて拡張子、更新日時、Git条件などを指定します。
5. `Enter`で検索を開始します。
6. 結果から対象を確認またはPreviewします。内容検索ではfile、ヒット数、行、列、内容を一覧で確認できます。

内容検索用ripgrep 15.2.0は配布packageに同梱されているため、通常は別途導入する必要はありません。実際に使用したengineとversionは検索結果画面に表示されます。

Search pageはfilenameに初期focusし、`Tab`でcontentへ移動します。`Alt+F`はFilter filename、`Alt+S`はSearch filename、`Alt+C`はSearch content、`Alt+N`はactive pageのfilename、`Alt+E`はactive pageの対象拡張子欄へfocusします。`Enter`でactive pageを実行し、`Esc`でdialogを閉じます。

設定の「入力割り当て」には「機能別」「キー別」「ファンクションキー/バー」「マウスジェスチャー」の各viewがあります。キー別で「キーを追加」を選ぶと、先に追加する通常キーを押し、続けて割り当てる機能を選択します。機能選択は機能別viewと同じカテゴリ・表示順でグループ化されます。追加中のDelete／Backspaceはキー入力として扱い、Escでキャンセルします。選択keyの機能変更・解除・既定復元もでき、変更は機能別viewへすぐ反映されます。他のアプリが使うグローバルショートカットと競合する場合があり、競合時はMidFDまたは他アプリ側のキー設定を変更してください。

### モードと条件
- **フィルタ**: 現在タブの一覧を名前・詳細条件で絞り込みます。名前の正規表現にも対応します。通常Browser状態のEscで名前・詳細条件を解除します。
- **検索**: 名前欄と詳細条件で配下のfile／folderを再帰検索します。既定は大文字小文字を区別せず、必要に応じて区別できます。部分一致、wildcard、正規表現に対応します。
- Search pageのcontent欄が空なら名前検索、文字列があれば配下fileの内容検索になります。Search Regex checkboxは1つで、入力済みfilename/contentの両方へ適用します。filenameとcontentの大文字小文字指定は独立しています。
- 内容検索の文字コードはAuto／UTF-8／Shift_JIS／UTF-16 LE／UTF-16 BE／Windows-1252／Windows-1251／GBK／GB18030／Big5／CP949から選びます。AutoはUTF-8とBOM付きUTF-16を扱い、Shift_JIS等のレガシー文字コードの自動推定はしません。再検索時も選択を引き継ぎます。正規表現はPCRE2を使用せず、先読み・後読み・後方参照には対応しません。
- 同梱ripgrep、PATH上のripgrep、内蔵検索の順に使用します。
- 拡張子、更新日時、Git条件はフィルタと検索pageごとに入力できます。対象拡張子は`cs, md, txt`のカンマ区切りを推奨します。既存のカンマ、セミコロン、空白、tab、改行区切りも受け付けます。

### 検索結果の確認
- 検索開始直後にMainForm内へ一時検索surfaceを開き、走査件数、結果／ファイル数、ヒット数、スキップ数、現在のpathを更新します。全体件数の事前走査は行いません。内容検索は検索中から結果を順次表示し、名前検索は完了後に結果一覧を表示します。結果の到着順は保証しません。
- 進捗はcompact ringとcountを表示し、current pathは別行でellipsisします。割合・ETAは表示しません。検索が停止／完了／失敗した場合と結果surfaceが非表示の場合はring animationを停止します。
- 一時検索surfaceはfilesystem Browser tabではなく、workspace／session restore／closed-tab historyへ保存しません。縦型では検索元Browser tabのchild、横型では検索元tabの直後へ表示します。検索sessionは同時に1つで、新しい検索は既存sessionを置き換えます。
- 名前検索は1項目1行、内容検索は1ファイル1行です。結果数／ファイル数・ヒット数とスキップ数を表示します。
- ↑/↓で結果を選び、PageUp/PageDown、Home/Endで移動します。0件でも検索結果surfaceに該当なしの文と0件数を表示し、Browserへ戻らず、Enter/Ctrl+Enterは何も開きません。Ctrl+FまたはF7ですぐ再検索でき、criteriaと検索元rootを引き継ぎます。検索結果childを選ぶと選択行・内容hit・一覧位置を保ったまま結果へ戻ります。結果一覧のEscで検索sessionを閉じ、検索元Browser tabへ戻ります。
- 名前検索結果のEnter「ブラウザ表示」はsession内の確認用Browser tabを1個だけ再利用し、対象fileの親folderを表示して選択します。Ctrl+Enterは結果ごとに新しい通常Browser tabを追加します。folder結果は親folderを表示してfolder自体を選択します。確認後にEscを押すと同じ検索結果childへ戻り、選択行・filterを保ちます。検索元Browser tabと他tabのpath・selection・mark・navigation historyは変わりません。
- 内容検索のEnter「プレビュー」は再利用する確認tab、Ctrl+Enterは新しい通常tabをbacking BrowserとしてPreviewを開き、該当行へ移動します。検索時に指定した文字コード（`Auto` 指定時のUTF-8／UTF-16 BOM判定を含む）は当該プレビューへ引き継がれ、通常Viewerの既定設定は変更しません。LargeTextはfull line indexとscroll rangeを反映してからexact hit行へ移動します。ViewerのEnter／Escで検索結果childへ戻り、選択file・hit・filterを維持します。通常TextとLargeTextは検索位置を示し、MarkdownはRaw source表示へ切り替えて行を示します。binary／行Preview非対応形式は既存のPreview表示を維持します。検索sessionを閉じても確認tabと追加tabは通常Browser tabとして残ります。
- 通常BrowserからVでPreviewした場合、ViewerのEnter／Escは従来どおりBrowserへ戻ります。対象消失や起動失敗は検索結果surfaceのstatusへ表示します。
- 内容検索は←/→で同じfile内のhitを移動します。行・列・内容とhit位置を確認でき、別fileへ移動すると先頭hitに戻ります。
- Grep結果で`E`を実行すると選択中hitを設定外部Editorで開き、設定済みtemplateへfile／行／列を渡します。templateが空欄、Editorが未設定または見つからない場合は既存どおりfileだけを開きます。名前検索、通常Browser／Viewerの`E`、一覧出力にはhit用templateを適用しません。
- 外部Editor設定で対応する実行fileを選ぶと、次のGrep用templateを提案します。手動templateは保持され、空欄のままにすることもできます。「推奨引数を適用」は明示的に適用します。

| 実行file名 | 推奨引数 |
|---|---|
| `MidEditor.exe` | `--open "{file}" --line {line} --column {column}` |
| `Code.exe` | `--goto "{file}:{line}:{column}"` |
| `notepad++.exe` | `-n{line} -c{column} "{file}"` |
| `subl.exe` | `"{file}:{line}:{column}"` |
| `sakura.exe` | `-Y={line} -X={column} "{file}"` |
| `Mery.exe` | `/l {line} /cl {column} "{file}"` |
| `Hidemaru.exe` | `/jw{line},{column} "{file}"` |
| `xyzzy.exe`／`xyzzycli.exe` | `"{file}" -g {line} -c {column}` |

対応する8 Editor／9 executable名の候補です（xyzzyは`xyzzy.exe`と`xyzzycli.exe`）。秀丸はMidFDの1-based UTF-16列に合わせて`/jw`を使います。Notepad++の表記は現行CLI資料に基づき、旧版互換性は保証しません。Editorごとに列の扱い・対応versionが異なる場合があります。MidFDから確認できるのは引数を渡したことまでで、実際のcaret移動は各Editorで確認してください。
- 非0件の完了後はCtrl+Fで結果filterへfocusします。0件ならCtrl+FでSearch dialogを再表示します。F7はいつでもSearch dialogをcriteria引継ぎで再表示します。名前検索はrelative path/name、内容検索はrelative path/nameまたはhit行の文字列をcase-insensitive部分一致で絞ります。path一致fileはそのfileの全hitを表示し、hit行一致では一致hitだけを表示します。filterは完了snapshot内だけで処理し、filesystemを再検索しません。clearすると選択位置を可能な範囲で復元し、filter中も表示件数と選択位置を示します。filter欄のEnterは一覧へ戻り、Escはfilterをclearして一覧へ戻ります。結果一覧のEscは検索tabを閉じます。
- MainForm Function Barの**Output**または`Ctrl+Shift+O`を実行すると、通常完了後はfilter前の全snapshotをUTF-8 BOMなしの一時fileへ出力し、設定済み外部Editorで開きます。partial終端snapshotでは受理済みhitと不完全理由を出力し、record除外がある場合は除外件数も出力します。record除外による0件のpartial snapshotも除外情報を書き出せます。Editor未設定時は既存方針でnotepadを使用します。名前検索はfull path、内容検索は `fullPath:line:column:lineText` 形式です。
- 内容検索中も到着済みhitをEnter／Ctrl+EnterでPreviewでき、検索は継続します。ViewerのEnter／Escで選択fileとhitを保った結果一覧へ戻ります。結果Filterと一覧出力は通常完了またはpartial終端snapshot確定後に利用できます。
- 大量結果はvirtual一覧で表示します。結果件数の打切りやpaginationはありません。

### インクリメンタルサーチの操作

FD系の @ キー検索と卓駆★を意識した Shift＋英字検索が由来です。検索方式は操作Profileとは独立し、卓駆★の全操作との互換性を意味しません。 設定の「操作 → 検索・入力」で選択できます。

「@ キー」方式ではBrowser一覧focus時に`@`を押すとインクリメンタルサーチを開始し（ヘッダー下端の境界罫線上に検索状態を表示）、続いて入力した複数文字（英数字・記号・空白含む）で現在一覧を前方一致検索します。同じ文字を連続入力すると一致する項目を順番に巡回し、`Backspace`で1文字戻せます。`..`は対象外で、Filter・並び順・Markは変わりません。空の待機中は時間制限がなく、1文字以上入力した後は最終入力（`Backspace`含む）から約3秒で自動終了します。検索中の`Enter`・`Esc`は検索だけを終了します。

「Shift＋英字」方式ではBrowser一覧にフォーカスがある状態でShift+A〜Zを入力して前方一致・巡回検索し、Shiftを離すと検索を終了します。約1秒以上間隔が空くと次の入力で検索文字列をやり直します。@ は検索優先（Shift: 検索）と通常コマンド優先（Shift: コマンド）を切り替え、次の @ まで保持します。JIS配列・US配列・AltGrを含むキーボードレイアウトを問わず `@` の入力に対応します。この方式の @ は検索開始キーではありません。Shift+Tなどは通常コマンド優先時に元の割り当てで動作します。メニュー等の別入口は維持されます。再帰検索はCtrl+F / F7を使用します。

Shift＋英字方式は起動時・検索方式変更時に検索優先から始まります。検索終了、Shift解放、タブやフォーカスの移動では優先状態を初期化しません。Viewer・入力欄等では固有の操作が優先されます。

## 一括リネーム (Batch Rename)

複数項目を選択またはMarkした状態で R（名前変更）を押すと、一括リネームダイアログが起動します（単一項目の場合は通常リネーム）。

### リネーム方式
- **1件ずつ確認**: 項目ごとに新しい名前を入力しながら順次変更
- **テンプレート一括リネーム**:
  - $F: 元のファイル名（拡張子なし）
  - $E: 拡張子
  - $D: 親フォルダ名
  - `$N`: 連番（ダイアログで設定した桁数を使用）
  - `$<digits>N`: 桁数を指定した連番（例: `$3N` は3桁でゼロ埋め）
- **正規表現置換**:
  - 検索パターンと置換パターンを指定
  - 大文字小文字の区別 (IgnoreCase)、複数行 (Multiline)、全置換 (Global) を制御可能

### プレビューとUndo
- 変更前後のファイル名一覧がリアルタイムにプレビュー表示されます。
- プレビューを確認し、［OK］で確定すると一括で名前が変更されます。
- 一括リネームが正常に完了したバッチは、直後であれば Ctrl+Z（元に戻す）で一括復元できます。

## コピー・移動・削除

### 対象

Markがある場合はMark対象を優先し、Markがない場合は現在選択項目を使用します。

### Copy／Move

C／M（CopyのF3等も同じ経路）は、対象一覧と宛先を確認して即時転送します。対象一覧で複数選択・Ctrl+Aを使い、Deleteまたは右クリック「選択を除外」で対象から外せます。実ファイルやBrowserのMarkは変更しません。宛先は入力、参照、履歴、QuickAccessから指定できます。未確定DialogのEscは入力だけを破棄します。

- 同名directoryがある場合は、既存契約に従ってmergeします。
- 異なるdrive間のMoveは、destination側へのcopyが成立した後にsourceを削除します。
- source削除に失敗した場合は完全成功扱いにせず、結果を表示します。

### コピー・移動管理（転送Manager）

Shift+T（既定割当）、Browser右クリック、またはManagerの新規登録から利用します。Shift＋英字方式で検索優先の場合は @ で通常コマンド優先に切り替えて Shift+T を使うか、メニューから開いてください。

1. Browser右クリックの「コピー・移動を予約...」、Managerの新規登録、Managerへのファイル／フォルダーのD&Dから登録します。宛先未設定でも登録できます。空白部へのdropは新規登録、既存登録行へのdropは対象追加です。登録だけでは開始しません。
2. タスクタブから選択した登録を実行します。登録編集の宛先欄で有効なパスを入力してEnterを押すと、その1件を実行します（補完候補表示中を除く）。参照、QuickAccess、宛先欄からのフォーカス移動は宛先の確定だけです。登録の削除・対象除外は実ファイルを削除しません。
3. 転送中のEscは安全停止を要求し、停止後に中止／続行を確認します。確認中のEscは続行です。明示停止は残作業を保持し、中止とは異なります。登録編集のEscは確定済み登録を保持して戻ります。BrowserのFilter／Mark解除や入力欄固有のEscが優先されます。
4. 履歴タブで成立数、処理済み数、失敗・中止等の結果を確認します。通常C／Mの結果も履歴へ表示されます。

通常C／Mは管理登録を作らず、管理転送を安全境界で一時停止して優先実行し、終端後に残作業を自動再開します。進捗画面の「詳細」またはShift+Tで同じ転送状態のManagerを表示できます。画面退避は転送終了ではありません。再起動後の自動再実行はありません。Undo／Redoは実際に成立した新規コピー・移動を扱い、部分成功時も成立済み分だけが対象です。上書き前の内容、未成立・スキップ分は復元対象になりません。

![コピー・移動管理（転送Manager）](images/screenshot-transfer-registration.png)

### 属性／日時変更

属性／日時変更画面では、日時を年・月・日・時・分・秒の数値segmentで入力できます。入力後は次のfieldへ移動でき、calendarから日付を選択することもできます。

### symlink／junction

symlinkやjunctionをコピー／移動する場合、リンク先の実体へ再帰せず、リンク自体を同種のリンクとして再作成します。

リンク作成に権限が必要な場合だけ、専用helperのUAC確認を表示します。MidFD本体を常時管理者実行する必要はありません。

### 削除確認

現在directory外のMarkを含む削除では、確認Dialogに対象範囲の警告を表示し、通常のYではなく `Alt+Y` を要求します。

完全削除で複数項目を対象にする場合も、強い確認として `Alt+Y` を使用します。これは確認Dialog内の操作であり、Browser上のRedo shortcutとは別contextです。

## Windowsシェル連携

通常フォルダー内の項目・空白部分を右クリックすると、Windows標準シェルメニューとMidFDの操作をまとめて利用できます。既定では「MidFDメニュー」に独自機能を集約します。設定「操作 → 検索・入力」の「MidFDをサブメニュー化」をOFFにすると、MidFD固有項目をメニュー上部に展開します。

Windowsの「送る（SendTo）」、利用可能なシェル拡張、MidFDの外部連携を利用できます。Windows Shell・外部拡張由来の項目はOS側の表示言語に従います。MidFD独自項目（`MidFDメニュー(M)`／`MidFD Menu(M)`等）はMidFDの表示言語に従います。「ショートカットを作成」は選択対象への .lnk を現在のフォルダーに作成します。UNCサーバールート、読取専用、処理中、異なる親フォルダーにまたがるMark等ではWindows側の拡張や一部操作が利用できない場合があります。

![Windowsシェル連携メニュー](images/screenshot-shell-context-menu.png)

## MidFD管理ゴミ箱

通常削除の既定はWindows標準ごみ箱です。UseMidFdManagedTrash=trueに設定し、MidFD管理ゴミ箱が利用可能な場合だけ、削除した項目を削除元と同じvolume／shareの `.midfd-trash` へ退避します。Windows標準ごみ箱とは別に管理されます。
MidFD管理ゴミ箱を使った削除はMidFDの削除Undo/Redo対象です。Windows標準ごみ箱を使う通常削除では、MidFD独自の削除Undo/Redoを保証しません。

### 管理画面

ファイルメニューまたは設定画面から「MidFD管理ゴミ箱の確認・管理」を開けます。

主な操作:

- 選択復元
- 選択完全削除
- すべて空にする
- 欠損record掃除
- 一覧更新

一覧には元path、退避path、削除日時、期限、残り日数、size、利用可否を表示します。

起動時に既存のゴミ箱実体を別の場所へ自動移動しません。recordのpathと実体を確認し、対象が `.midfd-trash` 内にある場合だけ復元・削除します。

## 圧縮・解凍

### 通常の圧縮画面

設定の「外部連携」で次から選べます。

| mode | 動作 |
|---|---|
| 自動 | 7-Zip標準Dialogを優先し、利用できない場合はMidFD簡易Dialogへfallback |
| 7-Zip標準Dialog | `7zG.exe` を使用。利用不能時は理由を表示して停止 |
| MidFD簡易Dialog | MidFD従来の圧縮画面を使用 |

7-Zip標準Dialogは、`7zG.exe` が存在し、対象pathとcommand line長が利用可能な場合に使用します。7-Zip等の圧縮・解凍が失敗した場合は、現在のUI言語に合わせた概要とともに終了コードおよびエラー詳細を表示します。

MidFD簡易Dialogでは対象を1つの書庫にまとめるか、個別に書庫を作るか選べます。個別圧縮はファイル・フォルダーの両方、フォルダーのみ、ファイルのみを選択できます。出力先・生成予定ファイル名のプレビューを確認してください。

圧縮レベルと分割サイズは7-Zip CLIが利用可能な場合に、対応形式で指定できます。圧縮レベルはZIP／7z／GZip／BZip2／XZ、分割はこれらに加えTAR／WIMが対象です。非対応形式や内蔵fallbackでは該当欄を利用できません。進捗は現在の書庫と処理済み書庫数を分けて表示します（進捗率・バイト数は取得可能な場合のみ）。

### Drag ZIP

設定で有効にすると、ShiftまたはCtrlを押しながらdragして、現在Markを `MidFD-drag-{hash}.zip` へまとめて外部アプリへ渡せます。

- Markあり時: 項目上／空白を問わずMark対象のみを収録（未Markの掴んだ項目は追加しない）
- Markなし・項目上からdrag: 掴んだ単一項目のみを収録
- Markなし・空白部分からdrag: 実行しない
- manifest有効時: `_midfd_drag_manifest.txt` をZIP rootへ追加
- manifestにはlocal pathを含む場合があるため、外部共有前に確認

folderを含む場合は配下のfileを再帰的に収集し、同じfileが重複entryにならないよう整理します。

### Mark対象をZIPにしてクリップボードへコピー

Drag ZIPを有効にし、Mark対象を選んでCtrl+Shift+Mを押すと一時ZIPをWindowsのファイルクリップボードへコピーできます。ファイルを受け付ける外部アプリへ貼り付けます。manifestを含む場合は共有前にパス情報を確認してください。

## clipboard貼り付け

設定を有効にすると、clipboardのtextを `.txt` fileとして作成できます。この機能は誤作成防止のため通常OFFを推奨します。

画像貼り付け、text貼り付け、file copy貼り付けで新規作成したfileは、条件を満たす場合に `Ctrl+Z` で取り消せます。Redoによる再作成は対象外です。

## Viewer

Enterは拡張子やfile内容に応じた通常の対象別Viewerを開き、Vは専用Viewerへの拡張子分岐を行わず、file内容を判定してText／LargeText／Binaryを選びます。

### text

- `Esc`: 閉じる
- `L`: Text表示中の文字コードをAuto→UTF-8→Shift_JISの3種類で循環して切り替えます。11種類（Auto／UTF-8／Shift_JIS／UTF-16 LE／UTF-16 BE／Windows-1252／Windows-1251／GBK／GB18030／Big5／CP949）を明示的に選ぶ場合は、テキスト表示領域の右クリックメニュー「文字コードの選択」から開くdialogから指定できます。TextのStatusStripに案内を表示します。
- `W`: Text表示の折り返しを切り替える。StatusStripに案内を表示します。
- `Ctrl+A`: 全選択
- `Ctrl+C`: copy

LargeText Viewerでは大容量file向けの表示経路を使用します。通常選択、Shift+click範囲選択、Ctrl+A、Ctrl+Cに対応します。
LargeTextのStatusStripには検出文字コード、行、検索hitを表示します。
Browserでの`L`はLogdsk、`Ctrl+L`はパス入力です。Viewerの`L`とは操作文脈が異なります。

### 画像

- dragで矩形選択
- `Ctrl+C` で選択範囲copy。選択なしの場合は全画像copy
- 右／左90度回転
- 左右／上下反転
- 画像情報表示

変換は表示用であり、元fileを書き換えません。

### Susie画像decoder

Susie形式の画像は、設定の「画像デコーダー」で登録・検査して有効化したpluginが拡張子metadataで対応を示す場合にBrowserのEnterから開けます。形式と実際のdecode可否はpluginに依存します。Vの明示PreviewではSusie pluginを使いません。Susie decoderのbitness、登録手順、DIB形式の制約は[PROFILES.md](PROFILES.md)を参照してください。

### Markdown・CSV／TSV・SQLite

Markdown、CSV／TSV、SQLiteはread-only previewです。CSV／TSVは表形式表示を保ったまま、文字コード選択dialog／StatusStripの選択項目から文字コード（11種類）を切り替えて再読込できます。Markdownは設定の「ビューア → ビューア表示」とViewer下部StatusStrip右端の`Rendered`／`Raw`から表示を切り替えられます。編集する場合は外部editorまたはMidEditor等を使用してください。

MarkdownのRendered表示で同一文書内の見出しリンクを選ぶと、Viewer内で該当位置へ移動します。`http`／`https`リンクだけは確認後にOSの既定ブラウザで開きます。相対path、`file:`、`javascript:`、その他のschemeは開きません。

Rendered表示の右クリックmenuはMidFDの項目だけを表示します。選択範囲がある場合は選択textを優先してコピーでき、選択部分を含むsource-mapped Markdown blockを元sourceのままコピーできます。選択がない場合はblock、link、画像に記述したpathと元Markdownをコピーできます。Markdown fileと同じdirectory配下のPNG／JPEG／GIF相対画像だけをinline表示し、remote URL、absolute path、`file:`、`data:`などは自動取得しません。

## 動画・音声

動画の静止画previewはありません。Browserの動画Enter／Ctrl+Enterは内蔵MidPlayerで再生します。Vは内容probeによる明示Previewで、通常動画はBinary表示となり、MidPlayerは起動しません。ZはWindowsの関連付けで開きます。

| Browserキー | 動作 |
|---|---|
| Enter（動画） | 内蔵MidPlayerで再生します。PreviewFollowから始まり、再生中／一時停止中は自動で表示を固定します。 |
| Ctrl+Enter（動画） | 既存の動画再生routeで内蔵MidPlayerを開きます。動画はPreviewFollowから始まります。 |
| Enter（内蔵対象の音楽・MIDI・CUE） | MidPlayerで再生します。 |
| Enter（内蔵対象外の対応音声） | Windowsの関連付けで開きます。 |
| Z | Windowsの関連付けで開きます。 |

旧`VideoEnterPlaysExternal`設定は保存済み設定の互換用に読み書きされますが、動画Enterの動作は切り替えません。

### 音楽・MIDI再生

内蔵音楽再生の対象拡張子は WAV、MP3、FLAC、AAC、M4A、WMA、AIF、AIFF、MIDIは MID、MIDI、KAR、CUEは対応する音源と組み合わせて使用します。実際の再生可否はファイル内容・codec・音源環境に依存します。OGG／Opus等は内蔵対象ではなくWindowsの関連付けで開きます。

- `LIST`：Playlistの追加・編集・読込・保存、現在の再生順を確認します。再生順と編集Playlistは別の表示です。
- `EQ`：10バンドとプリセットを調整します。有効時は即時反映し、操作確定時に自動保存します。
- `DSP`：空間効果等を試聴し、適用／取消で確定・復元します。未適用の試聴はパネル離脱時に取り消されます。EQ／DSPは共通の右パネルで切り替えます。
- `VIS`：7モード（Spectrum、Waveform、Radial、Neon Spectrum、Aurora、Pulse Ring、Starfield）またはOFF、演出強度（Classic／Standard／Dynamic）、固定・順番・ランダム切替を選びます。
- MIDIでは鍵盤、ピアノロール、落下ノーツ、MelodyTapを切り替えられます。SoundFont／SFZのソフトウェア音源で実PCMを出力している場合はVISを選択でき、従来のMIDI表示にも戻せます。外部MIDIの実PCMは取得しません。

Browserの選択ファイル・フォルダーを右クリックして「プレイリストに追加」を選べます。フォルダーは直下のみ／サブフォルダー込みを選べ、LISTからも追加・編集できます。追加はキャンセル可能で、1回の追加では走査10,000項目、追加1,000行まで（CUE展開後を含む）の上限があります。キャンセル・上限超過時は未確定の追加を反映しません。PlaylistはM3U／M3U8で読み込み・保存できます。UTF-8以外の従来文字コードのPlaylist／CUEを読み込む際は、実在する参照ファイルを根拠に自動判定し、複数候補で一意に確定できない場合のみ曲名・参照パスのプレビュー付き文字コード選択画面を表示します（キャンセル時は再生状態とPlaylistを変更しません）。

![MidPlayer 音楽再生とPlaylist](images/screenshot-player-music.png)

![MidPlayer MIDI再生と落下ノーツ](images/screenshot-player-midi.png)

![MidPlayer イコライザー（EQ）](images/screenshot-player-equalizer.png)

![MidPlayer DSPパネル](images/screenshot-player-dsp.png)

音楽のReplayGainは対応するメタデータを利用します。MIDIのSoundFont（SF2）には別の自動音量補正があり、基準MIDIで音源を測定して補正値を保存します。音源の内容変更時には再測定し、未測定・失敗時は0 dB（補正なし）です。保存後は次の再生開始または音源切替から適用されます。SFZ・外部MIDI・通常音声のReplayGainにはこの補正を適用しません。MIDIの速度は0.5／0.75／1／1.25／1.5／2倍から選べます。動画は対応する速度の範囲で変更できます（[キー操作](KEYBINDINGS.md)）。

音源データ（SoundFont／SFZ）は同梱されません。設定の「メディア再生」で音源・出力等を指定できます。

## タブ・カテゴリ

タブ表示は「縦型」と「横型」から選べます。縦型では左側にcategory／tabをまとめ、横型では上部にcategory／tabを表示します。初回セットアップでは縦型（推奨）が選択され、後から「基本セットアップ」で変更できます。

- `Ctrl+T`: 新規tab
- `Ctrl+W`: 現在tabを閉じる
- `Ctrl+Tab` / `Ctrl+Shift+Tab`: 次／前のtab
- `Ctrl+Shift+Right` / `Ctrl+Shift+Left`: 次／前のcategory
- `Ctrl+Alt+Right` / `Ctrl+Alt+Left`: categoryを移動
- `Ctrl+Shift+N`: category追加

縦型navigationでは通常Browser tabを右クリックし、「グループを作成...」「グループへ移動」「グループから外す」を選べます。「グループへ移動」から現在とは別のGroupを選択できます。新しいGroupには入力した名前が付き、tabの表示だけをまとめます。tab行をGroupの見出しへdropすると末尾へ移動し、Group member行の上半分／下半分へdropするとその前／後へ挿入します。Category行へdropするとGroupから外れてcategory直下へ戻ります。Group nodeのEnter／Spaceまたは開閉アイコンで折りたたみ／展開できます。Group名はGroup nodeのContext Menuから変更します。tabの右クリックContext Menuは `Shift+F10` またはContext Menuキーでも開けます。Command Paletteと設定の「入力割り当て」にもGroup操作があり、既定のshortcutはありません。

Group配下のtabは通常Browser tabのままなので、path、選択、Mark、history、Preview、closeは従来どおりです。タブグループは同一category内に限られ、tabは一度に1つのGroupへ所属します。別Groupへ追加すると所属先が移り、最後のmemberを外すとGroupも消えます。Group自体を閉じる操作や入れ子Groupはありません。横型tab stripではmember tabsを通常tab順に連続表示し、Group名をprefixに付けます。

通常Browser tabはカテゴリ間でもD&D移動できます。縦型では移動先カテゴリ・Groupの見出しまたは通常tab行へ、横型では別カテゴリ見出しへdropします。見出しへのdropは末尾、通常tab行は前後位置へ移動します。パス・選択・Mark・履歴等のtab状態を保持し、close／作り直しは行いません。検索結果表示中など移動できない状態があります。閉じたタブの履歴へ追加されません。

Tab GroupはMidFDの正常終了後も復元されます。Group ID、名前、所属tab、開閉状態を、通常のBrowser tab順を保って復元します。Search結果の一時階層とSearch lineageは復元しません。Searchから開いたnormal Browser tabは通常tabとして復元され、明示的に作成したGroupへの所属があればその所属も復元します。active Search session中のresult tabはGroupへ追加できません。Searchを閉じると明示的に追加でき、追加後はSource tabとのSearch-derived階層から外れます。Source tabをGroupへ入れても、その配下にあるSearch childとresult tabsは維持されます。

ContextMenuのdirectory項目では「新しいtabで開く」を選べます。複数directoryを選択またはMarkしている場合は、それぞれを新しいtabで一括して開けます。新しいtabの追加位置は設定から、現在tabの隣またはtab列末尾を選択できます。

成功した一括tab openはUndo／Redoの1操作として記録され、対応するfile操作と共通の時系列履歴から `Ctrl+Z`／`Ctrl+Y` で戻す・やり直すことができます。

![縦型タブとグループ管理](images/screenshot-tab-groups.png)

### Workspace Snapshot

設定の「全般 → 基本設定」または「基本セットアップ」でWorkspace Snapshotを有効にすると（Fullプロファイルの既定、または個別Override）、Workspace全体の状態を名前付きスナップショットとして保存・復元できます。

- **管理ダイアログ**: メニュー「ツール」→「Workspace スナップショット...(&W)」から開きます。
  - スナップショット一覧の確認
  - 選択スナップショットの復元（全カテゴリ・タブ状態のトランザクション復元）
  - スナップショットの名前変更、削除
  - JSON形式でのエクスポート／インポート
  - 現在のWorkspaceの新規保存
- **タブ右クリックからの保存**: タブの右クリックメニューに「現在のWorkspaceをスナップショット保存...」が表示されます。
  - 選ぶと、右クリックしたタブへアクティブを切り替えることなく、現在のWorkspace全体（全カテゴリ・全タブ）をそのまま保存します。右クリックしたタブ単体を保存する機能ではありません。

1件のsnapshot payloadは16MiBまでです。以前のデータに上限を超えるsnapshotがある場合、そのsnapshotの復元やBackup setのJSON出力は失敗することがあります。MidFDは上限超過を理由に既存snapshotを自動削除しません。

前回状態復元を有効にすると、category、tab、path、cursor位置等を起動時に復元します。詳細は設定の「全般 → 起動・復元」で変更できます。

![Workspace Snapshot 管理画面](images/screenshot-workspace-snapshot.png)

## QuickAccess・Command Palette

QuickAccessは、よく使う場所をcategory付きで管理します。検索欄では数字を含む文字列も検索でき、一覧focus時は `1`〜`9` で表示候補へ直接移動できます。

![QuickAccess](images/screenshot-quickaccess.png)

Command Paletteでは、機能、設定、外部toolを検索して実行できます。

![Command Palette](images/screenshot-command-palette.png)

## 設定画面

O キー（または設定メニュー）で開きます。左側の階層メニューから大カテゴリを選ぶと、右側にそのカテゴリの設定がまとまって表示されます。中カテゴリを選ぶと同じページ内の該当箇所に移動します。ウィンドウは拡大・縮小でき、縦スクロールで続きの項目を確認できます。

| 大カテゴリ | 中カテゴリ |
|---|---|
| 表示 | ファイル一覧、タブ・ナビゲーション、配色 |
| 操作 | ファイル操作、削除・ゴミ箱、検索・入力、入力割り当て、ドラッグ・ZIP |
| ビューア | ビューア表示、画像デコーダー |
| メディア再生 | プレーヤー、動画、キーボード・マウス、音声、MIDI、プレイリスト |
| 外部連携 | アプリ・ツール、エディター |
| 全般 | 基本設定、起動・復元、ログ |

表をクリックすると表内のホイール操作ができます。ページ内の表以外の領域をクリックすると右ページのスクロール操作に戻ります。「表示」では、一覧表示・Viewerそれぞれのフォントを自動（等幅フォント）（OS言語・文字体系に応じた等幅フォントの自動選択）または任意のフォントから選べ、試用欄で実際の表示を確認できます。設定の変更は適用／OKで保存し、未適用の変更はキャンセルできます。基本セットアップは「全般 → 基本設定」から開き直せます。

一覧・Viewerのフォントは「自動（等幅フォント）」または任意のフォントを選択できます。自動選択時は使用フォント名を表示します。明示指定したフォントが利用できない場合は代替フォントを表示し、元の設定値を保持します。試用欄で表示を確認できます。

![ファイル一覧とフォント設定](images/screenshot-settings-tab-appearance.png)

![配色カスタマイズ](images/screenshot-settings-colors.png)

![入力割り当て](images/screenshot-input-customize.png)

## 設定の保存・移行

設定の正本はSQLiteです。

```text
Data\Settings\settings.db
```

従来の `settings.json` は初回import元として参照する場合がありますが、通常保存では再生成しません。

Portable版は実行フォルダー内、Installed版の設定DBは `%LOCALAPPDATA%\MidFD` 内に保存します。QuickAccess、MarkSlot、外部ツール定義、Command Paletteの利用履歴は両プロファイルとも実行フォルダーの `Data\Settings\user_data.db` に保存します。旧JSONは正常に取り込めた場合に `.bak`（既存名と競合時は番号付き）へ退避します。

メニューバーの「表示 → 言語」（自動／English／日本語）または設定の「全般 → 基本設定」から表示言語を選択し、保存後の再起動で反映します。「自動」はOSの表示言語を参照します。UI言語の切り替えはOSの地域設定（数値・日付書式等）とは独立して動作します。追加言語packは実行フォルダー直下の `Lang` に置きます。形式は [PROFILES.md](PROFILES.md) を参照してください。内蔵MidPlayerの再生設定は「メディア再生」で一元管理します。

### export／import

設定画面からJSON形式でexport／importできます。

- import前に内容とversionを確認する
- import成功後はruntime設定へ即時反映する
- backupや一部警告は結果Dialogへ表示する
- 未対応の新しいpayload versionは既定値で上書きしない

### 復旧

設定DB読込に失敗した場合はbackup復旧を試みます。復旧できない場合は既定値で起動し、状況を通知します。standalone backupは最大5世代保持します。

## 外部ツール

外部toolには信頼できる実行fileを指定してください。pathに空白、日本語、shell記号が含まれる場合も、引数を文字列連結せず個別に渡す経路を使用します。

## 注意・免責

MidFDは実fileを変更するアプリケーションです。重要なfileを扱う前に必要なbackupを用意してください。本ソフトウェアは無保証で提供されます。
