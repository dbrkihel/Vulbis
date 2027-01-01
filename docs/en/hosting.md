# Hosting

**English** · [Português (Brasil)](../pt-BR/hosting.md)

From nothing to a server your friends reach by name. [Installing](installation.md) explains each command in more depth.

## No server to rent yet? Play from home

Most home connections cannot receive visitors, but a private network gets around it with no port to open.

**Is your home reachable?** Compare the address your router shows as *WAN* or *Internet* with the one a "what is my IP"
page shows. If they differ, or the router's starts with `100.64` to `100.127`, `10.` or `192.168.`, your provider shares
one address among many homes (CGNAT). Opening ports in the router will do nothing.

**Private network.** With a program such as Tailscale or ZeroTier, your friends' computers and the server see each other as
if they were in the same house, and everything between them is encrypted:

1. Install it on the Linux machine and on each friend's computer, in the same network. Invite only people you trust.
2. Install Vulbis with the address that network gave to the server: `sudo ./install.sh --address 100.101.102.103`
3. Your friends type that address in the launcher. It warns that the connection is not encrypted, because it cannot see
   that the network around it is.

**With a domain and its certificate, the chat works too.** A certificate is for a name, not for a place. In your domain's
DNS, make `play` an `A` record for that private address, and run
`sudo ./https.sh play.example.org --certificate fullchain.pem --key privkey.pem`. When you rent a server, change the record
to its address: nobody has to change anything in the launcher.

If your home does have an address of its own, you can open the ports in the router instead. Your address becomes known to
every player, and changes from time to time.

## 1. The server

- 64-bit Intel or AMD, with Debian 13 or another recent Linux with systemd
- 4 GB of memory. The server uses about 900 MB, or 1.5 GB with 100 bots, and more while it starts
- 20 GB of disk
- Near your players: distance is what they feel most in a fight

## 2. The domain

Create an `A` record such as `play.example.org` with the server's address. Add an `AAAA` one only if the server really
answers on IPv6. If your DNS offers to pass the traffic through its own network, turn that off for this name: it only
understands web pages, not the game's ports.

## 3. Close the doors

Before installing, come in with an SSH key and turn off passwords for SSH. Then leave open only what is used:

```bash
sudo apt install ufw unattended-upgrades
sudo ufw allow OpenSSH
sudo ufw allow 80,443,5555,5556,6337/tcp
sudo ufw enable
```

Some providers have a firewall of their own in their site: open the same ports there.

## 4. Vulbis

```bash
tar -xzf vulbis-linux-x64.tar.gz && cd vulbis
sudo ./install.sh --address play.example.org
sudo cp -r /path/to/imported/. /var/lib/vulbis/imported/
sudo chown -R vulbis: /var/lib/vulbis/imported
sudo systemctl start vulbis
sudo ./https.sh play.example.org --email you@example.org
sudo vulbis account create yourname --admin
```

**Coming from another machine?** Before the first start, put its latest backup in place, as in
[Backups](installation.md#backups). Accounts, characters and the market come along.

## 5. Check from outside

From another computer, not from the server:

```bash
curl --fail --silent --show-error -H 'Content-Type: application/json' \
  --data '{}' https://play.example.org/api/estado
curl -m 5 http://play.example.org:8888/                   # has to fail
```

Then open the launcher with the domain and play.

## 6. Keep it well

- Copy `/var/backups/vulbis` to another machine every week. A backup on the same disk goes with it.
- Look at `systemctl status vulbis` and at the free disk now and then.
- Update when there is a security fix. The installer undoes an update that does not start.
