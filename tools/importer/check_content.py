#!/usr/bin/env python3
"""Whether what content/ names exists in an imported/ folder.

    python check_content.py --imported IMPORTED [--content CONTENT]

Run it after every import: a rule that names a character, a map or a quest the client does not have does nothing in
the game, and nobody is told. It ends with 1 when something is missing.
"""
import argparse
import json
import re
import sqlite3
import sys
import tempfile
import zipfile
from collections import defaultdict
from contextlib import closing
from pathlib import Path

# What the number in each field names. A field that means different things in different files is left out.
FIELDS = {
    'quest': ('quest', 'quests', 'startsQuest', 'startsQuestOneOf', 'alsoStartsQuests', 'beforeQuest'),
    'objective': ('objective', 'completes', 'completesAll', 'beforeObjective', 'afterObjective', 'afterObjectives'),
    'npc': ('npc', 'showsNpc', 'thenNpc'),
    'map': ('map', 'maps', 'toMap', 'targetMap', 'teleport', 'arena', 'room', 'rooms', 'bossRoom'),
    'monster': ('monster', 'monsters', 'bosses'),
    'item': ('item', 'itemId', 'gid', 'gives', 'givesOneOf', 'alsoGives', 'takes', 'takesAll', 'holds'),
    'spell': ('spell',),
}
# Where one of them means something else: an achievement's objectives, the cells of a board's monsters.
OTHERWISE = {('achievements/objectives.json', 'objective'), ('fights/board_placements.json', 'monster')}
KIND = {name: kind for kind, names in FIELDS.items() for name in names}
TABLES = {'npc': 'SELECT Id FROM NpcTemplates', 'map': 'SELECT MapId FROM MapPositions', 'monster': 'SELECT Id FROM MonsterTemplates',
          'item': 'SELECT Id FROM ItemTemplates', 'spell': 'SELECT Id FROM SpellTemplates'}
GONE = {'npc': 'Characters', 'map': 'Maps', 'monster': 'Monsters', 'item': 'Items', 'spell': 'Spells'}


def known(imported):
    """{kind: every id there is}, and {kind: the ones only an earlier client had}."""
    ids = {}
    with tempfile.TemporaryDirectory() as directory:
        with zipfile.ZipFile(imported / 'world.zip') as archive:
            world = archive.extract('world.db', directory)
        with closing(sqlite3.connect(world)) as db:
            for kind, query in TABLES.items():
                ids[kind] = {int(row[0]) for row in db.execute(query)}
    book, = imported.glob('quests_*.json')
    book = json.loads(book.read_bytes())
    ids['quest'], ids['objective'] = {int(key) for key in book['quests']}, {int(key) for key in book['objectives']}
    summary = imported / 'import.json'
    gone = json.loads(summary.read_bytes()).get('gone', {}) if summary.is_file() else {}
    return ids, {kind: set(gone.get(name, ())) for kind, name in GONE.items()}


def named(value, field=''):
    """Every (kind, id) a value names. Below 1 there is none, or one of the server's own."""
    if isinstance(value, dict):
        for name, inner in value.items():
            yield from named(inner, name)
    elif isinstance(value, list):
        for inner in value:
            yield from named(inner, field)
    elif isinstance(value, int) and not isinstance(value, bool) and value > 0 and field in KIND:
        yield KIND[field], value


def read(path):
    return json.loads(re.sub(r'(?m)^\s*//.*$', '', path.read_text(encoding='utf-8-sig')))


def missing(content, ids, gone):
    """{(kind, id): (why, the files that name it)}"""
    found = defaultdict(set)
    for path in sorted(content.rglob('*.json')):
        name = path.relative_to(content).as_posix()
        for kind, number in named(read(path)):
            if (name, kind) not in OTHERWISE and (number not in ids[kind] or number in gone.get(kind, ())):
                found[kind, number].add(name)
    return {key: ('only in an earlier client' if key[1] in gone.get(key[0], ()) else 'unknown', sorted(files)) for key, files in sorted(found.items())}


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--imported', type=Path, required=True, metavar='FOLDER')
    parser.add_argument('--content', type=Path, default=Path(__file__).resolve().parents[2] / 'content', metavar='FOLDER')
    arguments = parser.parse_args()
    lines = missing(arguments.content, *known(arguments.imported))
    for (kind, number), (why, files) in lines.items():
        print(f'{kind} {number}: {why} ({", ".join(files)})')
    print(f'{len(lines)} id(s) of content/ are not in the client.')
    return 1 if lines else 0


if __name__ == '__main__':
    sys.exit(main())
