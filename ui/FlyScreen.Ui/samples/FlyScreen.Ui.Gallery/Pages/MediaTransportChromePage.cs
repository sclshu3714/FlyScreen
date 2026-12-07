using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using FlyScreen.Ui.Gallery.Controls;
using FlyScreen.Ui.Gallery.Demo;
using FlyScreen.Ui.Icons;
using FlyScreen.Ui.Typography;
using Fui = global::FlyScreen.Ui.Controls;
using Button = System.Windows.Controls.Button;

namespace FlyScreen.Ui.Gallery.Pages;

/// <summary>对标 VideoWall 运输条：倍速下拉、清晰度/选集/设置弹层、音量竖条、PiP/宽屏/全屏状态。</summary>
[DemoPage("MediaTransportChrome", "反馈", 33)]
public sealed class MediaTransportChromePage : DemoPageBase
{
    private static readonly TimeSpan DemoDuration = TimeSpan.FromSeconds(14);
    private static readonly double[] SpeedSteps = [0.75, 1.0, 1.25, 1.5, 2.0];
    private static readonly string[] DemoEpisodes =
    [
        "屏幕录制 2026-08-15 090338",
        "第 2 集 · 城市夜景",
        "第 3 集 · 样例回放"
    ];

    public MediaTransportChromePage()
    {
        var mono = new FontFamily("Consolas, Cascadia Mono, monospace");
        var muted = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8")!);
        var soft = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#CCE5E7EB")!);
        var accent = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#00D4C8")!);

        var position = TimeSpan.FromSeconds(4);
        var playing = false;
        var rateIndex = 1;
        var episodeIndex = 0;
        var loop = false;
        var autoPlayNext = false;
        var showTitleDuration = true;
        var mutedAudio = false;
        var volume = 80.0;
        var draggingSeek = false;
        var countdownSec = -1; // -1 = 未在倒计时
        var floatHost = new Fui.MediaDesktopFloatHost();
        const double AutoNextLeadSeconds = 5;

        Viewbox Icon(string path, double size = 18) => new()
        {
            Width = size,
            Height = size,
            Child = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(path),
                Fill = Brushes.White,
                Stretch = Stretch.Uniform
            }
        };

        Button ChromeIcon(string path, double size = 18) => new()
        {
            Style = DemoUi.ThemeStyle("MediaChromeIconBtn", "ChromeIconBtn"),
            Content = Icon(path, size)
        };

        Button ChromeText(string text) => new()
        {
            Style = DemoUi.ThemeStyle("MediaChromeTextBtn", "ChromeTextBtn"),
            Content = text
        };

        Border PopupShell(UIElement child, double? minWidth = 140, double? width = null)
        {
            var border = new Border
            {
                Style = DemoUi.ThemeStyle("MediaChromePopupBorder"),
                Child = child,
                MinWidth = minWidth ?? 140
            };
            if (width is { } w) border.Width = w;
            return border;
        }

        Button MenuItem(string text, bool active = false)
        {
            var btn = new Button
            {
                Style = DemoUi.ThemeStyle("MediaChromeMenuItemBtn"),
                Content = text,
                Tag = active ? "Active" : null
            };
            if (active) btn.Foreground = accent;
            return btn;
        }

        Popup MakePopup(FrameworkElement target, UIElement content)
        {
            var popup = new Popup
            {
                Placement = PlacementMode.Top,
                PlacementTarget = target,
                AllowsTransparency = true,
                StaysOpen = false,
                VerticalOffset = -8,
                Child = content
            };
            return popup;
        }

        void CloseMenus(params Popup[] menus)
        {
            foreach (var p in menus)
                p.IsOpen = false;
        }

