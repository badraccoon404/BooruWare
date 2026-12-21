// =====================================================================
//  BooruWare download jobs - Copyright (c) 2026 Badraccoon404 (badraccoon404@gmail.com). All rights reserved.
//
//  Download, Estimate size and Repair tags. One thread reads the result pages and filters the
//  posts; a few download workers fetch the files at the same time. Requests to the site's API
//  stay spaced out (BFLimiter), so going faster never means hammering the site.
// =====================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

public class BFJobSpec
{
    public string Mode = "search", SiteKey = "", Target = "", Root = "", UA = "", Quality = "original";
    public string[] Include = new string[0], Exclude = new string[0], Blacklist = new string[0], Ratings = new string[0], Exts = new string[0], Folders = new string[0];
    public long[] ImportIds = new long[0];
    public int Max = int.MaxValue, DanbooruLimit = 2, Parallel = 3;
    public double Delay = 0.5;
    public bool SkipKnown = true, CheckTags = true, Sidecar, EstimateOnly;
    public BFAccount Account = new BFAccount();
    public Dictionary<string, BFAccount> Accounts = new Dictionary<string, BFAccount>();
    public HashSet<long> SkipIds = new HashSet<long>();     // posts unticked in an earlier preview of this search
    public List<BFPost> Picked;                              // download exactly these (from the preview)
}

public class BFJob
{
    readonly BFJobSpec J;
    readonly BFState St;
    readonly BFCore C;
    readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
    static readonly HashSet<string> StillExts = new HashSet<string> { "jpg", "jpeg", "png", "webp", "avif", "bmp", "jfif" };
    static readonly HashSet<string> VideoExts = new HashSet<string> { "mp4", "webm", "mkv", "mov", "m4v" };

    public BFJob(BFJobSpec spec, BFState st)
    {
        J = spec; St = st;
        C = new BFCore(spec.Root, st);
    }
    void Log(string m) { St.Write(m); }
    int DelayMs { get { return (int)(J.Delay * 1000); } }

    public void Run()
    {
        try
        {
            BFCore.ResetTried();
            if (J.Mode == "repair") Repair();
            else Download();
        }
        catch (Exception e) { Log("ERROR: " + e.Message); }
    }

