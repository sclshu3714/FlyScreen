#if ANDROID
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using FlyScreen.AppMaui.Services;
using FlyScreen.AppMaui.Views.Controls;
using FlyScreen.Services;
using FlyScreen.Services.Network;
using FlyScreen.Services.ScreenExtend;
using FlyScreen.Ui.Icons;
using Microsoft.Maui.Devices;
using AView = Android.Views.View;
using MotionEventArgs = Android.Views.View.TouchEventArgs;
using MAbsoluteLayout = Microsoft.Maui.Controls.AbsoluteLayout;

namespace FlyScreen.AppMaui.Platforms.Android;

/// <summary>
/// Android 投影从机全屏页。
/// 触摸绑在全屏 touchPad 平台 View 上（画面 Image 设 InputTransparent，避免抢事件）。
/// - 单指移动/点按：远程控制（坐标反算缩放平移）
/// - 双指：ScaleGestureDetector 以两指中点为锚缩放；捏合结束后可双指平移
/// - 右下角 1:1 复位（不用双击）
/// </summary>
public sealed class AndroidProjectionSinkPage : ContentPage
{
    private const float MinScale = 1f;
    private const float MaxScale = 5f;
    private const float TapSlopPx = 24f;

    private readonly ScreenExtendService _service;
    private readonly string _peer;
    private readonly Image _image;
    private readonly BoxView _touchPad; // 全屏触摸层，保证一定能接到事件
    private readonly Label _waiting;
    private readonly Label _hint;
    private readonly UiBubbleMenu _bubbleMenu;
    private readonly PhoneTrayBubble _trayBubble;
    private readonly PhoneImeEntry _kbEntry;
    private readonly VerticalStackLayout _kbStrip;
    private readonly ScreenExtendReverseMoveGate _gate = new();

    private bool _keyboardOpen;
    private readonly SemaphoreSlim _keyLock = new(1, 1);
    private readonly HashSet<ushort> _heldMods = new();
    private bool _latchCtrl;
    private bool _latchShift;
    private bool _latchAlt;

    private ImageView? _nativeImage;
    private AView? _touchView;
    private ScaleGestureDetector? _scaleDetector;
    private Bitmap? _frameBitmap;
    private int _contentW;
    private int _contentH;
    private int _presentBusy;
    private byte[]? _pendingJpeg;
    private int _pendingKind;
    private bool _closing;

    private float _viewScale = 1f;
    private float _tx;
    private float _ty;
    private float _lastNx = 0.5f;
    private float _lastNy = 0.5f;
    private float _lastMidX;
    private float _lastMidY;
    private float _downX;
    private float _downY;
    private bool _moved;
    private bool _twoFinger;
    private int _activePointerId = -1;

