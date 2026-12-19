using FlyScreen.Services.Input;
using Xunit;

namespace FlyScreen.Core.Tests;

public class EdgeCrossGateTests
{
    [Fact]
    public void Hotkey_only_never_admits_local_edge_entry()
    {
        var gate = new EdgeCrossGate { Mode = EdgeCrossMode.HotkeyOnly };
        for (var i = 0; i < 50; i++)
            Assert.False(gate.TryAdmit(1, 1000 + i * 10L));
    }

    [Fact]
    public void Hotkey_only_blocks_desktop_remote_exit()
    {
        var gate = new EdgeCrossGate { Mode = EdgeCrossMode.HotkeyOnly };
        Assert.False(gate.TryAdmitRemoteExit(-1, 0, 0.5, -10, 0, 1000));
    }

    [Fact]
    public void Relaxed_remote_exit_leaves_phone_even_in_hotkey_only()
    {
        // 手机/平板：没有光标，进了就必须能原路推回来
        var gate = new EdgeCrossGate { Mode = EdgeCrossMode.HotkeyOnly };
        Assert.True(gate.TryAdmitRemoteExit(-1, 0, 0.5, -10, 0, 1000, relaxed: true));
    }

    [Fact]
    public void Relaxed_flag_does_not_loosen_local_entry()
    {
        var gate = new EdgeCrossGate { Mode = EdgeCrossMode.DoubleTap };
        // 本地进入仍按双击计数：relaxed 只作用于远端出边
        Assert.False(gate.TryAdmit(1, 1000));
        gate.Observe(0.5, 0.5, onEdge: false, nowTickMs: 1050);
        Assert.True(gate.TryAdmit(1, 1100));
    }
}
