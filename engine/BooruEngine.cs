// =====================================================================
//  BooruWare engine - Copyright (c) 2026 Badraccoon404 (badraccoon404@gmail.com). All rights reserved.
//
//  A small web server that runs on this PC:
//   - http://localhost:<port>   for the window on this PC (never leaves the PC)
//   - https://<pc-ip>:<port+1>  for phones etc. on the home network, only while
//                               "Phone & other devices" is switched on
//  Everything except the login page needs the password.
//  BooruFetch's files are only read, never changed.
// =====================================================================
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

// ------------------------------------------------------------------ log
public static class BBLog
{
    static readonly object L = new object();
    public static string File = null;
    public static void Write(string msg)
    {
        string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg;
        try { Console.WriteLine(line); } catch { }
        if (File == null) return;
        lock (L)
        {
            try
            {
                var fi = new FileInfo(File);
                if (fi.Exists && fi.Length > 2000000) { System.IO.File.Copy(File, File + ".old", true); System.IO.File.Delete(File); }
                System.IO.File.AppendAllText(File, line + "\r\n", Encoding.UTF8);
            }
            catch { }
        }
    }
}

// ------------------------------------------------------------------ json helpers
public static class BBJson
{
    public static readonly JavaScriptSerializer S = new JavaScriptSerializer() { MaxJsonLength = int.MaxValue, RecursionLimit = 100 };

    public static Dictionary<string, object> Parse(string text)
    {
        try { var d = S.Deserialize<Dictionary<string, object>>(text); return d ?? new Dictionary<string, object>(); }
        catch { return new Dictionary<string, object>(); }
    }
    public static string Ser(object o) { return S.Serialize(o); }

    public static string Str(Dictionary<string, object> d, string k)
    {
        object v; if (d == null || !d.TryGetValue(k, out v) || v == null) return "";
        return Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
    }
    public static bool Bool(Dictionary<string, object> d, string k)
    {
        object v; if (d == null || !d.TryGetValue(k, out v) || v == null) return false;
        if (v is bool) return (bool)v;
        return Str(d, k) == "true" || Str(d, k) == "1";
    }
    public static List<object> List(Dictionary<string, object> d, string k)
    {
        var res = new List<object>();
        object v; if (d == null || !d.TryGetValue(k, out v) || v == null || v is string) return res;
        var e = v as IEnumerable; if (e == null) return res;
        foreach (object o in e) res.Add(o);
        return res;
    }
    public static string Esc(string s)
    {
        if (s == null) return "\"\"";
        var sb = new StringBuilder(s.Length + 2);
        sb.Append('"');
        foreach (char c in s)
        {
            if (c == '"') sb.Append("\\\"");
            else if (c == '\\') sb.Append("\\\\");
            else if (c < 32) sb.Append("\\u").Append(((int)c).ToString("x4"));
            else sb.Append(c);
        }
        sb.Append('"');
        return sb.ToString();
    }
    // quick structural check of one JSON object line (catches lines that were cut off while being written)
    public static bool LooksValid(string t)
    {
        int depth = 0; bool inStr = false, esc = false;
        for (int i = 0; i < t.Length; i++)
        {
            char c = t[i];
            if (inStr)
            {
                if (esc) { esc = false; continue; }
                if (c == '\\') { esc = true; continue; }
                if (c == '"') { inStr = false; continue; }
                if (c < 32) return false;
                continue;
            }
            if (c == '"') inStr = true;
            else if (c == '{' || c == '[') depth++;
            else if (c == '}' || c == ']') { depth--; if (depth < 0) return false; if (depth == 0 && i != t.Length - 1) return false; }
        }
        return depth == 0 && !inStr;
    }
}

// ------------------------------------------------------------------ run something on an STA thread (dialogs, shell)
public static class BBSta
{
    public static void Run(Action a)
    {
        Exception err = null;
        var t = new Thread(() => { try { a(); } catch (Exception e) { err = e; } });
        t.SetApartmentState(ApartmentState.STA);
        t.IsBackground = true;
        t.Start();
        t.Join();
        if (err != null) throw err;
    }
}

// ------------------------------------------------------------------ "Browse..." folder picker (the normal Explorer-style window)
public static class BBFolderPicker
{
    [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")] class FileOpenDialogCo { }

    [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileDialog
    {
        [PreserveSig] int Show(IntPtr parent);
        void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
        void SetFileTypeIndex(uint iFileType);
        void GetFileTypeIndex(out uint piFileType);
        void Advise(IntPtr pfde, out uint pdwCookie);
        void Unadvise(uint dwCookie);
        void SetOptions(uint fos);
        void GetOptions(out uint pfos);
        void SetDefaultFolder(IShellItem psi);
        void SetFolder(IShellItem psi);
        void GetFolder(out IShellItem ppsi);
        void GetCurrentSelection(out IShellItem ppsi);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
        void GetResult(out IShellItem ppsi);
        void AddPlace(IShellItem psi, int fdap);
        void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
        void Close(int hr);
        void SetClientGuid(ref Guid guid);
        void ClearClientData();
        void SetFilter(IntPtr pFilter);
    }
    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem ppsi);
        void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
        void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        void Compare(IShellItem psi, uint hint, out int piOrder);
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName([MarshalAs(UnmanagedType.LPWStr)] string pszPath, IntPtr pbc,
        [MarshalAs(UnmanagedType.LPStruct)] Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItem ppv);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr pid);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr hWnd);
    [DllImport("user32.dll")] static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    // Windows doesn't let a program in the background (the tray) put a window in front of the browser by itself;
    // borrowing the input of the window that is in front makes it allowed
    static void ToFront(IntPtr h)
    {
        try
        {
            IntPtr fg = GetForegroundWindow();
            uint fgThread = fg == IntPtr.Zero ? 0 : GetWindowThreadProcessId(fg, IntPtr.Zero), me = GetCurrentThreadId();
            bool attached = fgThread != 0 && fgThread != me && AttachThreadInput(me, fgThread, true);
            keybd_event(0x12, 0, 0, UIntPtr.Zero); keybd_event(0x12, 0, 2, UIntPtr.Zero);    // a tap of Alt also unlocks it
            BringWindowToTop(h); SetForegroundWindow(h);
            if (attached) AttachThreadInput(me, fgThread, false);
        }
        catch { }
    }

    public static string Pick(string title, string start)
    {
        string picked = "";
        BBSta.Run(() =>
        {
            using (var owner = new System.Windows.Forms.Form())
            {
                owner.Text = "BooruWare - " + title;
                owner.TopMost = true; owner.ShowInTaskbar = true; owner.Opacity = 0;
                owner.FormBorderStyle = System.Windows.Forms.FormBorderStyle.None;
                owner.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen; owner.Size = new System.Drawing.Size(1, 1);
                try { owner.Icon = new Icon(Path.Combine(BBServer.WebDir, "icon.ico")); } catch { }
                owner.Show();
                ToFront(owner.Handle);
                try
                {
                    var dlg = (IFileDialog)new FileOpenDialogCo();
                    try
                    {
                        uint opts; dlg.GetOptions(out opts);
                        dlg.SetOptions(opts | 0x20 | 0x40 | 0x800);          // pick folders, real folders only, must exist
                        dlg.SetTitle(title);
                        dlg.SetOkButtonLabel("Choose this folder");
                        if (!string.IsNullOrEmpty(start) && Directory.Exists(start))
                        {
                            try { IShellItem si; SHCreateItemFromParsingName(start, IntPtr.Zero, typeof(IShellItem).GUID, out si); dlg.SetFolder(si); } catch { }
                        }
                        BBLog.Write("Folder window opened");
                        int hr = dlg.Show(owner.Handle);
                        if (hr == 0)
                        {
                            IShellItem res; dlg.GetResult(out res);
                            string path; res.GetDisplayName(0x80058000, out path);    // the folder's normal path
                            picked = path ?? "";
                            BBLog.Write("Folder chosen: " + picked);
                        }
                        else if (hr != unchecked((int)0x800704C7)) BBLog.Write("Folder window closed with code 0x" + hr.ToString("X8"));
                    }
                    finally { Marshal.ReleaseComObject(dlg); }
                }
                catch (Exception e)
                {
                    // very old Windows: the simple folder tree instead
                    BBLog.Write("Folder window failed (" + e.Message + "), using the simple one");
                    using (var fb = new System.Windows.Forms.FolderBrowserDialog())
                    {
                        fb.Description = title; fb.ShowNewFolderButton = false;
                        if (!string.IsNullOrEmpty(start) && Directory.Exists(start)) fb.SelectedPath = start;
                        ToFront(owner.Handle);
                        if (fb.ShowDialog(owner) == System.Windows.Forms.DialogResult.OK) picked = fb.SelectedPath;
                    }
                }
            }
        });
        return picked;
    }
}

// ------------------------------------------------------------------ updates (from GitHub)
public static class BBUpdate
{
    public const string AppVersion = "1.2";
    public const string Repo = "badraccoon404/BooruWare";      // GitHub repository that holds the releases
    public const string SupportUrl = "https://throne.com/badraccoon404";
    public static string AppDir;
    static readonly object L = new object();
    // checking | latest | update | error | installing | failed | restarting
    public static string State = "", Latest = "", Zip = "", Page = "https://github.com/" + Repo, Error = "";
    static DateTime lastTry = DateTime.MinValue;

    static string Get(string url, int timeoutMs)
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var req = (HttpWebRequest)WebRequest.Create(url);
        req.UserAgent = "BooruWare/" + AppVersion;
        req.Accept = "application/vnd.github+json";
        req.Timeout = timeoutMs; req.ReadWriteTimeout = timeoutMs;
        using (var resp = (HttpWebResponse)req.GetResponse())
        using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) return sr.ReadToEnd();
    }
    static bool Newer(string a, string b)
    {
        try { return new Version(a) > new Version(b); } catch { return false; }
    }

    public static void CheckAsync(bool force)
    {
        lock (L)
        {
            if (State == "checking" || State == "installing" || State == "restarting") return;
            // after a failed check, only try again by itself every 30 minutes (asking GitHub too often gets blocked)
            if (!force && State != "" && !(State == "error" && (DateTime.UtcNow - lastTry).TotalMinutes > 30)) return;
            lastTry = DateTime.UtcNow;
            State = "checking";
        }
        var t = new Thread(() =>
        {
            try
            {
                string tag = "", zip = "", page = "https://github.com/" + Repo;
                // 1) the newest GitHub release
                try
                {
                    var d = BBJson.Parse(Get("https://api.github.com/repos/" + Repo + "/releases/latest", 15000));
                    tag = BBJson.Str(d, "tag_name").Trim().TrimStart('v', 'V');
                    foreach (var o in BBJson.List(d, "assets"))
                    {
                        var a = o as Dictionary<string, object>;
                        if (a != null && BBJson.Str(a, "name").EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) { zip = BBJson.Str(a, "browser_download_url"); break; }
                    }
                    if (zip == "") zip = BBJson.Str(d, "zipball_url");
                    if (BBJson.Str(d, "html_url") != "") page = BBJson.Str(d, "html_url");
                }
                catch { tag = ""; }
                // 2) no release yet: "BooruWare vX.Y.zip" files in the repository itself
                if (tag == "")
                {
                    var files = BBJson.S.Deserialize<List<Dictionary<string, object>>>(Get("https://api.github.com/repos/" + Repo + "/contents/", 15000));
                    Version best = null;
                    foreach (var f in files ?? new List<Dictionary<string, object>>())
                    {
                        var m = Regex.Match(BBJson.Str(f, "name"), @"^BooruWare[ _-]*v?(\d+(?:\.\d+)+)\.zip$", RegexOptions.IgnoreCase);
                        if (!m.Success) continue;
                        var v = new Version(m.Groups[1].Value);
                        if (best == null || v > best) { best = v; zip = BBJson.Str(f, "download_url"); }
                    }
                    if (best == null) throw new Exception("no release or BooruWare zip found in the repository");
                    tag = best.ToString();
                }
                lock (L) { Latest = tag; Zip = zip; Page = page; Error = ""; State = Newer(tag, AppVersion) ? "update" : "latest"; }
                if (State == "update") BBLog.Write("A new version of BooruWare is available: v" + tag);
            }
            catch (Exception e)
            {
                lock (L) { State = "error"; Error = e.Message; }
                BBLog.Write("Update check failed: " + e.Message);
            }
        });
        t.IsBackground = true; t.Start();
    }

    // downloads the new version and copies its files over this program (the data folder is kept)
    public static bool InstallAsync()
    {
        lock (L)
        {
            if (State != "update" && State != "failed") return false;
            State = "installing";
        }
        var t = new Thread(() =>
        {
            string tmp = Path.Combine(Path.GetTempPath(), "BooruWareUpdate_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(tmp);
                string zipFile = Path.Combine(tmp, "update.zip");
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                using (var wc = new WebClient())
                {
                    wc.Headers[HttpRequestHeader.UserAgent] = "BooruWare/" + AppVersion;
                    wc.DownloadFile(Zip, zipFile);
                }
                string ex = Path.Combine(tmp, "files");
                using (var fs = System.IO.File.OpenRead(zipFile))
                using (var za = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Read))
                {
                    string full = Path.GetFullPath(ex) + Path.DirectorySeparatorChar;
                    foreach (var en in za.Entries)
                    {
                        string dest = Path.GetFullPath(Path.Combine(ex, en.FullName));
                        if (!dest.StartsWith(full, StringComparison.OrdinalIgnoreCase)) continue;      // no paths outside the folder
                        if (en.Name == "") { Directory.CreateDirectory(dest); continue; }
                        Directory.CreateDirectory(Path.GetDirectoryName(dest));
                        using (var es = en.Open()) using (var os = System.IO.File.Create(dest)) es.CopyTo(os);
                    }
                }
                string[] found = Directory.GetFiles(ex, "BooruWare.ps1", SearchOption.AllDirectories);
                if (found.Length == 0) throw new Exception("the update did not contain BooruWare.ps1");
                string src = Path.GetDirectoryName(found[0]);
                if (!System.IO.File.ReadAllText(found[0]).Contains("BooruWare") || !System.IO.File.Exists(Path.Combine(src, "engine", "BooruEngine.cs")))
                    throw new Exception("the downloaded files do not look like BooruWare");
                CopyOver(src, AppDir, true);
                try { Directory.Delete(tmp, true); } catch { }
                BBLog.Write("Updated BooruWare to v" + Latest + " - restarting");
                lock (L) { State = "restarting"; }
                Thread.Sleep(800);                     // let the window hear about it first
                BBServer.Pending = "restart";
            }
            catch (Exception e)
            {
                try { Directory.Delete(tmp, true); } catch { }
                lock (L) { State = "failed"; Error = e.Message; }
                BBLog.Write("Update failed: " + e.Message);
            }
        });
        t.IsBackground = true; t.Start();
        return true;
    }
    static void CopyOver(string from, string to, bool top)
    {
        Directory.CreateDirectory(to);
        foreach (string d in Directory.GetDirectories(from))
        {
            string n = Path.GetFileName(d);
            if (top && n.Equals("data", StringComparison.OrdinalIgnoreCase)) continue;      // never touch the user's data
            CopyOver(d, Path.Combine(to, n), false);
        }
        foreach (string f in Directory.GetFiles(from)) System.IO.File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
    }
    public static Dictionary<string, object> Info()
    {
        lock (L)
        {
            var d = new Dictionary<string, object>();
            d["version"] = AppVersion; d["state"] = State; d["latest"] = Latest; d["page"] = Page; d["error"] = Error; d["support"] = SupportUrl;
            return d;
        }
    }
}