    public AndroidProjectionSinkPage(ScreenExtendService service, string peer)
    {
        _service = service;
        _peer = peer.Trim();
        Title = "投影";
        BackgroundColor = Colors.Black;

        _image = new Image
        {
            Aspect = Aspect.AspectFit,
            BackgroundColor = Colors.Black,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            AnchorX = 0.5,
            AnchorY = 0.5,
            InputTransparent = true // 画面不抢触摸；由上层 touchPad 接收
        };

        // 极低透明度触摸垫：完全 Transparent 在部分机型上不参与命中测试
        _touchPad = new BoxView
        {
            Color = Microsoft.Maui.Graphics.Color.FromRgba(0, 0, 0, 0.01),
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            InputTransparent = false,
            ZIndex = 10
        };

        _waiting = new Label
        {
            Text = "等待投影画面…",
            TextColor = Colors.White,
            Opacity = 0.7,
            FontSize = 18,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            InputTransparent = true
        };
        _hint = new Label
        {
            Text = "单指远程控制 · 双指缩放/平移",
            TextColor = Colors.White,
            Opacity = 0.45,
            FontSize = 12,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.End,
            Margin = new Thickness(0, 0, 0, 56),
            InputTransparent = true
        };
        _bubbleMenu = new UiBubbleMenu
        {
            ZIndex = 60,
            MenuStyle = FlyScreen.Ui.BubbleMenu.BubbleMenuStyle.Detached,
            PositionMode = FlyScreen.Ui.BubbleMenu.BubbleMenuPositionMode.Fixed,
            ShowMainButton = false,
            LongPressDuration = 0,
            ItemDiameter = 46,
            RingRadius = 100,
            InputTransparent = true
        };
        _trayBubble = new PhoneTrayBubble(_bubbleMenu, BuildBubbleMenuItems);

        _kbEntry = new PhoneImeEntry
        {
            Placeholder = "点这里打字（直发电脑）",
            PlaceholderColor = Microsoft.Maui.Graphics.Color.FromRgba(255, 255, 255, 0.5),
            TextColor = Colors.White,
            FontSize = 13,
            HeightRequest = 36,
            InputTransparent = false,
            ZIndex = 31
        };
        _kbEntry.RemoteText += t => _ = SendTextChunkAsync(t);
        _kbEntry.RemoteKey += (vk, ext, shift, ctrl) => _ = SendVkAsync(vk, ext, ctrl, shift);

        var kbRow1 = new HorizontalStackLayout { Spacing = 6, HorizontalOptions = LayoutOptions.Center };
        kbRow1.Children.Add(KbKey("Esc", () => SendVkAsync(0x1B)));
        kbRow1.Children.Add(KbKey("Tab", () => SendVkAsync(0x09)));
        kbRow1.Children.Add(KbLatch("Ctrl", KeyLatch.Ctrl));
        kbRow1.Children.Add(KbLatch("Shift", KeyLatch.Shift));
        kbRow1.Children.Add(KbLatch("Alt", KeyLatch.Alt));
        kbRow1.Children.Add(KbKey("Win", () => SendVkAsync(0x5B, extended: true)));

        var kbRow2 = new HorizontalStackLayout { Spacing = 6, HorizontalOptions = LayoutOptions.Center };
        kbRow2.Children.Add(KbKey("←", () => SendVkAsync(0x25, extended: true)));
        kbRow2.Children.Add(KbKey("↑", () => SendVkAsync(0x26, extended: true)));
        kbRow2.Children.Add(KbKey("↓", () => SendVkAsync(0x28, extended: true)));
        kbRow2.Children.Add(KbKey("→", () => SendVkAsync(0x27, extended: true)));
        kbRow2.Children.Add(KbKey("Enter", () => SendVkAsync(0x0D)));
        kbRow2.Children.Add(KbKey("⌫", () => SendVkAsync(0x08)));

        _kbStrip = new VerticalStackLayout
        {
            Spacing = 6,
            Padding = new Thickness(8),
            IsVisible = false,
            VerticalOptions = LayoutOptions.End,
            Margin = new Thickness(0, 0, 0, 10),
            ZIndex = 30
        };
        _kbStrip.Children.Add(_kbEntry);
        _kbStrip.Children.Add(kbRow1);
        _kbStrip.Children.Add(kbRow2);

        var layer = new Grid();
        layer.Children.Add(_image);
        layer.Children.Add(_touchPad);
        layer.Children.Add(_waiting);
        layer.Children.Add(_hint);
        layer.Children.Add(_kbStrip);
        layer.Children.Add(_bubbleMenu);

        SizeChanged += (_, _) =>
        {
            ClampTranslation();
            ApplyViewTransform();
        };

        Content = layer;
        Loaded += (_, _) => EnsureTouchBound();
        _touchPad.HandlerChanged += (_, _) => EnsureTouchBound();
        _image.HandlerChanged += (_, _) =>
        {
            BindNativeImage();
            ApplyViewTransform();
        };
        // 尺寸出来后再绑一次，避免 Handler 时尚无 PlatformView
        _touchPad.SizeChanged += (_, _) => EnsureTouchBound();
        _service.RemoteControlChanged += OnRemoteControlChanged;
    }

    private void OnRemoteControlChanged()
    {
        // 门控由 CanSendReverseInput 控制；仅刷新提示
        MainThread.BeginInvokeOnMainThread(() =>
        {
            _hint.Text = _service.CanSendReverseInput
                ? "单指远程控制 · 双指缩放/平移 · 长按气泡菜单"
                : "双指缩放/平移（远程控制未开启）· 长按气泡菜单";

            // 远程控制被关掉时仍开着键盘：输入已经发不出去，直接收起
            if (!_service.CanSendReverseInput && _keyboardOpen)
                _ = SetKeyboardOpenAsync(false);
        });
    }

