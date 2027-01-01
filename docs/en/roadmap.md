# Roadmap

**English** · [Português (Brasil)](../pt-BR/roadmap.md)

This roadmap tracks what is available in the public repository and what still needs validation. Use the [English wiki](https://github.com/dbrkihel/Vulbis/wiki/English) to get started.

## 1. Clean base
- [x] Choose the licence.
- [x] Prepare the public codebase with the server and the client profile maintained by the project.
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
What the game is stays in a local file, `world.db`, that the server only reads. The accounts and what the players have are in
MariaDB.

- [x] Game data and players in separate databases.
- [x] The tables made and brought up to date by the server itself.
- [x] Accounts, characters and market moved, with one transaction per operation.
- [x] Command that moves an existing SQLite server and compares every value.

**Done when** the tests pass on MariaDB and a converted server loses no item, kama or character.

## 6. Accounts
- [x] Create accounts and assign roles from the operator command line.
- [x] Support optional registration through the launcher, closed by default.
- [x] Limit sign-in attempts.
- [ ] Evaluate invitations and account recovery improvements.

**Done when** an external security review has validated the account flows.

## 7. Bots
- [x] Separate module, off by default.
- [x] Documented settings, in the server's own file.

**Done when** the server behaves the same with the module off or absent.

## 8. Documentation and public project
- [x] Publish the repository after reviewing its contents and history.
- [x] Publish the [Brazilian Portuguese wiki](https://github.com/dbrkihel/Vulbis/wiki) and the [English quickstart](https://github.com/dbrkihel/Vulbis/wiki/English).
- [x] Publish the visual identity.
- [x] Run automated builds and tests on Linux.
- [ ] Add a Windows CI job.
- [ ] Expand the English step-by-step wiki guides.
