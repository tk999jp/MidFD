# User guide

[日本語](../USER_GUIDE.md) · [Overview](../../documents_en.md)

## First launch and browser

Extract the executable ZIP and install the required Desktop Runtime. See [Installation](INSTALL.md). Choose your feature profile, operation layout, tab orientation, colors, incremental search mode and optional tools in Setup. Reopen it with O → General → Basic settings.

New configurations start with a 1280 × 800 window, limited by the available screen working area. Saved window sizes and restoration preferences are preserved. The toolbar and function bar are shown by default for new configurations. Detailed font settings remain in Settings.

![Initial setup (Japanese UI)](../images/screenshot-first-setup-tabs.png)

Use the arrow keys, PageUp/PageDown and the tab/category controls to navigate. Enter opens the selected item by type; Z uses Windows associations (Explorer for folders). V is explicit content-based preview. X opens the command execution dialog. Ctrl+L switches to path entry; environment variables such as %TEMP% and UNC paths are supported. Use Q for QuickAccess, L for Logdsk and T for the directory tree.

Vertical and horizontal tabs are supported. Ctrl+T opens a tab and Ctrl+W closes it; Ctrl+Shift+L toggles pinning. Tab visit history is separate from directory history. The file list supports name-only, size, size/date and extension-aligned modes. File size display can use bytes, KB/MB or human-readable units. Use the settings tree to customize list, tab and color appearance.

![MidFD Browser (English UI)](../images/screenshot-browser-en.png)

### Network shares, tabs and directory history

Enter a server root such as `\\server` in path entry (Ctrl+L) to list shares asynchronously. Open a share with Enter or in a new tab. The server root itself is a share list, not a file destination: open a share before creating, copying, moving, packing or dropping files. Name filtering is available; if enumeration fails, check the status and reload when appropriate.

Drag an ordinary browser tab across categories. In vertical layout, drop on a category/group heading or before/after an ordinary tab; in horizontal layout, drop on the destination category heading. Headings append the tab. The tab retains its identity, path, selection, marks and history. Search-result states can prevent a move. Group membership and history are updated without creating a closed-tab entry.

In Logdsk (L/F9) and copy/move destination input, Up/Down selects directory-history candidates consistently with the dropdown. Confirm the action separately with Enter or Execute.

![Vertical tabs and tab groups](../images/screenshot-tab-groups.png)

## Marks and MarkSlot

Space or Insert toggles a mark. Home toggles all files; End or Ctrl+A includes directories. Ctrl+click toggles a mark, Shift+click and Ctrl+Shift+click mark ranges. Bulk operations include loaded entries outside the current display page. Tab opens mark actions. Ctrl+M opens MarkSlot for saving or restoring marks; management is available from that screen. Full feature profile enables set operations and backup transfer. Operations preserve marks for items that still exist.

## Search and filtering

F filters the currently displayed list, without recursively searching the filesystem. Ctrl+F or F7 opens recursive Search. Leave content blank for name search, or supply content for file-content search; combine name/content conditions where needed. Content encoding choices: Auto, UTF-8, Shift_JIS, UTF-16 LE, UTF-16 BE, Windows-1252, Windows-1251, GBK, GB18030, Big5, and CP949. Auto handles UTF-8 and BOM-marked UTF-16, not automatic legacy code-page detection. The bundled ripgrep 15.2.0, PATH ripgrep and built-in search are tried in that order. PCRE2/lookaround/backreferences are not supported. Results arrive incrementally; preview arrived content hits during search. Once complete or a partial terminal snapshot is available, filter results or export the unfiltered snapshot with Output / Ctrl+Shift+O. Partial output includes its reason and excluded record count where applicable.

