// BooruWare starter - Copyright (c) 2026 Badraccoon404 (badraccoon404@gmail.com). All rights reserved.
// BooruWare.exe: starts BooruWare (BooruWare.ps1 next to it) without a console window.
// BooruWare makes this small file itself on its first start (data\exe.hash says which version it is).
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("BooruWare")]
[assembly: AssemblyDescription("BooruWare - download, browse and organize booru posts")]
[assembly: AssemblyProduct("BooruWare")]
[assembly: AssemblyCompany("Badraccoon404")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Badraccoon404")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

static class BooruWareStarter
{
    [STAThread]
    static void Main(string[] args)
    {
        string dir = AppDomain.CurrentDomain.BaseDirectory;
        string ps1 = Path.Combine(dir, "BooruWare.ps1");
        if (!File.Exists(ps1))
        {
            MessageBox.Show("BooruWare.ps1 is missing. Keep BooruWare.exe in the BooruWare folder, next to BooruWare.ps1.", "BooruWare", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        bool debug = args.Length > 0 && args[0].Trim('-', '/').ToLowerInvariant() == "debug";
        string ps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell\\v1.0\\powershell.exe");
        if (!File.Exists(ps)) ps = "powershell.exe";
        ProcessStartInfo psi = new ProcessStartInfo(ps,
            "-NoProfile -ExecutionPolicy Bypass " + (debug ? "" : "-WindowStyle Hidden ") + "-STA -File \"" + ps1 + "\"");
        psi.UseShellExecute = false;
        psi.CreateNoWindow = !debug;
        psi.WorkingDirectory = dir;
        try { Process.Start(psi); }
        catch (Exception e) { MessageBox.Show("BooruWare could not start:\n\n" + e.Message, "BooruWare", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }
}
