#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
swift test
swift build -c release
app=.build/Arcane.app
mkdir -p "$app/Contents/MacOS"
cp Info.plist "$app/Contents/"
cp "$(swift build -c release --show-bin-path)/ArcaneDesktop" "$app/Contents/MacOS/"
plutil -lint "$app/Contents/Info.plist"
codesign --force --sign - "$app"
codesign --verify "$app"
ditto -c -k --keepParent "$app" .build/Arcane-macOS.zip
