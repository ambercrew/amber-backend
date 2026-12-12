# Backups

## What's backed up

| What                    | How                                                                 | Kept     |
| ----------------------- | ------------------------------------------------------------------- | -------- |
| PostgreSQL              | `backup` service: `pg_dump` at 00:00 UTC to the `amber-db-backups` volume | 1 day    |
| PostgreSQL, off-server  | `backup-sync` service: copies those dumps hourly to `$BACKUP_S3_BUCKET/postgres` | `$BACKUP_RETENTION` (14 days) |
| The whole server disk   | Hetzner server backups, daily at 06:50 UTC                           | 7 days, deleted with the server |
| Blobs (`amber-blobs`)   | Bucket versioning: a deleted or overwritten object stays as an older version | 14 days  |

The backup bucket must be out of reach of the API's key (`OBJECT_STORAGE_ACCESS_KEY`), so a leaked
API key can't delete the backups. A Hetzner S3 key can read and write every bucket in its project,
so put the backup bucket in a separate Hetzner project (or with another provider) and create its
key there. (Bucket policies can limit keys within one project too, but they're easy to get wrong
and stop the Hetzner Console listing the bucket.) Check `docker compose logs backup-sync` after a
deploy: a wrong key fails there, not at startup.

`backup` writes each dump to `/backups/last/` and hard-links it as `/backups/daily/<db>-YYYYMMDD.sql.gz`,
which `backup-sync` uploads. It prunes old dumps only after a new one succeeds, so a failing
backup never deletes the last good one.

## Setting up the blobs bucket

The app creates no bucket and sets no rule, so set these up when creating `amber-blobs`. The
commands here use the AWS CLI with the API's settings from `.env`. Load them first, in the compose
directory:

```bash
# Only the OBJECT_STORAGE_ lines: sourcing all of .env would run the ';'s in CONNECTION_STRING.
set -a; . <(grep -E '^OBJECT_STORAGE_[A-Z_]+=' .env); set +a
export AWS_ACCESS_KEY_ID="$OBJECT_STORAGE_ACCESS_KEY" AWS_SECRET_ACCESS_KEY="$OBJECT_STORAGE_SECRET_KEY" \
  AWS_DEFAULT_REGION="$OBJECT_STORAGE_REGION"
ENDPOINT="$OBJECT_STORAGE_SERVICE_URL" BUCKET="$OBJECT_STORAGE_BUCKET"
```

`OBJECT_STORAGE_SERVICE_URL` must be the endpoint of the bucket's location
(`https://hel1.your-objectstorage.com` for `hel1`). Hetzner
supports all the actions below (for older versions, only `NoncurrentDays`), and a bucket setting
can take up to 15 minutes to apply. If a recent AWS CLI fails with a checksum error, retry with
`AWS_REQUEST_CHECKSUM_CALCULATION=when_required`.

1. Turn on versioning:

   ```bash
   aws s3api put-bucket-versioning --bucket "$BUCKET" \
     --versioning-configuration Status=Enabled --endpoint-url "$ENDPOINT"
   ```

2. Add the lifecycle rules:

   ```bash
   aws s3api put-bucket-lifecycle-configuration --bucket "$BUCKET" \
     --lifecycle-configuration file://blobs-lifecycle.json --endpoint-url "$ENDPOINT"
   ```

   ```json
   {
     "Rules": [
       {
         "ID": "abort-unfinished-uploads",
         "Prefix": "",
         "Status": "Enabled",
         "AbortIncompleteMultipartUpload": { "DaysAfterInitiation": 2 }
       },
       {
         "ID": "expire-older-versions",
         "Prefix": "",
         "Status": "Enabled",
         "NoncurrentVersionExpiration": { "NoncurrentDays": 14 },
         "Expiration": { "ExpiredObjectDeleteMarker": true }
       }
     ]
   }
   ```

- **Unfinished uploads** are aborted by `BlobCleanupJob` after
  `PendingUploadLifetimeInHours` (24 h); the rule catches the ones it fails to abort, which would
  otherwise be billed forever.
- **Older versions** keep a deleted file (a user's delete, an account deletion, a bug) recoverable
  for 14 days, then remove it for good. Without the expiry, deleted files would be billed and
  kept forever, which account deletion mustn't do: the privacy terms should say deleted files
  are fully removed within 14 days (database dumps and server images are gone by then too).
  Older versions don't count toward a user's limit, as deleting releases it: a user can keep up
  to `MaxUploadedBytesPerDay` × 14 days (5.6 GB) billed but hidden, which is why it isn't longer.
- **Versioning doesn't stop a leaked API key:** it can delete the older versions too. The other
  copy of every file is on the user's devices (the app is offline-first), so a lost file is
  uploaded again, not lost, provided the app re-uploads a file whose download returns 404.

To recover a deleted object, list its versions and copy the one before the delete marker back:

```bash
aws s3api list-object-versions --bucket "$BUCKET" --prefix "u/<userId>/<blobId>" --endpoint-url "$ENDPOINT"
aws s3api copy-object --bucket "$BUCKET" --key "u/<userId>/<blobId>" \
  --copy-source "$BUCKET/u/<userId>/<blobId>?versionId=<versionId>" --endpoint-url "$ENDPOINT"
```

Its `user_blobs` row is gone too, so the user's app has to upload it again anyway, unless the
database is restored along with it.

## Restoring a dump

Dumps are plain SQL, gzipped. Run these from the compose directory on the server. The variables
are expanded inside the containers, which compose gives them from `.env`, so nothing needs
loading first.

1. Get a dump. The one on the server: `docker compose exec backup ls /backups/daily`, then
   `docker compose cp backup:/backups/daily/<file> .`. An older one, from the bucket:

   ```bash
   docker compose exec backup-sync sh -c 'rclone lsf "backup:$BACKUP_S3_BUCKET/postgres"'
   docker compose exec -T backup-sync sh -c 'rclone cat "backup:$BACKUP_S3_BUCKET/postgres/<file>"' > <file>
   ```

2. Stop everything that connects to the database: `docker compose stop webapi backup`.
3. Recreate the database and load the dump, stopping at the first error:

   ```bash
   docker compose exec -T db sh -c 'dropdb -U "$POSTGRES_USER" "$POSTGRES_DB" && createdb -U "$POSTGRES_USER" "$POSTGRES_DB"'
   gunzip -c <file> | docker compose exec -T db sh -c 'psql -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"'
   ```

4. Start them again: `docker compose start webapi backup`.

## After a restore

The database is back at the dump's time; the desktop apps and the blobs bucket aren't.

- **Sync:** each user's `ServerSeq` goes back, while devices keep newer pull cursors, so they'd
  skip cells that reuse those seqs. Decide before restoring how devices resync from scratch.
- **Blobs:** files uploaded since the dump are in the bucket without a row (unused storage);
  files deleted since have rows saying they're ready, and their downloads return 404.

Test a restore on a throwaway server now and then, so the first one isn't during an outage.
