# =====================================================================
#  BooruWare  -  download, browse and organize booru posts, on your PC and your phone
#  Copyright (c) 2026 Badraccoon404 (badraccoon404@gmail.com). All rights reserved.
#
#  Starts the BooruWare engine (engine\*.cs), puts an icon in the system tray and
#  opens BooruWare's own window. Closing the window keeps BooruWare running in the
#  tray (so phones can keep using it) and frees the window's memory; right-click the
#  tray icon > Exit to close it completely.
# =====================================================================
param([switch]$Restarted)      # -Restarted: started again after an update (the open window reloads by itself)
$ErrorActionPreference = 'Stop'
$AppName = 'BooruWare'
$AppDir  = Split-Path -Parent $MyInvocation.MyCommand.Path
$DataDir = Join-Path $AppDir 'data'
$BinDir  = Join-Path $DataDir 'bin'
[void][IO.Directory]::CreateDirectory($DataDir)
[void][IO.Directory]::CreateDirectory($BinDir)
$LogFile = Join-Path $DataDir 'log.txt'

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

function Write-Log([string]$msg) {
    $line = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + '  ' + $msg
    Write-Host $line
    try { [IO.File]::AppendAllText($LogFile, $line + "`r`n") } catch {}
}
function Show-Error([string]$msg) {
    Write-Log $msg
    [void][System.Windows.Forms.MessageBox]::Show($msg, $AppName, 'OK', 'Error')
}

# port from the settings (for "already running?")
$port = 8765
try {
    $sf = Join-Path $DataDir 'settings.json'
    if (Test-Path -LiteralPath $sf) { $s = [IO.File]::ReadAllText($sf) | ConvertFrom-Json; if ($s.port) { $port = [int]$s.port } }
} catch {}

# which engine this copy has (also decides when it must be built again)
$EngineDir = Join-Path $AppDir 'engine'
$sources = @('BooruEngine.cs', 'Fetcher.cs', 'FetchJob.cs', 'FetchEngine.cs', 'GetReal.cs', 'GetRealSites.cs', 'CtrlEm.cs', 'Censor.cs', 'Vault.cs', 'Native.cs') | ForEach-Object { Join-Path $EngineDir $_ }
$sha = [Security.Cryptography.SHA1]::Create()
$all = ($sources | ForEach-Object { [IO.File]::ReadAllText($_) }) -join "`n"
$hash = ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($all)))).Replace('-', '').Substring(0, 12)

function Get-Hello([int]$p) {
    try { $wc = New-Object Net.WebClient; return [string]$wc.DownloadString("http://localhost:$p/api/hello") } catch { return '' }
}
function Send-Instance([string]$what) {
    try {
        $tok = [IO.File]::ReadAllText((Join-Path $DataDir 'instance.token')).Trim()
        $wc = New-Object Net.WebClient
        $wc.Headers.Add('X-Token', $tok); $wc.Headers.Add('X-BB', '1')
        [void]$wc.UploadString("http://localhost:$port/api/instance/$what", '{}')
        return $true
    } catch { return $false }
}

# ---------------------------------------------------------------- already running?
$hello = Get-Hello $port
if ($hello -like '*"BooruWare"*') {
    # the same version: bring its window to the front
    if ($hello -like "*$hash*") {
        if (-not (Send-Instance 'show')) { Start-Process "http://localhost:$port/" }
        exit
    }
    # a different (older) version is still running in the tray: close it, so this version starts instead
    Write-Log 'Another version of BooruWare is running - closing it...'
    [void](Send-Instance 'quit')
    for ($i = 0; $i -lt 12 -and (Get-Hello $port); $i++) { Start-Sleep -Milliseconds 500 }
    if (Get-Hello $port) {
        Show-Error "An older BooruWare is still running.`n`nRight-click the BooruWare icon in the tray (by the clock) and choose 'Exit BooruWare', then start BooruWare again."
        exit 1
    }
    Start-Sleep -Milliseconds 500
}
elseif ($hello -like '*"BooruBrowser"*') {
    # BooruBrowser uses the same ports. BooruWare replaces it, so it has to close first.
    $r = [System.Windows.Forms.MessageBox]::Show("BooruBrowser is still running. BooruWare replaces it and needs it to be closed.`n`nClose BooruBrowser now?", $AppName, 'YesNo', 'Question')
    if ($r -ne 'Yes') { exit }
    try {
        Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" |
            Where-Object { $_.ProcessId -ne $PID -and $_.CommandLine -like '*BooruBrowser.ps1*' } |
            ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
    } catch {}
    for ($i = 0; $i -lt 12 -and (Get-Hello $port); $i++) { Start-Sleep -Milliseconds 500 }
    if (Get-Hello $port) {
        Show-Error "BooruBrowser could not be closed.`n`nRight-click the BooruBrowser icon in the tray (by the clock) and choose 'Exit BooruBrowser', then start BooruWare again."
        exit 1
    }
}

# ---------------------------------------------------------------- build the engine (only when it changed)
$dll = Join-Path $BinDir ("BooruEngine_" + $hash + ".dll")
if (-not (Test-Path -LiteralPath $dll)) {
    Write-Log 'Preparing BooruWare (first start after an update takes a few seconds)...'
    Get-ChildItem -LiteralPath $BinDir -Filter 'BooruEngine_*.dll' -ErrorAction SilentlyContinue | ForEach-Object { try { Remove-Item -LiteralPath $_.FullName -Force } catch {} }
    $refs = @('System', 'System.Core', 'System.Drawing', 'System.Windows.Forms', 'System.Web.Extensions', 'Microsoft.VisualBasic',
              'System.IO.Compression', 'System.Security', 'System.Xml')
    try {
        Add-Type -Path $sources -ReferencedAssemblies $refs -OutputAssembly $dll -OutputType Library -IgnoreWarnings
    } catch {
        $details = ($Error | Select-Object -First 8 | ForEach-Object { $_.ToString() }) -join "`n"
        Show-Error ("BooruWare could not start (build error). Please send this to the developer:`n`n" + $details)
        exit 1
    }
}
if (-not ('BBServer' -as [type])) { Add-Type -Path $dll }
[BBNative]::DpiAware()
[BBNative]::ProcessId()       # on the taskbar this is BooruWare, not PowerShell
$g = [System.Drawing.Graphics]::FromHwnd([IntPtr]::Zero); $Scale = $g.DpiX / 96.0; $g.Dispose()
function Px([double]$n) { return [int][math]::Round($n * $Scale) }

