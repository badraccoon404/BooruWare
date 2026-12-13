// BooruWare - Copyright (c) 2026 Badraccoon404 (badraccoon404@gmail.com). All rights reserved.
//
//  Encryption of the downloads ("Settings > Privacy").
//
//  One random master key locks everything. That key is stored twice in data\vault.json, each time locked
//  with something only the user has: their BooruWare password, and their recovery key. Without one of those
//  two, nothing can be read. The key itself is only ever kept in memory, after the user signs in.
//
//  Files are locked one by one with AES-256 (in counter mode, so a video can still be skipped through
//  without unlocking the whole file first) and get a scrambled name ("3fa9...c1.bwe"); the real name is
//  locked inside the file. Tag indexes and tag type lists are locked line by line, so new downloads can
//  still be added to them. Folders keep their names.
//
//  Written for the C# 5 compiler that Windows PowerShell uses (no ?. , no $"" strings, no out var).

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

public static class BBVault
{
    public static string VaultFile, DataDir;
    static readonly object L = new object();

    // what is stored in vault.json (all locked parts are "iv.ciphertext.tag" in base64)
    static string pwSalt = "", pwBlob = "", recSalt = "", recBlob = "", codeBlob = "";
    static int iter = 200000;
    public static bool Exists = false;       // a master key has been made (happens at the first sign-in with a password)
    public static bool Enabled = false;      // "Enable encryption" is ticked: new downloads are locked, and a password is needed after every start
    public static bool Seen = true;          // the user has been shown the recovery key

    static byte[] key = null, kContent, kNames, kLines, kCodeEnc, kCodeMac;
    public static bool Unlocked { get { return key != null; } }

    // ------------------------------------------------------------------ vault.json
    public static void Load(string dataDir)
    {
        DataDir = dataDir;
        VaultFile = Path.Combine(dataDir, "vault.json");
        if (!System.IO.File.Exists(VaultFile)) return;
        try
        {
            var d = BBJson.Parse(System.IO.File.ReadAllText(VaultFile, Encoding.UTF8));
            pwSalt = BBJson.Str(d, "salt"); pwBlob = BBJson.Str(d, "pw");
            recSalt = BBJson.Str(d, "rsalt"); recBlob = BBJson.Str(d, "rec"); codeBlob = BBJson.Str(d, "code");
            int i; if (int.TryParse(BBJson.Str(d, "iterations"), out i) && i >= 10000) iter = i;
            Enabled = BBJson.Bool(d, "enabled");
            Seen = !d.ContainsKey("seen") || BBJson.Bool(d, "seen");
            Exists = pwBlob.Length > 0 && recBlob.Length > 0;
        }
        catch (Exception e) { BBLog.Write("Could not read vault.json: " + e.Message); }
    }

    static void Save()
    {
        lock (L)
        {
            var d = new Dictionary<string, object>();
            d["v"] = 1; d["enabled"] = Enabled; d["seen"] = Seen; d["iterations"] = iter;
            d["salt"] = pwSalt; d["pw"] = pwBlob; d["rsalt"] = recSalt; d["rec"] = recBlob; d["code"] = codeBlob;
            string tmp = VaultFile + ".tmp";
            System.IO.File.WriteAllText(tmp, BBJson.Ser(d), new UTF8Encoding(false));
            if (System.IO.File.Exists(VaultFile))
            {
                System.IO.File.Copy(VaultFile, VaultFile + ".bak", true);       // a spare copy: losing vault.json would lose everything
                System.IO.File.Delete(VaultFile);
            }
            System.IO.File.Move(tmp, VaultFile);
        }
    }

    // ------------------------------------------------------------------ small helpers
    static byte[] Random(int n) { var b = new byte[n]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return b; }
    static byte[] Hmac(byte[] k, byte[] data) { using (var h = new HMACSHA256(k)) return h.ComputeHash(data); }
    static byte[] Sub(string purpose) { return Hmac(key, Encoding.UTF8.GetBytes("booruware/" + purpose)); }
    static bool Same(byte[] a, byte[] b)
    {
        if (a == null || b == null || a.Length != b.Length) return false;
        int diff = 0; for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
        return diff == 0;
    }
    static byte[] Derive(string secret, string saltB64)
    {
        return BBPbkdf2.Derive(secret, Convert.FromBase64String(saltB64), iter, 64);
    }

    // locks a small piece of data (the master key, the recovery key) with AES-256-CBC + HMAC-SHA256
    static string Seal(byte[] data, byte[] k64)
    {
        byte[] ek = new byte[32], mk = new byte[32];
        Buffer.BlockCopy(k64, 0, ek, 0, 32); Buffer.BlockCopy(k64, 32, mk, 0, 32);
        byte[] iv = Random(16), ct;
        using (var aes = Aes.Create())
        {
            aes.Key = ek; aes.IV = iv; aes.Mode = CipherMode.CBC; aes.Padding = PaddingMode.PKCS7;
            using (var enc = aes.CreateEncryptor()) ct = enc.TransformFinalBlock(data, 0, data.Length);
        }
        byte[] both = new byte[iv.Length + ct.Length];
        Buffer.BlockCopy(iv, 0, both, 0, iv.Length); Buffer.BlockCopy(ct, 0, both, iv.Length, ct.Length);
        byte[] tag = Hmac(mk, both);
        return Convert.ToBase64String(iv) + "." + Convert.ToBase64String(ct) + "." + Convert.ToBase64String(tag);
    }
    static byte[] Unseal(string blob, byte[] k64)
    {
        try
        {
            string[] parts = blob.Split('.');
            if (parts.Length != 3) return null;
            byte[] iv = Convert.FromBase64String(parts[0]), ct = Convert.FromBase64String(parts[1]), tag = Convert.FromBase64String(parts[2]);
            byte[] ek = new byte[32], mk = new byte[32];
            Buffer.BlockCopy(k64, 0, ek, 0, 32); Buffer.BlockCopy(k64, 32, mk, 0, 32);
            byte[] both = new byte[iv.Length + ct.Length];
            Buffer.BlockCopy(iv, 0, both, 0, iv.Length); Buffer.BlockCopy(ct, 0, both, iv.Length, ct.Length);
            if (!Same(Hmac(mk, both), tag)) return null;         // wrong password / recovery key
            using (var aes = Aes.Create())
            {
                aes.Key = ek; aes.IV = iv; aes.Mode = CipherMode.CBC; aes.Padding = PaddingMode.PKCS7;
                using (var dec = aes.CreateDecryptor()) return dec.TransformFinalBlock(ct, 0, ct.Length);
            }
        }
        catch { return null; }
    }

