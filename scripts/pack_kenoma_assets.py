#!/usr/bin/env python3
"""Use the KenomaGMK collector with KG's local Assets and dist defaults."""
from pathlib import Path
import sys

ROOT = Path(__file__).resolve().parents[1]
TOOLS = ROOT / 'ThirdParty/KenomaGMK/tools/kenoma-assets'
if not (TOOLS / 'asset_tree.py').is_file():
    raise SystemExit('Run git submodule update --init ThirdParty/KenomaGMK first.')
sys.path.insert(0, str(TOOLS))
from asset_tree import collect, main, references


if __name__ == '__main__':
    main(ROOT)
