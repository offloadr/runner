#!/usr/bin/env bash
# Publish a data-only companion in the same public registry before moving any runner tags.
set -euo pipefail

repository=ghcr.io/offloadr/runner-comfyui
directory="$(mktemp -d)"
id=
local_image="offloadr-source-check:${directory##*/}"
cleanup() {
  if [[ -n "$id" ]]; then docker rm "$id" >/dev/null || true; fi
  docker image rm "$local_image" >/dev/null 2>&1 || true
  rm -rf -- "$directory"
}
trap cleanup EXIT
python3 notices/linux/download-sources.py "$directory/sources"
tag="sources-$GITHUB_SHA-$GITHUB_RUN_ID-$GITHUB_RUN_ATTEMPT"
docker buildx build --platform linux/amd64 --provenance=false --push \
  --metadata-file "$directory/metadata.json" -t "$repository:$tag" -f - "$directory/sources" <<'DOCKERFILE'
FROM scratch
COPY . /sources/
DOCKERFILE
digest="$(jq -er '."containerimage.digest" | select(test("^sha256:[a-f0-9]{64}$"))' "$directory/metadata.json")"
image="$repository@$digest"

# Require an anonymous registry read even on hosts with a Docker credential helper.
skopeo copy --src-no-creds "docker://$image" "docker-daemon:$local_image"
id="$(docker create --pull=never "$local_image" /bin/false)"
docker cp "$id:/sources" "$directory/readback"
diff -qr "$directory/sources" "$directory/readback"
echo "image=$image" >> "$GITHUB_OUTPUT"
echo "Verified source files from anonymous pull of \`$image\` (tag \`$tag\`)." >> "$GITHUB_STEP_SUMMARY"
