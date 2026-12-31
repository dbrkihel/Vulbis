# Roadmap

**English** · [Português (Brasil)](../pt-BR/roadmap.md)

Each stage ends with something that can be used and checked. A stage starts when the one before it is done.

## 1. Clean base
- [x] Choose the licence.
- [x] Bring over the Dofus 3 server only: no Wakfu, no Dofus 2, no private history.
- [x] Remove every extracted file, and every passage of game or guide text quoted in `content/`.
- [x] A check that refuses game files, captures and secrets before they are committed.

**Done when** the server compiles from a clean copy and the check passes.

## 2. Native Linux server
- [x] Server without a graphical interface.
- [x] Public address in the configuration, with no fixed `127.0.0.1`.
- [x] Installation script, systemd service, update and backup.
- [x] Domain, HTTPS and the chat's certificate with one command, renewed with nobody disconnected.
- [ ] A client on another computer plays on it.

**Done when** a machine with a fresh Linux runs it, survives a restart, and a client on another computer plays on it.

## 3. Client and launcher
- [x] One fixed version of the client, described in `client.json`, with a tool that keeps and checks a copy.
- [x] Launcher that prepares its own copy of the game and opens it on a server, with the settings out of the way.
- [x] Clear error messages, in English and Brazilian Portuguese.
- [ ] Installer and signature, so that Windows does not warn about it.
- [ ] A way to stop the error reports the client sends to its maker.

**Done when** a person who has never seen the project connects without help.

## 4. Importer
- [x] Import a new version of the client over the data of an earlier one.
- [x] Report of differences between two versions.
- [x] Check of `content/` against the imported data.
- [x] Put new data in a server without touching its players.
- [x] Everything a client holds is read from it again on every import.
- [x] What no client says, worked out by rules or written in `content/`, so that a client alone is enough.
- [ ] Play through a server made this way, and correct what the rules got wrong.

**Done when** a server starts from an empty data folder and a client, with nothing copied by hand.

## 5. MariaDB
Of the 162 tables of the server, 30 are the game's, which only the importer changes, and 132 belong to accounts and
characters. In the queries we could classify, only two migrations use both. The plan is to split them first: the game's stay in a
local file, and only the players' go to MariaDB.

- [ ] Game data and players in separate databases.
- [ ] Schema and versioned migrations.
- [ ] Accounts, characters and market moved, with one transaction per operation.
- [ ] Tool that converts an existing SQLite server.

**Done when** the tests pass on MariaDB and a converted server loses no item, kama or character.

## 6. Accounts
- [ ] Site for registration, password change and recovery, in English and Brazilian Portuguese.
- [ ] Limits on attempts, invitations as an option, and a record of administrator actions.

**Done when** an outside security review finds nothing serious open.

## 7. Bots
- [x] Separate module, off by default.
- [x] Documented settings, in the server's own file.

**Done when** the server behaves the same with the module off or absent.

## 8. Opening to the public
- [ ] Wiki in English and Brazilian Portuguese.
- [x] Visual identity.
- [ ] Automatic build and tests on Linux and Windows.
- [ ] Review of everything the repository contains, history included.