# ---------------------------------------------------------------- first start: bring over BooruBrowser / BooruFetcher data
$firstRunMark = Join-Path $DataDir 'first-run-done'
$hasData = (Test-Path -LiteralPath (Join-Path $DataDir 'settings.json')) -or (Test-Path -LiteralPath (Join-Path $DataDir 'auth.json')) -or (Test-Path -LiteralPath (Join-Path $DataDir 'fetch.json'))
if (-not (Test-Path -LiteralPath $firstRunMark) -and -not $hasData) {
    $bDir = ''; $fDir = ''
    try { $bDir = [BBImport]::FindBrowser($AppDir); $fDir = [BBImport]::FindFetcher($AppDir) } catch { Write-Log "Looking for BooruBrowser/BooruFetcher failed: $($_.Exception.Message)" }
    if ($bDir -or $fDir) {
        # BooruWare's own look (dark), and sizes that follow the text so nothing gets cut off
        $Col = @{
            Bg = [System.Drawing.Color]::FromArgb(21, 22, 28); Card = [System.Drawing.Color]::FromArgb(28, 29, 37); Line = [System.Drawing.Color]::FromArgb(52, 55, 72)
            Text = [System.Drawing.Color]::FromArgb(231, 232, 239); Muted = [System.Drawing.Color]::FromArgb(150, 154, 174); Faint = [System.Drawing.Color]::FromArgb(110, 114, 134)
            Accent = [System.Drawing.Color]::FromArgb(255, 95, 143); Btn = [System.Drawing.Color]::FromArgb(40, 42, 54)
        }
        $W = Px 540
        $fontUI = New-Object System.Drawing.Font('Segoe UI', 10)
        $fontB = New-Object System.Drawing.Font('Segoe UI Semibold', 10.5)
        $fontH = New-Object System.Drawing.Font('Segoe UI Semibold', 16)
        $fontS = New-Object System.Drawing.Font('Segoe UI', 9)
        function New-BWLabel([string]$text, $font, $color, [int]$width, [int]$after = 6) {
            $l = New-Object System.Windows.Forms.Label
            $l.AutoSize = $true; $l.MaximumSize = New-Object System.Drawing.Size($width, 0)
            $l.Text = $text; $l.Font = $font; $l.ForeColor = $color; $l.BackColor = [System.Drawing.Color]::Transparent
            $l.Margin = New-Object System.Windows.Forms.Padding(0, 0, 0, (Px $after))
            return $l
        }
        function New-BWButton([string]$text, [bool]$primary) {
            $b = New-Object System.Windows.Forms.Button
            $b.Text = $text; $b.FlatStyle = 'Flat'; $b.FlatAppearance.BorderSize = 0; $b.Cursor = 'Hand'
            $b.Font = $fontB; $b.AutoSize = $true; $b.AutoSizeMode = 'GrowAndShrink'
            $b.Padding = New-Object System.Windows.Forms.Padding((Px 14), (Px 6), (Px 14), (Px 6))
            $b.Margin = New-Object System.Windows.Forms.Padding((Px 8), 0, 0, 0)
            if ($primary) { $b.BackColor = $Col.Accent; $b.ForeColor = [System.Drawing.Color]::White; $b.FlatAppearance.MouseOverBackColor = [System.Drawing.Color]::FromArgb(255, 122, 162) }
            else { $b.BackColor = $Col.Btn; $b.ForeColor = $Col.Text; $b.FlatAppearance.MouseOverBackColor = [System.Drawing.Color]::FromArgb(52, 55, 70) }
            return $b
        }
        # one choice: a card with a tick box, a title, what it brings over and where it was found
        function New-BWChoice([string]$title, [string]$what, [string]$path) {
            $card = New-Object System.Windows.Forms.TableLayoutPanel
            $card.AutoSize = $true; $card.AutoSizeMode = 'GrowAndShrink'; $card.ColumnCount = 2; $card.RowCount = 1
            $card.BackColor = $Col.Card; $card.Cursor = 'Hand'
            $card.Padding = New-Object System.Windows.Forms.Padding((Px 14), (Px 12), (Px 14), (Px 8))
            $card.Margin = New-Object System.Windows.Forms.Padding(0, 0, 0, (Px 10))
            $card.MinimumSize = New-Object System.Drawing.Size($W, 0)
            $chk = New-Object System.Windows.Forms.CheckBox
            $chk.Checked = $true; $chk.AutoSize = $true; $chk.FlatStyle = 'Flat'; $chk.Cursor = 'Hand'
            $chk.FlatAppearance.BorderColor = $Col.Line; $chk.FlatAppearance.CheckedBackColor = $Col.Accent
            $chk.ForeColor = [System.Drawing.Color]::White; $chk.BackColor = $Col.Btn
            $chk.Margin = New-Object System.Windows.Forms.Padding(0, (Px 3), (Px 10), 0)
            $col = New-Object System.Windows.Forms.FlowLayoutPanel
            $col.FlowDirection = 'TopDown'; $col.WrapContents = $false; $col.AutoSize = $true; $col.AutoSizeMode = 'GrowAndShrink'
            $col.Margin = New-Object System.Windows.Forms.Padding(0); $col.BackColor = $Col.Card
            $tw = $W - (Px 64)
            $col.Controls.Add((New-BWLabel $title $fontB $Col.Text $tw 2))
            $col.Controls.Add((New-BWLabel $what $fontUI $Col.Muted $tw 4))
            $col.Controls.Add((New-BWLabel $path $fontS $Col.Faint $tw 2))
            $card.Controls.Add($chk, 0, 0); $card.Controls.Add($col, 1, 0)
            # clicking anywhere on the card ticks or unticks it
            foreach ($c in @($card, $col) + @($col.Controls)) { $c.Tag = $chk; $c.add_Click({ $this.Tag.Checked = -not $this.Tag.Checked }) }
            $card.add_Paint({ param($s, $e) $p = New-Object System.Drawing.Pen($Col.Line); $e.Graphics.DrawRectangle($p, 0, 0, $s.Width - 1, $s.Height - 1); $p.Dispose() })
            return @{ Card = $card; Check = $chk }
        }

        $f = New-Object System.Windows.Forms.Form
        $f.Text = 'Welcome to BooruWare'; $f.FormBorderStyle = 'FixedDialog'; $f.MaximizeBox = $false; $f.MinimizeBox = $false
        $f.StartPosition = 'CenterScreen'; $f.BackColor = $Col.Bg; $f.ForeColor = $Col.Text; $f.Font = $fontUI
        $f.AutoSize = $true; $f.AutoSizeMode = 'GrowAndShrink'
        try { $f.Icon = New-Object System.Drawing.Icon((Join-Path $AppDir 'web\icon.ico')) } catch {}
        $root = New-Object System.Windows.Forms.FlowLayoutPanel
        $root.FlowDirection = 'TopDown'; $root.WrapContents = $false; $root.AutoSize = $true; $root.AutoSizeMode = 'GrowAndShrink'
        $root.Padding = New-Object System.Windows.Forms.Padding((Px 26), (Px 22), (Px 26), (Px 22))
        $root.Controls.Add((New-BWLabel 'Welcome to BooruWare' $fontH $Col.Text $W 6))
        $root.Controls.Add((New-BWLabel "BooruWare found your earlier programs. Bring your data over? Their folders are only read - nothing in them is changed or moved." $fontUI $Col.Muted $W 16))
        $chkB = $null; $chkF = $null
        if ($bDir) { $cb = New-BWChoice 'BooruBrowser' 'Folders, favorites, password, phone access, addons and thumbnails' $bDir; $root.Controls.Add($cb.Card); $chkB = $cb.Check }
        if ($fDir) { $cf = New-BWChoice 'BooruFetcher' 'Site accounts and API keys, blacklists, options and its downloads folder' $fDir; $root.Controls.Add($cf.Card); $chkF = $cf.Check }
        $root.Controls.Add((New-BWLabel 'API keys are stored encrypted, so they only work for your Windows account on this PC.' $fontS $Col.Faint $W 18))
        $row = New-Object System.Windows.Forms.FlowLayoutPanel
        $row.FlowDirection = 'RightToLeft'; $row.AutoSize = $true; $row.AutoSizeMode = 'GrowAndShrink'; $row.WrapContents = $false
        $row.MinimumSize = New-Object System.Drawing.Size($W, 0); $row.Margin = New-Object System.Windows.Forms.Padding(0)
        $ok = New-BWButton 'Bring it over' $true; $ok.DialogResult = 'OK'
        $no = New-BWButton 'Start fresh' $false; $no.DialogResult = 'Cancel'
        $row.Controls.Add($ok); $row.Controls.Add($no)
        $root.Controls.Add($row)
        $f.Controls.Add($root)
        $f.AcceptButton = $ok; $f.CancelButton = $no
        $f.add_Shown({ [BBNative]::TitleBar($this.Handle, $true); $ok.Focus() })
        $res = $f.ShowDialog()
        $useB = ($chkB -and $chkB.Checked); $useF = ($chkF -and $chkF.Checked)
        $f.Dispose()
        if ($res -eq 'OK' -and ($useB -or $useF)) {
            $wait = New-Object System.Windows.Forms.Form
            $wait.Text = $AppName; $wait.FormBorderStyle = 'FixedDialog'; $wait.ControlBox = $false; $wait.StartPosition = 'CenterScreen'
            $wait.BackColor = $Col.Bg; $wait.AutoSize = $true; $wait.AutoSizeMode = 'GrowAndShrink'
            try { $wait.Icon = New-Object System.Drawing.Icon((Join-Path $AppDir 'web\icon.ico')) } catch {}
            $wp = New-Object System.Windows.Forms.FlowLayoutPanel
            $wp.FlowDirection = 'TopDown'; $wp.AutoSize = $true; $wp.AutoSizeMode = 'GrowAndShrink'; $wp.WrapContents = $false
            $wp.Padding = New-Object System.Windows.Forms.Padding((Px 26), (Px 20), (Px 26), (Px 20))
            $wp.Controls.Add((New-BWLabel 'Bringing over your data...' $fontB $Col.Text (Px 380) 4))
            $wp.Controls.Add((New-BWLabel 'This can take a minute. BooruWare opens by itself when it is done.' $fontUI $Col.Muted (Px 380) 0))
            $wait.Controls.Add($wp)
            $wait.add_Shown({ [BBNative]::TitleBar($this.Handle, $true) })
            $wait.Show(); [System.Windows.Forms.Application]::DoEvents()
            try {
                $msg = [BBImport]::FirstRun($AppDir, $(if ($useB) { $bDir } else { '' }), $(if ($useF) { $fDir } else { '' }))
                Write-Log ($msg -replace "`n+", ' ')
            } catch { Write-Log "Bringing over data failed: $($_.Exception.Message)" }
            $wait.Close(); $wait.Dispose()
            # the imported settings may use another port
            try { $s = [IO.File]::ReadAllText((Join-Path $DataDir 'settings.json')) | ConvertFrom-Json; if ($s.port) { $port = [int]$s.port } } catch {}
        }
    }
    try { [IO.File]::WriteAllText($firstRunMark, (Get-Date -Format 'yyyy-MM-dd HH:mm')) } catch {}
}

