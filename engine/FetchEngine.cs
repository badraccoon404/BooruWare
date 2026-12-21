// =====================================================================
//  BooruWare download page engine - Copyright (c) 2026 Badraccoon404 (badraccoon404@gmail.com). All rights reserved.
//
//  The Download page's requests: options, site accounts (API keys encrypted with Windows' own
//  protection, so they only work for this Windows user on this PC), tag suggestions, counts,
//  and starting / stopping download jobs (the downloader itself is in Fetcher.cs and FetchJob.cs).
//  Also brings over data from BooruBrowser and BooruFetcher.
//  Everything here is only reachable from the PC itself - never from phones.
// =====================================================================
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

public static class BBFetch
{
    public const string FetcherVersion = "2.10";      // the BooruFetcher version this downloader matches
    public static BFSite Site(string key)
    {
        BFSite s;
        return key != null && BFCore.Sites.TryGetValue(key, out s) ? s : null;
    }
    public static bool IsBlocked(IEnumerable<string> tags) { return BFCore.IsBlocked(tags.Select(t => t.Trim().TrimStart('-', '~'))); }

    static string appDir, dataDir, accountsFile;
    static readonly object L = new object();
    static Dictionary<string, object> settings = new Dictionary<string, object>();

    public static void Init(string app, string data)
    {
        appDir = app; dataDir = data;
        accountsFile = Path.Combine(dataDir, "accounts.json");
        settings = LoadSettings(dataDir);
        var t = new Thread(CleanThumbCache); t.IsBackground = true; t.Start();
    }

