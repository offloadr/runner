# Third-party notices

The runner source code in this repository is licensed under the GNU Affero General Public License v3.0 only (see `LICENSE`). It uses or ships with the components below, each under its own license.

Each distribution contains the runner license, this guide and `SOURCE.txt`.
The applicable texts and attribution are in `notices/common` and either
`notices/windows` or `notices/linux`. Each directory has an index.
The release tag or image revision identifies the matching build scripts.
Third-party restrictions apply only to their respective components.
Nothing here limits rights granted by open-source licenses or mandatory law.

## .NET packages used by the agent

| Package | License |
| --- | --- |
| Aria2.NET | MIT |
| Newtonsoft.Json (via Aria2.NET) | MIT |
| Google.Protobuf | BSD-3-Clause |
| Grpc.Net.Client, Grpc.Net.Common, Grpc.Core.Api, Grpc.Tools (build only) | Apache-2.0 |
| Microsoft.Extensions.* and the .NET runtime (self-contained in the image) | MIT |

## Desktop app (Windows)

| Component | License |
| --- | --- |
| .NET runtime, .NET MAUI, ASP.NET Core (Blazor, Data Protection), System.Drawing.Common | MIT |
| MudBlazor | MIT |
| Velopack (installer and updates) | MIT |
| Microsoft WebView2 SDK | BSD-3-Clause |
| Windows App SDK, including Foundation, WinUI, Widgets and ML | Microsoft Software License Terms |
| Win2D | MIT (see Win2D-LICENSE.txt) |

Read `notices/windows/Component-terms.txt` before using the proprietary components.
The app remembers your acceptance for your Windows account across updates
to the same agreement. Setup and the full update contain these materials. Each Windows release also provides a notices ZIP.

The Microsoft Edge WebView2 Runtime, Docker and the NVIDIA driver are not part of the app; they are installed separately, under their own terms.

For its GPU check the desktop app downloads the [official Ubuntu 24.04 image](https://hub.docker.com/_/ubuntu) directly from Docker Hub. The Windows installer does not include that image.

## Runner container images

Each image layers the agent, `aria2` and the model VFS shim (`liboffloadr_model_vfs.so`, built from `src/Offloadr.Runner.Linux/VfsShim/model_vfs.c`) on a public editor image. The runner license covers the runner code. The base layers include both open-source and proprietary software.

| Layer | Source | License |
| --- | --- | --- |
| Runner agent and VFS shim | this repository | AGPL-3.0-only |
| aria2 (distribution package) | https://github.com/aria2/aria2 | GPL-2.0-or-later with OpenSSL exception |
| ComfyUI images `comfyui-extensions` | https://github.com/offloadr/docker-comfyui (build), https://github.com/Comfy-Org/ComfyUI (application) | MIT (build files), GPL-3.0 (ComfyUI) |
| Forge Neo images `sd-webui-forge-neo` | https://github.com/offloadr/docker-sd-webui-forge-neo (build), https://github.com/Haoming02/sd-webui-forge-classic (application, `neo` branch) | MIT (build files), AGPL-3.0 (Forge Neo) |
| CUDA, ROCm and CPU Python base images | https://github.com/offloadr/base | MIT (build files); bundled frameworks such as PyTorch keep their own licenses |

The ComfyUI extension images also bundle custom nodes and Python packages; each keeps the license stated in its own repository or package metadata.

The image contains the editor source and license in `/comfyui` or
`/sd-webui-forge-neo`. Ubuntu copyright files are under `/usr/share/doc`.
Python notices are under `/opt/venv/lib/python*/site-packages` and in
`/app/notices/linux/components.txt`, which also covers Forge fonts.
See `/app/installed.tsv` and `/app/notices/linux/README.md` for the
package inventory, exact Ubuntu packaging and source retrieval instructions.

### NVIDIA software

This software contains source code provided by NVIDIA Corporation.

Before using a GPU image, read the [NVIDIA Deep Learning Container License](https://gitlab.com/nvidia/container-images/cuda/-/blob/121385f98a06bf94a52326896dddf0b87d83870e/NGC-DL-CONTAINER-LICENSE)
included at `/NGC-DL-CONTAINER-LICENSE` and the applicable component terms
in the NVIDIA package directories. Use of proprietary NVIDIA software is
subject to those terms, including restrictions on hardware, extraction,
redistribution, reverse engineering and providing standalone services.
Keep associated notices intact. NVIDIA retains its rights. Anyone
redistributing these images or offering a hosted service must comply with
the applicable distribution and service conditions. Open-source components
retain their own licenses.
