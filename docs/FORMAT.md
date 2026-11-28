# Cricket 07 archive format notes

Findings from building BigTool, checked against a retail copy of EA SPORTS Cricket 07 (PC).

## BIGF archives (`.big`, `Data\data.gob`)

| Offset | Size | Meaning |
|---|---|---|
| 0 | 4 | `BIGF` |
| 4 | 4 | Size field, usually the file length as uint32 **little-endian** (see quirks) |
| 8 | 4 | Number of entries, uint32 **big-endian** |
| 12 | 4 | Header-size field, big-endian |
| 16 | … | Entry table: per entry, offset (BE uint32), size (BE uint32), zero-terminated ASCII name |

After the table come some bytes (often an `L234` tag), then the entry data. The data isn't always stored in table order.

### Layouts seen

| Archive | Header field minus table end | Bytes after table | Offset alignment | Size field |
|---|---|---|---|---|
| Model/texture `.big` (player and kit mods: `model.o` + `textures.fsh`) | +8 | `L234` + 4 zero bytes, zero padding | 256 | LE file length |
| Gameplay-patch config `.big` | +3 | zeros | none (variable gaps) | LE file length |
| `Audio\ambient.big` | 0 | zeros | — | LE file length |
| `Data\data.gob` (341 MB, 3505 entries) | +8 | `L234 00000001`, zeros | 2048 | LE file length |
| Stock config `.big` inside `data.gob` (`configs/configs`) | 0 | `EA` filler | none | **BE**, 1 below file length, with 1 trailing byte |

### Quirks inside `data.gob`

Of the 471 `.big` archives stored inside `data.gob`:
- 35 store the size field **big-endian** and a few bytes (1–156) below the file length.
- Some fill the small gaps between entries with `0xEA` in place of zeros.
- Some have bytes after the last entry.

The game appears to ignore the size field: a rebuilt archive with a standard little-endian size was accepted. BigTool's `_manifest.txt` records `sizeendian`, `sizedelta`, `trailer` and non-zero gap bytes, so unchanged archives rebuild byte-for-byte (all 471 do).

### Duplicate names

`data.gob` contains 7 names stored twice, always with identical contents.

## RefPack compression

Many `data.gob` entries are compressed with EA's RefPack.

**Header:** byte 0 is `0x10` with optional flags, byte 1 is `0xFB`.
- Flag `0x01` means a compressed-size field follows.
- Flag `0x80` means sizes are 4 bytes instead of 3.
- Then comes the uncompressed size, big-endian.

**Commands,** with `b0` the command byte:

| `b0` | Extra bytes | Literals | Copy length | Copy distance |
|---|---|---|---|---|
| `< 0x80` | `b1` | `b0 & 3` | `((b0 >> 2) & 7) + 3` | `((b0 & 0x60) << 3) + b1 + 1` |
| `< 0xC0` | `b1 b2` | `b1 >> 6` | `(b0 & 0x3F) + 4` | `((b1 & 0x3F) << 8) + b2 + 1` |
| `< 0xE0` | `b1 b2 b3` | `b0 & 3` | `((b0 & 0x0C) << 6) + b3 + 5` | `((b0 & 0x10) << 12) + (b1 << 8) + b2 + 1` |
| `< 0xFC` | — | `((b0 & 0x1F) << 2) + 4` | 0 | — |
| `>= 0xFC` | — | `b0 & 3`, then stop | 0 | — |

Literals are copied first, then the back-reference. Back-references may overlap the output, so copy byte by byte.

## Hashed names

A stored name is `MD5(internal path)` in lowercase hex, plus the original extension. The internal path is lowercased, uses `/`, and has no extension.

- `misc/models/ballmarker` → `44b859645e27003c6c8d622903fbcd98.o`
- `misc/models/bowlmarker` → `a6da3cf7dc3df064d630a9a9c5fd6b28.o`
- `configs/configs` → `2bb7ad25c9aa96dc7b6f670d84a4df83.big`

Names can be recovered by hashing path-like strings found in `Cricket07.exe` and inside `data.gob` itself (`BigTool names build`).

## Loose-file override

A file placed in the game folder under its stored name (for example `2bb7ad25c9aa96dc7b6f670d84a4df83.big`) is used in place of the copy inside `data.gob`. Loose files are stored uncompressed. This was confirmed in-game with an edited pitch-physics config.
