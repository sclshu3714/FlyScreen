using System.IO;
using System.IO.Compression;
using System.Text;

namespace FlyScreen.Setup.Services;

/// <summary>
/// SSH 远端打包 Relay 镜像：上传上下文 → docker build/save → 拉回 tar。
/// 不依赖本机 docker 客户端。
/// </summary>
internal static class DockerRemotePacker
{
    public static async Task PackAsync(
        string relayRoot,
        string version,
        string outputRoot,
        string host,
        int port,
        string user,
        string? keyPath,
        string? password,
        bool mirror,
        Action<string> log,
        CancellationToken ct)
    {
        if (!Directory.Exists(relayRoot))
            throw new DirectoryNotFoundException("未找到 Relay 工程目录: " + relayRoot);
        if (!File.Exists(Path.Combine(relayRoot, "Dockerfile")))
            throw new FileNotFoundException("未找到 Dockerfile", Path.Combine(relayRoot, "Dockerfile"));

        // Dockerfile 上下文为 src/（Relay + Core/WebGateway/ToolSdk/Assets + nuget-local + Version.targets）
        var srcRoot = Path.GetFullPath(Path.Combine(relayRoot, ".."));
        var repoRoot = Path.GetFullPath(Path.Combine(srcRoot, ".."));
        var nugetLocalRoot = Path.Combine(srcRoot, "nuget-local");
        if (!Directory.Exists(nugetLocalRoot) ||
            Directory.GetFiles(nugetLocalRoot, "FlyScreen.Ui*.nupkg").Length == 0)
            throw new FileNotFoundException("未找到控件库 NuGet 包（Docker 构建需要）", nugetLocalRoot);
        var dockerNuGetConfig = Path.Combine(srcRoot, "NuGet.docker.config");
        if (!File.Exists(dockerNuGetConfig))
            throw new FileNotFoundException("未找到 NuGet.docker.config（Docker 构建需要）", dockerNuGetConfig);
        foreach (var proj in new[]
                 {
                     Path.Combine(srcRoot, "FlyScreen.Core", "FlyScreen.Core.csproj"),
                     Path.Combine(srcRoot, "FlyScreen.WebGateway", "FlyScreen.WebGateway.csproj"),
                     Path.Combine(srcRoot, "FlyScreen.ToolSdk", "FlyScreen.ToolSdk.csproj"),
                     Path.Combine(srcRoot, "FlyScreen.Assets", "FlyScreen.Assets.csproj")
                 })
        {
            if (!File.Exists(proj))
                throw new FileNotFoundException("未找到 Docker 构建依赖工程", proj);
        }

        var versionTargets = Path.Combine(repoRoot, "build", "FlyScreen.Version.targets");
        if (!File.Exists(versionTargets))
            throw new FileNotFoundException("未找到版本 targets（Docker 构建需要）", versionTargets);

        Directory.CreateDirectory(outputRoot);
        var imageTag = version.Trim();
        if (string.IsNullOrEmpty(imageTag))
            throw new ArgumentException("版本标签不能为空。", nameof(version));

        var client = await DockerSshHelper.ConnectAsync(host, port, user, keyPath, password, log, ct)
            .ConfigureAwait(false);
        DockerSshHelper.Session? session = null;
        var remoteWork = "/tmp/flyscreen-relay-pack-" + Guid.NewGuid().ToString("N");
        string? localZip = null;
        try
        {
            session = await DockerSshHelper.BeginSessionAsync(client, password, log, ct)
                .ConfigureAwait(false);
            var docker = session.DockerCommand;
            // mkdir/上传/解压始终不用 sudo；仅 docker build/save/prune 及 root 产物读写跟检测结果走
            log($"SSH 远端打包（无需本机 docker）。docker 调用：{docker}");

            await DockerSshHelper.RunAsync(
                client,
                "mkdir -p " + DockerSshHelper.ShQuote(remoteWork + "/src"),
                log,
                ct,
                TimeSpan.FromSeconds(30)).ConfigureAwait(false);

            localZip = Path.Combine(Path.GetTempPath(), $"flyscreen-relay-ctx-{Guid.NewGuid():N}.zip");
            log("正在打包构建上下文（Relay + Core/WebGateway/ToolSdk/Assets + 控件库包）…");
            var entryCount = CreateContextZip(
                srcRoot, relayRoot, nugetLocalRoot, dockerNuGetConfig, versionTargets, localZip);
            var zipSizeMb = Math.Round(new FileInfo(localZip).Length / (1024.0 * 1024.0), 2);
            if (entryCount < 50)
                throw new InvalidOperationException($"构建上下文异常偏小（仅 {entryCount} 个文件），请检查 Relay 及其引用工程源码是否完整。");
            log($"上传构建上下文 ({zipSizeMb} MB, {entryCount} 文件) → {remoteWork}/ctx.zip（同会话，不开 SFTP）");
            await DockerSshHelper.UploadFileAsync(
                client, localZip, remoteWork + "/ctx.zip", ct, TimeSpan.FromMinutes(15))
                .ConfigureAwait(false);

            log("解压构建上下文…");
            // unzip 优先：部分环境 python zipfile 对路径处理异常会解出空目录
            await DockerSshHelper.RunAsync(
                client,
                "cd " + DockerSshHelper.ShQuote(remoteWork) +
                " && rm -rf src && mkdir -p src" +
                " && (command -v unzip >/dev/null && unzip -oq ctx.zip -d src || python3 -c \"import zipfile; zipfile.ZipFile('ctx.zip').extractall('src')\")" +
                " && test -f src/FlyScreen.Relay/Dockerfile" +
                " && test -f src/FlyScreen.Core/FlyScreen.Core.csproj" +
                " && test -f src/FlyScreen.Core/Services/Tools/Packaging/ToolAssemblyScan.cs" +
                " && test -f src/FlyScreen.WebGateway/FlyScreen.WebGateway.csproj" +
                " && test -f src/FlyScreen.ToolSdk/FlyScreen.ToolSdk.csproj" +
                " && test -f src/FlyScreen.Assets/FlyScreen.Assets.csproj" +
                " && test -f src/nuget-local/FlyScreen.Ui.0.1.0.nupkg" +
                " && test -f src/build/FlyScreen.Version.targets" +
                " && echo \"context files: $(find src -type f | wc -l)\"",
                log,
                ct,
                TimeSpan.FromMinutes(5)).ConfigureAwait(false);

            var buildArgs = new StringBuilder();
            // 引擎往往读不到 SSH 用户的 /tmp；由 tar 把上下文从 stdin 送进 docker build
            buildArgs.Append("tar -C ").Append(DockerSshHelper.ShQuote(remoteWork + "/src")).Append(" -cf - . | ");
            buildArgs.Append(docker).Append(" build");
            if (mirror)
            {
                buildArgs.Append(" --build-arg SDK_IMAGE=mcr.m.daocloud.io/dotnet/sdk:10.0");
                buildArgs.Append(" --build-arg RUNTIME_IMAGE=mcr.m.daocloud.io/dotnet/aspnet:10.0");
                log("使用国内镜像加速（DaoCloud mcr）");
            }

            var asmVersion = imageTag.StartsWith("v", StringComparison.OrdinalIgnoreCase)
                ? imageTag[1..]
                : imageTag;
            if (asmVersion.Length > 0 &&
                System.Text.RegularExpressions.Regex.IsMatch(asmVersion, @"^\d+\.\d+\.\d+"))
            {
                buildArgs.Append(" --build-arg ").Append(DockerSshHelper.ShQuote("RELAY_VERSION=" + asmVersion));
            }

            buildArgs.Append(" -f FlyScreen.Relay/Dockerfile");
            buildArgs.Append(" -t ").Append(DockerSshHelper.ShQuote("flyscreen-relay:" + imageTag));
            buildArgs.Append(" -t ").Append(DockerSshHelper.ShQuote("flyscreen-relay:latest"));
            buildArgs.Append(" -");

            log("远端 docker build …");
            await DockerSshHelper.RunAsync(
                client,
                buildArgs.ToString(),
                log,
                ct,
                TimeSpan.FromMinutes(60)).ConfigureAwait(false);

            var remoteTar = remoteWork + "/flyscreen-relay-" + imageTag + ".tar";
            log("远端 docker save …");
            await DockerSshHelper.RunAsync(
                client,
                docker + " save -o " + DockerSshHelper.ShQuote(remoteTar) +
                " " + DockerSshHelper.ShQuote("flyscreen-relay:" + imageTag),
                log,
                ct,
                TimeSpan.FromMinutes(30)).ConfigureAwait(false);

            // sudo docker save 产物属 root，先 chmod 再下载（下载仍可用 sudo cat 兜底）
            var sudo = DockerSshHelper.GetSudoPrefix(docker);
            if (!string.IsNullOrEmpty(sudo))
            {
                try
                {
                    await DockerSshHelper.RunAsync(
                        client,
                        sudo + " chmod 644 -- " + DockerSshHelper.ShQuote(remoteTar),
                        log,
                        ct,
                        TimeSpan.FromSeconds(30)).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    log("chmod 镜像 tar 跳过: " + ex.Message);
                }
            }

            var localTar = Path.Combine(outputRoot, "flyscreen-relay-" + imageTag + ".tar");
            log("下载镜像 tar → " + localTar);
            await DockerSshHelper.DownloadFileAsync(
                client, remoteTar, localTar, ct, TimeSpan.FromMinutes(30), docker)
                .ConfigureAwait(false);

            var outMb = Math.Round(new FileInfo(localTar).Length / (1024.0 * 1024.0), 2);
            log($"已导出: {localTar} ({outMb} MB)");

            try
            {
                await DockerSshHelper.RunAsync(
                    client,
                    docker + " image prune -f",
                    log,
                    ct,
                    TimeSpan.FromMinutes(5)).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                log("远端 image prune 跳过: " + ex.Message);
            }
        }
        finally
        {
            try
            {
                if (client.IsConnected)
                {
                    // 工作目录里可能有 root 拥有的 tar，优先 sudo 清理
                    var sudo = DockerSshHelper.GetSudoPrefix(session?.DockerCommand);
                    var rm = string.IsNullOrEmpty(sudo)
                        ? "rm -rf -- " + DockerSshHelper.ShQuote(remoteWork)
                        : sudo + " rm -rf -- " + DockerSshHelper.ShQuote(remoteWork);
                    using var cmd = client.CreateCommand(rm);
                    cmd.CommandTimeout = TimeSpan.FromMinutes(2);
                    cmd.Execute();
                }
            }
            catch
            {
                // ignore
            }

            try { session?.DisposeSessionArtifacts(); } catch { /* ignore */ }
            try
            {
                if (client.IsConnected) client.Disconnect();
            }
            catch
            {
                // ignore
            }

            client.Dispose();
            if (localZip != null)
            {
                try { File.Delete(localZip); } catch { /* ignore */ }
            }
        }
    }

