# Pai Basalt Tray

A lightweight cross-platform system-tray companion for the **[Basalt-RTX40](https://github.com/FahadAlAlawi/basalt-RTX40)** local LLM server (NVIDIA RTX 40-series).

Start and stop the server, switch the active model on the fly, install or remove model packs from Hugging Face, update the server from GitHub releases, tune settings and watch GPU / VRAM / RAM / tokens-per-second — all from the tray icon or a small dark panel.

Built with **.NET 10 + Avalonia UI**. One code base, native Windows and Linux builds, no runtime to install (self-contained single file).

![Dashboard](assets/screenshots/dashboard.png)

## Features

- **Tray icon with live state** — colour reflects the server state (stopped, starting/loading, ready, generating, asleep/paused, error); tooltip shows the model and speed.
- **Tray menu** — open the panel, start / stop / restart the server, switch models (the server performs a live swap), unload / sleep / wake / pause, open the web console and server folder, toggle autostart, pick the language, quit.
- **Status page** — current model and state with load progress, model switcher, live metric tiles (GPU utilisation / temperature / power, VRAM, RAM, tok/s, active request, port / PID / uptime) and the log tail.
- **Models page** — installed models (from `basalt_config.json` plus `.basalt` files found in the models folder): add from file, edit entry parameters (alias, path, GPU, max context, KV cache, vision, reasoning effort), remove from config, delete from disk. Model catalogue from Hugging Face (`docs/models/models.json` of the installed release): pack sizes, download with HTTP-range resume, SHA-256 verification, cancel, automatic registration in the config.
- **Settings page** — general options, paths (Basalt folder, Python, models folder, log file), server host / port / API key, engine options (`resident-experts`, `vram-reserve-mib`, `idle-unload`). The config is validated with `basalt config check` before saving, the previous file is kept as `.bak`, “Save and restart” applies changes immediately.
- **Updates page** — latest GitHub release, release notes, download with progress, SHA-256 check, in-place extraction next to the current version, migration of config / API key / totals / extra files in `bin` (e.g. FFmpeg DLLs), generated start script, optional old-version removal and server restart.
- **Log page** — tail of the server log with auto-refresh.
- **Setup wizard** — first-run assistant: interface language → component check (NVIDIA GPU, Python 3.12+, FFmpeg, Basalt-RTX40, models folder) → download the latest Basalt-RTX40 release from GitHub → folders, port, autostart → finish. Missing components can be installed right from the wizard (Python download page, FFmpeg libraries fetched automatically on Windows, system package hint on Linux).
- **9 interface languages** — English, العربية, Español, Français, Italiano, 한국어, Русский, Türkçe, 中文; “System” follows the OS language, otherwise English. The whole app switches instantly, no restart.
- **Works with an already running server** — if Basalt was started manually, the tray adopts it and controls it through the HTTP API.
- **Autostart** — Registry `Run` key on Windows, XDG autostart on Linux.

| Models | Settings |
| --- | --- |
| ![Models](assets/screenshots/models.png) | ![Settings](assets/screenshots/settings.png) |

| Updates | Setup wizard |
| --- | --- |
| ![Updates](assets/screenshots/updates.png) | ![Setup wizard](assets/screenshots/setup-wizard.png) |

## Installation

### Windows (x64)

1. Download **`PaiBasaltTray-Setup-<version>.exe`** from [Releases](../../releases) and run it.
   The installer is multilingual (English, العربية, Español, Français, Italiano, 한국어, Русский, Türkçe),
   lets you choose the folder, start with Windows and a desktop shortcut, and picks the interface language you selected.
2. Launch **Pai Basalt Tray**. On first run the setup wizard checks the components and can download the latest
   Basalt-RTX40 release from GitHub. You need an NVIDIA RTX 40-series GPU with a current driver; Python 3.12+
   is required by the server (the wizard shows a download link if it is missing). FFmpeg libraries (video input)
   can be fetched automatically into the server's `bin` folder.

A portable `PaiBasaltTray.exe` (single self-contained file) is attached to each release as well.

### Linux (x64)

Requirements: a desktop session with a StatusNotifier/AppIndicator tray (KDE, XFCE, Cinnamon, MATE; on GNOME install the
“AppIndicator and KStatusNotifierItem Support” extension), NVIDIA driver with `nvidia-smi`, and `python3` ≥ 3.12.
FFmpeg is optional (video input) — install it with your package manager, e.g. `sudo apt install ffmpeg`.

**Universal archive** — `PaiBasaltTray-linux-x64.tar.gz` from [Releases](../../releases):

```sh
tar -xzf PaiBasaltTray-linux-x64.tar.gz
cd PaiBasaltTray-linux-x64
./install.sh              # installs to ~/.local (binary, icon, menu entry)
./install.sh --autostart  # also start the tray on login
./install.sh --uninstall  # remove
```

**AppImage** — `PaiBasaltTray-x86_64.AppImage` (when attached to the release): `chmod +x` and run.

**Debian/Ubuntu** — `sudo apt install ./pai-basalt-tray_<version>_amd64.deb`.

The in-app setup wizard works the same way as on Windows: it checks the components and can download the latest
Basalt-RTX40 Linux release from GitHub.

## How it works

- **Server lifecycle** — the tray starts `bin/basalt(.exe) serve --config … --api-key-file …` without a console window
  and captures its output into the log file. Stopping uses `POST /shutdown` (the engine releases VRAM/RAM cleanly),
  falling back to killing the process tree. Crashes are detected and can be restarted automatically.
- **Control API** — everything else goes through the Basalt HTTP API on `127.0.0.1:<port>`:
  `/health`, `/v1/models`, `/status`, `/v1/load`, `/v1/unload`, `/sleep`, `/wake`, `/pause`, `/shutdown`.
- **Releases** — the updater and the setup wizard download the asset matching the platform
  (`*-windows-x64.zip` or `*-linux-x64.tar.gz`/`*-linux-arm64.tar.gz`) from the latest GitHub release,
  verify the SHA-256 digest published by GitHub and extract it next to the current installation.
- **Models** — the catalogue is built from the installed release's `docs/models/models.json` and the Hugging Face
  tree API; downloads resume with HTTP Range requests and are verified against the LFS SHA-256.

### Where things are stored

| | Windows | Linux |
| --- | --- | --- |
| App settings | `%APPDATA%\PaiBasaltTray\settings.json` | `~/.config/pai-basalt-tray/settings.json` |
| Catalogue cache | `%APPDATA%\PaiBasaltTray\cache\` | `~/.cache/pai-basalt-tray/` |
| Server log (default) | `<parent of server folder>\basalt-rtx40-server.log` | same next to the server folder |
| Autostart | `HKCU\…\Run\PaiBasaltTray` | `~/.config/autostart/pai-basalt-tray.desktop` |

The server itself keeps its own files in its folder: `basalt_config.json`, `basalt-key.txt`, totals files.

## Build from source

Prerequisites: [.NET SDK 10](https://dotnet.microsoft.com/download).

```sh
# Windows (self-contained single file)
dotnet publish src/PaiBasaltTray/PaiBasaltTray.csproj -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist/win-x64

# Windows installer (Inno Setup 6+)
iscc installer\windows\PaiBasaltTray.iss

# Linux (cross-publish works from any OS; run on Linux to test)
dotnet publish src/PaiBasaltTray/PaiBasaltTray.csproj -c Release -r linux-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist/linux-x64
```

The GitHub Actions workflow (`.github/workflows/build.yml`) builds the Windows installer, the Linux
`tar.gz` / `.deb` / AppImage and attaches everything to a GitHub Release when a `v*` tag is pushed.

Command-line arguments: `--minimized` (start in the tray), `--page dashboard|models|settings|updates|log`,
`--setup` (open the setup wizard).

## Project layout

```
src/PaiBasaltTray/          .NET 10 / Avalonia application
  Platform.cs               OS differences: paths, Python, autostart, nvidia-smi, RAM, release assets
  AppSettings.cs            tray settings (JSON)
  BasaltConfig.cs           basalt_config.json editing (preserves unknown keys)
  BasaltApi.cs              HTTP client for the Basalt control API
  ServerController.cs       server process lifecycle + 1 s status polling
  SystemMonitor.cs          GPU (nvidia-smi) and RAM samples
  Catalog.cs                Hugging Face catalogue and resumable downloader
  Updater.cs                GitHub releases, download, zip / tar.gz extraction
  Loc.cs, LocaleData*.cs    9-language localisation
  UI/                       Avalonia UI: tray, main window, pages, dialogs, setup wizard
installer/windows/          Inno Setup script
installer/linux/            install.sh, .desktop entry
assets/                     icon and screenshots
.github/workflows/          CI: Windows + Linux builds, release artefacts
```

## Localisation

All UI strings live in `LocaleDataA/B/C.cs` (key → `[en, ar, es, fr, it, ko, ru, tr, zh]`). To add a language, add its
code to `L.Order`/`L.Locales` in `Loc.cs`, a culture entry, and a column to the tables; missing strings fall back to English.

## License

[MIT](LICENSE)

Basalt-RTX40 itself is a separate project by its authors — see [FahadAlAlawi/basalt-RTX40](https://github.com/FahadAlAlawi/basalt-RTX40).