    private async Task ShowSmartMenuAsync()
    {
        _service.TryGetSinkSessionState(_peer, out var state);
        var curW = state.PreferredWidth;
        var curH = state.PreferredHeight;
        var curFps = state.Fps;
        var curQ = state.JpegQuality;
        var action = await DisplayActionSheet(
            "智能",
            "取消",
            null,
            ProjectionSmartMenuLabels.ResolutionParent(curW, curH),
            ProjectionSmartMenuLabels.FpsParent(curFps),
            ProjectionSmartMenuLabels.QualityParent(curQ),
            state.AudioSync ? "同步声音 ✓" : "同步声音",
            state.RemoteControl ? "远程控制 ✓" : "远程控制",
            _keyboardOpen ? "键盘 ✓" : "键盘",
            state.PrivacyHostShield ? "隐私屏保 ✓" : "隐私屏保",
            state.CropBlackBars ? "去除黑边 ✓" : "去除黑边");
        if (string.IsNullOrEmpty(action) || action == "取消") return;

        if (action.StartsWith("分辨率", StringComparison.Ordinal))
        {
            var labels = ProjectionDisplayPresets.Resolutions
                .Select(r => ProjectionSmartMenuLabels.Mark(
                    ProjectionDisplayPresets.ResolutionLabel(r.W, r.H),
                    ProjectionSmartMenuLabels.IsCurrentResolution(curW, curH, r.W, r.H)))
                .ToArray();
            var pick = await DisplayActionSheet(
                ProjectionSmartMenuLabels.ResolutionParent(curW, curH), "取消", null, labels);
            var idx = Array.FindIndex(labels, l => l == pick);
            if (idx < 0) return;
            var (w, h) = ProjectionDisplayPresets.Resolutions[idx];
            await ApplySettingsAsync(new ScreenExtendSettingsUpdatePayload
            {
                Flags = (int)ScreenExtendSettingsFlags.Size,
                PreferredWidth = w,
                PreferredHeight = h
            }).ConfigureAwait(true);
            return;
        }

        if (action.StartsWith("帧率", StringComparison.Ordinal))
        {
            var labels = ProjectionDisplayPresets.FrameRates
                .Select(f => ProjectionSmartMenuLabels.Mark(
                    ProjectionDisplayPresets.FpsLabel(f),
                    ProjectionSmartMenuLabels.IsCurrentFps(curFps, f)))
                .ToArray();
            var pick = await DisplayActionSheet(
                ProjectionSmartMenuLabels.FpsParent(curFps), "取消", null, labels);
            var idx = Array.FindIndex(labels, l => l == pick);
            if (idx < 0) return;
            await ApplySettingsAsync(new ScreenExtendSettingsUpdatePayload
            {
                Flags = (int)ScreenExtendSettingsFlags.Fps,
                Fps = ProjectionDisplayPresets.FrameRates[idx]
            }).ConfigureAwait(true);
            return;
        }

        if (action.StartsWith("画质", StringComparison.Ordinal))
        {
            var labels = ProjectionDisplayPresets.JpegQualities
                .Select(q => ProjectionSmartMenuLabels.Mark(
                    ProjectionDisplayPresets.JpegQualityLabel(q),
                    ProjectionSmartMenuLabels.IsCurrentQuality(curQ, q)))
                .ToArray();
            var pick = await DisplayActionSheet(
                ProjectionSmartMenuLabels.QualityParent(curQ), "取消", null, labels);
            var idx = Array.FindIndex(labels, l => l == pick);
            if (idx < 0) return;
            await ApplySettingsAsync(new ScreenExtendSettingsUpdatePayload
            {
                Flags = (int)ScreenExtendSettingsFlags.JpegQuality,
                JpegQuality = ProjectionDisplayPresets.JpegQualities[idx]
            }).ConfigureAwait(true);
            return;
        }

        if (action.StartsWith("同步声音", StringComparison.Ordinal))
        {
            await ToggleFeatureAsync(ScreenExtendFeatureKind.AudioSync, !state.AudioSync,
                state.AudioSyncAllowed || state.AudioSync).ConfigureAwait(true);
            return;
        }

        if (action.StartsWith("远程控制", StringComparison.Ordinal))
        {
            await ToggleFeatureAsync(ScreenExtendFeatureKind.RemoteControl, !state.RemoteControl,
                state.RemoteControlAllowed || state.RemoteControl).ConfigureAwait(true);
            return;
        }

        if (action.StartsWith("键盘", StringComparison.Ordinal))
        {
            await SetKeyboardOpenAsync(!_keyboardOpen).ConfigureAwait(true);
            return;
        }

        if (action.StartsWith("隐私屏保", StringComparison.Ordinal))
        {
            await ApplySettingsAsync(new ScreenExtendSettingsUpdatePayload
            {
                Flags = (int)ScreenExtendSettingsFlags.PrivacyHostShield,
                PrivacyHostShield = !state.PrivacyHostShield
            }).ConfigureAwait(true);
            return;
        }

        if (action.StartsWith("去除黑边", StringComparison.Ordinal))
        {
            await ApplySettingsAsync(new ScreenExtendSettingsUpdatePayload
            {
                Flags = (int)ScreenExtendSettingsFlags.CropBlackBars,
                CropBlackBars = !state.CropBlackBars
            }).ConfigureAwait(true);
        }
    }

    private async Task ApplySettingsAsync(ScreenExtendSettingsUpdatePayload update)
    {
        var (ok, err) = await _service.SendSettingsUpdateAsync(_peer, update).ConfigureAwait(true);
        if (!ok && !string.IsNullOrWhiteSpace(err))
            await DisplayAlert("投影设置", err, "确定");
    }

    private async Task ToggleFeatureAsync(int feature, bool enable, bool allowed)
    {
        if (!enable || allowed)
        {
            var flags = feature == ScreenExtendFeatureKind.AudioSync
                ? ScreenExtendSettingsFlags.AudioSync
                : ScreenExtendSettingsFlags.RemoteControl;
            await ApplySettingsAsync(new ScreenExtendSettingsUpdatePayload
            {
                Flags = (int)flags,
                AudioSync = feature == ScreenExtendFeatureKind.AudioSync && enable,
                RemoteControl = feature == ScreenExtendFeatureKind.RemoteControl && enable
            }).ConfigureAwait(true);
            return;
        }

        var name = feature == ScreenExtendFeatureKind.AudioSync ? "同步声音" : "远程控制";
        var go = await DisplayAlert("投影申请", $"对端尚未启用{name}，是否发送申请？", "申请", "取消");
        if (!go) return;
        var (ok, err) = await _service.RequestFeatureAsync(_peer, feature, $"申请开启{name}")
            .ConfigureAwait(true);
        if (!ok)
            await DisplayAlert("投影申请", string.IsNullOrWhiteSpace(err) ? "申请未获同意" : err, "确定");
    }

