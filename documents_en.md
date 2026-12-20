# MidFD — Overview and features

[Home](README.md) · [日本語](documents.md)

MidFD is an independent, lightweight Windows file manager inspired by the keyboard-oriented workflow of FD. It is not a fully compatible implementation of the original FD.

![MidFD Browser](UserDocs/images/screenshot-browser-en.png)

## Download and requirements

Get the executable package, MidFD-win-x64.zip, from [GitHub Releases](https://github.com/tk999jp/MidFD/releases). Extract the entire ZIP to a writable directory. Windows 10 or 11 x64 and the .NET 10 Desktop Runtime x64 are required; install the x86 Desktop Runtime as well for 32-bit Susie plugins. The runtime is not bundled. Source code ZIPs are not executable packages. See [Installation](UserDocs/en/INSTALL.md).

## Features

| Area | Features |
|---|---|
| Browser | Vertical/horizontal tabs, cross-category tab drag-and-drop, QuickAccess, directory/tab history, breadcrumb/path input, UNC server-root share listing, display modes and file sizes |
| File operations | Copy, move, delete, rename, batch rename, new files/folders, transfer manager, supported Undo/Redo, managed trash |
| Windows integration | Native shell context menu with optional MidFD submenu, SendTo, applicable shell extensions, shortcut creation |
| Search | FD-inspired @-key and Takku (卓駆★)-inspired Shift-letter incremental search, filtering, recursive name/content search, ripgrep 15.2.0, streaming results and previews |
| Marks | Mark/MarkSlot, bulk marks, Full-profile set operations and backups |
| Archives | 7-Zip integration, combined/individual packing, output preview and progress, built-in fallback, Drag ZIP/manifest, ZIP clipboard copy |
| Viewers | Text, LargeText, binary, image/SVG, Markdown, CSV/TSV (with encoding selection), read-only SQLite; optional Susie decoders |
| Media | Embedded image/video/music/MIDI/CUE playback, browser-to-playlist integration, M3U/M3U8, legacy playlist/CUE encoding detection and selection, EQ, DSP, ReplayGain, seven visualizers, MIDI displays and automatic SF2 volume calibration |
| Customization | Standard and FD/WinFD-compatible layouts, key bindings, function bar, gestures, color presets, Japanese/English UI (View → Language or Settings, independent of OS regional settings), OS-language-aware automatic monospace font selection with preview sample, external tools, command palette |

## Getting started

Choose a feature profile, operation layout, tab orientation, colors, search mode and optional external applications at first launch. The recommended profile enables practical features without enabling all advanced options. The Full feature profile is separate from a Full build; the Standard ZIP includes music/MIDI playback.

New configurations start with a 1280 × 800 window, limited by the available screen working area. Saved window sizes and restoration preferences are preserved. The toolbar and function bar are shown by default for new configurations. Detailed font settings remain in Settings.

![Initial setup (Japanese UI)](UserDocs/images/screenshot-first-setup-tabs.png)

Use O to open Settings. The left tree has six major categories (Display, Operation, Viewer, Media playback, External integration and General). Selecting a child jumps to its section on the same continuous page. The window is resizable. Choose General → Basic settings to reopen Basic Setup.

The two search styles are inspired by FD's @-key search and Takku (卓駆★)'s Shift-letter search. They are independent of the operation layout and do not imply complete Takku compatibility. Settings labels are @ key and Shift + letter; in the latter mode @ switches between search priority and ordinary commands until the next @. See [Profiles](UserDocs/en/PROFILES.md) and the [User guide](UserDocs/en/USER_GUIDE.md).

## Everyday workflow

| Key | Action |
|---|---|
| Enter | Open according to item type |
| V | Explicit content-based preview |
| Z | Windows default application / Explorer |
| Space / Insert | Toggle mark |
| C / M | Copy / move after confirming the destination |
| Shift+T | Transfer manager (command priority) |
| F / Ctrl+F | Current-list filter / recursive search |
| Ctrl+L | Path input |
| Q / L | QuickAccess / Logdsk |
| Ctrl+M | MarkSlot |
| P / U | Pack / unpack |
| O | Settings |
| Ctrl+Shift+P | Command Palette |

Media playback uses Windows Media Foundation for video. Supported music, MIDI and CUE open in embedded MidPlayer; unsupported internal audio formats such as OGG/Opus use Windows associations. Audio Ctrl+Enter is unassigned. SoundFont/SFZ files and 7-Zip are not bundled. See the user guide for formats and limitations.

## Documentation

- [Installation and updates](UserDocs/en/INSTALL.md)
- [User guide](UserDocs/en/USER_GUIDE.md)
- [Key bindings](UserDocs/en/KEYBINDINGS.md)
- [Profiles and settings](UserDocs/en/PROFILES.md)
- [Build instructions](UserDocs/en/BUILD.md)
- [Support](UserDocs/en/SUPPORT.md)
- [Changelog](CHANGELOG_en.md)

## Author and license

MidFD is independent software released under [Apache License 2.0](LICENSE), provided without warranty. Back up important files before file operations or upgrades. Feature requests and bug reports are welcome through GitHub Issues, but support and recovery are not guaranteed.

The author's channels: [Yorozugoto Yukkuri commentary](https://www.youtube.com/@ch-tk) and [Small Stories Station](https://www.youtube.com/@ch-tk_station). Subscribing is optional and is not a condition of using MidFD.
