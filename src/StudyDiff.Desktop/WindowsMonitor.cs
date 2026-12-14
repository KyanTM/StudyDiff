using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Threading;
using Microsoft.Win32;

namespace StudyDiff.Desktop;

internal sealed class WindowsMonitor : IDisposable
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const uint Callback = 0x8000 + 92;
    readonly MainWindow window;
    readonly Action open;
    readonly Action exit;
    readonly uint taskbarCreated;
    IconData data;
    public bool Available { get; private set; }

    public static bool StartsAtLogin
    {
        get
        {
            if (!OperatingSystem.IsWindows())
                return false;
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue("StudyDiff") is string;
        }
    }

    public static void SetLogin(bool enabled)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException();
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
            key.SetValue("StudyDiff", $"\"{Environment.ProcessPath}\" --background");
        else
            key.DeleteValue("StudyDiff", false);
    }

    public WindowsMonitor(MainWindow window, Action open, Action exit)
    {
        this.window = window;
        this.open = open;
        this.exit = exit;
        taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        ExtractIconEx(Environment.ProcessPath!, 0, IntPtr.Zero, out var icon, 1);
        data = new()
        {
            Size = (uint)Marshal.SizeOf<IconData>(),
            Window = window.TryGetPlatformHandle()!.Handle,
            Id = 1,
            Flags = 7,
            Callback = Callback,
            Icon = icon,
            Tip = "StudyDiff",
            Info = "",
            Title = "",
        };
        Win32Properties.AddWndProcHookCallback(window, Handle);
        Register();
    }

    void Register()
    {
        data.Flags = 7;
        Available = Shell_NotifyIcon(0, ref data);
    }

    public void Notify(int changes, string host) => Message($"{changes} course {(changes == 1 ? "change" : "changes")} detected on {host}.");
    public void Message(string message)
    {
        if (!Available)
            Register();
        data.Flags = 16;
        data.Title = "StudyDiff";
        data.Info = message;
        if (data.Info.Length > 250)
            data.Info = data.Info[..250];
        data.InfoFlags = 1;
        Shell_NotifyIcon(1, ref data);
    }

    IntPtr Handle(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == taskbarCreated)
        {
            Register();
            if (!Available)
                Dispatcher.UIThread.Post(open);
        }
        if (msg != Callback)
            return 0;
        switch ((int)lParam)
        {
            case 0x202:
            case 0x405:
                Dispatcher.UIThread.Post(open);
                break;
            case 0x205:
                var menu = CreatePopupMenu();
                try
                {
                    AppendMenu(menu, 0, 1, "Open StudyDiff");
                    AppendMenu(menu, 0, 2, "Quit StudyDiff");
                    GetCursorPos(out var point);
                    SetForegroundWindow(hwnd);
                    var command = TrackPopupMenu(menu, 0x102, point.X, point.Y, 0, hwnd, 0);
                    if (command == 1)
                        Dispatcher.UIThread.Post(open);
                    if (command == 2)
                        Dispatcher.UIThread.Post(exit);
                }
                finally
                {
                    DestroyMenu(menu);
                }
                break;
        }
        handled = true;
        return 0;
    }

    public void Dispose()
    {
        Win32Properties.RemoveWndProcHookCallback(window, Handle);
        Shell_NotifyIcon(2, ref data);
        if (data.Icon != 0)
            DestroyIcon(data.Icon);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct IconData
    {
        public uint Size;
        public IntPtr Window;
        public uint Id,
            Flags,
            Callback;
        public IntPtr Icon;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Tip;
        public uint State,
            StateMask;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string Info;
        public uint Timeout;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string Title;
        public uint InfoFlags;
        public Guid Guid;
        public IntPtr Balloon;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Point
    {
        public int X,
            Y;
    }

    [DllImport("shell32", CharSet = CharSet.Unicode)]
    static extern bool Shell_NotifyIcon(uint action, ref IconData data);

    [DllImport("shell32", CharSet = CharSet.Unicode)]
    static extern uint ExtractIconEx(
        string file,
        int index,
        IntPtr large,
        out IntPtr small,
        uint count
    );

    [DllImport("user32")]
    static extern bool DestroyIcon(IntPtr icon);

    [DllImport("user32", CharSet = CharSet.Unicode)]
    static extern uint RegisterWindowMessage(string name);

    [DllImport("user32")]
    static extern IntPtr CreatePopupMenu();

    [DllImport("user32", CharSet = CharSet.Unicode)]
    static extern bool AppendMenu(IntPtr menu, uint flags, nuint id, string title);

    [DllImport("user32")]
    static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32")]
    static extern bool GetCursorPos(out Point point);

    [DllImport("user32")]
    static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32")]
    static extern int TrackPopupMenu(
        IntPtr menu,
        uint flags,
        int x,
        int y,
        int reserved,
        IntPtr owner,
        IntPtr rect
    );
}
