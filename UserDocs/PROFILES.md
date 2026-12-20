# 機能範囲・操作方式・配色

[English](en/PROFILES.md) · [トップ](../README.md)

MidFDの初回／基本セットアップでは、次の領域をまとめて確認できます。

1. 機能範囲
2. 操作方式
3. 表示
4. 配色
5. 外部アプリ
6. インクリメンタルサーチ（操作方式とは独立）

これらは互いに独立した設定です。機能範囲を変えても、操作方式や外部アプリのpathが自動的に失われることはありません。

新規設定の初期ウィンドウは1280×800を基本とし、画面の作業領域に合わせて縮小します。既存の保存済みサイズと復元設定は維持されます。新規設定ではツールバーとFunctionバーを表示します。フォントの詳細設定は通常の設定画面で行います。

## 表示

タブ表示は「縦型（推奨）」または「横型」から選べます。縦型では左側にcategory／tabを並べ、横型では上部にcategory／tabを表示します。初回セットアップでは縦型が選択され、基本セットアップを再表示すると現在の保存値が表示されます。

## 機能範囲

初回セットアップおよび設定画面では、利用目的に応じて「機能範囲（Feature Profile）」を選択できます。

### 基本機能のみ (MinimalCore)

ファイル管理の基本機能に絞って利用します。

- ファイル・フォルダの閲覧
- コピー、移動、削除、名前変更
- Mark
- 標準のキー操作
- 内蔵Viewer

高度な自動復元、外部受け渡し、高度機能ゲートは有効にしません。

### 便利機能まで使う（推奨 / PracticalStable）

「基本機能のみ」に加えて、実用的な便利機能を有効にします。

- 起動時に前回の状態を復元
- マウスジェスチャー
- Functionバーの詳細説明
- パスのパンくず表示
- Drag ZIP
- クリップボードのテキストをファイルとして貼り付け

通常動画のEnter／Ctrl+Enterはprofileにかかわらず内蔵MidPlayerで再生します。BrowserのVは内容probeによる明示Previewで、通常動画はBinary表示です。ZはWindowsの関連付けで開きます。BrowserのEnterは対応する音楽・MIDI・CUEを内蔵MidPlayerで開きます。内蔵対象外の対応音声（OGG／Opus等）はEnterでWindowsの関連付けを使います。音声のCtrl+Enterは未割当です。保存済みの旧動画外部再生値は設定の読込・再保存時の互換用に保持されます。

フォルダ変更の自動検知（FileSystemWatcher）は、現在すべての機能範囲で有効です。

通常はこの範囲から開始することを推奨します。PracticalStableではMidFD管理ゴミ箱はOFFで、OFF時の通常削除はWindows標準ごみ箱を使用します。

### すべての機能を使う (Full)

「便利機能まで使う」に加えて、すべての高度機能・拡張機能を解放します。

- **FeatureGate 高度機能**:
  - Workspace Snapshot（※個別の有効/無効設定でoverride可能）
  - MarkSlot Set Operations（スロット間の和集合・積集合・差集合等の集合演算）
  - MarkSlot Backup Transfer（スロット単位／全スロットのJSON入出力）
  - Image Quantization（画像量子化・パレット最適化）
  - SVG Clipboard（SVG画像データのクリップボード連携）
  - Command Palette Usage（Favorite／最近使ったコマンドの利用情報保存）
- **動作モード・外部受け渡し**:
  - MidFD管理ゴミ箱（Full presetを明示選択するとONになり、その後も個別checkboxで変更できます）
  - ZIP manifest同梱（Drag ZIPとClipboard ZIP共通の独立設定）

Command Paletteの基本検索・実行は各機能範囲で利用でき、このgateはFavorite／最近使ったコマンドなどの利用情報保存に適用されます。

Drag ZIPとテキスト貼り付けは便利機能、MidFD管理ゴミ箱はファイル管理設定に表示されます。ZIP manifest同梱はDrag ZIPとClipboard ZIPに共通する独立設定です。推奨設定ではOFFで、ローカルパス情報が含まれる場合があります。

### 個別設定と個別Override

機能範囲プリセットを選ぶと各項目へ既定値が反映されますが、その後で個別のチェックボックスを自由に変更できます。

- **個別の動作設定**:
  - MidFD管理ゴミ箱、Drag ZIP、テキスト貼り付け等は、機能範囲とは独立した個別設定です。
- **Workspace Snapshot の個別Override**:
  - Workspace Snapshot は Full プロファイルで既定有効ですが、設定画面（「全般 → 基本設定」）またはセットアップ画面のチェックボックスから、プロファイルの既定値に関わらず**個別に有効/無効をOverride（優先指定）**できます。
- 現在値が3つの既知プリセットのどれにも一致しない場合は画面上に「個別設定」と表示されます。機能が無効化されたわけではなく、利用者が個別に組み合わせた状態です。

## 操作方式

### MidFD標準

現代的なshortcutと、MidFD標準のFunctionバー配置を使用します。

### FD／WinFD互換

Fキー、Shift+F、数字キーの一部をFD／WinFD寄りにします。

> [!NOTE]
> FD／WinFD互換はキー配置と表示上の互換を目的としたものです。オリジナルFDとの完全互換ではありません。また、利用できる機能範囲そのものを制限する設定ではありません。

詳しい割り当ては [KEYBINDINGS.md](KEYBINDINGS.md) を参照してください。

## インクリメンタルサーチ

