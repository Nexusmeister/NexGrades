using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NexGrades.UiTests.Harness;

/// <summary>Copies a part of the screen to a PNG, as the user would see it (backdrop and overlays included).</summary>
internal static class Screen
{
    /// <summary>The whole primary screen, for a failure screenshot that also shows message boxes.</summary>
    public static NativeMethods.Rect Bounds => new()
    {
        Right = NativeMethods.GetSystemMetrics(NativeMethods.ScreenWidth),
        Bottom = NativeMethods.GetSystemMetrics(NativeMethods.ScreenHeight),
    };

    /// <summary>
    /// Saves <paramref name="area"/> once two captures in a row are equal, so a page transition has finished. An area
    /// that keeps changing (a progress ring, say) is saved as it is after a few seconds.
    /// </summary>
    public static void SaveWhenStill(NativeMethods.Rect area, string path)
    {
        var previous = Capture(area);
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            // Two frames of an animation are only different when some time lies between them.
            Thread.Sleep(TimeSpan.FromMilliseconds(250));
            var current = Capture(area);
            if (current.AsSpan().SequenceEqual(previous) || DateTime.UtcNow > deadline)
            {
                File.WriteAllBytes(path, current);
                return;
            }

            previous = current;
        }
    }

    /// <summary>The colours of <paramref name="area"/> as it is on the screen right now.</summary>
    public static IEnumerable<Color> Pixels(NativeMethods.Rect area)
    {
        using var stream = new MemoryStream(Capture(area));
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var bitmap = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var bytes = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(bytes, bitmap.PixelWidth * 4, 0);
        return [.. bytes.Chunk(4).Select(pixel => Color.FromRgb(pixel[2], pixel[1], pixel[0]))];
    }

    private static byte[] Capture(NativeMethods.Rect area)
    {
        var width = area.Right - area.Left;
        var height = area.Bottom - area.Top;
        var screen = NativeMethods.GetDC(IntPtr.Zero);
        var memory = NativeMethods.CreateCompatibleDC(screen);
        var bitmap = NativeMethods.CreateCompatibleBitmap(screen, width, height);
        try
        {
            var previous = NativeMethods.SelectObject(memory, bitmap);
            var copied = NativeMethods.BitBlt(memory, 0, 0, width, height, screen, area.Left, area.Top, NativeMethods.SourceCopy);
            var error = Marshal.GetLastWin32Error();
            _ = NativeMethods.SelectObject(memory, previous);
            if (!copied)
            {
                throw new Win32Exception(error, "The screen could not be copied.");
            }

            var source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.ToArray();
        }
        finally
        {
            _ = NativeMethods.DeleteObject(bitmap);
            _ = NativeMethods.DeleteDC(memory);
            _ = NativeMethods.ReleaseDC(IntPtr.Zero, screen);
        }
    }
}
