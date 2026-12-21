// =====================================================================
//  BooruWare downloader - Copyright (c) 2026 Badraccoon404 (badraccoon404@gmail.com). All rights reserved.
//
//  Talks to the booru sites and downloads posts. This is BooruFetcher's logic, rewritten in C#
//  so it runs inside the BooruWare engine: much faster than PowerShell, and it downloads several
//  files at once while the next result page is already being read.
//  The files it writes are exactly the same as BooruFetcher's (site_id.ext, "image tags\
//  _BooruFetch_index.jsonl", optional .txt tag files and _BooruFetch_tag_types\<site>.tsv), so old
//  downloads, BooruFetcher and the library all keep working together.
// =====================================================================
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;

public class BFSite
{
    public string Key, Name, Kind, Base, Api, Auto, DefaultRating;
    public int PerPage;
}

public class BFPost
{
    public long Id;
    public string Url, Md5 = "", Ext = "", Rating = "unknown", SampleUrl, Preview;    // Preview = the site's small thumbnail
    public string[] Tags = new string[0];
    public long Size;
    public bool NeedsDetail;
    public Dictionary<string, string> Categories;
    // related posts: the parent post (0 = none) and, on e621, the pools (comics) it's in. RelKnown: the site said (so it's saved)
    public long Parent;
    public long[] Pools;
    public bool RelKnown;
}

public class BFAccount
{
    public string User = "", Key = "";
    public BFAccount() { }
    public BFAccount(string u, string k) { User = (u ?? "").Trim(); Key = (k ?? "").Trim(); }
    public bool Full { get { return User.Length > 0 && Key.Length > 0; } }
}

// what a running job shares with the Download page
public class BFState
{
    public volatile bool Stop;
    public volatile bool Done;
    public volatile string Status = "";
    public volatile string EstText = "";
    public int Downloaded, Seen, Skipped, Filtered, Blocked, Failed, DanLimit, Max, InFlight;
    public readonly ConcurrentQueue<string> Log = new ConcurrentQueue<string>();
    public void Write(string m) { Log.Enqueue("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + m); }
    // sleeps, but wakes up early when the job is stopped
    public void Sleep(int ms)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (!Stop)
        {
            int left = (int)(until - DateTime.UtcNow).TotalMilliseconds;
            if (left <= 0) return;
            Thread.Sleep(Math.Min(left, 100));
        }
    }
}

// keeps requests to a site's API (pages, tag lookups) spaced out, also when several downloads run at once
public class BFLimiter
{
    readonly object L = new object();
    DateTime next = DateTime.MinValue;
    public void Wait(int gapMs, BFState st)
    {
        lock (L)
        {
            var now = DateTime.UtcNow;
            if (next > now)
            {
                if (st != null) st.Sleep((int)(next - now).TotalMilliseconds);
                else Thread.Sleep((int)(next - now).TotalMilliseconds);
            }
            next = DateTime.UtcNow.AddMilliseconds(Math.Max(0, gapMs));
        }
    }
}

public class BFException : Exception { public BFException(string m) : base(m) { } }

public class BFSugg { public string Name, Ant, Cat; public long Count; }

public class BFCore
{
    public static readonly string BrowserUA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
    public static readonly Dictionary<string, BFSite> Sites = new Dictionary<string, BFSite>();
    public static readonly string SiteRx;
    static BFCore()
    {
        Add("danbooru", "Danbooru", "danbooru", "https://danbooru.donmai.us", null, null, 0, null);
        Add("e621", "e621", "e621", "https://e621.net", null, null, 0, null);
        Add("gelbooru", "Gelbooru", "gelbooru", "https://gelbooru.com", "https://gelbooru.com/index.php", null, 0, null);
        Add("rule34", "Rule34", "gelbooru", "https://rule34.xxx", "https://api.rule34.xxx/index.php", "https://api.rule34.xxx/autocomplete.php", 0, null);
        Add("hypnohub", "Hypnohub", "gelbooru", "https://hypnohub.net", "https://hypnohub.net/index.php", null, 0, null);
        Add("safebooru", "Safebooru", "gelbooru", "https://safebooru.org", "https://safebooru.org/index.php", null, 0, null);
        // old Gelbooru 0.1 sites (booru.org) have no API - their web pages are read instead
        Add("censored", "Censoredbooru", "gelbooru01", "https://censored.booru.org", null, null, 20, null);
        // Realbooru switched its API off. Everything there is adult content.
        Add("realbooru", "Realbooru", "gelbooru01", "https://realbooru.com", null, null, 42, "explicit");
        Add("yandere", "yande.re", "moebooru", "https://yande.re", null, null, 0, null);
        Add("konachan", "Konachan", "moebooru", "https://konachan.com", null, null, 0, null);
        SiteRx = string.Join("|", Sites.Keys.ToArray());
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        ServicePointManager.DefaultConnectionLimit = Math.Max(ServicePointManager.DefaultConnectionLimit, 24);
        ServicePointManager.Expect100Continue = false;
    }
    static void Add(string key, string name, string kind, string bas, string api, string auto, int perPage, string defRating)
    {
        Sites[key] = new BFSite { Key = key, Name = name, Kind = kind, Base = bas, Api = api, Auto = auto, PerPage = perPage, DefaultRating = defRating };
    }

    // Permanent safety filter: content involving minors is never downloaded or suggested.
    public static readonly HashSet<string> Blocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "loli","lolicon","shota","shotacon","toddlercon","child","children","female_child","male_child",
        "kid","kids","toddler","baby","infant","young","younger","cub","underage","preteen","minor",
        "aged_down","age_regression","teen","teenager","young_female","young_male","elementary_school",
        "elementary_school_student","kindergarten","kindergartener","grade_school","child_on_child",
        "loli_focus","shota_focus","younger_female","younger_male","petite_child","prepubescent" };
    public static bool IsBlocked(IEnumerable<string> tags)
    {
        if (tags == null) return false;
        foreach (var t in tags) if (t != null && Blocked.Contains(t)) return true;
        return false;
    }