        // —— 顶栏 ——
        var titleText = new Fui.TextBlock
        {
            Text = DemoEpisodes[0],
            Foreground = Brushes.White,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 360
        };
        var titleDuration = new TextBlock
        {
            Text = FormatTime(DemoDuration),
            Foreground = muted,
            FontSize = 13,
            FontFamily = mono,
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        var topBar = new Grid { Height = 44, VerticalAlignment = VerticalAlignment.Top };
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var backBtn = ChromeIcon(IconPaths.ChevronLeft, 18);
        backBtn.Margin = new Thickness(0, 0, 8, 0);
        var titleRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { titleText, titleDuration }
        };
        Grid.SetColumn(titleRow, 1);
        topBar.Children.Add(backBtn);
        topBar.Children.Add(titleRow);

        // —— Seek ——
        var seek = new Fui.PlaybackSlider
        {
            Kind = Fui.PlaybackSliderKind.Seek,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 8),
            Maximum = DemoDuration.TotalMilliseconds,
            Value = position.TotalMilliseconds
        };
        var timeText = new TextBlock
        {
            Text = FormatTime(position),
            Foreground = soft,
            FontSize = 11,
            FontFamily = mono,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false
        };
        var lengthText = new TextBlock
        {
            Text = FormatTime(DemoDuration),
            Foreground = soft,
            FontSize = 11,
            FontFamily = mono,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false
        };
        var seekRow = new Grid { Height = 40, Margin = new Thickness(0, 0, 0, 8) };
        seekRow.Children.Add(seek);
        seekRow.Children.Add(timeText);
        seekRow.Children.Add(lengthText);

        // —— 左播控 ——
        var playPauseIcon = Icon(IconPaths.Play, 22);
        var playPauseBtn = ChromeIcon(IconPaths.Play, 22);
        playPauseBtn.Content = playPauseIcon;
        playPauseBtn.Margin = new Thickness(0, 0, 6, 0);
        var nextBtn = ChromeIcon(IconPaths.Next, 20);

        // —— 倍速下拉 ——
        var speedBtn = ChromeText("倍速");
        var speedList = new StackPanel();
        var speedPopup = MakePopup(speedBtn, PopupShell(speedList, minWidth: 120));

        // —— 清晰度 ——
        var qualityBtn = ChromeText("1032P");
        var qualityBody = new StackPanel();
        qualityBody.Children.Add(new TextBlock { Text = "清晰度", Foreground = muted, FontSize = 11, Margin = new Thickness(8, 2, 8, 6) });
        qualityBody.Children.Add(new Border
        {
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#22FFFFFF")!),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 7, 12, 7),
            Child = new TextBlock { Text = "智能", Foreground = accent, FontSize = 13 }
        });
        qualityBody.Children.Add(new TextBlock
        {
            Text = "1920×1032",
            Foreground = soft,
            FontSize = 12,
            Margin = new Thickness(12, 8, 12, 2)
        });
        var qualityPopup = MakePopup(qualityBtn, PopupShell(qualityBody, minWidth: 140));

        // —— 选集 ——
        var episodesBtn = ChromeText("选集");
        var episodesList = new StackPanel();
        var episodesPopup = MakePopup(episodesBtn, PopupShell(episodesList, minWidth: 220));

        // —— 设置 ——
        var settingsBtn = ChromeIcon(IconPaths.Settings, 18);
        var loopCheck = new Fui.CheckBox { Content = "循环播放", IsChecked = false, Foreground = Brushes.White, Margin = new Thickness(0, 4, 0, 4) };
        var autoNextCheck = new Fui.CheckBox { Content = "自动播放下一级", IsChecked = false, Foreground = Brushes.White, Margin = new Thickness(0, 4, 0, 4) };
        var titleCheck = new Fui.CheckBox { Content = "显示时长", IsChecked = true, Foreground = Brushes.White, Margin = new Thickness(0, 4, 0, 4) };
        var diagText = new TextBlock
        {
            Text = "1920×1032 @ 12.0 fps\nHW · 缓冲 0 ms",
            Foreground = soft,
            FontSize = 11,
            FontFamily = mono,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0),
            Visibility = Visibility.Collapsed
        };
        var diagToggle = new Button
        {
            Style = DemoUi.ThemeStyle("MediaChromeMenuItemBtn"),
            Content = "诊断信息 ›",
            HorizontalContentAlignment = HorizontalAlignment.Left
        };
        var settingsBody = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = "播放设置", Foreground = Brushes.White, FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) },
                loopCheck,
                autoNextCheck,
                titleCheck,
                new TextBlock { Text = "画面  适应", Foreground = soft, FontSize = 13, Margin = new Thickness(0, 6, 0, 4) },
                diagToggle,
                diagText
            }
        };
        var settingsPopup = MakePopup(settingsBtn, PopupShell(settingsBody, width: 260));

        // —— 音量 ——
        var volumeHost = new Grid { Width = 36, Height = 34, Margin = new Thickness(4, 0, 4, 0) };
        var volumeBtn = ChromeIcon(IconPaths.Volume, 18);
        volumeBtn.Margin = new Thickness(0);
        volumeHost.Children.Add(volumeBtn);
        var volumePct = new TextBlock
        {
            Text = "80%",
            Foreground = Brushes.White,
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 8)
        };
        var volumeSlider = new Fui.PlaybackSlider
        {
            Kind = Fui.PlaybackSliderKind.Volume,
            Value = volume,
            Height = 110
        };
        var volumePopup = new Popup
        {
            Placement = PlacementMode.Top,
            PlacementTarget = volumeHost,
            AllowsTransparency = true,
            StaysOpen = true,
            VerticalOffset = -6,
            Child = PopupShell(new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Children = { volumePct, volumeSlider }
            }, minWidth: 56)
        };

        var pipBtn = ChromeIcon(IconPaths.Pip, 18);
        var maximizeBtn = ChromeIcon(IconPaths.Maximize, 16);
        var fullscreenBtn = ChromeIcon(IconPaths.Fullscreen, 16);
        fullscreenBtn.Margin = new Thickness(0);

        var leftControls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { playPauseBtn, nextBtn }
        };
        var rightControls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        // 倍速/清晰度/选集 包一层 Grid 以便 Popup 锚点
        FrameworkElement Wrap(FrameworkElement btn, Popup popup)
        {
            var g = new Grid { Children = { btn, popup } };
            return g;
        }

        rightControls.Children.Add(Wrap(speedBtn, speedPopup));
        rightControls.Children.Add(Wrap(qualityBtn, qualityPopup));
        rightControls.Children.Add(Wrap(episodesBtn, episodesPopup));
        rightControls.Children.Add(Wrap(settingsBtn, settingsPopup));
        rightControls.Children.Add(volumeHost);
        rightControls.Children.Add(volumePopup);
        rightControls.Children.Add(pipBtn);
        rightControls.Children.Add(maximizeBtn);
        rightControls.Children.Add(fullscreenBtn);

        var controlsRow = new Grid { Margin = new Thickness(0, 2, 0, 0) };
        controlsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        controlsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        controlsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(rightControls, 2);
        controlsRow.Children.Add(leftControls);
        controlsRow.Children.Add(rightControls);

        var countdownHint = new TextBlock
        {
            Text = "",
            Foreground = soft,
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            TextAlignment = TextAlignment.Right,
            Margin = new Thickness(0, 0, 0, 4),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };

        var bottomBar = new Grid();
        bottomBar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        bottomBar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        bottomBar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(seekRow, 1);
        Grid.SetRow(controlsRow, 2);
        bottomBar.Children.Add(countdownHint);
        bottomBar.Children.Add(seekRow);
        bottomBar.Children.Add(controlsRow);

        var frameFill = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops =
            {
                new GradientStop((Color)ColorConverter.ConvertFromString("#0B3D3A")!, 0),
                new GradientStop((Color)ColorConverter.ConvertFromString("#1D4ED8")!, 0.55),
                new GradientStop((Color)ColorConverter.ConvertFromString("#0F172A")!, 1)
            }
        };
        var frameHint = new Fui.TextBlock
        {
            Text = "演示画面 · 点播放推进进度",
            Foreground = muted,
            FontTypography = FontTypography.Caption,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center
        };
        var stage = new Grid { Background = frameFill, Children = { frameHint } };

        var chrome = new Fui.MediaTransportChrome
        {
            MinWidth = 560,
            MinHeight = 320,
            Width = 640,
            Height = 360,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            TopBar = topBar,
            BottomBar = bottomBar,
            Content = stage
        };

        // 预览槽：浮出桌面后留占位，关闭浮窗再还原
        var dockPlaceholder = new Border
        {
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0F172A")!),
            MinWidth = 560,
            MinHeight = 280,
            Visibility = Visibility.Collapsed,
            Child = new Fui.TextBlock
            {
                Text = "播放器已弹出到桌面\n（PiP / 最大化 / 全屏）\n关闭浮窗或按 Esc 返回",
                Foreground = muted,
                FontTypography = FontTypography.Caption,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        var dock = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Children = { chrome, dockPlaceholder }
        };

        var statusHint = DemoUi.Hint("就绪");
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };

        void SetStatus(string text) => statusHint.Text = text;

        void SyncDockPlaceholder()
        {
            var floating = floatHost.IsOpen;
            dockPlaceholder.Visibility = floating ? Visibility.Visible : Visibility.Collapsed;
            if (!floating && chrome.Parent is null)
                dock.Children.Insert(0, chrome);
        }

        void OpenDesktopFloat(Fui.MediaFloatMode mode)
        {
            CloseMenus(speedPopup, qualityPopup, episodesPopup, settingsPopup);
            volumePopup.IsOpen = false;
            var title = $"{titleText.Text} · 播放器";
            floatHost.Show(chrome, mode, title, placementRelativeTo: this);
            chrome.Width = double.NaN;
            chrome.Height = double.NaN;
            chrome.HorizontalAlignment = HorizontalAlignment.Stretch;
            chrome.VerticalAlignment = VerticalAlignment.Stretch;
            SyncDockPlaceholder();
            SyncUi();
            SetStatus(mode switch
            {
                Fui.MediaFloatMode.Pip => "已弹出画中画到桌面",
                Fui.MediaFloatMode.Maximized => "已最大化到桌面",
                Fui.MediaFloatMode.Fullscreen => "已全屏到桌面",
                _ => "浮窗"
            });
        }

        void SyncSpeedMenu()
        {
            speedList.Children.Clear();
            speedList.Children.Add(new TextBlock
            {
                Text = "播放倍速",
                Foreground = muted,
                FontSize = 11,
                Margin = new Thickness(8, 2, 8, 6)
            });
            for (var i = 0; i < SpeedSteps.Length; i++)
            {
                var idx = i;
                var rate = SpeedSteps[i];
                var label = Math.Abs(rate - 1.0) < 0.01 ? "1.0x（正常）" : $"{rate:0.##}x";
                var item = MenuItem(label, active: idx == rateIndex);
                item.Click += (_, _) =>
                {
                    rateIndex = idx;
                    speedBtn.Content = Math.Abs(rate - 1.0) < 0.01 ? "倍速" : $"{rate:0.##}x";
                    speedPopup.IsOpen = false;
                    SetStatus($"倍速 → {rate:0.##}x");
                    SyncSpeedMenu();
                };
                speedList.Children.Add(item);
            }
        }

        void SyncEpisodesMenu()
        {
            episodesList.Children.Clear();
            episodesList.Children.Add(new TextBlock
            {
                Text = "选集",
                Foreground = muted,
                FontSize = 11,
                Margin = new Thickness(8, 2, 8, 6)
            });
            for (var i = 0; i < DemoEpisodes.Length; i++)
            {
                var idx = i;
                var item = MenuItem(DemoEpisodes[i], active: idx == episodeIndex);
                item.Click += (_, _) =>
                {
                    CancelCountdown();
                    episodeIndex = idx;
                    titleText.Text = DemoEpisodes[idx];
                    episodesPopup.IsOpen = false;
                    position = TimeSpan.Zero;
                    playing = true;
                    timer.Start();
                    SetStatus($"已切换 · {DemoEpisodes[idx]}");
                    SyncEpisodesMenu();
                    SyncUi();
                };
                episodesList.Children.Add(item);
            }
        }

        void CancelCountdown()
        {
            countdownSec = -1;
            countdownHint.Visibility = Visibility.Collapsed;
            countdownHint.Text = "";
        }

        void PlayNextEpisode(string reason)
        {
            CancelCountdown();
            episodeIndex = (episodeIndex + 1) % DemoEpisodes.Length;
            titleText.Text = DemoEpisodes[episodeIndex];
            position = TimeSpan.Zero;
            playing = true;
            timer.Start();
            SetStatus($"{reason} · {DemoEpisodes[episodeIndex]}");
            SyncEpisodesMenu();
            SyncUi();
        }

        void UpdateCountdownUi()
        {
            if (countdownSec < 0)
            {
                countdownHint.Visibility = Visibility.Collapsed;
                countdownHint.Text = "";
                return;
            }

            var nextName = DemoEpisodes[(episodeIndex + 1) % DemoEpisodes.Length];
            countdownHint.Text = countdownSec <= 0
                ? $"即将播放 · {nextName}"
                : $"{countdownSec} 秒后播放下一级 · {nextName}";
            countdownHint.Visibility = Visibility.Visible;
        }

        void SyncUi()
        {
            if (!draggingSeek)
                seek.Value = Math.Clamp(position.TotalMilliseconds, 0, seek.Maximum);
            timeText.Text = FormatTime(position);
            playPauseIcon.Child = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(playing ? IconPaths.Pause : IconPaths.Play),
                Fill = Brushes.White,
                Stretch = Stretch.Uniform
            };
            volumeBtn.Content = Icon(mutedAudio || volume <= 0 ? IconPaths.Mute : IconPaths.Volume, 18);
            volumePct.Text = mutedAudio ? "静音" : $"{(int)Math.Round(volume)}%";
            titleDuration.Visibility = showTitleDuration ? Visibility.Visible : Visibility.Collapsed;
            fullscreenBtn.Content = Icon(
                floatHost.Mode == Fui.MediaFloatMode.Fullscreen ? IconPaths.FullscreenExit : IconPaths.Fullscreen, 16);
            chrome.IsChromeVisible = true;

            var modeLabel = floatHost.Mode switch
            {
                Fui.MediaFloatMode.Pip => "桌面 PiP",
                Fui.MediaFloatMode.Maximized => "桌面最大化",
                Fui.MediaFloatMode.Fullscreen => "桌面全屏",
                _ => null
            };
            frameHint.Text = playing
                ? $"播放中 {FormatTime(position)} / {FormatTime(DemoDuration)}" +
                  (modeLabel is null ? "" : $" · {modeLabel}")
                : "演示画面 · 点播放推进进度" + (modeLabel is null ? "" : $" · {modeLabel}");
            var t = DemoDuration.TotalMilliseconds <= 0 ? 0 : position.TotalMilliseconds / DemoDuration.TotalMilliseconds;
            frameFill.GradientStops[1].Offset = 0.25 + 0.5 * t;
            UpdateCountdownUi();
        }

        void ToggleMenu(Popup popup)
        {
            var open = !popup.IsOpen;
            CloseMenus(speedPopup, qualityPopup, episodesPopup, settingsPopup);
            volumePopup.IsOpen = false;
            popup.IsOpen = open;
        }

        timer.Tick += (_, _) =>
        {
            if (!playing) return;
            position += TimeSpan.FromMilliseconds(50 * SpeedSteps[rateIndex]);

            var remain = (DemoDuration - position).TotalSeconds;
            if (autoPlayNext && !loop && remain <= AutoNextLeadSeconds && remain > 0)
            {
                var sec = (int)Math.Ceiling(remain);
                if (sec != countdownSec)
                {
                    countdownSec = sec;
                    UpdateCountdownUi();
                }
            }
            else if (countdownSec >= 0 && (!autoPlayNext || remain > AutoNextLeadSeconds))
            {
                CancelCountdown();
            }

            if (position >= DemoDuration)
            {
                if (autoPlayNext && !loop)
                {
                    PlayNextEpisode("自动播放下一级");
                    return;
                }

                if (loop)
                    position = TimeSpan.Zero;
                else
                {
                    position = DemoDuration;
                    playing = false;
                    timer.Stop();
                    CancelCountdown();
                }
            }
            SyncUi();
        };

        playPauseBtn.Click += (_, _) =>
        {
            if (position >= DemoDuration) position = TimeSpan.Zero;
            playing = !playing;
            if (playing) timer.Start();
            else
            {
                timer.Stop();
                CancelCountdown();
            }
            SetStatus(playing ? "播放" : "暂停");
            SyncUi();
        };
        nextBtn.Click += (_, _) => PlayNextEpisode("下一集");
        backBtn.Click += (_, _) =>
        {
            if (floatHost.IsOpen)
            {
                floatHost.Close();
                SetStatus("已关闭桌面浮窗");
            }
            else
            {
                playing = false;
                timer.Stop();
                SetStatus("返回");
            }
            SyncUi();
        };

        topBar.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ChangedButton != System.Windows.Input.MouseButton.Left) return;
            if (e.OriginalSource is DependencyObject d &&
                (d is Button || FindAncestor<Button>(d) is not null))
                return;
            floatHost.TryDragMove();
        };

        floatHost.Closed += (_, _) =>
        {
            chrome.Width = 640;
            chrome.Height = 360;
            SyncDockPlaceholder();
            SyncUi();
            SetStatus("浮窗已关闭，回到 Gallery");
        };
        floatHost.ModeChanged += (_, mode) =>
        {
            SyncDockPlaceholder();
            SyncUi();
            if (mode != Fui.MediaFloatMode.None)
                SetStatus($"桌面浮窗 · {mode}");
        };

        speedBtn.Click += (_, _) =>
        {
            SyncSpeedMenu();
            ToggleMenu(speedPopup);
        };
        qualityBtn.Click += (_, _) => ToggleMenu(qualityPopup);
        episodesBtn.Click += (_, _) =>
        {
            SyncEpisodesMenu();
            ToggleMenu(episodesPopup);
        };
        settingsBtn.Click += (_, _) => ToggleMenu(settingsPopup);

        loopCheck.Checked += (_, _) =>
        {
            loop = true;
            CancelCountdown();
            SetStatus("循环：开");
        };
        loopCheck.Unchecked += (_, _) => { loop = false; SetStatus("循环：关"); };
        autoNextCheck.Checked += (_, _) =>
        {
            autoPlayNext = true;
            SetStatus("自动播放下一级：开");
        };
        autoNextCheck.Unchecked += (_, _) =>
        {
            autoPlayNext = false;
            CancelCountdown();
            SetStatus("自动播放下一级：关");
        };
        titleCheck.Checked += (_, _) => { showTitleDuration = true; SyncUi(); };
        titleCheck.Unchecked += (_, _) => { showTitleDuration = false; SyncUi(); };
        diagToggle.Click += (_, _) =>
            diagText.Visibility = diagText.Visibility == Visibility.Visible
                ? Visibility.Collapsed
                : Visibility.Visible;

        volumeBtn.Click += (_, _) =>
        {
            mutedAudio = !mutedAudio;
            SetStatus(mutedAudio ? "静音" : $"音量 {(int)volume}%");
            SyncUi();
        };
        volumeHost.MouseEnter += (_, _) =>
        {
            CloseMenus(speedPopup, qualityPopup, episodesPopup, settingsPopup);
            volumePopup.IsOpen = true;
        };
        volumeHost.MouseLeave += (_, _) =>
        {
            if (!volumePopup.IsMouseOver)
                volumePopup.IsOpen = false;
        };
        volumePopup.MouseLeave += (_, _) =>
        {
            if (!volumeHost.IsMouseOver)
                volumePopup.IsOpen = false;
        };
        volumeSlider.ValueChanged += (_, e) =>
        {
            volume = e.NewValue;
            if (volume > 0) mutedAudio = false;
            SyncUi();
        };

        pipBtn.Click += (_, _) =>
        {
            if (floatHost.Mode == Fui.MediaFloatMode.Pip)
                floatHost.Close();
            else
                OpenDesktopFloat(Fui.MediaFloatMode.Pip);
        };
        maximizeBtn.Click += (_, _) =>
        {
            if (floatHost.Mode == Fui.MediaFloatMode.Maximized)
                floatHost.Close();
            else
                OpenDesktopFloat(Fui.MediaFloatMode.Maximized);
        };
        fullscreenBtn.Click += (_, _) =>
        {
            if (floatHost.Mode == Fui.MediaFloatMode.Fullscreen)
                floatHost.Close();
            else
                OpenDesktopFloat(Fui.MediaFloatMode.Fullscreen);
        };

        seek.PreviewMouseLeftButtonDown += (_, _) =>
        {
            draggingSeek = true;
            playing = false;
            timer.Stop();
            CancelCountdown();
            SyncUi();
        };
        seek.PreviewMouseLeftButtonUp += (_, _) =>
        {
            draggingSeek = false;
            position = TimeSpan.FromMilliseconds(seek.Value);
            if ((DemoDuration - position).TotalSeconds > AutoNextLeadSeconds)
                CancelCountdown();
            SyncUi();
        };
        seek.ValueChanged += (_, e) =>
        {
            if (!draggingSeek) return;
            position = TimeSpan.FromMilliseconds(e.NewValue);
            timeText.Text = FormatTime(position);
            if ((DemoDuration - position).TotalSeconds > AutoNextLeadSeconds)
                CancelCountdown();
        };

        Unloaded += (_, _) =>
        {
            timer.Stop();
            floatHost.Close();
            CloseMenus(speedPopup, qualityPopup, episodesPopup, settingsPopup);
            volumePopup.IsOpen = false;
        };

        SyncSpeedMenu();
        SyncEpisodesMenu();
        SyncUi();

        Content = DemoUi.Build(
            dock,
            new StackPanel
            {
                Children =
                {
                    DemoUi.BoundCheckBox("IsChromeVisible", chrome, nameof(Fui.MediaTransportChrome.IsChromeVisible)),
                    statusHint,
                    DemoUi.Hint("倍速下拉；清晰度/选集/设置；音量竖条。最大化铺满工作区，底栏可见。", 8),
                    DemoUi.Hint("设置「自动播放下一级」：片尾 5 秒倒计时后自动切下一集。PiP/最大化/全屏弹出桌面，Esc 退出。", 8)
                }
            },
            () => """
                  <ui:MediaTransportChrome>…</ui:MediaTransportChrome>
                  // floatHost.Show(chrome, MediaFloatMode.Pip|Maximized|Fullscreen);
                  """,
            () => """
                  var floatHost = new MediaDesktopFloatHost();
                  floatHost.Show(chrome, MediaFloatMode.Pip, title: "…");
                  """);
    }

    private static string FormatTime(TimeSpan t) =>
        $"{(int)t.TotalMinutes:00}:{t.Seconds:00}";

    private static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d is not null)
        {
            if (d is T match) return match;
            d = VisualTreeHelper.GetParent(d);
        }
        return null;
    }
}
