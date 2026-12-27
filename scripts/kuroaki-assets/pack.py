"""Build both private asset archives from the same selective UTMT export."""
import csv
import hashlib
import io
import os
from pathlib import Path
import subprocess
import sys
from time import strptime
import zipfile
import zlib


def payload(row, project, dump, reference):
    path, key = row['path'], row['source']
    source = project / path if key == 'project' else dump / key

    # Exact lanes use unpadded textures (trim/); compact Notes use padded ones.
    # The five small particles were originally re-encoded with Pillow.
    if key.startswith('sprite/sp_noteparticle/'):
        from PIL import Image
        buffer = io.BytesIO()
        with Image.open(source) as image:
            image.save(buffer, format='PNG')
        return buffer.getvalue()
    if path == 'Assets/Shaders/astellion.frag':
        return source.read_bytes().replace(b'\r\n', b'\n')
    data = source.read_bytes()
    if reference and zlib.crc32(data) != int(row['crc32'], 16):
        # Project files changed after the November release. Restore only
        # the archived versions in memory; never edit the checkout.
        if path == 'Assets/Shaders/custom.frag':
            data = subprocess.check_output(
                ['git', '-C', project, 'show', '6d5f5c22aa03432fff89fcaa89b997c7739df9f7:Assets/Shaders/custom.frag'])
        elif path == 'Assets/tips.json':
            data = subprocess.check_output(
                ['git', '-C', project, 'show', 'c72dce03b93ab4c2b88f35586e54ed1481d3ac07:Assets/tips.json'])
        elif path == 'Assets/Gimmicks/obj_astellion_gimmick/manifest.json':
            data = data.replace(b'"framesPerSecond": 0', b'"framesPerSecond": 1')
    return data


def prepare(rows, project, dump, outputs):
    for path in outputs:
        if path.exists() or path.is_symlink():
            raise SystemExit(f'Already exists: {path}')
    missing = [r['path'] for r in rows if r['source'] == 'project'
               and not (project / r['path']).is_file()]
    if missing:
        print(*missing, sep='\n', file=sys.stderr)
        raise SystemExit(f'Missing {len(missing)} local files under {project}. '
                         'Supply the project Assets or use --shaders-only.')
    keys = sorted({r['source'] for r in rows
                   if r['source'] != 'project' and not r['source'].startswith('movie/')})
    (dump / 'requests.txt').write_text('\n'.join(keys) + '\n', encoding='utf-8')


def main(project, dump, mode, action):
    with Path(__file__).with_name('files.tsv').open(encoding='utf-8') as f:
        rows = list(csv.DictReader(f, delimiter='\t'))
    if len({r['path'] for r in rows}) != 1696 or len(rows) != 1696 or sum(
            r['base_time'] != '-' for r in rows) != 394:
        raise SystemExit('Invalid pack layout')
    base = dump / 'Kuroaki_Assets.zip'
    full = dump / 'Kuroaki_Assets_full.zip'
    if mode == 'shaders':
        rows = [r for r in rows if r['path'].endswith(('.frag', '.vert'))]
        if len(rows) != 81:
            raise SystemExit('Invalid shader layout')
    if action == 'prepare':
        names = ['Assets'] if mode == 'shaders' else [base.name, full.name]
        return prepare(rows, project, dump, [dump.parent / n for n in names])
    if mode == 'shaders':
        for row in rows:
            target = dump / row['path']
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(payload(row, project, dump, False))
        (dump / 'Assets').rename(dump.parent / 'Assets')
        print(f'Exported {len(rows)} shaders to {dump.parent / "Assets"}')
        return
    reference = mode == 'reference'
    changed = []
    with zipfile.ZipFile(base, 'x') as small, zipfile.ZipFile(full, 'x') as large:
        for row in rows:
            data = payload(row, project, dump, reference)
            if zlib.crc32(data) != int(row['crc32'], 16):
                changed.append(row['path'])
            for archive, field in ((small, 'base_time'), (large, 'full_time')):
                if row[field] == '-':
                    continue
                stamp = strptime(row[field], '%Y%m%d%H%M%S')[:6]
                info = zipfile.ZipInfo(row['path'], stamp)
                info.create_system = 3
                info.external_attr = int(row['mode'], 8) << 16
                archive.writestr(info, data, compress_type=zipfile.ZIP_DEFLATED)
    if changed:
        print(f'{len(changed)} changed entries:', *changed[:15], sep='\n', file=sys.stderr)
        if reference:
            raise SystemExit('Reference mismatch. Use --current only if changes are intended.')
    for path in (base, full):
        with zipfile.ZipFile(path) as archive:
            bad = archive.testzip()
            if bad:
                raise SystemExit(f'Corrupt entry: {bad}')
    # Publish only after both archives pass; hard links cannot overwrite a
    # file created while the export was running. Staging lives on the same volume.
    for path in (base, full):
        target = dump.parent / path.name
        os.link(path, target)
        with target.open('rb') as stream:
            digest = hashlib.sha256()
            for block in iter(lambda: stream.read(1024 * 1024), b''):
                digest.update(block)
        print(f'{digest.hexdigest()}  {target}')


if __name__ == '__main__':
    main(Path(sys.argv[1]).resolve(), Path(sys.argv[2]), sys.argv[3], sys.argv[4])
