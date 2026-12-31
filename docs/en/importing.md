# Game data

**English** · [Português (Brasil)](../pt-BR/importing.md)

The server needs the game's own data: maps, items, monsters, spells, quests. This repository does not have it and never
will. The importer reads it from the client you installed, on your computer.

## Where each thing comes from

| What | Where it comes from | Who changes it |
|---|---|---|
| Items, monsters, spells, quests, maps and more than 40 catalogues | The client, read again on every import | The importer |
| Which character says what, what a quest step asks for, what some shops sell, corrections | `content/`, the **rules written by hand** | Anybody, in a pull request |
| Where most characters, harvests and dungeon fights are, and how equipment looks | Worked out by rules from the client's maps, drawings and quests | The rules in the importer |

The rules in `content/` go by number only: "in quest 1915, step 3, talk to character 4100". They never quote the game, so
they can be public. An import does not write them; it only checks that what they name still exists.

A client alone is enough: nothing is copied from an earlier folder. What the rules work out is close to the original game,
not identical. Some characters that only decorate a map are missing, and a passage may leave you a few steps from the door.
To correct one, write it in `content/`, which wins over the rules.

## Import

You need Python 3.11 or newer and about 2 GB free. The client is only read.

```bash
cd tools/importer
python -m venv .venv
.venv/bin/pip install -r requirements.txt        # on Windows: .venv\Scripts\pip
.venv/bin/python importer.py --client /path/to/client --output /path/to/new
```

It takes some minutes, and only accepts the [version Vulbis is made for](client.md). To import again, add
`--from /path/to/imported` with the folder in use: `changes.md`, in the new folder, then tells how many items, monsters,
maps and so on are new, changed or gone. If much of what the folder had is missing, the import stops: the game probably
changed the form of a table, and the importer has to learn it.

## Check the rules written by hand

```bash
.venv/bin/python check_content.py --imported /path/to/new
```

It lists what the files in `content/` name and the client does not have: a quest, a character, a map.

## Put it in the server

Copy the new folder to the server. Then:

```bash
sudo systemctl start vulbis-backup.service
sudo systemctl stop vulbis
sudo vulbis data /path/to/new
sudo systemctl start vulbis
```

Accounts, characters and the market are not touched, and an item the client dropped stays with whoever has it. If
something in the new data is not understood, nothing changes. The earlier folder stays beside the new one, as
`imported.previous`.

## When the game is updated

Nothing changes on the server: it stays on [its version](client.md), and so do its players.
