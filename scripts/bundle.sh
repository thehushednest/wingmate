#!/bin/sh
# Builds Wingmate.app. Usage: scripts/bundle.sh <output folder>
set -eu
cd "$(dirname "$0")/.."
out="${1:?output folder}/Wingmate.app"
swift build -c release --product wingmate
version=$(sed -n 's/^let version = "\(.*\)"$/\1/p' Sources/wingmate/main.swift)
[ -n "$version" ]
rm -rf "$out"
mkdir -p "$out/Contents/MacOS"
cp .build/release/wingmate "$out/Contents/MacOS/wingmate"
mkdir -p "$out/Contents/Resources"
cp skills/wingmate/SKILL.md assets/wing.png assets/Wingmate.icns "$out/Contents/Resources/"
cat > "$out/Contents/Info.plist" <<P
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleIdentifier</key><string>dev.wingmate.app</string>
<key>CFBundleName</key><string>Wingmate</string>
<key>CFBundleExecutable</key><string>wingmate</string>
<key>CFBundleIconFile</key><string>Wingmate</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleShortVersionString</key><string>$version</string>
<key>LSMinimumSystemVersion</key><string>14.0</string>
<key>LSUIElement</key><true/>
<key>NSAppTransportSecurity</key><dict><key>NSAllowsLocalNetworking</key><true/></dict>
<key>NSMicrophoneUsageDescription</key><string>Wingmate listens after you press its shortcut.</string>
<key>NSSpeechRecognitionUsageDescription</key><string>Wingmate turns your speech into a request for your AI.</string>
</dict></plist>
P
mkdir -p "$out/Contents/Resources/voice"
cp voice/install.sh voice/speak.py voice/requirements.txt voice/LICENSES.md "$out/Contents/Resources/voice/"
# macOS ties permissions to the signature. With a "Wingmate Local Signing" certificate in your keychain they
# survive a reinstall; without one the app gets an ad-hoc signature and has to be allowed again.
sign="${WINGMATE_SIGN:-$(security find-identity -p codesigning 2>/dev/null | awk '/"Wingmate Local Signing"/ {print $2; exit}')}"
codesign --force --sign "${sign:--}" "$out"
echo "$out"
