<p align="center"><img src="assets/logo.svg" width="88" alt=""></p>

# DeskOps

Set up your Windows desk once: start the programs for a task together, put their windows in place, keep folders tidy and run all of it by key or by clock.

[Türkçe](README.tr.md) | [User guide](docs/USER_GUIDE.md) | [Architecture](docs/ARCHITECTURE.md) | [Changelog](CHANGELOG.md)

![The desk with active shortcuts, profiles and upcoming schedules](docs/screenshots/desk-light-en.png)

## What it does

- **Profiles** open programs, files, folders and web pages in order, with pauses, and can arrange the windows afterwards.
- **Shortcuts** work in every program. They start profiles, file rules and layouts or move the active window. DeskOps tells you when another program already owns the keys, and when a combination would take a character such as `@` away from your keyboard (AltGr).
- **File rules** move, copy, rename or recycle files by name, type, age and size. A preview lists every file first. Nothing is ever overwritten, and a run can be undone.
- **Schedules** run daily, on certain weekdays, every few minutes, once or when DeskOps starts. A time missed while the computer was off runs later or is noted as missed, as you choose.
- **Window layouts** remember places as shares of the screen, so they also fit another resolution. Edit them in a drawing with mouse or keyboard.

| Preview before anything moves | Layout drawing, dark |
|---|---|
| ![Preview of a file rule](docs/screenshots/rule-light-en.png) | ![Window layout editor](docs/screenshots/layout-dark-en.png) |

English and Turkish, light and dark. No account, no internet access, no telemetry.

## Install

Windows 10 or 11 (64-bit) with the [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/), which Windows 11 already has.

1. Download `DeskOps-1.0.0-win-x64.zip` from the [releases page](https://github.com/zaferaltun05/desk-ops/releases), unzip it and start `DeskOps.exe`. .NET is included.
2. Choose **Add examples** or start with your own profile, rule or layout.

The program is not signed, so Windows SmartScreen may ask before the first start. Compare the file with `SHA256SUMS.txt`. To keep all data next to the program, create a folder called `data` beside `DeskOps.exe`; otherwise it is in `%LOCALAPPDATA%\DeskOps`.

## Build

Needs the .NET 10 SDK.

```powershell
dotnet test                          # unit and integration tests
dotnet run --project src/DeskOps.App
node tests/window/smoke.mjs          # drives the real window, Node 22 or newer
./build.ps1                          # tests and portable package in releases/
```

## Limits

- Schedules and shortcuts run only while DeskOps is open; the notification area is enough.
- Windows of programs that run as administrator cannot be moved unless DeskOps also runs as administrator.
- Files put into the Recycle Bin are restored from the Recycle Bin of Windows, not in DeskOps.
- Two or more screens are covered by calculation tests, but were not tried on real hardware with several screens.

## How it was made

DeskOps was developed with AI coding agents (Claude Code and Antigravity) under human direction. An agent that did not write the code reviewed it; see [docs/REVIEW.md](docs/REVIEW.md).

## Licence

[MIT](LICENSE). Components of others: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). Security: [SECURITY.md](SECURITY.md).
