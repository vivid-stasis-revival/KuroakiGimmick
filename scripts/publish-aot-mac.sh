#!/bin/bash
set -euo pipefail
if [ "${1:-}" = --help ]; then
    echo '用法：bash scripts/publish-aot-mac.sh [arm64|x64|all]'
    echo '默认当前 CPU；NativeAOT 必须在 macOS 上构建。'
    exit 0
fi
# The Homebrew-built NativeAOT runtime links keg-only OpenSSL and Brotli.
# Prefer the Microsoft SDK for a distributable app, without changing PATH or
# overriding an explicit SDK selection (including CI).
if [ -z "${KUROAKI_DOTNET:-}" ] && [ -x /usr/local/share/dotnet/dotnet ] &&
   [[ "$(dotnet --list-sdks 2>/dev/null || true)" == *"/Cellar/dotnet/"* ]] &&
   [[ "$(/usr/local/share/dotnet/dotnet --version 2>/dev/null || true)" == 10.* ]]; then
    KUROAKI_DOTNET=/usr/local/share/dotnet/dotnet
    echo "使用 Microsoft .NET 10 SDK：${KUROAKI_DOTNET}（避免链接 Homebrew 动态库）"
fi
. "$(dirname "${BASH_SOURCE[0]}")/publish-aot-common.sh"
case "${1:-$(uname -m)}" in
    arm64|aarch64|osx-arm64) kg_aot_publish osx-arm64 ;;
    x64|x86_64|osx-x64) kg_aot_publish osx-x64 ;;
    all) kg_aot_publish osx-arm64; kg_aot_publish osx-x64 ;;
    *) echo '架构请选择 arm64 / x64 / all。' >&2; exit 2 ;;
esac
