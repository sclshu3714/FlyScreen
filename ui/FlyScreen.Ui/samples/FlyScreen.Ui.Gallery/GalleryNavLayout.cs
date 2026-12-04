namespace FlyScreen.Ui.Gallery;

/// <summary>左侧导航三种布局。</summary>
public enum GalleryNavLayout
{
    /// <summary>图标 + 文字水平排布（展开）。</summary>
    Expanded = 0,

    /// <summary>仅图标。</summary>
    Compact = 1,

    /// <summary>图标在上、文字在下（当前 Fluent 窄轨）。</summary>
    Fluent = 2
}
