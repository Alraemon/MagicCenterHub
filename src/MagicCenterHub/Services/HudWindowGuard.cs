using Microsoft.Win32;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;

namespace MagicCenterHub.Services;

/// <summary>
/// 守护 HUD 副屏：将误入小屏的其他顶级窗口（含本程序设置界面）自动移回主屏幕工作区。
/// 仅放行显式传入的 HUD 主窗口句柄。
/// </summary>
internal sealed class HudWindowGuard : IDisposable
{
    private const int PerMonitorAwareV2 = -4;
    private const int ObjidWindow = 0;
    private const int ChildidSelf = 0;

    private const uint EventSystemForeground = 0x0003;
    private const uint EventSystemMoveSizeEnd = 0x000B;
    private const uint EventObjectShow = 0x8002;
    private const uint EventObjectLocationChange = 0x800B;
    private const uint WineventOutOfContext = 0x0000;

    private const uint GaRoot = 2;
    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x00000080;
    private const long WsExNoActivate = 0x08000000;
    private const long WsExTransparent = 0x00000020;

    private const int DwmwaCloaked = 14;
    private const uint MonitorDefaultToNull = 0;
    private const uint MonitorDefaultToNearest = 2;

    private const int SwRestore = 9;
    private const int SwMaximize = 3;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpAsyncWindowPos = 0x4000;

