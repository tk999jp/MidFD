# 更新履歴

利用者向けの主な変更概要です。内部の開発ログやtest追加は原則として記載しません。

## v2026.12.20 — 転送管理・内蔵メディア再生・Windows連携・多言語対応

### Browser・ナビゲーション
- 縦型／横型タブでカテゴリ間のD&D移動に対応。パス・選択・Mark・履歴等を保持します。
- UNCサーバールートの共有一覧を非同期取得し、共有へ直接移動できるようにしました。
- Logdskとコピー・移動先入力の履歴選択操作を統一。初回のメインウィンドウは1280×800を基準に作業領域内で表示します。

### ファイル操作・転送管理
- コピー・移動管理（Shift+T）を追加。対象・宛先の事前登録、D&Dでの追加、実行・待機・停止・中止・再開、履歴を管理できます。宛先未設定で登録可能です。
- 通常C／Mは対象一覧・宛先を確認して即時実行。対象除外、管理転送への優先割込みと残作業の自動再開に対応します。停止・中止・画面退避を区別し、成立済み分のUndo／Redoを扱います。再起動後のタスク自動実行は行いません。
- D&Dのディレクトリ行解決・同一ドライブ既定Move（異ドライブ／CtrlはCopy、ShiftはMove）、衝突・中止確認Dialogの進捗ウィンドウ前面表示を改善。転送上書き・設定DB・展開・管理ゴミ箱台帳失敗時のデータ保護を強化しました。

### Windows連携
- Windows標準シェルメニューを統合。MidFD固有項目をサブメニュー／上部直接表示から選べます。MidFD独自項目（`MidFDメニュー(M)`／`MidFD Menu(M)`等）はMidFDの表示言語に従い、Windows Shell・外部拡張由来の項目はOS側の表示言語に従います。SendTo連携を改善し、選択対象へのショートカット作成を追加しました。

### 圧縮・ZIP連携
- MidFD簡易圧縮Dialogでまとめて圧縮／個別圧縮、対象種別、出力プレビューに対応。形式に応じた圧縮レベル・分割指定と書庫単位の進捗表示を改善し、7-Zip異常時はUI言語に合わせた概要と終了コード・詳細を表示します。
- Drag ZIPの外部受け渡しに加え、Ctrl+Shift+MでMark対象をZIP化してファイルクリップボードへコピーできます。Drag ZIPはMarkあり時にMark対象のみを収録し、未Markの掴んだ項目を自動追加しないよう是正しました（Markなし・項目上はその項目のみ、Markなし・空白は実行しません）。

### 検索・入力
- 従来のFD系 @ キー検索に加え、卓駆★を意識した Shift＋英字検索を選べます。後者では @ が検索優先／通常コマンド優先の切替となり、次の @ まで保持します（JIS／US／AltGr配列対応）。操作Profileや保存済みキー割当は変更しません。
- 内容検索で指定した文字コードを検索結果からのViewerプレビューへ引き継ぎ、CSV／TSVプレビューでも表形式を保った文字コード切替に対応しました。

### 内蔵MidPlayer
- 対応音楽・MIDI・KAR・CUEのEnterを内蔵再生へ統一し、音声Ctrl+Enterと従来のffplay専用連携を廃止。内蔵対象外音声はWindows関連付け、動画はMedia Foundationを使用します。Zと一般外部ツール登録は維持します。
- BrowserからPlaylistへファイル・フォルダーを直接追加でき、直下／再帰追加、M3U／M3U8読込・保存、従来文字コードのPlaylist／CUE自動判定と候補選択、編集Playlistと再生順管理に対応します。動画・MIDIの対応速度設定、再生・音量操作を改善しました。
- 10バンドEQ、DSP、ReplayGain、7種類のVisualizerと3段階の演出強度を利用できます。EQ／DSP／VIS／LIST直接ボタン、共通EQ／DSPパネルを整備しました。
- MIDIの鍵盤・ピアノロール・落下ノーツ・MelodyTap、SoundFont／SFZ／外部MIDI出力、SF2音量自動補正、ソフトウェアMIDIの実PCM表示切替に対応します。

