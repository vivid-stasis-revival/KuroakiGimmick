#!/usr/bin/env bash
# Read-only game export. No reference ZIPs or full texture dump needed.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd -P)
tools="$here/kuroaki-assets"
project=${KG_PROJECT:-"$here/.."}
cli=${UTMTCLI:-UndertaleModCli}
usage() {
    cat <<EOF
Usage: $0 [--current | --shaders-only] [game.ios [output-directory]]
Default: reproduce both November 28 packs, checking each entry against files.tsv.
--current: use current project files and allow changed bytes (same file layout).
--shaders-only: export the 81 runtime shader sources to OUTPUT/Assets.
Requires UndertaleModCli (or UTMTCLI) and python3. Full packs also need ffmpeg,
Pillow and local project Assets (KG_PROJECT can override the project root).
Existing archives or shader output trees are never overwritten.
EOF
}
mode=reference
case ${1:-} in
    --current) mode=current; shift ;;
    --shaders-only) mode=shaders; shift ;;
    -h|--help) usage; exit 0 ;;
esac
if [[ $# -gt 2 || ${1:-} == -* ]]; then usage >&2; exit 2; fi
game=${1:-"$HOME/Documents/VIVIDSTASIS.app/Contents/Resources/game.ios"}
out=${2:-"$project/dist/kuroaki-assets"}
movie="$(dirname "$game")/MOVIE/C2B_US_MIDSONG.mp4"
for tool in "$cli" python3; do
    command -v "$tool" >/dev/null || { echo "Missing tool: $tool" >&2; exit 1; }
done
[[ -f "$game" ]] || { echo "Missing: $game" >&2; exit 1; }
mkdir -p "$out"
out=$(cd "$out" && pwd -P)
KG_DUMP=$(mktemp -d "$out/.dump.XXXXXXXX")
export KG_DUMP
trap 'rm -rf -- "$KG_DUMP"' EXIT

python3 "$tools/pack.py" "$project" "$KG_DUMP" "$mode" prepare
if [[ $mode != shaders ]]; then
    command -v ffmpeg >/dev/null || { echo "Missing ffmpeg" >&2; exit 1; }
    [[ -f "$movie" ]] || { echo "Missing: $movie" >&2; exit 1; }
    python3 -c 'from PIL import Image'
fi

# Unlike dump --sprites, a read-only CSX can request trimmed and padded frames,
# font pages, shaders and embedded sounds in one load. Never pass -o or -f.
"$cli" load "$game" -s "$tools/dump.csx"
[[ -f "$KG_DUMP/done" ]] || { echo "Incomplete UndertaleModCli export" >&2; exit 1; }
if [[ $mode != shaders ]]; then
    mkdir "$KG_DUMP/movie"
    ffmpeg -nostdin -v error -i "$movie" -pix_fmt rgba -start_number 0 "$KG_DUMP/movie/%04d.png"
fi
python3 "$tools/pack.py" "$project" "$KG_DUMP" "$mode" write
