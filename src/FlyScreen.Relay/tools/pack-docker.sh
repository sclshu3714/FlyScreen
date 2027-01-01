#!/usr/bin/env bash
# 打包 FlyScreen.Relay Docker 镜像（构建 / 导出 / 推送）
#
# 用法:
#   ./tools/pack-docker.sh
#   ./tools/pack-docker.sh --tag 1.0.0 --save
#   ./tools/pack-docker.sh --tag 1.0.0 --registry registry.example.com/flyscreen --push
#   ./tools/pack-docker.sh --load ./out/flyscreen-relay-1.0.0.tar
set -euo pipefail

IMAGE_NAME="flyscreen-relay"
TAG=""
REGISTRY=""
SAVE=0
OUT_DIR=""
PUSH=0
NO_CACHE=0
MIRROR=0
NO_PRUNE=0
SDK_IMAGE=""
RUNTIME_IMAGE=""
LOAD_PATH=""

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
RELAY_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
# 上下文为 src/：需同时包含 Relay 引用工程、nuget-local 与版本 targets
SRC_ROOT="$(cd "$RELAY_ROOT/.." && pwd)"
REPO_ROOT="$(cd "$SRC_ROOT/.." && pwd)"
cd "$SRC_ROOT"
cd "$RELAY_ROOT"

usage() {
  sed -n '2,10p' "$0" | sed 's/^# \{0,1\}//'
  exit "${1:-0}"
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --image-name) IMAGE_NAME="$2"; shift 2 ;;
    --tag) TAG="$2"; shift 2 ;;
    --registry) REGISTRY="$2"; shift 2 ;;
    --save) SAVE=1; shift ;;
    --out-dir) OUT_DIR="$2"; shift 2 ;;
    --push) PUSH=1; shift ;;
    --no-cache) NO_CACHE=1; shift ;;
    --mirror) MIRROR=1; shift ;;
    --no-prune) NO_PRUNE=1; shift ;;
    --sdk-image) SDK_IMAGE="$2"; shift 2 ;;
    --runtime-image) RUNTIME_IMAGE="$2"; shift 2 ;;
    --load) LOAD_PATH="$2"; shift 2 ;;
    -h|--help) usage 0 ;;
    *) echo "未知参数: $1" >&2; usage 1 ;;
  esac
done

assert_docker() {
  command -v docker >/dev/null 2>&1 || { echo "未找到 docker 命令" >&2; exit 1; }
  docker info >/dev/null 2>&1 || { echo "Docker 引擎未就绪" >&2; exit 1; }
}

resolve_tag() {
  if [[ -n "$TAG" ]]; then
    echo "$TAG"
    return
  fi
  if command -v git >/dev/null 2>&1; then
    local describe
    describe="$(git -C "$RELAY_ROOT" describe --tags --always --dirty 2>/dev/null || true)"
    if [[ -n "$describe" ]]; then
      echo "${describe//[\/]/}"
      return
    fi
  fi
  date +%Y%m%d.%H%M%S
}

assert_docker

if [[ -n "$LOAD_PATH" ]]; then
  [[ -f "$LOAD_PATH" ]] || { echo "LoadPath 无效: $LOAD_PATH" >&2; exit 1; }
  echo "==> docker load -i $LOAD_PATH"
  docker load -i "$LOAD_PATH"
  echo "完成：已从 $LOAD_PATH 加载镜像"
  exit 0
}

# BuildKit：有 buildx 时启用；远程 TCP 等无 buildx 则用经典 builder
if docker buildx version >/dev/null 2>&1; then
  export DOCKER_BUILDKIT=1
  echo "==> DOCKER_BUILDKIT=1（buildx 可用）"
else
  export DOCKER_BUILDKIT=0
  echo "==> DOCKER_BUILDKIT=0（未检测到 buildx，使用经典 builder）"
fi

RESOLVED_TAG="$(resolve_tag)"
REFS=("${IMAGE_NAME}:latest" "${IMAGE_NAME}:${RESOLVED_TAG}")
if [[ -n "$REGISTRY" ]]; then
  PREFIX="${REGISTRY%/}"
  REFS+=("${PREFIX}/${IMAGE_NAME}:latest" "${PREFIX}/${IMAGE_NAME}:${RESOLVED_TAG}")
fi

DOCKERFILE="$RELAY_ROOT/Dockerfile"
IGNOREFILE="$RELAY_ROOT/.dockerignore"
echo "==> 工程目录: $RELAY_ROOT"
echo "==> 构建上下文: $SRC_ROOT（Relay + Core/WebGateway/ToolSdk/Assets + nuget-local）"
echo "==> 镜像标签: ${REFS[*]}"

