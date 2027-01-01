# Architecture

**English** · [Português (Brasil)](../pt-BR/architecture.md)

> This is the target design. The [roadmap](roadmap.md) says which parts exist.

## Programs

| Program | Runs on | What it does |
|---|---|---|
| Server | Linux, Windows | The game: login, world, combat, quests, market |
| Account site | Linux, Windows | Registration, password change and recovery, over HTTPS |
| Importer | Linux, Windows | Reads a client and builds the data for that version |
| Launcher | Windows | Copies the player's game and opens it on a server |

The launcher is a separate program. It never contains the game.

## Data

| Data | Where it lives | In the repository? |
|---|---|---|
| Accounts, characters, items, guilds, market | MariaDB | Only the schema and its migrations |
| Maps, monsters, items, spells, texts | Read-only files built by the importer | No |
| Quests, dialogues, spawns and corrections written by us | `content/`, by numeric ID | Yes |

Keeping the world out of MariaDB means that a client update never touches the players' data, and that a backup holds
only what cannot be rebuilt.

Queries are written once, in SQLite's words. `Database/SqlConnection` runs them on a SQLite file as they are, and
`MariaDbTranslator` puts them in MariaDB's words; what it cannot say the same way it refuses. Writers take turns in both, so
what a transaction read is still true when it writes. The tests run on the two.

## The client's version

Vulbis is made for [one version of the client](client.md) and stays on it. That version is a *profile*: its messages, its
imported data and the description of its files in `client.json`. The game rules only know messages by name, never which
profile is active, so that a change of version, when the project decides on one, does not reach them.

## Connecting to a server

A server owner shares one address. The launcher asks the server for its name, client version and ports, checks
that the player's client matches, and saves it. The address is in its settings, never on its first screen.

## Bots

Bots are an optional module. With it off, nothing of it is loaded. One file sets how many there are, when they play,
the languages they speak, and whether they trade, join groups and enter dungeons. The [simulated market](market.md) is another.

## Hosting

- The server runs under its own user, as a systemd service that restarts on failure and shuts down cleanly.
- Only the game ports and the HTTPS site are public. The control panel and MariaDB listen on the machine itself.
- Passwords are stored with a slow, salted hash. Login and registration limit repeated attempts.
- No account has a default password, and none is an administrator until the owner makes it one.
