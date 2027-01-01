"""Exercise the real source publication script without a registry, network or Docker daemon."""

import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest


class PublishSourcesTests(unittest.TestCase):
    def run_publish(self, scenario):
        project = Path(__file__).resolve().parents[1]
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            # Use one real, locally bundled entry so the normal downloader runs offline.
            linux = root / "notices/linux"
            linux.mkdir(parents=True)
            source = project / "notices/linux"
            shutil.copyfile(source / "download-sources.py", linux / "download-sources.py")
            shutil.copytree(source / "archives", linux / "archives")
            lines = (source / "sources.tsv").read_text().splitlines()
            (linux / "sources.tsv").write_text("\n".join([lines[0], *[l for l in lines if l.startswith("bundled\t")]]) + "\n")

            scratch = root / "scratch"
            scratch.mkdir()
            skopeo = root / "skopeo"
            skopeo.write_text("""#!/usr/bin/env bash
set -euo pipefail
[[ "$1" == copy && "$2" == --src-no-creds && "$3" == "docker://$EXPECTED" ]]
[[ "$4" == docker-daemon:offloadr-source-check:* ]]
if [[ "$SCENARIO" == private ]]; then exit 1; fi
echo "${4#docker-daemon:}" > "$TMPDIR/local-image"
""")
            skopeo.chmod(0o755)
            docker = root / "docker"
            docker.write_text("""#!/usr/bin/env bash
set -euo pipefail
case "$1" in
    buildx)
        [[ "$2" == build && "$*" == *" --push "* ]]
        cp -r "${!#}" "$TMPDIR/../registry"
        while [[ "$1" != --metadata-file ]]; do shift; done
        printf '{"containerimage.digest":"sha256:%064d"}' 1 > "$2"
        ;;
    create)
        [[ "$2" == --pull=never && "$3" == "$(cat "$TMPDIR/local-image")" ]]
        touch "$TMPDIR/container"
        echo container
        ;;
    cp)
        [[ "$2" == container:/sources ]]
        cp -r "$TMPDIR/../registry" "$3"
        if [[ "$SCENARIO" == corrupt ]]; then echo wrong >> "$3/sources.tsv"; fi
        ;;
    rm) [[ "$2" == container ]] && rm "$TMPDIR/container" ;;
    image) [[ "$2" == rm && "$3" == "$(cat "$TMPDIR/local-image")" ]] && rm "$TMPDIR/local-image" ;;
    *) exit 1 ;;
esac
""")
            docker.chmod(0o755)
            output = root / "output"
            output.touch()
            expected = "ghcr.io/offloadr/runner-comfyui@sha256:" + "1".zfill(64)
            env = dict(os.environ, PATH=f"{root}:{os.environ['PATH']}", TMPDIR=str(scratch),
                       GITHUB_SHA="a" * 40, GITHUB_RUN_ID="123", GITHUB_RUN_ATTEMPT="1",
                       GITHUB_OUTPUT=str(output), GITHUB_STEP_SUMMARY=str(root / "summary"),
                       EXPECTED=expected, SCENARIO=scenario)
            result = subprocess.run(["bash", project / "build/publish-sources.sh"], cwd=root,
                                    env=env, capture_output=True, text=True)
            self.assertEqual(result.returncode == 0, scenario == "public", result.stderr + result.stdout)
            self.assertEqual(output.read_text(), f"image={expected}\n" if scenario == "public" else "")
            self.assertEqual(list(scratch.iterdir()), [])

    def test_digest_output_only_after_anonymous_readback(self):
        for scenario in ("public", "private", "corrupt"):
            with self.subTest(scenario=scenario):
                self.run_publish(scenario)


if __name__ == "__main__":
    unittest.main()