### 設定・多言語
- 日本語／英語UI（「表示 → 言語」の自動／English／日本語、または設定画面）、自動言語選択、OS地域設定との独立、追加言語pack、保存後の再起動による言語反映、およびOS表示言語・文字体系に応じた等幅フォント自動選択・試用欄・実効／代替フォント名表示に対応しました。OS言語変更時も保存済み明示フォント名を保持します。
- 初回・基本セットアップを一画面構成へ再編（「注意が必要な機能」カテゴリ廃止、ツールバー新規既定ON、表示言語の最上部配置、2列均衡レイアウト）。
- 設定画面を左階層メニュー・6大カテゴリの連続ページへ再構成。中カテゴリへの移動、可変サイズ、スクロール操作、内蔵メディア設定の一元化を改善し、選択不能な動画エンジン欄を削除しました。

### 保存・互換性
- QuickAccess、MarkSlot、外部ツール定義、Command Palette利用履歴を共用ユーザーデータDB（SQLite）へ移行。旧JSONは正常取込後に退避し、失敗時は保全します。既存の設定・Workspace・管理ゴミ箱DBとは別です。
- 更新前に実行フォルダーと使用中の設定・データをバックアップしてください。旧版へ戻す場合は更新前のバックアップを使用します。

### 応答性・不具合修正
- Browser右クリック表示、転送進捗集計・履歴検索、設定画面初期化・描画、再生トラック切替を改善しました。
- CP932のText／Binary判定、転送終了時の状態管理、Workspace保存保護、圧縮・解凍中止時のデータ保護等を改善しました。

### 配布・公開情報
- Windows x64のStandard FDD ZIPを維持し、共有MidPlayer.Playbackと再生依存DLL、第三者ライセンス・Noticeおよび対応するTagLibSharpソース提供資料を同梱します。.NET 10 Desktop Runtimeは別導入です。
- Standalone実行ファイル、Full追加DLL、LibVLC／SkiaSharp、SoundFont／SFZ音源は同梱しません。
- 日英利用者文書と公式サイト英語入口、日英での不具合・要望報告案内を整備しました。

## v2026.11.09 — コマンド体系の統合・画像／動画表示とファイル操作の改善

### 追加・操作変更

- 画像・動画を同梱のMidPlayerで表示・再生します。Browserの動画Enter／Ctrl+Enterはprofileにかかわらず内蔵再生、Vは内容probeによる明示Previewで通常動画はBinary表示、音声Enter／Ctrl+Enterはffplayで外部再生、ZはWindowsの関連付けで開きます。動画EnterはPreviewFollowから始まり、再生・一時停止中は表示を固定します。
- 設定の「画像デコーダー」でSusie `.spi`／`.sph` pluginを登録・検査し、拡張子ごとにdecoderを選べます。Browser Enterは有効なpluginの検査済みmetadataに合う形式をMidPlayerで開きます。対応形式はpluginごとに異なります。
- BrowserのVはfile内容からText／LargeText／Binaryを選ぶ明示Previewで、通常動画はBinary表示です。BrowserのEnterはMarkdown、CSV／TSV、SQLiteなどを含む対象別Viewerへ進みます。Text ViewerではLで文字コード、Wで折り返しを切り替えます。
- Grep結果のEで選択hitを外部Editorへfile／行／列付きで渡せます。対応Editorを選択すると推奨引数を提案し、既存のcustom引数は維持します。
- Grep結果のOutput／`Ctrl+Shift+O`で通常完了またはpartial終端snapshotを出力できます。partial結果は不完全理由と、該当時は除外record数を含みます。
- FDCompatible profileで`Ctrl+1〜9`／`Ctrl+NumPad1〜9`からDrive A〜Iへ移動できます。Standard profileの表示mode切替を保ち、両profileで数字1〜9による表示列数変更を使えます。
- Browserの全path入力から選択fileへ移動でき、非active tabの配色変更も一覧へ反映します。