// ------------------------------------------------------------------ settings
public static class BBSettings
{
    public static string File;
    public static string[] Roots = new string[0];        // BooruFetch download folders
    public static string[] LocalRoots = new string[0];   // the user's own (non-booru) folders
    // all folders; a file's "r" number points into this list (booru folders first)
    public static string[] AllRoots
    {
        get { var a = new string[Roots.Length + LocalRoots.Length]; Roots.CopyTo(a, 0); LocalRoots.CopyTo(a, Roots.Length); return a; }
    }
    public static int Port = 8765;
    public static int SharePort = 8766;
    public static bool Share = false;
    public static bool ShareHttps = true;                  // phone access encrypted (HTTPS); off = plain HTTP, no certificate warnings
    public static string AgeConfirmedOn = "";              // when the 18+ notice was accepted ("" = not yet)
    public static int RememberDays = 0;                    // "Remember this device" on the sign-in page: 0 = not offered, else for how many days
    static readonly object L = new object();

    public static void Load()
    {
        if (!System.IO.File.Exists(File)) return;
        try
        {
            var d = BBJson.Parse(System.IO.File.ReadAllText(File, Encoding.UTF8));
            var list = new List<string>();
            foreach (var o in BBJson.List(d, "roots")) { string s = Convert.ToString(o); if (!string.IsNullOrEmpty(s)) list.Add(s); }
            Roots = list.ToArray();
            var loc = new List<string>();
            foreach (var o in BBJson.List(d, "localRoots")) { string s = Convert.ToString(o); if (!string.IsNullOrEmpty(s)) loc.Add(s); }
            LocalRoots = loc.ToArray();
            int p; if (int.TryParse(BBJson.Str(d, "port"), out p) && p > 0 && p < 65535) Port = p;
            if (int.TryParse(BBJson.Str(d, "sharePort"), out p) && p > 0 && p < 65535) SharePort = p; else SharePort = Port + 1;
            Share = BBJson.Bool(d, "share");
            ShareHttps = !d.ContainsKey("shareHttps") || BBJson.Bool(d, "shareHttps");
            AgeConfirmedOn = BBJson.Str(d, "ageConfirmedOn");
            int rd; if (int.TryParse(BBJson.Str(d, "rememberDays"), out rd) && rd >= 0 && rd <= 365) RememberDays = rd;
        }
        catch (Exception e) { BBLog.Write("Could not read settings: " + e.Message); }
    }
    public static void Save()
    {
        lock (L)
        {
            var d = new Dictionary<string, object>();
            d["roots"] = Roots; d["localRoots"] = LocalRoots; d["port"] = Port; d["sharePort"] = SharePort; d["share"] = Share; d["shareHttps"] = ShareHttps; d["ageConfirmedOn"] = AgeConfirmedOn; d["rememberDays"] = RememberDays;
            System.IO.File.WriteAllText(File, BBJson.Ser(d), new UTF8Encoding(false));
        }
    }
}

// ------------------------------------------------------------------ password and sign-in sessions
public class BBSession
{
    public string Id, TokenHash, Device, Ip;
    public long Created, LastSeen;
    public bool Remember, Local;
}

public static class BBAuth
{
    public static string File;
    static readonly object L = new object();
    static string salt = "", hash = "";
    static int iter = 150000;
    static readonly Dictionary<string, BBSession> sessions = new Dictionary<string, BBSession>();
    class Fail { public int Count; public DateTime Until; }
    static readonly Dictionary<string, Fail> fails = new Dictionary<string, Fail>();
    static DateTime lastSave = DateTime.MinValue;
    const long ShortHours = 12;
    // how long a remembered device stays signed in (Settings › Password & sign-in); when it's off, like a normal sign-in
    static long RememberSecs { get { return BBSettings.RememberDays > 0 ? BBSettings.RememberDays * 86400L : ShortHours * 3600; } }

    public static bool HasPassword { get { return hash.Length > 0; } }
    static long Now() { return DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond; }

    public static void Load()
    {
        if (!System.IO.File.Exists(File)) return;
        try
        {
            var d = BBJson.Parse(System.IO.File.ReadAllText(File, Encoding.UTF8));
            salt = BBJson.Str(d, "salt"); hash = BBJson.Str(d, "hash");
            int i; if (int.TryParse(BBJson.Str(d, "iterations"), out i) && i > 1000) iter = i;
            foreach (var o in BBJson.List(d, "sessions"))
            {
                var sd = o as Dictionary<string, object>; if (sd == null) continue;
                var s = new BBSession();
                s.Id = BBJson.Str(sd, "id"); s.TokenHash = BBJson.Str(sd, "token"); s.Device = BBJson.Str(sd, "device"); s.Ip = BBJson.Str(sd, "ip");
                long.TryParse(BBJson.Str(sd, "created"), out s.Created); long.TryParse(BBJson.Str(sd, "lastSeen"), out s.LastSeen);
                s.Remember = true; s.Local = BBJson.Bool(sd, "local");
                if (s.TokenHash.Length > 0 && Now() - s.LastSeen < RememberSecs) sessions[s.TokenHash] = s;
            }
        }
        catch (Exception e) { BBLog.Write("Could not read auth.json: " + e.Message); }
    }

    static void Save()
    {
        var list = new List<object>();
        foreach (var s in sessions.Values)
        {
            if (!s.Remember) continue;
            var sd = new Dictionary<string, object>();
            sd["id"] = s.Id; sd["token"] = s.TokenHash; sd["device"] = s.Device; sd["ip"] = s.Ip;
            sd["created"] = s.Created; sd["lastSeen"] = s.LastSeen; sd["local"] = s.Local;
            list.Add(sd);
        }
        var d = new Dictionary<string, object>();
        d["salt"] = salt; d["hash"] = hash; d["iterations"] = iter; d["sessions"] = list;
        string tmp = File + ".tmp";
        System.IO.File.WriteAllText(tmp, BBJson.Ser(d), new UTF8Encoding(false));
        if (System.IO.File.Exists(File)) System.IO.File.Delete(File);
        System.IO.File.Move(tmp, File);
        lastSave = DateTime.UtcNow;
    }

    static string Derive(string pw, string saltB64, int iterations)
    {
        return Convert.ToBase64String(BBPbkdf2.Derive(pw, Convert.FromBase64String(saltB64), iterations, 32));
    }
    static bool SameText(string a, string b)
    {
        if (a == null || b == null || a.Length != b.Length) return false;
        int diff = 0; for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
        return diff == 0;
    }
    static string RandomB64(int n)
    {
        var b = new byte[n]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
        return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
    public static string Sha(string s)
    {
        using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-", "").ToLowerInvariant();
    }

    public static void SetPassword(string pw)
    {
        lock (L)
        {
            var b = new byte[16]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            salt = Convert.ToBase64String(b); iter = 150000;
            hash = Derive(pw, salt, iter);
            Save();
        }
    }

    public static int LockSeconds(string ip)
    {
        lock (L)
        {
            Fail f; if (!fails.TryGetValue(ip, out f)) return 0;
            double s = (f.Until - DateTime.UtcNow).TotalSeconds;
            return s > 0 ? (int)Math.Ceiling(s) : 0;
        }
    }

    // checks the password; counts wrong guesses per device address
    public static bool Check(string pw, string ip)
    {
        if (!HasPassword || pw == null) return false;
        if (LockSeconds(ip) > 0) return false;
        string h = Derive(pw, salt, iter);
        lock (L)
        {
            if (SameText(h, hash)) { fails.Remove(ip); return true; }
            Fail f; if (!fails.TryGetValue(ip, out f)) { f = new Fail(); fails[ip] = f; }
            f.Count++;
            if (f.Count >= 5) f.Until = DateTime.UtcNow.AddSeconds(Math.Min(900, 30 * Math.Pow(2, f.Count - 5)));
            BBLog.Write("Wrong password from " + ip + " (" + f.Count + ")");
            return false;
        }
    }

    public static void CountFail(string ip)
    {
        lock (L)
        {
            Fail f; if (!fails.TryGetValue(ip, out f)) { f = new Fail(); fails[ip] = f; }
            f.Count++;
            if (f.Count >= 5) f.Until = DateTime.UtcNow.AddSeconds(Math.Min(900, 30 * Math.Pow(2, f.Count - 5)));
            BBLog.Write("Wrong recovery key from " + ip + " (" + f.Count + ")");
        }
    }

    public static string CreateSession(bool remember, string device, string ip, bool local)
    {
        remember = remember && BBSettings.RememberDays > 0;
        string token = RandomB64(32);
        var s = new BBSession();
        s.Id = RandomB64(9); s.TokenHash = Sha(token); s.Device = device; s.Ip = ip;
        s.Created = s.LastSeen = Now(); s.Remember = remember; s.Local = local;
        lock (L) { sessions[s.TokenHash] = s; if (remember) Save(); }
        return token;
    }

    public static BBSession Validate(string token)
    {
        if (string.IsNullOrEmpty(token) || !HasPassword) return null;
        if (BBVault.Enabled && !BBVault.Unlocked) return null;      // encrypted: the password is needed after every start
        string th = Sha(token);
        lock (L)
        {
            BBSession s; if (!sessions.TryGetValue(th, out s)) return null;
            long age = Now() - s.LastSeen;
            if ((s.Remember && age > RememberSecs) || (!s.Remember && age > ShortHours * 3600)) { sessions.Remove(th); return null; }
            s.LastSeen = Now();
            if (s.Remember && (DateTime.UtcNow - lastSave).TotalMinutes > 10) { try { Save(); } catch { } }
            return s;
        }
    }

    public static void Logout(string token)
    {
        if (string.IsNullOrEmpty(token)) return;
        lock (L) { BBSession s; if (sessions.TryGetValue(Sha(token), out s)) { sessions.Remove(s.TokenHash); if (s.Remember) Save(); } }
    }
    public static void Revoke(string id, BBSession keep, bool allOthers)
    {
        lock (L)
        {
            var gone = new List<string>();
            foreach (var s in sessions.Values) if ((allOthers && s != keep) || (!allOthers && s.Id == id)) gone.Add(s.TokenHash);
            foreach (var g in gone) sessions.Remove(g);
            Save();
        }
    }
    public static List<object> Devices(BBSession current)
    {
        var list = new List<object>();
        lock (L)
        {
            foreach (var s in sessions.Values)
            {
                var d = new Dictionary<string, object>();
                d["id"] = s.Id; d["device"] = s.Device; d["ip"] = s.Ip; d["created"] = s.Created; d["lastSeen"] = s.LastSeen; d["idle"] = Math.Max(0, Now() - s.LastSeen);
                d["remember"] = s.Remember; d["local"] = s.Local; d["current"] = s == current;
                list.Add(d);
            }
        }
        return list;
    }

    public static string DeviceName(string ua)
    {
        if (string.IsNullOrEmpty(ua)) return "Unknown device";
        string dev = ua.Contains("iPhone") ? "iPhone" : ua.Contains("iPad") ? "iPad" : ua.Contains("Android") ? (ua.Contains("Mobile") ? "Android phone" : "Android tablet")
                   : ua.Contains("Windows") ? "Windows PC" : ua.Contains("Macintosh") ? "Mac" : ua.Contains("Linux") ? "Linux" : "Device";
        string br = ua.Contains("Edg/") ? "Edge" : ua.Contains("SamsungBrowser") ? "Samsung Internet" : ua.Contains("Firefox") || ua.Contains("FxiOS") ? "Firefox"
                  : ua.Contains("Chrome") || ua.Contains("CriOS") ? "Chrome" : ua.Contains("Safari") ? "Safari" : "";
        return br.Length > 0 ? dev + " - " + br : dev;
    }
}

// ------------------------------------------------------------------ thumbnails
public static class BBThumbMaker
{
    [StructLayout(LayoutKind.Sequential)]
    public struct BBSize { public int cx; public int cy; }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(BBSize size, int flags, out IntPtr phbm);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(
        string pszPath, IntPtr pbc,
        [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    static readonly string[] GdiExts = new string[] { ".jpg", ".jpeg", ".jfif", ".png", ".gif", ".bmp", ".tif", ".tiff" };
    static readonly string[] VideoExts = new string[] { ".mp4", ".webm", ".mov", ".m4v", ".mkv", ".avi", ".wmv" };
    public static string Ffmpeg = null;

    public static bool Make(string src, string dest, int max, out string error) { return Make(src, dest, max, Path.GetFileName(dest), out error); }
    public static bool Make(string src, string dest, int max, string destName, out string error)
    {
        error = "";
        Bitmap thumb = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            bool locked = BBVault.IsEnc(src);
            string ext = Path.GetExtension(BBVault.PlainName(src)).ToLowerInvariant();
            if (Array.IndexOf(GdiExts, ext) >= 0)
            {
                try { thumb = FromGdi(src, max); }
                catch (Exception e) { error = "gdi: " + e.Message; thumb = null; }
            }
            if (thumb == null && !locked) { string e2; thumb = FromShell(src, max, out e2); if (thumb == null) error += " " + e2; }
            if (thumb == null && Ffmpeg != null) return FromFfmpeg(src, ext, dest, destName, max, ref error);
            if (thumb == null) return false;
            Save(thumb, dest, destName);
            return true;
        }
        catch (Exception e) { error = e.Message; return false; }
        finally { if (thumb != null) thumb.Dispose(); }
    }

    // a smaller copy (max side "max") for full-screen use; null = use the original file
    public static string PreviewDir;
    static readonly SemaphoreSlim previewGate = new SemaphoreSlim(2);
    public static string Preview(string key, string src, int max)
    {
        string ext = Path.GetExtension(BBVault.PlainName(src)).ToLowerInvariant();
        if (ext == ".gif" || Array.IndexOf(GdiExts, ext) < 0) return null;   // GIFs stay animated; other formats as they are
        string suffix = max == 2048 ? "" : "_" + max;                         // popups use a smaller copy than full screen
        string sub = Path.Combine(PreviewDir, key.Substring(0, Math.Min(2, key.Length)));
        bool lockIt = BBVault.Enabled;
        if (lockIt && !BBVault.Unlocked) return null;
        string destName = key + suffix + ".jpg";
        string dest = Path.Combine(sub, lockIt ? BBVault.DiskName(destName) : destName);
        if (File.Exists(dest)) return dest;
        string small = Path.Combine(sub, lockIt ? BBVault.DiskName(key + suffix + ".orig") : key + suffix + ".orig");
        if (File.Exists(small)) return null;                                   // known to be small already
        previewGate.Wait();
        try
        {
            if (File.Exists(dest)) return dest;
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            long size = new FileInfo(src).Length;
            using (Stream fs = BBVault.OpenRead(src))
            using (Image head = Image.FromStream(fs, false, false))
            {
                if (head.Width <= max && head.Height <= max && size < 2500000) { File.WriteAllText(small, ""); return null; }
            }
            Bitmap b = FromGdi(src, max);
            try { Save(b, dest, destName); } finally { b.Dispose(); }
            return File.Exists(dest) ? dest : null;
        }
        catch (Exception e) { BBLog.Write("Preview failed for " + src + ": " + e.Message); return null; }
        finally { previewGate.Release(); }
    }

    static Bitmap FromGdi(string src, int max)
    {
        using (Stream fs = BBVault.OpenRead(src))
        using (Image img = Image.FromStream(fs, false, false))
        {
            Bitmap b = Scale(img, max);
            try
            {
                foreach (int id in img.PropertyIdList)
                {
                    if (id != 0x0112) continue;
                    PropertyItem p = img.GetPropertyItem(id);
                    int o = BitConverter.ToUInt16(p.Value, 0);
                    RotateFlipType rf = RotateFlipType.RotateNoneFlipNone;
                    if (o == 2) rf = RotateFlipType.RotateNoneFlipX;
                    else if (o == 3) rf = RotateFlipType.Rotate180FlipNone;
                    else if (o == 4) rf = RotateFlipType.Rotate180FlipX;
                    else if (o == 5) rf = RotateFlipType.Rotate90FlipX;
                    else if (o == 6) rf = RotateFlipType.Rotate90FlipNone;
                    else if (o == 7) rf = RotateFlipType.Rotate270FlipX;
                    else if (o == 8) rf = RotateFlipType.Rotate270FlipNone;
                    if (rf != RotateFlipType.RotateNoneFlipNone) b.RotateFlip(rf);
                }
            }
            catch { }
            return b;
        }
    }

    static Bitmap FromShell(string src, int max, out string error)
    {
        error = "";
        IShellItemImageFactory f = null;
        IntPtr hb = IntPtr.Zero;
        try
        {
            SHCreateItemFromParsingName(src, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out f);
            BBSize sz = new BBSize();
            sz.cx = max; sz.cy = max;
            int hr = f.GetImage(sz, 0x08, out hb); // SIIGBF_THUMBNAILONLY
            if (hr != 0 || hb == IntPtr.Zero) { error = "shell: no thumbnail (0x" + hr.ToString("X") + ")"; return null; }
            using (Bitmap b = Image.FromHbitmap(hb)) { return Scale(b, max); }
        }
        catch (Exception e) { error = "shell: " + e.Message; return null; }
        finally
        {
            if (hb != IntPtr.Zero) DeleteObject(hb);
            if (f != null) Marshal.ReleaseComObject(f);
        }
    }

    static bool FromFfmpeg(string src, string ext, string dest, string destName, int max, ref string error)
    {
        if (Array.IndexOf(VideoExts, ext) < 0 && ext != ".webp" && ext != ".avif") return false;
        string tmp = dest + ".ff.jpg";
        string input = src, plainCopy = null;
        try
        {
            // ffmpeg can't read locked files: it gets a short-lived unlocked copy in BooruWare's own data folder
            if (BBVault.IsEnc(src))
            {
                string td = Path.Combine(Path.GetDirectoryName(PreviewDir), "cache", "tmp");
                Directory.CreateDirectory(td);
                plainCopy = Path.Combine(td, Guid.NewGuid().ToString("N") + ext);
                using (var s = BBVault.OpenRead(src)) using (var o = File.Create(plainCopy)) s.CopyTo(o);
                input = plainCopy;
            }
            foreach (string seek in new string[] { "-ss 1 ", "" })
            {
                try
                {
                    var psi = new ProcessStartInfo(Ffmpeg, "-v error -y " + seek + "-i \"" + input + "\" -frames:v 1 -vf \"scale='min(" + max + ",iw)':-2\" -q:v 4 \"" + tmp + "\"");
                    psi.UseShellExecute = false; psi.CreateNoWindow = true;
                    using (var p = Process.Start(psi)) { p.WaitForExit(20000); }
                    if (File.Exists(tmp))
                    {
                        if (File.Exists(dest)) File.Delete(tmp);
                        else if (BBVault.Enabled && BBVault.Unlocked && BBVault.IsEnc(dest)) { BBVault.WriteLockedBytes(File.ReadAllBytes(tmp), dest, destName); File.Delete(tmp); }
                        else File.Move(tmp, dest);
                        return true;
                    }
                }
                catch (Exception e) { error += " ffmpeg: " + e.Message; }
            }
            return false;
        }
        catch (Exception e) { error += " ffmpeg: " + e.Message; return false; }
        finally
        {
            if (plainCopy != null) try { File.Delete(plainCopy); } catch { }
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }

    static Bitmap Scale(Image img, int max)
    {
        int w = img.Width, h = img.Height;
        double s = Math.Min(1.0, Math.Min((double)max / w, (double)max / h));
        int nw = Math.Max(1, (int)Math.Round(w * s));
        int nh = Math.Max(1, (int)Math.Round(h * s));
        Bitmap bmp = new Bitmap(nw, nh, PixelFormat.Format24bppRgb);
        using (Graphics g = Graphics.FromImage(bmp))
        using (ImageAttributes ia = new ImageAttributes())
        {
            g.Clear(Color.FromArgb(29, 30, 38));
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            ia.SetWrapMode(WrapMode.TileFlipXY);
            g.DrawImage(img, new Rectangle(0, 0, nw, nh), 0, 0, w, h, GraphicsUnit.Pixel, ia);
        }
        return bmp;
    }

    static void Save(Bitmap bmp, string dest, string destName)
    {
        ImageCodecInfo enc = null;
        foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders())
            if (c.FormatID == ImageFormat.Jpeg.Guid) { enc = c; break; }
        using (EncoderParameters ep = new EncoderParameters(1))
        {
            ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 84L);
            // encrypted: the thumbnail is locked too (it never touches the disk readable)
            if (BBVault.IsEnc(dest))
            {
                if (File.Exists(dest)) return;
                using (var ms = new MemoryStream()) { bmp.Save(ms, enc, ep); BBVault.WriteLockedBytes(ms.ToArray(), dest, destName); }
                return;
            }
            string tmp = dest + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
            bmp.Save(tmp, enc, ep);
            try
            {
                if (File.Exists(dest)) File.Delete(tmp);
                else File.Move(tmp, dest);
            }
            catch { try { File.Delete(tmp); } catch { } }
        }
    }
}

public class BBThumbJob
{
    public string Key, Src, Dest;
    public int Gen;
    public bool High, Ok;
    public ManualResetEvent Done;
}

// two background workers make thumbnails: requests from the page first, then the rest of the library
public static class BBThumbs
{
    public static string Dir;
    public const int Max = 400;
    static readonly BlockingCollection<BBThumbJob> high = new BlockingCollection<BBThumbJob>();
    static readonly BlockingCollection<BBThumbJob> low = new BlockingCollection<BBThumbJob>();
    static readonly HashSet<string> failed = new HashSet<string>();
    static int gen = 0;
    public static int Total = 0, DoneCount = 0;

