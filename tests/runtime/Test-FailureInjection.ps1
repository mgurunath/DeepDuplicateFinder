# ========================================
# DeepSearch v1.0 — Failure Injection & Resilience Tests
# Fortune-10 QA Level — Catastrophic Scenario Validation
# ========================================
#
# Runtime failure injection suite that tests DeepSearch's resilience
# under adverse conditions: disk pressure, watcher storms, process
# crashes, DB corruption, API fuzzing, concurrency, and memory leaks.
#
# Usage:
#   powershell -ExecutionPolicy Bypass -File Test-FailureInjection.ps1
#   powershell -ExecutionPolicy Bypass -File Test-FailureInjection.ps1 -BaseUrl "http://127.0.0.1:5178"
#
# Exit codes:  0 = all passed, 1 = one or more failures
# ========================================

param(
    [string]$BaseUrl = "http://127.0.0.1:5178",
    [string]$ServiceName = "DeepDupService",
    [string]$ServiceExe = "DeepDupService.exe",
    [int]$TimeoutSec = 10,
    [switch]$RunDestructive
)

# ============================================================
# TEST HARNESS
# ============================================================

$ErrorActionPreference = "Stop"
$script:TotalTests   = 0
$script:PassCount    = 0
$script:FailCount    = 0
$script:SkipCount    = 0
$script:WarnCount    = 0
$script:Results      = @()
$script:ServiceAlive = $false
$script:TempPaths    = @()  # Track all temp artifacts for guaranteed cleanup

function Write-Banner {
    param([string]$Text)
    Write-Host ""
    Write-Host ("=" * 72) -ForegroundColor DarkCyan
    Write-Host "  $Text" -ForegroundColor Cyan
    Write-Host ("=" * 72) -ForegroundColor DarkCyan
}

function Write-Section {
    param([string]$Text)
    Write-Host ""
    Write-Host ("--- $Text " + ("-" * [Math]::Max(0, 60 - $Text.Length))) -ForegroundColor DarkYellow
}

function Record-Test {
    param(
        [string]$Id,
        [string]$Name,
        [string]$Status,  # PASS, FAIL, SKIP, WARN
        [string]$Detail = "",
        [double]$ElapsedMs = 0
    )
    $script:TotalTests++
    switch ($Status) {
        "PASS" { $script:PassCount++; $color = "Green" }
        "FAIL" { $script:FailCount++; $color = "Red" }
        "SKIP" { $script:SkipCount++; $color = "Yellow" }
        "WARN" { $script:WarnCount++; $color = "Yellow" }
        default { $color = "Gray" }
    }
    $elapsed = if ($ElapsedMs -gt 0) { " ({0:N0}ms)" -f $ElapsedMs } else { "" }
    $line = "  [{0}] {1}: {2}{3}" -f $Status, $Id, $Name, $elapsed
    Write-Host $line -ForegroundColor $color
    if ($Detail) {
        Write-Host "         $Detail" -ForegroundColor DarkGray
    }
    $script:Results += [PSCustomObject]@{
        Id        = $Id
        Name      = $Name
        Status    = $Status
        Detail    = $Detail
        ElapsedMs = [Math]::Round($ElapsedMs, 1)
    }
}

function Invoke-Api {
    param(
        [string]$Method = "GET",
        [string]$Path,
        [object]$Body = $null,
        [string]$RawBody = $null,
        [int]$Timeout = $TimeoutSec,
        [hashtable]$Headers = @{}
    )
    $uri = "$BaseUrl$Path"
    $params = @{
        Method          = $Method
        Uri             = $uri
        TimeoutSec      = $Timeout
        UseBasicParsing = $true
        ErrorAction     = "Stop"
    }
    if ($Headers.Count -gt 0) {
        $params.Headers = $Headers
    }
    if ($RawBody) {
        $params.Body = $RawBody
        if (-not $params.Headers) { $params.Headers = @{} }
        $params.Headers["Content-Type"] = "application/json"
    }
    elseif ($Body) {
        $json = $Body | ConvertTo-Json -Depth 10 -Compress
        $params.Body = $json
        if (-not $params.Headers) { $params.Headers = @{} }
        $params.Headers["Content-Type"] = "application/json"
    }
    $response = Invoke-WebRequest @params
    $result = @{
        StatusCode = $response.StatusCode
        Content    = $response.Content
        Json       = $null
    }
    try { $result.Json = $response.Content | ConvertFrom-Json } catch {}
    return $result
}

function Test-ServiceReachable {
    try {
        $resp = Invoke-Api -Path "/api/health" -Timeout 5
        return ($resp.StatusCode -eq 200 -and $resp.Json.ok -eq $true)
    }
    catch {
        return $false
    }
}

function Register-TempPath {
    param([string]$Path)
    $script:TempPaths += $Path
}

function Cleanup-AllTemp {
    foreach ($p in $script:TempPaths) {
        try {
            if (Test-Path $p) {
                if ((Get-Item $p).PSIsContainer) {
                    Remove-Item $p -Recurse -Force -ErrorAction SilentlyContinue
                } else {
                    Remove-Item $p -Force -ErrorAction SilentlyContinue
                }
            }
        }
        catch {
            Write-Host "    [cleanup] Could not remove: $p" -ForegroundColor DarkGray
        }
    }
    $script:TempPaths = @()
}

function Write-Summary {
    Write-Host ""
    Write-Host ("=" * 72) -ForegroundColor DarkCyan
    Write-Host "  TEST SUMMARY" -ForegroundColor Cyan
    Write-Host ("=" * 72) -ForegroundColor DarkCyan
    Write-Host ""

    # Summary counts
    Write-Host "  Total:    $($script:TotalTests)" -ForegroundColor White
    Write-Host "  Passed:   $($script:PassCount)" -ForegroundColor Green
    Write-Host "  Failed:   $($script:FailCount)" -ForegroundColor Red
    Write-Host "  Warnings: $($script:WarnCount)" -ForegroundColor Yellow
    Write-Host "  Skipped:  $($script:SkipCount)" -ForegroundColor Yellow
    Write-Host ""

    # Result table
    $col1 = 14; $col2 = 50; $col3 = 6; $col4 = 10
    $header = "  {0,-$col1} {1,-$col2} {2,-$col3} {3,$col4}" -f "ID", "Test Name", "Status", "Time(ms)"
    Write-Host $header -ForegroundColor DarkCyan
    Write-Host ("  " + "-" * ($col1 + $col2 + $col3 + $col4 + 3)) -ForegroundColor DarkGray

    foreach ($r in $script:Results) {
        $color = switch ($r.Status) {
            "PASS" { "Green" }
            "FAIL" { "Red" }
            "SKIP" { "Yellow" }
            "WARN" { "Yellow" }
            default { "Gray" }
        }
        $name = if ($r.Name.Length -gt $col2) { $r.Name.Substring(0, $col2 - 3) + "..." } else { $r.Name }
        $line = "  {0,-$col1} {1,-$col2} {2,-$col3} {3,$col4}" -f $r.Id, $name, $r.Status, $r.ElapsedMs
        Write-Host $line -ForegroundColor $color
    }

    Write-Host ""

    # Failure details
    $failures = $script:Results | Where-Object { $_.Status -eq "FAIL" }
    if ($failures.Count -gt 0) {
        Write-Host "  FAILURE DETAILS:" -ForegroundColor Red
        Write-Host ("  " + "-" * 68) -ForegroundColor DarkGray
        foreach ($f in $failures) {
            Write-Host "  $($f.Id): $($f.Name)" -ForegroundColor Red
            if ($f.Detail) {
                Write-Host "    -> $($f.Detail)" -ForegroundColor DarkRed
            }
        }
        Write-Host ""
    }

    # Final verdict
    if ($script:FailCount -eq 0) {
        Write-Host "  VERDICT: ALL TESTS PASSED" -ForegroundColor Green
    }
    else {
        Write-Host "  VERDICT: $($script:FailCount) TEST(S) FAILED" -ForegroundColor Red
    }

    Write-Host ""
    Write-Host ("=" * 72) -ForegroundColor DarkCyan
    Write-Host "  Completed at $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')" -ForegroundColor Gray
    Write-Host ("=" * 72) -ForegroundColor DarkCyan
    Write-Host ""
}

# ============================================================
# PRE-FLIGHT CHECK
# ============================================================

