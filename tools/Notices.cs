// Notices: who shows the notifications of Windows and its programs (Settings > Notifications):
//   windows   Windows, as usual
//   own       madomakase: popups below the bar and a list on the bar (MadoNotifications.qml, with YASB's notification service)
//   off       nobody; Windows then throws them away
// For "own" Windows still has to take them in, or there would be nothing to show: its switch stays on, and its Do not disturb
// (alarms only) hides its own popups. Windows' notification service reads the switch when it starts, so it is started again.
//
// Then there is only our sound. Do not disturb silences Windows' popups, too, but it can be switched off in Windows at any time: the
// helper hears of it (Watch) and switches it on again, and Windows' sounds for notifications are empty meanwhile (Hush). Alarms and
// calls keep theirs, on purpose: Windows' own switch "Allow notifications to play sounds" would silence those as well (measured on
// 26 December 2026), so it is left alone.
//
//   MadomakaseHelper.exe --notifications silent on|off      no popups, only the list
//   MadomakaseHelper.exe --notifications sound              a new popup has come (MadoNotifications.qml): the sound chosen in Settings > Sound
//   MadomakaseHelper.exe --notifications popup              opens or closes the list on the bar, for a shortcut (Launcher.cs)
//   MadomakaseHelper.exe --notifications block|allow <app>  the app's id in Windows
//
// settings.json "notifications": what was chosen; notifications.json next to it: what the widget needs to know. What the
// notifications say is never written anywhere. Shared by MadomakaseHelper and MadomakaseSettings. C# 5, ASCII only.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

public static class Notices
{
    [ComImport, Guid("6BFF4732-81EC-4FFB-AE67-B6C1BC29631F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IQuietHoursSettings
    {
        [PreserveSig] int GetProfile([MarshalAs(UnmanagedType.LPWStr)] out string profile);
        [PreserveSig] int PutProfile([MarshalAs(UnmanagedType.LPWStr)] string profile);
    }
    [DllImport("advapi32.dll")] static extern int RegNotifyChangeKeyValue(SafeRegistryHandle key, bool subtree, uint filter, SafeWaitHandle done, bool asynchronous);
    const string Quiet = "Microsoft.QuietHoursProfile.AlarmsOnly", Loud = "Microsoft.QuietHoursProfile.Unrestricted";

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem { void a(); void b(); [PreserveSig] int GetDisplayName(uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string name); }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string path, IntPtr bind, [MarshalAs(UnmanagedType.LPStruct)] Guid id, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

    const string Key = "notifications", Push = @"Software\Microsoft\Windows\CurrentVersion\PushNotifications";
    const string Known = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";

    static Dictionary<string, object> Mine(Dictionary<string, object> s)
    {
        var d = Json.Get(s, Key) as Dictionary<string, object>;
        if (d == null) s[Key] = d = new Dictionary<string, object>();
        return d;
    }

    static bool Switch
    {
        get { using (var k = Registry.CurrentUser.OpenSubKey(Push)) return k == null || !0.Equals(k.GetValue("ToastEnabled")); }
        set
        {
            if (Switch == value) return;
            using (var k = Registry.CurrentUser.CreateSubKey(Push)) k.SetValue("ToastEnabled", value ? 1 : 0, RegistryValueKind.DWord);
            // one per user who is signed in; it may be started again without admin rights
            foreach (var s in ServiceController.GetServices().Where(x => x.ServiceName.StartsWith("WpnUserService_", StringComparison.Ordinal)))
                using (s)
                    try
                    {
                        if (s.Status == ServiceControllerStatus.Running) { s.Stop(); s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(10)); }
                        s.Start(); s.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(10));
                    }
                    catch (InvalidOperationException) { }                     // then from the next sign-in on
                    catch (System.ServiceProcess.TimeoutException) { }
        }
    }

