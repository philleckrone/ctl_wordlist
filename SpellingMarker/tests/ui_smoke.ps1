# UI smoke test of CTL Spelling Marker on a scratch copy of a project.
#   powershell -ExecutionPolicy Bypass -File ui_smoke.ps1 [-Project DIR] [-Out DIR]
# Selects the first syllable, Select all + Correct, closes with "No" (marks kept), reopens
# (marks come back), saves, and checks SpellingStatus.xml. Screenshots go to -Out.
param(
    [string]$Project = (Join-Path $PSScriptRoot '..\..\CTL'),
    [string]$Out = (Join-Path $env:TEMP 'ctlsm_ui'),
    [string]$Exe = (Join-Path $PSScriptRoot '..\bin\Release\CTLSpellingMarker.exe')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @'
using System;
using System.Drawing;
using System.Runtime.InteropServices;
public static class W {
    [DllImport("user32.dll")] public static extern IntPtr PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern IntPtr GetDlgItem(IntPtr h, int id);
    [DllImport("user32.dll")] public static extern int GetDlgCtrlID(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr h);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    public static void Shot(IntPtr h, string path) {
        RECT r; GetWindowRect(h, out r);
        using (var b = new Bitmap(r.R - r.L, r.B - r.T)) {
            using (var g = Graphics.FromImage(b)) { IntPtr dc = g.GetHdc(); PrintWindow(h, dc, 2); g.ReleaseHdc(dc); }
            b.Save(path);
        }
    }
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
    /// <summary>A visible message box (#32770) of the process, or zero.</summary>
    public static IntPtr Dialog(int pid) {
        IntPtr found = IntPtr.Zero;
        EnumWindows(delegate(IntPtr h, IntPtr l) {
            uint p; GetWindowThreadProcessId(h, out p);
            if (p != pid || !IsWindowVisible(h)) return true;
            var c = new System.Text.StringBuilder(64); GetClassName(h, c, 64);
            if (c.ToString() == "#32770") { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }
    public static string Text(IntPtr h) { var s = new System.Text.StringBuilder(4096); GetWindowText(h, s, 4096); return s.ToString(); }
}
'@ -ReferencedAssemblies System.Drawing

Add-Type -TypeDefinition @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class LvText {
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern IntPtr VirtualAllocEx(IntPtr p, IntPtr a, IntPtr size, uint type, uint protect);
    [DllImport("kernel32.dll")] static extern bool VirtualFreeEx(IntPtr p, IntPtr a, IntPtr size, uint type);
    [DllImport("kernel32.dll")] static extern bool WriteProcessMemory(IntPtr p, IntPtr a, byte[] b, IntPtr n, out IntPtr done);
    [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr p, IntPtr a, byte[] b, IntPtr n, out IntPtr done);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool IsWow64Process(IntPtr p, out bool wow);

    /// <summary>A list box's line (LB_GETTEXT; Windows copies the text between processes).</summary>
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, StringBuilder l);
    public static int LbCount(IntPtr lb) { return (int)SendMessage(lb, 0x018B, IntPtr.Zero, IntPtr.Zero); }
    public static string LbText(IntPtr lb, int i) {
        int n = (int)SendMessage(lb, 0x018A, (IntPtr)i, IntPtr.Zero);
        if (n < 0) return null;
        var sb = new StringBuilder(n + 1);
        SendMessage(lb, 0x0189, (IntPtr)i, sb);
        return sb.ToString();
    }

    public static int Count(IntPtr lv) { return (int)SendMessage(lv, 0x1004, IntPtr.Zero, IntPtr.Zero); }
    public static bool Ticked(IntPtr lv, int i) { return (((int)SendMessage(lv, 0x102C, (IntPtr)i, (IntPtr)0xF000)) >> 12) == 2; }

    /// <summary>The text of a row (column 0) of a list in another 64-bit process (LVM_GETITEMTEXTW).</summary>
    public static string ItemText(IntPtr lv, int i) { return ItemText(lv, i, 0); }
    public static string ItemText(IntPtr lv, int i, int sub) {
        uint pid; GetWindowThreadProcessId(lv, out pid);
        IntPtr p = OpenProcess(0x0008 | 0x0010 | 0x0020, false, pid);
        if (p == IntPtr.Zero) throw new Exception("OpenProcess failed");
        const int head = 96, chars = 260;
        IntPtr mem = VirtualAllocEx(p, IntPtr.Zero, (IntPtr)(head + chars * 2), 0x3000, 0x04);
        try {
            byte[] b = new byte[head];
            BitConverter.GetBytes(0x0001).CopyTo(b, 0);                         // mask = LVIF_TEXT
            BitConverter.GetBytes(i).CopyTo(b, 4);
            BitConverter.GetBytes(sub).CopyTo(b, 8);
            bool wow; IsWow64Process(p, out wow);   // a 32-bit target uses the 32-bit LVITEM
            if (wow) {
                BitConverter.GetBytes((int)(((long)mem) + head)).CopyTo(b, 20); // pszText
                BitConverter.GetBytes(chars).CopyTo(b, 24);                     // cchTextMax
            } else {
                BitConverter.GetBytes(((long)mem) + head).CopyTo(b, 24);
                BitConverter.GetBytes(chars).CopyTo(b, 32);
            }
            IntPtr done;
            WriteProcessMemory(p, mem, b, (IntPtr)b.Length, out done);
            int n = (int)SendMessage(lv, 0x1073, (IntPtr)i, mem);
            byte[] t = new byte[chars * 2];
            ReadProcessMemory(p, (IntPtr)(((long)mem) + head), t, (IntPtr)t.Length, out done);
            return Encoding.Unicode.GetString(t, 0, Math.Max(0, n) * 2);
        } finally { VirtualFreeEx(p, mem, IntPtr.Zero, 0x8000); CloseHandle(p); }
    }

    /// <summary>A row's rectangle in the list's client coordinates (LVM_GETITEMRECT, LVIR_BOUNDS):
    /// left, top, right, bottom. A RECT has the same layout in 32- and 64-bit processes.</summary>
    public static int[] ItemRect(IntPtr lv, int i) {
        uint pid; GetWindowThreadProcessId(lv, out pid);
        IntPtr p = OpenProcess(0x0008 | 0x0010 | 0x0020, false, pid);
        IntPtr mem = VirtualAllocEx(p, IntPtr.Zero, (IntPtr)16, 0x3000, 0x04);
        try {
            byte[] b = new byte[16];   // left = LVIR_BOUNDS (0)
            IntPtr done;
            WriteProcessMemory(p, mem, b, (IntPtr)16, out done);
            SendMessage(lv, 0x100E, (IntPtr)i, mem);
            ReadProcessMemory(p, mem, b, (IntPtr)16, out done);
            return new[] { BitConverter.ToInt32(b, 0), BitConverter.ToInt32(b, 4), BitConverter.ToInt32(b, 8), BitConverter.ToInt32(b, 12) };
        } finally { VirtualFreeEx(p, mem, IntPtr.Zero, 0x8000); CloseHandle(p); }
    }

    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    static IntPtr XY(int x, int y) { return (IntPtr)((y << 16) | (x & 0xFFFF)); }
    /// <summary>A left click at a client point, as posted mouse messages (the real mouse does not move).</summary>
    public static void Click(IntPtr h, int x, int y) {
        PostMessage(h, 0x0201, (IntPtr)1, XY(x, y));   // WM_LBUTTONDOWN
        PostMessage(h, 0x0202, IntPtr.Zero, XY(x, y)); // WM_LBUTTONUP
    }
    /// <summary>A double-click at a client point, as Windows sends it: down, up, double-click, up.</summary>
    public static void DoubleClick(IntPtr h, int x, int y) {
        Click(h, x, y);
        PostMessage(h, 0x0203, (IntPtr)1, XY(x, y));   // WM_LBUTTONDBLCLK
        PostMessage(h, 0x0202, IntPtr.Zero, XY(x, y));
    }

    /// <summary>Selects and focuses ONLY that row, as a plain click does.</summary>
    public static void SelectOnly(IntPtr lv, int i) { SetState(lv, -1, 0, 0x2); Select(lv, i); }
    static void SetState(IntPtr lv, int i, int state, int mask) {
        uint pid; GetWindowThreadProcessId(lv, out pid);
        IntPtr p = OpenProcess(0x0008 | 0x0010 | 0x0020, false, pid);
        IntPtr mem = VirtualAllocEx(p, IntPtr.Zero, (IntPtr)96, 0x3000, 0x04);
        try {
            byte[] b = new byte[96];
            BitConverter.GetBytes(0x0008).CopyTo(b, 0);
            BitConverter.GetBytes(state).CopyTo(b, 12);
            BitConverter.GetBytes(mask).CopyTo(b, 16);
            IntPtr done;
            WriteProcessMemory(p, mem, b, (IntPtr)b.Length, out done);
            SendMessage(lv, 0x102B, (IntPtr)i, mem);
        } finally { VirtualFreeEx(p, mem, IntPtr.Zero, 0x8000); CloseHandle(p); }
    }

    /// <summary>Selects and focuses a row (LVM_SETITEMSTATE, LVIS_SELECTED | LVIS_FOCUSED).</summary>
    public static void Select(IntPtr lv, int i) {
        uint pid; GetWindowThreadProcessId(lv, out pid);
        IntPtr p = OpenProcess(0x0008 | 0x0010 | 0x0020, false, pid);
        IntPtr mem = VirtualAllocEx(p, IntPtr.Zero, (IntPtr)96, 0x3000, 0x04);
        try {
            byte[] b = new byte[96];
            BitConverter.GetBytes(0x0008).CopyTo(b, 0);
            BitConverter.GetBytes(0x3).CopyTo(b, 12);
            BitConverter.GetBytes(0x3).CopyTo(b, 16);
            IntPtr done;
            WriteProcessMemory(p, mem, b, (IntPtr)b.Length, out done);
            SendMessage(lv, 0x102B, (IntPtr)i, mem);
        } finally { VirtualFreeEx(p, mem, IntPtr.Zero, 0x8000); CloseHandle(p); }
    }

    /// <summary>Ticks a row (LVM_SETITEMSTATE with the checked state image).</summary>
    public static void Tick(IntPtr lv, int i, bool on) {
        uint pid; GetWindowThreadProcessId(lv, out pid);
        IntPtr p = OpenProcess(0x0008 | 0x0010 | 0x0020, false, pid);
        IntPtr mem = VirtualAllocEx(p, IntPtr.Zero, (IntPtr)96, 0x3000, 0x04);
        try {
            byte[] b = new byte[96];
            BitConverter.GetBytes(0x0008).CopyTo(b, 0);
            BitConverter.GetBytes(on ? 0x2000 : 0x1000).CopyTo(b, 12);
            BitConverter.GetBytes(0xF000).CopyTo(b, 16);
            IntPtr done;
            WriteProcessMemory(p, mem, b, (IntPtr)b.Length, out done);
            SendMessage(lv, 0x102B, (IntPtr)i, mem);
        } finally { VirtualFreeEx(p, mem, IntPtr.Zero, 0x8000); CloseHandle(p); }
    }
}

'@
$A = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]
$P = [System.Windows.Automation.Condition]::TrueCondition
$script:fails = 0
function Check($name, $ok, $detail = '') {
    if ($ok) { Write-Host "ok    $name" } else { Write-Host "FAIL  $name  $detail"; $script:fails++ }
}
function WaitFor($what, [scriptblock]$cond, $seconds = 60) {
    $t = [DateTime]::Now.AddSeconds($seconds)
    while ([DateTime]::Now -lt $t) { $r = & $cond; if ($r) { return $r }; Start-Sleep -Milliseconds 250 }
    throw "Timed out waiting for $what"
}
function MainWindow($proc) {
    WaitFor 'main window' {
        $proc.Refresh()
        if ($proc.MainWindowHandle -ne 0 -and $proc.MainWindowTitle -like 'CTL Spelling Marker*') {
            $A::FromHandle($proc.MainWindowHandle) } }
}
function ByName($root, $name) {
    $c = New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, $name)
    $root.FindFirst($TS::Descendants, $c)
}
function Click($root, $name) {
    $e = WaitFor "button '$name'" { ByName $root $name } 10
    [W]::PostMessage([IntPtr]$e.Current.NativeWindowHandle, 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null  # BM_CLICK
}
function Lists($root) {
    $c = New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::List)
    @($root.FindAll($TS::Descendants, $c)) | Sort-Object { $_.Current.BoundingRectangle.X }
}
function StatusText($root) {
    # The status label: the line that ends the window ("... words, ... syllables" / "... not saved yet").
    $c = New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
    foreach ($e in $root.FindAll($TS::Descendants, $c)) {
        $n = $e.Current.Name
        if ($n -match 'syllables\. Nothing waiting|not saved yet') { return $n }
    }
    ''
}
# A message box of our process: its text (static 0xFFFF) and a button id to press.
function Dialog($proc, $seconds = 20) {
    WaitFor 'message box' { $h = [W]::Dialog($proc.Id); if ($h -ne [IntPtr]::Zero) { $h } } $seconds
}
function Combo($root) {
    $e = WaitFor 'Show box' { $root.FindAll($TS::Descendants, $P) | Where-Object { $_.Current.ClassName -like '*COMBOBOX*' } | Select-Object -First 1 } 10
    [IntPtr]$e.Current.NativeWindowHandle
}
function CbIndex($h) { [int][LvText]::SendMessage($h, 0x0147, [IntPtr]::Zero, [IntPtr]::Zero) }  # CB_GETCURSEL
# Choose a Show entry as the user would: CB_SETCURSEL, then CBN_SELCHANGE to the parent.
function SetShow($h, $i) {
    [LvText]::SendMessage($h, 0x014E, [IntPtr]$i, [IntPtr]::Zero) | Out-Null
    $id = [W]::GetDlgCtrlID($h) -band 0xFFFF   # WinForms ids are the handle: keep the low word
    [LvText]::SendMessage([W]::GetParent($h), 0x0111, [IntPtr]((1 -shl 16) -bor $id), $h) | Out-Null
    Start-Sleep -Milliseconds 400
}
function Answer($dlg, $id) {
    $h = [IntPtr]$dlg
    $text = [W]::Text([W]::GetDlgItem($h, 0xFFFF))
    [W]::PostMessage($h, 0x0111, [IntPtr]$id, [IntPtr]::Zero) | Out-Null  # WM_COMMAND
    $text
}

# The SantaFe focus reference (what Paratext is told to show); put back at the end.
$focusKey = 'HKCU:\Software\SantaFe\Focus\ScriptureReference'
function FocusRef { try { (Get-ItemProperty $focusKey -ErrorAction Stop).'(default)' } catch { $null } }
function PlainRef($r) {
    if ($r -notmatch '^([A-Z0-9]{3}) (\d+):(\d+)') { return $null }
    $c = [int]$Matches[2]; $v = [int]$Matches[3]
    if ($c -eq 0) { $c = 1; $v = 0 }
    "$($Matches[1]) ${c}:$v"
}
$focusBefore = FocusRef

# ---- scratch copy
New-Item -ItemType Directory -Force $Out | Out-Null
$work = Join-Path $env:TEMP ('ctlsm_' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
$proj = Join-Path $work 'CTL'
New-Item -ItemType Directory -Force (Join-Path $proj 'local') | Out-Null
Copy-Item (Join-Path $Project '*.SFM'), (Join-Path $Project 'Settings.xml'), (Join-Path $Project 'SpellingStatus.xml') $proj
# No local\encoding_converter: like the real project, the program uses its built-in table.
$env:CTLSM_NOPTCHECK = '1'
$env:CTLSM_SETTINGS = Join-Path $work 'settings.txt'
$orig = [IO.File]::ReadAllBytes((Join-Path $proj 'SpellingStatus.xml'))
$pendingFile = Join-Path $proj 'local\SpellingMarker\pending.txt'

$proc = $null
try {
    # ---- 1. open, first syllable, Select all, Correct
    $proc = Start-Process $Exe -ArgumentList "`"$proj`"" -PassThru
    $win = MainWindow $proc
    $status = WaitFor 'list read' { $s = StatusText $win; if ($s) { $s } } 120
    Check 'window opens and reads the project' ($status -match '^\d+ words, \d+ syllables') $status
    $lvs = @($win.FindAll($TS::Descendants, $P) | Where-Object { $_.Current.ClassName -like '*SysListView32*' } |
             Sort-Object { $_.Current.BoundingRectangle.X } | ForEach-Object { [IntPtr]$_.Current.NativeWindowHandle })
    $syll = $lvs[0]; $words = $lvs[1]
    $nSyll = [LvText]::Count($syll)
    Check 'syllables listed' ($nSyll -gt 100) "$nSyll"
    # A group of 3-30 words with at least 2 unknown ones.
    $target = -1
    for ($i = 0; $i -lt $nSyll; $i++) {
        $n = [int][LvText]::ItemText($syll, $i, 1); $u = [int][LvText]::ItemText($syll, $i, 2)
        if ($n -ge 3 -and $n -le 30 -and $u -ge 2) { $target = $i; break }
    }
    Check 'found a group with unknown words' ($target -ge 0)
    [LvText]::Select($syll, $target)
    WaitFor 'group words' { [LvText]::Count($words) -gt 0 } 10 | Out-Null
    Start-Sleep -Milliseconds 300
    $wordNames = @(0..([LvText]::Count($words) - 1) | ForEach-Object { [LvText]::ItemText($words, $_, 1) })

    # ---- concordance: the verses of the clicked word
    $lbE = WaitFor 'concordance' { $win.FindAll($TS::Descendants, $P) | Where-Object { $_.Current.ClassName -like '*LISTBOX*' } | Select-Object -First 1 } 10
    $conc = [IntPtr]$lbE.Current.NativeWindowHandle
    Check 'concordance empty before a word is clicked' ([LvText]::LbCount($conc) -eq 0) "$([LvText]::LbCount($conc))"
    foreach ($wi in 0, ($wordNames.Count - 1)) {
        [LvText]::Select($words, $wi)
        $w = $wordNames[$wi]
        $times = [int][LvText]::ItemText($words, $wi, 3); $first = [LvText]::ItemText($words, $wi, 4)
        WaitFor "concordance of $w" { [LvText]::LbCount($conc) -gt 0 -and ([LvText]::LbText($conc, 0)).Split("`t")[0] -eq $first } 10 | Out-Null
        $lines = @(0..([LvText]::LbCount($conc) - 1) | ForEach-Object { [LvText]::LbText($conc, $_) })
        $refs = @($lines | ForEach-Object { $_.Split("`t")[0] })
        $noWord = @($lines | Where-Object { $_.Split("`t")[1] -notmatch [regex]::Escape($w) })
        Check "concordance of '$w': 1 to $times verses" ($lines.Count -ge 1 -and $lines.Count -le $times) "$($lines.Count)"
        Check "concordance of '$w' starts at the first place" ($refs[0] -eq $first) "$($refs[0]) / $first"
        Check "concordance of '$w': each verse once" (@($refs | Select-Object -Unique).Count -eq $refs.Count)
        Check "concordance of '$w': the word in every verse" ($noWord.Count -eq 0) ($noWord | Select-Object -First 2)
    }
    [W]::Shot([IntPtr]$win.Current.NativeWindowHandle, (Join-Path $Out '00_concordance.png'))

    # ---- go to a verse in Paratext: double-click a line, Enter on another (SantaFe focus key)
    [LvText]::Select($syll, $(if ($target -gt 0) { 0 } else { 1 })); Start-Sleep -Milliseconds 300
    [LvText]::Select($syll, $target); Start-Sleep -Milliseconds 400
    $wi = -1
    for ($i = 0; $i -lt $wordNames.Count; $i++) { if ([int][LvText]::ItemText($words, $i, 3) -ge 2) { $wi = $i; break } }
    if ($wi -lt 0) { $wi = 0 }
    [LvText]::SelectOnly($words, $wi)
    $first = [LvText]::ItemText($words, $wi, 4)
    WaitFor 'concordance of the go-to word' { [LvText]::LbCount($conc) -gt 0 -and ([LvText]::LbText($conc, 0)).Split("`t")[0] -eq $first } 10 | Out-Null
    $h = [int][LvText]::SendMessage($conc, 0x01A1, [IntPtr]0, [IntPtr]::Zero)          # LB_GETITEMHEIGHT
    $line = [LvText]::LbText($conc, 0); $want = PlainRef $line.Split("`t")[0]
    [LvText]::DoubleClick($conc, 60, [int]($h * 0.5))
    $got = WaitFor 'reference sent (double-click)' { $g = FocusRef; if ($g -eq $want) { $g } } 10
    Check 'double-click on a verse sends it to Paratext' ($got -eq $want) "$got / $want"
    $status = WaitFor 'status' { $s = StatusText $win; if ($s -match [regex]::Escape($want)) { $s } } 10
    Check 'status says the verse was sent' ($status -match [regex]::Escape($want)) $status
    if ([LvText]::LbCount($conc) -ge 2) {
        [LvText]::SendMessage($conc, 0x0186, [IntPtr]1, [IntPtr]::Zero) | Out-Null       # LB_SETCURSEL
        $line = [LvText]::LbText($conc, 1); $want = PlainRef $line.Split("`t")[0]
        [W]::PostMessage($conc, 0x0100, [IntPtr]0x0D, [IntPtr]1) | Out-Null               # WM_KEYDOWN Enter
        $got = WaitFor 'reference sent (Enter)' { $g = FocusRef; if ($g -eq $want) { $g } } 10
        Check 'Enter on a verse sends it to Paratext' ($got -eq $want) "$got / $want"
    }
    [LvText]::Select($syll, $(if ($target -gt 0) { 0 } else { 1 })); Start-Sleep -Milliseconds 300
    [LvText]::Select($syll, $target); Start-Sleep -Milliseconds 400
    Write-Host "      group '$([LvText]::ItemText($syll, $target, 0))': $($wordNames -join ', ')"
    $unknownN = [int][LvText]::ItemText($syll, $target, 2)
    $combo = Combo $win
    Check 'Show starts on All words' ((CbIndex $combo) -eq 0)

    # ---- Show: Unknown, mark them Correct; they stay until the group is chosen again
    SetShow $combo 1
    Check 'Show Unknown lists only the unknown words' ([LvText]::Count($words) -eq $unknownN) "$([LvText]::Count($words)) of $unknownN"
    Click $win 'Select all in this group'
    Start-Sleep -Milliseconds 400
    Click $win "$([char]0x2713)  Correct"
    Start-Sleep -Milliseconds 600
    [W]::Shot([IntPtr]$win.Current.NativeWindowHandle, (Join-Path $Out '01_marked.png'))
    $stat0 = @(0..([LvText]::Count($words) - 1) | ForEach-Object { [LvText]::ItemText($words, $_, 0) })
    Check 'marked words stay in the list' ($stat0.Count -eq $unknownN -and @($stat0 | Where-Object { $_ -notmatch 'Correct' }).Count -eq 0) ($stat0 -join ', ')
    $status = StatusText $win
    Check 'status says changes not saved' ($status -match '^(\d+) changes? not saved' -and [int]$Matches[1] -eq $unknownN) $status
    [LvText]::Select($syll, $(if ($target -gt 0) { 0 } else { 1 })); Start-Sleep -Milliseconds 300
    [LvText]::Select($syll, $target); Start-Sleep -Milliseconds 400
    Check 'choosing the group again drops them' ([LvText]::Count($words) -eq 0) "$([LvText]::Count($words))"
    $status = StatusText $win
    Check 'status says no unknown words' ($status -match '^No unknown words in this group') $status
    [W]::Shot([IntPtr]$win.Current.NativeWindowHandle, (Join-Path $Out '01b_none_left.png'))
    SetShow $combo 2
    Check 'Show Correct lists the whole group' ([LvText]::Count($words) -eq $wordNames.Count) "$([LvText]::Count($words))"
    Check 'filter remembered in settings' ((Get-Content $env:CTLSM_SETTINGS) -contains 'filter=correct')
    $pl = @(Get-Content $pendingFile -Encoding UTF8)
    Check 'pending.txt has one line per word' ($pl.Count -le $wordNames.Count -and $pl.Count -ge 1 -and ($pl | Where-Object { $_.Split("`t")[1] -ne 'R' }).Count -eq 0) "$($pl.Count) lines"
    Check 'nothing written to SpellingStatus.xml yet' ([Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $proj 'SpellingStatus.xml'))) -eq [Convert]::ToBase64String($orig))

    # ---- 2. close, answer No: the marks are kept
    [W]::PostMessage([IntPtr]$win.Current.NativeWindowHandle, 0x0112, [IntPtr]0xF060, [IntPtr]::Zero) | Out-Null  # WM_SYSCOMMAND SC_CLOSE (the X)
    $q = Answer (Dialog $proc) 7   # IDNO: go back to the program
    Check 'closing warns about the unsaved changes' ($q -match "^Warning: $unknownN changes have not been saved to Paratext") $q
    Start-Sleep -Milliseconds 800
    Check 'No keeps the program open' (-not $proc.HasExited)
    [W]::PostMessage([IntPtr]$win.Current.NativeWindowHandle, 0x0112, [IntPtr]0xF060, [IntPtr]::Zero) | Out-Null
    $q = Answer (Dialog $proc) 6   # IDYES: close anyway
    $proc.WaitForExit(15000) | Out-Null
    Check 'Yes closes the program' $proc.HasExited
    Check 'closing did not save' ([Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $proj 'SpellingStatus.xml'))) -eq [Convert]::ToBase64String($orig) -and -not (Test-Path (Join-Path $proj 'SpellingStatus.bak')))
    Check 'pending.txt kept' (Test-Path $pendingFile)
    $cl = @(Get-Content $env:CTLSM_SETTINGS | Where-Object { $_ -match '^concordance=(\d+)$' })
    Check 'concordance height remembered' ($cl.Count -eq 1 -and [int]($cl[0].Split('=')[1]) -gt 50) ($cl -join ',')

    # ---- 3. reopen: the marks come back
    $proc = Start-Process $Exe -ArgumentList "`"$proj`"" -PassThru
    $win = MainWindow $proc
    $msg = Answer (Dialog $proc 60) 2   # IDCANCEL closes an OK-only box
    Check 'reopening tells about the kept marks' ($msg -match 'from last time') $msg
    Check 'Show is Correct again after reopening' ((CbIndex (Combo $win)) -eq 2)
    $status = WaitFor 'status' { $s = StatusText $win; if ($s) { $s } } 30
    Check 'marks restored' ($status -match 'not saved yet') $status

    # ---- 4. Save to Paratext
    Click $win 'Save to Paratext'
    $msg = Answer (Dialog $proc) 2
    Check 'save reports success' ($msg -match '^Saved to Paratext') $msg
    $xml = [IO.File]::ReadAllText((Join-Path $proj 'SpellingStatus.xml'), [Text.Encoding]::UTF8)
    $pl2 = $pl | ForEach-Object { $_.Split("`t")[0] }
    $missing = @($pl2 | Where-Object { $xml -notmatch ('<Status Word="' + [regex]::Escape([Security.SecurityElement]::Escape($_)) + '" State="R"') })
    Check 'saved words are Correct in the file' ($missing.Count -eq 0) ($missing -join ', ')
    Check 'pending.txt removed' (-not (Test-Path $pendingFile))
    Check 'SpellingStatus.bak = original' ([Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $proj 'SpellingStatus.bak'))) -eq [Convert]::ToBase64String($orig))
    Start-Sleep -Milliseconds 500
    [W]::Shot([IntPtr]$win.Current.NativeWindowHandle, (Join-Path $Out '02_saved.png'))
    $status = StatusText $win
    Check 'nothing waiting after save' ($status -match 'Nothing waiting') $status
}
finally {
    if ($proc -and -not $proc.HasExited) { $proc.Kill() }
    if ($focusBefore -ne $null) { Set-ItemProperty $focusKey '(default)' $focusBefore }
    Remove-Item Env:CTLSM_NOPTCHECK, Env:CTLSM_SETTINGS -ErrorAction SilentlyContinue
}
if ($script:fails -eq 0) { Write-Host 'ALL PASSED'; Remove-Item $work -Recurse -Force } else { Write-Host "$($script:fails) FAILED (work folder $work)"; exit 1 }
