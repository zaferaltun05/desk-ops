# User guide

## First start

**Add examples** fills DeskOps with one profile, one file rule, one layout, three shortcuts and two schedules. Shortcuts and schedules arrive switched off: open one, tick **Switched on** and save.

Closing the window keeps DeskOps in the notification area, because shortcuts and schedules need it. Right-click the icon to start profiles, arrange windows, pause or exit. You can change this under **Settings**.

## Profiles

A profile opens its items from top to bottom.

- **Program**: pick from the Start menu, browse, or type a name such as `notepad.exe`. Variables such as `%USERPROFILE%` work in all paths.
- **Wait before** gives a slow program time before the next item starts.
- **Skip when it is already running** compares the file name of the program.
- **Arrange windows** applies a layout and waits up to 20 seconds for the windows.

## File rules

![Preview of a file rule](screenshots/rule-preview-light-en.png)

A rule belongs to one folder and has lines. For each file the first fitting line counts, so put special cases on top. All conditions of a line must fit.

| Field | Meaning |
|---|---|
| File names | Patterns such as `*.jpg;*.png` |
| Older than | Days since the last change |
| Into folder | Relative to the folder of the rule, or a full path |
| New name | Without the extension; empty keeps the name |
| If the name exists | Add a number, or skip the file |

These are filled in from the file: `{year}` `{month}` `{day}` `{date}` (last change), `{ext}` and `{name}`. Example: `Pictures\{year}` or `{date} {name}`. A name that already fits is not changed again.

1. **Preview** saves the rule and lists what would happen. Nothing changes yet.
2. **Do this for … files** carries it out. Files that changed since the preview are left out.
3. **Undo file changes** is shown with the result and in the **History**. Files you changed in between stay where they are.

To let a shortcut or schedule use the rule, tick **Shortcuts and schedules may run this rule without a preview** in the preview. Changing the rule ends the permission.

Left alone: hidden and system files, unfinished downloads, linked folders. A folder may hold up to 20,000 files.

## Shortcuts

Click the key field and press the combination. It needs Ctrl, Alt or Win. A note appears when your keyboard uses the combination for a character; on a Turkish keyboard Ctrl+Alt+Q types `@`. When another program owns the keys, the **Desk** screen says so.

Window actions move the window you are working in: halves, thirds, centre, maximize, next screen.

## Schedules

**Run later if the computer was off or asleep** decides what happens to a missed time. Several missed times count as one. Without the tick the history shows **Missed**. A delay of up to two minutes counts as on time.

**Pause** in the lower left corner stops shortcuts and schedules until you resume.

## Window layouts

![Layout editor](screenshots/layout-light-en.png)

1. Arrange your windows as you like them.
2. **Take over open windows** and tick those that belong to the layout.
3. Change places in the drawing: drag to move, drag the corner to resize, or use the arrow keys (with Shift to resize).
4. **Arrange** puts the windows there. **Put windows back** returns them.

When a program has several windows, use **Title contains** to tell them apart; otherwise each window goes to the nearest place. If a screen is missing, its windows go to the main screen.

## Data

**Settings** shows the data folder. **Export** writes everything except the history and the permissions into one `.deskops.json` file. **Import** always adds and never replaces.

To remove DeskOps, switch off **Start with Windows**, exit, then delete the program folder and the data folder.