Enter opens a name result in a confirmation browser or previews a content hit. An explicit encoding choice (or Auto UTF-8/UTF-16 BOM detection) used for the content search is inherited by that preview without changing your default Viewer setting. Ctrl+Enter uses a new normal tab. E opens the configured external editor (Grep may pass file/line/column). The output command creates a UTF-8 file without BOM and opens the editor; Notepad is the fallback when unset. Content output is fullPath:line:column:lineText, name output is the full path. Ctrl+F focuses result filtering when results exist; F7 reopens search criteria.

### Incremental Search

The two search styles are inspired by FD's @-key search and Takku (卓駆★)'s Shift-letter search. They are independent of the operation layout and do not imply complete Takku compatibility.

In @ key mode, press @ with browser-list focus, then type the beginning of a name. Matching ignores case; repeated letters cycle matches. Backspace removes a character. Empty input waits indefinitely; nonempty input ends after about three seconds of inactivity. Enter/Esc ends search without opening the item. In Shift + letter mode, hold Shift and type A–Z; release Shift to end search, and after about one second between inputs a new search string begins. Press @ to toggle Shift: Search / Shift: Commands, retained until the next @. @ input works across JIS, US and AltGr keyboard layouts. This mode does not start a search with @. Marks, sorting, filters and stored keyboard bindings are not changed. Shift + letter starts in search priority on app launch or search-mode change. Ending a search, releasing Shift, changing tabs or focus does not reset priority. Viewer and input-field commands retain their own context.

## File operations and transfer manager

C/M copy or move the current or marked items immediately after destination confirmation. R renames (multiple items open Batch Rename with a preview). D/Delete deletes; K/N creates a folder/file; A changes attributes/timestamps. Supported operations can be undone/redone with Ctrl+Z/Ctrl+Y, but overwritten contents are not guaranteed recoverable. Same-name folders merge; cross-volume move deletes source only after destination copy succeeds. Symlinks/junctions are handled as links, not recursive traversal. Creation may require the dedicated elevation helper. Select source rows (Ctrl+A selects all), then Delete or Exclude selection to remove them from this transfer only. Files and browser marks remain unchanged. Use direct input, Browse, history or QuickAccess for the destination.

Open Copy/Move Manager with Shift+T in command priority, or via the browser context menu. Register sources and destination (destination may remain unset at registration), execute selected tasks from the task tab, stop/resume remaining work, and inspect results in History. Esc during transfer requests safe stop before abort/continue; Esc in registration only exits editing. Ordinary C/M does not create a managed registration; it takes priority at a safe boundary and resumes remaining managed work afterward. Closing the manager/progress view is not a transfer stop. Tasks are not automatically re-executed at restart. Register through the browser context menu, New registration, or file/folder drag-and-drop into the manager. Dropping on blank space creates a registration; dropping on an existing registration adds sources. Enter in the destination field executes only that task with a valid destination and closed completion popup. Browse, QuickAccess and leaving the field only confirm the destination. Removing registrations or sources does not delete files. Esc in the abort/continue confirmation continues the task; Esc in the registration editor keeps confirmed registration data. Details or Shift+T opens the same transfer state. Undo/redo covers completed new copies/moves, including successful items of partial transfers, not overwritten contents, skipped or unfinished items.

Normal deletion uses the Windows Recycle Bin unless managed trash is enabled. Managed trash retains items in .midfd-trash on the original volume/share; its management dialog offers restore, permanent deletion, empty and missing-record cleanup. Confirm deletion targets carefully, especially marks outside the current directory (Alt+Y confirmation).

![Copy and move manager](../images/screenshot-transfer-registration.png)

## Windows shell integration

Right-click an item or empty space in an ordinary directory to use the Windows shell context menu together with MidFD commands. The default groups MidFD-specific commands in a MidFD submenu. Turn off “Show MidFD as a submenu” under Settings → Operation → Search and input to place them at the top instead.

Windows SendTo, applicable shell extensions and MidFD commands are available according to the target. Items provided by Windows Shell and external shell extensions follow the OS display language, while MidFD-specific items (such as MidFD Menu(M)) follow MidFD's UI language. Create shortcut creates a .lnk for the selected target in the current directory. Native extensions or some operations may be unavailable for server roots, read-only contexts, busy operations or marks spanning different parent directories.

