"""Exercise the real source publication script without a registry, network or Docker daemon."""

import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest


class PublishSourcesTests(unittest.TestCase):
    def run_publish(self, corrupt):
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

            docker = root / "docker"
            docker.write_text("""#!/usr/bin/env bash
set -euo pipefail
case "$1" in
    buildx)
        [[ "$2" == build && "$*" == *" --push "* ]]
        cp -r "${!#}" "$TMPDIR/registry"
        while [[ "$1" != --metadata-file ]]; do shift; done
        printf '{"containerimage.digest":"sha256:%064d"}' 1 > "$2"
        ;;
    pull) [[ "$2" == "$EXPECTED" && -d "$DOCKER_CONFIG" && ! -f "$DOCKER_CONFIG/config.json" ]] ;;
    create) [[ "$2" == "$EXPECTED" ]] && echo container ;;
    cp)
        [[ "$2" == container:/sources ]]
        cp -r "$TMPDIR/registry" "$3"
        if [[ "$CORRUPT" == yes ]]; then echo wrong >> "$3/sources.tsv"; fi
        ;;
    rm) [[ "$2" == container ]] ;;
    *) exit 1 ;;
esac
""")
            docker.chmod(0o755)
            output = root / "output"
            output.touch()
            expected = "ghcr.io/offloadr/runner-comfyui@sha256:" + "1".zfill(64)
            env = dict(os.environ, PATH=f"{root}:{os.environ['PATH']}", TMPDIR=str(root),
                       GITHUB_SHA="a" * 40, GITHUB_RUN_ID="123", GITHUB_RUN_ATTEMPT="1",
                       GITHUB_OUTPUT=str(output), GITHUB_STEP_SUMMARY=str(root / "summary"),
                       EXPECTED=expected, CORRUPT="yes" if corrupt else "no")
            result = subprocess.run(["bash", project / "build/publish-sources.sh"], cwd=root,
                                    env=env, capture_output=True, text=True)
            self.assertEqual(result.returncode == 0, not corrupt, result.stderr + result.stdout)
            self.assertEqual(output.read_text(), "" if corrupt else f"image={expected}\n")

    def test_digest_output_only_after_anonymous_readback(self):
        self.run_publish(False)
        self.run_publish(True)


if __name__ == "__main__":
    unittest.main()
