# PostgreSQL 18.7 for the preview

The reviewed image runs on Linux/amd64. The default AppHost and Compose select the same immutable image and use a new data volume. Load the release companion archive once on each Docker host. Obtain the archive and its checksum from the same reviewed release.

| Artifact | Value |
|---|---|
| Archive | `postgres-verified-18.7-linux-amd64.tar` |
| Archive SHA-256 | `146f38ea3c6ea62b4ba4c90a17a194ca2cf3293c3d57af5a3736676213356f35` |
| Local OCI reference | `local/postgres-verified@sha256:98dfcbe1fee2f797d93d7bdd67ed576f7fdaa26aca06aa1f926f9a5c59388e52` |
| PostgreSQL base | `postgres:18.7-alpine@sha256:0115267ab5a509022df9319c77be365cef335adb71556c75f60f5360ee247e71` |

Verify the archive before loading it. On Linux run the following from the directory containing the file. On Windows use `Get-FileHash -Algorithm SHA256` and compare its result with the table.

```sh
echo "146f38ea3c6ea62b4ba4c90a17a194ca2cf3293c3d57af5a3736676213356f35  postgres-verified-18.7-linux-amd64.tar" | sha256sum -c -
docker load --input postgres-verified-18.7-linux-amd64.tar
docker run --rm --pull never --entrypoint postgres local/postgres-verified@sha256:98dfcbe1fee2f797d93d7bdd67ed576f7fdaa26aca06aa1f926f9a5c59388e52 --version
```

Start AppHost or Compose normally after loading the image. pgAdmin and RedisInsight are available only on explicit opt-in in a local Development AppHost. The production Compose definition contains neither tool.

## Existing installations

Use a new empty destination volume. An old Debian data directory or an old Alpine volume with different collation settings requires a logical migration. Keep the original volume, database configuration and deployment available for rollback.

1. Stop application writers. Inventory all tenant databases, roles, grants, tablespaces, extensions, encoding, collation providers and versions. Take a protected backup and validate it. For separate databases repeat the procedure per database. Global roles, ownership, privileges and external integrations need an explicit migration plan.
2. Use PostgreSQL 18.7 `pg_dump --format=custom` for each source database. Provision roles and required extension binaries at the destination before restoring. Example for one database with the application stopped:

   ```sh
   pg_dump --dbname="$SOURCE_DATABASE" --format=custom --file=database.dump
   pg_restore --dbname="$EMPTY_TARGET_DATABASE" --exit-on-error --single-transaction database.dump
   ```

3. Initialize the new cluster with UTF-8, ICU provider and `en-US-u-ka-shifted` as shown in the orchestration configuration. pg_restore rebuilds indexes using the destination provider. Verify `pg_trgm`, `pgcrypto` and `uuid-ossp` as applicable. Compare row counts, data hashes, sequence positions, constraints, grants, invalid indexes and the pending migrations for every tenant. Protect the dump as database data.
4. Compare representative ordering, punctuation, case conversion and uniqueness for the languages used in your installation against the source. The reviewed multilingual corpus matched the Debian order of the tested source. libc and ICU can differ for other data or versions. Keep the installation on the source when its comparisons fail. Run the application smoke tests with synthetic accounts and confirm tenant isolation before redirecting traffic.
5. Keep writes stopped until verification and the cutover decision are complete. After the target accepts writes, rollback requires reconciliation to prevent lost changes.

## Rebuild and security updates

From the repository root, a source-only local developer can use `DevelopmentTools__BuildPostgres=true` in Development. To build the recipe independently:

```sh
docker buildx build --platform linux/amd64 --provenance=false --load -t local/postgres-verified:review deploy/docker/postgres
docker image inspect local/postgres-verified:review
docker save -o candidate-postgres.tar local/postgres-verified:review
trivy image --scanners vuln --input candidate-postgres.tar
```

The Dockerfile pins the official PostgreSQL and Go build images by digest, the Alpine security package versions, the gosu revision and the x/sys dependency. Retain these inputs and the distributed archive for this release. A later build can have a different manifest digest. When an Alpine package is superseded or a vendor advisory changes, update only the affected pins, build and scan the new archive, rerun migration and collation tests, then record the approved archive hash and update both orchestration references together. Additional architectures require their own build and acceptance evidence.
