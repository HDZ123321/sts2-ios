#!/usr/bin/env bash
# 用自己的证书 identity 给 sts2-unsigned.ipa 正确重签（在 macOS 上运行）。
# 用法：./SIGN_IOS.sh <identity> [ipa] [out_ipa]
#   identity 例：'iPhone Distribution: Your Name (ABCDE12XYZ)'
# 用 `security find-identity -v -p codesigning` 查可用 identity。
set -euo pipefail

IDENTITY="${1:?需要签名 identity}"
IPA="${2:-sts2-unsigned.ipa}"
OUT="${3:-sts2-signed.ipa}"

[ -f "$IPA" ] || { echo "找不到 IPA：$IPA" >&2; exit 1; }
command -v codesign >/dev/null || { echo "缺少 codesign（请在 macOS 上运行）" >&2; exit 1; }
command -v unzip >/dev/null || { echo "缺少 unzip" >&2; exit 1; }
command -v zip >/dev/null || { echo "缺少 zip" >&2; exit 1; }

WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

echo "==> 解包 $IPA"
unzip -q "$IPA" -d "$WORK"
APP="$WORK/Payload/sts2.app"
[ -d "$APP" ] || { echo "IPA 中缺少 Payload/sts2.app" >&2; exit 1; }

ENT="$APP/sts2.entitlements"
[ -f "$ENT" ] || ENT=""

# 动态库和 framework 绝对不能附加 App entitlements，否则 amfid/codesign 会拒绝加载。
sign_code() {
  local target="$1"
  echo "    sign code: $(basename "$target")"
  codesign -f -s "$IDENTITY" --timestamp=none "$target"
}

# App 与 App Extension 主包按各自的 entitlements 签名。
sign_bundle() {
  local target="$1"
  local ent="$2"
  echo "    sign bundle: $(basename "$target")"
  if [ -n "$ent" ]; then
    codesign -f -s "$IDENTITY" --entitlements "$ent" --timestamp=none "$target"
  else
    codesign -f -s "$IDENTITY" --timestamp=none "$target"
  fi
}

# 由内向外签 framework 目录（内部 dylib -> framework 主二进制 -> .framework 包本身）。
sign_framework() {
  local fw="$1"
  local fw_name
  fw_name="$(basename "$fw" .framework)"
  find "$fw" -type f -name '*.dylib' -print0 | while IFS= read -r -d '' dylib; do
    sign_code "$dylib"
  done
  if [ -f "$fw/$fw_name" ]; then
    sign_code "$fw/$fw_name"
  fi
  sign_code "$fw"
}

echo "==> 先签内嵌动态库与 Framework（关键：必须先于外壳且不带 App entitlements）"
if [ -d "$APP/Frameworks" ]; then
  for f in "$APP"/Frameworks/*; do
    [ -e "$f" ] || continue
    if [ -d "$f" ] && [[ "$f" == *.framework ]]; then
      sign_framework "$f"
    else
      sign_code "$f"
    fi
  done
fi
if [ -d "$APP/dylibs" ]; then
  find "$APP/dylibs" -type f -name '*.dylib' -print0 | while IFS= read -r -d '' f; do
    sign_code "$f"
  done
fi

# 灵动岛扩展：PlugIns 里的 appex 必须先于主 app 签，且仅使用扩展自身的 entitlements。
# 漏签的嵌套扩展会被安装器丢弃或不注册，表现为灵动岛无效果。
if [ -d "$APP/PlugIns" ]; then
  echo "==> 签嵌套扩展（灵动岛 appex）"
  for appex in "$APP"/PlugIns/*.appex; do
    [ -d "$appex" ] || continue
    appex_name="$(basename "$appex" .appex)"
    APPEX_ENT="$appex/${appex_name}.entitlements"
    [ -f "$APPEX_ENT" ] || APPEX_ENT=""

    if [ -d "$appex/Frameworks" ]; then
      for f in "$appex"/Frameworks/*; do
        [ -e "$f" ] || continue
        if [ -d "$f" ] && [[ "$f" == *.framework ]]; then
          sign_framework "$f"
        else
          sign_code "$f"
        fi
      done
    fi

    if [ -f "$appex/$appex_name" ]; then
      sign_bundle "$appex/$appex_name" "$APPEX_ENT"
    fi
    sign_bundle "$appex" "$APPEX_ENT"
  done
fi

echo "==> 再签 app 外壳"
sign_bundle "$APP" "$ENT"

echo "==> 校验"
codesign --verify --deep --strict --verbose=2 "$APP"
if [ -f "$APP/Frameworks/sts2.dylib" ]; then
  echo "--- 内嵌 sts2.dylib 签名信息 ---"
  codesign -dvvv "$APP/Frameworks/sts2.dylib" 2>&1 | grep -E 'Identifier|Authority|TeamIdentifier|CDHash' || true
fi
if [ -d "$APP/PlugIns" ]; then
  echo "--- 扩展签名信息 ---"
  for appex in "$APP"/PlugIns/*.appex; do
    [ -d "$appex" ] || continue
    codesign -dvvv "$appex" 2>&1 | grep -E 'Identifier|Authority|TeamIdentifier|CDHash' || true
  done
fi

case "$OUT" in
  /*) OUT_ABS="$OUT" ;;
  *)  OUT_ABS="$PWD/$OUT" ;;
esac
rm -f "$OUT_ABS"
( cd "$WORK" && zip -qry "$OUT_ABS" Payload )
OUT_BYTES="$(wc -c < "$OUT_ABS" | tr -d '[:space:]')"
echo "==> 完成：$OUT (${OUT_BYTES} 字节)"
echo "用 Sideloadly / AltStore / Xcode Devices 安装这个文件。"
