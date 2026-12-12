#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT
git clone --depth 1 --branch v3.4.5 https://github.com/AprilRobotics/apriltag.git "$WORK/src"
test "$(git -C "$WORK/src" rev-parse HEAD)" = 94be783968e5091bcc9972c72c84fd63efce2935
SDK="$(xcrun --sdk iphoneos --show-sdk-path)"
cmake -S "$WORK/src" -B "$WORK/build" \
  -DCMAKE_SYSTEM_NAME=iOS -DCMAKE_OSX_SYSROOT="$SDK" \
  -DCMAKE_OSX_ARCHITECTURES=arm64 -DCMAKE_OSX_DEPLOYMENT_TARGET=15.0 \
  -DCMAKE_BUILD_TYPE=Release -DBUILD_SHARED_LIBS=OFF \
  -DBUILD_EXAMPLES=OFF -DBUILD_TESTING=OFF -DBUILD_PYTHON_WRAPPER=OFF \
  -DCMAKE_COMPILE_WARNING_AS_ERROR=OFF
cmake --build "$WORK/build" --config Release --target apriltag --parallel 4
xcrun --sdk iphoneos clang -arch arm64 -isysroot "$SDK" -miphoneos-version-min=15.0 \
  -O2 -I "$WORK/src" -c "$ROOT/Tools/sj_apriltag.c" -o "$WORK/wrapper.o"
OUT="$ROOT/Assets/Plugins/iOS/libSkunkJamAprilTag.a"
xcrun libtool -static -o "$OUT" "$WORK/wrapper.o" "$WORK/build/libapriltag.a"
xcrun nm -g "$OUT" > "$WORK/symbols"
grep -q ' T _sj_apriltag_detect' "$WORK/symbols"
cp "$WORK/src/LICENSE.md" "$ROOT/Assets/Plugins/iOS/AprilTag-LICENSE.txt"
echo "Built pinned AprilTag iOS arm64 plugin"
