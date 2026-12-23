# Contributing

1. Install the .NET 10 SDK. Node 22 or newer is needed only for the window test.
2. `dotnet test` must pass. Changes to the page also need `node tests/window/smoke.mjs`, which uses a temporary folder. It opens windows for about half a minute and presses Ctrl+Alt+F23 once.
3. Keep Windows calls in `DesktopWindows.cs`, `Files.cs`, `Launcher.cs` and `MainForm.cs`, so everything else can be tested without a desktop.
4. Every text goes into both `en.json` and `tr.json`. A test finds missing, unused and mismatched texts.
5. File operations must never replace a file, must appear in the preview and must be written to the journal before they happen.

Describe in the pull request what you tested by hand. Please report security problems as described in [SECURITY.md](SECURITY.md).
