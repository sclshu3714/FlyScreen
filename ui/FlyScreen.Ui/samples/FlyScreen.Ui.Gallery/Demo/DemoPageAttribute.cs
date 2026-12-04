namespace FlyScreen.Ui.Gallery.Demo;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class DemoPageAttribute : Attribute
{
    public DemoPageAttribute(string title, string category, int order = 100)
    {
        Title = title;
        Category = category;
        Order = order;
    }

    public string Title { get; }
    public string Category { get; }
    public int Order { get; }
    public string? Icon { get; set; }
    public bool Implemented { get; set; } = true;
}

public sealed record DemoPageInfo(Type PageType, string Title, string Category, int Order, string? Icon, bool Implemented);

public static class DemoPageCatalog
{
    public static IReadOnlyList<DemoPageInfo> Discover()
    {
        return typeof(DemoPageCatalog).Assembly.GetTypes()
            .Select(t => (Type: t, Attr: t.GetCustomAttributes(typeof(DemoPageAttribute), false)
                .OfType<DemoPageAttribute>().FirstOrDefault()))
            .Where(x => x.Attr is not null && typeof(System.Windows.Controls.Page).IsAssignableFrom(x.Type))
            .Select(x => new DemoPageInfo(x.Type, x.Attr!.Title, x.Attr.Category, x.Attr.Order, x.Attr.Icon, x.Attr.Implemented))
            .OrderBy(x => x.Category)
            .ThenBy(x => x.Order)
            .ThenBy(x => x.Title)
            .ToList();
    }
}
