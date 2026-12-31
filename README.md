<picture>
  <source media="(prefers-color-scheme: dark)" srcset="brand/banner/vulbis-header.png">
  <img alt="Vulbis" src="brand/banner/vulbis-header-claro.png">
</picture>

# Vulbis

**English** · [Português (Brasil)](README.pt-BR.md)

Vulbis is a free, open-source server emulator for Dofus 3 (Unity), written in C# on .NET 10.

> **Status: in development.** The server runs on Linux and the game connects to it, but the importer still needs an earlier
> data folder to start from. The [roadmap](docs/en/roadmap.md) says what is done.

## Goals

- **Native on Linux.** One program, one systemd service, no containers required.
- **MariaDB** for accounts, characters and the market.
- **Simple to connect.** The launcher prepares the game by itself. The player types an account and presses Play.
- **Optional bots.** A populated world that can be switched off, or tuned, in one file.
- **One version of the game.** Vulbis stays on client 3.8.4.9, so the work goes into the world and not into chasing updates.

## What is not here

This repository holds no game client, artwork, text, extracted data or network captures. You need your own copy of
the client, and the importer builds the data on your machine.

Vulbis is an independent community project. It is not affiliated with, endorsed by or supported by Ankama. Dofus is a
trademark of its owner.

## Documentation

- [Playing on a server](docs/en/playing.md)
- [Installing on Linux](docs/en/installation.md)
- [Hosting: domain, HTTPS and playing from home](docs/en/hosting.md)
- [The version of the game](docs/en/client.md)
- [Game data](docs/en/importing.md)
- [Bots](docs/en/bots.md)
- [Building and testing](docs/en/building.md)
- [Roadmap](docs/en/roadmap.md)
- [Architecture](docs/en/architecture.md)
- [Contributing](CONTRIBUTING.md): issues and pull requests, step by step
- [Development guidelines](docs/en/guidelines.md)
- [Security](SECURITY.md)

## Licence

[GPL-3.0](LICENSE). You may run, change and share Vulbis. Whoever distributes it, changed or not, passes on the source
under the same licence.

## Credits

Vulbis builds on the work listed in [NOTICE](NOTICE.md), starting with JondoEmu (MIT).
