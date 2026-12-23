using System.Runtime.InteropServices;
using System.Text;

namespace DeskOps.Core;

/// <summary>An open window. Bounds is the visible frame in physical pixels, without the invisible borders of Windows.</summary>
public sealed record OpenWindow(nint Handle, string App, string Title, Rect Bounds, string State, int Process);

/// <summary>Reads and moves the windows of other programs. All sizes are physical pixels, whatever the DPI setting of the caller.</summary>
public static class DesktopWindows
{
    public static List<Screen> Screens()
    {
        using var _ = new Physical();
        var list = new List<Screen>();
        EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
        {
            var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (GetMonitorInfo(monitor, ref info)) list.Add(new(info.szDevice.Replace(@"\\.\", ""), info.rcMonitor.ToRect(), info.rcWork.ToRect(), (info.dwFlags & 1) != 0));
            return true;
        }, 0);
        // The primary screen first, then from left to right: the order does not depend on how Windows lists them.
        return [.. list.OrderByDescending(s => s.Primary).ThenBy(s => s.Bounds.X).ThenBy(s => s.Bounds.Y)];
    }

    /// <summary>Windows that a person would call a window: visible, titled, on this virtual desktop. Top first.</summary>
    public static List<OpenWindow> List(int exceptProcess = 0)
    {
        using var _ = new Physical();
        var list = new List<OpenWindow>();
        EnumWindows((handle, _) =>
        {
            if (IsWindowVisible(handle) && GetWindow(handle, 4 /* owner */) == 0 && (GetWindowLongPtr(handle, -20) & 0x80 /* tool window */) == 0
                && !Cloaked(handle) && Title(handle) is { Length: > 0 } title && Class(handle) is not ("Progman" or "WorkerW"))
            {
                GetWindowThreadProcessId(handle, out var process);
                if (process != exceptProcess && App(handle, process) is { Length: > 0 } app) list.Add(new(handle, app, title, Bounds(handle), State(handle), process));
            }
            return true;
        }, 0);
        return list;
    }

    public static nint Foreground() => GetForegroundWindow();

    public static string State(nint handle) => IsIconic(handle) ? "minimized" : IsZoomed(handle) ? "maximized" : "normal";

    /// <summary>The frame the user sees. A minimized window reports the place it will return to.</summary>
    public static Rect Bounds(nint handle)
    {
        using var _ = new Physical();
        if (IsIconic(handle))
        {
            var p = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
            if (GetWindowPlacement(handle, ref p)) return p.rcNormalPosition.ToRect();
        }
        if (DwmGetWindowAttribute(handle, 9 /* extended frame bounds */, out RECT frame, Marshal.SizeOf<RECT>()) == 0) return frame.ToRect();
        GetWindowRect(handle, out var r);
        return r.ToRect();
    }

    /// <summary>Puts the visible frame at the given place and returns where it ended up.</summary>
    public static Rect Place(nint handle, Rect target, string state)
    {
        using var _ = new Physical();
        if (!IsWindow(handle)) throw new DeskException("error.windowGone");
        if (IsHungAppWindow(handle)) throw new DeskException("error.windowHung");
        if (IsIconic(handle) || IsZoomed(handle)) ShowWindow(handle, 4 /* restore without focus */);
        if (IsZoomed(handle)) ShowWindow(handle, 9); // minimized from maximized: one more step
        // The second pass matters when the window changes to a screen with another scale and resizes itself.
        for (var pass = 0; pass < 2; pass++)
        {
            GetWindowRect(handle, out var outer);
            var seen = Bounds(handle);
            var o = outer.ToRect();
            if (!SetWindowPos(handle, 0, target.X - (seen.X - o.X), target.Y - (seen.Y - o.Y), target.W + (o.W - seen.W), target.H + (o.H - seen.H), 0x4 | 0x10 | 0x200 /* no z-order, no focus */))
                throw new DeskException(Marshal.GetLastWin32Error() == 5 ? "error.windowProtected" : "error.windowMove");
        }
        if (state == "maximized") ShowWindow(handle, 3);
        if (state == "minimized") ShowWindow(handle, 7);
        return Bounds(handle);
    }

    /// <summary>The character that the current keyboard layout types with Ctrl+Alt (AltGr) and this key, or null.</summary>
    public static string? AltGrCharacter(uint key, bool shift)
    {
        var keys = new byte[256];
        keys[0x11] = keys[0x12] = 0x80;
        if (shift) keys[0x10] = 0x80;
        var layout = GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(), out _));
        var text = new StringBuilder(8);
        // Flag 4: do not change the state of the keyboard, so dead keys of the user are not swallowed.
        var length = ToUnicodeEx(key, MapVirtualKeyEx(key, 0, layout), keys, text, text.Capacity, 4, layout);
        return length > 0 && !char.IsControl(text[0]) ? text.ToString(0, length) : null;
    }

    private static bool Cloaked(nint handle) => DwmGetWindowAttribute(handle, 14, out int cloaked, 4) == 0 && cloaked != 0;
    private static string Title(nint handle) { var s = new StringBuilder(512); GetWindowText(handle, s, s.Capacity); return s.ToString(); }
    private static string Class(nint handle) { var s = new StringBuilder(256); GetClassName(handle, s, s.Capacity); return s.ToString(); }

    private static string App(nint handle, int process)
    {
        var name = ProcessFile(process);
        if (!name.Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase)) return name;
        // Store apps share one frame program; the real one owns the window inside the frame.
        EnumChildWindows(handle, (child, _) =>
        {
            GetWindowThreadProcessId(child, out var inner);
            if (inner == process) return true;
            name = ProcessFile(inner);
            return false;
        }, 0);
        return name;
    }

    private static string ProcessFile(int id)
    {
        var process = OpenProcess(0x1000 /* limited information */, false, id);
        if (process == 0) return "";
        try
        {
            var path = new StringBuilder(1024);
            var size = path.Capacity;
            return QueryFullProcessImageName(process, 0, path, ref size) ? Path.GetFileName(path.ToString()) : "";
        }
        finally { CloseHandle(process); }
    }

    /// <summary>Switches the thread to physical pixels and back.</summary>
    private readonly struct Physical : IDisposable
    {
        private readonly nint _before;
        public Physical() => _before = SetThreadDpiAwarenessContext(-4);
        public void Dispose() { if (_before != 0) SetThreadDpiAwarenessContext(_before); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; public readonly Rect ToRect() => new(Left, Top, Right - Left, Bottom - Top); }
    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPLACEMENT { public int length, flags, showCmd, minX, minY, maxX, maxY; public RECT rcNormalPosition; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice; }
    private delegate bool WindowProc(nint handle, nint data);
    private delegate bool MonitorProc(nint monitor, nint dc, nint rect, nint data);

    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorProc f, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(nint monitor, ref MONITORINFOEX info);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowProc f, nint data);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(nint parent, WindowProc f, nint data);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint handle);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint handle);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint handle);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint handle);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(nint handle);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint handle, uint relation);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint handle, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint handle, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint handle, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(nint handle, out int process);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint handle, out RECT rect);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(nint handle, ref WINDOWPLACEMENT placement);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(nint handle, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint handle, int command);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("user32.dll")] private static extern nint GetKeyboardLayout(int thread);
    [DllImport("user32.dll")] private static extern uint MapVirtualKeyEx(uint code, uint type, nint layout);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ToUnicodeEx(uint key, uint scan, byte[] state, StringBuilder text, int max, uint flags, nint layout);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint handle, int attribute, out RECT value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint handle, int attribute, out int value, int size);
    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, int id);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(nint process, uint flags, StringBuilder path, ref int size);
}
