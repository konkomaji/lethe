# Lethe - forgets the scratch, keeps the memory. Built by Konko Maji (konkomaji.com). MIT License.
<#
  lethe.ps1 - Lethe command-line companion: universal disk report + cleaner for AI-harness mess (Claude Code, Codex, Cursor, Gemini/Antigravity,
  Windsurf, Aider, Cline, Playwright...) and other temp files. Works for any Windows user; paths come from env vars.

  REPORT (deletes nothing):
    powershell -ExecutionPolicy Bypass -File lethe.ps1            drives + harness footprint + cleanable categories
    powershell -ExecutionPolicy Bypass -File lethe.ps1 -Scan      + biggest folders and files on EVERY drive (slow on big HDDs)
  CLEAN:
    ... -Clean                 pick categories by number, then confirm with YES
    ... -Clean -Only 1,2       clean those categories without questions
    ... -Clean -Auto           clean only 'Safe' categories (used by the scheduled task)
    ... -Days 7                only delete items older than 7 days (default 3)
  AUTO:
    ... -Install / -Uninstall  scheduled task 'Lethe': daily 13:00 + at logon, runs -Clean -Auto

  NEVER touched: browser/app profiles (passwords, cookies, logins, history), harness memory/transcripts/sessions
  (~/.claude, ~/.codex, ~/.gemini, ...), your documents and Downloads. Any item whose name or contents match the
  guard pattern below is kept, except in the 'Agent automation browsers' category (throwaway test browsers).
#>
param([switch]$Clean, [switch]$Auto, [switch]$Scan, [int[]]$Only, [int]$Days = 3, [switch]$Install, [switch]$Uninstall)

$taskName = 'Lethe'
if ($Uninstall) { Unregister-ScheduledTask -TaskName $taskName -Confirm:$false; "Task removed."; return }
if ($Install) {
  $act = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Clean -Auto"
  $trg = @((New-ScheduledTaskTrigger -Daily -At 13:00), (New-ScheduledTaskTrigger -AtLogOn -User $env:USERNAME))
  $set = New-ScheduledTaskSettingsSet -StartWhenAvailable -AllowStartIfOnBatteries -ExecutionTimeLimit (New-TimeSpan -Hours 1)
  Register-ScheduledTask -TaskName $taskName -Action $act -Trigger $trg -Settings $set -Force | Out-Null
  "Task '$taskName' installed: daily 13:00 and at logon. Log folder: $PSScriptRoot\logs"; return
}

$ErrorActionPreference = 'SilentlyContinue'
$logDir = Join-Path $PSScriptRoot 'logs'; New-Item -ItemType Directory $logDir -Force | Out-Null
Start-Transcript -Path (Join-Path $logDir ("{0}-{1:yyyyMMdd-HHmm}.txt" -f $(if ($Clean) {'clean'} else {'report'}), (Get-Date))) | Out-Null

