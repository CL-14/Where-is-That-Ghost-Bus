#!/usr/bin/env bash
# Makes a consistent copy of each database, checks it, compresses it and keeps the newest 7 of each:
#   data/collector.db  the collector's feed data
#   appdata/app.db     the website's accounts (and later the contributors' reports)
# The cookie keys in appdata/keys are not backed up on purpose: losing them only logs people out, and a
# copy lying around in backups/ could be used to forge login cookies.
set -euo pipefail
cd "$(dirname "$0")/.."        # the repo root, one folder above ops/
mkdir -p backups
STAMP=$(date +%Y%m%d-%H%M%S)

backup() {
  local SOURCE="$1" NAME="$2"
  if [ ! -f "$SOURCE" ]; then
    echo "Skipping $NAME: $SOURCE does not exist"
    return
  fi

  # .backup is SQLite's own safe copy: it works while the database is being written.
  sqlite3 "$SOURCE" ".backup 'backups/$NAME-$STAMP.db'"

  # integrity_check prints "ok" when the copy is healthy.
  local RESULT
  RESULT=$(sqlite3 "backups/$NAME-$STAMP.db" "PRAGMA integrity_check;")
  if [ "$RESULT" != "ok" ]; then
    echo "Backup $NAME-$STAMP FAILED integrity check: $RESULT" >&2
    exit 1
  fi

  gzip "backups/$NAME-$STAMP.db"
  # Delete all but the newest 7 backups of this database.
  ls -1t "backups/$NAME"-*.db.gz | tail -n +8 | xargs -r rm --
  echo "Backup $NAME-$STAMP ok"
}

backup data/collector.db collector
backup appdata/app.db app
