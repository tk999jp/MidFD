# 導入・更新・アンインストール

[English](en/INSTALL.md) · [トップ](../README.md)

公式サイト: https://tk999jp.github.io/midfd/  
公開配布元: https://github.com/tk999jp/MidFD/releases

## 配布形式

| 形式 | 用途 | 必要Runtime |
|---|---|---|
| MidFD-win-x64.zip | Portable、従来の展開型。任意の書込可能フォルダーで利用 | .NET 10 Desktop Runtime x64、32bit Susie使用時はx86も |

Standard機能を提供するZIP配布です。Windows 10／11 64bit向けです。GitHubのSource code ZIPはソースコードであり実行用パッケージではありません。

ZIPを書込可能な場所に完全に展開し、MidFD.exeを起動してください。Runtimeは同梱しません。不足時は [Microsoft公式.NET 10ダウンロード](https://dotnet.microsoft.com/download/dotnet/10.0) のDesktop Runtime x64（32bit Susie利用時はx86も）を導入してください。通常起動に管理者権限は不要です。リンク作成等の一部操作でのみ既存Helperの権限確認が出る場合があります。

## 更新前にバックアップする

1. 転送・編集が終わったことを確認し、MidFDと関連Playerをすべて終了します。
2. 旧実行フォルダー全体（Data、Backups、旧JSON、追加した言語pack等を含む）を別の書込可能な場所にコピーします。Installedプロファイルを使用している場合は `%LOCALAPPDATA%\MidFD` もバックアップします。
3. 外部tool、SoundFont／SFZ、Susie plugin等を別フォルダーに置いている場合、その実体と登録先も確認します。
4. ZIP版は新しいZIPを別フォルダーへ展開して内容を確認したうえで、既存実行フォルダーの利用者データを削除せずプログラムを更新します。更新時にデータフォルダー全体を置換・初期化しないでください。

## 設定・利用者データの保存先

| 種類 | Portable | Installed |
|---|---|---|
| 設定DB・Workspace・管理ゴミ箱DB・バックアップ | 実行フォルダー | %LOCALAPPDATA%\MidFD |
| 共用ユーザーデータDB（QuickAccess、MarkSlot、外部ツール定義、Command Palette利用履歴） | 実行フォルダーの Data\Settings\user_data.db | 同左 |

旧JSONからの取込成功後は旧ファイルが .bak（競合時は番号付き）に退避されます。失敗時は旧ファイルを保全します。未対応の設定PayloadVersionを無断で上書きしない設計です。旧版へ戻す場合は、新版が更新したDBをそのまま旧版に渡さず、更新前のバックアップを使ってください。

別のPortableフォルダーへの移行は元のデータを保持し、必要な設定は設定画面のエクスポート／インポート等を使ってください。設定JSONの移行だけでQuickAccessやMarkSlotなどのすべてのデータが移るわけではありません。利用者データ移行が必要な場合は、元・先の保存場所を確認してからコピーしてください。

## アンインストール

ZIP版にはアンインストーラーはありません。実行フォルダーを削除するとPortableデータも失うため、バックアップ後に削除してください。

## 配布物の確認

GitHub Releaseのファイルと対応する .sha256 を確認します。PowerShellで `Get-FileHash -Algorithm SHA256 .\MidFD-win-x64.zip`を実行し、掲載された値と一致することを確認してください。ハッシュ一致はファイルの同一性確認であり、発行元の証明書署名の代替ではありません。

署名の有無、WindowsのSmartScreen等の警告はRelease案内と実際の状態を確認してください。管理されたPCで組織の実行制限を回避しないでください。

配布ZIPには `THIRD-PARTY-NOTICES.txt`、`licenses/third-party/` 配下の依存ライセンスおよび対応するTagLibSharpソース提供資料、`licenses/ripgrep/` を収録します。再配布時には同梱資料を確認してください。
