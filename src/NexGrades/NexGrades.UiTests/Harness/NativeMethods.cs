using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;

namespace NexGrades.UiTests.Harness;

/// <summary>The Win32 calls needed to place the app window, to use mouse and keyboard and to copy the screen.</summary>
internal static class NativeMethods
{
    public const int SourceCopy = 0x00CC0020;
    public const int ScreenWidth = 0;
    public const int ScreenHeight = 1;

    private const uint KeyboardInput = 1;
    private const uint KeyUp = 0x0002;
    private const uint UnicodeKey = 0x0004;

    private const int LeftDown = 0x0002;
    private const int LeftUp = 0x0004;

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

    /// <summary>Types text into whatever has the keyboard focus, independent of the keyboard layout.</summary>
    public static void TypeText(string text) =>
        Send([.. text.SelectMany(c => new[] { Key(0, c, UnicodeKey), Key(0, c, UnicodeKey | KeyUp) })]);

    /// <summary>Presses and releases one key.</summary>
    public static void PressKey(VirtualKey key) => Send([Key((ushort)key, '\0', 0), Key((ushort)key, '\0', KeyUp)]);

    /// <summary>Presses and releases one key while Alt is held.</summary>
    public static void PressWithAlt(VirtualKey key) => Send(
    [
        Key((ushort)VirtualKey.Alt, '\0', 0),
        Key((ushort)key, '\0', 0),
        Key((ushort)key, '\0', KeyUp),
        Key((ushort)VirtualKey.Alt, '\0', KeyUp),
    ]);

    private static Input Key(ushort virtualKey, char character, uint flags) => new()
    {
        Type = KeyboardInput,
        Data = new InputData { Keyboard = new KeyboardData { VirtualKey = virtualKey, ScanCode = character, Flags = flags } },
    };

    private static void Send(Input[] inputs)
    {
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) != inputs.Length)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "The keyboard input was not accepted.");
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputData Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputData
    {
        [FieldOffset(0)]
        public KeyboardData Keyboard;

        // Never set. It is the largest member of the native union, so it gives the structure the size Windows checks.
        [FieldOffset(0)]
        public MouseData Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardData
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseData
    {
        public int X;
        public int Y;
        public uint Data;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint SendInput(uint count, [In] Input[] inputs, int size);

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
