# BigTool: guide for AI assistants

You are helping someone mod **EA SPORTS Cricket 07**. They tell you what they want changed. You find the right file, extract it, edit values, install it, and they play to test. They usually don't edit files themselves. Use `BigTool.exe` for all archive work and every change to the game folder.

## First-time setup

Do these in order the first time, and again if `BigTool.exe` is missing.

1. **Build:** run `build.cmd` in this folder. It compiles `BigTool.exe` with the C# compiler included in Windows and prints `build ok`. Optionally run `test-output\BigToolTests.exe`; every test should pass.
2. **Game folder:** run `BigTool config`.
   - If it shows `game: <folder> (from registry)`, confirm the folder with the user.
   - If it shows `game: not set`, ask the user where Cricket 07 is installed. It's the folder that contains `Data\data.gob`. Then run `BigTool config game "<folder>"`.
3. **Protected folders:** ask the user which folders hold their own backups, other mods, or downloaded patches. Run `BigTool config protect "<folder>"` for each. BigTool then refuses to write into them.
4. **Names:** run `BigTool names build`. It takes about a minute and writes `names.txt` (around 200 real names for hashed files).

## Rules

- **Change game files only with `install` or `delete`.** Never copy, edit, rename or delete files in the game folder by hand. `install` and `delete` back up and log; `uninstall` undoes them. To remove a patch, use `delete`; run `patched` first to see which loose files override `data.gob`.
- **Change settings only with `BigTool config`.** Never edit `bigtool-settings.txt` by hand. BigTool rejects relative paths, `%VARIABLES%` and wrongly encoded text in it, because they would silently protect nothing.
- **Work in `work\`** (in this folder), never inside the game folder or a protected folder. BigTool enforces this.
- **Never modify `data.gob` or `Cricket07.exe`.**
- **After every change, tell the user** what you changed (file, old and new values), and that `BigTool uninstall --last` undoes it.
- **Before editing a file, check whether the game folder already holds a loose copy** (from a patch or mod). If it does, that copy is what the game uses: copy it to `work\`, edit it there, and install it.
- Change a few values at a time so the user can tell what each change did.
- **Edit so that only the values change.** The game's text files use Windows line endings (CRLF), and some tools convert them silently: `sed -i` in Git Bash turns them into LF. In PowerShell, a regex replace between `[IO.File]::ReadAllText` and `[IO.File]::WriteAllText`, both with `[Text.Encoding]::GetEncoding(28591)`, keeps every other byte. Before installing, check: replacing a number with one of the same length must leave the file's size, and the rebuilt archive's size, unchanged.

## Commands

Run as `& "<this folder>\BigTool.exe" <command> ...` from PowerShell. Quote paths, because the game folder usually has spaces and brackets.
- **Exit codes:** 0 means success, 1 means failure.
- **Errors** go to stderr and start with `ERROR:`.
- **Warnings** go to stdout and start with `WARNING:`.
- `--game <dir>` overrides the configured game folder for one command.

| Command | Details |
|---|---|
| `config [game <dir> \| protect <dir> \| unprotect <dir>]` | With no arguments: `settings file:`, `game: <dir> (from settings\|registry)` or `game: not set`, and `protect:` lines. `config game` needs a folder with `Data\data.gob` (or `--force`). Settings live in `bigtool-settings.txt`. |
| `list <archive> [--filter <text>]` | Tab-separated `index name size storage unpacked path`, then `<shown> of <total> entries`. `storage` is `refpack` or `plain`. `path` is the recovered name or `-`. The filter matches the stored name or path. No match exits 1. |
| `extract <archive> <outdir> [--filter <text>] [--names-file <file>] [--raw]` | Writes entries (decompressed unless `--raw`) plus `_manifest.txt`. `--names-file`: one stored name per line, and all must exist. A filtered extract still writes the full archive's manifest, so packing that folder fails with `missing file` (by design). Duplicate names in `data.gob` (7, all identical) are written once. |
| `pack <dir> <out.big> [--force]` | Rebuilds using `_manifest.txt`, keeping the original order, alignment, padding and header quirks. Unchanged files rebuild byte-identical (for archives with RefPack entries, only when extracted with `--raw`). Extra files in the folder are appended. Entries are stored uncompressed, which the game accepts. Without a manifest, it uses the game's model-archive layout: name order, 256-byte alignment, `L234` tag. |
| `verify <a.big> <b.big>` | `MISSING`/`EXTRA`/`DIFFERENT <name>` lines, then `RESULT: same contents, byte-identical`, `RESULT: same contents, not byte-identical`, or `RESULT: <n> differences` (exit 1). Compares decompressed contents. |
| `install <file>... [--game <dir>] [--force]` | Copies files into the game folder, backs up replaced files to `backups\<id>\`, and logs to `install-log.txt`. Warns if a name isn't an entry in `data.gob`. If anything fails, the whole call is rolled back (`nothing was changed`). If the rollback also fails, the error starts `ROLLBACK INCOMPLETE`, names each file, and keeps its backup. Refuses `.exe`, `.dll` and empty files unless `--force`. |
| `uninstall --last \| --all [--game <dir>]` | Undoes installs and deletes, newest first. |
| `delete <name>... [--game <dir>] [--force]` | Deletes patched files from the game folder. Names are relative to it, such as `Misc\<name>`; `/` also works. Each file is backed up to `backups\<id>\` and logged as `deleted`, so `uninstall` puts it back. Prints `deleted <name> (backup <path>)`, then `<n> files deleted (install <id>)`. Only names that are `data.gob` entries unless `--force`. Never deletes `data.gob`, `.exe` or `.dll` files, anything in a protected folder, or anything outside the game folder, even with `--force`. Names are checked as Windows resolves them, so `x.exe.` counts as `x.exe`. If anything fails, the whole call is rolled back. |
| `patched [--game <dir>]` | Lists loose files in the game folder, subfolders included, that override `data.gob` entries. Protected folders inside the game folder are skipped. Each line is `<relative path>\t<stored name>\t<recovered path or ->`, then `<n> patched files`. |
| `hash <internal path>...` | `misc/models/ballmarker -> 44b859645e27003c6c8d622903fbcd98` |
| `names build [--from <file>]...` | Recovers names by scanning `Cricket07.exe` and `data.gob`, merging into `names.txt`. |
| `find <text>` | `<path>\t<stored name>\t<archive>` per match, then `<n> matches` (exit 1 if none). |
| `help [command]` | Usage and version. |

## Workflows

Examples assume the game is at `C:\Games\EA SPORTS(TM) Cricket 07`; use the user's real folder from `BigTool config`.

**1. A file stored directly in `data.gob`** (shot, fielding or delivery XML, models, textures):
```powershell
$bt = ".\BigTool.exe"; $gob = "C:\Games\EA SPORTS(TM) Cricket 07\Data\data.gob"
& $bt find ballmarker                       # or: & $bt list $gob --filter <hash or path>
& $bt extract $gob ".\work\edit1" --filter 44b859645e27003c6c8d622903fbcd98
# ...edit the extracted file...
& $bt install ".\work\edit1\44b859645e27003c6c8d622903fbcd98.o"
```

**2. A config inside a `.big`.** Difficulty, pitch physics and CPU batting tactics are all in `2bb7ad25c9aa96dc7b6f670d84a4df83.big` (`configs/configs`), which holds `field_physics.cfg`, `u_*`/`l_*` difficulty files and `oneday*.cfg`:
```powershell
# Use the loose copy in the game folder if there is one; otherwise extract it from data.gob:
& $bt extract $gob ".\work\src" --filter 2bb7ad25c9aa96dc7b6f670d84a4df83
& $bt extract ".\work\src\2bb7ad25c9aa96dc7b6f670d84a4df83.big" ".\work\cfg"
# ...edit .\work\cfg\field_physics.cfg...
& $bt pack ".\work\cfg" ".\work\out\2bb7ad25c9aa96dc7b6f670d84a4df83.big"
& $bt verify ".\work\src\2bb7ad25c9aa96dc7b6f670d84a4df83.big" ".\work\out\2bb7ad25c9aa96dc7b6f670d84a4df83.big"   # expect DIFFERENT for your edited file only
& $bt install ".\work\out\2bb7ad25c9aa96dc7b6f670d84a4df83.big"
```

**3. Undo:** `& $bt uninstall --last`, or `--all`.

## Useful knowledge

- `field_physics.cfg`: per pitch condition (Hard, Damp, Dusty, Normal, Green), `Hardness` is bounce. Stock values are 0.15–0.35; 0.85 gives head-high bounce.
- `xml/config/deliveries.xml` (`cc7e3c04d4e7cb0f30d6d6e99904efb9.xml`, directly in `data.gob`) has one `<Delivery>` row for each of 35 delivery types × 6 pitch types. Each row's `min`/`max` is the release speed in m/s (proven in-game), `hardness` is that delivery's bounce off that pitch, and `friction` is grip.
- `xml/config/fastbowlers.xml` gives named bowlers their own top speed, `MaxReal` in m/s. `MaxFake` (mph) is only what the speed gun shows, so the speed gun can't confirm a speed change.
- Shot behaviour lives in about 400 `<ShotAttributes>` XML files in `data.gob`. Each has `Yaw`/`Pitch`/`MinPower`/`MaxPower` per timing zone (Start, Early, Ideal, Late, End), for normal shots and six hits.
- Fielding presets are `<fieldingoption>` XML files with x/y positions for `Fielder_0`–`Fielder_8`.
- `.o` (models), `.fsh` (textures) and `.ffn` (fonts) are EA binary formats that BigTool moves but doesn't edit.
- Format details: [docs/FORMAT.md](docs/FORMAT.md).
