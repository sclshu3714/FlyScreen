namespace FlyScreen.Ui.Maui;

/// <summary>从 Application.Resources 取主题色（Gallery / 控件共用）。</summary>
public static class ThemeColors
{
    public static Color Get(string key, Color? fallback = null)
    {
        if (Application.Current?.Resources.TryGetValue(key, out var value) == true)
        {
            if (value is Color c) return c;
            if (value is string hex) return Color.FromArgb(hex);
        }

        var brushKey = key.EndsWith("Brush", StringComparison.Ordinal) ? key : key + "Brush";
        if (!string.Equals(brushKey, key, StringComparison.Ordinal)
            && Application.Current?.Resources.TryGetValue(brushKey, out var brush) == true)
        {
            if (brush is Color bc) return bc;
            if (brush is string bhex) return Color.FromArgb(bhex);
        }

        return fallback ?? Colors.Gray;
    }
}
