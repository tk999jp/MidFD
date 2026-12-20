# MidFD

FDライクなキーボード操作を軸に、現代のWindows環境に合わせて進化させたファイルマネージャー。

A modern Windows file manager built around FD-style keyboard operations.

**日本語** · [English documentation](documents_en.md)

キーボード中心のファイル操作、タブとカテゴリ、Mark／MarkSlot、QuickAccess、コピー・移動管理、Windowsシェル連携、ファイル内容検索、内蔵画像・動画・音楽・MIDIプレーヤー、7-Zip連携、外部ツール起動などを備えています。オリジナルの FD との完全互換を目的としたものではなく、現代的な操作導線とFD／WinFD風のキー配置を選べる独自アプリケーションです。

## ダウンロード

通常利用する場合は、GitHub Releases の実行用パッケージを使用してください。

- [MidFD-win-x64.zip](https://github.com/tk999jp/MidFD/releases/latest/download/MidFD-win-x64.zip)（実行用ZIP）
- [GitHub Releases — 公開版一覧](https://github.com/tk999jp/MidFD/releases)
- [公式サイト / Website](https://tk999jp.github.io/midfd/)

ZIPを書き込み可能なフォルダーに完全に展開し、`MidFD.exe` を実行します。通常起動に管理者権限は不要です。更新前にはMidFDと関連Playerを終了し、設定と利用者データを含む既存フォルダーをバックアップしてください。導入・更新・削除の詳細は [UserDocs/INSTALL.md](UserDocs/INSTALL.md) を参照してください。

> [!IMPORTANT]
> GitHub の `Code > Download ZIP` や `Source code (zip)` はソースコードです。通常利用向けの実行パッケージではありません。

## 動作要件

- Windows 10 / 11 64bit
- [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/10.0)
- .NET 10 Desktop Runtime x86（32-bit Susie SPIを使用する場合のみ）

Runtimeは同梱しません。

起動できない場合は、配布ZIP直下の `README_FIRST.txt` を参照してください。

内容検索用のripgrep 15.2.0（`rg.exe`）は配布ZIPに同梱され、別途導入は不要です。ライセンスは `licenses/ripgrep/` に含まれます。

MidFDには次の外部ツールを同梱していません。必要な機能だけ別途用意できます。

- 7-Zip: 圧縮・解凍
- 任意の外部エディタ

## スクリーンショット

主な画面です。

### メイン画面（縦型タブ）

![MidFD 縦型タブ](UserDocs/images/screenshot-browser-ja.png)

縦型タブでは、複数の作業場所を左側へまとめ、カテゴリごとに整理できます。横型タブも選べます。

### 横型タブ

![MidFD 横型タブ](UserDocs/images/screenshot-main-browser.png)

### Command Palette

![MidFD Command Palette](UserDocs/images/screenshot-command-palette.png)

### コピー・移動管理

![MidFD コピー・移動管理](UserDocs/images/screenshot-transfer-registration.png)

### Windowsシェル連携

![MidFD Windowsシェル連携](UserDocs/images/screenshot-shell-context-menu.png)

### 表示・タブ設定

![MidFD 表示・タブ設定](UserDocs/images/screenshot-settings-tab-appearance.png)

### 配色設定

![MidFD 配色設定](UserDocs/images/screenshot-settings-colors.png)

### 操作カスタマイズ

![MidFD 操作カスタマイズ](UserDocs/images/screenshot-input-customize.png)

### 画像ビューア

![MidFD Image Viewer — 画像](UserDocs/images/screenshot-midplayer-image.png)

### 動画ビューア

![MidFD Image Viewer — 動画再生](UserDocs/images/screenshot-midplayer-video.png)

### 音楽・プレイリスト

![MidPlayer 音楽再生・プレイリスト](UserDocs/images/screenshot-player-music.png)

### MIDI再生

![MidPlayer MIDI再生](UserDocs/images/screenshot-player-midi.png)

## 主な機能


### Browser・移動

- 縦型／横型タブとカテゴリによる作業場所の整理
- 複数ディレクトリを選んで新しいタブで開く操作
- タブ訪問履歴の戻る／進むと履歴一覧
- FD系の @ キー検索と卓駆★を意識した Shift＋英字検索（操作Profileとは独立）
- QuickAccess、履歴、Logdskによるディレクトリ移動
- パンくず表示と直接パス入力の切り替え
- `%TEMP%` などの環境変数を含むパス入力
- ローカルドライブとUNCパスの容量表示
- UNCサーバールート（`\\server`）の共有一覧、縦型／横型タブのカテゴリ間D&D移動
- ファイル名のみ／サイズ／サイズ＋更新日時／拡張子整列の表示切り替え
- Bytes、KB／MB、人間向け形式のサイズ表示

### ファイル操作

- コピー、移動、削除、名前変更、新規ファイル・フォルダ作成
- コピー・移動管理（Shift+T）：転送の事前登録、実行、停止・再開、結果履歴。通常C／Mは宛先確定後に即時実行
- 複数項目のBatch Renameと、対応操作をまとめるUndo／Redo
- 選択した単一ファイルをWindowsの「プログラムから開く...」で開く
- ContextMenuの「新規作成」に表示する拡張子presetの追加・並べ替え
- 同名ディレクトリのマージと異なるドライブ間の移動
- symlink／junctionをリンク先へ再帰せず、リンク自体として扱うコピー・移動
- リンク作成時だけ権限昇格する補助プログラム
- 操作後も実体が残るMarkを維持
- MidFD管理ゴミ箱による退避、復元、完全削除、保持期限管理

### Windows連携

- Windows標準シェルコンテキストメニューとの統合
- MidFD固有項目のサブメニュー化／直接表示、SendTo、利用可能なシェル拡張
- 選択対象へのショートカット作成

### 検索・Workspace

- 統合ダイアログによる一覧Filter、配下Find、ファイル内容Grep
- 内容検索の文字コードはAuto／UTF-8／Shift_JIS／UTF-16 LE／UTF-16 BE／Windows-1252／Windows-1251／GBK／GB18030／Big5／CP949から選択。実際の検索engineとversionを結果画面に表示
- 内容検索は結果を順次表示し、検索中もPreview可能。結果Filterと一覧出力は通常完了またはpartial終端snapshot確定後に利用可能
- 同梱rg、PATH上のrg、内蔵検索の順で利用可能なengineを選択。正規表現はPCRE2非対応
- Workspace SnapshotによるWorkspace全体の保存・復元（Fullで既定有効、個別override可）
- 成功した一括tab openは1操作として、対応するfile操作と共通の時系列Undo／Redo履歴に記録

### Mark・MarkSlot

- Space／Insert、範囲選択、全選択によるMark
- 大量フォルダでも表示ページ外を含めた一括Mark
- MarkSlotへの保存・復元
- MarkSlot通常画面と管理画面の分離
- MarkSlotの集合演算／Backup Transfer（Full限定）

### 圧縮・Drag ZIP

- 7-ZipとWindows標準機能を利用した圧縮・解凍
- 通常の圧縮画面を「自動」「7-Zip標準Dialog」「MidFD簡易Dialog」から選択
- 自動モードでは7-Zip標準Dialogを優先し、利用できない場合はMidFD簡易Dialogへfallback
- Markされた項目をZIP化して外部アプリへ渡すDrag ZIP。Markがある場合はMarkのみ、Markがない場合は掴んだ項目のみが対象
- 必要に応じて対象一覧manifestをZIPへ同梱
- Ctrl+Shift+MでMark対象をZIP化してOSのファイルクリップボードへコピー
- まとめて圧縮／個別圧縮、出力プレビュー、形式別オプション、圧縮進捗表示

### Viewer・外部ツール

- テキスト、画像、SVG、Markdown、CSV／TSV、SQLiteのread-only preview
- UTF-16 LE／BEを含むテキストpreviewとbinary判定
- 大きなテキストファイル向けLargeText Viewer
- 画像の矩形選択コピー、回転、反転、画像情報表示
- 同梱のMidPlayerによる画像・動画・音楽・MIDI再生と、Susie `.spi`／`.sph` pluginによる対応画像形式の追加
- Browser動画Enter／Ctrl+Enterは内蔵MidPlayerで再生し、Vは内容probeで判定する明示Previewを行います。通常動画はBinary表示です。ZはWindowsの関連付けで開きます。
- BrowserのEnterは対応する音楽・MIDI・CUEを内蔵MidPlayerで開きます。内蔵対象外の対応音声（OGG／Opus等）はEnterでWindowsの関連付けを使います。音声のCtrl+Enterは未割当です。
- プレイリスト、EQ、DSP、ReplayGain、音楽／ソフトウェアMIDIの7種類のビジュアライザー（Classic／Standard／Dynamic）
- MIDIの鍵盤・ピアノロール・落下ノーツ等の表示、外部MIDI／SoundFont／SFZ音源の選択。音源データは別途用意
- PowerShell、コマンドプロンプト、Explorer、外部エディタ、登録済み外部ツールの起動
- Command Paletteによる機能・設定・外部ツール検索
- BrowserからのPlaylist追加（直下／再帰）、M3U／M3U8入出力。従来文字コードのPlaylist／CUEは実在参照ファイルをもとに自動判定し、判別不能時のみ選択画面を表示します
- MIDIのSoundFont（SF2）音量自動補正、ソフトウェアMIDIの実PCM表示

### 設定

- SQLite (`Data\Settings\settings.db`) による設定保存
- QuickAccess、MarkSlot、外部ツール定義、Command Palette利用履歴のSQLite保存・旧JSON移行
- 日本語／英語のUI（「表示 → 言語」の自動／English／日本語、または設定画面から選択し、保存後の再起動で反映。OS地域設定とは独立）。追加言語packはLangフォルダー
- OSの表示言語・文字体系に応じた等幅フォントの自動選択と設定画面でのフォント試用欄
- 設定のエクスポート／インポート
- backupからの復旧と、破損時の既定値起動
- 最大5世代のstandalone backup
- Browserキーバインド、Functionバー、マウスジェスチャーのカスタマイズ
- 配色プリセットとユーザー配色プリセット

## 初回セットアップ

初回起動時に「MidFD 初回セットアップ」を表示します。後から設定画面の「全般 → 基本設定」から「MidFD 基本セットアップ」として再表示できます。

新規設定の初期ウィンドウは1280×800を基本とし、画面の作業領域に合わせて縮小します。既存の保存済みサイズと復元設定は維持されます。新規設定ではツールバーとFunctionバーを表示します。フォントの詳細設定は通常の設定画面で行います。

![初回セットアップ](UserDocs/images/screenshot-first-setup-tabs.png)

初回セットアップの「表示」では、タブ表示を「縦型（推奨）」または「横型」から選べます。既存ユーザーの保存済みタブ表示設定は維持されます。設定画面から基本セットアップを再表示した場合は現在の設定値が選択されます。

### 機能範囲

| 選択 | 主な内容 |
|---|---|
| 基本機能のみ | ファイル閲覧、コピー、移動、名前変更、Mark、標準キー操作、内蔵Viewer |
| 便利機能まで使う（推奨） | 基本機能＋前回状態復元、マウスジェスチャー、Functionバー説明、パンくず表示、Drag ZIP、テキストをファイルとして貼り付け |
| すべての機能を使う | 便利機能＋Workspace Snapshot（既定有効、個別override可）、MarkSlot集合演算／Backup Transfer、Image Quantization、SVG Clipboard、Command PaletteのFavorite／Recent利用情報保存、MidFD管理ゴミ箱、ZIP manifest同梱 |

各項目は個別に変更できます。既知の組み合わせと一致しない場合は「個別設定」として扱われます。

Browserの動画Enterは機能範囲presetにかかわらず内蔵MidPlayerで再生します。BrowserのEnterは対応する音楽・MIDI・CUEを内蔵MidPlayerで開きます。内蔵対象外の対応音声（OGG／Opus等）はEnterでWindowsの関連付けを使います。音声のCtrl+Enterは未割当です。

### 操作方式

- MidFD標準
- FD／WinFD互換

配色が「既定色」の場合は、操作方式に応じた既定配色を使用します。「MidFD標準」「FD／WinFD互換」「Green」などの配色プリセットを明示選択した場合は、操作方式を変更しても選択した配色を維持します。

### インクリメンタルサーチ

FD系の @ キー検索と卓駆★を意識した Shift＋英字検索を、操作Profileとは独立に選択できます。複数文字の前方一致、同一文字の連続入力による巡回に対応します。

初回／基本セットアップ、または設定の「操作 → 検索・入力」で「@ キー」（既定）と「Shift＋英字」を選択できます。Shift＋英字方式では @ で検索優先／通常コマンド優先を切り替え、Shiftの解放で検索を終了します。入力間隔が約1秒以上空くと検索文字列をやり直します。卓駆★の全操作との互換を意味しません。詳細は [PROFILES.md](UserDocs/PROFILES.md) と [USER_GUIDE.md](UserDocs/USER_GUIDE.md) を参照してください。

### 外部アプリ

7-Zip、外部エディタを指定できます。未設定でも基本操作は可能で、自動検出または既存fallbackを使用します。

詳しくは [UserDocs/PROFILES.md](UserDocs/PROFILES.md) を参照してください。初回セットアップのFull機能範囲はビルド構成のFull DLLとは別の概念です。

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

表をクリックすると表内のホイール操作ができます。ページ内の表以外の領域をクリックすると右ページのスクロール操作に戻ります。設定の変更は適用／OKで保存し、未適用の変更はキャンセルできます。基本セットアップは「全般 → 基本設定」から開き直せます。

## 最初に覚えるキー

| 操作 | キー |
|---|---|
| 対象別に開く | Enter |
| 明示Preview | V |
| OSの関連付けで開く | Z |
| コマンド実行Dialog | X |
| PowerShell | H |
| コマンドプロンプト | Shift+H |
| パス入力 | Ctrl+L |
| QuickAccess | Q |
| Logdsk | L |
| MarkSlot | Ctrl+M |
| コピー・移動管理 | Shift+T |
| MarkをZIP化してクリップボードへ | Ctrl+Shift+M |
| 圧縮／解凍 | P / U |
| 設定 | O |
| Command Palette | Ctrl+Shift+P |

詳しいキー操作は [UserDocs/KEYBINDINGS.md](UserDocs/KEYBINDINGS.md) を参照してください。

## ドキュメント / Documentation

| 日本語 | English |
|---|---|
| [機能・使い方の概要](documents.md) | [Overview and features](documents_en.md) |
| [導入・更新](UserDocs/INSTALL.md) | [Installation and updates](UserDocs/en/INSTALL.md) |
| [使い方](UserDocs/USER_GUIDE.md) | [User guide](UserDocs/en/USER_GUIDE.md) |
| [キー操作](UserDocs/KEYBINDINGS.md) | [Key bindings](UserDocs/en/KEYBINDINGS.md) |
| [設定・プロファイル](UserDocs/PROFILES.md) | [Profiles and settings](UserDocs/en/PROFILES.md) |
| [ビルド](UserDocs/BUILD.md) | [Build](UserDocs/en/BUILD.md) |
| [サポート](UserDocs/SUPPORT.md) | [Support](UserDocs/en/SUPPORT.md) |
| [更新履歴](CHANGELOG.md) | [Changelog](CHANGELOG_en.md) |

## 重要な注意・免責

MidFDはファイルのコピー、移動、削除、名前変更、アーカイブ操作などを行います。重要なファイルを扱う前に、必要なbackupを用意してください。

本ソフトウェアは無保証で提供されます。本ソフトウェアの使用または使用不能によって発生した損害について、開発者は責任を負わず、個別の復旧や補償を保証しません。内容を理解したうえで利用してください。

## ビルド

MidFDは .NET 10／Windows Formsアプリケーションです。

```powershell
dotnet build .\MidFD.csproj
```

詳しくは [UserDocs/BUILD.md](UserDocs/BUILD.md) を参照してください。

## バージョン表記

日付ベースのversionを使用します。

- `vYYYY.MM.DD`
- 必要に応じて `vYYYY.MM.DD.N`

アプリのversion情報には、release versionとbuild元commitを含めます。不具合報告時は、GitHub Releaseのversionとアプリ内versionを併記してください。

## 不具合報告・要望

[GitHub Issues](https://github.com/tk999jp/MidFD/issues)から報告してください。可能な範囲で次を添えてください。

- MidFDのversion
- Windowsのversion
- 機能範囲と操作方式
- 操作手順
- 期待した結果と実際の結果
- エラーメッセージ、スクリーンショット

詳しくは [UserDocs/SUPPORT.md](UserDocs/SUPPORT.md) を参照してください。

## 作者と関連チャンネル

MidFDは個人開発ソフトウェアであり、作者の活動を応援していただく「チャンネル応援ウェア」としても公開しています。チャンネル登録は利用条件ではありません。

- [よろずごとゆっくり解説](https://www.youtube.com/@ch-tk)
- [小さな物語の停車駅](https://www.youtube.com/@ch-tk_station)

チャンネルはMidFDの正式なサポート窓口ではありません。

## ライセンス

Apache License 2.0で公開しています。詳細は [LICENSE](LICENSE) を参照してください。
