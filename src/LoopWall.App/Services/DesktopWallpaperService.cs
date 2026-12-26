using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LoopWall.App.Interop;
using LoopWall.App.Views;
using Microsoft.Win32;

namespace LoopWall.App.Services;

/// <summary>
/// Owns one native decoder and one desktop-attached rendering window per monitor.
/// This is the Phase 3 bridge; it intentionally keeps the existing diagnostic
/// preview and native decoder APIs separate.
/// </summary>
public sealed class DesktopWallpaperService : IDisposable
{
    private static readonly object TraceLock = new();
    private readonly Dispatcher _dispatcher;
    private readonly object _frameLock = new();
    private readonly List<WallpaperWindow> _windows = [];
    private NativePlaybackEngine? _engine;
    private NativeD3DRenderer? _d3dRenderer;
    private FrameBufferScaler.ScaledFrame? _pendingFrame;
    private WriteableBitmap? _sharedBitmap;
    private bool _renderScheduled;
    private bool _disposed;
    private bool _rebuilding;
    private int _displayChangeScheduled;
    private string _displayLayoutSignature = string.Empty;
    private int _maxRenderWidth = 3840;
    private int _maxRenderHeight = 2160;

    public DesktopWallpaperService()
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        SystemEvents.DisplaySettingsChanged += DisplaySettingsChanged;
    }

    public event EventHandler<DesktopWallpaperErrorEventArgs>? Error;

    public bool IsRunning => _engine is not null;

    public int MonitorCount => _windows.Count;

    public string RenderingMode => _d3dRenderer is null ? "WPF fallback" : "Direct3D 11";

    public string? RendererWarning { get; private set; }

    public void Apply(string filePath)
    {
        Trace($"Apply begin: {filePath}");
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        if (!_dispatcher.CheckAccess())
            throw new InvalidOperationException("Wallpaper changes must be made from the WPF UI thread.");

        if (!File.Exists(filePath))
            throw new FileNotFoundException("The selected wallpaper video no longer exists.", filePath);

        Stop();
        Trace("Apply stopped any previous wallpaper");

        try
        {
            CreateWallpaperWindows();
            Trace($"Created {_windows.Count} wallpaper window(s)");
            TryCreateD3DRenderer();
            Trace($"Renderer selected: {RenderingMode}; warning: {RendererWarning ?? "none"}");

            var engine = new NativePlaybackEngine();
            Trace("Native playback engine created");
            engine.FrameReady += Engine_FrameReady;
            engine.Error += Engine_Error;
            engine.SetLooping(true);
            engine.Open(filePath);
            Trace("Native playback engine opened video");
            engine.Play();
            Trace("Native playback engine started");
            _engine = engine;
            Trace("Apply complete");
        }
        catch (Exception ex)
        {
            Trace($"Apply failed: {ex}");
            Stop();
            throw;
        }
    }

    public void Stop()
    {
        if (_disposed)
            return;

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.Invoke(Stop);
            return;
        }

        var engine = _engine;
        _engine = null;
        if (engine is not null)
        {
            engine.FrameReady -= Engine_FrameReady;
            engine.Error -= Engine_Error;
            engine.Dispose();
        }

        CloseWallpaperWindows();
        RendererWarning = null;
        _displayLayoutSignature = string.Empty;
        ReleasePendingFrame();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        SystemEvents.DisplaySettingsChanged -= DisplaySettingsChanged;
        Stop();
        _disposed = true;
        GC.SuppressFinalize(this);
    }

    private void CreateWallpaperWindows()
    {
        var host = DesktopWindowHost.FindOrCreateWallpaperHost();
        Trace($"Desktop host: 0x{host.ToInt64():X}");
        var screens = System.Windows.Forms.Screen.AllScreens;
        Trace($"Screens reported: {screens.Length}");
        if (screens.Length == 0)
            throw new InvalidOperationException("Windows reported no display monitors.");

        _displayLayoutSignature = GetDisplayLayoutSignature(screens);

        _maxRenderWidth = screens.Max(static screen => screen.Bounds.Width);
        _maxRenderHeight = screens.Max(static screen => screen.Bounds.Height);

        var created = new List<WallpaperWindow>(screens.Length);
        try
        {
            foreach (var screen in screens)
            {
                var window = new WallpaperWindow(screen.Bounds);
                window.Show();
                DesktopWindowHost.AttachToDesktop(window, host, screen.Bounds);
                created.Add(window);
            }

            _windows.AddRange(created);
        }
        catch
        {
            foreach (var window in created)
            {
                try
                {
                    window.ReleaseResources();
                    window.Close();
                }
                catch
                {
                    // Continue cleaning up the remaining windows.
                }
            }
            throw;
        }
    }

    private void CloseWallpaperWindows()
    {
        _d3dRenderer?.Dispose();
        _d3dRenderer = null;

        foreach (var window in _windows.ToArray())
        {
            try
            {
                window.ReleaseResources();
            }
            catch
            {
                // Continue to close the native window even if source cleanup races.
            }

            try
            {
                window.Close();
            }
            catch
            {
                // Closing the UI should not be blocked by an Explorer/window race.
            }
        }

        _windows.Clear();
        _sharedBitmap = null;
    }

    private void Engine_FrameReady(object? sender, NativeFrameEventArgs e)
    {
        try
        {
            var width = checked((int)e.Width);
            var height = checked((int)e.Height);
            var stride = checked((int)e.Stride);
            if (width <= 0 || height <= 0 || stride <= 0 || (long)stride < (long)width * 4)
                return;

            lock (_frameLock)
            {
                // Keep one pending frame at most. The flag remains set through
                // the whole UI render, so a slow WritePixels call cannot cause
                // another full frame to be copied at the same time.
                if (_disposed || _renderScheduled)
                    return;
            }

            var scaledFrame = FrameBufferScaler.Copy(
                e.Pixels,
                width,
                height,
                stride,
                _maxRenderWidth,
                _maxRenderHeight);

            lock (_frameLock)
            {
                if (_disposed || _renderScheduled)
                {
                    FrameBufferScaler.Return(scaledFrame);
                    return;
                }

                _pendingFrame = scaledFrame;
                _renderScheduled = true;
            }

            _dispatcher.BeginInvoke(RenderPendingFrame, DispatcherPriority.Render);
        }
        catch
        {
            ReleasePendingFrame();
        }
    }

    private void RenderPendingFrame()
    {
        FrameBufferScaler.ScaledFrame? frame;
        lock (_frameLock)
        {
            frame = _pendingFrame;
            _pendingFrame = null;
        }

        if (frame is null)
        {
            lock (_frameLock)
                _renderScheduled = false;
            return;
        }

        try
        {
            if (_windows.Count == 0)
                return;

            if (_d3dRenderer is not null)
            {
                try
                {
                    _d3dRenderer.RenderFrame(frame.Buffer, frame.Width, frame.Height, frame.Stride);
                    Trace($"First Direct3D frame presented: {frame.Width}x{frame.Height}");
                    return;
                }
                catch (Exception ex)
                {
                    Trace($"Direct3D frame failed: {ex}");
                    _d3dRenderer.Dispose();
                    _d3dRenderer = null;
                    RendererWarning = $"Direct3D 11 stopped; using WPF fallback ({ex.Message})";
                    Error?.Invoke(this, new DesktopWallpaperErrorEventArgs(RendererWarning));
                }
            }

            RenderWpfFrame(frame);
        }
        catch (Exception ex)
        {
            // A bad surface or shell/window race must not terminate the WPF UI
            // dispatcher. Surface the failure and let the user reapply later.
            Error?.Invoke(this, new DesktopWallpaperErrorEventArgs($"Could not render a wallpaper frame: {ex.Message}"));
        }
        finally
        {
            FrameBufferScaler.Return(frame);
            lock (_frameLock)
                _renderScheduled = false;
        }
    }

    private void RenderWpfFrame(FrameBufferScaler.ScaledFrame frame)
    {
        var bitmap = EnsureSharedBitmap(frame.Width, frame.Height);
        foreach (var window in _windows)
            window.SetFrameSource(bitmap);

        bitmap.WritePixels(
            new Int32Rect(0, 0, frame.Width, frame.Height),
            frame.Buffer,
            frame.Stride,
            0,
            0);
    }

    private void TryCreateD3DRenderer()
    {
        RendererWarning = null;
        NativeD3DRenderer? renderer = null;
        try
        {
            renderer = new NativeD3DRenderer();
            foreach (var window in _windows)
                renderer.AttachWindow(window.Handle, window.MonitorBounds.Width, window.MonitorBounds.Height);

            _d3dRenderer = renderer;
        }
        catch (Exception ex)
        {
            Trace($"Direct3D setup failed: {ex}");
            renderer?.Dispose();
            _d3dRenderer = null;
            RendererWarning = $"Direct3D 11 unavailable; using WPF fallback ({ex.Message})";
        }
    }

    private void Engine_Error(object? sender, NativeEngineErrorEventArgs e)
    {
        Trace($"Native engine error: {e.Message}");
        BeginInvokeSafe(
            () => Error?.Invoke(this, new DesktopWallpaperErrorEventArgs(e.Message)),
            DispatcherPriority.Normal);
    }

    private void DisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (_disposed || _engine is null || _rebuilding)
            return;

        var currentSignature = GetDisplayLayoutSignature(System.Windows.Forms.Screen.AllScreens);
        if (string.Equals(currentSignature, _displayLayoutSignature, StringComparison.Ordinal))
            return;

        if (System.Threading.Interlocked.Exchange(ref _displayChangeScheduled, 1) == 1)
            return;

        if (!BeginInvokeSafe(RebuildForDisplayChange, DispatcherPriority.Normal))
            System.Threading.Interlocked.Exchange(ref _displayChangeScheduled, 0);
    }

    private void RebuildForDisplayChange()
    {
        if (_rebuilding || _engine is null || _disposed)
        {
            System.Threading.Interlocked.Exchange(ref _displayChangeScheduled, 0);
            return;
        }

        _rebuilding = true;
        try
        {
            CloseWallpaperWindows();
            CreateWallpaperWindows();
            TryCreateD3DRenderer();
        }
        catch (Exception ex)
        {
            Error?.Invoke(this, new DesktopWallpaperErrorEventArgs($"Could not reattach wallpaper windows after the display layout changed: {ex.Message}"));
        }
        finally
        {
            _rebuilding = false;
            System.Threading.Interlocked.Exchange(ref _displayChangeScheduled, 0);
        }
    }

    private bool BeginInvokeSafe(Action action, DispatcherPriority priority)
    {
        if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
            return false;

        try
        {
            _dispatcher.BeginInvoke(action, priority);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private void ReleasePendingFrame()
    {
        FrameBufferScaler.ScaledFrame? frame;
        lock (_frameLock)
        {
            frame = _pendingFrame;
            _pendingFrame = null;
            _renderScheduled = false;
        }

        if (frame is not null)
            FrameBufferScaler.Return(frame);
    }

    private WriteableBitmap EnsureSharedBitmap(int width, int height)
    {
        if (_sharedBitmap is null || _sharedBitmap.PixelWidth != width || _sharedBitmap.PixelHeight != height)
        {
            _sharedBitmap = new WriteableBitmap(
                width,
                height,
                96,
                96,
                PixelFormats.Bgr32,
                null);
        }

        return _sharedBitmap;
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    private static void Trace(string message)
    {
        try
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "LoopWall");
            Directory.CreateDirectory(directory);
            lock (TraceLock)
                File.AppendAllText(
                    Path.Combine(directory, "apply-debug.log"),
                    $"{DateTime.UtcNow:O} {message}{Environment.NewLine}");
        }
        catch
        {
            // Diagnostics must never interfere with wallpaper playback.
        }
    }

    private static string GetDisplayLayoutSignature(System.Windows.Forms.Screen[] screens)
    {
        return string.Join(
            "|",
            screens
                .OrderBy(static screen => screen.DeviceName, StringComparer.OrdinalIgnoreCase)
                .Select(static screen =>
                    $"{screen.DeviceName}:{screen.Bounds.Left},{screen.Bounds.Top},{screen.Bounds.Width},{screen.Bounds.Height}"));
    }

}

