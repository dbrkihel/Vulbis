"""tools/client.py on a small made-up folder; no client is needed."""
import tempfile
import unittest
from pathlib import Path

import client


class ClientTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.game = self.root / 'game'
        (self.game / client.STREAMING / 'Content/Map/Textures/1x').mkdir(parents=True)
        (self.game / client.STREAMING / 'Content/Map/Textures/4x').mkdir()
        (self.game / 'Dofus_Data/Managed').mkdir()
        self.write('Dofus.exe', 'program')
        self.write('manifest.cytrus', 'the updater')
        self.write(client.VERSION_FILE, 'Version=9.9\n')
        self.write('Dofus_Data/Managed/a.txt', 'a')
        self.write('Dofus_Data/Managed/b.txt', 'b')
        self.write(f'{client.STREAMING}/Content/Map/Textures/1x/one', '1')
        self.write(f'{client.STREAMING}/Content/Map/Textures/4x/large', '4')
        self.wanted = client.describe(self.game)

    def write(self, name, text):
        (self.game / name).write_text(text, encoding='utf-8')

    def test_only_the_game_is_described(self):
        self.assertEqual([(part['path'], part['files']) for part in self.wanted['parts']],
                         [('Dofus.exe', 1), ('Dofus_Data/Managed', 2), (f'{client.STREAMING}/Content/Map/Textures/1x', 1)])

    def test_a_kept_copy_is_whole_and_leaves_the_rest_out(self):
        self.write('doorstop.ini', 'a mod')
        client.keep(self.game, self.root / 'kept', self.wanted)
        self.assertEqual(client.differences(self.root / 'kept', self.wanted), [])
        self.assertEqual(sorted(path.name for path in (self.root / 'kept').iterdir()), ['Dofus.exe', 'Dofus_Data'])

    def test_a_changed_or_renamed_or_missing_file_names_its_part(self):
        self.write('Dofus_Data/Managed/a.txt', 'z')
        self.assertEqual(client.differences(self.game, self.wanted), ['Dofus_Data/Managed: not the original'])
        self.write('Dofus_Data/Managed/a.txt', 'a')
        (self.game / 'Dofus_Data/Managed/b.txt').rename(self.game / 'Dofus_Data/Managed/c.txt')
        (self.game / 'Dofus.exe').unlink()
        self.assertEqual(client.differences(self.game, self.wanted), ['Dofus.exe: missing', 'Dofus_Data/Managed: not the original'])

    def test_a_damaged_game_is_never_kept_as_good(self):
        self.write('Dofus.exe', 'changed')
        with self.assertRaisesRegex(ValueError, 'Dofus.exe: not the original'):
            client.keep(self.game, self.root / 'kept', self.wanted)
        self.assertFalse((self.root / 'kept').exists())

    def test_another_version_is_refused_by_its_number(self):
        self.write(client.VERSION_FILE, 'Version=10.0\n')
        self.assertEqual(client.differences(self.game, self.wanted), ['it is version 10.0, and Vulbis is made for 9.9'])


if __name__ == '__main__':
    unittest.main()
