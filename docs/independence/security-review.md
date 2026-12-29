# Review security evidence for a single source revision

Run this reader on a trusted workstation with the repository and exported evidence kept separately. Use a complete Git object ID and the matching local suite directory under `$EVIDENCE/checks`. Supply only container and migration rehearsal run IDs whose tested revision is the same object.

```sh
python3 -B -m unittest discover -s tools/independence/security
python3 -B tools/independence/security/review.py --repository . \
  --subject "$SUBJECT" --evidence "$EVIDENCE" --checks "$CHECKS" \
  --containers "$CONTAINERS" --rehearsal "$REHEARSAL"
```

Review raw test totals, skipped paths, coverage, package audits and evidence linkage before interpreting the output. The optional `--history` section separates historical findings. Missing inputs or invalid revisions cannot provide assurance. A return code of 2 indicates rejected input and 1 indicates findings. A zero exit means no issues were reported by this reader. Its decision is always withheld. The reviewer must separately validate authenticity, actual deployment policy, advisory freshness, coverage and remaining security requirements. Keep all raw evidence containing identities, machine paths, environment values or logs outside the source tree.
