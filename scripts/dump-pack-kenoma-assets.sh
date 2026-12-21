#!/usr/bin/env bash
# Keep the KG entry point and output location; KenomaGMK owns the exporter.
set -euo pipefail
project=$(cd "$(dirname "$0")/.." && pwd -P)
tool="$project/ThirdParty/KenomaGMK/tools/dump-pack-kenoma-assets.sh"
if [[ ! -x "$tool" ]]; then
    if [[ -f "$project/ThirdParty/KenomaGMK/tools/kenoma-assets/asset_tree.py" ]]; then
        echo 'This KenomaGMK revision has no game.ios exporter. To pack existing Assets, run python3 scripts/pack_kenoma_assets.py from the KG root.' >&2
    else
        echo 'Run git submodule update --init ThirdParty/KenomaGMK first.' >&2
    fi
    exit 1
fi
export KENOMA_OUTPUT_DIR="${KENOMA_OUTPUT_DIR:-$project/dist/kenoma-assets}"
exec "$tool" "$@"
