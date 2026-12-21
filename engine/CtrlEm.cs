// BooruWare - CtrlEm addon: sends a post to someone on CtrlEm (ctrlem.com) as a popup, wallpaper, video overlay or live wallpaper.
// Uses CtrlEm's official API with the user's own API key (kept encrypted on this PC, never sent to the page or phones).
// Only works on the PC. The other person decides what arrives: CtrlEm only delivers it when they allow API commands,
// and only the commands they have switched on.
// Copyright (c) Badraccoon404
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

public static class BBCtrlEm
{
    public const string AddonId = "ctrlem";
    const string Api = "https://ctrlem.com/api/v1";
    static readonly Regex rxCode = new Regex("^[A-Za-z0-9]{3,12}$");
    static readonly HashSet<string> Commands = new HashSet<string> { "popupImage", "changeWallpaper", "videoOverlay", "liveWallpaper" };
    // CtrlEm allows 20 commands a minute
    const int PerMinute = 20;
    static readonly Queue<DateTime> sent = new Queue<DateTime>();
    static readonly object L = new object();

    static Dictionary<string, object> D(params object[] kv)
    {
        var d = new Dictionary<string, object>();
        for (int i = 0; i + 1 < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
        return d;
    }
    // ---- the API key: encrypted for this Windows user (DPAPI), in data\addons\ctrlem\api.key
    static string KeyFile() { return Path.Combine(BBAddons.UserDir(AddonId), "api.key"); }
    static byte[] Entropy() { return Encoding.UTF8.GetBytes("BooruWare ctrlem"); }
    static string GetKey()
    {
        try
        {
            string f = KeyFile(); if (!File.Exists(f)) return "";
            return Encoding.UTF8.GetString(System.Security.Cryptography.ProtectedData.Unprotect(File.ReadAllBytes(f), Entropy(), System.Security.Cryptography.DataProtectionScope.CurrentUser));
        }
        catch { return ""; }
    }
    static void SetKey(string key)
    {
        string f = KeyFile();
        Directory.CreateDirectory(Path.GetDirectoryName(f));
        if (string.IsNullOrEmpty(key)) { if (File.Exists(f)) File.Delete(f); return; }
        File.WriteAllBytes(f, System.Security.Cryptography.ProtectedData.Protect(Encoding.UTF8.GetBytes(key), Entropy(), System.Security.Cryptography.DataProtectionScope.CurrentUser));
    }

    // one call to CtrlEm: its status code and what it answered
    static int Call(string method, string path, string body, out string text)
    {
        string key = GetKey();
        if (key == "") { text = "{\"error\":\"No CtrlEm API key saved yet. Add it in the CtrlEm window.\"}"; return 401; }
        var req = (HttpWebRequest)WebRequest.Create(Api + path);
        req.Method = method;
        req.UserAgent = "BooruWare-CtrlEm/1.2";
        req.Accept = "application/json";
        req.Headers[HttpRequestHeader.Authorization] = "Bearer " + key;
        req.Timeout = 20000; req.ReadWriteTimeout = 20000;
        try
        {
            if (body != null)
            {
                req.ContentType = "application/json";
                byte[] b = Encoding.UTF8.GetBytes(body);
                using (var s = req.GetRequestStream()) s.Write(b, 0, b.Length);
            }
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) { text = sr.ReadToEnd(); return (int)resp.StatusCode; }
        }
        catch (WebException ex)
        {
            var resp = ex.Response as HttpWebResponse;
            if (resp == null) { text = "{\"error\":" + BBJson.Esc("Could not reach ctrlem.com: " + ex.Message) + "}"; return 502; }
            int code = (int)resp.StatusCode;
            try { using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) text = sr.ReadToEnd(); } catch { text = ""; }
            try { resp.Close(); } catch { }
            return code;
        }
    }
    // CtrlEm's own message, or a plain one for the usual problems
    static string Why(int code, string text)
    {
        string msg = "";
        try
        {
            var d = BBJson.Parse(text);
            msg = BBJson.Str(d, "error"); if (msg == "") msg = BBJson.Str(d, "message");
        }
        catch { }
        if (msg.Length > 300) msg = msg.Substring(0, 300);
        if (code == 401) return "CtrlEm didn't accept your API key" + (msg != "" ? " (" + msg + ")" : "") + ". Check it in the CtrlEm window.";
        if (code == 429) return "CtrlEm says that's too many commands for now. Wait a minute and try again.";
        if (msg != "") return msg;
        if (code == 403) return "Not allowed: they may not allow API commands, or not this one.";
        if (code == 404) return "That person wasn't found on CtrlEm (check the control code).";
        return "CtrlEm answered HTTP " + code + ".";
    }
    static string JsonOrNull(string t) { t = (t ?? "").Trim(); return t.Length > 0 && (t[0] == '{' || t[0] == '[') && BBJson.LooksValid(t) ? t : "null"; }

    // ---- routes (POST, PC only; BooruEngine checks that)
    public static void Route(BBReq q, BBRes r)
    {
        if (!BBAddons.IsEnabled(AddonId)) { r.Json(403, "{\"error\":\"The CtrlEm addon is switched off.\"}"); return; }
        if (q.Method != "POST") { r.Json(404, "{\"error\":\"not found\"}"); return; }
        var b = q.BodyJson;
        try
        {
            string text; int code;
            switch (q.Path)
            {
                case "/api/ctrlem/status": r.Obj(D("ok", true, "hasKey", GetKey() != "")); return;
                case "/api/ctrlem/key":
                    {
                        string k = BBJson.Str(b, "key").Trim();
                        if (k.Length > 0 && (k.Length > 200 || !Regex.IsMatch(k, @"^[A-Za-z0-9_\-\.]{10,200}$"))) { r.Obj(D("ok", false, "error", "That doesn't look like a CtrlEm API key.")); return; }
                        SetKey(k);
                        r.Obj(D("ok", true, "hasKey", k != ""));
                        return;
                    }
                case "/api/ctrlem/users":
                    code = Call("GET", "/users", null, out text);
                    if (code < 200 || code >= 300) { r.Obj(D("ok", false, "error", Why(code, text))); return; }
                    r.Json("{\"ok\":true,\"data\":" + JsonOrNull(text) + "}");
                    return;
                case "/api/ctrlem/user":
                    {
                        string c = BBJson.Str(b, "code").Trim().ToUpperInvariant();
                        if (!rxCode.IsMatch(c)) { r.Obj(D("ok", false, "error", "A control code is 3-12 letters and numbers.")); return; }
                        code = Call("GET", "/users/" + c, null, out text);
                        if (code < 200 || code >= 300) { r.Obj(D("ok", false, "error", Why(code, text))); return; }
                        string en; int ec = Call("GET", "/users/" + c + "/enabled-commands", null, out en);
                        r.Json("{\"ok\":true,\"user\":" + JsonOrNull(text) + ",\"enabled\":" + (ec >= 200 && ec < 300 ? JsonOrNull(en) : "null") + "}");
                        return;
                    }
                case "/api/ctrlem/send":
                    {
                        string c = BBJson.Str(b, "code").Trim().ToUpperInvariant(), cmd = BBJson.Str(b, "command"), url = BBJson.Str(b, "url").Trim();
                        if (!rxCode.IsMatch(c)) { r.Obj(D("ok", false, "error", "A control code is 3-12 letters and numbers.")); return; }
                        if (!Commands.Contains(cmd)) { r.Obj(D("ok", false, "error", "Unknown command.")); return; }
                        Uri u;
                        if (url.Length > 2000 || !Uri.TryCreate(url, UriKind.Absolute, out u) || (u.Scheme != "https" && u.Scheme != "http")) { r.Obj(D("ok", false, "error", "This post has no web link to send.")); return; }
                        lock (L)
                        {
                            while (sent.Count > 0 && (DateTime.UtcNow - sent.Peek()).TotalSeconds >= 60) sent.Dequeue();
                            if (sent.Count >= PerMinute)
                            {
                                int wait = (int)Math.Ceiling(60 - (DateTime.UtcNow - sent.Peek()).TotalSeconds);
                                r.Obj(D("ok", false, "error", "CtrlEm allows " + PerMinute + " commands a minute. Try again in " + Math.Max(1, wait) + " s."));
                                return;
                            }
                        }
                        var body = D("target", c, "command", cmd, "argument", url);
                        string dev = BBJson.Str(b, "device");
                        if (dev == "DESKTOP" || dev == "ANDROID") body["targetDevice"] = dev;
                        code = Call("POST", "/command", BBJson.Ser(body), out text);
                        if (code < 200 || code >= 300) { BBLog.Write("CtrlEm: sending " + cmd + " to " + c + " failed: HTTP " + code); r.Obj(D("ok", false, "error", Why(code, text))); return; }
                        lock (L) sent.Enqueue(DateTime.UtcNow);
                        r.Json("{\"ok\":true,\"answer\":" + JsonOrNull(text) + "}");
                        return;
                    }
            }
        }
        catch (Exception e) { r.Obj(D("ok", false, "error", e.Message)); return; }
        r.Json(404, "{\"error\":\"not found\"}");
    }
}
