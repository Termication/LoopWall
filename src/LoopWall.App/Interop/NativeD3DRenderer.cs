using System.ComponentModel;
using System.Runtime.InteropServices;

namespace LoopWall.App.Interop;

/// <summary>
/// Managed owner for the optional native Direct3D 11 wallpaper renderer.
/// The renderer uploads one bounded BGRA frame to a GPU texture and presents
/// it through one swap chain per desktop-attached wallpaper window.
/// </summary>
public sealed class NativeD3DRenderer : IDisposable
{
    private const string NativeLibrary = "LoopWall.Engine.dll";
    private IntPtr _handle;
    private bool _disposed;

    public NativeD3DRenderer()
    {
        ThrowIfFailed(LoopWallD3DRenderer_Create(out _handle), "Creating the Direct3D 11 renderer");
    }

    public void AttachWindow(IntPtr windowHandle, int width, int height)
    {
        ThrowIfDisposed();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ThrowIfFailed(
            LoopWallD3DRenderer_AttachWindow(_handle, windowHandle, checked((uint)width), checked((uint)height)),
            "Attaching a Direct3D 11 wallpaper window");
    }

    public void ResizeWindow(IntPtr windowHandle, int width, int height)
    {
        ThrowIfDisposed();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ThrowIfFailed(
            LoopWallD3DRenderer_ResizeWindow(_handle, windowHandle, checked((uint)width), checked((uint)height)),
            "Resizing a Direct3D 11 wallpaper window");
    }

    public void RenderFrame(byte[] pixels, int width, int height, int stride)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(pixels);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(stride);
        if ((long)stride < (long)width * 4)
            throw new ArgumentException("The frame stride is smaller than the BGRA row width.", nameof(stride));

        var byteCount = checked(stride * height);
        if (byteCount > pixels.Length)
            throw new ArgumentException("The frame buffer is smaller than the advertised dimensions.", nameof(pixels));

        var pinned = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            ThrowIfFailed(
                LoopWallD3DRenderer_RenderFrame(
                    _handle,
                    pinned.AddrOfPinnedObject(),
                    checked((uint)width),
                    checked((uint)height),
                    checked((uint)stride)),
                "Rendering a Direct3D 11 wallpaper frame");
        }
        finally
        {
            pinned.Free();
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        if (_handle != IntPtr.Zero)
        {
            LoopWallD3DRenderer_Destroy(_handle);
            _handle = IntPtr.Zero;
        }

        GC.SuppressFinalize(this);
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private static void ThrowIfFailed(int hresult, string operation)
    {
        if (hresult < 0)
            throw new NativeD3DRendererException(operation, hresult);
    }

    [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern int LoopWallD3DRenderer_Create(out IntPtr renderer);

    [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern void LoopWallD3DRenderer_Destroy(IntPtr renderer);

    [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern int LoopWallD3DRenderer_AttachWindow(
        IntPtr renderer,
        IntPtr windowHandle,
        uint width,
        uint height);

    [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern int LoopWallD3DRenderer_ResizeWindow(
        IntPtr renderer,
        IntPtr windowHandle,
        uint width,
        uint height);

    [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern int LoopWallD3DRenderer_RenderFrame(
        IntPtr renderer,
        IntPtr pixels,
        uint width,
        uint height,
        uint stride);
}

public sealed class NativeD3DRendererException(string operation, int hresult)
    : Exception($"{operation} failed (0x{hresult:X8}).", new Win32Exception(hresult))
{
    public int HResultCode { get; } = hresult;
}
