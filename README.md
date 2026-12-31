# Vulbis

**English** · [Português (Brasil)](README.pt-BR.md)

Vulbis is a free, open-source server emulator for Dofus 3 (Unity), written in C# on .NET 10.

> **Status: in development.** The server runs on Linux and a game client connects to it, but the importer still needs the data of
> an earlier version to start from. The [roadmap](docs/en/roadmap.md) says what is done.

## Goals

- **Native on Linux.** One program, one systemd service, no containers required.
- **MariaDB** for accounts, characters and the market.
- **Simple to connect.** The client setup asks for the server's address and nothing else.
- **Optional bots.** A populated world that can be switched off, or tuned, in one file.
- **Ready for client updates.** The game data is imported from the client you already have.

## What is not here

This repository holds no game client, artwork, text, extracted data or network captures. You need your own copy of
the client, and the importer builds the data on your machine.

Vulbis is an independent community project. It is not affiliated with, endorsed by or supported by Ankama. Dofus is a
trademark of its owner.

## Documentation

- [Playing on a server](docs/en/playing.md)
- [Installing on Linux](docs/en/installation.md)
- [Game data and updates](docs/en/importing.md)
- [Bots](docs/en/bots.md)
- [Building and testing](docs/en/building.md)
- [Roadmap](docs/en/roadmap.md)
- [Architecture](docs/en/architecture.md)
- [Contributing](CONTRIBUTING.md)
- [Security](SECURITY.md)

## Licence

[GPL-3.0](LICENSE). You may run, change and share Vulbis. Whoever distributes it, changed or not, passes on the source
under the same licence.

## Credits

Vulbis builds on the work listed in [NOTICE](NOTICE.md), starting with JondoEmu (MIT).
