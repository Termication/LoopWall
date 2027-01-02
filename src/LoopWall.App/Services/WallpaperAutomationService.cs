using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using System.Windows.Threading;

namespace LoopWall.App.Services;

/// <summary>
/// Watches foreground-window and power state changes and asks the wallpaper
/// service to pause only while a configured power-saving condition is active.
/// </summary>
public sealed class WallpaperAutomationService : IDisposable
{
    private readonly DesktopWallpaperService _wallpaperService;
    private readonly DispatcherTimer _pollTimer;
    private readonly Dispatcher _dispatcher;
    private readonly int _ownProcessId = Environment.ProcessId;
    private bool _sessionLocked;
    private bool _pausedByAutomation;
    private string? _pauseReason;
    private bool _disposed;

    public WallpaperAutomationService(DesktopWallpaperService wallpaperService)
    {
        _wallpaperService = wallpaperService ?? throw new ArgumentNullException(nameof(wallpaperService));
        _dispatcher = Dispatcher.CurrentDispatcher;
        _pollTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _pollTimer.Tick += PollTimer_Tick;
        Microsoft.Win32.SystemEvents.PowerModeChanged += PowerModeChanged;
        Microsoft.Win32.SystemEvents.SessionSwitch += SessionSwitch;
    }

    public event EventHandler<WallpaperAutomationStateChangedEventArgs>? StateChanged;

    public bool PauseWhenFullscreen { get; set; } = true;

    public bool PauseOnBattery { get; set; }

    public bool IsPausedByAutomation => _pausedByAutomation;

    public string? PauseReason => _pauseReason;

    public void Start()
    {
        ThrowIfDisposed();
        Refresh();
        _pollTimer.Start();
    }

    public void Refresh()
    {
        if (_disposed)
            return;

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(Refresh, DispatcherPriority.Background);
            return;
        }

        var reason = GetPauseReason();
        var shouldPause = reason is not null;
        if (!_wallpaperService.IsRunning)
        {
            _pausedByAutomation = false;
            _pauseReason = reason;
            return;
        }

        if (string.Equals(reason, _pauseReason, StringComparison.Ordinal) && shouldPause == _pausedByAutomation)
            return;

        _pauseReason = reason;
        if (_wallpaperService.IsRunning && shouldPause != _pausedByAutomation)
        {
            try
            {
                _wallpaperService.SetAutomaticPause(shouldPause, reason);
                _pausedByAutomation = shouldPause;
            }
            catch (Exception ex)
            {
                StateChanged?.Invoke(this, new WallpaperAutomationStateChangedEventArgs(
                    false,
                    $"Automation could not change playback: {ex.Message}"));
                return;
            }
        }

        StateChanged?.Invoke(this, new WallpaperAutomationStateChangedEventArgs(shouldPause, reason));
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _pollTimer.Stop();
        _pollTimer.Tick -= PollTimer_Tick;
        Microsoft.Win32.SystemEvents.PowerModeChanged -= PowerModeChanged;
        Microsoft.Win32.SystemEvents.SessionSwitch -= SessionSwitch;
        GC.SuppressFinalize(this);
    }

    private void PollTimer_Tick(object? sender, EventArgs e) => Refresh();

    private void PowerModeChanged(object? sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (_disposed)
            return;

        switch (e.Mode)
        {
            case Microsoft.Win32.PowerModes.Suspend:
                // Stop feeding frames before Windows enters sleep. LoopWall does
                // not request an execution-state override, and this explicit
                // pause releases the decoder/render pipeline at the suspend
                // boundary so wallpaper playback never becomes a reason to
                // delay the user's configured sleep timer.
                PauseForSystemSuspend();
                break;

            case Microsoft.Win32.PowerModes.Resume:
                // Re-evaluate lock, battery and fullscreen policy after resume.
                // Refresh resumes only when none of those policies still asks
                // for a pause.
                Refresh();
                break;

            case Microsoft.Win32.PowerModes.StatusChange:
                Refresh();
                break;
        }
    }

    private void PauseForSystemSuspend()
    {
        if (_disposed)
            return;

        void PauseOnDispatcher()
        {
            if (_disposed || !_wallpaperService.IsRunning)
                return;

            try
            {
                _wallpaperService.SetAutomaticPause(true, "Paused while Windows is entering sleep");
                _pausedByAutomation = true;
                _pauseReason = "Paused while Windows is entering sleep";
                StateChanged?.Invoke(this, new WallpaperAutomationStateChangedEventArgs(true, _pauseReason));
            }
            catch (Exception ex)
            {
                StateChanged?.Invoke(this, new WallpaperAutomationStateChangedEventArgs(
                    false,
                    $"Could not pause wallpaper before sleep: {ex.Message}"));
            }
        }

        if (_dispatcher.CheckAccess())
            PauseOnDispatcher();
        else
            _dispatcher.Invoke(PauseOnDispatcher);
    }

    private void SessionSwitch(object? sender, Microsoft.Win32.SessionSwitchEventArgs e)
    {
        if (_disposed)
            return;

        _sessionLocked = e.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock ||
                         (e.Reason != Microsoft.Win32.SessionSwitchReason.SessionUnlock && _sessionLocked);
        if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionUnlock)
            _sessionLocked = false;
        Refresh();
    }

    private string? GetPauseReason()
    {
        if (_sessionLocked)
            return "Paused while Windows is locked";

        if (PauseOnBattery && IsOnBattery())
            return "Paused on battery power";

        if (PauseWhenFullscreen && IsFullscreenApplicationActive())
            return "Paused for a fullscreen application";

        return null;
    }

    private static bool IsOnBattery()
    {
        var status = SystemInformation.PowerStatus;
        return status.PowerLineStatus == PowerLineStatus.Offline;
    }

    private bool IsFullscreenApplicationActive()
    {
        var foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero || !IsWindowVisible(foreground))
            return false;

        GetWindowThreadProcessId(foreground, out var processId);
        if (processId == 0 || processId == _ownProcessId)
            return false;

        var className = GetWindowClassName(foreground);
        if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
            return false;

        if (!GetWindowRect(foreground, out var windowRect))
            return false;

        var monitor = MonitorFromWindow(foreground, MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero)
            return false;

        var monitorInfo = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref monitorInfo))
            return false;

        const int tolerance = 2;
        return Math.Abs(windowRect.Left - monitorInfo.Monitor.Left) <= tolerance &&
               Math.Abs(windowRect.Top - monitorInfo.Monitor.Top) <= tolerance &&
               Math.Abs(windowRect.Right - monitorInfo.Monitor.Right) <= tolerance &&
               Math.Abs(windowRect.Bottom - monitorInfo.Monitor.Bottom) <= tolerance;
    }

    private static string GetWindowClassName(IntPtr window)
    {
        var buffer = new StringBuilder(256);
        var length = GetClassName(window, buffer, buffer.Length);
        return length <= 0 ? string.Empty : buffer.ToString();
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private const uint MonitorDefaultToNearest = 2;

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder className, int maxCount);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out WindowRect rectangle);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo monitorInfo);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public uint Size;
        public WindowRect Monitor;
        public WindowRect Work;
        public uint Flags;
    }
}

public sealed class WallpaperAutomationStateChangedEventArgs(bool isPaused, string? reason) : EventArgs
{
    public bool IsPaused { get; } = isPaused;
    public string? Reason { get; } = reason;
}
