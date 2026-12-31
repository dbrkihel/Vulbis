#!/usr/bin/env python3
"""Builds a server's imported/ folder from a client, starting from the one of an earlier version.

    python importer.py --client CLIENT --from IMPORTED --output NEW

CLIENT is only read. IMPORTED is the folder in use: it gives what a client does not say, such as the names given by
hand and the routes seen in the game, and rows the new client dropped but characters may still hold. NEW is a new
folder, with what changed told in changes.md.
"""
import argparse
import json
import re
import shutil
import sqlite3
import struct
import sys
import tempfile
import zipfile
from contextlib import closing
from pathlib import Path

import catalogue
import client_tables
import report
from client_assets import extract

# The one version of the game Vulbis is made for.
SUPPORTED = Path(__file__).resolve().parents[2] / 'client.json'

# What earlier imports left there and the server never opens: notes on how the messages of older clients were matched,
# lists that others replaced.
NOT_READ = ('anclas_*.tsv', 'casas_3.6.10.10.json', 'casas_reales_*.json', 'indice_*.json', 'map_neighbours.json', 'mapeo_*_a_3.6.10.10.*',
            'mapeo_*_a_3.6.8.8.tsv', 'mapeo_*_a_3.6.9.9.tsv', 'mapeo_*_a_DofusClient.tsv', 'npc_spawns_giny.json', 'opcodes_*.tsv', 'propuestas_*.tsv',
            'protocolo_3.6.10.11.proto', 'protocolo_3.6.4.3.proto', 'protocolo_conexion_*.proto', 'vendedores_jondo.json')

# A table that shrinks more than this was read wrong, or the client changed its form.
MOST_LOST = 0.05


def compact(value):
    return json.dumps(value, ensure_ascii=False, separators=(',', ':'), allow_nan=False)


def read_json(path):
    return json.loads(path.read_bytes())


def write_json(path, value):
    path.write_text(compact(value) + '\n', encoding='utf-8', newline='\n')


def numbers(text):
    return [int(value) for value in text.split(',') if value]


def look(text, colors):
    if not (text.startswith('{') and text.endswith('}')):
        raise ValueError(f'Invalid breed look: {text!r}')
    bones, skins, _, scales = text[1:-1].split('|')
    if len(colors) != 6 or not all(0 <= c <= 0xffffff for c in colors):
        raise ValueError(f'Expected six RGB defaults in {text!r}, got {colors}')
    return dict(bones=int(bones), skins=numbers(skins), scales=numbers(scales), colors=colors)


def appearances(data, assets):
    breeds = assets['breeds']
    looks = {bid: {sex: look(row[f'{sex}_look'], row[f'{sex}_colors']) for sex in ('male', 'female')}
             for bid, row in breeds.items()}
    stats = {bid: {stat: [band['values'][:2] for band in row[f'stats_points_for_{stat}']]
                   for stat in ('strength', 'intelligence', 'chance', 'agility', 'vitality', 'wisdom')}
             for bid, row in breeds.items()}
    for breed, profile in stats.items():
        for stat, bands in profile.items():
            if not bands or any(len(b) != 2 or b[1] <= 0 for b in bands) or bands[0][0] != 0:
                raise ValueError(f'Invalid characteristic bands for {breed}/{stat}')
    write_json(data / 'breed_looks.json', looks)
    write_json(data / 'breed_stats.json', stats)

    def rows(table):
        return {key: dict(skin=numbers(row['skins'])[0], breed=row['breed'], gender=row['gender'],
                          creation=int(bool(row['available_at_creation'])))
                for key, row in sorted(assets[table].items(), key=lambda item: int(item[0]))
                if row['skins']}

    heads, bodies = rows('heads'), rows('bodies')
    defaults = {}
    previous = read_json(data / 'heads.json')['defaults']
    for bid, sexes in looks.items():
        for gender, profile in enumerate(sexes.values()):
            candidates = [int(k) for k, v in heads.items()
                          if v['breed'] == int(bid) and v['gender'] == gender and v['creation']]
            if not candidates or not any(v['breed'] == int(bid) and v['gender'] == gender
                                         and v['creation'] and v['skin'] == profile['skins'][0]
                                         for v in bodies.values()):
                raise ValueError(f'Missing creation head or base body for {bid}/{gender}')
            key = f'{bid}_{gender}'
            ordered = sorted(candidates, key=lambda k: (assets['heads'][str(k)]['order'], k))
            defaults[key] = previous[key] if previous.get(key) in candidates else ordered[0]
    write_json(data / 'heads.json', dict(heads=heads, defaults=defaults))
    write_json(data / 'bodies.json', dict(bodies=bodies))
    return dict(breeds=len(looks), heads=len(heads), bodies=len(bodies))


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