    public void PresentJpeg(byte[] jpeg, int width, int height)
    {
        if (_closing || jpeg.Length == 0) return;
        _ = (width, height);
        Volatile.Write(ref _pendingJpeg, jpeg);
        Volatile.Write(ref _pendingKind, 1);
        KickPresent();
    }

    public void PresentBgra(byte[] bgra, int width, int height, int stride)
        => _ = (bgra, width, height, stride);

    private void EnsureTouchBound()
    {
        if (_closing) return;
        BindNativeImage();
        var view = _touchPad.Handler?.PlatformView as AView;
        if (view == null) return;
        if (ReferenceEquals(view, _touchView) && _scaleDetector != null) return;

        if (_touchView != null)
            _touchView.Touch -= OnNativeTouch;

        _touchView = view;
        var ctx = view.Context ?? global::Android.App.Application.Context;
        _scaleDetector = new ScaleGestureDetector(ctx!, new ScaleListener(this));
        view.Clickable = true;
        view.Focusable = false;
        view.Touch += OnNativeTouch;
        AppLog.Info("投影 Sink：触摸层已绑定");
    }

    private void BindNativeImage()
    {
        if (_image.Handler?.PlatformView is ImageView iv)
        {
            _nativeImage = iv;
            try { iv.SetScaleType(ImageView.ScaleType.FitCenter); } catch { /* ignore */ }
        }
    }

    private void OnNativeTouch(object? sender, MotionEventArgs e)
    {
        if (_closing || e.Event == null)
        {
            e.Handled = true;
            return;
        }

        var ev = e.Event;
        if (ev == null)
        {
            e.Handled = true;
            return;
        }

        // 键盘态：不再把触点当鼠标，避免打字时把电脑光标拖走；仍保留长按出菜单
        if (_keyboardOpen)
        {
            TrackKeyboardModeLongPress(ev);
            e.Handled = true;
            return;
        }

        // 始终交给缩放检测器
        _scaleDetector?.OnTouchEvent(ev);

        var action = ev.ActionMasked;
        var count = ev.PointerCount;
        var dens = Density();

        switch (action)
        {
            case MotionEventActions.Down:
                _activePointerId = ev.GetPointerId(0);
                _twoFinger = false;
                _moved = false;
                _downX = ev.GetX(0);
                _downY = ev.GetY(0);
                _lastMidX = _downX / dens;
                _lastMidY = _downY / dens;
                // 长按画面出气泡菜单；移动/多指会取消
                _longPressFired = false;
                ArmLongPress(_downX, _downY);
                // 按下即移动远程指针到触点
                if (_service.CanSendReverseInput)
                    SendRemoteAtScreen(ev.GetX(0) / dens, ev.GetY(0) / dens);
                break;

            case MotionEventActions.PointerDown:
                CancelLongPress();
                if (count >= 2)
                {
                    _twoFinger = true;
                    var (mx, my) = MidpointDip(ev);
                    _lastMidX = mx;
                    _lastMidY = my;
                }
                break;

            case MotionEventActions.Move:
                if (count >= 2)
                {
                    _twoFinger = true;
                    var (mx, my) = MidpointDip(ev);
                    var dx = mx - _lastMidX;
                    var dy = my - _lastMidY;
                    _lastMidX = mx;
                    _lastMidY = my;
                    // 捏合进行中由 OnScale 按焦点锚点处理，避免与中点平移叠加导致锚点漂移
                    if (_scaleDetector?.IsInProgress == true)
                        break;
                    if (Math.Abs(dx) > 0.2f || Math.Abs(dy) > 0.2f)
                    {
                        _tx += dx;
                        _ty += dy;
                        ClampTranslation();
                        ApplyViewTransform();
                    }
                }
                else if (count == 1 && !_twoFinger)
                {
                    var x = ev.GetX(0);
                    var y = ev.GetY(0);
                    if (Math.Abs(x - _downX) > TapSlopPx || Math.Abs(y - _downY) > TapSlopPx)
                        _moved = true;
                    if (_moved) CancelLongPress();
                    if (_service.CanSendReverseInput)
                        SendRemoteAtScreen(x / dens, y / dens);
                    else if (_viewScale > MinScale + 0.02f)
                    {
                        var lx = x / dens;
                        var ly = y / dens;
                        var dx = lx - _lastMidX;
                        var dy = ly - _lastMidY;
                        _lastMidX = lx;
                        _lastMidY = ly;
                        _tx += dx;
                        _ty += dy;
                        ClampTranslation();
                        ApplyViewTransform();
                    }
                }
                break;

            case MotionEventActions.PointerUp:
                if (ev.PointerCount <= 2)
                {
                    _twoFinger = false;
                    // 剩余一指重新锚定，避免跳变
                    if (ev.PointerCount == 2)
                    {
                        var keep = ev.ActionIndex == 0 ? 1 : 0;
                        _activePointerId = ev.GetPointerId(keep);
                        _downX = ev.GetX(keep);
                        _downY = ev.GetY(keep);
                        _lastMidX = _downX / dens;
                        _lastMidY = _downY / dens;
                        _moved = true; // 双指结束后不触发单击
                    }
                }
                break;

            case MotionEventActions.Up:
                CancelLongPress();
                if (!_twoFinger && !_moved && !_longPressFired && _service.CanSendReverseInput)
                {
                    // 单击：按下已 Move，再补一次点击
                    SendRemoteClick(_lastNx, _lastNy);
                }
                _longPressFired = false;
                _twoFinger = false;
                _activePointerId = -1;
                break;

            case MotionEventActions.Cancel:
                CancelLongPress();
                _longPressFired = false;
                _twoFinger = false;
                _activePointerId = -1;
                break;
        }

        // 全部由我们处理，避免 MAUI 手势再抢
        e.Handled = true;
    }

