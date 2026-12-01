# LANES: the heavy slot. This laptop runs ONE heavy process at a time (a Unity Editor batch, a build or the game), across every
# checkout (D:\VeyraCity, D:\VeyraCity-combat). The slot is a lock file outside both checkouts, created atomically (CreateNew),
# holding the lane, the job, the start time and the PID of the process that holds it.
#   - Acquire waits; it never times out and never starts anyway. A lock whose PID is gone is stale and is taken (logged).
#   - Fair: a lane that has waited more than 20 minutes gets the slot next (other waiters hold back).
#   - Nested: a process whose ancestor holds the slot (a stage script calling Tools\build_dev.cmd) passes straight through.
# PowerShell (dot-source, then hold the slot in try/finally):
#   . "$P\Tools\heavy_slot.ps1"
#   $own = Enter-HeavySlot -Job 'chain'; try { ... } finally { if ($own) { Exit-HeavySlot } }
# Command line (a .cmd script: the slot is held for the cmd.exe that calls it, -HolderParent):
#   powershell -NoProfile -ExecutionPolicy Bypass -File Tools\heavy_slot.ps1 -Action Acquire|Release|Status [-Lane world|combat] [-Job <name>] [-HolderParent]
# Lane: -Lane, else VEYRA_LANE, else from the checkout's folder name (*combat* = combat, else world). Folder: VEYRA_COORD, else D:\VeyraCoord.
param([ValidateSet('Acquire', 'Release', 'Status', '')][string]$Action = '', [string]$Lane = '', [string]$Job = 'job', [switch]$HolderParent)

$script:SlotDir = if ($env:VEYRA_COORD) { $env:VEYRA_COORD } else { 'D:\VeyraCoord' }
$script:SlotLock = Join-Path $script:SlotDir 'heavy.lock'
$script:SlotQueue = Join-Path $script:SlotDir 'queue'
$script:SlotLog = Join-Path $script:SlotDir 'heavy_slot.log'
$script:SlotFairMinutes = 20
$script:SlotPollSeconds = 10

function Get-SlotLane([string]$Lane) {
    if ($Lane) { return $Lane }
    if ($env:VEYRA_LANE) { return $env:VEYRA_LANE }
    $checkout = Split-Path -Leaf (Split-Path -Parent $PSScriptRoot)
    if ($checkout -match 'combat') { 'combat' } else { 'world' }
}

function Write-SlotLog([string]$m) {
    $line = "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $m"
    for ($i = 0; $i -lt 20; $i++) { try { [IO.File]::AppendAllText($script:SlotLog, $line + "`r`n"); return } catch { Start-Sleep -Milliseconds 100 } }
}

function Test-SlotPid([int]$ProcessId) { $ProcessId -gt 0 -and $null -ne (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue) }

# whether the lock's holder still runs: its PID is alive and started before the lock (a reused PID is a new process: stale)
function Test-SlotHolder($held) {
    $p = Get-Process -Id ([int]$held.pid) -ErrorAction SilentlyContinue
    if ($null -eq $p) { return $false }
    try { return $p.StartTime -le ([datetime]$held.start).AddSeconds(2) } catch { return $true }
}

# the lock's content, or $null (no lock), or 'busy' (being written or taken right now)
function Read-SlotLock {
    try {
        $fs = [IO.File]::Open($script:SlotLock, 'Open', 'Read', 'Read')
        try { $text = (New-Object IO.StreamReader($fs)).ReadToEnd() } finally { $fs.Dispose() }
        if (-not $text) { return 'busy' }
        return ($text | ConvertFrom-Json)
    }
    catch [IO.FileNotFoundException] { return $null }
    catch [IO.DirectoryNotFoundException] { return $null }
    catch { return 'busy' }
}