# ---------------------------------------------------------------- start the engine
try { [BBServer]::Build = $hash; [BBServer]::Start($AppDir) }
catch {
    $m = $_.Exception.Message
    if ($_.Exception.InnerException) { $m = $_.Exception.InnerException.Message }
    Show-Error ("BooruWare could not start: no port could be opened (tried $port and others).`n`n" + $m + "`n`nRestarting the PC usually helps. If not, see 'Troubleshooting' in READ ME.txt.")
    exit 1
}
$port = [BBSettings]::Port      # another port is used if Windows blocked the usual one

# ---------------------------------------------------------------- BooruWare.exe (a small starter BooruWare makes itself, from engine\Launcher.cs)
# Made on this PC, so Windows doesn't show its "downloaded program" warning for it. A Start menu shortcut
# (BooruWare) is added once, so BooruWare can be found in Start and pinned like any other program.
$ExeFile = Join-Path $AppDir 'BooruWare.exe'
$IcoFile = Join-Path $AppDir 'web\icon.ico'
function Update-Starter {
    try {
        $src = Join-Path $EngineDir 'Launcher.cs'
        if (-not (Test-Path -LiteralPath $src)) { return }
        $code = [IO.File]::ReadAllText($src)
        $h = ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($code)))).Replace('-', '').Substring(0, 12)
        $stamp = Join-Path $DataDir 'exe.hash'
        $have = ''; try { $have = ([IO.File]::ReadAllText($stamp)).Trim() } catch {}
        if (-not (Test-Path -LiteralPath $ExeFile) -or $have -ne $h) {
            $prov = New-Object Microsoft.CSharp.CSharpCodeProvider
            $cp = New-Object System.CodeDom.Compiler.CompilerParameters
            $cp.GenerateExecutable = $true
            $cp.OutputAssembly = $ExeFile
            $cp.CompilerOptions = '/target:winexe /platform:anycpu /optimize+ /win32icon:"' + $IcoFile + '"'
            [void]$cp.ReferencedAssemblies.Add('System.dll')
            [void]$cp.ReferencedAssemblies.Add('System.Windows.Forms.dll')
            $r = $prov.CompileAssemblyFromSource($cp, $code)
            if ($r.Errors.HasErrors) { Write-Log ('BooruWare.exe could not be made: ' + (($r.Errors | Select-Object -First 3 | ForEach-Object { $_.ErrorText }) -join ' | ')); return }
            [IO.File]::WriteAllText($stamp, $h)
            Write-Log 'Made BooruWare.exe (you can start BooruWare with it from now on).'
        }
        # BooruWare.exe replaces BooruWare.vbs: remove the .vbs once the .exe is there
        # ("BooruWare (debug).bat" stays, in case the .exe ever goes missing)
        $vbs = Join-Path $AppDir 'BooruWare.vbs'
        if ((Test-Path -LiteralPath $ExeFile) -and (Get-Item -LiteralPath $ExeFile).Length -gt 0 -and (Test-Path -LiteralPath $vbs)) {
            try { Remove-Item -LiteralPath $vbs -Force; Write-Log 'Removed BooruWare.vbs (BooruWare.exe starts BooruWare now).' } catch {}
        }
        # the Start menu shortcut: made once; moved along if the BooruWare folder moves
        $lnk = Join-Path ([Environment]::GetFolderPath('Programs')) 'BooruWare.lnk'
        $mark = Join-Path $DataDir 'shortcut.txt'
        $was = $null; try { $was = ([IO.File]::ReadAllText($mark)).Trim() } catch {}
        if ($null -eq $was -or ($was -ne $ExeFile -and (Test-Path -LiteralPath $lnk))) {
            if ([BBNative]::Shortcut($lnk, $ExeFile, '', $AppDir, $IcoFile, 'BooruWare - download, browse and organize booru posts')) {
                [IO.File]::WriteAllText($mark, $ExeFile)
                Write-Log 'Added BooruWare to the Start menu.'
            }
        }
    } catch { Write-Log "BooruWare.exe: $($_.Exception.Message)" }
}
Update-Starter

