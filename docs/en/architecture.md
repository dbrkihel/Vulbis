# Architecture

**English** · [Português (Brasil)](../pt-BR/architecture.md)

> This is the target design. The [roadmap](roadmap.md) says which parts exist. Today the players' data is in SQLite.

## Programs

| Program | Runs on | What it does |
|---|---|---|
| Server | Linux, Windows | The game: login, world, combat, quests, market |
| Account site | Linux, Windows | Registration, password change and recovery, over HTTPS |
| Importer | Linux, Windows | Reads a client and builds the data for that version |
| Client setup | Windows | Points an existing client at a server |

The client setup is a separate program. It never contains the game.

## Data

| Data | Where it lives | In the repository? |
|---|---|---|
| Accounts, characters, items, guilds, market | MariaDB | Only the schema and its migrations |
| Maps, monsters, items, spells, texts | Read-only files built by the importer | No |
| Quests, dialogues, spawns and corrections written by us | `content/`, by numeric ID | Yes |

Keeping the world out of MariaDB means that a client update never touches the players' data, and that a backup holds
only what cannot be rebuilt.

## Client versions

Each supported client version is a *profile*: its messages and its imported data. The game rules do not know which
profile is active.

When the client is updated:

1. The importer reads the new client and builds a new profile beside the old one.
2. It reports what was added, removed and changed.
3. It checks `content/` against the new data and lists every ID that no longer exists.
4. The tests run on the new profile. The server only switches when they pass.

Data is expected to import on its own. Message names can change between versions and may need manual matching. A new
game mechanic always needs new code. A server stays on its profile, and so do its players, until the owner switches.

## Connecting to a server

A server owner shares one address. The client setup asks the server for its name, client version and ports, checks
that the player's client matches, and saves it. A player can keep several servers and choose between them.

## Bots

Bots are an optional module. With it off, nothing of it is loaded. One file sets how many there are, when they play,
the languages they speak, and whether they trade, join groups and enter dungeons.

## Hosting

- The server runs under its own user, as a systemd service that restarts on failure and shuts down cleanly.
- Only the game ports and the HTTPS site are public. The control panel and MariaDB listen on the machine itself.
- Passwords are stored with a slow, salted hash. Login and registration limit repeated attempts.
- No account has a default password, and none is an administrator until the owner makes it one.
