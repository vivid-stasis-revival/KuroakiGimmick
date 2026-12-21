#!/usr/bin/env python3
"""Install just the Legacy200 sprite frames from a local CGM archive."""
import argparse
import sys
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'ThirdParty/KenomaGMK/tools/kenoma-assets'))
from asset_tree import legacy200_frames


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('archive', type=Path)
    parser.add_argument('--assets', type=Path, default=ROOT / 'Assets')
    args = parser.parse_args()
    output = args.assets / 'Legacy200'
    if output.exists():
        parser.error(f'Will not replace {output}; move it aside to reinstall.')
    args.assets.mkdir(parents=True, exist_ok=True)
    frames = list(legacy200_frames())
    with ZipFile(args.archive) as source, TemporaryDirectory(dir=args.assets) as tmp:
        stage = Path(tmp) / 'Legacy200'
        stage.mkdir()
        for name in frames:
            try:
                entry = source.getinfo('Custom Gimmicks/sprites/sprites/' + name)
            except KeyError:
                parser.error(f'CGM archive is missing Legacy200 frame: {name}')
            if entry.file_size > 1024 * 1024:
                parser.error(f'Oversized frame: {name}')
            data = source.read(entry)
            if not data.startswith(b'\x89PNG\r\n\x1a\n'):
                parser.error(f'Invalid PNG: {name}')
            (stage / name).write_bytes(data)
        stage.rename(output)
    print(f'{len(frames)} Legacy200 frames: {output}')


if __name__ == '__main__':
    main()