# whether the process with this PID is this process or one of its ancestors. A parent is always older than its child: when a
# process's parent has exited, Windows may give that PID to a new process (2026-12-01: a launcher PowerShell exited and a child of
# the other lane's Unity build got its PID, so this lane's build counted as nested inside that lane's holder); a "parent" created
# after its child is such a reuse and ends the walk.
function Test-SlotAncestor([int]$ProcessId) {
    $p = Get-CimInstance Win32_Process -Filter "ProcessId=$PID" -ErrorAction SilentlyContinue
    for ($depth = 0; $depth -lt 25 -and $null -ne $p; $depth++) {
        if ([int]$p.ProcessId -eq $ProcessId) { return $true }
        $parent = Get-CimInstance Win32_Process -Filter "ProcessId=$([int]$p.ParentProcessId)" -ErrorAction SilentlyContinue
        if ($null -eq $parent -or $parent.CreationDate -gt $p.CreationDate) { return $false }
        $p = $parent
    }
    $false
}

function Get-SlotParentPid { [int](Get-CimInstance Win32_Process -Filter "ProcessId=$PID").ParentProcessId }

# removes the lock if its holder is gone; exclusive open, so two takers never both delete (the second finds it busy or new)
function Remove-StaleSlot([string]$Lane, [string]$Job) {
    try {
        $fs = [IO.File]::Open($script:SlotLock, 'Open', 'Read', 'Delete')
        try {
            $text = (New-Object IO.StreamReader($fs)).ReadToEnd()
            $held = if ($text) { $text | ConvertFrom-Json } else { $null }
            if ($null -ne $held -and -not (Test-SlotHolder $held)) {
                [IO.File]::Delete($script:SlotLock)   # pending until this handle closes; nobody else can open it meanwhile
                Write-SlotLog "STALE lock of $($held.lane)/$($held.job) (pid $($held.pid), since $($held.start)) taken over by $Lane/$Job (pid $PID)"
            }
        }
        finally { $fs.Dispose() }
    }
    catch { }
}

# a waiter of another lane that has waited longer than the fair limit (it goes next), else $null
function Get-SlotPriorityWaiter([string]$Lane, [datetime]$Since) {
    $best = $null
    foreach ($f in Get-ChildItem $script:SlotQueue -Filter '*.json' -ErrorAction SilentlyContinue) {
        try { $w = Get-Content $f.FullName -Raw | ConvertFrom-Json } catch { continue }
        if (-not (Test-SlotPid ([int]$w.pid))) { Remove-Item $f.FullName -ErrorAction SilentlyContinue; continue }
        if ([int]$w.pid -eq $PID) { continue }
        $ws = [datetime]$w.since
        if (((Get-Date) - $ws).TotalMinutes -lt $script:SlotFairMinutes -or $ws -ge $Since) { continue }
        if ($null -eq $best -or $ws -lt [datetime]$best.since) { $best = $w }
    }
    $best
}

<#
.SYNOPSIS Waits for the heavy slot and takes it for HolderPid (default: this process). Returns $true when it took it, $false when an
ancestor already holds it (nested: do not release).
#>
function Enter-HeavySlot([string]$Job = 'job', [string]$Lane = '', [int]$HolderPid = 0) {
    $Lane = Get-SlotLane $Lane
    if ($HolderPid -le 0) { $HolderPid = $PID }
    New-Item -ItemType Directory -Force $script:SlotDir, $script:SlotQueue | Out-Null
    $since = Get-Date
    $ticket = Join-Path $script:SlotQueue "$Lane-$PID.json"
    $queued = $false; $lastNote = [datetime]::MinValue
    try {
        while ($true) {
            $held = Read-SlotLock
            $busy = $held -is [string]
            if ($null -ne $held -and -not $busy) {
                if (-not (Test-SlotHolder $held)) { Remove-StaleSlot $Lane $Job; Start-Sleep -Milliseconds 200; continue }
                if (Test-SlotAncestor ([int]$held.pid)) {
                    Write-SlotLog "nested $Lane/$Job (pid $PID) inside $($held.lane)/$($held.job) (pid $($held.pid))"
                    return $false
                }
            }
            elseif ($null -eq $held -and $null -eq (Get-SlotPriorityWaiter $Lane $since)) {
                try {
                    $fs = [IO.File]::Open($script:SlotLock, 'CreateNew', 'Write', 'None')
                    try {
                        $body = [ordered]@{ lane = $Lane; job = $Job; start = (Get-Date -Format 's'); pid = $HolderPid; host = $env:COMPUTERNAME } | ConvertTo-Json -Compress
                        $bytes = [Text.Encoding]::UTF8.GetBytes($body); $fs.Write($bytes, 0, $bytes.Length)
                    }
                    finally { $fs.Dispose() }
                    $waited = [math]::Round(((Get-Date) - $since).TotalMinutes, 1)
                    Write-SlotLog "ACQUIRE $Lane/$Job (pid $HolderPid) after $waited min"
                    return $true
                }
                catch [IO.IOException] { }   # another taker won this round
            }
            if (-not $queued) {
                [ordered]@{ lane = $Lane; job = $Job; since = (Get-Date $since -Format 's'); pid = $PID } | ConvertTo-Json -Compress | Set-Content -Encoding utf8 $ticket
                $queued = $true
            }
            if (((Get-Date) - $lastNote).TotalMinutes -ge 10) {
                $who = if ($null -ne $held -and -not $busy) { "$($held.lane)/$($held.job) (pid $($held.pid), since $($held.start))" } else { 'the next waiter' }
                Write-SlotLog "WAIT $Lane/$Job (pid $PID) for $who"
                Write-Host "heavy slot: $Lane/$Job waits for $who"
                $lastNote = Get-Date
            }
            Start-Sleep -Seconds $script:SlotPollSeconds
        }
    }
    finally { Remove-Item $ticket -ErrorAction SilentlyContinue }
}