    /// <summary>
    /// 打成与本机 pack-docker 一致的 src/ 布局：Relay 引用工程 + nuget-local + Version.targets。
    /// </summary>
    private static int CreateContextZip(
        string srcRoot,
        string relayRoot,
        string nugetLocalRoot,
        string nugetConfigPath,
        string versionTargetsPath,
        string zipPath)
    {
        if (File.Exists(zipPath)) File.Delete(zipPath);
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);

        var count = 0;
        count += AddTree(zip, nugetLocalRoot, "nuget-local");
        count += AddTree(zip, relayRoot, "FlyScreen.Relay");
        count += AddTree(zip, Path.Combine(srcRoot, "FlyScreen.Core"), "FlyScreen.Core");
        count += AddTree(zip, Path.Combine(srcRoot, "FlyScreen.WebGateway"), "FlyScreen.WebGateway");
        count += AddTree(zip, Path.Combine(srcRoot, "FlyScreen.ToolSdk"), "FlyScreen.ToolSdk");
        count += AddTree(zip, Path.Combine(srcRoot, "FlyScreen.Assets"), "FlyScreen.Assets");

        // Dockerfile 内以 NuGet.config 名字读取（本地开发仍用仓库根 NuGet.Config）
        zip.CreateEntryFromFile(nugetConfigPath, "NuGet.docker.config", CompressionLevel.Optimal);
        count++;

