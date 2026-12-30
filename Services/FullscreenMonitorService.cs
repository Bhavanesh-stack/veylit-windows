using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using Veylit.Interop;

namespace Veylit.Services;

/// <summary>
/// Event-driven fullscreen detector using Win32 SetWinEventHook (EVENT_SYSTEM_FOREGROUND
/// and foreground window EVENT_OBJECT_LOCATIONCHANGE for in-place F11 / YouTube fullscreen).
/// Runs zero polling loops and excludes Desktop/Shell windows.
/// </summary>
public sealed class FullscreenMonitorService : IDisposable
{
    private const int OBJID_WINDOW = 0;

    private static readonly HashSet<string> ShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd"
    };

    private readonly IntPtr _ownHwnd;
    private readonly Dispatcher _dispatcher;
    private readonly NativeMethods.WinEventDelegate _winEventDelegate;
    private IntPtr _fgHookHandle;
    private IntPtr _locHookHandle;
    private bool _lastFullscreen;
    private bool _pendingCheck;
    private bool _disposed;

    public event Action<bool>? FullscreenChanged;

    public FullscreenMonitorService(IntPtr ownHwnd, Dispatcher dispatcher)
    {
        _ownHwnd = ownHwnd;
        _dispatcher = dispatcher;
        _winEventDelegate = OnWinEvent;

        _fgHookHandle = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero,
            _winEventDelegate,
            0,
            0,
            NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);

        _locHookHandle = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_OBJECT_LOCATIONCHANGE,
            NativeMethods.EVENT_OBJECT_LOCATIONCHANGE,
            IntPtr.Zero,
            _winEventDelegate,
            0,
            0,
            NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_disposed) return;

        if (eventType == NativeMethods.EVENT_OBJECT_LOCATIONCHANGE)
        {
            if (idObject != OBJID_WINDOW || idChild != 0 || hwnd == IntPtr.Zero || hwnd != NativeMethods.GetForegroundWindow())
            {
                return;
            }
        }

        if (_pendingCheck) return;
        _pendingCheck = true;
        _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _pendingCheck = false;
            EvaluateForegroundWindow();
        });
    }

    /// <summary>Re-raises the state after the island was force-shown over a fullscreen window.</summary>
    public void Reevaluate()
    {
        _lastFullscreen = false;
        EvaluateForegroundWindow();
    }

    public void EvaluateForegroundWindow()
    {
        if (_disposed) return;

        bool isFs = IsForegroundWindowFullscreen();
        if (isFs != _lastFullscreen)
        {
            _lastFullscreen = isFs;
            FullscreenChanged?.Invoke(isFs);
        }
    }

    private bool IsForegroundWindowFullscreen()
    {
        IntPtr fg = NativeMethods.GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == _ownHwnd)
        {
            return false;
        }

        if (fg == NativeMethods.GetShellWindow() || fg == NativeMethods.GetDesktopWindow())
        {
            return false;
        }

        if (!NativeMethods.IsWindowVisible(fg) || NativeMethods.IsIconic(fg))
        {
            return false;
        }

        var className = new StringBuilder(64);
        if (NativeMethods.GetClassNameW(fg, className, className.Capacity) > 0 &&
            ShellClasses.Contains(className.ToString()))
        {
            return false;
        }

        if (!NativeMethods.GetWindowRect(fg, out var rect))
        {
            return false;
        }

        IntPtr hMon = NativeMethods.MonitorFromPoint(new NativeMethods.POINT { X = 0, Y = 0 }, NativeMethods.MONITOR_DEFAULTTOPRIMARY);
        var mi = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(hMon, ref mi))
        {
            return false;
        }

        var mon = mi.rcMonitor;
        bool coversMonitor = rect.Left <= mon.Left &&
                             rect.Top <= mon.Top &&
                             rect.Right >= mon.Right &&
                             rect.Bottom >= mon.Bottom;
        if (!coversMonitor)
        {
            return false;
        }

        // Distinguish true fullscreen (games, YouTube fullscreen, F11 browser) from normal maximized
        // windows when the Windows taskbar is set to auto-hide (where rcWork == rcMonitor).
        if (NativeMethods.SHQueryUserNotificationState(out int quns) == 0 && (quns == 2 || quns == 3))
        {
            return true;
        }

        long style = NativeMethods.GetWindowLongPtr(fg, NativeMethods.GWL_STYLE).ToInt64();
        bool hasCaption = (style & NativeMethods.WS_CAPTION) == NativeMethods.WS_CAPTION;
        bool hasMaximizedOverhang = rect.Left < mon.Left && rect.Right > mon.Right;

        if (NativeMethods.IsZoomed(fg) && hasCaption && hasMaximizedOverhang)
        {
            return false;
        }

        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_fgHookHandle != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_fgHookHandle);
            _fgHookHandle = IntPtr.Zero;
        }

        if (_locHookHandle != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_locHookHandle);
            _locHookHandle = IntPtr.Zero;
        }
    }
}
