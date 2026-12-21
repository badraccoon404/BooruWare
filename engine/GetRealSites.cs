// =====================================================================
//  BooruWare "Get Real" addon: more sites - Copyright (c) 2026 Badraccoon404 (badraccoon404@gmail.com). All rights reserved.
//
//  Civitai (its official API, and the search its own website uses), Pornhub (pictures from albums, and GIFs),
//  EliteBabes (galleries) and PMVHaven (videos), saved like every other Get Real download: into a download folder,
//  with their tags, the creator as an artist tag, the same safety filter. Only free, public posts.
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

public partial class GRJob
{
    public string Rating = "explicit";           // the rating written for the next saved post
    public string CivitaiLevel = "adult";        // Civitai: "adult" (R, X, XXX) or "all"
    public string CivitaiKey = "";               // the user's own Civitai API key (adult content needs a signed-in account)
    int notAdult = 0;

    // ------------------------------------------------------------------ shared: list pages read page by page
    // url(page) gives the address of each page; every item the pattern finds is handled once; stops when a page has nothing new
    void ListPaged(Func<int, string> url, Regex item, Func<Match, string> key, Action<string> handle, string referer, string what)
    {
        var seenHere = new HashSet<string>();
        for (int page = 1; page <= 300 && !Enough; page++)
        {
            St.Status = what + ": reading page " + page;
            string u = url(page);
            string html;
            try { html = Page(u, referer); }
            catch (BFException e) { if (page == 1) Log(what + ": " + e.Message); break; }
            int fresh = 0;
            var items = new List<string>();
            foreach (Match m in item.Matches(html)) { string k = key(m); if (seenHere.Add(k)) { items.Add(k); fresh++; } }
            if (fresh == 0) { if (page == 1) { KeepPage("list " + Site, html); Log(what + ": nothing found on " + u + " (" + html.Length + " characters received)."); } break; }
            foreach (var k in items) { if (Enough) break; try { handle(k); } catch (Exception e) { Log(k + ": " + e.Message); } }
        }
    }
    static string Abs(string u, string root)
    {
        u = WebUtility.HtmlDecode((u ?? "").Trim()).Replace("\\/", "/");
        if (u.StartsWith("//")) return "https:" + u;
        if (u.StartsWith("/")) return root + u;
        return u;
    }
    static List<string> Words(string s) { return Regex.Split(s ?? "", @"[,\n]+").Select(x => Norm(WebUtility.HtmlDecode(x).Trim())).Where(x => x.Length > 0 && x.Length < 60).Distinct().ToList(); }

