// =====================================================================
//  BooruWare "Get Real" addon (engine side) - Copyright (c) 2026 Badraccoon404 (badraccoon404@gmail.com). All rights reserved.
//
//  Downloads from Redgifs (its official API, with a temporary token) and Hypnotube (its web pages), into a
//  normal BooruWare download folder, in the same format as the booru downloads ("image tags\_BooruFetch_index.jsonl"),
//  so the library, tags, search, encryption and phones all work with them.
//  Only free, public posts: nothing behind a login, a paywall or DRM. Only on the PC, and only while the addon is on.
//  The same safety filter as the booru downloader applies, plus a few tags for real-life content without consent.
// =====================================================================
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

public class GRSource
{
    public string Kind = "";      // search | creator | niche | gifs (Redgifs), pages | search (Hypnotube)
    public string Value = "";     // the search words, creator, niche
    public string Order = "";
    public List<string> Ids = new List<string>();       // gifs: Redgifs ids; pages: Hypnotube links
    public string Label() { return Kind == "gifs" ? Ids.Count + " linked post" + (Ids.Count == 1 ? "" : "s") : Kind == "pages" ? Ids.Count + " link" + (Ids.Count == 1 ? "" : "s") : Kind + " \"" + Value + "\""; }
}

public static class BBGetReal
{
    public const string AddonId = "get-real";
    static string Norm(string t) { return Regex.Replace((t ?? "").Trim().ToLowerInvariant(), @"\s+", "_"); }
    // one Redgifs connection for the suggestions (keeps its token, answers quickly)
    static RGClient sugg; static DateTime suggAt;
    static RGClient Suggester() { if (sugg == null || (DateTime.UtcNow - suggAt).TotalMinutes > 15) { sugg = new RGClient(null); suggAt = DateTime.UtcNow; } return sugg; }
    static Dictionary<string, object> D(params object[] kv)
    {
        var d = new Dictionary<string, object>();
        for (int i = 0; i + 1 < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
        return d;
    }
    // ------------------------------------------------------------------ routes (PC only; BooruEngine checks that)
    public static void Route(BBReq q, BBRes r)
    {
        if (!BBAddons.IsEnabled(AddonId)) { r.Json(403, "{\"error\":\"The Get Real addon is switched off.\"}"); return; }
        if (q.Method != "POST") { r.Json(404, "{\"error\":\"not found\"}"); return; }
        var b = q.BodyJson;
        try
        {
            switch (q.Path)
            {
                case "/api/getreal/check": r.Obj(Check(b)); return;
                case "/api/getreal/suggest":
                    {
                        string sq = BBJson.Str(b, "q").Trim();
                        if (sq.Length < 2 || sq.Length > 60) { r.Obj(D("tags", new List<object>(), "niches", new List<object>())); return; }
                        if (BBJson.Str(b, "site") == "civitai")
                        {
                            var cj = new GRJob { St = new BFState(), Site = "civitai", CivitaiKey = Keys.Get("civitai") };
                            var list = new List<object>();
                            try { foreach (var t in GRJob.CivitaiTags(cj, sq)) list.Add(D("name", t["name"], "count", t["count"])); } catch { }
                            r.Obj(D("tags", list, "niches", new List<object>()));
                            return;
                        }
                        r.Obj(Suggester().Suggest(sq));
                        return;
                    }
                case "/api/getreal/start": { string err = Start(b); r.Obj(D("ok", err == "", "error", err)); return; }
                case "/api/getreal/keys":
                    {
                        // saving a key (never sent back: only whether there is one)
                        string ks = BBJson.Str(b, "site");
                        if ((ks == "civitai" || ks == "wallhaven") && b.ContainsKey("key"))
                        {
                            string kv = BBJson.Str(b, "key").Trim();
                            if (kv.Length > 200 || (kv.Length > 0 && !Regex.IsMatch(kv, @"^[A-Za-z0-9_\-]+$"))) { r.Obj(D("ok", false, "error", "That doesn't look like a " + SiteNames[ks] + " API key.")); return; }
                            Keys.Set(ks, kv);
                        }
                        r.Obj(D("ok", true, "civitai", Keys.Get("civitai") != "", "wallhaven", Keys.Get("wallhaven") != ""));
                        return;
                    }
            }
        }
        catch (Exception e) { r.Obj(D("ok", false, "error", e.Message)); return; }
        r.Json(404, "{\"error\":\"not found\"}");
    }

    // ------------------------------------------------------------------ "From Reddit / links": what can be found on Redgifs
    static readonly Regex rxRgPost = new Regex(@"redgifs\.com/(?:watch|ifr|i)/([a-z]{6,})", RegexOptions.IgnoreCase);
    static readonly Regex rxRgFile = new Regex(@"(?:media|thumbs\d*|files|i|v\d*)\.redgifs\.com/([A-Za-z]{6,}?)(?:-mobile|-silent|-poster|-large|-small)?\.(?:mp4|jpg|jpeg|png|webm|gif|webp)", RegexOptions.IgnoreCase);
    static readonly Regex rxRgUser = new Regex(@"redgifs\.com/users/([A-Za-z0-9_\-\.]+)", RegexOptions.IgnoreCase);
    static readonly Regex rxRgNiche = new Regex(@"redgifs\.com/niches/([A-Za-z0-9\-]+)", RegexOptions.IgnoreCase);
    static readonly Regex rxRedditUser = new Regex(@"(?:reddit\.com/(?:user|u)/|(?<![A-Za-z0-9_/])/?u/)([A-Za-z0-9_\-]{3,20})", RegexOptions.IgnoreCase);
    static readonly Regex rxSub = new Regex(@"(?:reddit\.com/r/|(?<![A-Za-z0-9_/])/?r/)([A-Za-z0-9_]{2,21})", RegexOptions.IgnoreCase);
    static readonly Regex rxHtVideo = new Regex(@"(?:https?://(?:www\.)?hypnotube\.com)?/video/[A-Za-z0-9\-_%]+-(\d+)\.html", RegexOptions.IgnoreCase);
    static readonly Regex rxHtAny = new Regex(@"https?://(?:www\.)?hypnotube\.com/[^\s""'<>]*", RegexOptions.IgnoreCase);

    static Dictionary<string, object> Check(Dictionary<string, object> b)
    {
        string source = BBJson.Str(b, "source"), text = BBJson.Str(b, "text");
        var rows = new List<object>();
        if (source == "hypnotube")
        {
            var links = new List<string>();
            foreach (Match m in rxHtAny.Matches(text)) { string u = m.Value.TrimEnd('.', ',', ')'); if (!links.Contains(u)) links.Add(u); }
            int videos = links.Count(u => rxHtVideo.IsMatch(u));
            if (links.Count > 0) rows.Add(D("kind", "pages", "ids", links, "label", videos + " video link" + (videos == 1 ? "" : "s") + (links.Count > videos ? " and " + (links.Count - videos) + " list page" + (links.Count - videos == 1 ? "" : "s") : ""), "ok", true, "count", videos));
            return D("ok", true, "rows", rows);
        }
        var rg = new RGClient(null);
        // posts linked directly (also video file links copied from Reddit's player)
        var ids = new List<string>();
        foreach (Match m in rxRgPost.Matches(text)) { string id = m.Groups[1].Value.ToLowerInvariant(); if (!ids.Contains(id)) ids.Add(id); }
        foreach (Match m in rxRgFile.Matches(text)) { string id = m.Groups[1].Value.ToLowerInvariant(); if (!ids.Contains(id)) ids.Add(id); }
        if (ids.Count > 0) rows.Add(D("kind", "gifs", "ids", ids, "label", ids.Count + " Redgifs post" + (ids.Count == 1 ? "" : "s") + " linked", "ok", true, "count", ids.Count));
        // creators: Redgifs profiles, and Reddit users (many post under the same name on Redgifs)
        var users = new List<string>();
        foreach (Match m in rxRgUser.Matches(text)) users.Add(m.Groups[1].Value);
        foreach (Match m in rxRedditUser.Matches(text)) users.Add(m.Groups[1].Value);
        foreach (var u in users.Select(x => x.ToLowerInvariant()).Distinct().Take(15))
        {
            int n = rg.CreatorCount(u);
            rows.Add(D("kind", "creator", "value", u, "label", "Creator " + u, "ok", n >= 0, "count", Math.Max(0, n), "note", n < 0 ? "No Redgifs creator with this name" : ""));
        }
        // subreddits and niches: the matching Redgifs niche, otherwise a search for the name
        var subs = new List<string>();
        foreach (Match m in rxRgNiche.Matches(text)) subs.Add(m.Groups[1].Value);
        foreach (Match m in rxSub.Matches(text)) subs.Add(m.Groups[1].Value);
        foreach (var s in subs.Distinct(StringComparer.OrdinalIgnoreCase).Take(15))
        {
            string niche; int n = rg.FindNiche(s, out niche);
            if (n >= 0) rows.Add(D("kind", "niche", "value", niche, "label", "Niche " + niche + (Norm(niche) != Norm(s) ? " (for r/" + s + ")" : ""), "ok", true, "count", n));
            else
            {
                string words = Regex.Replace(Regex.Replace(s, @"([a-z])([A-Z])", "$1 $2"), @"[_\-]+", " ").Trim().ToLowerInvariant();
                int c = rg.SearchCount(words);
                rows.Add(D("kind", "search", "value", words, "label", "Search \"" + words + "\" (for r/" + s + ")", "ok", c > 0, "count", Math.Max(0, c), "note", c > 0 ? "No niche with this name, so this searches for it" : "Nothing found"));
            }
        }
        return D("ok", true, "rows", rows);
    }

    // ------------------------------------------------------------------ starting a download
    // ---- site keys (Civitai's API key): kept encrypted with Windows' protection for this user (DPAPI), only on this PC
    public static class Keys
    {
        static string FileFor(string site) { return Path.Combine(BBAddons.UserDir(AddonId), site + ".key"); }
        public static string Get(string site)
        {
            try
            {
                string f = FileFor(site); if (!File.Exists(f)) return "";
                var b = System.Security.Cryptography.ProtectedData.Unprotect(File.ReadAllBytes(f), Encoding.UTF8.GetBytes("BooruWare get-real " + site), System.Security.Cryptography.DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(b);
            }
            catch { return ""; }
        }
        public static void Set(string site, string key)
        {
            string f = FileFor(site);
            Directory.CreateDirectory(Path.GetDirectoryName(f));
            if (string.IsNullOrEmpty(key)) { if (File.Exists(f)) File.Delete(f); return; }
            File.WriteAllBytes(f, System.Security.Cryptography.ProtectedData.Protect(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes("BooruWare get-real " + site), System.Security.Cryptography.DataProtectionScope.CurrentUser));
        }
    }
    public static readonly string[] Sites = { "redgifs", "hypnotube", "civitai", "pornhub", "elitebabes", "pmvhaven", "wallhaven" };
    public static readonly Dictionary<string, string> SiteNames = new Dictionary<string, string> {
        { "redgifs", "Redgifs" }, { "hypnotube", "Hypnotube" }, { "civitai", "Civitai" }, { "pornhub", "Pornhub" }, { "elitebabes", "EliteBabes" }, { "pmvhaven", "PMVHaven" }, { "wallhaven", "Wallhaven" } };
    static string Start(Dictionary<string, object> b)
    {
        string source = BBJson.Str(b, "source");
        if (Array.IndexOf(Sites, source) < 0) return "Choose a site.";
        int ri = 0; int.TryParse(BBJson.Str(b, "root"), out ri);
        string folder = BBJson.Str(b, "folder").Trim();
        string err;
        string target = BBFetch.TargetFolder(ri, folder, out err);
        if (target == "") return err;
        int max = 0; int.TryParse(BBJson.Str(b, "max"), out max);
        if (max <= 0) max = int.MaxValue;
        bool videos = BBJson.Bool(b, "videos"), images = BBJson.Bool(b, "images");
        if (!videos && !images) return "Tick videos, pictures or both.";
        bool sd = BBJson.Str(b, "quality") == "sd";
        var sources = new List<GRSource>();
        foreach (var o in BBJson.List(b, "sources"))
        {
            var d = o as Dictionary<string, object>; if (d == null) continue;
            var s = new GRSource { Kind = BBJson.Str(d, "kind"), Value = BBJson.Str(d, "value").Trim(), Order = BBJson.Str(d, "order") };
            foreach (var x in BBJson.List(d, "ids")) { string v = Convert.ToString(x).Trim(); if (v.Length > 0 && v.Length < 600) s.Ids.Add(v); }
            if (s.Value.Length > 200) continue;
            if ((s.Kind == "gifs" || s.Kind == "pages") ? s.Ids.Count > 0 : s.Value.Length > 0) sources.Add(s);
        }
        if (sources.Count == 0) return "Type what to search for, or paste links first.";
        string site = source;
        string level = BBJson.Str(b, "civitaiLevel") == "all" ? "all" : "adult";
        string tz = BBJson.Str(b, "tz"), langs = BBJson.Str(b, "langs");
        // "Skip tags": separated by commas or new lines; spaces inside one become _ like the tags themselves
        var skip = new List<string>();
        foreach (var w in Regex.Split(BBJson.Str(b, "skip"), @"[,\n;]+"))
        {
            string t = Regex.Replace(w.Trim().TrimStart('-', '#').ToLowerInvariant(), @"\s+", "_");
            if (t.Length > 0 && t.Length < 80 && t != "*" && !skip.Contains(t)) skip.Add(t);
        }
        if (tz.Length > 60) tz = ""; if (langs.Length > 200) langs = "";
        // Wallhaven: how adult (sfw / sketchy / nsfw) and what kind (general / anime / people)
        string whl = BBJson.Str(b, "whLevel"), whc = BBJson.Str(b, "whCats");
        string whPurity = whl == "all" ? "111" : whl == "adult" ? "011" : "001";
        string whCats = whc == "anime" ? "010" : whc == "people" ? "001" : whc == "general" ? "100" : "111";
        Action<BFState> run = st =>
        {
            var job = new GRJob { Target = target, St = st, Max = max, Videos = videos, Images = images, Sd = sd, Site = site, CivitaiLevel = level, Tz = tz, Langs = langs, SkipTags = skip, CivitaiKey = site == "civitai" ? Keys.Get("civitai") : "",
                WallhavenKey = site == "wallhaven" ? Keys.Get("wallhaven") : "", WhPurity = whPurity, WhCats = whCats };
            job.Run(sources);
        };
        return BBFetch.StartCustom(run, max == int.MaxValue ? 0 : max, target, site);
    }
}

// ---------------------------------------------------------------------- Redgifs (official API)
public class RGClient
{
    const string Api = "https://api.redgifs.com";
    string token = "";
    DateTime tokenAt = DateTime.MinValue;
    BFState st;
    DateTime last = DateTime.MinValue;
    public RGClient(BFState s) { st = s; }
    public string Type = "";        // "g" = only videos, "i" = only pictures, "" = both

    // suggestions while typing: tags (with how many posts) and niches
    public Dictionary<string, object> Suggest(string q)
    {
        var tags = new List<object>(); var niches = new List<object>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var o = TryGet("/v2/search/suggest?query=" + BFCore.Enc(q));
        if (o != null) CollectTags(o, tags, seen, 0);
        var n = TryGet("/v2/niches/search?query=" + BFCore.Enc(q) + "&order=subscribers&count=12&page=1");
        if (n == null) n = TryGet("/v2/niches/search?query=" + BFCore.Enc(q) + "&count=12&page=1");
        foreach (var x in BFCore.Items(BFCore.Prop(n, "niches")))
        {
            string id = BFCore.Str(BFCore.Prop(x, "id")), name = BFCore.Str(BFCore.Prop(x, "name"));
            if (id == "") continue;
            long c = BFCore.Long(BFCore.Prop(x, "gifs"));
            niches.Add(new Dictionary<string, object> { { "id", id }, { "name", name == "" ? id : name }, { "count", c } });
        }
        return new Dictionary<string, object> { { "tags", tags.Take(12).ToList() }, { "niches", niches.Take(12).ToList() } };
    }
    // the suggestion answer's shape isn't documented: every named thing in it counts (a text, name or tag, with a count if there is one)
    static void CollectTags(object o, List<object> res, HashSet<string> seen, int depth)
    {
        if (o == null || depth > 4 || res.Count >= 20) return;
        var d = o as IDictionary<string, object>;
        if (d != null)
        {
            string name = "";
            foreach (var k in new[] { "text", "name", "tag", "query" }) { object v; if (d.TryGetValue(k, out v) && v is string) { name = (string)v; break; } }
            string kind = BFCore.Str(BFCore.Prop(o, "type")).ToLowerInvariant();
            if (name != "" && kind != "user" && kind != "creator" && kind != "niche" && seen.Add(name))
            {
                long c = 0; foreach (var k in new[] { "count", "gifs", "total" }) { object v; if (d.TryGetValue(k, out v) && v != null) { c = BFCore.Long(v); break; } }
                res.Add(new Dictionary<string, object> { { "name", name }, { "count", c } });
                return;
            }
            foreach (var kv in d) if (kv.Key != "users" && kv.Key != "niches" && kv.Key != "creators") CollectTags(kv.Value, res, seen, depth + 1);
            return;
        }
        var s = o as string;
        if (s != null) { if (depth > 0 && s.Length < 60 && seen.Add(s)) res.Add(new Dictionary<string, object> { { "name", s }, { "count", 0 } }); return; }
        var e = o as IEnumerable;
        if (e != null) foreach (var x in e) CollectTags(x, res, seen, depth + 1);
    }

    void Token(bool fresh)
    {
        if (!fresh && token != "" && (DateTime.UtcNow - tokenAt).TotalMinutes < 20) return;
        string t = BFCore.Request(Api + "/v2/auth/temporary", BFCore.BrowserUA, "https://www.redgifs.com/", null, null, 2, 30, st);
        var o = BBJson.S.DeserializeObject(t);
        token = BFCore.Str(BFCore.Prop(o, "token"));
        if (token == "") throw new BFException("Redgifs didn't give BooruWare a token. It may be down; try again later.");
        tokenAt = DateTime.UtcNow;
    }
    // one API call; waits a little between calls and gets a new token when the old one ran out
    public object Get(string path)
    {
        double gap = (DateTime.UtcNow - last).TotalMilliseconds;
        if (gap < 700) { if (st != null) st.Sleep((int)(700 - gap)); else Thread.Sleep((int)(700 - gap)); }
        Token(false);
        string text;
        try { text = BFCore.Request(Api + path, BFCore.BrowserUA, "https://www.redgifs.com/", "Bearer " + token, null, 3, 30, st); }
        catch (BFException e)
        {
            if (e.Message.Contains("HTTP 401") || e.Message.Contains("HTTP 403")) { Token(true); text = BFCore.Request(Api + path, BFCore.BrowserUA, "https://www.redgifs.com/", "Bearer " + token, null, 2, 30, st); }
            else throw;
        }
        finally { last = DateTime.UtcNow; }
        var t0 = text.Trim();
        if (t0.StartsWith("<")) throw new BFException("Redgifs sent a web page instead of data. It may be down; try again later.");
        return BBJson.S.DeserializeObject(t0);
    }
    object TryGet(string path) { try { return Get(path); } catch { return null; } }

    public int CreatorCount(string user)
    {
        var o = TryGet("/v2/users/" + BFCore.Enc(user.ToLowerInvariant()) + "/search?order=new&count=1&page=1");
        if (o == null) return -1;
        return (int)BFCore.Long(BFCore.Prop(o, "total"));
    }
    public int SearchCount(string words)
    {
        var o = TryGet("/v2/gifs/search?tags=" + BFCore.Enc(words) + "&order=trending&count=1&page=1");
        int n = o == null ? -1 : (int)BFCore.Long(BFCore.Prop(o, "total"));
        if (n > 0) return n;
        o = TryGet("/v2/search/gifs?query=" + BFCore.Enc(words) + "&order=trending&count=1&page=1");
        return o == null ? n : (int)BFCore.Long(BFCore.Prop(o, "total"));
    }
    // a subreddit name -> the Redgifs niche with that name (as is, lower case, or with dashes between words)
    public int FindNiche(string name, out string niche)
    {
        niche = "";
        var tries = new List<string>();
        string lower = name.ToLowerInvariant();
        tries.Add(lower.Replace("_", "-"));
        string dashed = Regex.Replace(Regex.Replace(name, @"([a-z0-9])([A-Z])", "$1-$2"), @"[_\s]+", "-").ToLowerInvariant();
        if (!tries.Contains(dashed)) tries.Add(dashed);
        foreach (var t in tries)
        {
            var o = TryGet("/v2/niches/" + BFCore.Enc(t) + "/gifs?order=trending&count=1&page=1");
            if (o != null && BFCore.Has(o, "gifs")) { niche = t; return (int)BFCore.Long(BFCore.Prop(o, "total")); }
        }
        return -1;
    }

    // all posts of a source, page by page (each list item: the gif dictionary)
    public IEnumerable<object> Posts(GRSource s, Func<bool> stop)
    {
        if (s.Kind == "gifs")
        {
            for (int i = 0; i < s.Ids.Count; i += 50)
            {
                if (stop()) yield break;
                var chunk = s.Ids.Skip(i).Take(50).Select(x => x.ToLowerInvariant());
                var o = Get("/v2/gifs?ids=" + string.Join(",", chunk.Select(BFCore.Enc).ToArray()));
                foreach (var g in BFCore.Items(BFCore.Prop(o, "gifs"))) yield return g;
            }
            yield break;
        }
        string order = s.Order;
        string basePath;
        if (s.Kind == "creator") { if (order == "" || order == "latest" || order == "trending") order = "new"; basePath = "/v2/users/" + BFCore.Enc(s.Value.ToLowerInvariant()) + "/search?order=" + order; }
        else if (s.Kind == "niche") { if (order == "") order = "trending"; basePath = "/v2/niches/" + BFCore.Enc(s.Value.ToLowerInvariant()) + "/gifs?order=" + order; }
        else
        {
            if (order == "") order = "trending";
            // posts with that tag (what the suggestions offer); when there are none, Redgifs' free-text search
            string type = Type != "" ? "&type=" + Type : "";
            basePath = "/v2/gifs/search?tags=" + BFCore.Enc(s.Value) + type + "&order=" + order;
            object first = null;
            try { first = Get(basePath + "&count=1&page=1"); } catch { }
            if (first == null || BFCore.Items(BFCore.Prop(first, "gifs")).Count == 0)
            {
                basePath = "/v2/search/gifs?query=" + BFCore.Enc(s.Value) + "&order=" + order;
                try { first = Get(basePath + "&count=1&page=1"); } catch { basePath = "/v2/search/gifs?query=" + BFCore.Enc(s.Value) + "&order=new"; }
            }
        }
        for (int page = 1; page < 1000; page++)
        {
            if (stop()) yield break;
            object o;
            try { o = Get(basePath + "&count=80&page=" + page); }
            catch (BFException e)
            {
                // an order this list doesn't know: the list's own default
                if (page == 1 && e.Message.Contains("HTTP 400") && basePath.Contains("order=")) { basePath = Regex.Replace(basePath, @"order=[a-z0-9]+", "order=new"); o = Get(basePath + "&count=80&page=" + page); }
                else throw;
            }
            var gifs = BFCore.Items(BFCore.Prop(o, "gifs"));
            if (gifs.Count == 0) yield break;
            foreach (var g in gifs) yield return g;
            long pages = BFCore.Long(BFCore.Prop(o, "pages"));
            if (pages > 0 && page >= pages) yield break;
        }
    }
    // the pictures of a gallery post (several pictures in one post)
    public List<object> Gallery(string galleryId)
    {
        var o = TryGet("/v2/gallery/" + BFCore.Enc(galleryId));
        return o == null ? new List<object>() : BFCore.Items(BFCore.Prop(o, "gifs"));
    }
}

// ---------------------------------------------------------------------- one download job (Redgifs or Hypnotube)
public partial class GRJob
{
    public string Target, Site;
    public BFState St;
    public int Max;
    public bool Videos, Images, Sd;
    string tagDir, indexPath;
    readonly HashSet<string> done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    string curNiche = "";
    readonly HashSet<string> refreshed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> withNiches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);     // files whose index line has niches already

    void Log(string m) { St.Write(m); if (!m.StartsWith("Saved ")) BBLog.Write("Get Real: " + m); }
    // a page that didn't give what was expected is kept in data\addons\get-real\debug (the newest few), to see what the site sent
    static int debugN = 0;
    static void KeepPage(string what, string html)
    {
        try
        {
            string dir = Path.Combine(BBAddons.UserDir(BBGetReal.AddonId), "debug");
            Directory.CreateDirectory(dir);
            int n = Interlocked.Increment(ref debugN) % 5;
            File.WriteAllText(Path.Combine(dir, "page" + n + " - " + what + ".html"), html ?? "", new UTF8Encoding(false));
        }
        catch { }
    }
    bool Enough { get { return St.Stop || St.Downloaded >= Max; } }

    public void Run(List<GRSource> sources)
    {
        tagDir = Path.Combine(Target, "image tags");
        indexPath = Path.Combine(tagDir, "_BooruFetch_index.jsonl");
        Directory.CreateDirectory(Target);
        Directory.CreateDirectory(tagDir);
        foreach (var f in Directory.GetFiles(Target, ".bw_*.part")) { try { File.Delete(f); } catch { } }
        try
        {
            if (File.Exists(indexPath))
                foreach (var l in BBVault.ReadLines(indexPath))
                    if (l != null && l.Contains("\"niche\":")) { var fm = Regex.Match(l, "\"file\"\\s*:\\s*\"([^\"]+)\""); if (fm.Success) withNiches.Add(fm.Groups[1].Value); }
        }
        catch { }
        string sn; if (!BBGetReal.SiteNames.TryGetValue(Site, out sn)) sn = Site;
        Log("Get Real: downloading from " + sn + " into " + Target);
        try
        {
            if (Site == "redgifs") RunRedgifs(sources);
            else if (Site == "civitai") RunCivitai(sources);
            else if (Site == "pornhub") RunPornhub(sources);
            else if (Site == "elitebabes") RunEliteBabes(sources);
            else if (Site == "pmvhaven") RunPmvHaven(sources);
            else if (Site == "wallhaven") RunWallhaven(sources);
            else RunHypnotube(sources);
        }
        catch (Exception e) { Log("Stopped: " + e.Message); }
        if (St.Stop) Log("Stopped.");
        Log("Done: " + St.Downloaded + " downloaded, " + St.Skipped + " already there, " + St.Filtered + " filtered, " + St.Blocked + " blocked by the safety filter, " + St.Failed + " failed.");
    }

    // ---- Redgifs
    void RunRedgifs(List<GRSource> sources)
    {
        var rg = new RGClient(St);
        rg.Type = Videos && !Images ? "g" : Images && !Videos ? "i" : "";
        foreach (var s in sources)
        {
            if (Enough) break;
            St.Status = "Redgifs: " + s.Label();
            curNiche = s.Kind == "niche" ? s.Value.ToLowerInvariant() : "";
            Log("Looking at " + s.Label() + "...");
            int before = St.Downloaded;
            try
            {
                foreach (var g in rg.Posts(s, () => Enough))
                {
                    if (Enough) break;
                    string gallery = BFCore.Str(BFCore.Prop(g, "gallery"));
                    if (gallery != "" && Images)
                    {
                        var pics = rg.Gallery(gallery);
                        if (pics.Count > 0) { foreach (var p in pics) { if (Enough) break; RedgifsPost(p, g); } continue; }
                    }
                    RedgifsPost(g, null);
                }
            }
            catch (Exception e) { Log("Redgifs: " + e.Message); }
            Log(s.Label() + ": " + (St.Downloaded - before) + " new.");
        }
    }
    void RedgifsPost(object g, object parent)
    {
        string id = BFCore.Str(BFCore.Prop(g, "id")).ToLowerInvariant();
        if (id == "" || !done.Add("rg:" + id)) return;
        Interlocked.Increment(ref St.Seen);
        string hd = BFCore.Str(BFCore.Prop(g, "urls.hd")), sdu = BFCore.Str(BFCore.Prop(g, "urls.sd"));
        string url = Sd && sdu != "" ? sdu : (hd != "" ? hd : sdu);
        if (url == "") { Interlocked.Increment(ref St.Failed); Log("No file for " + id); return; }
        string ext = Regex.Match(url, @"\.([a-z0-9]{3,4})(?:\?|$)", RegexOptions.IgnoreCase).Groups[1].Value.ToLowerInvariant();
        if (ext == "") ext = "mp4";
        bool video = ext == "mp4" || ext == "webm" || ext == "mov";
        if (video ? !Videos : !Images) { Interlocked.Increment(ref St.Filtered); return; }
        var tags = new List<string>();
        foreach (var t in BFCore.Items(BFCore.Prop(g, "tags"))) { string x = Norm(Convert.ToString(t)); if (x.Length > 0 && !tags.Contains(x)) tags.Add(x); }
        if (parent != null) foreach (var t in BFCore.Items(BFCore.Prop(parent, "tags"))) { string x = Norm(Convert.ToString(t)); if (x.Length > 0 && !tags.Contains(x)) tags.Add(x); }
        string user = BFCore.Str(BFCore.Prop(g, "userName"));
        if (user == "" && parent != null) user = BFCore.Str(BFCore.Prop(parent, "userName"));
        string desc = BFCore.Str(BFCore.Prop(g, "description"));
        if (Bad(tags, desc)) { Interlocked.Increment(ref St.Blocked); return; }
        string th = BFCore.Str(BFCore.Prop(g, "urls.thumbnail"));
        if (th == "" || th.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) || th.Contains(".mp4?")) th = BFCore.Str(BFCore.Prop(g, "urls.poster"));
        if (!video) th = "";            // a picture makes its own thumbnail
        // the niches it is in (Redgifs' theme collections): a tag kind of their own, so the library can search them (niche:name)
        var niches = new List<string>();
        foreach (var src in new[] { g, parent })
            foreach (var x in BFCore.Items(BFCore.Prop(src, "niches")))
            {
                string nid = x is string ? (string)x : BFCore.Str(BFCore.Prop(x, "id"));
                nid = Norm(nid.Replace('-', '_'));
                if (nid.Length > 0 && !niches.Contains(nid)) niches.Add(nid);
            }
        if (curNiche != "") { string cn = Norm(curNiche.Replace('-', '_')); if (!niches.Contains(cn)) niches.Insert(0, cn); }
        Save("redgifs", id, url, ext, "https://www.redgifs.com/", tags, Norm(user), "https://www.redgifs.com/watch/" + id, "", th, niches);
    }

