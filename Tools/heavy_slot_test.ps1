# Self-test of Tools\heavy_slot.ps1 in a throwaway coordination folder (never the real D:\VeyraCoord): starts no Unity.
#   1. A (world) takes the slot; B (combat) waits; A is killed; B takes the stale lock.
#   2. A holder's child cmd.exe asking for the slot passes straight through (nested), and its release leaves the lock alone.
#   3. A .cmd-style holder (-HolderParent) acquires and releases from the command line.
# Run: powershell -ExecutionPolicy Bypass -File Tools\heavy_slot_test.ps1      Exit code 0 = all passed.
$ErrorActionPreference = 'Stop'
$tools = $PSScriptRoot
$dir = Join-Path $env:TEMP "heavy_slot_test_$PID"
New-Item -ItemType Directory -Force $dir | Out-Null
$env:VEYRA_COORD = $dir
$failed = 0
function Check($ok, $what) { if ($ok) { "PASS  $what" } else { "FAIL  $what"; $script:failed++ } }
function Until($cond, $seconds) { $t = (Get-Date).AddSeconds($seconds); while ((Get-Date) -lt $t -and -not (& $cond)) { Start-Sleep -Milliseconds 500 }; & $cond }
function Holder { . (Join-Path $tools 'heavy_slot.ps1'); Read-SlotLock }
function Start-Taker($name, $lane) {
    $code = "`$env:VEYRA_COORD='$dir'; . '$tools\heavy_slot.ps1'; `$own = Enter-HeavySlot -Job '$name' -Lane '$lane'; " +
            "Set-Content -Path '$dir\$name.txt' -Value ([string]`$own + ' ' + `$PID); Start-Sleep -Seconds 600"
    Start-Process powershell -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-Command', $code) -WindowStyle Hidden -PassThru
}

# 1. wait, kill, stale takeover
$a = Start-Taker 'A' 'world'
Check (Until { Test-Path "$dir\A.txt" } 90) 'A acquires a free slot'
$b = Start-Taker 'B' 'combat'
Start-Sleep -Seconds 15
Check (-not (Test-Path "$dir\B.txt")) 'B waits while A holds the slot'
Check ((Holder).job -eq 'A') 'the lock names A'
Stop-Process -Id $a.Id -Force
Check (Until { Test-Path "$dir\B.txt" } 60) 'B takes the slot after A is killed'
Check ((Holder).job -eq 'B') 'the lock names B'
Check ((Get-Content "$dir\heavy_slot.log" -Raw) -match 'STALE lock of world/A') 'the stale takeover is logged'

# 2. nested: a cmd.exe child of the holder (B) asks from the command line; its release leaves B's lock alone
. (Join-Path $tools 'heavy_slot.ps1')
Stop-Process -Id $b.Id -Force
Start-Sleep -Seconds 1
$own = Enter-HeavySlot -Job 'C' -Lane 'world'
Check ($own -and (Holder).job -eq 'C') 'this process takes the slot (stale B)'
$cmdLine = "powershell -NoProfile -ExecutionPolicy Bypass -File `"$tools\heavy_slot.ps1`" -Action Acquire -Job nested -HolderParent && powershell -NoProfile -ExecutionPolicy Bypass -File `"$tools\heavy_slot.ps1`" -Action Release -HolderParent"
$sw = [Diagnostics.Stopwatch]::StartNew()
cmd /c $cmdLine | Out-Null
Check ($sw.Elapsed.TotalSeconds -lt 30) "a child's acquire passes straight through ($([math]::Round($sw.Elapsed.TotalSeconds, 1)) s)"
Check ((Holder).job -eq 'C') "the child's release leaves the holder's lock"
Exit-HeavySlot
Check ($null -eq (Holder)) 'release frees the slot'

# 3. a .cmd holder: acquire and release from the command line, held for the cmd.exe
cmd /c "powershell -NoProfile -ExecutionPolicy Bypass -File `"$tools\heavy_slot.ps1`" -Action Acquire -Lane world -Job cmdjob -HolderParent && powershell -NoProfile -ExecutionPolicy Bypass -File `"$tools\heavy_slot.ps1`" -Action Status > `"$dir\status.txt`" && powershell -NoProfile -ExecutionPolicy Bypass -File `"$tools\heavy_slot.ps1`" -Action Release -HolderParent" | Out-Null
Check ((Get-Content "$dir\status.txt" -Raw) -match 'holder: world/cmdjob') 'a .cmd script holds the slot while it runs'
Check ($null -eq (Holder)) 'and releases it at its end'

# 4. fair: while another lane's waiter has waited over 20 minutes, a newcomer leaves the free slot to it
$w = Start-Process powershell -ArgumentList @('-NoProfile', '-Command', 'Start-Sleep -Seconds 120') -WindowStyle Hidden -PassThru
[ordered]@{ lane = 'combat'; job = 'longwait'; since = ((Get-Date).AddMinutes(-25) | Get-Date -Format 's'); pid = $w.Id } | ConvertTo-Json -Compress | Set-Content -Encoding utf8 "$dir\queue\combat-$($w.Id).json"
$d = Start-Taker 'D' 'world'
Start-Sleep -Seconds 20
Check (-not (Test-Path "$dir\D.txt") -and $null -eq (Holder)) 'a newcomer leaves the free slot to a lane that waited 20+ min'
Stop-Process -Id $w.Id -Force
Check (Until { Test-Path "$dir\D.txt" } 60) 'and takes it once that waiter is gone'
Stop-Process -Id $d.Id -Force

Get-Content "$dir\heavy_slot.log"
Remove-Item -Recurse -Force $dir -ErrorAction SilentlyContinue
if ($failed) { "$failed check(s) failed"; exit 1 } else { 'all passed'; exit 0 }
