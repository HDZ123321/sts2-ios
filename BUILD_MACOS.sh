#!/usr/bin/env bash
# ============================================================================
# Slay the Spire 2 -> iOS 本地构建脚本
# 在 macOS 上运行。前置：Xcode 15+、.NET 9 SDK、python3
#
# 用法示例：
#   TEAM_ID=ABCDE12XYZ BUNDLE_ID=com.yourname.sts2 ./BUILD_MACOS.sh
#   UNSIGNED=1 BUNDLE_ID=com.placeholder.sts2 ./BUILD_MACOS.sh   # 产出未签名 IPA
# ============================================================================
set -euo pipefail

HERE="$(cd "$(dirname "$0")" && pwd)"
PROJ="${PROJ:-$HERE}"
OUT="${OUT:-$HERE}"
TEAM_ID="${TEAM_ID:-}"
BUNDLE_ID="${BUNDLE_ID:-com.placeholder.sts2}"
CONFIG="${CONFIG:-Release}"
METHOD="${METHOD:-development}"
UNSIGNED="${UNSIGNED:-0}"
EMBED_ISLAND="${EMBED_ISLAND:-1}"
GAME_VERSION="${GAME_VERSION:-v0.113.1}"

echo "== 0. 环境检查 =="
if [ "$UNSIGNED" != "1" ] && [ -z "$TEAM_ID" ]; then
    echo "请设置 TEAM_ID（Apple Developer Team ID，10 位，形如 ABCDE12XYZ），或设置 UNSIGNED=1 构建未签名 IPA" >&2
    exit 1
fi
command -v dotnet >/dev/null || { echo "缺少 dotnet" >&2; exit 1; }
command -v xcodebuild >/dev/null || { echo "缺少 Xcode (xcodebuild)" >&2; exit 1; }
command -v python3 >/dev/null || { echo "缺少 python3" >&2; exit 1; }
[ -f "$PROJ/sts2.csproj" ] || { echo "找不到 $PROJ/sts2.csproj" >&2; exit 1; }
[ -f "$OUT/sts2.pck" ] || { echo "找不到 $OUT/sts2.pck（请先放置或从 Release 下载 sts2.pck）" >&2; exit 1; }
[ -d "$OUT/sts2.xcframework" ] || { echo "找不到 $OUT/sts2.xcframework" >&2; exit 1; }
[ -d "$OUT/MoltenVK.xcframework" ] || { echo "找不到 $OUT/MoltenVK.xcframework" >&2; exit 1; }

echo "== 1. 编译 AOT 辅助工具 =="
cd "$PROJ"
dotnet build tools/BfiPatch/BfiPatch.csproj -c Release --nologo
dotnet build tools/TypeFlags/TypeFlags.csproj -c Release --nologo
dotnet build tools/BfiScan/BfiScan.csproj -c Release --nologo

echo "== 2. .NET NativeAOT 编译（ios-arm64）=="
PUBLISH_DIR="$PROJ/.godot/mono/temp/bin/$CONFIG-ios-arm64"
dotnet publish sts2.csproj \
    -c "$CONFIG" \
    -r ios-arm64 \
    -p:GodotTargetPlatform=ios \
    -p:PublishAot=true \
    -p:StripSymbols=true \
    -o "$PUBLISH_DIR"

OBJ_DLL="$PROJ/.godot/mono/temp/obj/$CONFIG/ios-arm64/sts2.dll"
if [ -f "$OBJ_DLL" ]; then
    dotnet tools/TypeFlags/bin/Release/net9.0/TypeFlags.dll "$OBJ_DLL" bfi_types.txt
    dotnet tools/BfiScan/bin/Release/net9.0/bfiscan.dll "$OBJ_DLL" "$PROJ/libs"
fi

DYLIB="$PUBLISH_DIR/sts2.dylib"
[ -f "$DYLIB" ] || { echo "未生成 $DYLIB —— 检查 dotnet publish 日志" >&2; exit 1; }

echo "== 3. 打包成 xcframework =="
AOT_XCF="$OUT/sts2_aot.xcframework"
rm -rf "$AOT_XCF"
xcodebuild -create-xcframework -library "$DYLIB" -output "$AOT_XCF"

echo "== 4. 补丁 Xcode 工程（AOT Embed + Swift 灵动岛源码）=="
PBX="$OUT/sts2.xcodeproj/project.pbxproj"
python3 "$HERE/tools/patch_pbxproj.py" "$PBX"
python3 "$HERE/tools/patch_app_sources.py" "$PBX"

echo "== 5. Archive =="
rm -rf "$OUT/build"
mkdir -p "$OUT/build"
ARCHIVE="$OUT/build/sts2.xcarchive"
if [ "$UNSIGNED" = "1" ]; then
    xcodebuild archive \
        -project "$OUT/sts2.xcodeproj" \
        -scheme sts2 \
        -configuration "$CONFIG" \
        -sdk iphoneos \
        -arch arm64 \
        -archivePath "$ARCHIVE" \
        CODE_SIGN_IDENTITY="" \
        CODE_SIGNING_REQUIRED=NO \
        CODE_SIGNING_ALLOWED=NO \
        DEVELOPMENT_TEAM="" \
        PRODUCT_BUNDLE_IDENTIFIER="$BUNDLE_ID"