    private void SendRemoteAtScreen(float lx, float ly)
    {
        if (!TryMapToContent(lx, ly, out var nx, out var ny)) return;
        _lastNx = (float)nx;
        _lastNy = (float)ny;
        if (!_gate.ShouldSendMove(_lastNx, _lastNy)) return;
        _ = _service.SendReverseMoveAsync(_lastNx, _lastNy);
    }

    private void SendRemoteClick(float nx, float ny)
    {
        _ = TapAsync(nx, ny);
    }

    private void OnScale(ScaleGestureDetector detector)
    {
        if (Content is not VisualElement ve || ve.Width < 2 || ve.Height < 2) return;
        var factor = detector.ScaleFactor;
        if (float.IsNaN(factor) || float.IsInfinity(factor) || factor <= 0) return;

        var dens = Density();
        var focusX = detector.FocusX / dens;
        var focusY = detector.FocusY / dens;

        var oldScale = _viewScale;
        var newScale = Math.Clamp(oldScale * factor, MinScale, MaxScale);
        if (Math.Abs(newScale - oldScale) < 0.0001f)
        {
            // 已到缩放极限：焦点位移转为平移，避免双指拖不动
            var dx = focusX - _lastMidX;
            var dy = focusY - _lastMidY;
            _lastMidX = focusX;
            _lastMidY = focusY;
            if (Math.Abs(dx) > 0.2f || Math.Abs(dy) > 0.2f)
            {
                _tx += dx;
                _ty += dy;
                ClampTranslation();
                ApplyViewTransform();
            }
            return;
        }

        // Image.AnchorX/Y=0.5：缩放绕视图中心；平移补偿使两指中点（Focus）下内容固定
        var cx = (float)(ve.Width * 0.5);
        var cy = (float)(ve.Height * 0.5);
        var ratio = newScale / Math.Max(0.01f, oldScale);
        _tx = focusX - cx - (focusX - cx - _tx) * ratio;
        _ty = focusY - cy - (focusY - cy - _ty) * ratio;
        _viewScale = newScale;
        _lastMidX = focusX;
        _lastMidY = focusY;
        _moved = true;
        ClampTranslation();
        ApplyViewTransform();
    }

    private static float Density()
    {
        var d = (float)DeviceDisplay.MainDisplayInfo.Density;
        return d > 0 ? d : 1f;
    }

    private static (float X, float Y) MidpointDip(MotionEvent ev)
    {
        var dens = Density();
        if (ev.PointerCount < 2)
            return (ev.GetX() / dens, ev.GetY() / dens);
        return (
            (ev.GetX(0) + ev.GetX(1)) * 0.5f / dens,
            (ev.GetY(0) + ev.GetY(1)) * 0.5f / dens);
    }

    private void KickPresent()
    {
        if (_closing) return;
        if (Interlocked.CompareExchange(ref _presentBusy, 1, 0) != 0) return;
        MainThread.BeginInvokeOnMainThread(PresentLoop);
    }

    private void PresentLoop()
    {
        try
        {
            EnsureTouchBound();
            while (!_closing)
            {
                var kind = Interlocked.Exchange(ref _pendingKind, 0);
                if (kind == 0) break;
                BindNativeImage();
                if (_nativeImage == null)
                {
                    Interlocked.CompareExchange(ref _pendingKind, kind, 0);
                    break;
                }

                if (kind != 1) continue;
                var jpeg = Interlocked.Exchange(ref _pendingJpeg, null);
                if (jpeg is { Length: > 0 })
                    PresentJpegNative(jpeg);
                ApplyViewTransform();
            }
        }
        finally
        {
            Interlocked.Exchange(ref _presentBusy, 0);
            if (!_closing && Volatile.Read(ref _pendingKind) != 0)
                KickPresent();
        }
    }

    private void PresentJpegNative(byte[] jpeg)
    {
        try
        {
            if (_frameBitmap is { IsRecycled: false } existing)
            {
                var opts = new BitmapFactory.Options
                {
                    InBitmap = existing,
                    InMutable = true,
                    InPreferredConfig = Bitmap.Config.Argb8888
                };
                try
                {
                    var reused = BitmapFactory.DecodeByteArray(jpeg, 0, jpeg.Length, opts);
                    if (reused != null)
                    {
                        if (!ReferenceEquals(reused, existing))
                            SwapDisplayed(reused);
                        else
                        {
                            _contentW = existing.Width;
                            _contentH = existing.Height;
                            existing.PrepareToDraw();
                            _nativeImage!.Invalidate();
                        }

                        _waiting.IsVisible = false;
                        return;
                    }
                }
                catch (Java.Lang.IllegalArgumentException)
                {
                    /* size changed */
                }
            }

            var decoded = BitmapFactory.DecodeByteArray(jpeg, 0, jpeg.Length,
                new BitmapFactory.Options { InMutable = true, InPreferredConfig = Bitmap.Config.Argb8888 });
            if (decoded == null) return;
            if (!decoded.IsMutable)
            {
                var copy = decoded.Copy(Bitmap.Config.Argb8888!, true);
                decoded.Recycle();
                if (copy == null) return;
                decoded = copy;
            }

            SwapDisplayed(decoded);
            _waiting.IsVisible = false;
        }
        catch
        {
            /* ignore */
        }
    }

