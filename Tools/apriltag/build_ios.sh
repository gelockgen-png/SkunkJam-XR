#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT
git clone --quiet --depth 1 --branch v3.4.5 https://github.com/AprilRobotics/apriltag.git "$TMP/apriltag"
test "$(git -C "$TMP/apriltag" rev-parse HEAD)" = 94be783968e5091bcc9972c72c84fd63efce2935
SDK="$(xcrun --sdk iphoneos --show-sdk-path)"
cmake -S "$TMP/apriltag" -B "$TMP/build" -DCMAKE_SYSTEM_NAME=iOS \
  -DCMAKE_OSX_SYSROOT="$SDK" -DCMAKE_OSX_ARCHITECTURES=arm64 \
  -DCMAKE_OSX_DEPLOYMENT_TARGET=15.0 -DCMAKE_BUILD_TYPE=Release \
  -DBUILD_SHARED_LIBS=OFF -DBUILD_EXAMPLES=OFF -DBUILD_PYTHON_WRAPPER=OFF \
  -DCMAKE_COMPILE_WARNING_AS_ERROR=OFF
cmake --build "$TMP/build" --config Release --target apriltag --parallel 4
LIB="$(find "$TMP/build" -name libapriltag.a -print -quit)"
test -n "$LIB"
xcrun --sdk iphoneos clang -arch arm64 -isysroot "$SDK" -miphoneos-version-min=15.0 \
  -O3 -I"$TMP/apriltag" -c "$ROOT/Tools/apriltag/sj_apriltag.c" -o "$TMP/wrapper.o"
mkdir -p "$ROOT/Assets/Plugins/iOS"
xcrun libtool -static -o "$ROOT/Assets/Plugins/iOS/libSkunkJamAprilTag.a" "$TMP/wrapper.o" "$LIB"
cp "$TMP/apriltag/LICENSE.md" "$ROOT/Assets/Plugins/iOS/AprilTag-LICENSE.txt" 2>/dev/null || \
  cp "$TMP/apriltag/LICENSE" "$ROOT/Assets/Plugins/iOS/AprilTag-LICENSE.txt"
xcrun nm "$ROOT/Assets/Plugins/iOS/libSkunkJamAprilTag.a" | grep ' T _SJTagDetect'