public sealed class DesktopWallpaperErrorEventArgs(string message) : EventArgs
{
    public string Message { get; } = message;
}

internal static class DesktopWindowHost
{
    private const uint ProgmanMessage = 0x052C;
    private const uint SmtoNormal = 0x0000;
    private const int GwlStyle = -16;
    private const int GwlExStyle = -20;
    private const long WsChild = 0x40000000L;
    private const long WsVisible = 0x10000000L;
    private const long WsCaption = 0x00C00000L;
    private const long WsThickFrame = 0x00040000L;
    private const long WsMinimizeBox = 0x00020000L;
    private const long WsMaximizeBox = 0x00010000L;
    private const long WsSysMenu = 0x00080000L;
    private const long WsPopup = unchecked((long)0x80000000);
    private const long WsExAppWindow = 0x00040000L;
    private const long WsExNoActivate = 0x08000000L;
    private const long WsExToolWindow = 0x00000080L;
    private static readonly IntPtr HwndBottom = new(1);
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoOwnerZOrder = 0x0200;
    private const uint SwpShowWindow = 0x0040;

    public static IntPtr FindOrCreateWallpaperHost()
    {
        var progman = FindWindow("Progman", null);
        if (progman == IntPtr.Zero)
            throw new InvalidOperationException("Could not find the Windows desktop host (Progman).");

        SendMessageTimeout(progman, ProgmanMessage, IntPtr.Zero, IntPtr.Zero, SmtoNormal, 1000, out _);

        var worker = IntPtr.Zero;
        EnumWindows((topLevel, _) =>
        {
            var shellView = FindWindowEx(topLevel, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (shellView == IntPtr.Zero)
                return true;

            worker = FindWindowEx(IntPtr.Zero, topLevel, "WorkerW", null);
            return false;
        }, IntPtr.Zero);

        if (worker != IntPtr.Zero)
            return worker;

        var fallback = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
        return fallback != IntPtr.Zero ? fallback : progman;
    }

    public static void AttachToDesktop(WallpaperWindow window, IntPtr host, Rectangle bounds)
    {
        var hwnd = new WindowInteropHelper(window).EnsureHandle();
        var style = GetWindowLongPtr(hwnd, GwlStyle).ToInt64();
        style &= ~(WsCaption | WsThickFrame | WsMinimizeBox | WsMaximizeBox | WsSysMenu | WsPopup);
        style |= WsChild | WsVisible;
        SetWindowLongPtr(hwnd, GwlStyle, new IntPtr(style));

        var exStyle = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        exStyle &= ~WsExAppWindow;
        exStyle |= WsExToolWindow | WsExNoActivate;
        SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(exStyle));

        SetParent(hwnd, host);
        if (GetParent(hwnd) != host)
            throw new InvalidOperationException("Could not attach the wallpaper window to the desktop host.");

        var parentRect = new RECT();
        var hasParentRect = GetWindowRect(host, ref parentRect);
        var left = hasParentRect ? bounds.Left - parentRect.Left : bounds.Left;
        var top = hasParentRect ? bounds.Top - parentRect.Top : bounds.Top;

        if (!SetWindowPos(hwnd, HwndBottom, left, top, bounds.Width, bounds.Height,
                SwpNoActivate | SwpNoOwnerZOrder | SwpShowWindow))
            throw new InvalidOperationException("Could not position the wallpaper window on the selected monitor.");
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindow(string? className, string? windowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindowEx(IntPtr parentHandle, IntPtr childAfter, string? className, string? windowTitle);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr windowHandle,
        uint message,
        IntPtr wParam,
        IntPtr lParam,
        uint flags,
        uint timeout,
        out IntPtr result);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetParent(IntPtr childHandle, IntPtr newParentHandle);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetParent(IntPtr childHandle);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr windowHandle, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr windowHandle, int index, IntPtr newStyle);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr windowHandle,
        IntPtr insertAfter,
        int x,
        int y,
        int width,
        int height,
        uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr windowHandle, ref RECT rectangle);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
