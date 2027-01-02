using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using FlyScreen.Services.ScreenExtend;

namespace FlyScreen.WebGateway;

/// <summary>
/// 把本机浏览器投影口暴露为临时 HTTPS 地址。只走 Cloudflare 快速隧道。
/// localhost.run 免费档会把流量限到几 KB/s，不能看桌面，也不走付费带宽。
/// </summary>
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
        KillOrphanCloudflared();
        LastError = null;
        PublicUrl = null;
        lock (_log) _log.Clear();
        try
        {
            // 国内线路上 QUIC/UDP 经常被干扰；http2 走 TCP 443，更适合持续推桌面帧。
            var cloudflareUrl = await TryStartCloudflareWithRetryAsync(
                    localPort, allowedMail, "http2", status, ct)
                .ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(cloudflareUrl) && IsRateLimitedError(LastError))
            {
                // 申请快速隧道被 429 时，默认线路走同一申请接口，立刻改协议只会继续撞限流。
                cloudflareUrl = await RetryAfterRateLimitAsync(
                        localPort, allowedMail, status, ct)
                    .ConfigureAwait(false);
            }
            else if (string.IsNullOrWhiteSpace(cloudflareUrl))
            {
                status?.Invoke("Cloudflare HTTP/2 未就绪，改试默认线路…");
                cloudflareUrl = await TryStartCloudflareWithRetryAsync(
                        localPort, allowedMail, protocol: null, status, ct)
                    .ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(cloudflareUrl) && IsRateLimitedError(LastError))
                {
                    cloudflareUrl = await RetryAfterRateLimitAsync(
                            localPort, allowedMail, status, ct)
                        .ConfigureAwait(false);
                }
            }

            if (!string.IsNullOrWhiteSpace(cloudflareUrl))
                return Succeed(cloudflareUrl, status);

            await StopAsync().ConfigureAwait(false);
            return Fail(HumanizeCloudflareError(LastError));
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

    private async Task<string?> TryStartCloudflareWithRetryAsync(
        int localPort,
        string? allowedMail,
        string? protocol,
        Action<string>? status,
        CancellationToken ct)
    {
        const int attempts = 3;
        string? last = null;
        for (var i = 1; i <= attempts; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (i > 1)
            {
                var wait = TimeSpan.FromSeconds(4 * (i - 1));
                status?.Invoke($"Cloudflare 隧道未就绪，{wait.TotalSeconds:0} 秒后重试（{i}/{attempts}）…");
                await Task.Delay(wait, ct).ConfigureAwait(false);
            }

            last = await TryStartCloudflareAsync(localPort, allowedMail, protocol, status, ct)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(last))
                return last;

            KillProcess();
            // 429 交给外层长退避，避免几秒内连打申请接口。
            if (IsRateLimitedError(LastError) || !IsCloudflareRetryable(LastError))
                break;
        }

        return last;
    }

    private async Task<string?> RetryAfterRateLimitAsync(
        int localPort,
        string? allowedMail,
        Action<string>? status,
        CancellationToken ct)
    {
        int[] waits = [20, 40, 60, 90];
        string? last = null;
        for (var i = 0; i < waits.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            var wait = waits[i];
            status?.Invoke($"Cloudflare 暂时限制申请外网地址，{wait} 秒后重试（{i + 1}/{waits.Length}）…");
            await Task.Delay(TimeSpan.FromSeconds(wait), ct).ConfigureAwait(false);
            last = await TryStartCloudflareAsync(localPort, allowedMail, "http2", status, ct)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(last))
                return last;

            KillProcess();
            if (!IsRateLimitedError(LastError) && !IsCloudflareRetryable(LastError))
                break;
        }

        return last;
    }

    private async Task<string?> TryStartCloudflareAsync(
        int localPort,
        string? allowedMail,
        string? protocol,
        Action<string>? status,
        CancellationToken ct)
    {
        status?.Invoke("正在准备 cloudflared…");
        var exe = await EnsureBinaryAsync(status, ct).ConfigureAwait(false);
        var args = new StringBuilder();
        args.Append("tunnel --no-autoupdate");
        if (!string.IsNullOrWhiteSpace(protocol))
            args.Append(" --protocol ").Append(protocol);
        args.Append(" --url http://127.0.0.1:").Append(localPort);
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

    /// <summary>上次崩溃可能留下本程序缓存目录里的 cloudflared，占着快速隧道名额。</summary>
    private static void KillOrphanCloudflared()
    {
        var cache = CachePath();
        Process[] list;
        try { list = Process.GetProcessesByName("cloudflared"); }
        catch { return; }

        foreach (var proc in list)
        {
            try
            {
                var path = proc.MainModule?.FileName;
                if (!string.IsNullOrWhiteSpace(path)
                    && path.Equals(cache, StringComparison.OrdinalIgnoreCase)
                    && !proc.HasExited)
                    proc.Kill(entireProcessTree: true);
            }
            catch { /* ignore */ }
            finally
            {
                try { proc.Dispose(); } catch { /* ignore */ }
            }
        }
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
                || IsRateLimitedError(line)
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
        => IsRateLimitedError(line)
           || line.Contains("failed to request quick tunnel", StringComparison.OrdinalIgnoreCase)
           || line.Contains("quick tunnel provisioning failed", StringComparison.OrdinalIgnoreCase);

    private static bool IsCloudflareRetryable(string? error)
    {
        var text = error ?? "";
        return text.Contains("failed to request quick tunnel", StringComparison.OrdinalIgnoreCase)
               || text.Contains("quick tunnel provisioning failed", StringComparison.OrdinalIgnoreCase)
               || text.Contains("超时", StringComparison.Ordinal)
               || text.Contains("未给出 trycloudflare", StringComparison.Ordinal);
    }

    internal static bool IsRateLimitedError(string? error)
    {
        var text = error ?? "";
        return text.Contains("status 429", StringComparison.OrdinalIgnoreCase)
               || text.Contains("error 1015", StringComparison.OrdinalIgnoreCase)
               || text.Contains("429 Too Many", StringComparison.OrdinalIgnoreCase)
               || text.Contains("限制了本机申请快速隧道", StringComparison.Ordinal);
    }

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
        if (IsRateLimitedError(text))
            return "Cloudflare 限制了本机申请快速隧道（429）。请先用信令或局域网地址观看，稍后再重新开启外网";
        return string.IsNullOrWhiteSpace(text) ? "Cloudflare 外网隧道未建立" : text;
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
