using System.Windows;
using System.Windows.Controls;
using FlyScreen.Ui.Appearance;
using FlyScreen.Ui.Gallery.Controls;
using FlyScreen.Ui.Gallery.Demo;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Typography;
using Fui = global::FlyScreen.Ui.Controls;

namespace FlyScreen.Ui.Gallery.Pages;

[DemoPage("Button", "基础", 10, Icon = "Add")]
public partial class ButtonPage : DemoPageBase
{
    private readonly Fui.Button _demoButton;
    private readonly Fui.TextBlock _clickLog;
    private readonly Fui.ComboBox _appearanceBox;
    private readonly Fui.CheckBox _showIcon;
    private readonly Fui.CheckBox _showContent;
    private readonly DemoLayout _layout;
    private int _clicks;

    public ButtonPage()
    {
        InitializeComponent();
        _demoButton = new Fui.Button
        {
            Content = "Hello World",
            Appearance = ControlAppearance.Primary,
            Icon = new Fui.SymbolIcon(Symbol.Save)
        };
        _demoButton.Click += OnClick;
        _clickLog = new Fui.TextBlock
        {
            Margin = new Thickness(0, 16, 0, 0),
            FontTypography = FontTypography.Caption
        };

        var contentBox = new Fui.TextBox { Text = "Hello World", Width = 220 };
        contentBox.TextChanged += (_, _) =>
        {
            _demoButton.Content = contentBox.Text;
            RefreshSamples();
        };

        _appearanceBox = new Fui.ComboBox
        {
            ItemsSource = Enum.GetValues<ControlAppearance>(),
            SelectedItem = ControlAppearance.Primary,
            Width = 220
        };
        _appearanceBox.SelectionChanged += (_, _) =>
        {
            if (_appearanceBox.SelectedItem is ControlAppearance appearance)
            {
                _demoButton.Appearance = appearance;
                RefreshSamples();
            }
        };

        var enabled = DemoUi.BoundCheckBox("IsEnabled", _demoButton, nameof(UIElement.IsEnabled), new Thickness(0, 12, 0, 0));
        enabled.Checked += (_, _) => RefreshSamples();
        enabled.Unchecked += (_, _) => RefreshSamples();

        _showIcon = new Fui.CheckBox { Content = "Show Icon", IsChecked = true, Margin = new Thickness(0, 8, 0, 0) };
        _showIcon.Checked += (_, _) => OnIconToggle();
        _showIcon.Unchecked += (_, _) => OnIconToggle();

        _showContent = DemoUi.BoundCheckBox("Show Content", _demoButton, nameof(Fui.Button.ShowContent), new Thickness(0, 8, 0, 0));
        _showContent.Checked += (_, _) => RefreshSamples();
        _showContent.Unchecked += (_, _) => RefreshSamples();

        _layout = new DemoLayout
        {
            Preview = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children = { _demoButton, _clickLog }
            },
            Properties = new StackPanel
            {
                Children =
                {
                    DemoUi.Label("Content"),
                    contentBox,
                    DemoUi.Label("Appearance", topMargin: 12),
                    _appearanceBox,
                    enabled,
                    _showIcon,
                    _showContent
                }
            }
        };
        RefreshSamples();
        Content = _layout;
    }

    public override string SampleXaml =>
        $$"""
        <ui:Button Content="{{_demoButton.Content}}"
                   Appearance="{{_demoButton.Appearance}}"
                   IsEnabled="{{_demoButton.IsEnabled}}"
                   ShowContent="{{_demoButton.ShowContent}}"
                   Icon="{ui:SymbolIcon Symbol=Save}" />
        """;

    public override string SampleCsharp =>
        $$"""
        var button = new Button
        {
            Content = "Hello World",
            Appearance = ControlAppearance.Primary,
            ShowContent = {{(_demoButton.ShowContent ? "true" : "false")}},
            Icon = new SymbolIcon(Symbol.Save)
        };
        """;

    private void OnIconToggle()
    {
        _demoButton.Icon = _showIcon.IsChecked == true ? new Fui.SymbolIcon(Symbol.Save) : null;
        RefreshSamples();
    }

    private void OnClick(object sender, RoutedEventArgs e)
    {
        _clicks++;
        _clickLog.Text = $"Clicked {_clicks}";
    }

    private void RefreshSamples()
    {
        _layout.SampleXaml = SampleXaml;
        _layout.SampleCsharp = SampleCsharp;
        RaiseSamples();
    }
}
