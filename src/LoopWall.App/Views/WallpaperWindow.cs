using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

using WpfBrushes = System.Windows.Media.Brushes;
using WpfImage = System.Windows.Controls.Image;

namespace LoopWall.App.Views;

/// <summary>
/// A borderless WPF surface that is re-parented behind the desktop icon host.
/// The native window position is applied in physical pixels by DesktopWallpaperService.
/// </summary>
public sealed class WallpaperWindow : Window
{
    private readonly WpfImage _image;
    private WriteableBitmap? _bitmap;

    public WallpaperWindow(Rectangle monitorBounds)
    {
        MonitorBounds = monitorBounds;

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = false;
        AllowsTransparency = false;
        Background = WpfBrushes.Black;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = 1;
        Height = 1;

        _image = new WpfImage
        {
            Stretch = Stretch.UniformToFill,
            SnapsToDevicePixels = true,
            UseLayoutRounding = true
        };
        Content = _image;
    }

    public Rectangle MonitorBounds { get; }

    public IntPtr Handle => new WindowInteropHelper(this).EnsureHandle();

    public void ReleaseResources()
    {
        _image.Source = null;
        _bitmap = null;
    }

    public void SetFrameSource(WriteableBitmap bitmap)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        if (_bitmap == bitmap)
            return;

        _bitmap = bitmap;
        _image.Source = bitmap;
    }
}