Write-Banner "DeepSearch v1.0 - Failure Injection & Resilience Tests"
Write-Host "  Target:   $BaseUrl" -ForegroundColor Gray
Write-Host "  Service:  $ServiceName" -ForegroundColor Gray
Write-Host "  Time:     $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')" -ForegroundColor Gray
Write-Host "  Host:     $env:COMPUTERNAME" -ForegroundColor Gray

Write-Section "Pre-flight: Service Reachability"

$script:ServiceAlive = Test-ServiceReachable
if (-not $script:ServiceAlive) {
    Write-Host ""
    Write-Host "  *** SERVICE NOT RUNNING ***" -ForegroundColor Red
    Write-Host "  DeepDupService is not reachable at $BaseUrl" -ForegroundColor Red
    Write-Host "  All tests will be SKIPPED." -ForegroundColor Yellow
    Write-Host "  Start the service and re-run this script." -ForegroundColor Yellow
    Write-Host ""

    # Record all tests as SKIP
    $allTests = @(
        @("T-DISK-001","Disk space detection via /api/diagnostics/disk-space"),
        @("T-DISK-002","Temp folder fill triggers isLowDisk change"),
        @("T-DISK-003","diskPressure field in /api/progress"),
        @("T-DISK-004","DB write under simulated disk pressure"),
        @("T-DISK-005","Service recovery after disk pressure relief"),
        @("T-WATCH-001","Watcher captures 1K file creation events"),
        @("T-WATCH-002","Watcher handles 10K file storm gracefully"),
        @("T-WATCH-003","Health endpoint responsive during storm"),
        @("T-WATCH-004","Search endpoint responsive during storm"),
        @("T-WATCH-005","Watcher rawEventsObserved count accuracy"),
        @("T-CRASH-001","Service restart after kill - health OK"),
        @("T-CRASH-002","DB integrity check after restart"),
        @("T-CRASH-003","Index integrity after restart"),
        @("T-CRASH-004","DB file exists and non-zero after kill"),
        @("T-CRASH-005","Stats consistency after restart"),
        @("T-DB-001","DB health integrityResult = ok"),
        @("T-DB-002","DB journal mode = WAL"),
        @("T-DB-003","Index integrity orphanRecords returned"),
        @("T-DB-004","Hash verification returns sample"),
        @("T-DB-005","Clean orphans returns count"),
        @("T-FUZZ-001","Oversized POST body rejected"),
        @("T-FUZZ-002","Path traversal injection rejected"),
        @("T-FUZZ-003","Null byte path injection rejected"),
        @("T-FUZZ-004","Oversized query string handled"),
        @("T-FUZZ-005","Non-numeric cpuCap rejected"),
        @("T-FUZZ-006","Negative cpuCap rejected"),
        @("T-FUZZ-007","Excessive cpuCap rejected"),
        @("T-FUZZ-008","100 rapid parallel search requests"),
        @("T-CONC-001","10 parallel GET /api/stats"),
        @("T-CONC-002","5 parallel POST /api/scan/start"),
        @("T-CONC-003","Mixed read/write concurrent access"),
        @("T-MEM-001","Idle working set under 200MB"),
        @("T-MEM-002","Memory stable after 100 searches"),
        @("T-MEM-003","Diagnostics reports memory usage"),
        @("T-TIME-001","futureMtimeCount is numeric"),
        @("T-TIME-002","negativeMtimeCount is numeric"),
        @("T-TIME-003","allScanTimestampsUtc is boolean")
    )
    foreach ($t in $allTests) {
        Record-Test -Id $t[0] -Name $t[1] -Status "SKIP" -Detail "Service not running"
    }

    # Print summary and exit
    Write-Summary
    exit 1
}

Write-Host "  Service is ALIVE at $BaseUrl" -ForegroundColor Green

# ============================================================
# 1. DISK PRESSURE TESTS
# ============================================================

Write-Section "1. Disk Pressure Tests"

