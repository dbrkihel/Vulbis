#!/usr/bin/env python3
"""Keeps and checks the one version of the game Vulbis is made for. client.json says which one it is.

    python tools/client.py check GAME               is this folder that version, whole and unchanged?
    python tools/client.py keep GAME FOLDER         copies it to a new folder and checks the copy
    python tools/client.py describe GAME            prints a new client.json, for when the project changes version

GAME is only read. What is not part of the game (mods, logs, the updater's own files) is not copied nor looked at.
"""
import argparse
import hashlib
import json
import shutil
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

DESCRIPTION = Path(__file__).resolve().parents[1] / 'client.json'
STREAMING = 'Dofus_Data/StreamingAssets'
# Each thing inside these folders is a part, with a hash of its own: a wrong one can be named.
OPENED = ['', 'Dofus_Data', STREAMING, f'{STREAMING}/Content', f'{STREAMING}/Content/Map', f'{STREAMING}/Content/Map/Textures']
# Rewritten to point at a server, so it says nothing about the rest.
VERSION_FILE = f'{STREAMING}/version'
# The updater's own files, and the larger textures it only downloads when asked.
NOT_THE_GAME = {'manifest.cytrus', 'migration.launcher.json', 'zaap-start.bat', f'{STREAMING}/Content/Map/Textures/2x',
                f'{STREAMING}/Content/Map/Textures/4x'}
AT_ONCE = 8


def version(game):
    lines = (game / VERSION_FILE).read_text(encoding='utf-8').splitlines()
    return dict(line.split('=', 1) for line in lines if '=' in line)['Version'].strip()


def file_hash(path):
    with open(path, 'rb') as file:
        return hashlib.file_digest(file, 'sha256').hexdigest()


def measure(game, name, pool):
    """A file is its own SHA-256; a folder, that of the sorted list of what it holds."""
    path = game / name
    if path.is_file():
        return dict(path=name, files=1, bytes=path.stat().st_size, sha256=file_hash(path))
    files = sorted((file.relative_to(path).as_posix(), file) for file in path.rglob('*') if file.is_file())
    sizes = [file.stat().st_size for _, file in files]
    hashes = pool.map(file_hash, [file for _, file in files])
    listed = ''.join(f'{relative}\t{size}\t{digest}\n' for (relative, _), size, digest in zip(files, sizes, hashes))
    return dict(path=name, files=len(files), bytes=sum(sizes), sha256=hashlib.sha256(listed.encode()).hexdigest())


def describe(game):
    parts = []
    with ThreadPoolExecutor(AT_ONCE) as pool:
        for folder in OPENED:
            for child in sorted((game / folder).iterdir()):
                name = child.relative_to(game).as_posix()
                if name not in OPENED and name not in NOT_THE_GAME and name != VERSION_FILE:
                    parts.append(measure(game, name, pool))
    return dict(version=version(game), parts=sorted(parts, key=lambda part: part['path']))


def differences(game, wanted):
    """What is not as client.json says, one line each."""
    if not (game / VERSION_FILE).is_file():
        return [f'there is no Dofus 3 in {game}']
    if (found := version(game)) != wanted['version']:
        return [f"it is version {found}, and Vulbis is made for {wanted['version']}"]
    wrong = []
    with ThreadPoolExecutor(AT_ONCE) as pool:
        for part in wanted['parts']:
            if not (game / part['path']).exists():
                wrong.append(f"{part['path']}: missing")
            elif measure(game, part['path'], pool) != part:
                wrong.append(f"{part['path']}: not the original")
    return wrong


def keep(game, folder, wanted):
    if folder.exists():
        raise ValueError(f'{folder} already exists')
    if (found := version(game)) != wanted['version']:
        raise ValueError(f"that game is version {found}, and Vulbis is made for {wanted['version']}")
    partial = folder.with_name(folder.name + '.partial')
    needed = sum(part['bytes'] for part in wanted['parts'])
    partial.parent.mkdir(parents=True, exist_ok=True)
    if shutil.disk_usage(partial.parent).free < needed * 1.05:
        raise ValueError(f'{needed / 1e9:.0f} GB are needed there')
    for name in [part['path'] for part in wanted['parts']] + [VERSION_FILE]:
        target = partial / name
        target.parent.mkdir(parents=True, exist_ok=True)
        if (game / name).is_dir():
            shutil.copytree(game / name, target, dirs_exist_ok=True)
        else:
            shutil.copy2(game / name, target)
    if wrong := differences(partial, wanted):
        raise ValueError('the copy is not the original, and stays in ' + f'{partial}: ' + '; '.join(wrong))
    partial.rename(folder)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('action', choices=['check', 'keep', 'describe'])
    parser.add_argument('game', type=Path)
    parser.add_argument('folder', type=Path, nargs='?')
    arguments = parser.parse_args()
    if arguments.action == 'describe':
        print(json.dumps(describe(arguments.game), indent=2))
        return 0
    wanted = json.loads(DESCRIPTION.read_bytes())
    if arguments.action == 'check':
        wrong = differences(arguments.game, wanted)
        print('\n'.join(wrong) if wrong else f"This is version {wanted['version']}, whole and unchanged.")
        return 1 if wrong else 0
    if arguments.folder is None:
        parser.error('keep needs the new folder')
    try:
        keep(arguments.game, arguments.folder, wanted)
    except (OSError, ValueError) as error:
        print(f'Error: {error}', file=sys.stderr)
        return 1
    print(f"Version {wanted['version']} is kept in {arguments.folder}.")
    return 0


if __name__ == '__main__':
    sys.exit(main())