### コマンド体系・カスタマイズ

- Command IDとCommand Registryを拡充し、対応する操作の識別子、表示名、説明、カテゴリなどを整理しました。キーボード、Functionバー、メニュー、右クリックメニュー、マウスジェスチャー、Command Paletteなど、複数の操作入口を同じコマンド体系へ接続する範囲を拡大しました。
- Command DispatcherからApplication層へ操作を接続する構造を整理しました。実際のファイル操作や状態管理の責務は従来のApplication層が担います。
- コマンド一覧画面でカテゴリ別の表示と全カテゴリ検索に対応し、Command IDやカスタマイズ可否などを確認しやすくしました。
- キー割り当ての識別子を正規化し、対応する旧設定値の移行・互換処理を拡充しました。

### 修正・改善

- 内容検索のpartial結果を保持し、未完了理由と除外数を含めて確認・出力できるようにしました。検索切替・cancel後に古い非同期結果を新しい結果へ適用しません。
- FileDrop／Outlook添付の部分失敗・skip・cancelを結果へ反映し、確認中の再入操作や一時fileの残留を抑えます。
- 設定・Workspace Snapshotの不正／過大payloadを読込・保存前に検査し、既存dataの保護と失敗理由の表示を整えました。
- 画像・動画の切替／終了、Viewerの入力、Browserの非同期一覧更新を調整しました。

### 設定・互換性

- 旧`VideoEnterPlaysExternal`値は互換用に読み書きしますが、Browser動画Enterの再生先は切り替えません。動画のWindows関連付け起動はZ、音声のffplay未検出時はWindowsの関連付けを使います。
- QuickAccessの`Commands`欄は廃止しました。既存`quickaccess.json`の同欄は読み飛ばし、Bookmarks／Aliases／Recentsの通常保存時に再出力しません。外部toolは「外部連携」から引き続き実行できます。
- Workspace Snapshotの1件のpayload上限は16MiBです。上限を超える既存payloadは復元・JSON出力できない場合があります。
- Susie HostのDIB出力は8bpp BI_RGB palette、24／32bppを扱います。RLE8は非対応です。

### 配布・必要環境

- v2026.11.09のStandard配布はMidPlayer Lite DLLをMidFD内で使います。Full追加DLLとMidFDなしで起動できるMidPlayer.exeはStandard配布に含みません。Susie Hostはx86／x64別processです。MidFD用.NET Desktop Runtime x64が必要で、32-bit `.spi` pluginには追加でx86 runtimeが必要です。
- 標準配布はMedia Foundationを使い、LibVLCおよびSkiaSharp依存を含みません。外部字幕は利用できません。WebPは標準Preview形式ではありませんが、対応するSusie pluginを登録すればBrowser Enterで利用できます。SusieHostはx86／x64別processです。ffplayは音声外部再生用の任意toolで、動画再生にffmpeg／ffprobeは必要ありません。

## v2026.10.05 — 内容検索・Browser操作・一覧表示の改善

### 追加・操作変更
- 配下fileの内容検索、文字コード選択（Auto／UTF-8／Shift_JIS／UTF-16 LE／UTF-16 BE）、検索中の結果表示とPreview。結果Filter／一覧出力は検索完了後に利用。
- 内容検索用ripgrep 15.2.0を同梱。実際のengine／version表示、PATH上のrgと内蔵検索へのfallback。PCRE2は非対応。
- 一覧Filterと配下Searchの独立した条件入力、検索結果からの確認tab／Preview／再検索／一覧出力。
- タブ間の戻る／進む／履歴一覧、同カテゴリ内のタブグループと復元、複数directoryの一括タブ追加。ファイル操作とタブ追加を共通Undo／Redoで直前順に処理。
- @による頭文字ジャンプ、Windows「プログラムから開く」、マークfileの既定アプリ一括起動、Explorerで対象表示、OS file clipboardコピーの操作整合。
- 新規fileの拡張子preset設定、入力割り当てのキー別編集、profile連動配色とprofile別custom色保持、Workspace Snapshotの個別ON／OFF。
- 一覧表示に拡張子の開始位置を揃える「拡張子整列」modeを追加。
- eXecのCommand／Arguments／Working Directory独立指定と、未設定・不存在の外部Editorからnotepadへのfallback表示。

