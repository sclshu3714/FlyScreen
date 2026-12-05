using System.Runtime.CompilerServices;
using FlyScreen.Ui.Icons;
using Microsoft.Maui.Controls.Shapes;
using ShapePath = Microsoft.Maui.Controls.Shapes.Path;

namespace FlyScreen.Ui.Maui;

/// <summary>
/// 通过图标码创建 Path / Geometry。
/// MAUI XamlC 要求 Path.Data 为 Geometry：提供静态 Geometry 属性供 x:Static。
/// </summary>
public static class MauiIcon
{
    private static readonly PathGeometryConverter Converter = new();
    private static readonly ConditionalWeakTable<Geometry, string> PathData = new();

    public static Geometry? Parse(string iconCode)
    {
        var data = IconCatalog.GetPath(iconCode);
        var geo = Converter.ConvertFromInvariantString(data) as Geometry;
        if (geo is not null && !PathData.TryGetValue(geo, out _))
            PathData.Add(geo, data);
        return geo;
    }

    public static bool TryGetPathData(Geometry geometry, out string data)
        => PathData.TryGetValue(geometry, out data!);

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
    public static Geometry Add { get; } = Require(IconCodes.Add);
    public static Geometry Deps { get; } = Require(IconCodes.Deps);
    public static Geometry Settings { get; } = Require(IconCodes.Settings);
    public static Geometry ChevronLeft { get; } = Require(IconCodes.ChevronLeft);
    public static Geometry ChevronRight { get; } = Require(IconCodes.ChevronRight);
    public static Geometry Bolt { get; } = Require(IconCodes.Bolt);
    public static Geometry Minus { get; } = Require(IconCodes.Minus);
    public static Geometry Delete { get; } = Require(IconCodes.Delete);
    public static Geometry Edit { get; } = Require(IconCodes.Edit);
    public static Geometry Play { get; } = Require(IconCodes.Play);
    public static Geometry Stop { get; } = Require(IconCodes.Stop);
    public static Geometry Refresh { get; } = Require(IconCodes.Refresh);
    public static Geometry Build { get; } = Require(IconCodes.Build);
    public static Geometry Paste { get; } = Require(IconCodes.Paste);
    public static Geometry More { get; } = Require(IconCodes.More);
    public static Geometry Close { get; } = Require(IconCodes.Close);
    public static Geometry Placeholder { get; } = Require(IconCodes.Placeholder);

    private static Geometry Require(string code)
    {
        var geo = Parse(code) ?? throw new InvalidOperationException($"Icon parse failed: {code}");
        return geo;
    }
}
