using FlyScreen.Helpers.Localization;
using FlyScreen.Ui.Maui;

namespace FlyScreen.AppMaui.Views.Dialogs;

/// <summary>手机端解锁密码录入（模态页）：逐台电脑填写 Windows 登录密码。</summary>
public static class PhoneUnlockPasswordPrompt
{
    private static int _open;

    public static async Task<IReadOnlyDictionary<string, string>?> PromptAsync(
        Page host,
        IReadOnlyList<(string MachineName, string Label)> machines)
    {
        if (machines.Count == 0) return new Dictionary<string, string>();
        if (Interlocked.CompareExchange(ref _open, 1, 0) != 0) return null;

        try
        {
            var tcs = new TaskCompletionSource<IReadOnlyDictionary<string, string>?>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var page = new UnlockPasswordsPage(machines, result => tcs.TrySetResult(result));

            await host.Navigation.PushModalAsync(page, animated: true).ConfigureAwait(true);
            var result = await tcs.Task.ConfigureAwait(true);
            try { await page.Navigation.PopModalAsync(animated: true).ConfigureAwait(true); }
            catch { /* ignore */ }
            return result;
        }
        finally
        {
            Interlocked.Exchange(ref _open, 0);
        }
    }

    private sealed class UnlockPasswordsPage : ContentPage
    {
        private readonly Dictionary<string, SecurePasswordBox> _entries = new(StringComparer.OrdinalIgnoreCase);

        public UnlockPasswordsPage(
            IReadOnlyList<(string MachineName, string Label)> machines,
            Action<IReadOnlyDictionary<string, string>?> complete)
        {
            Title = Loc.T("Tray.UnlockPasswords.Title");
            BackgroundColor = Color.FromArgb("#F21F1F23");

            var rows = new VerticalStackLayout { Spacing = 12, Padding = new Thickness(16) };
            rows.Children.Add(new Label
            {
                Text = Loc.T("Tray.UnlockPasswords.Title"),
                FontSize = 16,
                FontAttributes = FontAttributes.Bold,
                TextColor = Colors.White
            });

            foreach (var (name, label) in machines)
            {
                rows.Children.Add(new Label
                {
                    Text = label,
                    FontSize = 13,
                    TextColor = Color.FromArgb("#D4D4D8"),
                    LineBreakMode = LineBreakMode.TailTruncation,
                    MaxLines = 1
                });

                var entry = new SecurePasswordBox
                {
                    Placeholder = Loc.T("Tray.UnlockPasswords.Password"),
                    ShowPasswordTip = Loc.T("Sec.ShowPassword"),
                    HidePasswordTip = Loc.T("Sec.HidePassword"),
                    HeightRequest = 42
                };
                _entries[name] = entry;
                rows.Children.Add(entry);
            }

            var ok = new Button
            {
                Text = Loc.T("Tray.UnlockPasswords.Ok"),
                HeightRequest = 42,
                BackgroundColor = Color.FromArgb("#2563EB"),
                TextColor = Colors.White
            };
            var cancel = new Button
            {
                Text = Loc.T("Tray.UnlockPasswords.Cancel"),
                HeightRequest = 42,
                BackgroundColor = Color.FromArgb("#3F3F46"),
                TextColor = Colors.White
            };

            ok.Clicked += (_, _) =>
            {
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var (name, entry) in _entries)
                {
                    var pwd = entry.Password ?? "";
                    if (string.IsNullOrEmpty(pwd)) continue;
                    map[name] = pwd;
                }

                if (map.Count == 0) return;
                complete(map);
            };
            cancel.Clicked += (_, _) => complete(null);

            rows.Children.Add(new HorizontalStackLayout
            {
                Spacing = 8,
                HorizontalOptions = LayoutOptions.End,
                Children = { cancel, ok }
            });

            Content = new ScrollView { Content = rows };
        }
    }
}
