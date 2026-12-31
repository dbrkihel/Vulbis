#!/usr/bin/env python3
"""Builds a server's imported/ folder from a client.

    python importer.py --client CLIENT --output NEW

CLIENT is only read. NEW is a new folder. With --from, the folder in use, changes.md tells what is new in it.
"""
import argparse
import json
import re
import sqlite3
import struct
import sys
import tempfile
import time
import zipfile
from concurrent.futures import ThreadPoolExecutor
from contextlib import closing
from pathlib import Path

import catalogue
import client_tables
import looks
import people
import places
import report
import world_graph
from client_assets import read_map, read_maps, reads

ROOT = Path(__file__).resolve().parents[2]
# The one version of the game Vulbis is made for.
SUPPORTED = ROOT / 'client.json'
# What is written by hand, which a few lists are made around.
CONTENT = ROOT / 'content'
SCHEMA = Path(__file__).with_name('world.sql')

# A table that shrinks more than this was read wrong, or the client changed its form.
MOST_LOST = 0.05


def read_json(path):
    return json.loads(path.read_bytes())


def write_json(path, value):
    path.write_text(catalogue.compact(value) + '\n', encoding='utf-8', newline='\n')


def numbers(text):
    return [int(value) for value in text.split(',') if value]


def appearances(tables):
    """How each class looks when it is made: its body and colours, its heads, and what a point costs."""
    breeds = tables('breeds')

    def look(text, colors):
        bones, skins, _, scales = text.strip('{}').split('|')
        if len(colors) != 6 or not all(0 <= colour <= 0xffffff for colour in colors):
            raise ValueError(f'Expected six RGB defaults in {text!r}, got {colors}')
        return dict(bones=int(bones), skins=numbers(skins), scales=numbers(scales), colors=colors)

    def rows(table):
        return {key: dict(skin=numbers(row['skins'])[0], breed=row['breed'], gender=row['gender'], creation=int(bool(row['availableAtCreation'])))
                for key, row in sorted(tables(table).items()) if row['skins']}

    made = {key: {sex: look(row[f'{sex}Look'], row[f'{sex}Colors']) for sex in ('male', 'female')} for key, row in breeds.items()}
    stats = {key: {stat: [band['values'][:2] for band in row[f'statsPointsFor{stat.title()}']]
                   for stat in ('strength', 'intelligence', 'chance', 'agility', 'vitality', 'wisdom')} for key, row in breeds.items()}
    for key, profile in stats.items():
        for stat, bands in profile.items():
            if not bands or any(len(band) != 2 or band[1] <= 0 for band in bands) or bands[0][0] != 0:
                raise ValueError(f'Invalid characteristic bands for {key}/{stat}')
    heads, defaults = rows('heads'), {}
    for key in made:
        for gender in (0, 1):
            candidates = [head for head, row in heads.items() if (row['breed'], row['gender'], row['creation']) == (key, gender, 1)]
            if not candidates:
                raise ValueError(f'The class {key} has no head to be made with')
            defaults[f'{key}_{gender}'] = min(candidates, key=lambda head: (tables('heads')[head]['order'], head))
    return {'breed_looks.json': made, 'breed_stats.json': stats, 'heads.json': dict(heads=heads, defaults=defaults), 'bodies.json': dict(bodies=rows('bodies'))}


def translations(path):
    data = path.read_bytes()
    count, = struct.unpack_from('<I', data, 3)
    end = 7 + count * 8
    if data[0] != 2 or not 0 < count or end > len(data):
        raise ValueError(f'Unexpected translation format: {path}')
    result = {}
    for key, offset in struct.iter_unpack('<II', data[7:end]):
        if key in result or not end <= offset < len(data):
            raise ValueError(f'Invalid translation entry {key}')
        length = 0
        for shift in range(0, 35, 7):
            b = data[offset]
            offset += 1
            length |= (b & 127) << shift
            if b < 128:
                break
        else:
            raise ValueError(f'Invalid translation length at {key}')
        if offset + length > len(data):
            raise ValueError(f'Truncated translation {key}')
        result[key] = data[offset:offset + length].decode('utf-8')
    return result


class Texts(dict):
    """The client's texts in one language, {number: text}, and in the others."""

    def __init__(self, directory, language):
        super().__init__(translations(directory / f'{language}.bin'))
        self.directory, self.others = directory, {language: self}

    def within(self, language):
        if language not in self.others:
            self.others[language] = translations(self.directory / f'{language}.bin')
        return self.others[language]


