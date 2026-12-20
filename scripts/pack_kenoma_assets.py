#!/usr/bin/env python3
"""Collect private KenomaGMK disk-loader resources from an expanded KG Assets tree."""
import argparse
import json
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def references(value, extensions):
    if isinstance(value, dict):
        value = value.values()
    elif isinstance(value, str):
        if value.lower().endswith(extensions):
            yield value
        return
    elif not isinstance(value, list):
        return
    for child in value:
        yield from references(child, extensions)


def collect(root):
    files = set()

    def add(path):
        if not path.is_file() or path.resolve() != path or not path.is_relative_to(root):
            raise ValueError(f'Missing or unsafe asset: {path}')
        files.add(path.relative_to(root))
        if path.suffix == '.json':
            return json.loads(path.read_text(encoding='utf-8-sig'))

    for name in ('jackets', 'legacy-per-frame-bindings', 'room-associations'):
        add(root / 'Catalog' / (name + '.json'))
    add(root / 'GameCommon/song_generic.png')
    for name in ('filter-definitions', 'scene_gameplay.runtime.fx'):
        add(root / 'GimmickExtras' / (name + '.json'))
    for i in range(3):
        add(root / f'GimmickExtras/sp_angelstar_checker_{i}.png')
    for name in ('heathaze_noise_sprite', 'large_blur_noise', 'old_film_texture',
                 'underwater_noise_sprite', 'zoom_blur_noise'):
        add(root / 'GameFX' / f'_filter_{name}.png')
    add(root / 'GameFX/sp_noise2.png')
    rooms = list((root / 'RoomFX').glob('scene_gameplay*.fx.json'))
    # Some native variants have a suffix after _gimmick, notably Credits Encore.
    objects = list((root / 'Gimmicks').glob('obj_*/manifest.json'))
    if len(rooms) < 9 or len(objects) < 30:
        raise ValueError('Expected the full KG tree (at least 9 room profiles and 30 objects)')
    if not any(path.parent.name == 'obj_credits_gimmick_encore' for path in objects):
        raise ValueError('Missing Credits Encore object profile')
    for room in rooms:
        add(room)
    skin = root / 'NoteSkinFull/NotesExact'
    for ref in references(add(skin / 'manifest.json'), ('.png',)):
        add(skin / ref)
    for manifest in objects:
        data = add(manifest)
        if data['objectName'] != manifest.parent.name:
            raise ValueError(f'Object name mismatch: {manifest}')
        for ref in references(data, ('.png', '.frag', '.ogg', '.wav')):
            add(manifest.parent / ref)
    return sorted(files)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--assets', type=Path, default=ROOT / 'Assets')
    parser.add_argument('--output', type=Path, default=ROOT / 'dist/KenomaGMK-Assets.zip')
    args = parser.parse_args()
    root = args.assets.resolve()
    files = collect(root)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(args.output, 'x', zipfile.ZIP_DEFLATED, compresslevel=1) as archive:
        for path in files:
            archive.write(root / path, 'Assets/' + path.as_posix())
    print(f'{len(files)} files: {args.output}')


if __name__ == '__main__':
    main()