# ---------------------------------------------------------------- the window (Microsoft Edge WebView2)
# The parts that let BooruWare show its own window come from Microsoft (the "WebView2" package).
# They are fetched once on the first start and kept in data\webview2. Without them BooruWare
# opens in a Microsoft Edge app window instead.
$WvDir = Join-Path $DataDir 'webview2'
$script:UseWV = $false
$script:Win = $null; $script:View = $null
$script:Dark = $true
$WinFile = Join-Path $DataDir 'window.json'
try { $wj = [IO.File]::ReadAllText($WinFile) | ConvertFrom-Json; if ($wj.theme -eq 'light') { $script:Dark = $false } } catch { $wj = $null }

function Get-WebView2Parts {
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ('BooruWare_wv2_' + [guid]::NewGuid().ToString('N'))
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        [void][IO.Directory]::CreateDirectory($tmp)
        $zip = Join-Path $tmp 'webview2.zip'
        Write-Log 'Getting the window parts (Microsoft WebView2, first start only)...'
        $wc = New-Object Net.WebClient
        $wc.Headers.Add('User-Agent', 'BooruWare')
        $wc.DownloadFile('https://www.nuget.org/api/v2/package/Microsoft.Web.WebView2', $zip)
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $za = [IO.Compression.ZipFile]::OpenRead($zip)
        try {
            $arch = $(if ([Environment]::Is64BitProcess) { 'win-x64' } else { 'win-x86' })
            $want = @{}
            foreach ($e in $za.Entries) {
                $n = $e.FullName.Replace('\', '/')
                if ($n -match '^lib/net4[0-9]*/Microsoft\.Web\.WebView2\.(Core|WinForms)\.dll$') { $want[$e.Name] = $e }
                elseif ($n -eq "runtimes/$arch/native/WebView2Loader.dll") { $want['WebView2Loader.dll'] = $e }
            }
            if ($want.Count -lt 3) { throw 'the package did not contain the expected files' }
            [void][IO.Directory]::CreateDirectory($WvDir)
            foreach ($k in @($want.Keys)) { [IO.Compression.ZipFileExtensions]::ExtractToFile($want[$k], (Join-Path $WvDir $k), $true) }
        } finally { $za.Dispose() }
        return $true
    } catch {
        Write-Log "Could not get the window parts: $($_.Exception.Message)"
        return $false
    } finally { try { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue } catch {} }
}

