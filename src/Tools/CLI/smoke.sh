#!/usr/bin/env bash
# Pass the local feed and the exact version packed for both products.
set -euo pipefail
exec python3 "$(dirname "$0")/consumer.py" "${1:?local feed}" "${2:?exact version}"