    static void SetKey(byte[] k)
    {
        lock (L)
        {
            key = k;
            lock (nameCache) savedNames = null;
            kContent = Sub("content"); kNames = Sub("names"); kLines = Sub("lines");
            kCodeEnc = Sub("code-enc"); kCodeMac = Sub("code-mac");
        }
    }
    static byte[] CodeKey64()
    {
        byte[] k = new byte[64];
        Buffer.BlockCopy(kCodeEnc, 0, k, 0, 32); Buffer.BlockCopy(kCodeMac, 0, k, 32, 32);
        return k;
    }

    // ------------------------------------------------------------------ recovery key: 24 letters/digits in groups of 4
    const string CodeChars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";       // no 0/O and 1/I, so it can't be misread
    static string NewCode()
    {
        byte[] r = Random(24);
        var sb = new StringBuilder();
        for (int i = 0; i < 24; i++)
        {
            if (i > 0 && i % 4 == 0) sb.Append('-');
            sb.Append(CodeChars[r[i] % 32]);
        }
        return sb.ToString();
    }
    public static string NormalizeCode(string code)
    {
        var sb = new StringBuilder();
        foreach (char c0 in (code ?? "").ToUpperInvariant())
        {
            char c = c0 == 'O' ? '0' : c0 == 'I' ? '1' : c0;
            if (CodeChars.IndexOf(c) >= 0) sb.Append(c);
        }
        string s = sb.ToString();
        if (s.Length != 24) return null;
        var g = new StringBuilder();
        for (int i = 0; i < 24; i++) { if (i > 0 && i % 4 == 0) g.Append('-'); g.Append(s[i]); }
        return g.ToString();
    }
    static void WrapRecovery(string code)
    {
        recSalt = Convert.ToBase64String(Random(16));
        recBlob = Seal(key, Derive(code, recSalt));
        codeBlob = Seal(Encoding.UTF8.GetBytes(code), CodeKey64());
    }

    // ------------------------------------------------------------------ making, opening and changing the vault
    // the first sign-in with a password makes the master key and a recovery key (shown to the user once)
    public static void Create(string pw)
    {
        lock (L)
        {
            SetKey(Random(32));
            pwSalt = Convert.ToBase64String(Random(16));
            pwBlob = Seal(key, Derive(pw, pwSalt));
            WrapRecovery(NewCode());
            Exists = true; Seen = false; Enabled = false;
            Save();
        }
        BBLog.Write("Recovery key made");
    }
    public static bool UnlockWithPassword(string pw)
    {
        if (!Exists || string.IsNullOrEmpty(pw)) return false;
        if (Unlocked) return true;
        byte[] k = Unseal(pwBlob, Derive(pw, pwSalt));
        if (k == null || k.Length != 32) return false;
        SetKey(k);
        return true;
    }
    public static bool UnlockWithRecovery(string code)
    {
        code = NormalizeCode(code);
        if (!Exists || code == null) return false;
        byte[] k = Unseal(recBlob, Derive(code, recSalt));
        if (k == null || k.Length != 32) return false;
        if (Unlocked && !Same(k, key)) return false;
        SetKey(k);
        return true;
    }
    // a new password: the master key is locked again with it (the files themselves don't change)
    public static void Rewrap(string pw)
    {
        lock (L)
        {
            if (!Unlocked) return;
            pwSalt = Convert.ToBase64String(Random(16));
            pwBlob = Seal(key, Derive(pw, pwSalt));
            Save();
        }
    }
    public static string RecoveryCode()
    {
        if (!Unlocked) return "";
        byte[] b = Unseal(codeBlob, CodeKey64());
        return b == null ? "" : Encoding.UTF8.GetString(b);
    }
    public static string NewRecovery()
    {
        lock (L)
        {
            if (!Unlocked) return "";
            string code = NewCode();
            WrapRecovery(code);
            Seen = false;
            Save();
            BBLog.Write("New recovery key made");
            return code;
        }
    }
    // "Lock now" on the PC: the key is forgotten until someone signs in with the password again
    public static bool Lock()
    {
        if (JobRunning || BBFetch.Running) return false;
        lock (L) { key = null; kContent = kNames = kLines = kCodeEnc = kCodeMac = null; }
        lock (nameCache) { nameCache.Clear(); savedNames = null; }
        BBLog.Write("Encryption key locked");
        return true;
    }
    public static void MarkSeen() { lock (L) { Seen = true; Save(); } }
    public static void SetEnabled(bool on) { lock (L) { Enabled = on; Save(); } BBLog.Write("Encryption " + (on ? "switched on" : "switched off")); }
    // vault.json was lost or doesn't fit the password any more, and nothing is locked: start over with a new key
    public static void Reset(string pw) { lock (L) { key = null; } Create(pw); }

