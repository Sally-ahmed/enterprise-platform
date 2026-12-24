---
name: release
description: Checks and builds the deployable folders for a version, and lists database changes since the last one.
disable-model-invocation: true
---
Version: $ARGUMENTS

1. Run `node scripts/check.mjs`. Stop if anything fails.
2. Run `scripts/schema.sh`, then `git diff --stat deploy/database`. If tables changed, write ALTER scripts for Oracle and SQL Server in
   `deploy/database/<provider>/<version>-<service>.sql` for the DBA to review.
3. Run `scripts/publish.sh linux-x64 win-x64 > artifacts-publish.log 2>&1`; show the log only if it fails, then delete it.

Do not deploy, commit, tag or push. Reply with the folders built, the database scripts to run, and the install command from `docs/deployment.md`.
