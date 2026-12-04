namespace FlyScreen.Ui.Navigation;

/// <summary>资源管理器风格路径条段；Id 为 null 表示虚拟根。</summary>
public sealed class PathBreadcrumbItem
{
    public string? Id { get; init; }
    public required string Title { get; init; }
    /// <summary>父级 Id；› 菜单列出此父下同级项。</summary>
    public string? ParentId { get; init; }
}