    // ------------------------------------------------------------ small helpers
    public static string Enc(string s) { return s == null ? "" : Uri.EscapeDataString(s); }
    public static string Rating(string r)
    {
        if (string.IsNullOrEmpty(r)) return "unknown";
        char c = char.ToLowerInvariant(r[0]);
        if (c == 'g' || c == 's') return "safe";
        if (c == 'q') return "questionable";
        if (c == 'e') return "explicit";
        return "unknown";
    }
    public static string Ext(string url, string ext)
    {
        if (!string.IsNullOrEmpty(ext)) return ext.ToLowerInvariant().TrimStart('.');
        if (string.IsNullOrEmpty(url)) return "";
        string path = url.Split('?')[0];
        string e;
        try { e = Path.GetExtension(path); } catch { return ""; }
        return string.IsNullOrEmpty(e) ? "" : e.TrimStart('.').ToLowerInvariant();
    }
    public static string FixUrl(string u, string bas)
    {
        if (string.IsNullOrEmpty(u)) return null;
        if (u.StartsWith("//")) return "https:" + u;
        if (u.StartsWith("/")) return bas + u;
        return u;
    }
    public static string Str(object o) { return o == null ? "" : Convert.ToString(o, CultureInfo.InvariantCulture); }
    public static long Long(object o)
    {
        if (o == null) return 0;
        long n; return long.TryParse(Str(o), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : 0;
    }
    public static bool Truthy(object o)
    {
        if (o == null) return false;
        if (o is bool) return (bool)o;
        string s = Str(o);
        return s.Length > 0 && s != "0" && !s.Equals("false", StringComparison.OrdinalIgnoreCase);
    }
    // a nested value like "files.meta.size" from JSON (dictionaries) or XML (attributes)
    public static object Prop(object o, string path)
    {
        foreach (var k in path.Split('.'))
        {
            if (o == null) return null;
            var x = o as XmlElement;
            if (x != null) { string v = x.GetAttribute(k); if (v == "") return null; o = v; continue; }
            var d = o as IDictionary<string, object>;
            if (d == null) return null;
            object v2; if (!d.TryGetValue(k, out v2)) return null;
            o = v2;
        }
        return o;
    }
    public static bool Has(object o, string k) { var d = o as IDictionary<string, object>; return d != null && d.ContainsKey(k); }
    // like PowerShell's @(...): a list of the items, or of the one thing
    public static List<object> Items(object o)
    {
        var res = new List<object>();
        if (o == null) return res;
        if (o is string || o is IDictionary<string, object> || o is XmlNode) { res.Add(o); return res; }
        var e = o as IEnumerable;
        if (e != null) { foreach (var x in e) res.Add(x); return res; }
        res.Add(o);
        return res;
    }
    public static string[] Split(string s)
    {
        var res = new List<string>();
        if (s == null) return res.ToArray();
        foreach (var t in s.Split(' ')) if (t.Length > 0) res.Add(t);
        return res.ToArray();
    }
    public static string Size(double b)
    {
        var c = CultureInfo.InvariantCulture;
        if (b >= 1099511627776.0) return (b / 1099511627776.0).ToString("N2", c) + " TB";
        if (b >= 1073741824.0) return (b / 1073741824.0).ToString("N1", c) + " GB";
        if (b >= 1048576.0) return (b / 1048576.0).ToString("N0", c) + " MB";
        return (b / 1024.0).ToString("N0", c) + " KB";
    }
    public static string N0(double n) { return n.ToString("N0", CultureInfo.InvariantCulture); }
    public static string PostUrl(string siteKey, long id)
    {
        var s = Sites[siteKey];
        if (s.Kind.StartsWith("gelbooru")) return s.Base + "/index.php?page=post&s=view&id=" + id;
        if (s.Kind == "moebooru") return s.Base + "/post/show/" + id;
        return s.Base + "/posts/" + id;
    }
    // Danbooru wants login+api_key in the address, Gelbooru-style sites user_id+api_key, e621 a header
    public static string AuthQuery(string siteKey, BFAccount a)
    {
        if (a == null || !a.Full) return "";
        string kind = Sites[siteKey].Kind;
        if (kind == "e621") return "";
        if (kind == "gelbooru") return "&user_id=" + Enc(a.User) + "&api_key=" + Enc(a.Key);
        return "&login=" + Enc(a.User) + "&api_key=" + Enc(a.Key);
    }
    public static string AuthHeader(string siteKey, BFAccount a)
    {
        if (a == null || Sites[siteKey].Kind != "e621" || !a.Full) return null;
        return "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(a.User + ":" + a.Key));
    }
    public static string HtmlDecode(string s) { return WebUtility.HtmlDecode(s); }
    static string UrlTag(string raw)
    {
        string t = HtmlDecode(raw).Replace('+', ' ');
        try { t = Uri.UnescapeDataString(t); } catch { }
        return t;
    }

    // ------------------------------------------------------------ http
    static HttpWebRequest NewRequest(string url, string ua, string referer, string auth, int timeoutSec)
    {
        var req = (HttpWebRequest)WebRequest.Create(url);
        req.UserAgent = ua;
        req.Accept = "*/*";
        if (!string.IsNullOrEmpty(referer)) req.Referer = referer;
        if (!string.IsNullOrEmpty(auth)) req.Headers[HttpRequestHeader.Authorization] = auth;
        req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
        req.Timeout = timeoutSec * 1000;
        req.ReadWriteTimeout = timeoutSec * 1000;
        req.KeepAlive = true;
        return req;
    }
    // one request with retries; text back, or (with outFile) the body saved to that file
    public static string Request(string url, string ua, string referer, string auth, string outFile, int retries, int timeoutSec, BFState st)
    {
        if (outFile != null) timeoutSec = 300;
        int attempt = 0;
        while (true)
        {
            attempt++;
            try
            {
                var req = NewRequest(url, ua, referer, auth, timeoutSec);
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var s = resp.GetResponseStream())
                {
                    if (outFile != null)
                    {
                        using (var fs = new FileStream(outFile, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                        {
                            var buf = new byte[1 << 16]; int n;
                            while ((n = s.Read(buf, 0, buf.Length)) > 0)
                            {
                                if (st != null && st.Stop && st.Done) throw new BFException("stopped");
                                fs.Write(buf, 0, n);
                            }
                        }
                        return "";
                    }
                    using (var ms = new MemoryStream())
                    {
                        s.CopyTo(ms);
                        return Encoding.UTF8.GetString(ms.ToArray());
                    }
                }
            }
            catch (WebException ex)
            {
                int code = 0;
                var r = ex.Response as HttpWebResponse;
                if (r != null) { try { code = (int)r.StatusCode; } catch { } try { r.Close(); } catch { } }
                bool retryable = code == 0 || code == 429 || code >= 500;
                if (retryable && attempt <= retries && (st == null || !st.Stop))
                {
                    int wait = Math.Min(60, 5 * attempt * attempt) * 1000;
                    if (st != null) st.Sleep(wait); else Thread.Sleep(wait);
                    continue;
                }
                if (code == 401 || code == 403) throw new BFException("Access denied by the site (HTTP " + code + "). Check your username/ID and API key in Settings > Site accounts.");
                if (code == 429) throw new BFException("The site says we are going too fast (HTTP 429). Try a higher wait time in the options.");
                if (code > 0) throw new BFException("The site answered with an error (HTTP " + code + ").");
                throw new BFException(ex.Message);
            }
            catch (IOException ex)
            {
                if (attempt <= retries && (st == null || !st.Stop)) { if (st != null) st.Sleep(5000 * attempt); else Thread.Sleep(5000 * attempt); continue; }
                throw new BFException(ex.Message);
            }
        }
    }

    // size of a file on the server without downloading it (0 = unknown)
    public static long RemoteSize(string url, string ua, string referer)
    {
        foreach (var method in new string[] { "HEAD", "RANGE" })
        {
            try
            {
                var req = NewRequest(url, ua, referer, null, 15);
                if (method == "HEAD") req.Method = "HEAD"; else req.AddRange(0, 0);
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    string cr = resp.Headers["Content-Range"];
                    if (cr != null) { var m = Regex.Match(cr, @"/(\d+)\s*$"); if (m.Success) return long.Parse(m.Groups[1].Value); }
                    if (resp.ContentLength > 1) return resp.ContentLength;
                }
            }
            catch { }
        }
        return 0;
    }

    // ------------------------------------------------------------ the core of one job or task
    public string Root;                       // downloads folder (for the tag type lists)
    public BFState St;
    public BFLimiter Lim = new BFLimiter();
    public string LastRaw = "";

    public BFCore(string root, BFState st) { Root = root; St = st; }
    bool Stopped { get { return St != null && St.Stop; } }
    void Pause(int ms) { if (ms <= 0) return; if (St != null) St.Sleep(ms); else Thread.Sleep(ms); }
    void SetStatus(string s) { if (St != null) St.Status = s; }

    public string Get(string url, string ua, string referer = null, string auth = null, int retries = 3, int timeoutSec = 30)
    {
        return Request(url, ua, referer, auth, null, retries, timeoutSec, St);
    }

    // JSON or XML; null when empty
    public object Parse(string text)
    {
        if (text == null) return null;
        string t = text.Trim();
        LastRaw = t;
        if (t.Length == 0) return null;
        if (t[0] == '<')
        {
            try { var x = new XmlDocument(); x.XmlResolver = null; x.LoadXml(t); return x; }
            catch { throw new BFException("The site sent a web page instead of data (it may be down, or it wants a login/API key)."); }
        }
        try { return new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 100 }.DeserializeObject(t); }
        catch { throw new BFException("The site sent something I couldn't read: " + t.Substring(0, Math.Min(140, t.Length))); }
    }
    public string RawSnippet()
    {
        string r = LastRaw ?? "";
        if (r.Length == 0) return "(empty reply)";
        return Regex.Replace(r.Substring(0, Math.Min(300, r.Length)), @"\s+", " ");
    }

