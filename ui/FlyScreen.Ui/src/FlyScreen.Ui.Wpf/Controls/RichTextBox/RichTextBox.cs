using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace FlyScreen.Ui.Controls;

/// <summary>富文本框，对标 WPF-UI RichTextBox。</summary>
public class RichTextBox : System.Windows.Controls.RichTextBox
{
    private TextBlock? _placeholder;

    static RichTextBox()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(RichTextBox),
            new FrameworkPropertyMetadata(typeof(RichTextBox)));
    }

    public static readonly DependencyProperty PlaceholderTextProperty =
        DependencyProperty.Register(nameof(PlaceholderText), typeof(string), typeof(RichTextBox),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(RichTextBox),
            new PropertyMetadata(new CornerRadius(6)));

    public string PlaceholderText
    {
        get => (string)GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _placeholder = GetTemplateChild("Placeholder") as TextBlock;
        UpdatePlaceholderVisibility();
    }

    protected override void OnTextChanged(TextChangedEventArgs e)
    {
        base.OnTextChanged(e);
        UpdatePlaceholderVisibility();
    }

    private void UpdatePlaceholderVisibility()
    {
        if (_placeholder is null) return;
        var range = new TextRange(Document.ContentStart, Document.ContentEnd);
        _placeholder.Visibility = string.IsNullOrWhiteSpace(range.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }
}
