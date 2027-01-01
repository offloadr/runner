"""Exercise the release inventory and the source verifier without network or container access."""

import hashlib
from pathlib import Path
import runpy
import tempfile
import unittest


root = Path(__file__).resolve().parents[1]
materials = runpy.run_path(str(root / "build/linux-materials.py"))
linux = root / "notices/linux"
sources = runpy.run_path(str(linux / "download-sources.py"))


class LinuxMaterialsTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.status = self.root / "var/lib/dpkg/status"
        self.status.parent.mkdir(parents=True)
        self.status.write_text("Package: util-linux-extra\nStatus: install ok installed\n"
                               "Source: util-linux (2:1.0)\nVersion: 2:1.0+b1\n")
        self.meta = self.root / "opt/venv/lib/python3.12/site-packages/test.dist-info/METADATA"
        self.meta.parent.mkdir(parents=True)
        self.meta.write_text("Name: Some_Package\nVersion: 3\nLicense-Expression: GPL-3.0-only\n")
        (self.root / "app").mkdir()
        (self.root / "app/RunnerAgent.deps.json").write_text('{"libraries":{"example/1.0":{}}}')

    def inventory(self):
        return materials["inventory"](self.root, [
            "origin\tname\tversion\turl\n",
            "ubuntu\tutil-linux\t2:1.0\tpath.dsc\n",
            "upstream\tsome-package\t3\tpath\n",
        ])

    def test_asset_hashes_are_relative_to_editor_and_exclude_code(self):
        assets = self.root / "comfyui/comfy/text_encoders"
        assets.mkdir(parents=True)
        (assets / "tokenizer.json").write_bytes(b"abc")
        (assets / "code.py").touch()
        materials["record_assets"](self.root, "comfyui")
        self.assertEqual((self.root / "app/editor-assets.sha256").read_text(),
                         hashlib.sha256(b"abc").hexdigest() + "  comfy/text_encoders/tokenizer.json\n")

    def test_inventory_uses_source_version_and_normalizes_python_names(self):
        rows = self.inventory()
        self.assertIn(("dpkg", "util-linux-extra", "2:1.0+b1", "util-linux", "2:1.0"), rows)
        self.assertIn(("python", "some-package", "3", "some-package", "3"), rows)
        self.assertIn(("dotnet", "example", "1.0", "example", "1.0"), rows)

    def test_ubuntu_and_python_version_drift(self):
        self.status.write_text(self.status.read_text().replace("(2:1.0)", "(2:2.0)"))
        self.meta.write_text("Name: Some-Package\nVersion: 4\n")
        with self.assertRaisesRegex(ValueError, "(?s)some-package 4.*util-linux 2:2.0"):
            self.inventory()

    def test_unknown_copyleft_package(self):
        self.meta.write_text("Name: New\nVersion: 2\nClassifier: License :: OSI Approved :: GNU GPL\n")
        with self.assertRaisesRegex(ValueError, "Python source new 2"):
            self.inventory()

    def test_release_lock_has_unique_safe_destinations_and_ubuntu_sources(self):
        files = list(sources["entries"](linux / "sources.tsv"))
        names = {path.parts[1] for path, _ in files if path.suffix == ".dsc"}
        self.assertTrue({"aria2", "util-linux"}.issubset(names))
        self.assertTrue(any(row["name"] == "comfyui-frontend-package" for _, row in files))

    def test_source_hash_and_descriptor_require_the_matching_patch(self):
        patch = self.root / "example.debian.tar.xz"
        patch.write_bytes(b"abc")
        sha = hashlib.sha256(b"abc").hexdigest()
        row = {"size": "3", "sha256": sha}
        self.assertTrue(sources["matches"](patch, row))
        patch.write_bytes(b"bad")
        self.assertFalse(sources["matches"](patch, row))
        dsc = self.root / "example.dsc"
        dsc.write_text(f"Checksums-Sha256:\n {sha} 3 {patch.name}\n")
        files = [(Path(dsc.name), row)]
        with self.assertRaisesRegex(ValueError, "Incomplete"):
            sources["verify_descriptors"](self.root, files)
        sources["verify_descriptors"](self.root, [*files, (Path(patch.name), row)])

    def test_rejects_traversal_and_unexpected_hosts(self):
        lock = self.root / "sources.tsv"
        for name, url in [("..", "https://launchpad.net/example.dsc"), ("pkg", "https://example.org/a")]:
            lock.write_text(f"origin\tname\tversion\tsha256\tsize\turl\nubuntu\t{name}\t1\t{'a'*64}\t1\t{url}\n")
            with self.assertRaises(ValueError):
                list(sources["entries"](lock))


if __name__ == "__main__":
    unittest.main()
