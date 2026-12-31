#!/usr/bin/env bash
# Installs Vulbis, or updates it when it is already installed.
#
#   sudo ./install.sh --address play.example.org [--api-url https://play.example.org]
#   sudo ./install.sh                                  (update: the settings stay as they are)
#
# An update that does not start is undone: the version and the databases from before come back.
set -euo pipefail

PROGRAM=/opt/vulbis
STATE=/var/lib/vulbis
BACKUPS=/var/backups/vulbis
UNITS=/etc/systemd/system
KEPT_RELEASES=3
HERE="$(cd "$(dirname "$0")" && pwd)"

say() { printf '%s\n' "$*"; }
stop_with() { printf 'Error: %s\n' "$*" >&2; exit 1; }

# The packages of a version. The mods' own settings and data live beside them, in mods/config and mods/data.
put_mods() {
    local mod
    for mod in "$1"/mods/*/; do
        [ -d "$mod" ] || continue
        rm -rf "${STATE:?}/mods/$(basename "$mod")"
        cp -r "$mod" "$STATE/mods/"
    done
    chown -R vulbis:vulbis "$STATE/mods"
}

switch_to() { ln -sfn "$1" "$PROGRAM/current.new" && mv -T "$PROGRAM/current.new" "$PROGRAM/current"; }

address="" api_url=""
while [ $# -gt 0 ]; do
    case "$1" in
        --address) address="${2:?--address needs a value}"; shift 2 ;;
        --api-url) api_url="${2:?--api-url needs a value}"; shift 2 ;;
        -h|--help) sed -n '2,8s/^# \{0,1\}//p' "$0"; exit 0 ;;
        *) stop_with "unknown option: $1" ;;
    esac
done

[ "$(id -u)" -eq 0 ] || stop_with "run it with sudo."
[ -d /run/systemd/system ] || stop_with "this machine does not run systemd."
[ "$(uname -m)" = x86_64 ] || stop_with "only 64-bit Intel and AMD machines are supported."
[ -x "$HERE/vulbis" ] && [ -d "$HERE/content" ] || stop_with "run it from the unpacked package."
# They end up inside a JSON file.
for value in "$address" "$api_url"; do
    [[ "$value" =~ ^[A-Za-z0-9.:/_-]*$ ]] || stop_with "not a valid address: $value"
done

# The runtime needs ICU and the certificate list; sudo runs the server's commands as its own user.
if command -v apt-get >/dev/null; then
    missing=()
    ldconfig -p | grep -q libicuuc || missing+=("$(apt-cache search --names-only '^libicu[0-9]+$' | cut -d' ' -f1 | sort -V | tail -1)")
    [ -e /etc/ssl/certs/ca-certificates.crt ] || missing+=(ca-certificates)
    command -v sudo >/dev/null || missing+=(sudo)
    if [ ${#missing[@]} -gt 0 ]; then
        say "Installing: ${missing[*]}"
        DEBIAN_FRONTEND=noninteractive apt-get install -y -qq "${missing[@]}" >/dev/null
    fi
elif ! ldconfig -p | grep -q libicuuc; then
    stop_with "install the ICU library (libicu) and run this again."
fi

id vulbis >/dev/null 2>&1 || useradd --system --home-dir "$STATE" --shell /usr/sbin/nologin vulbis
install -d -o vulbis -g vulbis -m 0750 "$STATE" "$STATE"/{config,data,imported,logs,mods} "$BACKUPS" /var/cache/vulbis
install -d -m 0755 "$PROGRAM" "$PROGRAM/releases"
[ -e "$STATE/.vulbis-root" ] || install -o vulbis -g vulbis -m 0640 "$HERE/.vulbis-root" "$STATE/"

settings="$STATE/config/server_settings.json"
if [ ! -e "$settings" ]; then
    printf '{\n  "PublicAddress": "%s",\n  "PublicApiUrl": "%s"\n}\n' "$address" "$api_url" > "$settings"
    chown vulbis:vulbis "$settings"; chmod 0640 "$settings"
elif [ -n "$address$api_url" ]; then
    say "The settings already exist and were not changed: $settings"
fi

previous="$(readlink -e "$PROGRAM/current" 2>/dev/null || true)"
was_running=no
systemctl is-active --quiet vulbis && was_running=yes
safety=""
if [ -n "$previous" ]; then
    systemctl stop vulbis
    if [ -e "$STATE/data/auth.db" ]; then
        say "Backing up the databases..."
        safety="$BACKUPS/before-update"
        rm -rf "$safety"
        install -d -o vulbis -g vulbis -m 0750 "$safety"
        /usr/local/bin/vulbis backup "$safety" 1 || stop_with "the backup failed; nothing was changed. Start the server with: systemctl start vulbis"
    fi
fi

release="$PROGRAM/releases/$(date -u +%Y%m%d-%H%M%S)"
install -d -m 0755 "$release"
cp -r "$HERE/content" "$HERE/mods" "$release/"
install -m 0755 "$HERE/vulbis" "$release/"
install -m 0644 "$HERE/LICENSE" "$HERE/NOTICE.md" "$release/"
chmod -R u=rwX,go=rX "$release"
switch_to "$release"
put_mods "$release"
install -m 0755 "$HERE/vulbis-command" /usr/local/bin/vulbis
install -m 0644 "$HERE"/vulbis.service "$HERE"/vulbis-backup.service "$HERE"/vulbis-backup.timer "$UNITS/"
systemctl daemon-reload
systemctl enable --quiet vulbis vulbis-backup.timer
systemctl start vulbis-backup.timer

if [ ! -e "$STATE/data/world.db" ] && [ ! -e "$STATE/imported/world.zip" ]; then
    say "Installed. There is no game data yet: put it in $STATE/imported and run: systemctl start vulbis"
    exit 0
fi

say "Starting..."
if ! systemctl start vulbis; then
    say "This version did not start. Its last lines:"
    journalctl -u vulbis -n 15 --no-pager -o cat || true
    systemctl stop vulbis || true
    if [ -n "$previous" ]; then
        switch_to "$previous"
        put_mods "$previous"
        if [ -n "$safety" ]; then
            set_made="$(find "$safety" -mindepth 1 -maxdepth 1 -type d | head -1)"
            # A copy without players.db is from a version that kept the players in world.db: the file this version
            # made for them goes, or the next update would take it for the players in use.
            [ -e "$set_made/players.db" ] || rm -f "$STATE"/data/players.db{,-wal,-shm,.next}
            for copy in "$set_made"/*.db; do
                database="$(basename "$copy")"
                rm -f "$STATE/data/$database-wal" "$STATE/data/$database-shm"
                install -o vulbis -g vulbis -m 0640 "$copy" "$STATE/data/$database"
            done
        fi
        rm -rf "$release"
        systemctl reset-failed vulbis || true
        [ "$was_running" = no ] || systemctl start vulbis
        stop_with "the update was undone; the previous version is back."
    fi
    stop_with "the server did not start. See: journalctl -u vulbis"
fi

# Old versions go, never the one in use nor the one before it.
find "$PROGRAM/releases" -mindepth 1 -maxdepth 1 -type d | sort -r | tail -n +$((KEPT_RELEASES + 1)) | while read -r old; do
    [ "$old" = "$release" ] || [ "$old" = "$previous" ] || rm -rf "$old"
done

say "Vulbis is running."
say "  First administrator:  sudo vulbis account create <login> --admin"
say "  Messages:             journalctl -u vulbis -f"
