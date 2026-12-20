# Profiles and settings

[日本語](../PROFILES.md) · [Overview](../../documents_en.md)

Initial Setup and Basic Setup let you choose feature range, operation layout, tabs, colors, incremental search and optional tools independently.

New configurations start with a 1280 × 800 window, limited by the available screen working area. Saved window sizes and restoration preferences are preserved. The toolbar and function bar are shown by default for new configurations. Detailed font settings remain in Settings. ZIP manifest inclusion is independent of Drag ZIP and is shared by Drag ZIP and clipboard ZIP copy; it is off in the recommended preset and may include local path information.

## Feature profiles

| Profile | Defaults |
|---|---|
| MinimalCore | File browsing, copy/move/delete/rename, marks, standard keys and built-in viewers |
| PracticalStable (recommended) | MinimalCore plus startup restoration, mouse gestures, function-bar descriptions, breadcrumb display, Drag ZIP and text clipboard paste |
| Full | PracticalStable plus Workspace Snapshot, MarkSlot set operations and backup transfer, image quantization, SVG clipboard, command palette favorites/recent usage, managed trash and ZIP manifest inclusion |

Individual options can be overridden; a combination different from the three presets appears as Custom. Workspace Snapshot is off by default in PracticalStable and on in Full, independently overridable. Managed trash off uses the normal Windows Recycle Bin. Folder change monitoring is enabled in all profiles. Basic Command Palette search and media playback work across profiles. The Full feature profile is not the Full build configuration.

## Layout, colors and search

Vertical tabs are recommended for a new profile; horizontal tabs are available. Existing choices are preserved. Standard and FD/WinFD-compatible operation layouts alter selected function keys, Shift+function keys and numeric shortcuts, not available features. Default colors follow the operation layout; explicitly chosen color presets stay unchanged when the layout changes.

The two search styles are inspired by FD's @-key search and Takku (卓駆★)'s Shift-letter search. They are independent of the operation layout and do not imply complete Takku compatibility.

Select Incremental Search in Setup or Settings → Operation → Search and input:
- @ key (default): press @, then type the beginning of a file/folder name.
- Shift + letter: hold Shift and type. Press @ to switch between search priority and ordinary commands until the next @. Stored assignments remain unchanged.

## Display language and shell menu

Choose display language from View → Language (Automatic / English / 日本語) or General → Basic settings, then save and restart to apply. Automatic resolves from the OS display language. UI language selection operates independently of OS regional formatting settings. Place additional JSON language packs in Lang beside the executable, following the bundled pack's schemaVersion, language, displayName and strings format.

Under Operation → Search and input, “Show MidFD as a submenu” groups MidFD commands or places them at the top of the shell menu. Workspace Snapshot is enabled in General → Basic settings or Basic Setup; startup restoration is separate under General → Startup/restoration.

## External tools

7-Zip is optional; auto mode prefers 7zG.exe and falls back to the MidFD simple dialog where supported. Explicit 7-Zip dialog mode reports an unavailable target rather than silently switching. Supported media uses embedded MidPlayer; Z opens the Windows association. No ffplay integration is required. An external editor is optional. Supported editors can receive a suggested file/line/column argument template for Grep results; existing custom arguments are preserved. Apply recommended arguments explicitly or leave the template blank for file-only opening.

Register and inspect Susie .spi/.sph plugins in Viewer → Image decoders; select decoders per extension. Only enabled, inspected plugins participate in image detection. .spi uses x86 Susie Host; .sph uses x64. Preview V does not use Susie decoding. Supported DIB output is 8bpp BI_RGB palette, 24bpp or 32bpp; RLE8 is not supported.

## Setup and later changes

At first launch, confirm the setup to start and save. Reopen Basic Setup through Settings → General → Basic settings; its confirmation returns choices to the outer Settings form. Apply or OK saves; Cancel discards unapplied changes. Basic Setup does not reset every setting.

| Category | Settings |
|---|---|
| Display | File list, tabs/navigation, colors |
| Operation | File operations, deletion/trash, search/input, input assignments, Drag ZIP |
| Viewer | Viewer display, image decoders |
| Media playback | Player, video, keyboard/mouse, audio, MIDI, playlists |
| External integration | Applications/tools, editor |
| General | Basic settings, startup/restoration, logging |

Choose a child in the left tree to jump to its section on the major category page. Click a table to scroll it; click another page area to return wheel control to the page.
