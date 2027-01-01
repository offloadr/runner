#!/usr/bin/env bash
# Publish a data-only companion in the same public registry before moving any runner tags.
set -euo pipefail

repository=ghcr.io/offloadr/runner-comfyui
directory="$(mktemp -d)"
python3 notices/linux/download-sources.py "$directory/sources"
tag="sources-$GITHUB_SHA-$GITHUB_RUN_ID-$GITHUB_RUN_ATTEMPT"
docker buildx build --platform linux/amd64 --provenance=false --push \
  --metadata-file "$directory/metadata.json" -t "$repository:$tag" -f - "$directory/sources" <<'DOCKERFILE'
FROM scratch
COPY . /sources/
DOCKERFILE
digest="$(jq -er '."containerimage.digest" | select(test("^sha256:[a-f0-9]{64}$"))' "$directory/metadata.json")"
image="$repository@$digest"

# Confirm that a recipient without registry credentials can retrieve the pinned bundle.
mkdir "$directory/anonymous"
DOCKER_CONFIG="$directory/anonymous" docker pull "$image"
id="$(docker create "$image" /bin/false)"
trap 'docker rm "$id" >/dev/null' EXIT
docker cp "$id:/sources" "$directory/readback"
diff -qr "$directory/sources" "$directory/readback"
echo "image=$image" >> "$GITHUB_OUTPUT"
echo "Verified source files from anonymous pull of \`$image\` (tag \`$tag\`)." >> "$GITHUB_STEP_SUMMARY"