function Initialize-WebView2 {
    $core = Join-Path $WvDir 'Microsoft.Web.WebView2.Core.dll'
    $wf = Join-Path $WvDir 'Microsoft.Web.WebView2.WinForms.dll'
    $loader = Join-Path $WvDir 'WebView2Loader.dll'
    if (-not ((Test-Path -LiteralPath $core) -and (Test-Path -LiteralPath $wf) -and (Test-Path -LiteralPath $loader))) {
        if (-not (Get-WebView2Parts)) { return $false }
    }
    try {
        Add-Type -Path $core
        Add-Type -Path $wf
        [Microsoft.Web.WebView2.Core.CoreWebView2Environment]::SetLoaderDllFolderPath($WvDir)
        $v = [Microsoft.Web.WebView2.Core.CoreWebView2Environment]::GetAvailableBrowserVersionString($null)
        if (-not $v) { Write-Log 'The Microsoft Edge WebView2 Runtime is not installed - using an Edge window instead.'; return $false }
        Write-Log "Window: Microsoft Edge WebView2 $v"
        return $true
    } catch {
        Write-Log "BooruWare's own window is not available ($($_.Exception.Message)) - using an Edge window instead."
        return $false
    }
}

function Open-EdgeWindow([string]$url) {
    try { Start-Process -FilePath 'msedge.exe' -ArgumentList @("--app=$url", '--window-size=1500,950'); return } catch {}
    try { Start-Process -FilePath 'chrome.exe' -ArgumentList @("--app=$url", '--window-size=1500,950'); return } catch {}
    Start-Process $url
}

function Save-WindowState {
    $f = $script:Win
    if (-not $f -or $f.IsDisposed) { return }
    try {
        $b = $(if ($f.WindowState -eq 'Normal') { $f.Bounds } else { $f.RestoreBounds })
        $o = @{ x = $b.X; y = $b.Y; w = $b.Width; h = $b.Height; max = ($f.WindowState -eq 'Maximized'); theme = $(if ($script:Dark) { 'dark' } else { 'light' }) }
        [IO.File]::WriteAllText($WinFile, ($o | ConvertTo-Json -Compress))
    } catch {}
}

