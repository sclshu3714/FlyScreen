using System.Windows;
using System.Windows.Controls;
using FlyScreen.Ui.Appearance;
using Fui = global::FlyScreen.Ui.Controls;

namespace FlyScreen.Ui.Gallery.Controls;

public partial class DemoLayout : UserControl
{
    private string _xaml = string.Empty;
    private string _csharp = string.Empty;
    private bool _showXaml = true;

    public DemoLayout()
    {
        InitializeComponent();
    }

    public static readonly DependencyProperty PreviewProperty =
        DependencyProperty.Register(nameof(Preview), typeof(object), typeof(DemoLayout),
            new PropertyMetadata(null, (d, e) => ((DemoLayout)d).PreviewHost.Content = e.NewValue));

    public static readonly DependencyProperty PropertiesProperty =
        DependencyProperty.Register(nameof(Properties), typeof(object), typeof(DemoLayout),
            new PropertyMetadata(null, (d, e) => ((DemoLayout)d).PropertiesHost.Content = e.NewValue));

    public static readonly DependencyProperty SampleXamlProperty =
        DependencyProperty.Register(nameof(SampleXaml), typeof(string), typeof(DemoLayout),
            new PropertyMetadata(string.Empty, (d, e) =>
            {
                var layout = (DemoLayout)d;
                layout._xaml = e.NewValue as string ?? string.Empty;
                layout.RefreshCode();
            }));

    public static readonly DependencyProperty SampleCsharpProperty =
        DependencyProperty.Register(nameof(SampleCsharp), typeof(string), typeof(DemoLayout),
            new PropertyMetadata(string.Empty, (d, e) =>
            {
                var layout = (DemoLayout)d;
                layout._csharp = e.NewValue as string ?? string.Empty;
                layout.RefreshCode();
            }));

    public object? Preview
    {
        get => GetValue(PreviewProperty);
        set => SetValue(PreviewProperty, value);
    }

    public object? Properties
    {
        get => GetValue(PropertiesProperty);
        set => SetValue(PropertiesProperty, value);
    }

    public string SampleXaml
    {
        get => (string)GetValue(SampleXamlProperty);
        set => SetValue(SampleXamlProperty, value);
    }

    public string SampleCsharp
    {
        get => (string)GetValue(SampleCsharpProperty);
        set => SetValue(SampleCsharpProperty, value);
    }

    private void OnXamlTab(object sender, RoutedEventArgs e)
    {
        _showXaml = true;
        XamlTab.Appearance = ControlAppearance.Secondary;
        CsharpTab.Appearance = ControlAppearance.Transparent;
        RefreshCode();
    }

    private void OnCsharpTab(object sender, RoutedEventArgs e)
    {
        _showXaml = false;
        XamlTab.Appearance = ControlAppearance.Transparent;
        CsharpTab.Appearance = ControlAppearance.Secondary;
        RefreshCode();
    }

    private void RefreshCode() =>
        CodeBox.Text = _showXaml ? _xaml : _csharp;
}