[[ -f "$DOCKERFILE" ]] || { echo "未找到 Dockerfile" >&2; exit 1; }
for proj in \
  FlyScreen.Core/FlyScreen.Core.csproj \
  FlyScreen.WebGateway/FlyScreen.WebGateway.csproj \
  FlyScreen.ToolSdk/FlyScreen.ToolSdk.csproj \
  FlyScreen.Assets/FlyScreen.Assets.csproj; do
  [[ -f "$SRC_ROOT/$proj" ]] || { echo "未找到 Docker 构建依赖工程: $SRC_ROOT/$proj" >&2; exit 1; }
done
compgen -G "$SRC_ROOT/nuget-local/FlyScreen.Ui*.nupkg" >/dev/null || {
  echo "未找到控件库 NuGet 包（Docker 构建需要）: $SRC_ROOT/nuget-local" >&2
  exit 1
}
[[ -f "$SRC_ROOT/NuGet.docker.config" ]] || {
  echo "未找到 NuGet.docker.config（Docker 构建需要）: $SRC_ROOT/NuGet.docker.config" >&2
  exit 1
}
VERSION_TARGETS="$REPO_ROOT/build/FlyScreen.Version.targets"
[[ -f "$VERSION_TARGETS" ]] || {
  echo "未找到版本 targets（Docker 构建需要）: $VERSION_TARGETS" >&2
  exit 1
}

if [[ "$MIRROR" -eq 1 ]]; then
  [[ -n "$SDK_IMAGE" ]] || SDK_IMAGE="mcr.m.daocloud.io/dotnet/sdk:10.0"
  [[ -n "$RUNTIME_IMAGE" ]] || RUNTIME_IMAGE="mcr.m.daocloud.io/dotnet/aspnet:10.0"
fi

BUILD_ARGS=(build)
[[ "$NO_CACHE" -eq 1 ]] && BUILD_ARGS+=(--no-cache)
if [[ -n "$SDK_IMAGE" ]]; then
  BUILD_ARGS+=(--build-arg "SDK_IMAGE=$SDK_IMAGE")
  echo "==> SDK_IMAGE=$SDK_IMAGE"
fi
if [[ -n "$RUNTIME_IMAGE" ]]; then
  BUILD_ARGS+=(--build-arg "RUNTIME_IMAGE=$RUNTIME_IMAGE")
  echo "==> RUNTIME_IMAGE=$RUNTIME_IMAGE"
fi
for ref in "${REFS[@]}"; do
  BUILD_ARGS+=(-t "$ref")