    // ------------------------------------------------------------------ locked files: "BWE1" + nonce(16) + name length(2) + locked name + locked content
    static readonly byte[] Magic = Encoding.ASCII.GetBytes("BWE1");
    public const string Ext = ".bwe";
    public static bool IsEnc(string path) { return path != null && path.EndsWith(Ext, StringComparison.OrdinalIgnoreCase); }

    // the scrambled name a file gets on disk (always the same for the same name, so it can be found again)
    public static string DiskName(string plainName)
    {
        byte[] h = Hmac(kNames, Encoding.UTF8.GetBytes((plainName ?? "").ToLowerInvariant()));
        var sb = new StringBuilder();
        for (int i = 0; i < 16; i++) sb.Append(h[i].ToString("x2"));
        return sb.ToString() + Ext;
    }
    // tag type lists stay line-by-line (so new tags can be added) but get a scrambled name too
    public const string LinesExt = ".bwl";
    public static string LinesName(string plainName)
    {
        string dn = DiskName(plainName);
        return dn.Substring(0, dn.Length - Ext.Length) + LinesExt;
    }
    // the tag type list of a site: the scrambled one if it exists (or when new ones should be scrambled)
    public static string TypeFile(string typeDir, string site)
    {
        string plain = Path.Combine(typeDir, site + ".tsv");
        if (!Unlocked) return plain;
        string enc = Path.Combine(typeDir, LinesName(site + ".tsv"));
        if (System.IO.File.Exists(enc)) return enc;
        if (Enabled && !System.IO.File.Exists(plain)) return enc;
        return plain;
    }
    // the site a scrambled tag type list belongs to (null if it isn't one of the known sites)
    public static string TypeSite(string bwlPath)
    {
        if (!Unlocked) return null;
        string fn = Path.GetFileName(bwlPath);
        foreach (var site in BFCore.Sites.Keys)
            if (string.Equals(LinesName(site + ".tsv"), fn, StringComparison.OrdinalIgnoreCase)) return site;
        return null;
    }

    // where a file really is: under its own name, or (locked) under its scrambled name
    public static string Resolve(string plainFull)
    {
        if (System.IO.File.Exists(plainFull) || !Unlocked) return plainFull;
        try
        {
            string enc = Path.Combine(Path.GetDirectoryName(plainFull), DiskName(Path.GetFileName(plainFull)));
            if (System.IO.File.Exists(enc)) return enc;
        }
        catch { }
        return plainFull;
    }
    public static bool Exists2(string plainFull) { return System.IO.File.Exists(Resolve(plainFull)); }

    // the real name of a locked file (remembered, so a library scan only reads each file's first bytes once)
    static readonly Dictionary<string, string> nameCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    public static string HeaderName(string encPath)
    {
        if (!Unlocked) return null;
        string fn = Path.GetFileName(encPath);
        try
        {
            lock (nameCache)
            {
                // known from an earlier start (checked: the real name must give exactly this scrambled name)
                if (savedNames == null) LoadSavedNames();
                string sn;
                if (savedNames.TryGetValue(fn, out sn) && string.Equals(DiskName(sn), fn, StringComparison.OrdinalIgnoreCase)) return sn;
            }
        }
        catch { }
        string ck;
        try { var fi = new FileInfo(encPath); ck = encPath + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks; } catch { return null; }
        lock (nameCache) { string n; if (nameCache.TryGetValue(ck, out n)) return n; }
        try
        {
            using (var fs = new FileStream(encPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                byte[] head = new byte[22];
                if (ReadFull(fs, head, 22) < 22) return null;
                for (int i = 0; i < 4; i++) if (head[i] != Magic[i]) return null;
                byte[] nonce = new byte[16]; Buffer.BlockCopy(head, 4, nonce, 0, 16);
                int nl = head[20] | (head[21] << 8);
                if (nl <= 0 || nl > 4096) return null;
                byte[] nb = new byte[nl];
                if (ReadFull(fs, nb, nl) < nl) return null;
                using (var c = new BBCtr(kNames, nonce)) c.Xor(nb, 0, nl, 0);
                string name = Encoding.UTF8.GetString(nb);
                if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;     // not made with this key
                lock (nameCache)
                {
                    if (nameCache.Count > 200000) nameCache.Clear();
                    nameCache[ck] = name;
                    if (savedNames != null && string.Equals(DiskName(name), fn, StringComparison.OrdinalIgnoreCase)) { savedNames[fn] = name; savedDirty = true; }
                }
                return name;
            }
        }
        catch { return null; }
    }

    // The real names of locked files, kept between starts in data\cache\names.bwn (itself locked), so the first
    // library scan after starting BooruWare doesn't have to open every single file to read its name.
    public static string NameCacheFile;
    static Dictionary<string, string> savedNames;      // scrambled file name -> real name
    static bool savedDirty;
    static void LoadSavedNames()          // (called inside lock (nameCache))
    {
        savedNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        savedDirty = false;
        try
        {
            if (NameCacheFile == null || !System.IO.File.Exists(NameCacheFile)) return;
            string t = DecodeText(System.IO.File.ReadAllText(NameCacheFile, Encoding.UTF8).Trim());
            if (t == null) return;
            foreach (var line in t.Split('\n'))
            {
                int tab = line.IndexOf('\t');
                if (tab > 0 && tab < line.Length - 1) savedNames[line.Substring(0, tab)] = line.Substring(tab + 1);
            }
        }
        catch { }
    }
    // after a library scan: keeps the names learned (only the ones still on disk)
    public static void SaveNames(HashSet<string> stillThere)
    {
        string body;
        lock (nameCache)
        {
            if (savedNames == null || !Unlocked || !Enabled || NameCacheFile == null) return;
            if (stillThere != null)
            {
                var gone = new List<string>();
                foreach (var k in savedNames.Keys) if (!stillThere.Contains(k)) gone.Add(k);
                foreach (var k in gone) savedNames.Remove(k);
                if (gone.Count > 0) savedDirty = true;
            }
            if (!savedDirty) return;
            var sb = new StringBuilder(savedNames.Count * 64);
            foreach (var kv in savedNames) sb.Append(kv.Key).Append('\t').Append(kv.Value).Append('\n');
            body = EncodeText(sb.ToString());
            savedDirty = false;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(NameCacheFile));
            string tmp = NameCacheFile + ".tmp";
            System.IO.File.WriteAllText(tmp, body, new UTF8Encoding(false));
            if (System.IO.File.Exists(NameCacheFile)) System.IO.File.Delete(NameCacheFile);
            System.IO.File.Move(tmp, NameCacheFile);
        }
        catch { }
    }
    public static string PlainName(string path) { return IsEnc(path) ? (HeaderName(path) ?? Path.GetFileName(path)) : Path.GetFileName(path); }

