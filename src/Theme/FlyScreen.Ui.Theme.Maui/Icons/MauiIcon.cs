using FlyScreen.Ui.Theme.Icons;
using Microsoft.Maui.Controls.Shapes;
using ShapePath = Microsoft.Maui.Controls.Shapes.Path;

namespace FlyScreen.Ui.Theme.Maui.Icons;

/// <summary>
/// 通过图标码创建 Path / Geometry。
/// MAUI XamlC 要求 <see cref="ShapePath.Data"/> 为 <see cref="Geometry"/>：
/// 字面量字符串可走 TypeConverter，但 <c>{x:Static}</c> 返回 string 会报 XC0009，故提供 Geometry 静态属性。
/// </summary>
public static class MauiIcon
{
    private static readonly PathGeometryConverter Converter = new();
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Geometry, string> PathData = new();

    public static Geometry? Parse(string iconCode)
    {
        var data = IconCatalog.GetPath(iconCode);
        return Converter.ConvertFromInvariantString(data) as Geometry;
    }

    public static Geometry? ParsePathData(string pathData)
        => Converter.ConvertFromInvariantString(pathData) as Geometry;

    // 侧栏等 XAML：Data="{x:Static mauiIcons:MauiIcon.NavHome}"
    public static Geometry NavHome { get; } = Require(IconCodes.NavHome);
    public static Geometry NavNetwork { get; } = Require(IconCodes.NavNetwork);
    public static Geometry NavShare { get; } = Require(IconCodes.NavShare);
    public static Geometry NavSecurity { get; } = Require(IconCodes.NavSecurity);
    public static Geometry NavAdvanced { get; } = Require(IconCodes.NavAdvanced);
    public static Geometry NavPrograms { get; } = Require(IconCodes.NavPrograms);
    public static Geometry NavLog { get; } = Require(IconCodes.NavLog);
    public static Geometry NavAbout { get; } = Require(IconCodes.NavAbout);
    public static Geometry NavHelp { get; } = Require(IconCodes.NavHelp);

    public static Geometry Search { get; } = Require(IconCodes.Search);
    public static Geometry Save { get; } = Require(IconCodes.Save);
    public static Geometry Paste { get; } = Require(IconCodes.Paste);
    public static Geometry Build { get; } = Require(IconCodes.Build);
    public static Geometry Deps { get; } = Require(IconCodes.Deps);
    public static Geometry ChevronLeft { get; } = Require(IconCodes.ChevronLeft);
    public static Geometry ChevronRight { get; } = Require(IconCodes.ChevronRight);
    public static Geometry ChevronUp { get; } = Require(IconCodes.ChevronUp);
    public static Geometry ChevronDown { get; } = Require(IconCodes.ChevronDown);
    public static Geometry Pause { get; } = Require(IconCodes.Pause);
    public static Geometry Bolt { get; } = Require(IconCodes.Bolt);
    public static Geometry Minus { get; } = Require(IconCodes.Minus);
    public static Geometry Refresh { get; } = Require(IconCodes.Refresh);
    public static Geometry Add { get; } = Require(IconCodes.Add);
    public static Geometry Menu { get; } = Require(IconCodes.Menu);
    public static Geometry Message { get; } = Require(IconCodes.Message);
    public static Geometry Cast { get; } = Require(IconCodes.Cast);
    public static Geometry Keyboard { get; } = Require(IconCodes.Keyboard);
    public static Geometry Delete { get; } = Require(IconCodes.Delete);
    public static Geometry Play { get; } = Require(IconCodes.Play);
    public static Geometry Stop { get; } = Require(IconCodes.Stop);
    public static Geometry Close { get; } = Require(IconCodes.Close);
    public static Geometry Edit { get; } = Require(IconCodes.Edit);
    public static Geometry Settings { get; } = Require(IconCodes.Settings);
    public static Geometry MoreVertical { get; } = Require(IconCodes.MoreVertical);

    public static ShapePath Create(string iconCode, Color fill, double size = 16)
        => new()
        {
            Data = Parse(iconCode),
            Fill = fill,
            Aspect = Stretch.Uniform,
            WidthRequest = size,
            HeightRequest = size,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Center
        };

    public static void SetData(ShapePath path, string iconCode)
        => path.Data = Parse(iconCode);

    /// <summary>取回创建该几何时的路径数据，供各端原生矢量绘制。</summary>
    public static bool TryGetPathData(Geometry? geometry, out string data)
    {
        data = "";
        if (geometry == null || !PathData.TryGetValue(geometry, out var stored) || stored == null)
            return false;
        data = stored;
        return true;
    }

    private static Geometry Require(string iconCode)
    {
        var data = IconCatalog.GetPath(iconCode);
        var geometry = Parse(iconCode)
            ?? throw new InvalidOperationException($"无法解析图标几何: {iconCode}");
        PathData.Add(geometry, data);
        return geometry;
    }
}
