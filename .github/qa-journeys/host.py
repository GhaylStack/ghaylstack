"""Attach a browser probe only after the pinned generated application signs in."""
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile

sys.path.insert(0, str(Path.cwd() / ".github/scripts"))
import native_linux

temp = Path(os.environ["RUNNER_TEMP"])
evidence = temp / "journey-evidence"
evidence.mkdir(mode=0o700)
here = Path(__file__).resolve().parent
baseline = native_linux.sign_in
record = dict(source=os.environ["CANDIDATE_SHA"], qa=os.environ["QA_SHA"],
              run=os.environ["GITHUB_RUN_ID"], attempt=os.environ["GITHUB_RUN_ATTEMPT"],
              packages={p.name: hashlib.sha256(p.read_bytes()).hexdigest()
                        for p in sorted((temp / "feed").glob("*.nupkg"))})

def probe(app, tls):
    baseline(app, tls)
    with tempfile.TemporaryFile() as private:
        result = subprocess.run(
            ["node", str(here / "journeys.cjs"), str(app), str(evidence)],
            input=native_linux.demo_password(app), text=True, stdout=private, stderr=private,
            env=dict(os.environ, NODE_EXTRA_CA_CERTS=str(app.parent / "localhost.crt")),
            timeout=1200)
    record["browserExit"] = result.returncode

native_linux.sign_in = probe
try:
    with tempfile.TemporaryDirectory(dir=temp, prefix="native-journeys-") as root:
        native_linux.run(Path(root), temp / "feed", record["source"])
    record["runtimeRestoreAndStop"] = True
finally:
    (evidence / "runtime.json").write_text(json.dumps(record, indent=2))
if record.get("browserExit") != 0:
    raise SystemExit("One or more browser checks require private review.")
