// =====================================================================
//  BooruWare "Censor" addon (engine side) - Copyright (c) 2026 Badraccoon404 (badraccoon404@gmail.com). All rights reserved.
//
//  Pictures are censored here, in BooruWare itself, before they are sent anywhere (the grid, the viewer, previews,
//  Goon Controller, phones), so the censoring can't be skipped inside BooruWare. Where to censor comes from an
//  anime / drawn-art detector (deepghs anime_censor_detection, MIT licence) that runs in BooruWare's own window
//  on the PC and checks each picture once; the results are kept in data\addons\censor (locked when encryption is on).
// =====================================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

public static class BBCensor
{
    public const string Id = "censor";
    public static string Dir;                       // data\addons\censor
    static readonly object L = new object();

    // ---- the library: which file is which post (so a file request can't pretend to be another post)
    static Dictionary<string, string> keyByPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    static Dictionary<string, string> pathByKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    static List<string> imageKeys = new List<string>();
    static readonly HashSet<string> ImageExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".jfif", ".png", ".webp", ".bmp", ".avif" };
    static readonly HashSet<string> MovingExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".gif", ".mp4", ".webm", ".mov", ".m4v", ".mkv", ".avi", ".wmv" };

    public static void SetLibrary(List<KeyValuePair<string, string>> jobs)
    {
        var kp = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var pk = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var imgs = new List<string>();
        foreach (var j in jobs)
        {
            string full;
            try { full = Path.GetFullPath(j.Value); } catch { continue; }
            kp[full] = j.Key;
            if (!pk.ContainsKey(j.Key)) { pk[j.Key] = full; if (ImageExts.Contains(Path.GetExtension(full))) imgs.Add(j.Key); }
        }
        lock (L) { keyByPath = kp; pathByKey = pk; imageKeys = imgs; }
    }
    static string Kind(string plainPath)
    {
        string e = Path.GetExtension(plainPath ?? "");
        return ImageExts.Contains(e) ? "image" : MovingExts.Contains(e) ? "moving" : "other";
    }

    // ---- settings (the addon's own saved data: data\addons\censor.json)
    class Cfg { public bool On; public string Style = "mosaic"; public bool[] Labels = { true, true, true }; public double Threshold = 0.3; public int Pad = 15; public bool BlurUnchecked = true; public bool BlurMoving; public string Ver = ""; }
    static Cfg cfg = new Cfg();
    static DateTime cfgStamp = DateTime.MinValue, cfgChecked = DateTime.MinValue;
    static Cfg Settings()
    {
        if ((DateTime.UtcNow - cfgChecked).TotalSeconds < 1.5) return cfg;
        cfgChecked = DateTime.UtcNow;
        try
        {
            string f = Path.Combine(BBAddons.DataDir, Id + ".json");
            if (!File.Exists(f)) { cfg = new Cfg(); return cfg; }
            var t = File.GetLastWriteTimeUtc(f);
            if (t == cfgStamp) return cfg;
            cfgStamp = t;
            var d = BBJson.Parse(File.ReadAllText(f, Encoding.UTF8));
            var c = new Cfg();
            c.On = BBJson.Bool(d, "on");
            string st = BBJson.Str(d, "style"); if (st == "bars" || st == "blur" || st == "mosaic") c.Style = st;
            var lab = BBJson.List(d, "labels");
            if (lab.Count == 3) for (int i = 0; i < 3; i++) c.Labels[i] = lab[i] is bool && (bool)lab[i];
            double th; if (double.TryParse(BBJson.Str(d, "threshold"), NumberStyles.Float, CultureInfo.InvariantCulture, out th)) c.Threshold = Math.Max(0.12, Math.Min(0.9, th));
            int pad; if (int.TryParse(BBJson.Str(d, "pad"), out pad)) c.Pad = Math.Max(0, Math.Min(60, pad));
            c.BlurUnchecked = BBJson.Str(d, "unchecked") != "show";
            c.BlurMoving = BBJson.Str(d, "moving") == "blur";
            c.Ver = "c" + ((c.Style + string.Join("", c.Labels.Select(x => x ? "1" : "0")) + c.Threshold.ToString("0.00", CultureInfo.InvariantCulture) + c.Pad + c.BlurUnchecked + c.BlurMoving).GetHashCode() & 0xfffffff).ToString("x");
            cfg = c;
            lock (cache) { cache.Clear(); cacheBytes = 0; }
        }
        catch { }
        return cfg;
    }
    public static bool Active { get { return BBAddons.IsEnabled(Id) && Settings().On && Ready; } }
    // added to the addresses of pictures while censoring is on, so the browser never shows an uncensored copy it kept
    public static string MediaVer { get { return Active ? Settings().Ver : ""; } }

    // ---- results: per post, the spots found (x1,y1,x2,y2 from 0 to 1, kind 0 nipple / 1 penis / 2 vulva, score)
    static Dictionary<string, float[]> results;
    static string ResultsFile { get { return Path.Combine(Dir, "results.bwl"); } }
    static void LoadResults()
    {
        if (results != null) return;
        var res = new Dictionary<string, float[]>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(ResultsFile))
                foreach (var line in BBVault.ReadLines(ResultsFile))
                {
                    if (line == null) continue;
                    // every line ends with "\tok": a line cut short (BooruWare stopped while writing it) is skipped, so that picture is checked again
                    if (!line.EndsWith("\tok")) continue;
                    string l2 = line.Substring(0, line.Length - 3);
                    int tab = l2.IndexOf('\t'); if (tab <= 0) continue;
                    res[l2.Substring(0, tab)] = ParseBoxes(l2.Substring(tab + 1));
                }
        }
        catch (Exception e) { BBLog.Write("Censor: could not read the results: " + e.Message); }
        results = res;
    }
    static float[] ParseBoxes(string s)
    {
        var list = new List<float>();
        foreach (var part in s.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var v = part.Split(',');
            if (v.Length != 6) continue;
            for (int i = 0; i < 6; i++) { float f; float.TryParse(v[i], NumberStyles.Float, CultureInfo.InvariantCulture, out f); list.Add(f); }
        }
        return list.ToArray();
    }
    static bool Checked(string key, out float[] boxes)
    {
        boxes = null;
        if (BBVault.Enabled && !BBVault.Unlocked) return false;
        lock (L) { LoadResults(); return results.TryGetValue(key, out boxes); }
    }

    // ---- the runtime and the detector (downloaded once, when the addon is set up)
    public static readonly string[][] Parts = {
        new[] { "runtime/ort.wasm.min.js", "https://cdn.jsdelivr.net/npm/onnxruntime-web@1.17.3/dist/ort.wasm.min.js", "0.15", "AI runtime (ONNX Runtime Web by Microsoft)" },
        new[] { "runtime/ort-wasm-simd.wasm", "https://cdn.jsdelivr.net/npm/onnxruntime-web@1.17.3/dist/ort-wasm-simd.wasm", "10.6", "AI runtime, engine part" },
    };
    public static readonly Dictionary<string, string[]> Models = new Dictionary<string, string[]> {
        { "fast", new[] { "models/censor_detect_v1.0_n.onnx", "https://huggingface.co/deepghs/anime_censor_detection/resolve/main/censor_detect_v1.0_n/model.onnx", "12", "Detector, fast (deepghs anime_censor_detection v1.0 n)" } },
        { "accurate", new[] { "models/censor_detect_v1.0_s.onnx", "https://huggingface.co/deepghs/anime_censor_detection/resolve/main/censor_detect_v1.0_s/model.onnx", "45", "Detector, more accurate (deepghs anime_censor_detection v1.0 s)" } },
    };
    static bool Have(string rel) { try { var f = new FileInfo(Path.Combine(Dir, rel.Replace('/', '\\'))); return f.Exists && f.Length > 1000; } catch { return false; } }
    public static string ModelRel() { foreach (var k in new[] { "accurate", "fast" }) if (Have(Models[k][0])) return Models[k][0]; return ""; }
    static bool readyVal; static DateTime readyAt = DateTime.MinValue;
    public static bool Ready
    {
        get
        {
            if ((DateTime.UtcNow - readyAt).TotalSeconds > 3) { readyVal = Parts.All(p => Have(p[0])) && ModelRel() != ""; readyAt = DateTime.UtcNow; }
            return readyVal;
        }
    }
    static volatile bool setupBusy; static volatile string setupMsg = "";
    static void Setup(string which)
    {
        setupBusy = true;
        try
        {
            var todo = Parts.Where(p => !Have(p[0])).ToList();
            var m = Models[Models.ContainsKey(which) ? which : "fast"];
            if (!Have(m[0])) todo.Add(m);
            foreach (var p in todo)
            {
                setupMsg = "Downloading " + p[3] + " (about " + p[2] + " MB)...";
                string dest = Path.Combine(Dir, p[0].Replace('/', '\\'));
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                string tmp = dest + ".part";
                BFCore.Request(p[1], BFCore.BrowserUA, null, null, tmp, 3, 600, null);
                if (new FileInfo(tmp).Length < 1000) throw new Exception("the download of " + p[3] + " was empty");
                if (File.Exists(dest)) File.Delete(dest);
                File.Move(tmp, dest);
                BBLog.Write("Censor: downloaded " + p[0] + " (" + new FileInfo(dest).Length / 1048576.0 + " MB)");
            }
            setupMsg = "Ready";
            readyAt = DateTime.MinValue;
        }
        catch (Exception e) { setupMsg = "The download failed: " + e.Message; BBLog.Write("Censor: " + setupMsg); }
        finally { setupBusy = false; }
    }

    // ---- making the censored picture
    static readonly Dictionary<string, byte[]> cache = new Dictionary<string, byte[]>();
    static readonly Queue<string> cacheOrder = new Queue<string>();
    static long cacheBytes;

    // null = send the picture as it is
    public static byte[] ForFile(string plainPath, string realPath, int maxSide)
    {
        var c = Settings();
        string key; lock (L) keyByPath.TryGetValue(plainPath, out key);
        string kind = Kind(plainPath);
        if (kind == "moving") return c.BlurMoving && Path.GetExtension(plainPath).Equals(".gif", StringComparison.OrdinalIgnoreCase) ? Make(realPath, null, true, maxSide, "f") : null;
        if (kind != "image") return null;
        float[] boxes;
        if (key == null || !Checked(key, out boxes)) return c.BlurUnchecked ? Make(realPath, null, true, maxSide, "f") : null;
        var keep = Relevant(boxes, c);
        return keep.Count == 0 ? null : Make(realPath, keep, false, maxSide, "f" + key);
    }
    public static byte[] ForThumb(string key, string thumbPath)
    {
        var c = Settings();
        string path; lock (L) pathByKey.TryGetValue(key, out path);
        if (path == null) return null;
        string kind = Kind(path);
        if (kind == "moving") return c.BlurMoving ? Make(thumbPath, null, true, 0, "t") : null;
        if (kind != "image") return null;
        float[] boxes;
        if (!Checked(key, out boxes)) return c.BlurUnchecked ? Make(thumbPath, null, true, 0, "t") : null;
        var keep = Relevant(boxes, c);
        return keep.Count == 0 ? null : Make(thumbPath, keep, false, 0, "t" + key);
    }
    static List<float[]> Relevant(float[] b, Cfg c)
    {
        var res = new List<float[]>();
        for (int i = 0; i + 5 < b.Length; i += 6)
        {
            int cls = (int)b[i + 4];
            if (cls < 0 || cls > 2 || !c.Labels[cls] || b[i + 5] < c.Threshold) continue;
            res.Add(new[] { b[i], b[i + 1], b[i + 2], b[i + 3] });
        }
        return res;
    }
    static byte[] Make(string path, List<float[]> boxes, bool whole, int maxSide, string tag)
    {
        var c = Settings();
        string ck;
        try { var fi = new FileInfo(path); ck = tag + "|" + path + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks + "|" + maxSide + "|" + c.Ver + "|" + whole; } catch { return Placeholder(); }
        lock (cache) { byte[] hit; if (cache.TryGetValue(ck, out hit)) return hit; }
        byte[] outp;
        try
        {
            using (var s = BBVault.OpenRead(path))
            using (var ms0 = new MemoryStream())
            {
                s.CopyTo(ms0); ms0.Position = 0;
                using (var src0 = Image.FromStream(ms0))
                {
                    int w = src0.Width, h = src0.Height;
                    double scale = maxSide > 0 && Math.Max(w, h) > maxSide ? (double)maxSide / Math.Max(w, h) : 1;
                    int W = Math.Max(1, (int)(w * scale)), H = Math.Max(1, (int)(h * scale));
                    using (var src = new Bitmap(W, H, PixelFormat.Format24bppRgb))
                    {
                        using (var g = Graphics.FromImage(src)) { g.Clear(Color.White); g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(src0, 0, 0, W, H); }
                        using (var dst = (Bitmap)src.Clone())
                        {
                            using (var g = Graphics.FromImage(dst))
                            {
                                if (whole) Soften(g, src, new Rectangle(0, 0, W, H), Math.Max(W, H) / 14, true);
                                else foreach (var b in boxes) Cover(g, src, b, W, H, c);
                            }
                            using (var ms = new MemoryStream())
                            {
                                var enc = ImageCodecInfo.GetImageEncoders().First(x => x.FormatID == ImageFormat.Jpeg.Guid);
                                var ep = new EncoderParameters(1); ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 90L);
                                dst.Save(ms, enc, ep);
                                outp = ms.ToArray();
                            }
                        }
                    }
                }
            }
        }
        catch { outp = Placeholder(); }        // a picture type Windows can't read (WebP, AVIF): fully covered
        lock (cache)
        {
            if (!cache.ContainsKey(ck))
            {
                cache[ck] = outp; cacheOrder.Enqueue(ck); cacheBytes += outp.Length;
                while (cacheBytes > 96L * 1048576 && cacheOrder.Count > 0) { string old = cacheOrder.Dequeue(); byte[] ob; if (cache.TryGetValue(old, out ob)) { cacheBytes -= ob.Length; cache.Remove(old); } }
            }
        }
        return outp;
    }
    static void Cover(Graphics g, Bitmap src, float[] b, int W, int H, Cfg c)
    {
        double x1 = b[0] * W, y1 = b[1] * H, x2 = b[2] * W, y2 = b[3] * H;
        double pw = (x2 - x1) * c.Pad / 100.0, ph = (y2 - y1) * c.Pad / 100.0;
        int X1 = Math.Max(0, (int)Math.Floor(x1 - pw)), Y1 = Math.Max(0, (int)Math.Floor(y1 - ph));
        int X2 = Math.Min(W, (int)Math.Ceiling(x2 + pw)), Y2 = Math.Min(H, (int)Math.Ceiling(y2 + ph));
        if (X2 - X1 < 2 || Y2 - Y1 < 2) return;
        var r = new Rectangle(X1, Y1, X2 - X1, Y2 - Y1);
        if (c.Style == "bars") { using (var br = new SolidBrush(Color.Black)) g.FillRectangle(br, r); return; }
        int side = Math.Min(r.Width, r.Height);
        // block size from the spot and the picture's short side (a long comic strip doesn't get giant blocks)
        if (c.Style == "mosaic") Soften(g, src, r, Math.Max(6, Math.Min(Math.Max(side / 7, Math.Min(W, H) / 70), side / 3)), false);
        else Soften(g, src, r, Math.Max(5, side / 5), true);
    }
    // mosaic (big blocks) or blur (shrunk and smoothly enlarged twice)
    static void Soften(Graphics g, Bitmap src, Rectangle r, int factor, bool smooth)
    {
        factor = Math.Max(2, factor);
        int sw = Math.Max(1, r.Width / factor), sh = Math.Max(1, r.Height / factor);
        using (var small = new Bitmap(sw, sh, PixelFormat.Format24bppRgb))
        {
            using (var gs = Graphics.FromImage(small)) { gs.InterpolationMode = InterpolationMode.HighQualityBilinear; gs.PixelOffsetMode = PixelOffsetMode.HighQuality; gs.DrawImage(src, new Rectangle(0, 0, sw, sh), r, GraphicsUnit.Pixel); }
            var oldI = g.InterpolationMode; var oldP = g.PixelOffsetMode;
            g.InterpolationMode = smooth ? InterpolationMode.HighQualityBilinear : InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            if (smooth)
            {
                // blur: enlarge in two steps, so the blocks melt into a soft blur
                int mw = Math.Max(sw, r.Width / 3), mh = Math.Max(sh, r.Height / 3);
                using (var mid = new Bitmap(mw, mh, PixelFormat.Format24bppRgb))
                {
                    using (var gm = Graphics.FromImage(mid)) { gm.InterpolationMode = InterpolationMode.HighQualityBilinear; gm.PixelOffsetMode = PixelOffsetMode.Half; gm.DrawImage(small, new Rectangle(0, 0, mw, mh), new Rectangle(0, 0, sw, sh), GraphicsUnit.Pixel); }
                    g.DrawImage(mid, r, new Rectangle(0, 0, mw, mh), GraphicsUnit.Pixel);
                }
            }
            else g.DrawImage(small, r, new Rectangle(0, 0, sw, sh), GraphicsUnit.Pixel);
            g.InterpolationMode = oldI; g.PixelOffsetMode = oldP;
        }
    }
    static byte[] placeholder;
    static byte[] Placeholder()
    {
        if (placeholder != null) return placeholder;
        using (var b = new Bitmap(400, 400, PixelFormat.Format24bppRgb))
        {
            using (var g = Graphics.FromImage(b))
            {
                g.Clear(Color.FromArgb(40, 42, 54));
                using (var f = new Font("Segoe UI", 22, FontStyle.Bold)) using (var br = new SolidBrush(Color.FromArgb(200, 200, 210)))
                {
                    var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    g.DrawString("CENSORED", f, br, new RectangleF(0, 0, 400, 400), sf);
                }
            }
            using (var ms = new MemoryStream()) { b.Save(ms, ImageFormat.Jpeg); placeholder = ms.ToArray(); }
        }
        return placeholder;
    }

    // ---- routes: /api/censor/* (checking and setting up: only on the PC)
    static Dictionary<string, object> D(params object[] kv) { var d = new Dictionary<string, object>(); for (int i = 0; i + 1 < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1]; return d; }
    public static void Route(BBReq q, BBRes r)
    {
        if (!BBAddons.IsEnabled(Id)) { r.Json(404, "{}"); return; }
        bool post = q.Method == "POST";
        switch (q.Path)
        {
            case "/api/censor/status":
                {
                    int total, done = 0;
                    List<string> keys; lock (L) keys = imageKeys;
                    total = keys.Count;
                    bool locked = BBVault.Enabled && !BBVault.Unlocked;
                    if (!locked) lock (L) { LoadResults(); foreach (var k in keys) if (results.ContainsKey(k)) done++; }
                    var parts = Parts.Select(p => (object)D("name", p[3], "mb", p[2], "have", Have(p[0]))).ToList();
                    var models = Models.Select(kv => (object)D("id", kv.Key, "name", kv.Value[3], "mb", kv.Value[2], "have", Have(kv.Value[0]))).ToList();
                    r.Obj(D("ready", Ready, "active", Active, "busy", setupBusy, "msg", setupMsg, "total", total, "checked", done, "parts", parts, "models", models,
                            "model", ModelRel(), "folder", Dir, "local", q.Local));
                    return;
                }
            case "/api/censor/setup":
                {
                    if (!post || !q.Local) break;
                    if (setupBusy) { r.Obj(D("ok", true)); return; }
                    string which = BBJson.Str(q.BodyJson, "model");
                    setupBusy = true; setupMsg = "Starting...";
                    var t = new Thread(() => Setup(which)); t.IsBackground = true; t.Start();
                    r.Obj(D("ok", true));
                    return;
                }
            case "/api/censor/todo":
                {
                    if (!q.Local) break;
                    if (BBVault.Enabled && !BBVault.Unlocked) { r.Obj(D("keys", new List<object>())); return; }
                    var want = new List<object>();
                    int n; if (!int.TryParse(q.Query("n"), out n)) n = 6; n = Math.Max(1, Math.Min(30, n));
                    var first = (q.Query("first") ?? "").Split(',');
                    lock (L)
                    {
                        LoadResults();
                        foreach (var k in first) if (want.Count < n && k.Length > 0 && pathByKey.ContainsKey(k) && imageKeys.Contains(k) && !results.ContainsKey(k) && !want.Contains(k)) want.Add(k);
                        foreach (var k in imageKeys) { if (want.Count >= n) break; if (!results.ContainsKey(k) && !want.Contains(k)) want.Add(k); }
                    }
                    r.Obj(D("keys", want));
                    return;
                }
            case "/api/censor/raw":
                {
                    // the original picture, only for the detector on the PC, and only while it hasn't been checked
                    if (!q.Local) break;
                    string k = q.Query("k"); string path; lock (L) pathByKey.TryGetValue(k ?? "", out path);
                    float[] tmp;
                    if (path == null || Kind(path) != "image" || Checked(k, out tmp)) { r.Text(404, "not found"); return; }
                    string real = File.Exists(path) ? path : BBVault.Resolve(path);
                    if (!File.Exists(real)) { r.Text(404, "not found"); return; }
                    using (var s = BBVault.OpenRead(real)) using (var ms = new MemoryStream()) { s.CopyTo(ms); r.Bytes(200, "application/octet-stream", ms.ToArray(), "no-store"); }
                    return;
                }
            case "/api/censor/result":
                {
                    if (!post || !q.Local) break;
                    if (BBVault.Enabled && !BBVault.Unlocked) { r.Obj(D("ok", false)); return; }
                    var b = q.BodyJson;
                    string k = BBJson.Str(b, "k");
                    if (!Regex.IsMatch(k, @"^[A-Za-z0-9_\-]{1,90}$")) { r.Obj(D("ok", false)); return; }
                    var sb = new StringBuilder();
                    var vals = new List<float>();
                    foreach (var o in BBJson.List(b, "boxes").Take(60))
                    {
                        var arr = o as System.Collections.IEnumerable; if (arr == null) continue;
                        var v = new List<float>();
                        foreach (var x in arr) v.Add(Convert.ToSingle(x, CultureInfo.InvariantCulture));
                        if (v.Count != 6) continue;
                        for (int i = 0; i < 4; i++) v[i] = Math.Max(0, Math.Min(1, v[i]));
                        if (sb.Length > 0) sb.Append(';');
                        sb.Append(string.Join(",", v.Select((x, i) => i == 4 ? ((int)x).ToString(CultureInfo.InvariantCulture) : x.ToString("0.####", CultureInfo.InvariantCulture)).ToArray()));
                        vals.AddRange(v);
                    }
                    lock (L)
                    {
                        LoadResults();
                        if (!results.ContainsKey(k))
                        {
                            results[k] = vals.ToArray();
                            Directory.CreateDirectory(Dir);
                            try { BBVault.AppendLines(ResultsFile, new[] { k + "\t" + sb.ToString() + "\tok" }); } catch (Exception e) { BBLog.Write("Censor: could not save a result: " + e.Message); }
                        }
                    }
                    r.Obj(D("ok", true));
                    return;
                }
            case "/api/censor/forget":
                {
                    // check everything again (another detector, or after changing which pictures are covered)
                    if (!post || !q.Local) break;
                    lock (L) { results = new Dictionary<string, float[]>(StringComparer.OrdinalIgnoreCase); try { if (File.Exists(ResultsFile)) File.Delete(ResultsFile); } catch { } }
                    lock (cache) { cache.Clear(); cacheBytes = 0; cacheOrder.Clear(); }
                    r.Obj(D("ok", true));
                    return;
                }
        }
        r.Json(404, "{}");
    }
    // after locking (encryption): results are read again after the next sign-in
    public static void Forget() { lock (L) results = null; lock (cache) { cache.Clear(); cacheBytes = 0; cacheOrder.Clear(); } }
}
