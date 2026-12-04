namespace FlyScreen.Services.ScreenExtend;

/// <summary>投影播放器「智能」菜单：当前分辨率/帧率/画质高亮文案。</summary>
public static class ProjectionSmartMenuLabels
{
    public const string CheckPrefix = "✓ ";

    public static string Mark(string label, bool selected)
        => selected ? CheckPrefix + label : label;

    public static string ResolutionParent(int width, int height)
        => width > 0 && height > 0
            ? $"分辨率 · {ProjectionDisplayPresets.ResolutionLabel(width, height)}"
            : "分辨率";

    public static string FpsParent(int fps)
        => fps > 0
            ? $"帧率 · {ProjectionDisplayPresets.FpsLabel(fps)}"
            : "帧率";

    public static string QualityParent(int jpegQuality)
        => $"画质 · {ProjectionDisplayPresets.JpegQualityLabel(jpegQuality)}";

    public static bool IsCurrentResolution(int width, int height, int presetW, int presetH)
        => width > 0 && height > 0 && width == presetW && height == presetH;

    public static bool IsCurrentFps(int fps, int preset)
        => fps > 0 && fps == preset;

    public static bool IsCurrentQuality(int jpegQuality, int preset)
        => jpegQuality == preset;

    public static bool ResolutionInPresets(int width, int height)
    {
        if (width <= 0 || height <= 0) return true;
        foreach (var (w, h) in ProjectionDisplayPresets.Resolutions)
        {
            if (w == width && h == height) return true;
        }

        return false;
    }

    public static bool FpsInPresets(int fps)
    {
        if (fps <= 0) return true;
        foreach (var f in ProjectionDisplayPresets.FrameRates)
        {
            if (f == fps) return true;
        }

        return false;
    }
}