![Windows shell integration context menu](../images/screenshot-shell-context-menu.png)

## Archives and clipboard

P/U opens packing/unpacking. Auto dialog mode prefers the 7-Zip dialog and uses the simple MidFD fallback where possible. For explicitly selected 7-Zip dialog mode, unavailable operations stop with a reason. Drag ZIP packages targets for external applications when enabled, optionally including a manifest: when marks exist, only marked items are included (an unmarked grabbed item is not added); with no marks, dragging an item packages only that grabbed item and dragging blank space does nothing. Ctrl+Shift+M copies a ZIP of marks to the OS file clipboard. Clipboard text paste as a new file is an optional setting. External tools are not bundled except ripgrep.

The MidFD simple packing dialog creates one archive for all targets or separate archives for files, folders or both. Review the destination and output-name preview. With the 7-Zip CLI, compression level supports ZIP/7z/GZip/BZip2/XZ; splitting also supports TAR/WIM. Unsupported options are disabled for the format or built-in fallback. Progress distinguishes the current archive and completed archive count; percentage and bytes appear when available. Archive errors show a summary in the active UI language along with the exit code and diagnostic details. ZIP clipboard copy uses the Windows file clipboard. Check manifest path data before sharing.

## Viewers

V selects a viewer by file contents; Enter opens the file by type. Text and LargeText support search/copy. In Text Viewer, L cycles through the legacy 3 encodings (Auto → UTF-8 → Shift_JIS) and W toggles wrap; use the explicit encoding selection dialog (from the text viewer context menu) to choose from all 11 encodings (Auto, UTF-8, Shift_JIS, UTF-16 LE, UTF-16 BE, Windows-1252, Windows-1251, GBK, GB18030, Big5, CP949). Image Viewer supports rectangular selection, copy, rotation, flipping and image information. Registered enabled Susie plugins extend supported formats on Enter; V does not use Susie decoding. Markdown rendering, CSV/TSV (supporting encoding selection and reload via the encoding dialog/StatusStrip while keeping the table view) and read-only SQLite preview are available. External links and local image handling follow the viewer's restrictions; SQLite preview does not edit databases.

Text preview validates CP932 (Windows Shift_JIS) more strictly to avoid text/binary misclassification. This is separate from content-search encoding selection.

### Video, music and MIDI

| Browser action | Result |
|---|---|
| Enter / Ctrl+Enter on video | Embedded MidPlayer, Media Foundation |
| V on ordinary video | Binary preview, not video playback |
| Enter on supported music/MIDI/CUE | Embedded playback |
| Enter on audio outside internal support (e.g. OGG/Opus) | Windows association |
| Ctrl+Enter on audio/MIDI/CUE | Unassigned |
| Z | Windows association |

Video Enter begins in PreviewFollow; playing/paused video is pinned automatically. Space pauses/resumes. With pin on, arrows seek/change volume; with pin off, they navigate the browser. Music extensions include WAV, MP3, FLAC, AAC, M4A, WMA, AIF and AIFF; MIDI includes MID, MIDI and KAR. CUE requires supported audio. Playback depends on codec, file contents and sound source.

LIST manages playlist entries, loading/saving and playback order. EQ has ten bands and presets, with changes saved after adjustment. DSP supports audition, apply/cancel and restores unapplied changes when leaving the panel. EQ/DSP share the right panel. VIS offers Spectrum, Waveform, Radial, Neon Spectrum, Aurora, Pulse Ring and Starfield, or Off; Classic/Standard/Dynamic intensity and fixed/sequential/random modes. MIDI offers keyboard, piano roll, falling notes and MelodyTap. Software MIDI with PCM output can use visualizers; external MIDI does not supply PCM. SoundFont/SFZ data is not bundled.

