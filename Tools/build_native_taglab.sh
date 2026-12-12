#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT
git clone --depth 1 --branch v3.4.5 https://github.com/AprilRobotics/apriltag.git "$WORK/apriltag"
SRC="$WORK/apriltag"
test "$(git -C "$SRC" rev-parse HEAD)" = 94be783968e5091bcc9972c72c84fd63efce2935
SOURCES=("$SRC/apriltag.c" "$SRC/apriltag_pose.c" "$SRC/apriltag_quad_thresh.c" "$SRC/tag36h11.c" "$SRC"/common/*.c "$ROOT/Tools/sj_apriltag.c")
xcrun --sdk macosx clang -std=gnu11 -O2 -I"$SRC" -I"$SRC/common" \
  "${SOURCES[@]}" "$ROOT/NativeTagLab/smoke.c" -o "$WORK/smoke" -lpthread -lm
"$WORK/smoke"
SDK="$(xcrun --sdk iphoneos --show-sdk-path)"
mkdir -p "$WORK/obj" "$WORK/Payload/TagLab.app" "$ROOT/Builds/TagLab"
APP="$WORK/Payload/TagLab.app"
OBJS=()
for file in "${SOURCES[@]}"; do
  obj="$WORK/obj/$(basename "$file").o"
  xcrun --sdk iphoneos clang -target arm64-apple-ios15.0 -isysroot "$SDK" \
    -std=gnu11 -O2 -I"$SRC" -I"$SRC/common" -c "$file" -o "$obj"
  OBJS+=("$obj")
done
xcrun --sdk iphoneos clang -target arm64-apple-ios15.0 -isysroot "$SDK" -fobjc-arc -fmodules -O2 \
  "$ROOT/NativeTagLab/main.m" "${OBJS[@]}" \
  -framework UIKit -framework AVFoundation -framework CoreMedia -framework CoreVideo \
  -framework CoreGraphics -framework QuartzCore -framework Foundation -o "$APP/TagLab"
cp "$ROOT/NativeTagLab/Info.plist" "$APP/Info.plist"
cp "$SRC/LICENSE.md" "$APP/AprilTag-LICENSE.txt"
plutil -lint "$APP/Info.plist"
xcrun lipo -info "$APP/TagLab"
test -x "$APP/TagLab"
xcrun nm "$APP/TagLab" > "$WORK/symbols"
grep -q ' T _sj_apriltag_detect' "$WORK/symbols"
(cd "$WORK" && /usr/bin/zip -qry "$ROOT/Builds/TagLab/SkunkJam-TagLab-unsigned.ipa" Payload)
unzip -t "$ROOT/Builds/TagLab/SkunkJam-TagLab-unsigned.ipa"