def merge_maps(data, db, assets, text, version):
    maps, info, scrolls = (assets[key] for key in ('maps', 'map_info', 'scrolls'))
    if maps.keys() != info.keys():
        raise ValueError(f'{len(info)} maps have metadata and {len(maps)} have geometry')
    walk_path, fight_path = data / 'map_walkable_cells.json', data / 'map_fight_cells.json'
    places_path = data / 'map_placements_3.6.10.11.json'
    walk, fight = read_json(walk_path), read_json(fight_path)
    edge_path = data / 'map_edge_cells.json'
    edge = {**read_json(edge_path), **{mid: sorted(geo['edge']) for mid, geo in maps.items()}}
    write_json(edge_path, {mid: cells for mid, cells in edge.items() if cells})
    placements = read_json(places_path)['maps']
    old_positions = {str(row[0]): row[1:] for row in db.execute('SELECT MapId,Outdoor,Name FROM MapPositions')}
    old_scrolls = {str(row[0]): row[1:] for row in db.execute('SELECT * FROM MapScrolls')}
    for mid, geo in maps.items():
        walk[mid] = sorted(geo['walk'])
        fight[mid] = dict(f=sorted(geo['fight']), b=sorted(geo['opaque']))
        if geo['red'] and geo['blue']:
            placements[mid] = dict(red=geo['red'], blue=geo['blue'])
        else:
            placements.pop(mid, None)
    write_json(walk_path, walk)
    write_json(fight_path, fight)
    write_json(places_path, dict(source=version, maps=placements))

    for mid, row in info.items():
        key = int(mid)
        if key != row['id']:
            raise ValueError(f'Unexpected map dictionary id {mid}: {row["id"]}')
        x, y, sub = (row[k] for k in ('pos_x', 'pos_y', 'sub_area_id'))
        # Existing Outdoor/Name values also carry Vulbis's authored classifications and names.
        # For a new map use only the world's unambiguous outdoor classification.
        outdoor, name = old_positions.get(mid, (int(row['world_map'] == 1), None))
        if not name:
            name = text.get(row['name_id'], '')
        template = dict(id=key, m_flags=row['flags'], nameId=row['name_id'], posX=x, posY=y,
                        subAreaId=sub, tacticalModeTemplateId=row['tactical_mode_template_id'], worldMap=row['world_map'])
        db.execute('INSERT OR REPLACE INTO MapTemplates (Id,SubAreaId,Data) VALUES (?,?,?)', (key, sub, compact(template)))
        db.execute('INSERT OR REPLACE INTO MapPositions VALUES (?,?,?,?,?,?)', (key, x, y, sub, outdoor, name))
        db.execute('INSERT OR REPLACE INTO MapSubareas VALUES (?,?)', (key, sub))
    for mid in maps.keys() | scrolls.keys():
        if mid not in info:
            continue
        table = scrolls.get(mid, {})
        geo = maps.get(mid, {}).get('neighbors', [0] * 4)
        previous = old_scrolls.get(mid, [0] * 4)
        directions = ('right', 'bottom', 'left', 'top')
        # Prefer positive target geometry/table destinations; retain prior captured routes
        # only where both client sources have no destination and the map still exists.
        destinations = [next((n for n in (g, table.get(f'{d}_map_id', 0), p)
                              if n is not None and n > 0 and n != int(mid) and str(n) in info), 0)
                        for d, g, p in zip(directions, geo, previous)]
        db.execute('INSERT OR REPLACE INTO MapScrolls VALUES (?,?,?,?,?)', (int(mid), *destinations))
    return dict(map_metadata=len(info), map_geometry=len(maps), placements=len(placements))


# What a world is made of. Every other table is of somebody who played on the server the data came from.
GAME = {
    'DungeonRooms', 'Dungeons', 'Effects', 'InteractiveTeleports', 'ItemEffects', 'ItemTemplates', 'Jobs', 'MapMobs',
    'MapPositions', 'MapScrolls', 'MapSubareas', 'MapTemplates', 'MonsterTemplates', 'Monsters', 'NpcSpawns', 'NpcTemplates',
    'RecipeIngredients', 'Recipes', 'Servers', 'SkillCraftableItems', 'SkillModifiableItemTypes', 'Skills', 'SpellLevels',
    'SpellTemplates', 'SpellVariants', 'Spells', 'SubAreaTemplates', 'Subareas', 'Translations',
}


