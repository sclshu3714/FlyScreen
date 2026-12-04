using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Maui;

namespace FlyScreen.Ui.Gallery.Maui;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
        ThemeService.Apply(ApplicationTheme.Light, ThemeResources.Apply);
    }

    protected override Window CreateWindow(IActivationState? activationState) =>
        new(new MainPage());
}

internal static class ThemeResources
{
    public static void Apply(IReadOnlyDictionary<string, string> map)
    {
        var app = Microsoft.Maui.Controls.Application.Current;
        if (app?.Resources is null) return;
        foreach (var (key, hex) in map)
        {
            var color = Color.FromArgb(hex);
            app.Resources[key] = color;
            app.Resources[$"{key}Brush"] = color;
        }
    }
}