done
ASM_VERSION="${RESOLVED_TAG#v}"
ASM_VERSION="${ASM_VERSION#V}"
if [[ "$ASM_VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+ ]]; then
  BUILD_ARGS+=(--build-arg "RELAY_VERSION=$ASM_VERSION")
  echo "==> RELAY_VERSION=$ASM_VERSION"
fi
BUILD_ARGS+=(-f "$DOCKERFILE")
BUILD_ARGS+=("$SRC_ROOT")

# Docker 只读上下文根 .dockerignore；将 Relay 规则暂拷到 src/
CONTEXT_IGNORE="$SRC_ROOT/.dockerignore"
STAGED_IGNORE=0
PREV_IGNORE=""
if [[ -f "$IGNOREFILE" ]]; then
  if [[ -f "$CONTEXT_IGNORE" ]]; then
    PREV_IGNORE="$(cat "$CONTEXT_IGNORE")"
  fi
  cp -f "$IGNOREFILE" "$CONTEXT_IGNORE"
  STAGED_IGNORE=1
  echo "==> 已放置上下文 .dockerignore（排除 bin/obj 与其它工程）"
fi

# csproj Import ../../build/...；上下文为 src/ 时需把仓库 Version.targets 放到 src/build/
STAGED_BUILD_DIR="$SRC_ROOT/build"
STAGED_VERSION_TARGETS="$STAGED_BUILD_DIR/FlyScreen.Version.targets"
CREATED_BUILD_DIR=0
HAD_VERSION_TARGETS=0
PREV_VERSION_TARGETS=""
if [[ ! -d "$STAGED_BUILD_DIR" ]]; then
  mkdir -p "$STAGED_BUILD_DIR"
  CREATED_BUILD_DIR=1
fi
if [[ -f "$STAGED_VERSION_TARGETS" ]]; then
  HAD_VERSION_TARGETS=1
  PREV_VERSION_TARGETS="$(cat "$STAGED_VERSION_TARGETS")"
fi
cp -f "$VERSION_TARGETS" "$STAGED_VERSION_TARGETS"
echo "==> 已放置上下文 build/FlyScreen.Version.targets"

cleanup_ignore() {
  if [[ "$STAGED_IGNORE" -eq 1 ]]; then
    if [[ -n "$PREV_IGNORE" ]]; then
      printf '%s' "$PREV_IGNORE" > "$CONTEXT_IGNORE"
    else
      rm -f "$CONTEXT_IGNORE"
    fi
  fi
  if [[ "$CREATED_BUILD_DIR" -eq 1 ]]; then
    rm -rf "$STAGED_BUILD_DIR"
  elif [[ "$HAD_VERSION_TARGETS" -eq 1 ]]; then
    printf '%s' "$PREV_VERSION_TARGETS" > "$STAGED_VERSION_TARGETS"
  else
    rm -f "$STAGED_VERSION_TARGETS"
  fi
}
trap cleanup_ignore EXIT

echo "==> docker ${BUILD_ARGS[*]}"
set +e
BUILD_LOG="$(docker "${BUILD_ARGS[@]}" 2>&1)"
BUILD_CODE=$?
set -e
[[ -n "$BUILD_LOG" ]] && echo "$BUILD_LOG"
if [[ $BUILD_CODE -ne 0 ]]; then
  if [[ "$DOCKER_BUILDKIT" != "0" ]] && echo "$BUILD_LOG" | grep -qiE 'buildx component is missing|BuildKit is enabled but the buildx'; then
    echo "==> BuildKit/buildx 不可用，回退经典 builder 重试…" >&2
    export DOCKER_BUILDKIT=0
    echo "==> DOCKER_BUILDKIT=0（回退重试）"
    echo "==> docker ${BUILD_ARGS[*]}"
    docker "${BUILD_ARGS[@]}"
  else
    echo "docker build 失败 (exit $BUILD_CODE)" >&2
    exit "$BUILD_CODE"
  fi
fi

if [[ "$NO_PRUNE" -eq 0 ]]; then
  # 去掉本次/历史重建顶掉标签后的悬空镜像；不影响已打标签的 flyscreen-relay:*
  echo "==> docker image prune -f  （清理悬空 <none> 镜像）"
  docker image prune -f || echo "警告: docker image prune 失败，可稍后手动执行: docker image prune -f" >&2
fi

EXPORT_PATH=""
if [[ "$SAVE" -eq 1 ]]; then
  [[ -n "$OUT_DIR" ]] || OUT_DIR="$RELAY_ROOT/out"
  mkdir -p "$OUT_DIR"
  EXPORT_PATH="$OUT_DIR/${IMAGE_NAME}-${RESOLVED_TAG}.tar"
  # 只导出版本标签，避免 load 后出现 latest + 版本两条镜像
  SAVE_REFS=("${IMAGE_NAME}:${RESOLVED_TAG}")
  if [[ -n "$REGISTRY" ]]; then
    SAVE_REFS+=("${REGISTRY%/}/${IMAGE_NAME}:${RESOLVED_TAG}")
  fi
  echo "==> docker save -o $EXPORT_PATH ${SAVE_REFS[*]}  （仅版本标签）"
  docker save -o "$EXPORT_PATH" "${SAVE_REFS[@]}"
  SIZE_MB="$(du -m "$EXPORT_PATH" | awk '{print $1}')"
  echo "已导出: $EXPORT_PATH (${SIZE_MB} MB)"
  echo "  load 后若需 latest: docker tag ${IMAGE_NAME}:${RESOLVED_TAG} ${IMAGE_NAME}:latest"
fi

if [[ "$PUSH" -eq 1 ]]; then
  [[ -n "$REGISTRY" ]] || { echo "使用 --push 时必须指定 --registry" >&2; exit 1; }
  PREFIX="${REGISTRY%/}"
  for ref in "${REFS[@]}"; do
    case "$ref" in
      "${PREFIX}/"*)
        echo "==> docker push $ref"
        docker push "$ref"
        ;;
    esac
  done
fi

PRIMARY="${REFS[0]}"
echo ""
echo "打包完成"
echo "  主镜像: $PRIMARY"
echo "  版本标签: ${IMAGE_NAME}:${RESOLVED_TAG}"
[[ -n "$EXPORT_PATH" ]] && echo "  导出文件: $EXPORT_PATH"
echo ""
echo "本地运行示例:"
echo "  docker run -d --name flyscreen-relay \\"
echo "    -p 8443:8443 -p 9080:9080 -p 15155:15155 -p 8443:8443/udp -p 15156:15156/udp \\"
echo "    -v flyscreen-relay-data:/app/data \\"
echo "    ${IMAGE_NAME}:${RESOLVED_TAG}"
echo "  或: docker tag ${IMAGE_NAME}:${RESOLVED_TAG} ${IMAGE_NAME}:latest && docker compose up -d"
echo "  群晖等面板：请手动加 容器端口 8443 / UDP（STUN；勿填「8443/udp」字面量）"
