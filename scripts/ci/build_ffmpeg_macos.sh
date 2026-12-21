#!/usr/bin/env bash
# Build the checked FFmpeg source with static x264; never ship a Homebrew dylib.
set -euo pipefail
archive="$1"
output="$2"
stage="$(dirname "$archive")"
x264="$(brew --prefix x264)"
mkdir "$stage/lib"
cp "$x264/lib/libx264.a" "$stage/lib/"
sed "s|^Libs:.*|Libs: -L$stage/lib -lx264|" "$x264/lib/pkgconfig/x264.pc" > "$stage/lib/x264.pc"
export PKG_CONFIG_PATH="$stage/lib"
tar -xf "$archive" -C "$stage"
cd "$stage/ffmpeg-9.1"
./configure --disable-autodetect --disable-network --disable-debug --disable-doc \
  --disable-ffplay --disable-ffprobe --disable-shared --enable-static --enable-gpl \
  --enable-libx264 --pkg-config-flags=--static --disable-demuxer=asf,asf_o
make -j"$(sysctl -n hw.ncpu)" ffmpeg
cp ffmpeg "$output"
