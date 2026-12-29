# Reproduce the public dependency and license inventory

Use an immutable Git subject and isolated evidence directory. The scanner reads tracked inputs without restoring packages, executing package scripts or contacting vendors. For a basic inventory run these commands from the repository root.

```sh
python3 -B -m unittest discover -s tools/independence/compliance
python3 -B tools/independence/compliance/audit.py --repo . --commit "$SUBJECT" --out "$OUT"
python3 -B tools/independence/compliance/audit.py --repo . --commit "$SUBJECT" --out "$OUT" --check
```

For the archive review, add `--packages` pointing to the folder with local packages and their manifest. For restored inputs, use `--restore-root` and the matching `--cache` only when those inputs correspond to the same source. Reuse the identical inputs for the replay. For a separate portfolio inventory, use `--pins` and `--peers` in place of `--commit` without restore or package inputs. Keep non-public material out of this inventory.

Compare the reported dependency instances, edges, source notices, generated content and unresolved ownership with the exact product archives. A matching replay is evidence of reproducibility. Every unresolved attribution, dependency or archive discrepancy still requires review. Keep historical copyright notices and obtain independent legal advice before a licensing decision. The distribution gate pins the detector and its negative fixtures separately. None of these tools belong in a generated project.
