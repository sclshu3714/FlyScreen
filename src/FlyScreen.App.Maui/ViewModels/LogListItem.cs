using FlyScreen.AppMaui.Helpers;
using FlyScreen.Models;
using FlyScreen.Services;
using Microsoft.Maui.Controls;

namespace FlyScreen.AppMaui;

/// <summary>日志列表行：自绘选中底色，避免平台复选框。</summary>
internal sealed class LogListItem(AppLogEntry entry) : System.ComponentModel.INotifyPropertyChanged
{
    private static readonly Color NormalBg = Colors.Transparent;
    private bool _isSelected;

    public AppLogEntry Entry { get; } = entry;
    public string TimeText => Entry.TimeText;
    public string LevelText => Entry.LevelText;
    public string Message => Entry.Message;
    public AppLogLevel Level => Entry.Level;
    public string Display => Entry.Display;

    public Color RowBg
    {
        get
        {
            if (!_isSelected) return NormalBg;
            var dark = MauiThemeService.IsDark(MauiThemeService.Current);
            if (Application.Current?.Resources.TryGetValue("BlueSoft", out var v) == true && v is Color c)
                return c;
            return Color.FromArgb(dark ? "#1E3A5F" : "#DBEAFE");
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(IsSelected)));
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(RowBg)));
        }
    }

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
}

