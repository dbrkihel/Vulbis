#!/usr/bin/env bash
# Gives an installed Vulbis its domain: HTTPS for the API, and a certificate the game trusts for the chat.
#
#   sudo ./https.sh play.example.org --email you@example.org
#       Asks Let's Encrypt for the certificate and renews it by itself. The domain has to point at this machine and
#       port 80 has to be open to the internet.
#
#   sudo ./https.sh play.example.org --certificate fullchain.pem --key privkey.pem
#       Uses a certificate you already have. Run it again with the new files when it is renewed.
#
# Running it again is safe. It installs nginx, and certbot for the first form.
set -euo pipefail

STATE=/var/lib/vulbis
KEPT="$STATE/config"
SITE=/etc/nginx/conf.d/vulbis.conf
CHALLENGES=/var/www/vulbis-acme
HOOK=/etc/letsencrypt/renewal-hooks/deploy/vulbis

say() { printf '%s\n' "$*"; }
stop_with() { printf 'Error: %s\n' "$*" >&2; exit 1; }

domain="" email="" certificate="" key=""
while [ $# -gt 0 ]; do
    case "$1" in
        --email) email="${2:?--email needs a value}"; shift 2 ;;
        --certificate) certificate="${2:?--certificate needs a file}"; shift 2 ;;
        --key) key="${2:?--key needs a file}"; shift 2 ;;
        -h|--help) sed -n '2,12s/^# \{0,1\}//p' "$0"; exit 0 ;;
        -*) stop_with "unknown option: $1" ;;
        *) [ -z "$domain" ] || stop_with "only one domain."; domain="$1"; shift ;;
    esac
done

[ "$(id -u)" -eq 0 ] || stop_with "run it with sudo."
# It ends up inside nginx's configuration.
[[ "$domain" =~ ^([a-z0-9]([a-z0-9-]*[a-z0-9])?\.)+[a-z]{2,}$ ]] || stop_with "give the domain in small letters, such as play.example.org"
[ -x /usr/local/bin/vulbis ] && [ -e "$KEPT/server_settings.json" ] || stop_with "install Vulbis first, with install.sh"
command -v apt-get >/dev/null || stop_with "this script knows Debian and Ubuntu. The guide says what to set up on others."
if [ -n "$certificate$key" ]; then
    [ -r "$certificate" ] && [ -r "$key" ] || stop_with "--certificate and --key go together, and both files have to exist."
elif [ -z "$email" ]; then
    stop_with "give --email, where Let's Encrypt warns you of problems, or --certificate and --key."
fi

wanted=(nginx openssl)
[ -n "$certificate" ] || wanted+=(certbot)
missing=()
for package in "${wanted[@]}"; do command -v "$package" >/dev/null || missing+=("$package"); done
if [ ${#missing[@]} -gt 0 ]; then
    say "Installing: ${missing[*]}"
    apt-get update -qq
    DEBIAN_FRONTEND=noninteractive apt-get install -y -qq -o Dpkg::Options::=--force-confold "${missing[@]}" </dev/null >/dev/null
fi

# Where the service can read it, and nobody else. The server and nginx use the same copy.
keep() {
    local pair
    for pair in "$1:fullchain.pem" "$2:privkey.pem"; do
        install -o vulbis -g vulbis -m 0640 "${pair%:*}" "$KEPT/${pair##*:}.new"
    done
    mv "$KEPT/privkey.pem.new" "$KEPT/privkey.pem"
    mv "$KEPT/fullchain.pem.new" "$KEPT/fullchain.pem"
}

reload() { nginx -t -q && systemctl reload-or-restart nginx; }

plain_site() {
    cat <<NGINX
# Written by Vulbis's https.sh.
server {
    listen 80;
    listen [::]:80;
    server_name $domain;
    location /.well-known/acme-challenge/ { root $CHALLENGES; }
    location / { return 301 https://\$host\$request_uri; }
}
NGINX
}

install -d -m 0755 "$CHALLENGES"
if [ -z "$certificate" ]; then
    # The site that was there keeps answering while a new certificate is asked for.
    [ -e "$SITE" ] || { plain_site > "$SITE"; reload; }
    say "Asking for the certificate..."
    certbot certonly --non-interactive --agree-tos --email "$email" --webroot --webroot-path "$CHALLENGES" \
        --cert-name "$domain" --domain "$domain" --keep-until-expiring --quiet \
        || stop_with "no certificate was given. Does $domain point at this machine, and is port 80 open?"
    certificate="/etc/letsencrypt/live/$domain/fullchain.pem"
    key="/etc/letsencrypt/live/$domain/privkey.pem"
    install -d "$(dirname "$HOOK")"
    cat > "$HOOK" <<HOOK
#!/bin/sh
# Written by Vulbis's https.sh: a renewed certificate goes to the chat and to nginx. No player is disconnected.
set -e
[ "\$RENEWED_LINEAGE" = "/etc/letsencrypt/live/$domain" ] || exit 0
install -o vulbis -g vulbis -m 0640 "\$RENEWED_LINEAGE/privkey.pem" $KEPT/privkey.pem
install -o vulbis -g vulbis -m 0640 "\$RENEWED_LINEAGE/fullchain.pem" $KEPT/fullchain.pem
systemctl reload nginx
HOOK
    chmod 0755 "$HOOK"
fi
# Looked at before it takes the place of one that works.
openssl x509 -in "$certificate" -noout -checkhost "$domain" | grep -q "does match" || stop_with "that certificate is not for $domain. Nothing was changed."
openssl x509 -in "$certificate" -noout -checkend 0 >/dev/null || stop_with "that certificate has expired. Nothing was changed."
keep "$certificate" "$key"
vulbis domain "$domain" "$KEPT/fullchain.pem" "$KEPT/privkey.pem"

{
    plain_site
    cat <<NGINX

limit_req_zone \$binary_remote_addr zone=vulbis:10m rate=20r/s;

server {
    listen 443 ssl;
    listen [::]:443 ssl;
    server_name $domain;
    server_tokens off;

    ssl_certificate $KEPT/fullchain.pem;
    ssl_certificate_key $KEPT/privkey.pem;
    ssl_protocols TLSv1.2 TLSv1.3;

    client_max_body_size 64k;
    limit_req zone=vulbis burst=100 nodelay;
    limit_req_status 429;

    location / {
        proxy_pass http://127.0.0.1:8888;
        # The server believes this address, so it is written here and never taken from the caller.
        proxy_set_header X-Forwarded-For \$remote_addr;
    }
}
NGINX
} > "$SITE.new"
mv "$SITE.new" "$SITE"
reload || stop_with "nginx does not accept $SITE"
systemctl enable --quiet nginx
systemctl restart vulbis

say "Done: players come by $domain."
say "  Open to the internet:  80, 443, 5555, 5556 and 6337 (TCP). Close 8888."