    // ------------------------------------------------------------ one page of search results
    public List<BFPost> GetPage(string siteKey, IList<string> queryTags, BFAccount acct, long beforeId, int limit, string ua, int retries = 3, int pageNo = 1)
    {
        var site = Sites[siteKey];
        string auth = AuthQuery(siteKey, acct);
        string hdr = AuthHeader(siteKey, acct);
        var result = new List<BFPost>();
        var qt = new List<string>();
        if (queryTags != null) foreach (var t in queryTags) if (!string.IsNullOrEmpty(t)) qt.Add(t);
        string tagText = string.Join(" ", qt.ToArray());

        if (site.Kind == "gelbooru01")
        {
            // search results page: tags and rating come from each thumbnail's hover text; the file link from the post page later
            string tq = tagText.Length > 0 ? tagText : "all";
            int per = site.PerPage > 0 ? site.PerPage : 20;
            string url = site.Base + "/index.php?page=post&s=list&tags=" + Enc(tq) + "&pid=" + ((pageNo - 1) * per);
            string html = Get(url, BrowserUA, site.Base + "/", null, retries);
            LastRaw = Regex.Replace(Regex.Replace(html, "<[^>]+>", " "), @"\s+", " ").Trim();
            var seenIds = new HashSet<long>();
            foreach (Match m in Regex.Matches(html, @"href=""[^""]*?page=post(?:&amp;|&)s=view(?:&amp;|&)id=(\d+)[^""]*""", RegexOptions.IgnoreCase))
            {
                long id = long.Parse(m.Groups[1].Value);
                int start = m.Index + m.Length;
                string after = html.Substring(start, Math.Min(800, html.Length - start));
                var im = Regex.Match(after, "<img[^>]*>", RegexOptions.IgnoreCase);
                if (!im.Success) continue;
                var tm = Regex.Match(im.Value, @"title=""([^""]*)""", RegexOptions.IgnoreCase);
                if (!tm.Success) continue;
                if (!seenIds.Add(id)) continue;
                string title = HtmlDecode(tm.Groups[1].Value);
                var tags = new List<string>(); string rt = "";
                // Censoredbooru: "tag tag score:N rating:X"   Realbooru: "tag, tag, tag"
                IEnumerable<string> toks = title.Contains(",")
                    ? title.Split(',').Select(x => Regex.Replace(x.Trim(), @"\s+", "_"))
                    : Regex.Split(title, @"\s+");
                foreach (var tok in toks)
                {
                    if (string.IsNullOrEmpty(tok)) continue;
                    if (tok.StartsWith("rating:", StringComparison.OrdinalIgnoreCase)) rt = tok.Substring(7);
                    else if (tok.StartsWith("score:", StringComparison.OrdinalIgnoreCase)) { }
                    else tags.Add(tok);
                }
                if (rt == "" && site.DefaultRating != null) rt = site.DefaultRating;
                var sm = Regex.Match(im.Value, @"src=""([^""]+)""", RegexOptions.IgnoreCase);
                string thumb = sm.Success ? FixUrl(HtmlDecode(sm.Groups[1].Value), site.Base) : null;
                result.Add(new BFPost { Id = id, Url = null, Rating = Rating(rt), Tags = tags.ToArray(), NeedsDetail = true, Preview = thumb });
            }
            return result;
        }

        if (site.Kind == "moebooru")
        {
            string url = site.Base + "/post.json?limit=" + limit + "&page=" + pageNo + "&tags=" + Enc(tagText);
            var data = Parse(Get(url, ua, null, null, retries));
            foreach (var p in Items(data))
            {
                if (p == null || !Truthy(Prop(p, "id"))) continue;
                string fu = Str(Prop(p, "file_url")), smp = Str(Prop(p, "sample_url"));
                if (smp == fu) smp = "";
                result.Add(new BFPost
                {
                    Id = Long(Prop(p, "id")), Url = FixUrl(fu, site.Base), Md5 = Str(Prop(p, "md5")),
                    Ext = Ext(fu, Str(Prop(p, "file_ext"))), Rating = Rating(Str(Prop(p, "rating"))),
                    Tags = Split(Str(Prop(p, "tags"))), Size = Long(Prop(p, "file_size")),
                    SampleUrl = smp != "" ? FixUrl(smp, site.Base) : null, Preview = FixUrl(Str(Prop(p, "preview_url")), site.Base),
                    Parent = Long(Prop(p, "parent_id")), RelKnown = true
                });
            }
            return result;
        }

        if (site.Kind == "danbooru" || site.Kind == "e621")
        {
            string url = site.Base + "/posts.json?limit=" + limit + "&tags=" + Enc(tagText) + auth;
            if (beforeId > 0) url += "&page=b" + beforeId;
            var data = Parse(Get(url, ua, null, hdr, retries));
            var dd = data as IDictionary<string, object>;
            if (dd != null && dd.ContainsKey("success") && !Truthy(dd["success"])) throw new BFException("Site error: " + Str(Prop(dd, "message")));
            List<object> posts = (site.Kind == "e621" && dd != null && dd.ContainsKey("posts")) ? Items(dd["posts"]) : Items(data);
            foreach (var p in posts)
            {
                if (!Has(p, "id") || Prop(p, "id") == null) continue;
                var cat = new Dictionary<string, string>();
                string fu = null, md5 = "", ext = "", smp = null, prev = null; long size = 0;
                var tags = new List<string>();
                if (site.Kind == "e621")
                {
                    if (Truthy(Prop(p, "flags.deleted")) || Truthy(Prop(p, "is_deleted"))) continue;
                    object tv = Prop(p, "tags");
                    if (tv is string) tags.AddRange(Split((string)tv));
                    else if (tv is IDictionary<string, object>)
                    {
                        foreach (var kv in (IDictionary<string, object>)tv)
                        {
                            string cn = Category("e621", kv.Key);
                            foreach (var t in Items(kv.Value)) { string ts = Str(t); if (ts.Length == 0) continue; tags.Add(ts); if (cn != null) cat[ts] = cn; }
                        }
                    }
                    else foreach (var t in Items(tv)) { string ts = Str(t); if (ts.Length > 0) tags.Add(ts); }
                    // old layout file.url / file.md5 / file.ext, new layout files.original.url / files.meta.md5 / files.meta.ext
                    if (Prop(p, "file") != null) { fu = Str(Prop(p, "file.url")); md5 = Str(Prop(p, "file.md5")); ext = Str(Prop(p, "file.ext")); }
                    if (Prop(p, "files") != null)
                    {
                        if (string.IsNullOrEmpty(fu)) fu = Str(Prop(p, "files.original.url"));
                        if (md5 == "") md5 = Str(Prop(p, "files.meta.md5"));
                        if (ext == "") ext = Str(Prop(p, "files.meta.ext"));
                    }
                    if (string.IsNullOrEmpty(fu) && md5.Length >= 4 && ext != "")
                        fu = "https://static1.e621.net/data/" + md5.Substring(0, 2) + "/" + md5.Substring(2, 2) + "/" + md5 + "." + ext;
                    size = Long(Prop(p, "file.size"));
                    if (size <= 0) size = Long(Prop(p, "files.meta.size"));
                    if (size <= 0) size = Long(Prop(p, "files.original.size"));
                    if (Truthy(Prop(p, "sample.has"))) smp = Str(Prop(p, "sample.url"));
                    if (string.IsNullOrEmpty(smp)) smp = Str(Prop(p, "files.sample.url"));
                    prev = Str(Prop(p, "preview.url"));
                    if (prev == "") prev = Str(Prop(p, "files.preview.url"));
                    if (prev == "") prev = smp;
                }
                else
                {
                    tags.AddRange(Split(Str(Prop(p, "tag_string"))));
                    fu = Str(Prop(p, "file_url")); md5 = Str(Prop(p, "md5")); ext = Str(Prop(p, "file_ext"));
                    size = Long(Prop(p, "file_size"));
                    smp = Str(Prop(p, "large_file_url"));
                    prev = Str(Prop(p, "preview_file_url"));
                    if (prev == "") prev = smp;
                    foreach (var f in new string[][] { new[] { "tag_string_artist", "artist" }, new[] { "tag_string_copyright", "copyright" },
                        new[] { "tag_string_character", "character" }, new[] { "tag_string_general", "general" }, new[] { "tag_string_meta", "meta" } })
                        foreach (var t in Split(Str(Prop(p, f[0])))) cat[t] = f[1];
                }
                if (!string.IsNullOrEmpty(smp) && smp == fu) smp = null;
                long parent = site.Kind == "e621" ? Long(Prop(p, "relationships.parent_id")) : Long(Prop(p, "parent_id"));
                long[] pools = site.Kind == "e621" ? Items(Prop(p, "pools")).Select(x => Long(x)).Where(x => x > 0).Distinct().ToArray() : null;
                result.Add(new BFPost
                {
                    Id = Long(Prop(p, "id")), Url = FixUrl(fu, site.Base), Md5 = md5 ?? "", Ext = Ext(fu, ext),
                    Rating = Rating(Str(Prop(p, "rating"))), Tags = tags.ToArray(), Size = size,
                    SampleUrl = string.IsNullOrEmpty(smp) ? null : FixUrl(smp, site.Base), Categories = cat,
                    Preview = string.IsNullOrEmpty(prev) ? null : FixUrl(prev, site.Base),
                    Parent = parent, Pools = pools != null && pools.Length > 0 ? pools : null, RelKnown = true
                });
            }
            return result;
        }

        // Gelbooru-style API
        var q2 = new List<string>(qt);
        if (beforeId > 0) q2.Add("id:<" + beforeId);
        string gurl = site.Api + "?page=dapi&s=post&q=index&json=1&limit=" + limit + "&pid=0&tags=" + Enc(string.Join(" ", q2.ToArray())) + auth;
        var gdata = Parse(Get(gurl, ua, null, null, retries));
        var gposts = new List<object>();
        var xd = gdata as XmlDocument;
        if (xd != null)
        {
            var root = xd.DocumentElement;
            if (root.LocalName == "response" && root.GetAttribute("success") == "false") throw new BFException("Site error: " + root.GetAttribute("reason") + " " + root.InnerText);
            foreach (XmlNode n in root.SelectNodes("post")) gposts.Add(n);
        }
        else if (gdata != null)
        {
            var arr = Items(gdata);
            if (arr.Count == 1 && Has(arr[0], "post")) gposts = Items(Prop(arr[0], "post"));
            else if (arr.Count == 1 && Has(arr[0], "@attributes")) gposts = new List<object>();
            else if (arr.Count == 1 && Has(arr[0], "success") && !Truthy(Prop(arr[0], "success"))) throw new BFException("Site error: " + Str(Prop(arr[0], "message")));
            else gposts = arr;
        }
        foreach (var p in gposts)
        {
            if (p == null) continue;
            string id = Str(Prop(p, "id")), fu = Str(Prop(p, "file_url")), md5 = Str(Prop(p, "md5"));
            if (md5 == "" && !(p is XmlElement)) md5 = Str(Prop(p, "hash"));
            if (id == "") continue;
            string smp = Str(Prop(p, "sample_url"));
            if (smp == fu) smp = "";
            result.Add(new BFPost
            {
                Id = Long(id), Url = FixUrl(fu, site.Base), Md5 = md5, Ext = Ext(fu, ""), Rating = Rating(Str(Prop(p, "rating"))),
                Tags = Split(Str(Prop(p, "tags"))), Size = Long(Prop(p, "file_size")), SampleUrl = smp != "" ? FixUrl(smp, site.Base) : null,
                Preview = FixUrl(Str(Prop(p, "preview_url")) != "" ? Str(Prop(p, "preview_url")) : smp, site.Base),
                Parent = Long(Prop(p, "parent_id")), RelKnown = true
            });
        }
        return result;
    }

