#!/usr/bin/env python3
"""Materialize the pinned source files without unpacking or executing upstream code."""

import argparse
import concurrent.futures
from contextlib import contextmanager
import csv
import hashlib
import os
from pathlib import Path
import re
import secrets
import shutil
import stat
import subprocess
import time
from urllib.parse import urlsplit


def entries(lock):
    hosts = {
        "ubuntu": {"launchpad.net"},
        "pypi": {"files.pythonhosted.org"},
        "upstream": {"codeload.github.com"},
        "native": {"ffmpeg.org", "ftp.gnu.org", "www.gnupg.org", "deb.debian.org", "download.qt.io",
                   "code.videolan.org", "bitbucket.org", "github.com", "www.alsa-project.org"},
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


@contextmanager
def directory(path):
    # Anchor every write to an open directory, even if a cached directory is renamed.
    flags = os.O_DIRECTORY | os.O_NOFOLLOW
    fd = os.open(path.anchor or ".", flags)
    try:
        parts = path.parts[1:] if path.anchor else path.parts
        for part in parts:
            try:
                os.mkdir(part, dir_fd=fd)
            except FileExistsError:
                pass
            child = os.open(part, flags, dir_fd=fd)
            os.close(fd)
            fd = child
        yield fd
    finally:
        os.close(fd)


@contextmanager
def staged(parent, name):
    # Exclusive, private staging. Never truncate an existing path (including a hard link).
    try:
        if not stat.S_ISREG(os.stat(name, dir_fd=parent, follow_symlinks=False).st_mode):
            raise ValueError(f"Unsafe destination for {name}")
    except FileNotFoundError:
        pass
    temp = ".download-" + secrets.token_hex(16)
    fd = os.open(temp, os.O_CREAT | os.O_EXCL | os.O_NOFOLLOW | os.O_RDWR, 0o600, dir_fd=parent)
    try:
        with os.fdopen(fd, "w+b") as output:
            yield output
            os.fchmod(fd, 0o644)
        os.replace(temp, name, src_dir_fd=parent, dst_dir_fd=parent)
    finally:
        try:
            os.unlink(temp, dir_fd=parent)
        except FileNotFoundError:
            pass


def matches(stream, row):
    stream.seek(0, os.SEEK_END)
    if stream.tell() != int(row["size"]):
        return False
    stream.seek(0)
    return hashlib.file_digest(stream, "sha256").hexdigest() == row["sha256"]


def fetch(root, item):
    relative, row = item
    with directory(root / relative.parent) as parent:
        try:
            fd = os.open(relative.name, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK, dir_fd=parent)
        except FileNotFoundError:
            pass
        else:
            with os.fdopen(fd, "rb") as cached:
                if stat.S_ISREG(os.fstat(fd).st_mode) and matches(cached, row):
                    return
        with staged(parent, relative.name) as output:
            if row["origin"] == "bundled":
                with (Path(__file__).parent / row["url"]).open("rb") as source:
                    shutil.copyfileobj(source, output)
            else:
                # curl cannot rewind redirected stdout on retry. Reset the exclusive
                # staging file ourselves so a partial response never prefixes the next one.
                for attempt in range(4):
                    output.seek(0)
                    output.truncate()
                    try:
                        subprocess.run(["curl", "--disable", "--fail", "--silent", "--show-error", "--location",
                                        "--proto", "=https", "--max-time", "300", "--max-filesize", row["size"],
                                        row["url"]], stdout=output, check=True)
                        break
                    except subprocess.CalledProcessError:
                        if attempt == 3:
                            raise
                        time.sleep(2 ** attempt)
            if not matches(output, row):
                raise ValueError(f"Source size or SHA-256 mismatch for {relative}")


def verify_descriptors(root, files):
    # A .dsc by itself omits the actual upstream source and packaging changes.
    index = {path: (row["sha256"], int(row["size"])) for path, row in files}
    for path, row in files:
        if path.suffix != ".dsc":
            continue
        # Some signatures have their own Version header identifying the signing software.
        data = (root / path).read_text(encoding="utf-8").partition("\n-----BEGIN PGP SIGNATURE-----")[0]
        if (re.findall(r"^Source: (.+)$", data, re.MULTILINE) != [row["name"]] or
                re.findall(r"^Version: (.+)$", data, re.MULTILINE) != [row["version"]]):
            raise ValueError(f"Wrong source or version in {path}")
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
    with directory(args.destination) as parent, staged(parent, lock.name) as output:
        output.write(lock.read_bytes())
    print(f"Verified {len(files)} source files against {lock.name}.")


if __name__ == "__main__":
    main()
