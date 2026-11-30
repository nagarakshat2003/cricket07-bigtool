# BigTool for EA SPORTS Cricket 07

BigTool is a small Windows command-line tool for **modding EA SPORTS Cricket 07 with an AI assistant**. You say what you want changed, for example *"make spin turn more on dusty pitches"* or *"make sixes harder to time"*. Your assistant uses BigTool to find the right game file, extract it, edit the values, and put it back into the game safely, with a backup and a one-command undo.

It reads and writes EA's **BIGF** archives (`.big` and the game's main archive `Data\data.gob`), decompresses EA's **RefPack** format, and recovers readable names for the game's hash-named files.

## What you need

- Windows 10 or 11. BigTool uses .NET Framework 4.8, which is built into Windows, so there's nothing to install.
- Your own installed copy of EA SPORTS Cricket 07.
- An AI coding assistant that can run commands on your PC, such as Claude Code or a similar tool.

## Getting started

1. Download this repository (green **Code** button, then **Download ZIP**, and unzip it), or clone it with git.
2. Open the folder with your AI assistant and tell it:

   > Read AGENTS.md and set up BigTool for my Cricket 07 folder.

   The assistant builds `BigTool.exe`, asks where your game is installed, asks which folders hold your own backups or other mods (so BigTool never writes there), and learns the game's file names.
3. Ask for a change, play, and say whether you like it. Anything can be undone.

## What has been proven in-game

- **Loose files in the game folder override `data.gob`.** You never need to rewrite the 341 MB archive. An edited file placed in the game folder under the right name is used in place of the original.
- **Rebuilt `.big` archives are accepted.** In a test, the game's pitch-physics config was extracted, its bounce values raised, and the archive rebuilt and installed. The ball bounced visibly higher.
- **Bowling speeds can be changed.** `xml/config/deliveries.xml` sets a `min`/`max` release speed, in metres per second, for each of the 35 delivery types on each pitch type. In a test, these speeds were raised for every bowler type, the file was installed as a loose file, and bowlers were visibly quicker in a match. The in-game speed gun doesn't show the change, because it reads a separate display value (`MaxFake` in `xml/config/fastbowlers.xml`).
- **Hashed file names are understood.** Files in `data.gob` are named by an MD5 hash of their internal path. For example, `misc/models/ballmarker` is stored as `44b859645e27003c6c8d622903fbcd98.o`. BigTool recovers about 200 real names automatically.
- **Rebuilding is exact.** All 471 `.big` archives inside `data.gob` rebuild byte-for-byte identical when nothing is changed.

## Safety

- **Every change to the game folder goes through `install` or `delete`.** They back up any file they replace or remove and log the change, and `uninstall --last` or `uninstall --all` puts things back exactly.
- **If an install fails halfway** (for example because the game is running and has the file locked), everything from that install is rolled back.
- **BigTool refuses** to extract or build files inside the game folder, to write into any folder you mark as protected, and to install `.exe`/`.dll` files or empty files.
- **It never modifies** `data.gob` or `Cricket07.exe`.

## Commands at a glance

| Command | What it does |
|---|---|
| `config` | Show or set your game folder and protected folders |
| `list <archive>` | List what's inside an archive |
| `extract <archive> <folder>` | Unpack files (decompressed) for editing |
| `pack <folder> <out.big>` | Rebuild a `.big` with its original layout |
| `verify <a.big> <b.big>` | Compare two archives |
| `install <file>...` | Put edited files into the game, with a backup |
| `uninstall --last` / `--all` | Undo installs and deletes |
| `patched` | List loose files in the game folder that override `data.gob` |
| `delete <name>...` | Remove patched files from the game, with a backup, so the game uses the originals again |
| `names build`, `find <text>`, `hash <path>` | Work with the game's hashed file names |

Full details for assistants are in [AGENTS.md](AGENTS.md). Technical notes on the file formats are in [docs/FORMAT.md](docs/FORMAT.md).

## Building and testing (for contributors)

```powershell
.\build.cmd                                   # builds BigTool.exe and the unit tests
.\test-output\BigToolTests.exe                # unit tests: run on any Windows PC
powershell -ExecutionPolicy Bypass -File tests\integration.ps1 [-GameDir "<game folder>"]   # needs your own copy of the game
```

The source is C# 5 in `src\`, compiled with the C# compiler included in Windows. Issues and pull requests are welcome.

## Licence and disclaimer

MIT licence: see [LICENSE](LICENSE).

BigTool is an unofficial fan tool. It is not affiliated with, endorsed by, or supported by Electronic Arts. EA SPORTS and Cricket 07 are trademarks of Electronic Arts Inc. You need your own copy of the game; this repository contains no game files.

## Problems?

Open an issue on GitHub. Include the command you ran and its output; BigTool's output is plain text, so it's easy to paste.