### Playlist integration and MIDI sound sources

In the browser, right-click selected files/folders and choose Add to playlist. For folders choose Folder only or Include subfolders. LIST also provides editing, loading and saving as M3U/M3U8, with a separate playback order. When loading legacy-encoded playlists or CUE sheets, MidFD evaluates existing referenced files to determine the encoding automatically and only prompts with track/path previews if multiple candidates remain ambiguous (cancelling keeps the current playback and playlist unchanged). Additions can be cancelled; limits are 10,000 scanned items and 1,000 added rows (including expanded CUE tracks) per operation. Cancelled or over-limit additions do not commit pending rows.

![MidPlayer video playback](../images/screenshot-midplayer-video.png)

![MidPlayer music playback and playlist](../images/screenshot-player-music.png)

![MidPlayer MIDI playback and falling notes](../images/screenshot-player-midi.png)

![MidPlayer equalizer (EQ)](../images/screenshot-player-equalizer.png)

![MidPlayer DSP panel](../images/screenshot-player-dsp.png)

ReplayGain uses supported music metadata. SoundFont (SF2) has separate automatic volume calibration using a reference MIDI file. Measurements are saved and reused for unchanged soundfont content. Unmeasured/failed calibration uses 0 dB; new gain applies at the next playback start or sound-source switch. This is separate from SFZ, external MIDI and audio ReplayGain. MIDI rate choices are 0.5, 0.75, 1, 1.25, 1.5 and 2 times normal speed; video rate depends on available playback rates. See [Key bindings](KEYBINDINGS.md) for Ctrl+Up/Down.

## Workspace and settings

Workspace Snapshot saves/restores workspace state when enabled, independently of the profile default. Supported batch tab opening and file operations share chronological undo/redo history. Startup restoration restores category/tab/path/cursor state as configured. QuickAccess supports saved locations; Command Palette (Ctrl+Shift+P) searches and runs commands/settings/external tools. Enable it in General → Basic settings or Basic Setup; startup restoration is configured separately.

Open Settings with O. The left tree has six categories; children jump to sections within a continuous page. Use [Profiles](PROFILES.md) for category locations. Under Display, file-list and Viewer fonts default to automatic monospace selection based on the OS display language and can be tested in the preview sample field. Apply/OK saves; Cancel discards unapplied changes. UI language applies after restart. Tables can scroll after click; click another page area to return wheel control to the page.

File-list and Viewer fonts can be set to Automatic (Monospace) or a specific font. Automatic mode shows the effective font name. When a requested font is unavailable, the fallback font is shown while the original preference is preserved. The sample field previews the selected font.

![File list and font settings (Japanese UI)](../images/screenshot-settings-tab-appearance.png)

![Color customization (Japanese UI)](../images/screenshot-settings-colors.png)

![Input assignments (Japanese UI)](../images/screenshot-input-customize.png)

Settings are stored in SQLite, separately from user data, workspace and managed trash. QuickAccess, MarkSlot, external tools and command usage use the shared user-data DB. Successful legacy JSON migration preserves originals as backups; failures retain originals. Settings import/export is not a full data backup. See [Installation](INSTALL.md) for storage roots and update/recovery precautions. Keep custom language packs, plugins and external tool paths. Display language can be selected from View → Language (Automatic / English / 日本語) or General → Basic settings (independent of OS regional formatting) and applies after restart. Additional JSON packs go in Lang next to the application; see [Profiles](PROFILES.md). Integrated player settings are centralized under Media playback.

![Workspace Snapshots](../images/screenshot-workspace-snapshot.png)

![QuickAccess](../images/screenshot-quickaccess.png)

![Command Palette](../images/screenshot-command-palette.png)

## Safety and support

Back up important files. MidFD is provided without warranty; supported undo does not guarantee recovery from overwrite or permanent deletion. Report reproducible issues through [Support](SUPPORT.md).
