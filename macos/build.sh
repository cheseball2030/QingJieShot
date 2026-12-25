#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
version=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' Info.plist)
out="$PWD/build"
mkdir -p "$out"
work=$(mktemp -d "$out/work.XXXXXX")
app="$work/轻截.app"
exe="$app/Contents/MacOS/轻截"
resources="$app/Contents/Resources"
icons="$work/AppIcon.iconset"
mkdir -p "$app/Contents/MacOS" "$resources" "$icons"
plutil -lint Info.plist
cp Info.plist "$app/Contents/"
cp Menu.png "$resources/"
for size in 16 32 128 256 512; do
  sips -z "$size" "$size" AppIcon.png --out "$icons/icon_${size}x${size}.png" >/dev/null
  sips -z "$((size*2))" "$((size*2))" AppIcon.png --out "$icons/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$icons" -o "$resources/AppIcon.icns"

sdk=$(xcrun --sdk macosx --show-sdk-path)
for cpu in arm64 x86_64; do
  xcrun swiftc -swift-version 5 -parse-as-library -Osize -whole-module-optimization \
    -module-name QingJieShot -sdk "$sdk" -target "$cpu-apple-macosx13.0" \
    -framework AppKit -framework Carbon -framework ScreenCaptureKit -framework ServiceManagement \
    -framework SwiftUI -framework Vision -Xlinker -weak_framework -Xlinker Translation \
    Sources/*.swift -o "$work/$cpu"
done
lipo -create "$work/arm64" "$work/x86_64" -output "$exe"
lipo -info "$exe"
# Translation is only present on newer systems. A strong load would prevent launch on 13/14.
for cpu in arm64 x86_64; do
  # Xcode 27's lipo treats a second architecture as another input file.
  lipo "$exe" -verify_arch "$cpu"
  otool -arch "$cpu" -l "$exe" | awk '
    /cmd LC_LOAD/ { cmd=$2 }
    /name .*\/Translation.framework\// { found=1; print cmd, $2; if (cmd != "LC_LOAD_WEAK_DYLIB") exit 1 }
    END { if (!found) exit 1 }'
done
codesign --force --sign - --timestamp=none "$app"
codesign --verify --strict --verbose=2 "$app"
"$exe" --self-test
zipname="QingJieShot-$version-macOS-universal.zip"
ditto -c -k --keepParent --norsrc "$app" "$work/$zipname"
mv "$work/$zipname" "$out/$zipname"
shasum -a 256 "$out/$zipname"
