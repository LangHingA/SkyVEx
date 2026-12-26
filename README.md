# SkyVEx

**Convenient Visualization and Export of Sky: Children of the Light Assets**

GUI tool for batch-exporting *Sky: Children of the Light* assets — map & model
geometry (OBJ), textures (PNG), and audio (WAV).

[中文](./README-zh.md) | [English](./README.md)

## Downloads

| Edition | Download | Requirements |
| --- | --- | --- |
| **2.0.0** | [Windows x64 ZIP](https://github.com/LangHingA/SkyVEx/releases/download/v2.0.0/SkyVEx-2.0.0-windows-x64.zip) | .NET is included. Python on `PATH` is required for scans and parts of map export. |
| **Legacy 1.0.2** | [Standalone Windows EXE](https://github.com/LangHingA/SkyVEx/releases/download/v1.0.2/SkyVEx.exe) | No separate Python install is required. |

[2.0.0 release notes](https://github.com/LangHingA/SkyVEx/releases/tag/v2.0.0)

To install and launch the Windows x64 desktop app with npm, run the following commands.

```sh
npm install -g skyvex@2.0.0
skyvex
```

## SkyVEx 2.0.0

SkyVEx browses locally available Sky assets and exports maps and models to OBJ, KTX textures to PNG, and streamed FMOD audio to WAV.

- Scan a game-resource directory or open an APK/ZIP containing supported assets.
- Browse terrain, models, textures, and audio. Search by name and export selected items or a whole group.
- Preview 3D geometry and textures, or listen to audio before exporting.
- Discover marker classes and choose which ones to include in a map export.
- Switch between the built-in C# parsers and compatible external Python parsers. Test the selected parser and see the result in the command console.

### Screenshots

| Terrain | Models |
| --- | --- |
| [![Terrain](./docs/v2/terrain.png)](./docs/v2/terrain.png) | [![Models](./docs/v2/models.png)](./docs/v2/models.png) |

| Textures | Audio playback |
| --- | --- |
| [![Textures](./docs/v2/textures.png)](./docs/v2/textures.png) | [![Audio playback](./docs/v2/audio.png)](./docs/v2/audio.png) |

| Built-in C# parsers | External Python modules |
| --- | --- |
| [![Built-in C# parsers](./docs/v2/settings-csharp.png)](./docs/v2/settings-csharp.png) | [![External Python modules](./docs/v2/settings-python.png)](./docs/v2/settings-python.png) |

### Quick start

1. Extract the entire ZIP and run `SkyVEx.Desktop.exe` from the extracted folder.
2. Choose a game or resource folder and click **Scan**, or use **APK / ZIP**.
3. Click a name to preview an asset. Check the assets you want, review the count, choose an output folder and click **Export**. SkyVEx remembers the game and output folders.

### Batch selection

- The current group stays at the top as you scroll. Click its name to collapse it. Its checkbox toggles the entire group, including items hidden by search. **Select all / Deselect all** applies to the current category and filter results.
- **Ctrl** toggles an item, **Shift** selects a range and **Ctrl + Shift** adds a range. Checked assets stay selected across categories and are exported together.

### Language and environment

SkyVEx starts in the system language. Click the star and type `/lg en` or `/lg cn` in the console to save your preference. You can also use `/language English` or `/language Chinese`. Type `help` to list commands.

Python 3.12 was used to verify the release. SkyVEx detects Python automatically from `PATH`. In Python mode, the legacy terrain and texture decoders can use these optional dependencies:

```bash
python -m pip install lz4 Pillow texture2ddecoder
```

### Parser modules

Click the star in the upper-right corner to open Settings. Choose **C#** for the built-in parsers, or choose **Python** to manage external scripts. Browse to a trusted module folder or use **Open Module Folder** to open `tool/scripts` beside the executable. Put compatible `.py` components and their dependencies there, refresh the list, then select and test a terrain or model parser.

Some `Objects.level.bin` files contain scene placement and procedural terrain settings without a baked mesh. Their previews can show referenced models, marker positions, or approximate terrain volumes, depending on the data available.

## Legacy edition 1.0.2

The legacy Windows build is still available through [the 1.0.2 release](https://github.com/LangHingA/SkyVEx/releases/tag/v1.0.2) or npm:

```bash
npm install -g skyvex@1.0.2
skyvex
```

To run the legacy GUI from source, install Python 3.8+ and the dependencies in `tool/scripts/requirements.txt`, then run `python tool/scripts/gui.py`.

### Legacy screenshots

| Terrain + 3D preview | Model library |
| --- | --- |
| ![Terrain](./docs/ui-terrain.png) | ![Models](./docs/ui-models.png) |

| Texture preview | Audio tab |
| --- | --- |
| ![Textures](./docs/ui-textures.png) | ![Audio](./docs/ui-audio.png) |

## Developer CLI examples

```bash
cd tool/scripts
python bintojson.py Objects.level.bin                        # bin → json
python Sky_Bstbake.py --unpack BstBaked.meshes --export-obj  # terrain only (upstream tool)
```

Use the desktop or legacy GUI for complete map and model exports. Both call the
scene export pipeline in `exporter.py`.

## File structure

```
desktop/                           # Avalonia UI and C# parsers
SkyVEx.py                          # Legacy launcher
tool/scripts/
│  [Original — LANGHINGA]
├── desktop_bridge.py          # Desktop-to-Python bridge
├── gui.py                     # Legacy GUI frontend and texture pipeline
├── exporter.py                # Level → OBJ/MTL assembly engine
├── backends.py                # Pluggable backend registry
├── mesh_parser.py             # Pure-Python .mesh parser (all versions)
├── preview3d.py               # OpenGL 3D preview panel
├── bintojson.py               # TGCL .bin → dict/JSON parser (format ref: Miau)
├── audio_export.py            # FMOD .streams.bank → WAV (drives vgmstream)
│
│  [Third-party — verbatim, see each file's header]
├── Sky_Bstbake.py             # Terrain .meshes decoder — ThatSkyOldServer/SkyBstbake (MIT)
├── meshes2obj_json.py         # Optional alt .meshes backend — 县小威 port of that-sky-project (LGPL-2.1)
├── _meshopt/
│   └── lib/
│       └── meshoptimizer.dll  # zeux/meshoptimizer (MIT), self-compiled
└── _vgmstream/                # vgmstream-cli.exe + runtime DLLs (audio decode)
```

See [NOTICE](./NOTICE) for upstream authorship and third-party licenses.

## Third-party files

Both third-party source files are used **unmodified** from their upstream
repositories (only a SkyVEx attribution header is prepended):

| File | Upstream | License |
|------|----------|---------|
| `Sky_Bstbake.py` | [ThatSkyOldServer/SkyBstbake](https://github.com/ThatSkyOldServer/SkyBstbake) — checion (雨人) & Heriel (落秋) | MIT |
| `meshes2obj_json.py` | 县小威 (XiaoWei) — port of [that-sky-project](https://github.com/that-sky-project/that-sky-level) | LGPL-2.1 |

Bundled binaries (used as-is): `meshoptimizer.dll` is compiled from
[zeux/meshoptimizer](https://github.com/zeux/meshoptimizer) (MIT) official
source; `_vgmstream/` is the official [vgmstream](https://github.com/vgmstream/vgmstream)
Windows CLI build (vgmstream-cli.exe + its decoder DLLs). See
[NOTICE](./NOTICE) and `tool/scripts/_vgmstream/COPYING` for their licenses.

## Output

| Data | Description |
|------|-------------|
| Terrain | Ground mesh split by material ID, shared MTL material table, vertex colors and AO |
| Models (in-map) | Scene objects with per-instance transforms applied, X/Z-flipped for Blender |
| Models (standalone) | Individual `.mesh` models exported as OBJ with UVs |
| Markers | Small octahedron pins at interaction points (optional), colored per class |
| Textures | PNG files + `map_Kd` material references (optional) |
| Audio | WAV per selected bank entry |

## How it works (format internals)

The format notes below reference the original Python implementations. SkyVEx also includes C# parsers and uses the same asset formats.

SkyVEx reads several kinds of files. All parsing is done from the raw bytes; the
layouts below were recovered by inspection and cross-checked against public
references (byte layouts only — no third-party parser code).

### `.mesh` — individual models (`mesh_parser.py`)

A `.mesh` file starts with a 32-bit **version** at offset `0x00`. Versions
`0x17`–`0x20` are supported through one unified parser, which splits into two
families:

**Uncompressed (`0x17`–`0x1D`).** Vertex/normal/UV/index blocks sit at fixed
offsets after the header. Positions are 3× `float32` (16-byte stride), UVs are
`float32` pairs, indices are `uint32`. Two header variants exist: `≤0x19`
locates the vertex count by scanning for the first `0x01` marker byte, `0x1A`–
`0x1D` reads it from a fixed offset.

**Compressed (`0x1E`–`0x20`).** The bulk of the file is a single **LZ4** block.
Reaching it correctly is the interesting part:

1. `animated` flag at `0x48`.
2. **Attach-point markers** — a `uint32` *count* at `0x4A`, followed by that
   many fixed **112-byte** records. These are named anchor points (for example
   a cape's `Capestar_Marker_1..5`, where an accessory pins to the body). Most
   meshes have a count of `0`; capes typically carry `5`.
3. The LZ4 payload therefore begins at `payload_off = 0x4E + count * 112`
   (for `≥0x20`). Assuming a fixed `0x4E` — as if there were never any markers —
   is what used to break the handful of cape meshes.
4. The payload header is three `int32`s: `is_compressed`, `compressed_size`,
   `uncompressed_size`. The block is LZ4-decompressed to that size.

Inside the decompressed buffer the geometry can be stored **packed** to save
space — this is what the filename flags advertise:

| Flag | Meaning | How SkyVEx decodes it |
|------|---------|-----------------------|
| `ZipPos` | Positions are 10-bit **quantized** (a `uint32` packs X/Y/Z into 3× 10 bits) | Dequantized against the mesh AABB back to `float32` |
| `ZipUvs` | UVs are 16-bit **quantized** | Dequantized against per-mesh UV min/max |
| `StripNorm` | Normals dropped to save space | Skipped; recomputed by the modeling app |
| `StripAnim` / `CompOcc` | Animation/occlusion streams stripped or compacted | Handled while walking the buffer |

Bone weights (4 indices + 4 weights per vertex) and an embedded skeleton follow
for animated meshes.

### `.meshes` — terrain / map chunks (`backends.py`, `Sky_Bstbake.py`)

A `.meshes` file is an `LVL0` container: a 4-byte magic, a `uint32`
`file_version` at `0x04`, then a table of named 4-char **segments** (`DESC`,
`LOD0`, `GEO0`, `METR`), each with an offset and length. Two complementary
backends read two different segments:

- **`LOD0` (default, BstBake)** — LZ4-compressed *baked* terrain, split per
  patch by `Sky_Bstbake.py`. This carries **material colors**, so it drives the
  colored terrain preview and per-material export. Feature gates by version:
  `METR` from `≥55`, `GEO0` from `≥57`, extra fields from `≥60`.
- **`GEO0` (optional, meshopt)** — geometry encoded with the meshoptimizer
  vertex codec, decoded either by the native `meshoptimizer.dll` or the
  pure-Python `meshes2obj_json.py`. Versions `0x3C`/`0x3D`. No vertex colors.

### Textures (`gui.py`)

KTX textures are read by their `glInternalFormat`, decoded per block-compression
format (BC1 / BC3 / BC4 / BC5 / BC6H / BC7) via `texture2ddecoder`, channel-
swapped BGRA→RGBA, and written out as PNG with matching `map_Kd` entries in the
MTL.

### `.bin` — scene / object placement (`bintojson.py`)

The TGCL `.bin` files list object instances (with per-instance transforms) and
interaction markers. `bintojson.py` walks this structure so the exporter can
place in-map models and emit marker pins.

### Audio (`audio_export.py`)

Sky ships music and SFX as FMOD Studio banks under `Data/Audio/Fmod/`. Each
sound event is three files — `X.bank` (event metadata), `X.assets.bank` (short
samples, encrypted) and `X.streams.bank` (streamed music/ambience). The streamed
banks hold many "subsongs" encoded as Custom Vorbis or FMOD FADPCM.

`audio_export.py` doesn't decode audio itself — it shells out to the bundled
`vgmstream-cli`. It enumerates a bank's subsongs (`-m`) to build the Audio tab,
decodes a single subsong for click-to-preview (played with `winsound`), and
batch-exports every subsong to `Audio/<bank>/<index>_<stream name>.wav`
(`-s 1 -S 0 -o "?03s_?n.wav"`). The encrypted `.assets.bank` samples are skipped.

### Supported versions at a glance

| Kind | Versions | Notes |
|------|----------|-------|
| `.mesh` | `0x17`–`0x20` | uncompressed `0x17`–`0x1D`, LZ4 `0x1E`–`0x20`, incl. `ZipPos`/`ZipUvs` and attach-point markers |
| `.meshes` LOD0 | `file_version ≥ 55` | baked terrain, material colors |
| `.meshes` GEO0 | `0x3C` / `0x3D` | meshopt geometry, no colors |

## Building from source

For the Avalonia desktop application, install the .NET 9 SDK and build from the repository root:

```bash
dotnet build desktop/SkyVEx.Desktop.csproj -c Release
```

To publish a self-contained Windows x64 application folder:

```bash
dotnet publish desktop/SkyVEx.Desktop.csproj -c Release -r win-x64 --self-contained true
```

### Legacy EXE


The released `SkyVEx.exe` is a **standalone one-file bundle** (no Python needed
on the target machine), built with [PyInstaller](https://pyinstaller.org/) from
`SkyVEx.spec`:

```bash
pip install pyinstaller
pyinstaller --noconfirm --clean SkyVEx.spec
```

The spec uses `tool/scripts/gui.py` as the entry point and bundles the sibling
scripts, the `meshoptimizer.dll`, the icon, and the license files as data, so
the frozen `SCRIPT_DIR` (`sys._MEIPASS`) can path-import them at runtime. The
output is `dist/SkyVEx.exe`.

A lightweight alternative is the source launcher `SkyVEx.py`, which just spawns
`gui.py` with an external Python — build it with
`pyinstaller --onefile --noconsole --icon=icon.ico --name SkyVEx SkyVEx.py`, but
that variant still needs Python installed on the target machine.

## Troubleshooting

| Problem | What to check |
| --- | --- |
| SkyVEx cannot find Python | Run `python --version` in a new terminal. Add Python to `PATH` if needed, then restart SkyVEx. |
| An external parser does not appear | Choose Python mode, use **Open Module Folder** to check the location, and refresh the list. |
| A parser loads but preview fails | Test the selected parser with a resource of the same type. Settings shows the result in the command console. |
| No assets were found | Select a folder or archive containing supported resource files such as `.meshes`, `.mesh`, `.ktx`, or `.streams.bank`. |
| A Python decoder reports a missing dependency | Install the optional terrain or texture dependencies listed under Quick start. |

## Credits

- **GUI, export engine, `.bin`/`.mesh` parsers, 3D preview, texture pipeline, audio export, backend system** — LANGHINGA (this project's original code).
- **Terrain decoder** `Sky_Bstbake.py` — checion (雨人) & Heriel (落秋), [ThatSkyOldServer/SkyBstbake](https://github.com/ThatSkyOldServer/SkyBstbake) (MIT).
- **Optional `.meshes` backend** `meshes2obj_json.py` — 县小威 (XiaoWei), port of [that-sky-project](https://github.com/that-sky-project/that-sky-level) (LGPL-2.1).
- **C# texture decoding** — [BCnEncoder.NET](https://github.com/Nominom/BCnEncoder.NET) by Nomi Lakkala.
- **Native decoder** `meshoptimizer.dll` — [Arseny Kapoulkine (zeux)](https://github.com/zeux/meshoptimizer) (MIT).
- **Audio decoder** `vgmstream-cli` — [vgmstream](https://github.com/vgmstream/vgmstream) (official Windows build, bundled unmodified).
- **Format references (public byte layouts, no code):** Miau — [Sky-.bin-reader](https://github.com/Miau0x1/Sky-.bin-reader); kfhammond — [SkyModelViewer](https://github.com/kfhammond/SkyModelViewer).

## License

SkyVEx's own code is released under the **MIT License** — see [LICENSE](./LICENSE).

`meshes2obj_json.py` is licensed under **LGPL-2.1** (that file only) — see its
header and the full license text at [licenses/LGPL-2.1.txt](./licenses/LGPL-2.1.txt).
Third-party components retain their original licenses; see
[NOTICE](./NOTICE).