    private void SwapDisplayed(Bitmap next)
    {
        var old = _frameBitmap;
        _frameBitmap = next;
        _contentW = next.Width;
        _contentH = next.Height;
        next.PrepareToDraw();
        _nativeImage!.SetImageBitmap(next);
        _nativeImage.Invalidate();
        if (old != null && !ReferenceEquals(old, next))
        {
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try
                {
                    await Task.Delay(32).ConfigureAwait(true);
                    if (!ReferenceEquals(_frameBitmap, old))
                        old.Recycle();
                }
                catch { /* ignore */ }
            });
        }
    }

    private void ApplyViewTransform()
    {
        _image.Scale = _viewScale;
        _image.TranslationX = _tx;
        _image.TranslationY = _ty;
    }

    private void ClampTranslation()
    {
        if (Content is not VisualElement ve || ve.Width < 2 || ve.Height < 2)
            return;
        if (_viewScale <= MinScale + 0.001f)
        {
            _viewScale = MinScale;
            _tx = 0;
            _ty = 0;
            return;
        }

        var maxX = (float)(ve.Width * (_viewScale - 1) * 0.5);
        var maxY = (float)(ve.Height * (_viewScale - 1) * 0.5);
        _tx = Math.Clamp(_tx, -maxX, maxX);
        _ty = Math.Clamp(_ty, -maxY, maxY);
    }

    private void ResetView()
    {
        _viewScale = 1f;
        _tx = 0;
        _ty = 0;
        ApplyViewTransform();
    }

    private bool TryMapToContent(double px, double py, out double nx, out double ny)
    {
        nx = ny = 0.5;
        if (Content is not VisualElement ve || ve.Width < 2 || ve.Height < 2)
            return false;

        var w = ve.Width;
        var h = ve.Height;
        var cx = w * 0.5;
        var cy = h * 0.5;
        var scale = Math.Max(0.01f, _viewScale);
        var lx = (px - _tx - cx) / scale + cx;
        var ly = (py - _ty - cy) / scale + cy;

        var bw = _contentW > 0 ? _contentW : w;
        var bh = _contentH > 0 ? _contentH : h;
        var fit = Math.Min(w / bw, h / bh);
        var dw = bw * fit;
        var dh = bh * fit;
        var ox = (w - dw) * 0.5;
        var oy = (h - dh) * 0.5;
        if (dw < 1 || dh < 1) return false;

        nx = (lx - ox) / dw;
        ny = (ly - oy) / dh;
        nx = Math.Clamp(nx, 0, 1);
        ny = Math.Clamp(ny, 0, 1);
        return true;
    }

    private async Task TapAsync(double nx, double ny)
    {
        try
        {
            await _service.SendReverseMoveAsync(nx, ny).ConfigureAwait(false);
            await _service.SendReverseButtonAsync(nx, ny, button: 0, down: true).ConfigureAwait(false);
            await _service.SendReverseButtonAsync(nx, ny, button: 0, down: false).ConfigureAwait(false);
        }
        catch { /* ignore */ }
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        // 收流期间禁止变暗/息屏
        try { DeviceDisplay.Current.KeepScreenOn = true; }
        catch { /* ignore */ }
    }

    protected override void OnDisappearing()
    {
        try { DeviceDisplay.Current.KeepScreenOn = false; }
        catch { /* ignore */ }
        base.OnDisappearing();
    }

    protected override bool OnBackButtonPressed()
    {
        if (_keyboardOpen)
        {
            _ = SetKeyboardOpenAsync(false);
            return true;
        }
        if (_trayBubble.IsOpen)
        {
            _trayBubble.Close();
            return true;
        }
        _ = CloseAsync();
        return true;
    }

    public async Task CloseAsync()
    {
        if (_closing) return;
        _closing = true;
        try { DeviceDisplay.Current.KeepScreenOn = false; } catch { /* ignore */ }
        try { _service.RemoteControlChanged -= OnRemoteControlChanged; } catch { /* ignore */ }

        // 键盘收起 + 松开锁存的修饰键，否则电脑端会一直认为 Shift/Ctrl 按着
        try
        {
            _keyboardOpen = false;
            _kbStrip.IsVisible = false;
            _kbEntry.Unfocus();
            HideSoftKeyboard();
            await ReleaseHeldModsAsync().ConfigureAwait(true);
        }
        catch { /* ignore */ }
        try
        {
            if (_touchView != null)
                _touchView.Touch -= OnNativeTouch;
            _touchView = null;
            _scaleDetector = null;
            CancelLongPress();
            _trayBubble.Close();
        }
        catch { /* ignore */ }

        try
        {
            await _service.StopSessionAsync(_peer, "sink-close").ConfigureAwait(true);
        }
        catch { /* ignore */ }

        try
        {
            _nativeImage?.SetImageBitmap(null);
            _frameBitmap?.Recycle();
            _frameBitmap = null;
        }
        catch { /* ignore */ }

        try
        {
            if (Navigation.ModalStack.Contains(this))
                await Navigation.PopModalAsync(animated: true).ConfigureAwait(true);
        }
        catch { /* ignore */ }
    }

    private enum KeyLatch
    {
        Ctrl,
        Shift,
        Alt
    }

    // ── 气泡托盘菜单（长按画面唤起） ──────────────────────────

    private const int LongPressMs = 480;

    private Java.Lang.Runnable? _longPressRunnable;
    private bool _longPressFired;

    /// <summary>长按投影画面：全局托盘项 + 投影窗体内的「键盘 / 还原 / 智能」。</summary>
    private void ShowBubbleMenu(double x, double y)
    {
        try
        {
            _trayBubble.Open(x, y, interactive: true);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"投影气泡菜单打开失败：{ex.Message}");
        }
    }

    private IReadOnlyList<UiBubbleMenuItem> BuildBubbleMenuItems()
    {
        var items = new List<UiBubbleMenuItem>
        {
            new()
            {
                Icon = Symbol.Keyboard,
                ToolTip = _keyboardOpen ? "键盘（收起）" : "键盘",
                Tag = new Action(() => _ = SetKeyboardOpenAsync(!_keyboardOpen))
            },
            new() { Icon = Symbol.WindowRestore, ToolTip = "还原 1:1", Tag = new Action(ResetView) },
            new() { Icon = Symbol.Settings, ToolTip = "智能", Tag = new Action(() => _ = ShowSmartMenuAsync()) }
        };

        items.AddRange(PhoneTrayMenu.Build(MauiAppHost.EnsureCreated(), this));
        return items;
    }

    /// <summary>按住不动 <see cref="LongPressMs"/> 弹菜单；移动/多指/抬手都取消。</summary>
    private void ArmLongPress(float xPx, float yPx)
    {
        CancelLongPress();

        var dens = Density();
        var x = xPx / dens;
        var y = yPx / dens;
        _longPressRunnable = new Java.Lang.Runnable(() =>
        {
            _longPressRunnable = null;
            if (_closing) return;
            _longPressFired = true;
            ShowBubbleMenu(x, y);
        });
        _touchView?.PostDelayed(_longPressRunnable, LongPressMs);
    }

    private void CancelLongPress()
    {
        var runnable = _longPressRunnable;
        _longPressRunnable = null;
        if (runnable == null) return;
        try { _touchView?.RemoveCallbacks(runnable); } catch { /* ignore */ }
    }

    /// <summary>键盘态下只识别长按（出气泡菜单），不发送任何远程输入。</summary>
    private void TrackKeyboardModeLongPress(MotionEvent ev)
    {
        switch (ev.ActionMasked)
        {
            case MotionEventActions.Down:
                _downX = ev.GetX(0);
                _downY = ev.GetY(0);
                _longPressFired = false;
                ArmLongPress(_downX, _downY);
                break;

            case MotionEventActions.Move:
                if (Math.Abs(ev.GetX(0) - _downX) > TapSlopPx || Math.Abs(ev.GetY(0) - _downY) > TapSlopPx)
                    CancelLongPress();
                break;

            default:
                CancelLongPress();
                break;
        }
    }

    // ── 键盘 ────────────────────────────────────────────────────

    private Microsoft.Maui.Controls.Button KbKey(string text, Func<Task> action)
    {
        var b = new Microsoft.Maui.Controls.Button
        {
            Text = text,
            FontSize = 13,
            HeightRequest = 36,
            MinimumWidthRequest = 42,
            Padding = new Thickness(0),
            TextColor = Colors.White,
            BackgroundColor = Microsoft.Maui.Graphics.Color.FromRgba(0, 0, 0, 0.5),
            CornerRadius = 8,
            ZIndex = 31
        };
        b.Clicked += async (_, _) =>
        {
            try { await action().ConfigureAwait(true); } catch { /* ignore */ }
        };
        return b;
    }

    private Microsoft.Maui.Controls.Button KbLatch(string text, KeyLatch latch)
    {
        var b = KbKey(text, () => Task.CompletedTask);
        b.Clicked += (_, _) =>
        {
            var on = latch switch
            {
                KeyLatch.Ctrl => _latchCtrl = !_latchCtrl,
                KeyLatch.Shift => _latchShift = !_latchShift,
                _ => _latchAlt = !_latchAlt
            };
            b.TextColor = on ? Microsoft.Maui.Graphics.Color.FromArgb("#2563EB") : Colors.White;
            b.BackgroundColor = on
                ? Microsoft.Maui.Graphics.Color.FromRgba(37, 99, 235, 0.4)
                : Microsoft.Maui.Graphics.Color.FromRgba(0, 0, 0, 0.5);
        };
        return b;
    }

    private async Task SetKeyboardOpenAsync(bool open)
    {
        if (open && !_service.CanSendReverseInput)
        {
            await DisplayAlert("投影键盘", "请先在「智能」里开启远程控制", "确定").ConfigureAwait(true);
            return;
        }

        _keyboardOpen = open;
        _kbStrip.IsVisible = open;

        if (open)
        {
            // 视图挂载并拿到焦点后 IME 才会真正弹出，否则 ShowSoftInput 静默失败
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(80), () =>
            {
                _kbEntry.Focus();
                ShowSoftKeyboard();
            });
        }
        else
        {
            _kbEntry.Unfocus();
            HideSoftKeyboard();
            await ReleaseHeldModsAsync().ConfigureAwait(true);
        }
    }

    private async Task SendTextChunkAsync(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        var sb = new System.Text.StringBuilder();
        foreach (var ch in text)
        {
            if (ch == '\r') continue;
            if (ch == '\n')
            {
                await FlushChunkAsync(sb).ConfigureAwait(true);
                await SendVkAsync(0x0D).ConfigureAwait(true);
                continue;
            }
            sb.Append(ch);
        }
        await FlushChunkAsync(sb).ConfigureAwait(true);
    }

    private async Task FlushChunkAsync(System.Text.StringBuilder sb)
    {
        if (sb.Length == 0) return;
        var chunk = sb.ToString();
        sb.Clear();
        if (!_service.CanSendReverseInput) return;

        await _keyLock.WaitAsync().ConfigureAwait(true);
        try { await _service.SendReverseKeyAsync(0, down: true, text: chunk).ConfigureAwait(true); }
        finally { _keyLock.Release(); }
    }

    private async Task SendVkAsync(ushort vk, bool extended = false, bool ctrl = false, bool shift = false)
    {
        if (!_service.CanSendReverseInput) return;
        ctrl |= _latchCtrl;
        shift |= _latchShift;
        var alt = _latchAlt;
        _latchCtrl = _latchShift = _latchAlt = false;

        await _keyLock.WaitAsync().ConfigureAwait(true);
        try
        {
            if (shift && _heldMods.Add(0x10))
                await _service.SendReverseKeyAsync(0x10, true).ConfigureAwait(true);
            if (ctrl && _heldMods.Add(0x11))
                await _service.SendReverseKeyAsync(0x11, true).ConfigureAwait(true);
            if (alt && _heldMods.Add(0x12))
                await _service.SendReverseKeyAsync(0x12, true).ConfigureAwait(true);

            await _service.SendReverseKeyAsync(vk, down: true, extended).ConfigureAwait(true);
            await _service.SendReverseKeyAsync(vk, down: false, extended).ConfigureAwait(true);
        }
        finally { _keyLock.Release(); }

        // 锁存键只对下一次按键有效，立刻松开，避免电脑端 Ctrl/Shift 卡住
        await ReleaseHeldModsAsync().ConfigureAwait(true);
    }

    private async Task ReleaseHeldModsAsync()
    {
        if (_heldMods.Count == 0) return;
        await _keyLock.WaitAsync().ConfigureAwait(true);
        try
        {
            foreach (var vk in _heldMods.ToArray())
            {
                await _service.SendReverseKeyReleaseAsync(vk).ConfigureAwait(true);
                _heldMods.Remove(vk);
            }
        }
        finally { _keyLock.Release(); }
    }

    private void ShowSoftKeyboard()
    {
        try
        {
            if (_kbEntry.Handler?.PlatformView is not global::Android.Widget.EditText edit) return;
            edit.ShowSoftInputOnFocus = true;
            var imm = global::Android.App.Application.Context
                .GetSystemService(global::Android.Content.Context.InputMethodService)
                as global::Android.Views.InputMethods.InputMethodManager;
            imm?.ShowSoftInput(edit, global::Android.Views.InputMethods.ShowFlags.Implicit);
        }
        catch { /* ignore */ }
    }

    private void HideSoftKeyboard()
    {
        try
        {
            if (_kbEntry.Handler?.PlatformView is not global::Android.Widget.EditText edit) return;
            var imm = global::Android.App.Application.Context
                .GetSystemService(global::Android.Content.Context.InputMethodService)
                as global::Android.Views.InputMethods.InputMethodManager;
            imm?.HideSoftInputFromWindow(edit.WindowToken, global::Android.Views.InputMethods.HideSoftInputFlags.None);
        }
        catch { /* ignore */ }
    }

    private sealed class ScaleListener(AndroidProjectionSinkPage page) : ScaleGestureDetector.SimpleOnScaleGestureListener
    {
        public override bool OnScale(ScaleGestureDetector? detector)
        {
            if (detector == null) return false;
            page.OnScale(detector);
            return true;
        }

        public override bool OnScaleBegin(ScaleGestureDetector? detector)
        {
            page._twoFinger = true;
            page._moved = true;
            if (detector != null)
            {
                var dens = Density();
                page._lastMidX = detector.FocusX / dens;
                page._lastMidY = detector.FocusY / dens;
            }

            return true;
        }

        public override void OnScaleEnd(ScaleGestureDetector? detector)
        {
            page.ClampTranslation();
            page.ApplyViewTransform();
        }
    }
}
#endif


