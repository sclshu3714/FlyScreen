using Microsoft.Maui.Controls;

namespace FlyScreen.AppMaui.Helpers;

/// <summary>页视图向上查找宿主 MainPage 的辅助方法。</summary>
internal static class MauiElementTree
{
    /// <summary>沿 Parent 链向上查找 <see cref="MainPage"/>。</summary>
    public static MainPage? FindMainPage(this Element? element)
    {
        for (var e = element; e is not null; e = e.Parent)
        {
            if (e is MainPage page) return page;
        }

        return null;
    }
}
