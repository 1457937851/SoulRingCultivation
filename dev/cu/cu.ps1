# Computer Use helpers: screen capture + mouse + keyboard + Windows OCR
# 用法: powershell -NoProfile -ExecutionPolicy Bypass -File cu.ps1 -Action Shot -Name x
#       或 . 'cu.ps1' 后调用函数

Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Runtime.WindowsRuntime

$cuDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$outDir = Join-Path $cuDir 'shots'
if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Force -Path $outDir | Out-Null }

$MouseCode = @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public struct RECT { public int Left, Top, Right, Bottom; }
public static class MouseCtl
{
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, UIntPtr e);
    public static void Click(int x, int y) { SetCursorPos(x, y); System.Threading.Thread.Sleep(90); mouse_event(0x02,0,0,0,UIntPtr.Zero); System.Threading.Thread.Sleep(60); mouse_event(0x04,0,0,0,UIntPtr.Zero); }
    public static void Move(int x, int y) { SetCursorPos(x, y); }
    public static void DblClick(int x, int y) { Click(x,y); System.Threading.Thread.Sleep(70); Click(x,y); }
    public static void Drag(int x1, int y1, int x2, int y2) { SetCursorPos(x1,y1); System.Threading.Thread.Sleep(80); mouse_event(0x02,0,0,0,UIntPtr.Zero); for (int i=1;i<=12;i++){ System.Threading.Thread.Sleep(15); SetCursorPos(x1+(x2-x1)*i/12, y1+(y2-y1)*i/12);} System.Threading.Thread.Sleep(50); mouse_event(0x04,0,0,0,UIntPtr.Zero); }
    public static void mouse_event_wheel(uint f, uint dx, uint dy, uint d, UIntPtr e) { mouse_event(f, dx, dy, d, e); }
}
public static class WinCtl
{
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int n);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    public static bool Bring(IntPtr h)
    {
        if (h == IntPtr.Zero) return false;
        ShowWindow(h, 9);
        IntPtr fg = GetForegroundWindow();
        uint pid;
        uint fgThread = GetWindowThreadProcessId(fg, out pid);
        uint myThread = GetCurrentThreadId();
        bool attached = false;
        try { attached = AttachThreadInput(myThread, fgThread, true); } catch { }
        bool ok = SetForegroundWindow(h);
        if (attached) { try { AttachThreadInput(myThread, fgThread, false); } catch { } }
        return ok;
    }
    public static bool IsForeground(IntPtr h) { return GetForegroundWindow() == h; }
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    public static IntPtr GameWindow(uint want)
    {
        IntPtr best = IntPtr.Zero; int bestArea = 0;
        EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            uint pid; GetWindowThreadProcessId(h, out pid);
            if (pid != want || !IsWindowVisible(h)) return true;
            var sb = new StringBuilder(256); GetWindowText(h, sb, 256);
            string title = sb.ToString();
            if (title.IndexOf("BepInEx", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            RECT r; if (!GetWindowRect(h, out r)) return true;
            int w = r.Right - r.Left, hh = r.Bottom - r.Top;
            if (w < 320 || hh < 240) return true;
            int area = w * hh;
            if (area > bestArea) { bestArea = area; best = h; }
            return true;
        }, IntPtr.Zero);
        return best;
    }
    public static int[] Rect(IntPtr h) { RECT r; if (!GetWindowRect(h, out r)) return null; return new int[] { r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top }; }
}
'@
Add-Type -TypeDefinition $MouseCode