    static int ReadFull(Stream s, byte[] b, int n)
    {
        int got = 0;
        while (got < n) { int r = s.Read(b, got, n - got); if (r <= 0) break; got += r; }
        return got;
    }

    // reading any file: locked ones are unlocked on the fly (and can still be read from any position)
    public static Stream OpenRead(string path)
    {
        if (IsEnc(path)) return new BBDecStream(path, kContent);
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    }
    public static byte[] ReadAllBytes(string path)
    {
        using (var s = OpenRead(path))
        using (var ms = new MemoryStream()) { s.CopyTo(ms); return ms.ToArray(); }
    }

    // writes a locked file; it only replaces "dest" once it is complete (a crash never leaves half a file)
    public static void WriteLocked(Stream src, string dest, string plainName)
    {
        if (!Unlocked) throw new InvalidOperationException("locked");
        byte[] nonce = Random(16);
        byte[] nb = Encoding.UTF8.GetBytes(plainName);
        using (var c = new BBCtr(kNames, nonce)) c.Xor(nb, 0, nb.Length, 0);
        string tmp = dest + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
        try
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
            using (var c = new BBCtr(kContent, nonce))
            {
                fs.Write(Magic, 0, 4);
                fs.Write(nonce, 0, 16);
                fs.WriteByte((byte)(nb.Length & 0xff)); fs.WriteByte((byte)(nb.Length >> 8));
                fs.Write(nb, 0, nb.Length);
                byte[] buf = new byte[1 << 16];
                long pos = 0; int n;
                while ((n = src.Read(buf, 0, buf.Length)) > 0)
                {
                    c.Xor(buf, 0, n, pos);
                    fs.Write(buf, 0, n);
                    pos += n;
                }
                fs.Flush(true);
            }
            if (System.IO.File.Exists(dest)) System.IO.File.Delete(dest);
            System.IO.File.Move(tmp, dest);
        }
        catch { try { if (System.IO.File.Exists(tmp)) System.IO.File.Delete(tmp); } catch { } throw; }
    }
    public static void WriteLockedBytes(byte[] data, string dest, string plainName)
    {
        using (var ms = new MemoryStream(data, false)) WriteLocked(ms, dest, plainName);
    }

    // locks a file in its folder (under its scrambled name) and removes the readable original
    public static string LockFile(string plainPath)
    {
        string name = Path.GetFileName(plainPath);
        string dest = Path.Combine(Path.GetDirectoryName(plainPath), DiskName(name));
        using (var src = new FileStream(plainPath, FileMode.Open, FileAccess.Read, FileShare.Read)) WriteLocked(src, dest, name);
        System.IO.File.Delete(plainPath);
        return dest;
    }
    // unlocks a file back to its real name and removes the locked copy
    public static string UnlockFile(string encPath)
    {
        string name = HeaderName(encPath);
        if (name == null) throw new IOException("this file can't be unlocked with this key");
        string dest = Path.Combine(Path.GetDirectoryName(encPath), name);
        string tmp = dest + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
        try
        {
            using (var src = OpenRead(encPath))
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16)) { src.CopyTo(fs, 1 << 16); fs.Flush(true); }
            if (System.IO.File.Exists(dest)) System.IO.File.Delete(dest);
            System.IO.File.Move(tmp, dest);
        }
        catch { try { if (System.IO.File.Exists(tmp)) System.IO.File.Delete(tmp); } catch { } throw; }
        System.IO.File.Delete(encPath);
        return dest;
    }

    // ------------------------------------------------------------------ locked lines (tag index, tag types) and locked text files
    const string LinePrefix = "BWE1:";
    public static string EncodeText(string text)
    {
        byte[] nonce = Random(8);
        byte[] b = Encoding.UTF8.GetBytes(text);
        byte[] n16 = new byte[16]; Buffer.BlockCopy(nonce, 0, n16, 0, 8);
        using (var c = new BBCtr(kLines, n16)) c.Xor(b, 0, b.Length, 0);
        byte[] all = new byte[8 + b.Length];
        Buffer.BlockCopy(nonce, 0, all, 0, 8); Buffer.BlockCopy(b, 0, all, 8, b.Length);
        return LinePrefix + Convert.ToBase64String(all);
    }
    // a plain line comes back as it is; a locked one is unlocked (null if it can't be, e.g. not signed in yet)
    public static string DecodeText(string line)
    {
        if (line == null || !line.StartsWith(LinePrefix, StringComparison.Ordinal)) return line;
        if (!Unlocked) return null;
        try
        {
            byte[] all = Convert.FromBase64String(line.Substring(LinePrefix.Length).Trim());
            if (all.Length < 8) return null;
            byte[] n16 = new byte[16]; Buffer.BlockCopy(all, 0, n16, 0, 8);
            int len = all.Length - 8;
            using (var c = new BBCtr(kLines, n16)) c.Xor(all, 8, len, 0);
            return Encoding.UTF8.GetString(all, 8, len);
        }
        catch { return null; }
    }
    public static bool IsEncodedText(string text) { return text != null && text.StartsWith(LinePrefix, StringComparison.Ordinal); }

    // a text/lines file read as plain lines (locked lines unlocked; lines that can't be unlocked are left out)
    public static List<string> ReadLines(string path)
    {
        var list = new List<string>();
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var sr = new StreamReader(fs, Encoding.UTF8))
        {
            string l;
            while ((l = sr.ReadLine()) != null) { string d = DecodeText(l); if (d != null) list.Add(d); }
        }
        return list;
    }
    // adds lines to an index / tag type list: locked when encryption is on
    public static void AppendLines(string path, IEnumerable<string> lines)
    {
        var sb = new StringBuilder();
        foreach (var l in lines)
        {
            if (l == null) continue;
            string t = l.TrimEnd('\r', '\n');
            if (t.Length == 0) continue;
            sb.Append(Enabled && Unlocked ? EncodeText(t) : t).Append('\n');
        }
        if (sb.Length > 0) System.IO.File.AppendAllText(path, sb.ToString(), new UTF8Encoding(false));
    }
    // rewrites a whole lines file, locked or plain
    public static void RewriteLines(string path, bool locked)
    {
        var lines = new List<string>();
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var sr = new StreamReader(fs, Encoding.UTF8))
        {
            string l;
            while ((l = sr.ReadLine()) != null)
            {
                if (l.Trim().Length == 0) continue;
                string d = DecodeText(l);
                if (d == null) throw new IOException("a line can't be unlocked with this key");
                lines.Add(locked ? EncodeText(d) : d);
            }
        }
        string tmp = path + ".tmp";
        System.IO.File.WriteAllText(tmp, lines.Count == 0 ? "" : string.Join("\n", lines.ToArray()) + "\n", new UTF8Encoding(false));
        if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
        System.IO.File.Move(tmp, path);
    }
    // whole small files (library.json, the unticked-posts list): one locked line, or plain text
    public static string ReadText(string path)
    {
        string t = System.IO.File.ReadAllText(path, Encoding.UTF8);
        return IsEncodedText(t.Trim()) ? DecodeText(t.Trim()) : t;
    }
    public static void WriteText(string path, string text)
    {
        string body = Enabled && Unlocked ? EncodeText(text) : text;
        string tmp = path + ".tmp";
        System.IO.File.WriteAllText(tmp, body, new UTF8Encoding(false));
        if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
        System.IO.File.Move(tmp, path);
    }
    // a whole text file that may be locked or not (false = it's locked and we're not signed in)
    public static bool CanRead(string path)
    {
        try { using (var sr = new StreamReader(path, Encoding.UTF8)) { char[] c = new char[5]; int n = sr.Read(c, 0, 5); return n < 5 || new string(c) != LinePrefix || Unlocked; } }
        catch { return true; }
    }

    // ------------------------------------------------------------------ locking or unlocking everything (in the background)
    public static volatile bool JobRunning = false, StopAsked = false;
    public static volatile string JobKind = "", JobMsg = "";
    public static int JobDone = 0, JobTotal = 0, JobErrors = 0;
    public static string ThumbsDir, PreviewsDir, FetchCacheDir;
    public static string[] UserTextFiles = new string[0];          // library.json and friends

    static readonly HashSet<string> SkipDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "_BooruBrowser", "_BooruWare", "System Volume Information" };

    class Work { public string Path; public string Kind; }

    static void Collect(string dir, int depth, bool locking, List<Work> list)
    {
        if (depth > 10) return;
        string[] files;
        try { files = Directory.GetFiles(dir); } catch { return; }
        string name = Path.GetFileName(dir.TrimEnd('\\'));
        bool tagDir = string.Equals(name, "image tags", StringComparison.OrdinalIgnoreCase);
        bool typeDir = string.Equals(name, "_BooruFetch_tag_types", StringComparison.OrdinalIgnoreCase);
        foreach (var f in files)
        {
            string fn = Path.GetFileName(f);
            if (fn.StartsWith(".bw_")) continue;                                   // a download in progress
            string ext = Path.GetExtension(f);
            if (typeDir)
            {
                if (ext.Equals(".tsv", StringComparison.OrdinalIgnoreCase) || ext.Equals(LinesExt, StringComparison.OrdinalIgnoreCase)) list.Add(new Work { Path = f, Kind = "tsv" });
                continue;
            }
            if (tagDir)
            {
                if (fn.Equals("_BooruFetch_index.jsonl", StringComparison.OrdinalIgnoreCase)) list.Add(new Work { Path = f, Kind = "lines" });
                else if (locking && ext.Equals(".txt", StringComparison.OrdinalIgnoreCase)) list.Add(new Work { Path = f, Kind = "file" });
                else if (!locking && IsEnc(f)) list.Add(new Work { Path = f, Kind = "file" });
                continue;
            }
            if (locking && BBLibrary.MediaExts.Contains(ext)) list.Add(new Work { Path = f, Kind = "file" });
            else if (!locking && IsEnc(f)) list.Add(new Work { Path = f, Kind = "file" });
        }
        string[] subs;
        try { subs = Directory.GetDirectories(dir); } catch { return; }
        foreach (var s in subs)
        {
            string nm = Path.GetFileName(s);
            if (SkipDirs.Contains(nm) || nm.StartsWith("$")) continue;
            try { if ((System.IO.File.GetAttributes(s) & (FileAttributes.System | FileAttributes.ReparsePoint)) != 0) continue; } catch { continue; }
            Collect(s, depth + 1, locking, list);
        }
    }
    static void CollectThumbs(string dir, bool locking, List<Work> list)
    {
        if (dir == null || !Directory.Exists(dir)) return;
        foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
        {
            if (locking && f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)) list.Add(new Work { Path = f, Kind = "file" });
            else if (!locking && IsEnc(f)) list.Add(new Work { Path = f, Kind = "file" });
        }
    }
    static void Wipe(string dir)
    {
        if (dir == null || !Directory.Exists(dir)) return;
        foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) { try { System.IO.File.Delete(f); } catch { } }
    }

    // locking = true: lock everything; false: unlock everything (and switch encryption off when done)
    public static bool StartJob(bool locking, out string error)
    {
        error = "";
        if (!Unlocked) { error = "Sign in with your password first."; return false; }
        if (JobRunning) { error = "Busy: wait until the current run has finished."; return false; }
        if (BBFetch.Running) { error = "A download is running. Wait until it has finished (or stop it) first."; return false; }
        JobRunning = true; StopAsked = false; JobKind = locking ? "encrypt" : "decrypt"; JobDone = 0; JobTotal = 0; JobErrors = 0;
        JobMsg = "Looking for files...";
        var t = new Thread(() => RunJob(locking));
        t.IsBackground = true; t.Priority = ThreadPriority.BelowNormal; t.Name = "vault";
        t.Start();
        return true;
    }

    static void RunJob(bool locking)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            BBLog.Write(locking ? "Encrypting the downloads..." : "Decrypting the downloads...");
            var list = new List<Work>();
            foreach (var root in BBSettings.Roots) if (Directory.Exists(root)) Collect(root, 0, locking, list);
            CollectThumbs(ThumbsDir, locking, list);
            foreach (var f in UserTextFiles) if (System.IO.File.Exists(f)) list.Add(new Work { Path = f, Kind = "text" });
            JobTotal = list.Count;
            // previews and the download page's preview pictures are only copies: they are simply removed (made again when needed)
            Wipe(PreviewsDir); Wipe(FetchCacheDir);
            bool paused = false;
            foreach (var w in list)
            {
                if (StopAsked) { paused = true; break; }
                JobMsg = (locking ? "Encrypting " : "Decrypting ") + (JobDone + 1) + " of " + JobTotal;
                try
                {
                    if (w.Kind == "file") { if (locking) LockFile(w.Path); else UnlockFile(w.Path); }
                    else if (w.Kind == "lines") RewriteLines(w.Path, locking);
                    else if (w.Kind == "tsv")
                    {
                        RewriteLines(w.Path, locking);
                        string dir = Path.GetDirectoryName(w.Path), fn = Path.GetFileName(w.Path);
                        string to = null;
                        if (locking && fn.EndsWith(".tsv", StringComparison.OrdinalIgnoreCase)) to = Path.Combine(dir, LinesName(fn));
                        else if (!locking && fn.EndsWith(LinesExt, StringComparison.OrdinalIgnoreCase))
                        {
                            string site = TypeSite(w.Path);
                            to = Path.Combine(dir, (site ?? Path.GetFileNameWithoutExtension(fn)) + ".tsv");
                        }
                        if (to != null && !string.Equals(to, w.Path, StringComparison.OrdinalIgnoreCase))
                        {
                            // both names exist (new tags were added meanwhile): the lines are put together
                            if (System.IO.File.Exists(to)) { System.IO.File.AppendAllText(to, System.IO.File.ReadAllText(w.Path, Encoding.UTF8), new UTF8Encoding(false)); System.IO.File.Delete(w.Path); }
                            else System.IO.File.Move(w.Path, to);
                        }
                    }
                    else if (w.Kind == "text")
                    {
                        string t = ReadText(w.Path);
                        if (t == null) throw new IOException("can't be unlocked with this key");
                        string tmp = w.Path + ".tmp";
                        System.IO.File.WriteAllText(tmp, locking ? EncodeText(t) : t, new UTF8Encoding(false));
                        System.IO.File.Delete(w.Path); System.IO.File.Move(tmp, w.Path);
                    }
                }
                catch (Exception e) { Interlocked.Increment(ref JobErrors); BBLog.Write((locking ? "Could not encrypt " : "Could not decrypt ") + w.Path + ": " + e.Message); }
                Interlocked.Increment(ref JobDone);
            }
            if (paused)
            {
                JobMsg = "Paused after " + JobDone + " of " + JobTotal + " files. Press " + (locking ? "Encrypt existing downloads" : "Decrypt all downloads") + " to go on where it stopped.";
                BBLog.Write(JobMsg);
                return;
            }
            if (!locking && JobErrors == 0) SetEnabled(false);
            JobMsg = (locking ? "Encrypted " : "Decrypted ") + (JobDone - JobErrors) + " files" + (JobErrors > 0 ? " (" + JobErrors + " could not be done, see data\\log.txt)" : "") + ".";
            BBLog.Write(JobMsg + " " + sw.Elapsed.TotalSeconds.ToString("0") + " s");
        }
        catch (Exception e) { JobMsg = "Stopped: " + e.Message; BBLog.Write("Vault job failed: " + e); }
        finally
        {
            JobRunning = false;
            try { BBLibrary.Build(); } catch { }
        }
    }
}

