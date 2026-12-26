# Pai Basalt Tray

A lightweight cross-platform system-tray companion for the **[Basalt-RTX40](https://github.com/FahadAlAlawi/basalt-RTX40)** local LLM server (NVIDIA RTX 40-series).

Start and stop the server, switch the active model on the fly, chat with it (text, images, documents), install or remove model packs from Hugging Face, update the server from GitHub releases, tune settings and watch GPU / VRAM / RAM / tokens-per-second — all from the tray icon or a small dark panel.

Built with **.NET 10 + Avalonia UI**. One code base, native Windows and Linux builds, no runtime to install (self-contained single file).

Built for my own Basalt-RTX40 setup and shared in case it helps others. This is an **unofficial community companion** — not affiliated with or endorsed by the Basalt-RTX40 project.

![Dashboard](assets/screenshots/dashboard.png)

## Features

- **Tray icon with live state** — colour reflects the server state (stopped, starting/loading, ready, generating, asleep/paused, error); tooltip shows the model and speed.
- **Tray menu** — open the panel, start / stop / restart the server, switch models (the server performs a live swap), unload / sleep / wake / pause, open the web console and server folder, toggle autostart, pick the language, quit.
- **Status page** — current model and state with load progress, model switcher, live metric tiles (GPU utilisation / temperature / power, VRAM, RAM, tok/s, active request, port / PID / uptime) and the log tail.
- **Chat page** — talk to the loaded model without leaving the app: streaming replies over the OpenAI-compatible API with live speed (tok/s, prompt tok/s, tokens, drafter accepts), a collapsible “Reasoning” block, Stop, and Markdown rendering with copyable code blocks. Attach images (when Vision is enabled for the model) and documents (PDF, DOCX, XLSX, PPTX, text); the history survives restarts (`chat_history.json`), shows context usage and can be cleared. When the context reaches 75% of the model's window, old messages are automatically compressed into a model-written summary (the **Compress** button does the same on demand); the latest exchange always stays verbatim.
- **Models page** — installed models (from `basalt_config.json` plus `.basalt` files found in the models folder): add from file, edit entry parameters (alias, path, GPU, max context, KV cache, vision, reasoning effort, expert cache, drafting window) and a collapsible **Advanced settings** block with per-model sampling and thinking-loop overrides (temperature, top-p, top-k, min-p, presence/frequency/repetition penalties, penalty window, seed, thinking-loop-tokens, thinking-cycle-tokens, thinking-max-codeblocks); each is a slider plus a numeric field, empty means the default declared in the `.basalt` pack's own metadata (read from the pack, with a “Reset to model defaults” button), remove from config, delete from disk. Model catalogue from Hugging Face (`docs/models/models.json` of the installed release): pack sizes, download with HTTP-range resume, SHA-256 verification, cancel, automatic registration in the config.
- **Settings page** — general options, paths (Basalt folder, Python, models folder, log file), server host / port / API key, engine options (`resident-experts`, `vram-reserve-mib`, `idle-unload`). The config is validated with `basalt config check` before saving, the previous file is kept as `.bak`, “Save and restart” applies changes immediately.
- **Updates page** — latest GitHub release, release notes, download with progress, SHA-256 check, in-place extraction next to the current version, migration of config / API key / totals / extra files in `bin` (e.g. FFmpeg DLLs), generated start script, optional old-version removal and server restart. If Basalt-RTX40 is not installed yet, the same button installs the release into a folder you pick.
- **Log page** — tail of the server log with auto-refresh.
- **Setup wizard** — first-run assistant: interface language → component check (NVIDIA GPU with an RTX 40-series warning, CUDA 13 / cuBLAS libraries, Python 3.12+ — older versions such as 3.11 are flagged, Basalt-RTX40, server Python packages, FFmpeg, models folder) → download the latest Basalt-RTX40 release from GitHub into a folder of your choice → folders, port, autostart → finish. Missing components can be handled right from the wizard: **Install Basalt-RTX40** downloads and extracts the release into the chosen folder; **Install dependencies** runs `uv sync` in the server folder to create its `.venv` with the packages pinned in `pyproject.toml` / `uv.lock` (`uv` is downloaded automatically if it is not installed, with a `python -m venv` + pip fallback); **Download FFmpeg** fetches the libraries on Windows even before Basalt is installed (they are kept and copied into the server's `bin` automatically once the server is installed); a missing CUDA Toolkit 13 is flagged with a download link; the models folder can be created or changed in place; old/missing Python gets a download link (Windows) or a package hint (Linux). The server Python packages are also checked and installable from **Settings**.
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
2. Launch **Pai Basalt Tray**. On first run the setup wizard checks the components (NVIDIA RTX 40-series GPU, CUDA
   Toolkit 13, Python 3.12+, FFmpeg) and can download the latest Basalt-RTX40 release from GitHub into a folder of your
   choice. It also installs the server's Python packages into its `.venv` with `uv sync` (downloading `uv` if it is not
   installed), fetches the FFmpeg libraries into the server's `bin` folder, and creates or picks the models folder.
   Afterwards add at least one model on the Models page — Basalt-RTX40 cannot start with an empty models list. An
   NVIDIA RTX 40-series GPU and CUDA Toolkit 13 are required; other NVIDIA cards and a missing CUDA are flagged with a
   warning in the wizard.

A portable `PaiBasaltTray.exe` (single self-contained file) is attached to each release as well.

The uninstaller removes the program and the autostart entry and asks whether to also delete the tray settings and
cache (`%APPDATA%\PaiBasaltTray`); the default answer is **No**, and silent uninstalls keep the settings. The
Basalt-RTX40 folder, its `basalt_config.json` / `basalt-key.txt`, the models and the server log are never removed.

### Linux (x64)

Requirements: a desktop session with a StatusNotifier/AppIndicator tray (KDE, XFCE, Cinnamon, MATE; on GNOME install the
“AppIndicator and KStatusNotifierItem Support” extension), NVIDIA driver with `nvidia-smi`, the NVIDIA CUDA Toolkit 13
(the server's release archive does not include cuBLAS), `python3` ≥ 3.12 (the wizard installs the server's Python
packages into its `.venv` with `uv sync` and downloads `uv` if needed), and the runtime libraries the tray needs — ICU
and the X11/Fontconfig libraries:

```sh
# Debian / Ubuntu
sudo apt install libicu-dev libx11-6 libice6 libsm6 libfontconfig1
# Fedora
sudo dnf install libicu libX11 libICE libSM fontconfig
# Arch
sudo pacman -S icu libx11 libice libsm fontconfig
```

Without `libicu` the app stops at startup with *“Couldn't find a valid ICU package installed on the system”* (typical for
minimal Ubuntu, WSL and containers). The `.deb` declares these dependencies and pulls them in automatically; for the
`tar.gz` and the AppImage install them yourself before the first launch. FFmpeg is optional (video input) — install it
with your package manager, e.g. `sudo apt install ffmpeg`.