    // ------------------------------------------------------------ options (no secrets in here)
    static Dictionary<string, object> Defaults()
    {
        var d = new Dictionary<string, object>();
        d["site"] = "danbooru"; d["mode"] = "search"; d["root"] = ""; d["folder"] = "";
        d["include"] = ""; d["exclude"] = "";
        d["safe"] = true; d["questionable"] = true; d["explicit"] = true;
        d["images"] = true; d["gifs"] = true; d["videos"] = true;
        d["maxFiles"] = 100; d["delay"] = 0.5; d["danbooruLimit"] = 2; d["parallel"] = 3;
        d["skipKnown"] = true; d["checkTags"] = true; d["sidecar"] = false; d["quality"] = "original";
        d["blacklistAll"] = "";
        var bl = new Dictionary<string, object>();
        foreach (var k in BFCore.Sites.Keys) bl[k] = "";
        d["blacklist"] = bl;
        return d;
    }
    static Dictionary<string, object> LoadSettings(string dir)
    {
        var d = Defaults();
        string f = Path.Combine(dir, "fetch.json");
        if (!File.Exists(f)) return d;
        try { Merge(d, BBJson.Parse(File.ReadAllText(f, Encoding.UTF8))); }
        catch (Exception e) { BBLog.Write("Could not read download options: " + e.Message); }
        return d;
    }
    // copies only known options, with the right kind of value
    static void Merge(Dictionary<string, object> into, Dictionary<string, object> from)
    {
        foreach (var k in new List<string>(into.Keys))
        {
            object v;
            if (!from.TryGetValue(k, out v) || v == null) continue;
            object cur = into[k];
            if (k == "blacklist")
            {
                var src = v as Dictionary<string, object>;
                var dst = cur as Dictionary<string, object>;
                if (src != null && dst != null) foreach (var s in BFCore.Sites.Keys) { object x; if (src.TryGetValue(s, out x) && x != null) dst[s] = Convert.ToString(x); }
                continue;
            }
            try
            {
                if (cur is bool) into[k] = (v is bool) ? (bool)v : (Convert.ToString(v) == "true" || Convert.ToString(v) == "1");
                else if (cur is int) into[k] = Convert.ToInt32(v, System.Globalization.CultureInfo.InvariantCulture);
                else if (cur is double) into[k] = Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture);
                else into[k] = Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
            }
            catch { }
        }
        if (Site(Convert.ToString(into["site"])) == null) into["site"] = "danbooru";
        if (Convert.ToDouble(into["delay"]) < 0.2) into["delay"] = 0.2;
        if (Convert.ToDouble(into["delay"]) > 30) into["delay"] = 30.0;
        if (Convert.ToInt32(into["maxFiles"]) < 0) into["maxFiles"] = 0;
        int dl = Convert.ToInt32(into["danbooruLimit"]); if (dl < 1) into["danbooruLimit"] = 1; if (dl > 50) into["danbooruLimit"] = 50;
        int par = Convert.ToInt32(into["parallel"]); if (par < 1) into["parallel"] = 1; if (par > 8) into["parallel"] = 8;
        string m = Convert.ToString(into["mode"]); if (m != "search" && m != "favorites" && m != "import" && m != "share") into["mode"] = "search";
        string q = Convert.ToString(into["quality"]); if (q != "original" && q != "sample") into["quality"] = "original";
    }
    static void SaveSettings(string dir, Dictionary<string, object> d)
    {
        File.WriteAllText(Path.Combine(dir, "fetch.json"), BBJson.Ser(d), new UTF8Encoding(false));
    }

    static string S(string k) { lock (L) return Convert.ToString(settings[k], System.Globalization.CultureInfo.InvariantCulture); }
    static bool B(string k) { lock (L) return (bool)settings[k]; }

    // ------------------------------------------------------------ accounts (API keys are encrypted for this Windows user)
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("BooruWare site accounts v1");
    public static string Protect(string plain)
    {
        if (string.IsNullOrEmpty(plain)) return "";
        return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser));
    }
    static string Unprotect(string enc)
    {
        if (string.IsNullOrEmpty(enc)) return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(enc), Entropy, DataProtectionScope.CurrentUser)); }
        catch { return ""; }      // made by another Windows user or on another PC: the key has to be entered again
    }
    static Dictionary<string, object> ReadAccountsFile(string file)
    {
        if (!File.Exists(file)) return new Dictionary<string, object>();
        try { return BBJson.Parse(File.ReadAllText(file, Encoding.UTF8)); } catch { return new Dictionary<string, object>(); }
    }
    public static void SaveAccount(string dir, string site, string user, string key, bool keepKey)
    {
        string file = Path.Combine(dir, "accounts.json");
        lock (L)
        {
            var all = ReadAccountsFile(file);
            var old = all.ContainsKey(site) ? all[site] as Dictionary<string, object> : null;
            var a = new Dictionary<string, object>();
            a["user"] = (user ?? "").Trim();
            a["key"] = keepKey && old != null ? BBJson.Str(old, "key") : Protect((key ?? "").Trim());
            if (BBJson.Str(a, "user") == "" && BBJson.Str(a, "key") == "") all.Remove(site); else all[site] = a;
            File.WriteAllText(file, BBJson.Ser(all), new UTF8Encoding(false));
        }
    }
    // a site's account (the API key decrypted, only in memory)
    static BFAccount Account(string site)
    {
        lock (L)
        {
            var all = ReadAccountsFile(accountsFile);
            var a = all.ContainsKey(site) ? all[site] as Dictionary<string, object> : null;
            return a == null ? new BFAccount() : new BFAccount(BBJson.Str(a, "user"), Unprotect(BBJson.Str(a, "key")));
        }
    }
    static Dictionary<string, object> AccountsInfo()
    {
        var res = new Dictionary<string, object>();
        foreach (var k in BFCore.Sites.Keys)
        {
            var a = Account(k);
            res[k] = D("user", a.User, "hasKey", a.Key.Length > 0, "keyLength", Math.Min(40, a.Key.Length));
        }
        return res;
    }
    static string UA()
    {
        string u = Account("e621").User;
        if (u == "") u = "Badraccoon404";
        return "BooruWare/" + BBUpdate.AppVersion + " (by " + u + " on e621)";
    }

    // ------------------------------------------------------------ download folders
    // where downloads go: the library's download folders (Settings > Library), or BooruWare\Downloads when there are none
    public static string[] Roots()
    {
        var r = BBSettings.Roots;
        if (r.Length > 0) return r;
        return new string[] { Path.Combine(appDir, "Downloads") };
    }
    // the first download into BooruWare\Downloads: that folder becomes part of the library
    static void UseDefaultRoot()
    {
        if (BBSettings.Roots.Length > 0) return;
        BBSettings.Roots = new string[] { Roots()[0] };
        BBSettings.Save();
        BBLog.Write("Library folder added: " + BBSettings.Roots[0]);
    }
    static readonly HashSet<string> NotCollections = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "image tags", "_BooruFetch_tag_types", "_BooruBrowser", "_BooruWare" };
    static List<string> Collections(string root)
    {
        var list = new List<string>();
        try
        {
            foreach (var d in Directory.GetDirectories(root))
            {
                string n = Path.GetFileName(d);
                if (NotCollections.Contains(n) || n.StartsWith("$") || n.StartsWith(".")) continue;
                try { if ((File.GetAttributes(d) & (FileAttributes.System | FileAttributes.Hidden)) != 0) continue; } catch { continue; }
                list.Add(n);
            }
        }
        catch { }
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }
    static bool GoodFolderName(string n)
    {
        if (string.IsNullOrWhiteSpace(n) || n.Trim() != n || n.EndsWith(".") || n == "." || n == "..") return false;
        if (n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
        return !NotCollections.Contains(n);
    }
    // the root by number and an optional collection folder in it -> the full folder ("" = not allowed)
    static string Target(int ri, string folder)
    {
        var roots = Roots();
        if (ri < 0 || ri >= roots.Length) return "";
        if (string.IsNullOrEmpty(folder)) return roots[ri];
        if (!GoodFolderName(folder)) return "";
        return Path.Combine(roots[ri], folder);
    }

    // ------------------------------------------------------------ small jobs

    // ------------------------------------------------------------ small jobs for the Download page
    static string RootFor()
    {
        var roots = Roots();
        int ri = 0; int.TryParse(S("root"), out ri);
        if (ri < 0 || ri >= roots.Length) ri = 0;
        return roots[ri];
    }
    static List<object> Rows(List<BFSugg> rows)
    {
        var res = new List<object>();
        foreach (var r in rows) res.Add(D("t", r.Name, "n", r.Count, "ant", r.Ant ?? "", "type", r.Cat ?? ""));
        return res;
    }
    static Dictionary<string, object> Suggest(string site, string word)
    {
        try
        {
            var c = new BFCore(RootFor(), null);
            var acct = Account(site); string ua = UA();
            var rows = c.Suggestions(site, word, acct, ua);
            if (rows.Count > 0) c.SuggestTypes(site, rows, acct, ua, null, word);
            return D("ok", true, "rows", Rows(rows));
        }
        catch (Exception e) { return D("ok", false, "error", e.Message, "rows", new List<object>()); }
    }
    static Dictionary<string, object> TagInfo(string site, string word)
    {
        try
        {
            var c = new BFCore(RootFor(), null);
            var acct = Account(site); string ua = UA();
            List<BFSugg> rows;
            try { rows = c.Suggestions(site, word, acct, ua); } catch { rows = new List<BFSugg>(); }
            c.SuggestTypes(site, rows, acct, ua, word, null);
            bool found = false; string real = "", type = "";
            foreach (var r in rows)
                if (r.Name == word || r.Ant == word) { found = true; real = r.Name; type = r.Cat ?? ""; break; }
            if (type == "") { string t = c.TypeOf(site, word); if (t != null) { type = t; found = true; if (real == "") real = word; } }
            if (type != "") c.AddTypes(site, new Dictionary<string, string> { { word, type } });
            return D("ok", true, "found", found, "real", real, "type", type);
        }
        catch (Exception e) { return D("ok", false, "error", e.Message); }
    }
    static Dictionary<string, object> Count(string site, string[] tags)
    {
        try
        {
            bool plus;
            long n = new BFCore(RootFor(), null).PostCount(site, tags, Account(site), UA(), out plus);
            return D("ok", true, "count", n, "plus", plus);
        }
        catch (Exception e) { return D("ok", false, "error", e.Message); }
    }
    static Dictionary<string, object> Test(string site)
    {
        var lines = new List<string>(); bool ok = false; int dan = 0;
        var s = Site(site); var acct = Account(site); string ua = UA();
        var c = new BFCore(RootFor(), null);
        try
        {
            var p = c.GetPage(site, new string[0], acct, 0, 5, ua, 0);
            if (p.Count > 0) { ok = true; lines.Add(s.Name + ": connection OK (" + p.Count + " posts returned)."); }
            else lines.Add(s.Name + ": connected, but no posts came back. The site replied: " + c.RawSnippet());
            if (site == "danbooru" && acct.Full)
            {
                try
                {
                    dan = c.DanbooruLimit(acct, ua);
                    lines.Add(dan > 0 ? "Your Danbooru account can search " + dan + " tags at once." : "Danbooru: could not read your account level.");
                }
                catch (Exception e) { lines.Add("Danbooru: could not read your account level - " + e.Message); }
            }
        }
        catch (Exception e) { lines.Add(s.Name + ": connection failed - " + e.Message); }
        return D("ok", ok, "lines", lines, "danLimit", dan);
    }

    // ------------------------------------------------------------ the download job
    static BFState st;
    static Thread jobThread;
    static readonly List<string> jobLog = new List<string>();
    static int logBase = 0;                    // number of lines dropped from the front of jobLog
    static string jobKind = "", jobTarget = "", jobSite = "", lastSummary = "";
    static int jobExpected = 0;          // how many new files the Download page counted for this search (0 = not known)

    public static bool Running { get { var s = st; return s != null && !s.Done; } }

    static void AddLog(string line)
    {
        lock (jobLog)
        {
            jobLog.Add(line);
            if (jobLog.Count > 4000) { jobLog.RemoveRange(0, 1000); logBase += 1000; }
        }
    }
    static void Note(string msg) { AddLog("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg); }

    // ---- for addons (Get Real): their own download, run like a normal one (progress, Stop, library updates)
    public static string StartCustom(Action<BFState> work, int max, string target, string site)
    {
        lock (L)
        {
            if (Running) return "A download is already running. Wait for it to finish, or stop it first.";
            if (BBVault.JobRunning) return "BooruWare is encrypting or decrypting your downloads. Wait until that has finished.";
            var s = new BFState { Max = max, Status = "Starting..." };
            st = s; jobKind = "download"; jobTarget = target; jobSite = site; lastSummary = ""; jobExpected = 0;
            Action run = () => work(s);
            jobThread = new Thread(() => Watch(run, s));
            jobThread.IsBackground = true;
            jobThread.Name = "BooruWare addon download";
            jobThread.Start();
        }
        return "";
    }
    // a download folder by root number and collection folder name (made if needed); "" + error when it can't be used
    public static string TargetFolder(int ri, string folder, out string error)
    {
        error = "";
        string target = Target(ri, folder);
        if (target == "") { error = folder != "" && !GoodFolderName(folder) ? "That folder name can't be used." : "Choose where to save the downloads."; return ""; }
        try { Directory.CreateDirectory(target); }
        catch (Exception e) { error = "Couldn't create the folder: " + e.Message; return ""; }
        UseDefaultRoot();
        return target;
    }

    static string StartJob(BFJobSpec spec, int max, string kind, string target, string site)
    {
        return StartJobs(new List<BFJobSpec> { spec }, max, kind, target, site);
    }
    // several jobs one after another (a shared folder with posts from several sites), counted together
    static string StartJobs(List<BFJobSpec> specs, int max, string kind, string target, string site)
    {
        lock (L)
        {
            if (Running) return "A download is already running.";
            if (BBVault.JobRunning) return "BooruWare is encrypting or decrypting your downloads. Wait until that has finished.";
            var s = new BFState { Max = max, Status = "Starting..." };
            st = s; jobKind = kind; jobTarget = target; jobSite = site; lastSummary = "";
            Action run = () => { foreach (var sp in specs) { if (s.Stop) break; new BFJob(sp, s).Run(); } };
            jobThread = new Thread(() => Watch(run, s));
            jobThread.IsBackground = true;
            jobThread.Name = "BooruWare download job";
            jobThread.Start();
        }
        return "";
    }

    // runs the job; moves its log lines over; rescans the library while it runs and when it is done
    static void Watch(Action run, BFState s)
    {
        var started = DateTime.Now;
        var runner = new Thread(() => run());
        runner.IsBackground = true;
        runner.Start();
        var lastScan = DateTime.Now;
        while (true)
        {
            string line;
            while (s.Log.TryDequeue(out line)) AddLog(line);
            if (!runner.IsAlive) break;
            // new files show up in the library while a long download runs
            if (jobKind == "download" && (DateTime.Now - lastScan).TotalSeconds > 30 && s.Downloaded > 0)
            {
                lastScan = DateTime.Now;
                try { if (BBLibrary.Changed()) BBLibrary.Build(); } catch { }
            }
            Thread.Sleep(200);
        }
        string l2;
        while (s.Log.TryDequeue(out l2)) AddLog(l2);
        if (s.DanLimit > 0) lock (L) { settings["danbooruLimit"] = s.DanLimit; try { SaveSettings(dataDir, settings); } catch { } }
        lastSummary = jobKind == "estimate" ? "" : ("Downloaded " + s.Downloaded + ", skipped " + s.Skipped + ", filtered " + s.Filtered + ", failed " + s.Failed);
        BBLog.Write("Download job finished (" + jobKind + ", " + jobSite + ", " + Math.Round((DateTime.Now - started).TotalMinutes, 1) + " min): " + lastSummary);
        if (jobKind != "estimate") { try { BBLibrary.Build(); } catch (Exception e) { BBLog.Write("Rescan after download failed: " + e.Message); } }
        s.Done = true;
    }

    public static void StopAll()
    {
        var s = st;
        if (s != null) s.Stop = true;
    }

    static Dictionary<string, object> Status(int since)
    {
        var d = new Dictionary<string, object>();
        var s = st;
        bool running = Running;
        d["running"] = running; d["kind"] = jobKind; d["target"] = jobTarget; d["site"] = jobSite;
        d["status"] = s == null ? "" : s.Status;
        d["downloaded"] = s == null ? 0 : s.Downloaded; d["seen"] = s == null ? 0 : s.Seen; d["skipped"] = s == null ? 0 : s.Skipped;
        d["filtered"] = s == null ? 0 : s.Filtered; d["blocked"] = s == null ? 0 : s.Blocked; d["failed"] = s == null ? 0 : s.Failed;
        d["max"] = s == null ? 0 : s.Max; d["inFlight"] = s == null ? 0 : s.InFlight; d["expected"] = jobExpected;
        d["estText"] = s == null ? "" : s.EstText;
        d["summary"] = lastSummary;
        d["stopping"] = s != null && s.Stop && running;
        lock (jobLog)
        {
            int from = Math.Max(0, since - logBase);
            var lines = new List<string>();
            for (int i = from; i < jobLog.Count; i++) lines.Add(jobLog[i]);
            d["log"] = lines;
            d["next"] = logBase + jobLog.Count;
        }
        return d;
    }

    static string[] Words(string text)
    {
        var res = new List<string>();
        foreach (var w in Regex.Split(text ?? "", @"\s+")) if (w.Length > 0) res.Add(w);
        return res.ToArray();
    }
    static string[] StrList(Dictionary<string, object> b, string k)
    {
        var res = new List<string>();
        foreach (var o in BBJson.List(b, k)) { string s = Convert.ToString(o).Trim(); if (s.Length > 0 && s.Length < 300) res.Add(s); }
        return res.ToArray();
    }

    // the current search from the Download page's options; error = why it can't run (spec is null then)
    static BFJobSpec BuildSpec(Dictionary<string, object> b, bool estimate, bool preview, out string error, out string key)
    {
        error = ""; key = "";
        string siteKey; string mode; int ri; string folder; int max;
        List<string> inc = new List<string>(), exc = new List<string>();
        lock (L)
        {
            siteKey = S("site"); mode = S("mode");
            int.TryParse(S("root"), out ri);
            folder = S("folder");
            max = Convert.ToInt32(settings["maxFiles"]);
            foreach (var t in Words(S("include"))) { if (t.StartsWith("-") && t.Length > 1) exc.Add(t.Substring(1)); else inc.Add(t); }
            foreach (var t in Words(S("exclude"))) { string x = t.TrimStart('-'); if (x.Length > 0) exc.Add(x); }
        }
        var site = Site(siteKey);
        if (site == null) { error = "Choose a site."; return null; }
        if (IsBlocked(inc)) { error = "One of your include tags is on the permanent safety block list, so this search can't be run."; return null; }
        var ratings = new List<string>();
        if (B("safe")) ratings.Add("safe");
        if (B("questionable")) ratings.Add("questionable");
        if (B("explicit")) ratings.Add("explicit");
        var exts = new List<string>();
        if (B("images")) exts.AddRange(new string[] { "jpg", "jpeg", "png", "webp", "avif", "bmp", "jfif" });
        if (B("gifs")) exts.Add("gif");
        if (B("videos")) exts.AddRange(new string[] { "mp4", "webm", "mkv", "mov", "m4v" });
        if (ratings.Count == 0) { error = "Tick at least one rating."; return null; }
        if (exts.Count == 0) { error = "Tick at least one file type."; return null; }
        var roots = Roots();
        if (ri < 0 || ri >= roots.Length) ri = 0;
        string target = Target(ri, folder);
        if (target == "") { error = "Choose where to save the downloads."; return null; }
        if (!preview)
        {
            try { Directory.CreateDirectory(target); }
            catch (Exception e) { error = "Couldn't create the folder: " + e.Message; return null; }
            UseDefaultRoot();
        }
        var acct = Account(siteKey);
        long[] importIds = new long[0];
        if (mode == "import")
        {
            importIds = BFCore.IdsFromText(BBJson.Str(b, "importText"), site.Kind);
            if (importIds.Length == 0) { error = "No " + site.Name + " post links were found in those files. Make sure the right site is selected."; return null; }
        }
        if (mode == "favorites" && acct.User.Length == 0)
        { error = "To get your favorites, put your " + site.Name + " " + (site.Kind.StartsWith("gelbooru") ? "user ID" : "username") + " in Site accounts first."; return null; }
        if (max <= 0) max = int.MaxValue;
        var bl = new List<string>(Words(S("blacklistAll")));
        lock (L)
        {
            var bld = settings["blacklist"] as Dictionary<string, object>;
            if (bld != null && bld.ContainsKey(siteKey)) bl.AddRange(Words(Convert.ToString(bld[siteKey])));
        }
        key = SearchKey(siteKey, mode, inc, exc);
        int par = Convert.ToInt32(settings["parallel"]);
        return new BFJobSpec
        {
            SiteKey = siteKey, Include = inc.ToArray(), Exclude = exc.ToArray(), Blacklist = bl.ToArray(),
            Ratings = ratings.ToArray(), Exts = exts.ToArray(), Max = max, Delay = Convert.ToDouble(settings["delay"]),
            SkipKnown = B("skipKnown"), Target = target, Mode = mode, ImportIds = importIds, CheckTags = B("checkTags"), Sidecar = B("sidecar"),
            Root = roots[ri], EstimateOnly = estimate, Quality = S("quality"), Account = acct, UA = UA(),
            DanbooruLimit = Convert.ToInt32(settings["danbooruLimit"]), Parallel = site.Kind == "gelbooru01" ? Math.Min(2, par) : par,
            SkipIds = SkipsFor(key)
        };
    }

    static Dictionary<string, object> StartDownload(Dictionary<string, object> b)
    {
        bool estimate = BBJson.Bool(b, "estimate");
        string error, key;
        var spec = BuildSpec(b, estimate, false, out error, out key);
        if (spec == null) return D("ok", false, "error", error);
        var site = Site(spec.SiteKey);
        if ((spec.SiteKey == "gelbooru" || spec.SiteKey == "rule34") && !spec.Account.Full) Note("Note: no API key set for " + site.Name + ". If it fails, add one in Site accounts.");
        if (spec.Mode == "import") Note("Found " + spec.ImportIds.Length + " " + site.Name + " posts in your files.");
        if (spec.SkipIds.Count > 0 && !estimate) Note(spec.SkipIds.Count + " posts you unticked in a preview of this search are left out.");
        Note(estimate ? "Estimating download size for: " + spec.Target + " (nothing will be downloaded)" : "Saving into: " + spec.Target);
        int expected = 0; int.TryParse(BBJson.Str(b, "expected"), out expected);
        string err = StartJob(spec, spec.Max, estimate ? "estimate" : "download", spec.Target, spec.SiteKey);
        if (err != "") return D("ok", false, "error", err);
        jobExpected = estimate ? 0 : Math.Min(Math.Max(0, expected), spec.Max);
        BBLog.Write((estimate ? "Estimate" : "Download") + " started: " + site.Name + " " + spec.Mode + " -> " + spec.Target);
        return D("ok", true);
    }

    // ------------------------------------------------------------ a shared folder from a friend: its posts, into a folder of the same name
    static Dictionary<string, object> StartShare(Dictionary<string, object> b)
    {
        string name = Regex.Replace(BBJson.Str(b, "name"), @"[\\/:*?""<>|\x00-\x1F]", "_").Trim().TrimEnd('.');
        if (name.Length > 80) name = name.Substring(0, 80).Trim();
        if (!GoodFolderName(name)) name = "Shared folder";
        var groups = b.ContainsKey("groups") ? b["groups"] as Dictionary<string, object> : null;
        if (groups == null || groups.Count == 0) return D("ok", false, "error", "There is nothing new to download in this shared folder.");
        int ri; lock (L) int.TryParse(S("root"), out ri);
        var roots = Roots();
        if (ri < 0 || ri >= roots.Length) ri = 0;
        string target = Target(ri, name);
        try { Directory.CreateDirectory(target); } catch (Exception e) { return D("ok", false, "error", "Couldn't create the folder: " + e.Message); }
        UseDefaultRoot();
        var bl = new List<string>(Words(S("blacklistAll")));
        var specs = new List<BFJobSpec>();
        int total = 0;
        foreach (var kv in groups)
        {
            var site = Site(kv.Key);
            if (site == null) continue;
            var ids = new List<long>(); var seenIds = new HashSet<long>();
            foreach (var o in BFCore.Items(kv.Value)) { long v = BFCore.Long(o); if (v > 0 && seenIds.Add(v)) ids.Add(v); }
            if (ids.Count == 0) continue;
            if (ids.Count > 20000) ids = ids.Take(20000).ToList();
            total += ids.Count;
            var sbl = new List<string>(bl);
            lock (L) { var bld = settings["blacklist"] as Dictionary<string, object>; if (bld != null && bld.ContainsKey(kv.Key)) sbl.AddRange(Words(Convert.ToString(bld[kv.Key]))); }
            int par = Convert.ToInt32(settings["parallel"]);
            specs.Add(new BFJobSpec
            {
                SiteKey = kv.Key, Mode = "import", ImportIds = ids.ToArray(), Blacklist = sbl.ToArray(),
                // the friend picked these posts: every rating and file type (your blacklist and the safety filter still apply)
                Ratings = new[] { "safe", "questionable", "explicit" },
                Exts = new[] { "jpg", "jpeg", "png", "webp", "avif", "bmp", "jfif", "gif", "mp4", "webm", "mkv", "mov", "m4v" },
                Max = int.MaxValue, Delay = Convert.ToDouble(settings["delay"]), SkipKnown = true, Target = target, CheckTags = false,
                Sidecar = B("sidecar"), Root = roots[ri], Quality = "original", Account = Account(kv.Key), UA = UA(),
                DanbooruLimit = Convert.ToInt32(settings["danbooruLimit"]), Parallel = site.Kind == "gelbooru01" ? Math.Min(2, par) : par
            });
        }
        if (specs.Count == 0) return D("ok", false, "error", "This shared folder has no posts from sites BooruWare knows.");
        Note("Shared folder '" + name + "': " + total + " posts, saving into: " + target);
        string err = StartJobs(specs, int.MaxValue, "download", target, specs.Count == 1 ? specs[0].SiteKey : "");
        if (err != "") return D("ok", false, "error", err);
        jobExpected = total;
        BBLog.Write("Shared folder download started: " + name + " (" + total + " posts) -> " + target);
        return D("ok", true, "count", total, "folder", target);
    }

    // ------------------------------------------------------------ posts unticked in a preview, remembered per search
    static Dictionary<string, HashSet<long>> skips;
    static string SkipsFile { get { return Path.Combine(dataDir, "fetch-skips.json"); } }
    public static string SearchKey(string site, string mode, IEnumerable<string> inc, IEnumerable<string> exc)
    {
        Func<IEnumerable<string>, string> norm = l => string.Join(" ", l.Select(t => t.Trim().ToLowerInvariant()).Where(t => t.Length > 0).Distinct().OrderBy(t => t, StringComparer.Ordinal).ToArray());
        return site + "|" + mode + "|" + norm(inc) + "|" + norm(exc);
    }
    static Dictionary<string, HashSet<long>> Skips()
    {
        if (skips != null) return skips;
        skips = new Dictionary<string, HashSet<long>>();
        try
        {
            string skipsText = File.Exists(SkipsFile) ? BBVault.ReadText(SkipsFile) : null;
            if (skipsText != null)
                foreach (var kv in BBJson.Parse(skipsText))
                {
                    var set = new HashSet<long>();
                    foreach (var o in BFCore.Items(kv.Value)) { long v = BFCore.Long(o); if (v > 0) set.Add(v); }
                    if (set.Count > 0) skips[kv.Key] = set;
                }
        }
        catch (Exception e) { BBLog.Write("Could not read the unticked posts list: " + e.Message); }
        return skips;
    }
    static HashSet<long> SkipsFor(string key)
    {
        lock (L) { HashSet<long> s; return Skips().TryGetValue(key, out s) ? new HashSet<long>(s) : new HashSet<long>(); }
    }
    static void SetSkips(string key, IEnumerable<long> ids, bool skip)
    {
        lock (L)
        {
            var all = Skips();
            HashSet<long> s;
            if (!all.TryGetValue(key, out s)) all[key] = s = new HashSet<long>();
            foreach (var id in ids) { if (skip) s.Add(id); else s.Remove(id); }
            if (s.Count == 0) all.Remove(key);
            var o = new Dictionary<string, object>();
            foreach (var kv in all) o[kv.Key] = kv.Value.ToArray();
            try { BBVault.WriteText(SkipsFile, BBJson.Ser(o)); } catch (Exception e) { BBLog.Write("Could not save the unticked posts list: " + e.Message); }
        }
    }

    // ------------------------------------------------------------ the preview: what a search would download, page by page
    class Preview
    {
        public string Id, Key;
        public BFJobSpec Spec;
        public BFJob Job;
        public BFState St = new BFState();
        public readonly List<BFPost> Posts = new List<BFPost>();
        public readonly HashSet<long> Ids = new HashSet<long>();
        public readonly object PL = new object();          // for Posts and Ids (short); L is held while pages are read (long)
        public readonly Dictionary<string, int> Hidden = new Dictionary<string, int>();
        public readonly object L = new object();
        public string Error = "";
    }
    static Preview pv;      // the Preview the user looks at
    static Preview pc;      // the quiet count behind the number at the top of the Download page
    static Preview Find(string id)
    {
        var a = pv; if (a != null && a.Id == id) return a;
        a = pc; if (a != null && a.Id == id) return a;
        return null;
    }

    static Dictionary<string, object> PreviewStart(Dictionary<string, object> b)
    {
        string error, key;
        var spec = BuildSpec(b, false, true, out error, out key);
        if (spec == null) return D("ok", false, "error", error);
        bool count = BBJson.Bool(b, "count");
        if (count) spec.CheckTags = false;          // counting stays quick and quiet
        var p = new Preview { Id = Guid.NewGuid().ToString("N").Substring(0, 12), Key = key, Spec = spec };
        p.Job = new BFJob(spec, p.St);
        bool ok;
        try { ok = p.Job.Prepare(true); } catch (Exception e) { return D("ok", false, "error", e.Message); }
        var notes = new List<string>(); string line;
        while (p.St.Log.TryDequeue(out line)) notes.Add(line);
        if (!ok) return D("ok", false, "error", notes.Count > 0 ? notes[notes.Count - 1].Substring(Math.Min(11, notes[notes.Count - 1].Length)) : "This search can't be previewed.");
        if (count) pc = p; else pv = p;
        return D("ok", true, "id", p.Id, "notes", notes, "remembered", spec.SkipIds.Count, "site", spec.SiteKey);
    }

    static Dictionary<string, object> PostJson(Preview p, int i, HashSet<long> skip)
    {
        var x = p.Posts[i];
        string type = x.Ext == "gif" ? "gif" : (x.Ext == "mp4" || x.Ext == "webm" || x.Ext == "mkv" || x.Ext == "mov" || x.Ext == "m4v") ? "video" : x.Ext == "" ? "" : "image";
        return D("i", i, "id", x.Id, "ext", x.Ext ?? "", "type", type, "rating", x.Rating, "have", p.Job.Have(x), "skip", skip.Contains(x.Id),
                 "thumb", x.Preview != null || x.SampleUrl != null, "post", BFCore.PostUrl(p.Spec.SiteKey, x.Id), "tags", x.Tags.Take(60).ToArray(), "nt", x.Tags.Length);
    }

    // posts from number "from" on; reads more pages from the site when needed (a few pages per call at most)
    static Dictionary<string, object> PreviewMore(string id, int start, int want, bool withItems)
    {
        var p = Find(id);
        if (p == null) return D("ok", false, "error", "gone");
        lock (p.L)
        {
            int pages = 0;
            try
            {
                while (p.Posts.Count < start + want && !p.Job.PreviewDone && pages < 4)
                {
                    pages++;
                    var page = p.Job.NextPage();
                    if (page == null) break;
                    foreach (var x in page)
                    {
                        string why = p.Job.Check(x);
                        if (why == null) { lock (p.PL) if (p.Ids.Add(x.Id)) p.Posts.Add(x); }
                        else { int n; p.Hidden.TryGetValue(why, out n); p.Hidden[why] = n + 1; }
                    }
                }
            }
            catch (Exception e) { p.Error = e.Message; }
            var skip = SkipsFor(p.Key);
            var items = new List<object>();
            int total, have, unt;
            lock (p.PL)
            {
                if (withItems) for (int i = Math.Max(0, start); i < p.Posts.Count && i < start + want; i++) items.Add(PostJson(p, i, skip));
                total = p.Posts.Count;
                have = p.Posts.Count(x => p.Job.Have(x));
                unt = p.Posts.Count(x => skip.Contains(x.Id) && !p.Job.Have(x));
            }
            return D("ok", true, "items", items, "total", total, "done", p.Job.PreviewDone, "hidden", new Dictionary<string, int>(p.Hidden), "have", have, "unticked", unt,
                     "error", p.Error, "raw", total == 0 && p.Job.PreviewDone ? p.Job.RawSnippet() : "");
        }
    }

    static Dictionary<string, object> PreviewDownload(string id)
    {
        var p = Find(id);
        if (p == null) return D("ok", false, "error", "The preview is no longer there - press Preview again.");
        var skip = SkipsFor(p.Key);
        List<BFPost> keep;
        lock (p.PL) keep = p.Posts.Where(x => !skip.Contains(x.Id) && !p.Job.Have(x)).ToList();
        if (keep.Count == 0) return D("ok", false, "error", "Nothing to download: every post in the preview is unticked or already downloaded.");
        var s = p.Spec;
        try { Directory.CreateDirectory(s.Target); }
        catch (Exception e) { return D("ok", false, "error", "Couldn't create the folder: " + e.Message); }
        UseDefaultRoot();
        // exactly what the preview showed, with the same filters
        var spec = new BFJobSpec
        {
            SiteKey = s.SiteKey, Include = s.Include, Exclude = s.Exclude, Blacklist = s.Blacklist, Ratings = s.Ratings, Exts = s.Exts,
            Max = keep.Count, Delay = s.Delay, SkipKnown = s.SkipKnown, Target = s.Target, Mode = s.Mode, ImportIds = s.ImportIds,
            CheckTags = false, Sidecar = s.Sidecar, Root = s.Root, Quality = s.Quality, Account = s.Account, UA = s.UA,
            DanbooruLimit = s.DanbooruLimit, Parallel = s.Parallel, Picked = keep
        };
        Note("Saving into: " + spec.Target);
        string err = StartJob(spec, spec.Max, "download", spec.Target, spec.SiteKey);
        if (err != "") return D("ok", false, "error", err);
        BBLog.Write("Download from preview started: " + keep.Count + " posts -> " + spec.Target);
        return D("ok", true, "count", keep.Count);
    }

    // thumbnails (and a bigger picture for the viewer) come through BooruWare: many sites block them in other programs
    static string thumbDir;
    static void PreviewThumb(BBReq q, BBRes r)
    {
        var p = Find(q.Query("id"));
        int i; int.TryParse(q.Query("i"), out i);
        BFPost x = null;
        if (p != null) lock (p.PL) if (i >= 0 && i < p.Posts.Count) x = p.Posts[i];
        if (x == null) { r.Text(404, "gone"); return; }
        bool big = q.Query("big") == "1";
        bool still = x.Ext == "jpg" || x.Ext == "jpeg" || x.Ext == "png" || x.Ext == "webp" || x.Ext == "gif" || x.Ext == "bmp" || x.Ext == "avif" || x.Ext == "jfif";
        string url = big ? (x.SampleUrl ?? (still ? x.Url : null) ?? x.Preview) : (x.Preview ?? x.SampleUrl);
        if (string.IsNullOrEmpty(url)) { r.Text(404, "no picture"); return; }
        if (thumbDir == null) { thumbDir = Path.Combine(dataDir, "cache", "preview"); Directory.CreateDirectory(thumbDir); }
        string name;
        using (var sha = SHA1.Create()) name = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(url))).Replace("-", "").Substring(0, 24);
        string f = Path.Combine(thumbDir, name);
        // encrypted: preview pictures are not kept on disk (fetched, shown, and removed again)
        if (BBVault.Enabled)
        {
            var site0 = Site(p.Spec.SiteKey);
            string tmp0 = Path.Combine(thumbDir, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                BFCore.Request(url, site0.Kind == "e621" ? p.Spec.UA : BFCore.BrowserUA, site0.Base + "/", null, tmp0, 1, 30, null);
                string e0 = BFCore.MediaExt(tmp0);
                if (e0 == null) { r.Text(404, "not a picture"); return; }
                string m0 = e0 == "png" ? "image/png" : e0 == "gif" ? "image/gif" : e0 == "webp" ? "image/webp" : e0 == "mp4" ? "video/mp4" : e0 == "webm" ? "video/webm" : e0 == "avif" ? "image/avif" : "image/jpeg";
                r.Bytes(200, m0, File.ReadAllBytes(tmp0), "no-store");
            }
            catch { r.Text(502, "could not load"); }
            finally { try { if (File.Exists(tmp0)) File.Delete(tmp0); } catch { } }
            return;
        }
        if (!File.Exists(f))
        {
            var site = Site(p.Spec.SiteKey);
            string tmp = f + "." + Guid.NewGuid().ToString("N").Substring(0, 6) + ".tmp";
            try
            {
                string ua = site.Kind == "e621" ? p.Spec.UA : BFCore.BrowserUA;
                BFCore.Request(url, ua, site.Base + "/", null, tmp, 1, 30, null);
                if (BFCore.MediaExt(tmp) == null) { try { File.Delete(tmp); } catch { } r.Text(404, "not a picture"); return; }
                try { File.Move(tmp, f); } catch { try { File.Delete(tmp); } catch { } }
            }
            catch { try { File.Delete(tmp); } catch { } r.Text(502, "could not load"); return; }
        }
        string ext = BFCore.MediaExt(f) ?? "jpg";
        string mime = ext == "png" ? "image/png" : ext == "gif" ? "image/gif" : ext == "webp" ? "image/webp" : ext == "mp4" ? "video/mp4" : ext == "webm" ? "video/webm" : ext == "avif" ? "image/avif" : "image/jpeg";
        r.File(f, mime, "private, max-age=86400");
    }
    // old preview pictures go after a few days
    static void CleanThumbCache()
    {
        try
        {
            string d = Path.Combine(dataDir, "cache", "preview");
            if (!Directory.Exists(d)) return;
            foreach (var f in Directory.GetFiles(d)) { try { if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-3)) File.Delete(f); } catch { } }
        }
        catch { }
    }

    static Dictionary<string, object> StartRepair(Dictionary<string, object> b)
    {
        int ri; string folder;
        lock (L) { int.TryParse(S("root"), out ri); folder = S("folder"); }
        var roots = Roots();
        if (ri < 0 || ri >= roots.Length) ri = 0;
        if (!Directory.Exists(roots[ri])) return D("ok", false, "error", "Choose your downloads folder first.");
        var folders = new List<string>();
        if (folder == "") { folders.Add(roots[ri]); foreach (var c in Collections(roots[ri])) folders.Add(Path.Combine(roots[ri], c)); }
        else { string t = Target(ri, folder); if (t == "" || !Directory.Exists(t)) return D("ok", false, "error", "That folder doesn't exist yet."); folders.Add(t); }
        var accts = new Dictionary<string, BFAccount>();
        foreach (var k in BFCore.Sites.Keys) accts[k] = Account(k);
        var spec = new BFJobSpec { Mode = "repair", Folders = folders.ToArray(), Accounts = accts, UA = UA(), Root = roots[ri], Sidecar = B("sidecar"), Delay = Convert.ToDouble(settings["delay"]), SiteKey = S("site") };
        Note("Repairing tags for " + (folder == "" ? "the whole downloads folder (" + folders.Count + " folders)" : "the folder '" + folder + "'") + "...");
        jobExpected = 0;
        string err = StartJob(spec, 1, "repair", folder == "" ? roots[ri] : folders[0], "");
        if (err != "") return D("ok", false, "error", err);
        return D("ok", true);
    }

    static Dictionary<string, object> D(params object[] kv)
    {
        var d = new Dictionary<string, object>();
        for (int i = 0; i + 1 < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
        return d;
    }
    static Dictionary<string, object> Info()
    {
        var sites = new List<object>();
        foreach (var s in BFCore.Sites.Values) sites.Add(D("key", s.Key, "name", s.Name, "kind", s.Kind, "idLabel", s.Kind.StartsWith("gelbooru") ? "User ID" : "Username",
            "suggest", s.Kind != "gelbooru01", "favorites", true));
        var roots = Roots();
        var folders = new List<object>();
        foreach (var r in roots) folders.Add(Collections(r));
        Dictionary<string, object> opt;
        lock (L) opt = new Dictionary<string, object>(settings);
        return D("sites", sites, "settings", opt, "accounts", AccountsInfo(), "roots", roots, "folders", folders,
                 "usingDefaultRoot", BBSettings.Roots.Length == 0, "fetcherVersion", FetcherVersion);
    }

    public static void Route(BBReq q, BBRes r)
    {
        string p = q.Path;
        bool post = q.Method == "POST";
        switch (p)
        {
            case "/api/fetch/info":
                r.Obj(Info()); return;
            case "/api/fetch/settings":
                {
                    if (!post) break;
                    var b = q.BodyJson;
                    lock (L) { Merge(settings, b); SaveSettings(dataDir, settings); }
                    r.Json("{\"ok\":true}");
                    return;
                }
            case "/api/fetch/account":
                {
                    if (!post) break;
                    var b = q.BodyJson;
                    string site = BBJson.Str(b, "site");
                    if (Site(site) == null) { r.Json(400, "{}"); return; }
                    SaveAccount(dataDir, site, BBJson.Str(b, "user"), BBJson.Str(b, "key"), BBJson.Bool(b, "keepKey"));
                    BBLog.Write("Account saved for " + Site(site).Name);
                    r.Obj(D("ok", true, "accounts", AccountsInfo()));
                    return;
                }
            case "/api/fetch/test":
                {
                    if (!post) break;
                    string site = BBJson.Str(q.BodyJson, "site");
                    if (Site(site) == null) { r.Json(400, "{}"); return; }
                    var res = Test(site);
                    int dl = 0; int.TryParse(BBJson.Str(res, "danLimit"), out dl);
                    if (dl > 0) lock (L) { settings["danbooruLimit"] = dl; SaveSettings(dataDir, settings); }
                    r.Obj(res);
                    return;
                }
            case "/api/fetch/suggest":
                {
                    string site = q.Query("site"), word = q.Query("q").Trim();
                    var s = Site(site);
                    if (s == null || word.Length < 2 || word.Length > 120 || s.Kind == "gelbooru01") { r.Json("{\"ok\":true,\"rows\":[]}"); return; }
                    r.Obj(Suggest(site, word));
                    return;
                }
            case "/api/fetch/taginfo":
                {
                    if (!post) break;
                    var b = q.BodyJson;
                    string site = BBJson.Str(b, "site"), word = BBJson.Str(b, "tag").Trim();
                    var s = Site(site);
                    if (s == null || word.Length == 0 || word.Length > 120 || s.Kind == "gelbooru01") { r.Json("{\"ok\":false}"); return; }
                    r.Obj(TagInfo(site, word));
                    return;
                }
            case "/api/fetch/count":
                {
                    if (!post) break;
                    var b = q.BodyJson;
                    string site = BBJson.Str(b, "site");
                    var tags = StrList(b, "tags");
                    if (Site(site) == null || tags.Length > 40) { r.Json("{\"ok\":false}"); return; }
                    if (IsBlocked(tags)) { r.Obj(D("ok", false, "blocked", true)); return; }
                    r.Obj(Count(site, tags));
                    return;
                }
            case "/api/fetch/start":
                if (!post) break;
                r.Obj(StartDownload(q.BodyJson)); return;
            case "/api/fetch/repair":
                if (!post) break;
                r.Obj(StartRepair(q.BodyJson)); return;
            case "/api/fetch/stop":
                if (!post) break;
                if (st != null && Running) { st.Stop = true; Note("Stopping - finishing the current file first..."); }
                r.Json("{\"ok\":true}");
                return;
            case "/api/fetch/status":
                {
                    int since = 0; int.TryParse(q.Query("since"), out since);
                    r.Obj(Status(since));
                    return;
                }
            case "/api/fetch/newfolder":
                {
                    if (!post) break;
                    var b = q.BodyJson;
                    int ri = -1; int.TryParse(BBJson.Str(b, "root"), out ri);
                    string name = BBJson.Str(b, "name").Trim();
                    if (!GoodFolderName(name)) { r.Obj(D("ok", false, "error", "That name can't be used for a folder.")); return; }
                    string t = Target(ri, name);
                    if (t == "") { r.Obj(D("ok", false, "error", "Choose a downloads folder first.")); return; }
                    try { Directory.CreateDirectory(t); } catch (Exception e) { r.Obj(D("ok", false, "error", e.Message)); return; }
                    UseDefaultRoot();
                    r.Obj(D("ok", true, "folders", Collections(Roots()[ri])));
                    return;
                }
            case "/api/fetch/import":
                {
                    if (!post) break;
                    if (Running) { r.Obj(D("ok", false, "error", "Wait until the download has finished.")); return; }
                    string src = BBJson.Str(q.BodyJson, "path").Trim();
                    string msg;
                    bool ok = BBImport.FromFetcher(src, dataDir, out msg);
                    if (ok) { lock (L) settings = LoadSettings(dataDir); BBSettings.Load(); BBLibrary.Build(); }
                    r.Obj(D("ok", ok, "message", msg));
                    return;
                }
            case "/api/fetch/preview/start":
                if (!post) break;
                r.Obj(PreviewStart(q.BodyJson)); return;
            case "/api/fetch/preview/more":
                {
                    int start = 0, want = 60; int.TryParse(q.Query("from"), out start); int.TryParse(q.Query("n"), out want);
                    bool withItems = q.Query("items") != "0";
                    r.Obj(PreviewMore(q.Query("id"), start, Math.Max(10, Math.Min(withItems ? 200 : 1000, want)), withItems));
                    return;
                }
            case "/api/fetch/preview/skip":
                {
                    if (!post) break;
                    var b = q.BodyJson;
                    var cur = Find(BBJson.Str(b, "id"));
                    if (cur == null) { r.Json("{\"ok\":false}"); return; }
                    var ids = new List<long>();
                    foreach (var o in BBJson.List(b, "ids")) { long v = BFCore.Long(o); if (v > 0) ids.Add(v); }
                    SetSkips(cur.Key, ids, BBJson.Bool(b, "skip"));
                    r.Obj(D("ok", true, "unticked", SkipsFor(cur.Key).Count));
                    return;
                }
            case "/api/fetch/preview/download":
                if (!post) break;
                r.Obj(PreviewDownload(BBJson.Str(q.BodyJson, "id"))); return;
            case "/api/fetch/thumb":
                PreviewThumb(q, r); return;
            case "/api/fetch/share":
                if (!post) break;
                r.Obj(StartShare(q.BodyJson)); return;
            case "/api/fetch/detect":
                r.Obj(D("fetcher", BBImport.FindFetcher(appDir), "browser", BBImport.FindBrowser(appDir)));
                return;
        }
        r.Json(404, "{\"error\":\"not found\"}");
    }
}

