namespace FlyScreen.Ui.Navigation;

/// <summary>胶囊面包屑段数据（由业务侧构造后交给 <c>CapsuleBreadcrumbBar</c>）。</summary>
public sealed class CapsuleBreadcrumbSegment
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public bool IsActive { get; init; }
    public bool IsClickable { get; init; } = true;
    /// <summary>是否显示关闭按钮（如工具工作区 Tab）。</summary>
    public bool ShowClose { get; init; }
}