    private static readonly HashSet<string> IgnoredClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "NotifyIconOverflowWindow",
        "TopLevelWindowForOverflowXamlIsland",
        "DV2ControlHost",
        "Windows.UI.Core.CoreWindow",
        "MultitaskingViewFrame",
        "TaskListThumbnailWnd",
        "ForegroundStaging",
        "tooltips_class32",
        "MSCTFIME UI",
        "IME",
        "#32768",
        "SysShadow",
        "EdgeUiInputTopWndClass",
        "NativeHWNDHost"
    };

    private static readonly TimeSpan[] BurstDelays =
    [
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(3),
        TimeSpan.FromSeconds(6)
    ];

    private readonly WinEventDelegate _winEventProc;
    private readonly uint _currentPid = (uint)Environment.ProcessId;
    private readonly List<nint> _hooks = [];
    private Dispatcher? _dispatcher;
    private DispatcherTimer? _safetyTimer;
    private readonly List<DispatcherTimer> _burstTimers = [];
    private bool _eventsSubscribed;

    private string? _hudDeviceName;
    private nint _allowedWindow;
    private nint _hudMonitor;
    private Rectangle _hudBounds;
    private Rectangle _primaryWorkArea;

    public HudWindowGuard()
    {
        _winEventProc = OnWinEvent;
    }

    public void Refresh(WinForms.Screen? hudScreen, nint allowedWindow)
    {
        if (hudScreen is not { Primary: false })
        {
            Stop();
            return;
        }

        _dispatcher ??= StartDispatcher();
        _dispatcher.Invoke(() => ApplyLayout(hudScreen.DeviceName, allowedWindow));
    }

    private static Dispatcher StartDispatcher()
    {
        TaskCompletionSource<Dispatcher> ready = new();
        Thread thread = new(() =>
        {
            SetThreadDpiAwarenessContext(PerMonitorAwareV2);
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        })
        { IsBackground = true, Name = "HUD window guard" };
        thread.Start();

        return ready.Task.GetAwaiter().GetResult();
    }

    private void ApplyLayout(string deviceName, nint allowedWindow)
    {
        List<WinForms.Screen> screens = DisplayLocator.GetScreens();
        WinForms.Screen? hud = screens.FirstOrDefault(screen => !screen.Primary &&
            string.Equals(screen.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase));
        WinForms.Screen? primary = screens.FirstOrDefault(screen => screen.Primary);
        if (hud == null || primary == null || hud.Bounds == primary.Bounds)
        {
            UnhookAndStopTimers();
            return;
        }

        _hudDeviceName = hud.DeviceName;
        _allowedWindow = allowedWindow;
        _hudBounds = hud.Bounds;
        _primaryWorkArea = primary.WorkingArea;
        _hudMonitor = MonitorFromPoint(
            new Point(_hudBounds.Left + _hudBounds.Width / 2, _hudBounds.Top + _hudBounds.Height / 2),
            MonitorDefaultToNull);

        InstallHooks();
        SubscribeSystemEvents();
        EnsureSafetyTimer();
        SweepAllWindows();
    }

    private void InstallHooks()
    {
        if (_hooks.Count > 0)
            return;

        // 不设置 WINEVENT_SKIPOWNPROCESS，确保本程序自己的设置界面等非 HUD 窗口同样受保护。
        TryAddHook(EventSystemForeground, EventSystemForeground);
        TryAddHook(EventSystemMoveSizeEnd, EventSystemMoveSizeEnd);
        TryAddHook(EventObjectShow, EventObjectShow);
        TryAddHook(EventObjectLocationChange, EventObjectLocationChange);
    }

    private void TryAddHook(uint eventMin, uint eventMax)
    {
        nint hook = SetWinEventHook(eventMin, eventMax, 0, _winEventProc, 0, 0, WineventOutOfContext);
        if (hook != 0)
            _hooks.Add(hook);
    }

    private void SubscribeSystemEvents()
    {
        if (_eventsSubscribed)
            return;

        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        _eventsSubscribed = true;
    }

    private void UnsubscribeSystemEvents()
    {
        if (!_eventsSubscribed)
            return;

        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _eventsSubscribed = false;
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume || _dispatcher == null)
            return;

        _ = _dispatcher.InvokeAsync(ScheduleBurstSweep);
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (_dispatcher == null)
            return;

        _ = _dispatcher.InvokeAsync(ScheduleBurstSweep);
    }

    private void ScheduleBurstSweep()
    {
        if (_hudDeviceName == null)
            return;

        RefreshBoundsFromCurrentLayout();
        SweepAllWindows();

        StopBurstTimers();
        foreach (TimeSpan delay in BurstDelays)
        {
            DispatcherTimer timer = new() { Interval = delay };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                _burstTimers.Remove(timer);
                if (_hudDeviceName != null)
                {
                    RefreshBoundsFromCurrentLayout();
                    SweepAllWindows();
                }
            };
            _burstTimers.Add(timer);
            timer.Start();
        }
    }

    private void RefreshBoundsFromCurrentLayout()
    {
        if (_hudDeviceName == null)
            return;

        List<WinForms.Screen> screens = DisplayLocator.GetScreens();
        WinForms.Screen? hud = screens.FirstOrDefault(screen => !screen.Primary &&
            string.Equals(screen.DeviceName, _hudDeviceName, StringComparison.OrdinalIgnoreCase));
        WinForms.Screen? primary = screens.FirstOrDefault(screen => screen.Primary);
        if (hud == null || primary == null || hud.Bounds == primary.Bounds)
        {
            _hudMonitor = 0;
            _hudBounds = Rectangle.Empty;
            return;
        }

        _hudBounds = hud.Bounds;
        _primaryWorkArea = primary.WorkingArea;
        _hudMonitor = MonitorFromPoint(
            new Point(_hudBounds.Left + _hudBounds.Width / 2, _hudBounds.Top + _hudBounds.Height / 2),
            MonitorDefaultToNull);
    }

    private void EnsureSafetyTimer()
    {
        if (_safetyTimer != null)
            return;

        _safetyTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _safetyTimer.Tick += (_, _) =>
        {
            if (_hudDeviceName != null && !_hudBounds.IsEmpty)
                SweepAllWindows();
        };
        _safetyTimer.Start();
    }

    private void OnWinEvent(nint hook, uint eventType, nint hwnd, int idObject, int idChild, uint eventThread, uint eventTime)
    {
        if (idObject != ObjidWindow || idChild != ChildidSelf || _hudBounds.IsEmpty)
            return;

        CheckAndRelocate(hwnd);
    }

    private void SweepAllWindows()
    {
        if (_hudBounds.IsEmpty || _primaryWorkArea.IsEmpty)
            return;

        EnumWindows((hwnd, _) =>
        {
            CheckAndRelocate(hwnd);
            return true;
        }, 0);
    }

    private void CheckAndRelocate(nint hwnd)
    {
        if (hwnd == 0 || hwnd == _allowedWindow || !IsWindow(hwnd) || !IsWindowVisible(hwnd) || IsIconic(hwnd))
            return;

        if (GetAncestor(hwnd, GaRoot) != hwnd)
            return;

        if (!GetWindowRect(hwnd, out NativeRect rawRect))
            return;

        int width = rawRect.Right - rawRect.Left;
        int height = rawRect.Bottom - rawRect.Top;
        if (width <= 0 || height <= 0)
            return;

        Rectangle rect = new(rawRect.Left, rawRect.Top, width, height);
        Rectangle overlap = Rectangle.Intersect(rect, _hudBounds);
        if (overlap.IsEmpty)
            return;

        if (DwmGetWindowAttribute(hwnd, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
            return;

        long exStyle = GetWindowLongPtr(hwnd, GwlExStyle);
        if ((exStyle & WsExToolWindow) != 0)
            return;
        if ((exStyle & WsExNoActivate) != 0 && (exStyle & WsExTransparent) != 0)
            return;

        string className = GetWindowClassName(hwnd);
        if (IgnoredClasses.Contains(className))
            return;

        // 放行本进程的 WinForms 托盘右键菜单，但拦截本进程的设置界面等普通窗口。
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == _currentPid && className.StartsWith("WindowsForms10.", StringComparison.OrdinalIgnoreCase))
            return;

        bool onHudMonitor = _hudMonitor != 0 &&
            MonitorFromWindow(hwnd, MonitorDefaultToNearest) == _hudMonitor;
        Point titleCenter = new(rect.Left + rect.Width / 2, rect.Top + Math.Min(16, rect.Height / 2));
        bool titleOnHud = _hudBounds.Contains(titleCenter);
        bool mostlyOnHud = (long)overlap.Width * overlap.Height * 2 >= (long)rect.Width * rect.Height;

        if (!onHudMonitor && !titleOnHud && !mostlyOnHud)
            return;

        RelocateToPrimary(hwnd, rect);
    }

    private void RelocateToPrimary(nint hwnd, Rectangle rect)
    {
        Rectangle targetArea = _primaryWorkArea;
        if (targetArea.IsEmpty)
            return;

        bool wasMaximized = IsZoomed(hwnd);
        int targetWidth = Math.Min(rect.Width, targetArea.Width);
        int targetHeight = Math.Min(rect.Height, targetArea.Height);
        int targetX = targetArea.Left + Math.Max(0, (targetArea.Width - targetWidth) / 2);
        int targetY = targetArea.Top + Math.Max(0, (targetArea.Height - targetHeight) / 2);

        uint flags = SwpNoZOrder | SwpNoActivate | SwpAsyncWindowPos;
        if (!wasMaximized && targetWidth == rect.Width && targetHeight == rect.Height)
            flags |= SwpNoSize;

        if (wasMaximized)
        {
            ShowWindowAsync(hwnd, SwRestore);
            SetWindowPos(hwnd, 0, targetX, targetY, targetWidth, targetHeight, flags);
            ShowWindowAsync(hwnd, SwMaximize);
            return;
        }

        SetWindowPos(hwnd, 0, targetX, targetY, targetWidth, targetHeight, flags);
    }

    private static string GetWindowClassName(nint hwnd)
    {
        StringBuilder buffer = new(128);
        return GetClassNameW(hwnd, buffer, buffer.Capacity) > 0 ? buffer.ToString() : string.Empty;
    }

    private void StopBurstTimers()
    {
        foreach (DispatcherTimer timer in _burstTimers)
            timer.Stop();
        _burstTimers.Clear();
    }

    private void UnhookAndStopTimers()
    {
        _hudDeviceName = null;
        _hudMonitor = 0;
        _hudBounds = Rectangle.Empty;

        UnsubscribeSystemEvents();
        StopBurstTimers();
        _safetyTimer?.Stop();
        _safetyTimer = null;

        foreach (nint hook in _hooks)
            UnhookWinEvent(hook);
        _hooks.Clear();
    }

    private void Stop()
    {
        if (_dispatcher == null)
            return;

        if (_dispatcher.CheckAccess())
            UnhookAndStopTimers();
        else
            _dispatcher.Invoke(UnhookAndStopTimers);
    }

    public void Dispose()
    {
        if (_dispatcher == null)
            return;

        Stop();
        _dispatcher.InvokeShutdown();
        _dispatcher = null;
    }

    private delegate void WinEventDelegate(
        nint hook, uint eventType, nint hwnd, int idObject, int idChild, uint eventThread, uint eventTime);

    private delegate bool EnumWindowsProc(nint hwnd, nint lParam);

    [DllImport("user32.dll")]
    private static extern nint SetThreadDpiAwarenessContext(nint context);

    [DllImport("user32.dll")]
    private static extern nint SetWinEventHook(
        uint eventMin, uint eventMax, nint moduleHandle, WinEventDelegate callback,
        uint processId, uint threadId, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(nint hook);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, nint lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(nint hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(nint hwnd);

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint hwnd, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hwnd, out NativeRect rect);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint hwnd, int index);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint hwnd, StringBuilder className, int maxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromPoint(Point point, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindowAsync(nint hwnd, int command);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);
}