設定の「操作 → 検索・入力」または初回／基本セットアップで「@ キー」（既定）と「Shift＋英字」から選択します。FD系の @ キー検索と卓駆★を意識した Shift＋英字検索が由来です。検索方式は操作Profileとは独立し、卓駆★の全操作との互換性を意味しません。 Shift＋英字方式の @ 切替や終了条件は [USER_GUIDE.md](USER_GUIDE.md#インクリメンタルサーチの操作) を参照してください。

## 操作方式と配色の連動

配色で「既定色」を選んでいる場合だけ、操作方式に応じた既定配色を使用します。

| 配色の選択 | 動作 |
|---|---|
| 既定色 | MidFD標準ではStandard側既定／custom、FD／WinFD互換ではFD側既定／customを使用 |
| 明示した配色preset | 操作方式とは独立して、選択した配色を維持 |

「MidFD標準」「FD／WinFD互換」「Green」などは、明示配色presetとしても選択できます。たとえば、操作方式をFD／WinFD互換、配色をGreenにすると、キー操作はFD／WinFD互換のまま、配色はGreenのままです。

機能範囲presetのFullは利用機能の設定であり、配布buildのMidPlayerIncludeFullとは別です。Standard配布でも内蔵音楽・MIDI再生を利用できます。

## 表示言語

メニューバーの「表示 → 言語」（自動／English／日本語）または設定の「全般 → 基本設定」で表示言語を選び、保存後に再起動して反映します。「自動」はOSの表示言語を参照します。UI言語の切り替えはOSの地域設定（数値・日付書式等）とは独立して動作します。追加言語は実行フォルダーの `Lang` に言語pack（JSON）を置き、同梱packの `schemaVersion`、`language`、`displayName`、`strings` の形式を参照し、既存packと区別できる言語コードを使用してください。

## 外部アプリ

セットアップ画面から次を指定できます。

- 7-Zip
- 外部editor

### 7-Zip

未設定時は既知の場所から自動探索します。通常の圧縮画面は設定で次から選択できます。

- 自動
- 7-Zip標準Dialog
- MidFD簡易Dialog

「自動」は `7zG.exe` の標準Dialogを優先し、利用できない場合にMidFD簡易Dialogへfallbackします。

### メディア再生

対応する音楽・MIDI・CUEと動画は内蔵MidPlayerで再生します。内蔵対象外の音声はWindowsの関連付けを使用します。外部プレイヤーで開く場合はZまたは任意の外部ツール登録を利用できます。

### 外部editor

任意のeditorを指定できます。未設定時でも内蔵Viewerなどの基本操作は利用できます。

対応する実行fileを初回／基本セットアップまたは設定画面で選ぶと、Grep hitのfile／行／列を渡す推奨引数を設定します。既存のcustom引数は保持します。設定画面の「外部連携」では「推奨引数を適用」から明示的に再適用でき、手動で空欄にするとfileだけを開きます。この引数はGrep hitの外部Editor起動だけで使い、通常のBrowser／Viewer操作には適用しません。

対応file名とCLI形式は[USER_GUIDE.md](USER_GUIDE.md)の「検索結果の確認」を参照してください。Notepad++の推奨形式は現行CLI資料を基準とし、旧版互換性は保証しません。実際の位置移動はEditor側で確認してください。

### Susie画像decoder

設定の「画像デコーダー」で `.spi`／`.sph` pluginを追加・検査し、登録後に有効化できます。「拡張子ごとのdecoder選択」では、検査済みpluginが示す形式ごとに使用decoderを選びます。登録・検査に失敗したpluginや無効化したpluginはBrowserの画像判定に使いません。

`.spi` はx86 Susie Host、`.sph` はx64 Susie Hostで動きます。ZIP版で32-bit pluginの利用に.NET 10 Desktop Runtime x86が追加で必要です。MidFD本体とMidPlayerにはx64 runtimeを使います。runtimeの導入は配布folderの `README_FIRST.txt` を参照してください。

BrowserのEnterは有効な登録と検査済みmetadataで拡張子が一致した場合にMidPlayerで開きます。Vの明示PreviewはSusie decodeを行わず、file内容からText／LargeText／Binaryを選びます。読み込める画像形式はpluginの対応範囲によります。Susie Hostから受け取るDIBは8bpp BI_RGB palette、24bpp、32bppを扱い、RLE8は非対応です。

## 初回起動時と設定画面からの再表示

### 初回起動時

- 「MidFD 初回セットアップ」として表示します。
- ［この設定で開始］で選択内容を保存して起動します。
- taskbar／Alt+Tabから確認できる独立した画面として表示します。

### 設定画面から再表示

- 「MidFD 基本セットアップ」として表示します。
- 設定画面の「全般 → 基本設定」から開きます。
- ［設定画面へ反映］は外側の設定UIへ値を戻します。
- 永続保存は外側の設定画面で［適用］または［OK］を押した時点です。
- ［キャンセル］では外側UIと保存済み設定を変更しません。

## 後から個別に変更する場所

| 設定 | 主な場所 |
|---|---|
| 一覧表示・タブ・配色 | 表示 |
| Viewer表示・画像デコーダー | ビューア |
| Drag ZIP・MidFD管理ゴミ箱・clipboard貼り付け | 操作 |
| keybind・Functionバー・マウスジェスチャー | 操作 → 入力割り当て／検索・入力 |
| 7-Zip・外部editor | 外部連携 |
| 再生・音源・Playlist | メディア再生 |
| 前回状態復元 | 全般 → 起動・復元 |
| 表示言語・Workspace Snapshot | 全般 → 基本設定 |
| MidFDをサブメニュー化 | 操作 → 検索・入力 |
| 基本セットアップ再表示 | 全般 → 基本設定 |

初回セットアップは全設定を初期化する画面ではありません。主要な開始設定をまとめて見直すための画面です。
