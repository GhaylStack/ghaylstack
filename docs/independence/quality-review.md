# Independent quality evidence review

The reader assembles a provisional assessment for one exact Git revision. Keep evidence outside the distribution. Run it from the repository root using a full object ID and the corresponding evidence directory.

```sh
python3 -B -m unittest discover -s tools/independence/quality
python3 -B tools/independence/quality/assess.py --repo . --subject "$SUBJECT" \
  --evidence "$EVIDENCE" --probe --write
```

A probe has limited scope. For the wider review use a matching contract comparison with `--contracts` in place of `--probe`, and supply `--local` when checking the associated local run. Identify the relevant scan file explicitly with `--scan` for a revised comparison set. Inspect the assessment for missing, mismatched and negative evidence. Retain failed attempts.

The program only returns rejection or incomplete verification. Exit 1 denotes rejection and 2 denotes incomplete or invalid inputs. It issues no signatures, score or release permission. Before an owner decision an independent reviewer must verify the subject, authorship, product and archive scope, source and dependency inventory, adverse matches, functional acceptance, data recovery, performance and security evidence. Do not assign a numeric score while required evidence is unresolved.
