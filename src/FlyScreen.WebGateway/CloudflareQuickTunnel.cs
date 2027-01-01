using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen.WebGateway;

/// <summary>把本机浏览器投影口暴露为临时 HTTPS 地址。先试 Cloudflare 快速隧道，429 或失败时改走 SSH 备用入口。</summary>
public sealed class CloudflareQuickTunnel : IAsyncDisposable
{
    public const string Version = "2026.12.2";

    private Process? _process;
    private readonly StringBuilder _log = new();

    public string? PublicUrl { get; private set; }
    public string? LastError { get; private set; }

    public async Task<(bool Ok, string? Url, string? Error)> StartAsync(
        int localPort,
        string? allowedMail,
        Action<string>? status,
        CancellationToken ct = default)
    {
        await StopAsync().ConfigureAwait(false);
        LastError = null;
        PublicUrl = null;
        lock (_log) _log.Clear();
        try
        {
            var cloudflareUrl = await TryStartCloudflareAsync(localPort, allowedMail, status, ct)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(cloudflareUrl))
                return Succeed(cloudflareUrl, status);

            var cloudflareError = HumanizeCloudflareError(LastError);
            KillProcess();
            status?.Invoke(cloudflareError + "，改用备用外网入口…");
            if (!string.IsNullOrWhiteSpace(allowedMail))
                status?.Invoke("备用入口仍须安全密码；邮箱验证只在 Cloudflare 隧道上生效。");

            var fallbackUrl = await TryStartSshFallbackAsync(localPort, status, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(fallbackUrl))
                return Succeed(fallbackUrl, status);

            await StopAsync().ConfigureAwait(false);
            var fallbackError = LastError ?? "备用外网入口未给出地址";
            return Fail(cloudflareError + "；" + fallbackError);
        }
        catch (OperationCanceledException)
        {
            await StopAsync().ConfigureAwait(false);
            return Fail("外网隧道已取消");
        }
        catch (Exception ex)
        {
            await StopAsync().ConfigureAwait(false);
            return Fail(DescribeError(ex));
        }
    }

    private (bool Ok, string? Url, string? Error) Succeed(string url, Action<string>? status)
    {
        PublicUrl = url;
        BrowserProjectionWan.PublicUrl = url;
        status?.Invoke("外网观看地址 " + url);
        return (true, url, null);
    }

    private async Task<string?> TryStartCloudflareAsync(
        int localPort,
        string? allowedMail,
        Action<string>? status,
        CancellationToken ct)
    {
        status?.Invoke("正在准备 cloudflared…");
        var exe = await EnsureBinaryAsync(status, ct).ConfigureAwait(false);
        var args = new StringBuilder();
        args.Append("tunnel --no-autoupdate --url http://127.0.0.1:").Append(localPort);
        if (!string.IsNullOrWhiteSpace(allowedMail))
        {
            args.Append(" --allowed-mail \"");
            args.Append(allowedMail.Trim().Replace("\"", "", StringComparison.Ordinal));
            args.Append('"');
        }

        var psi = new ProcessStartInfo
        {
            FileName = exe,
            Arguments = args.ToString(),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        if (!proc.Start())
        {
            LastError = "无法启动 cloudflared";
            return null;
        }

        _process = proc;
        status?.Invoke("正在建立外网隧道…");
        var url = await WaitForUrlAsync(
                proc,
                TimeSpan.FromSeconds(35),
                ct,
                BrowserProjectionWan.TryParseQuickTunnelUrl,
                IsCloudflareFatal)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(url))
            LastError ??= "cloudflared 未给出 trycloudflare 地址";
        return url;
    }

    private async Task<string?> TryStartSshFallbackAsync(
        int localPort,
        Action<string>? status,
        CancellationToken ct)
    {
        var ssh = FindSsh();
        if (ssh == null)
        {
            LastError = "本机没有 ssh，无法建立备用外网入口";
            return null;
        }

        var psi = new ProcessStartInfo
        {
            FileName = ssh,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        psi.ArgumentList.Add("-T");
        psi.ArgumentList.Add("-o");
        psi.ArgumentList.Add("BatchMode=yes");
        psi.ArgumentList.Add("-o");
        psi.ArgumentList.Add("StrictHostKeyChecking=accept-new");
        psi.ArgumentList.Add("-o");
        psi.ArgumentList.Add("ServerAliveInterval=30");
        psi.ArgumentList.Add("-o");
        psi.ArgumentList.Add("ExitOnForwardFailure=yes");
        psi.ArgumentList.Add("-R");
        psi.ArgumentList.Add("80:127.0.0.1:" + localPort);
        psi.ArgumentList.Add("nokey@localhost.run");

        var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        if (!proc.Start())
        {
            LastError = "无法启动 ssh 备用隧道";
            return null;
        }

        _process = proc;
        LastError = null;
        lock (_log) _log.Clear();
        status?.Invoke("正在建立备用外网隧道…");
        var url = await WaitForUrlAsync(
                proc,
                TimeSpan.FromSeconds(25),
                ct,
                BrowserProjectionWan.TryParseFallbackTunnelUrl,
                IsSshFatal)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(url))
            LastError ??= "备用外网入口未给出地址";
        return url;
    }

    public Task StopAsync()
    {
        PublicUrl = null;
        BrowserProjectionWan.Reset();
        KillProcess();
        return Task.CompletedTask;
    }

    private void KillProcess()
    {
        var proc = _process;
        _process = null;
        if (proc == null) return;
        try
        {
            if (!proc.HasExited)
                proc.Kill(entireProcessTree: true);
        }
        catch { /* ignore */ }

        try { proc.Dispose(); } catch { /* ignore */ }
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private (bool Ok, string? Url, string? Error) Fail(string error)
    {
        LastError = error;
        return (false, null, error);
    }

    private async Task<string?> WaitForUrlAsync(
        Process proc,
        TimeSpan timeout,
        CancellationToken ct,
        Func<string?, string?> parse,
        Func<string, bool>? isFatal = null)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(timeout);
        var found = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fatal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        void OnLine(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            lock (_log)
            {
                if (_log.Length < 4000) _log.AppendLine(line);
            }

            var url = parse(line);
            if (url != null) found.TrySetResult(url);
            if (line.Contains("failed", StringComparison.OrdinalIgnoreCase)
                || line.Contains("error", StringComparison.OrdinalIgnoreCase)
                || line.Contains("429", StringComparison.OrdinalIgnoreCase)
                || line.Contains("1015", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Permission denied", StringComparison.OrdinalIgnoreCase))
                LastError = line.Trim();
            if (isFatal != null && isFatal(line))
            {
                LastError = line.Trim();
                fatal.TrySetResult(true);
            }
        }

        proc.OutputDataReceived += (_, e) => OnLine(e.Data);
        proc.ErrorDataReceived += (_, e) => OnLine(e.Data);
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        var exit = proc.WaitForExitAsync(linked.Token);
        var done = await Task.WhenAny(found.Task, exit, fatal.Task).ConfigureAwait(false);
        if (found.Task.IsCompletedSuccessfully)
            return found.Task.Result;
        if (fatal.Task.IsCompletedSuccessfully)
            return null;
        if (proc.HasExited)
        {
            LastError ??= "外网隧道进程已退出，代码 " + proc.ExitCode;
            return null;
        }

        try { await found.Task.WaitAsync(linked.Token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            LastError ??= "等待外网地址超时";
        }

        return found.Task.IsCompletedSuccessfully ? found.Task.Result : null;
    }

    private static bool IsCloudflareFatal(string line)
        => line.Contains("429", StringComparison.OrdinalIgnoreCase)
           || line.Contains("1015", StringComparison.OrdinalIgnoreCase)
           || line.Contains("failed to request quick tunnel", StringComparison.OrdinalIgnoreCase);

    private static bool IsSshFatal(string line)
        => line.Contains("Permission denied (", StringComparison.OrdinalIgnoreCase)
           || line.StartsWith("Permission denied", StringComparison.OrdinalIgnoreCase)
           || line.Contains("Could not resolve hostname", StringComparison.OrdinalIgnoreCase)
           || line.Contains("Connection timed out", StringComparison.OrdinalIgnoreCase)
           || line.Contains("Connection refused", StringComparison.OrdinalIgnoreCase)
           || line.Contains("REMOTE HOST IDENTIFICATION HAS CHANGED", StringComparison.OrdinalIgnoreCase);

    private static async Task<string> EnsureBinaryAsync(Action<string>? status, CancellationToken ct)
    {
        foreach (var candidate in LocalCandidates())
        {
            if (File.Exists(candidate)) return candidate;
        }

        var cache = CachePath();
        if (CacheLooksReady(cache))
            return cache;

        status?.Invoke("正在下载 cloudflared " + Version + "…");
        Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
        var asset = AssetName();
        var tmp = cache + ".download";
        try { if (File.Exists(tmp)) File.Delete(tmp); }
        catch { tmp = cache + "." + Guid.NewGuid().ToString("N") + ".download"; }

        Exception? last = null;
        var downloaded = false;
        foreach (var url in DownloadUrls(asset))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var timeout = url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)
                    ? TimeSpan.FromSeconds(25)
                    : TimeSpan.FromMinutes(2);
                using var http = new HttpClient { Timeout = timeout };
                http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("FlyScreen", "1.1"));
                await using var src = await http.GetStreamAsync(url, ct).ConfigureAwait(false);
                await using (var dst = File.Create(tmp))
                    await src.CopyToAsync(dst, ct).ConfigureAwait(false);
                if (!HashMatches(tmp, ExpectedHash()))
                {
                    try { File.Delete(tmp); } catch { /* ignore */ }
                    last = new InvalidOperationException("cloudflared 下载校验失败");
                    continue;
                }

                downloaded = true;
                break;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                last = ex;
                try { File.Delete(tmp); } catch { /* ignore */ }
            }
        }

        if (!downloaded)
            throw new InvalidOperationException("无法下载 cloudflared：" + DescribeError(last));

        if (asset.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase))
        {
            ExtractDarwin(tmp, cache);
            try { File.Delete(tmp); } catch { /* ignore */ }
            try { File.WriteAllText(cache + ".sha256", ExpectedHash()); } catch { /* ignore */ }
        }
        else
        {
            if (File.Exists(cache)) File.Delete(cache);
            File.Move(tmp, cache);
        }

        TryChmod(cache);
        return cache;
    }

    private static IEnumerable<string> DownloadUrls(string asset)
    {
        var origin = "https://github.com/cloudflare/cloudflared/releases/download/" + Version + "/" + asset;
        yield return "https://gh-proxy.com/" + origin;
        yield return origin;
    }

    private static string HumanizeCloudflareError(string? error)
    {
        var text = (error ?? "").Trim();
        if (text.Contains("429", StringComparison.OrdinalIgnoreCase)
            || text.Contains("1015", StringComparison.OrdinalIgnoreCase))
            return "Cloudflare 限制了本机申请快速隧道（429）";
        return string.IsNullOrWhiteSpace(text) ? "Cloudflare 外网隧道未建立" : text;
    }

    private static string? FindSsh()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var bundled = Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe");
            if (File.Exists(bundled)) return bundled;
        }

        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        var name = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "ssh.exe" : "ssh";
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), name);
            if (File.Exists(candidate)) return candidate;
        }

        return RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? null : "ssh";
    }

    private static string DescribeError(Exception? ex)
    {
        if (ex == null) return "未知错误";
        var parts = new List<string>();
        for (var e = ex; e != null; e = e.InnerException)
        {
            var msg = (e.Message ?? "").Trim();
            if (msg.Length == 0) continue;
            if (!parts.Contains(msg, StringComparer.Ordinal))
                parts.Add(msg);
        }

        return parts.Count == 0 ? ex.GetType().Name : string.Join("：", parts);
    }

    private static IEnumerable<string> LocalCandidates()
    {
        var name = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "cloudflared.exe" : "cloudflared";
        yield return Path.Combine(AppContext.BaseDirectory, name);
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            yield return Path.Combine(dir.Trim(), name);
        }
    }

    private static string CachePath()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(root))
            root = Path.Combine(Path.GetTempPath(), "FlyScreen");
        var name = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "cloudflared.exe" : "cloudflared";
        return Path.Combine(root, "FlyScreen", "cloudflared", Version, name);
    }

    private static string AssetName()
    {
        var arm = RuntimeInformation.ProcessArchitecture == Architecture.Arm64;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return arm ? "cloudflared-windows-amd64.exe" : "cloudflared-windows-amd64.exe";
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return arm ? "cloudflared-darwin-arm64.tgz" : "cloudflared-darwin-amd64.tgz";
        return arm ? "cloudflared-linux-arm64" : "cloudflared-linux-amd64";
    }

    private static string ExpectedHash()
    {
        var arm = RuntimeInformation.ProcessArchitecture == Architecture.Arm64;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return "6957105acaf646bd45a85f651057bde93738a7124dc41d6324f8abfe530a7264";
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return arm
                ? "9a01239dc2fbdb1af4b7ea7230db612069ae2e6a2ca4466ee70e18b04b7156e3"
                : "f64432dc7b116f78f70853900cc2bb2fd8bc2d9b38acd704b23dcdce2cacfa97";
        return arm
            ? "4dcab96c353485a9b7f3919c2762f2875560553469460c821a696b6f16e2d947"
            : "758796d8fdea3c095a6899865e50a7a80b99d12d63a6e0e881ac14dcb1da51c2";
    }

    private static bool CacheLooksReady(string cache)
    {
        if (!File.Exists(cache)) return false;
        if (AssetName().EndsWith(".tgz", StringComparison.OrdinalIgnoreCase))
        {
            var mark = cache + ".sha256";
            try
            {
                return File.Exists(mark)
                    && File.ReadAllText(mark).Trim().Equals(ExpectedHash(), StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        return HashMatches(cache, ExpectedHash());
    }

    private static bool HashMatches(string path, string expected)
    {
        using var fs = File.OpenRead(path);
        var hash = Convert.ToHexString(SHA256.HashData(fs));
        return hash.Equals(expected, StringComparison.OrdinalIgnoreCase);
    }

    private static void ExtractDarwin(string tgz, string destExe)
    {
        using var fs = File.OpenRead(tgz);
        using var gz = new GZipStream(fs, CompressionMode.Decompress);
        using var tar = new System.Formats.Tar.TarReader(gz);
        while (tar.GetNextEntry() is { } entry)
        {
            if (entry.DataStream == null) continue;
            if (!string.Equals(Path.GetFileName(entry.Name), "cloudflared", StringComparison.OrdinalIgnoreCase))
                continue;
            if (File.Exists(destExe)) File.Delete(destExe);
            using var outFs = File.Create(destExe);
            entry.DataStream.CopyTo(outFs);
            return;
        }

        throw new InvalidOperationException("cloudflared 压缩包中没有可执行文件");
    }

    private static void TryChmod(string path)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;
        try
        {
            File.SetUnixFileMode(path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
        catch { /* ignore */ }
    }
}
