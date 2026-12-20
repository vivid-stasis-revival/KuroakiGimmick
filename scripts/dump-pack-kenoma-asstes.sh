#!/usr/bin/env bash
# Keep the original spelling as an alias.
set -euo pipefail
exec "$(dirname "$0")/dump-pack-kenoma-assets.sh" "$@"