### 修正
- 未対応settings payloadと読込失敗dataの上書き保護、Snapshot同名importの保護。
- 多量Markのタブ復元を改善。
- 自己／子孫へのcopy・move拒否、外部FileDropの一時source保持、Outlook添付dropの部分結果反映、管理ゴミ箱の復元cancel・maintenance競合。
- Text PreviewのURL処理、LargeTextの超長行・境界hit検索、検索変更後の古い結果、画像切替後の減色結果と動画Preview終了処理。

### 配布・互換性
- rg.exeとripgrep license／manifestを配布し、固定bundleのversion／SHA-256をpackage生成時に検証。build時のrg network downloadは不要。
- .NET 10 Desktop Runtime、Portable／Installed保存root、settings payload version 1を維持。7-Zip／ffmpeg／ffprobe／ffplay等の外部toolの扱いは変更しません。

## v2026.08.11 — 縦型タブ・Browser操作・Viewerの改善

### Browser・ファイル操作

- 一覧の上下・左右・page移動、tab／categoryを使った作業場所の切り替え、tabの固定・close、QuickAccess、breadcrumb、directoryを新しいtabで開く導線、tab追加位置の設定を整理しました。
- 同名directoryのcopy／move／pasteを既存内容を保持するmerge操作へ統一しました。symlink／junctionはリンク先へ再帰せず、リンク自体として扱います。
- BrowserからのDrag & Dropで、同名directoryのcopy／moveをmergeできるようにしました。fileの型不一致やcollisionのCancelは従来どおり安全に停止します。
- Browserの外部入力に含まれる画像URLについて、public addressの検証、DNS／redirect再検証、size／timeout、temporary file確定を行うよう安全化し、UNC／大容量directoryを含む一覧更新と操作の応答性を改善しました。
- マップされたネットワークドライブのUsed／Free情報を非同期で取得し、容量取得中も一覧移動や操作を妨げにくくしました。

### Mark・MarkSlot

- MarkSlot管理画面と通常画面の役割を整理しました。
- Drag ZIP、clipboard、ファイル操作後のMark保持と、リンクを含むcopy／moveの結果判定を整理しました。

### 入力・Viewer

- 主要なBrowser操作をCommand IDとdispatcherへ接続し、Menu／ContextMenu／Command Palette／double-clickの実行先を整合させました。
- 「開く」はEnterと同じ対象別動作として統合し、`..`では親directoryへ移動、directoryはMidFD内、fileは対象別openを行います。「既定アプリで開く」はfileをWindows関連付け、directoryをExplorerで開く別操作です。
- Command Paletteに「開く」を追加し、Functionバーの短縮表示を`open`へ整合させました。
- Functionバーのprofile／modifier／slot別割り当てで、明示的な未割り当て、選択slotの既定復帰、現在profile全体の既定復帰を整合させました。
- V／FD互換Shift+F9の明示Previewは、内容を判定してText／LargeText／Binary／Markdown／CSV・TSV／SQLite等のMidFD内Viewerへ表示します。file double-clickはOS既定openの別契約として保持します。
- X／FD互換F2はコマンド実行Dialogとして統合し、Enter／V／Z／Xの役割を分離しました。
- Markdown Rendered表示の同一文書内リンクはViewer内で移動し、`http`／`https`以外のschemeや相対pathの外部起動を拒否します。表示modeは設定とViewer下部StatusStrip右端から切り替えられ、Rendered右クリックでは選択部分を含む元Markdown block、link／画像の記述をコピーできます。fileと同じdirectory配下の相対PNG／JPEG／GIF画像だけをinline表示し、ブラウザ由来の標準右クリックmenuと別window起動は表示しません。
- ZIP fallbackは展開root配下の既存junction等のreparse pathを経由した書込みと、既存reparse destinationへの上書きを拒否します。unsafe entryは書込み前に検出し、通常のnested directory展開と既存file overwriteは保持します。
- tab、category、menu、Command Paletteの操作を安定化し、入力割り当てのprofile／modifier／slot表示を整理しました。

