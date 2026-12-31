#!/usr/bin/env bash
# Builds the package installed on a Linux server: artifacts/vulbis-linux-x64.tar.gz
set -euo pipefail
cd "$(dirname "$0")/.."

out=artifacts/package/vulbis
rm -rf artifacts/package
mkdir -p "$out/mods/playerbots" "$out/mods/simulated-market"

dotnet publish src/Vulbis.Server -c Release -r linux-x64 --self-contained true --nologo -v quiet
dotnet build mods/Playerbots/Playerbots.Server.csproj -c Release --nologo -v quiet
dotnet build mods/SimulatedMarket/SimulatedMarket.Server.csproj -c Release --nologo -v quiet

cp artifacts/publish/Vulbis.Server/release_linux-x64/vulbis "$out/"
cp artifacts/bin/Playerbots.Server/release/Playerbots.Server.dll mods/Playerbots/manifest.json "$out/mods/playerbots/"
cp artifacts/bin/SimulatedMarket.Server/release/SimulatedMarket.Server.dll mods/SimulatedMarket/manifest.json "$out/mods/simulated-market/"
cp -r content .vulbis-root LICENSE NOTICE.md deploy/linux/. "$out/"
chmod +x "$out/vulbis" "$out/install.sh" "$out/https.sh" "$out/vulbis-command"
tar -C artifacts/package --owner=0 --group=0 -czf artifacts/vulbis-linux-x64.tar.gz vulbis
ls -lh artifacts/vulbis-linux-x64.tar.gz
