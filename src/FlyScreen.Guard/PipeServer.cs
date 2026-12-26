using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using FlyScreen.LockInput;

namespace FlyScreen.Guard;

internal static class PipeServer
{
    private const int PipeBuffer = 1024 * 1024;

    public static void Run(CancellationToken ct)
    {
        FlyScreen.Helpers.ConsoleDisplayPower.EnsureStarted();
        EnsureCaptureThread();
        // 注入与媒体分管道并行，避免 JPEG 抓屏堵住键鼠
        var input = new Thread(() => RunPipe(LockScreenInputProtocol.PipeName, ct))
        {
            IsBackground = true,
            Name = "FlyScreen.LockInput.Pipe.Input"
        };
        var media = new Thread(() => RunPipe(LockScreenInputProtocol.MediaPipeName, ct))
        {
            IsBackground = true,
            Name = "FlyScreen.LockInput.Pipe.Media"
        };
        input.Start();
        media.Start();
        try { ct.WaitHandle.WaitOne(); }
        catch { /* ignore */ }
        try { input.Join(2000); } catch { /* ignore */ }
        try { media.Join(2000); } catch { /* ignore */ }
        try { _captureJobs.CompleteAdding(); } catch { /* ignore */ }
    }

    private static void RunPipe(string pipeName, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                // LocalSystem 创建的管道默认 ACL 可能拒交互用户；显式放行 Authenticated Users
                server = NamedPipeServerStreamAcl.Create(
                    pipeName,
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous,
                    PipeBuffer,
                    PipeBuffer,
                    CreatePipeSecurity());

                server.WaitForConnectionAsync(ct).GetAwaiter().GetResult();
                var encoding = new UTF8Encoding(false);
                using var reader = new StreamReader(server, encoding, detectEncodingFromByteOrderMarks: false,
                    bufferSize: PipeBuffer, leaveOpen: true);
                using var writer = new StreamWriter(server, encoding, bufferSize: PipeBuffer, leaveOpen: true)
                {
                    AutoFlush = true
                };
                while (!ct.IsCancellationRequested && server.IsConnected)
                {
                    var line = reader.ReadLine();
                    if (line == null) break;
                    HandleLine(line, writer);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                Thread.Sleep(200);
            }
            finally
            {
                try { server?.Dispose(); } catch { /* ignore */ }
            }
        }
    }

    private static PipeSecurity CreatePipeSecurity()
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance,
            AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));
        return security;
    }

    private static void HandleLine(string line, StreamWriter writer)
    {
        var cmd = LockScreenInputProtocol.Decode(line);
        if (cmd == null || string.IsNullOrWhiteSpace(cmd.Op)) return;
        switch (cmd.Op.Trim().ToLowerInvariant())
        {
            case "ping":
                break;
            case "desktop":
            case "querydesktop":
                ReplyDesktop(writer);
                break;
            case "capture":
                ReplyCapture(cmd, writer);
                break;
            case "privacyshow":
                SecureDesktopPrivacyOverlay.Show(cmd.Style ?? 0);
                break;
            case "privacyhide":
                SecureDesktopPrivacyOverlay.Hide();
                break;
            case "moveabs":
            case "move":
                SecureDesktopInjector.MoveAbsoluteNormalized(cmd.Nx ?? 0.5, cmd.Ny ?? 0.5);
                break;
            case "moverel":
            case "rel":
                SecureDesktopInjector.MoveRelative(cmd.Dx ?? 0, cmd.Dy ?? 0);
                break;
            case "button":
            case "btn":
                SecureDesktopInjector.MouseButton(cmd.Button ?? 0, cmd.Down ?? false);
                break;
            case "wheel":
                SecureDesktopInjector.MouseWheel(cmd.Delta ?? 0, cmd.Horizontal ?? false);
                break;
            case "key":
                SecureDesktopInjector.Key(cmd.Vk ?? 0, cmd.Down ?? false, cmd.Extended ?? false);
                break;
            case "text":
                if (!string.IsNullOrEmpty(cmd.Text))
                    SecureDesktopInjector.InsertText(cmd.Text);
                break;
        }
    }

    private static readonly System.Collections.Concurrent.BlockingCollection<CaptureJob> _captureJobs = new();
    private static readonly object CaptureThreadGate = new();
    private static Thread? _captureThread;
    private static int _captureBusy;
    private static byte[]? _lastJpeg;
    private static int _lastJpegW;
    private static int _lastJpegH;
    private static int _lastReqW;
    private static int _lastReqH;
    private static long _lastJpegTick;
    private static bool _cachedLogin;
    private static long _cachedLoginMs;

    private sealed class CaptureJob
    {
        public bool QueryDesktop;
        public LockScreenInputProtocol.Command? Cmd;
        public string? DesktopName;
        public bool LoginCredential;
        public SecureDesktopCapture.Frame? Frame;
        public Exception? Error;
        public readonly ManualResetEventSlim Done = new(false);
    }

    /// <summary>
    /// 抓屏固定在一条从未建过窗口的线程上。线程池线程一旦建过窗口，SetThreadDesktop 会失败，
    /// 就会停在 Default，UAC 同意框进不了画面。
    /// </summary>
    private static void EnsureCaptureThread()
    {
        lock (CaptureThreadGate)
        {
            if (_captureThread is { IsAlive: true })
                return;

            _captureThread = new Thread(CaptureLoop)
            {
                IsBackground = true,
                Name = "FlyScreen.SecureCapture"
            };
            _captureThread.Start();
        }
    }

    private static void CaptureLoop()
    {
        try { CoInitializeEx(IntPtr.Zero, 0); } catch { /* UIA 需要 COM；失败时仍走 Win32 探测 */ }
        foreach (var job in _captureJobs.GetConsumingEnumerable())
        {
            try
            {
                if (job.QueryDesktop)
                {
                    job.DesktopName = SecureDesktopCapture.GetInputDesktopName();
                    // 登录探测和 JPEG 抓屏共用这一条线程。探测结果短缓存，避免欢迎页 UIA 把抓屏堵住。
                    var now = Environment.TickCount64;
                    if (now - _cachedLoginMs >= 300)
                    {
                        _cachedLogin = LogonCredentialProbe.IsLoginCredentialVisible();
                        _cachedLoginMs = now;
                    }

                    job.LoginCredential = _cachedLogin;
                }
                else if (job.Cmd != null)
                {
                    var cmd = job.Cmd;
                    job.Frame = SecureDesktopCapture.CaptureJpeg(
                        cmd.Left ?? 0,
                        cmd.Top ?? 0,
                        cmd.Width ?? 0,
                        cmd.Height ?? 0,
                        cmd.Quality ?? 85L,
                        cmd.MaxEdge ?? 0,
                        cmd.DrawCursor ?? true);
                    if (job.Frame is { Jpeg.Length: > 0 } frame)
                    {
                        _lastJpeg = frame.Jpeg;
                        _lastJpegW = frame.Width;
                        _lastJpegH = frame.Height;
                        _lastReqW = cmd.Width ?? 0;
                        _lastReqH = cmd.Height ?? 0;
                        _lastJpegTick = Environment.TickCount64;
                    }
                }
            }
            catch (Exception ex)
            {
                job.Error = ex;
            }
            finally
            {
                Interlocked.Exchange(ref _captureBusy, 0);
                job.Done.Set();
            }
        }
    }

    private static void ReplyDesktop(StreamWriter writer)
    {
        try
        {
            EnsureCaptureThread();
            var job = new CaptureJob { QueryDesktop = true };
            _captureJobs.Add(job);
            if (!job.Done.Wait(2000))
            {
                WriteResponse(writer, new LockScreenInputProtocol.Response
                {
                    Op = "desktop",
                    Ok = false,
                    Error = "desktop timeout"
                });
                return;
            }

            var name = job.DesktopName;
            var secure = SecureDesktopInjector.IsSecureDesktopName(name);
            WriteResponse(writer, new LockScreenInputProtocol.Response
            {
                Op = "desktop",
                Ok = !string.IsNullOrEmpty(name),
                Desktop = name,
                Secure = secure,
                Login = job.LoginCredential
            });
        }
        catch (Exception ex)
        {
            WriteResponse(writer, new LockScreenInputProtocol.Response
            {
                Op = "desktop",
                Ok = false,
                Error = ex.Message
            });
        }
    }

    private static void ReplyCapture(LockScreenInputProtocol.Command cmd, StreamWriter writer)
    {
        EnsureCaptureThread();
        if (Interlocked.CompareExchange(ref _captureBusy, 1, 0) != 0)
        {
            if (!TryWriteCachedCapture(writer, cmd))
            {
                WriteResponse(writer, new LockScreenInputProtocol.Response
                {
                    Op = "capture",
                    Ok = false,
                    Error = "capture busy"
                });
            }

            return;
        }

        try
        {
            var job = new CaptureJob { Cmd = cmd };
            _captureJobs.Add(job);

            // 媒体管道必须按时应答。抓屏卡住时若一直不回，播放器会停在等待画面。
            if (!job.Done.Wait(4500))
            {
                if (!TryWriteCachedCapture(writer, cmd))
                {
                    WriteResponse(writer, new LockScreenInputProtocol.Response
                    {
                        Op = "capture",
                        Ok = false,
                        Error = "capture timeout"
                    });
                }

                return;
            }

            var frame = job.Frame;
            if (job.Error != null || frame == null || frame.Value.Jpeg.Length == 0)
            {
                if (!TryWriteCachedCapture(writer, cmd))
                {
                    WriteResponse(writer, new LockScreenInputProtocol.Response
                    {
                        Op = "capture",
                        Ok = false,
                        Error = job.Error?.Message ?? "capture failed"
                    });
                }

                return;
            }

            WriteResponse(writer, new LockScreenInputProtocol.Response
            {
                Op = "capture",
                Ok = true,
                Width = frame.Value.Width,
                Height = frame.Value.Height,
                JpegBase64 = Convert.ToBase64String(frame.Value.Jpeg)
            });
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref _captureBusy, 0);
            if (!TryWriteCachedCapture(writer, cmd))
            {
                WriteResponse(writer, new LockScreenInputProtocol.Response
                {
                    Op = "capture",
                    Ok = false,
                    Error = ex.Message
                });
            }
        }
    }

    private static bool TryWriteCachedCapture(StreamWriter writer, LockScreenInputProtocol.Command cmd)
    {
        var jpeg = _lastJpeg;
        if (jpeg is not { Length: > 0 })
            return false;
        if (Environment.TickCount64 - _lastJpegTick > 8000)
            return false;
        var reqW = cmd.Width ?? 0;
        var reqH = cmd.Height ?? 0;
        if (_lastReqW > 0 && reqW > 0 && (_lastReqW != reqW || _lastReqH != reqH))
            return false;

        WriteResponse(writer, new LockScreenInputProtocol.Response
        {
            Op = "capture",
            Ok = true,
            Width = _lastJpegW,
            Height = _lastJpegH,
            JpegBase64 = Convert.ToBase64String(jpeg)
        });
        return true;
    }

    private static void WriteResponse(StreamWriter writer, LockScreenInputProtocol.Response resp)
    {
        writer.WriteLine(LockScreenInputProtocol.Encode(resp));
        writer.Flush();
    }

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(IntPtr pvReserved, uint dwCoInit);
}