function Show-AppWindow([string]$url) {
    if ($script:Win -and -not $script:Win.IsDisposed) {
        $f = $script:Win
        if ($f.WindowState -eq 'Minimized') { $f.WindowState = 'Normal' }
        $f.Show(); $f.Activate()
        if ($url -match '#.' -and $script:View -and $script:View.CoreWebView2) { $script:View.CoreWebView2.Navigate($url) }
        return
    }
    $bg = $(if ($script:Dark) { [System.Drawing.Color]::FromArgb(14, 15, 19) } else { [System.Drawing.Color]::FromArgb(243, 244, 247) })
    $f = New-Object System.Windows.Forms.Form
    $f.Text = $AppName
    try { $f.Icon = New-Object System.Drawing.Icon((Join-Path $AppDir 'web\icon.ico')) } catch {}
    $f.BackColor = $bg
    $f.MinimumSize = New-Object System.Drawing.Size((Px 520), (Px 420))
    $work = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
    $w = [math]::Min((Px 1500), [int]($work.Width * 0.92)); $h = [math]::Min((Px 950), [int]($work.Height * 0.92))
    $f.StartPosition = 'Manual'
    $f.Bounds = New-Object System.Drawing.Rectangle(($work.X + [int](($work.Width - $w) / 2)), ($work.Y + [int](($work.Height - $h) / 2)), $w, $h)
    $wantMax = $false
    if ($wj -and $wj.w -gt 300 -and $wj.h -gt 200) {
        $r = New-Object System.Drawing.Rectangle([int]$wj.x, [int]$wj.y, [int]$wj.w, [int]$wj.h)
        # only when that spot is still on a screen
        foreach ($sc in [System.Windows.Forms.Screen]::AllScreens) { if ($sc.WorkingArea.IntersectsWith($r)) { $f.Bounds = $r; break } }
        $wantMax = [bool]$wj.max
    }
    if ($wantMax) { $f.WindowState = 'Maximized' }

    $wv = New-Object Microsoft.Web.WebView2.WinForms.WebView2
    $wv.Dock = 'Fill'
    $wv.DefaultBackgroundColor = $bg
    $cp = New-Object Microsoft.Web.WebView2.WinForms.CoreWebView2CreationProperties
    $cp.UserDataFolder = Join-Path $WvDir 'profile'
    $wv.CreationProperties = $cp
    $wv.add_CoreWebView2InitializationCompleted({
        param($s, $e)
        if (-not $e.IsSuccess) {
            Write-Log "The window could not start ($($e.InitializationException.Message)) - using an Edge window instead."
            $script:UseWV = $false
            $u = "http://localhost:$port/"
            try { $script:Win.Close() } catch {}
            Open-EdgeWindow $u
            return
        }
        $c = $s.CoreWebView2
        $c.Settings.IsStatusBarEnabled = $false
        # links that want a new window open in the normal browser
        $c.add_NewWindowRequested({ param($s2, $e2) $e2.Handled = $true; try { if ($e2.Uri -match '^https?://') { Start-Process $e2.Uri } } catch {} })
        # window.close() in the page (panic button, declining the 18+ notice) closes the window
        $c.add_WindowCloseRequested({ $script:NoAsk = $true; try { $script:Win.Close() } catch {} })
        # the page tells the window about light / dark mode (title bar colour)
        $c.add_WebMessageReceived({
            param($s3, $e3)
            try {
                $m = $e3.TryGetWebMessageAsString()
                # the answer to "Close BooruWare?" (asked inside the page so it matches the theme)
                if ($m -like 'close:*') {
                    $parts = $m.Split(':'); $act = $parts[1]
                    # the page couldn't ask (the login page, for example): ask with the small Windows dialog instead
                    if ($act -eq 'none') { $act = Ask-Close }
                    if ($act -ne 'tray' -and $act -ne 'exit') { return }
                    if ($act -eq 'exit' -and $parts[1] -eq 'none' -and [BBFetch]::Running) {
                        $r = [System.Windows.Forms.MessageBox]::Show('A download is still running. Exit anyway? (It stops after the current file.)', $AppName, 'YesNo', 'Question')
                        if ($r -ne 'Yes') { return }
                    }
                    if ($parts.Length -gt 2 -and $parts[2] -eq 'remember') { Set-CloseAction $act }
                    if ($act -eq 'exit') { $script:ExitAfterClose = $true }
                    $script:NoAsk = $true
                    try { $script:Win.Close() } catch {}
                    return
                }
                if ($m -eq 'theme:light' -or $m -eq 'theme:dark') {
                    $script:Dark = ($m -eq 'theme:dark')
                    [BBNative]::TitleBar($script:Win.Handle, $script:Dark)
                    $script:Win.BackColor = $(if ($script:Dark) { [System.Drawing.Color]::FromArgb(14, 15, 19) } else { [System.Drawing.Color]::FromArgb(243, 244, 247) })
                }
            } catch {}
        })
    })
    $f.Controls.Add($wv)
    # closing the window: ask whether to exit BooruWare or keep it running in the tray (for phones and other devices)
    $f.add_FormClosing({
        param($s, $e)
        if (-not $script:NoAsk -and $e.CloseReason -eq [System.Windows.Forms.CloseReason]::UserClosing) {
            $a = Get-CloseAction
            if ($a -eq 'ask') {
                # ask inside the page itself, in BooruWare's own look and your theme; the page answers with close:tray / close:exit
                $asked = $false
                try {
                    if ($script:View -and $script:View.CoreWebView2) {
                        if ($s.WindowState -eq 'Minimized') { $s.WindowState = 'Normal' }
                        $share = 'false'; try { if ([BBServer]::ShareOn) { $share = 'true' } } catch {}
                        $run = 'false'; try { if ([BBFetch]::Running) { $run = 'true' } } catch {}
                        [void]$script:View.CoreWebView2.ExecuteScriptAsync("window.bwAskClose ? bwAskClose($share, $run) : chrome.webview.postMessage('close:none')")
                        $asked = $true
                    }
                } catch {}
                if ($asked) { $e.Cancel = $true; return }
                $a = Ask-Close
            }
            if ($a -eq 'cancel') { $e.Cancel = $true; return }
            if ($a -eq 'exit') {
                if ([BBFetch]::Running) {
                    $r = [System.Windows.Forms.MessageBox]::Show('A download is still running. Exit anyway? (It stops after the current file.)', $AppName, 'YesNo', 'Question')
                    if ($r -ne 'Yes') { $e.Cancel = $true; return }
                }
                $script:ExitAfterClose = $true
            }
        }
        $script:NoAsk = $false
        Save-WindowState
    })
    # closing the window frees its memory; BooruWare keeps running in the tray
    $f.add_FormClosed({
        try { if ($script:View) { $script:View.Dispose() } } catch {}
        $script:View = $null; $script:Win = $null
        [System.GC]::Collect()
        if ($script:ExitAfterClose) { $script:ExitAfterClose = $false; Exit-App }
    })
    $script:Win = $f; $script:View = $wv
    # its own taskbar button: BooruWare (right-click it > Pin to taskbar pins BooruWare.exe)
    try {
        $relaunch = $(if (Test-Path -LiteralPath $ExeFile) { '"' + $ExeFile + '"' } else { 'powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -STA -File "' + (Join-Path $AppDir 'BooruWare.ps1') + '"' })
        [BBNative]::TaskbarIdentity($f.Handle, $relaunch, $IcoFile + ',0')
    } catch {}
    $f.Show()
    [BBNative]::TitleBar($f.Handle, $script:Dark)
    $wv.Source = New-Object Uri($url)
    $f.Activate()
}

# ---------------------------------------------------------------- what closing the window does: ask / tray / exit (data\close-action.txt)
$CloseFile = Join-Path $DataDir 'close-action.txt'
function Get-CloseAction {
    try { if (Test-Path -LiteralPath $CloseFile) { $v = ([IO.File]::ReadAllText($CloseFile)).Trim(); if ($v -eq 'tray' -or $v -eq 'exit') { return $v } } } catch {}
    return 'ask'
}
function Set-CloseAction([string]$v) { try { [IO.File]::WriteAllText($CloseFile, $v) } catch {} }