    // ---- Hypnotube (web pages: video links, or list pages that are followed page by page)
    static readonly Regex rxVideo = new Regex(@"(?:https?://(?:www\.)?hypnotube\.com)?(/video/[A-Za-z0-9\-_%]+-(\d+)\.html)", RegexOptions.IgnoreCase);
    static readonly Regex rxMp4 = new Regex(@"https?:(?:\\?/){2}media\.hypnotube\.com(?:\\?/)videos(?:\\?/)[^""'\s<>]+?\.mp4[^""'\s<>]*", RegexOptions.IgnoreCase);
    static readonly Regex rxSource = new Regex(@"<source\b[^>]*?\bsrc=[""'](?<u>https?://[^""']+?\.mp4[^""']*)[""']", RegexOptions.IgnoreCase);
    static readonly Regex rxTagsBlock = new Regex(@"<div class=""tags-block"">(.*?)</div>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
    static readonly Regex rxSearchTag = new Regex(@"data-search-tag=""([^""]+)""", RegexOptions.IgnoreCase);
    static readonly Regex rxOgImage = new Regex(@"<meta[^>]+property=[""']og:image[""'][^>]+content=[""']([^""']+)[""']", RegexOptions.IgnoreCase);
    static readonly Regex rxAnyMp4 = new Regex(@"https?:(?:\\?/){2}[A-Za-z0-9\-\.]*hypnotube\.com(?:\\?/)[^""'\s<>]+?\.mp4[^""'\s<>]*", RegexOptions.IgnoreCase);
    static readonly Regex rxChannel = new Regex(@"/channels/\d+/([A-Za-z0-9\-_]+)/", RegexOptions.IgnoreCase);
    static readonly Regex rxTagLink = new Regex(@"/(?:tags?|search)/([A-Za-z0-9\-_%+]+)/?[""']", RegexOptions.IgnoreCase);
    static readonly Regex rxUser = new Regex(@"/user/([A-Za-z0-9_\-\.]+)-\d+/", RegexOptions.IgnoreCase);
    static readonly Regex rxOgTitle = new Regex(@"<meta[^>]+property=[""']og:title[""'][^>]+content=[""']([^""']*)[""']", RegexOptions.IgnoreCase);
    static readonly Regex rxNext = new Regex(@"<a\b[^>]*?(?:rel=[""']next[""'][^>]*?href=[""']([^""']+)[""']|href=[""']([^""']+)[""'][^>]*?rel=[""']next[""']|href=[""']([^""']+)[""'][^>]*>\s*(?:Next|&gt;|&raquo;|\u00bb|\u203a)\s*<)", RegexOptions.IgnoreCase);
    DateTime lastPage = DateTime.MinValue;
    string lastVideoHtml = "";
    int keptRefused = 0;
    readonly CookieContainer jar = new CookieContainer();
    bool warmed;

    HttpWebRequest Req(string url, string referer, bool page)
    {
        var req = (HttpWebRequest)WebRequest.Create(url);
        req.UserAgent = BFCore.BrowserUA;
        req.CookieContainer = jar;
        req.AllowAutoRedirect = true;
        req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
        req.Accept = page ? "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8" : "*/*";
        req.Headers["Accept-Language"] = "en-US,en;q=0.9";
        if (!string.IsNullOrEmpty(referer)) req.Referer = referer;
        req.Timeout = page ? 40000 : 300000; req.ReadWriteTimeout = page ? 40000 : 300000;
        return req;
    }
    static string Fail(WebException ex)
    {
        var r = ex.Response as HttpWebResponse;
        int code = 0; if (r != null) { try { code = (int)r.StatusCode; } catch { } try { r.Close(); } catch { } }
        return code > 0 ? "HTTP " + code : ex.Message;
    }
    // the home page once, so the site gives its cookies like it does to a browser
    void Warm(string url) { if (warmed) return; warmed = true; try { Page(url, null); } catch { } }
    void Warm()
    {
        if (warmed) return;
        warmed = true;
        try { Page("https://hypnotube.com/", null); } catch { }
    }
    string Page(string url, string referer) { string fin; return Page(url, referer, null, out fin); }
    string Page(string url, string referer, string form, out string finalUrl)
    {
        finalUrl = url;
        double gap = (DateTime.UtcNow - lastPage).TotalMilliseconds;
        if (gap < 1200) St.Sleep((int)(1200 - gap));
        try
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    var req = Req(url, referer, true);
                    if (form != null)
                    {
                        req.Method = "POST";
                        req.ContentType = "application/x-www-form-urlencoded";
                        byte[] body = Encoding.UTF8.GetBytes(form);
                        req.ContentLength = body.Length;
                        using (var rs = req.GetRequestStream()) rs.Write(body, 0, body.Length);
                    }
                    string text;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        finalUrl = resp.ResponseUri.ToString();
                        text = sr.ReadToEnd();
                    }
                    // the site's "Checking access" page (a browser check): answered once like a browser, then asked again
                    if (text.Contains("id=\"gate-config\"") && gatesPassed < 2 && attempt < 4)
                    {
                        gatesPassed++;
                        PassGate(text, finalUrl);
                        continue;
                    }
                    return text;
                }
                catch (WebException ex)
                {
                    var er = ex.Response as HttpWebResponse;
                    if (er != null && (int)er.StatusCode >= 400 && keptErrors++ < 3)
                    {
                        try { using (var es = new StreamReader(er.GetResponseStream(), Encoding.UTF8)) KeepPage("error " + (int)er.StatusCode, "<!-- " + url + " -> " + er.ResponseUri + " -->\n" + es.ReadToEnd()); } catch { }
                        BBLog.Write("Get Real: " + (form != null ? "POST " : "") + url + " -> HTTP " + (int)er.StatusCode + " (" + er.ResponseUri + ")");
                    }
                    string why = Fail(ex);
                    if (attempt < 3 && (why == "HTTP 429" || why.StartsWith("HTTP 5") || !why.StartsWith("HTTP"))) { St.Sleep(4000 * attempt); continue; }
                    throw new BFException(why);
                }
            }
        }
        finally { lastPage = DateTime.UtcNow; }
    }
    // ---- the "Checking access" page some sites show first: it sends the browser's time zone and languages (taken from
    // BooruWare's own window, so they're your PC's real ones). A location check, if asked for, is declined, like a
    // browser where you said no; Get Real never sends or makes up a location. (Approved by the user, Dec 2026.)
    public string Tz = "", Langs = "";
    int gatesPassed = 0, keptErrors = 0;
    void PassGate(string html, string pageUrl)
    {
        var cm = Regex.Match(html, @"<script[^>]*id=""gate-config""[^>]*>([\s\S]*?)</script>", RegexOptions.IgnoreCase);
        if (!cm.Success) throw new BFException("the site's access check couldn't be read");
        var cfg = BBJson.Parse(cm.Groups[1].Value);
        string endpoint = BBJson.Str(cfg, "endpoint"), ret = BBJson.Str(cfg, "returnPath");
        if (endpoint == "") throw new BFException("the site's access check couldn't be read");
        Uri pu = new Uri(pageUrl);
        endpoint = new Uri(pu, endpoint).ToString();
        if (ret == "") ret = pu.PathAndQuery;
        var langs = (Langs ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0 && x.Length < 20).Take(5).ToArray();
        if (langs.Length == 0) langs = new[] { "en-US", "en" };
        var payload = new Dictionary<string, object> { { "timeZone", string.IsNullOrEmpty(Tz) ? "UTC" : Tz }, { "languages", langs } };
        Log("Answering the site's access check (time zone and languages)...");
        var ans = GatePost(endpoint + "?return=" + Uri.EscapeDataString(ret), payload, pageUrl);
        if (BBJson.Str(ans, "escalate") == "geolocation" && BBJson.Str(ans, "challenge") != "")
        {
            payload["geoDeclined"] = true;
            payload["geoChallenge"] = BBJson.Str(ans, "challenge");
            ans = GatePost(endpoint + "?return=" + Uri.EscapeDataString(ret), payload, pageUrl);
            if (GateError(ans)) throw new BFException("the site wants your location before it lets you in, and Get Real doesn't share locations");
        }
        if (GateError(ans)) throw new BFException("the site's access check said no (it may not allow visits from where you are)");
        string redir = BBJson.Str(ans, "redirect");
        if (redir != "") { try { Page(new Uri(pu, redir).ToString(), pageUrl); } catch { } }
    }
    static bool GateError(Dictionary<string, object> ans)
    {
        object e; if (!ans.TryGetValue("error", out e) || e == null) return false;
        if (e is bool) return (bool)e;
        string s = Convert.ToString(e); return s != "" && s != "0" && !s.Equals("false", StringComparison.OrdinalIgnoreCase);
    }
    Dictionary<string, object> GatePost(string url, Dictionary<string, object> payload, string referer)
    {
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                var req = Req(url, referer, false);
                req.Method = "POST";
                req.ContentType = "application/json";
                req.Accept = "application/json";
                try { var ru = new Uri(referer); req.Headers["Origin"] = ru.Scheme + "://" + ru.Host; } catch { }
                byte[] body = Encoding.UTF8.GetBytes(BBJson.Ser(payload));
                req.ContentLength = body.Length;
                using (var rs = req.GetRequestStream()) rs.Write(body, 0, body.Length);
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string t = sr.ReadToEnd();
                    if (!t.TrimStart().StartsWith("{")) { KeepPage("access check answer", t); throw new BFException("the site's access check sent something unexpected"); }
                    return BBJson.Parse(t);
                }
            }
            catch (WebException ex)
            {
                if (attempt == 2) { string why = Fail(ex); throw new BFException("the site's access check failed (" + why + ")"); }
                St.Sleep(800);
            }
        }
        return new Dictionary<string, object>();
    }

    // a video file, with the same cookies and the video page as referer (like the site's own player)
    void Download(string url, string referer, string file)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                var req = Req(url, referer, false);
                if (attempt == 2) req.AddRange(0);            // the way a browser's video player asks for it
                try { var ru = new Uri(referer); req.Headers["Origin"] = ru.Scheme + "://" + ru.Host; } catch { }
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var s = resp.GetResponseStream())
                using (var fs = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                {
                    var buf = new byte[1 << 16]; int n;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0) { if (St.Stop && St.Done) throw new BFException("stopped"); fs.Write(buf, 0, n); }
                }
                return;
            }
            catch (WebException ex)
            {
                string why = Fail(ex);
                if (attempt < 2 && why == "HTTP 403") continue;
                if (attempt < 3 && (why == "HTTP 429" || why.StartsWith("HTTP 5") || !why.StartsWith("HTTP"))) { St.Sleep(4000 * attempt); continue; }
                throw new BFException(why == "HTTP 403" ? "the video server refused it (HTTP 403)" : why);
            }
        }
    }
    void RunHypnotube(List<GRSource> sources)
    {
        var links = new List<string>();
        var searches = new List<string>();
        foreach (var s in sources)
        {
            if (s.Kind == "search") searches.Add(s.Value);
            else links.AddRange(s.Ids);
        }
        Warm();
        // a search is sent like the site's own search box; it remembers the search in its session, so the next pages
        // are plain addresses (/search/<words>/page2.html). It answers "Search error" to searches that come too fast.
        foreach (var q in searches)
        {
            try { HtSearch(q); }
            catch (Exception e) { Log("Search \"" + q + "\": " + e.Message); }
        }
        bool blockedOnce = false;
        foreach (var link in links)
        {
            if (Enough) break;
            try
            {
                if (rxVideo.IsMatch(link) && link.IndexOf("/video/", StringComparison.OrdinalIgnoreCase) >= 0) { Video(AbsUrl(link)); continue; }
                ListPages(AbsUrl(link), null);
            }
            catch (BFException e)
            {
                if (!blockedOnce && (e.Message.Contains("HTTP 403") || e.Message.Contains("HTTP 503")))
                {
                    blockedOnce = true;
                    Log("Hypnotube is blocking BooruWare right now (its protection against automated visits). Try again later, or with fewer links at a time.");
                }
                else Log(link + ": " + e.Message.Replace(" Check your username/ID and API key in Settings > Site accounts.", ""));
            }
            catch (Exception e) { Log(link + ": " + e.Message); }
        }
    }
    DateTime lastSearch = DateTime.MinValue;
    // the search box: the address its form uses (/search), or the other one some versions of the site use (/searchgate.php)
    string HtPost(string q, out string fin)
    {
        string form = "q=" + Uri.EscapeDataString(q).Replace("%20", "+");
        try { return Page("https://hypnotube.com/search", "https://hypnotube.com/", form + "&type=videos", out fin); }
        catch (BFException e)
        {
            if (!e.Message.Contains("HTTP 404") && !e.Message.Contains("HTTP 405")) throw;
            Log("Hypnotube's search form answered " + e.Message + ": trying its other search address.");
            St.Sleep(3300); lastSearch = DateTime.UtcNow;
            return Page("https://hypnotube.com/searchgate.php", "https://hypnotube.com/", form + "&type=", out fin);
        }
    }
    string HtSearchPage(string q, int page)
    {
        string slug = Uri.EscapeDataString(q);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            double gap = (DateTime.UtcNow - lastSearch).TotalMilliseconds;
            if (gap < 3300) St.Sleep((int)(3300 - gap));
            lastSearch = DateTime.UtcNow;
            string fin, html;
            if (page == 1 || attempt > 0)
            {
                html = HtPost(q, out fin);
                if (page > 1) { St.Sleep(3300); lastSearch = DateTime.UtcNow; html = Page("https://hypnotube.com/search/" + slug + "/page" + page + ".html", "https://hypnotube.com/"); }
            }
            else html = Page("https://hypnotube.com/search/" + slug + "/page" + page + ".html", "https://hypnotube.com/");
            if (html.IndexOf("/video/", StringComparison.OrdinalIgnoreCase) >= 0 || html.IndexOf("Search error", StringComparison.OrdinalIgnoreCase) < 0) return html;
        }
        throw new BFException("Hypnotube refused the search (it limits how fast searches may come). Try again in a minute.");
    }
    void HtSearch(string q)
    {
        var seenHere = new HashSet<string>();
        for (int page = 1; page <= 200 && !Enough; page++)
        {
            St.Status = "Hypnotube: search page " + page;
            string html = HtSearchPage(q, page);
            var vids = new List<string>();
            foreach (Match m in rxVideo.Matches(html)) { string v = "https://hypnotube.com" + m.Groups[1].Value; if (seenHere.Add(v)) vids.Add(v); }
            if (vids.Count == 0) { if (page == 1) { KeepPage("search", html); Log("The search for \"" + q + "\" found no videos."); } break; }
            foreach (var v in vids) { if (Enough) break; Video(v); }
            if (html.IndexOf("page" + (page + 1) + ".html", StringComparison.OrdinalIgnoreCase) < 0) break;
        }
    }
    // a list page (a channel, a creator's uploads, search results): its videos, then its next pages
    void ListPages(string url, string html)
    {
        for (int page = 1; page <= 200 && url != null && !Enough; page++)
        {
            St.Status = "Hypnotube: reading list page " + page;
            if (html == null) html = Page(url, "https://hypnotube.com/");
            var vids = new List<string>();
            foreach (Match m in rxVideo.Matches(html)) { string v = "https://hypnotube.com" + m.Groups[1].Value; if (!vids.Contains(v)) vids.Add(v); }
            if (vids.Count == 0) { if (page == 1) { KeepPage("list", html); Log("No video links on " + url + " (" + html.Length + " characters received) - paste a channel, creator or search results page, or video links."); } break; }
            foreach (var v in vids) { if (Enough) break; Video(v); }
            string next = NextPage(html, url);
            html = null;
            url = next;
        }
    }
    static string AbsUrl(string u)
    {
        u = WebUtility.HtmlDecode(u.Trim());
        if (u.StartsWith("//")) return "https:" + u;
        if (u.StartsWith("/")) return "https://hypnotube.com" + u;
        if (!u.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return "https://" + u;
        return u;
    }
    static string NextPage(string html, string current)
    {
        var m = rxNext.Match(html);
        if (!m.Success) return null;
        string h = m.Groups[1].Success && m.Groups[1].Value != "" ? m.Groups[1].Value : m.Groups[2].Success && m.Groups[2].Value != "" ? m.Groups[2].Value : m.Groups[3].Value;
        if (string.IsNullOrEmpty(h) || h == "#" || h.StartsWith("javascript", StringComparison.OrdinalIgnoreCase)) return null;
        string next;
        try { next = new Uri(new Uri(current), WebUtility.HtmlDecode(h)).ToString(); } catch { return null; }
        if (!next.Contains("hypnotube.com") || next == current) return null;
        return next;
    }
    void Video(string pageUrl)
    {
        var m = rxVideo.Match(pageUrl);
        if (!m.Success) return;
        string id = m.Groups[2].Value;
        if (!done.Add("ht:" + id)) return;
        Interlocked.Increment(ref St.Seen);
        if (!Videos) { Interlocked.Increment(ref St.Filtered); return; }
        string file = "hypnotube_" + id + ".mp4";
        if (Have(file)) { Interlocked.Increment(ref St.Skipped); return; }
        St.Status = "Hypnotube: reading video " + id;
        string html = Page(pageUrl, "https://hypnotube.com/");
        lastVideoHtml = html;
        // the player's own <source> first, the biggest one (the copy in the page's data has its "&" written as \u0026)
        Match mm = Match.Empty; int bestSize = -1;
        foreach (Match sm in Regex.Matches(html, @"<source\b[^>]*>", RegexOptions.IgnoreCase))
        {
            var su = rxSource.Match(sm.Value);
            if (!su.Success || su.Groups["u"].Value.Contains("blank.mp4")) continue;
            var sz = Regex.Match(sm.Value, @"sizes=[""']?(\d+)", RegexOptions.IgnoreCase);
            int n = sz.Success ? int.Parse(sz.Groups[1].Value) : 0;
            if (n > bestSize) { bestSize = n; mm = su; }
        }
        if (!mm.Success) mm = rxMp4.Match(html);
        if (!mm.Success) mm = rxAnyMp4.Match(html);           // a video file on another of their servers
        if (!mm.Success) { KeepPage("video " + id, html); Interlocked.Increment(ref St.Failed); Log("No video file found on " + pageUrl + " (" + html.Length + " characters received; it may need a login, or the page changed)."); return; }
        string url = mm.Groups["u"].Success ? mm.Groups["u"].Value : mm.Value;
        url = WebUtility.HtmlDecode(url.Replace("\\/", "/").Replace("\\u0026", "&").Replace("\\u0026".ToUpperInvariant(), "&"));
        var tags = new List<string>();
        // only the video's own "Tags:" and "Categories:" boxes (the site's menu lists every category on every page)
        foreach (Match blk in rxTagsBlock.Matches(html))
        {
            string b = blk.Groups[1].Value;
            foreach (Match c in rxSearchTag.Matches(b)) { string t = Norm(WebUtility.HtmlDecode(c.Groups[1].Value).Replace('-', '_')); if (t.Length > 0 && t.Length < 60 && !tags.Contains(t)) tags.Add(t); }
            foreach (Match c in rxChannel.Matches(b)) { string t = Norm(Uri.UnescapeDataString(c.Groups[1].Value).Replace('-', '_')); if (t.Length > 0 && !tags.Contains(t)) tags.Add(t); }
        }
        // and the page's keywords line
        var kwm = Regex.Match(html, @"<meta[^>]+name=""keywords""[^>]+content=""([^""]*)""", RegexOptions.IgnoreCase);
        if (kwm.Success) foreach (var kw in WebUtility.HtmlDecode(kwm.Groups[1].Value).Split(',')) { string t = Norm(kw); if (t.Length > 0 && t.Length < 60 && !tags.Contains(t)) tags.Add(t); }
        var um = rxUser.Match(html);
        string user = um.Success ? Norm(um.Groups[1].Value) : "";
        var tm = rxOgTitle.Match(html);
        string title = tm.Success ? WebUtility.HtmlDecode(tm.Groups[1].Value).Trim() : "";
        if (Bad(tags, title)) { Interlocked.Increment(ref St.Blocked); return; }
        var im = rxOgImage.Match(html);
        Save("hypnotube", id, url, "mp4", pageUrl, tags, user, pageUrl.Split('?')[0], title, im.Success ? WebUtility.HtmlDecode(im.Groups[1].Value) : "", null);
    }

    // ---- saving: the same way the booru downloader does it (locked straight away when encryption is on)
    static string Norm(string t) { return Regex.Replace((t ?? "").Trim().ToLowerInvariant(), @"\s+", "_"); }
    static readonly HashSet<string> NoConsent = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "leak","leaks","leaked","leaked_nudes","hidden_cam","hiddencam","hidden_camera","spy_cam","spycam","spy","creepshot","creepshots",
        "upskirt","downblouse","candid","voyeur","non_consent","nonconsent","non_consensual","noncon","rape","forced","drunk","passed_out",
        "sleeping","asleep","unconscious","revenge","revenge_porn","exgf","ex_girlfriend","jailbait","high_school","highschool" };
    static bool Bad(List<string> tags, string title)
    {
        if (BFCore.IsBlocked(tags)) return true;
        foreach (var t in tags) if (NoConsent.Contains(t)) return true;
        if (!string.IsNullOrEmpty(title))
            foreach (var w in Regex.Split(title.ToLowerInvariant(), @"[^a-z0-9]+"))
                if (w.Length > 0 && (BFCore.Blocked.Contains(w) || NoConsent.Contains(w))) return true;
        return false;
    }
    // the site's own preview picture becomes the thumbnail (Windows can't make one from an encrypted video)
    void SaveThumb(string key, string url, string referer)
    {
        string tmp = Path.Combine(Target, ".bw_" + Guid.NewGuid().ToString("N") + ".part");
        try
        {
            BFCore.Request(url, BFCore.BrowserUA, referer, null, tmp, 1, 60, St);
            string kind = BFCore.MediaExt(tmp);
            if (kind == "jpg" || kind == "png" || kind == "webp") BBThumbs.Put(Regex.Replace(key.ToLowerInvariant(), @"[^a-z0-9_\-]", "_"), File.ReadAllBytes(tmp));
        }
        catch { }
        finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
    }
    bool Have(string file)
    {
        string dest = Path.Combine(Target, file);
        return File.Exists(dest) || File.Exists(BBVault.Resolve(dest));
    }
    public List<string> SkipTags = new List<string>();     // tags to skip ("Skip tags" in Get Real; * = any letters)
    List<Regex> skipRx;
    // a post with a tag (or a word in its title) from "Skip tags": not downloaded
    bool Unwanted(List<string> tags, string user, string title)
    {
        if (SkipTags.Count == 0) return false;
        if (skipRx == null)
            skipRx = SkipTags.Select(w => new Regex("^" + Regex.Escape(w).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase)).ToList();
        var words = new List<string>(tags);
        if (!string.IsNullOrEmpty(user)) words.Add(user);
        if (!string.IsNullOrEmpty(title)) { words.AddRange(Regex.Split(title.ToLowerInvariant(), @"[^a-z0-9]+").Where(w => w.Length > 0)); words.Add(Norm(title)); }
        foreach (var w in words) foreach (var rx in skipRx) if (rx.IsMatch(w)) return true;
        return false;
    }
    void Save(string site, string id, string url, string ext, string referer, List<string> tags, string user, string post, string title, string thumb, List<string> niches)
    {
        string baseName = site + "_" + id;
        if (Unwanted(niches != null ? tags.Concat(niches).ToList() : tags, user, title)) { Interlocked.Increment(ref St.Filtered); return; }
        foreach (var e in new[] { ext, "mp4", "jpg", "png", "webm", "gif" })
            if (Have(baseName + "." + e))
            {
                Interlocked.Increment(ref St.Skipped);
                // already downloaded earlier, but without a thumbnail: it gets one now
                if (thumb != "") { try { if (!File.Exists(BBThumbs.PathFor(Regex.Replace(baseName.ToLowerInvariant(), @"[^a-z0-9_\-]", "_")))) SaveThumb(baseName, thumb, referer); } catch { } }
                // and Redgifs posts from before niches were saved get them now (same date as before)
                if (niches != null && niches.Count > 0 && !withNiches.Contains(baseName + "." + e) && refreshed.Add(baseName))
                {
                    DateTime when = DateTime.Now;
                    try { when = File.GetLastWriteTime(BBVault.Resolve(Path.Combine(Target, baseName + "." + e))); } catch { }
                    WriteIndex(baseName + "." + e, site, id, tags, user, niches, title, post, when, url);
                }
                return;
            }
        string tmp = Path.Combine(Target, ".bw_" + Guid.NewGuid().ToString("N") + ".part");
        St.Status = "Downloading " + baseName;
        string real = null, why = "";
        try
        {
            // the web page sites: with their cookies and the page as referer, like a browser; the API sites as they are
            if (site != "redgifs" && site != "civitai" && site != "wallhaven") Download(url, referer, tmp);
            else BFCore.Request(url, BFCore.BrowserUA, referer, null, tmp, 2, 300, St);
            real = BFCore.MediaExt(tmp);
            if (real == null) { try { KeepPage("file " + baseName, File.ReadAllText(tmp)); } catch { } }
            if (real == null) why = "the site sent something that is not a picture or video";
        }
        catch (Exception e) { why = e.Message.Replace(" Check your username/ID and API key in Settings > Site accounts.", ""); }
        if (real == null)
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            Interlocked.Increment(ref St.Failed);
            Log("Could not download " + baseName + " - " + why);
            if (site == "hypnotube" && keptRefused++ < 2)
            {
                // for finding out why: the video page, and the file's address without its private token
                KeepPage("refused " + id, lastVideoHtml);
                string shown = Regex.Replace(url, @"([?&](?:token|sig|signature|hash|key)=)[^&]+", "$1(hidden)");
                BBLog.Write("Get Real: refused file address: " + shown);
                try { foreach (Cookie c in jar.GetCookies(new Uri("https://hypnotube.com/"))) BBLog.Write("Get Real: cookie from hypnotube: " + c.Name); } catch { }
            }
            return;
        }
        string fileName = baseName + "." + real;
        string dest = Path.Combine(Target, fileName);
        if (File.Exists(dest) || File.Exists(BBVault.Resolve(dest))) { try { File.Delete(tmp); } catch { } Interlocked.Increment(ref St.Skipped); return; }
        if (BBVault.Enabled && BBVault.Unlocked)
        {
            using (var src = new FileStream(tmp, FileMode.Open, FileAccess.Read, FileShare.Read)) BBVault.WriteLocked(src, Path.Combine(Target, BBVault.DiskName(fileName)), fileName);
            try { File.Delete(tmp); } catch { }
        }
        else File.Move(tmp, dest);
        Interlocked.Increment(ref St.Downloaded);

        WriteIndex(fileName, site, id, tags, user, niches, title, post, DateTime.Now, url);
        if (thumb != "") SaveThumb(site + "_" + id, thumb, referer);
        Log("Saved " + fileName);
        St.Sleep(400);
    }
    // the post's line in the folder's index (the newest line for a file is the one the library uses)
    void WriteIndex(string fileName, string site, string id, List<string> tags, string user, List<string> niches, string title, string post, DateTime added, string fileUrl)
    {
        var cats = new StringBuilder("{");
        if (user != "") cats.Append("\"artist\":").Append(BFCore.JsonList(new[] { user }));
        var nl = niches ?? new List<string>();
        var general = tags.Where(t => t != user && !nl.Contains(t)).ToArray();
        bool any = user != "";
        if (nl.Count > 0) { if (any) cats.Append(','); cats.Append("\"niche\":").Append(BFCore.JsonList(nl)); any = true; }
        if (general.Length > 0) { if (any) cats.Append(','); cats.Append("\"general\":").Append(BFCore.JsonList(general)); }
        cats.Append('}');
        var all = new List<string>(); if (user != "") all.Add(user); all.AddRange(nl); all.AddRange(general);
        string line = "{\"file\":" + BBJson.Esc(fileName) + ",\"site\":" + BBJson.Esc(site) + ",\"id\":" + BBJson.Esc(id)
            + ",\"rating\":" + BBJson.Esc(Rating ?? "explicit") + ",\"tags\":" + BFCore.JsonList(all.ToArray()) + ",\"categories\":" + cats.ToString()
            + (title != "" ? ",\"title\":" + BBJson.Esc(title) : "")
            + ",\"post\":" + BBJson.Esc(post) + ",\"source\":" + BBJson.Esc(post)
            + (fileUrl != null && fileUrl.StartsWith("http") ? ",\"fileurl\":" + BBJson.Esc(fileUrl) : "")
            + ",\"added\":\"" + added.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) + "\"}\n";
        try { BBVault.AppendLines(indexPath, new string[] { line }); } catch { }
    }
}