    // ------------------------------------------------------------ tag suggestions
    public List<BFSugg> Suggestions(string siteKey, string prefix, BFAccount acct, string ua)
    {
        var site = Sites[siteKey];
        var items = new List<BFSugg>();
        Action<object, object, object, object> add = (n, c, ant, cat) =>
        {
            string ns = Str(n);
            if (ns.Length == 0 || ns.Contains(":")) return;
            items.Add(new BFSugg { Name = ns, Count = Long(c), Ant = Str(ant), Cat = Category(site.Kind, cat) ?? "" });
        };
        if (site.Kind == "gelbooru01") return items;
        if (site.Kind == "moebooru")
        {
            var data = Parse(Get(site.Base + "/tag.json?limit=20&order=count&name=" + Enc(prefix + "*"), ua, null, null, 0, 10));
            foreach (var t in Items(data)) if (Str(Prop(t, "name")) != "") add(Prop(t, "name"), Prop(t, "count"), "", Prop(t, "type"));
        }
        else if (site.Kind == "danbooru" || site.Kind == "e621")
        {
            try
            {
                string url = site.Kind == "danbooru"
                    ? site.Base + "/autocomplete.json?limit=15&" + Enc("search[query]") + "=" + Enc(prefix) + "&" + Enc("search[type]") + "=tag_query"
                    : site.Base + "/tags/autocomplete.json?expiry=7&" + Enc("search[name_matches]") + "=" + Enc(prefix);
                var data = Parse(Get(url, ua, null, null, 0, 10));
                foreach (var t in Items(data))
                {
                    if (t == null) continue;
                    object n = Has(t, "value") ? Prop(t, "value") : Has(t, "name") ? Prop(t, "name") : null;
                    object c = Has(t, "post_count") ? Prop(t, "post_count") : 0;
                    string ant = Str(Prop(t, "antecedent"));
                    if (ant == "") ant = Str(Prop(t, "antecedent_name"));
                    add(n, c, ant, Prop(t, "category"));
                }
            }
            catch { }
            if (items.Count == 0)
            {
                string url = site.Base + "/tags.json?limit=20&" + Enc("search[name_matches]") + "=" + Enc(prefix + "*") + "&" + Enc("search[order]") + "=count&" + Enc("search[hide_empty]") + "=true";
                var data = Parse(Get(url, ua, null, null, 0, 10));
                foreach (var t in Items(data)) if (Has(t, "name")) add(Prop(t, "name"), Prop(t, "post_count"), "", Prop(t, "category"));
            }
        }
        else
        {
            if (site.Auto != null)
            {
                try
                {
                    var data = Parse(Get(site.Auto + "?q=" + Enc(prefix), ua, null, null, 0, 10));
                    foreach (var t in Items(data))
                    {
                        if (Str(Prop(t, "value")) == "") continue;
                        long c = 0; var m = Regex.Match(Str(Prop(t, "label")), @"\((\d+)\)\s*$");
                        if (m.Success) c = long.Parse(m.Groups[1].Value);
                        add(Prop(t, "value"), c, "", Prop(t, "type"));
                    }
                }
                catch { }
            }
            if (items.Count == 0)
            {
                string url = site.Api + "?page=dapi&s=tag&q=index&json=1&limit=60&orderby=count&order=DESC&name_pattern=" + Enc(prefix + "%") + AuthQuery(siteKey, acct);
                var data = Parse(Get(url, ua, null, null, 0, 10));
                var xd = data as XmlDocument;
                if (xd != null) { foreach (XmlElement n in xd.DocumentElement.SelectNodes("tag")) add(n.GetAttribute("name"), n.GetAttribute("count"), "", n.GetAttribute("type")); }
                else if (data != null)
                {
                    var arr = Items(data);
                    if (arr.Count == 1 && Has(arr[0], "tag")) arr = Items(Prop(arr[0], "tag"));
                    foreach (var t in arr) if (Has(t, "name")) add(Prop(t, "name"), Prop(t, "count"), "", Prop(t, "type"));
                }
            }
        }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return items.Where(x => !Blocked.Contains(x.Name) && seen.Add(x.Name)).OrderByDescending(x => x.Count).Take(12).ToList();
    }

    // how many posts a tag has (exact name); for the "check tags" step
    long TagCount(string siteKey, string tag, BFAccount acct, string ua)
    {
        var site = Sites[siteKey];
        if (site.Kind != "danbooru" && site.Kind != "e621") return GetPage(siteKey, new[] { tag }, acct, 0, 1, ua, 1).Count;
        var data = Parse(Get(site.Base + "/tags.json?limit=5&" + Enc("search[name]") + "=" + Enc(tag) + AuthQuery(siteKey, acct), ua, null, AuthHeader(siteKey, acct), 1, 15));
        foreach (var t in Items(data))
            if (Str(Prop(t, "name")) == tag)
            {
                if (Has(t, "post_count")) return Long(Prop(t, "post_count"));
                if (Has(t, "count")) return Long(Prop(t, "count"));
            }
        return 0;
    }

    // follows renamed tags, and suggests fixes for tags without posts. Returns the tag to use and a note (or null).
    public string[] ResolveTag(string siteKey, string tag, BFAccount acct, string ua)
    {
        var site = Sites[siteKey];
        var res = new string[] { tag, null };
        if (string.IsNullOrEmpty(tag) || Regex.IsMatch(tag, "[:*~]")) return res;
        try
        {
            if (site.Kind == "danbooru" || site.Kind == "e621")
            {
                string url = site.Base + "/tag_aliases.json?limit=5&" + Enc("search[antecedent_name]") + "=" + Enc(tag) + "&" + Enc("search[status]") + "=active" + AuthQuery(siteKey, acct);
                var data = Parse(Get(url, ua, null, AuthHeader(siteKey, acct), 1, 15));
                foreach (var a in Items(data))
                {
                    string c = Str(Prop(a, "consequent_name"));
                    if (c != "") { res[0] = c; res[1] = "'" + tag + "' is called '" + c + "' on " + site.Name + ", so I'm using that."; return res; }
                }
                Pause(700);
            }
            if (TagCount(siteKey, tag, acct, ua) > 0) return res;
            Pause(700);
            var sug = Suggestions(siteKey, tag, acct, ua).Take(5).Select(s => s.Ant != "" ? s.Name + " (for '" + s.Ant + "')" : s.Name).ToArray();
            res[1] = sug.Length > 0 ? "'" + tag + "' has no posts on " + site.Name + ". Did you mean: " + string.Join(", ", sug) + "?" : "'" + tag + "' has no posts on " + site.Name + ".";
        }
        catch { }
        return res;
    }