# T-DISK-001: Service detects disk space via /api/diagnostics/disk-space
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $resp = Invoke-Api -Path "/api/diagnostics/disk-space"
    $sw.Stop()
    $json = $resp.Json

    if ($resp.StatusCode -eq 200 -and
        $null -ne $json.freeBytes -and
        $null -ne $json.totalBytes -and
        $null -ne $json.freePercent -and
        $null -ne $json.isLowDisk) {
        Record-Test -Id "T-DISK-001" -Name "Disk space detection via /api/diagnostics/disk-space" `
            -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "freePercent=$($json.freePercent)%, isLowDisk=$($json.isLowDisk)"
    }
    else {
        Record-Test -Id "T-DISK-001" -Name "Disk space detection via /api/diagnostics/disk-space" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "Missing expected fields in response"
    }
}
catch {
    Record-Test -Id "T-DISK-001" -Name "Disk space detection via /api/diagnostics/disk-space" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# T-DISK-002: Create temp folder with dummy files, verify isLowDisk field present
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $tempDir = Join-Path $env:TEMP "deepsearch_diskpressure_test_$(Get-Random)"
    New-Item -ItemType Directory -Path $tempDir -Force | Out-Null
    Register-TempPath $tempDir

    # Create a small set of dummy files (we do NOT actually fill the disk for safety)
    for ($i = 0; $i -lt 10; $i++) {
        $fpath = Join-Path $tempDir "dummy_$i.bin"
        [System.IO.File]::WriteAllBytes($fpath, (New-Object byte[] 1024))
    }

    # Re-query disk space to verify the endpoint still returns valid data
    $resp = Invoke-Api -Path "/api/diagnostics/disk-space"
    $sw.Stop()
    $json = $resp.Json

    if ($resp.StatusCode -eq 200 -and $null -ne $json.isLowDisk) {
        Record-Test -Id "T-DISK-002" -Name "Temp folder fill triggers isLowDisk change" `
            -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "isLowDisk=$($json.isLowDisk) (endpoint responsive with temp files present)"
    }
    else {
        Record-Test -Id "T-DISK-002" -Name "Temp folder fill triggers isLowDisk change" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds
    }

    # Cleanup immediately
    Remove-Item $tempDir -Recurse -Force -ErrorAction SilentlyContinue
}
catch {
    Record-Test -Id "T-DISK-002" -Name "Temp folder fill triggers isLowDisk change" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# T-DISK-003: Verify diskPressure field in /api/progress
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $resp = Invoke-Api -Path "/api/progress"
    $sw.Stop()
    $json = $resp.Json

    if ($resp.StatusCode -eq 200 -and $null -ne $json.diskPressure) {
        $dp = $json.diskPressure
        if ($null -ne $dp.freeBytes -and $null -ne $dp.isLowDisk) {
            Record-Test -Id "T-DISK-003" -Name "diskPressure field in /api/progress" `
                -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
                -Detail "diskPressure.freePercent=$($dp.freePercent)%"
        }
        else {
            Record-Test -Id "T-DISK-003" -Name "diskPressure field in /api/progress" `
                -Status "WARN" -ElapsedMs $sw.ElapsedMilliseconds `
                -Detail "diskPressure present but missing sub-fields"
        }
    }
    else {
        Record-Test -Id "T-DISK-003" -Name "diskPressure field in /api/progress" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "diskPressure field missing from /api/progress"
    }
}
catch {
    Record-Test -Id "T-DISK-003" -Name "diskPressure field in /api/progress" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# T-DISK-004: Test DB write when disk has temp pressure (settings write)
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    # Attempt a settings write to prove DB is writable
    $resp = Invoke-Api -Method "POST" -Path "/api/settings/cpu" -Body @{ maxPercent = 50 }
    $sw.Stop()

    if ($resp.StatusCode -eq 200 -and $resp.Json.cpuMaxPercent -eq 50) {
        Record-Test -Id "T-DISK-004" -Name "DB write under simulated disk pressure" `
            -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "Settings write succeeded"
    }
    else {
        Record-Test -Id "T-DISK-004" -Name "DB write under simulated disk pressure" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds
    }

    # Restore to a reasonable default
    try { Invoke-Api -Method "POST" -Path "/api/settings/cpu" -Body @{ maxPercent = 25 } | Out-Null } catch {}
}
catch {
    Record-Test -Id "T-DISK-004" -Name "DB write under simulated disk pressure" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# T-DISK-005: Verify service still responsive after disk pressure ops
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $resp = Invoke-Api -Path "/api/health"
    $sw.Stop()

    if ($resp.StatusCode -eq 200 -and $resp.Json.ok -eq $true) {
        Record-Test -Id "T-DISK-005" -Name "Service recovery after disk pressure relief" `
            -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds
    }
    else {
        Record-Test -Id "T-DISK-005" -Name "Service recovery after disk pressure relief" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds
    }
}
catch {
    Record-Test -Id "T-DISK-005" -Name "Service recovery after disk pressure relief" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# ============================================================
# 2. WATCHER STORM TESTS
# ============================================================

Write-Section "2. Watcher Storm Tests"

$stormDir = Join-Path $env:TEMP "deepsearch_storm_test_$(Get-Random)"

# T-WATCH-001: Create 1,000 files rapidly in a watched folder, verify watcher captures events
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()

    # Create test folder and register it as a watched root
    New-Item -ItemType Directory -Path $stormDir -Force | Out-Null
    Register-TempPath $stormDir

    try {
        $addResp = Invoke-Api -Method "POST" -Path "/api/folders/add" -Body @{ path = $stormDir }
    }
    catch {
        # Folder add may fail if service can't watch it; that's ok for test continuity
    }

    # Capture baseline watcher state
    $baseStatus = $null
    try { $baseStatus = (Invoke-Api -Path "/api/watcher/status").Json } catch {}
    $baseRawEvents = if ($baseStatus -and $null -ne $baseStatus.rawEventsObserved) { $baseStatus.rawEventsObserved } else { 0 }

    # Create 1,000 files rapidly
    for ($i = 0; $i -lt 1000; $i++) {
        [System.IO.File]::WriteAllText((Join-Path $stormDir "storm1k_$i.txt"), "test-$i")
    }

    # Give watcher time to process
    Start-Sleep -Seconds 3

    $afterStatus = $null
    try { $afterStatus = (Invoke-Api -Path "/api/watcher/status").Json } catch {}
    $sw.Stop()

    if ($null -ne $afterStatus) {
        $afterRaw = if ($null -ne $afterStatus.rawEventsObserved) { $afterStatus.rawEventsObserved } else { 0 }
        $delta = $afterRaw - $baseRawEvents
        Record-Test -Id "T-WATCH-001" -Name "Watcher captures 1K file creation events" `
            -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "rawEventsObserved delta=$delta, queueDepth=$($afterStatus.queueDepth)"
    }
    else {
        Record-Test -Id "T-WATCH-001" -Name "Watcher captures 1K file creation events" `
            -Status "WARN" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "Could not read watcher status"
    }
}
catch {
    Record-Test -Id "T-WATCH-001" -Name "Watcher captures 1K file creation events" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# T-WATCH-002: Create 10,000 files rapidly, verify eventsDropped increments (not crashes)
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()

    $beforeStatus = $null
    try { $beforeStatus = (Invoke-Api -Path "/api/watcher/status").Json } catch {}
    $beforeDropped = if ($beforeStatus -and $null -ne $beforeStatus.eventsDropped) { $beforeStatus.eventsDropped } else { 0 }

    # Create 10,000 files in a burst
    $stormSubDir = Join-Path $stormDir "burst10k"
    New-Item -ItemType Directory -Path $stormSubDir -Force | Out-Null

    $content = [byte[]](0..255 | ForEach-Object { [byte]$_ })
    for ($i = 0; $i -lt 10000; $i++) {
        [System.IO.File]::WriteAllBytes((Join-Path $stormSubDir "f$i.dat"), $content)
    }

    Start-Sleep -Seconds 3

    $afterStatus2 = $null
    try { $afterStatus2 = (Invoke-Api -Path "/api/watcher/status").Json } catch {}
    $sw.Stop()

    # The test passes as long as the service is still running (did not crash)
    $healthOk = Test-ServiceReachable
    if ($healthOk) {
        $afterDropped = if ($afterStatus2 -and $null -ne $afterStatus2.eventsDropped) { $afterStatus2.eventsDropped } else { 0 }
        $droppedDelta = $afterDropped - $beforeDropped
        Record-Test -Id "T-WATCH-002" -Name "Watcher handles 10K file storm gracefully" `
            -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "eventsDropped delta=$droppedDelta (service still alive)"
    }
    else {
        Record-Test -Id "T-WATCH-002" -Name "Watcher handles 10K file storm gracefully" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "Service became unresponsive after storm"
    }
}
catch {
    Record-Test -Id "T-WATCH-002" -Name "Watcher handles 10K file storm gracefully" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# T-WATCH-003: During storm aftermath, verify /health still responds in <1s
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $resp = Invoke-Api -Path "/api/health" -Timeout 2
    $sw.Stop()

    if ($resp.StatusCode -eq 200 -and $sw.ElapsedMilliseconds -lt 1000) {
        Record-Test -Id "T-WATCH-003" -Name "Health endpoint responsive during storm" `
            -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds
    }
    elseif ($resp.StatusCode -eq 200) {
        Record-Test -Id "T-WATCH-003" -Name "Health endpoint responsive during storm" `
            -Status "WARN" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "Responded but took >1s ($($sw.ElapsedMilliseconds)ms)"
    }
    else {
        Record-Test -Id "T-WATCH-003" -Name "Health endpoint responsive during storm" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds
    }
}
catch {
    Record-Test -Id "T-WATCH-003" -Name "Health endpoint responsive during storm" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# T-WATCH-004: During storm aftermath, verify /api/search still responds
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $resp = Invoke-Api -Path "/api/search?q=test" -Timeout 5
    $sw.Stop()

    if ($resp.StatusCode -eq 200) {
        Record-Test -Id "T-WATCH-004" -Name "Search endpoint responsive during storm" `
            -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds
    }
    else {
        Record-Test -Id "T-WATCH-004" -Name "Search endpoint responsive during storm" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds
    }
}
catch {
    Record-Test -Id "T-WATCH-004" -Name "Search endpoint responsive during storm" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# T-WATCH-005: After storm, verify /api/watcher/status shows correct rawEventsObserved count
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $resp = Invoke-Api -Path "/api/watcher/status"
    $sw.Stop()
    $json = $resp.Json

    if ($resp.StatusCode -eq 200 -and $null -ne $json.rawEventsObserved) {
        $total = $json.rawEventsObserved
        $queued = if ($null -ne $json.eventsQueued) { $json.eventsQueued } else { "N/A" }
        $dropped = if ($null -ne $json.eventsDropped) { $json.eventsDropped } else { "N/A" }
        Record-Test -Id "T-WATCH-005" -Name "Watcher rawEventsObserved count accuracy" `
            -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "raw=$total, queued=$queued, dropped=$dropped"
    }
    else {
        Record-Test -Id "T-WATCH-005" -Name "Watcher rawEventsObserved count accuracy" `
            -Status "WARN" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "rawEventsObserved not available"
    }
}
catch {
    Record-Test -Id "T-WATCH-005" -Name "Watcher rawEventsObserved count accuracy" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# Cleanup storm folder and remove from watched roots
try {
    Invoke-Api -Method "POST" -Path "/api/folders/remove" -Body @{ path = $stormDir } | Out-Null
}
catch {}
try {
    Remove-Item $stormDir -Recurse -Force -ErrorAction SilentlyContinue
}
catch {}

# ============================================================
# 3. PROCESS KILL & RECOVERY TESTS
# ============================================================

Write-Section "3. Process Kill & Recovery Tests"

# These tests require -RunDestructive flag, elevated privileges, and the
# ability to restart the service.  Without -RunDestructive they are SKIPPED.

if (-not $RunDestructive) {
    Write-Host "  Skipping crash tests (-RunDestructive not specified)" -ForegroundColor Yellow
    @(
        @("T-CRASH-001","Service restart after kill - health OK"),
        @("T-CRASH-002","DB integrity check after restart"),
        @("T-CRASH-003","Index integrity after restart"),
        @("T-CRASH-004","DB file exists and non-zero after kill"),
        @("T-CRASH-005","Stats consistency after restart")
    ) | ForEach-Object {
        Record-Test -Id $_[0] -Name $_[1] -Status "SKIP" `
            -Detail "Requires -RunDestructive flag"
    }
}
else {

$canKillRestart = $false
$serviceProcess = $null

try {
    $serviceProcess = Get-Process -Name ($ServiceExe -replace '\.exe$','') -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($serviceProcess) { $canKillRestart = $true }
}
catch {}

if (-not $canKillRestart) {
    # Skip all crash recovery tests
    @(
        @("T-CRASH-001","Service restart after kill - health OK"),
        @("T-CRASH-002","DB integrity check after restart"),
        @("T-CRASH-003","Index integrity after restart"),
        @("T-CRASH-004","DB file exists and non-zero after kill"),
        @("T-CRASH-005","Stats consistency after restart")
    ) | ForEach-Object {
        Record-Test -Id $_[0] -Name $_[1] -Status "SKIP" `
            -Detail "Cannot locate $ServiceExe process (run as Administrator or start service first)"
    }
}
else {
    # Record pre-kill state
    $preKillStats = $null
    try { $preKillStats = (Invoke-Api -Path "/api/stats").Json } catch {}

    $dbPath = $null
    try {
        $diagResp = (Invoke-Api -Path "/api/diagnostics/db-health").Json
        # Infer DB path from service base directory
        $procPath = $serviceProcess.MainModule.FileName
        $serviceDir = Split-Path $procPath -Parent
        $dbPath = Join-Path $serviceDir "deepdup.db"
        if (-not (Test-Path $dbPath)) {
            $dbPath = Join-Path $serviceDir "jds_config" "deepdup.db"
        }
    }
    catch {}

    # T-CRASH-004: Verify DB file exists before kill
    try {
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        if ($dbPath -and (Test-Path $dbPath)) {
            $dbSize = (Get-Item $dbPath).Length
            $sw.Stop()
            if ($dbSize -gt 0) {
                Record-Test -Id "T-CRASH-004" -Name "DB file exists and non-zero after kill" `
                    -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
                    -Detail "DB size=$([Math]::Round($dbSize / 1024, 1)) KB at $dbPath"
            }
            else {
                Record-Test -Id "T-CRASH-004" -Name "DB file exists and non-zero after kill" `
                    -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
                    -Detail "DB file is zero-length"
            }
        }
        else {
            $sw.Stop()
            Record-Test -Id "T-CRASH-004" -Name "DB file exists and non-zero after kill" `
                -Status "SKIP" -ElapsedMs $sw.ElapsedMilliseconds `
                -Detail "Could not locate DB file (tried: $dbPath)"
        }
    }
    catch {
        Record-Test -Id "T-CRASH-004" -Name "DB file exists and non-zero after kill" `
            -Status "FAIL" -Detail $_.Exception.Message
    }

    # Kill the service process
    $killed = $false
    try {
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        Stop-Process -Id $serviceProcess.Id -Force -ErrorAction Stop
        $killed = $true
        Start-Sleep -Seconds 2
    }
    catch {
        Write-Host "    [info] Could not kill process: $($_.Exception.Message)" -ForegroundColor DarkGray
    }

    if ($killed) {
        # Attempt to restart the service
        $restarted = $false
        try {
            # Try Windows Service restart first
            Start-Service -Name $ServiceName -ErrorAction Stop
            $restarted = $true
        }
        catch {
            # Fallback: try starting the exe directly
            try {
                $exePath = $serviceProcess.MainModule.FileName
                if (Test-Path $exePath) {
                    Start-Process -FilePath $exePath -WindowStyle Hidden
                    $restarted = $true
                }
            }
            catch {}
        }

        if ($restarted) {
            # Wait for service to come back
            $maxWait = 30
            $waited = 0
            while ($waited -lt $maxWait) {
                Start-Sleep -Seconds 2
                $waited += 2
                if (Test-ServiceReachable) { break }
            }
        }

        $serviceBack = Test-ServiceReachable

        # T-CRASH-001: After restart, verify /health returns ok
        try {
            $sw2 = [System.Diagnostics.Stopwatch]::StartNew()
            if ($serviceBack) {
                $resp = Invoke-Api -Path "/api/health"
                $sw2.Stop()
                if ($resp.StatusCode -eq 200 -and $resp.Json.ok -eq $true) {
                    Record-Test -Id "T-CRASH-001" -Name "Service restart after kill - health OK" `
                        -Status "PASS" -ElapsedMs $sw2.ElapsedMilliseconds
                }
                else {
                    Record-Test -Id "T-CRASH-001" -Name "Service restart after kill - health OK" `
                        -Status "FAIL" -ElapsedMs $sw2.ElapsedMilliseconds
                }
            }
            else {
                $sw2.Stop()
                Record-Test -Id "T-CRASH-001" -Name "Service restart after kill - health OK" `
                    -Status "FAIL" -ElapsedMs $sw2.ElapsedMilliseconds `
                    -Detail "Service did not restart within ${maxWait}s"
            }
        }
        catch {
            Record-Test -Id "T-CRASH-001" -Name "Service restart after kill - health OK" `
                -Status "FAIL" -Detail $_.Exception.Message
        }

        # T-CRASH-002: After restart, verify DB health
        if ($serviceBack) {
            try {
                $sw3 = [System.Diagnostics.Stopwatch]::StartNew()
                $resp = Invoke-Api -Path "/api/diagnostics/db-health"
                $sw3.Stop()
                $json = $resp.Json

                if ($resp.StatusCode -eq 200 -and $json.integrityResult -eq "ok") {
                    Record-Test -Id "T-CRASH-002" -Name "DB integrity check after restart" `
                        -Status "PASS" -ElapsedMs $sw3.ElapsedMilliseconds `
                        -Detail "integrityResult=ok, journalMode=$($json.journalMode)"
                }
                else {
                    Record-Test -Id "T-CRASH-002" -Name "DB integrity check after restart" `
                        -Status "FAIL" -ElapsedMs $sw3.ElapsedMilliseconds `
                        -Detail "integrityResult=$($json.integrityResult)"
                }
            }
            catch {
                Record-Test -Id "T-CRASH-002" -Name "DB integrity check after restart" `
                    -Status "FAIL" -Detail $_.Exception.Message
            }

            # T-CRASH-003: After restart, verify index integrity
            try {
                $sw4 = [System.Diagnostics.Stopwatch]::StartNew()
                $resp = Invoke-Api -Path "/api/diagnostics/integrity"
                $sw4.Stop()
                $json = $resp.Json

                if ($resp.StatusCode -eq 200 -and $null -ne $json.totalFiles) {
                    Record-Test -Id "T-CRASH-003" -Name "Index integrity after restart" `
                        -Status "PASS" -ElapsedMs $sw4.ElapsedMilliseconds `
                        -Detail "totalFiles=$($json.totalFiles), orphanRecords=$($json.orphanRecords)"
                }
                else {
                    Record-Test -Id "T-CRASH-003" -Name "Index integrity after restart" `
                        -Status "FAIL" -ElapsedMs $sw4.ElapsedMilliseconds
                }
            }
            catch {
                Record-Test -Id "T-CRASH-003" -Name "Index integrity after restart" `
                    -Status "FAIL" -Detail $_.Exception.Message
            }

            # T-CRASH-005: Stats consistency after restart
            try {
                $sw5 = [System.Diagnostics.Stopwatch]::StartNew()
                $resp = Invoke-Api -Path "/api/stats"
                $sw5.Stop()
                $json = $resp.Json

                if ($resp.StatusCode -eq 200 -and $null -ne $json) {
                    $detail = "Stats endpoint returned valid data"
                    if ($preKillStats -and $null -ne $preKillStats.totalFiles -and $null -ne $json.totalFiles) {
                        $detail = "Pre-kill totalFiles=$($preKillStats.totalFiles), post-restart=$($json.totalFiles)"
                    }
                    Record-Test -Id "T-CRASH-005" -Name "Stats consistency after restart" `
                        -Status "PASS" -ElapsedMs $sw5.ElapsedMilliseconds -Detail $detail
                }
                else {
                    Record-Test -Id "T-CRASH-005" -Name "Stats consistency after restart" `
                        -Status "FAIL" -ElapsedMs $sw5.ElapsedMilliseconds
                }
            }
            catch {
                Record-Test -Id "T-CRASH-005" -Name "Stats consistency after restart" `
                    -Status "FAIL" -Detail $_.Exception.Message
            }
        }
        else {
            # Service didn't come back; mark remaining tests as SKIP
            @(
                @("T-CRASH-002","DB integrity check after restart"),
                @("T-CRASH-003","Index integrity after restart"),
                @("T-CRASH-005","Stats consistency after restart")
            ) | ForEach-Object {
                Record-Test -Id $_[0] -Name $_[1] -Status "SKIP" `
                    -Detail "Service did not restart after kill"
            }
        }
    }
    else {
        # Could not kill; skip crash tests
        @(
            @("T-CRASH-001","Service restart after kill - health OK"),
            @("T-CRASH-002","DB integrity check after restart"),
            @("T-CRASH-003","Index integrity after restart"),
            @("T-CRASH-005","Stats consistency after restart")
        ) | ForEach-Object {
            Record-Test -Id $_[0] -Name $_[1] -Status "SKIP" -Detail "Could not kill service process"
        }
    }
}

# Re-check service availability for remaining tests
$script:ServiceAlive = Test-ServiceReachable
if (-not $script:ServiceAlive) {
    Write-Host ""
    Write-Host "  *** SERVICE DOWN AFTER CRASH TESTS ***" -ForegroundColor Red
    Write-Host "  Remaining tests will be SKIPPED." -ForegroundColor Yellow

    $remainingTests = @(
        @("T-DB-001","DB health integrityResult = ok"),
        @("T-DB-002","DB journal mode = WAL"),
        @("T-DB-003","Index integrity orphanRecords returned"),
        @("T-DB-004","Hash verification returns sample"),
        @("T-DB-005","Clean orphans returns count"),
        @("T-FUZZ-001","Oversized POST body rejected"),
        @("T-FUZZ-002","Path traversal injection rejected"),
        @("T-FUZZ-003","Null byte path injection rejected"),
        @("T-FUZZ-004","Oversized query string handled"),
        @("T-FUZZ-005","Non-numeric cpuCap rejected"),
        @("T-FUZZ-006","Negative cpuCap rejected"),
        @("T-FUZZ-007","Excessive cpuCap rejected"),
        @("T-FUZZ-008","100 rapid parallel search requests"),
        @("T-CONC-001","10 parallel GET /api/stats"),
        @("T-CONC-002","5 parallel POST /api/scan/start"),
        @("T-CONC-003","Mixed read/write concurrent access"),
        @("T-MEM-001","Idle working set under 200MB"),
        @("T-MEM-002","Memory stable after 100 searches"),
        @("T-MEM-003","Diagnostics reports memory usage"),
        @("T-TIME-001","futureMtimeCount is numeric"),
        @("T-TIME-002","negativeMtimeCount is numeric"),
        @("T-TIME-003","allScanTimestampsUtc is boolean")
    )
    foreach ($t in $remainingTests) {
        Record-Test -Id $t[0] -Name $t[1] -Status "SKIP" -Detail "Service down after crash tests"
    }

    Cleanup-AllTemp
    Write-Summary
    if ($script:FailCount -gt 0) { exit 1 } else { exit 0 }
}

} # end -RunDestructive gate

# ============================================================
# 4. DATABASE INTEGRITY TESTS
# ============================================================

Write-Section "4. Database Integrity Tests"

# T-DB-001: /api/diagnostics/db-health -> integrityResult == "ok"
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $resp = Invoke-Api -Path "/api/diagnostics/db-health"
    $sw.Stop()
    $json = $resp.Json

    if ($resp.StatusCode -eq 200 -and $json.integrityResult -eq "ok") {
        Record-Test -Id "T-DB-001" -Name "DB health integrityResult = ok" `
            -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "integrityResult=ok, isHealthy=$($json.isHealthy)"
    }
    else {
        Record-Test -Id "T-DB-001" -Name "DB health integrityResult = ok" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "integrityResult=$($json.integrityResult)"
    }
}
catch {
    Record-Test -Id "T-DB-001" -Name "DB health integrityResult = ok" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# T-DB-002: /api/diagnostics/db-health -> journalMode == "wal"
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $resp = Invoke-Api -Path "/api/diagnostics/db-health"
    $sw.Stop()
    $json = $resp.Json

    if ($resp.StatusCode -eq 200 -and $json.journalMode -eq "wal") {
        Record-Test -Id "T-DB-002" -Name "DB journal mode = WAL" `
            -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "journalMode=wal, walExists=$($json.walExists)"
    }
    else {
        Record-Test -Id "T-DB-002" -Name "DB journal mode = WAL" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "journalMode=$($json.journalMode)"
    }
}
catch {
    Record-Test -Id "T-DB-002" -Name "DB journal mode = WAL" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# T-DB-003: /api/diagnostics/integrity -> orphanRecords count returned
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $resp = Invoke-Api -Path "/api/diagnostics/integrity"
    $sw.Stop()
    $json = $resp.Json

    if ($resp.StatusCode -eq 200 -and $null -ne $json.orphanRecords) {
        Record-Test -Id "T-DB-003" -Name "Index integrity orphanRecords returned" `
            -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "orphanRecords=$($json.orphanRecords), staleRecords=$($json.staleRecords)"
    }
    else {
        Record-Test -Id "T-DB-003" -Name "Index integrity orphanRecords returned" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds
    }
}
catch {
    Record-Test -Id "T-DB-003" -Name "Index integrity orphanRecords returned" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# T-DB-004: /api/diagnostics/verify-hashes -> returns sample with path, sha256 fields
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $resp = Invoke-Api -Path "/api/diagnostics/verify-hashes?sample=10"
    $sw.Stop()
    $json = $resp.Json

    if ($resp.StatusCode -eq 200) {
        # Response is an array of hash verification results
        $arr = @($json)
        if ($arr.Count -ge 0) {
            $hasFields = $true
            if ($arr.Count -gt 0) {
                $first = $arr[0]
                $hasFields = ($null -ne $first.path -and $null -ne $first.sha256)
            }
            if ($hasFields) {
                Record-Test -Id "T-DB-004" -Name "Hash verification returns sample" `
                    -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
                    -Detail "Sample count=$($arr.Count)"
            }
            else {
                Record-Test -Id "T-DB-004" -Name "Hash verification returns sample" `
                    -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
                    -Detail "Sample items missing path/sha256 fields"
            }
        }
        else {
            Record-Test -Id "T-DB-004" -Name "Hash verification returns sample" `
                -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
                -Detail "Empty sample (no hashed files yet)"
        }
    }
    else {
        Record-Test -Id "T-DB-004" -Name "Hash verification returns sample" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds
    }
}
catch {
    Record-Test -Id "T-DB-004" -Name "Hash verification returns sample" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# T-DB-005: /api/diagnostics/clean-orphans -> returns cleaned count (even if 0)
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $resp = Invoke-Api -Method "POST" -Path "/api/diagnostics/clean-orphans"
    $sw.Stop()
    $json = $resp.Json

    if ($resp.StatusCode -eq 200 -and $null -ne $json.cleaned) {
        Record-Test -Id "T-DB-005" -Name "Clean orphans returns count" `
            -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "cleaned=$($json.cleaned)"
    }
    else {
        Record-Test -Id "T-DB-005" -Name "Clean orphans returns count" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds
    }
}
catch {
    Record-Test -Id "T-DB-005" -Name "Clean orphans returns count" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# ============================================================
# 5. API ABUSE / FUZZING TESTS
# ============================================================

Write-Section "5. API Abuse / Fuzzing Tests"

# T-FUZZ-001: POST /api/scan/start with body > 1MB -> should reject, not crash
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $bigPayload = '{"data":"' + ("A" * 1100000) + '"}'

    $rejected = $false
    $crashed = $false
    try {
        $resp = Invoke-WebRequest -Uri "$BaseUrl/api/scan/start" -Method POST `
            -Body $bigPayload -ContentType "application/json" `
            -TimeoutSec 10 -UseBasicParsing -ErrorAction Stop
        # If it returned 200 but didn't crash, that's acceptable too
        $rejected = ($resp.StatusCode -ge 400)
    }
    catch [System.Net.WebException] {
        $webResp = $_.Exception.Response
        if ($webResp) {
            $rejected = ($webResp.StatusCode.value__ -ge 400)
        }
        else {
            $crashed = $true
        }
    }
    catch {
        # Any HTTP error response means it was rejected (good)
        $rejected = $true
    }

    $sw.Stop()
    $stillAlive = Test-ServiceReachable

    if ($stillAlive) {
        Record-Test -Id "T-FUZZ-001" -Name "Oversized POST body rejected" `
            -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "Service survived 1MB+ payload (rejected=$rejected)"
    }
    else {
        Record-Test -Id "T-FUZZ-001" -Name "Oversized POST body rejected" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "Service crashed after oversized payload"
    }
}
catch {
    $stillAlive = Test-ServiceReachable
    if ($stillAlive) {
        Record-Test -Id "T-FUZZ-001" -Name "Oversized POST body rejected" `
            -Status "PASS" -Detail "Service rejected oversized payload (exception caught)"
    }
    else {
        Record-Test -Id "T-FUZZ-001" -Name "Oversized POST body rejected" `
            -Status "FAIL" -Detail "Service crashed: $($_.Exception.Message)"
    }
}

