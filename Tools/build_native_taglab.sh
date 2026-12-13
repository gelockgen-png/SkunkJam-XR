#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT
SDK="$(xcrun --sdk iphoneos --show-sdk-path)"
APP="$WORK/Payload/TagLab.app"
mkdir -p "$APP" "$ROOT/Builds/TagLab"
xcrun --sdk iphoneos clang -target arm64-apple-ios15.0 -isysroot "$SDK" -fobjc-arc -fmodules -O2 \
 "$ROOT/NativeTagLab/main.m" -framework UIKit -framework ARKit -framework AVFoundation -framework CoreMedia -framework CoreVideo -framework CoreImage -framework CoreGraphics -framework QuartzCore -framework Foundation -o "$APP/TagLab"
cp "$ROOT/NativeTagLab/Info.plist" "$APP/Info.plist"
plutil -lint "$APP/Info.plist"
xcrun lipo -info "$APP/TagLab"
test -x "$APP/TagLab"
(cd "$WORK" && /usr/bin/zip -qry "$ROOT/Builds/TagLab/SkunkJam-CameraLab-unsigned.ipa" Payload)
unzip -t "$ROOT/Builds/TagLab/SkunkJam-CameraLab-unsigned.ipa"
