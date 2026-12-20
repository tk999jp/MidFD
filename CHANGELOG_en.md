# Changelog

[日本語](CHANGELOG.md) · [Overview](documents_en.md)

User-facing highlights. Historical entries describe the respective releases, not current behavior. The full Japanese history is linked above.

## v2026.12.20 — Transfer management, built-in media playback, Windows integration, and multilingual support

### Browser and navigation
- Drag ordinary tabs across categories in vertical/horizontal layouts while preserving tab path, selection, marks and history.
- Browse UNC server-root shares asynchronously and open a selected share directly.
- Consistent directory-history selection in Logdsk and copy/move destination input. The initial main window uses a 1280×800 baseline constrained to the working area.

### File operations and transfers
- Copy/Move Manager (Shift+T): register sources and destinations, add by drag-and-drop, execute, wait, stop, abort, resume and inspect history. Registration can omit the destination.
- Ordinary C/M executes after confirmation, with source exclusion and safe priority over managed work followed by automatic resumption. Stop, abort and hiding the view are distinct; undo/redo covers completed items. Tasks do not automatically run on restart.
- Improved drag-and-drop directory-row targeting, same-drive default Move (Copy for cross-drive/Ctrl, Move for Shift), and keeping conflict/abort confirmation dialogs in front of the progress window. Strengthened data-protection safeguards for transfer overwrites, settings DB, extraction, and managed-trash ledger failures.

### Windows integration
- Integrated Windows shell context menu with configurable MidFD submenu or direct items, improved SendTo integration and shortcut creation. MidFD-specific items (such as MidFD Menu(M)) follow MidFD's UI language; items from Windows Shell and external extensions follow the OS display language.

### Archives and ZIP handoff
- Combined or individual packing in the MidFD simple dialog, target-type choice, output preview, format-dependent compression/splitting options, per-archive progress, and localized archive failure summaries with exit codes and details.
- Drag ZIP handoff and Ctrl+Shift+M to copy marks as a ZIP to the Windows file clipboard. When marks exist, Drag ZIP includes only marked items and no longer appends an unmarked grabbed item (with no marks, dragging an item includes only that item and dragging blank space does nothing).

### Search and input
- Choose the existing FD-inspired @-key search or the new Takku (卓駆★)-inspired Shift-letter search. In Shift + letter mode, @ toggles search and command priority until pressed again (supporting JIS, US and AltGr layouts). Operation layouts and stored bindings are unchanged.
- Content search inherits the selected encoding into result previews, and CSV/TSV previews support switching encodings while preserving the table view.

### Embedded MidPlayer
- Enter opens supported music, MIDI/KAR and CUE internally. Audio Ctrl+Enter and dedicated ffplay integration are removed; audio outside internal support uses Windows associations. Video uses Media Foundation; Z and general external tools remain available.
- Add files/folders directly from the browser to playlists, with direct/recursive folder addition, M3U/M3U8 loading/saving, automatic detection and previewed selection for legacy playlist/CUE encodings, and distinct editing/playback order. Improved video/MIDI rate selection and transport/volume controls.
- Ten-band EQ, DSP, ReplayGain, seven visualizers and three intensity levels. Direct EQ/DSP/VIS/LIST controls and a shared EQ/DSP panel.
- MIDI keyboard, piano roll, falling notes, MelodyTap, SoundFont/SFZ/external MIDI, automatic SF2 volume calibration and software MIDI PCM visualization.

### Settings and languages
- Japanese/English UI (View → Language or Settings), automatic OS language selection, independence from OS regional formatting, additional language packs, restart after saving language changes, and OS-language-aware automatic monospace font selection with a preview sample field and effective/fallback font name display. Preserves saved explicit font names across OS display-language changes.
- Reorganized First/Basic Setup into a single balanced screen (removed the "Caution" category, toolbar defaults ON for new installs, UI language at top).
- Six continuous major-category settings pages with a hierarchical tree, section navigation, resizable window, scrolling and centralized embedded playback settings. Removed the unselectable video backend setting.

### Storage and compatibility
- QuickAccess, MarkSlot, external tools and command usage migrate to a shared SQLite user-data DB, separate from existing settings/workspace/trash databases. Successful legacy import preserves originals as backups; failed import retains originals.
- Back up the application directory and active settings/data before updating. Restore the pre-update backup when downgrading.

### Responsiveness and fixes
- Improved browser context-menu response, transfer progress/history, settings initialization/rendering and media track switches.
- Improved CP932 text/binary classification, transfer shutdown, workspace persistence and archive cancellation protection.

### Distribution and public information
- Standard Windows x64 framework-dependent ZIP retains the external .NET 10 Desktop Runtime requirement and includes shared playback dependencies, third-party licenses/notices and corresponding TagLibSharp source materials.
- Full/standalone binaries, LibVLC/SkiaSharp and SoundFont/SFZ files are not bundled.
- Japanese/English user documentation, English website entry and bilingual issue reporting.

## v2026.11.09 — Command integration, image/video viewers and file operations

Embedded MidPlayer image/video, Susie decoder registration, content-based preview, Grep editor file/line/column arguments, partial result export, FD-compatible drive shortcuts and path-to-file navigation. Expanded Command Registry/Dispatcher and assignment migration. Improved partial search/drop handling, settings/snapshot payload checks and asynchronous browser updates. QuickAccess Commands removed; snapshot payload limit 16 MiB; Susie DIB supports BI_RGB palette 8bpp and 24/32bpp, not RLE8. Standard used Media Foundation/Lite and separate Susie hosts; the then-current audio ffplay route was optional.

## v2026.10.05 — Search and browser improvements

Recursive content search and encoding options, incremental results, bundled ripgrep 15.2.0, independent filter/search criteria and output. Tab navigation/history and batch opening with shared undo/redo. @ jump, Windows Open With, new-file presets, assignment and color customization, extension-aligned display. Improved settings/snapshot protection, marks, copy/move safety, temporary file handling and preview boundaries.

## v2026.08.11 — Vertical tabs and viewer improvements

Improved tab/category navigation, directory merge, link-preserving copy/move, Drag & Drop, network responsiveness, MarkSlot management and command routing. Separated Enter/V/Z/X behavior, function-bar assignment, Markdown link/clipboard/local-image behavior, ZIP path safety and setup orientation selection.

## v2026.07.24 — File operations, marks and setup

Three feature profiles, independent overrides and setup save semantics. Correct byte display, breadcrumb/environment-variable navigation, compact attribute/date dialog, UTF-16 preview, mark count and large-directory responsiveness. MarkSlot separation, recursive Drag ZIP and configurable archive dialog. Link creation helper, cross-volume move, directory merge and deletion safeguards. Managed trash integrated with restore/purge and retention; improved SQLite settings recovery, up to five standalone backups, payload preservation and import application. Version-independent README_FIRST.

## v2026.07.04 — .NET 10, QuickAccess and media

Windows x64 .NET 10 framework-dependent package; external tools not bundled. QuickAccess categories/filter/sort, SQLite settings, optional Installed storage profile. Command Palette, Drag ZIP/Explorer, read-only Markdown/SQLite previews, media and appearance settings.

## v2026.06.14

Category drag ordering, per-category tab lists, QuickAccess/tab/menu synchronization, managed-trash retention and temporary Drag ZIP cleanup.

## v2026.06.07

Configurable browser shortcuts, four function-bar layers, gestures and command list; FD-compatible operations. Image rectangle copy, rotation/flip/information; optional clipboard text-to-file with undo, external tool argument handling.

## v2026.05.20

Initial Setup, external tool configuration and media Enter behavior.