        // csproj Import ../../build/FlyScreen.Version.targets；上下文根对应容器 /src，故放到 /build
        zip.CreateEntryFromFile(versionTargetsPath, "build/FlyScreen.Version.targets", CompressionLevel.Optimal);
        count++;

        // 上下文根 dockerignore（与 FlyScreen.Relay/.dockerignore 对齐）
        var ignore = """
            **/bin/
            **/obj/
            **/data/
            **/.vs/
            **/.idea/
            **/*.user
            **/*.suo
            **/out/
            **/dist/
            **/*.tar
            **/*.tar.gz
            FlyScreen.Relay/tools/
            **/*.md
            """;
        var ignoreEntry = zip.CreateEntry(".dockerignore", CompressionLevel.Optimal);
        using (var writer = new StreamWriter(ignoreEntry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
            writer.Write(ignore.Replace("\r\n", "\n"));
        return count + 1;
    }

    private static int AddTree(ZipArchive zip, string directory, string zipPrefix)
    {
        var rootFull = Path.GetFullPath(directory);
        var count = 0;
        foreach (var file in Directory.EnumerateFiles(rootFull, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(rootFull, file).Replace('\\', '/');
            if (ShouldExclude(rel)) continue;
            var entryName = (zipPrefix.TrimEnd('/') + "/" + rel).Replace('\\', '/');
            zip.CreateEntryFromFile(file, entryName, CompressionLevel.Optimal);
            count++;
        }

        return count;
    }

    private static bool ShouldExclude(string relativePath)
    {
        var n = relativePath.Replace('\\', '/');
        if (n.StartsWith("../", StringComparison.Ordinal)) return true;
        var parts = n.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (var p in parts)
        {
            if (p.Equals("bin", StringComparison.OrdinalIgnoreCase)) return true;
            if (p.Equals("obj", StringComparison.OrdinalIgnoreCase)) return true;
            if (p.Equals(".git", StringComparison.OrdinalIgnoreCase)) return true;
            if (p.Equals(".vs", StringComparison.OrdinalIgnoreCase)) return true;
            if (p.Equals(".idea", StringComparison.OrdinalIgnoreCase)) return true;
        }

        // 只排除工程根下的打包脚本/运行数据目录。Core 源码在 Services/Tools，不能按任意 tools 段丢弃。
        if (parts.Length > 0)
        {
            var root = parts[0];
            if (root.Equals("tools", StringComparison.OrdinalIgnoreCase)) return true;
            if (root.Equals("data", StringComparison.OrdinalIgnoreCase)) return true;
            if (root.Equals("out", StringComparison.OrdinalIgnoreCase)) return true;
            if (root.Equals("dist", StringComparison.OrdinalIgnoreCase)) return true;
        }

        if (n.EndsWith(".user", StringComparison.OrdinalIgnoreCase)) return true;
        if (n.EndsWith(".suo", StringComparison.OrdinalIgnoreCase)) return true;
        if (n.EndsWith(".tar", StringComparison.OrdinalIgnoreCase)) return true;
        if (n.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase)) return true;
        if (n.Equals(".dockerignore", StringComparison.OrdinalIgnoreCase)) return true;
        if (n.Equals(".gitignore", StringComparison.OrdinalIgnoreCase)) return true;
        if (n.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