// AES-256 in counter mode: any part of a file can be locked/unlocked on its own (needed to skip through videos)
public class BBCtr : IDisposable
{
    readonly Aes aes;
    readonly ICryptoTransform ecb;
    readonly byte[] prefix = new byte[8];

    public BBCtr(byte[] key, byte[] nonce)
    {
        aes = Aes.Create();
        aes.Mode = CipherMode.ECB; aes.Padding = PaddingMode.None; aes.Key = key;
        ecb = aes.CreateEncryptor();
        Buffer.BlockCopy(nonce, 0, prefix, 0, 8);
    }

    // XORs the key stream for the bytes at file position "pos" over buf[off..off+len)
    public void Xor(byte[] buf, int off, int len, long pos)
    {
        if (len <= 0) return;
        long block = pos / 16;
        int skip = (int)(pos % 16);
        int blocks = (skip + len + 15) / 16;
        byte[] ctr = new byte[blocks * 16], ks = new byte[blocks * 16];
        for (int i = 0; i < blocks; i++)
        {
            int o = i * 16;
            Buffer.BlockCopy(prefix, 0, ctr, o, 8);
            long n = block + i;
            for (int j = 7; j >= 0; j--) { ctr[o + 8 + j] = (byte)(n & 0xff); n >>= 8; }
        }
        ecb.TransformBlock(ctr, 0, ctr.Length, ks, 0);
        for (int i = 0; i < len; i++) buf[off + i] ^= ks[skip + i];
    }

