"""Seal only purpose-made browser frames and status receipts."""
import io
import os
from pathlib import Path
import re
import zipfile
from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import padding
from cryptography.hazmat.primitives.ciphers.aead import AESGCM

raw = Path(os.environ["RUNNER_TEMP"]) / "journey-evidence"
if not raw.is_dir():
    raise SystemExit(0)
buffer = io.BytesIO()
with zipfile.ZipFile(buffer, "w", zipfile.ZIP_DEFLATED) as archive:
    for entry in sorted(raw.iterdir()):
        if entry.is_symlink() or not entry.is_file() or not re.fullmatch(
            r"(browser|runtime)\.json|C0[23]-[a-z0-9-]+\.(?:png|jpg)", entry.name
        ):
            raise ValueError("Unexpected capture member")
        archive.write(entry, entry.name)
key = AESGCM.generate_key(bit_length=256)
recipient = serialization.load_pem_public_key(Path(__file__).with_name("recipient.pem").read_bytes())
wrapped = recipient.encrypt(key, padding.OAEP(padding.MGF1(hashes.SHA256()), hashes.SHA256(), None))
nonce = os.urandom(12)
header = b"GSR3J1\n" + len(wrapped).to_bytes(2, "big") + wrapped + nonce
out = Path(os.environ["GITHUB_WORKSPACE"]) / "journey-upload"
out.mkdir(exist_ok=False)
(out / "evidence.enc").write_bytes(header + AESGCM(key).encrypt(nonce, buffer.getvalue(), header))