# the question as a small Windows dialog (only used if the page can't show it), light or dark like the app
function Ask-Close {
    if ($script:Dark) {
        $bg = [System.Drawing.Color]::FromArgb(21, 22, 28); $tx = [System.Drawing.Color]::FromArgb(231, 232, 239); $mu = [System.Drawing.Color]::FromArgb(150, 154, 174)
        $btnBg = [System.Drawing.Color]::FromArgb(40, 42, 54)
    } else {
        $bg = [System.Drawing.Color]::FromArgb(255, 255, 255); $tx = [System.Drawing.Color]::FromArgb(28, 30, 38); $mu = [System.Drawing.Color]::FromArgb(96, 100, 118)
        $btnBg = [System.Drawing.Color]::FromArgb(236, 238, 243)
    }
    $acc = [System.Drawing.Color]::FromArgb(255, 95, 143)
    $W = Px 430
    $fUI = New-Object System.Drawing.Font('Segoe UI', 10); $fB = New-Object System.Drawing.Font('Segoe UI Semibold', 10.5); $fH = New-Object System.Drawing.Font('Segoe UI Semibold', 14)
    $lab = {
        param($t, $font, $color, $after)
        $l = New-Object System.Windows.Forms.Label
        $l.AutoSize = $true; $l.MaximumSize = New-Object System.Drawing.Size($W, 0); $l.Text = $t; $l.Font = $font; $l.ForeColor = $color
        $l.Margin = New-Object System.Windows.Forms.Padding(0, 0, 0, (Px $after)); return $l
    }
    $btn = {
        param($t, $primary, $result)
        $b = New-Object System.Windows.Forms.Button
        $b.Text = $t; $b.FlatStyle = 'Flat'; $b.FlatAppearance.BorderSize = 0; $b.Cursor = 'Hand'; $b.Font = $fB
        $b.AutoSize = $true; $b.AutoSizeMode = 'GrowAndShrink'
        $b.Padding = New-Object System.Windows.Forms.Padding((Px 12), (Px 5), (Px 12), (Px 5))
        $b.Margin = New-Object System.Windows.Forms.Padding((Px 8), 0, 0, 0)
        if ($primary) { $b.BackColor = $acc; $b.ForeColor = [System.Drawing.Color]::White } else { $b.BackColor = $btnBg; $b.ForeColor = $tx }
        $b.Tag = $result
        $b.add_Click({ $this.FindForm().Tag = $this.Tag; $this.FindForm().Close() })
        return $b
    }
    $f = New-Object System.Windows.Forms.Form
    $f.Text = $AppName; $f.FormBorderStyle = 'FixedDialog'; $f.MaximizeBox = $false; $f.MinimizeBox = $false; $f.ShowInTaskbar = $false
    $f.StartPosition = 'CenterParent'; $f.BackColor = $bg; $f.ForeColor = $tx; $f.Font = $fUI; $f.AutoSize = $true; $f.AutoSizeMode = 'GrowAndShrink'
    $f.Tag = 'cancel'; $f.KeyPreview = $true
    try { $f.Icon = New-Object System.Drawing.Icon((Join-Path $AppDir 'web\icon.ico')) } catch {}
    $p = New-Object System.Windows.Forms.FlowLayoutPanel
    $p.FlowDirection = 'TopDown'; $p.WrapContents = $false; $p.AutoSize = $true; $p.AutoSizeMode = 'GrowAndShrink'
    $p.Padding = New-Object System.Windows.Forms.Padding((Px 24), (Px 20), (Px 24), (Px 18))
    $p.Controls.Add((& $lab 'Close BooruWare?' $fH $tx 6))
    $share = $false; try { $share = [BBServer]::ShareOn } catch {}
    $why = 'Keep it running in the tray (by the clock) so phones and other devices can still use it, or exit BooruWare completely.'
    if ($share) { $why += ' Phone access is on right now.' }
    $p.Controls.Add((& $lab $why $fUI $mu 12))
    $chk = New-Object System.Windows.Forms.CheckBox
    $chk.Text = "Remember my choice (change it later: right-click the tray icon)"; $chk.AutoSize = $true; $chk.ForeColor = $mu; $chk.Font = $fUI
    $chk.Margin = New-Object System.Windows.Forms.Padding(0, 0, 0, (Px 14))
    $p.Controls.Add($chk)
    $row = New-Object System.Windows.Forms.FlowLayoutPanel
    $row.FlowDirection = 'RightToLeft'; $row.AutoSize = $true; $row.AutoSizeMode = 'GrowAndShrink'; $row.WrapContents = $false
    $row.MinimumSize = New-Object System.Drawing.Size($W, 0); $row.Margin = New-Object System.Windows.Forms.Padding(0)
    $bTray = & $btn 'Keep running in tray' $true 'tray'
    $row.Controls.Add((& $btn 'Cancel' $false 'cancel'))
    $row.Controls.Add((& $btn 'Exit BooruWare' $false 'exit'))
    $row.Controls.Add($bTray)
    $p.Controls.Add($row)
    $f.Controls.Add($p)
    $f.add_KeyDown({ param($s, $e) if ($e.KeyCode -eq 'Escape') { $s.Tag = 'cancel'; $s.Close() } })
    $f.add_Shown({ try { [BBNative]::TitleBar($this.Handle, $script:Dark) } catch {}; $bTray.Focus() })
    [void]$f.ShowDialog($script:Win)
    $res = [string]$f.Tag
    if ($chk.Checked -and $res -ne 'cancel') { Set-CloseAction $res }
    $f.Dispose()
    return $res
}