    public void Dispose() { ecb.Dispose(); aes.Dispose(); }
}

// a locked file read as if it were the original (seekable, so videos can be skipped through)
public class BBDecStream : Stream
{
    readonly FileStream fs;
    readonly BBCtr ctr;
    readonly long start, len;
    long pos = 0;

    public BBDecStream(string path, byte[] contentKey)
    {
        if (contentKey == null) throw new IOException("BooruWare is locked: sign in first");
        fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
        byte[] head = new byte[22];
        int got = 0;
        while (got < 22) { int r = fs.Read(head, got, 22 - got); if (r <= 0) break; got += r; }
        if (got < 22 || head[0] != 'B' || head[1] != 'W' || head[2] != 'E' || head[3] != '1') { fs.Dispose(); throw new IOException("not a BooruWare locked file"); }
        byte[] nonce = new byte[16]; Buffer.BlockCopy(head, 4, nonce, 0, 16);
        int nl = head[20] | (head[21] << 8);
        start = 22 + nl;
        len = Math.Max(0, fs.Length - start);
        ctr = new BBCtr(contentKey, nonce);
    }

    public override bool CanRead { get { return true; } }
    public override bool CanSeek { get { return true; } }
    public override bool CanWrite { get { return false; } }
    public override long Length { get { return len; } }
    public override long Position { get { return pos; } set { pos = Math.Max(0, value); } }
    public override void Flush() { }
    public override void SetLength(long value) { throw new NotSupportedException(); }
    public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
    public override long Seek(long offset, SeekOrigin origin)
    {
        long p = origin == SeekOrigin.Begin ? offset : origin == SeekOrigin.Current ? pos + offset : len + offset;
        pos = Math.Max(0, p);
        return pos;
    }
    public override int Read(byte[] buffer, int offset, int count)
    {
        if (pos >= len || count <= 0) return 0;
        if (count > len - pos) count = (int)(len - pos);
        fs.Seek(start + pos, SeekOrigin.Begin);
        int n = fs.Read(buffer, offset, count);
        if (n <= 0) return 0;
        ctr.Xor(buffer, offset, n, pos);
        pos += n;
        return n;
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { try { fs.Dispose(); } catch { } try { ctr.Dispose(); } catch { } }
        base.Dispose(disposing);
    }
}

