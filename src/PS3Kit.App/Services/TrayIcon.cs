using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace PS3Kit.App.Services;

/// <summary>
/// The program's icon in the notification area of Windows (beside the clock). A click brings the window to the front, and
/// when the queue ends with the person in another window a notice says so there. Done with the Windows calls directly, so
/// the program carries no second interface library just for this.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct IconData
    {
        public uint Size;
        public IntPtr Window;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State;
        public uint StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid Item;
        public IntPtr BalloonIcon;
    }

    private const uint Add = 0, Modify = 1, Delete = 2;
    private const uint FlagMessage = 1, FlagIcon = 2, FlagTip = 4, FlagInfo = 0x10;
    private const uint InfoIconInfo = 1;
    private const int Callback = 0x8000 + 1;       // WM_APP + 1
    private const int LeftUp = 0x0202, BalloonClick = 0x0405;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(uint message, ref IconData data);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIconW(IntPtr module, IntPtr name);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetModuleHandleW(IntPtr name);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string name);

    private readonly Window _window;
    private readonly string _tip;
    private readonly uint _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
    private HwndSource? _source;
    private bool _shown;

    /// <param name="tip">What Windows shows when the mouse rests on the icon.</param>
    public TrayIcon(Window window, string tip)
    {
        _window = window;
        _tip = Cut(tip, 127);
        if (new WindowInteropHelper(window).Handle != IntPtr.Zero) Attach();
        else window.SourceInitialized += (_, _) => Attach();
        window.Closed += (_, _) => Dispose();
    }

    /// <summary>A text cut to what the Windows field holds (it has a fixed size).</summary>
    internal static string Cut(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    private void Attach()
    {
        _source = HwndSource.FromHwnd(new WindowInteropHelper(_window).Handle);
        if (_source is null) return;
        _source.AddHook(Hook);
        Show();
    }

    private IconData Data(uint flags) => new()
    {
        Size = (uint)Marshal.SizeOf<IconData>(),
        Window = _source!.Handle,
        Id = 1,
        Flags = flags,
        CallbackMessage = Callback,
        Icon = ProgramIcon(),
        Tip = _tip,
        Info = "",
        InfoTitle = "",
    };

    /// <summary>The icon of the program file itself; the plain Windows one if the file has none.</summary>
    private static IntPtr ProgramIcon()
    {
        var own = LoadIconW(GetModuleHandleW(IntPtr.Zero), new IntPtr(32512));
        return own != IntPtr.Zero ? own : LoadIconW(IntPtr.Zero, new IntPtr(32512));
    }

    private void Show()
    {
        if (_source is null) return;
        var data = Data(FlagMessage | FlagIcon | FlagTip);
        _shown = Shell_NotifyIconW(Add, ref data);
    }

    /// <summary>A notice beside the clock. Nothing happens when the window is in front: the person is already looking at it.</summary>
    public void Notify(string title, string text)
    {
        if (!_shown || _source is null || _window.IsActive) return;
        var data = Data(FlagInfo);
        data.InfoTitle = Cut(title, 63);
        data.Info = Cut(text, 255);
        data.InfoFlags = InfoIconInfo;
        Shell_NotifyIconW(Modify, ref data);
    }

    private IntPtr Hook(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message == Callback && ((int)l & 0xFFFF) is LeftUp or BalloonClick) BringToFront();
        else if ((uint)message == _taskbarCreated) Show();   // Windows Explorer restarted: the icon has to be put back
        return IntPtr.Zero;
    }

    private void BringToFront()
    {
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    public void Dispose()
    {
        if (!_shown || _source is null) return;
        var data = Data(0);
        Shell_NotifyIconW(Delete, ref data);
        _shown = false;
        _source.RemoveHook(Hook);
    }
}
