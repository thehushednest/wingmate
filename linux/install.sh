#!/bin/sh
# Installs the wingmate command, a menu entry, the AI guide and registers it with the AI it finds, all in your home folder.
set -eu
cd "$(dirname "$0")"
python3 - <<'P' || {
import sys
sys.exit(sys.version_info < (3, 10))
P
  echo "Python 3.10 or newer is needed."; exit 1; }
missing=""
python3 -c 'import gi; gi.require_version("Gtk","3.0"); gi.require_version("Atspi","2.0"); from gi.repository import Gtk, Atspi; import cairo' 2>/dev/null || missing="$missing gtk"
python3 -c 'import Xlib' 2>/dev/null || missing="$missing xlib"
command -v tesseract >/dev/null || missing="$missing tesseract"
if [ -n "$missing" ]; then
  echo "Missing:$missing. Install them first, then run this again:"
  if command -v apt-get >/dev/null; then echo "  sudo apt install python3-gi python3-gi-cairo gir1.2-gtk-3.0 gir1.2-atspi-2.0 python3-xlib tesseract-ocr tesseract-ocr-ind speech-dispatcher"
  elif command -v dnf >/dev/null; then echo "  sudo dnf install python3-gobject python3-cairo gtk3 at-spi2-core python3-xlib tesseract tesseract-langpack-ind speech-dispatcher"
  elif command -v pacman >/dev/null; then echo "  sudo pacman -S python-gobject python-cairo gtk3 at-spi2-core python-xlib tesseract tesseract-data-eng tesseract-data-ind speech-dispatcher"
  else echo "  PyGObject with GTK 3 and AT-SPI, pycairo, python-xlib, tesseract and speech-dispatcher"; fi
  exit 1
fi
lib="$HOME/.local/share/wingmate/lib"; bin="$HOME/.local/bin/wingmate"; menu="$HOME/.local/share/applications"
mkdir -p "$lib/wingmate" "$HOME/.local/bin" "$menu"
cp wingmate/*.py wingmate/tools.json "$lib/wingmate/"
for i in wing.png icon-256.png; do [ -f "../assets/$i" ] && cp "../assets/$i" "$lib/wingmate/"; done
[ -f ../skills/wingmate/SKILL.md ] && cp ../skills/wingmate/SKILL.md "$lib/wingmate/"
printf '#!/bin/sh\nPYTHONPATH="%s" exec %s -m wingmate "$@"\n' "$lib" "$(command -v python3)" > "$bin"
chmod 755 "$bin"
printf '[Desktop Entry]\nType=Application\nName=Wingmate\nComment=Let your AI see and operate this computer\nExec="%s"\nIcon=%s\nCategories=Utility;\n' "$bin" "$lib/wingmate/icon-256.png" > "$menu/wingmate.desktop"
if command -v claude >/dev/null; then
  claude mcp remove --scope user wingmate >/dev/null 2>&1 || true
  claude mcp add --scope user wingmate -- "$bin" mcp
fi
echo "Installed. Check it with: $bin doctor"
echo "Open it with: $bin"
