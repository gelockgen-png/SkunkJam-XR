#!/usr/bin/env bash
set -euo pipefail
trap 'echo "::error::Fast build failed at line $LINENO: $BASH_COMMAND"' ERR
ROOT="$GITHUB_WORKSPACE"
WORK="$RUNNER_TEMP/arena-fast"
mkdir -p "$WORK/base" "$WORK/export" "$WORK/obj"
# Reuse the user's own known-good V009 IPA and its identical V007 Xcode export.
gh run download 48991694049 --repo "$GITHUB_REPOSITORY" --name SkunkJam-XR-V009-iPhone --dir "$WORK/base"
gh release download ios-v007-20261208-184720 --repo "$GITHUB_REPOSITORY" --pattern SkunkJam-iOS.zip --dir "$WORK/export"
BASE="$WORK/base/SkunkJam-unsigned.ipa"
test -s "$BASE"
/usr/bin/ditto -x -k "$BASE" "$WORK/base"
APP="$WORK/base/Payload/SkunkJamXR.app"
test -d "$APP/Frameworks/UnityFramework.framework"
EXE=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleExecutable' "$APP/Info.plist")
test -x "$APP/$EXE"
# Extract only the original exported app entry source and header files; do not build Unity.
python3 "$ROOT/Tools/extract_v010_entry.py" "$WORK/export/SkunkJam-iOS.zip" "$WORK/export/src"
SRC="$WORK/export/src"
python3 "$ROOT/Tools/patch_v010_launch.py" "$SRC/MainApp/main.mm"
SDK="$(xcrun --sdk iphoneos --show-sdk-path)"
cd "$ROOT"
echo "::group::Build AprilTag arm64 library"
bash Tools/build_apriltag_ios.sh
echo "::endgroup::"
echo "::group::Compile native iOS sources"
COMMON=(-target arm64-apple-ios16.0 -isysroot "$SDK" -fmodules -Os)
for name in SkunkJamTagLab SkunkJamInputLab; do
  xcrun --sdk iphoneos clang "${COMMON[@]}" -fobjc-arc -c "Assets/Plugins/iOS/$name.m" -o "$WORK/obj/$name.o"
done
xcrun --sdk iphoneos clang++ "${COMMON[@]}" -std=c++17 -fobjc-arc -I Tools -c Assets/Plugins/iOS/SkunkJamArena.mm -o "$WORK/obj/SkunkJamArena.o"
echo "::endgroup::"
echo "::group::Compile Unity app entry and relink"
# Use the same exported entry point, bundle identity, and already compiled Unity engine.
xcrun --sdk iphoneos clang++ "${COMMON[@]}" -std=c++17 -fobjc-arc \
  -I "$ROOT/Tools" -I "$SRC" -I "$SRC/Classes" -I "$SRC/MainApp" -I "$SRC/Libraries" \
  -F "$APP/Frameworks" -c "$SRC/MainApp/main.mm" -o "$WORK/obj/main.o"
xcrun --sdk iphoneos clang++ "${COMMON[@]}" "$WORK"/obj/*.o \
  Assets/Plugins/iOS/libSkunkJamAprilTag.a \
  -framework UIKit -framework Foundation -framework ARKit -framework CoreVideo \
  -framework CoreMedia -framework CoreGraphics -framework QuartzCore -framework CoreBluetooth \
  -framework SceneKit -lz -Wl,-rpath,@executable_path/Frameworks \
  -o "$WORK/new-executable"
echo "::endgroup::"
echo "::group::Validate and package IPA"
xcrun lipo "$WORK/new-executable" -verify_arch arm64
xcrun lipo "$WORK/new-executable" -archs
xcrun otool -L "$WORK/new-executable"
xcrun nm "$WORK/new-executable" > "$WORK/symbols"
grep -q '_sj_apriltag_detect' "$WORK/symbols"
grep -q 'OBJC_CLASS_.*SJArenaPanel' "$WORK/symbols"
grep -q 'OBJC_CLASS_.*SJInputPanel' "$WORK/symbols"
grep -q 'OBJC_CLASS_.*TagController' "$WORK/symbols"
# Preserve the compiled engine, existing assets, and all bundle resources.
cp "$WORK/new-executable" "$APP/$EXE"
chmod 755 "$APP/$EXE"
cp Assets/Plugins/iOS/RookLOD.b64 "$APP/RookLOD.b64"
cp Assets/Plugins/iOS/AprilTag-LICENSE.txt "$APP/AprilTag-LICENSE.txt"
/usr/libexec/PlistBuddy -c "Set :CFBundleShortVersionString 0.1.0" "$APP/Info.plist"
/usr/libexec/PlistBuddy -c "Set :CFBundleVersion 10" "$APP/Info.plist"
codesign --remove-signature "$APP/$EXE" 2>/dev/null || true
rm -rf "$APP/_CodeSignature"
# Update only changed ZIP entries, keeping unchanged Unity engine bytes and metadata.
python3 "$ROOT/Tools/package_v010_ipa.py" "$BASE" "$APP" "$EXE" "$ROOT/SkunkJam-unsigned.ipa"

echo "::endgroup::"