### 初回設定

- 初回セットアップ、設定復旧、表示色、外部tool設定の導線を整理しました。既存設定形式は変更していません。
- 初回／基本セットアップから縦型／横型のタブ表示を選択できるようにしました。新規の初回セットアップでは縦型（推奨）を表示し、既存の保存済みタブ表示設定は維持します。

## v2026.07.24 — ファイル操作・Mark・初回セットアップの改善

### 初回／基本セットアップ

- 初回セットアップを「基本機能のみ」「便利機能まで使う（推奨）」「すべての機能を使う」の3段階へ再構成しました。
- 各段階に含まれる機能を常時表示し、個別変更時は「個別設定」として扱うようにしました。
- 操作方式、配色、7-Zip、動画ツール、外部エディタを同じ画面から確認・変更できるようにしました。
- 操作方式を実際に変更した場合のみ、MidFD標準／FD・WinFD互換に対応する標準配色へ連動するようにしました。画面を開いただけでは保存済み配色を上書きしません。
- 初回起動時は設定を直接保存し、設定画面から再表示した場合は［適用］または［OK］で保存する契約へ整理しました。

### 表示・パス移動

- ファイルサイズの `Bytes` 表示で、実byte数を正しく表示するよう修正しました。
- ヘッダーへパンくず表示を追加し、直接パス入力と切り替えられるようにしました。
- `Ctrl+L`または直接入力欄で、`%TEMP%`などの環境変数を含むpathへ移動できるようにしました。
- 属性／日時変更画面をcompact化し、日時の数値segment入力、自動field移動、calendar選択に対応しました。
- UTF-16 LE／BEのpreviewとbinary判定を補正しました。
- Mark数とMark sizeの表示を操作直後にも更新し、Mark解除やdirectory移動後の残留表示を補正しました。
- 大量項目や更新頻度の高いフォルダで、一覧更新・selection・Mark操作が固まりにくいよう調整しました。

### Mark・MarkSlot

- 大量フォルダの一括Markで、現在表示中のページだけでなく読み込み済みデータ全体を対象にするよう修正しました。
- コピー、移動、圧縮、解凍などの後も、実体が残っているMarkを維持するようにしました。削除・移動済みの項目は結果に応じて除外します。
- MarkSlot通常画面を保存・復元中心に簡略化し、詳細表示と管理操作を別画面へ分離しました。
- MarkSlot管理画面で、選択中slotと現在Markを分けて確認できるようにしました。

### Drag ZIP・圧縮

- Browserの項目上だけでなく、空白部分から現在MarkをDrag ZIPとして外部アプリへ渡せるようにしました。
- directoryを含むDrag ZIPで配下のfileを再帰的に収集し、同じfileが重複entryにならないよう修正しました。
- 通常の圧縮画面を「自動」「7-Zip標準Dialog」「MidFD簡易Dialog」から選択できるようにしました。
- 自動モードでは `7zG.exe` の標準Dialogを優先し、利用できない対象や未導入環境ではMidFD簡易Dialogへfallbackします。
- 7-Zip標準Dialogを明示選択した場合は、利用できない理由を表示して処理を停止します。

### ファイル操作

