<picture>
  <source media="(prefers-color-scheme: dark)" srcset="brand/banner/vulbis-header.png">
  <img alt="Vulbis" src="brand/banner/vulbis-header-claro.png">
</picture>

# Vulbis

**English** · [Português (Brasil)](README.pt-BR.md)

Vulbis is an open-source game server emulator written in C# and .NET 10. Join a community server with the Windows launcher or host your own world on Linux. The supported client version is **3.8.4.9**.

The project is in development. The [roadmap](docs/en/roadmap.md) tracks what's available and what still needs testing.

## Start here

- **Play.** Ask the server operator for the launcher and server address, then follow the [Windows player guide](docs/en/playing.md).
- **Host.** [Build the Linux package and set up a server](https://github.com/dbrkihel/Vulbis/wiki/English#host-a-server) with MariaDB and data imported from your own client.
- **Contribute.** Report bugs, improve the guides or build the project locally. [Contributing guide](CONTRIBUTING.md)

[Browse the English wiki](https://github.com/dbrkihel/Vulbis/wiki/English) · [Wiki em português](https://github.com/dbrkihel/Vulbis/wiki)

## Goals

- **Native on Linux.** One program, one systemd service, no containers required.
- **MariaDB** for accounts, characters and the market.
- **Simple to connect.** The launcher prepares the game by itself. The player types an account and presses Play.
- **Optional bots.** A populated world that can be switched off, or tuned, in one file.
- **One version of the game.** Vulbis stays on client 3.8.4.9, so the work goes into the world and not into chasing updates.

## Client and game data

Use your own copy of the compatible client. The launcher prepares a separate copy, and the importer builds the server's world data locally. Vulbis distributes its own code and project content.

Vulbis is an independent community project. The original client and game assets belong to their respective owners.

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
