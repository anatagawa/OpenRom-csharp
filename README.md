<p align="center">
  <img src="assets/icons/OpenROM-Banner.jpeg" alt="OpenROM Banner" width="100%"/>
</p>

<h1 align="center">⬡ OpenROM — C# Edition</h1>
<p align="center"><b>Universal Retro Gaming Toolkit</b> — a C# / WPF rewrite of <a href="https://github.com/M5Devs/OpenROM">OpenROM</a> by M5 Dev</p>

<p align="center">
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-GPL%20v3-blue.svg" alt="License: GPL v3"/></a>
  <img src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-cyan" alt="Platform: Windows"/>
  <img src="https://img.shields.io/badge/.NET-9.0-512BD4?logo=dotnet&logoColor=white" alt=".NET 9"/>
  <a href="https://github.com/anatagawa/OpenRom-csharp/releases/latest"><img src="https://img.shields.io/github/v/release/anatagawa/OpenRom-csharp" alt="Latest release"/></a>
  <a href="https://github.com/M5Devs/OpenROM"><img src="https://img.shields.io/badge/based%20on-M5Devs%2FOpenROM%20v3.9.0-e94560" alt="Based on M5Devs/OpenROM v3.9.0"/></a>
</p>

---

> [!NOTE]
> **This is an unofficial port.** OpenROM was created by **[M5 Dev](https://github.com/M5Devs)** in Dart / Flutter:
> **[github.com/M5Devs/OpenROM](https://github.com/M5Devs/OpenROM)**. This repository rewrites it in **C# (.NET 9)**
> with a native **WPF** interface for Windows, starting from the original's **v3.9.0** source.
> It is not affiliated with or endorsed by M5 Dev. Please report problems with this edition
> [here](https://github.com/anatagawa/OpenRom-csharp/issues), not on the original project.
>
> The original has kept evolving since v3.9.0 (C++ core, plugins, MAME auditor…). The features below
> are those of this C# edition.

OpenROM is a free, open-source **Universal Retro Gaming Toolkit** — one app to convert, patch, compress,
clean and manage a ROM collection. This edition keeps the original's look (sidebar, ROM cards, live
terminal log, themes, translations) and its headless CLI, and adds a few things of its own, such as a
**Lossy FLAC** CHD mode and detection for more CD-based systems.

---

## 📸 Screenshots

| Conversion queue | ROM patcher |
|---|---|
| ![Conversion queue](docs/screenshots/queue.png) | ![ROM patcher](docs/screenshots/patcher.png) |
| **Tools** | **Dreamcast tools** |
| ![Tools](docs/screenshots/tools.png) | ![Dreamcast tools](docs/screenshots/dreamcast.png) |
| **Settings** | **OpenROM Lite** |
| ![Settings](docs/screenshots/settings.png) | ![OpenROM Lite](docs/screenshots/lite.png) |

---

## ⬇️ Download

Get the latest build from the **[Releases page](https://github.com/anatagawa/OpenRom-csharp/releases/latest)**.

| Package | Contents |
|---------|----------|
| 🪟 **OpenROM** | The full toolkit: conversion queue, patcher, tools, Dreamcast tools, themes |
| 🪟 **OpenROM Lite** | CHD conversion only (CUE · BIN · ISO · GDI · CDI · IMG ⇄ CHD), same look, needs only `chdman` |

- **Windows 10 / 11, x64.** The builds are self-contained: nothing else to install.
- Unzip anywhere and run `OpenROM.exe` (or `OpenROM-Lite.exe`). Keep the `assets\windows\` folder next to
  the executable: it holds the conversion tools.
- Settings, logs and imported DATs live in `%APPDATA%\OpenROM`. Set the `OPENROM_CONFIG_DIR` environment
  variable to keep them elsewhere (portable use).

---

## 🎮 Features

### 🔁 ROM Conversion
- **Conversion paths** — ISO, BIN, CUE, TOC, GDI, CDI, IMG, ECM, CHD, CSO, ZSO, RVZ, WIA, WBFS, GCZ, XISO,
  NKit, WUD / WUX / WUA (Wii U) and CCI / ZAR (Xbox 360).
- **Smart platform detection** — reads the disc itself, not the file size: PS1, PS2, PSP, Xbox, Xbox 360,
  GameCube, Wii, Dreamcast, Saturn, Sega CD, PC Engine CD, PC-FX, Neo Geo CD, 3DO and CD-i
  (including "CD-i Ready" discs). CUE sheets are identified from their data track, and mixed-mode discs
  that open with an audio track are handled.
- **Real CHD header parsing** — CHD v4 / v5 headers tell CD and DVD images apart.
- **Correct CHD routing** — `createcd` for CD systems, `createdvd` for DVD systems; asks only when an ISO
  cannot be identified.
- **Three CD compression modes** for CHD:
  - **Lossless (FLAC)** — the standard choice (`cdlz,cdfl`);
  - **Maximum compatibility** — zlib only (`cdzl`), for players that do not support FLAC;
  - **Lossy FLAC** — smallest files: audio tracks are requantized (a port of FSLAC) before conversion;
    data tracks are never altered. Irreversible.
- **Auto CUE generation** for standalone BIN files, with MODE1 / MODE2 detection.
- **Integrity verification** after conversion with `chdman verify`.

### 🩹 ROM Patching
- **Apply**: IPS, IPS32, UPS, BPS, PPF, APS (GBA & N64), EBP, DPS, xdelta3 / VCDIFF and **SSP** (Sega Saturn).
- **Build**: IPS, IPS32, UPS, BPS, EBP, PPF 3.0, APS (GBA & N64), xdelta3 and **DCP** (Dreamcast).
- **Auto format detection** and a **checksum report** (CRC32, CRC16, ROM size, data block…).
- **Base-ROM manifest** — patches built here get a `.json` sidecar (size + SHA-256) so even
  checksum-less formats refuse the wrong ROM.
- **Ignore checksum mode** to force a patch onto a modified ROM.

### 🎮 Dreamcast Tools
- **DCP patch applier** — Universal Dreamcast Patcher `.dcp` files, with xdelta3 deltas.
- **IP.BIN editor** — title, product number, version, release date, region flags, VGA flag; reads IP.BIN
  files and GDI images.
- **GDI track inspector** — track number, LBA, type, sector size, file and size.

### 🗜️ Compression & Extraction
- **ZIP** compression of files or whole folders (fast / normal / ultra) and extraction, with no external tool.
- **Smart skip** of already-compressed formats (CHD, CSO, RVZ, 7Z…).
- **Delete source** option after a successful job.

### 🧹 ROM Header Removal
- Copier header detection and removal for **NES**, **SNES** (internal-header check) and **Game Boy / GBC**,
  with a confidence rating and an automatic `.bak` backup.

### 🗂️ Collection Utilities
- **M3U playlist generator** with automatic disc ordering.
- **BIN merger** — multi-track BIN files into one BIN + CUE, with correct pregap handling.
- **CUE sheet editor**.
- **1G1R cleaner** — keeps one dump per title by region priority, revision and dump quality.
- **ROM renamer** — No-Intro and Redump DATs, CRC32 matching, dry run, local DAT library, fully offline.

### 🖥️ UI & Workflow
- **Native WPF interface** modelled on the original: sidebar, ROM cards with platform gradients, live
  terminal log, drag & drop (files, folders, and drag to reorder the queue).
- **4 themes** (Gaming Dashboard, Cyberpunk 2077, Retro Terminal, Minimal Dark) and a **theme editor**
  with live preview.
- **6 languages** — English, Arabic (right-to-left), Spanish, French, Japanese, Portuguese — using the
  original project's translations.
- **Headless CLI** (`openrom-core.exe`) with JSON output for scripting.
- **Privacy-first** — no telemetry. Update check and RetroAchievements hash check are opt-in and off by default.

---

## 🔁 Conversion Matrix

| Input | Output | Tool | Notes |
|-------|--------|------|-------|
| ISO | CHD | chdman | `createcd` for CD systems, `createdvd` for DVD systems |
| ISO | CSO | maxcso | PSP / PS2 |
| ISO | ECM | ecm | |
| ISO | XISO | extract-xiso | Xbox |
| ISO | RVZ | nodtool | GameCube / Wii |
| ISO | NKIT | nkit | GameCube / Wii |
| BIN · CUE · TOC · GDI · CDI · IMG | CHD | chdman | Auto CUE for a lone BIN |
| BIN | ECM | ecm | |
| CHD | BIN/CUE · ISO · GDI | chdman | Chosen from the CHD's content |
| CSO · ZSO | ISO | maxcso | |
| ECM | ISO · BIN | unecm | |
| XISO | Files | extract-xiso | |
| RVZ · WIA · WBFS · GCZ | ISO | nodtool | |
| WUD · WUX · WUA · NKIT | ISO · WUA · WUD | nkit | Wii U / GameCube / Wii |
| CCI · ZAR | ISO | XGDTool | Xbox 360 |

---

## 🩹 Supported Patch Formats

| Format | Systems | Apply | Build |
|--------|---------|:-----:|:-----:|
| IPS / IPS32 | NES, SNES, GBA and most cartridge systems | ✅ | ✅ |
| UPS | Any ROM | ✅ | ✅ |
| BPS | Any ROM | ✅ | ✅ |
| PPF | PS1 / PS2 disc images | ✅ | ✅ |
| APS (GBA) | Game Boy Advance | ✅ | ✅ |
| APS (N64) | Nintendo 64 | ✅ | ✅ |
| EBP | EarthBound / SNES | ✅ | ✅ |
| DPS | DOS / PC | ✅ | |
| xdelta3 / VCDIFF | Large ROMs, disc images | ✅ | ✅ |
| SSP | Sega Saturn | ✅ | |
| DCP | Sega Dreamcast | Dreamcast screen | ✅ |

---

## 💻 CLI Usage

```bash
# Show all options
openrom-core --help

# Detect file format and platform
openrom-core --detect game.cue

# Convert a single file / a whole folder
openrom-core --input game.cue --format CHD --verify
openrom-core --folder D:\Roms\PS1 --format CHD --compression Max

# CHD CD compression mode: flac (default) | compat | lossy
openrom-core --input game.cue --format CHD --audio-codec compat
openrom-core --input game.cue --format CHD --audio-codec lossy --lossy-rate 1

# Force CD / DVD routing for an unrecognized ISO
openrom-core --input unknown.iso --format CHD --media cd

# Extract a CHD back to BIN/CUE
openrom-core --input game.chd --format BIN/CUE

# Verify an existing CHD
openrom-core --input game.chd --verify-only

# Dreamcast: DCP patch, IP.BIN, GDI
openrom-core --dcp patch.dcp --disc-dir D:\disc --output D:\disc_patched
openrom-core --write-ipbin IP.BIN --region-free --set-vga
openrom-core --read-gdi disc.gdi

# Collection tools
openrom-core --m3u "Game (Disc 1).chd" --m3u "Game (Disc 2).chd"
openrom-core --generate-cue game.bin
openrom-core --merge-bins game.cue
openrom-core --remove-header game.smc
openrom-core --1g1r D:\Roms\SNES --priority "Europe,USA,Japan" --dry-run

# DAT library and renamer
openrom-core --import-dat "Nintendo - Super Nintendo.dat"
openrom-core --scan-roms D:\Roms\SNES
openrom-core --rename-roms D:\Roms\SNES --dry-run

# JSON output for scripting
openrom-core --json --detect game.iso
```

---

## 🎨 Themes

| Theme | Description |
|-------|-------------|
| Gaming Dashboard | Dark, red accent (default) |
| Cyberpunk 2077 | Neon cyan and pink on deep purple |
| Retro Terminal | Green on black, monospace |
| Minimal Dark | Soft dark grey, purple accent |

Make your own in the **Theme Editor** screen: custom themes are saved as `custom_*.json` in the
config folder.

---

## 🛠️ External Tools

Like the original, OpenROM drives well-known command-line tools. The release packages ship them in
`assets\windows\`; they are not stored in this repository. OpenROM looks for each tool in
`%APPDATA%\OpenROM\config.json`, then in `assets\windows\` next to the executable, then on the `PATH`
(see [assets/windows/README.md](assets/windows/README.md)).

| Tool | Purpose | License |
|------|---------|---------|
| **chdman** | CHD conversion (MAME) | GPL v2 |
| **maxcso** | CSO / ZSO | ISC |
| **ecm / unecm** | ECM | GPL v2 |
| **nodtool** | GameCube / Wii formats | MIT / Apache 2.0 |
| **nkit** | NKit, Wii U | see project |
| **extract-xiso** | Xbox ISO | BSD |
| **XGDTool** | Xbox 360 CCI / ZAR | see project |
| **xdelta3** | xdelta / VCDIFF patches | Apache 2.0 |
| **saturn-patcher** | Sega Saturn SSP patches | see project |

---

## 🚀 Building from Source

### Requirements
- **Windows 10 / 11**
- **.NET 9 SDK**
- **Visual Studio 2022 17.12+** (optional — the `dotnet` CLI is enough)

### Projects

| Project | Output | Role |
|---------|--------|------|
| `src/OpenRom.Core` | library | Detection, conversion, patching, Dreamcast and collection tools |
| `src/OpenRom.Cli` | `openrom-core.exe` | Headless CLI |
| `src/OpenRom.Gui` | `OpenROM.exe` | WPF desktop application |
| `src/OpenRom.Lite` | `OpenROM-Lite.exe` | CHD-only desktop application |
| `tests/OpenRom.Core.Tests` | | xUnit tests |

### Build, test and run
```bash
git clone https://github.com/anatagawa/OpenRom-csharp
cd OpenRom-csharp
dotnet build
dotnet test
dotnet run --project src/OpenRom.Gui
```

Drop the external tools in `assets\windows\` at the root of the solution: they are copied next to
`OpenROM.exe` at build and publish time (only `chdman.exe` for OpenROM Lite).

### Publish a self-contained build
```bash
dotnet publish src/OpenRom.Gui -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```
This gives a single compressed `OpenROM.exe` (about 60 MB) with the `assets\windows\` folder beside it.

---

## 🧬 Differences from the original

This edition follows OpenROM v3.9.0 and fixes a few issues found while porting, among them:

- The "Vorbis" CHD option sent chdman a codec (`cdav`) that does not exist, so the conversion always
  failed; it is replaced by the **Maximum compatibility** mode, alongside the new **Lossy FLAC** mode.
- Platform detection: PS1 / PS2 read from the disc's file system, PC Engine CD and PC-FX found on their
  real data track, and 3DO, CD-i and Dreamcast ISO added.
- BIN merging misplaced tracks that start with a pregap; in-place header removal emptied the ROM.
- Unsorted IPS patches, PPF 3.0 headers and N64 APS patches are handled correctly.

The full list, with the reasons for each change, is in [docs/PORTING.fr.md](docs/PORTING.fr.md) (French).

---

## 🙏 Credits

- **[M5 Dev](https://github.com/M5Devs)** — creator of [OpenROM](https://github.com/M5Devs/OpenROM): the
  design, the features, the themes, the translations and the artwork come from the original project.
- **Christian Helmrich** — FSLAC, the "semi-lossless" FLAC mode the Lossy FLAC option is ported from
  (BSD license, see `src/OpenRom.Core/LossyAudio.cs`).
- The authors of chdman (MAME), maxcso, ecm, nodtool, nkit, extract-xiso, XGDTool, xdelta and
  saturn-patcher.

---

## 📄 License

Like the original, this edition is licensed under the **GNU General Public License v3.0**.

| | |
|---|---|
| ✅ | Free to use personally and commercially |
| ✅ | Free to study, modify and distribute |
| ✅ | Forks must remain open source under GPL v3 |

See [LICENSE](LICENSE) for the full text. The bundled external tools keep their own licenses.
