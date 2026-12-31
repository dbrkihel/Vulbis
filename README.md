<picture>
  <source media="(prefers-color-scheme: dark)" srcset="brand/banner/vulbis-header.png">
  <img alt="Vulbis" src="brand/banner/vulbis-header-claro.png">
</picture>

# Vulbis

**English** · [Português (Brasil)](README.pt-BR.md)

Vulbis is a free, open-source server emulator for Dofus 3 (Unity), written in C# on .NET 10.

> **Status: in development.** The server runs on Linux, builds its data from a client alone, and the game connects to it.
> The [roadmap](docs/en/roadmap.md) says what is done.

## Goals

- **Native on Linux.** One program, one systemd service, no containers required.
- **MariaDB** for accounts, characters and the market.
- **Simple to connect.** The launcher prepares the game by itself. The player types an account and presses Play.
- **Optional bots.** A populated world that can be switched off, or tuned, in one file.
- **One version of the game.** Vulbis stays on client 3.8.4.9, so the work goes into the world and not into chasing updates.

## What is not here

This project is the server. It provides no game client and no way to get one, and this repository holds no artwork, text,
extracted data or network captures of the game. You need your own copy of the client, and the importer builds the data on
your machine.

Vulbis is an independent community project. It is not affiliated with, endorsed by or supported by Ankama. Dofus is a
trademark of its owner.

## Documentation

- [Playing on a server](docs/en/playing.md)
- [Installing on Linux](docs/en/installation.md)
- [Hosting: domain, HTTPS and playing from home](docs/en/hosting.md)
- [The version of the game](docs/en/client.md)
- [Game data](docs/en/importing.md)
- [Bots](docs/en/bots.md)
- [Simulated market](docs/en/market.md)
- [Building and testing](docs/en/building.md)
- [Roadmap](docs/en/roadmap.md)
- [Architecture](docs/en/architecture.md)
- [Contributing](CONTRIBUTING.md): issues and pull requests, step by step
- [Development guidelines](docs/en/guidelines.md)
- [Security](SECURITY.md)

## Licence

[GPL-3.0](LICENSE). You may run, change and share Vulbis. Whoever distributes it, changed or not, passes on the source
under the same licence.

The licence covers the code, not the visual identity: the Vulbis name, logo, icons and banners are
[reserved](brand/LICENSE.md). A server or a version of your own needs a name and a logo of its own.

## Credits

Vulbis builds on the work listed in [NOTICE](NOTICE.md), starting with JondoEmu (MIT).
