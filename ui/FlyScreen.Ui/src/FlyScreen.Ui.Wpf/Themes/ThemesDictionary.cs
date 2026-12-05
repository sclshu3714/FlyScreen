using System.Windows;
using FlyScreen.Ui.Appearance;

namespace FlyScreen.Ui.Themes;

/// <summary>主题资源字典入口，对标 WPF-UI ThemesDictionary。</summary>
public sealed class ThemesDictionary : ResourceDictionary
{
    private ApplicationTheme _theme = ApplicationTheme.Light;

    public ThemesDictionary()
    {
        ApplyTheme(_theme);
        IconResources.RegisterTo(this);
    }

    public ApplicationTheme Theme
    {
        get => _theme;
        set
        {
            if (_theme == value)
            {
                ThemeService.SyncCurrent(value);
                return;
            }

            _theme = value;
            ApplyTheme(value);
            ThemeService.SyncCurrent(value);
        }
    }

    private void ApplyTheme(ApplicationTheme theme)
    {
        MergedDictionaries.Clear();
        var colorPath = theme switch
        {
            ApplicationTheme.Dark => "Themes/Colors.Dark.xaml",
            ApplicationTheme.Wallpaper => "Themes/Colors.Wallpaper.xaml",
            _ => "Themes/Colors.Light.xaml"
        };

        MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/FlyScreen.Ui.Wpf;component/{colorPath}", UriKind.Absolute)
        });
        MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/FlyScreen.Ui.Wpf;component/Themes/Typography.xaml", UriKind.Absolute)
        });
        MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/FlyScreen.Ui.Wpf;component/Themes/Metrics.xaml", UriKind.Absolute)
        });
    }
}
