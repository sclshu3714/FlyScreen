using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Controls;

namespace FlyScreen.Ui.Gallery.Demo;

public class DemoPageBase : Page, INotifyPropertyChanged
{
    protected DemoPageBase()
    {
        Background = System.Windows.Media.Brushes.Transparent;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected void RaiseSamples()
    {
        Raise(nameof(SampleXaml));
        Raise(nameof(SampleCsharp));
    }

    protected void SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (Equals(field, value)) return;
        field = value;
        Raise(name);
        RaiseSamples();
    }

    public virtual string SampleXaml => string.Empty;
    public virtual string SampleCsharp => string.Empty;
}
