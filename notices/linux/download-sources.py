#!/usr/bin/env python3
"""Materialize the pinned source files without unpacking or executing upstream code."""

import argparse
import concurrent.futures
import csv
import hashlib
from pathlib import Path
import re
import shutil
import subprocess
from urllib.parse import urlsplit


def entries(lock):
    hosts = {
        "ubuntu": {"launchpad.net"},
        "pypi": {"files.pythonhosted.org"},
        "upstream": {"codeload.github.com"},
        "native": {"ffmpeg.org", "ftp.gnu.org", "www.gnupg.org", "deb.debian.org", "download.qt.io",
                   "code.videolan.org", "bitbucket.org", "github.com"},
    }
    targets = set()
    with lock.open(encoding="utf-8", newline="") as stream:
        for row in csv.DictReader(stream, delimiter="\t"):
            origin, name, version = row["origin"], row["name"], row["version"]
            url = urlsplit(row["url"])
            if origin == "bundled":
                if row["url"] != f"archives/{name}-{version}.tar.gz":
                    raise ValueError(f"Unexpected local file for {name} {version}")
            elif url.scheme != "https" or url.netloc not in hosts[origin] or url.query or url.fragment:
                raise ValueError(f"Unexpected URL for {name} {version}")
            filename = url.path.rsplit("/", 1)[-1] if origin != "upstream" else f"{name}-{version}.tar.gz"
            if not all(re.fullmatch(r"[a-zA-Z0-9][a-zA-Z0-9_+.:~-]*", value) for value in (name, version, filename)):
                raise ValueError(f"Invalid source path for {name} {version}")
            dest = Path(origin, name, version, filename)
            if dest in targets or not re.fullmatch(r"[a-f0-9]{64}", row["sha256"]) or int(row["size"]) <= 0:
                raise ValueError(f"Invalid source record for {dest}")
            targets.add(dest)
            yield dest, row
    if not targets:
        raise ValueError("Empty source inventory")


def matches(path, row):
    if not path.is_file() or path.stat().st_size != int(row["size"]):
        return False
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest() == row["sha256"]


def fetch(root, item):
    relative, row = item
    path = root / relative
    if matches(path, row):
        return
    path.parent.mkdir(parents=True, exist_ok=True)
    temp = path.with_name(path.name + ".part")
    if row["origin"] == "bundled":
        shutil.copyfile(Path(__file__).parent / row["url"], temp)
    else:
        subprocess.run(["curl", "--fail", "--silent", "--show-error", "--location", "--proto", "=https",
                        "--retry", "3", "--max-time", "300", "--max-filesize", row["size"],
                        "--output", str(temp), row["url"]], check=True)
    if not matches(temp, row):
        raise ValueError(f"Source size or SHA-256 mismatch for {relative}")
    temp.replace(path)


def verify_descriptors(root, files):
    # A .dsc by itself omits the actual upstream source and packaging changes.
    index = {path: (row["sha256"], int(row["size"])) for path, row in files}
    for path in index:
        if path.suffix != ".dsc":
            continue
        data = (root / path).read_text(encoding="utf-8")
        checks = re.findall(r"^ ([a-f0-9]{64}) (\d+) (\S+)$", data, re.MULTILINE)
        if not checks or any(index.get(path.parent / name) != (digest, int(size))
                             for digest, size, name in checks):
            raise ValueError(f"Incomplete source set for {path}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("destination", type=Path)
    args = parser.parse_args()
    lock = Path(__file__).with_name("sources.tsv")
    files = list(entries(lock))
    with concurrent.futures.ThreadPoolExecutor(5) as pool:
        list(pool.map(lambda item: fetch(args.destination, item), files))
    verify_descriptors(args.destination, files)
    shutil.copyfile(lock, args.destination / lock.name)
    print(f"Verified {len(files)} source files against {lock.name}.")


if __name__ == "__main__":
    main()