    // ================================================================ downloading / estimating
    BFSite site;
    string indexPath, tagDir, referer;
    string[] notSent = new string[0];
    HashSet<string> excludeSet, exts, ratings;
    List<Regex> excludeWild;
    readonly HashSet<string> known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);       // md5s already in this folder
    readonly HashSet<string> haveBase = new HashSet<string>(StringComparer.OrdinalIgnoreCase);    // "site_id" names already in this folder (or on their way)
    readonly object fileLock = new object();
    int whyExcluded, whyMissing, whyRating, whyNoFile, whyType, whyUnticked;
    long estKnown; int estKnownCount; double estScale = 1.0;
    class EstItem { public string Url; public bool Video, Drop; public BFPost Post; public double Size; }
    readonly List<EstItem> estUnknown = new List<EstItem>();

    // download workers
    class Work { public BFPost Post; public string Url, WantExt, BaseName; }
    readonly Queue<Work> queue = new Queue<Work>();
    readonly object qLock = new object();
    readonly List<Thread> workers = new List<Thread>();
    bool producing = true;

    // what the search is and how posts are filtered (shared by downloads, estimates and the preview)
    BFAccount acct;
    List<string> include;
    string user;
    string[] sent;
    bool gelFav, importMode;

    public bool Prepare(bool preview)
    {
        site = BFCore.Sites[J.SiteKey];
        acct = J.Account ?? new BFAccount();
        include = J.Include.Where(x => !string.IsNullOrEmpty(x)).ToList();
        var exclude = J.Exclude.Where(x => !string.IsNullOrEmpty(x)).ToList();
        if (BFCore.IsBlocked(include)) { Log("A search tag is on the permanent safety block list, so this search was not run."); return false; }
        bool favMode = J.Mode == "favorites";
        user = acct.User;
        if (favMode && user == "") { Log("To get your favorites, put your " + (site.Kind.StartsWith("gelbooru") ? "user ID" : "username") + " for " + site.Name + " in Settings > Site accounts."); return false; }

        // Danbooru: how many tags this account can search
        int danLimit = J.DanbooruLimit;
        if (site.Kind == "danbooru" && acct.Full && J.Picked == null)
        {
            try { int d = C.DanbooruLimit(acct, J.UA); if (d > 0) { danLimit = d; St.DanLimit = d; Log("Your Danbooru account can search " + d + " tags at once."); } } catch { }
        }

        // check tags: follow renamed tags and warn about tags with no posts
        if (J.CheckTags && J.Picked == null && include.Count + exclude.Count > 0)
        {
            St.Status = "Checking your tags...";
            var ni = new List<string>(); var ne = new List<string>();
            foreach (var t in include) { if (St.Stop) break; var r = C.ResolveTag(J.SiteKey, t, acct, J.UA); if (r[1] != null) Log(r[1]); ni.Add(r[0]); St.Sleep(500); }
            foreach (var t in exclude) { if (St.Stop) break; var r = C.ResolveTag(J.SiteKey, t, acct, J.UA); if (r[1] != null && r[0] != t) Log(r[1]); ne.Add(r[0]); St.Sleep(500); }
            if (ni.Count == include.Count) include = ni;
            if (ne.Count == exclude.Count) exclude = ne;
            if (BFCore.IsBlocked(include)) { Log("A search tag is on the permanent safety block list, so this search was not run."); return false; }
        }

        // what is sent to the site
        var query = new List<string>();
        gelFav = favMode && site.Kind.StartsWith("gelbooru");
        importMode = J.Mode == "import";
        bool listMode = gelFav || importMode;
        if (favMode && site.Kind == "moebooru") { query.Add("vote:3:" + user); query.Add("order:vote"); }
        else if (favMode && !gelFav) query.Add("fav:" + user);
        if (!listMode)
        {
            if (site.Kind == "danbooru")
            {
                foreach (var t in include) if (query.Count < danLimit) query.Add(t);
                foreach (var t in exclude) if (query.Count < danLimit) query.Add("-" + t);
            }
            else { foreach (var t in include) query.Add(t); foreach (var t in exclude) query.Add("-" + t); }
        }
        sent = query.ToArray();
        var sentNow = sent;
        notSent = include.Where(t => !sentNow.Contains(t) && !Regex.IsMatch(t, "[:*~]")).ToArray();
        if (notSent.Length > 0 && !listMode && J.Picked == null) Log("Danbooru allows " + danLimit + " search tags for your account, so these are checked after fetching: " + string.Join(" ", notSent));

        excludeSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        excludeWild = new List<Regex>();
        foreach (var t0 in exclude.Concat(J.Blacklist))
        {
            if (string.IsNullOrEmpty(t0)) continue;
            string x = t0.Trim().TrimStart('-');
            if (x.Length == 0) continue;
            if (x.Contains("*") || x.Contains("?")) excludeWild.Add(new Regex("^" + Regex.Escape(x).Replace(@"\*", ".*").Replace(@"\?", ".") + "$", RegexOptions.IgnoreCase));
            else excludeSet.Add(x);
        }
        exts = new HashSet<string>(J.Exts, StringComparer.OrdinalIgnoreCase);
        ratings = new HashSet<string>(J.Ratings, StringComparer.OrdinalIgnoreCase);

        // duplicates are checked per folder, using that folder's files and its index
        tagDir = Path.Combine(J.Target, "image tags");
        indexPath = Path.Combine(tagDir, "_BooruFetch_index.jsonl");
        if (!preview)
        {
            Directory.CreateDirectory(J.Target);
            Directory.CreateDirectory(tagDir);
            BFCore.MoveOldTagFiles(J.Target, tagDir);
            // half-finished files from a download that was cut off (BooruWare closed, PC turned off)
            foreach (var f in Directory.GetFiles(J.Target, ".bw_*.part")) { try { File.Delete(f); } catch { } }
        }
        // (locked files count under their real names)
        if (Directory.Exists(J.Target)) foreach (var f in Directory.GetFiles(J.Target)) haveBase.Add(Path.GetFileNameWithoutExtension(BBVault.PlainName(f)));
        if ((J.SkipKnown || preview) && File.Exists(indexPath))
        {
            var rx = new Regex(@"""md5""\s*:\s*""([0-9a-fA-F]+)""");
            foreach (var l in BBVault.ReadLines(indexPath)) { var m = rx.Match(l); if (m.Success) known.Add(m.Groups[1].Value); }
        }
        referer = site.Base + "/";
        return true;
    }

    void Download()
    {
        if (!Prepare(false)) return;

        // download workers (not for estimates)
        int nWorkers = J.EstimateOnly ? 0 : Math.Max(1, Math.Min(8, J.Parallel));
        for (int i = 0; i < nWorkers; i++)
        {
            var t = new Thread(Worker); t.IsBackground = true; t.Name = "BooruWare download " + (i + 1);
            workers.Add(t); t.Start();
        }
        if (nWorkers > 1) Log("Downloading " + nWorkers + " files at a time.");

        try
        {
            if (J.Picked != null)
            {
                Log("Downloading the " + J.Picked.Count + " posts you kept in the preview.");
                foreach (var p in J.Picked) { if (St.Stop || Full) break; Offer(p); }
            }
            else if (importMode) RunImport(include, acct);
            else if (gelFav) RunGelFavorites(include, user, acct);
            else RunSearch(sent, acct);
        }
        finally
        {
            lock (qLock) { producing = false; Monitor.PulseAll(qLock); }
            foreach (var t in workers) t.Join();
        }

        if (J.EstimateOnly) { FinishEstimate(); return; }
        if (C.BatchFailed(J.SiteKey) && !C.PageWorks(J.SiteKey)) Log("Note: " + site.Name + " doesn't allow quick tag-type lookups, so some tags are saved without a type. Press 'Repair tags' later to fill them in.");
        if (St.Stop) Log("Stopped by you.");
        Log("Finished. Downloaded " + St.Downloaded + ", skipped " + St.Skipped + " already in this folder, filtered out " + St.Filtered + ", failed " + St.Failed + ".");
        if (St.Filtered > 0)
            Log("Why posts were filtered: exclude/blacklist tags " + whyExcluded + ", missing an include tag " + whyMissing + ", rating not ticked " + whyRating + ", file type not ticked " + whyType + ", no file link from the site " + whyNoFile + ".");
        if (St.Blocked > 0) Log(St.Blocked + " posts were hidden by the built-in safety filter.");
        if (whyUnticked > 0) Log(whyUnticked + " posts were left out because you unticked them in a preview of this search (tick them again in Preview to get them).");
    }

    bool Full { get { return St.Downloaded >= J.Max; } }

    // ---- normal search (and Danbooru / e621 / Moebooru favorites)
    void RunSearch(string[] sent, BFAccount acct)
    {
        Log("Searching " + site.Name + " for: " + (sent.Length > 0 ? string.Join(" ", sent) : "(everything, newest first)"));
        long before = 0; int page = 0, dry = 0;
        bool pageMode = site.Kind == "moebooru" || site.Kind == "gelbooru01";
        var seenPostIds = new HashSet<long>();
        // the next page is read while the current one downloads
        System.Threading.Tasks.Task<List<BFPost>> next = null;
        Func<long, int, List<BFPost>> fetch = (b, pg) =>
        {
            C.Lim.Wait(J.EstimateOnly && !pageMode ? Math.Max(600, DelayMs) : Math.Max(1000, DelayMs), St);
            return pageMode ? C.GetPage(J.SiteKey, sent, acct, 0, 100, J.UA, 3, pg) : C.GetPage(J.SiteKey, sent, acct, b, 100, J.UA);
        };
        while (!St.Stop && !Full)
        {
            page++;
            St.Status = "Looking through page " + page + "...";
            List<BFPost> posts;
            if (next != null) { posts = next.Result; next = null; }
            else posts = fetch(before, page);
            if (posts.Count == 0)
            {
                if (page == 1) Log(site.Name + " found nothing for this search. The site replied: " + C.RawSnippet());
                else Log("No more results for this search.");
                break;
            }
            if (pageMode)
            {
                posts = posts.Where(p => seenPostIds.Add(p.Id)).ToList();
                if (posts.Count == 0) { Log("Reached the end of the results."); break; }
            }
            else
            {
                long minId = posts.Min(p => p.Id);
                if (before > 0 && minId >= before) { Log("Reached the end of the results."); break; }
                before = minId;
            }
            // read ahead (only when the posts on this page will take a while)
            if (!J.EstimateOnly && posts.Count >= 50)
            {
                long b2 = before; int p2 = page + 1;
                next = System.Threading.Tasks.Task.Factory.StartNew(() => { try { return fetch(b2, p2); } catch { return null; } });
            }
            int got = 0;
            foreach (var p in posts)
            {
                if (St.Stop || Full) break;
                if (Offer(p)) got++;
            }
            if (next != null && (St.Stop || Full)) { try { next.Wait(); } catch { } next = null; }
            if (next != null && next.Result == null) next = null;      // reading ahead failed: read it again normally
            if (got == 0) dry++; else dry = 0;
            if (dry >= 25) { Log("Stopped: 25 pages in a row had nothing new that matched your filters."); break; }
        }
    }

    // ---- Gelbooru / Rule34 / Hypnohub favorites (their favorites pages)
    void RunGelFavorites(List<string> include, string user, BFAccount acct)
    {
        Log("Getting favorites of user " + user + " on " + site.Name + (include.Count > 0 ? " (only ones tagged: " + string.Join(" ", include) + ")" : ""));
        int offset = 0, dry = 0, pageNo = 0;
        var seenIds = new HashSet<long>();
        while (!St.Stop && !Full)
        {
            pageNo++;
            St.Status = "Reading favorites page " + pageNo + "...";
            long[] ids;
            try { C.Lim.Wait(Math.Max(1000, DelayMs), St); ids = C.FavoriteIds(J.SiteKey, user, offset); }
            catch (Exception e)
            {
                Log(site.Name + " blocked the favorites page (" + e.Message + ").");
                Log("Workaround: choose 'Saved pages / links' on the Download page and press 'Copy browser helper' - it explains how to grab all your favorites in one go.");
                break;
            }
            var newIds = ids.Where(x => seenIds.Add(x)).ToList();
            if (newIds.Count == 0)
            {
                if (pageNo == 1) Log("No favorites found - " + site.Name + " didn't show them to the program. Workaround: choose 'Saved pages / links' on the Download page and press 'Copy browser helper'.");
                else Log("No more favorites.");
                break;
            }
            int got = IdList(newIds, acct);
            offset += ids.Length;
            if (got == 0) dry++; else dry = 0;
            if (dry >= 25) { Log("Stopped: 25 pages in a row had nothing new that matched your filters."); break; }
        }
    }

    // ---- posts from saved pages / links
    void RunImport(List<string> include, BFAccount acct)
    {
        var ids = J.ImportIds.ToList();
        if (J.EstimateOnly && ids.Count > 400 && J.Max > 200)
        {
            double step = ids.Count / 400.0;
            var sample = new List<long>();
            for (int k = 0; k < 400; k++) sample.Add(ids[(int)Math.Floor(k * step)]);
            estScale = ids.Count / 400.0;
            Log("Estimating from a sample of 400 of your " + ids.Count + " posts (faster than looking up all of them)...");
            ids = sample;
        }
        Log("Downloading " + ids.Count + " posts from your saved pages/links on " + site.Name + (include.Count > 0 ? " (only ones tagged: " + string.Join(" ", include) + ")" : ""));
        IdList(ids, acct);
    }

    // a list of post IDs, 100 at a time
    int IdList(List<long> ids, BFAccount acct)
    {
        int got = 0;
        for (int i = 0; i < ids.Count; i += 100)
        {
            if (St.Stop || Full) break;
            var chunk = ids.Skip(i).Take(100).ToList();
            foreach (var p in C.PostsByIds(J.SiteKey, chunk, acct, J.UA, DelayMs))
            {
                if (St.Stop || Full) break;
                if (p != null && Offer(p)) got++;
            }
        }
        return got;
    }

    // checks one post against the filters; then downloads it (via a worker) or counts it for the estimate
    bool Offer(BFPost p)
    {
        Interlocked.Increment(ref St.Seen);
        if (BFCore.IsBlocked(p.Tags)) { Interlocked.Increment(ref St.Blocked); return false; }
        foreach (var t in p.Tags)
        {
            if (excludeSet.Contains(t) || excludeWild.Any(w => w.IsMatch(t))) { Interlocked.Increment(ref St.Filtered); whyExcluded++; return false; }
        }
        if (notSent.Length > 0)
        {
            var set = new HashSet<string>(p.Tags, StringComparer.OrdinalIgnoreCase);
            if (notSent.Any(t => !set.Contains(t))) { Interlocked.Increment(ref St.Filtered); whyMissing++; return false; }
        }
        if (p.Rating == "unknown") { if (ratings.Count < 3) { Interlocked.Increment(ref St.Filtered); whyRating++; return false; } }
        else if (!ratings.Contains(p.Rating)) { Interlocked.Increment(ref St.Filtered); whyRating++; return false; }
        if (J.SkipIds.Contains(p.Id) && J.Picked == null) { Interlocked.Increment(ref St.Filtered); whyUnticked++; return false; }
        string baseName = J.SiteKey + "_" + p.Id;
        // already in this folder (any file type)?
        lock (fileLock) if (haveBase.Contains(baseName)) { Interlocked.Increment(ref St.Skipped); return false; }
        if (p.NeedsDetail && !J.EstimateOnly)
        {
            try
            {
                St.Status = "Reading post " + p.Id + "...";
                C.Lim.Wait(Math.Max(500, DelayMs), St);
                C.CompletePost(J.SiteKey, p);
            }
            catch (Exception e) { Log("Could not read post " + p.Id + " - " + e.Message); Interlocked.Increment(ref St.Failed); return false; }
            if (BFCore.IsBlocked(p.Tags)) { Interlocked.Increment(ref St.Blocked); return false; }
        }
        bool lazy = p.NeedsDetail && J.EstimateOnly;
        if (string.IsNullOrEmpty(p.Url) && !lazy) { Interlocked.Increment(ref St.Filtered); whyNoFile++; return false; }
        if (!lazy && !exts.Contains(p.Ext)) { Interlocked.Increment(ref St.Filtered); whyType++; return false; }
        if (J.SkipKnown && !string.IsNullOrEmpty(p.Md5)) lock (fileLock) if (known.Contains(p.Md5)) { Interlocked.Increment(ref St.Skipped); return false; }

        // the original file (default) or the site's smaller version (pictures only)
        string url = p.Url, wantExt = p.Ext; long size = p.Size;
        if (J.Quality == "sample" && !string.IsNullOrEmpty(p.SampleUrl) && StillExts.Contains(p.Ext))
        {
            url = p.SampleUrl; size = 0;
            string sx = BFCore.Ext(url, "");
            if (sx != "") wantExt = sx;
        }

        if (J.EstimateOnly)
        {
            Interlocked.Increment(ref St.Downloaded);
            lock (fileLock) haveBase.Add(baseName);
            if (size > 0) { estKnown += size; estKnownCount++; }
            else estUnknown.Add(new EstItem { Url = url, Video = VideoExts.Contains(wantExt), Post = lazy ? p : null });
            return true;
        }

        // wait for a free worker (and stop when enough files are done or on their way)
        lock (qLock)
        {
            while (true)
            {
                if (St.Stop || St.Downloaded >= J.Max) return false;
                if (St.Downloaded + St.InFlight < J.Max && St.InFlight < workers.Count) break;
                Monitor.Wait(qLock, 250);
            }
            lock (fileLock) haveBase.Add(baseName);
            if (!string.IsNullOrEmpty(p.Md5)) lock (fileLock) known.Add(p.Md5);
            Interlocked.Increment(ref St.InFlight);
            queue.Enqueue(new Work { Post = p, Url = url, WantExt = wantExt, BaseName = baseName });
            Monitor.PulseAll(qLock);
        }
        return true;
    }

    void Worker()
    {
        while (true)
        {
            Work w;
            lock (qLock)
            {
                while (queue.Count == 0 && producing && !St.Stop) Monitor.Wait(qLock, 250);
                if (queue.Count == 0 || St.Stop) { if (queue.Count > 0) { Interlocked.Add(ref St.InFlight, -queue.Count); queue.Clear(); Monitor.PulseAll(qLock); } if (!producing || St.Stop) return; continue; }
                w = queue.Dequeue();
            }
            bool ok = false;
            try { ok = Fetch(w); }
            catch (Exception e) { Log("Could not download " + w.BaseName + " - " + e.Message); Interlocked.Increment(ref St.Failed); }
            if (!ok) lock (fileLock) haveBase.Remove(w.BaseName);
            lock (qLock) { Interlocked.Decrement(ref St.InFlight); Monitor.PulseAll(qLock); }
            if (!St.Stop) St.Sleep(DelayMs);
        }
    }

    // downloads one file into the folder, checks it really is a picture or video, then notes its tags
    bool Fetch(Work w)
    {
        var p = w.Post;
        // the .part file sits in the target folder itself, so finishing it is a quick rename (no copy between drives)
        string tmp = Path.Combine(J.Target, ".bw_" + Guid.NewGuid().ToString("N") + ".part");
        var uas = new List<string> { J.UA };
        if (site.Kind != "e621") uas.Add(BFCore.BrowserUA);
        string real = null, why = "";
        St.Status = St.InFlight > 1 ? "Downloading " + St.InFlight + " files... (" + w.BaseName + ")" : "Downloading " + w.BaseName;
        foreach (var u in uas)
        {
            try
            {
                BFCore.Request(w.Url, u, referer, null, tmp, 2, 300, St);
                real = BFCore.MediaExt(tmp);
                if (real != null) break;
                why = "the site sent something that is not an image or video: \"" + BFCore.HeadText(tmp) + "\"";
            }
            catch (Exception e) { why = e.Message; }
        }
        if (real == null)
        {
            Log("Could not download " + w.BaseName + " - " + why);
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            Interlocked.Increment(ref St.Failed);
            return false;
        }
        string ext = BFCore.SameType(w.WantExt, real) ? w.WantExt : real;
        string fileName = w.BaseName + "." + ext;
        string dest = Path.Combine(J.Target, fileName);
        if (File.Exists(dest) || File.Exists(BBVault.Resolve(dest))) { try { File.Delete(tmp); } catch { } Interlocked.Increment(ref St.Skipped); return true; }
        if (BBVault.Enabled && BBVault.Unlocked)
        {
            // encrypted: the finished download is locked straight away under a scrambled name
            using (var src = new FileStream(tmp, FileMode.Open, FileAccess.Read, FileShare.Read)) BBVault.WriteLocked(src, Path.Combine(J.Target, BBVault.DiskName(fileName)), fileName);
            try { File.Delete(tmp); } catch { }
        }
        else File.Move(tmp, dest);
        Interlocked.Increment(ref St.Downloaded);

        // tag types: from the post itself when the site says them, otherwise looked up (and remembered)
        string cats = "null";
        try
        {
            if (p.Categories != null && p.Categories.Count > 0) C.AddTypes(J.SiteKey, p.Categories);
            else C.ResolveTypes(J.SiteKey, p.Tags, J.Account, J.UA, false, Math.Max(350, DelayMs / 2), p.Id, false);
            cats = C.CategoriesJson(J.SiteKey, p.Tags);
        }
        catch { }
        string line = "{\"file\":" + BBJson.Esc(fileName) + ",\"site\":" + BBJson.Esc(J.SiteKey) + ",\"id\":" + p.Id + ",\"md5\":" + BBJson.Esc(p.Md5 ?? "")
            + ",\"rating\":" + BBJson.Esc(p.Rating) + ",\"tags\":" + BFCore.JsonList(p.Tags) + ",\"categories\":" + cats
            + ",\"post\":" + BBJson.Esc(BFCore.PostUrl(J.SiteKey, p.Id)) + ",\"source\":" + BBJson.Esc(w.Url ?? "")
            + RelJson(p.RelKnown ? p.Parent : -1, p.Pools)
            + ",\"added\":\"" + DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) + "\"}\n";
        lock (fileLock)
        {
            try { BBVault.AppendLines(indexPath, new string[] { line }); } catch { }
            if (J.Sidecar) try { WriteTagFile(Path.Combine(tagDir, w.BaseName + ".txt"), string.Join(", ", p.Tags)); } catch { }
        }
        Log("Saved " + fileName);
        return true;
    }

    // ---- the estimate: sizes the site didn't say are asked from the server, several at once
    void FinishEstimate()
    {
        int count = St.Downloaded;
        if (count == 0)
        {
            Log("Estimate: nothing new to download with these settings.");
            St.EstText = "Nothing new to download";
        }
        else
        {
            var unk = estUnknown;
            bool exact = J.Max <= 200;
            double avgImg = 0, avgVid = 0;
            int dropped = 0, guessed = 0;
            if (unk.Count > 0 && !St.Stop)
            {
                var pick = new List<EstItem>();
                foreach (bool vid in new[] { false, true })
                {
                    var items = unk.Where(x => x.Video == vid).ToList();
                    if (items.Count == 0) continue;
                    int n = exact ? items.Count : Math.Min(items.Count, vid ? 10 : 25);
                    for (int k = 0; k < n; k++) pick.Add(items[(int)Math.Floor((double)k * items.Count / n)]);
                }
                // old-style sites only show the file link on each post's own page
                var lazyItems = pick.Where(x => string.IsNullOrEmpty(x.Url) && x.Post != null).ToList();
                int li = 0;
                foreach (var it in lazyItems)
                {
                    if (St.Stop) break;
                    li++;
                    St.Status = "Reading post pages (" + li + " of " + lazyItems.Count + ")...";
                    try
                    {
                        C.Lim.Wait(Math.Max(400, Math.Min(1000, DelayMs)), St);
                        C.CompletePost(J.SiteKey, it.Post);
                        it.Url = it.Post.Url;
                        if (it.Post.Ext != "") it.Video = VideoExts.Contains(it.Post.Ext);
                        if (BFCore.IsBlocked(it.Post.Tags) || (it.Post.Ext != "" && !exts.Contains(it.Post.Ext))) it.Drop = true;
                    }
                    catch { }
                }
                var check = pick.Where(x => !string.IsNullOrEmpty(x.Url) && !x.Drop).ToList();
                if (check.Count > 0 && !St.Stop)
                {
                    string ua2 = site.Kind != "e621" ? BFCore.BrowserUA : null;
                    int threads = site.Kind == "gelbooru01" ? 3 : 8;
                    int done = 0, idx = -1;
                    var ths = new List<Thread>();
                    for (int t = 0; t < Math.Min(threads, check.Count); t++)
                    {
                        var th = new Thread(() =>
                        {
                            while (!St.Stop)
                            {
                                int i = Interlocked.Increment(ref idx);
                                if (i >= check.Count) return;
                                long sz = BFCore.RemoteSize(check[i].Url, J.UA, referer);
                                if (sz <= 0 && ua2 != null) sz = BFCore.RemoteSize(check[i].Url, ua2, referer);
                                check[i].Size = sz;
                                int d = Interlocked.Increment(ref done);
                                St.Status = "Checking file sizes (" + d + " of " + check.Count + ")...";
                            }
                        });
                        th.IsBackground = true; th.Start(); ths.Add(th);
                    }
                    foreach (var th in ths) th.Join();
                }
                double sumI = 0, sumV = 0; int okI = 0, okV = 0;
                foreach (var it in check) if (it.Size > 0) { if (it.Video) { sumV += it.Size; okV++; } else { sumI += it.Size; okI++; } }
                if (okI > 0) avgImg = sumI / okI;
                if (okV > 0) avgVid = sumV / okV;
                double fallback = estKnownCount > 0 ? (double)estKnown / estKnownCount : avgImg > 0 ? avgImg : avgVid;
                if (avgImg <= 0) avgImg = fallback;
                if (avgVid <= 0) avgVid = fallback;
                if (exact) dropped = pick.Count(x => x.Drop);
            }
            int imgs = unk.Count(x => !x.Video && !x.Drop), vids = unk.Count(x => x.Video && !x.Drop);
            double total;
            if (exact)
            {
                total = estKnown;
                foreach (var it in unk.Where(x => !x.Drop))
                {
                    if (it.Size > 0) total += it.Size;
                    else { guessed++; total += it.Video ? avgVid : avgImg; }
                }
            }
            else total = estKnown + imgs * avgImg + vids * avgVid;
            count = Math.Max(0, count - dropped);
            int shown = count;
            if (estScale > 1 && count < J.Max && count > 0)
            {
                shown = (int)Math.Min(J.Max, Math.Round(count * estScale));
                total = total * (shown / (double)count);
            }
            var how = new List<string>();
            if (exact)
            {
                how.Add(unk.Count > 0 ? "every file checked" : "exact sizes from the site");
                if (guessed > 0) how.Add(guessed + " sizes guessed (the server didn't say)");
                if (dropped > 0) how.Add(dropped + " posts left out (file type or safety filter)");
                Log("ESTIMATE: " + BFCore.N0(shown) + " files, " + BFCore.Size(total) + " (" + string.Join(", ", how) + ").");
                St.EstText = BFCore.Size(total) + "  ·  " + BFCore.N0(shown) + " files";
            }
            else
            {
                if (estKnownCount > 0) how.Add("exact sizes for " + estKnownCount + " files");
                if (unk.Count > 0) how.Add("checked a sample of the rest on the server");
                if (estScale > 1) how.Add("counted from a sample of your list");
                Log("ESTIMATE: about " + BFCore.N0(shown) + " files, roughly " + BFCore.Size(total) + " (" + string.Join(", ", how) + ").");
                St.EstText = "≈ " + BFCore.Size(total) + "  ·  " + BFCore.N0(shown) + " files";
            }
            if (vids > 0) Log("That includes about " + BFCore.N0(Math.Round(vids * estScale)) + " videos, which are usually much bigger than pictures.");
            try
            {
                var drive = new DriveInfo(Path.GetPathRoot(J.Target));
                double free = drive.AvailableFreeSpace;
                Log("Free space on " + drive.Name + " " + BFCore.Size(free) + ".");
                if (total > free * 0.9) Log("WARNING: that is close to or more than the free space on this drive.");
            }
            catch { }
        }
        if (St.Blocked > 0) Log(St.Blocked + " posts were hidden by the built-in safety filter.");
    }

    // ================================================================ the preview (what a search would download)
    int pvPage, pvOffset, pvIdx;
    long pvBefore;
    bool pvDone;
    readonly HashSet<long> pvSeen = new HashSet<long>();
    public bool PreviewDone { get { return pvDone; } }
    public string RawSnippet() { return C.RawSnippet(); }

    // the next page of posts straight from the site (null when there are no more)
    public List<BFPost> NextPage()
    {
        if (pvDone) return null;
        if (importMode)
        {
            if (pvIdx >= J.ImportIds.Length) { pvDone = true; return null; }
            var chunk = J.ImportIds.Skip(pvIdx).Take(100).ToList();
            pvIdx += chunk.Count;
            return C.PostsByIds(J.SiteKey, chunk, acct, J.UA, DelayMs);
        }
        if (gelFav)
        {
            C.Lim.Wait(Math.Max(1000, DelayMs), St);
            var ids = C.FavoriteIds(J.SiteKey, user, pvOffset);
            var newIds = ids.Where(x => pvSeen.Add(x)).ToList();
            if (newIds.Count == 0) { pvDone = true; return null; }
            pvOffset += ids.Length;
            return C.PostsByIds(J.SiteKey, newIds, acct, J.UA, DelayMs);
        }
        bool pageMode = site.Kind == "moebooru" || site.Kind == "gelbooru01";
        pvPage++;
        C.Lim.Wait(Math.Max(600, DelayMs), St);
        var posts = pageMode ? C.GetPage(J.SiteKey, sent, acct, 0, 100, J.UA, 3, pvPage) : C.GetPage(J.SiteKey, sent, acct, pvBefore, 100, J.UA);
        if (posts.Count == 0) { pvDone = true; return null; }
        if (pageMode)
        {
            posts = posts.Where(x => pvSeen.Add(x.Id)).ToList();
            if (posts.Count == 0) { pvDone = true; return null; }
        }
        else
        {
            long minId = posts.Min(x => x.Id);
            if (pvBefore > 0 && minId >= pvBefore) { pvDone = true; return null; }
            pvBefore = minId;
        }
        return posts;
    }
    // why a post would not be downloaded (null = it would be)
    public string Check(BFPost p)
    {
        if (BFCore.IsBlocked(p.Tags)) return "blocked";
        foreach (var t in p.Tags) if (excludeSet.Contains(t) || excludeWild.Any(w => w.IsMatch(t))) return "excluded";
        if (notSent.Length > 0)
        {
            var set = new HashSet<string>(p.Tags, StringComparer.OrdinalIgnoreCase);
            if (notSent.Any(x => !set.Contains(x))) return "missing";
        }
        if (p.Rating == "unknown") { if (ratings.Count < 3) return "rating"; }
        else if (!ratings.Contains(p.Rating)) return "rating";
        if (!p.NeedsDetail)
        {
            if (string.IsNullOrEmpty(p.Url)) return "nofile";
            if (!exts.Contains(p.Ext)) return "type";
        }
        return null;
    }
    // already in the folder?
    public bool Have(BFPost p)
    {
        lock (fileLock) return haveBase.Contains(J.SiteKey + "_" + p.Id) || (!string.IsNullOrEmpty(p.Md5) && known.Contains(p.Md5));
    }

    // ================================================================ repairing tags
    class Entry
    {
        public string File, Site, Md5 = "", Rating = "unknown", Post = "", Source = "", Added = "", Note;
        public object Id;
        public string[] Tags = new string[0];
        public long Parent = -1;        // -1 = not known yet (Repair asks the site), 0 = no parent
        public long[] Pools;
        public string Raw;              // the line as it was: kept as it is for files that aren't from a booru (Get Real, etc.)
    }
    // the related-posts part of an index line
    static string RelJson(long parent, long[] pools)
    {
        if (parent < 0) return "";
        string s = ",\"parent\":" + parent;
        if (pools != null && pools.Length > 0) s += ",\"pools\":[" + string.Join(",", pools.Select(x => x.ToString()).ToArray()) + "]";
        return s;
    }

    void Repair()
    {
        string mediaRx = "^(" + BFCore.SiteRx + @")_(\d+)\.(jpg|jpeg|jfif|png|gif|webp|avif|bmp|mp4|webm|mkv|mov|m4v)$";
        var rx = new Regex(mediaRx, RegexOptions.IgnoreCase);
        int folders = 0, added = 0, removed = 0, notFound = 0, typed = 0, txt = 0, files = 0;
        foreach (var folder in J.Folders)
        {
            if (St.Stop) break;
            if (!Directory.Exists(folder)) continue;
            var media = Directory.GetFiles(folder).Select(x => BBVault.PlainName(x)).Where(f => rx.IsMatch(f)).ToList();
            string td = Path.Combine(folder, "image tags");
            string idx = Path.Combine(td, "_BooruFetch_index.jsonl");
            if (media.Count == 0 && !File.Exists(idx)) continue;
            Log("Repairing: " + folder);
            Directory.CreateDirectory(td);
            BFCore.MoveOldTagFiles(folder, td);

            // 1. read the index
            St.Status = "Reading the tag index...";
            var entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            var order = new List<string>();
            if (File.Exists(idx))
            {
                foreach (var l in BBVault.ReadLines(idx))
                {
                    if (l.Trim().Length == 0) continue;
                    var d = BBJson.Parse(l);
                    string fn = BBJson.Str(d, "file");
                    if (fn == "") continue;
                    var e = new Entry
                    {
                        File = fn, Site = BBJson.Str(d, "site"), Md5 = BBJson.Str(d, "md5"), Rating = BBJson.Str(d, "rating"),
                        Post = BBJson.Str(d, "post"), Source = BBJson.Str(d, "source"), Added = BBJson.Str(d, "added"),
                        Note = BBJson.Str(d, "note"), Id = d.ContainsKey("id") ? d["id"] : null,
                        Tags = BBJson.List(d, "tags").Select(x => Convert.ToString(x)).Where(x => !string.IsNullOrEmpty(x)).ToArray(),
                        Parent = d.ContainsKey("parent") ? BFCore.Long(d["parent"]) : -1, Raw = l.Trim()
                    };
                    var pl = BBJson.List(d, "pools").Select(x => BFCore.Long(x)).Where(x => x > 0).ToArray();
                    if (pl.Length > 0) e.Pools = pl;
                    if (!entries.ContainsKey(fn)) order.Add(fn);
                    entries[fn] = e;
                }
            }
            // 2. forget files that were deleted
            var fileSet = new HashSet<string>(Directory.GetFiles(folder).Select(x => BBVault.PlainName(x)), StringComparer.OrdinalIgnoreCase);
            foreach (var k in entries.Keys.ToList()) if (!fileSet.Contains(k)) { entries.Remove(k); removed++; }
            order = order.Where(x => entries.ContainsKey(x)).ToList();

            // 3. files with no tag info: look the posts up again
            var missing = new Dictionary<string, List<long>>();
            var nameById = new Dictionary<string, string>();
            foreach (var f in media)
            {
                if (entries.ContainsKey(f)) continue;
                var m = rx.Match(f);
                string sk = m.Groups[1].Value.ToLowerInvariant();
                List<long> l;
                if (!missing.TryGetValue(sk, out l)) missing[sk] = l = new List<long>();
                l.Add(long.Parse(m.Groups[2].Value));
                nameById[sk + "|" + m.Groups[2].Value] = f;
            }
            foreach (var sk in missing.Keys.ToList())
            {
                if (St.Stop) break;
                var ids = missing[sk];
                Log("  Looking up " + ids.Count + " " + BFCore.Sites[sk].Name + " posts that had no tag info...");
                var acct = Acct(sk);
                foreach (var p in C.PostsByIds(sk, ids, acct, J.UA, DelayMs))
                {
                    string f;
                    if (!nameById.TryGetValue(sk + "|" + p.Id, out f)) continue;
                    if (p.Categories != null && p.Categories.Count > 0) C.AddTypes(sk, p.Categories);
                    entries[f] = new Entry { File = f, Site = sk, Id = p.Id, Md5 = p.Md5 ?? "", Rating = p.Rating, Tags = p.Tags, Post = BFCore.PostUrl(sk, p.Id), Source = p.Url ?? "", Added = When(folder, f), Parent = p.RelKnown ? p.Parent : -1, Pools = p.Pools };
                    order.Add(f);
                    added++;
                }
                if (St.Stop) break;
                foreach (var id in ids)
                {
                    string f = nameById[sk + "|" + id];
                    if (entries.ContainsKey(f)) continue;
                    notFound++;
                    entries[f] = new Entry { File = f, Site = sk, Id = id, Post = BFCore.PostUrl(sk, id), Added = When(folder, f), Note = "not found on the site (maybe deleted)" };
                    order.Add(f);
                }
            }

            // 3b. related posts (parent / children, e621 pools) for files downloaded before BooruWare saved them
            var noRel = new Dictionary<string, List<Entry>>();
            foreach (var e in entries.Values)
            {
                if (e.Parent >= 0 || string.IsNullOrEmpty(e.Site) || !BFCore.Sites.ContainsKey(e.Site) || BFCore.Long(e.Id) <= 0) continue;
                if (BFCore.Sites[e.Site].Kind == "gelbooru01") continue;      // a site read from its web pages: they don't say
                List<Entry> l;
                if (!noRel.TryGetValue(e.Site, out l)) noRel[e.Site] = l = new List<Entry>();
                l.Add(e);
            }
            foreach (var sk in noRel.Keys.ToList())
            {
                if (St.Stop) break;
                var list = noRel[sk];
                var byId = new Dictionary<long, Entry>();
                foreach (var e in list) byId[BFCore.Long(e.Id)] = e;
                Log("  Finding related posts (parent / child) for " + list.Count + " " + BFCore.Sites[sk].Name + " posts...");
                int linked = 0;
                foreach (var p in C.PostsByIds(sk, byId.Keys.ToList(), Acct(sk), J.UA, DelayMs))
                {
                    Entry e;
                    if (p == null || !p.RelKnown || !byId.TryGetValue(p.Id, out e)) continue;
                    e.Parent = p.Parent; e.Pools = p.Pools;
                    if (p.Parent > 0 || p.Pools != null) linked++;
                }
                if (!St.Stop) foreach (var e in list) if (e.Parent < 0) e.Parent = 0;     // not on the site anymore: not asked again
                Log("  " + linked + " of them have a parent post" + (sk == "e621" ? " or are in a pool" : "") + ".");
            }

            // 4. tag types
            var bySite = new Dictionary<string, HashSet<string>>();
            foreach (var e in entries.Values)
            {
                if (string.IsNullOrEmpty(e.Site) || !BFCore.Sites.ContainsKey(e.Site)) continue;
                HashSet<string> hs;
                if (!bySite.TryGetValue(e.Site, out hs)) bySite[e.Site] = hs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var t in e.Tags) hs.Add(t);
            }
            foreach (var sk in bySite.Keys.ToList())
            {
                if (St.Stop) break;
                var unk = bySite[sk].Where(t => !C.Known(sk, t)).ToList();
                if (unk.Count == 0) continue;
                Log("  Finding the type of " + unk.Count + " " + BFCore.Sites[sk].Name + " tags...");
                var acct = Acct(sk);
                string kindR = BFCore.Sites[sk].Kind;
                if ((kindR == "gelbooru" || kindR == "moebooru") && !C.PageFailed(sk))
                {
                    // each post's page lists all its tags by type; posts whose tags are all known are skipped
                    var siteEntries = entries.Values.Where(e => e.Site == sk && BFCore.Long(e.Id) > 0).ToList();
                    int ei = 0, pages = 0;
                    foreach (var e in siteEntries)
                    {
                        if (St.Stop || C.PageFailed(sk)) break;
                        ei++;
                        var et = e.Tags.Where(t => !C.Known(sk, t)).ToList();
                        if (et.Count == 0) continue;
                        St.Status = "Reading tag types from post pages (post " + ei + " of " + siteEntries.Count + ")...";
                        typed += C.ResolveTypes(sk, et, acct, J.UA, false, Math.Max(500, DelayMs), BFCore.Long(e.Id), true);
                        pages++;
                    }
                    if (pages > 0) Log("  Read " + pages + " post pages.");
                }
                if (St.Stop) break;
                if (C.PageWorks(sk)) continue;
                unk = bySite[sk].Where(t => !C.Known(sk, t)).ToList();
                if (unk.Count > 0)
                {
                    typed += C.ResolveTypes(sk, unk, acct, J.UA, true, Math.Max(500, DelayMs), 0, false);
                    if (C.BatchFailed(sk)) Log("  (" + BFCore.Sites[sk].Name + " only allows looking tag types up one at a time, so this part is slow. You can press Stop and run Repair again later - it continues where it left off.)");
                }
            }

            // 5. write the index back (and missing .txt files)
            St.Status = "Saving the tag index...";
            var sb = new StringBuilder();
            foreach (var fn in order)
            {
                var e = entries[fn];
                bool isSite = BFCore.Sites.ContainsKey(e.Site ?? "");
                if (!isSite && !string.IsNullOrEmpty(e.Raw)) { sb.Append(e.Raw).Append('\n'); continue; }
                sb.Append("{\"file\":").Append(BBJson.Esc(e.File)).Append(",\"site\":").Append(BBJson.Esc(e.Site ?? ""))
                  .Append(",\"id\":").Append(IdJson(e.Id)).Append(",\"md5\":").Append(BBJson.Esc(e.Md5 ?? "")).Append(",\"rating\":").Append(BBJson.Esc(e.Rating ?? ""))
                  .Append(",\"tags\":").Append(BFCore.JsonList(e.Tags)).Append(",\"categories\":").Append(isSite ? C.CategoriesJson(e.Site, e.Tags) : "null")
                  .Append(",\"post\":").Append(BBJson.Esc(e.Post ?? "")).Append(",\"source\":").Append(BBJson.Esc(e.Source ?? "")).Append(",\"added\":").Append(BBJson.Esc(e.Added ?? "")).Append(RelJson(e.Parent, e.Pools));
                if (!string.IsNullOrEmpty(e.Note)) sb.Append(",\"note\":").Append(BBJson.Esc(e.Note));
                sb.Append("}\n");
                if (J.Sidecar && e.Tags.Length > 0)
                {
                    string t = Path.Combine(td, Path.GetFileNameWithoutExtension(e.File) + ".txt");
                    if (!File.Exists(BBVault.Resolve(t))) { try { WriteTagFile(t, string.Join(", ", e.Tags)); txt++; } catch { } }
                }
            }
            string tmpIndex = idx + ".tmp";
            File.WriteAllText(tmpIndex, sb.ToString(), Utf8);
            if (File.Exists(idx)) File.Delete(idx);
            File.Move(tmpIndex, idx);
            if (BBVault.Enabled && BBVault.Unlocked) BBVault.RewriteLines(idx, true);       // encrypted: the index stays locked
            folders++;
            files += entries.Count;
            Log("  Done: " + entries.Count + " files in this folder have tag info.");
        }
        if (St.Stop) Log("Repair stopped by you - run it again any time to continue.");
        Log("REPAIR FINISHED: " + folders + " folder(s), " + files + " files indexed. Added tag info for " + added + " files, learned " + typed + " tag types, removed " + removed + " entries for deleted files, created " + txt + " .txt files.");
        if (notFound > 0) Log(notFound + " files couldn't be found on their site anymore (probably deleted there) - they're kept, just without tags.");
    }
    BFAccount Acct(string sk) { BFAccount a; return J.Accounts.TryGetValue(sk, out a) && a != null ? a : new BFAccount(); }
    static string When(string folder, string f)
    {
        try { return File.GetLastWriteTime(BBVault.Resolve(Path.Combine(folder, f))).ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture); } catch { return ""; }
    }
    // a .txt tag file: locked (under a scrambled name) when encryption is on
    static void WriteTagFile(string path, string text)
    {
        if (BBVault.Enabled && BBVault.Unlocked)
            BBVault.WriteLockedBytes(new UTF8Encoding(false).GetBytes(text), Path.Combine(Path.GetDirectoryName(path), BBVault.DiskName(Path.GetFileName(path))), Path.GetFileName(path));
        else File.WriteAllText(path, text, new UTF8Encoding(false));
    }
    static string IdJson(object id)
    {
        if (id == null) return "null";
        string s = BFCore.Str(id);
        long n;
        if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return n.ToString(CultureInfo.InvariantCulture);
        return BBJson.Esc(s);
    }
}
