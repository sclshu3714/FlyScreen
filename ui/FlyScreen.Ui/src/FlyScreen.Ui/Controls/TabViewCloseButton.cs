namespace FlyScreen.Ui.Controls;

/// <summary>TabView 关闭按钮显示模式，对标 WinUI TabViewCloseButtonOverlayMode。</summary>
public enum TabViewCloseButtonOverlayMode
{
    /// <summary>与 Always 相同（框架默认）。</summary>
    Auto,

    /// <summary>可关闭页签始终显示关闭按钮。</summary>
    Always,

    /// <summary>选中页签始终显示；未选中仅悬停时显示。</summary>
    OnPointerOver
}

/// <summary>TabView 关闭按钮在页签内的水平位置。</summary>
public enum TabViewCloseButtonPosition
{
    /// <summary>页签内容左侧。</summary>
    Left,

    /// <summary>页签内容右侧（默认，靠右对齐）。</summary>
    Right
}
