using FlyScreen.Helpers.Localization;
using FlyScreen.Services.ScreenExtend;
using FlyScreen.Ui.Theme.Icons;

namespace FlyScreen.Helpers;

/// <summary>投影入口所处会话阶段（跨端标题栏 / 托盘 / 触控板共用）。</summary>
public enum ProjectionUiPhase
{
    /// <summary>可发起投影。</summary>
    Idle,
    /// <summary>本机正在向对端投影。</summary>
    Hosting,
    /// <summary>本机正在接收对端投影。</summary>
    Receiving,
    /// <summary>本机正在作投影媒体中继（透明转发）。</summary>
    Relaying
}

/// <summary>投影入口一帧外观：Theme 图标码 + 文案 + 提示。</summary>
public readonly record struct ProjectionUiChrome(
    string IconCode,
    string Label,
    string Tooltip,
    /// <summary>是否用强调色（正在投影 / 正在接收 / 正在中继）。</summary>
    bool Emphasized,
    double SuggestedWidth);

/// <summary>
/// 投影 UI 状态机（标题栏与托盘必须同文案、同图标语义）：
/// <list type="bullet">
/// <item>空闲默认：投屏图标 +「投影」</item>
/// <item>空闲悬停：连接图标 +「投影」（提示打开设置）</item>
/// <item>正在投影：投屏图标 +「正在投影」</item>
/// <item>投影中悬停 / 托盘：停止图标 +「停止投影」</item>
/// <item>接收中：接收图标 +「接收中」</item>
/// <item>正在中继：交换图标 +「正在中继」；悬停/托盘为停止 +「停止中继」</item>
/// </list>
/// </summary>
public static class ProjectionUi
{
    public static ProjectionUiPhase Resolve(bool isActive, ScreenExtendRole role, bool isRelaying = false)
    {
        if (isRelaying)
            return ProjectionUiPhase.Relaying;
        if (!isActive || role == ScreenExtendRole.None)
            return ProjectionUiPhase.Idle;
        return role == ScreenExtendRole.Host
            ? ProjectionUiPhase.Hosting
            : ProjectionUiPhase.Receiving;
    }

    public static ProjectionUiPhase Resolve(ScreenExtendService session)
        => Resolve(session.IsActive, session.Role, session.IsRelaying);

    /// <summary>标题栏 / 手机顶栏 / 托盘：同一套 Label + 图标。</summary>
    public static ProjectionUiChrome Title(ProjectionUiPhase phase, bool hovered = false)
        => Chrome(phase, hovered, forTray: false);

    /// <summary>托盘菜单：与标题栏文案、图标完全一致；Hosting/Relaying 默认即停止文案。</summary>
    public static ProjectionUiChrome Tray(ProjectionUiPhase phase, bool hovered = false)
        => Chrome(phase, hovered, forTray: true);

    /// <summary>中继 tip：优先带路径「上游 → 本机 → 下游」。</summary>
    public static string RelayTooltip(ScreenExtendService session)
    {
        if (session.TryGetRelayPeers(out var up, out var down)
            && !string.IsNullOrWhiteSpace(up)
            && !string.IsNullOrWhiteSpace(down))
            return string.Format(Loc.T("ProjUi.Relay.TipPath"), up, down);
        return Loc.T("ProjUi.Relay.Tip");
    }

    private static ProjectionUiChrome Chrome(ProjectionUiPhase phase, bool hovered, bool forTray)
        => (phase, hovered, forTray) switch
        {
            (ProjectionUiPhase.Idle, false, _) => new(
                IconCodes.Cast,
                Loc.T("ProjUi.Idle.Label"),
                Loc.T("ProjUi.Idle.Tip"),
                false, 78),
            (ProjectionUiPhase.Idle, true, _) => new(
                IconCodes.Connect,
                Loc.T("ProjUi.Idle.Label"),
                Loc.T("ProjUi.Idle.HoverTip"),
                false, 78),

            (ProjectionUiPhase.Hosting, false, false) => new(
                IconCodes.Cast,
                Loc.T("ProjUi.Host.Label"),
                Loc.T("ProjUi.Host.Tip"),
                true, 88),
            (ProjectionUiPhase.Hosting, false, true) => new(
                IconCodes.Stop,
                Loc.T("ProjUi.Host.HoverLabel"),
                Loc.T("ProjUi.Host.HoverTip"),
                true, 0),
            (ProjectionUiPhase.Hosting, true, _) => new(
                IconCodes.Stop,
                Loc.T("ProjUi.Host.HoverLabel"),
                Loc.T("ProjUi.Host.HoverTip"),
                true, 100),

            (ProjectionUiPhase.Receiving, _, _) => new(
                IconCodes.Receive,
                Loc.T("ProjUi.Sink.Label"),
                Loc.T("ProjUi.Sink.Tip"),
                true, 88),

            (ProjectionUiPhase.Relaying, false, false) => new(
                IconCodes.SwapHorizontal,
                Loc.T("ProjUi.Relay.Label"),
                Loc.T("ProjUi.Relay.Tip"),
                true, 88),
            (ProjectionUiPhase.Relaying, false, true) => new(
                IconCodes.Stop,
                Loc.T("ProjUi.Relay.HoverLabel"),
                Loc.T("ProjUi.Relay.HoverTip"),
                true, 0),
            (ProjectionUiPhase.Relaying, true, _) => new(
                IconCodes.Stop,
                Loc.T("ProjUi.Relay.HoverLabel"),
                Loc.T("ProjUi.Relay.HoverTip"),
                true, 100),

            _ => Chrome(ProjectionUiPhase.Idle, false, forTray)
        };

    /// <summary>仅文案（图标由 Theme Path 单独绘制）。</summary>
    public static string FormatLine(ProjectionUiChrome chrome)
        => chrome.Label;
}
