#!/bin/sh
# Pai Basalt Tray — portable installer for Linux (x86_64).
# Installs into the user's home directory; no root required.
#
#   ./install.sh              install (binary, icon, menu entry, doctor check)
#   ./install.sh --autostart  also start the tray on login (XDG autostart)
#   ./install.sh --uninstall  remove what install.sh put in place
#
# Environment overrides: BIN_DIR (default ~/.local/bin), DATA_DIR (default ~/.local/share).

set -e

APP_NAME="Pai Basalt Tray"
APP_BIN="PaiBasaltTray"
DESKTOP_ID="pai-basalt-tray"
SRC_DIR="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"

BIN_DIR="${BIN_DIR:-$HOME/.local/bin}"
DATA_DIR="${DATA_DIR:-$HOME/.local/share}"
APP_DIR="$DATA_DIR/pai-basalt-tray"
ICON_DIR="$DATA_DIR/icons/hicolor/256x256/apps"
APPS_DIR="$DATA_DIR/applications"
AUTOSTART_DIR="${XDG_CONFIG_HOME:-$HOME/.config}/autostart"

AUTOSTART=0
UNINSTALL=0
for arg in "$@"; do
  case "$arg" in
    --autostart) AUTOSTART=1 ;;
    --uninstall) UNINSTALL=1 ;;
    -h|--help)
      sed -n '2,10p' "$0" | sed 's/^# \{0,1\}//'
      exit 0 ;;
    *) echo "Unknown option: $arg (try --help)" >&2; exit 2 ;;
  esac
done

if [ "$UNINSTALL" = "1" ]; then
  echo "Removing $APP_NAME..."
  rm -f "$BIN_DIR/$APP_BIN"
  rm -f "$APPS_DIR/$DESKTOP_ID.desktop"
  rm -f "$ICON_DIR/$DESKTOP_ID.png"
  rm -f "$AUTOSTART_DIR/$DESKTOP_ID.desktop"
  rm -rf "$APP_DIR"
  echo "Done. Your settings in ~/.config/pai-basalt-tray were kept."
  exit 0
fi

if [ "$(uname -s)" != "Linux" ]; then
  echo "This script is for Linux." >&2
  exit 1
fi
if [ ! -f "$SRC_DIR/$APP_BIN" ]; then
  echo "Cannot find $APP_BIN next to install.sh — run it from the extracted archive directory." >&2
  exit 1
fi

# Runtime libraries used by the tray UI (Avalonia / .NET). Without libicu the app refuses to start.
LDCONFIG="$(command -v ldconfig 2>/dev/null || true)"
if [ -z "$LDCONFIG" ] && [ -x /sbin/ldconfig ]; then LDCONFIG=/sbin/ldconfig; fi
if [ -n "$LDCONFIG" ]; then
  MISSING_LIBS=""
  for lib in libicuuc.so libX11.so.6 libICE.so.6 libSM.so.6 libfontconfig.so.1; do
    if ! "$LDCONFIG" -p 2>/dev/null | grep -q "$lib"; then
      MISSING_LIBS="$MISSING_LIBS $lib"
    fi
  done
  if [ -n "$MISSING_LIBS" ]; then
    echo "Warning: missing runtime libraries:$MISSING_LIBS"
    echo "  The tray will not start without them. Install them with:"
    echo "    Debian/Ubuntu: sudo apt install libicu-dev libx11-6 libice6 libsm6 libfontconfig1"
    echo "    Fedora:        sudo dnf install libicu libX11 libICE libSM fontconfig"
    echo "    Arch:          sudo pacman -S icu libx11 libice libsm fontconfig"
    echo
  fi
fi

echo "Installing $APP_NAME..."
mkdir -p "$BIN_DIR" "$APP_DIR" "$ICON_DIR" "$APPS_DIR"
cp -f "$SRC_DIR/$APP_BIN" "$APP_DIR/$APP_BIN"
chmod +x "$APP_DIR/$APP_BIN"
ln -sf "$APP_DIR/$APP_BIN" "$BIN_DIR/$APP_BIN"

if [ -f "$SRC_DIR/icon.png" ]; then
  cp -f "$SRC_DIR/icon.png" "$ICON_DIR/$DESKTOP_ID.png"
fi

# menu entry with the absolute path to the binary
sed "s|^Exec=.*|Exec=\"$APP_DIR/$APP_BIN\"|" "$SRC_DIR/$DESKTOP_ID.desktop" > "$APPS_DIR/$DESKTOP_ID.desktop"

if [ "$AUTOSTART" = "1" ]; then
  mkdir -p "$AUTOSTART_DIR"
  sed "s|^Exec=.*|Exec=\"$APP_DIR/$APP_BIN\" --minimized|" "$SRC_DIR/$DESKTOP_ID.desktop" > "$AUTOSTART_DIR/$DESKTOP_ID.desktop"
  echo "Autostart on login enabled ($AUTOSTART_DIR/$DESKTOP_ID.desktop)."
  echo "It can also be toggled inside the app: Settings → Start with Windows / tray menu."
fi

echo
echo "Installed to $APP_DIR (command: $BIN_DIR/$APP_BIN)."
case ":$PATH:" in
  *":$BIN_DIR:"*) ;;
  *) echo "Note: $BIN_DIR is not in PATH — launch the app from the desktop menu or by full path." ;;
esac
echo
echo "Run 'Pai Basalt Tray' from the applications menu or: $BIN_DIR/$APP_BIN"
echo
echo "Hints for a full setup:"
echo "  • Runtime libraries for the tray UI: sudo apt install libicu-dev libx11-6 libice6 libsm6 libfontconfig1"
echo "  • NVIDIA RTX 40-series GPU + driver (nvidia-smi must work)."
echo "  • python3 >= 3.12 (e.g. sudo apt install python3)."
echo "  • ffmpeg (optional, video input): sudo apt install ffmpeg."
echo "  • The in-app setup wizard can download the latest Basalt-RTX40 release from GitHub."
if ! command -v nvidia-smi >/dev/null 2>&1; then
  echo "  ! nvidia-smi was not found in PATH — the GPU check in the wizard will warn about it."
fi
if ! command -v python3 >/dev/null 2>&1; then
  echo "  ! python3 was not found in PATH — install Python 3.12+ before starting the server."
fi
