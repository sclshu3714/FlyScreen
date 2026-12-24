using Android.OS;
using Android.Views;
using Android.Widget;
using AView = Android.Views.View;

namespace FlyScreen.AppMaui.Platforms.Android;

/// <summary>
/// 手机端「空白处长按」全局识别（气泡托盘入口）。
/// 在 Activity 触摸分发层窥探：落点不在任何可交互控件上、且按住超过 <see cref="LongPressMs"/> 才回调，
/// 因此不抢按钮/输入框/列表/手势区域的事件，也不需要覆盖一层透明遮罩。
/// <para>仅 <see cref="Arm(AView?, Action{double, double}?)"/> 期间生效；坐标按传入的空间视图换算成 dip。</para>
/// </summary>
internal static class AndroidBubbleLongPressHub
{
    private const int LongPressMs = 480;
    private const float SlopPx = 18f;

    private static readonly Handler MainHandler = new(Looper.MainLooper!);
    private static Action<double, double>? _callback;
    private static Action? _gestureEnd;
    private static AView? _spaceView;
    private static Java.Lang.Runnable? _runnable;
    private static float _downRawX;
    private static float _downRawY;
    private static bool _armed;
    private static bool _swallow;

    /// <summary>绑定/解绑。<paramref name="callback"/> 为 null 表示停用。</summary>
    /// <param name="spaceView">气泡菜单所在视图，回调坐标按它换算成 dip。</param>
    /// <param name="onLongPress">长按成立（此时手指仍按着）。</param>
    /// <param name="onGestureEnd">该次长按手势抬手/取消（菜单可以开始接管触摸）。</param>
    public static void Arm(AView? spaceView, Action<double, double>? callback, Action? onGestureEnd = null)
    {
        Cancel();
        _swallow = false;
        _spaceView = spaceView;
        _callback = callback;
        _gestureEnd = onGestureEnd;
    }

    /// <summary>
    /// 由 MainActivity.DispatchTouchEvent 调用。返回 true 表示本次事件应被吞掉
    /// （菜单是长按中途才出现的，不能让后续 MOVE/UP 漏到页面/菜单上）。
    /// </summary>
    public static bool OnDispatch(MotionEvent? ev)
    {
        if (ev == null) return false;

        var action = ev.ActionMasked;

        if (_swallow)
        {
            if (action is MotionEventActions.Up or MotionEventActions.Cancel)
            {
                _swallow = false;
                InvokeGestureEnd();
            }

            return true;
        }

        if (_callback == null) return false;

        switch (action)
        {
            case MotionEventActions.Down:
                Cancel();
                if (ev.PointerCount > 1) return false;
                _downRawX = ev.RawX;
                _downRawY = ev.RawY;
                if (!IsBlankAt(ev.RawX, ev.RawY)) return false;
                StartTimer();
                return false;

            case MotionEventActions.Move:
                if (!_armed) return false;
                if (Math.Abs(ev.RawX - _downRawX) > SlopPx || Math.Abs(ev.RawY - _downRawY) > SlopPx)
                    Cancel();
                return false;

            case MotionEventActions.PointerDown:
            case MotionEventActions.PointerUp:
            case MotionEventActions.Up:
            case MotionEventActions.Cancel:
                Cancel();
                return false;

            default:
                return false;
        }
    }

    private static void InvokeGestureEnd()
    {
        var end = _gestureEnd;
        if (end == null) return;
        try { end(); }
        catch (Exception ex) { FlyScreen.Services.AppLog.Warn($"长按手势结束回调失败：{ex.Message}"); }
    }

    private static void StartTimer()
    {
        var view = _spaceView;
        var callback = _callback;
        if (view == null || callback == null) return;

        // 捕获坐标值：MotionEvent 会被系统复用，不能跨帧持有
        var rawX = _downRawX;
        var rawY = _downRawY;
        _armed = true;
        _runnable = new Java.Lang.Runnable(() =>
        {
            if (!_armed) return;
            _armed = false;
            _swallow = true;
            try
            {
                var loc = new int[2];
                view.GetLocationOnScreen(loc);
                var density = Density(view);
                callback((rawX - loc[0]) / density, (rawY - loc[1]) / density);
            }
            catch (Exception ex)
            {
                FlyScreen.Services.AppLog.Warn($"长按气泡菜单回调失败：{ex.Message}");
            }
        });
        MainHandler.PostDelayed(_runnable, LongPressMs);
    }

    private static void Cancel()
    {
        _armed = false;
        if (_runnable == null) return;
        try { MainHandler.RemoveCallbacks(_runnable); } catch { /* ignore */ }
        _runnable = null;
    }

    private static float Density(AView view)
    {
        var d = view.Resources?.DisplayMetrics?.Density ?? 0f;
        return d > 0 ? d : 1f;
    }

    /// <summary>
    /// 落点是否属于「空白处」：命中链上没有具体的可交互控件
    /// （按钮 / 输入框 / 列表 / 滚动容器 / 带点击监听的元素）。
    /// 只看具体控件类型与点击监听，不看容器自身的 Clickable——
    /// MAUI 的布局容器常被标成可点击，若据此判定会导致整页都弹不出菜单。
    /// </summary>
    private static bool IsBlankAt(float rawX, float rawY)
    {
        try
        {
            if (_spaceView?.RootView is not AView root) return false;
            var hit = Hit(root, rawX, rawY);
            if (hit == null) return true;

            for (var v = hit; v != null; v = v.Parent as AView)
            {
                if (v is EditText) return false;
                if (v is AbsListView
                    or global::Android.Widget.ScrollView
                    or global::Android.Widget.HorizontalScrollView
                    or AndroidX.RecyclerView.Widget.RecyclerView) return false;
                if (v is global::Android.Widget.Button
                    or global::Android.Widget.ImageButton
                    or CompoundButton
                    or global::Android.Widget.SeekBar
                    or global::Android.Widget.Spinner) return false;
                if (v.HasOnClickListeners) return false;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static AView? Hit(AView view, float rawX, float rawY)
    {
        if (view.Visibility != ViewStates.Visible) return null;

        if (view is ViewGroup group)
        {
            for (var i = group.ChildCount - 1; i >= 0; i--)
            {
                var child = group.GetChildAt(i);
                if (child == null || !Contains(child, rawX, rawY)) continue;
                var found = Hit(child, rawX, rawY);
                if (found != null) return found;
            }

            return view;
        }

        return Contains(view, rawX, rawY) ? view : null;
    }

    private static bool Contains(AView view, float rawX, float rawY)
    {
        var rect = new global::Android.Graphics.Rect();
        if (!view.GetGlobalVisibleRect(rect)) return false;
        return rect.Contains((int)rawX, (int)rawY);
    }
}
