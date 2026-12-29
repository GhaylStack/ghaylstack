# Isolated container proof

This QA workflow tests one reviewed deployment snapshot on a standard, disposable Ubuntu runner. It has no release, image upload, deployment, production credential or manual dispatch step.

## Scope and controls

A push to `codex/qa-container-proof` on the public `GhaylStack/ghaylstack` repository is the only trigger. The workflow checks out its own push SHA in `driver/` and the full `CANDIDATE_SHA` in `candidate/`. Both checkouts use read access and disable persisted credentials. The Python driver verifies the event, public repository, hosted runner, branch, clean worktrees and full Git revisions before invoking Docker. The candidate must be reviewed before changing the pin. The Dockerfiles execute build instructions with network access to public package and image sources.

The driver uses the local Linux Docker socket and an empty Docker configuration. It generates a new project name, data-plane passwords, signing material and seed password for each run. The child environment omits ambient Docker, cloud, GitHub, SMTP and application credentials. The explicit empty environment file prevents project-local defaults from selecting a target.

An ephemeral overlay on the candidate's [Compose stack](../../deploy/docker/README.md) and [HTTPS configuration](../DEPLOY-HTTPS.md) removes all published ports, disables restarts and makes both bridges internal. The original Caddyfile uses four `.localhost` hosts so HTTPS uses Caddy's local authority. Mailpit receives local SMTP. The AWS CLI bootstrap targets only the internal RustFS service. No production DNS, public certificate, external mail delivery or external storage is required.

Before startup, the driver checks the resolved model, project ownership, data endpoints, volume names and mounts, build paths, network isolation and image tags. It refuses to reuse matching resources. It cleans up its validated Compose project and volumes on success and ordinary failures, then checks for remaining project containers, volumes and networks. The hosted VM discards image layers and handles interrupted runs. No global prune or orphan removal occurs.

## What counts as evidence

1. Each of the ten production build targets must produce a local image ID. The environment check uses the same image as Valkey. The driver builds the remaining independent targets after a failed build, then blocks startup if any image is missing.
2. All eleven containers must use the corresponding built images without published ports or restarts. The configuration check, RustFS bootstrap and DbMigrator must exit successfully. DbMigrator alone runs `apply --seed` on a fresh database. API and DbMigrator must run as non-root users.
3. PostgreSQL 18.7 must report ICU locale support for the application database. Valkey must accept authenticated PING. The health checks for PostgreSQL, Valkey, RustFS and Mailpit must pass.
4. The Caddy container uses curl against its own loopback address, supplying the local CA and verifying each hostname. Checks cover HTTP redirects, API liveness and readiness, RustFS health, HSTS, both HTML shells, JavaScript assets, runtime API configuration and allowed and denied CORS origins.
5. An anonymous profile request must fail. A disposable root sign-in must issue a bearer token that retrieves the seeded user's profile. Credentials go to curl through standard input. The driver verifies container identity and health again and requires cleanup to succeed.

The proof emits JSON lines with validated source revisions, stage names, image IDs, timings, counts and status flags. Error summaries can include an exit code and an allowlisted failure category. Raw build or container logs, configuration, authentication responses and credentials stay out of the output. Count the run as passed only when the job succeeds with a final `{"step":"complete","ok":true}` record for the requested pin. A skipped job, offline test run or partial build is insufficient.

## Offline verification

Run the dependency-free guard suite from a driver checkout with Python 3.11 or later.

```sh
python3 -B -E -s tools/independence/containers/test_proof.py
```

Use `python3 -B -m unittest discover -s tools/independence/containers -v` for individual test names. These checks use synthetic data and mock subprocess results. They cannot attest to a real Docker run. The deployment entry point deliberately refuses local or shared-engine runs. The hosted test verifies HTTP delivery and API behavior. Browser interaction, external DNS and ACME, production SMTP, live traffic, backups, upgrade paths and recovery require separate evidence.
