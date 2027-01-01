# Runner image: the RunnerAgent, aria2 and the model VFS shim layered on an editor image.
# Build all published variants with `docker buildx bake` (see docker-bake.hcl); the
# defaults below produce the ComfyUI `latest` variant. Build context: repository root.

ARG FINAL_BASE_IMAGE=ghcr.io/offloadr/comfyui-extensions:latest
ARG EDITOR_RUNTIME=comfyui
ARG RUNNER_SUPPORTED_EDITOR_TEMPLATES=comfyui-latest
ARG COMFY_ENTRYPOINT=/comfyui/entrypoint.base.sh
ARG COMFY_WORKDIR=/comfyui
ARG COMFY_PORT=8188
ARG EDITOR_READY_PATH=/system_stats
ARG RUNNER_VFS_ROOTS_VALUE=/comfyui/models
ARG RUNNER_PERSISTENT_RANGE_HYDRATION_VALUE=1

FROM mcr.microsoft.com/dotnet/sdk:10.0.402 AS build
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 \
    NUGET_XMLDOC_MODE=skip

RUN apt-get update && apt-get install -y --no-install-recommends \
      gcc libc6-dev \
  && rm -rf /var/lib/apt/lists/*

ARG BUILD_CONFIGURATION=Release
# Commit the image is built from; recorded in the agent's reported version.
ARG SOURCE_REVISION=

WORKDIR /src

# Restore layer
COPY ["global.json", "Directory.Build.props", "Directory.Packages.props", "./"]
COPY ["src/Offloadr.Runner.Contracts/Offloadr.Runner.Contracts.csproj", "src/Offloadr.Runner.Contracts/"]
COPY ["src/Offloadr.Runner.Core/Offloadr.Runner.Core.csproj", "src/Offloadr.Runner.Core/"]
COPY ["src/Offloadr.Runner.Linux/Offloadr.Runner.Linux.csproj", "src/Offloadr.Runner.Linux/"]
COPY ["src/Offloadr.Runner.Agent/Offloadr.Runner.Agent.csproj", "src/Offloadr.Runner.Agent/"]
RUN dotnet restore "src/Offloadr.Runner.Agent/Offloadr.Runner.Agent.csproj" -r linux-x64

COPY contracts/ contracts/
COPY src/ src/

RUN dotnet publish src/Offloadr.Runner.Agent/Offloadr.Runner.Agent.csproj \
    -c $BUILD_CONFIGURATION -r linux-x64 --self-contained true \
    -o /app/publish \
    -p:UseAppHost=true \
    -p:SourceRevisionId=$SOURCE_REVISION \
    --no-restore

# Build the LD_PRELOAD shim for on-demand model fetching.
RUN mkdir -p /app/publish/vfs \
    && gcc -fPIC -shared -O2 -o /app/publish/vfs/liboffloadr_model_vfs.so \
       src/Offloadr.Runner.Linux/VfsShim/model_vfs.c -ldl -pthread

FROM ${FINAL_BASE_IMAGE} AS final
ARG EDITOR_RUNTIME
ARG RUNNER_SUPPORTED_EDITOR_TEMPLATES
ARG COMFY_ENTRYPOINT
ARG COMFY_WORKDIR
ARG COMFY_PORT
ARG EDITOR_READY_PATH
ARG RUNNER_VFS_ROOTS_VALUE
ARG RUNNER_PERSISTENT_RANGE_HYDRATION_VALUE
ARG SOURCE_REVISION=
# Release version of the image; empty for development builds. Replaces the base image's label.
ARG IMAGE_VERSION=
# The editor image this was built from, pinned by digest at publication; empty for local builds.
# Replaces the labels the editor image carries about its own base.
ARG BASE_IMAGE_NAME=
ARG SOURCE_IMAGE=
ARG BASE_IMAGE_DIGEST=

LABEL org.opencontainers.image.source="https://github.com/offloadr/runner" \
      org.opencontainers.image.revision="${SOURCE_REVISION}" \
      org.opencontainers.image.version="${IMAGE_VERSION}" \
      org.opencontainers.image.licenses="AGPL-3.0-only" \
      org.opencontainers.image.title="Offloadr runner (${EDITOR_RUNTIME})" \
      org.opencontainers.image.base.name="${BASE_IMAGE_NAME}" \
      io.offloadr.runner.sources="${SOURCE_IMAGE}" \
      org.opencontainers.image.base.digest="${BASE_IMAGE_DIGEST}"

WORKDIR /app

ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1

# util-linux provides runuser and ipcrm, which remove a session user's IPC objects.
RUN apt-get update && apt-get install -y --no-install-recommends aria2 util-linux \
  && rm -rf /var/lib/apt/lists/* \
  && test -x /usr/sbin/runuser && test -x /usr/bin/ipcrm

# aria2 runs as this account, never as root. The uid/gid sit above the range useradd hands
# out to session users. The state directory is root-owned and sticky: aria2 adds its session
# file there but cannot replace what the agent keeps in it.
RUN groupadd --gid 62000 offloadr-aria2 \
  && useradd --uid 62000 --gid offloadr-aria2 --no-create-home --home-dir /var/lib/aria2 \
       --shell /usr/sbin/nologin offloadr-aria2 \
  && install -d -o root -g offloadr-aria2 -m 1770 /var/lib/aria2

RUN mkdir -p /opt/offloadr/lib /opt/offloadr/seed/custom_nodes /opt/offloadr/seed/input \
  && if [ -d /comfyui/custom_nodes ]; then cp -a /comfyui/custom_nodes/. /opt/offloadr/seed/custom_nodes/; fi \
  && if [ -d /comfyui/input ]; then cp -a /comfyui/input/. /opt/offloadr/seed/input/; fi \
  && if [ -d /opt/venv ]; then chown -R root:root /opt/venv && chmod -R go-w,a+rX /opt/venv; fi
COPY --from=build /app/publish ./
COPY --from=build /app/publish/vfs /opt/offloadr/lib

COPY LICENSE ./LICENSE.txt
COPY THIRD-PARTY-NOTICES.md ./
COPY notices/common/ ./notices/common/
COPY notices/linux/ ./notices/linux/
# Publication pins the base and passes the anonymous readback digest from
# publish-images.yml to every target. Never label a release as a local build.
RUN --mount=type=bind,source=build/linux-materials.py,target=/tmp/linux-materials.py \
    if [ -n "$BASE_IMAGE_DIGEST" ] && [ -z "$SOURCE_IMAGE" ]; then \
      echo "A release build requires the verified source bundle" >&2; exit 1; \
    fi && \
    /opt/venv/bin/python -IS /tmp/linux-materials.py "$EDITOR_RUNTIME" "$SOURCE_REVISION" "$SOURCE_IMAGE" && \
    if [ -n "$SOURCE_IMAGE" ]; then \
      grep -Fxq "Package sources: $SOURCE_IMAGE" /app/SOURCE.txt; \
    fi

# Nothing in the image may be owned by a uid or gid without an account, since a future session
# user could get that id. The sealed lockdown (RUNNER_SEALED_STORAGE=required at startup, auto
# from the first sealed start) gives an entry whose owner has no account to root with mode 0700
# (its owner bits only), and sessions then lose it (a tool such as uv stops running); a group
# without an account is refused alike. Fix the owner in the image the entry comes from; this
# build does not chown anything.
RUN unowned="$(find / -xdev \( -nouser -o -nogroup \) -print)" \
  && if [ -n "$unowned" ]; then \
       echo "Owned by a uid or gid without an account:" >&2; \
       echo "$unowned" >&2; \
       echo "The sealed storage lockdown (RUNNER_SEALED_STORAGE=required at startup, auto from the first sealed start) gives entries of an owner without an account to root with mode 0700, so sessions lose access; groups without an account are refused alike. Fix the owner in the image they come from." >&2; \
       exit 1; \
     fi

ENV RUNNER_VFS_LIB=/opt/offloadr/lib/liboffloadr_model_vfs.so \
    RUNNER_MODEL_FETCH_SOCKET=/tmp/runner-agent/model-fetch.sock \
    RUNNER_STATUS_FILE=/run/offloadr/status.json \
    ARIA2_USER=offloadr-aria2 \
    ARIA2_REQUIRE_USER=1 \
    EDITOR_RUNTIME=${EDITOR_RUNTIME} \
    EDITOR_READY_PATH=${EDITOR_READY_PATH} \
    RUNNER_SUPPORTED_EDITOR_TEMPLATES=${RUNNER_SUPPORTED_EDITOR_TEMPLATES} \
    COMFY_ENTRYPOINT=${COMFY_ENTRYPOINT} \
    COMFY_WORKDIR=${COMFY_WORKDIR} \
    COMFY_PORT=${COMFY_PORT} \
    RUNNER_VFS_ROOTS=${RUNNER_VFS_ROOTS_VALUE} \
    RUNNER_PERSISTENT_RANGE_HYDRATION=${RUNNER_PERSISTENT_RANGE_HYDRATION_VALUE} \
    RUNNER_VFS_EXTS=.safetensors,.pt,.bin,.ckpt \
    RUNNER_VFS_LOG=0

ENTRYPOINT ["./RunnerAgent"]
