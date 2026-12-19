using System.Buffers;
using System.Runtime.InteropServices;

namespace LoopWall.App.Services;

/// <summary>
/// Copies a borrowed native BGRA frame into a bounded managed buffer. Very large
/// source videos are reduced before WPF sees them, preventing an 8K source from
/// allocating one enormous WriteableBitmap per monitor.
/// </summary>
internal static class FrameBufferScaler
{
    internal const int MaxFramePixels = 4_194_304; // approximately one 4K surface

    internal static ScaledFrame Copy(
        IntPtr pixels,
        int sourceWidth,
        int sourceHeight,
        int sourceStride,
        int maxWidth,
        int maxHeight)
    {
        if (pixels == IntPtr.Zero || sourceWidth <= 0 || sourceHeight <= 0 ||
            sourceStride < checked(sourceWidth * 4))
        {
            throw new ArgumentOutOfRangeException(nameof(pixels), "The native frame dimensions are invalid.");
        }

        var scale = Math.Min(1.0, Math.Sqrt(MaxFramePixels / (double)sourceWidth / sourceHeight));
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
                    var sourceY = Math.Min(sourceHeight - 1, y * sourceHeight / height);
                    Marshal.Copy(IntPtr.Add(pixels, checked(sourceY * sourceStride)), sourceRow, 0, sourceStride);
                    var destinationOffset = y * stride;

                    for (var x = 0; x < width; x++)
                    {
                        var sourceX = Math.Min(sourceWidth - 1, x * sourceWidth / width) * 4;
                        var destination = destinationOffset + x * 4;
                        buffer[destination] = sourceRow[sourceX];
                        buffer[destination + 1] = sourceRow[sourceX + 1];
                        buffer[destination + 2] = sourceRow[sourceX + 2];
                        buffer[destination + 3] = sourceRow[sourceX + 3];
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

    internal static void Return(ScaledFrame frame)
    {
        ArrayPool<byte>.Shared.Return(frame.Buffer);
    }

    internal sealed record ScaledFrame(byte[] Buffer, int ByteCount, int Width, int Height, int Stride);
}
