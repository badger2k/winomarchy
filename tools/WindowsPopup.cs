// WindowsPopup: the window in which Windows shows its popups for notifications. There is one, for all apps, and it always exists. While
// madomakase shows the notifications (Notices.cs) it is see-through, and clicks go through it: so none of them is ever seen, not even
// those that Do not disturb lets pass, such as alarms, and Do not disturb is free for what it is meant for. Everything else stays as it
// is: a notification is in Windows' list, and its alarm rings until it is answered. Without the bar it can be seen again.
// Its title is Windows' own text for it, in the language of Windows. Where that is not found (another Windows): Title is null, and
// Notices.cs takes the old way with Do not disturb. Shared by MadomakaseHelper and MadomakaseSettings. C# 5, ASCII only.
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

static class WindowsPopup
{
    delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int SHLoadIndirectString(string source, StringBuilder text, int size, IntPtr reserved);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int max);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll", SetLastError = true)] static extern int SetWindowLong(IntPtr h, int index, int value);
    [DllImport("user32.dll", SetLastError = true)] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attribute, out int value, int size);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);

    const string Class = "Windows.UI.Core.CoreWindow", Owner = "ShellExperienceHost";
    const string Text = "@{windows?ms-resource://Windows.UI.ShellCommon/ActionCenter/AC_ToastCenter_Title}";
    const int GWL_EXSTYLE = -20, Through = 0x80000 | 0x20;                    // LAYERED | TRANSPARENT
    const uint CLOAKED = 0x8017, UNCLOAKED = 0x8018;

    static string title;
    static bool looked;
    public static string Title
    {
        get
        {
            if (looked) return title;
            var b = new StringBuilder(200);
            try { if (SHLoadIndirectString(Text, b, b.Capacity, IntPtr.Zero) == 0 && b.Length > 0 && b[0] != '@') title = b.ToString(); } catch { }
            looked = true;
            return title;
        }
    }

    static bool Is(IntPtr h)
    {
        var b = new StringBuilder(200);
        if (Title == null || GetClassName(h, b, b.Capacity) == 0 || b.ToString() != Class) return false;
        GetWindowText(h, b, b.Capacity);
        if (b.ToString() != Title) return false;
        uint pid;
        GetWindowThreadProcessId(h, out pid);
        try { using (var p = Process.GetProcessById((int)pid)) return p.ProcessName == Owner; } catch { return false; }
    }

    static IntPtr Find()
    {
        var h = IntPtr.Zero;
        if (Title != null) while ((h = FindWindowEx(IntPtr.Zero, h, Class, Title)) != IntPtr.Zero) if (Is(h)) return h;
        return IntPtr.Zero;
    }

    static void See(IntPtr h, bool on)
    {
        if (h == IntPtr.Zero) return;
        int now = GetWindowLong(h, GWL_EXSTYLE);
        if (!on)
        {
            if ((now & Through) != Through) SetWindowLong(h, GWL_EXSTYLE, now | Through);
            SetLayeredWindowAttributes(h, 0, 0, 2);                           // ALPHA
        }
        else if ((now & Through) == Through) SetWindowLong(h, GWL_EXSTYLE, now & ~Through);
    }
    public static void See(bool on) { seen = on; See(Find(), on); }

    // Windows has a popup there just now, seen or not
    public static bool Up
    {
        get
        {
            var h = Find();
            int cloaked;
            return h != IntPtr.Zero && IsWindowVisible(h) && DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked == 0;
        }
    }

    // ---------------------------------------------------------------- the helper
    static bool seen = true;
    static Action changed;
    static readonly WinEventProc proc = OnCloak;             // keep it alive

    // what: a popup comes or goes. On the thread with the messages
    public static void Start(Action what)
    {
        changed = what;
        if (Title != null) SetWinEventHook(CLOAKED, UNCLOAKED, IntPtr.Zero, proc, 0, 0, 2 /* not our own */);
    }

    static void OnCloak(IntPtr hook, uint ev, IntPtr h, int idObject, int idChild, uint thread, uint time)
    {
        if (h == IntPtr.Zero || idObject != 0 || !Is(h)) return;
        // Windows' process can be a new one, with a new window
        if (ev == UNCLOAKED) See(h, seen);
        changed();
    }

    // a window is shown for the first time (MadomakaseHelper.OnEvent)
    public static void OnShow(IntPtr h) { if (!seen && Is(h)) See(h, false); }
}
