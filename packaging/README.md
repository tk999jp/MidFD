# MidFD 配布構成

## 次期公開候補（準備中）

今回のTask19は従来のStandard Framework-dependent Windows x64 ZIPのみを正式候補化する。

| 配布 | 生成経路 | 仕様 |
|---|---|---|
| MidFD-win-x64.zip | scripts/publish-release.ps1 | Framework-dependent、Portable既定 |

MidFD本体／FileOperationHelper／SusieHost64はx64、SusieHost32はx86。共有.NET 10 Desktop Runtime x64（32bit Susie利用時はx86も）を利用する。Runtime非同梱Gateを維持する。StandardにはMidPlayer.Liteと共有MidPlayer.Playbackを含む。Full追加DLL、Standalone MidPlayer.exe、LibVLC/SkiaSharp、音源データは含めない。

正式生成の基準と手順は [Docs/release_procedure.md](../Docs/release_procedure.md) に従う。予定ReleaseTagとclean CandidateSHAを固定し、ZIP・SHA256を照合する。開発用AllowDirty出力は正式Candidateにしない。

## Installer（延期）

既存Inno Setup定義・SCD/FDD試作・開発成果は保全するが、今回の正式配布・公開projection・必須検証には含めない。配置・Storage Profile・権限・Runtime保守責任を含む設計は後続判断。

## 検証

正式候補のStandard Gate、ZIP Gate、Version／SHA256、共有Runtime導入済み環境での起動、両bitness Host、旧ZIPからの更新・利用者データ保全。未確認範囲は明示する。Vector申請・コード署名は独立した後続判断。
