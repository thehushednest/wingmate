#!/bin/sh
# Installs Wingmate.app, the wingmate command, and registers it with the AI it finds.
set -eu
cd "$(dirname "$0")"
command -v swift >/dev/null || { echo "Swift is missing. Run: xcode-select --install"; exit 1; }
apps="$HOME/Applications"
mkdir -p "$apps" "$HOME/.local/bin"
scripts/bundle.sh "$apps"
# The command and AI apps start Wingmate through this launcher, so macOS uses Wingmate's own permissions.
swift build -c release --product wingmate-launch
bin="$HOME/.local/bin/wingmate"
rm -f "$bin"
install -m 755 .build/release/wingmate-launch "$bin"
if command -v claude >/dev/null; then
  claude mcp remove --scope user wingmate >/dev/null 2>&1 || true
  claude mcp add --scope user wingmate -- "$bin" mcp
fi
open -n "$apps/Wingmate.app"
echo "Installed. Allow Wingmate in System Settings > Privacy & Security, then quit and reopen it."
