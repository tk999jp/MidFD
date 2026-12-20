# Key bindings

[日本語](../KEYBINDINGS.md) · [Overview](../../documents_en.md)

These are default bindings. Standard and FD/WinFD-compatible profiles differ in function keys and some number keys. Custom assignments and context can change the effective command. The incremental-search mode is independent of the profile.

## Browser and file operations

| Action | Key |
|---|---|
| Open by item type / Explicit preview / Windows association | Enter / V / Z |
| Command execution / External editor | X / E |
| Move selection | Arrows, PageUp/PageDown |
| Parent / Drive root | Backspace or Alt+Up / backslash |
| Directory history back / forward | Alt+Left or Ctrl+Backspace / Alt+Right |
| Path input / Reload | Ctrl+L / Ctrl+R or Shift+R |
| Filter / Recursive search | F / Ctrl+F or F7 |
| QuickAccess / Logdsk / Tree | Q / L or F9 / T |
| Copy / Move | C or F3 / M |
| Transfer manager | Shift+T |
| Rename / Delete | R / D or Delete |
| New folder / file | K / N |
| Attributes and timestamps | A |
| Pack / Unpack | P / U |
| Full path copy | Ctrl+Shift+C |
| Clipboard copy / cut / paste | Ctrl+C / Ctrl+X / Ctrl+V |
| Undo / Redo | Ctrl+Z or Alt+Z / Ctrl+Y or Alt+Y |
| Settings | O or Alt+F5 |
| Command Palette | Ctrl+Shift+P |

C/M immediately execute after destination confirmation. Register managed tasks via the context menu, manager, or drag/drop into the manager; Shift+C/M are not dedicated registration keys. Esc requests safe stop during transfer, with context-specific Esc actions taking precedence. Esc in the registration dialog does not stop transfers. Confirm deletion involving marks outside the current directory with Alt+Y.

## Marks, shell and tabs

| Action | Key |
|---|---|
| Toggle mark | Space / Insert; Ctrl+click |
| Toggle all files / including folders | Home / End or Ctrl+A |
| Mark range | Shift+click or Ctrl+Shift+click |
| Mark actions / MarkSlot | Tab / Ctrl+M |
| ZIP marks to clipboard | Ctrl+Shift+M |
| PowerShell / Command Prompt | H / Shift+H |
| New instance / Explorer / Control Panel | Alt+F1 / Alt+F2 / Alt+F3 |
| System information | I |
| Next/previous tab | Ctrl+Tab or Ctrl+Right / Ctrl+Shift+Tab or Ctrl+Left |
| Tab history | Alt+Shift+Left / Right |
| New/close/pin tab | Ctrl+T / Ctrl+W / Ctrl+Shift+L |
| Next/previous category | Ctrl+Shift+Right / Left |
| Move category | Ctrl+Alt+Right / Left |
| New category | Ctrl+Shift+N |

MarkSlot uses arrows, Enter, Esc and a management button. Alt displays the external-tool launcher; Alt+alphanumeric invokes a slot, arrows/Home/End/PageUp/PageDown select, Enter runs and Esc closes.

## Search and display

The two search styles are inspired by FD's @-key search and Takku (卓駆★)'s Shift-letter search. They are independent of the operation layout and do not imply complete Takku compatibility.

In @ key mode, @ starts incremental search with browser-list focus. Type a name prefix; repeated letters cycle matches; Backspace removes a character. Empty input waits indefinitely and nonempty input ends after about three seconds. Enter/Esc ends search only. In Shift + letter mode, hold Shift and type A–Z; release ends search and a gap of roughly one second resets the next input. @ toggles Shift: Search and Shift: Commands until the next @. @ input works across JIS, US and AltGr keyboard layouts. In command priority the original bindings (including Shift+T) work. Filter, marks, sort and saved assignments remain unchanged.

Standard Ctrl+1–4 (or Ctrl+NumPad1–4) select name only, name/size, name/size/date, extension alignment. FD-compatible Ctrl+1–9 / Ctrl+NumPad1–9 select drives A–I. Numeric column-count shortcuts are separate.

Search results: arrows/PageUp/PageDown/Home/End navigate; left/right traverse content hits in the same file; Enter opens/previews, Ctrl+Enter uses a new tab, E opens the external editor. Output / Ctrl+Shift+O exports a complete or terminal partial snapshot. Ctrl+F focuses the result filter (or reopens criteria for zero results); F7 reopens Search; Esc clears the result filter or closes results to the originating browser.

## Viewers and playback

| Action | Key |
|---|---|
| Close viewer | Enter / Esc (context dependent) |
| Copy / Select all | Ctrl+C / Ctrl+A |
| Text search / next / previous | Ctrl+F / F3 / Shift+F3 |
| Text encoding cycle (Auto → UTF-8 → Shift_JIS; 11 encodings via dialog) / wrap | L / W |
| Image rectangle selection | Mouse drag |
| Pin normal hosted image | Ctrl+Enter or status-bar pin |
| Video pause/resume | Space |
| Pinned playing/paused video seek | Left / Right |
| Pinned video volume ±5% | Down / Up |
| Playing/paused video rate increase/decrease | Ctrl+Up / Ctrl+Down (supported rates) |
| Volume over playback controls/progress panel | Mouse wheel (5% per notch; not while rate list is open) |
| Unpinned video browser navigation | Arrows |

Enter opens supported Susie images and videos in embedded MidPlayer. Ctrl+Enter opens a single image pinned or opens the video playback route. Video begins in PreviewFollow. Supported music/MIDI/CUE uses Enter; Ctrl+Enter is unassigned for audio. Z uses Windows associations. V on an ordinary video is Binary preview. Playback panels expose LIST, EQ, DSP, VIS and MIDI displays; see [User guide](USER_GUIDE.md).

Video rate shortcuts respect menu, text-input, playlist-input and open rate-list contexts. MIDI rate is selectable in the playback UI; ordinary music does not necessarily support speed changes. Browser context menus include Windows shell integration, Create shortcut and Add to playlist where applicable. See the [User guide](USER_GUIDE.md).

## Function keys

| Key | Standard | FD/WinFD-compatible | FD Shift+F |
|---|---|---|---|
| F1 | Help | Help | Attributes/time |
| F2 | Rename | Execute (X) | System information |
| F3 | Copy | Copy | Move |
| F4 | External editor | Delete | Delete |
| F5 | Reload | Rename | New folder |
| F6 | Sort | Sort | Command Prompt |
| F7 | Recursive Search | Recursive Search | Reload |
| F8 | QuickAccess | Tree | External editor |
| F9 | Logdsk | Logdsk | Preview |
| F10 | Command Palette | Unpack | Pack |
| F11 | MarkSlot | Top | QuickAccess |
| F12 | Command list | Bottom | Unassigned |

Use Settings → Operation → Input assignments to inspect or customize the effective bindings, function layers and gestures. The [Japanese reference](../KEYBINDINGS.md) preserves additional detailed context-specific descriptions.
