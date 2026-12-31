using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;

namespace NexGrades.UiTests.Harness;

/// <summary>The Win32 calls needed to place the app window and to copy the screen.</summary>
internal static class NativeMethods
{
    public const int SourceCopy = 0x00CC0020;
    public const int ScreenWidth = 0;
    public const int ScreenHeight = 1;

    private const int LeftDown = 0x0002;
    private const int LeftUp = 0x0004;
    private const int KeyUp = 0x0002;

    /// <summary>Places a window above all others.</summary>
    public static readonly IntPtr TopMost = -1;

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    /// <summary>Clicks the left mouse button at a screen position.</summary>
    public static void LeftClick(Point position)
    {
        if (!SetCursorPos((int)position.X, (int)position.Y))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "The mouse could not be moved.");
        }

        MouseEvent(LeftDown, 0, 0, 0, 0);
        MouseEvent(LeftUp, 0, 0, 0, 0);
    }

    /// <summary>Presses and releases a key, given as its virtual key code. It goes to the focused control.</summary>
    public static void PressKey(byte virtualKey, bool extended = false)
    {
        KeyboardEvent(virtualKey, 0, extended ? 1 : 0, 0);
        KeyboardEvent(virtualKey, 0, (extended ? 1 : 0) | KeyUp, 0);
    }

    [DllImport("user32.dll", EntryPoint = "keybd_event")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void KeyboardEvent(byte virtualKey, byte scanCode, int flags, nint extraInfo);

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll", EntryPoint = "mouse_event")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void MouseEvent(int flags, int x, int y, int data, nint extraInfo);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetProcessDPIAware();

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowRect(IntPtr window, out Rect rect);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern int ReleaseDC(IntPtr window, IntPtr deviceContext);

    [DllImport("gdi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern IntPtr CreateCompatibleDC(IntPtr deviceContext);

    [DllImport("gdi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern IntPtr CreateCompatibleBitmap(IntPtr deviceContext, int width, int height);

    [DllImport("gdi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern IntPtr SelectObject(IntPtr deviceContext, IntPtr gdiObject);

    [DllImport("gdi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool BitBlt(IntPtr destination, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, int operation);

    [DllImport("gdi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeleteObject(IntPtr gdiObject);

    [DllImport("gdi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeleteDC(IntPtr deviceContext);
}