    // Danbooru: how many tags this account may search at once (0 = unknown)
    public int DanbooruLimit(BFAccount acct, string ua)
    {
        string q = AuthQuery("danbooru", acct);
        if (q == "") return 0;
        var data = Parse(Get("https://danbooru.donmai.us/profile.json?" + q.TrimStart('&'), ua, null, null, 0, 15));
        if (data == null) return 0;
        long lim = Long(Prop(data, "tag_query_limit"));
        if (lim > 0) return (int)lim;
        string lv = Str(Prop(data, "level_string"));
        if (lv == "") return 0;
        if (lv == "Member" || lv == "Restricted" || lv == "Anonymous") return 2;
        if (lv == "Gold") return 6;
        return 12;
    }

    // Gelbooru-style favorites: post IDs from the public favorites page
    public long[] FavoriteIds(string siteKey, string userId, int offset)
    {
        var site = Sites[siteKey];
        var hosts = new List<string>();
        if (site.Api != null) { string h = Regex.Replace(site.Api, @"/index\.php$", ""); if (h != site.Base) hosts.Add(h); }
        hosts.Add(site.Base);
        string lastErr = null;
        foreach (var h in hosts)
        {
            try
            {
                string html = Get(h + "/index.php?page=favorites&s=view&id=" + Enc(userId) + "&pid=" + offset, BrowserUA, site.Base + "/", null, 1);
                var ids = IdsFromText(html, site.Kind);
                if (ids.Length > 0 || offset > 0) return ids;
                if (html.IndexOf("favorites", StringComparison.OrdinalIgnoreCase) >= 0) return ids;
            }
            catch (Exception e) { lastErr = e.Message; }
        }
        if (lastErr != null) throw new BFException(lastErr);
        return new long[0];
    }

    // post IDs in a saved web page, a list of links, or one ID per line
    public static long[] IdsFromText(string text, string kind)
    {
        var ids = new List<long>(); var seen = new HashSet<long>();
        string pat = kind.StartsWith("gelbooru") ? @"page=post(?:&amp;|&)s=view(?:&amp;|&)id=(\d+)" : kind == "moebooru" ? @"/post/show/(\d+)" : @"/posts/(\d+)";
        foreach (Match m in Regex.Matches(text ?? "", pat)) { long v; if (long.TryParse(m.Groups[1].Value, out v) && seen.Add(v)) ids.Add(v); }
        foreach (Match m in Regex.Matches(text ?? "", @"(?m)^\s*(\d{1,10})\s*$")) { long v; if (long.TryParse(m.Groups[1].Value, out v) && seen.Add(v)) ids.Add(v); }
        return ids.ToArray();
    }

