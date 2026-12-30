"""Check a successful catalog-only smoke invocation without emitting its log."""

from pathlib import Path
import sys

from evidence import RehearsalError
from run import verify_receipt


def check(stream):
    limit = 1024 * 1024
    log = stream.read(limit + 1)
    if len(log) > limit:
        raise RehearsalError("Catalog log exceeds the smoke check limit")
    verify_receipt(Path("candidate"), log, ("apply", "--catalog-only"))


if __name__ == "__main__":
    try:
        check(sys.stdin.buffer)
    except RehearsalError:
        sys.exit("Missing or inconsistent catalog migration evidence")
    print("Catalog-only migration verified")