// Password stretching (PBKDF2 with HMAC-SHA1), the same result as .NET's Rfc2898DeriveBytes but several times
// faster, so signing in doesn't keep you waiting. It checks itself against Rfc2898DeriveBytes once; if the two
// ever differ, the slower built-in one is used instead, so passwords and encryption keys always come out the same.
public static class BBPbkdf2
{
    static int ok = 0;              // 0 = not checked yet, 1 = fast one matches, -1 = use the built-in one
    static readonly object L = new object();

    public static byte[] Derive(string password, byte[] salt, int iterations, int length)
    {
        if (Ok())
        {
            try { return Fast(new UTF8Encoding(false).GetBytes(password ?? ""), salt, iterations, length); } catch { }
        }
        using (var k = new Rfc2898DeriveBytes(password, salt, iterations)) return k.GetBytes(length);
    }

    static bool Ok()
    {
        lock (L)
        {
            if (ok != 0) return ok > 0;
            try
            {
                bool same = true;
                byte[] salt = Encoding.ASCII.GetBytes("booruware selftest salt");
                foreach (string pw in new[] { "a", "correct horse battery staple", new string('x', 90), "\u00e6\u00f8\u00e5 \u00c6\u00d8\u00c5" })
                {
                    byte[] a, b = Fast(new UTF8Encoding(false).GetBytes(pw), salt, 9, 64);
                    using (var k = new Rfc2898DeriveBytes(pw, salt, 9)) a = k.GetBytes(64);
                    for (int i = 0; i < 64; i++) if (a[i] != b[i]) same = false;
                }
                ok = same ? 1 : -1;
                if (!same) BBLog.Write("Fast password check didn't match; using the built-in one");
            }
            catch { ok = -1; }
            return ok > 0;
        }
    }

