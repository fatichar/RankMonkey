#!/usr/bin/env bash
set -Eeuo pipefail

if [[ ! ${SSH_ORIGINAL_COMMAND:-} =~ ^deploy\ ([a-f0-9]{40})\ ([a-f0-9]{64})$ ]]; then
    echo "Expected deploy <commit> <archive checksum>" >&2
    exit 64
fi
commit=${BASH_REMATCH[1]}
checksum=${BASH_REMATCH[2]}
base=/opt/rankmonkey
current="$base/current"
release="$base/releases/$commit-$checksum"
database=/var/lib/rankmonkey/rankmonkey.db
maintenance="$base/maintenance"
service=rankmonkey.service

exec 9>"$base/deploy.lock"
flock -w 60 9
previous=$(readlink -e "$current")
[[ -f "$previous/RankMonkey.Web.dll" && -s "$database" && ! -e "$maintenance" ]]
staging=$(mktemp -d "$base/.deploy.XXXXXXXX")
archive="$staging/release.tar.gz"
paused=false
switched=false

switch_release() {
    ln -sfn "$1" "$staging/current"
    mv -Tf "$staging/current" "$current"
}

healthy() {
    curl --fail --silent --show-error --max-time 5 --retry 12 --retry-delay 1 --retry-connrefused \
        -H 'Host: rankmonkey.in' http://127.0.0.1:5198/discover > /dev/null
}

copy_database() {
    python3 - "$1" "$2" <<'PY'
from contextlib import closing
from pathlib import Path
import sqlite3
import sys

source, destination = map(Path, sys.argv[1:])
with closing(sqlite3.connect(source.resolve().as_uri() + "?mode=ro", uri=True)) as src:
    with closing(sqlite3.connect(destination)) as dst:
        src.backup(dst)
        if dst.execute("PRAGMA quick_check").fetchall() != [("ok",)]:
            raise RuntimeError("SQLite integrity check failed")
PY
}

finish() {
    local status=$?
    trap - EXIT
    if [[ "$status" != 0 && "$paused" == true ]]; then
        echo "Deployment failed. Restoring the previous RankMonkey release." >&2
        journalctl -u "$service" --no-pager -n 30 >&2 || true
        if [[ "$switched" == true ]]; then
            systemctl stop "$service"
            copy_database "$backup" "$database"
            switch_release "$previous"
        fi
        systemctl start "$service"
        healthy
        rm -f -- "$maintenance"
    fi
    rm -rf -- "$staging"
    exit "$status"
}
trap finish EXIT
trap 'exit 130' INT
trap 'exit 143' TERM
trap 'exit 129' HUP
umask 077

# Only regular files and directories become part of a release.
head -c $((64 * 1024 * 1024 + 1)) > "$archive"
[[ $(stat -c %s "$archive") -le $((64 * 1024 * 1024)) ]]
printf '%s  %s\n' "$checksum" "$archive" | sha256sum -c -
if [[ -e "$release" ]]; then
    [[ $(< "$release/.release-sha256") == "$checksum" ]]
else
    mkdir "$staging/files"
    python3 - "$archive" "$staging/files" <<'PY'
from pathlib import PurePosixPath
import sys
import tarfile

archive, destination = sys.argv[1:]
size = 0
with tarfile.open(archive, "r:gz") as stream:
    for entry in stream:
        path = PurePosixPath(entry.name)
        size += entry.size
        if (not (entry.isfile() or entry.isdir()) or path.is_absolute()
                or ".." in path.parts or size > 192 * 1024 * 1024):
            raise ValueError("Unexpected release archive entry")
        stream.extract(entry, destination, set_attrs=False, filter="data")
PY
    [[ -f "$staging/files/RankMonkey.Web.dll" && -f "$staging/files/wwwroot/site.css" ]]
    printf '%s\n' "$checksum" > "$staging/files/.release-sha256"
    chmod -R a+rX,go-w "$staging/files"
    mv -T "$staging/files" "$release"
fi

if [[ "$previous" == "$release" ]]; then
    healthy
    exit 0
fi

install -d -m 0700 "$base/backups"
backup="$base/backups/$(date -u +%Y%m%dT%H%M%SZ)-$commit.db"
paused=true
touch "$maintenance"
systemctl stop "$service"
copy_database "$database" "$backup"
switched=true
switch_release "$release"
systemctl start "$service"
healthy
rm -f -- "$maintenance"
paused=false
printf 'Deployed %s\n' "$commit"
