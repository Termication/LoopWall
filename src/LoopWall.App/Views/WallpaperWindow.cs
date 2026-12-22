using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LoopWall.App.Services;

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

    public void ReleaseResources()
    {
        _image.Source = null;
        _bitmap = null;
    }

    public void UpdateFrame(byte[] pixels, int byteCount, int width, int height, int stride)
    {
        if (pixels is null || byteCount <= 0 || width <= 0 || height <= 0 ||
            (long)width * height > FrameBufferScaler.MaxFramePixels ||
            (long)stride < (long)width * 4 || byteCount > pixels.Length)
            return;

        if (_bitmap is null || _bitmap.PixelWidth != width || _bitmap.PixelHeight != height)
        {
            _bitmap = new WriteableBitmap(
                width,
                height,
                96,
                96,
                PixelFormats.Bgr32,
                null);
            _image.Source = _bitmap;
        }

        _bitmap.WritePixels(
            new Int32Rect(0, 0, width, height),
            pixels,
            stride,
            0,
            0);
    }
}
