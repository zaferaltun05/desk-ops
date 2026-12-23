# Publishing notes

Published at <https://github.com/zaferaltun05/desk-ops>. First release: [v1.0.0](https://github.com/zaferaltun05/desk-ops/releases/tag/v1.0.0).

- **Repository name:** `desk-ops`
- **Description:** Desktop automation for Windows: launch profiles, global shortcuts, file rules with preview and undo, schedules and window layouts. Local, no account.
- **Topics:** `windows` `automation` `productivity` `window-manager` `hotkeys` `file-organizer` `scheduler` `dotnet` `csharp` `webview2` `sqlite`
- **Technologies:** C#, .NET 10, Win32, WinForms, WebView2, JavaScript (ES modules), SQLite, xUnit

**Highlights**
- File rules that preview every change, never overwrite and can be undone, also after a crash
- Unattended runs only for the exact rule version the user allowed
- Window layouts that survive another resolution, edited in a drawing with mouse or keyboard
- Schedules that notice missed times and handle clock changes
- Tested in the real window, with a real global key press and windows of another program

**Portfolio text**
DeskOps sets up a Windows desk in one step. A profile opens everything for a task and puts the windows in place, file rules keep folders tidy, and shortcuts or schedules start it all. Every file rule shows a preview first, never overwrites and can be undone.

**Summary for applications**
Designed and built a Windows automation tool in C# and .NET 10. Used Win32 for global hotkeys and DPI-aware window placement, a write-ahead journal in SQLite for file operations that can be undone, and content-bound permission for unattended runs. Covered by unit, integration and real-window tests.

**For each release:** wait for a green CI run, then attach the zip and `SHA256SUMS.txt` from `releases/<version>`. The program is not signed.
