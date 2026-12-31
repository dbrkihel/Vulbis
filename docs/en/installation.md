# Installing on Linux

**English** · [Português (Brasil)](../pt-BR/installation.md)

Vulbis runs as a systemd service, with no container and no .NET to install. It is tested on Debian 13, on 64-bit Intel
and AMD machines.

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
| 8888 | HTTP API | Yes, or behind HTTPS as below |
| 15881 | A launcher on the same machine | No: it never leaves the machine |

## HTTPS for the API

Players send their password to the API, and port 8888 is plain HTTP. On the internet, put a reverse proxy with a
certificate in front of it and give its address:

```bash
sudo ./install.sh --address play.example.org --api-url https://play.example.org
```

With an `https://` address, port 8888 stays closed to the network. The proxy has to run on the same machine, forward to
`127.0.0.1:8888` and fill in `X-Forwarded-For`. On a server already installed, set `PublicApiUrl` in the settings.

## Certificate for the chat

The game only opens the chat on a certificate signed by a known authority, for the name in `--address`. Without one,
players have everything but the chat. With one from Let's Encrypt, copy it to where the service can read it, and again on
every renewal:

```bash
sudo install -o vulbis -g vulbis -m 0640 /etc/letsencrypt/live/play.example.org/{fullchain,privkey}.pem /var/lib/vulbis/config/
```

Then add to the settings and restart:

```json
"ChatCertificate": "/var/lib/vulbis/config/fullchain.pem",
"ChatCertificateKey": "/var/lib/vulbis/config/privkey.pem"
```

## Accounts

The owner creates them, with the command above. To let anybody create one from the launcher, set `"OpenRegistration":
true`.

## Where things are

| Path | What it holds |
|---|---|
| `/opt/vulbis/current` | The version in use |
| `/var/lib/vulbis/config/server_settings.json` | Settings |
| `/var/lib/vulbis/data` | Accounts, characters and the world |
| `/var/lib/vulbis/imported` | Data built from a client |
| `/var/lib/vulbis/mods` | Optional modules, such as the [bots](bots.md) |
| `/var/backups/vulbis` | Backups |

After changing a setting: `sudo systemctl restart vulbis`.

## Day to day

```bash
systemctl status vulbis                          # is it running?
journalctl -u vulbis -f                          # its messages
sudo vulbis account create friend                # a player's account
sudo vulbis account role friend moderator        # player, moderator, padawan, master or admin
sudo vulbis help
```

## Update

Unpack the new package and run `sudo ./install.sh`, with no options. It stops the server, copies the databases,
changes the version and starts again. If the new version does not start, the previous one and its databases come back.

## Backups

One is made every day around 5:00, checked, and the last seven are kept. To make one now:

```bash
sudo systemctl start vulbis-backup.service
```

They are on the same disk as the server: copy them to another machine too. To restore one:

```bash
sudo systemctl stop vulbis
sudo rm -f /var/lib/vulbis/data/{auth,world}.db-{wal,shm}
sudo install -o vulbis -g vulbis -m 0640 /var/backups/vulbis/DATE/{auth,world}.db /var/lib/vulbis/data/
sudo systemctl start vulbis
```