**Universal archive** — `PaiBasaltTray-linux-x64.tar.gz` from [Releases](../../releases):

```sh
tar -xzf PaiBasaltTray-linux-x64.tar.gz
cd PaiBasaltTray-linux-x64
./install.sh              # installs to ~/.local (binary, icon, menu entry)
./install.sh --autostart  # also start the tray on login
./install.sh --uninstall  # remove
```

**AppImage** — `PaiBasaltTray-x86_64.AppImage` (when attached to the release): `chmod +x` and run. It still needs the
system libraries listed above (`libicu`, X11, Fontconfig).

**Debian/Ubuntu** — `sudo apt install ./pai-basalt-tray_<version>_amd64.deb` — the package depends on
`libicu-dev | libicu74 | libicu76 | libicu78`, `libx11-6`, `libice6`, `libsm6` and `libfontconfig1`, so `apt` installs
whatever is missing.

The in-app setup wizard works the same way as on Windows: it checks the components and can download the latest
Basalt-RTX40 Linux release from GitHub.

## How it works

- **Server lifecycle** — the tray starts `bin/basalt(.exe) serve --config … --api-key-file …` without a console window
  and captures its output into the log file. Stopping uses `POST /shutdown` (the engine releases VRAM/RAM cleanly),
  falling back to killing the process tree. Crashes are detected and can be restarted automatically.
- **First run with an installed server** — the Basalt release archive ships no config, so the tray creates
  `basalt_config.json` (a version 2 config with an empty `models` list) and `basalt-key.txt` (a random API key) in the
  server folder if they are missing. Basalt-RTX40 refuses to start with an empty `models` list, so add at least one
  model on the Models page before pressing Start: without a model the tray says so explicitly instead of failing with
  a missing-config error, and settings (port, host, engine) can still be saved before the first model is added.
- **Server Python environment** — the wizard and Settings check the server's packages (`numpy`, `jinja2`, `markupsafe`,
  `regex`, `pyyaml`, `tqdm`, `pillow`, `pypdf`, `psutil`, pinned in the release's `pyproject.toml` / `uv.lock`) against
  the `.venv` in the server folder or the selected Python 3.12+. **Install dependencies** runs `uv sync` there (`uv` is
  looked up in `PATH`, `~/.local/bin`, WinGet links and so on, and downloaded from GitHub if missing) or falls back to
  `python -m venv .venv` + `pip`. Start refuses to spawn the server with a clear message when the packages are missing,
  and the wizard warns when CUDA 13 (`cublas64_13.dll` / `libcublas.so.13`) is not found.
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

## Relationship to Basalt-RTX40

[Basalt-RTX40](https://github.com/FahadAlAlawi/basalt-RTX40) is developed by Fahad AlAlawi and its contributors;
Pai Basalt Tray is an independent, unofficial companion and is not affiliated with or endorsed by that project.

- It does **not** bundle, mirror or re-host anything from Basalt-RTX40. The setup wizard and the updater download the
  official release assets straight from the upstream
  [GitHub Releases](https://github.com/FahadAlAlawi/basalt-RTX40/releases/latest) and verify the SHA-256 digest
  published by GitHub.
- The model catalogue comes from `docs/models/models.json` inside the installed release; model packs are downloaded
  from Hugging Face.
- Configuration, API key and log files stay in Basalt-RTX40's own formats and folders, and the config is validated
  with the server's own `basalt config check`.
- The app collects no telemetry and talks only to the GitHub API, the Hugging Face API and the local server.
- Server bugs, feature requests and documentation questions belong upstream:
  [FahadAlAlawi/basalt-RTX40](https://github.com/FahadAlAlawi/basalt-RTX40).

## License

[MIT](LICENSE)

Basalt-RTX40 itself is a separate project by its authors — see
[FahadAlAlawi/basalt-RTX40](https://github.com/FahadAlAlawi/basalt-RTX40) and
[Relationship to Basalt-RTX40](#relationship-to-basalt-rtx40).
