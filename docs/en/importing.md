# Game data and updates of the game

**English** · [Português (Brasil)](../pt-BR/importing.md)

The server needs the game's own data: maps, items, monsters, spells, quests. This repository does not have it and never
will. The importer reads it from the client you installed, on your computer.

> **What is missing.** The importer still starts from the data of an earlier version. It cannot make a first
> `imported/` folder from nothing: part of that data is not in the client's tables, or is not read yet.

## Import a new version of the client

You need Python 3.11 or newer and about 2 GB free. The client is only read.

```bash
cd tools/importer
python -m venv .venv
.venv/bin/pip install -r requirements.txt        # on Windows: .venv\Scripts\pip
.venv/bin/python importer.py --client /path/to/client --from /path/to/imported --output /path/to/new
```

It takes some minutes. `changes.md`, in the new folder, tells how many items, monsters, maps and so on are new, changed or
no longer in the client. If the new client seems to lack much of what the earlier one had, the import stops: the game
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

Do not update the server's data on the day the game changes. Each version of the client also gives new names to every
message it exchanges with the server, and a client of a version the server does not speak cannot come in. The order is:

1. Players keep the version they have: the launcher works on its own copy, which the official updater does not reach.
2. The messages of the new version are identified and become a profile in `src/Vulbis.Protocol*`. This is a
   developer's work.
3. The data is imported, `content/` is checked, and the server and its data are updated together.
