# skyvex

Terminal installer for **SkyVEx** — an asset exporter GUI for *Sky: Children of the Light* (3D maps/models → OBJ, textures → PNG, audio → WAV).

> Windows x64 only. Installing on macOS/Linux is blocked by npm (`os: win32`).

## Install

```
npm install -g skyvex
```

The desktop app and .NET runtime are bundled. No post-install download is required.
Add Python to your system PATH for scans, APK/ZIP access and some map exports, even in C# mode.
Python 3.12 has been tested.

Click the star for settings and parser modules. Use `/lg en` or `/lg cn` in the console to change languages.
Keep custom parsers outside the npm installation folder so updates do not replace them.

In mainland China, use an npm mirror for speed:

```
npm install -g skyvex --registry https://registry.npmmirror.com
```

## Run

```
skyvex
```

Launches the GUI and returns your terminal.

## Links

- Repo & docs: https://github.com/LangHingA/SkyVEx
- Releases: https://github.com/LangHingA/SkyVEx/releases

MIT © LANGHINGA
