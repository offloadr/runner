"""Check the installed packages against the source bundle and leave an inventory in the image."""

import argparse
import csv
from email.parser import Parser
import hashlib
import json
from pathlib import Path
import re


EDITORS = {
    "comfyui": ("comfyui", "Comfy-Org/ComfyUI"),
    "forge-neo": ("sd-webui-forge-neo", "Haoming02/sd-webui-forge-classic"),
}
# CUDA packages are supplied by NVIDIA, outside the Ubuntu source archive.
NVIDIA = {("cuda-cudart", "13.0.96-1"), ("cuda-keyring", "1.1-1"),
          ("nvidia-graphics-drivers-580", "580.126.20-1ubuntu1")}
NGC_SHA256 = "e4196076c5496c4bb5509be61e3d1cddf36b92a449a10ece1779afce3c65e684"


def normalize(name):
    return re.sub(r"[-_.]+", "-", name).lower()


def inventory(root, lock):
    ubuntu = set()
    python = set()
    for entry in csv.DictReader(lock, delimiter="\t"):
        name, version = entry["name"], entry["version"]
        if entry["origin"] == "ubuntu":
            if entry["url"].endswith(".dsc"):
                ubuntu.add((name, version))
        else:
            python.add((normalize(name), version))
    covered = {name for name, _ in python}
    errors = set()
    installed = []
    parser = Parser()
    for paragraph in (root / "var/lib/dpkg/status").read_text(encoding="utf-8").split("\n\n"):
        m = parser.parsestr(paragraph, headersonly=True)
        if m["Status"] != "install ok installed":
            continue
        source = (m["Source"] or m["Package"]).split()
        version = source[1].strip("()") if len(source) > 1 else m["Version"]
        key = (source[0], version)
        if key not in ubuntu and key not in NVIDIA:
            errors.add(f"Ubuntu source {key[0]} {version}")
        installed.append(("dpkg", m["Package"], m["Version"], *key))

    metadata = list(root.glob("opt/venv/lib/python*/site-packages/*.dist-info/METADATA"))
    if not metadata or not installed:
        raise ValueError("Missing Python or dpkg inventory")
    for path in metadata:
        with path.open(encoding="utf-8") as file:
            m = parser.parse(file, headersonly=True)
        name, version = normalize(m["Name"]), m["Version"]
        # Also flag new packages declaring a source obligation, even before they enter the lock.
        terms = [m["License-Expression"] or m["License"] or ""]
        terms.extend(c for c in m.get_all("Classifier", []) if c.startswith("License ::"))
        if name in covered or re.search(r"GPL|Mozilla Public|MPL[- ]|GNU (Lesser |Affero )?General", " ".join(terms), re.I):
            if (name, version) not in python:
                errors.add(f"Python source {name} {version}")
        installed.append(("python", name, version, name, version))

    deps = json.loads((root / "app/RunnerAgent.deps.json").read_text(encoding="utf-8-sig"))
    for package in deps["libraries"]:
        name, version = package.rsplit("/", 1)
        installed.append(("dotnet", name, version, name, version))
    if errors:
        raise ValueError("Update notices/linux/sources.tsv before publishing:\n" + "\n".join(sorted(errors)))
    return sorted(installed)


def record_assets(root, folder):
    # File names such as model indexes do not establish which weights or licenses apply.
    # Record the actual bytes and paths, separately from the package manager inventory.
    editor = root / folder
    if folder == "comfyui":
        assets = editor / "comfy/text_encoders"
    else:
        assets = editor / "backend/huggingface"
    files = [p for p in assets.rglob("*") if p.is_file() and p.suffix not in {".py", ".pyc"}]
    if not files:
        raise ValueError(f"No editor assets found in {assets}")
    if folder == "sd-webui-forge-neo":
        files.extend(p for p in (editor / "modules").rglob("*") if p.suffix in {".ttf", ".woff2"})
    with (root / "app/editor-assets.sha256").open("w", encoding="utf-8") as manifest:
        for path in sorted(files):
            if path.is_symlink() or not path.resolve().is_relative_to(editor.resolve()):
                raise ValueError(f"Unexpected editor asset link: {path}")
            with path.open("rb") as stream:
                digest = hashlib.file_digest(stream, "sha256").hexdigest()
            manifest.write(f"{digest}  {path.relative_to(editor)}\n")


def generate(root, editor, revision, bundle):
    app = root / "app"
    folder, repo = EDITORS[editor]
    for name in (f"{folder}/LICENSE", "usr/share/doc/aria2/copyright", "usr/share/doc/util-linux/copyright",
                 "app/LICENSE.txt", "app/THIRD-PARTY-NOTICES.md", "app/notices/common/protobuf-LICENSE.txt",
                 "app/notices/linux/runtime-NOTICES.txt", "app/notices/linux/components.txt"):
        if not (root / name).read_bytes().strip():
            raise ValueError(f"Empty notice: {name}")
    if hashlib.sha256((root / "NGC-DL-CONTAINER-LICENSE").read_bytes()).hexdigest() != NGC_SHA256:
        raise ValueError("Review updated NVIDIA terms before publication")
    if bundle and (not re.fullmatch(r"ghcr\.io/offloadr/runner-comfyui@sha256:[a-f0-9]{64}", bundle)
                   or not re.fullmatch(r"[a-f0-9]{40}", revision)):
        raise ValueError("Expected a pinned source bundle and full runner revision")
    with (app / "notices/linux/sources.tsv").open(encoding="utf-8", newline="") as lock:
        rows = inventory(root, lock)
    record_assets(root, folder)
    with (app / "installed.tsv").open("w", encoding="utf-8", newline="") as output:
        writer = csv.writer(output, delimiter="\t", lineterminator="\n")
        writer.writerow(("origin", "package", "version", "source", "source_version"))
        writer.writerows(rows)

    source = f"https://github.com/offloadr/runner/tree/{revision}" if revision else "Local build (see your checkout)"
    (app / "SOURCE.txt").write_text(
        f"Runner, VFS shim, Dockerfile and docker-bake.hcl: {source}\n"
        f"Editor source in /{folder}, upstream https://github.com/{repo}\n"
        f"Read the editor commit from the {editor}.sha image label.\n"
        f"Package sources: {bundle or 'Local build, use notices/linux/download-sources.py'}\n"
        "See /app/notices/linux/README.md for retrieval without running the image,\n"
        "/app/installed.tsv for versions and /app/THIRD-PARTY-NOTICES.md for licenses.\n",
        encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("editor", choices=EDITORS)
    parser.add_argument("revision")
    parser.add_argument("bundle")
    args = parser.parse_args()
    generate(Path("/"), args.editor, args.revision, args.bundle)
