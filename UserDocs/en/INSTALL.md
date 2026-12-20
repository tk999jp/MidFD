# Installation, updates and removal

[日本語](../INSTALL.md) · [Overview](../../documents_en.md)

Download [MidFD-win-x64.zip](https://github.com/tk999jp/MidFD/releases) from Releases, not the source archive. The Standard distribution is a portable, framework-dependent Windows 10/11 x64 ZIP. Extract all files to a writable folder and start MidFD.exe. Install the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) for Windows x64, and the x86 Desktop Runtime if using 32-bit Susie SPI plugins. The runtime is not bundled. Normal startup does not require administrator privileges; the link creation helper may request elevation for specific operations.

## Updating

1. Finish transfers and close MidFD and associated players.
2. Back up the entire old application directory, including Data, Backups, legacy JSON and custom language packs. If using the Installed storage profile, back up %LOCALAPPDATA%\MidFD as well.
3. Preserve externally stored tools, SoundFont/SFZ files and Susie plugins and their configured paths.
4. Extract the new ZIP separately and inspect it before replacing program files in the existing directory. Do not overwrite or reset the entire data directory.

## Storage profiles

| Data | Portable | Installed |
|---|---|---|
| Settings DB, workspace, managed-trash DB, backups | Application directory | %LOCALAPPDATA%\MidFD |
| Shared user data (QuickAccess, MarkSlot, external tools, command usage) | Application directory: Data\Settings\user_data.db | Same |

After successful legacy JSON import, old files are retained with a .bak suffix (numbered if necessary). Failed imports preserve the original. Unsupported settings payloads are not silently overwritten. For a downgrade, restore your pre-update backup rather than passing a newer database to the old version.

Settings export/import is not a complete user-data migration. Check both storage locations before transferring data to another portable directory.

## Removal and verification

There is no uninstaller for the ZIP. Back up data before deleting the application directory. Compare the ZIP's SHA-256 with the corresponding release checksum:

    Get-FileHash -Algorithm SHA256 .\MidFD-win-x64.zip

A matching hash confirms file identity, not publisher signature. Check the actual signature and Windows security warnings; do not bypass organizational restrictions.

The ZIP includes `THIRD-PARTY-NOTICES.txt`, dependency licenses and corresponding TagLibSharp source-provision materials under `licenses/third-party/`, and `licenses/ripgrep/`. Review the bundled materials before redistribution.
