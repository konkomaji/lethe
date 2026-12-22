# Contributing to Lethe

Thanks for helping. Lethe is small on purpose: three C# files, one script, no dependencies.
Please keep it that way.

## The one rule

**Lethe never deletes or moves harness memory, transcripts, sessions or settings, and never touches browser or app
profiles.** Every change is reviewed against this rule first. If a change could delete, move or rewrite such data,
it will not be merged, however useful it is.

## Set up

Requirements: Windows 10 or 11, and Git. No SDK and no Visual Studio needed.

```bat
git clone https://github.com/konkomaji/lethe.git
cd lethe
build.cmd
Lethe.exe --selftest
```

`--selftest` runs the guard checks and the mechanisms (dedupe, LZX compression, router) on throwaway files in
`%TEMP%`, then deletes them. It writes `selftest.txt` and exits with code `0` when everything passes.
**Run it before every pull request.**

Other developer flags:

| Flag | Does |
|---|---|
| `--show` | Opens the panel at start |
| `--render <file.png>` | Renders all three tabs to PNG after 20 s and exits (used for the README screenshots) |
| `--make-icon <dir>` | Writes `lethe.ico` and `icon.png` from the icon code in `src/Art.cs` |

The compiler is C# 5 (`csc.exe` from .NET Framework 4). That means no string interpolation (`$"..."`),
no `?.`, no `nameof`, and no expression-bodied members.

## Where things live

| File | Area |
|---|---|
| `src/Lethe.cs` | Entry point, `Cleaner` + guard, `Native`, `Compress`, `Dedupe`, `Spill` (router), self-test |
| `src/Panel.cs` | Tray panel, springs, rendering, watchers, reserve loop, settings |
| `src/Art.cs` | Icon drawing and `.ico` writer |
| `scripts/lethe.ps1` | Command-line report and cleaner |

## Common contributions

### Add a new AI harness

1. **Attribution:** add its folder name to `StartWatchers` and a rule to `Classify` in `src/Panel.cs`.
2. **History compression:** add its transcript folder to `Compress.Roots()` in `src/Lethe.cs`.
3. **Scratch:** add its temp folder pattern to `Sandbox` (cleaner) or a `Spill.Target` (router).
   Router targets need the process names that own the folder, so Lethe can refuse to switch while it runs.
4. Make sure the harness's memory and transcript file names are matched by the `Guard` regex.
5. Update the tables in `README.md`.

### Change the design

Follow the design notes in the README: one clear status first, familiar controls, the Apple dark system palette,
critically damped springs, feedback on press. Re-render the screenshots with `Lethe.exe --render docs\screenshot.png`
and include them in the pull request.

## Pull requests

1. Fork, then branch from `main`: `feature/<short-name>` or `fix/<short-name>`.
2. Keep each pull request to one change.
3. Build with `build.cmd`, run `Lethe.exe --selftest`, and paste the result in the pull request.
4. For anything that deletes, moves or rewrites files, explain how the guard and the in-use check still protect user data.
5. Update `README.md` and `CHANGELOG.md` when behaviour changes.

## Reporting bugs

Open an issue with the bug template. Please include your Windows version, the drive types (SSD / HDD), which harnesses
you use, and the contents of `selftest.txt`. **Do not paste file lists that contain private names or paths.**

## Code of conduct

Be kind, be specific, assume good intent. Critique code, not people.
