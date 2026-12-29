#!/usr/bin/env bash
# Build without registry credentials. Validate both archives before permitting either transfer.
set -euo pipefail
cd "$(git rev-parse --show-toplevel)"
[[ "$GITHUB_REPOSITORY" == GhaylStack/ghaylstack ]]
[[ "$GITHUB_SHA" =~ ^[a-f0-9]{40}$ && "$(git rev-parse HEAD)" == "$GITHUB_SHA" ]]
stage="${RUNNER_TEMP:?}/ghayl-reviewed"
names=(ghaylstack-api ghaylstack-db-migrator)
projects=(Api DbMigrator)

identity() {
  skopeo inspect --raw "$1" | sha256sum | cut -d ' ' -f1
}

verify() {
  [[ "$API_DIGEST" =~ ^sha256:[a-f0-9]{64}$ ]]
  [[ "$MIGRATOR_DIGEST" =~ ^sha256:[a-f0-9]{64}$ ]]
  [[ "$MANIFEST_SHA256" =~ ^[a-f0-9]{64}$ ]]
  expected=("${API_DIGEST#sha256:}" "${MIGRATOR_DIGEST#sha256:}")
  for i in 0 1; do
    local path="$stage/${names[$i]}.tar"
    [[ -s "$path" && ! -L "$path" ]]
    local actual
    actual="$(identity "oci-archive:$path")"
    [[ "$actual" == "${expected[$i]}" ]]
  done
  printf '%s  ghaylstack-api\n%s  ghaylstack-db-migrator\n' "${expected[@]}" > "$stage/SHA256SUMS.txt"
  printf '%s  %s\n' "$MANIFEST_SHA256" "$stage/SHA256SUMS.txt" | sha256sum -c --strict -
}

case "${1:-}" in
  build)
    mkdir -m 700 "$stage"
    command -v skopeo > /dev/null
    docker buildx create --driver docker-container --use
    epoch="$(git show -s --format=%ct "$GITHUB_SHA")"
    for i in 0 1; do
      file="$stage/${names[$i]}.tar"
      docker buildx build --platform linux/amd64 --provenance=mode=min --sbom=true \
        --file "src/Host/GhaylStack.${projects[$i]}/Dockerfile" \
        --build-arg "SOURCE_DATE_EPOCH=$epoch" \
        --output "type=oci,dest=$file,rewrite-timestamp=true" .
      id="$(identity "oci-archive:$file")"
      [[ "$id" =~ ^[a-f0-9]{64}$ ]]
      printf '%s  %s\n' "$id" "${names[$i]}"
    done | tee "$stage/observed.txt"
    sha256sum "$stage/observed.txt"
    ;;
  verify)
    verify
    cmp -- "$stage/SHA256SUMS.txt" "$stage/observed.txt"
    ;;
  publish)
    [[ "$GITHUB_REF" == refs/heads/main && "$GITHUB_EVENT_NAME" == workflow_dispatch && "$PUBLISH_APPROVED" == true ]]
    verify
    cmp -- "$stage/SHA256SUMS.txt" "$stage/observed.txt"
    base="docker://ghcr.io/ghaylstack"
    # Never replace an immutable revision tag with different content.
    for i in 0 1; do
      image="$base/${names[$i]}:dev-$GITHUB_SHA"
      if found="$(identity "$image" 2>"$stage/lookup")"; then
        [[ "$found" == "${expected[$i]}" ]]
      else
        grep -Eqi 'manifest unknown|name unknown' "$stage/lookup"
      fi
    done
    for tag in "dev-$GITHUB_SHA" dev-latest; do
      for i in 0 1; do
        image="$base/${names[$i]}:$tag"
        skopeo copy --all --preserve-digests "oci-archive:$stage/${names[$i]}.tar" "$image"
        [[ "$(identity "$image")" == "${expected[$i]}" ]]
      done
    done
    ;;
  *)
    exit 2
    ;;
esac
