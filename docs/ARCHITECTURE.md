# Architecture

```
page (wwwroot, plain ES modules)          DeskOps.App                 DeskOps.Core
main.js      screens                 ┌─ MainForm: window, tray,  ┌─ Desk: calls, runs, history
workspace.js list, draft, save  JSON │  global keys, dialogs     │  Rules, Files: preview, apply, undo
editors.js   four forms        <───> │  WebView2 bridge     ───> │  Layouts, DesktopWindows
layout.js    screen drawing          └─ Program: one instance    │  Launcher, Schedule, KeyChord
core.js      bridge, texts, DOM                                  └─ Store (SQLite), Validation, Transfer
```

The page sends `{id, method, params}` and gets `{id, result}` or `{id, error}`. An error is a message key with values, so the core contains no sentences. After each change the core posts `changed` and the page reads the whole state again; a form with unsaved input is not redrawn.

## File rules

`Rules.Preview` only reads and returns a `Plan` with source, target, size and time of each file. `Rules.Apply` takes that plan, never the rule. It skips files whose size or time differs, never replaces a file, and writes each operation to the `journal` table before it touches the disk. After a crash `Rules.Settle` compares open entries with the disk. `Rules.Undo` walks the journal backwards.

The plan and the permission carry a SHA-256 of folder, subfolder switch and lines. A plan or permission for another version is refused.

## Schedules

The next moment is stored on disk, not only in memory. A tick each second compares it with the clock, which makes sleep, restart and clock changes the same case: the moment has passed. Hours that daylight saving skips run at the next valid minute, repeated hours run once.

## Windows

Places are shares of the work area, stored with the number of the screen (primary first, then from left to right). `Layouts` calculates, `DesktopWindows` calls Windows. All calls run with per-monitor DPI awareness and use the visible frame instead of the outer rectangle, so windows meet without gaps and do not creep when a layout is taken over and applied again.

## Decisions

- **Scope.** An earlier internal draft used the name DeskOps for a help desk and device register. The newer assignment, desktop automation, replaced it; nothing of the draft was built.
- **WinForms with WebView2** instead of WPF or WinUI: a small native host for keys, tray and windows, and a page that can draw the layout editor. No npm packages.
- **Own scheduler** instead of the Windows Task Scheduler: portable, visible in one place, nothing left behind after removal. Price: DeskOps must be running.
- **Startup link** instead of a registry entry: visible and removable in the Startup folder.
- **Permission by content** for unattended rules: an old permission must not cover a new destination.

## Tests

- `tests/DeskOps.Tests`: logic, and integration with real files, junctions, processes, link files, windows and SQLite files.
- `tests/window/smoke.mjs`: starts the program and works through the DevTools protocol. It covers a real global key press, a window of another program, restart, start in the notification area, and a check of texts, names, contrast and clipping in two languages, two themes and two sizes.

Not tested automatically: tray menu, file dialogs, several real screens, windows of administrator programs, moving between drives.
