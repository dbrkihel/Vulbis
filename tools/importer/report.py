"""What an import changed, for whoever has to decide whether to install it."""
import json
import sqlite3
import tempfile
import zipfile
from contextlib import closing
from dataclasses import dataclass, field
from pathlib import Path

# How many ids are written before the rest is only counted.
SHOWN = 40
# What a player notices first.
NAMED = {'ItemTemplates': 'Items', 'MonsterTemplates': 'Monsters', 'NpcTemplates': 'Characters', 'SpellTemplates': 'Spells',
         'Recipes': 'Recipes', 'MapTemplates': 'Maps', 'SubAreaTemplates': 'Subareas', 'Translations': 'Texts'}


@dataclass
class Change:
    name: str
    added: list = field(default_factory=list)
    changed: list = field(default_factory=list)

    @property
    def touched(self):
        return [self.name] if self.added or self.changed else []


def quoted(name):
    return '"' + name.replace('"', '""') + '"'


def table_change(db, table):
    columns = [row for row in db.execute(f'PRAGMA main.table_info({quoted(table)})')]
    known = {row[1] for row in db.execute(f'PRAGMA old.table_info({quoted(table)})')}
    keys = [row[1] for row in sorted(columns, key=lambda row: row[5]) if row[5]]
    if not keys:
        return None
    match = ' AND '.join(f'n.{quoted(key)} IS o.{quoted(key)}' for key in keys)
    differ = ' OR '.join([f'n.{quoted(row[1])} IS NOT o.{quoted(row[1])}' for row in columns if row[1] in known and row[1] not in keys] or ['0'])
    first = f'n.{quoted(keys[0])}'
    return Change(table,
                  [row[0] for row in db.execute(f'SELECT {first} FROM main.{quoted(table)} n WHERE NOT EXISTS '
                                                f'(SELECT 1 FROM old.{quoted(table)} o WHERE {match}) ORDER BY 1')],
                  [row[0] for row in db.execute(f'SELECT {first} FROM main.{quoted(table)} n JOIN old.{quoted(table)} o ON {match} '
                                                f'WHERE {differ} ORDER BY 1')])


def content(path):
    """What a file says: two layouts of the same JSON are not a change."""
    return json.loads(path.read_text(encoding='utf-8-sig')) if path.suffix == '.json' else path.read_bytes()


def compare(before, after, previous, data):
    """Every table and file that is not as it was."""
    with closing(sqlite3.connect(after)) as db:
        db.execute('ATTACH DATABASE ? AS old', (str(before),))
        tables = [row[0] for row in db.execute("SELECT name FROM main.sqlite_master WHERE type = 'table' AND name IN (SELECT name FROM old.sqlite_master) ORDER BY name")]
        changes = [change for change in (table_change(db, table) for table in tables) if change]
    for path in sorted(data.rglob('*')):
        name = path.relative_to(data).as_posix()
        if not path.is_file() or name in ('world.zip', 'import.json', 'changes.md'):
            continue
        old = previous / name
        if not old.is_file():
            changes.append(Change(name, added=['new file']))
        elif content(old) != content(path):
            changes.append(Change(name, changed=['file']))
    return changes


def dropped(before, tables):
    """{what: (ids the new client no longer has, rows there were)}. They stay in the world: a character may have one."""
    sources = {'ItemTemplates': 'items', 'MonsterTemplates': 'monsters', 'NpcTemplates': 'npcs', 'SpellTemplates': 'spells', 'MapTemplates': 'mapsinformation'}
    result = {}
    with closing(sqlite3.connect(before)) as db:
        for table, name in sources.items():
            old = {int(row[0]) for row in db.execute(f'SELECT Id FROM {table}')}
            result[NAMED[table]] = (sorted(old - {int(key) for key in tables(name)}), len(old))
    return result


def against(previous, data, tables):
    """(what is not as it was in the folder in use, what the client has no more)."""
    with tempfile.TemporaryDirectory() as directory:
        worlds = []
        for name, folder in (('before', previous), ('after', data)):
            with zipfile.ZipFile(folder / 'world.zip') as archive:
                worlds.append(Path(archive.extract('world.db', Path(directory) / name)))
        return compare(*worlds, previous, data), dropped(worlds[0], tables)


def listed(ids):
    return ', '.join(map(str, ids[:SHOWN])) + (f' and {len(ids) - SHOWN} more' if len(ids) > SHOWN else '')


def text(version, changes, gone):
    lines = [f'# Client {version}', '', '| What | New | Changed | No longer in the client |', '|---|---:|---:|---:|']
    by_name = {change.name: change for change in changes}
    for table, name in NAMED.items():
        change = by_name.get(table, Change(table))
        lines.append(f'| {name} | {len(change.added)} | {len(change.changed)} | {len(gone[name][0]) if name in gone else ""} |')
    lines += ['', 'What is no longer in the client stays in the server: a character may hold it.', '']
    for table, name in NAMED.items():
        change = by_name.get(table)
        if change and change.added and table != 'Translations':
            lines += [f'- New {name.lower()}: {listed(change.added)}']
    other = [change for change in changes if change.name not in NAMED and change.touched]
    if other:
        lines += ['', '## Other tables and files', '']
        lines += [f'- `{change.name}`: ' + ('new' if change.added == ['new file'] else 'changed' if change.changed == ['file']
                                           else f'{len(change.added)} new, {len(change.changed)} changed') for change in other]
    return '\n'.join(lines) + '\n'
