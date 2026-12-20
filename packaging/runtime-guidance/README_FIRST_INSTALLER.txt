MidFD 軽量インストーラー版
=================================

Windows 10／11 64bit向け。.NET 10 Desktop Runtime x64が必要です。32bit Susie SPIを利用する場合はx86も追加します。Runtimeは同梱しません。不足時はMicrosoft公式 https://dotnet.microsoft.com/download/dotnet/10.0 からDesktop Runtimeを導入してください。.NET SDKやInno Setupは一般利用者には不要です。Runtimeの導入・更新は通常のMicrosoft提供手段を使用し、MidFD SetupはRuntimeを自動導入・更新・削除しません。
MidFDはユーザー単位で導入します。既定のインストール先は %LOCALAPPDATA%\Programs\MidFD です。
設定はInstalledプロファイルを使い、設定DB等は %LOCALAPPDATA%\MidFD、共用user_data.dbは実行フォルダーの Data\Settings に保存します。

更新前にMidFDを終了し、実行フォルダー・設定・利用者データをバックアップしてください。
旧Portable版から他のインストール先へ自動移動する機能ではありません。必要に応じて設定のエクスポート／インポート等を使い、元のデータを保持してください。
アンインストールはWindowsのインストールされているアプリから行います。利用者データは保持する構成です。データの手動削除はバックアップ後に行ってください。

ripgrepは同梱済みです。7-Zip、外部エディタ、Susie plugin、SoundFont／SFZ音源は別途必要に応じて用意してください。対応する音楽・MIDI・CUEはEnterで内蔵MidPlayerで開き、内蔵対象外の対応音声はEnterでWindowsの関連付けを使います。音声のCtrl+Enterは未割当です。
詳しい導入・更新・保存先は UserDocs/INSTALL.md を参照してください。
公式配布元: https://github.com/tk999jp/MidFD/releases
公式サイト: https://tk999jp.github.io/midfd/
