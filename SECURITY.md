# Security

## Reporting

Please use **Report a vulnerability** in the Security tab of the repository instead of a public issue. Supported is the newest version.

## What DeskOps protects

- **Files.** Rules never overwrite. Windows, program folders, application data, drive roots and the profile folder itself are refused as source and target. Links, substituted drives, short names, `\\?\` paths and shares of this computer are resolved or refused, and folders are checked again right before each operation and before an undo. Junctions are not followed.
- **Unattended runs.** A shortcut or schedule may run a file rule only after the user allowed exactly that version of it in a preview. Any change ends the permission.
- **Imported files.** Size, structure and every value are checked. Shortcuts and schedules arrive switched off, rules without permission, and the import window shows the commands that profiles would start. Checking a file does not contact network paths in it.
- **The window.** The page is local, has a strict content security policy, cannot navigate, download or open windows, and inserts text only as text. The program accepts a fixed list of calls and validates their values.
- **Web addresses** are limited to `http` and `https`.

## What it does not protect against

- Profiles start the programs you enter, with your rights. Do not run profiles from people you do not trust.
- The database in the data folder is not encrypted. It holds file names from past runs until you clear the history.
- Network shares are trusted as entered. A share of this computer reached through an alias name is not recognised.
- Another program under the same Windows account can change files and links at any time, also between the last check and the operation.
