using System.Runtime.InteropServices;
using FlyScreen.LockInput;
using FlyScreen.Native;
using SharpGen.Runtime;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace FlyScreen.ScreenExtend;

/// <summary>DXGI Desktop Duplication 抓取指定监视器，输出 BGRA32。</summary>
public sealed class DxgiDesktopDuplicator : IDisposable
{
    public readonly record struct Frame(byte[] Bgra, int Width, int Height, int Stride);

    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;
    private IDXGIOutputDuplication? _duplication;
    private ID3D11Texture2D? _staging;
    private MonitorRect _monitor;
    private int _width;
    private int _height;
    private bool _disposed;

    public bool IsOpen => _duplication != null;

    public bool TryOpen(MonitorRect monitor)
    {
        Close();
        _monitor = monitor;
        _width = monitor.Width & ~1;
        _height = monitor.Height & ~1;
        if (_width <= 0 || _height <= 0) return false;

        try
        {
            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            for (uint adapterIndex = 0; factory.EnumAdapters1(adapterIndex, out var adapter).Success; adapterIndex++)
            {
                using (adapter)
                {
                    for (uint outputIndex = 0; adapter.EnumOutputs(outputIndex, out var output).Success; outputIndex++)
                    {
                        using (output)
                        {
                            var desc = output.Description;
                            var left = desc.DesktopCoordinates.Left;
                            var top = desc.DesktopCoordinates.Top;
                            var right = desc.DesktopCoordinates.Right;
                            var bottom = desc.DesktopCoordinates.Bottom;
                            if (left != monitor.Left || top != monitor.Top
                                || right - left != monitor.Width || bottom - top != monitor.Height)
                                continue;

                            D3D11.D3D11CreateDevice(adapter, DriverType.Unknown,
                                DeviceCreationFlags.BgraSupport | DeviceCreationFlags.VideoSupport,
                                [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1,
                                    FeatureLevel.Level_10_0],
                                out _device, out _, out _context).CheckError();

                            using var output1 = output.QueryInterface<IDXGIOutput1>();
                            _duplication = output1.DuplicateOutput(_device);
                            _staging = _device.CreateTexture2D(new Texture2DDescription
                            {
                                Width = (uint)_width,
                                Height = (uint)_height,
                                MipLevels = 1,
                                ArraySize = 1,
                                Format = Format.B8G8R8A8_UNorm,
                                SampleDescription = new SampleDescription(1, 0),
                                Usage = ResourceUsage.Staging,
                                CPUAccessFlags = CpuAccessFlags.Read,
                                BindFlags = BindFlags.None
                            });
                            return true;
                        }
                    }
                }
            }
        }
        catch
        {
            Close();
            return false;
        }

        Close();
        return false;
    }

    // DXGI_ERROR_WAIT_TIMEOUT：无新帧，属正常；其余失败（含 ACCESS_LOST）须重建 duplication。
    private const int DxgiErrorWaitTimeout = unchecked((int)0x887A0027);

    /// <summary>抓一帧。超时/无更新返回 null（可复用上一帧策略由调用方决定）。</summary>
    public Frame? TryCapture(int timeoutMs = 16)
    {
        if (_duplication == null || _device == null || _context == null || _staging == null)
            return null;

        try
        {
            var result = _duplication.AcquireNextFrame((uint)Math.Max(0, timeoutMs), out var frameInfo,
                out var resource);
            if (result.Failure)
            {
                // UAC/锁屏切桌面后常返回 ACCESS_LOST 且不抛异常；若不 Close，会永远卡在旧 duplication。
                if (result.Code != DxgiErrorWaitTimeout)
                    Close();
                return null;
            }

            try
            {
                using (resource)
                using (var tex = resource.QueryInterface<ID3D11Texture2D>())
                {
                    var srcBox = new Box(0, 0, 0, _width, _height, 1);
                    _context.CopySubresourceRegion(_staging, 0, 0, 0, 0, tex, 0, srcBox);
                }

                var map = _context.Map(_staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
                try
                {
                    var stride = (int)map.RowPitch;
                    var bytes = new byte[stride * _height];
                    if (map.DataPointer != IntPtr.Zero)
                        Marshal.Copy(map.DataPointer, bytes, 0, bytes.Length);

                    // 远程回控时不叠光标；否则软件绘指针（DXGI 不含光标）
                    if (!ProjectionHostCursor.SuppressCapturedCursor)
                        TryOverlayCursor(bytes, stride);

                    return new Frame(bytes, _width, _height, stride);
                }
                finally
                {
                    _context.Unmap(_staging, 0);
                }
            }
            finally
            {
                _duplication.ReleaseFrame();
            }
        }
        catch (SharpGenException)
        {
            // Access lost 等：下次重建
            Close();
            return null;
        }
        catch
        {
            return null;
        }
    }

    private void TryOverlayCursor(byte[] bgra, int stride)
    {
        try
        {
            var ci = new NativeMethods.CURSORINFO { cbSize = Marshal.SizeOf<NativeMethods.CURSORINFO>() };
            if (!NativeMethods.GetCursorInfo(ref ci)) return;
            if ((ci.flags & NativeMethods.CURSOR_SHOWING) == 0 || ci.hCursor == IntPtr.Zero) return;

            var x = ci.ptScreenPos.X - _monitor.Left;
            var y = ci.ptScreenPos.Y - _monitor.Top;
            if (x < 0 || y < 0 || x >= _width || y >= _height) return;

            // 简化：画 12x12 白点作指针提示（完整图标绘制成本高，回控时已抑制）
            const int size = 12;
            for (var dy = 0; dy < size; dy++)
            {
                var py = y + dy - size / 4;
                if ((uint)py >= (uint)_height) continue;
                for (var dx = 0; dx < size; dx++)
                {
                    var px = x + dx - size / 4;
                    if ((uint)px >= (uint)_width) continue;
                    var i = py * stride + px * 4;
                    bgra[i] = 20;
                    bgra[i + 1] = 20;
                    bgra[i + 2] = 240;
                    bgra[i + 3] = 255;
                }
            }
        }
        catch { /* ignore */ }
    }

    public void Close()
    {
        _duplication?.Dispose();
        _duplication = null;
        _staging?.Dispose();
        _staging = null;
        _context?.Dispose();
        _context = null;
        _device?.Dispose();
        _device = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Close();
    }
}
