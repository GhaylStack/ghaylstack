#!/usr/bin/env bash
set -euo pipefail
cd "$GITHUB_WORKSPACE"
test "${GITHUB_REF:?}" = refs/heads/r3/mobile-capture-qa
test "$(git rev-parse HEAD)" = "$GITHUB_SHA"
git fetch --no-tags --depth=1 origin "$PRODUCT_SOURCE"
git diff --exit-code --quiet "$PRODUCT_SOURCE" HEAD -- . \
  ':(exclude).github/mobile-capture/**' \
  ':(exclude).github/mobile-native/android.sh' \
  ':(exclude).github/mobile-native/ios.sh' \
  ':(exclude).github/workflows/mobile-capture-qa.yml' \
  ':(exclude)clients/mobile/tests/android-smoke.py'
