using FlyScreen.Services;

namespace FlyScreen.AppMaui.Views.Controls;

/// <summary>
/// 把控件库 <see cref="UiBubbleMenu"/> 当手机端系统托盘用：在触点就地弹出，
/// 点空白收起；收起时整块 <c>InputTransparent</c>，不挡页面。
/// <para>长按识别在 <c>Platforms/Android/AndroidBubbleLongPressHub</c>（控件库没有“隐藏时被动监听”能力）。</para>
/// </summary>
internal sealed class PhoneTrayBubble
{
    private readonly UiBubbleMenu _menu;
    private readonly Func<IReadOnlyList<UiBubbleMenuItem>> _build;

    public PhoneTrayBubble(UiBubbleMenu menu, Func<IReadOnlyList<UiBubbleMenuItem>> build)
    {
        _menu = menu;
        _build = build;
        _menu.ItemInvoked += OnItemInvoked;
        _menu.ExpandedChanged += OnExpandedChanged;
    }

    public bool IsOpen => _menu.IsExpanded;

    /// <summary>
    /// 在 (x,y) 就地弹出。<paramref name="interactive"/> 为 false 时先不吃触摸：
    /// 全局长按触发时手指还没抬起，立即接管会把这次抬手的 UP 当成“点空白”又收起来。
    /// </summary>
    public void Open(double x, double y, bool interactive)
    {
        var items = _build();
        _menu.Items.Clear();
        foreach (var item in items)
            _menu.Items.Add(item);

        _menu.InputTransparent = !interactive;
        _menu.PlaceAt(x, y);
        _menu.IsExpanded = true;
    }

    /// <summary>长按手势结束后正式接管触摸。</summary>
    public void Activate()
    {
        if (_menu.IsExpanded)
            _menu.InputTransparent = false;
    }

    public void Close()
    {
        _menu.IsExpanded = false;
        _menu.InputTransparent = true;
    }

    private void OnExpandedChanged(object? sender, EventArgs e)
    {
        if (_menu.IsExpanded) return;
        _menu.InputTransparent = true;
    }

    private void OnItemInvoked(object? sender, UiBubbleMenuItem item)
    {
        var action = item.Tag as Action;
        Close();
        if (action is null) return;

        try { action(); }
        catch (Exception ex) { AppLog.Warn($"气泡托盘动作失败（{item.ToolTip}）：{ex.Message}"); }
    }
}
