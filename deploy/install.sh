#!/usr/bin/env bash
# Run as root from the extracted package directory. Safe to re-run for upgrades:
# setting.json, config/, data/ and uploaded images on the server are kept.
set -euo pipefail

SOURCE="$(cd "$(dirname "$0")" && pwd)"
TARGET=/opt/fyserver

[ "$(id -u)" -eq 0 ] || { echo "run as root" >&2; exit 1; }
[ "$SOURCE" != "$TARGET" ] || { echo "extract the package outside $TARGET" >&2; exit 1; }

id fyserver >/dev/null 2>&1 || useradd --system --home-dir "$TARGET" --shell /usr/sbin/nologin fyserver
systemctl stop fyserver 2>/dev/null || true
mkdir -p "$TARGET"

# Program files are always replaced.
tar -C "$SOURCE" --exclude=./setting.json --exclude=./config -cf - . | tar -C "$TARGET" -xf -

# Server-side configuration is only filled in when missing.
[ -f "$TARGET/setting.json" ] || cp "$SOURCE/setting.json" "$TARGET/setting.json"
mkdir -p "$TARGET/config"
for file in "$SOURCE"/config/*; do
    name="$(basename "$file")"
    if [ "$name" = serverOptions.schema.json ] || [ ! -e "$TARGET/config/$name" ]; then
        cp "$file" "$TARGET/config/$name"
    fi
done

chown -R fyserver:fyserver "$TARGET"
# Packages built on Windows carry world-writable modes; normalize them.
chmod -R u=rwX,g=rX,o= "$TARGET"
chmod u+x,g+x "$TARGET/fyserver"
install -m 644 "$SOURCE/fyserver.service" /etc/systemd/system/fyserver.service
systemctl daemon-reload
systemctl enable --now fyserver
systemctl --no-pager --lines=20 status fyserver
