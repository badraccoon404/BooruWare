// BooruWare - Copyright (c) 2026 Badraccoon404 (badraccoon404@gmail.com). All rights reserved.
// Small Windows helpers for the BooruWare window (sharp text on high-DPI screens, dark title bar,
// and its own taskbar button: shown, grouped and pinned as BooruWare rather than as PowerShell).
using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

public static class BBNative
{
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public static void DpiAware() { try { SetProcessDPIAware(); } catch { } }

    // dark or light title bar (Windows 10 2004+ / Windows 11)
    public static void TitleBar(IntPtr hwnd, bool dark)
    {
        try
        {
            int v = dark ? 1 : 0;
            if (DwmSetWindowAttribute(hwnd, 20, ref v, 4) != 0) DwmSetWindowAttribute(hwnd, 19, ref v, 4);
        }
        catch { }
    }

    // ---- the taskbar: BooruWare's window gets its own identity, so Windows shows it (and pins it) as BooruWare
    public const string AppId = "Badraccoon404.BooruWare";

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct PropKey { public Guid fmt; public uint pid; public PropKey(Guid g, uint p) { fmt = g; pid = p; } }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct PropVar { [FieldOffset(0)] public ushort vt; [FieldOffset(8)] public IntPtr p; }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint c);
        [PreserveSig] int GetAt(uint i, out PropKey k);
        [PreserveSig] int GetValue(ref PropKey k, IntPtr v);
        [PreserveSig] int SetValue(ref PropKey k, ref PropVar v);
        [PreserveSig] int Commit();
    }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder f, int cch, IntPtr fd, uint flags);
        void GetIDList(out IntPtr pidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetHotkey(out short h);
        void SetHotkey(short h);
        void GetShowCmd(out int c);
        void SetShowCmd(int c);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int cch, out int i);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string s, int i);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string s, uint r);
        void Resolve(IntPtr hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string s);
    }
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }

    [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore ps);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SetCurrentProcessExplicitAppUserModelID(string id);

    static readonly Guid AumFmt = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");

    static void Put(IPropertyStore ps, uint pid, string value)
    {
        PropKey k = new PropKey(AumFmt, pid);
        PropVar v = new PropVar();
        v.vt = 31; // a text value
        v.p = Marshal.StringToCoTaskMemUni(value);
        try { ps.SetValue(ref k, ref v); }
        finally { Marshal.FreeCoTaskMem(v.p); }
    }

    // this program (PowerShell running BooruWare) shows up on the taskbar as BooruWare
    public static void ProcessId() { try { SetCurrentProcessExplicitAppUserModelID(AppId); } catch { } }

    // the window: its taskbar button is BooruWare, and "Pin to taskbar" pins BooruWare.exe (not PowerShell)
    public static void TaskbarIdentity(IntPtr hwnd, string relaunch, string icon)
    {
        try
        {
            Guid iid = typeof(IPropertyStore).GUID;
            IPropertyStore ps;
            if (SHGetPropertyStoreForWindow(hwnd, ref iid, out ps) != 0 || ps == null) return;
            try
            {
                if (!string.IsNullOrEmpty(relaunch))
                {
                    Put(ps, 2, relaunch);               // what a pinned BooruWare starts
                    Put(ps, 3, icon);                   // its icon
                    Put(ps, 4, "BooruWare");            // its name
                }
                Put(ps, 5, AppId);                      // set last: it applies the ones above
                ps.Commit();
            }
            finally { Marshal.ReleaseComObject(ps); }
        }
        catch { }
    }

    // a BooruWare shortcut (Start menu): same identity as the window, so it pins and groups together with it
    public static bool Shortcut(string lnk, string target, string args, string dir, string icon, string description)
    {
        object o = null;
        try
        {
            o = new ShellLink();
            IShellLinkW l = (IShellLinkW)o;
            l.SetPath(target);
            l.SetArguments(args ?? "");
            l.SetWorkingDirectory(dir);
            l.SetIconLocation(icon, 0);
            l.SetDescription(description);
            IPropertyStore ps = (IPropertyStore)o;
            Put(ps, 5, AppId);
            ps.Commit();
            ((IPersistFile)o).Save(lnk, true);
            return true;
        }
        catch { return false; }
        finally { if (o != null) Marshal.ReleaseComObject(o); }
    }
}