    // what a downloaded file really is, from its first bytes (null = not an image or video)
    public static string MediaExt(string path)
    {
        var b = new byte[16]; int n;
        try { using (var fs = File.OpenRead(path)) n = fs.Read(b, 0, 16); } catch { return null; }
        if (n < 8) return null;
        if (b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "jpg";
        if (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return "png";
        if (b[0] == 0x47 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x38) return "gif";
        if (n >= 12 && b[0] == 0x52 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x46 && b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50) return "webp";
        if (b[0] == 0x1A && b[1] == 0x45 && b[2] == 0xDF && b[3] == 0xA3) return "webm";
        if (n >= 12 && b[4] == 0x66 && b[5] == 0x74 && b[6] == 0x79 && b[7] == 0x70)
        {
            string brand = Encoding.ASCII.GetString(b, 8, 4);
            if (brand.StartsWith("avi", StringComparison.OrdinalIgnoreCase)) return "avif";
            if (brand == "qt  ") return "mov";
            return "mp4";
        }
        if (b[0] == 0x42 && b[1] == 0x4D) return "bmp";
        return null;
    }
    public static string HeadText(string path)
    {
        try
        {
            var b = new byte[160]; int n;
            using (var fs = File.OpenRead(path)) n = fs.Read(b, 0, 160);
            if (n <= 0) return "(empty file)";
            return Regex.Replace(Regex.Replace(Encoding.ASCII.GetString(b, 0, n), @"[^\x20-\x7E]", " "), @"\s+", " ").Trim();
        }
        catch { return "(unreadable)"; }
    }
    public static bool SameType(string a, string b)
    {
        if (a == b) return true;
        foreach (var g in new string[][] { new[] { "jpg", "jpeg", "jfif" }, new[] { "webm", "mkv" }, new[] { "mp4", "m4v", "mov" } })
            if (g.Contains(a) && g.Contains(b)) return true;
        return false;
    }

    // ------------------------------------------------------------ tag types
    // remembered per site in <downloads>\_BooruFetch_tag_types\<site>.tsv (tag<TAB>type, one per line); shared by all jobs
    static readonly object TL = new object();
    static readonly Dictionary<string, Dictionary<string, string>> typeMaps = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, bool> typeBatch = new Dictionary<string, bool>();      // site -> batch lookups work (missing = unknown)
    static readonly Dictionary<string, bool> typePage = new Dictionary<string, bool>();       // site -> post pages show types
    static readonly Dictionary<string, int> typePageFails = new Dictionary<string, int>();
    static readonly HashSet<string> typeTried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    static string orStyle = null;                                                              // how Gelbooru-style sites take "id:1 ~ id:2"
    public static void ResetTried() { lock (TL) typeTried.Clear(); }
    static bool? Flag(Dictionary<string, bool> d, string k) { lock (TL) { bool v; return d.TryGetValue(k, out v) ? v : (bool?)null; } }
    static void SetFlag(Dictionary<string, bool> d, string k, bool v) { lock (TL) d[k] = v; }
    public bool BatchFailed(string site) { return Flag(typeBatch, site) == false; }
    public bool PageWorks(string site) { return Flag(typePage, site) == true; }
    public bool PageFailed(string site) { return Flag(typePage, site) == false; }

    string TypeDir { get { return string.IsNullOrEmpty(Root) ? null : Path.Combine(Root, "_BooruFetch_tag_types"); } }
    public Dictionary<string, string> TypeMap(string siteKey)
    {
        string key = (Root ?? "") + "|" + siteKey;
        lock (TL)
        {
            Dictionary<string, string> d;
            if (typeMaps.TryGetValue(key, out d)) return d;
            d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (TypeDir != null)
            {
                string f = BBVault.TypeFile(TypeDir, siteKey);
                try
                {
                    if (File.Exists(f))
                        foreach (var l in BBVault.ReadLines(f))
                        {
                            int i = l.IndexOf('\t');
                            if (i > 0) d[l.Substring(0, i)] = l.Substring(i + 1).Trim();
                        }
                }
                catch { }
            }
            typeMaps[key] = d;
            return d;
        }
    }
    public bool Known(string siteKey, string tag) { var m = TypeMap(siteKey); lock (TL) return m.ContainsKey(tag); }
    public string TypeOf(string siteKey, string tag) { var m = TypeMap(siteKey); lock (TL) { string v; return m.TryGetValue(tag, out v) ? v : null; } }
    public void AddTypes(string siteKey, IDictionary<string, string> pairs)
    {
        if (pairs == null || pairs.Count == 0) return;
        var map = TypeMap(siteKey);
        var sb = new StringBuilder();
        lock (TL)
        {
            foreach (var kv in pairs)
            {
                if (string.IsNullOrEmpty(kv.Key) || string.IsNullOrEmpty(kv.Value)) continue;
                string old; if (map.TryGetValue(kv.Key, out old) && old == kv.Value) continue;
                map[kv.Key] = kv.Value;
                sb.Append(kv.Key).Append('\t').Append(kv.Value).Append('\n');
            }
            if (sb.Length > 0 && TypeDir != null)
            {
                try
                {
                    Directory.CreateDirectory(TypeDir);
                    BBVault.AppendLines(BBVault.TypeFile(TypeDir, siteKey), sb.ToString().Split('\n'));
                }
                catch { }
            }
        }
    }

    static readonly string[] E621Cats = { "general", "artist", "contributor", "copyright", "character", "species", "invalid", "meta", "lore" };
    static readonly string[] MoeCats = { "general", "artist", "general", "copyright", "character", "circle", "meta" };
    static readonly string[] OtherCats = { "general", "artist", "general", "copyright", "character", "meta", "deprecated" };
    public static string Category(string kind, object value)
    {
        if (value == null) return null;
        string s = Str(value).Trim().ToLowerInvariant();
        if (s == "") return null;
        int n;
        if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
        {
            var names = kind == "e621" ? E621Cats : kind == "moebooru" ? MoeCats : OtherCats;
            return n >= 0 && n < names.Length ? names[n] : "general";
        }
        if (s.StartsWith("meta")) return "meta";
        if (s == "tag") return "general";
        return s;
    }

    static List<object> TagItems(object data)
    {
        var xd = data as XmlDocument;
        if (xd != null) { var l = new List<object>(); foreach (XmlNode n in xd.DocumentElement.SelectNodes("tag")) l.Add(n); return l; }
        var arr = Items(data);
        if (arr.Count == 1 && Has(arr[0], "tag")) return Items(Prop(arr[0], "tag"));
        if (arr.Count == 1 && Has(arr[0], "tags")) return Items(Prop(arr[0], "tags"));
        return arr;
    }

    // many tag types in one request; null when the site ignored the list
    Dictionary<string, string> TypesBatch(string siteKey, IList<string> names, BFAccount acct, string ua)
    {
        var site = Sites[siteKey]; string kind = site.Kind;
        if (kind == "moebooru" || kind == "gelbooru01") return null;
        string url;
        if (kind == "danbooru") url = site.Base + "/tags.json?limit=1000&" + Enc("search[name_comma]") + "=" + Enc(string.Join(",", names.ToArray()));
        else if (kind == "e621") url = site.Base + "/tags.json?limit=320&" + Enc("search[name]") + "=" + Enc(string.Join(",", names.ToArray()));
        else url = site.Api + "?page=dapi&s=tag&q=index&json=1&limit=1000&names=" + Enc(string.Join(" ", names.ToArray())) + AuthQuery(siteKey, acct);
        var data = Parse(Get(url, ua, null, AuthHeader(siteKey, acct), 2, 30));
        var want = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        var res = new Dictionary<string, string>(); int foreign = 0;
        foreach (var t in TagItems(data))
        {
            string n = Str(Prop(t, "name"));
            if (n == "") continue;
            object c = Prop(t, "category") ?? Prop(t, "type");
            if (want.Contains(n)) { string cat = Category(kind, c); if (cat != null) res[n] = cat; } else foreign++;
        }
        if (res.Count == 0 && foreign > 0) return null;
        return res;
    }

    // one tag's type (slow path)
    public string TypeSingle(string siteKey, string name, BFAccount acct, string ua)
    {
        var site = Sites[siteKey]; string kind = site.Kind;
        if (kind == "gelbooru01") return null;
        if (kind == "moebooru")
        {
            var data = Parse(Get(site.Base + "/tag.json?limit=20&name=" + Enc(name), ua, null, null, 1, 15));
            foreach (var t in Items(data)) if (Str(Prop(t, "name")) == name) return Category(kind, Prop(t, "type"));
            return null;
        }
        if (kind == "danbooru" || kind == "e621")
        {
            var data = Parse(Get(site.Base + "/tags.json?limit=5&" + Enc("search[name]") + "=" + Enc(name), ua, null, AuthHeader(siteKey, acct), 1, 15));
            foreach (var t in Items(data)) if (Str(Prop(t, "name")) == name) return Category(kind, Prop(t, "category"));
            return null;
        }
        try
        {
            var data = Parse(Get(site.Api + "?page=dapi&s=tag&q=index&json=1&limit=5&name=" + Enc(name) + AuthQuery(siteKey, acct), ua, null, null, 1, 15));
            foreach (var t in TagItems(data)) if (Str(Prop(t, "name")) == name) { string c = Category(kind, Prop(t, "type")); if (c != null) return c; }
        }
        catch { }
        if (site.Auto != null)
        {
            try
            {
                var data = Parse(Get(site.Auto + "?q=" + Enc(name), ua, null, null, 1, 15));
                foreach (var t in Items(data)) if (Str(Prop(t, "value")) == name) { string c = Category(kind, Prop(t, "type")); if (c != null) return c; }
            }
            catch { }
        }
        try { var r = TypesFromListPage(siteKey, name, new[] { name }); string c; if (r.TryGetValue(name, out c)) return c; } catch { }
        try { string c = TypeViaPost(siteKey, name, acct, ua); if (c != null) return c; } catch { }
        return null;
    }

    // Gelbooru-style sites: the tag list page shows each tag's type
    Dictionary<string, string> TypesFromListPage(string siteKey, string pattern, IList<string> names)
    {
        var site = Sites[siteKey];
        var res = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (site.Kind != "gelbooru") return res;
        string html = Get(site.Base + "/index.php?page=tags&s=list&tags=" + Enc(pattern) + "&sort=desc&order_by=index_count", BrowserUA, site.Base + "/", null, 1, 15);
        var want = new HashSet<string>(names.Where(x => !string.IsNullOrEmpty(x)), StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(html, @"tag-type-(?<cls>[a-z_]+)[^>]*>(?:(?!tag-type-).){0,400}?[?&;]tags=(?<tag>[^""&\s<>]+)", RegexOptions.IgnoreCase | RegexOptions.Singleline))
        {
            string t = UrlTag(m.Groups["tag"].Value);
            if ((want.Count == 0 || want.Contains(t)) && !res.ContainsKey(t)) { string c = Category("gelbooru", m.Groups["cls"].Value); if (c != null) res[t] = c; }
        }
        foreach (Match m in Regex.Matches(html, @"[?&;]tags=(?<tag>[^""&\s<>]+)""[^>]*>[^<]*</a>\s*(?:</span>)?\s*</td>\s*<td[^>]*>\s*(?<type>[a-z_]+)", RegexOptions.IgnoreCase))
        {
            string t = UrlTag(m.Groups["tag"].Value);
            if ((want.Count == 0 || want.Contains(t)) && !res.ContainsKey(t)) { string c = Category("gelbooru", m.Groups["type"].Value); if (c != null) res[t] = c; }
        }
        return res;
    }

    // last resort: open one post with this tag and read the types from its page
    string TypeViaPost(string siteKey, string name, BFAccount acct, string ua)
    {
        string kind = Sites[siteKey].Kind;
        if (kind != "gelbooru" && kind != "moebooru") return null;
        var posts = GetPage(siteKey, new[] { name }, acct, 0, 1, ua, 1);
        if (posts.Count == 0) return null;
        var p = posts[0];
        var tags = new List<string>(p.Tags); if (!tags.Contains(name)) tags.Add(name);
        var res = TypesFromPostPage(siteKey, p.Id, tags);
        if (res.Count > 0) AddTypes(siteKey, res);
        string c; return res.TryGetValue(name, out c) ? c : null;
    }

    // Gelbooru-style and Moebooru post pages list the post's tags grouped by type
    static readonly string[] KnownTypes = { "artist", "character", "copyright", "general", "meta", "species", "circle", "lore" };
    static readonly Regex PostPageRx = new Regex(@"<h6[^>]*>\s*(?<head>[^<]+?)\s*</h6>|class=""[^""]*tag-type-(?<cls>[a-z_]+)|(?:page=post(?:&amp;|&)s=list(?:&amp;|&)tags=|/post\?tags=)(?<tag>[^""&\s<>]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    Dictionary<string, string> TypesFromPostPage(string siteKey, long postId, IList<string> postTags)
    {
        var site = Sites[siteKey]; string kind = site.Kind, url;
        var res = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (kind == "gelbooru") url = site.Base + "/index.php?page=post&s=view&id=" + postId;
        else if (kind == "moebooru") url = site.Base + "/post/show/" + postId;
        else return res;
        string html = Get(url, BrowserUA, site.Base + "/", null, 1, 20);
        var want = new HashSet<string>(postTags.Where(x => !string.IsNullOrEmpty(x)), StringComparer.OrdinalIgnoreCase);
        string cur = null;
        foreach (Match m in PostPageRx.Matches(html))
        {
            if (m.Groups["head"].Success || m.Groups["cls"].Success)
            {
                string raw = m.Groups["head"].Success ? m.Groups["head"].Value : m.Groups["cls"].Value;
                string c = Category(kind, raw);
                if (c == "faults") c = "meta";
                cur = KnownTypes.Contains(c) ? c : null;
                continue;
            }
            string t = UrlTag(m.Groups["tag"].Value);
            if (cur != null && want.Contains(t) && !res.ContainsKey(t)) res[t] = cur;
        }
        return res;
    }

    // makes sure these tags' types are known; returns how many new types were learned
    public int ResolveTypes(string siteKey, IEnumerable<string> tags, BFAccount acct, string ua, bool allowSlow, int delayMs, long postId, bool pageOnly)
    {
        var map = TypeMap(siteKey);
        var todo = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        lock (TL)
            foreach (var t in tags)
                if (!string.IsNullOrEmpty(t) && !map.ContainsKey(t) && !typeTried.Contains(siteKey + "|" + t) && seen.Add(t)) todo.Add(t);
        if (todo.Count == 0) return 0;
        int found = 0;
        string kind = Sites[siteKey].Kind;
        if (kind == "gelbooru01") return 0;      // these sites don't publish tag types

        // fastest on Gelbooru-style and Moebooru sites: the post's own page lists all its tags by type
        if (postId > 0 && (kind == "gelbooru" || kind == "moebooru") && !PageFailed(siteKey))
        {
            bool ok = false;
            try
            {
                Lim.Wait(delayMs, St);
                var res = TypesFromPostPage(siteKey, postId, todo);
                if (res.Count > 0) { SetFlag(typePage, siteKey, true); AddTypes(siteKey, res); found += res.Count; ok = true; }
            }
            catch { }
            if (!ok && !PageWorks(siteKey))
            {
                lock (TL)
                {
                    int f; typePageFails.TryGetValue(siteKey, out f); typePageFails[siteKey] = f + 1;
                    if (f + 1 >= 3) typePage[siteKey] = false;
                }
            }
            todo = todo.Where(t => !Known(siteKey, t)).ToList();
            if (todo.Count == 0 || pageOnly) return found;
        }
        if (pageOnly) return found;
        if (!BatchFailed(siteKey))
        {
            const int size = 40;
            for (int i = 0; i < todo.Count; i += size)
            {
                if (Stopped) return found;
                var chunk = todo.Skip(i).Take(size).ToList();
                var ask = kind == "gelbooru" ? chunk : chunk.Where(x => !x.Contains(",")).ToList();
                if (ask.Count == 0) continue;
                if (todo.Count > size) SetStatus("Looking up tag types (" + i + " of " + todo.Count + ")...");
                Dictionary<string, string> res;
                Lim.Wait(delayMs, St);
                try { res = TypesBatch(siteKey, ask, acct, ua); } catch { res = new Dictionary<string, string>(); }
                if (res == null || (res.Count == 0 && Flag(typeBatch, siteKey) != true && ask.Count >= 5)) { SetFlag(typeBatch, siteKey, false); break; }
                if (res.Count > 0) SetFlag(typeBatch, siteKey, true);
                AddTypes(siteKey, res);
                found += res.Count;
                lock (TL) foreach (var t in chunk) if (!res.ContainsKey(t)) typeTried.Add(siteKey + "|" + t);
            }
            if (!BatchFailed(siteKey)) return found;
        }
        if (!allowSlow) return found;
        int k = 0;
        foreach (var t in todo)
        {
            if (Stopped) break;
            k++;
            if (Known(siteKey, t)) continue;
            SetStatus("Looking up tag types one by one (" + k + " of " + todo.Count + ")...");
            string c = null;
            Lim.Wait(delayMs, St);
            try { c = TypeSingle(siteKey, t, acct, ua); } catch { }
            if (c != null) { AddTypes(siteKey, new Dictionary<string, string> { { t, c } }); found++; }
            else lock (TL) typeTried.Add(siteKey + "|" + t);
        }
        return found;
    }

    // Gelbooru-style sites: one call with a name pattern returns tags with their type
    public Dictionary<string, string> TypesByPattern(string siteKey, string pattern, BFAccount acct, string ua)
    {
        var site = Sites[siteKey];
        var res = new Dictionary<string, string>();
        string url = site.Api + "?page=dapi&s=tag&q=index&limit=100&orderby=count&order=DESC&name_pattern=" + Enc(pattern) + AuthQuery(siteKey, acct);
        foreach (var t in TagItems(Parse(Get(url, ua, null, null, 1, 15))))
        {
            string n = Str(Prop(t, "name"));
            if (n != "") { string c = Category("gelbooru", Prop(t, "type")); if (c != null) res[n] = c; }
        }
        return res;
    }

    // fills in the types of suggestions that came without one
    public void SuggestTypes(string siteKey, List<BFSugg> rows, BFAccount acct, string ua, string single, string prefix)
    {
        var need = rows.Where(r => string.IsNullOrEmpty(r.Cat)).Select(r => r.Name).ToList();
        if (!string.IsNullOrEmpty(single) && !need.Contains(single)) need.Add(single);
        Func<int> missing = () => need.Count(x => !Known(siteKey, x));
        string kind = Sites[siteKey].Kind;
        if (missing() > 0 && kind == "gelbooru")
        {
            string pre = !string.IsNullOrEmpty(prefix) ? prefix : !string.IsNullOrEmpty(single) ? single : need[0];
            try { var r = TypesByPattern(siteKey, pre + "%", acct, ua); if (r.Count > 0) AddTypes(siteKey, r); } catch { }
            if (!string.IsNullOrEmpty(single) && !Known(siteKey, single))
                try { var r = TypesByPattern(siteKey, single, acct, ua); if (r.Count > 0) AddTypes(siteKey, r); } catch { }
        }
        else if (missing() > 0)
        {
            try { ResolveTypes(siteKey, need, acct, ua, false, 0, 0, false); } catch { }
        }
        if (!string.IsNullOrEmpty(single) && !Known(siteKey, single))
            try { string c = TypeSingle(siteKey, single, acct, ua); if (c != null) AddTypes(siteKey, new Dictionary<string, string> { { single, c } }); } catch { }
        foreach (var r in rows) if (string.IsNullOrEmpty(r.Cat)) r.Cat = TypeOf(siteKey, r.Name) ?? "";
    }

    // a post's tags grouped by type, as JSON for the index ({"artist":[...],...})
    static readonly string[] CatOrder = { "artist", "circle", "copyright", "character", "species", "general", "meta", "lore", "contributor", "invalid", "deprecated", "unknown" };
    public string CategoriesJson(string siteKey, IEnumerable<string> tags)
    {
        var groups = new Dictionary<string, List<string>>();
        var order = new List<string>();
        foreach (var t in tags)
        {
            if (string.IsNullOrEmpty(t)) continue;
            string c = TypeOf(siteKey, t) ?? "unknown";
            List<string> l;
            if (!groups.TryGetValue(c, out l)) { groups[c] = l = new List<string>(); order.Add(c); }
            l.Add(t);
        }
        var keys = CatOrder.Where(k => groups.ContainsKey(k)).Concat(order.Where(x => !CatOrder.Contains(x))).ToList();
        var sb = new StringBuilder("{");
        bool first = true;
        foreach (var k in keys)
        {
            if (!first) sb.Append(','); first = false;
            sb.Append(BBJson.Esc(k)).Append(':').Append(JsonList(groups[k]));
        }
        return sb.Append('}').ToString();
    }
    public static string JsonList(IEnumerable<string> l)
    {
        var sb = new StringBuilder("[");
        bool first = true;
        foreach (var s in l) { if (!first) sb.Append(','); first = false; sb.Append(BBJson.Esc(s)); }
        return sb.Append(']').ToString();
    }

    // ------------------------------------------------------------ old Gelbooru 0.1 sites: one post page
    public BFPost Read01PostPage(string siteKey, long id)
    {
        var site = Sites[siteKey];
        string html = Get(site.Base + "/index.php?page=post&s=view&id=" + id, BrowserUA, site.Base + "/", null, 2);
        string img = null;
        // videos first, then the "Original" link, then the main picture
        var m = Regex.Match(html, @"<source[^>]+src=""([^""]+)""", RegexOptions.IgnoreCase);
        if (m.Success) img = m.Groups[1].Value;
        if (img == null) { m = Regex.Match(html, @"<a[^>]+href=""([^""]*/images/[^""]+)""[^>]*>\s*Original", RegexOptions.IgnoreCase); if (m.Success) img = m.Groups[1].Value; }
        if (img == null)
        {
            m = Regex.Match(html, @"<img[^>]+id=""image""[^>]*>", RegexOptions.IgnoreCase);
            if (m.Success) { var sm = Regex.Match(m.Value, @"src=""([^""]+)""", RegexOptions.IgnoreCase); if (sm.Success) img = sm.Groups[1].Value; }
        }
        if (img == null) { m = Regex.Match(html, @"(?:src|href)=""([^""]*/images/[^""]+)""", RegexOptions.IgnoreCase); if (m.Success) img = m.Groups[1].Value; }
        if (img == null) return null;
        img = FixUrl(HtmlDecode(img), site.Base);
        var tags = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match tm in Regex.Matches(html, @"page=post(?:&amp;|&)s=list(?:&amp;|&)tags=([^""&<>\s]+)"))
        {
            string t = UrlTag(tm.Groups[1].Value);
            if (t.Length > 0 && t != "all" && !Regex.IsMatch(t, @"\s") && t[0] != '-' && t[0] != '~' && seen.Add(t)) tags.Add(t);
        }
        string rt = "";
        var rm = Regex.Match(html, @"Rating:\s*(Safe|Questionable|Explicit)", RegexOptions.IgnoreCase);
        if (rm.Success) rt = rm.Groups[1].Value;
        if (rt == "" && site.DefaultRating != null) rt = site.DefaultRating;
        string fileName = Path.GetFileNameWithoutExtension(img.Split('?')[0]);
        return new BFPost { Id = id, Url = img, Md5 = fileName, Ext = Ext(img, ""), Rating = Rating(rt), Tags = tags.ToArray(), NeedsDetail = false };
    }
    public void CompletePost(string siteKey, BFPost p)
    {
        var full = Read01PostPage(siteKey, p.Id);
        if (full == null) throw new BFException("post page has no image (maybe deleted)");
        p.Url = full.Url; p.Ext = full.Ext; p.Md5 = full.Md5;
        if (p.Tags.Length == 0) p.Tags = full.Tags;
        if (p.Rating == "unknown") p.Rating = full.Rating;
        p.NeedsDetail = false;
    }
    BFPost PostById(string siteKey, long id, BFAccount acct, string ua)
    {
        if (Sites[siteKey].Kind == "gelbooru01") return Read01PostPage(siteKey, id);
        foreach (var p in GetPage(siteKey, new[] { "id:" + id }, acct, 0, 1, ua)) if (p.Id == id) return p;
        return null;
    }

    // posts by their IDs (several at once where the site allows it)
    public List<BFPost> PostsByIds(string siteKey, IList<long> ids, BFAccount acct, string ua, int delayMs)
    {
        var site = Sites[siteKey];
        var res = new List<BFPost>();
        if (site.Kind == "gelbooru01" || site.Kind == "moebooru")
        {
            int n = 0;
            foreach (var id in ids)
            {
                if (Stopped) break;
                n++;
                SetStatus("Looking up " + site.Name + " post " + n + " of " + ids.Count + "...");
                Lim.Wait(Math.Max(700, delayMs), St);
                try { var p = PostById(siteKey, id, acct, ua); if (p != null) res.Add(p); } catch { }
            }
            return res;
        }
        if (site.Kind != "gelbooru")
        {
            for (int i = 0; i < ids.Count; i += 100)
            {
                if (Stopped) break;
                var chunk = ids.Skip(i).Take(100).ToList();
                SetStatus("Looking up " + site.Name + " posts " + (i + 1) + "-" + (i + chunk.Count) + " of " + ids.Count + "...");
                Lim.Wait(Math.Max(1000, delayMs), St);
                try { res.AddRange(GetPage(siteKey, new[] { "id:" + string.Join(",", chunk.Select(x => x.ToString()).ToArray()) }, acct, 0, 100, ua)); } catch { }
            }
            return res;
        }
        int j = 0;
        while (j < ids.Count)
        {
            if (Stopped) break;
            var chunk = ids.Skip(j).Take(20).ToList();
            SetStatus("Looking up " + site.Name + " posts " + (j + 1) + "-" + (j + chunk.Count) + " of " + ids.Count + "...");
            bool done = false;
            string style; lock (TL) style = orStyle;
            if (style != "none")
            {
                var set = new HashSet<long>(chunk);
                var styles = style != null ? new[] { style } : new[] { "paren", "brace" };
                foreach (var stl in styles)
                {
                    string parts = string.Join(" ~ ", chunk.Select(x => "id:" + x).ToArray());
                    string q = stl == "paren" ? "( " + parts + " )" : "{" + parts + "}";
                    try
                    {
                        Lim.Wait(Math.Max(1000, delayMs), St);
                        var posts = GetPage(siteKey, new[] { q }, acct, 0, 100, ua, 2);
                        if (posts.Count > 0 && posts.All(p => set.Contains(p.Id))) { lock (TL) orStyle = stl; res.AddRange(posts); done = true; break; }
                    }
                    catch { }
                }
                if (!done) lock (TL) if (orStyle == null) orStyle = "none";
            }
            if (!done)
                foreach (var id in chunk)
                {
                    if (Stopped) break;
                    Lim.Wait(Math.Max(500, delayMs), St);
                    try { res.AddRange(GetPage(siteKey, new[] { "id:" + id }, acct, 0, 1, ua)); } catch { }
                }
            j += chunk.Count;
        }
        return res;
    }

    // how many posts match a search; plus = "at least this many"
    public long PostCount(string siteKey, IList<string> tags, BFAccount acct, string ua, out bool plus)
    {
        plus = false;
        var site = Sites[siteKey]; string kind = site.Kind;
        string tagText = string.Join(" ", tags.Where(x => !string.IsNullOrEmpty(x)).ToArray());
        string auth = AuthQuery(siteKey, acct);
        if (kind == "danbooru")
        {
            var d = Parse(Get(site.Base + "/counts/posts.json?tags=" + Enc(tagText) + auth, ua, null, null, 0, 20));
            var l = Items(d);
            object n = l.Count > 0 ? Prop(l[0], "counts.posts") : null;
            if (n == null) throw new BFException("the site did not report a total");
            return Long(n);
        }
        if (kind == "gelbooru" || kind == "moebooru")
        {
            string url = kind == "gelbooru" ? site.Api + "?page=dapi&s=post&q=index&limit=1&tags=" + Enc(tagText) + auth : site.Base + "/post.xml?limit=1&tags=" + Enc(tagText);
            var d = Parse(Get(url, ua, null, null, 0, 20));
            var xd = d as XmlDocument;
            if (xd != null) { string c = xd.DocumentElement.GetAttribute("count"); if (c != "") return Long(c); }
            else if (d != null) { var l = Items(d); object c = l.Count > 0 ? Prop(l[0], "@attributes.count") : null; if (c != null) return Long(c); }
            throw new BFException("the site did not report a total");
        }
        if (kind == "e621")
        {
            // e621 has no total: count up to 5 pages of 320
            long total = 0, before = 0;
            for (int i = 0; i < 5; i++)
            {
                var posts = GetPage(siteKey, tags, acct, before, 320, ua, 0);
                total += posts.Count;
                if (posts.Count < 300) return total;
                before = posts.Min(p => p.Id);
                Thread.Sleep(600);
            }
            plus = true;
            return total;
        }
        if (kind == "gelbooru01")
        {
            string html = Get(site.Base + "/index.php?page=post&s=list&tags=" + Enc(tagText.Length > 0 ? tagText : "all") + "&pid=0", BrowserUA, site.Base + "/", null, 0, 20);
            int maxPid = 0;
            foreach (Match m in Regex.Matches(html, @"[?&](?:amp;)?pid=(\d+)")) { int v; if (int.TryParse(m.Groups[1].Value, out v) && v > maxPid) maxPid = v; }
            if (maxPid > 0) { plus = true; return maxPid + 1; }
            var ids = new HashSet<string>();
            foreach (Match m in Regex.Matches(html, @"page=post(?:&amp;|&)s=view(?:&amp;|&)id=(\d+)")) ids.Add(m.Groups[1].Value);
            return ids.Count;
        }
        throw new BFException("counting is not supported for this site");
    }

    // BooruFetcher v1.1 kept the index and .txt files in the main folder; they belong in "image tags\"
    public static void MoveOldTagFiles(string folder, string tagDir)
    {
        try
        {
            var utf8 = new UTF8Encoding(false);
            string indexPath = Path.Combine(tagDir, "_BooruFetch_index.jsonl"), oldIndex = Path.Combine(folder, "_BooruFetch_index.jsonl");
            if (File.Exists(oldIndex))
            {
                if (File.Exists(indexPath)) { File.AppendAllText(indexPath, File.ReadAllText(oldIndex), utf8); File.Delete(oldIndex); }
                else File.Move(oldIndex, indexPath);
            }
            var rx = new Regex("^(" + SiteRx + @")_\d+\.txt$", RegexOptions.IgnoreCase);
            foreach (var f in Directory.GetFiles(folder, "*.txt"))
            {
                string fn = Path.GetFileName(f);
                if (!rx.IsMatch(fn)) continue;
                string to = Path.Combine(tagDir, fn);
                if (!File.Exists(to)) File.Move(f, to);
            }
        }
        catch { }
    }
}
