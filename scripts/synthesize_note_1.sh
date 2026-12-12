#!/bin/sh
# Usage: sh scripts/synthesize_note_1.sh [output.ogg]
# Dependencies: ffmpeg (lavfi), oggenc (vorbis-tools).
set -eu

out=${1:-"Note 1.ogg"}
if [ -e "$out" ] || [ -L "$out" ]; then
    printf 'Refusing to overwrite: %s\n' "$out" >&2
    exit 1
fi

tmp=$(mktemp -d "${TMPDIR:-/tmp}/kg-note-1.XXXXXX")
trap 'rm -f "$tmp/Note.wav"; rmdir "$tmp"' EXIT

# Three decaying tones: pitched attack, bright click, low body.
attack='0.52*sin(2*PI*(1180*t+3*(1-exp(-550*t))))*exp(-85*t)'
click='0.24*sin(2*PI*2610*t)*exp(-150*t)'
body='0.19*sin(2*PI*510*t)*exp(-52*t)'
ffmpeg -hide_banner -loglevel error -n -f lavfi \
    -i "aevalsrc=($attack+$click+$body)*min(1\,t*9000):s=48000:d=0.11" \
    -ac 1 -c:a pcm_s16le "$tmp/Note.wav"

# Keep the original Ogg stream serial instead of picking a random one.
oggenc -Q -q 6 -s 28115618 -o "$out" "$tmp/Note.wav"
