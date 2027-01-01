# The version of the game

**English** · [Português (Brasil)](../pt-BR/client.md)

Vulbis is made for **one** version of the game, 3.8.4.9, and stays on it. The official game changes every few weeks, and
each change gives new names to the messages a client exchanges with its server. Following it would take the time that goes
into making the world work.

[`client.json`](../../client.json) says which version it is and what its files are: 33 parts, each with its size and
SHA-256. It holds no file of the game, only what is needed to recognise one.

## Keep it

The official updater replaces the game when a new version comes out, so keep a copy while you have this one:

```bash
python tools/client.py keep "C:/path/to/client" "D:/games/client-3.8.4.9"
```

It copies 12.7 GB, leaves out mods, logs and the updater's own files, and only finishes if the copy is whole and unchanged.
Keep a second one on another disk. To check a copy at any time:

```bash
python tools/client.py check "D:/games/client-3.8.4.9"
```

The launcher does the same for each player: it plays on its own copy, which the updater does not reach.

**This project provides no client.** Vulbis is the server and what runs around it. It does not distribute the game, does
not say where to get it, and the launcher does not download it: each player points the launcher at a copy they already
have. Neither the repository nor its releases may hold any of the game's files.

## A launcher that knows your server

Put a file named `vulbis.json` beside `VulbisLauncher.exe` before giving it to your players:

```json
{ "server": "play.example.org" }
```

The launcher connects to it by itself. A player can still change the address in the settings.

## Changing to another version

It is a decision of the project, not something that happens on the day the game is updated. It takes, in order: the
messages of the new version identified, as a profile in `src/Vulbis.Protocol*`; its data imported and `content/` checked;
and `client.json` written again with `tools/client.py describe`. A test fails while the messages and `client.json` do not
name the same version.
