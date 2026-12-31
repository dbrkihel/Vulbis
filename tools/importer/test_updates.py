"""What an update tells, on small worlds made here; no client is needed."""
import json
import sqlite3
import tempfile
import unittest
import zipfile
from contextlib import closing
from pathlib import Path

import check_content
import importer
import report

WORLD = """CREATE TABLE ItemTemplates (Id INTEGER PRIMARY KEY, NameId, Data);
    CREATE TABLE MonsterTemplates (Id INTEGER PRIMARY KEY); CREATE TABLE NpcTemplates (Id INTEGER PRIMARY KEY);
    CREATE TABLE SpellTemplates (Id INTEGER PRIMARY KEY); CREATE TABLE MapPositions (MapId INTEGER PRIMARY KEY);
    CREATE TABLE RecipeIngredients (Item INTEGER, Ingredient INTEGER, Quantity INTEGER, PRIMARY KEY (Item, Ingredient));
    INSERT INTO ItemTemplates VALUES (1, 10, 'a'), (2, 20, 'b'), (3, 30, NULL); INSERT INTO NpcTemplates VALUES (7), (8);
    INSERT INTO MapPositions VALUES (100); INSERT INTO RecipeIngredients VALUES (1, 2, 5), (1, 3, 5);"""


class UpdateTests(unittest.TestCase):
    def setUp(self):
        self.folder = tempfile.TemporaryDirectory()
        self.addCleanup(self.folder.cleanup)
        self.root = Path(self.folder.name)
        for name in ('old', 'new'):
            (self.root / name).mkdir()
            self.write(name, WORLD)

    def write(self, name, script):
        with closing(sqlite3.connect(self.root / f'{name}.db')) as db:
            db.executescript(script)

    def compare(self):
        changes = report.compare(self.root / 'old.db', self.root / 'new.db', self.root / 'old', self.root / 'new')
        return {change.name: (change.added, change.changed) for change in changes if change.touched}

    def test_the_same_client_changes_nothing(self):
        (self.root / 'old/sets.json').write_bytes(b'{"1": [2, 3]}\r\n')
        (self.root / 'new/sets.json').write_bytes(b'{"1":[2,3]}\n')
        self.assertEqual(self.compare(), {})

    def test_what_is_new_and_what_changed_are_told_apart(self):
        self.write('new', "INSERT INTO ItemTemplates VALUES (4, 40, 'd'); UPDATE ItemTemplates SET Data = 'c' WHERE Id = 3;"
                          'UPDATE RecipeIngredients SET Quantity = 6 WHERE Ingredient = 3')
        (self.root / 'old/sets.json').write_text('1')
        (self.root / 'new/sets.json').write_text('2')
        (self.root / 'new/halos.json').write_text('{}')
        self.assertEqual(self.compare(), {'ItemTemplates': ([4], [3]), 'RecipeIngredients': ([], [1]),
                                          'sets.json': ([], ['file']), 'halos.json': (['new file'], [])})

    def test_what_the_client_dropped_is_told(self):
        tables = dict(items={1: {}, 2: {}}, monsters={}, npcs={7: {}, 8: {}}, spells={}).__getitem__
        gone = report.dropped(self.root / 'old.db', tables, dict(map_info={'100': {}}))
        self.assertEqual((gone['Items'], gone['Characters'], gone['Maps']), (([3], 3), ([], 2), ([], 1)))
        self.assertIn('| Items | 0 | 0 | 1 |', report.text('9.9', [], gone))

    def test_a_rule_that_names_what_does_not_exist_is_found(self):
        with zipfile.ZipFile(self.root / 'new/world.zip', 'w') as archive:
            archive.write(self.root / 'new.db', 'world.db')
        (self.root / 'new/quests_1.json').write_text('{"quests": {"5": {}}, "objectives": {"50": {}}}')
        (self.root / 'new/import.json').write_text('{"gone": {"Characters": [8]}}')
        content = self.root / 'content'
        content.mkdir()
        rules = [dict(npc=7, map=100, startsQuest=5, completesAll=[50]), dict(npc=8, gives=[dict(item=2), dict(item=99)]), dict(npc=-3, cell=4)]
        (content / 'dialogues.json').write_text('// a note\n' + json.dumps(rules))
        self.assertEqual(check_content.missing(content, *check_content.known(self.root / 'new')),
                         {('item', 99): ('unknown', ['dialogues.json']), ('npc', 8): ('only in an earlier client', ['dialogues.json'])})

    def test_who_played_on_the_earlier_server_does_not_come_along(self):
        with closing(sqlite3.connect(self.root / 'new.db')) as db:
            db.executescript('CREATE TABLE Characters (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name); CREATE TABLE Guilds (Id INTEGER PRIMARY KEY);'
                             "INSERT INTO Characters VALUES (900, 'somebody'); INSERT INTO Guilds VALUES (1);")
            importer.leave_only_the_game(db)
            rows = {name: db.execute(f'SELECT COUNT(*) FROM {name}').fetchone()[0] for name in ('Characters', 'Guilds', 'ItemTemplates', 'NpcTemplates')}
            self.assertEqual(rows, dict(Characters=0, Guilds=0, ItemTemplates=3, NpcTemplates=2))
            # Nor does the count of the ids they had.
            self.assertEqual(db.execute("INSERT INTO Characters (Name) VALUES ('new') RETURNING Id").fetchone(), (1,))

    def test_the_client_says_its_version_and_its_editor(self):
        data = self.root / 'Dofus_Data'
        (data / 'StreamingAssets').mkdir(parents=True)
        (data / 'StreamingAssets/version').write_text('Version=3.9.1.2\nBuildDate=2027-02-01\n')
        (data / 'globalgamemanagers').write_bytes(b'\0\0\x166000.3.16f1\0\1\2')
        self.assertEqual(importer.client_version(self.root), ('3.9.1.2', '6000.3.16f1'))


if __name__ == '__main__':
    unittest.main()