def grounds(maps):
    """The cells of each map: where one walks, fights and starts a fight."""
    return {'map_walkable_cells.json': {key: sorted(row['walk']) for key, row in maps.items()},
            'map_fight_cells.json': {key: dict(f=sorted(row['fight']), b=sorted(row['opaque'])) for key, row in maps.items()},
            'map_edge_cells.json': {key: sorted(row['edge']) for key, row in maps.items() if row['edge']},
            'map_placements.json': dict(maps={key: dict(red=row['red'], blue=row['blue']) for key, row in maps.items() if row['red'] and row['blue']}),
            'interactive_elements.json': {key: row['elements'] for key, row in maps.items() if row['elements']}}


def passages(world, edges, version):
    """The ways between maps that are not a plain border."""
    maps = set(world.maps)
    walkable = {str(key): row['walk'] for key, row in world.maps.items()}
    rooms = {room for row in world.tables('dungeons').values() for room in row['mapIds']}
    elements = {str(key): row for key, row in world.elements.items() if row}
    routes = world_graph.teleports(edges, elements, walkable, maps, rooms, version)
    scrolls = {key: {way: row[f'{side}MapId'] for way, side in (('right', 'right'), ('down', 'bottom'), ('left', 'left'), ('up', 'top'))}
               for key, row in world.tables('mapscrollactions').items()}
    return {'teleports.json': routes, 'floor_passages.json': world_graph.floor_passages(edges, routes['routes'], walkable, maps),
            'border_passages.json': world_graph.border_passages(edges, scrolls, maps)}


def standing(world, text, content, edges):
    """What stands on the maps, and who."""
    french, written = text.within('fr'), lambda path: read_json(CONTENT / path)
    drawings = {int(key): value for key, value in written('hunts/landmarks.json')['landmarks'].items()}
    return {'zaap_overrides.json': catalogue.zaap_overrides(catalogue.waypoints(world.tables, text), world.elements),
            'zaapis.json': places.zaapis(world), 'transports.json': places.transports(world), 'marketplaces.json': places.marketplaces(world),
            'resources.json': places.resources(world, french), 'anomalies.json': places.anomalies(world),
            'dungeon_boards.json': places.boards(world), 'kolossium_maps.json': places.kolossium(world), 'open_world_arenas.json': places.open_world_arenas(world),
            'osavora_seasons.json': places.osavora_seasons(world), 'guild_raids.json': places.guild_raids(world, french),
            'raid_stagings.json': places.raid_stagings(world, lambda key: read_map(content / 'Map/Data', key)),
            'hunt_landmarks.json': places.hunt_landmarks(world, drawings), 'houses.json': places.houses(world, edges, written('interactives/houses.json')),
            'npc_spawns.json': people.placements(world, written('npcs/spawns.json')['spawns']), 'wanted.json': people.wanted(world.tables, french),
            'pets.json': places.pets(world)}


def client_version(client):
    """The version a client says it is, and the Unity it was made with, which its bundles leave out."""
    streaming = client / 'Dofus_Data/StreamingAssets'
    lines = (streaming / 'version').read_text(encoding='utf-8').splitlines()
    version = dict(line.split('=', 1) for line in lines if '=' in line).get('Version', '').strip()
    with (client / 'Dofus_Data/globalgamemanagers').open('rb') as stream:
        unity = re.search(rb'\d{4}\.\d+\.\d+[abfp]\d+', stream.read(4096))
    if not version or not unity:
        raise ValueError(f'Not a Dofus 3 client: {client}')
    return version, unity[0].decode()


def pack(path, tables, assets, text):
    """The world's tables, as a database in a zip."""
    with tempfile.TemporaryDirectory() as directory:
        database = Path(directory) / 'world.db'
        # Closed even on failure: Windows cannot clean the folder of an open database, and that error would hide the real one.
        with closing(sqlite3.connect(database)) as db:
            db.executescript(SCHEMA.read_text(encoding='utf-8'))
            with db:
                counts = catalogue.world(db, tables, assets, text)
            if db.execute('PRAGMA quick_check').fetchall() != [('ok',)]:
                raise ValueError('The new world database is damaged')
        with zipfile.ZipFile(path, 'w', compression=zipfile.ZIP_DEFLATED) as archive:
            archive.write(database, 'world.db')
    return counts


