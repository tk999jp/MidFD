# Build MidFD

[日本語](../BUILD.md) · [Overview](../../documents_en.md)

Use Windows, Git and the .NET 10 SDK. Visual Studio with the .NET desktop workload is optional. Clone the public source repository and build from its root:

    git clone https://github.com/tk999jp/MidFD.git
    cd MidFD
    dotnet build .\MidFD.csproj
    dotnet build .\MidFD.csproj -c Release -r win-x64

Debug output is normally under bin\Debug\net10.0-windows; the RID-specific Release output is under bin\Release\net10.0-windows\win-x64. Start MidFD.exe from the matching output directory. The first launch opens Setup. Ordinary build output is not a formal release package.

## Local packages and release candidates

    powershell -ExecutionPolicy Bypass -File .\scripts\package-local.ps1 -Mode Portable -OutputDirectory artifacts\local-package-standard

Use a new output directory. MidFD uses the shared MidPlayer.Lite and MidPlayer.Playback assemblies in-process. Susie x86/x64 hosts are separate processes. Full and standalone configurations are separate optional local packages (-IncludeFull, -IncludeStandalone); do not treat these as the Standard release. Media Foundation is the video backend; Standard includes playback dependencies but not standalone MidPlayer.exe, MidPlayer.Full.dll, LibVLC/SkiaSharp or SoundFont/SFZ files. The upcoming official release is the Standard framework-dependent ZIP only.

For a formal candidate, use a clean committed HEAD and the canonical release script with the planned tag:

    powershell -ExecutionPolicy Bypass -File .\scripts\publish-release.ps1 -ReleaseTag vYYYY.MM.DD

The script injects release version and candidate SHA, publishes framework-dependent Windows x64 files, creates artifacts/release/MidFD-win-x64.zip, extracts and validates contents/version/runtime exclusions, and writes the SHA-256 file. -AllowDirty is development-only; -SelfContained is rejected. The planned tag does not create a Git tag or publish a release. Use the existing release verification procedure before public distribution.

The bundled ripgrep 15.2.0 comes from the repository's fixed bundle, not a network download during build. Keep rg.exe and licenses/ripgrep files. The release script validates version/hash and third-party license closure. 7-Zip is optional and configured or detected (7z.exe/7zG.exe).

The formal Standard ZIP retains `licenses/THIRD-PARTY-NOTICES.txt`, the manifest and dependency licenses under `licenses/third-party/`, and corresponding TagLibSharp source materials. The package gate checks the actual dependency closure.

## Data protection

Settings use Data\Settings\settings.db in the active profile. Shared user data is Data\Settings\user_data.db in the application directory. Legacy JSON files may be migration inputs. Do not commit real databases, backups, user paths, credentials, bin/obj, publish outputs or logs. Preserve file-operation safeguards, readonly behavior and storage compatibility. See [Installation](INSTALL.md) and [Profiles](PROFILES.md).
