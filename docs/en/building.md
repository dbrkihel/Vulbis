# Building and testing

**English** · [Português (Brasil)](../pt-BR/building.md)

## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- Python 3, for the repository check
- 8 GB of memory

## Build

```bash
dotnet build Vulbis.slnx
```

One executable for a Linux server, which needs no .NET installed:

```bash
dotnet publish src/Vulbis.Server -c Release -r linux-x64 --self-contained true
```

It is left in `artifacts/publish/Vulbis.Server/release_linux-x64/`. The players' launcher, from any system:

```bash
dotnet publish src/Vulbis.Launcher -c Release -r win-x64
```

## Test

```bash
dotnet test Vulbis.slnx --filter "Needs!=ImportedData"
```

Tests marked `Needs=ImportedData` read the data of a client. With that data in `imported/`, run them too by leaving
the filter out.

## Before a commit

```bash
python3 tools/check_repository.py
```

It refuses game files, captures, secrets and quoted game text. To run it on every commit:

```bash
git config core.hooksPath tools/hooks
```

## Folders

| Folder | What it holds |
|---|---|
| `src/Vulbis.Server` | The server: network, handlers of each message, rules |
| `src/Vulbis.Launcher` | What a player opens to connect to a server |
| `src/Vulbis.LauncherProtocol` | The service a client looks for on its own computer |
| `src/Vulbis.World` | Reads `content/` and the world's data |
| `src/Vulbis.Protocol*` | The game's messages, by name, and each client version's wire format |
| `src/Vulbis.ProtocolGenerator` | Writes the code that converts between the two, during the build |
| `src/Vulbis.Contract` | What a mod may use |
| `mods/` | Optional modules |
| `content/` | Quests, dialogues, spawns and corrections, by numeric ID |
| `client.json` | The [one version of the client](client.md) Vulbis is made for |
| `brand/` | The visual identity |
| `deploy/` | What is installed on a Linux server |
| `tools/` | The importer, and checks of the client and of this repository |
| `tests/` | Tests |

## Known gaps

- The messages of client 3.8.4.9 have few tests of their own. The ones Vulbis inherited checked the wire names of
  older clients and were left out.
