# FlyScreen.Relay — 自托管信令 + STUN + 中继
# 构建上下文须为 src/（含 Relay 及其项目引用 + nuget-local + build/FlyScreen.Version.targets），例如:
#   tools/pack-docker.ps1
#   DOCKER_BUILDKIT=1 docker build -f FlyScreen.Relay/Dockerfile -t flyscreen-relay .
# （在 src/ 目录执行；脚本会把仓库 build/FlyScreen.Version.targets 暂拷到 src/build/）
#
# 请用 BuildKit（脚本已强制开启），否则旧 builder 会把 SDK 中间阶段落成大量 <none> 镜像。
#
# 国内拉取慢时可换基础镜像前缀，例如:
#   docker build --build-arg SDK_IMAGE=mcr.m.daocloud.io/dotnet/sdk:10.0 \
#                --build-arg RUNTIME_IMAGE=mcr.m.daocloud.io/dotnet/aspnet:10.0 \
#                -f FlyScreen.Relay/Dockerfile -t flyscreen-relay .
ARG SDK_IMAGE=mcr.microsoft.com/dotnet/sdk:10.0
ARG RUNTIME_IMAGE=mcr.microsoft.com/dotnet/aspnet:10.0

FROM ${SDK_IMAGE} AS build
WORKDIR /src
# 控件库 FlyScreen.Ui / FlyScreen.Ui.Icons 随上下文附带 nuget-local 源
COPY NuGet.docker.config NuGet.config
COPY nuget-local/ nuget-local/
# csproj Import ../../build/FlyScreen.Version.targets；WORKDIR /src 时解析为 /build/
COPY build/FlyScreen.Version.targets /build/FlyScreen.Version.targets
COPY FlyScreen.ToolSdk/FlyScreen.ToolSdk.csproj FlyScreen.ToolSdk/
COPY FlyScreen.Assets/FlyScreen.Assets.csproj FlyScreen.Assets/
COPY FlyScreen.Core/FlyScreen.Core.csproj FlyScreen.Core/
COPY FlyScreen.WebGateway/FlyScreen.WebGateway.csproj FlyScreen.WebGateway/
COPY FlyScreen.Relay/FlyScreen.Relay.csproj FlyScreen.Relay/
RUN dotnet restore FlyScreen.Relay/FlyScreen.Relay.csproj
COPY FlyScreen.ToolSdk/ FlyScreen.ToolSdk/
COPY FlyScreen.Assets/ FlyScreen.Assets/
COPY FlyScreen.Core/ FlyScreen.Core/
COPY FlyScreen.WebGateway/ FlyScreen.WebGateway/
COPY FlyScreen.Relay/ FlyScreen.Relay/
# 若上下文误带宿主 Windows obj/assets，会指向 C:\...\NuGetPackages；清掉后在 Linux 内重 restore
ARG RELAY_VERSION=1.0.0
RUN rm -rf FlyScreen.Relay/bin FlyScreen.Relay/obj FlyScreen.Core/bin FlyScreen.Core/obj FlyScreen.WebGateway/bin FlyScreen.WebGateway/obj FlyScreen.ToolSdk/bin FlyScreen.ToolSdk/obj FlyScreen.Assets/bin FlyScreen.Assets/obj \
 && dotnet restore FlyScreen.Relay/FlyScreen.Relay.csproj \
 && dotnet publish FlyScreen.Relay/FlyScreen.Relay.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false /p:Version=${RELAY_VERSION} /p:IgnoreGitVersion=true

FROM ${RUNTIME_IMAGE} AS final
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=
LABEL org.opencontainers.image.title="FlyScreen.Relay" \
      org.opencontainers.image.description="玄鸟自托管信令 + STUN + 中继服务"
# TCP：边缘 / 管理 / Peer。UDP 15156：发现。
# STUN 与边缘同号 UDP 8443：勿写 EXPOSE 8443/udp——群晖等面板会把容器端口填成字面量「8443/udp」；
# 创建容器时请再加一条 8443→8443 / UDP（或 compose 已写好）。
EXPOSE 8443/tcp 8443/udp 9080 15155 15156/udp
ENTRYPOINT ["dotnet", "FlyScreen.Relay.dll"]