- symlink／junctionのコピー・移動で、リンク先の実体へ再帰せず、リンク自体を同種のリンクとして再作成するよう改善しました。
- リンク作成に権限が必要な場合だけ起動する専用helperを追加しました。
- 異なるドライブ間のMoveを、copy完了後にsourceを削除する正式経路として整理しました。
- 同名directoryへのMove／Copyで、既存directoryとのmerge契約を維持するよう補正しました。
- 親directoryとその配下を同時Markした場合の削除対象重複を正規化しました。
- 現在directory外のMarkを含む削除では、確認Dialogで `Alt+Y` を必要とするようにしました。
- 個別operationの失敗やcancelが、無関係なBrowser操作を停止させないよう処理を局所化しました。

### MidFD管理ゴミ箱

- MidFD管理ゴミ箱を通常削除の選択肢として統合しました。
- ファイルメニューと設定画面から、退避中項目を確認・管理できるDialogを開けるようにしました。
- 一覧から選択復元、選択完全削除、すべて空にする、欠損record掃除を実行できるようにしました。
- 削除元と同じvolume／shareの `.midfd-trash` を使用し、記録されたpathと実体の整合を確認してから復元・削除するよう補正しました。
- 起動時に既存のゴミ箱実体を自動移動せず、現在記録されている場所をそのまま扱うようにしました。

### 設定

- SQLite設定DBの異常読込、backup復旧、既定値起動を整理しました。
- standalone backupを最大5世代保持するようにしました。
- 読込不能な新しい `PayloadVersion` を既定値で上書きせず、元payloadを保持するよう修正しました。
- 設定のimport後、再起動せず現在の画面へ反映するよう改善しました。
- import／export時のbackup状態と一部失敗を結果Dialogへ表示するようにしました。

### 配布

- リンク作成用 `MidFD.FileOperationHelper.exe` をbuild／publish対象へ追加しました。
- 配布ZIP内の `README_FIRST.txt` をversion非依存の起動案内へ変更しました。
- 公開文書を現在の実装sourceに合わせて再整理しました。

## v2026.07.04 — .NET 10移行とQuickAccess／メディア再生改善

### 配布・実行環境

- 公開buildを .NET 10／Windows x64へ移行しました。
- Framework-dependent ZIPを基本配布とし、.NET 10.0 Desktop Runtimeの案内を同梱しました。
- 7-Zip、ffmpeg、ffprobe、ffplayは同梱しない構成です。

### QuickAccess・設定

- QuickAccessへカテゴリ列、カテゴリfilter、カテゴリ見出し、並べ替えを追加しました。
- 数字を含む検索語と `1`〜`9` の直接移動を両立しました。
- アプリ設定の正本をSQLite (`Data\Settings\settings.db`) へ移行しました。
- Portable既定を維持しつつ、Installed profileの明示opt-inを追加しました。

### 操作・表示

- Command Paletteを機能・設定検索へ拡張しました。
- Explorerへのdrag-outとDrag ZIPの互換性を改善しました。
- Markdown／SQLiteのread-only previewを追加しました。
- 動画のEnter外部再生設定と音声外部再生を整理しました。
- 一覧、タブ、ステータス表示のfont・幅・配色設定を拡張しました。

## v2026.06.14

### 追加・改善

- カテゴリのdrag並べ替えと、カテゴリ別タブ一覧を追加しました。
- QuickAccess名、タブ状態、メニュー状態の同期を改善しました。
- Managed Trash保持期限処理とDrag ZIP一時file整理を修正しました。

## v2026.06.07

### 操作カスタマイズ

- Browserキーバインド、Functionバー4layer、マウスジェスチャーを設定可能にしました。
- HelpメニューへCommand一覧を追加しました。
- FD／WinFD互換shortcutと一覧表示modeを整理しました。

### Viewer・clipboard

- 画像の矩形選択copy、回転・反転、画像情報表示を追加しました。
- 設定ON時のclipboard text file化と、貼り付け作成fileのUndoを追加しました。
- 外部ツール起動時のpath検証とargument受け渡しを改善しました。

## v2026.05.20

- 初回セットアップ画面を追加しました。
- 動画tool folder、7-Zip、外部editorの設定導線を追加しました。
- メディアファイルのEnter動作を選択できるようにしました。