function Open-AppWindow([string]$hash = '') {
    $url = "http://localhost:$port/$hash"
    if ($script:UseWV) {
        try { Show-AppWindow $url; return }
        catch { Write-Log "The window could not open ($($_.Exception.Message)) - using an Edge window instead."; $script:UseWV = $false }
    }
    Open-EdgeWindow $url
}

$script:UseWV = Initialize-WebView2

# ---------------------------------------------------------------- tray icon
[System.Windows.Forms.Application]::EnableVisualStyles()
$script:Tray = New-Object System.Windows.Forms.NotifyIcon
try { $script:Tray.Icon = New-Object System.Drawing.Icon((Join-Path $AppDir 'web\icon.ico')) }
catch { $script:Tray.Icon = [System.Drawing.SystemIcons]::Application }
$script:Tray.Text = $AppName

$menu = New-Object System.Windows.Forms.ContextMenuStrip
$script:MenuOpen = $menu.Items.Add('Open BooruWare')
$script:MenuOpen.Font = New-Object System.Drawing.Font($script:MenuOpen.Font, [System.Drawing.FontStyle]::Bold)
$script:MenuFetch = $menu.Items.Add('Download...')
$script:MenuShare = $menu.Items.Add('Phone access: off')
$script:MenuClose = New-Object System.Windows.Forms.ToolStripMenuItem('When I close the window')
$script:MenuCloseAsk = $script:MenuClose.DropDownItems.Add('Ask me')
$script:MenuCloseTray = $script:MenuClose.DropDownItems.Add('Keep running in the tray')
$script:MenuCloseExit = $script:MenuClose.DropDownItems.Add('Exit BooruWare')
$script:MenuCloseAsk.add_Click({ Set-CloseAction 'ask' })
$script:MenuCloseTray.add_Click({ Set-CloseAction 'tray' })
$script:MenuCloseExit.add_Click({ Set-CloseAction 'exit' })
[void]$menu.Items.Add($script:MenuClose)
[void]$menu.Items.Add((New-Object System.Windows.Forms.ToolStripSeparator))
$script:MenuExit = $menu.Items.Add('Exit BooruWare')

$script:MenuOpen.add_Click({ Open-AppWindow })
$script:MenuFetch.add_Click({ Open-AppWindow '#fetch' })
$script:MenuShare.add_Click({ Open-AppWindow '#settings' })
function Exit-App {
    try { $script:Poll.Stop() } catch {}
    $script:NoAsk = $true
    try { if ($script:Win -and -not $script:Win.IsDisposed) { Save-WindowState; $script:Win.Close() } } catch {}
    try { [BBServer]::Stop() } catch {}
    $script:Tray.Visible = $false
    $script:Tray.Dispose()
    [System.Windows.Forms.Application]::Exit()
}
$script:MenuExit.add_Click({
    if ([BBFetch]::Running) {
        $r = [System.Windows.Forms.MessageBox]::Show('A download is still running. Exit anyway? (It stops after the current file.)', $AppName, 'YesNo', 'Question')
        if ($r -ne 'Yes') { return }
    }
    Exit-App
})

# the engine asks for a restart (after an update), to quit (18+ notice declined) or to show the window (BooruWare started again)
$script:Poll = New-Object System.Windows.Forms.Timer
$script:Poll.Interval = 400
$script:Poll.add_Tick({
    $p = [BBServer]::Pending
    if ($p -eq 'quit') { Exit-App }
    elseif ($p -eq 'show') { [BBServer]::Pending = ''; Open-AppWindow }
    elseif ($p -eq 'restart') {
        Write-Log 'Restarting after the update...'
        $self = Join-Path $AppDir 'BooruWare.ps1'
        $hadWindow = ($script:Win -and -not $script:Win.IsDisposed)
        Exit-App
        $args2 = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-WindowStyle', 'Hidden', '-STA', '-File', "`"$self`"")
        if (-not $hadWindow -and -not $script:UseWV) { $args2 += '-Restarted' }
        Start-Process -FilePath 'powershell.exe' -ArgumentList $args2
    }
})
$script:Poll.Start()
$menu.add_Opening({
    if ([BBServer]::ShareOn) { $script:MenuShare.Text = 'Phone access: ON  (settings...)' }
    else { $script:MenuShare.Text = 'Phone access: off  (settings...)' }
    if ([BBFetch]::Running) { $script:MenuFetch.Text = 'Download... (running)' } else { $script:MenuFetch.Text = 'Download...' }
    $ca = Get-CloseAction
    $script:MenuCloseAsk.Checked = ($ca -eq 'ask'); $script:MenuCloseTray.Checked = ($ca -eq 'tray'); $script:MenuCloseExit.Checked = ($ca -eq 'exit')
})
$script:Tray.ContextMenuStrip = $menu
$script:Tray.add_MouseClick({ param($sender, $e) if ($e.Button -eq [System.Windows.Forms.MouseButtons]::Left) { Open-AppWindow } })
$script:Tray.Visible = $true

$hintFile = Join-Path $DataDir 'tray-hint-shown-bw'
if (-not (Test-Path -LiteralPath $hintFile)) {
    $script:Tray.ShowBalloonTip(6000, 'BooruWare is running', 'Closing the window keeps BooruWare running here in the tray. Right-click this icon to open it again or to exit.', [System.Windows.Forms.ToolTipIcon]::Info)
    try { [IO.File]::WriteAllText($hintFile, 'yes') } catch {}
}

# after an update with an Edge window, that window reloads by itself; BooruWare's own window is opened again
if (-not $Restarted) { Open-AppWindow }
[System.Windows.Forms.Application]::Run()
try { [BBServer]::Stop() } catch {}