def leave_only_the_game(db):
    """Empties the players' tables: their characters, items and guilds are nobody's on another server."""
    tables = [row[0] for row in db.execute("SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'")]
    counted = db.execute("SELECT 1 FROM sqlite_master WHERE name = 'sqlite_sequence'").fetchone()
    for table in tables:
        if table not in GAME:
            db.execute(f'DELETE FROM "{table}"')
            if counted:
                db.execute('DELETE FROM sqlite_sequence WHERE name = ?', (table,))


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


def build(client, previous, output, language, another=False):
    version, unity = client_version(client)
    supported = read_json(SUPPORTED)['version']
    if version != supported and not another:
        raise ValueError(f'That client is version {version}, and Vulbis is made for {supported}. A server with the data of another '
                         'version cannot speak to its players. To study the difference, use --another-version')
    if output.exists():
        raise ValueError(f'It already exists: {output}')
    if not (previous / 'world.zip').is_file():
        raise ValueError(f'There is no world.zip in {previous}')
    output.parent.mkdir(parents=True, exist_ok=True)
    streaming = client / 'Dofus_Data/StreamingAssets'
    content = streaming / 'Content'
    print(f'Reading client {version}. It takes a few minutes.', flush=True)
    with tempfile.TemporaryDirectory(prefix='.importing-', dir=output.parent) as directory:
        work = Path(directory)
        data, before, after = work / 'imported', work / 'before.db', work / 'world.db'
        shutil.copytree(previous, data, ignore=shutil.ignore_patterns('world.zip', 'changes.md', 'import.json', *NOT_READ))
        with zipfile.ZipFile(previous / 'world.zip') as archive, archive.open('world.db') as source, before.open('wb') as target:
            shutil.copyfileobj(source, target)
        shutil.copy2(before, after)

        assets = extract(content, unity)
        tables = catalogue.Tables(content / 'Data')
        text = translations(content / f'I18n/{language}.bin')
        counts = appearances(data, assets)
        counts['catalogues'] = catalogue.catalogues(data, tables, text)
        for name, make in client_tables.CATALOGUES.items():
            write_json(data / name, make(tables, text, read_json(data / name)))
        counts['client_tables'] = len(client_tables.CATALOGUES)
        counts.update(catalogue.from_maps(data, tables, assets, streaming, read_json(previous / 'dungeons.json').keys()))
        # Closed even on failure: Windows cannot clean the folder of an open database, and that error would hide the real one.
        with closing(sqlite3.connect(after)) as db:
            db.execute('PRAGMA journal_mode = DELETE')
            with db:
                counts.update(merge_maps(data, db, assets, text, version))
                counts.update(catalogue.world(db, tables, text))
                leave_only_the_game(db)
                db.executemany('INSERT OR REPLACE INTO Translations (Key,Text) VALUES (?,?)', text.items())
            if db.execute('PRAGMA quick_check').fetchall() != [('ok',)]:
                raise ValueError('The new world database is damaged')
        with zipfile.ZipFile(data / 'world.zip', 'w', compression=zipfile.ZIP_DEFLATED) as archive:
            archive.write(after, 'world.db')

        changes = report.compare(before, after, previous, data)
        dropped = report.dropped(before, tables, assets)
        lost = [f'{name}: {len(gone)} of {total}' for name, (gone, total) in dropped.items() if len(gone) > total * MOST_LOST]
        if lost:
            raise ValueError('This client lacks too much of what the earlier one had, so it was probably read wrong. ' + '; '.join(lost))
        write_json(data / 'import.json', dict(version=version, counts=counts, gone={name: gone for name, (gone, _) in dropped.items()}))
        (data / 'changes.md').write_text(report.text(version, changes, dropped), encoding='utf-8', newline='\n')
        data.rename(output)
    return version, changes


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--client', type=Path, required=True, metavar='FOLDER', help='the folder that has Dofus.exe')
    parser.add_argument('--from', type=Path, required=True, metavar='FOLDER', dest='previous', help='the imported/ folder in use')
    parser.add_argument('--output', type=Path, required=True, metavar='FOLDER', help='the new folder; it must not exist')
    # Part of the server still reads names in Spanish, the language of the project it comes from.
    parser.add_argument('--language', default='es', help='language of the names the server keeps (default: es)')
    parser.add_argument('--another-version', action='store_true', help='accept a client that is not the version Vulbis is made for')
    arguments = parser.parse_args()
    try:
        version, changes = build(arguments.client.resolve(), arguments.previous.resolve(), arguments.output.resolve(), arguments.language, arguments.another_version)
    except (ImportError, OSError, ValueError, IndexError, KeyError, sqlite3.Error) as error:
        sys.exit(f'The import failed: {type(error).__name__}: {error}')
    print(f'Client {version} imported to {arguments.output}: {sum(len(c.touched) for c in changes)} table(s) and file(s) changed.')


if __name__ == '__main__':
    main()