def build(client, output, language, previous=None, another=False):
    version, unity = client_version(client)
    supported = read_json(SUPPORTED)['version']
    if version != supported and not another:
        raise ValueError(f'That client is version {version}, and Vulbis is made for {supported}. A server with the data of another '
                         'version cannot speak to its players. To study the difference, use --another-version')
    if output.exists():
        raise ValueError(f'It already exists: {output}')
    if previous and not (previous / 'world.zip').is_file():
        raise ValueError(f'There is no world.zip in {previous}')
    output.parent.mkdir(parents=True, exist_ok=True)
    streaming = client / 'Dofus_Data/StreamingAssets'
    content = streaming / 'Content'
    began = time.monotonic()
    said = lambda what: print(f'{time.monotonic() - began:4.0f}s  {what}', flush=True)
    said(f'Reading client {version}. It takes a few minutes.')
    with tempfile.TemporaryDirectory(prefix='.importing-', dir=output.parent) as directory:
        data = Path(directory) / 'imported'
        data.mkdir()
        reads(unity)
        tables, text = catalogue.Tables(content / 'Data'), Texts(content / 'I18n', language)
        assets = dict(maps=read_maps(content / 'Map/Data', {str(key) for key in tables('mapsinformation')}, unity))
        said('The maps are read. Now the pictures and the lists.')
        with ThreadPoolExecutor(1) as aside:
            pictures = aside.submit(looks.pictures, content, looks.shown(tables, places.RIDDEN), unity)
            world, edges = places.World(tables, text, assets), world_graph.read(streaming)
            lists = {**appearances(tables), **grounds(assets['maps']), **passages(world, edges, version), **standing(world, text, content, edges),
                     **{name: make(tables, text) for module in (client_tables, catalogue) for name, make in module.CATALOGUES.items()}}
            counts = pack(data / 'world.zip', tables, assets, text)
            skins, bones, icons = pictures.result()
        lists['item_looks.json'] = looks.worn(tables, skins, bones, icons)
        lists['mounts.json'] = places.mounts(world, text.within('fr'), lambda icon, shades: looks.widest(icons[icon], shades))
        for name, value in lists.items():
            write_json(data / name, value)
        counts['lists'] = len(lists)
        changes, dropped = [], {}
        if previous:
            changes, dropped = report.against(previous, data, tables)
            lost = [f'{name}: {len(gone)} of {total}' for name, (gone, total) in dropped.items() if len(gone) > total * MOST_LOST]
            if lost:
                raise ValueError('This client lacks too much of what the earlier one had, so it was probably read wrong. ' + '; '.join(lost))
            (data / 'changes.md').write_text(report.text(version, changes, dropped), encoding='utf-8', newline='\n')
        write_json(data / 'import.json', dict(version=version, counts=counts, gone={name: gone for name, (gone, _) in dropped.items()}))
        data.rename(output)
    return version, counts, changes


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--client', type=Path, required=True, metavar='FOLDER', help='the folder that has Dofus.exe')
    parser.add_argument('--output', type=Path, required=True, metavar='FOLDER', help='the new folder; it must not exist')
    parser.add_argument('--from', type=Path, metavar='FOLDER', dest='previous', help='the imported/ folder in use, to be told what changes')
    # Part of the server still reads names in Spanish, the language of the project it comes from.
    parser.add_argument('--language', default='es', help='language of the names the server keeps (default: es)')
    parser.add_argument('--another-version', action='store_true', help='accept a client that is not the version Vulbis is made for')
    arguments = parser.parse_args()
    try:
        version, counts, changes = build(arguments.client.resolve(), arguments.output.resolve(), arguments.language,
                                         arguments.previous and arguments.previous.resolve(), arguments.another_version)
    except (ImportError, OSError, ValueError, IndexError, KeyError, sqlite3.Error) as error:
        sys.exit(f'The import failed: {type(error).__name__}: {error}')
    print(f'Client {version} imported to {arguments.output}: {counts["maps"]} maps, {counts["items"]} items, {counts["lists"]} lists.')
    if arguments.previous:
        print(f'{sum(len(change.touched) for change in changes)} table(s) and list(s) are not as they were: see changes.md.')


if __name__ == '__main__':
    main()
