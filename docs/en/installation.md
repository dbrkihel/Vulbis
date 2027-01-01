# Installing on Linux

**English** · [Português (Brasil)](../pt-BR/installation.md)

Vulbis runs as a systemd service, with no container and no .NET to install. It is tested on Debian 13 and Ubuntu 24.04, on
64-bit Intel and AMD machines.

> The game data is not in the package. You need an `imported/` folder: see [Game data](importing.md). Without it the
> installation finishes, but the server has no world to open.

## Requirements

- A Linux with systemd, and an account with `sudo`
- 2 GB of memory: the server uses about 900 MB, and more while it starts
- 5 GB of disk, most of it for the backups

## Install

Build the package on any Linux with the [.NET 10 SDK](building.md):

```bash
tools/package.sh
```

Copy `artifacts/vulbis-linux-x64.tar.gz` to the server, and there:

```bash
tar -xzf vulbis-linux-x64.tar.gz
cd vulbis
sudo ./install.sh --address play.example.org
```

It installs [MariaDB](https://mariadb.org) if the machine has none, and makes two databases and a user for the server.
There is no password to choose or keep: over the machine's own socket, MariaDB knows the server by its system account.

`--address` is the name or the IP address the players use. Without it the server only answers its own machine.

Then create the first administrator. No account exists before this one:

```bash
sudo vulbis account create yourname --admin
```

## Ports

| Port | For | Open it to players |
|---|---|---|
| 5555 | Sign-in and server list | Yes |
| 5556 | The game | Yes |
| 6337 | Chat | Yes |
| 80, 443 | HTTPS for the API, once you have a domain | Yes |
| 8888 | The API without HTTPS | Only while there is no domain |
| 15881 | A launcher on the same machine | No: it never leaves the machine |

## Domain and HTTPS

Without this, passwords cross the internet in the clear and the game has no chat. One command sets up both, with nginx in
front of the API and a certificate the game trusts:

```bash
sudo ./https.sh play.example.org --email you@example.org
```

The certificate comes from Let's Encrypt and is renewed by itself, with nobody disconnected. The domain has to point at
the machine already, with port 80 open. If you have a certificate from somewhere else, give it instead, and again when it
is renewed:

```bash
sudo ./https.sh play.example.org --certificate fullchain.pem --key privkey.pem
```

[Hosting](hosting.md) goes from the domain to the firewall, and says what to do while there is no server to rent.

On a system without `apt`, set up your own proxy: HTTPS for the domain, forwarding to `127.0.0.1:8888`, with the header
`Host: 127.0.0.1:8888` and `X-Forwarded-For` **replaced** by the caller's address. Then
`sudo vulbis domain play.example.org CERTIFICATE KEY`, with files the user `vulbis` can read, and restart the server.

## Accounts

The owner creates them, with the command above. To let anybody create one from the launcher, set `"OpenRegistration":
true`.

## As the game has it

A new server follows the game: level 1, no kamas, no gift, at most 12 action points and 6 movement points, five
characters per account, no bonus. What the game does not have is there for whoever wants it, and off until turned on:

| Setting | What it adds |
|---|---|
| `VillageStalls` | Stalls beside Amakna Village's zaap with nearly every piece of equipment, at the price the client gives each |
| `HavenBagLottery` | The haven bag's machine draws equipment no item of the game matches |
| `StartingKamas`, `StartingScrollStats`, `StartingAdventurerSet` | What a new character starts with |
| `ExperienceBonusPercent`, `JobExperienceBonusPercent`, `DropBonusPercent`, `KamasBonusPercent` | More of each |

## Where things are

| Path | What it holds |
|---|---|
| `/opt/vulbis/current` | The version in use |
| `/var/lib/vulbis/config/server_settings.json` | Settings |
| MariaDB: `vulbis_accounts`, `vulbis_players` | The accounts, and all the players have |
| `/var/lib/vulbis/data` | `world.db`, the game itself, which the server only reads |
| `/var/lib/vulbis/imported` | Data built from a client |
| `/var/lib/vulbis/mods` | Optional modules, such as the [bots](bots.md) and the [simulated market](market.md) |
| `/var/backups/vulbis` | Backups |

After changing a setting: `sudo systemctl restart vulbis`. Once `vulbis module` has been used, each module's options are in
`/var/lib/vulbis/mods/config/<module>.json`.

The log speaks the language of `WindowLanguage`: `en` or `pt`. It keeps every line in
`/var/lib/vulbis/logs/emulator_console.log`.

## Day to day

```bash
systemctl status vulbis                          # is it running?
sudo vulbis log                                  # what is happening, live and in colour
sudo vulbis log --essential                      # only what matters: who comes in, modules, errors
sudo vulbis log --all                            # network packets and every lot of the market too
sudo vulbis modules                              # which modules are on
sudo vulbis module playerbots on                 # or off; then sudo systemctl restart vulbis
sudo vulbis account create friend                # a player's account
sudo vulbis account role friend moderator        # player, moderator, padawan, master or admin
sudo vulbis help
```

## Update

Unpack the new package and run `sudo ./install.sh`, with no options. It stops the server, copies the databases,
changes the version and starts again. If the new version does not start, the previous one and its databases come back.

A server from before MariaDB has its accounts and players moved there by this same command, and every value compared. Its
old files stay in `/var/lib/vulbis/data/sqlite-before-mariadb`: delete them once you have played on the new version.

## Another MariaDB

To keep the databases on another machine, or in a MariaDB of yours, make two empty databases there, with
`CHARACTER SET utf8mb4 COLLATE utf8mb4_nopad_bin`, and a user who can do everything in both. Then write in the settings:

```json
"Database": {
  "Server": "10.0.0.5", "Port": 3306, "User": "vulbis", "Password": "...",
  "AccountsDatabase": "vulbis_accounts", "PlayersDatabase": "vulbis_players"
}
```

MariaDB 10.11 or later. Two servers never share the same players' database. Without `Server`, the players are kept in two
SQLite files in `data/`, which is enough to develop or to try the server out.

## Backups

One is made every day around 5:00, checked, and the last seven are kept. It holds the accounts and the players. The world is
not in it: the server makes `world.db` again from `imported/` if the file is missing. To make one now:

```bash
sudo systemctl start vulbis-backup.service
```

They are on the same disk as the server: copy them to another machine too. To restore one:

```bash
sudo systemctl stop vulbis
sudo vulbis restore /var/backups/vulbis/DATE
sudo systemctl start vulbis
```