function Shot([string]$name) {
    $b = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $rect = $null
    try {
        $p = Get-Process valheim -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($p) { $gh = [WinCtl]::GameWindow([uint32]$p.Id); if ($gh -ne [IntPtr]::Zero) { $rect = [WinCtl]::Rect($gh) } }
    } catch { }
    if ($rect -ne $null -and $rect[2] -gt 100 -and $rect[3] -gt 100) {
        $bmp = New-Object System.Drawing.Bitmap $rect[2], $rect[3]
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.CopyFromScreen($rect[0], $rect[1], 0, 0, (New-Object System.Drawing.Size $rect[2], $rect[3]))
    } else {
        $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
    }
    $p2 = Join-Path $outDir ($name + '.png')
    $bmp.Save($p2, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    Write-Output ("SHOT " + $p2)
}

function Click([int]$x, [int]$y) { [MouseCtl]::Click($x, $y); Write-Output ("CLICK " + $x + "," + $y) }
function DblClick([int]$x, [int]$y) { [MouseCtl]::DblClick($x, $y); Write-Output ("DBLCLICK " + $x + "," + $y) }
function MoveTo([int]$x, [int]$y) { [MouseCtl]::Move($x, $y) }
function Drag([int]$x1, [int]$y1, [int]$x2, [int]$y2) { [MouseCtl]::Drag($x1, $y1, $x2, $y2) }
function Wheel([int]$clicks) {
    $dir = [uint32]0x0800
    $delta = [BitConverter]::ToUInt32([BitConverter]::GetBytes([int32]($clicks * 120)), 0)
    [MouseCtl]::mouse_event_wheel($dir, 0, 0, $delta, [UIntPtr]::Zero)
    Write-Output ("WHEEL " + $clicks)
}
function Keys([string]$k) { [System.Windows.Forms.SendKeys]::SendWait($k); Write-Output ("KEYS " + $k) }

function FocusGame() {
    try {
        $p = Get-Process valheim -ErrorAction SilentlyContinue | Select-Object -First 1
        if (-not $p) { Write-Output "FOCUS: valheim not running"; return $false }
        $h = [WinCtl]::GameWindow([uint32]$p.Id)
        $ok = [WinCtl]::Bring($h)
        Start-Sleep -Milliseconds 400
        $fg = [WinCtl]::IsForeground($h)
        Write-Output ("FOCUSGAME handle=" + $h + " setfg=" + $ok + " foreground=" + $fg)
        return $fg
    } catch { Write-Output ("FOCUSGAME FAIL " + $_.Exception.Message); return $false }
}

function Focus([string]$title) {
    try { $ws = New-Object -ComObject WScript.Shell; $r = $ws.AppActivate($title); Write-Output ("FOCUS " + $title + " -> " + $r) }
    catch { Write-Output ("FOCUS FAIL " + $_.Exception.Message) }
}

$asTaskGeneric = $null
function Await($WinRtTask, $ResultType) {
    if ($script:asTaskGeneric -eq $null) {
        $script:asTaskGeneric = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
    }
    $netTask = $script:asTaskGeneric.MakeGenericMethod($ResultType).Invoke($null, @($WinRtTask))
    $netTask.Wait(-1) | Out-Null
    return $netTask.Result
}

$script:OcrWords = @()
function Ocr([string]$name, [string]$langTag = "zh-Hans-CN") {
    $img = Join-Path $outDir ($name + '.png')
    if (-not (Test-Path $img)) { Write-Output "OCR: no image $img"; return }
    [Windows.Media.Ocr.OcrEngine,Windows.Foundation,ContentType=WindowsRuntime] | Out-Null
    [Windows.Graphics.Imaging.BitmapDecoder,Windows.Foundation,ContentType=WindowsRuntime] | Out-Null
    [Windows.Storage.StorageFile,Windows.Foundation,ContentType=WindowsRuntime] | Out-Null
    $file = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($img)) ([Windows.Storage.StorageFile])
    $stream = Await ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
    $decoder = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
    $bmp = Await ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
    $lang = $null
    try {
        [Windows.Globalization.Language,Windows.Foundation,ContentType=WindowsRuntime] | Out-Null
        $lang = [Windows.Media.Ocr.OcrEngine]::AvailableRecognizerLanguages | Where-Object { $_.LanguageTag -like ($langTag.Substring(0,2) + '*') } | Select-Object -First 1
    } catch { }
    $engine = $null
    if ($lang -ne $null) { $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage($lang) }
    if ($engine -eq $null) { $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages() }
    if ($engine -eq $null) { Write-Output "OCR: no engine for $langTag"; return }
    $result = Await ($engine.RecognizeAsync($bmp)) ([Windows.Media.Ocr.OcrResult])
    $words = @()
    foreach ($line in $result.Lines) {
        foreach ($w in $line.Words) {
            $r = $w.BoundingRect
            $words += [PSCustomObject]@{ text = $w.Text; x = [int]($r.X + $r.Width/2); y = [int]($r.Y + $r.Height/2); left=[int]$r.X; top=[int]$r.Y; w=[int]$r.Width; h=[int]$r.Height }
        }
    }
    $script:OcrWords = $words
    Write-Output ("OCR " + $name + " -> " + $words.Count + " words")
    $words | Sort-Object top, left | ForEach-Object { ("{0,-16} c=({1,4},{2,4})" -f $_.text, $_.x, $_.y) }
}

function ClickText([string]$word, [string]$langTag = "zh-Hans-CN") {
    Shot ocr_target
    Ocr ocr_target $langTag
    $hit = $script:OcrWords | Where-Object { $_.text -match $word } | Select-Object -First 1
    if ($hit) {
        [MouseCtl]::Click($hit.x, $hit.y)
        Write-Output ("CLICKTEXT '" + $word + "' -> '" + $hit.text + "' at " + $hit.x + "," + $hit.y)
    } else {
        Write-Output ("CLICKTEXT NOT FOUND: " + $word)
    }
}
Write-Output "cu.ps1 loaded: Shot/Click/Keys/Focus/FocusGame/Ocr/ClickText/Drag/Move"