    // ================================================================== Civitai
    DateTime lastApi = DateTime.MinValue;
    string Api(string url, bool trpc)
    {
        double gap = (DateTime.UtcNow - lastApi).TotalMilliseconds;
        if (gap < 800) St.Sleep((int)(800 - gap));
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                var req = Req(url, "https://civitai.com/", false);
                req.Accept = "application/json";
                if (trpc)
                {
                    req.ContentType = "application/json";
                    req.Headers["x-client"] = "web";
                    req.Headers["x-client-version"] = "5.0.1386";
                    req.Headers["x-client-date"] = ((long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds).ToString();
                    req.Headers["x-fingerprint"] = "undefined";
                }
                if (!string.IsNullOrEmpty(CivitaiKey)) req.Headers[HttpRequestHeader.Authorization] = "Bearer " + CivitaiKey;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) return sr.ReadToEnd();
            }
            catch (WebException ex)
            {
                string why = Fail(ex);
                if (attempt < 3 && (why == "HTTP 429" || why.StartsWith("HTTP 5") || !why.StartsWith("HTTP"))) { St.Sleep(5000 * attempt); continue; }
                throw new BFException("Civitai: " + why);
            }
            finally { lastApi = DateTime.UtcNow; }
        }
    }
    object Trpc(string endpoint, Dictionary<string, object> json, bool cursor)
    {
        var input = new Dictionary<string, object> { { "json", json } };
        if (cursor) input["meta"] = new Dictionary<string, object> { { "values", new Dictionary<string, object> { { "cursor", new object[] { "undefined" } } } } };
        string text = Api("https://civitai.com/api/trpc/" + endpoint + "?input=" + Uri.EscapeDataString(BBJson.Ser(input)), true);
        if (keptCivitai++ < 2) KeepPage("civitai " + endpoint + " answer", text);
        var t = text.TrimStart();
        if (t.StartsWith("<")) { KeepPage("civitai " + endpoint, text); throw new BFException("Civitai sent a web page instead of data."); }
        return BFCore.Prop(BBJson.S.DeserializeObject(t), "result.data.json");
    }
    // a tag's number (Civitai searches pictures by tag number)
    public static List<Dictionary<string, object>> CivitaiTags(GRJob j, string q)
    {
        var res = new List<Dictionary<string, object>>();
        var o = j.Trpc("tag.getAll", new Dictionary<string, object> { { "query", q }, { "entityType", new[] { "Image" } }, { "limit", 12 } }, false);
        var items = BFCore.Items(BFCore.Has(o, "items") ? BFCore.Prop(o, "items") : o);
        foreach (var x in items)
        {
            long id = BFCore.Long(BFCore.Prop(x, "id")); string name = BFCore.Str(BFCore.Prop(x, "name"));
            if (id > 0 && name != "") res.Add(new Dictionary<string, object> { { "id", id }, { "name", name }, { "count", BFCore.Long(BFCore.Prop(x, "stats.imageCountAllTime")) } });
        }
        return res;
    }
    void RunCivitai(List<GRSource> sources)
    {
        int level = CivitaiLevel == "all" ? 31 : 28;      // 1 PG, 2 PG-13, 4 R, 8 X, 16 XXX
        string sort = "Newest";
        foreach (var s in sources)
        {
            if (Enough) break;
            sort = s.Order == "reactions" ? "Most Reactions" : s.Order == "comments" ? "Most Comments" : "Newest";
            St.Status = "Civitai: " + s.Label(); Log("Looking at " + s.Label() + "...");
            int before = St.Downloaded;
            try
            {
                if (s.Kind == "search")
                {
                    // a tag: its number first, then its pictures
                    var tags = CivitaiTags(this, s.Value);
                    var tag = tags.FirstOrDefault(t => string.Equals(Convert.ToString(t["name"]), s.Value, StringComparison.OrdinalIgnoreCase)) ?? tags.FirstOrDefault();
                    if (tag == null) { Log("Civitai has no picture tag called \"" + s.Value + "\"."); continue; }
                    Log("Using Civitai's tag \"" + tag["name"] + "\" (number " + tag["id"] + ").");
                    CivitaiInfinite(new Dictionary<string, object> { { "tags", new[] { Convert.ToInt64(tag["id"]) } } }, level, sort);
                }
                else if (s.Kind == "creator") CivitaiRest("username=" + Uri.EscapeDataString(s.Value), sort);
                else if (s.Kind == "pages")
                    foreach (var link in s.Ids)
                    {
                        if (Enough) break;
                        Match m;
                        if ((m = Regex.Match(link, @"civitai\.com/images/(\d+)", RegexOptions.IgnoreCase)).Success)
                        {
                            var img = Trpc("image.get", new Dictionary<string, object> { { "id", long.Parse(m.Groups[1].Value) } }, false);
                            if (img != null) CivitaiItem(img, true, null);
                        }
                        else if ((m = Regex.Match(link, @"civitai\.com/posts/(\d+)", RegexOptions.IgnoreCase)).Success) CivitaiRest("postId=" + m.Groups[1].Value, sort);
                        else if ((m = Regex.Match(link, @"civitai\.com/models/(\d+)(?:[^?#]*\?[^#]*modelVersionId=(\d+))?", RegexOptions.IgnoreCase)).Success)
                            CivitaiRest(m.Groups[2].Success ? "modelVersionId=" + m.Groups[2].Value : "modelId=" + m.Groups[1].Value, sort);
                        else if ((m = Regex.Match(link, @"civitai\.com/user/([A-Za-z0-9_\-\.]+)", RegexOptions.IgnoreCase)).Success) CivitaiRest("username=" + Uri.EscapeDataString(m.Groups[1].Value), sort);
                        else Log("Not a Civitai picture, post, model or user link: " + link);
                    }
            }
            catch (Exception e) { Log(s.Label() + ": " + e.Message); }
            Log(s.Label() + ": " + (St.Downloaded - before) + " new.");
            if (St.Downloaded == before && notAdult > 0)
                Log(CivitaiKey == "" ? "Civitai only shows adult pictures to signed-in accounts: add your Civitai API key in Get Real (Civitai › API key), and switch on mature content in your Civitai settings."
                                     : "Civitai sent no adult pictures, even with your API key: check that mature content is switched on in your Civitai account settings.");
        }
    }
    // the official API: a creator, a post, a model's gallery
    int keptCivitai = 0, whyShown = 0;
    void Skip(string why) { Interlocked.Increment(ref St.Filtered); if (whyShown++ < 4) Log("Skipped a Civitai post: " + why); }
    void CivitaiRest(string filter, string sort)
    {
        string url = "https://civitai.com/api/v1/images?limit=100&sort=" + Uri.EscapeDataString(sort) + "&period=AllTime&" + filter;
        for (int page = 0; page < 500 && url != "" && !Enough; page++)
        {
            St.Status = "Civitai: reading page " + (page + 1);
            string text = Api(url, false);
            var o = BBJson.S.DeserializeObject(text);
            var items = BFCore.Items(BFCore.Prop(o, "items"));
            if (items.Count == 0) { if (page == 0) Log("Civitai: nothing found."); break; }
            foreach (var x in items) { if (Enough) break; CivitaiItem(x, false, null); }
            url = BFCore.Str(BFCore.Prop(o, "metadata.nextPage"));
        }
    }
    // the search the website uses: pictures with a tag
    void CivitaiInfinite(Dictionary<string, object> filter, int level, string sort)
    {
        object cursor = null;
        for (int page = 0; page < 500 && !Enough; page++)
        {
            St.Status = "Civitai: reading page " + (page + 1);
            var p = new Dictionary<string, object> {
                { "period", "AllTime" }, { "sort", sort }, { "browsingLevel", level }, { "withMeta", true }, { "useIndex", true },
                { "include", new[] { "cosmetics" } }, { "types", new[] { "image", "video" } }, { "cursor", cursor } };
            foreach (var kv in filter) p[kv.Key] = kv.Value;
            var o = Trpc("image.getInfinite", p, cursor == null);
            var items = BFCore.Items(BFCore.Prop(o, "items"));
            if (items.Count == 0) { if (page == 0) Log("Civitai: nothing found."); break; }
            foreach (var x in items) { if (Enough) break; CivitaiItem(x, true, null); }
            cursor = BFCore.Prop(o, "nextCursor");
            if (cursor == null || BFCore.Str(cursor) == "") break;
        }
    }
    static readonly Regex rxCivOpt = new Regex(@"/(?:(?:width|height|anim|original|quality|optimized|transcode)=[^/]*)/", RegexOptions.IgnoreCase);
    void CivitaiItem(object x, bool trpc, object unused)
    {
        string id = BFCore.Str(BFCore.Prop(x, "id"));
        if (id == "" || !done.Add("cv:" + id)) return;
        Interlocked.Increment(ref St.Seen);
        // never: pictures Civitai marks as showing a minor or a real person
        if (BFCore.Truthy(BFCore.Prop(x, "minor")) || BFCore.Truthy(BFCore.Prop(x, "poi"))) { Interlocked.Increment(ref St.Blocked); return; }
        string type = BFCore.Str(BFCore.Prop(x, "type")).ToLowerInvariant();
        string u = BFCore.Str(BFCore.Prop(x, "url")), name = BFCore.Str(BFCore.Prop(x, "name"));
        bool video = type == "video" || Regex.IsMatch(u, @"\.(mp4|webm)(\?|$)", RegexOptions.IgnoreCase);
        if (video ? !Videos : !Images) { Skip((video ? "a video, and Videos isn't ticked" : "a picture, and Pictures isn't ticked") + " (type \"" + type + "\")"); return; }
        // how explicit: the official API says None / Soft / Mature / X, the website a number (1, 2, 4, 8, 16)
        object lv = BFCore.Prop(x, "nsfwLevel");
        int lvl = 0; string ls = BFCore.Str(lv);
        if (!int.TryParse(ls, out lvl)) lvl = ls == "X" ? 8 : ls == "Mature" ? 4 : ls == "Soft" ? 2 : ls == "None" ? 1 : 0;
        if (CivitaiLevel != "all" && lvl > 0 && lvl < 4) { notAdult++; Skip("not adult (level " + ls + ")"); return; }
        Rating = lvl >= 8 ? "explicit" : lvl >= 4 ? "questionable" : lvl >= 2 ? "sensitive" : lvl == 1 ? "general" : "explicit";
        // the original file
        string full, thumb = "";
        if (u.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            full = rxCivOpt.IsMatch(u) ? rxCivOpt.Replace(u, video ? "/original=true,quality=100/" : "/original=true/", 1) : u;
            if (video) thumb = rxCivOpt.Replace(u, "/anim=false,width=450/", 1);
        }
        else
        {
            string bas = "https://image.civitai.com/xG1nkqKTMzGDvpLrqFT7WA/" + u;
            full = video ? bas + "/original=true,quality=100/" + id + ".webm" : bas + "/original=true/" + (name != "" ? Uri.EscapeDataString(name) : id + ".png");
            if (video) thumb = bas + "/anim=false,width=450/" + id + ".jpeg";
        }
        if (!video) thumb = "";
        string prompt = BFCore.Str(BFCore.Prop(x, "meta.prompt"));
        string user = BFCore.Str(BFCore.Prop(x, trpc ? "user.username" : "username"));
        var tags = PromptTags(prompt);
        string model = BFCore.Str(BFCore.Prop(x, "meta.Model"));
        if (model != "") { string mt = Norm(model); if (mt.Length > 0 && mt.Length < 60 && !tags.Contains(mt)) tags.Add(mt); }
        if (Bad(tags, prompt)) { Interlocked.Increment(ref St.Blocked); return; }
        string ext = video ? "mp4" : "png";
        Save("civitai", id, full, ext, "https://civitai.com/", tags, Norm(user), "https://civitai.com/images/" + id, "", thumb, null);
    }
    // a prompt as tags: "1girl, (red hair:1.2), <lora:x:0.8>, smile" -> 1girl, red_hair, smile
    static List<string> PromptTags(string prompt)
    {
        var res = new List<string>();
        if (string.IsNullOrEmpty(prompt)) return res;
        string p = Regex.Replace(prompt, @"<[^>]*>", ",");
        p = Regex.Replace(p, @"\bBREAK\b", ",");
        p = Regex.Replace(p, @":\s*-?[0-9.]+", "");
        p = Regex.Replace(p, @"[()\[\]{}|]", ",");
        foreach (var part in Regex.Split(p, @"[,\n;]+"))
        {
            string t = part.Trim().Trim('.', ' ', '\\');
            if (t.Length < 2 || t.Length > 40 || t.Split(' ').Length > 5 || Regex.IsMatch(t, @"^[0-9.\s]+$")) continue;
            t = Norm(t.Replace("\\", ""));
            if (!res.Contains(t)) res.Add(t);
            if (res.Count >= 40) break;
        }
        return res;
    }

    // ================================================================== Pornhub: pictures (albums) and GIFs
    static readonly Regex rxPhAlbum = new Regex(@"/album/(\d+)", RegexOptions.IgnoreCase);
    static readonly Regex rxPhGif = new Regex(@"/gif/(\d+)", RegexOptions.IgnoreCase);
    static readonly Regex rxPhUser = new Regex(@"pornhub\.com/((?:users|model|pornstar|channels)/[A-Za-z0-9_\-\.]+)", RegexOptions.IgnoreCase);
    const string PhRoot = "https://www.pornhub.com";
    void PhCookies()
    {
        foreach (var c in new[] { new Cookie("accessAgeDisclaimerPH", "1", "/", ".pornhub.com"), new Cookie("accessAgeDisclaimerUK", "1", "/", ".pornhub.com"), new Cookie("platform", "pc", "/", ".pornhub.com") })
            try { jar.Add(c); } catch { }
    }
    void RunPornhub(List<GRSource> sources)
    {
        PhCookies();
        foreach (var s in sources)
        {
            if (Enough) break;
            St.Status = "Pornhub: " + s.Label(); Log("Looking at " + s.Label() + "...");
            int before = St.Downloaded;
            try
            {
                if (s.Kind == "search")
                {
                    string q = Uri.EscapeDataString(s.Value).Replace("%20", "+");
                    if (s.Order == "gifs") ListPaged(pg => PhRoot + "/gifs/search?search=" + q + (pg > 1 ? "&page=" + pg : ""), rxPhGif, m => m.Groups[1].Value, PhGif, PhRoot + "/gifs", "Pornhub GIFs");
                    else ListPaged(pg => PhRoot + "/albums?search=" + q + (pg > 1 ? "&page=" + pg : ""), rxPhAlbum, m => m.Groups[1].Value, PhAlbum, PhRoot + "/albums", "Pornhub albums");
                }
                else foreach (var link in s.Ids)
                    {
                        if (Enough) break;
                        Match m;
                        if ((m = rxPhAlbum.Match(link)).Success) PhAlbum(m.Groups[1].Value);
                        else if ((m = rxPhGif.Match(link)).Success) PhGif(m.Groups[1].Value);
                        else if ((m = Regex.Match(link, @"/photo/(\d+)", RegexOptions.IgnoreCase)).Success) PhPhotoPage(m.Groups[1].Value);
                        else if ((m = rxPhUser.Match(link)).Success) PhProfile(m.Groups[1].Value, link);
                        else
                        {
                            // any other Pornhub page with albums or GIFs on it (a category, search results)
                            string l = link; bool gifs = l.IndexOf("/gif", StringComparison.OrdinalIgnoreCase) >= 0;
                            ListPaged(pg => pg == 1 ? l : l + (l.Contains("?") ? "&" : "?") + "page=" + pg, gifs ? rxPhGif : rxPhAlbum, mm => mm.Groups[1].Value, gifs ? (Action<string>)PhGif : PhAlbum, PhRoot + "/", "Pornhub");
                        }
                    }
            }
            catch (Exception e) { Log(s.Label() + ": " + e.Message); }
            Log(s.Label() + ": " + (St.Downloaded - before) + " new.");
        }
    }
    // a profile's public pictures and GIFs (the site's own "load more" pages)
    void PhProfile(string user, string link)
    {
        bool onlyGifs = link.IndexOf("/gifs", StringComparison.OrdinalIgnoreCase) >= 0, onlyPhotos = link.IndexOf("/photos", StringComparison.OrdinalIgnoreCase) >= 0;
        if (Images && !onlyGifs) PhAjax(user + "/photos/public", rxPhAlbum, PhAlbum);
        if (Videos && !onlyPhotos) PhAjax(user + "/gifs/public", rxPhGif, PhGif);
    }
    void PhAjax(string path, Regex item, Action<string> handle)
    {
        var seen = new HashSet<string>();
        for (int page = 1; page <= 200 && !Enough; page++)
        {
            St.Status = "Pornhub: reading " + path + " page " + page;
            string fin, html;
            try { html = Page(PhRoot + "/" + path + "/ajax", PhRoot + "/" + path, "page=" + page, out fin); }
            catch (BFException e) { if (page == 1) Log(path + ": " + e.Message); break; }
            var items = new List<string>();
            foreach (Match m in item.Matches(html)) if (seen.Add(m.Groups[1].Value)) items.Add(m.Groups[1].Value);
            if (items.Count == 0) { if (page == 1) { KeepPage("pornhub profile", html); Log(path + ": nothing public found."); } break; }
            foreach (var k in items) { if (Enough) break; try { handle(k); } catch (Exception e) { Log(k + ": " + e.Message); } }
        }
    }
    static readonly Regex rxPhToken = new Regex(@"data-token=""([^""]+)""", RegexOptions.IgnoreCase);
    static readonly Regex rxTitle = new Regex(@"<title>([^<]*)</title>", RegexOptions.IgnoreCase);
    static readonly Regex rxPhTagsBox = new Regex(@"photoTagsBox[\s\S]*?</div>\s*</div>", RegexOptions.IgnoreCase);
    static readonly Regex rxLinkText = new Regex(@"<a\b[^>]*>\s*([^<]+?)\s*</a>", RegexOptions.IgnoreCase);
    void PhAlbum(string albumId)
    {
        if (!Images) return;
        if (!done.Add("pha:" + albumId)) return;
        St.Status = "Pornhub: album " + albumId;
        string html = Page(PhRoot + "/album/" + albumId, PhRoot + "/albums");
        var tm = rxTitle.Match(html);
        string title = tm.Success ? WebUtility.HtmlDecode(tm.Groups[1].Value).Trim() : "";
        string user = "";
        if (title.Contains(" - ")) { var parts = title.Split(new[] { " - " }, StringSplitOptions.None); user = parts.Length >= 3 ? parts[parts.Length - 2] : ""; title = parts[0]; }
        var um = Regex.Match(html, @"/(?:users|model|pornstar)/([A-Za-z0-9_\-\.]+)""[^>]*class=""[^""]*(?:userLink|usernameLink)", RegexOptions.IgnoreCase);
        if (um.Success) user = um.Groups[1].Value;
        var tags = new List<string>();
        var tb = rxPhTagsBox.Match(html);
        if (tb.Success) foreach (Match l in rxLinkText.Matches(tb.Value)) { string t = Norm(WebUtility.HtmlDecode(l.Groups[1].Value)); if (t.Length > 0 && t.Length < 60 && !tags.Contains(t)) tags.Add(t); }
        if (Bad(tags, title)) { Interlocked.Increment(ref St.Blocked); return; }
        var tok = rxPhToken.Match(html);
        if (!tok.Success) { KeepPage("pornhub album " + albumId, html); Log("Pornhub album " + albumId + ": no pictures found (it may be private, or Pornhub asked for age verification)."); Interlocked.Increment(ref St.Failed); return; }
        string json = Page(PhRoot + "/api/v1/album/" + albumId + "/show_album_json?token=" + Uri.EscapeDataString(WebUtility.HtmlDecode(tok.Groups[1].Value)), PhRoot + "/album/" + albumId);
        object o;
        try { o = BBJson.S.DeserializeObject(json); } catch { KeepPage("pornhub album json " + albumId, json); Log("Pornhub album " + albumId + ": couldn't read its picture list."); return; }
        var photos = BFCore.Prop(o, "photos") as IDictionary<string, object>;
        if (photos == null || photos.Count == 0) { KeepPage("pornhub album json " + albumId, json); Log("Pornhub album " + albumId + ": no pictures in it (private?)."); return; }
        foreach (var kv in photos)
        {
            if (Enough) break;
            string pid = BFCore.Str(BFCore.Prop(kv.Value, "id")); if (pid == "") pid = kv.Key;
            string img = BFCore.Str(BFCore.Prop(kv.Value, "img_large"));
            if (img == "" || !done.Add("php:" + pid)) continue;
            Interlocked.Increment(ref St.Seen);
            string ext = Regex.Match(img, @"\.(jpe?g|png|gif|webp)(\?|$)", RegexOptions.IgnoreCase).Groups[1].Value.ToLowerInvariant(); if (ext == "") ext = "jpg";
            Rating = "explicit";
            Save("pornhub", pid, Abs(img, PhRoot), ext, PhRoot + "/photo/" + pid, tags, Norm(user), PhRoot + "/photo/" + pid, title, "", null);
        }
    }
    void PhPhotoPage(string photoId)
    {
        // a single picture: its album has the rest of the information
        string html = Page(PhRoot + "/photo/" + photoId, PhRoot + "/albums");
        var m = rxPhAlbum.Match(html);
        if (m.Success) PhAlbum(m.Groups[1].Value);
        else { KeepPage("pornhub photo " + photoId, html); Log("Pornhub picture " + photoId + ": its album wasn't found."); }
    }
    static readonly Regex rxPhGifTags = new Regex(@"data-context-tag='([^']*)'", RegexOptions.IgnoreCase);
    static readonly Regex rxContentUrl = new Regex(@"""contentUrl""\s*:\s*""([^""]+)""", RegexOptions.IgnoreCase);
    static readonly Regex rxLdName = new Regex(@"""name""\s*:\s*""([^""]+)""", RegexOptions.IgnoreCase);
    void PhGif(string gifId)
    {
        if (!Videos) return;
        if (!done.Add("phg:" + gifId)) return;
        Interlocked.Increment(ref St.Seen);
        if (Have("pornhub_gif" + gifId + ".mp4") || Have("pornhub_gif" + gifId + ".webm")) { Interlocked.Increment(ref St.Skipped); return; }
        St.Status = "Pornhub: GIF " + gifId;
        string html = Page(PhRoot + "/gif/" + gifId, PhRoot + "/gifs");
        var cu = rxContentUrl.Match(html);
        string file = cu.Success ? cu.Groups[1].Value : "";
        if (file == "") { var dm = Regex.Match(html, @"data-(?:mp4|webm)=""([^""]+)""", RegexOptions.IgnoreCase); if (dm.Success) file = dm.Groups[1].Value; }
        if (file == "") { KeepPage("pornhub gif " + gifId, html); Interlocked.Increment(ref St.Failed); Log("Pornhub GIF " + gifId + ": no file found."); return; }
        var tags = new List<string>();
        foreach (Match t in rxPhGifTags.Matches(html)) foreach (var w in Words(t.Groups[1].Value)) if (!tags.Contains(w)) tags.Add(w);
        var nm = rxLdName.Match(html);
        string title = nm.Success ? WebUtility.HtmlDecode(Regex.Unescape(nm.Groups[1].Value)) : "";
        var um = Regex.Match(html, @"Created by:[\s\S]{0,400}?/(?:users|model|pornstar|channels)/([A-Za-z0-9_\-\.]+)", RegexOptions.IgnoreCase);
        string user = um.Success ? um.Groups[1].Value : "";
        if (Bad(tags, title)) { Interlocked.Increment(ref St.Blocked); return; }
        var thm = rxOgImage.Match(html);
        Rating = "explicit";
        Save("pornhub", "gif" + gifId, Abs(Regex.Unescape(file), PhRoot), "mp4", PhRoot + "/gif/" + gifId, tags, Norm(user), PhRoot + "/gif/" + gifId, title, thm.Success ? WebUtility.HtmlDecode(thm.Groups[1].Value) : "", null);
    }

    // ================================================================== EliteBabes: galleries (the site's public WordPress data)
    const string EbRoot = "https://www.elitebabes.com";
    static readonly Regex rxEbContent = new Regex(@"https://(?:www\.|cdn\.)?elitebabes\.com/content/[^\s,""<>]+", RegexOptions.IgnoreCase);
    readonly Dictionary<long, string> ebTagNames = new Dictionary<long, string>();
    object EbJson(string url, string referer)
    {
        string t = Api2(url, referer);
        var tt = t.TrimStart();
        if (!tt.StartsWith("[") && !tt.StartsWith("{")) { KeepPage("elitebabes answer", t); throw new BFException("EliteBabes sent a web page instead of data."); }
        return BBJson.S.DeserializeObject(tt);
    }
    // a JSON request with the site's cookies, as a browser's page would make it
    string Api2(string url, string referer)
    {
        double gap = (DateTime.UtcNow - lastPage).TotalMilliseconds;
        if (gap < 1300) St.Sleep((int)(1300 - gap));
        try
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    var req = Req(url, referer, false);
                    req.Accept = "application/json";
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) return sr.ReadToEnd();
                }
                catch (WebException ex)
                {
                    string why = Fail(ex);
                    if (why == "HTTP 400") return "[]";            // asked past the last page
                    if (attempt < 3 && (why == "HTTP 429" || why.StartsWith("HTTP 5") || !why.StartsWith("HTTP"))) { St.Sleep(4000 * attempt); continue; }
                    throw new BFException(why);
                }
            }
        }
        finally { lastPage = DateTime.UtcNow; }
    }
    void RunEliteBabes(List<GRSource> sources)
    {
        foreach (var s in sources)
        {
            if (Enough) break;
            St.Status = "EliteBabes: " + s.Label(); Log("Looking at " + s.Label() + "...");
            int before = St.Downloaded;
            try
            {
                if (s.Kind == "search") EbSearch(s.Value.Trim());
                else foreach (var link in s.Ids)
                    {
                        if (Enough) break;
                        Match m;
                        if ((m = Regex.Match(link, @"elitebabes\.com/(?:tag|category)/([a-z0-9\-]+)", RegexOptions.IgnoreCase)).Success) EbSearch(m.Groups[1].Value);
                        else if ((m = Regex.Match(link, @"elitebabes\.com/model/([a-z0-9\-]+)", RegexOptions.IgnoreCase)).Success) EbSearch(m.Groups[1].Value.Replace('-', ' '));
                        else if ((m = Regex.Match(link, @"elitebabes\.com/([a-z0-9][a-z0-9\-]*)/?(?:[?#]|$)", RegexOptions.IgnoreCase)).Success)
                        {
                            var arr = BFCore.Items(EbJson(EbRoot + "/wp-json/wp/v2/posts?slug=" + Uri.EscapeDataString(m.Groups[1].Value), EbRoot + "/"));
                            if (arr.Count == 0) Log("EliteBabes: no gallery found for " + link);
                            foreach (var p in arr) { if (Enough) break; EbPost(p); }
                        }
                        else Log("Not an EliteBabes gallery, tag or model link: " + link);
                    }
            }
            catch (Exception e) { Log(s.Label() + ": " + e.Message); }
            Log(s.Label() + ": " + (St.Downloaded - before) + " new.");
        }
    }
    // a tag when one is called exactly that, otherwise the site's search
    void EbSearch(string q)
    {
        string slug = Regex.Replace(q.ToLowerInvariant().Trim(), @"[^a-z0-9]+", "-").Trim('-');
        string filter = "search=" + Uri.EscapeDataString(q);
        try
        {
            foreach (var t in BFCore.Items(EbJson(EbRoot + "/wp-json/wp/v2/tags?per_page=20&search=" + Uri.EscapeDataString(q), EbRoot + "/")))
                if (BFCore.Str(BFCore.Prop(t, "slug")) == slug) { filter = "tags=" + BFCore.Long(BFCore.Prop(t, "id")); Log("Using EliteBabes' tag \"" + BFCore.Str(BFCore.Prop(t, "name")) + "\"."); break; }
        }
        catch { }
        for (int page = 1; page <= 100 && !Enough; page++)
        {
            St.Status = "EliteBabes: page " + page;
            var arr = BFCore.Items(EbJson(EbRoot + "/wp-json/wp/v2/posts?per_page=20&page=" + page + "&" + filter, EbRoot + "/"));
            if (arr.Count == 0) { if (page == 1) Log("EliteBabes: nothing found for \"" + q + "\"."); break; }
            foreach (var p in arr) { if (Enough) break; EbPost(p); }
        }
    }
    // tag numbers -> names (asked once, remembered)
    List<string> EbTags(object post)
    {
        var ids = BFCore.Items(BFCore.Prop(post, "tags")).Select(x => BFCore.Long(x)).Where(x => x > 0).ToList();
        var missing = ids.Where(x => !ebTagNames.ContainsKey(x)).ToList();
        if (missing.Count > 0)
            try
            {
                foreach (var t in BFCore.Items(EbJson(EbRoot + "/wp-json/wp/v2/tags?per_page=100&include=" + string.Join(",", missing.Take(100).Select(x => x.ToString()).ToArray()), EbRoot + "/")))
                    ebTagNames[BFCore.Long(BFCore.Prop(t, "id"))] = BFCore.Str(BFCore.Prop(t, "name"));
            }
            catch { }
        var res = new List<string>();
        foreach (var id in ids) { string n; if (ebTagNames.TryGetValue(id, out n)) { string t = Norm(WebUtility.HtmlDecode(n)); if (t.Length > 0 && !res.Contains(t)) res.Add(t); } }
        return res;
    }
    void EbPost(object post)
    {
        if (!Images) return;
        long pid = BFCore.Long(BFCore.Prop(post, "id"));
        if (pid <= 0 || !done.Add("eb:" + pid)) return;
        string title = WebUtility.HtmlDecode(Regex.Replace(BFCore.Str(BFCore.Prop(post, "title.rendered")), "<[^>]+>", "")).Trim();
        string link = BFCore.Str(BFCore.Prop(post, "link"));
        var tags = EbTags(post);
        if (Bad(tags, title)) { Interlocked.Increment(ref St.Blocked); return; }
        // the gallery's pictures: full-size files on the CDN (not the smaller copies or monthly thumbnails)
        string html = BFCore.Str(BFCore.Prop(post, "content.rendered"));
        var imgs = new List<string>();
        foreach (Match m in rxEbContent.Matches(html))
        {
            string u = Regex.Replace(m.Value.TrimEnd(',', '.'), @"^https://(?:www\.)?elitebabes\.com/content/", "https://cdn.elitebabes.com/content/", RegexOptions.IgnoreCase);
            if (Regex.IsMatch(u, @"/\d{4}-\d{2}_w\d+\.jpg$", RegexOptions.IgnoreCase)) continue;
            if (Regex.IsMatch(u, @"_masonry_\d+\.jpg$", RegexOptions.IgnoreCase) && !Regex.IsMatch(u, @"_masonry_1200\.jpg$", RegexOptions.IgnoreCase)) continue;
            if (!Regex.IsMatch(u, @"\.(jpe?g|png|webp)$", RegexOptions.IgnoreCase)) continue;
            if (!imgs.Contains(u)) imgs.Add(u);
        }
        if (imgs.Count == 0) { KeepPage("elitebabes post " + pid, html); Log("EliteBabes \"" + title + "\": no pictures in it."); return; }
        foreach (var img in imgs)
        {
            if (Enough) break;
            Interlocked.Increment(ref St.Seen);
            string name = Path.GetFileNameWithoutExtension(img.Substring(img.LastIndexOf('/') + 1));
            string id = pid + "_" + Regex.Replace(name.ToLowerInvariant(), @"[^a-z0-9]+", "");
            string ext = Regex.Match(img, @"\.(jpe?g|png|webp)$", RegexOptions.IgnoreCase).Groups[1].Value.ToLowerInvariant();
            Rating = "explicit";
            Save("elitebabes", id, img, ext, link != "" ? link : EbRoot + "/", tags, "", link, title, "", null);
        }
    }

    // ================================================================== PMVHaven: videos (the site's own data interface)
    const string PvRoot = "https://pmvhaven.com";
    object PvJson(string url)
    {
        string t = Api2(url, PvRoot + "/browse");
        var tt = t.TrimStart();
        if (!tt.StartsWith("{") && !tt.StartsWith("[")) { KeepPage("pmvhaven answer", t); throw new BFException("PMVHaven sent a web page instead of data."); }
        return BBJson.S.DeserializeObject(tt);
    }
    void RunPmvHaven(List<GRSource> sources)
    {
        foreach (var s in sources)
        {
            if (Enough) break;
            St.Status = "PMVHaven: " + s.Label(); Log("Looking at " + s.Label() + "...");
            int before = St.Downloaded;
            try
            {
                string sort = s.Order == "views" ? "-views" : s.Order == "rated" ? "-bayesianRating" : s.Order == "liked" ? "-likes" : "-uploadDate";
                if (s.Kind == "search") PvList(pg => PvRoot + "/api/videos/search?q=" + Uri.EscapeDataString(s.Value) + "&page=" + pg);
                else if (s.Kind == "tag") PvList(pg => PvRoot + "/api/videos?limit=30&sort=" + sort + "&tags=" + Uri.EscapeDataString(s.Value) + "&page=" + pg);
                else if (s.Kind == "creator") PvList(pg => PvRoot + "/api/videos?limit=30&sort=" + sort + "&creator=" + Uri.EscapeDataString(s.Value) + "&page=" + pg);
                else foreach (var link in s.Ids)
                    {
                        if (Enough) break;
                        if (link.IndexOf("/video/", StringComparison.OrdinalIgnoreCase) >= 0) PvPage(link);
                        else
                        {
                            var pm = Regex.Match(link, @"pmvhaven\.com/profile/([^/?#]+)", RegexOptions.IgnoreCase);
                            if (pm.Success) { string c = Uri.UnescapeDataString(pm.Groups[1].Value); PvList(pg => PvRoot + "/api/videos?limit=30&sort=" + sort + "&creator=" + Uri.EscapeDataString(c) + "&page=" + pg); }
                            else Log("Not a PMVHaven video or profile link: " + link);
                        }
                    }
            }
            catch (Exception e) { Log(s.Label() + ": " + e.Message); }
            Log(s.Label() + ": " + (St.Downloaded - before) + " new.");
        }
    }
    void PvList(Func<int, string> url)
    {
        for (int page = 1; page <= 300 && !Enough; page++)
        {
            St.Status = "PMVHaven: page " + page;
            var o = PvJson(url(page));
            var vids = BFCore.Items(BFCore.Prop(o, "videos"));
            if (vids.Count == 0) { if (page == 1) Log("PMVHaven: nothing found."); break; }
            foreach (var v in vids)
            {
                if (Enough) break;
                // search results don't carry the file: the video's own record has it
                if (BFCore.Str(BFCore.Prop(v, "videoUrl")) == "")
                {
                    string vid = BFCore.Str(BFCore.Prop(v, "_id"));
                    if (vid == "" || done.Contains("pv:" + vid)) continue;
                    try { var full = BFCore.Prop(PvJson(PvRoot + "/api/videos/" + Uri.EscapeDataString(vid)), "data"); if (full != null) { PvVideo(full); continue; } } catch (Exception e) { Log("PMVHaven " + vid + ": " + e.Message); }
                }
                PvVideo(v);
            }
            object more = BFCore.Prop(o, "pagination.hasNext");
            if (more != null ? !BFCore.Truthy(more) : vids.Count < 10) break;
        }
    }
    // a video's page: its data block (the same record) is read from the page
    void PvPage(string link)
    {
        string html = Page(link.Split('#')[0], PvRoot + "/");
        var dm = Regex.Match(html, @"<script[^>]*id=""__NUXT_DATA__""[^>]*>([\s\S]*?)</script>", RegexOptions.IgnoreCase);
        object rec = null;
        if (dm.Success)
        {
            try
            {
                var arr = BBJson.S.DeserializeObject(dm.Groups[1].Value) as object[];
                if (arr != null) rec = NuxtRecord(arr);
            }
            catch { }
        }
        if (rec == null) { KeepPage("pmvhaven page", html); Interlocked.Increment(ref St.Failed); Log("PMVHaven: couldn't read the video's data on " + link); return; }
        PvVideo(rec);
    }
    // the page's data block is a flat list where values point to other places in the list; the video is the record with a videoUrl
    static object NuxtRecord(object[] a)
    {
        Func<object, int, object> val = null;
        val = (x, depth) =>
        {
            if (depth > 4) return null;
            if (x is int) { int i = (int)x; if (i < 0 || i >= a.Length) return null; var y = a[i];
                var l = y as object[]; if (l != null) return l.Select(z => z is int ? val(z, depth + 1) : z).ToArray();
                return y; }
            return x;
        };
        foreach (var o in a)
        {
            var d = o as IDictionary<string, object>;
            if (d == null || !d.ContainsKey("videoUrl") || !d.ContainsKey("title")) continue;
            var rec = new Dictionary<string, object>();
            foreach (var k in new[] { "_id", "title", "videoUrl", "tags", "starsTags", "uploader", "uploaderUsername", "creator", "description", "thumbnailUrl", "music" })
                if (d.ContainsKey(k)) rec[k] = val(d[k], 0);
            return rec;
        }
        return null;
    }
    static List<string> StrList(object o)
    {
        var res = new List<string>();
        foreach (var x in BFCore.Items(o)) { string s = x as string; if (s == null) s = BFCore.Str(BFCore.Prop(x, "name")); if (!string.IsNullOrEmpty(s)) res.Add(s); }
        return res;
    }
    void PvVideo(object v)
    {
        if (!Videos) return;
        string id = Regex.Replace(BFCore.Str(BFCore.Prop(v, "_id")).ToLowerInvariant(), @"[^a-z0-9]", "");
        if (id == "" || !done.Add("pv:" + id)) return;
        Interlocked.Increment(ref St.Seen);
        if (Have("pmvhaven_" + id + ".mp4") || Have("pmvhaven_" + id + ".webm")) { Interlocked.Increment(ref St.Skipped); return; }
        string file = BFCore.Str(BFCore.Prop(v, "videoUrl"));
        string title = BFCore.Str(BFCore.Prop(v, "title"));
        if (file == "") { Interlocked.Increment(ref St.Failed); Log("PMVHaven \"" + title + "\": no file."); return; }
        var tags = new List<string>();
        foreach (var t in StrList(BFCore.Prop(v, "tags")).Concat(StrList(BFCore.Prop(v, "starsTags"))).Concat(StrList(BFCore.Prop(v, "creator"))))
        { string n = Norm(t.TrimStart('#')); if (n.Length > 0 && n.Length < 60 && !tags.Contains(n)) tags.Add(n); }
        string user = BFCore.Str(BFCore.Prop(v, "uploaderUsername")); if (user == "") user = BFCore.Str(BFCore.Prop(v, "uploader"));
        string desc = BFCore.Str(BFCore.Prop(v, "description"));
        if (Bad(tags, title + " " + desc)) { Interlocked.Increment(ref St.Blocked); return; }
        string slug = Regex.Replace(title.ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
        string post = PvRoot + "/video/" + (slug == "" ? "video" : slug) + "_" + id;
        Rating = "explicit";
        Save("pmvhaven", id, file, "mp4", PvRoot + "/", tags, Norm(user), post, title, BFCore.Str(BFCore.Prop(v, "thumbnailUrl")), null);
    }

    // ================================================================== Wallhaven: wallpapers (the site's official API)
    const string WhRoot = "https://wallhaven.cc";
    public string WallhavenKey = "";     // the user's own key (only sent to Wallhaven, in a header; never written to the log)
    public string WhPurity = "001";      // sfw / sketchy / nsfw, the way Wallhaven writes it
    public string WhCats = "111";        // general / anime / people
    DateTime whLast = DateTime.MinValue;
    object WhApi(string path)
    {
        // Wallhaven allows 45 requests a minute: one every 1.4 seconds
        for (int attempt = 1; ; attempt++)
        {
            double gap = (DateTime.UtcNow - whLast).TotalMilliseconds;
            if (gap < 1400) St.Sleep((int)(1400 - gap));
            try
            {
                var req = Req(WhRoot + "/api/v1/" + path, WhRoot + "/", false);
                req.Accept = "application/json";
                if (WallhavenKey != "") req.Headers["X-API-Key"] = WallhavenKey;
                string text;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) text = sr.ReadToEnd();
                var t = text.TrimStart();
                if (!t.StartsWith("{")) { KeepPage("wallhaven answer", text); throw new BFException("Wallhaven sent a web page instead of data."); }
                return BBJson.S.DeserializeObject(t);
            }
            catch (WebException ex)
            {
                string why = Fail(ex);
                if (why == "HTTP 401") throw new BFException(WallhavenKey == "" ? "Wallhaven wants an API key for NSFW pictures." : "Wallhaven didn't accept your API key. Check it in Get Real (Wallhaven > API key).");
                if (why == "HTTP 404") return null;
                if (attempt < 4 && (why == "HTTP 429" || why.StartsWith("HTTP 5") || !why.StartsWith("HTTP"))) { St.Sleep(why == "HTTP 429" ? 20000 : 4000 * attempt); continue; }
                throw new BFException("Wallhaven: " + why);
            }
            finally { whLast = DateTime.UtcNow; }
        }
    }
    void RunWallhaven(List<GRSource> sources)
    {
        if (WallhavenKey == "" && WhPurity[2] == '1')
        {
            WhPurity = WhPurity.Substring(0, 2) + "0";
            if (WhPurity == "000") { Log("Wallhaven only gives NSFW pictures to people with an API key. Add yours in Get Real (Wallhaven > API key), or choose \"Sketchy + NSFW\" or \"Everything\"."); return; }
            Log("No Wallhaven API key saved, so only SFW and sketchy pictures can come. Add your key in Get Real for NSFW.");
        }
        foreach (var s in sources)
        {
            if (Enough) break;
            St.Status = "Wallhaven: " + s.Label(); Log("Looking at " + s.Label() + "...");
            int before = St.Downloaded;
            try
            {
                if (s.Kind == "search") WhSearch(s.Value.Trim(), s.Order);
                else if (s.Kind == "creator") WhSearch("@" + s.Value.Trim().TrimStart('@'), s.Order);
                else foreach (var link in s.Ids) { if (Enough) break; WhLink(link, s.Order); }
            }
            catch (Exception e) { Log(s.Label() + ": " + e.Message); }
            Log(s.Label() + ": " + (St.Downloaded - before) + " new.");
        }
    }
    void WhLink(string link, string order)
    {
        Match m;
        if ((m = Regex.Match(link, @"(?:wallhaven\.cc/w/|whvn\.cc/|/wallhaven-)([a-z0-9]{4,10})", RegexOptions.IgnoreCase)).Success) WhWallpaper(m.Groups[1].Value.ToLowerInvariant(), null);
        else if ((m = Regex.Match(link, @"wallhaven\.cc/user/([A-Za-z0-9_\-\.]+)/favorites/(\d+)", RegexOptions.IgnoreCase)).Success) WhCollection(m.Groups[1].Value, m.Groups[2].Value);
        else if ((m = Regex.Match(link, @"wallhaven\.cc/user/([A-Za-z0-9_\-\.]+)", RegexOptions.IgnoreCase)).Success) WhSearch("@" + m.Groups[1].Value, order);
        else if ((m = Regex.Match(link, @"wallhaven\.cc/tag/(\d+)", RegexOptions.IgnoreCase)).Success) WhSearch("id:" + m.Groups[1].Value, order);
        else if ((m = Regex.Match(link, @"wallhaven\.cc/search\?(?:[^#\s]*&)?q=([^&#\s]+)", RegexOptions.IgnoreCase)).Success) WhSearch(Uri.UnescapeDataString(m.Groups[1].Value.Replace('+', ' ')), order);
        else Log("Not a Wallhaven wallpaper, uploader, collection, tag or search link: " + link);
    }
    void WhSearch(string q, string order)
    {
        string sorting = order == "toplist" ? "toplist&topRange=1y" : order == "favorites" ? "favorites" : order == "views" ? "views" : order == "relevance" ? "relevance" : order == "random" ? "random" : "date_added";
        // plain "Skip tags" are also sent to Wallhaven (-tag), so fewer of them come back at all; the rest are checked here as usual
        string ex = "";
        if (!q.StartsWith("id:") && !q.StartsWith("like:"))
            foreach (var t in SkipTags.Where(t => !t.Contains("*") && !t.Contains("_")).Take(10)) ex += " -" + t;
        string seed = "";
        if (order == "random") { var rnd = new Random(); const string cs = "abcdefghijklmnopqrstuvwxyz0123456789"; for (int i = 0; i < 6; i++) seed += cs[rnd.Next(cs.Length)]; seed = "&seed=" + seed; }
        for (int page = 1; page <= 200 && !Enough; page++)
        {
            St.Status = "Wallhaven: page " + page;
            var o = WhApi("search?q=" + Uri.EscapeDataString(q + ex) + "&categories=" + WhCats + "&purity=" + WhPurity + "&sorting=" + sorting + seed + "&page=" + page);
            var arr = BFCore.Items(BFCore.Prop(o, "data"));
            if (arr.Count == 0) { if (page == 1) Log("Wallhaven: nothing found for \"" + q + "\"" + (WhPurity == "001" ? " in NSFW" : "") + "."); break; }
            foreach (var w in arr) { if (Enough) break; WhWallpaper(BFCore.Str(BFCore.Prop(w, "id")), w); }
            long last = BFCore.Long(BFCore.Prop(o, "meta.last_page"));
            if (last > 0 && page >= last) break;
        }
    }
    void WhCollection(string user, string cid)
    {
        for (int page = 1; page <= 200 && !Enough; page++)
        {
            St.Status = "Wallhaven: collection page " + page;
            var o = WhApi("collections/" + Uri.EscapeDataString(user) + "/" + cid + "?purity=" + WhPurity + "&page=" + page);
            if (o == null) { Log("Wallhaven: that collection wasn't found (it may be private)."); return; }
            var arr = BFCore.Items(BFCore.Prop(o, "data"));
            if (arr.Count == 0) { if (page == 1) Log("Wallhaven: nothing in that collection at this level."); break; }
            foreach (var w in arr) { if (Enough) break; WhWallpaper(BFCore.Str(BFCore.Prop(w, "id")), w); }
            long last = BFCore.Long(BFCore.Prop(o, "meta.last_page"));
            if (last > 0 && page >= last) break;
        }
    }
    static string WhExt(string path)
    {
        string e = Regex.Match(path ?? "", @"\.(jpe?g|png|gif|webp)$", RegexOptions.IgnoreCase).Groups[1].Value.ToLowerInvariant();
        return e == "jpeg" ? "jpg" : e;
    }
    // one wallpaper: its details (tags, uploader) and the full-size file
    void WhWallpaper(string id, object brief)
    {
        if (!Regex.IsMatch(id ?? "", @"^[a-z0-9]{4,10}$")) return;
        if (!done.Add("wh:" + id)) return;
        Interlocked.Increment(ref St.Seen);
        // already downloaded: no need to ask Wallhaven about it again
        if (brief != null) { string be = WhExt(BFCore.Str(BFCore.Prop(brief, "path"))); if (be != "" && Have("wallhaven_" + id + "." + be)) { Interlocked.Increment(ref St.Skipped); return; } }
        var w = BFCore.Prop(WhApi("w/" + id), "data");
        if (w == null) { Log("Wallhaven: " + id + " wasn't found (deleted, or NSFW without an API key)."); return; }
        string path = BFCore.Str(BFCore.Prop(w, "path"));
        string ext = WhExt(path);
        if (path == "" || ext == "") return;
        var tags = new List<string>();
        foreach (var t in BFCore.Items(BFCore.Prop(w, "tags"))) { string n = Norm(BFCore.Str(BFCore.Prop(t, "name"))); if (n.Length > 0 && n.Length < 80 && !tags.Contains(n)) tags.Add(n); }
        string cat = BFCore.Str(BFCore.Prop(w, "category")).ToLowerInvariant();
        if ((cat == "anime" || cat == "people") && !tags.Contains(cat)) tags.Add(cat);
        if (Bad(tags, "")) { Interlocked.Increment(ref St.Blocked); return; }
        string purity = BFCore.Str(BFCore.Prop(w, "purity"));
        Rating = purity == "nsfw" ? "explicit" : purity == "sketchy" ? "questionable" : "general";
        string user = Norm(BFCore.Str(BFCore.Prop(w, "uploader.username")));
        string page = BFCore.Str(BFCore.Prop(w, "url")); if (page == "") page = WhRoot + "/w/" + id;
        Save("wallhaven", id, path, ext, page, tags, user, page, "", BFCore.Str(BFCore.Prop(w, "thumbs.large")), null);
    }
}