// =====================================================================
//  Bringing over data from BooruBrowser and BooruFetcher (their folders are only read, never changed)
// =====================================================================
public static class BBImport
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateHardLink(string newName, string existing, IntPtr security);

    static IEnumerable<string> Candidates(string appDir)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var places = new List<string>();
        try { string parent = Path.GetDirectoryName(Path.GetFullPath(appDir).TrimEnd('\\')); if (parent != null) places.Add(parent); } catch { }
        try { places.Add(Path.GetPathRoot(Path.GetFullPath(appDir))); } catch { }
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        places.Add(Path.Combine(home, "Downloads")); places.Add(Path.Combine(home, "Desktop")); places.Add(Path.Combine(home, "Documents"));
        foreach (var di in DriveInfo.GetDrives()) { try { if (di.DriveType == DriveType.Fixed && di.IsReady) places.Add(di.RootDirectory.FullName); } catch { } }
        foreach (var pl in places)
        {
            if (pl == null || !seen.Add(pl)) continue;
            string[] subs;
            try { subs = Directory.GetDirectories(pl); } catch { continue; }
            foreach (var s in subs)
            {
                yield return s;
                // one more level, for "BooruBrowser\BooruBrowser" style folders
                string[] subs2;
                try { subs2 = Directory.GetDirectories(s); } catch { continue; }
                if (subs2.Length <= 12) foreach (var s2 in subs2) yield return s2;
            }
        }
    }
    static string Newest(string appDir, string marker, string must)
    {
        string best = ""; DateTime bestT = DateTime.MinValue;
        string self = Path.GetFullPath(appDir).TrimEnd('\\');
        foreach (var c in Candidates(appDir))
        {
            try
            {
                if (string.Equals(Path.GetFullPath(c).TrimEnd('\\'), self, StringComparison.OrdinalIgnoreCase)) continue;
                string f = Path.Combine(c, marker);
                if (!File.Exists(f)) continue;
                if (must != null && !Directory.Exists(Path.Combine(c, must)) && !File.Exists(Path.Combine(c, must))) continue;
                DateTime t = File.GetLastWriteTime(f);
                if (t > bestT) { bestT = t; best = c; }
            }
            catch { }
        }
        return best;
    }
    public static string FindBrowser(string appDir) { return Newest(appDir, "BooruBrowser.ps1", "data"); }
    public static string FindFetcher(string appDir)
    {
        string a = Newest(appDir, "BooruFetcher.settings.json", null);
        return a != "" ? a : Newest(appDir, "BooruFetch.settings.json", null);
    }

    static void CopyFile(string from, string to)
    {
        if (!File.Exists(from)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(to));
        File.Copy(from, to, true);
    }
    static void CopyDir(string from, string to)
    {
        if (!Directory.Exists(from)) return;
        Directory.CreateDirectory(to);
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
    }
    // thumbnails: linked instead of copied when both folders are on the same drive (instant, no extra space)
    static int LinkOrCopyDir(string from, string to)
    {
        int n = 0;
        if (!Directory.Exists(from)) return 0;
        Directory.CreateDirectory(to);
        bool sameDrive = string.Equals(Path.GetPathRoot(Path.GetFullPath(from)), Path.GetPathRoot(Path.GetFullPath(to)), StringComparison.OrdinalIgnoreCase);
        foreach (var d in Directory.GetDirectories(from)) n += LinkOrCopyDir(d, Path.Combine(to, Path.GetFileName(d)));
        foreach (var f in Directory.GetFiles(from))
        {
            string dest = Path.Combine(to, Path.GetFileName(f));
            if (File.Exists(dest)) continue;
            try
            {
                if (!(sameDrive && CreateHardLink(dest, f, IntPtr.Zero))) File.Copy(f, dest, false);
                n++;
            }
            catch { }
        }
        return n;
    }

    // folders, favorites, settings, password, phone certificate, addons and thumbnails
    public static bool FromBrowser(string src, string dataDir, out string message)
    {
        message = "";
        try
        {
            string from = Path.Combine(src, "data");
            if (!File.Exists(Path.Combine(src, "BooruBrowser.ps1")) || !Directory.Exists(from)) { message = "That is not a BooruBrowser folder."; return false; }
            Directory.CreateDirectory(dataDir);
            foreach (var f in new string[] { "library.json", "library.json.bak", "settings.json", "auth.json", "addons.json", "tray-hint-shown" })
                CopyFile(Path.Combine(from, f), Path.Combine(dataDir, f));
            CopyDir(Path.Combine(from, "addons"), Path.Combine(dataDir, "addons"));
            CopyDir(Path.Combine(from, "cert"), Path.Combine(dataDir, "cert"));
            string oldCa = Path.Combine(dataDir, "cert", "BooruBrowser-CA.cer"), newCa = Path.Combine(dataDir, "cert", "BooruWare-CA.cer");
            if (File.Exists(oldCa)) { if (File.Exists(newCa)) File.Delete(newCa); File.Move(oldCa, newCa); }
            int thumbs = LinkOrCopyDir(Path.Combine(from, "thumbs"), Path.Combine(dataDir, "thumbs"));
            message = "BooruBrowser: folders, favorites, settings, password, phone access and addons brought over (" + thumbs + " thumbnails).";
            BBLog.Write("Imported from BooruBrowser at " + src + " (" + thumbs + " thumbnails)");
            return true;
        }
        catch (Exception e) { message = "Bringing over BooruBrowser's data failed: " + e.Message; BBLog.Write(message); return false; }
    }

    // options, blacklists, accounts (API keys get encrypted) and the downloads folder
    public static bool FromFetcher(string src, string dataDir, out string message)
    {
        message = "";
        try
        {
            string f = Path.Combine(src, "BooruFetcher.settings.json");
            if (!File.Exists(f)) f = Path.Combine(src, "BooruFetch.settings.json");
            if (!File.Exists(f)) { message = "No BooruFetcher settings were found in that folder."; return false; }
            var d = BBJson.Parse(File.ReadAllText(f, Encoding.UTF8).TrimStart('\uFEFF'));
            if (d.Count == 0) { message = "BooruFetcher's settings file could not be read."; return false; }
            Directory.CreateDirectory(dataDir);

            // where the downloads are: added to the library (Settings > Library) if it isn't there yet
            string lib = BBJson.Str(d, "LibraryRoot").Trim();
            int ri = 0;
            if (lib != "" && Directory.Exists(lib))
            {
                string full = Path.GetFullPath(lib).TrimEnd('\\');
                var roots = new List<string>(BBSettings.Roots);
                int at = roots.FindIndex(x => string.Equals(Path.GetFullPath(x).TrimEnd('\\'), full, StringComparison.OrdinalIgnoreCase));
                if (at < 0) { roots.Add(full); BBSettings.Roots = roots.ToArray(); BBSettings.Save(); at = roots.Count - 1; }
                ri = at;
            }

            var opt = new Dictionary<string, object>();
            opt["site"] = BBJson.Str(d, "Site"); opt["mode"] = BBJson.Str(d, "Mode"); opt["root"] = ri; opt["folder"] = BBJson.Str(d, "Folder");
            opt["include"] = BBJson.Str(d, "Include"); opt["exclude"] = BBJson.Str(d, "Exclude");
            foreach (var k in new string[] { "Safe", "Questionable", "Explicit", "Images", "Gifs", "Videos", "SkipKnown", "CheckTags", "Sidecar" })
                if (d.ContainsKey(k)) opt[char.ToLowerInvariant(k[0]) + k.Substring(1)] = BBJson.Bool(d, k);
            foreach (var k in new string[] { "MaxFiles", "Delay", "DanbooruLimit", "Quality", "BlacklistAll" })
                if (d.ContainsKey(k)) opt[char.ToLowerInvariant(k[0]) + k.Substring(1)] = d[k];
            var bl = d.ContainsKey("Blacklist") ? d["Blacklist"] as Dictionary<string, object> : null;
            if (bl != null) opt["blacklist"] = bl;
            var merged = new Dictionary<string, object>();
            string fj = Path.Combine(dataDir, "fetch.json");
            // keep what is there already, then lay BooruFetcher's options on top
            var cur = File.Exists(fj) ? BBJson.Parse(File.ReadAllText(fj, Encoding.UTF8)) : new Dictionary<string, object>();
            foreach (var kv in cur) merged[kv.Key] = kv.Value;
            foreach (var kv in opt) merged[kv.Key] = kv.Value;
            File.WriteAllText(fj, BBJson.Ser(merged), new UTF8Encoding(false));

            int accounts = 0;
            var acc = d.ContainsKey("Accounts") ? d["Accounts"] as Dictionary<string, object> : null;
            if (acc != null)
                foreach (var kv in acc)
                {
                    var a = kv.Value as Dictionary<string, object>;
                    if (a == null || BBFetch.Site(kv.Key) == null) continue;
                    string u = BBJson.Str(a, "User"), k = BBJson.Str(a, "Key");
                    if (u == "" && k == "") continue;
                    BBFetch.SaveAccount(dataDir, kv.Key, u, k, false);
                    accounts++;
                }
            message = "BooruFetcher: options, blacklists and " + accounts + " site account" + (accounts == 1 ? "" : "s") + " brought over" + (lib != "" ? "; downloads folder: " + lib : "") + ".";
            BBLog.Write("Imported from BooruFetcher at " + src + " (" + accounts + " accounts)");
            return true;
        }
        catch (Exception e) { message = "Bringing over BooruFetcher's settings failed: " + e.Message; BBLog.Write(message); return false; }
    }

    // first start: called by BooruWare.ps1 before the engine starts
    public static string FirstRun(string appDir, string browserDir, string fetcherDir)
    {
        string dataDir = Path.Combine(appDir, "data");
        Directory.CreateDirectory(dataDir);
        BBLog.File = Path.Combine(dataDir, "log.txt");
        BBSettings.File = Path.Combine(dataDir, "settings.json");
        var msgs = new List<string>();
        string m;
        if (!string.IsNullOrEmpty(browserDir)) { FromBrowser(browserDir, dataDir, out m); msgs.Add(m); }
        BBSettings.Load();
        if (!string.IsNullOrEmpty(fetcherDir)) { FromFetcher(fetcherDir, dataDir, out m); msgs.Add(m); }
        return string.Join("\n\n", msgs.ToArray());
    }
}
