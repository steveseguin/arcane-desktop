#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
swift test
swift build -c release
app=.build/Arcane.app
mkdir -p "$app/Contents/MacOS"
mkdir -p "$app/Contents/Resources"
cp ../agents/{desktop,work,worker}.cjs "$app/Contents/Resources/"
cp Info.plist "$app/Contents/"
cp "$(swift build -c release --show-bin-path)/ArcaneDesktop" "$app/Contents/MacOS/"
plutil -lint "$app/Contents/Info.plist"
codesign --force --sign - "$app"
codesign --verify "$app"
printf '%s\n' '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18"}}' \
  '{"jsonrpc":"2.0","method":"notifications/initialized"}' '{"jsonrpc":"2.0","id":2,"method":"tools/list"}' \
  | "$app/Contents/MacOS/ArcaneDesktop" --arcane-mcp > .build/mcp-check.jsonl
grep -q 'arcane_generate' .build/mcp-check.jsonl
grep -q 'arcane_send_message' .build/mcp-check.jsonl
test "$(wc -l < .build/mcp-check.jsonl)" -eq 2
ditto -c -k --keepParent "$app" .build/Arcane-macOS.zip