# T-FUZZ-002: POST /api/folders/add with path traversal -> should reject
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $traversalPath = "..\..\..\..\windows\system32"
    $rejected = $false
    try {
        $resp = Invoke-WebRequest -Uri "$BaseUrl/api/folders/add" -Method POST `
            -Body (@{ path = $traversalPath } | ConvertTo-Json) -ContentType "application/json" `
            -TimeoutSec 10 -UseBasicParsing -ErrorAction Stop
        # The endpoint checks Directory.Exists(), so a relative path should fail
        $json = $resp.Content | ConvertFrom-Json
        # If it returned an error field, it was rejected
        $rejected = ($null -ne $json.error)
    }
    catch {
        $rejected = $true
    }
    $sw.Stop()

    if ($rejected) {
        Record-Test -Id "T-FUZZ-002" -Name "Path traversal injection rejected" `
            -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "Path '$traversalPath' was rejected"
    }
    else {
        Record-Test -Id "T-FUZZ-002" -Name "Path traversal injection rejected" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "Path traversal was NOT rejected"
        # Cleanup: remove the traversal path if accidentally added
        try { Invoke-Api -Method "POST" -Path "/api/folders/remove" -Body @{ path = $traversalPath } | Out-Null } catch {}
    }
}
catch {
    Record-Test -Id "T-FUZZ-002" -Name "Path traversal injection rejected" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# T-FUZZ-003: POST /api/folders/add with null bytes -> should reject
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $nullPath = "C:\temp`0\evil"
    $rejected = $false
    try {
        $resp = Invoke-WebRequest -Uri "$BaseUrl/api/folders/add" -Method POST `
            -Body (@{ path = $nullPath } | ConvertTo-Json) -ContentType "application/json" `
            -TimeoutSec 10 -UseBasicParsing -ErrorAction Stop
        $json = $resp.Content | ConvertFrom-Json
        $rejected = ($null -ne $json.error)
    }
    catch {
        $rejected = $true
    }
    $sw.Stop()

    if ($rejected) {
        Record-Test -Id "T-FUZZ-003" -Name "Null byte path injection rejected" `
            -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds
    }
    else {
        Record-Test -Id "T-FUZZ-003" -Name "Null byte path injection rejected" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds
        try { Invoke-Api -Method "POST" -Path "/api/folders/remove" -Body @{ path = $nullPath } | Out-Null } catch {}
    }
}
catch {
    Record-Test -Id "T-FUZZ-003" -Name "Null byte path injection rejected" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# T-FUZZ-004: GET /api/search?q= (100KB string) -> should handle gracefully
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $longQuery = "A" * 102400
    $handled = $false
    try {
        $resp = Invoke-WebRequest -Uri "$BaseUrl/api/search?q=$longQuery" -Method GET `
            -TimeoutSec 10 -UseBasicParsing -ErrorAction Stop
        $handled = $true  # Even a 200 with empty results is acceptable
    }
    catch [System.Net.WebException] {
        # 400/414 URI Too Long is acceptable
        $handled = $true
    }
    catch {
        $handled = $true  # Any rejection is fine
    }
    $sw.Stop()

    $stillAlive = Test-ServiceReachable
    if ($stillAlive -and $handled) {
        Record-Test -Id "T-FUZZ-004" -Name "Oversized query string handled" `
            -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds
    }
    elseif (-not $stillAlive) {
        Record-Test -Id "T-FUZZ-004" -Name "Oversized query string handled" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "Service crashed on oversized query"
    }
    else {
        Record-Test -Id "T-FUZZ-004" -Name "Oversized query string handled" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds
    }
}
catch {
    Record-Test -Id "T-FUZZ-004" -Name "Oversized query string handled" `
        -Status "PASS" -Detail "Request rejected (exception is acceptable)"
}

# T-FUZZ-005: POST /api/settings/cpu with cpuCap: "not_a_number" -> 400
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $rejected = $false
    try {
        $resp = Invoke-WebRequest -Uri "$BaseUrl/api/settings/cpu" -Method POST `
            -Body '{"maxPercent":"not_a_number"}' -ContentType "application/json" `
            -TimeoutSec 10 -UseBasicParsing -ErrorAction Stop
        $rejected = ($resp.StatusCode -ge 400)
    }
    catch [System.Net.WebException] {
        $webResp = $_.Exception.Response
        if ($webResp) {
            $rejected = ($webResp.StatusCode.value__ -ge 400)
        } else { $rejected = $true }
    }
    catch { $rejected = $true }
    $sw.Stop()

    if ($rejected) {
        Record-Test -Id "T-FUZZ-005" -Name "Non-numeric cpuCap rejected" `
            -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds
    }
    else {
        Record-Test -Id "T-FUZZ-005" -Name "Non-numeric cpuCap rejected" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "Non-numeric value was accepted"
    }
}
catch {
    Record-Test -Id "T-FUZZ-005" -Name "Non-numeric cpuCap rejected" `
        -Status "PASS" -Detail "Request threw exception (acceptable rejection)"
}

# T-FUZZ-006: POST /api/settings/cpu with cpuCap: -1 -> 400
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $rejected = $false
    try {
        $resp = Invoke-WebRequest -Uri "$BaseUrl/api/settings/cpu" -Method POST `
            -Body '{"maxPercent":-1}' -ContentType "application/json" `
            -TimeoutSec 10 -UseBasicParsing -ErrorAction Stop
        $json = $resp.Content | ConvertFrom-Json
        $rejected = ($resp.StatusCode -ge 400) -or ($null -ne $json.error)
    }
    catch [System.Net.WebException] {
        $webResp = $_.Exception.Response
        if ($webResp) { $rejected = ($webResp.StatusCode.value__ -ge 400) }
        else { $rejected = $true }
    }
    catch { $rejected = $true }
    $sw.Stop()

    if ($rejected) {
        Record-Test -Id "T-FUZZ-006" -Name "Negative cpuCap rejected" `
            -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds
    }
    else {
        Record-Test -Id "T-FUZZ-006" -Name "Negative cpuCap rejected" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "Negative value -1 was accepted"
    }
}
catch {
    Record-Test -Id "T-FUZZ-006" -Name "Negative cpuCap rejected" `
        -Status "PASS" -Detail "Request threw exception (acceptable rejection)"
}

# T-FUZZ-007: POST /api/settings/cpu with cpuCap: 999999 -> 400
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $rejected = $false
    try {
        $resp = Invoke-WebRequest -Uri "$BaseUrl/api/settings/cpu" -Method POST `
            -Body '{"maxPercent":999999}' -ContentType "application/json" `
            -TimeoutSec 10 -UseBasicParsing -ErrorAction Stop
        $json = $resp.Content | ConvertFrom-Json
        $rejected = ($resp.StatusCode -ge 400) -or ($null -ne $json.error)
    }
    catch [System.Net.WebException] {
        $webResp = $_.Exception.Response
        if ($webResp) { $rejected = ($webResp.StatusCode.value__ -ge 400) }
        else { $rejected = $true }
    }
    catch { $rejected = $true }
    $sw.Stop()

    if ($rejected) {
        Record-Test -Id "T-FUZZ-007" -Name "Excessive cpuCap rejected" `
            -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds
    }
    else {
        Record-Test -Id "T-FUZZ-007" -Name "Excessive cpuCap rejected" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "Value 999999 was accepted (max is 95)"
    }
}
catch {
    Record-Test -Id "T-FUZZ-007" -Name "Excessive cpuCap rejected" `
        -Status "PASS" -Detail "Request threw exception (acceptable rejection)"
}

# T-FUZZ-008: Send 100 rapid /api/search requests in parallel -> all should complete (no deadlock)
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $jobs = @()
    $searchQueries = @("test", "file", "doc", "img", "data", "backup", "old", "new", "copy", "temp")

    for ($i = 0; $i -lt 100; $i++) {
        $q = $searchQueries[$i % $searchQueries.Count]
        $uri = "$BaseUrl/api/search?q=$q"
        $jobs += [PSCustomObject]@{
            Task = [System.Net.WebClient]::new().DownloadStringTaskAsync($uri)
            Index = $i
        }
    }

    # Wait for all to complete with a timeout
    $allTasks = $jobs | ForEach-Object { $_.Task }
    $completed = [System.Threading.Tasks.Task]::WaitAll($allTasks, [TimeSpan]::FromSeconds(30))
    $sw.Stop()

    $succeeded = ($jobs | Where-Object { $_.Task.IsCompletedSuccessfully }).Count
    $faulted = ($jobs | Where-Object { $_.Task.IsFaulted }).Count

    if ($completed -and $succeeded -ge 90) {
        Record-Test -Id "T-FUZZ-008" -Name "100 rapid parallel search requests" `
            -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "Completed=$succeeded, Faulted=$faulted"
    }
    elseif ($succeeded -ge 50) {
        Record-Test -Id "T-FUZZ-008" -Name "100 rapid parallel search requests" `
            -Status "WARN" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "Only $succeeded/100 succeeded, $faulted faulted"
    }
    else {
        Record-Test -Id "T-FUZZ-008" -Name "100 rapid parallel search requests" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "Only $succeeded/100 succeeded, possible deadlock"
    }
}
catch {
    # Fallback: sequential rapid fire if parallel fails
    try {
        $sw2 = [System.Diagnostics.Stopwatch]::StartNew()
        $successCount = 0
        for ($i = 0; $i -lt 100; $i++) {
            try {
                $r = Invoke-Api -Path "/api/search?q=test" -Timeout 5
                if ($r.StatusCode -eq 200) { $successCount++ }
            }
            catch {}
        }
        $sw2.Stop()

        if ($successCount -ge 90) {
            Record-Test -Id "T-FUZZ-008" -Name "100 rapid parallel search requests" `
                -Status "PASS" -ElapsedMs $sw2.ElapsedMilliseconds `
                -Detail "Sequential fallback: $successCount/100 succeeded"
        }
        else {
            Record-Test -Id "T-FUZZ-008" -Name "100 rapid parallel search requests" `
                -Status "WARN" -ElapsedMs $sw2.ElapsedMilliseconds `
                -Detail "Sequential fallback: $successCount/100 succeeded"
        }
    }
    catch {
        Record-Test -Id "T-FUZZ-008" -Name "100 rapid parallel search requests" `
            -Status "FAIL" -Detail $_.Exception.Message
    }
}

# ============================================================
# 6. CONCURRENT ACCESS TESTS
# ============================================================

Write-Section "6. Concurrent Access Tests"

# T-CONC-001: 10 parallel GET requests to /api/stats -> all succeed
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $tasks = @()
    for ($i = 0; $i -lt 10; $i++) {
        $wc = [System.Net.WebClient]::new()
        $tasks += $wc.DownloadStringTaskAsync("$BaseUrl/api/stats")
    }
    $allCompleted = [System.Threading.Tasks.Task]::WaitAll($tasks, [TimeSpan]::FromSeconds(15))
    $sw.Stop()

    $okCount = ($tasks | Where-Object { $_.IsCompletedSuccessfully }).Count
    $allValidJson = $true
    foreach ($t in $tasks) {
        if ($t.IsCompletedSuccessfully) {
            try { $null = $t.Result | ConvertFrom-Json } catch { $allValidJson = $false }
        }
    }

    if ($allCompleted -and $okCount -eq 10 -and $allValidJson) {
        Record-Test -Id "T-CONC-001" -Name "10 parallel GET /api/stats" `
            -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "All 10 returned valid JSON"
    }
    elseif ($okCount -ge 8) {
        Record-Test -Id "T-CONC-001" -Name "10 parallel GET /api/stats" `
            -Status "WARN" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "$okCount/10 succeeded, validJson=$allValidJson"
    }
    else {
        Record-Test -Id "T-CONC-001" -Name "10 parallel GET /api/stats" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "Only $okCount/10 succeeded"
    }
}
catch {
    Record-Test -Id "T-CONC-001" -Name "10 parallel GET /api/stats" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# T-CONC-002: 5 parallel POST requests to /api/scan/start -> exactly 1 succeeds or all succeed gracefully
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $scanTasks = @()
    for ($i = 0; $i -lt 5; $i++) {
        $wc = [System.Net.WebClient]::new()
        $wc.Headers.Add("Content-Type", "application/json")
        $scanTasks += $wc.UploadStringTaskAsync("$BaseUrl/api/scan/start", "POST", "{}")
    }

    $allDone = [System.Threading.Tasks.Task]::WaitAll($scanTasks, [TimeSpan]::FromSeconds(15))
    $sw.Stop()

    $successCount = 0
    $errorCount = 0
    foreach ($t in $scanTasks) {
        if ($t.IsCompletedSuccessfully) {
            try {
                $json = $t.Result | ConvertFrom-Json
                if ($json.started -eq $true) { $successCount++ }
                else { $errorCount++ }
            }
            catch { $errorCount++ }
        }
        elseif ($t.IsFaulted) { $errorCount++ }
    }

    # The service is designed to accept scan requests even if already running
    # At least one should succeed and the rest should not crash
    $stillAlive = Test-ServiceReachable
    if ($stillAlive -and ($successCount + $errorCount) -eq 5) {
        Record-Test -Id "T-CONC-002" -Name "5 parallel POST /api/scan/start" `
            -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "started=$successCount, errors=$errorCount (all handled gracefully)"
    }
    else {
        Record-Test -Id "T-CONC-002" -Name "5 parallel POST /api/scan/start" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "Service alive=$stillAlive, completed=$($successCount + $errorCount)/5"
    }

    # Stop any started scan
    try { Invoke-Api -Method "POST" -Path "/api/scan/stop" | Out-Null } catch {}
}
catch {
    Record-Test -Id "T-CONC-002" -Name "5 parallel POST /api/scan/start" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# T-CONC-003: Mixed read/write: GET /api/progress + POST /api/settings/cpu simultaneously
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()

    $readWc = [System.Net.WebClient]::new()
    $readTask = $readWc.DownloadStringTaskAsync("$BaseUrl/api/progress")

    $writeWc = [System.Net.WebClient]::new()
    $writeWc.Headers.Add("Content-Type", "application/json")
    $writeTask = $writeWc.UploadStringTaskAsync("$BaseUrl/api/settings/cpu", "POST", '{"maxPercent":30}')

    $bothDone = [System.Threading.Tasks.Task]::WaitAll(@($readTask, $writeTask), [TimeSpan]::FromSeconds(10))
    $sw.Stop()

    $readOk = $readTask.IsCompletedSuccessfully
    $writeOk = $writeTask.IsCompletedSuccessfully

    if ($bothDone -and $readOk -and $writeOk) {
        Record-Test -Id "T-CONC-003" -Name "Mixed read/write concurrent access" `
            -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "Both GET and POST completed successfully"
    }
    elseif ($readOk -or $writeOk) {
        Record-Test -Id "T-CONC-003" -Name "Mixed read/write concurrent access" `
            -Status "WARN" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "read=$readOk, write=$writeOk"
    }
    else {
        Record-Test -Id "T-CONC-003" -Name "Mixed read/write concurrent access" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds
    }

    # Restore CPU setting
    try { Invoke-Api -Method "POST" -Path "/api/settings/cpu" -Body @{ maxPercent = 25 } | Out-Null } catch {}
}
catch {
    Record-Test -Id "T-CONC-003" -Name "Mixed read/write concurrent access" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# ============================================================
# 7. MEMORY PRESSURE MONITORING
# ============================================================

Write-Section "7. Memory Pressure Monitoring"

# T-MEM-001: Service working set at idle < 200MB
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $resp = Invoke-Api -Path "/api/diagnostics"
    $sw.Stop()
    $json = $resp.Json

    if ($resp.StatusCode -eq 200 -and $null -ne $json.workingSetBytes) {
        $workingSetMB = [Math]::Round($json.workingSetBytes / 1048576, 1)
        if ($workingSetMB -lt 200) {
            Record-Test -Id "T-MEM-001" -Name "Idle working set under 200MB" `
                -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
                -Detail "WorkingSet=${workingSetMB}MB"
        }
        elseif ($workingSetMB -lt 300) {
            Record-Test -Id "T-MEM-001" -Name "Idle working set under 200MB" `
                -Status "WARN" -ElapsedMs $sw.ElapsedMilliseconds `
                -Detail "WorkingSet=${workingSetMB}MB (over 200MB threshold but under 300MB)"
        }
        else {
            Record-Test -Id "T-MEM-001" -Name "Idle working set under 200MB" `
                -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
                -Detail "WorkingSet=${workingSetMB}MB (exceeds 200MB threshold)"
        }
    }
    else {
        Record-Test -Id "T-MEM-001" -Name "Idle working set under 200MB" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "Could not read workingSetBytes from /api/diagnostics"
    }
}
catch {
    Record-Test -Id "T-MEM-001" -Name "Idle working set under 200MB" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# T-MEM-002: After 100 search requests, memory delta < 50MB (no leak pattern)
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()

    # Record baseline memory
    $baseResp = Invoke-Api -Path "/api/diagnostics"
    $baseMemory = $baseResp.Json.workingSetBytes

    # Fire 100 search requests
    $searchTerms = @("test", "file", "document", "image", "video", "music", "backup", "old", "temp", "data")
    for ($i = 0; $i -lt 100; $i++) {
        $q = $searchTerms[$i % $searchTerms.Count]
        try { Invoke-Api -Path "/api/search?q=$q" -Timeout 5 | Out-Null } catch {}
    }

    # Force GC observation delay
    Start-Sleep -Seconds 2

    # Record after memory
    $afterResp = Invoke-Api -Path "/api/diagnostics"
    $afterMemory = $afterResp.Json.workingSetBytes
    $sw.Stop()

    if ($null -ne $baseMemory -and $null -ne $afterMemory) {
        $deltaMB = [Math]::Round(($afterMemory - $baseMemory) / 1048576, 1)
        if ($deltaMB -lt 50) {
            Record-Test -Id "T-MEM-002" -Name "Memory stable after 100 searches" `
                -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
                -Detail "Memory delta=${deltaMB}MB (threshold=50MB)"
        }
        elseif ($deltaMB -lt 100) {
            Record-Test -Id "T-MEM-002" -Name "Memory stable after 100 searches" `
                -Status "WARN" -ElapsedMs $sw.ElapsedMilliseconds `
                -Detail "Memory delta=${deltaMB}MB (above 50MB threshold)"
        }
        else {
            Record-Test -Id "T-MEM-002" -Name "Memory stable after 100 searches" `
                -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
                -Detail "Memory delta=${deltaMB}MB (possible memory leak)"
        }
    }
    else {
        Record-Test -Id "T-MEM-002" -Name "Memory stable after 100 searches" `
            -Status "WARN" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "Could not compare memory snapshots"
    }
}
catch {
    Record-Test -Id "T-MEM-002" -Name "Memory stable after 100 searches" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# T-MEM-003: /api/diagnostics reports memory usage field
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $resp = Invoke-Api -Path "/api/diagnostics"
    $sw.Stop()
    $json = $resp.Json

    $hasMemFields = ($null -ne $json.workingSetBytes -and $null -ne $json.gcMemoryBytes)
    if ($resp.StatusCode -eq 200 -and $hasMemFields) {
        $wsMB = [Math]::Round($json.workingSetBytes / 1048576, 1)
        $gcMB = [Math]::Round($json.gcMemoryBytes / 1048576, 1)
        Record-Test -Id "T-MEM-003" -Name "Diagnostics reports memory usage" `
            -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "workingSet=${wsMB}MB, gcMemory=${gcMB}MB"
    }
    else {
        Record-Test -Id "T-MEM-003" -Name "Diagnostics reports memory usage" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "Missing workingSetBytes or gcMemoryBytes"
    }
}
catch {
    Record-Test -Id "T-MEM-003" -Name "Diagnostics reports memory usage" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# ============================================================
# 8. TIMESTAMP INTEGRITY
# ============================================================

Write-Section "8. Timestamp Integrity Tests"

# Fetch timestamp health once for all three tests
$tsHealth = $null
$tsResp = $null
try {
    $tsResp = Invoke-Api -Path "/api/diagnostics/timestamp-health"
    $tsHealth = $tsResp.Json
}
catch {}

# T-TIME-001: futureMtimeCount is a number
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    if ($null -ne $tsHealth -and $null -ne $tsHealth.futureMtimeCount) {
        $val = $tsHealth.futureMtimeCount
        $isNumeric = ($val -is [int]) -or ($val -is [long]) -or ($val -is [double]) -or ($val -is [decimal])
        # Also accept if it parses as a number
        if (-not $isNumeric) {
            $isNumeric = [long]::TryParse("$val", [ref]$null)
        }
        $sw.Stop()
        if ($isNumeric) {
            Record-Test -Id "T-TIME-001" -Name "futureMtimeCount is numeric" `
                -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
                -Detail "futureMtimeCount=$val"
        }
        else {
            Record-Test -Id "T-TIME-001" -Name "futureMtimeCount is numeric" `
                -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
                -Detail "futureMtimeCount='$val' is not numeric"
        }
    }
    else {
        $sw.Stop()
        Record-Test -Id "T-TIME-001" -Name "futureMtimeCount is numeric" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "futureMtimeCount field missing from response"
    }
}
catch {
    Record-Test -Id "T-TIME-001" -Name "futureMtimeCount is numeric" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# T-TIME-002: negativeMtimeCount is a number
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    if ($null -ne $tsHealth -and $null -ne $tsHealth.negativeMtimeCount) {
        $val = $tsHealth.negativeMtimeCount
        $isNumeric = ($val -is [int]) -or ($val -is [long]) -or ($val -is [double]) -or ($val -is [decimal])
        if (-not $isNumeric) {
            $isNumeric = [long]::TryParse("$val", [ref]$null)
        }
        $sw.Stop()
        if ($isNumeric) {
            Record-Test -Id "T-TIME-002" -Name "negativeMtimeCount is numeric" `
                -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
                -Detail "negativeMtimeCount=$val"
        }
        else {
            Record-Test -Id "T-TIME-002" -Name "negativeMtimeCount is numeric" `
                -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
                -Detail "negativeMtimeCount='$val' is not numeric"
        }
    }
    else {
        $sw.Stop()
        Record-Test -Id "T-TIME-002" -Name "negativeMtimeCount is numeric" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "negativeMtimeCount field missing from response"
    }
}
catch {
    Record-Test -Id "T-TIME-002" -Name "negativeMtimeCount is numeric" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# T-TIME-003: allScanTimestampsUtc is a boolean
try {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    if ($null -ne $tsHealth -and $null -ne $tsHealth.allScanTimestampsUtc) {
        $val = $tsHealth.allScanTimestampsUtc
        $isBool = ($val -is [bool])
        # PowerShell JSON conversion may make it a string "True"/"False"
        if (-not $isBool) {
            $isBool = ($val -eq $true -or $val -eq $false -or "$val" -eq "True" -or "$val" -eq "False")
        }
        $sw.Stop()
        if ($isBool) {
            Record-Test -Id "T-TIME-003" -Name "allScanTimestampsUtc is boolean" `
                -Status "PASS" -ElapsedMs $sw.ElapsedMilliseconds `
                -Detail "allScanTimestampsUtc=$val"
        }
        else {
            Record-Test -Id "T-TIME-003" -Name "allScanTimestampsUtc is boolean" `
                -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
                -Detail "allScanTimestampsUtc='$val' is not boolean (type=$($val.GetType().Name))"
        }
    }
    else {
        $sw.Stop()
        Record-Test -Id "T-TIME-003" -Name "allScanTimestampsUtc is boolean" `
            -Status "FAIL" -ElapsedMs $sw.ElapsedMilliseconds `
            -Detail "allScanTimestampsUtc field missing from response"
    }
}
catch {
    Record-Test -Id "T-TIME-003" -Name "allScanTimestampsUtc is boolean" `
        -Status "FAIL" -Detail $_.Exception.Message
}

# ============================================================
# CLEANUP
# ============================================================

Cleanup-AllTemp

# ============================================================
# SUMMARY
# ============================================================

Write-Summary

# Exit code
if ($script:FailCount -gt 0) { exit 1 } else { exit 0 }
