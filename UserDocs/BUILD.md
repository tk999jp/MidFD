# ビルド方法

[English](en/BUILD.md) · [トップ](../README.md)
MidFD は、Windows 向けの .NET アプリケーションです。

このページでは、ソースコードから MidFD をビルドする方法を説明します。

## 対象環境
MidFD は Windows 環境での利用を前提にしています。

| 項目 | 内容 |
|---|---|
| OS | Windows |
| .NET | .NET 10 SDK |
| プロジェクト | MidFD.csproj |
| UI | Windows Forms |

## 必要なもの
ビルドには、次の環境が必要です。

- Windows
- .NET 10 SDK
- Git
- 必要に応じて Visual Studio または Visual Studio Code  

Visual Studio を使う場合は、 .NET デスクトップ開発ワークロードを入れてください。

## ソースコードの取得
GitHub からソースコードを取得します。

```powershell
git clone <repository-url>
cd MidFD
```

`<repository-url>` は、公開リポジトリのURLに置き換えてください。

## ビルド

PowerShell でリポジトリのルートに移動し、次のコマンドを実行します。

```powershell
dotnet build .\MidFD.csproj
```

ビルドに成功すると、Debugビルドの出力は通常次の場所に作成されます。

```text
bin\Debug\net10.0-windows\
```

## 実行

ビルド後、次の実行ファイルを起動します。

```text
bin\Debug\net10.0-windows\MidFD.exe
```

PowerShell から直接起動する場合は、次のように実行できます。

```powershell
.\bin\Debug\net10.0-windows\MidFD.exe
```

## 初回起動（初回セットアップ）

初回起動時は、「MidFD 初回セットアップ」画面が表示されます。

この画面では以下の項目をまとめて設定できます。

- **機能範囲**: 初回は「便利機能まで使う（推奨）」presetが選択され、前回状態復元、mouse gesture、Functionバー説明、breadcrumb表示がONになります。Browserの動画Enterはpresetにかかわらず内蔵MidPlayerで再生します。
- **注意が必要な機能**: MidFD管理ゴミ箱、Drag ZIP、内容一覧manifest、clipboard text貼り付けは上記presetではOFFです。Full presetではONになり、各項目は個別に変更できます。
- **Workspace Snapshot**: 独立したcheckboxで切り替えます。PracticalStable presetでは既定OFF、Full presetでは既定ONです。
- **UI言語**: 日本語・英語等から指定し、設定保存後の再起動で反映します。
- **操作方式／外部アプリ**: MidFD標準またはFD互換を選択できます。外部アプリ欄は7-Zip実行file、外部editor実行fileを設定し、自動検出状態も確認できます。

初回セットアップの推奨状態は画面の「便利機能まで使う（推奨）」presetに一致します。設定は後から個別に変更できます。

設定は後から「設定」画面でいつでも個別に変更可能です。また、初回セットアップ画面自体を設定画面の「全般 → 基本設定」から再表示することもできます。

詳しくは [PROFILES.md](PROFILES.md) を参照してください。

## Releaseビルド

Release構成でビルドする場合は、次のコマンドを使用します。

```powershell
dotnet build .\MidFD.csproj -c Release
```

出力先は通常次の場所です。

```text
bin\Release\net10.0-windows\
```

## publish

ローカルで発行する場合は、次のように実行します。

```powershell
dotnet publish .\MidFD.csproj -c Release
```

publish出力は通常次の場所に作成されます。

```text
bin\Release\net10.0-windows\publish\
```

MidFDの画像・動画Viewerは `MidPlayer.Lite.dll` を同一process内で利用し、Viewer表示に `MidPlayer.exe` やNamed Pipeを使いません。Susie Hostはx86／x64別processとして別projectからbuildします。

MidFD配布ZIPと単独起動用MidPlayer配布ZIPは別々に生成します。動画再生はMedia Foundationのみです。MidFDは共有 `MidPlayer.Playback.dll` と、内蔵音声／MIDI再生に必要なNAudio・TagLibSharp runtime DLLを同一processで利用するため、これらをMidFD ZIPへ含めます。Standalone実行fileはMidFD ZIPへ含めません。Full機能構成では `MidPlayer.Full.dll` を追加します。Standalone ZIPは `-IncludeStandalone` で別途生成し、音声依存は共有Playback DLL経由で含まれます。SoundFont／SFZ音源fileは同梱しません。build／intermediate出力は構成別領域へ分離されます。

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\package-local.ps1 -Mode Portable -OutputDirectory artifacts\local-package-standard
```

既定ではMidFD ZIPだけを生成します。MidFD Full機能構成を含める場合は`-IncludeFull`、Standalone用の別ZIPも同時生成する場合は`-IncludeStandalone`を指定します。既存の出力directoryを再利用せず、新しい`-OutputDirectory`を指定します。

次回正式公開はStandard構成のframework-dependent ZIPのみです。Installer・Full・Standaloneの正式公開は含みません。

## Release ZIP 作成 (scripts/publish-release.ps1)

内容検索用ripgrep 15.2.0はrepository内の固定bundleからbuild／publish出力へコピーします。build時にrgをnetwork downloadしません。配布rootの `rg.exe` と `licenses/ripgrep/` の `LICENSE-MIT`、`UNLICENSE`、`COPYING`、`manifest.json` を保持します。release scriptは共通の `scripts/ripgrep-bundle.ps1` でversionとSHA-256を検証します。利用者によるrgの別途導入は不要です。

Release Candidate ZIPを作成する場合は、以下のPowerShellスクリプト（正本経路）を使用します。生成元はcleanなcommit済みHEADです。`ReleaseTag`は予定公開tagであり、Candidate生成時点でGit tagは作成しません。

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\publish-release.ps1 -ReleaseTag vYYYY.MM.DD
```

