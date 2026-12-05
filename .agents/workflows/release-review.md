---
description: Readiness audit for a proposed GhaylStack version without automatic public publication.
---

# Release review

1. Capture target commit, proposed semantic version, previous release tag and immutable published package IDs.
2. Read add/check release skill and current GitHub workflow definitions; verify the checks apply to the SAME commit.
3. Validate the generated source modes, Windows independent consumer acceptance, npm lockfiles, migrations, PostgreSQL 18.7, PDF runtime notes, mobile experiment disclaimer and bilingual docs.
4. Review licenses, NOTICE, third-party notices and redistributed media; maintain source attribution as legally required.
5. Check nuget.org package existence only after an actual release run, with hashes and public indexing; check optional GHCR/public visibility independently.
6. Confirm site docs and README have corresponding reviewed changes in their own repositories.
7. Produce GO / NO-GO decision with evidence and required approvals, then hand off to authorized publishing workflow. No tag changes, pushes or auto-release from this document.
