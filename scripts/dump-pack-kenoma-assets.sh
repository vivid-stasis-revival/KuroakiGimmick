#!/usr/bin/env bash
# Keep the KG entry point and output location; KenomaGMK owns the exporter.
set -euo pipefail
project=$(cd "$(dirname "$0")/.." && pwd -P)
tool="$project/ThirdParty/KenomaGMK/tools/dump-pack-kenoma-assets.sh"
if [[ ! -x "$tool" ]]; then
    echo 'Run git submodule update --init ThirdParty/KenomaGMK first.' >&2
    exit 1
fi
export KENOMA_OUTPUT_DIR="${KENOMA_OUTPUT_DIR:-$project/dist/kenoma-assets}"
exec "$tool" "$@"
