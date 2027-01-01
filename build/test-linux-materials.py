"""Exercise the release inventory and the source verifier without network or container access."""

import hashlib
from pathlib import Path
import runpy
import subprocess
import tempfile
import unittest
from unittest.mock import patch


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
        self.status.write_text("Package: util-linux-extra\nStatus: hold ok installed\n"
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
        (self.root / "app/editor-assets.sha256").rename(self.root / "editor-assets.sha256")
        subprocess.run(["sha256sum", "--check", "--quiet", "../editor-assets.sha256"],
                       cwd=self.root / "comfyui", check=True)
        self.assertEqual((self.root / "editor-assets.sha256").read_text(),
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

    def test_source_hash_and_descriptor_require_the_matching_patch_and_version(self):
        patch = self.root / "example.debian.tar.xz"
        patch.write_bytes(b"abc")
        sha = hashlib.sha256(b"abc").hexdigest()
        row = {"name": "example", "version": "2:1.0", "size": "3", "sha256": sha}
        with patch.open("rb") as stream:
            self.assertTrue(sources["matches"](stream, row))
            self.assertFalse(sources["matches"](stream, dict(row, sha256="0" * 64)))
        dsc = self.root / "example.dsc"
        dsc.write_text(f"Source: example\nVersion: 2:1.0\nChecksums-Sha256:\n {sha} 3 {patch.name}\n"
                       "-----BEGIN PGP SIGNATURE-----\nVersion: signing tool\n")
        descriptor = dict(row, sha256=hashlib.sha256(dsc.read_bytes()).hexdigest(), size=str(dsc.stat().st_size))
        files = [(Path(dsc.name), descriptor), (Path(patch.name), row)]
        with self.assertRaisesRegex(ValueError, "Incomplete"):
            sources["verify_descriptors"](self.root, files[:1])
        sources["verify_descriptors"](self.root, files)
        for override in ({"version": "2:2.0"}, {"name": "different"}):
            with self.assertRaisesRegex(ValueError, "Wrong source or version"):
                sources["verify_descriptors"](self.root, [(p, dict(r, **override)) for p, r in files])

    def test_downloader_never_overwrites_a_symlink_target(self):
        relative, row = next(item for item in sources["entries"](linux / "sources.tsv")
                             if item[1]["origin"] == "bundled")
        cache = self.root / "cache"
        cache.mkdir()
        outside = self.root / "outside"
        outside.mkdir()
        sentinel = outside / relative.name
        sentinel.write_bytes(b"keep")
        parent = cache / relative.parent
        parent.parent.mkdir(parents=True)
        parent.symlink_to(outside, target_is_directory=True)
        with self.assertRaises(OSError):
            sources["fetch"](cache, (relative, row))
        self.assertEqual(list(outside.iterdir()), [sentinel])
        parent.unlink()
        parent.mkdir()
        target = cache / relative
        target.symlink_to(sentinel)
        with self.assertRaises(OSError):
            sources["fetch"](cache, (relative, row))
        target.unlink()
        target.with_name(target.name + ".part").symlink_to(sentinel)
        sources["fetch"](cache, (relative, row))
        self.assertEqual(target.read_bytes(), (linux / row["url"]).read_bytes())
        self.assertEqual(sentinel.read_bytes(), b"keep")
        (cache / "sources.tsv").symlink_to(sentinel)
        with self.assertRaises(ValueError), sources["directory"](cache) as parent_fd:
            with sources["staged"](parent_fd, "sources.tsv") as output:
                output.write(b"changed")
        self.assertEqual(sentinel.read_bytes(), b"keep")

    def test_retry_discards_a_partial_download(self):
        row = {"origin": "upstream", "url": "https://example.org/archive",
               "size": "5", "sha256": hashlib.sha256(b"whole").hexdigest()}
        calls = []

        def download(command, *, stdout, check):
            calls.append(command)
            if len(calls) == 1:
                stdout.write(b"par")
                raise subprocess.CalledProcessError(28, command)
            stdout.write(b"whole")

        with patch("subprocess.run", side_effect=download), patch("time.sleep"):
            sources["fetch"](self.root, (Path("archive"), row))
        self.assertEqual(len(calls), 2)
        self.assertEqual((self.root / "archive").read_bytes(), b"whole")

    def test_same_wheel_version_with_rebuilt_native_library_is_rejected(self):
        library = self.meta.parents[1] / "some_package.libs/libavcodec.so.62"
        library.parent.mkdir()
        library.write_bytes(b"reviewed")
        digest = hashlib.sha256(library.read_bytes()).hexdigest()
        lock = ["editor\tpackage\tversion\tsha256\tpath\n",
                f"comfyui\tsome-package\t3\t{digest}\tsome_package.libs/libavcodec.so.62\n"]
        materials["verify_native"](self.root, "comfyui", self.inventory(), lock)
        extra = self.meta.parents[1] / "pillow_heif/codecs/new.so"
        extra.parent.mkdir(parents=True)
        extra.write_bytes(b"additional codec")
        with self.assertRaisesRegex(ValueError, "pillow_heif/codecs/new.so"):
            materials["verify_native"](self.root, "comfyui", self.inventory(), lock)
        extra.unlink()
        library.write_bytes(b"relinked")
        with self.assertRaisesRegex(ValueError, "Review native library"):
            materials["verify_native"](self.root, "comfyui", self.inventory(), lock)
        library.unlink()
        with self.assertRaisesRegex(ValueError, "Missing native library"):
            materials["verify_native"](self.root, "comfyui", self.inventory(), lock)

    def test_media_package_needs_the_native_source(self):
        self.meta.write_text("Name: av\nVersion: 19.0.2\n")
        with self.assertRaisesRegex(ValueError, "Native source ffmpeg 9.0.2-1") as failure:
            self.inventory()
        self.assertIn("Native source alsa-lib 1.2.14", str(failure.exception))

    def test_media_package_needs_its_own_recipe_with_all_native_sources_present(self):
        self.meta.write_text("Name: opencv-python\nVersion: 5.0.0.93\nLicense-Expression: Apache-2.0\n")
        lock = ["origin\tname\tversion\turl\n",
                "ubuntu\tutil-linux\t2:1.0\tpath.dsc\n",
                "native\tqt\t5.15.19\tpath\n",
                "native\tffmpeg\t8.1.1-2\tpath\n"]
        with self.assertRaisesRegex(ValueError, "Python source opencv-python 5.0.0.93"):
            materials["inventory"](self.root, lock)
        materials["inventory"](self.root, [*lock, "upstream\topencv-python\t5.0.0.93\tpath\n"])

    def test_held_package_still_requires_source(self):
        with self.assertRaisesRegex(ValueError, "Ubuntu source util-linux 2:1.0"):
            materials["inventory"](self.root, ["origin\tname\tversion\turl\n",
                                               "upstream\tsome-package\t3\tpath\n"])

    def test_rejects_traversal_and_unexpected_hosts(self):
        lock = self.root / "sources.tsv"
        for name, url in [("..", "https://launchpad.net/example.dsc"), ("pkg", "https://example.org/a")]:
            lock.write_text(f"origin\tname\tversion\tsha256\tsize\turl\nubuntu\t{name}\t1\t{'a'*64}\t1\t{url}\n")
            with self.assertRaises(ValueError):
                list(sources["entries"](lock))


if __name__ == "__main__":
    unittest.main()