else
    xcodebuild archive \
        -project "$OUT/sts2.xcodeproj" \
        -scheme sts2 \
        -configuration "$CONFIG" \
        -sdk iphoneos \
        -arch arm64 \
        -archivePath "$ARCHIVE" \
        DEVELOPMENT_TEAM="$TEAM_ID" \
        PRODUCT_BUNDLE_IDENTIFIER="$BUNDLE_ID" \
        CODE_SIGN_STYLE=Automatic \
        -allowProvisioningUpdates
fi

APP="$ARCHIVE/Products/Applications/sts2.app"
[ -d "$APP" ] || { echo "Archive 产物缺失：$APP" >&2; exit 1; }

echo "== 6. 后处理 .app（FMOD、release_info、内容包、灵动岛扩展）=="
python3 "$HERE/tools/disable_dylib_path.py" "$APP/sts2" "$APP/sts2.new" \
    fmod.ios.template_release \
    "@rpath/fmod-disabled.framework/fmod-disabled"
mv "$APP/sts2.new" "$APP/sts2"
chmod +x "$APP/sts2"

FMOD="$APP/Frameworks/fmod.ios.template_release.framework/fmod.ios.template_release"
if [ -f "$FMOD" ]; then
    python3 "$HERE/tools/weaken_fmod_bind.py" "$FMOD"
    python3 "$HERE/tools/weaken_fmod_bind.py" --check "$FMOD"
fi

COMMIT_SHA="$(git -C "$HERE" rev-parse HEAD 2>/dev/null || echo local)"
BRANCH_NAME="$(git -C "$HERE" rev-parse --abbrev-ref HEAD 2>/dev/null || echo local)"
DATE_UTC="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
python3 - "$APP/release_info.json" "$GAME_VERSION" "$DATE_UTC" "$COMMIT_SHA" "$BRANCH_NAME" <<'PY'
import json, sys
path, version, date, commit, branch = sys.argv[1:6]
with open(path, "w", encoding="utf-8") as fh:
    json.dump({
        "commit": commit,
        "version": version,
        "date": date,
        "branch": branch,
        "main_assembly_hash": 0,
    }, fh, indent=2)
    fh.write("\n")
PY

for pck in Watcher.pck RegentArt.pck RegentFemArt.pck; do
    if [ -f "$HERE/res/$pck" ]; then
        cp "$HERE/res/$pck" "$APP/$pck"
    fi
done

if [ -d "$PUBLISH_DIR/sts2.dylib.dSYM" ]; then
    mkdir -p "$ARCHIVE/dSYMs"
    cp -R "$PUBLISH_DIR/sts2.dylib.dSYM" "$ARCHIVE/dSYMs/"
fi

cat > "$APP/override.cfg" <<'CFG'
config_version=5

[application]
run/flush_stdout_on_print=false

[debug]
file_logging/enable_file_logging=false
settings/gdscript/always_track_call_stacks=false

[rendering]
rendering_device/driver.ios="metal"
CFG

if [ "$EMBED_ISLAND" = "1" ]; then
    python3 "$HERE/tools/build_island_extension.py" --app "$APP" --bundle-id "${BUNDLE_ID}.island"
fi

echo "== 7. 导出 IPA =="
if [ "$UNSIGNED" = "1" ]; then
    mkdir -p "$OUT/build/Payload"
    cp -R "$APP" "$OUT/build/Payload/"
    ( cd "$OUT/build" && rm -f sts2-unsigned.ipa && zip -qry sts2-unsigned.ipa Payload )
    echo
    echo "完成（未签名）：$OUT/build/sts2-unsigned.ipa"
    echo "可使用 ./SIGN_IOS.sh '<identity>' '$OUT/build/sts2-unsigned.ipa' 重签。"
else
    # 生成到 build/ 下，不污染仓库里的 sts2/export_options.plist，也不带空的 provisioningProfiles
    EXPORT_PLIST="$OUT/build/export_options.plist"
    cat > "$EXPORT_PLIST" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>method</key>
    <string>${METHOD}</string>
    <key>signingStyle</key>
    <string>automatic</string>
    <key>teamID</key>
    <string>${TEAM_ID}</string>
    <key>compileBitcode</key>
    <false/>
</dict>
</plist>
PLIST
    xcodebuild -exportArchive \
        -archivePath "$ARCHIVE" \
        -exportPath "$OUT/build/ipa" \
        -exportOptionsPlist "$EXPORT_PLIST" \
        -allowProvisioningUpdates
    echo
    echo "完成：$OUT/build/ipa/sts2.ipa"
    ls -la "$OUT/build/ipa/" || true
fi
