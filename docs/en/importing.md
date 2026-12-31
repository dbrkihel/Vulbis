# Game data

**English** · [Português (Brasil)](../pt-BR/importing.md)

The server needs the game's own data: maps, items, monsters, spells, quests. This repository does not have it and never
will. The importer reads it from the client you installed, on your computer.

## Where each thing comes from

| What | Where it comes from | Who changes it |
|---|---|---|
| Items, monsters, spells, quests, maps and more than 40 catalogues | The client, read again on every import | The importer |
| Which character says what, where it stands, what a quest step asks for, corrections | `content/`, the **rules written by hand** | Anybody, in a pull request |
| Where some characters, shops and harvests are, and what some pieces of equipment look like | Notes taken from the game while it was played. No client file has them | Still inside `imported/`, below |

The rules in `content/` go by number only: "in quest 1915, step 3, talk to character 4100". They never quote the game, so
they can be public. An import does not write them; it only checks that what they name still exists.

> **What is missing.** The importer still starts from an earlier `imported/` folder, because of the third row: about 25
> files that are in no client. It reads everything else again, and copies those as they are. A first folder cannot be made
> from nothing yet.

## Import

You need Python 3.11 or newer and about 2 GB free. The client is only read.

```bash
cd tools/importer
python -m venv .venv
.venv/bin/pip install -r requirements.txt        # on Windows: .venv\Scripts\pip
.venv/bin/python importer.py --client /path/to/client --from /path/to/imported --output /path/to/new
```

It takes some minutes. `changes.md`, in the new folder, tells how many items, monsters, maps and so on are new, changed or
no longer in the client. It only takes the [version Vulbis is made for](client.md). If the new client seems to lack much of what the earlier one had, the import stops: the game
probably changed the form of a table, and the importer has to learn it.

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
