# Notice sources

Identical texts shared by multiple packages are included once. The links below identify a source for each text. Line endings and trailing whitespace have been normalized.

- [runtime-LICENSE.txt](runtime-LICENSE.txt) from <https://www.nuget.org/packages/Microsoft.NETCore.App.Runtime.linux-x64/10.0.13> (LICENSE.TXT)
- [runtime-NOTICES.txt](runtime-NOTICES.txt) from <https://www.nuget.org/packages/Microsoft.NETCore.App.Runtime.linux-x64/10.0.13> (THIRD-PARTY-NOTICES.TXT)

## Get the materials for your image

Use the digest of the image you received. Docker can read the files without
starting the runner, a GPU or a session. In a new directory, set `image` to
your image reference and run these commands.

```sh
docker pull "$image"
id=$(docker create "$image")
docker cp "$id:/app/SOURCE.txt" .
docker cp "$id:/app/installed.tsv" .
docker cp "$id:/app/editor-assets.sha256" .
# Use /sd-webui-forge-neo instead of /comfyui for Forge images.
docker cp "$id:/comfyui" ./editor
(cd editor && sha256sum -c ../editor-assets.sha256)
docker cp "$id:/app/THIRD-PARTY-NOTICES.md" .
docker cp "$id:/app/LICENSE.txt" .
docker cp "$id:/app/notices" .
docker cp "$id:/NGC-DL-CONTAINER-LICENSE" .
docker rm "$id"
docker image inspect --format '{{json .Config.Labels}}' "$image"
```

`SOURCE.txt` identifies the runner commit containing the agent, VFS shim,
Dockerfile, build scripts and protocol. The labels `comfyui.sha` or
`forge-neo.sha` give the editor commit in the linked repository. The
`org.opencontainers.image.base.name` and `.base.digest` labels identify the
exact editor build. The editor code, extensions and modifications as
installed can also be copied from `/comfyui` or `/sd-webui-forge-neo`.

The file `editor-assets.sha256` records the bundled tokenizer data and
configuration under ComfyUI's `comfy/text_encoders` or Forge's
`backend/huggingface`, plus Forge fonts under `modules`. Paths are relative
to the installed editor directory. The inventory identifies
the files shipped, independently of any later model downloads. Check a
file's own terms before reuse. A tokenizer or configuration file does not
grant permission to use related model weights.

Official builds reference a data-only companion by digest in `SOURCE.txt`
and in the signed runner image's `io.offloadr.runner.sources` label.
The same bundle serves both editor families. Retrieve it free of charge
without a registry account.

```sh
bundle=$(docker image inspect --format '{{ index .Config.Labels "io.offloadr.runner.sources" }}' "$image")
docker pull "$bundle"
id=$(docker create "$bundle" /bin/false)
docker cp "$id:/sources" .
docker rm "$id"
cmp sources/sources.tsv notices/linux/sources.tsv
```

The bundle includes the union of sources for the channels. Match each
`dpkg` row in `installed.tsv` by source name and version under `ubuntu/`.
The .dsc, original archives and Debian or Ubuntu changes include the
distribution's build instructions. For example, use `dpkg-source -x` on
the aria2 .dsc in a clean build directory. NVIDIA's CUDA packages have
separate terms. See the [component guide](../../THIRD-PARTY-NOTICES.md).

`pypi/` and `upstream/` include selected Python source distributions, frontend
source and build recipes. Match Python names ignoring case and treating
hyphens, underscores and periods alike. For the media libraries, PyAV 17.1.0
uses pyav-ffmpeg 8.1.1-2 and PyAV 19.0.2 uses 9.0.2-1. See their `scripts/pkg.py`,
build scripts and patches. Under `native/` the directory names refer to the
recipe version, with shared files included once. Both PyAV builds use
`native/alsa-lib/1.2.14` for their bundled libasound. OpenCV Python builds 93
and 95 include the Linux build instructions for Qt 5.15.19 and FFmpeg
8.1.1 and 9.0.2 respectively. Package notices remain with the binaries.
The pillow-heif 1.8.1 wheel uses libheif 1.23.6, libde265 1.1.3 and
x265 4.3 (shared with the 9.0.2-1 recipe). Its build scripts and the first
two libraries are under `upstream/`. See `components.txt` and the installed
wheel license directories for additional credits and license texts.

`native-libraries.tsv` lists the reviewed SHA-256 values for shared libraries
under the wheels' `.libs` directories and inside the reviewed Python
packages, with paths relative to the virtual environment's `site-packages`. Both OpenCV packages share
`cv2`. Review the actual library and its build recipe before updating a
hash, even when the wheel version is unchanged.

Alternatively, on Linux with Python 3.11+ and curl, run
`python3 notices/linux/download-sources.py sources` from the directory
containing `notices`. This retrieves missing or damaged files from the
listed sources and verifies size, SHA-256 and Ubuntu descriptor membership.
It does not unpack or run upstream code. Local builds omit the registry
companion unless one is supplied.

The LAMER 3.101.0 upstream URL in the [PyAV FFmpeg recipe](https://github.com/PyAV-Org/pyav-ffmpeg/blob/9.0.2-1/scripts/pkg.py)
is no longer available. The archive under `archives/` is the unmodified
copy from the [upstream dependency build](https://github.com/PyAV-Org/pyav-ffmpeg/actions/runs/39271249554).
Its SHA-256 matches the recipe. It is included here and in the registry
bundle with its LGPL 2.1 license and Makefile.