### 主要パラメータと仕様

- `-ReleaseTag` (必須): `vYYYY.MM.DD` 形式でリリースバージョンを指定します。
- `-AllowDirty` (オプション): ワーキングツリーに未コミットの変更がある状態での実行を許可します（開発検証専用）。この出力はformal Candidateとして扱いません。
- packageは.NET 10 Windows Desktop Runtimeのインストールを前提とする `framework-dependent`（ランタイム非同梱）です。MidFD／MidPlayer用にx64、32-bit Susie SPI pluginを使う場合はSusieHost32用にx86 Desktop Runtimeも必要です。`-SelfContained`はscriptで拒否されるため、self-contained package生成経路ではありません。

### スクリプトの動作概要

1. **バージョン情報の動的生成**: 指定された `ReleaseTag` から、Csproj用の各種バージョン値を動的に算出して注入します（例: `vYYYY.MM.DD` から `Version=YYYY.M.D`, `InformationalVersion=vYYYY.MM.DD` を生成）。
2. **安全性の検証**: 既定ではGitワーキングツリーがクリーンであることを確認し、HEADからCandidateSHAを固定します。`ReleaseTag`の既存Git refやHEAD一致はCandidate生成の前提にしません。
3. **発行と動的注入**: `/p:Version` や `/p:InformationalVersion` 等のパラメータを付与し、framework-dependentとして `dotnet publish`を実行します。これによりアセンブリおよび`Application.ProductVersion`に予定公開tagとCandidateSHAが埋め込まれます。
4. **ZIP作成と検証**: `artifacts/release/MidFD-win-x64.zip` を作成後、自動で `artifacts/release-test/` に再解凍して以下の検証を行います。
   - `MidFD.exe` の ProductVersion に指定タグおよびコミットハッシュが正常に含まれていることの確認。
   - 既定の framework-dependent ビルド時、解凍したパッケージに `coreclr.dll`, `hostfxr.dll`, `System.Private.CoreLib.dll` などのランタイム関連ファイルが含まれていない（非同梱である）ことの確認。
5. **SHA256ハッシュの出力**: 検証に成功した場合、ZIP のハッシュファイル `artifacts/release/MidFD-win-x64.zip.sha256` を出力します。Candidate確定後の公開承認を経て、別public runでtag作成／push、Release／Assets操作を行います。


正式Standard ZIPでは `licenses/THIRD-PARTY-NOTICES.txt`、`licenses/third-party/` のmanifest、依存ライセンスと対応するTagLibSharpソース資料を保持します。実際の依存関係との一致は配布Gateで検証します。

## 7-Zip連携

MidFD は 7-Zip の基本連携に対応しています。

7-Zip連携を使う場合は、7-Zip がインストールされている必要があります。

MidFD は設定または自動検出により、7-Zip の実行ファイルを探します。

利用する可能性がある実行ファイル:

```text
7z.exe
7zG.exe
```

7-Zip が見つからない場合、圧縮、解凍、CRC/SHA などの機能が利用できない場合があります。

## 設定ファイル

MidFD は、実行環境に設定ファイルを作成します。

主な設定例:

| ファイル                | 内容      |
| ------------------- | ------- |
| `<active-profile>\Data\Settings\settings.db` | 基本設定（SQLite） |
| settings.json       | 旧設定のmigration／import元（既存fileのみ） |
| `<AppBase>\Data\Settings\user_data.db` | QuickAccess／MarkSlot／外部ツール／Command Palette利用履歴等（SQLite） |
| external_tools.json 等 | 旧ユーザーデータJSONの移行元（既存fileのみ） |

個人環境のパスや外部ツール設定が含まれる場合があるため、公開リポジトリへ誤って含めないよう注意してください。

## Git管理に含めないもの

次のようなファイルやディレクトリは、通常Git管理に含めません。

* bin/
* obj/
* .vs/
* .dotnet/
* 個人用 settings.json
* 個人用 external_tools.json
* ローカルバックアップ
* publish出力
* 一時ファイル
* ログファイル

## ビルド確認用コマンド

公開前や変更後の確認には、次のコマンドを使用します。

```powershell
dotnet build .\MidFD.csproj
git status --short
```

空白や改行の問題を確認する場合は、次も使用できます。

```powershell
git diff --check
```

## 開発時の注意

MidFD はファイル操作を行うアプリケーションです。

開発中の変更では、次の点に注意してください。

* コピー / 移動 / 削除 / リネームの通常経路を壊さない
* ReadOnlyタブなどの事故防止ガードを弱めない
* 設定ファイルや保存形式を不用意に破壊しない
* 拡張機能向けの変更を標準機能へ不用意に影響させない
* 外部ツールや7-Zip連携は環境依存になりやすいことを意識する

## 関連ドキュメント

* [USER_GUIDE.md](USER_GUIDE.md): 基本的な使い方
* [PROFILES.md](PROFILES.md): 初期オプションとキー操作体系
* [KEYBINDINGS.md](KEYBINDINGS.md): キーバインド一覧
* [SUPPORT.md](SUPPORT.md): 不具合報告・サポート方針
