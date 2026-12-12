using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace PS3Kit.App.Services;

/// <summary>
/// The queue ended while the person was in another window: the program's button in the taskbar blinks until they come
/// back. Nothing happens when the window is already in front.
/// </summary>
public static class WindowAttention
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        public uint Size;
        public IntPtr Window;
        public uint Flags;
        public uint Count;
        public uint Timeout;
    }

    private const uint Tray = 2;            // FLASHW_TRAY: the taskbar button
    private const uint UntilForeground = 12; // FLASHW_TIMERNOFG: until the window comes to the front

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlashWindowEx(ref FlashInfo info);

    public static void Ask(Window? window)
    {
        if (window is null || window.IsActive) return;
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        var info = new FlashInfo { Size = (uint)Marshal.SizeOf<FlashInfo>(), Window = handle, Flags = Tray | UntilForeground, Count = uint.MaxValue, Timeout = 0 };
        FlashWindowEx(ref info);
    }
}