$guard = '(?i)memory|transcript|session|history|conversation|\.jsonl$|CLAUDE\.md$|AGENTS\.md$|GEMINI\.md$|cookie|login|password|credential|Local State|Web Data|Bookmarks|Preferences'
$T = [IO.Path]::GetTempPath().TrimEnd('\'); $H = $env:USERPROFILE; $L = $env:LOCALAPPDATA; $R = $env:APPDATA
$sysDrive = $env:SystemDrive.TrimEnd(':')
function Show($x) { $x | Format-Table -AutoSize | Out-String -Width 220 | Write-Host }
function GB($b) { [math]::Round($b / 1GB, 2) }

# Fast tree walk: size, guard hit, and files >= 500 MB. Skips junctions so nothing is counted twice.
function Measure-Tree([IO.FileSystemInfo]$item, [switch]$WantBig) {
  $r = [pscustomobject]@{ Bytes = [long]0; Guarded = ($item.Name -match $guard); Newest = $item.LastWriteTime; Big = New-Object Collections.Generic.List[object] }
  if (-not ($item -is [IO.DirectoryInfo])) { $r.Bytes = $item.Length; return $r }
  $stack = New-Object Collections.Generic.Stack[IO.DirectoryInfo]; $stack.Push($item)
  while ($stack.Count) {
    $d = $stack.Pop()
    try { foreach ($e in $d.EnumerateFileSystemInfos()) {
      if ($e.Attributes -band [IO.FileAttributes]::ReparsePoint) { continue }
      if (-not $r.Guarded -and $e.Name -match $guard) { $r.Guarded = $true }
      if ($e.LastWriteTime -gt $r.Newest) { $r.Newest = $e.LastWriteTime }
      if ($e -is [IO.DirectoryInfo]) { $stack.Push($e) } else { $r.Bytes += $e.Length; if ($WantBig -and $e.Length -ge 500MB) { $r.Big.Add($e) } }
    } } catch {}
  }
  $r
}

# Recycle Bin $I file (Win10 v2 format) holds the original path: int32 length at byte 24, UTF-16 text from byte 28.
function Get-RecycledName($meta, $fallback) {
  try { $b = [IO.File]::ReadAllBytes($meta); "(deleted) " + [Text.Encoding]::Unicode.GetString($b, 28, ([BitConverter]::ToInt32($b, 24) - 1) * 2) } catch { $fallback }
}

# ---------------- 1. Drives ----------------
Write-Host "`n=== ALL DRIVES ===" -ForegroundColor Cyan
$pd = @{}; Get-Partition | Where-Object DriveLetter | ForEach-Object { $pd[[string]$_.DriveLetter] = Get-PhysicalDisk | Where-Object DeviceId -eq "$($_.DiskNumber)" }
$vols = Get-Volume | Where-Object { $_.DriveLetter -and $_.DriveType -eq 'Fixed' } | Sort-Object DriveLetter
Show ($vols | ForEach-Object {
  $free = [math]::Round(100 * $_.SizeRemaining / [math]::Max($_.Size, 1)); $d = $pd[[string]$_.DriveLetter]
  [pscustomobject]@{ Drive = "$($_.DriveLetter):"; Label = $_.FileSystemLabel; Type = $d.MediaType; Disk = $d.FriendlyName; Health = $d.HealthStatus
    SizeGB = [math]::Round($_.Size / 1GB); FreeGB = GB $_.SizeRemaining; 'Free%' = $free
    Status = $(if ($free -lt 5) {'CRITICAL'} elseif ($free -lt 10) {'LOW'} else {'OK'}) } })

# ---------------- 2. Harness footprint (read-only, protected) ----------------
Write-Host "=== AI HARNESS DATA + Downloads (protected: never deleted, shown for information) ===" -ForegroundColor Cyan
$known = '.claude','.codex','.gemini','.cursor','.continue','.aider','.windsurf','.codeium','.qwen','.kiro','.opencode','.amp','.roo','.cline','.copilot','.goose','.factory','.augment','.crush','.ollama','.lmstudio' | ForEach-Object { "$H\$_" }
$known += "$R\Claude", "$L\AnthropicClaude", "$R\Cursor", "$R\Code", "$R\Windsurf", "$R\Antigravity", "$L\Programs\cursor", "$L\ms-playwright", "$H\Downloads"
Show ($known | Where-Object { Test-Path $_ } | ForEach-Object { [pscustomobject]@{ GB = GB (Measure-Tree (Get-Item $_ -Force)).Bytes; Path = $_ } } | Sort-Object GB -Descending)

# ---------------- 3. Cleanable categories ----------------
$sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$cats = @(
  @{ Id=1; Risk='Safe';    Name='Harness session scratch';         Why='Temp work folders of old Claude Code / agent sessions'
     Find={ Get-ChildItem "$T\claude" -Directory -Force | ForEach-Object { Get-ChildItem $_.FullName -Directory -Force } } }
  @{ Id=2; Risk='Safe';    Name='Harness sandbox & test leftovers'; Why='Cursor sandbox cache, pytest runs, agent tmp dirs'
     Find={ Get-ChildItem $T -Force | Where-Object Name -match '^(cursor-sandbox-cache|pytest-of-|codex-|gemini-|aider|claude-|tmp-agent)' } }
  @{ Id=3; Risk='Review';  Name='Agent automation browsers';       Why='Throwaway Playwright/CDP browsers agents opened. NOT your real Chrome.'; NoGuard=$true
     Find={ Get-ChildItem $T -Force | Where-Object Name -match '^(cdp-|orbit-cdp-|HeadlessChrome|HeadlessEdge|playwright|puppeteer|chrome_drag|scoped_dir)' } }
  @{ Id=4; Risk='Review';  Name='App updater/installer leftovers';  Why='VS Code/Antigravity/Docker update files, Windows installer temp'
     Find={ Get-ChildItem $T -Force | Where-Object Name -match '^(vscode-|antigravity-|cursor-.*update|DockerDesktopUpdates|wct.*\.tmp$|.*updater|squirrel|msi)' } }
  @{ Id=5; Risk='Review';  Name='Other user temp files';           Why='Everything else in your Temp folder'; Rest=$true
     Find={ Get-ChildItem $T -Force | Where-Object Name -ne 'claude' } }
  @{ Id=6; Risk='Review';  Name='Windows temp';                    Why='C:\Windows\Temp (needs admin to delete most of it)'
     Find={ Get-ChildItem "$env:windir\Temp" -Force } }
  @{ Id=7; Risk='Careful'; Name='Package & build caches';          Why='npm, pip, uv, yarn, pnpm, Gradle, Go, NuGet http. Re-downloaded when needed (slower next build).'
     Find={ "$L\npm-cache","$L\pip\Cache","$L\uv\cache","$L\Yarn\Cache","$L\pnpm-cache","$H\.gradle\caches","$L\go-build","$L\NuGet\v3-cache" |
            Where-Object { Test-Path $_ } | ForEach-Object { Get-ChildItem $_ -Force } } }
  @{ Id=8; Risk='Review';  Name='Recycle Bins (all drives)';       Why='Files you already deleted'; NoAge=$true
     Find={ $vols | ForEach-Object { Get-ChildItem "$($_.DriveLetter):\`$Recycle.Bin\$sid" -Force -Filter '$R*' } } }
)

$cutoff = (Get-Date).AddDays(-$Days)
if ($Auto) {
  $sys = $vols | Where-Object DriveLetter -eq $sysDrive
  if ($sys.SizeRemaining -lt 20GB -or $sys.SizeRemaining / $sys.Size -lt 0.1) { $cutoff = (Get-Date).AddDays(-1); Write-Host "$sysDrive`: is low: aggressive mode (1 day)." -ForegroundColor Yellow }
  $vols | Where-Object { $_.SizeRemaining / [math]::Max($_.Size, 1) -lt 0.05 } | ForEach-Object { Write-Host "WARNING: $($_.DriveLetter): below 5% free." -ForegroundColor Red }
}

Write-Host "=== CLEANABLE (older than $([math]::Round(((Get-Date)-$cutoff).TotalDays)) days; guard keeps anything with memory/transcript/cookie/login files) ===" -ForegroundColor Cyan
$taken = New-Object Collections.Generic.HashSet[string]
foreach ($c in $cats) {
  $c.Items = @(); $c.Bytes = [long]0; $c.Kept = 0
  foreach ($i in (& $c.Find)) {
    if (-not $i -or $taken.Contains($i.FullName)) { continue }
    if (-not $c.NoAge -and $i.LastWriteTime -gt $cutoff) { continue }
    $m = Measure-Tree $i
    if (-not $c.NoAge -and $m.Newest -gt $cutoff) { continue }   # a file inside is recent: folder still in use
    if ($m.Guarded -and -not $c.NoGuard) { $c.Kept++; [void]$taken.Add($i.FullName); continue }
    [void]$taken.Add($i.FullName)
    $meta = if ($c.Id -eq 8) { Join-Path $i.DirectoryName ('$I' + $i.Name.Substring(2)) }
    $c.Items += [pscustomobject]@{ Path = $i.FullName; Meta = $meta; Bytes = $m.Bytes; AgeDays = [math]::Round(((Get-Date) - $i.LastWriteTime).TotalDays)
      Show = $(if ($meta) { Get-RecycledName $meta $i.FullName } else { $i.FullName }) }
    $c.Bytes += $m.Bytes
  }
}
Show ($cats | ForEach-Object { [pscustomobject]@{ '#' = $_.Id; Category = $_.Name; Risk = $_.Risk; Items = $_.Items.Count; GB = GB $_.Bytes; Kept = $_.Kept; What = $_.Why } })
Write-Host ("Total cleanable: {0} GB" -f (GB (($cats | ForEach-Object { $_.Bytes } | Measure-Object -Sum).Sum))) -ForegroundColor Green

if (-not $Auto) {
  Write-Host "`n=== DETAILS: biggest items per category ===" -ForegroundColor Cyan
  foreach ($c in $cats | Where-Object { $_.Items.Count }) {
    Write-Host "[$($c.Id)] $($c.Name)" -ForegroundColor Yellow
    Show ($c.Items | Sort-Object Bytes -Descending | Select-Object -First 6 @{n='MB';e={[math]::Round($_.Bytes/1MB)}}, AgeDays, @{n='Item';e={$_.Show}})
  }
}

# ---------------- 4. Full disk scan ----------------
if ($Scan) {
  foreach ($v in $vols) {
    $root = "$($v.DriveLetter):\"; Write-Host "`n=== SCAN $root (biggest folders, files >= 500 MB) ===" -ForegroundColor Cyan
    $big = New-Object Collections.Generic.List[object]; $n = 0; $tops = @(Get-ChildItem $root -Force)
    $rows = foreach ($t in $tops) {
      Write-Progress -Activity "Scanning $root" -Status $t.Name -PercentComplete (100 * $n++ / [math]::Max($tops.Count, 1))
      if ($t.Attributes -band [IO.FileAttributes]::ReparsePoint) { continue }
      $m = Measure-Tree $t -WantBig; $big.AddRange($m.Big); [pscustomobject]@{ GB = GB $m.Bytes; Folder = $t.FullName }
    }
    Write-Progress -Activity "Scanning $root" -Completed
    Show ($rows | Sort-Object GB -Descending | Select-Object -First 12)
    if ($big.Count) { Show ($big | Sort-Object Length -Descending | Select-Object -First 15 @{n='GB';e={GB $_.Length}}, LastWriteTime, FullName) }
  }
}

# ---------------- 5. Clean ----------------
if ($Clean) {
  $pick = if ($Auto) { ($cats | Where-Object Risk -eq 'Safe').Id } elseif ($Only) { $Only } else {
    $ans = Read-Host "`nNumbers of categories to delete (e.g. 1,2,3), Enter = cancel"
    @($ans -split '[,\s]+' | Where-Object { $_ -match '^\d+$' } | ForEach-Object { [int]$_ }) }
  $sel = @($cats | Where-Object { $pick -contains $_.Id -and $_.Items.Count })
  if (-not $sel) { Write-Host "Nothing selected. Nothing deleted."; Stop-Transcript | Out-Null; return }
  Write-Host ("Will delete: {0} ({1} GB)" -f (($sel.Name) -join ', '), (GB (($sel | ForEach-Object { $_.Bytes } | Measure-Object -Sum).Sum))) -ForegroundColor Yellow
  if (-not $Auto -and -not $Only -and (Read-Host "Type YES to delete") -ne 'YES') { Write-Host "Cancelled."; Stop-Transcript | Out-Null; return }
  $before = ($vols | ForEach-Object { (Get-Volume -DriveLetter $_.DriveLetter).SizeRemaining } | Measure-Object -Sum).Sum
  foreach ($c in $sel) { foreach ($i in $c.Items) { Remove-Item -LiteralPath $i.Path -Recurse -Force; if ($i.Meta) { Remove-Item -LiteralPath $i.Meta -Force } } }   # in-use files are skipped
  $after = ($vols | ForEach-Object { (Get-Volume -DriveLetter $_.DriveLetter).SizeRemaining } | Measure-Object -Sum).Sum
  Write-Host ("Freed {0} GB across all drives." -f (GB ($after - $before))) -ForegroundColor Green
} else { Write-Host "`nReport only - nothing deleted. Use -Clean to choose what to delete." -ForegroundColor Yellow }
Stop-Transcript | Out-Null

