using System.Windows;
using System.Windows.Controls;

namespace FlyScreen.Ui.Controls;

/// <summary>对话框宿主层，对标 WPF-UI ContentDialog 宿主隔离。</summary>
public class ContentDialogHost : Grid
{
    private ContentDialog? _current;

    public ContentDialogHost()
    {
        IsHitTestVisible = false;
    }

    /// <summary>在宿主上显示对话框（自动挂接到视觉树并隔离点击）。</summary>
    public async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        ArgumentNullException.ThrowIfNull(dialog);

        if (_current is not null && !ReferenceEquals(_current, dialog))
            _current.Hide();

        if (!Children.Contains(dialog))
            Children.Add(dialog);

        _current = dialog;
        IsHitTestVisible = true;
        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            if (ReferenceEquals(_current, dialog))
                _current = null;
            IsHitTestVisible = Children.OfType<ContentDialog>().Any(d => d.IsOpen);
        }
    }
}

/// <summary>可选服务入口：绑定到窗口级 <see cref="ContentDialogHost"/>。</summary>
public sealed class ContentDialogService
{
    public ContentDialogHost? DialogHost { get; set; }

    public Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        if (DialogHost is null)
            throw new InvalidOperationException("ContentDialogService.DialogHost 未设置。");
        return DialogHost.ShowAsync(dialog);
    }
}