    static byte[] Fast(byte[] pw, byte[] salt, int iterations, int length)
    {
        byte[] key = pw;
        if (key.Length > 64) using (var sh = SHA1.Create()) key = sh.ComputeHash(key);
        uint[] w = new uint[80];
        // the SHA-1 state after the inner and the outer key block (the same for every round)
        byte[] pad = new byte[64];
        for (int i = 0; i < 64; i++) pad[i] = (byte)((i < key.Length ? key[i] : 0) ^ 0x36);
        uint[] inner = Start(); Words(pad, w); Compress(inner, w);
        for (int i = 0; i < 64; i++) pad[i] = (byte)((i < key.Length ? key[i] : 0) ^ 0x5c);
        uint[] outer = Start(); Words(pad, w); Compress(outer, w);

        int blocks = (length + 19) / 20;
        byte[] result = new byte[blocks * 20];
        uint[] u = new uint[5], t = new uint[5], st = new uint[5];
        using (var h = new HMACSHA1(pw))
        {
            for (int bi = 1; bi <= blocks; bi++)
            {
                byte[] msg = new byte[salt.Length + 4];
                Buffer.BlockCopy(salt, 0, msg, 0, salt.Length);
                msg[salt.Length] = (byte)(bi >> 24); msg[salt.Length + 1] = (byte)(bi >> 16); msg[salt.Length + 2] = (byte)(bi >> 8); msg[salt.Length + 3] = (byte)bi;
                byte[] u1 = h.ComputeHash(msg);
                for (int i = 0; i < 5; i++) { u[i] = (uint)(u1[i * 4] << 24 | u1[i * 4 + 1] << 16 | u1[i * 4 + 2] << 8 | u1[i * 4 + 3]); t[i] = u[i]; }
                for (int j = 1; j < iterations; j++)
                {
                    // inner hash of the 20-byte value (one padded block: 64 + 20 bytes = 672 bits in total)
                    for (int i = 0; i < 5; i++) { w[i] = u[i]; st[i] = inner[i]; }
                    w[5] = 0x80000000; for (int i = 6; i < 15; i++) w[i] = 0; w[15] = 672;
                    Compress(st, w);
                    // outer hash
                    for (int i = 0; i < 5; i++) { w[i] = st[i]; u[i] = outer[i]; }
                    w[5] = 0x80000000; for (int i = 6; i < 15; i++) w[i] = 0; w[15] = 672;
                    Compress(u, w);
                    for (int i = 0; i < 5; i++) t[i] ^= u[i];
                }
                for (int i = 0; i < 5; i++)
                {
                    int o = (bi - 1) * 20 + i * 4;
                    result[o] = (byte)(t[i] >> 24); result[o + 1] = (byte)(t[i] >> 16); result[o + 2] = (byte)(t[i] >> 8); result[o + 3] = (byte)t[i];
                }
            }
        }
        if (result.Length == length) return result;
        byte[] cut = new byte[length]; Buffer.BlockCopy(result, 0, cut, 0, length); return cut;
    }

    static uint[] Start() { return new uint[] { 0x67452301, 0xEFCDAB89, 0x98BADCFE, 0x10325476, 0xC3D2E1F0 }; }
    static void Words(byte[] b, uint[] w) { for (int i = 0; i < 16; i++) w[i] = (uint)(b[i * 4] << 24 | b[i * 4 + 1] << 16 | b[i * 4 + 2] << 8 | b[i * 4 + 3]); }
    static uint Rol(uint x, int n) { return (x << n) | (x >> (32 - n)); }

    // one SHA-1 block (w[0..15] in, w[16..79] used as scratch)
    static void Compress(uint[] h, uint[] w)
    {
        for (int i = 16; i < 80; i++) w[i] = Rol(w[i - 3] ^ w[i - 8] ^ w[i - 14] ^ w[i - 16], 1);
        uint a = h[0], b = h[1], c = h[2], d = h[3], e = h[4], f;
        for (int i = 0; i < 80; i++)
        {
            uint k;
            if (i < 20) { f = (b & c) | (~b & d); k = 0x5A827999; }
            else if (i < 40) { f = b ^ c ^ d; k = 0x6ED9EBA1; }
            else if (i < 60) { f = (b & c) | (b & d) | (c & d); k = 0x8F1BBCDC; }
            else { f = b ^ c ^ d; k = 0xCA62C1D6; }
            uint tmp = Rol(a, 5) + f + e + k + w[i];
            e = d; d = c; c = Rol(b, 30); b = a; a = tmp;
        }
        h[0] += a; h[1] += b; h[2] += c; h[3] += d; h[4] += e;
    }
}