    public static void Start(int workers)
    {
        for (int i = 0; i < workers; i++)
        {
            var t = new Thread(Worker);
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Priority = ThreadPriority.BelowNormal;
            t.Name = "thumbs" + i;
            t.Start();
        }
    }

    public static string PathFor(string key)
    {
        string sub = key.Substring(0, Math.Min(2, key.Length));
        if (BBVault.Enabled)
        {
            if (!BBVault.Unlocked) return Path.Combine(Dir, "_locked", key + ".jpg");          // never exists: nothing is shown before signing in
            return Path.Combine(Dir, sub, BBVault.DiskName(key + ".jpg"));
        }
        return Path.Combine(Dir, sub, key + ".jpg");
    }
    public static bool Failed(string key) { lock (failed) return failed.Contains(key); }
    // a thumbnail the page made itself (from the picture or a video frame), saved like any other (locked when encrypted)
    public static bool Put(string key, byte[] jpg)
    {
        if (BBVault.Enabled && !BBVault.Unlocked) return false;
        string dest = PathFor(key);
        Directory.CreateDirectory(Path.GetDirectoryName(dest));
        if (BBVault.IsEnc(dest)) BBVault.WriteLockedBytes(jpg, dest, key + ".jpg");
        else
        {
            string tmp = dest + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
            System.IO.File.WriteAllBytes(tmp, jpg);
            if (System.IO.File.Exists(dest)) System.IO.File.Delete(dest);
            System.IO.File.Move(tmp, dest);
        }
        Forget(key);
        return true;
    }
    public static void Forget(string key) { lock (failed) failed.Remove(key); }

    static void Worker()
    {
        var both = new BlockingCollection<BBThumbJob>[] { high, low };
        while (true)
        {
            BBThumbJob j;
            try { BlockingCollection<BBThumbJob>.TakeFromAny(both, out j); }
            catch { Thread.Sleep(200); continue; }
            if (j == null) continue;
            try
            {
                if (!j.High && j.Gen != gen) continue;
                if (File.Exists(j.Dest)) { j.Ok = true; }
                else if (!Failed(j.Key) && File.Exists(BBVault.Resolve(j.Src)))
                {
                    string err;
                    j.Ok = BBThumbMaker.Make(BBVault.Resolve(j.Src), j.Dest, Max, j.Key + ".jpg", out err);
                    if (!j.Ok) { lock (failed) failed.Add(j.Key); BBLog.Write("No thumbnail for " + (BBVault.Enabled ? j.Key : j.Src) + " (" + err.Trim() + ")"); }
                }
            }
            catch (Exception e) { BBLog.Write("Thumbnail error: " + e.Message); }
            finally
            {
                if (j.High) { if (j.Done != null) j.Done.Set(); }
                else if (j.Gen == gen) Interlocked.Increment(ref DoneCount);
            }
        }
    }

    // a page is waiting for this one
    public static bool MakeNow(string key, string src)
    {
        string dest = PathFor(key);
        if (File.Exists(dest)) return true;
        if (Failed(key)) return false;
        var j = new BBThumbJob(); j.Key = key; j.Src = src; j.Dest = dest; j.High = true; j.Done = new ManualResetEvent(false);
        high.Add(j);
        j.Done.WaitOne(60000);
        j.Done.Close();
        return File.Exists(dest);
    }

    // the whole library, quietly in the background (newest downloads first)
    public static void QueueAll(List<KeyValuePair<string, string>> jobs)
    {
        int g = Interlocked.Increment(ref gen);
        var t = new Thread(() =>
        {
            int total = jobs.Count, done = 0;
            var todo = new List<BBThumbJob>();
            for (int i = jobs.Count - 1; i >= 0; i--)
            {
                if (g != gen) return;
                string dest = PathFor(jobs[i].Key);
                if (File.Exists(dest)) { done++; continue; }
                var j = new BBThumbJob(); j.Key = jobs[i].Key; j.Src = jobs[i].Value; j.Dest = dest; j.Gen = g;
                todo.Add(j);
            }
            Total = total; DoneCount = done;
            foreach (var j in todo) { if (g != gen) return; low.Add(j); }
        });
        t.IsBackground = true; t.Priority = ThreadPriority.BelowNormal;
        t.Start();
    }
}

// ------------------------------------------------------------------ library scan (reads BooruFetch's folders and indexes)
public static class BBLibrary
{
    public static volatile string Json = null;
    public static int Version = 0;                       // goes up every time the library is scanned again
    static string[] watch = new string[0];
    static string stamp = "";
    static readonly object buildLock = new object();