    static IQuietHoursSettings QuietHours() { return (IQuietHoursSettings)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("F53321FA-34F8-4B7F-B9A3-361877CB94CF"))); }
    static void Disturb(string profile)
    {
        var q = QuietHours();
        try { Marshal.ThrowExceptionForHR(q.PutProfile(profile)); } finally { Marshal.ReleaseComObject(q); }
    }
    static string Profile()
    {
        var q = QuietHours();
        string p;
        try { Marshal.ThrowExceptionForHR(q.GetProfile(out p)); } finally { Marshal.ReleaseComObject(q); }
        return p;
    }

    // ---------------------------------------------------------------- Windows' own sounds (Control Panel > Sound > Sounds)
    const string Schemes = @"AppEvents\Schemes", SoundsBefore = "sounds_before", SchemeBefore = "scheme_before";
    static readonly string[] Events = { "Notification.Default", "Notification.IM", "Notification.Mail", "Notification.Reminder", "Notification.SMS", "SystemNotification", "MailBeep", "MessageNudge" };

    static RegistryKey Event(string name) { return Registry.CurrentUser.OpenSubKey(Schemes + @"\Apps\.Default\" + name + @"\.Current", true); }
    static string FileOf(RegistryKey k) { return k.GetValue("", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string; }
    static string Scheme() { using (var k = Registry.CurrentUser.OpenSubKey(Schemes)) return k == null ? "" : k.GetValue("") as string ?? ""; }

    // Those that have a sound lose it, and what it was is written down first. Again after the user chose another scheme.
    static void Hush()
    {
        var s = HelperSettings.Load();
        var d = Mine(s);
        string scheme = Scheme();
        var before = Json.Get(d, SchemeBefore) as string == scheme ? Json.Obj(Json.Get(d, SoundsBefore)) : null;
        if (before == null) before = new Dictionary<string, object>();
        var now = new List<string>();
        foreach (var name in Events)
            using (var k = Event(name))
            {
                string file = k == null ? null : FileOf(k);
                if (string.IsNullOrEmpty(file)) continue;
                before[name] = file;
                now.Add(name);
            }
        if (now.Count == 0) return;
        d[SoundsBefore] = before;
        d[SchemeBefore] = scheme;
        HelperSettings.Save(s);
        foreach (var name in now) using (var k = Event(name)) k.SetValue("", "", RegistryValueKind.String);
    }

    // d: what was written down. Not where the user has chosen another scheme or another sound since
    static void Unhush(Dictionary<string, object> d)
    {
        var before = Json.Obj(Json.Get(d, SoundsBefore));
        if (before != null && Json.Get(d, SchemeBefore) as string == Scheme())
            foreach (var name in Events)
            {
                string file = Json.Get(before, name) as string;
                if (string.IsNullOrEmpty(file)) continue;
                using (var k = Event(name))
                    if (k != null && string.IsNullOrEmpty(FileOf(k))) k.SetValue("", file, file.Contains("%") ? RegistryValueKind.ExpandString : RegistryValueKind.String);
            }
        d.Remove(SoundsBefore);
        d.Remove(SchemeBefore);
    }

    // Do not disturb was switched, here or in Windows: on again while madomakase shows the notifications. Sleeps until then.
    static void Watch(Action<string> log)
    {
        const string where = @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$windows.data.donotdisturb.quiethourssettings";
        var times = new Queue<DateTime>();
        while (true)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(where))
                using (var changed = new AutoResetEvent(false))
                    while (k != null && RegNotifyChangeKeyValue(k.Handle, true, 5, changed.SafeWaitHandle, true) == 0)       // NAME | LAST_SET
                    {
                        // after asking: no change is missed
                        if (Mode(HelperSettings.Load()) == "own" && Profile() != Quiet)
                        {
                            while (times.Count > 0 && DateTime.UtcNow - times.Peek() > TimeSpan.FromMinutes(1)) times.Dequeue();
                            // another program wants it otherwise again and again: no fight that never ends
                            if (times.Count >= 5) { log("notifications: Do not disturb is switched off again and again, left so"); return; }
                            times.Enqueue(DateTime.UtcNow);
                            Disturb(Quiet);
                            log("notifications: Do not disturb is on again");
                        }
                        changed.WaitOne();
                        Thread.Sleep(300);                                    // one switch writes more than once
                    }
            }
            catch (Exception e) { log(ErrorLog.Add("notifications", e)); }
            Thread.Sleep(600000);                                             // Windows has not kept anything there yet
        }
    }

    public static string Mode(Dictionary<string, object> s) { return Json.Get(Mine(s), "mode") as string == "own" ? "own" : Switch ? "windows" : "off"; }
    public static bool Silent(Dictionary<string, object> s) { return Json.Bool(Json.Get(Mine(s), "silent"), false); }
    public static bool Sounds(Dictionary<string, object> s) { return Json.Bool(Json.Get(Mine(s), "sound"), true); }
    public static int Seconds(Dictionary<string, object> s) { return Math.Max(2, Math.Min(30, Json.Int(Json.Get(Mine(s), "seconds"), 6))); }
    public static List<string> Blocked(Dictionary<string, object> s) { return Json.List(Json.Get(Mine(s), "blocked")).OfType<string>().ToList(); }

    // for the uninstaller too (--notifications restore): Windows' switch as it was before
    public static void SetMode(string mode)
    {
        var s = HelperSettings.Load();
        string old = Mode(s);
        if (mode == old) return;
        var d = Mine(s);
        if (!d.ContainsKey("before")) d["before"] = Switch;
        // written down first: the running helper looks there when Do not disturb changes
        object was = Json.Get(d, "mode");
        d["mode"] = mode;
        HelperSettings.Save(s);
        try
        {
            if (mode == "own") { Disturb(Quiet); Switch = true; Hush(); }
            else
            {
                if (old == "own") { Disturb(Loud); Unhush(d); HelperSettings.Save(s); }
                Switch = mode == "windows";
            }
        }
        catch { Change(x => { if (was == null) x.Remove("mode"); else x["mode"] = was; }); if (mode == "own" && old != "own") try { Disturb(Loud); } catch { } throw; }
        Publish(false);
    }

    static void Restore()
    {
        var s = HelperSettings.Load();
        var d = Mine(s);
        if (!d.ContainsKey("before")) return;
        bool own = Mode(s) == "own";
        Unhush(d);
        s.Remove(Key);
        HelperSettings.Save(s);
        if (own) Disturb(Loud);
        Switch = Json.Bool(Json.Get(d, "before"), true);
        Publish(false);
    }

    public static void Change(Action<Dictionary<string, object>> what) { var s = HelperSettings.Load(); what(Mine(s)); HelperSettings.Save(s); Publish(false); }

    public static void Block(string app, bool on)
    {
        var list = Blocked(HelperSettings.Load());
        list.RemoveAll(x => x == app);
        if (on) list.Add(app);
        Change(d => d["blocked"] = list);
    }

    // busy: a game or a film in fullscreen, no popups over it
    public static void Publish(bool busy)
    {
        var s = HelperSettings.Load();
        Json.WriteFile(Path.Combine(Path.GetDirectoryName(HelperSettings.FilePath), "notifications.json"), new Dictionary<string, object>
            { { "own", Mode(s) == "own" }, { "silent", Silent(s) }, { "busy", busy }, { "sound", Sounds(s) && !Plop.Mute(s) }, { "seconds", Seconds(s) }, { "blocked", Blocked(s) } });
    }

    // when the helper starts: Do not disturb and Windows' sounds as they have to be, in case they were changed meanwhile
    public static void Start(Action<string> log)
    {
        try
        {
            if (Mode(HelperSettings.Load()) == "own") { Disturb(Quiet); Hush(); }
            Publish(false);
        }
        catch (Exception e) { log(ErrorLog.Add("notifications", e)); }
        new Thread(delegate() { Watch(log); }) { IsBackground = true, Name = "notifications", Priority = ThreadPriority.BelowNormal }.Start();
    }

    public static int Command(string[] a)
    {
        string what = string.Join(" ", a.Skip(1));
        if (a.Length == 1 && a[0] == "restore") { Restore(); return 0; }
        if (a.Length == 1 && a[0] == "sound") { Plop.Ring(); return 0; }
        if (a.Length < 2 || what.Length > 300 || what.Any(char.IsControl)) return 2;
        switch (a[0])
        {
            case "silent": Change(d => d["silent"] = what == "on"); return 0;
            case "block": Block(what, true); return 0;
            case "allow": Block(what, false); return 0;
        }
        return 2;
    }

    // ---------------------------------------------------------------- the apps
    public sealed class App { public string Id, Name; }

    // those that Windows has seen notifications of
    public static List<App> Apps()
    {
        var ids = new HashSet<string>(Blocked(HelperSettings.Load()));
        using (var k = Registry.CurrentUser.OpenSubKey(Known)) if (k != null) Walk(k, "", ids);
        return ids.Select(id => new App { Id = id, Name = Name(id) }).Where(x => x.Name != null).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // an id with a \ in it is a key inside a key
    static void Walk(RegistryKey k, string before, HashSet<string> ids)
    {
        foreach (var name in k.GetSubKeyNames())
            using (var s = k.OpenSubKey(name))
            {
                if (s == null) continue;
                if (s.SubKeyCount == 0 || s.ValueCount > 0) ids.Add(before + name);
                Walk(s, before + name + "\\", ids);
            }
    }

    static string Name(string id)
    {
        // a program with a tray icon and no id of its own: Windows made one up and keeps its path with the tray icons
        const string tray = "NotifyIconGeneratedAumid_";
        if (id.StartsWith(tray, StringComparison.Ordinal))
            using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings\" + id.Substring(tray.Length)))
            {
                string exe = k == null ? null : k.GetValue("ExecutablePath") as string;
                if (string.IsNullOrEmpty(exe)) return null;                   // it is gone
                try { var d = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).FileDescription; if (!string.IsNullOrEmpty(d)) return d.Trim(); } catch { }
                return Path.GetFileNameWithoutExtension(exe);
            }
        IShellItem item = null;
        string name;
        try { if (SHCreateItemFromParsingName("shell:AppsFolder\\" + id, IntPtr.Zero, typeof(IShellItem).GUID, out item) == 0 && item.GetDisplayName(0, out name) == 0 && !string.IsNullOrEmpty(name)) return name; }
        catch { }
        finally { if (item != null) Marshal.ReleaseComObject(item); }
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            using (var k = root.OpenSubKey(@"Software\Classes\AppUserModelId\" + id))
            {
                name = k == null ? null : k.GetValue("DisplayName") as string;
                if (!string.IsNullOrEmpty(name) && name[0] != '@') return name;
            }
        const string system = "Windows.SystemToast.";
        return id.StartsWith(system, StringComparison.Ordinal) ? "Windows: " + id.Substring(system.Length) : id.StartsWith("Windows.", StringComparison.Ordinal) ? null : id;
    }
}
