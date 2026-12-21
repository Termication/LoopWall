using System.Buffers;
using System.Runtime.InteropServices;

namespace LoopWall.App.Services;

/// <summary>
/// Copies a native BGRA frame into a bounded, WPF-friendly buffer.
/// High-resolution videos can otherwise force WPF to allocate a very large
/// WriteableBitmap and terminate the UI process with OutOfMemoryException.
/// </summary>
internal static class FrameBufferScaler
{
    internal const int MaxFramePixels = 4_194_304;

    internal static ScaledFrame Copy(
        IntPtr pixels,
        int sourceWidth,
        int sourceHeight,
        int sourceStride,
        int maxWidth,
        int maxHeight)
    {
        if (pixels == IntPtr.Zero)
            throw new ArgumentException("The native frame pointer is null.", nameof(pixels));

        if (sourceWidth <= 0 || sourceHeight <= 0 || sourceStride <= 0 ||
            (long)sourceStride < (long)sourceWidth * 4)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceWidth), "The native frame dimensions are invalid.");
        }

        var scale = Math.Min(1d, Math.Sqrt(MaxFramePixels / ((double)sourceWidth * sourceHeight)));
        if (maxWidth > 0)
            scale = Math.Min(scale, maxWidth / (double)sourceWidth);
        if (maxHeight > 0)
            scale = Math.Min(scale, maxHeight / (double)sourceHeight);

        var width = Math.Max(1, (int)Math.Floor(sourceWidth * scale));
        var height = Math.Max(1, (int)Math.Floor(sourceHeight * scale));
        var stride = checked(width * 4);
        var byteCount = checked(stride * height);
        var buffer = ArrayPool<byte>.Shared.Rent(byteCount);
        byte[]? sourceRow = null;

        try
        {
            if (width == sourceWidth && height == sourceHeight && stride == sourceStride)
            {
                Marshal.Copy(pixels, buffer, 0, byteCount);
            }
            else
            {
                sourceRow = ArrayPool<byte>.Shared.Rent(sourceStride);
                for (var y = 0; y < height; y++)
                {
                    var sourceY = Math.Min(sourceHeight - 1, (int)((long)y * sourceHeight / height));
                    var sourceOffset = checked(sourceY * sourceStride);
                    Marshal.Copy(IntPtr.Add(pixels, sourceOffset), sourceRow, 0, sourceStride);

                    var destinationOffset = y * stride;
                    for (var x = 0; x < width; x++)
                    {
                        var sourceX = Math.Min(sourceWidth - 1, (int)((long)x * sourceWidth / width)) * 4;
                        var destinationX = destinationOffset + x * 4;
                        buffer[destinationX] = sourceRow[sourceX];
                        buffer[destinationX + 1] = sourceRow[sourceX + 1];
                        buffer[destinationX + 2] = sourceRow[sourceX + 2];
                        buffer[destinationX + 3] = sourceRow[sourceX + 3];
                    }
                }
            }

            return new ScaledFrame(buffer, byteCount, width, height, stride);
        }
        catch
        {
            ArrayPool<byte>.Shared.Return(buffer);
            throw;
        }
        finally
        {
            if (sourceRow is not null)
                ArrayPool<byte>.Shared.Return(sourceRow);
        }
    }

    internal static void Return(ScaledFrame frame) => ArrayPool<byte>.Shared.Return(frame.Buffer);

    internal sealed record ScaledFrame(byte[] Buffer, int ByteCount, int Width, int Height, int Stride);
}