    static readonly Regex rxFile = new Regex(@"""file""\s*:\s*""((?:[^""\\]|\\.)*)""", RegexOptions.Compiled);
    static readonly Regex rxMd5 = new Regex(@"""md5""\s*:\s*""([0-9a-fA-F]{32})""", RegexOptions.Compiled);
    static readonly Regex rxSite = new Regex(@"""site""\s*:\s*""([A-Za-z0-9_\-\.]+)""", RegexOptions.Compiled);
    static readonly Regex rxId = new Regex(@"""id""\s*:\s*""?([A-Za-z0-9_\-]+)", RegexOptions.Compiled);     // numbers (boorus) or words (Redgifs)
    static readonly Regex rxBad = new Regex(@"[^a-z0-9_\-]", RegexOptions.Compiled);
    static readonly Regex rxName = new Regex(@"^([A-Za-z0-9\.]+)_(\d+)$", RegexOptions.Compiled);
    public static readonly HashSet<string> MediaExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        ".jpg", ".jpeg", ".jfif", ".png", ".gif", ".webp", ".bmp", ".avif", ".tif", ".tiff",
        ".mp4", ".webm", ".mov", ".m4v", ".mkv", ".avi", ".wmv" };
    static readonly HashSet<string> SkipNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "image tags", "_BooruFetch_tag_types", "_BooruBrowser", "_BooruWare", "System Volume Information" };

    static bool Skip(string name) { return SkipNames.Contains(name) || name.StartsWith("$"); }

    static string[] ReadLinesShared(string path)
    {
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var sr = new StreamReader(fs, Encoding.UTF8))
        {
            var list = new List<string>(); string l;
            while ((l = sr.ReadLine()) != null) list.Add(l);
            return list.ToArray();
        }
    }
    static string ReadTextShared(string path)
    {
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var sr = new StreamReader(fs, Encoding.UTF8)) return sr.ReadToEnd();
    }

    static string Sha1Key(string text)
    {
        using (var sha = SHA1.Create())
            return "h" + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text.ToLowerInvariant()))).Replace("-", "").ToLowerInvariant().Substring(0, 24);
    }
    static string RelPath(string root, string full)
    {
        string r = Path.GetFullPath(root).TrimEnd('\\');
        string f = Path.GetFullPath(full).TrimEnd('\\');
        if (f.Length <= r.Length) return "";
        return f.Substring(r.Length + 1);
    }
    static void Walk(string dir, int depth, List<string> found)
    {
        if (depth > 8) return;
        string[] subs;
        try { subs = Directory.GetDirectories(dir); } catch { return; }
        foreach (var s in subs)
        {
            string nm = Path.GetFileName(s);
            if (string.Equals(nm, "image tags", StringComparison.OrdinalIgnoreCase)) { found.Add(s); continue; }
            if (Skip(nm)) continue;
            try { var a = File.GetAttributes(s); if ((a & (FileAttributes.System | FileAttributes.ReparsePoint)) != 0) continue; } catch { continue; }
            Walk(s, depth + 1, found);
        }
    }

    // every folder inside one of the user's own folders (skips hidden/system folders and BooruFetch folders)
    static void LocalWalk(string dir, int depth, List<string> found, List<string> booruFull)
    {
        found.Add(dir);
        if (depth > 12) return;
        string[] subs;
        try { subs = Directory.GetDirectories(dir); } catch { return; }
        foreach (var s in subs)
        {
            string nm = Path.GetFileName(s);
            if (nm.StartsWith("$") || nm.StartsWith(".") || SkipNames.Contains(nm)) continue;
            try { var a = File.GetAttributes(s); if ((a & (FileAttributes.System | FileAttributes.Hidden | FileAttributes.ReparsePoint)) != 0) continue; } catch { continue; }
            string sf = Path.GetFullPath(s).TrimEnd('\\') + "\\";
            bool booru = false;
            foreach (var bf in booruFull) if (string.Equals(sf, bf, StringComparison.OrdinalIgnoreCase)) booru = true;
            if (booru) continue;
            LocalWalk(s, depth + 1, found, booruFull);
        }
    }

    public static void Build()
    {
        lock (buildLock)
        {
            var sw = Stopwatch.StartNew();
            string[] roots = BBSettings.Roots;
            string[] allRoots = BBSettings.AllRoots;
            var sb = new StringBuilder(1 << 20);
            var jobs = new List<KeyValuePair<string, string>>();
            var tt = new List<string>();
            var w = new List<string>();
            var encSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);     // locked files on disk (for the saved names)
            int count = 0;
            Version++;
            sb.Append("{\"ver\":").Append(Version).Append(",\"roots\":[");
            for (int i = 0; i < allRoots.Length; i++) { if (i > 0) sb.Append(','); sb.Append(BBJson.Esc(allRoots[i])); }
            sb.Append("],\"folders\":[");
            bool firstFolder = true;

            for (int ri = 0; ri < roots.Length; ri++)
            {
                string root = roots[ri];
                if (!Directory.Exists(root)) { BBLog.Write("Library folder not found: " + root); continue; }
                w.Add(root);

                string ttDir = Path.Combine(root, "_BooruFetch_tag_types");
                if (Directory.Exists(ttDir))
                {
                    w.Add(ttDir);
                    try
                    {
                        var ttSites = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var tf in Directory.GetFiles(ttDir, "*.tsv"))
                        {
                            string site = Path.GetFileNameWithoutExtension(tf).ToLowerInvariant();
                            if (Regex.IsMatch(site, @"^[a-z0-9_\-\.]{1,40}$") && ttSites.Add(site)) { tt.Add("{\"r\":" + ri + ",\"site\":\"" + site + "\"}"); w.Add(tf); }
                        }
                        // encrypted: scrambled names (which site each belongs to is worked out with the key)
                        if (BBVault.Unlocked)
                            foreach (var tf in Directory.GetFiles(ttDir, "*" + BBVault.LinesExt))
                            {
                                string site = BBVault.TypeSite(tf);
                                if (site != null && ttSites.Add(site)) { tt.Add("{\"r\":" + ri + ",\"site\":\"" + site + "\"}"); w.Add(tf); }
                            }
                    }
                    catch { }
                }

                // media folders: the root, every collection folder in it, and deeper folders that have "image tags"
                var dirs = new List<string>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (seen.Add(root)) dirs.Add(root);
                try
                {
                    foreach (var sd in Directory.GetDirectories(root))
                    {
                        string nm = Path.GetFileName(sd);
                        if (Skip(nm)) continue;
                        try { if ((File.GetAttributes(sd) & FileAttributes.System) != 0) continue; } catch { continue; }
                        if (seen.Add(sd)) dirs.Add(sd);
                    }
                }
                catch { }
                var tagDirs = new List<string>();
                Walk(root, 0, tagDirs);
                foreach (var td0 in tagDirs) { string pd = Path.GetDirectoryName(td0); if (seen.Add(pd)) dirs.Add(pd); }

                foreach (var mediaDir in dirs)
                {
                    string td = Path.Combine(mediaDir, "image tags");
                    w.Add(mediaDir);
                    string rel = RelPath(root, mediaDir);
                    var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    try
                    {
                        foreach (var f in Directory.GetFiles(mediaDir))
                        {
                            if (!BBVault.IsEnc(f)) { names.Add(Path.GetFileName(f)); continue; }
                            string real = BBVault.HeaderName(f);          // a locked file (null until signed in)
                            if (real != null) { names.Add(real); encSeen.Add(Path.GetFileName(f)); }
                        }
                    }
                    catch { continue; }
                    var items = new List<string>();
                    var indexed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    string idx = Path.Combine(td, "_BooruFetch_index.jsonl");
                    w.Add(idx);

                    if (File.Exists(idx))
                    {
                        string[] lines;
                        try { lines = BBVault.ReadLines(idx).ToArray(); } catch (Exception e) { BBLog.Write("Could not read " + idx + ": " + e.Message); lines = new string[0]; }
                        foreach (var line in lines)
                        {
                            string t = line.Trim();
                            if (t.Length < 3 || t[0] != '{' || !BBJson.LooksValid(t)) continue;
                            var m = rxFile.Match(t);
                            if (!m.Success) continue;
                            string fname = m.Groups[1].Value;
                            try { fname = Regex.Unescape(fname); } catch { }
                            if (!names.Contains(fname)) continue;
                            indexed.Add(fname);
                            string full = Path.Combine(mediaDir, fname);
                            string key;
                            var mm = rxMd5.Match(t);
                            if (mm.Success) key = mm.Groups[1].Value.ToLowerInvariant();
                            else
                            {
                                var ms = rxSite.Match(t); var mi = rxId.Match(t);
                                key = (ms.Success && mi.Success) ? (ms.Groups[1].Value + "_" + mi.Groups[1].Value).ToLowerInvariant() : Sha1Key(full);
                            }
                            key = rxBad.Replace(key, "_");
                            items.Add("{\"_k\":\"" + key + "\"," + t.Substring(1));
                            jobs.Add(new KeyValuePair<string, string>(key, full));
                        }
                    }

                    // media files without an index line: use the .txt tag file if there is one
                    foreach (var fname in names)
                    {
                        if (indexed.Contains(fname)) continue;
                        string ext = Path.GetExtension(fname);
                        if (!MediaExts.Contains(ext)) continue;
                        string full = Path.Combine(mediaDir, fname);
                        string bas = Path.GetFileNameWithoutExtension(fname);
                        var tags = new List<string>();
                        string txt = BBVault.Resolve(Path.Combine(td, bas + ".txt"));
                        try
                        {
                            if (File.Exists(txt))
                                foreach (var tg in Encoding.UTF8.GetString(BBVault.ReadAllBytes(txt)).Split(',')) { string x = tg.Trim(); if (x.Length > 0) tags.Add(x); }
                        }
                        catch { }
                        string site = "", id = "", key;
                        var nm = rxName.Match(bas);
                        if (nm.Success) { site = nm.Groups[1].Value.ToLowerInvariant(); id = nm.Groups[2].Value; key = rxBad.Replace(site + "_" + id, "_"); }
                        else key = Sha1Key(full);
                        string added = "";
                        try { added = File.GetLastWriteTime(BBVault.Resolve(full)).ToString("yyyy-MM-ddTHH:mm:ss"); } catch { }
                        var tj = new StringBuilder("[");
                        for (int i = 0; i < tags.Count; i++) { if (i > 0) tj.Append(','); tj.Append(BBJson.Esc(tags[i])); }
                        tj.Append(']');
                        items.Add("{\"_k\":\"" + key + "\",\"file\":" + BBJson.Esc(fname) + ",\"site\":" + BBJson.Esc(site) + ",\"id\":" + BBJson.Esc(id)
                                  + ",\"added\":\"" + added + "\",\"tags\":" + tj.ToString() + "}");
                        jobs.Add(new KeyValuePair<string, string>(key, full));
                    }

                    if (items.Count == 0) continue;
                    if (!firstFolder) sb.Append(',');
                    firstFolder = false;
                    sb.Append("{\"r\":").Append(ri).Append(",\"d\":").Append(BBJson.Esc(rel)).Append(",\"items\":[");
                    sb.Append(string.Join(",", items.ToArray()));
                    sb.Append("]}");
                    count += items.Count;
                }
            }
            // the user's own folders: every picture/video in them and their subfolders, shown as "local"
            var booruFull = new List<string>();
            foreach (var br in roots) { try { booruFull.Add(Path.GetFullPath(br).TrimEnd('\\') + "\\"); } catch { } }
            for (int li = 0; li < BBSettings.LocalRoots.Length; li++)
            {
                int ri = roots.Length + li;
                string root = BBSettings.LocalRoots[li];
                if (!Directory.Exists(root)) { BBLog.Write("Local folder not found: " + root); continue; }
                string rootFull = Path.GetFullPath(root).TrimEnd('\\') + "\\";
                bool inside = false;
                foreach (var bf in booruFull) if (rootFull.StartsWith(bf, StringComparison.OrdinalIgnoreCase)) inside = true;
                if (inside) { BBLog.Write("Local folder skipped (it is inside a BooruFetch folder): " + root); continue; }
                w.Add(root);
                var dirs = new List<string>();
                LocalWalk(root, 0, dirs, booruFull);
                foreach (var dir in dirs)
                {
                    w.Add(dir);
                    string rel = RelPath(root, dir);
                    var tj = new StringBuilder("[");
                    bool ft = true;
                    if (rel.Length > 0)
                        foreach (var seg in rel.Split('\\'))
                        {
                            string t = Regex.Replace(seg.Trim().ToLowerInvariant(), @"\s+", "_");
                            if (t.Length == 0) continue;
                            if (!ft) tj.Append(','); ft = false; tj.Append(BBJson.Esc(t));
                        }
                    tj.Append(']');
                    string tagsJson = tj.ToString();
                    var items = new List<string>();
                    string[] files;
                    try { files = Directory.GetFiles(dir); } catch { continue; }
                    foreach (var full in files)
                    {
                        if (!MediaExts.Contains(Path.GetExtension(full))) continue;
                        string key = Sha1Key(full);
                        string added = "";
                        try { added = File.GetLastWriteTime(full).ToString("yyyy-MM-ddTHH:mm:ss"); } catch { }
                        items.Add("{\"_k\":\"" + key + "\",\"file\":" + BBJson.Esc(Path.GetFileName(full)) + ",\"site\":\"local\",\"id\":\"\",\"added\":\"" + added + "\",\"tags\":" + tagsJson + "}");
                        jobs.Add(new KeyValuePair<string, string>(key, full));
                    }
                    if (items.Count == 0) continue;
                    if (!firstFolder) sb.Append(',');
                    firstFolder = false;
                    sb.Append("{\"r\":").Append(ri).Append(",\"d\":").Append(BBJson.Esc(rel)).Append(",\"local\":true,\"items\":[");
                    sb.Append(string.Join(",", items.ToArray()));
                    sb.Append("]}");
                    count += items.Count;
                }
            }

            sb.Append("],\"tagTypeFiles\":[").Append(string.Join(",", tt.ToArray())).Append("]}");
            Json = sb.ToString();
            watch = w.ToArray();
            stamp = Stamp();
            BBLog.Write("Library scanned: " + count + " files in " + sw.ElapsedMilliseconds + " ms" + (BBVault.Enabled ? (BBVault.Unlocked ? " (encrypted)" : " (encrypted, locked until sign-in)") : ""));
            if (!(BBVault.Enabled && !BBVault.Unlocked)) BBThumbs.QueueAll(jobs);
            try { BBCensor.SetLibrary(jobs); } catch { }
            if (BBVault.Enabled && BBVault.Unlocked) BBVault.SaveNames(encSeen);
        }
    }

    // fingerprint of folders, indexes and tag type lists; changes when BooruFetch downloads something
    static string Stamp()
    {
        var sb = new StringBuilder();
        foreach (var p in watch)
        {
            try { sb.Append(File.GetLastWriteTimeUtc(p).Ticks); } catch { sb.Append('x'); }
            sb.Append(';');
        }
        foreach (var r in BBSettings.AllRoots) { try { sb.Append(Directory.GetDirectories(r).Length).Append(';'); } catch { } }
        return sb.ToString();
    }
    public static bool Changed()
    {
        if (Json == null) return false;
        try { return Stamp() != stamp; } catch { return false; }
    }
}

// ------------------------------------------------------------------ phone & other devices: certificate, firewall, network listener
public static class BBShare
{
    public static string CertDir, ScriptPath;
    public static X509Certificate2 Cert = null;
    public static volatile bool On = false;
    static TcpListener lan = null;
    static readonly object L = new object();
    public static string RuleName { get { return "BooruWare phone access (TCP " + BBSettings.SharePort + ")"; } }
    static string OldRuleName { get { return "BooruBrowser phone access (TCP " + BBSettings.SharePort + ")"; } }      // made by BooruBrowser; still counts

    static bool IsPrivate(IPAddress a)
    {
        byte[] b = a.GetAddressBytes();
        if (b.Length != 4) return false;
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
    }

    // this PC's addresses on home networks; the ones with a router (gateway) first
    static readonly string[] VpnWords = new string[] { "vpn", "tap-", "tap adapter", "tap-windows", "wireguard", "wintun", "openvpn", "nordlynx", "nord", "proton",
        "mullvad", "surfshark", "expressvpn", "cyberghost", "pia ", "private internet", "windscribe", "hotspot shield", "anyconnect", "fortinet", "forticlient",
        "pangp", "globalprotect", "tailscale", "zerotier", "hamachi", "radmin", "softether", "cloudflare warp", "warp" };

    // this PC's addresses on home networks: real Wi-Fi/Ethernet with a router first, VPN adapters last
    public static List<string> LocalIPs()
    {
        var best = new List<string>(); var rest = new List<string>(); var vpn = new List<string>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                var props = ni.GetIPProperties();
                bool gw = false;
                foreach (var g in props.GatewayAddresses)
                    if (g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)) gw = true;
                string desc = (ni.Description + " " + ni.Name).ToLowerInvariant();
                bool virt = desc.Contains("virtual") || desc.Contains("vethernet") || desc.Contains("hyper-v") || desc.Contains("vmware") || desc.Contains("virtualbox") || desc.Contains("wsl");
                bool isVpn = ni.NetworkInterfaceType == NetworkInterfaceType.Ppp;
                foreach (var w in VpnWords) if (desc.Contains(w)) isVpn = true;
                bool physical = ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 || ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet
                                || ni.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet || ni.NetworkInterfaceType == NetworkInterfaceType.FastEthernetT;
                foreach (var ua in props.UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork || !IsPrivate(ua.Address)) continue;
                    string ip = ua.Address.ToString();
                    if (isVpn) { if (!vpn.Contains(ip)) vpn.Add(ip); }
                    else if (gw && !virt && physical) { if (!best.Contains(ip)) best.Add(ip); }
                    else if (!rest.Contains(ip)) rest.Add(ip);
                }
            }
        }
        catch (Exception e) { BBLog.Write("Could not list network addresses: " + e.Message); }
        foreach (var r in rest) if (!best.Contains(r)) best.Add(r);
        foreach (var r in vpn) if (!best.Contains(r)) best.Add(r);
        return best;
    }

    // the PC's address changed (VPN on/off, other network): make a matching certificate
    public static void RefreshIfNeeded()
    {
        if (!BBSettings.ShareHttps) return;
        if (!On) return;
        lock (L)
        {
            if (!On) return;
            var ips = LocalIPs();
            if (ips.Count == 0) return;
            string ipsF = Path.Combine(CertDir, "server.ips");
            string have = "";
            try { have = File.ReadAllText(ipsF).Trim(); } catch { }
            if (have == string.Join(",", ips.ToArray())) return;
            string err;
            if (!EnsureCert(ips, out err)) BBLog.Write("Could not renew certificate: " + err);
        }
    }

    public static List<string> Urls()
    {
        var list = new List<string>();
        foreach (var ip in LocalIPs()) list.Add((BBSettings.ShareHttps ? "https://" : "http://") + ip + ":" + BBSettings.SharePort);
        return list;
    }

    static int Run(string file, string args, int timeoutMs, out string output)
    {
        output = "";
        var psi = new ProcessStartInfo(file, args);
        psi.UseShellExecute = false; psi.CreateNoWindow = true;
        psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
        using (var p = Process.Start(psi))
        {
            var errTask = p.StandardError.ReadToEndAsync();
            string o = p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } output = o + " (timed out)"; return -1; }
            output = o + errTask.Result;
            return p.ExitCode;
        }
    }

    // makes (or re-uses) BooruWare's own certificate for the current network addresses
    public static bool EnsureCert(List<string> ips, out string error)
    {
        error = "";
        Directory.CreateDirectory(CertDir);
        string pfx = Path.Combine(CertDir, "server.pfx"), pwdF = Path.Combine(CertDir, "server.pwd"), ipsF = Path.Combine(CertDir, "server.ips");
        string wanted = string.Join(",", ips.ToArray());
        bool fresh = File.Exists(pfx) && File.Exists(pwdF) && File.Exists(ipsF) && File.ReadAllText(ipsF).Trim() == wanted;
        if (fresh)
        {
            try
            {
                var c = new X509Certificate2(pfx, File.ReadAllText(pwdF).Trim(), X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);
                if (c.HasPrivateKey && c.NotAfter > DateTime.Now.AddDays(14)) { Cert = c; return true; }
            }
            catch (Exception e) { BBLog.Write("Certificate could not be loaded, making a new one: " + e.Message); }
        }
        BBLog.Write("Making certificate for " + wanted);
        string outp;
        int code = Run("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + ScriptPath + "\" -OutDir \"" + CertDir + "\" -IPs \"" + wanted + "\"", 120000, out outp);
        if (code != 0 || !File.Exists(pfx) || !File.Exists(ipsF) || File.ReadAllText(ipsF).Trim() != wanted)
        {
            error = "Could not make the security certificate. " + outp.Trim();
            BBLog.Write(error);
            return false;
        }
        try
        {
            Cert = new X509Certificate2(pfx, File.ReadAllText(pwdF).Trim(), X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);
            return Cert.HasPrivateKey;
        }
        catch (Exception e) { error = "Could not load the security certificate: " + e.Message; BBLog.Write(error); return false; }
    }

    public static bool FirewallRuleExists()
    {
        try { string o; return Run("netsh.exe", "advfirewall firewall show rule name=\"" + RuleName + "\"", 15000, out o) == 0 || Run("netsh.exe", "advfirewall firewall show rule name=\"" + OldRuleName + "\"", 15000, out o) == 0; }
        catch { return false; }
    }

    // asks Windows (administrator prompt) to let other devices on PRIVATE networks reach the sharing port
    static bool AddFirewallRule(out string error)
    {
        error = "";
        try
        {
            var psi = new ProcessStartInfo("netsh.exe", "advfirewall firewall add rule name=\"" + RuleName + "\" dir=in action=allow protocol=TCP localport=" + BBSettings.SharePort + " profile=private");
            psi.UseShellExecute = true; psi.Verb = "runas"; psi.WindowStyle = ProcessWindowStyle.Hidden;
            using (var p = Process.Start(psi)) { p.WaitForExit(120000); }
        }
        catch (Win32Exception) { error = "Windows permission was not given, so other devices can't connect yet. Turn it on again and press Yes when Windows asks."; return false; }
        catch (Exception e) { error = "Could not add the firewall rule: " + e.Message; return false; }
        if (!FirewallRuleExists()) { error = "The firewall rule could not be added."; return false; }
        return true;
    }

    public static bool Enable(bool askWindows, out string error)
    {
        lock (L)
        {
            error = "";
            if (!BBAuth.HasPassword) { error = "Set a password first."; return false; }
            var ips = LocalIPs();
            if (ips.Count == 0) { error = "This PC doesn't seem to be connected to a home network."; return false; }
            if (BBSettings.ShareHttps && !EnsureCert(ips, out error)) return false;
            StopListener();
            int got;
            lan = BBServer.Listen(IPAddress.Any, BBSettings.SharePort, BBSettings.Port, out got, out error);
            if (lan == null) { error = "Could not open a port for phone access: " + error; BBLog.Write(error); return false; }
            if (got != BBSettings.SharePort) { BBLog.Write("Port " + BBSettings.SharePort + " is blocked on this PC; phone access uses port " + got); BBSettings.SharePort = got; BBSettings.Save(); }
            if (!FirewallRuleExists())
            {
                if (!askWindows) { error = "Firewall rule missing; turn phone access on again in Settings."; BBLog.Write(error); }
                else if (!AddFirewallRule(out error)) { StopListener(); return false; }
            }
            BBServer.StartAccepting(lan, true);
            On = true;
            if (!BBSettings.Share) { BBSettings.Share = true; BBSettings.Save(); }
            BBLog.Write("Phone access ON: " + string.Join("  ", Urls().ToArray()));
            return true;
        }
    }

    static void StopListener()
    {
        if (lan != null) { try { lan.Stop(); } catch { } lan = null; }
    }
    public static void Disable()
    {
        lock (L)
        {
            On = false;
            StopListener();
            if (BBSettings.Share) { BBSettings.Share = false; BBSettings.Save(); }
            BBLog.Write("Phone access OFF");
        }
    }
    public static void StopForExit() { lock (L) { On = false; StopListener(); } }

    // ---- for the BooruWare phone app: who this PC is, and the code to check when pairing
    static string serverId = null;
    public static string ServerId()
    {
        if (serverId != null) return serverId;
        lock (L)
        {
            if (serverId != null) return serverId;
            string f = Path.Combine(Path.GetDirectoryName(CertDir), "server-id.txt");
            try { if (System.IO.File.Exists(f)) serverId = System.IO.File.ReadAllText(f).Trim(); } catch { }
            if (string.IsNullOrEmpty(serverId) || serverId.Length < 8)
            {
                serverId = Guid.NewGuid().ToString("N");
                try { System.IO.File.WriteAllText(f, serverId); } catch { }
            }
            return serverId;
        }
    }
    static string caFp = null;
    static DateTime caFpAt = DateTime.MinValue;
    // SHA-256 of BooruWare's own certificate authority (the phone app trusts only certificates it signed)
    public static string CaFingerprint()
    {
        try
        {
            string f = Path.Combine(CertDir, "BooruWare-CA.cer");
            if (!System.IO.File.Exists(f)) return "";
            DateTime t = System.IO.File.GetLastWriteTimeUtc(f);
            if (caFp != null && t == caFpAt) return caFp;
            using (var sh = SHA256.Create())
            {
                byte[] h = sh.ComputeHash(System.IO.File.ReadAllBytes(f));
                var sb = new StringBuilder();
                foreach (byte b in h) sb.Append(b.ToString("X2"));
                caFp = sb.ToString(); caFpAt = t;
            }
            return caFp;
        }
        catch { return ""; }
    }
    // six digits made from the fingerprint; the phone app shows the same code, so you can check it's really your PC
    public static string PairCode()
    {
        string fp = CaFingerprint();
        if (fp.Length < 8) return "";
        string s = (Convert.ToInt64(fp.Substring(0, 8), 16) % 1000000).ToString("D6");
        return s.Substring(0, 3) + " " + s.Substring(3);
    }
}

// ------------------------------------------------------------------ addons
// Each addon is a folder in "addons" with an addon.json (name, version, author, description, script, style).
// Addons are off until switched on in Settings > Addons. Their own files (like narrator audio)
// live in data\addons\<id>\ so updates never touch them.
public static class BBAddons
{
    public static string Dir, DataDir, StateFile;
    static readonly object L = new object();
    static readonly Dictionary<string, bool> enabled = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
    public static readonly Regex IdRx = new Regex(@"^[a-z0-9][a-z0-9_\-]{0,40}$", RegexOptions.IgnoreCase);

    public static void Load()
    {
        if (!File.Exists(StateFile)) return;
        try
        {
            var d = BBJson.Parse(File.ReadAllText(StateFile, Encoding.UTF8));
            object e; if (d.TryGetValue("enabled", out e))
            {
                var ed = e as Dictionary<string, object>;
                if (ed != null) foreach (var kv in ed) enabled[kv.Key] = kv.Value is bool && (bool)kv.Value;
            }
        }
        catch (Exception ex) { BBLog.Write("Could not read addons.json: " + ex.Message); }
    }
    public static void SetEnabled(string id, bool on)
    {
        lock (L)
        {
            enabled[id] = on;
            var d = new Dictionary<string, object>(); var ed = new Dictionary<string, object>();
            foreach (var kv in enabled) ed[kv.Key] = kv.Value;
            d["enabled"] = ed;
            File.WriteAllText(StateFile, BBJson.Ser(d), new UTF8Encoding(false));
        }
        BBLog.Write("Addon " + id + (on ? " enabled" : " disabled"));
    }
    public static bool IsEnabled(string id) { lock (L) { bool v; return enabled.TryGetValue(id, out v) && v; } }

    public static List<object> List()
    {
        var list = new List<object>();
        if (!Directory.Exists(Dir)) return list;
        foreach (var dir in Directory.GetDirectories(Dir))
        {
            string id = Path.GetFileName(dir);
            if (!IdRx.IsMatch(id)) continue;
            string man = Path.Combine(dir, "addon.json");
            if (!File.Exists(man)) continue;
            var m = BBJson.Parse(File.ReadAllText(man, Encoding.UTF8));
            var d = new Dictionary<string, object>();
            d["id"] = id;
            d["name"] = BBJson.Str(m, "name").Length > 0 ? BBJson.Str(m, "name") : id;
            d["version"] = BBJson.Str(m, "version");
            d["author"] = BBJson.Str(m, "author");
            d["description"] = BBJson.Str(m, "description");
            d["script"] = BBJson.Str(m, "script").Length > 0 ? BBJson.Str(m, "script") : "main.js";
            d["style"] = BBJson.Str(m, "style");
            d["enabled"] = IsEnabled(id);
            list.Add(d);
        }
        return list;
    }

    // a path inside a base folder; null if it tries to leave it
    public static string Inside(string baseDir, string rel)
    {
        if (rel == null) rel = "";
        foreach (var seg in rel.Split('/', '\\')) if (seg == "..") return null;
        string b = Path.GetFullPath(baseDir).TrimEnd('\\') + "\\";
        string full;
        try { full = Path.GetFullPath(Path.Combine(b, rel.Replace('/', '\\'))); } catch { return null; }
        if (!(full + "\\").StartsWith(b, StringComparison.OrdinalIgnoreCase)) return null;
        return full;
    }
    public static string UserDir(string id) { return Path.Combine(DataDir, id); }

    // extra folders an addon reads from (chosen on the PC, e.g. Goon Controller's pack folders); only read, never changed
    static string ExtFile(string id) { return Path.Combine(DataDir, id + ".folders.json"); }
    public static List<string> ExtFolders(string id)
    {
        var l = new List<string>();
        try
        {
            string f = ExtFile(id);
            if (File.Exists(f))
                foreach (var o in BBJson.List(BBJson.Parse(File.ReadAllText(f, Encoding.UTF8)), "folders"))
                {
                    string s = o as string;
                    if (!string.IsNullOrEmpty(s)) l.Add(s);
                }
        }
        catch (Exception e) { BBLog.Write("Could not read the folders of addon " + id + ": " + e.Message); }
        return l;
    }
    public static void SetExtFolders(string id, List<string> list)
    {
        lock (L)
        {
            var d = new Dictionary<string, object>();
            d["folders"] = list;
            Directory.CreateDirectory(DataDir);
            File.WriteAllText(ExtFile(id), BBJson.Ser(d), new UTF8Encoding(false));
        }
        BBLog.Write("Addon " + id + " folders: " + (list.Count == 0 ? "(none)" : string.Join(" | ", list.ToArray())));
    }
    public static string ExtFolder(string id, string i)
    {
        int n;
        if (!int.TryParse(i, out n)) return null;
        var l = ExtFolders(id);
        return n >= 0 && n < l.Count ? l[n] : null;
    }
    public static List<object> ExtFiles(string root)
    {
        var list = new List<object>();
        if (root != null && Directory.Exists(root)) Walk(root, root, 0, list);
        return list;
    }

    public static List<object> Files(string id, string sub)
    {
        var list = new List<object>();
        string baseDir = UserDir(id);
        string start = Inside(baseDir, sub);
        if (start == null) return list;
        Directory.CreateDirectory(start);
        Walk(baseDir, start, 0, list);
        return list;
    }
    static void Walk(string baseDir, string dir, int depth, List<object> list)
    {
        if (depth > 4 || list.Count > 20000) return;
        try
        {
            foreach (var f in Directory.GetFiles(dir))
            {
                var d = new Dictionary<string, object>();
                d["p"] = f.Substring(Path.GetFullPath(baseDir).TrimEnd('\\').Length + 1).Replace('\\', '/');
                d["name"] = Path.GetFileName(f);
                try { d["size"] = new FileInfo(f).Length; } catch { d["size"] = 0; }
                list.Add(d);
            }
            foreach (var sd in Directory.GetDirectories(dir)) Walk(baseDir, sd, depth + 1, list);
        }
        catch { }
    }
}

// ------------------------------------------------------------------ minimal HTTP/1.1
public class BBReq
{
    public string Method = "", Target = "", Path = "", Version = "";
    public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Q = new Dictionary<string, string>();
    public byte[] Body = new byte[0];
    public string Ip = "";
    public bool Local, Https;
    public BBSession Session;

    public string Header(string n) { string v; return Headers.TryGetValue(n, out v) ? v : null; }
    public string Query(string n) { string v; return Q.TryGetValue(n, out v) ? v : ""; }
    public string Cookie(string name)
    {
        string c = Header("Cookie"); if (c == null) return null;
        foreach (var part in c.Split(';'))
        {
            int i = part.IndexOf('='); if (i < 0) continue;
            if (part.Substring(0, i).Trim() == name) return part.Substring(i + 1).Trim();
        }
        return null;
    }
    public string BodyText { get { return Encoding.UTF8.GetString(Body); } }
    public Dictionary<string, object> BodyJson { get { return BBJson.Parse(BodyText); } }
}

public class BBConn
{
    readonly Stream s;
    readonly byte[] buf = new byte[65536];
    int pos = 0, len = 0;
    public BBConn(Stream s) { this.s = s; }

    int FindHeaderEnd()
    {
        for (int i = pos; i + 3 < len; i++)
            if (buf[i] == 13 && buf[i + 1] == 10 && buf[i + 2] == 13 && buf[i + 3] == 10) return i;
        return -1;
    }
    bool Fill()
    {
        if (pos == len) { pos = 0; len = 0; }
        if (len == buf.Length)
        {
            if (pos == 0) return false;   // header too large
            Buffer.BlockCopy(buf, pos, buf, 0, len - pos); len -= pos; pos = 0;
        }
        int n = s.Read(buf, len, buf.Length - len);
        if (n <= 0) return false;
        len += n;
        return true;
    }

    public BBReq Read()
    {
        int end;
        while ((end = FindHeaderEnd()) < 0) { if (!Fill()) return null; }
        string head = Encoding.UTF8.GetString(buf, pos, end - pos);
        pos = end + 4;
        string[] lines = head.Split(new string[] { "\r\n" }, StringSplitOptions.None);
        string[] first = lines[0].Split(' ');
        if (first.Length < 3) return null;
        var q = new BBReq();
        q.Method = first[0].ToUpperInvariant(); q.Target = first[1]; q.Version = first[2];
        for (int i = 1; i < lines.Length; i++)
        {
            int c = lines[i].IndexOf(':'); if (c <= 0) continue;
            q.Headers[lines[i].Substring(0, c).Trim()] = lines[i].Substring(c + 1).Trim();
        }
        int cl = 0;
        string cls = q.Header("Content-Length");
        if (cls != null && (!int.TryParse(cls, out cl) || cl < 0 || cl > 64 * 1024 * 1024)) return null;
        q.Body = new byte[cl];
        int got = 0;
        while (got < cl)
        {
            if (pos < len)
            {
                int take = Math.Min(len - pos, cl - got);
                Buffer.BlockCopy(buf, pos, q.Body, got, take); pos += take; got += take;
            }
            else
            {
                pos = 0; len = 0;
                int n = s.Read(buf, 0, buf.Length);
                if (n <= 0) return null;
                len = n;
            }
        }
        string target = q.Target;
        int qi = target.IndexOf('?');
        string path = qi >= 0 ? target.Substring(0, qi) : target;
        try { q.Path = Uri.UnescapeDataString(path); } catch { q.Path = path; }
        if (qi >= 0)
        {
            foreach (var pair in target.Substring(qi + 1).Split('&'))
            {
                if (pair.Length == 0) continue;
                int e = pair.IndexOf('=');
                string k = e >= 0 ? pair.Substring(0, e) : pair, v = e >= 0 ? pair.Substring(e + 1) : "";
                try { k = Uri.UnescapeDataString(k.Replace('+', ' ')); v = Uri.UnescapeDataString(v.Replace('+', ' ')); } catch { }
                q.Q[k] = v;
            }
        }
        return q;
    }
}

public class BBRes
{
    readonly Stream s;
    readonly BBReq q;
    public bool Sent = false;
    public bool KeepAlive = true;
    public List<string> Extra = new List<string>();

    public BBRes(Stream s, BBReq q)
    {
        this.s = s; this.q = q;
        string conn = q.Header("Connection");
        if ((conn != null && conn.ToLowerInvariant().Contains("close")) || q.Version == "HTTP/1.0") KeepAlive = false;
    }

    static string Reason(int code)
    {
        switch (code)
        {
            case 200: return "OK"; case 206: return "Partial Content"; case 302: return "Found"; case 304: return "Not Modified";
            case 400: return "Bad Request"; case 401: return "Unauthorized"; case 403: return "Forbidden"; case 404: return "Not Found";
            case 301: return "Moved Permanently"; case 416: return "Range Not Satisfiable"; case 429: return "Too Many Requests"; default: return code >= 500 ? "Server Error" : "OK";
        }
    }

    void Head(int status, string type, long length, string cache)
    {
        var sb = new StringBuilder();
        sb.Append("HTTP/1.1 ").Append(status).Append(' ').Append(Reason(status)).Append("\r\n");
        if (type != null) sb.Append("Content-Type: ").Append(type).Append("\r\n");
        sb.Append("Content-Length: ").Append(length).Append("\r\n");
        sb.Append("Cache-Control: ").Append(cache ?? "no-store").Append("\r\n");
        sb.Append("X-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nX-Frame-Options: DENY\r\n");
        foreach (var h in Extra) sb.Append(h).Append("\r\n");
        sb.Append(KeepAlive ? "Connection: keep-alive\r\nKeep-Alive: timeout=120\r\n" : "Connection: close\r\n");
        sb.Append("\r\n");
        byte[] b = Encoding.UTF8.GetBytes(sb.ToString());
        s.Write(b, 0, b.Length);
        Sent = true;
    }

    public void Bytes(int status, string type, byte[] body, string cache)
    {
        Head(status, type, body.Length, cache);
        if (q.Method != "HEAD" && body.Length > 0) s.Write(body, 0, body.Length);
        s.Flush();
    }
    public void Text(int status, string text) { Bytes(status, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(text), null); }
    public void Json(string json) { Json(200, json); }
    public void Json(int status, string json) { Bytes(status, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json), null); }
    public void Obj(Dictionary<string, object> d) { Json(BBJson.Ser(d)); }
    public void Redirect(string location) { Extra.Add("Location: " + location); Bytes(302, "text/plain", new byte[0], null); }

    public void File(string path, string type, string cache)
    {
        using (Stream fs = BBVault.OpenRead(path))
        {
            long len = fs.Length, start = 0, end = len - 1;
            Extra.Add("Accept-Ranges: bytes");
            int status = 200;
            string range = q.Header("Range");
            var m = range == null ? null : Regex.Match(range, @"^bytes=(\d*)-(\d*)$");
            if (m != null && m.Success)
            {
                string a = m.Groups[1].Value, b = m.Groups[2].Value;
                if (a.Length > 0) { start = long.Parse(a); if (b.Length > 0) end = long.Parse(b); }
                else if (b.Length > 0) start = Math.Max(0, len - long.Parse(b));
                if (end >= len) end = len - 1;
                if (len == 0 || start > end)
                {
                    Extra.Add("Content-Range: bytes */" + len);
                    Bytes(416, type, new byte[0], cache);
                    return;
                }
                status = 206;
                Extra.Add("Content-Range: bytes " + start + "-" + end + "/" + len);
            }
            long count = Math.Max(0, end - start + 1);
            Head(status, type, count, cache);
            if (q.Method == "HEAD" || count == 0) { s.Flush(); return; }
            fs.Seek(start, SeekOrigin.Begin);
            byte[] buf = new byte[65536];
            long left = count;
            while (left > 0)
            {
                int n = fs.Read(buf, 0, (int)Math.Min(buf.Length, left));
                if (n <= 0) break;
                s.Write(buf, 0, n);
                left -= n;
            }
            s.Flush();
        }
    }
}

// ------------------------------------------------------------------ the server
public static class BBServer
{
    public static string AppDir, WebDir, DataDir;
    static string userDataFile;
    static volatile bool running = false;
    static readonly List<TcpListener> local = new List<TcpListener>();
    static int conns = 0;

    public static bool ShareOn { get { return BBShare.On; } }
    public static string LocalUrl { get { return "http://localhost:" + BBSettings.Port + "/"; } }

    static readonly HashSet<string> PublicFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "login.html", "style.css", "icon.svg", "icon.ico", "favicon.ico" };

    public static void Start(string appDir)
    {
        AppDir = appDir;
        BBUpdate.AppDir = appDir;
        WebDir = Path.Combine(appDir, "web");
        DataDir = Path.Combine(appDir, "data");
        Directory.CreateDirectory(DataDir);
        BBLog.File = Path.Combine(DataDir, "log.txt");
        BBSettings.File = Path.Combine(DataDir, "settings.json");
        BBAuth.File = Path.Combine(DataDir, "auth.json");
        BBThumbs.Dir = Path.Combine(DataDir, "thumbs");
        BBThumbMaker.PreviewDir = Path.Combine(DataDir, "previews");
        BBShare.CertDir = Path.Combine(DataDir, "cert");
        BBShare.ScriptPath = Path.Combine(appDir, "engine", "certs.ps1");
        BBAddons.Dir = Path.Combine(appDir, "addons");
        BBAddons.DataDir = Path.Combine(DataDir, "addons");
        BBAddons.StateFile = Path.Combine(DataDir, "addons.json");
        BBCensor.Dir = BBAddons.UserDir(BBCensor.Id);
        Directory.CreateDirectory(BBAddons.DataDir);
        BBAddons.Load();
        userDataFile = Path.Combine(DataDir, "library.json");
        Directory.CreateDirectory(BBThumbs.Dir);

        BBSettings.Load();
        BBAuth.Load();
        BBVault.Load(DataDir);
        BBVault.ThumbsDir = BBThumbs.Dir;
        BBVault.PreviewsDir = BBThumbMaker.PreviewDir;
        BBVault.FetchCacheDir = Path.Combine(DataDir, "cache", "preview");
        BBVault.NameCacheFile = Path.Combine(DataDir, "cache", "names.bwn");
        BBVault.UserTextFiles = new string[] { userDataFile, userDataFile + ".bak", Path.Combine(DataDir, "fetch-skips.json") };
        try { string vt = Path.Combine(DataDir, "cache", "tmp"); if (Directory.Exists(vt)) foreach (var f in Directory.GetFiles(vt)) System.IO.File.Delete(f); } catch { }
        // ffmpeg (optional, for video thumbnails Windows can't make): ffmpeg.exe in the BooruWare folder, or on the PATH
        if (System.IO.File.Exists(Path.Combine(appDir, "ffmpeg.exe"))) BBThumbMaker.Ffmpeg = Path.Combine(appDir, "ffmpeg.exe");
        else try
        {
            foreach (var p in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                if (p.Trim().Length == 0) continue;
                string f = Path.Combine(p.Trim(), "ffmpeg.exe");
                if (System.IO.File.Exists(f)) { BBThumbMaker.Ffmpeg = f; break; }
            }
        }
        catch { }

        running = true;
        int port; string why;
        var l4 = Listen(IPAddress.Loopback, BBSettings.Port, BBSettings.SharePort, out port, out why);
        if (l4 == null) throw new Exception(why);
        if (port != BBSettings.Port)
        {
            BBLog.Write("Port " + BBSettings.Port + " is blocked on this PC (" + why + "); using port " + port);
            BBSettings.Port = port; BBSettings.Save();
        }
        local.Add(l4);
        StartAccepting(l4, false);
        try { var l6 = new TcpListener(IPAddress.IPv6Loopback, BBSettings.Port); l6.Start(); local.Add(l6); StartAccepting(l6, false); } catch { }
        // a newer copy of BooruWare can ask this one to close or show its window (see BooruWare.ps1)
        try { System.IO.File.WriteAllText(Path.Combine(DataDir, "instance.token"), InstanceToken); } catch { }

        BBThumbs.Start(2);
        var scan = new Thread(() => { try { if (BBSettings.AllRoots.Length > 0) BBLibrary.Build(); } catch (Exception e) { BBLog.Write("Scan failed: " + e.Message); } });
        scan.IsBackground = true; scan.Start();

        if (BBSettings.Share)
        {
            var sh = new Thread(() => { string err; if (!BBShare.Enable(false, out err)) BBLog.Write("Phone access could not start: " + err); });
            sh.IsBackground = true; sh.Start();
        }
        BBFetch.Init(appDir, DataDir);
        BBLog.Write("BooruWare running at " + LocalUrl);
    }

    // "restart", "quit" or "show": the tray app (BooruWare.ps1) checks this and does it
    public static volatile string Pending = "";
    public static string Build = "";                       // which engine build runs (set by BooruWare.ps1)
    public static readonly string InstanceToken = Guid.NewGuid().ToString("N");

    // opens a port: the wanted one, else the next free ones, else any port Windows allows
    public static TcpListener Listen(IPAddress ip, int want, int avoid, out int got, out string firstError)
    {
        firstError = "";
        var tries = new List<int>();
        tries.Add(want);
        for (int i = 1; i <= 40; i++) if (want + i != avoid && want + i < 65535) tries.Add(want + i);
        tries.Add(18765); tries.Add(28765); tries.Add(38765); tries.Add(48765);
        tries.Add(0);                                          // 0 = Windows picks a free one
        foreach (int t in tries)
        {
            try
            {
                var l = new TcpListener(ip, t);
                l.Start();
                got = ((IPEndPoint)l.LocalEndpoint).Port;
                return l;
            }
            catch (Exception e) { if (firstError == "") firstError = e.Message; }
        }
        got = 0;
        return null;
    }

    public static void Stop()
    {
        running = false;
        BBShare.StopForExit();
        foreach (var l in local) { try { l.Stop(); } catch { } }
        local.Clear();
        BBFetch.StopAll();
        BBLog.Write("BooruWare closed");
    }

    public static void StartAccepting(TcpListener listener, bool lan)
    {
        var t = new Thread(() =>
        {
            while (running)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); }
                catch { if (!running || lan) break; Thread.Sleep(50); continue; }
                if (Interlocked.Increment(ref conns) > 300) { Interlocked.Decrement(ref conns); try { c.Close(); } catch { } continue; }
                var worker = new Thread(() => Serve(c, lan));
                worker.IsBackground = true;
                worker.Start();
            }
        });
        t.IsBackground = true;
        t.Start();
    }

    static void Serve(TcpClient c, bool lan)
    {
        try
        {
            c.NoDelay = true;
            c.ReceiveTimeout = 120000; c.SendTimeout = 120000;
            var ep = (IPEndPoint)c.Client.RemoteEndPoint;
            string ip = ep.Address.IsIPv4MappedToIPv6 ? ep.Address.MapToIPv4().ToString() : ep.Address.ToString();
            Stream s = c.GetStream();
            bool tls = false;
            if (lan)
            {
                if (!BBShare.On) return;
                // the same port takes encrypted (https) and plain (http) connections: a TLS hello starts with byte 0x16
                var first = new byte[1];
                if (c.Client.Receive(first, 0, 1, SocketFlags.Peek) < 1) return;
                tls = first[0] == 0x16;
                if (tls)
                {
                    if (BBShare.Cert == null) return;
                    var ssl = new SslStream(s, false);
                    ssl.AuthenticateAsServer(BBShare.Cert, false, SslProtocols.Tls12, false);
                    s = ssl;
                }
                else if (BBSettings.ShareHttps)
                {
                    // plain http while encryption is on: send the browser to the https address
                    var pc = new BBConn(s);
                    BBReq pq = pc.Read();
                    if (pq == null) return;
                    string host = pq.Header("host") ?? "";
                    var pr = new BBRes(s, pq);
                    pr.KeepAlive = false;
                    pr.Extra.Add("Location: https://" + host + "/");
                    pr.Text(301, "This BooruWare uses https://");
                    return;
                }
            }
            else if (!IPAddress.IsLoopback(ep.Address)) return;

            var conn = new BBConn(s);
            while (running)
            {
                if (lan && !BBShare.On) break;
                BBReq q = conn.Read();
                if (q == null) break;
                q.Ip = ip; q.Local = !lan; q.Https = tls;
                var r = new BBRes(s, q);
                try { Route(q, r); }
                catch (IOException) { throw; }
                catch (Exception e)
                {
                    BBLog.Write("Error on " + q.Method + " " + q.Path + ": " + e.Message);
                    if (!r.Sent) { r.KeepAlive = false; r.Text(500, "error"); }
                }
                if (!r.Sent) r.Text(404, "not found");
                if (!r.KeepAlive) break;
            }
        }
        catch { }
        finally
        {
            try { c.Close(); } catch { }
            Interlocked.Decrement(ref conns);
        }
    }

    // ---------------------------------------------------------------- helpers
    static string Mime(string path)
    {
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".html": return "text/html; charset=utf-8";
            case ".js": return "text/javascript; charset=utf-8";
            case ".css": return "text/css; charset=utf-8";
            case ".svg": return "image/svg+xml";
            case ".ico": return "image/x-icon";
            case ".json": return "application/json; charset=utf-8";
            case ".jpg": case ".jpeg": case ".jfif": return "image/jpeg";
            case ".png": return "image/png";
            case ".gif": return "image/gif";
            case ".webp": return "image/webp";
            case ".bmp": return "image/bmp";
            case ".avif": return "image/avif";
            case ".tif": case ".tiff": return "image/tiff";
            case ".mp4": case ".m4v": return "video/mp4";
            case ".webm": return "video/webm";
            case ".wasm": return "application/wasm";
            case ".mov": return "video/quicktime";
            case ".mkv": return "video/x-matroska";
            case ".avi": return "video/x-msvideo";
            case ".wmv": return "video/x-ms-wmv";
            case ".mp3": return "audio/mpeg";
            case ".ogg": case ".oga": case ".opus": return "audio/ogg";
            case ".wav": return "audio/wav";
            case ".m4a": return "audio/mp4";
            case ".flac": return "audio/flac";
            case ".aac": return "audio/aac";
            case ".txt": return "text/plain; charset=utf-8";
            default: return "application/octet-stream";
        }
    }

    // the file's own (readable) path, as the library knows it, without looking up its locked name
    static string PlainMedia(string r, string p)
    {
        int ri;
        string[] all = BBSettings.AllRoots;
        if (!int.TryParse(r, out ri) || ri < 0 || ri >= all.Length || string.IsNullOrEmpty(p)) return "";
        try { return Path.GetFullPath(Path.Combine(Path.GetFullPath(all[ri]).TrimEnd('\\') + "\\", p)); } catch { return ""; }
    }
    static string ResolveMedia(string r, string p)
    {
        int ri;
        string[] all = BBSettings.AllRoots;
        if (!int.TryParse(r, out ri) || ri < 0 || ri >= all.Length || string.IsNullOrEmpty(p)) return null;
        string root = Path.GetFullPath(all[ri]).TrimEnd('\\') + "\\";
        string full;
        try { full = Path.GetFullPath(Path.Combine(root, p)); } catch { return null; }
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return null;
        if (!System.IO.File.Exists(full)) full = BBVault.Resolve(full);
        if (!System.IO.File.Exists(full)) return null;
        return full;
    }

    static string[] CleanFolders(List<object> raw, string[] notThese)
    {
        var list = new List<string>();
        foreach (var o in raw)
        {
            string fp;
            try { fp = Path.GetFullPath(Convert.ToString(o)).TrimEnd('\\'); if (fp.EndsWith(":")) fp += "\\"; } catch { continue; }
            if (!Directory.Exists(fp) || list.Contains(fp)) continue;
            if (notThese != null && Array.IndexOf(notThese, fp) >= 0) continue;
            list.Add(fp);
        }
        return list.ToArray();
    }

    static void SetCookie(BBRes r, BBReq q, string token, bool remember)
    {
        string c = "bb_s=" + token + "; Path=/; HttpOnly; SameSite=Strict";
        if (remember && BBSettings.RememberDays > 0) c += "; Max-Age=" + (BBSettings.RememberDays * 86400L);
        if (q.Https) c += "; Secure";
        r.Extra.Add("Set-Cookie: " + c);
    }
    static void ClearCookie(BBRes r, BBReq q)
    {
        r.Extra.Add("Set-Cookie: bb_s=; Path=/; HttpOnly; SameSite=Strict; Max-Age=0" + (q.Https ? "; Secure" : ""));
    }

    static Dictionary<string, object> D(params object[] kv)
    {
        var d = new Dictionary<string, object>();
        for (int i = 0; i + 1 < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
        return d;
    }

    static Dictionary<string, object> ShareStatus()
    {
        return D("on", BBShare.On, "port", BBSettings.SharePort, "urls", BBShare.Urls(), "https", BBSettings.ShareHttps,
                 "caReady", System.IO.File.Exists(Path.Combine(BBShare.CertDir, "BooruWare-CA.cer")),
                 "pairCode", BBSettings.ShareHttps ? BBShare.PairCode() : "", "pcName", Environment.MachineName);
    }

    static void ServeStatic(BBReq q, BBRes r, string name)
    {
        if (name == "favicon.ico") name = "icon.ico";
        if (!Regex.IsMatch(name, @"^[A-Za-z0-9_\-\.]+$")) { r.Text(404, "not found"); return; }
        string f = Path.Combine(WebDir, name);
        if (!System.IO.File.Exists(f)) { r.Text(404, "not found"); return; }
        r.File(f, Mime(f), "no-cache");
    }

    // ---------------------------------------------------------------- routes
    static void Route(BBReq q, BBRes r)
    {
        string p = q.Path;
        bool post = q.Method == "POST";
        string name = p.TrimStart('/');

        // -------- open to everyone (no password needed)
        if (p == "/api/hello")
        {
            r.Obj(D("app", "BooruWare", "version", BBUpdate.AppVersion, "build", Build, "id", BBShare.ServerId(), "name", Environment.MachineName,
                    "https", BBSettings.ShareHttps, "ca", BBSettings.ShareHttps ? BBShare.CaFingerprint() : ""));
            return;
        }
        if (p == "/api/instance/quit" && post && q.Local)
        {
            if (q.Header("x-token") == InstanceToken) { r.Json("{\"ok\":true}"); Pending = "quit"; }
            else r.Json(403, "{}");
            return;
        }
        if (p == "/api/instance/show" && post && q.Local)
        {
            if (q.Header("x-token") == InstanceToken) { r.Json("{\"ok\":true}"); Pending = "show"; }
            else r.Json(403, "{}");
            return;
        }
        if (PublicFiles.Contains(name)) { ServeStatic(q, r, name); return; }
        if (p == "/BooruWare-CA.cer")
        {
            string ca = Path.Combine(BBShare.CertDir, "BooruWare-CA.cer");
            if (!System.IO.File.Exists(ca)) { r.Text(404, "not found"); return; }
            r.Extra.Add("Content-Disposition: attachment; filename=\"BooruWare-CA.cer\"");
            r.File(ca, "application/x-x509-ca-cert", "no-store");
            return;
        }
        if (post && q.Header("X-BB") != "1") { r.Json(403, "{\"error\":\"forbidden\"}"); return; }   // blocks requests made by other websites

        if (p == "/api/auth/status")
        {
            var s = BBAuth.Validate(q.Cookie("bb_s"));
            r.Obj(D("hasPassword", BBAuth.HasPassword, "signedIn", s != null, "local", q.Local, "https", q.Https, "lock", BBAuth.LockSeconds(q.Ip),
                    "encrypted", BBVault.Enabled, "recovery", BBVault.Exists, "rememberDays", BBSettings.RememberDays));
            return;
        }
        if (p == "/api/auth/setup" && post)
        {
            if (BBAuth.HasPassword || !q.Local) { r.Json(403, "{\"ok\":false,\"error\":\"A password can only be created on the PC itself.\"}"); return; }
            // encrypted downloads but no password (auth.json was removed): only the recovery key can open them
            if (BBVault.Enabled) { r.Obj(D("ok", false, "error", "Your downloads are encrypted. Use your recovery key to set a new password.", "useRecovery", true)); return; }
            var b = q.BodyJson;
            string pw = BBJson.Str(b, "password");
            if (pw.Length < 4) { r.Json("{\"ok\":false,\"error\":\"Use at least 4 characters.\"}"); return; }
            BBAuth.SetPassword(pw);
            if (!BBVault.Exists) BBVault.Create(pw);          // an existing recovery key is never replaced by itself
            bool remember = BBJson.Bool(b, "remember");
            SetCookie(r, q, BBAuth.CreateSession(remember, BBAuth.DeviceName(q.Header("User-Agent")), q.Ip, q.Local), remember);
            BBLog.Write("Password created");
            r.Obj(D("ok", true, "recoveryKey", BBVault.Unlocked && !BBVault.Seen ? BBVault.RecoveryCode() : ""));
            return;
        }
        if (p == "/api/auth/login" && post)
        {
            var b = q.BodyJson;
            int lockS = BBAuth.LockSeconds(q.Ip);
            if (lockS > 0) { r.Obj(D("ok", false, "lock", lockS)); return; }
            string lpw = BBJson.Str(b, "password");
            if (!BBAuth.Check(lpw, q.Ip))
            {
                Thread.Sleep(600);
                r.Obj(D("ok", false, "lock", BBAuth.LockSeconds(q.Ip)));
                return;
            }
            // the password also opens the encryption key (and makes it, with a recovery key, the first time)
            bool wasLocked = !BBVault.Unlocked;
            if (!BBVault.Exists) BBVault.Create(lpw);
            else if (!BBVault.UnlockWithPassword(lpw))
            {
                if (BBVault.Enabled)
                {
                    BBLog.Write("The password is right, but it doesn't open the encryption key");
                    r.Obj(D("ok", false, "error", "This password doesn't open your encrypted downloads. Use your recovery key instead.", "useRecovery", true));
                    return;
                }
                // not encrypted: sign in anyway; the existing recovery key is kept (it still works on the sign-in page)
                BBLog.Write("The password doesn't open the encryption key; the recovery key is kept as it is");
            }
            if (wasLocked && BBVault.Enabled) { try { BBLibrary.Build(); } catch (Exception e) { BBLog.Write("Scan failed: " + e.Message); } }
            bool remember = BBJson.Bool(b, "remember");
            SetCookie(r, q, BBAuth.CreateSession(remember, BBAuth.DeviceName(q.Header("User-Agent")), q.Ip, q.Local), remember);
            r.Obj(D("ok", true, "recoveryKey", BBVault.Seen || !q.Local ? "" : BBVault.RecoveryCode()));
            return;
        }
        // forgot the password: the recovery key opens BooruWare and sets a new password
        if (p == "/api/auth/recover" && post)
        {
            var b = q.BodyJson;
            int lockS = BBAuth.LockSeconds(q.Ip);
            if (lockS > 0) { r.Obj(D("ok", false, "lock", lockS)); return; }
            string npw = BBJson.Str(b, "password");
            if (npw.Length < 4) { r.Obj(D("ok", false, "error", "Use at least 4 characters for the new password.")); return; }
            if (!BBVault.UnlockWithRecovery(BBJson.Str(b, "key")))
            {
                BBAuth.CountFail(q.Ip);
                Thread.Sleep(600);
                r.Obj(D("ok", false, "error", "That recovery key isn't right.", "lock", BBAuth.LockSeconds(q.Ip)));
                return;
            }
            BBAuth.SetPassword(npw);
            BBVault.Rewrap(npw);
            BBAuth.Revoke(null, null, true);
            BBLog.Write("Password reset with the recovery key; all devices signed out");
            if (BBVault.Enabled) { try { BBLibrary.Build(); } catch { } }
            bool remember = BBJson.Bool(b, "remember");
            SetCookie(r, q, BBAuth.CreateSession(remember, BBAuth.DeviceName(q.Header("User-Agent")), q.Ip, q.Local), remember);
            r.Obj(D("ok", true));
            return;
        }

        // -------- everything below needs a signed-in device
        q.Session = BBAuth.Validate(q.Cookie("bb_s"));
        if (q.Session == null)
        {
            if (p == "/" || p.EndsWith(".html")) r.Redirect("/login.html");
            else r.Json(401, "{\"error\":\"login\"}");
            return;
        }

        // the Censor addon (checking pictures and setting it up only works on the PC; the status everywhere)
        if (p.StartsWith("/api/censor/")) { BBCensor.Route(q, r); return; }
        // the Get Real addon's downloads: also only on the PC itself
        if (p.StartsWith("/api/getreal/"))
        {
            if (!q.Local) { r.Json(403, "{\"error\":\"Downloading only works on the PC itself.\"}"); return; }
            BBGetReal.Route(q, r);
            return;
        }
        // the CtrlEm addon: sending posts to people on CtrlEm (the API key never leaves the PC; only on the PC itself)
        if (p.StartsWith("/api/ctrlem/"))
        {
            if (!q.Local) { r.Json(403, "{\"error\":\"Sending to CtrlEm only works on the PC itself.\"}"); return; }
            BBCtrlEm.Route(q, r);
            return;
        }
        // downloading, accounts and importing: only on the PC itself, never from phones or other devices
        if (p.StartsWith("/api/fetch/"))
        {
            if (!q.Local) { r.Json(403, "{\"error\":\"Downloading only works on the PC itself.\"}"); return; }
            BBFetch.Route(q, r);
            return;
        }

        // addon code and files
        if (p.StartsWith("/addons/"))
        {
            string rest = p.Substring(8);
            int sl = rest.IndexOf('/');
            string aid = sl > 0 ? rest.Substring(0, sl) : "";
            if (!BBAddons.IdRx.IsMatch(aid) || !BBAddons.IsEnabled(aid)) { r.Text(404, "not found"); return; }
            string f = BBAddons.Inside(Path.Combine(BBAddons.Dir, aid), rest.Substring(sl + 1));
            if (f == null || !System.IO.File.Exists(f)) { r.Text(404, "not found"); return; }
            r.File(f, Mime(f), "no-cache");
            return;
        }
        if (p == "/addon-ext")
        {
            string aid = q.Query("id");
            if (!BBAddons.IdRx.IsMatch(aid) || !BBAddons.IsEnabled(aid)) { r.Text(404, "not found"); return; }
            string root = BBAddons.ExtFolder(aid, q.Query("i"));
            string f = root == null ? null : BBAddons.Inside(root, q.Query("p"));
            if (f == null || !System.IO.File.Exists(f)) { r.Text(404, "not found"); return; }
            r.File(f, Mime(f), "private, max-age=600");
            return;
        }
        if (p == "/addon-file")
        {
            string aid = q.Query("id");
            if (!BBAddons.IdRx.IsMatch(aid) || !BBAddons.IsEnabled(aid)) { r.Text(404, "not found"); return; }
            string f = BBAddons.Inside(BBAddons.UserDir(aid), q.Query("p"));
            if (f == null || !System.IO.File.Exists(f)) { r.Text(404, "not found"); return; }
            r.File(f, Mime(f), "private, max-age=600");
            return;
        }

        switch (p)
        {
            case "/api/addons":
                if (post)
                {
                    if (!q.Local) { r.Json(403, "{\"error\":\"Only on the PC itself.\"}"); return; }
                    var b = q.BodyJson;
                    string aid = BBJson.Str(b, "id");
                    if (!BBAddons.IdRx.IsMatch(aid)) { r.Json(400, "{}"); return; }
                    BBAddons.SetEnabled(aid, BBJson.Bool(b, "enabled"));
                }
                r.Obj(D("addons", BBAddons.List(), "local", q.Local));
                return;
            case "/api/addon/data":
                {
                    string aid = q.Query("id");
                    if (!BBAddons.IdRx.IsMatch(aid) || !BBAddons.IsEnabled(aid)) { r.Json(404, "{}"); return; }
                    string df = Path.Combine(BBAddons.DataDir, aid + ".json");
                    if (post)
                    {
                        string body = q.BodyText;
                        if (!body.TrimStart().StartsWith("{")) { r.Json(400, "{}"); return; }
                        lock (BBAddons.DataDir) System.IO.File.WriteAllText(df, body, new UTF8Encoding(false));
                        r.Json("{\"ok\":true}");
                        return;
                    }
                    r.Json(System.IO.File.Exists(df) ? System.IO.File.ReadAllText(df, Encoding.UTF8) : "{}");
                    return;
                }
            case "/api/addon/files":
                {
                    string aid = q.Query("id");
                    if (!BBAddons.IdRx.IsMatch(aid) || !BBAddons.IsEnabled(aid)) { r.Json(404, "{}"); return; }
                    r.Obj(D("files", BBAddons.Files(aid, q.Query("dir"))));
                    return;
                }
            case "/api/addon/folders":
                {
                    string aid = post ? BBJson.Str(q.BodyJson, "id") : q.Query("id");
                    if (!BBAddons.IdRx.IsMatch(aid) || !BBAddons.IsEnabled(aid)) { r.Json(404, "{}"); return; }
                    if (post)
                    {
                        if (!q.Local) { r.Json(403, "{\"error\":\"Only on the PC itself.\"}"); return; }
                        var keep = new List<string>();
                        foreach (var o in BBJson.List(q.BodyJson, "folders"))
                        {
                            string s = o as string;
                            if (string.IsNullOrEmpty(s)) continue;
                            try { s = Path.GetFullPath(s); } catch { continue; }
                            if (Directory.Exists(s) && !keep.Contains(s)) keep.Add(s);
                        }
                        BBAddons.SetExtFolders(aid, keep);
                    }
                    var fl = new List<object>();
                    foreach (var s in BBAddons.ExtFolders(aid))
                    {
                        string nm = Path.GetFileName(s.TrimEnd('\\'));
                        if (nm == "") nm = s;
                        // phones only see the folder's name, not where it is on the PC
                        fl.Add(D("path", q.Local ? s : nm, "name", nm, "exists", Directory.Exists(s)));
                    }
                    r.Obj(D("folders", fl));
                    return;
                }
            case "/api/addon/extfiles":
                {
                    string aid = q.Query("id");
                    if (!BBAddons.IdRx.IsMatch(aid) || !BBAddons.IsEnabled(aid)) { r.Json(404, "{}"); return; }
                    r.Obj(D("files", BBAddons.ExtFiles(BBAddons.ExtFolder(aid, q.Query("i")))));
                    return;
                }
            case "/api/addon/open":
                {
                    if (!post || !q.Local) { r.Json(403, "{}"); return; }
                    var b = q.BodyJson;
                    string aid = BBJson.Str(b, "id");
                    if (!BBAddons.IdRx.IsMatch(aid)) { r.Json(400, "{}"); return; }
                    string dir = BBAddons.Inside(BBAddons.UserDir(aid), BBJson.Str(b, "dir"));
                    if (dir == null) { r.Json(400, "{}"); return; }
                    Directory.CreateDirectory(dir);
                    Process.Start("explorer.exe", "\"" + dir + "\"");
                    r.Json("{\"ok\":true}");
                    return;
                }

            case "/api/auth/logout":
                if (!post) break;
                BBAuth.Logout(q.Cookie("bb_s")); ClearCookie(r, q);
                if (BBVault.Enabled && q.Local) BBVault.Lock();          // encrypted: "Lock" on the PC locks the downloads for every device
                r.Json("{\"ok\":true}"); return;
            case "/api/auth/change":
                {
                    if (!post) break;
                    var b = q.BodyJson;
                    if (BBAuth.LockSeconds(q.Ip) > 0 || !BBAuth.Check(BBJson.Str(b, "current"), q.Ip)) { Thread.Sleep(600); r.Json("{\"ok\":false,\"error\":\"The current password is wrong.\"}"); return; }
                    string next = BBJson.Str(b, "next");
                    if (next.Length < 4) { r.Json("{\"ok\":false,\"error\":\"Use at least 4 characters.\"}"); return; }
                    if (BBVault.Exists && BBVault.Enabled && !BBVault.UnlockWithPassword(BBJson.Str(b, "current")) && !BBVault.Unlocked)
                    { r.Json("{\"ok\":false,\"error\":\"Your password doesn't open the encryption key. Sign out and use your recovery key.\"}"); return; }
                    BBAuth.SetPassword(next);
                    if (BBVault.Exists && !BBVault.Unlocked) BBVault.UnlockWithPassword(BBJson.Str(b, "current"));
                    if (BBVault.Unlocked) BBVault.Rewrap(next); else if (!BBVault.Exists) BBVault.Create(next);
                    BBAuth.Revoke(null, q.Session, true);
                    BBLog.Write("Password changed; other devices signed out");
                    r.Json("{\"ok\":true}");
                    return;
                }
            case "/api/auth/devices":
                r.Obj(D("devices", BBAuth.Devices(q.Session), "rememberDays", BBSettings.RememberDays)); return;
            case "/api/auth/remember":
                {
                    if (!post || !q.Local) { r.Json(403, "{\"error\":\"Only on the PC itself.\"}"); return; }
                    int days;
                    if (!int.TryParse(BBJson.Str(q.BodyJson, "days"), out days) || days < 0 || days > 365) { r.Json(400, "{\"ok\":false}"); return; }
                    BBSettings.RememberDays = days; BBSettings.Save();
                    BBLog.Write(days > 0 ? "Remember this device: " + days + " days" : "Remember this device: off");
                    r.Json("{\"ok\":true}");
                    return;
                }
            case "/api/auth/revoke":
                {
                    if (!post) break;
                    var b = q.BodyJson;
                    BBAuth.Revoke(BBJson.Str(b, "id"), q.Session, BBJson.Bool(b, "others"));
                    r.Json("{\"ok\":true}");
                    return;
                }

            case "/api/share":
                if (post)
                {
                    if (!q.Local) { r.Json(403, "{\"error\":\"Only on the PC itself.\"}"); return; }
                    var b = q.BodyJson;
                    string err = "";
                    bool ok = true;
                    if (b.ContainsKey("https"))
                    {
                        // encryption on/off: takes effect for new connections right away
                        BBSettings.ShareHttps = BBJson.Bool(b, "https"); BBSettings.Save();
                        BBLog.Write("Phone access encryption " + (BBSettings.ShareHttps ? "ON (https)" : "OFF (plain http)"));
                        if (BBSettings.ShareHttps && BBShare.On) { var ips = BBShare.LocalIPs(); ok = BBShare.EnsureCert(ips, out err); }
                    }
                    else if (BBJson.Bool(b, "on")) ok = BBShare.Enable(true, out err); else BBShare.Disable();
                    var st = ShareStatus(); st["ok"] = ok; st["error"] = err;
                    r.Obj(st);
                    return;
                }
                BBShare.RefreshIfNeeded();
                r.Obj(ShareStatus());
                return;

            case "/api/library":
                {
                    if (BBLibrary.Json == null) BBLibrary.Build();
                    // while the Censor addon is on, picture addresses get a version, so no uncensored copy the browser kept is shown
                    string mv = BBCensor.MediaVer;
                    string lj = BBLibrary.Json;
                    r.Json(mv != "" && lj.StartsWith("{") ? "{\"mediaVer\":" + BBJson.Esc(mv) + "," + lj.Substring(1) : lj);
                    return;
                }
            case "/api/rescan":
                if (!post) break;
                BBLibrary.Build(); r.Json("{\"ok\":true}"); return;
            case "/api/status":
                {
                    int total = BBThumbs.Total, done = Math.Min(BBThumbs.DoneCount, total);
                    r.Obj(D("thumbsDone", done, "thumbsTotal", total, "building", done < total, "changed", BBLibrary.Changed(), "share", BBShare.On, "ver", BBLibrary.Version, "fetching", q.Local && BBFetch.Running));
                    return;
                }
            case "/api/data":
                if (post)
                {
                    string body = q.BodyText;
                    if (!body.TrimStart().StartsWith("{")) { r.Json(400, "{\"ok\":false}"); return; }
                    lock (userDataFile)
                    {
                        string tmp = userDataFile + ".tmp";
                        System.IO.File.WriteAllText(tmp, BBVault.Enabled && BBVault.Unlocked ? BBVault.EncodeText(body) : body, new UTF8Encoding(false));
                        if (System.IO.File.Exists(userDataFile)) { System.IO.File.Copy(userDataFile, userDataFile + ".bak", true); System.IO.File.Delete(userDataFile); }
                        System.IO.File.Move(tmp, userDataFile);
                    }
                    r.Json("{\"ok\":true}");
                    return;
                }
                {
                    string ud = System.IO.File.Exists(userDataFile) ? BBVault.ReadText(userDataFile) : "{}";
                    r.Json(ud ?? "{}");
                    return;
                }

            // ---- encryption (Settings > Privacy): only on the PC itself
            case "/api/vault":
                {
                    r.Obj(D("exists", BBVault.Exists, "enabled", BBVault.Enabled, "unlocked", BBVault.Unlocked, "seen", BBVault.Seen, "local", q.Local,
                            "job", D("running", BBVault.JobRunning, "kind", BBVault.JobKind, "done", BBVault.JobDone, "total", BBVault.JobTotal, "errors", BBVault.JobErrors, "msg", BBVault.JobMsg)));
                    return;
                }
            case "/api/vault/enable":
            case "/api/vault/decrypt":
            case "/api/vault/encrypt":
            case "/api/vault/recovery":
            case "/api/vault/newrecovery":
            case "/api/vault/seen":
            case "/api/vault/stop":
            case "/api/vault/reset":
                {
                    if (!post || !q.Local) { r.Json(403, "{\"error\":\"Only on the PC itself.\"}"); return; }
                    var b = q.BodyJson;
                    if (p == "/api/vault/seen") { BBVault.MarkSeen(); r.Json("{\"ok\":true}"); return; }
                    if (p == "/api/vault/stop") { BBVault.StopAsked = true; r.Json("{\"ok\":true}"); return; }
                    if (p == "/api/vault/encrypt")
                    {
                        if (!BBVault.Enabled) { r.Obj(D("ok", false, "error", "Tick Enable encryption first.")); return; }
                        string je; bool ok = BBVault.StartJob(true, out je);
                        r.Obj(D("ok", ok, "error", je)); return;
                    }
                    // everything else asks for the password again
                    string vpw = BBJson.Str(b, "password");
                    if (BBAuth.LockSeconds(q.Ip) > 0 || !BBAuth.Check(vpw, q.Ip)) { Thread.Sleep(600); r.Obj(D("ok", false, "error", "That password isn't right.")); return; }
                    if (!BBVault.Exists) BBVault.Create(vpw);
                    else if (!BBVault.UnlockWithPassword(vpw) && !BBVault.Unlocked)
                    {
                        // nothing is encrypted: a brand new key + recovery key, but only when the user asks for it
                        if (p == "/api/vault/reset" && !BBVault.Enabled) BBVault.Reset(vpw);
                        else { r.Obj(D("ok", false, "error", "Your password doesn't open the encryption key. Use your recovery key (Forgot your password? on the sign-in page)" + (BBVault.Enabled ? "." : ", or press Start over with a new recovery key."), "canReset", !BBVault.Enabled)); return; }
                    }
                    if (p == "/api/vault/reset") { r.Obj(D("ok", true, "key", BBVault.RecoveryCode())); return; }
                    if (p == "/api/vault/recovery") { r.Obj(D("ok", true, "key", BBVault.RecoveryCode())); return; }
                    if (p == "/api/vault/newrecovery") { r.Obj(D("ok", true, "key", BBVault.NewRecovery())); return; }
                    if (p == "/api/vault/enable")
                    {
                        if (!BBVault.Enabled) BBVault.SetEnabled(true);
                        string je = ""; bool ok = true;
                        if (BBJson.Bool(b, "encryptNow")) ok = BBVault.StartJob(true, out je);
                        r.Obj(D("ok", ok, "error", je)); return;
                    }
                    {
                        string je; bool ok = BBVault.StartJob(false, out je);          // decrypt everything (and switch encryption off at the end)
                        r.Obj(D("ok", ok, "error", je)); return;
                    }
                }

            case "/api/settings":
                if (post)
                {
                    if (!q.Local) { r.Json(403, "{\"error\":\"Only on the PC itself.\"}"); return; }
                    var b = q.BodyJson;
                    BBSettings.Roots = CleanFolders(BBJson.List(b, "roots"), null);
                    BBSettings.LocalRoots = CleanFolders(BBJson.List(b, "localRoots"), BBSettings.Roots);
                    BBSettings.Save();
                    BBLibrary.Build();
                }
                {
                    var missingRoots = new List<string>();
                    foreach (string mroot in BBSettings.AllRoots) { try { if (!Directory.Exists(mroot)) missingRoots.Add(mroot); } catch { missingRoots.Add(mroot); } }
                    r.Obj(D("roots", BBSettings.Roots, "localRoots", BBSettings.LocalRoots, "version", BBUpdate.AppVersion, "local", q.Local, "missing", missingRoots));
                }
                return;

            case "/api/pickfolder":
                {
                    if (!post || !q.Local) { r.Json(403, "{}"); return; }
                    string picked = "";
                    try
                    {
                        string kind = BBJson.Str(q.BodyJson, "kind");
                        string ttl = BBJson.Str(q.BodyJson, "title");
                        if (ttl.Length > 120) ttl = ttl.Substring(0, 120);
                        picked = BBFolderPicker.Pick(kind == "addon" && ttl != "" ? ttl : kind == "localRoots" ? "Choose a folder with your own pictures and videos"
                            : kind == "fetcher" ? "Choose your BooruFetcher folder" : "Choose a downloads folder (with collection folders inside)", BBJson.Str(q.BodyJson, "start"));
                    }
                    catch (Exception pe) { BBLog.Write("Folder picker failed: " + pe.Message); r.Obj(D("path", "", "error", pe.Message)); return; }
                    r.Obj(D("path", picked));
                    return;
                }
            case "/api/reveal":
                {
                    if (!post || !q.Local) { r.Json(403, "{}"); return; }
                    var b = q.BodyJson;
                    string full = ResolveMedia(BBJson.Str(b, "r"), BBJson.Str(b, "p"));
                    if (full == null) { r.Json(404, "{\"ok\":false}"); return; }
                    Process.Start("explorer.exe", "/select,\"" + full + "\"");
                    r.Json("{\"ok\":true}");
                    return;
                }
            case "/api/update":
                {
                    if (post)
                    {
                        if (!q.Local) { r.Json(403, "{\"error\":\"Updates can only be installed on the PC itself.\"}"); return; }
                        if (BBJson.Str(q.BodyJson, "action") == "install") BBUpdate.InstallAsync();
                        else BBUpdate.CheckAsync(true);
                    }
                    else BBUpdate.CheckAsync(false);
                    var info = BBUpdate.Info(); info["local"] = q.Local;
                    r.Obj(info);
                    return;
                }
            case "/api/age":
                {
                    if (post && BBJson.Bool(q.BodyJson, "confirm"))
                    {
                        BBSettings.AgeConfirmedOn = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
                        BBSettings.Save();
                        BBLog.Write("18+ notice confirmed" + (q.Local ? "" : " from " + q.Ip));
                    }
                    r.Obj(D("confirmed", BBSettings.AgeConfirmedOn != "", "on", BBSettings.AgeConfirmedOn));
                    return;
                }
            case "/api/quit":
                {
                    if (!post || !q.Local) { r.Json(403, "{}"); return; }
                    r.Json("{\"ok\":true}");
                    BBServer.Pending = "quit";
                    return;
                }
            case "/api/openurl":
                {
                    if (!post || !q.Local) { r.Json(403, "{}"); return; }
                    string u = BBJson.Str(q.BodyJson, "url");
                    if (!Regex.IsMatch(u, @"^https?://[^\s""]+$")) { r.Json(400, "{\"ok\":false}"); return; }
                    Process.Start(u);
                    r.Json("{\"ok\":true}");
                    return;
                }
            case "/api/delete":
                {
                    // only from the PC itself
                    if (!post || !q.Local) { r.Json(403, "{\"error\":\"Deleting only works on the PC itself.\"}"); return; }
                    var b = q.BodyJson;
                    var paths = new List<string>();
                    foreach (var o in BBJson.List(b, "files"))
                    {
                        var f = o as Dictionary<string, object>; if (f == null) continue;
                        string full = ResolveMedia(BBJson.Str(f, "r"), BBJson.Str(f, "p"));
                        if (full != null) paths.Add(full);
                    }
                    int deleted = 0, failed = 0;
                    BBSta.Run(() =>
                    {
                        foreach (var full in paths)
                        {
                            try
                            {
                                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(full, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                                deleted++;
                                BBLog.Write("Moved to Recycle Bin: " + full);
                            }
                            catch (Exception e) { failed++; BBLog.Write("Could not delete " + full + ": " + e.Message); }
                        }
                    });
                    foreach (var o in BBJson.List(b, "keys"))
                    {
                        string k = Convert.ToString(o);
                        if (!Regex.IsMatch(k, @"^[A-Za-z0-9_\-]{1,90}$")) continue;
                        try { string tp = BBThumbs.PathFor(k); if (System.IO.File.Exists(tp)) System.IO.File.Delete(tp); } catch { }
                    }
                    BBLibrary.Build();
                    r.Obj(D("deleted", deleted, "failed", failed));
                    return;
                }

            case "/tagtypes":
                {
                    int ri; string site = q.Query("site");
                    if (!int.TryParse(q.Query("r"), out ri) || ri < 0 || ri >= BBSettings.Roots.Length || !Regex.IsMatch(site, @"^[A-Za-z0-9_\-\.]{1,40}$")) { r.Text(400, "bad request"); return; }
                    string tf = BBVault.TypeFile(Path.Combine(BBSettings.Roots[ri], "_BooruFetch_tag_types"), site);
                    if (System.IO.File.Exists(tf)) r.Bytes(200, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(string.Join("\n", BBVault.ReadLines(tf).ToArray()) + "\n"), "no-store");
                    else r.Text(404, "");
                    return;
                }
            case "/file":
                {
                    string full = ResolveMedia(q.Query("r"), q.Query("p"));
                    if (full == null) { r.Text(404, "not found"); return; }
                    if (BBCensor.Active) { byte[] cz = BBCensor.ForFile(PlainMedia(q.Query("r"), q.Query("p")), full, 0); if (cz != null) { r.Bytes(200, "image/jpeg", cz, "no-store"); return; } }
                    r.File(full, Mime(q.Query("p")), "private, max-age=3600");
                    return;
                }
            case "/preview":
                {
                    string k = q.Query("k");
                    if (!Regex.IsMatch(k, @"^[A-Za-z0-9_\-]{1,90}$")) { r.Text(400, "bad key"); return; }
                    string full = ResolveMedia(q.Query("r"), q.Query("p"));
                    if (full == null) { r.Text(404, "not found"); return; }
                    int pvMax = q.Query("s") == "1280" ? 1280 : q.Query("s") == "1024" ? 1024 : 2048;
                    if (BBCensor.Active) { byte[] cz = BBCensor.ForFile(PlainMedia(q.Query("r"), q.Query("p")), full, pvMax); if (cz != null) { r.Bytes(200, "image/jpeg", cz, "no-store"); return; } }
                    string pv = BBThumbMaker.Preview(k, full, pvMax);
                    if (pv != null) r.File(pv, "image/jpeg", "private, max-age=86400");
                    else r.File(full, Mime(q.Query("p")), "private, max-age=3600");
                    return;
                }
            case "/api/thumbput":
                {
                    if (!post) break;
                    var b = q.BodyJson;
                    string k = BBJson.Str(b, "k");
                    if (!Regex.IsMatch(k, @"^[A-Za-z0-9_\-]{1,90}$")) { r.Json(400, "{\"ok\":false}"); return; }
                    byte[] jpg;
                    try { jpg = Convert.FromBase64String(BBJson.Str(b, "data")); } catch { r.Json(400, "{\"ok\":false}"); return; }
                    if (jpg.Length < 200 || jpg.Length > 4000000 || jpg[0] != 0xFF || jpg[1] != 0xD8) { r.Json(400, "{\"ok\":false}"); return; }
                    bool ok = false;
                    try { ok = BBThumbs.Put(k, jpg); } catch (Exception e) { BBLog.Write("Could not save a thumbnail: " + e.Message); }
                    r.Obj(D("ok", ok));
                    return;
                }
            case "/api/clientlog":
                {
                    if (!post) break;
                    string msg = BBJson.Str(q.BodyJson, "msg");
                    if (msg.Length > 2000) msg = msg.Substring(0, 2000);
                    BBLog.Write("[" + (q.Local ? "PC" : q.Ip) + "] " + msg.Replace("\r", " ").Replace("\n", " | "));
                    r.Json("{\"ok\":true}");
                    return;
                }
            case "/thumb":
                {
                    string k = q.Query("k");
                    if (!Regex.IsMatch(k, @"^[A-Za-z0-9_\-]{1,90}$")) { r.Text(400, "bad key"); return; }
                    string tp = BBThumbs.PathFor(k);
                    if (!System.IO.File.Exists(tp))
                    {
                        string full = ResolveMedia(q.Query("r"), q.Query("p"));
                        if (full == null || !BBThumbs.MakeNow(k, full)) { r.Text(404, "no thumbnail"); return; }
                    }
                    if (BBCensor.Active) { byte[] cz = BBCensor.ForThumb(k, tp); if (cz != null) { r.Bytes(200, "image/jpeg", cz, "no-store"); return; } }
                    r.File(tp, "image/jpeg", "private, max-age=604800");
                    return;
                }
        }

        if (p == "/") name = "index.html";
        ServeStatic(q, r, name);
    }
}