<# .SYNOPSIS Releases the heavy slot if HolderPid (default: this process) holds it. #>
function Exit-HeavySlot([int]$HolderPid = 0) {
    if ($HolderPid -le 0) { $HolderPid = $PID }
    for ($i = 0; $i -lt 50; $i++) {
        $held = Read-SlotLock
        if ($null -eq $held) { return }
        if ($held -is [string]) { Start-Sleep -Milliseconds 100; continue }
        if ([int]$held.pid -ne $HolderPid) { return }
        try {
            $fs = [IO.File]::Open($script:SlotLock, 'Open', 'Read', 'Delete')
            try { [IO.File]::Delete($script:SlotLock) } finally { $fs.Dispose() }
            $mins = [math]::Round(((Get-Date) - [datetime]$held.start).TotalMinutes, 1)
            Write-SlotLog "RELEASE $($held.lane)/$($held.job) (pid $HolderPid) after $mins min"
            return
        }
        catch { Start-Sleep -Milliseconds 100 }
    }
}

<# .SYNOPSIS The holder and the queue, as text (for D:\VeyraCoord\BOARD.md). #>
function Get-HeavySlotStatus {
    $held = Read-SlotLock
    $lines = @()
    if ($null -eq $held) { $lines += 'holder: (free)' }
    elseif ($held -is [string]) { $lines += 'holder: (changing hands)' }
    else {
        $alive = if (Test-SlotHolder $held) { 'running' } else { 'STALE: pid gone' }
        $lines += "holder: $($held.lane)/$($held.job), pid $($held.pid) ($alive), since $($held.start)"
    }
    $waiters = foreach ($f in Get-ChildItem $script:SlotQueue -Filter '*.json' -ErrorAction SilentlyContinue) {
        try { $w = Get-Content $f.FullName -Raw | ConvertFrom-Json } catch { continue }
        if (Test-SlotPid ([int]$w.pid)) { $w }
    }
    if (-not $waiters) { $lines += 'queue: (empty)' }
    else { foreach ($w in $waiters | Sort-Object { [datetime]$_.since }) { $lines += "queue: $($w.lane)/$($w.job), pid $($w.pid), waiting since $($w.since)" } }
    $lines -join "`n"
}

if ($Action) {
    $holder = if ($HolderParent) { Get-SlotParentPid } else { $PID }
    switch ($Action) {
        'Acquire' { [void](Enter-HeavySlot -Job $Job -Lane $Lane -HolderPid $holder); exit 0 }
        'Release' { Exit-HeavySlot -HolderPid $holder; exit 0 }
        'Status' { Get-HeavySlotStatus; exit 0 }
    }
}
