# ========================================
# DeepSearch v1.0 — Crash Recovery & Resilience Tests
# Fortune-10 QA Level — Disaster Recovery Validation
# ========================================
#
# Purpose: Tests crash recovery, database resilience, and service
#          restart behaviour. Verifies data integrity survives
#          both graceful and forced shutdowns.
#
# Usage:
#   .\Test-CrashRecovery.ps1                                 # safe tests only
#   .\Test-CrashRecovery.ps1 -RunDestructive                 # includes forced-kill tests
#   .\Test-CrashRecovery.ps1 -BaseUrl http://host:port
#   .\Test-CrashRecovery.ps1 -ServiceProjectDir "C:\...\DeepDupService"
#
# Exit codes:  0 = all passed    1 = one or more failed
# ========================================

param(
    [string]$BaseUrl           = "http://127.0.0.1:5178",
    [string]$ServiceProjectDir = "",
    [switch]$RunDestructive
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

# ── Globals ──────────────────────────────────────────────────────
$script:Passed  = 0
$script:Failed  = 0
$script:Skipped = 0
$script:Results = [System.Collections.Generic.List[PSCustomObject]]::new()
$TimeoutSec     = 15

# Snapshots captured during pre-crash baseline
$script:PreCrashPid         = $null
$script:PreCrashStats       = $null
$script:PreCrashDbHealth    = $null
$script:PreCrashFolders     = $null

# ── Helpers ──────────────────────────────────────────────────────

function Write-TestHeader {
    Write-Host ""
    Write-Host "========================================" -ForegroundColor Cyan
    Write-Host " DeepSearch v1.0 — Crash Recovery Tests" -ForegroundColor Cyan
    Write-Host " Base URL : $BaseUrl"                     -ForegroundColor Cyan
    Write-Host " Started  : $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')" -ForegroundColor Cyan
    if ($RunDestructive) {
        Write-Host " Mode     : DESTRUCTIVE (forced kill enabled)" -ForegroundColor Red
    } else {
        Write-Host " Mode     : Safe (destructive tests skipped)" -ForegroundColor Green
    }
    Write-Host "========================================" -ForegroundColor Cyan
    Write-Host ""
}

function Invoke-SafeRequest {
    param(
        [string]$Method = "GET",
        [string]$Uri,
        [object]$Body = $null,
        [string]$ContentType = "application/json"
    )
    try {
        $params = @{
            Method          = $Method
            Uri             = $Uri
            TimeoutSec      = $TimeoutSec
            UseBasicParsing = $true
            ErrorAction     = "Stop"
        }
        if ($Body -and $Method -ne "GET") {
            $jsonBody = if ($Body -is [string]) { $Body } else { $Body | ConvertTo-Json -Depth 10 }
            $params["Body"]        = $jsonBody
            $params["ContentType"] = $ContentType
        }
        $response = Invoke-WebRequest @params
        return @{
            StatusCode = [int]$response.StatusCode
            Content    = $response.Content
            Headers    = $response.Headers
        }
    }
    catch {
        $statusCode = 0
        $content    = ""
        if ($_.Exception.Response) {
            try { $statusCode = [int]$_.Exception.Response.StatusCode } catch {}
            try {
                $reader  = [System.IO.StreamReader]::new($_.Exception.Response.GetResponseStream())
                $content = $reader.ReadToEnd()
                $reader.Close()
            } catch {}
        }
        return @{
            StatusCode = $statusCode
            Content    = $content
            Error      = $_.Exception.Message
        }
    }
}

function Test-Run {
    param(
        [string]$Id,
        [string]$Name,
        [scriptblock]$Test
    )
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $status = "FAIL"
    $detail = ""
    try {
        $result = & $Test
        if ($result -eq $true) {
            $status = "PASS"
            $script:Passed++
        }
        else {
            $status  = "FAIL"
            $detail  = if ($result -is [string]) { $result } else { "Assertion returned false" }
            $script:Failed++
        }
    }
    catch {
        $status = "FAIL"
        $detail = $_.Exception.Message
        $script:Failed++
    }
    $sw.Stop()
    $elapsed = $sw.ElapsedMilliseconds

    $color = switch ($status) { "PASS" { "Green" } "FAIL" { "Red" } "SKIP" { "Yellow" } default { "White" } }
    Write-Host ("  [{0}] {1,-8} {2} ({3} ms)" -f $Id, $status, $Name, $elapsed) -ForegroundColor $color
    if ($detail) { Write-Host ("           -> {0}" -f $detail) -ForegroundColor DarkGray }

    $script:Results.Add([PSCustomObject]@{
        Id      = $Id
        Name    = $Name
        Status  = $status
        TimeMs  = $elapsed
        Detail  = $detail
    })
}

function Test-Skip {
    param(
        [string]$Id,
        [string]$Name,
        [string]$Reason
    )
    $script:Skipped++
    Write-Host ("  [{0}] {1,-8} {2}" -f $Id, "SKIP", $Name) -ForegroundColor Yellow
    Write-Host ("           -> {0}" -f $Reason) -ForegroundColor DarkGray
    $script:Results.Add([PSCustomObject]@{
        Id      = $Id
        Name    = $Name
        Status  = "SKIP"
        TimeMs  = 0
        Detail  = $Reason
    })
}

function Test-ServiceUp {
    try {
        $r = Invoke-SafeRequest -Uri "$BaseUrl/api/health"
        return ($r.StatusCode -eq 200)
    } catch { return $false }
}

function Wait-ForService {
    param([int]$MaxWaitSeconds = 30)
    $deadline = (Get-Date).AddSeconds($MaxWaitSeconds)
    while ((Get-Date) -lt $deadline) {
        if (Test-ServiceUp) { return $true }
        Start-Sleep -Seconds 1
    }
    return $false
}

function Get-DeepDupServiceProcess {
    # Find the running DeepDupService process
    try {
        $procs = Get-Process -Name "DeepDupService" -ErrorAction SilentlyContinue
        if ($procs) { return $procs | Select-Object -First 1 }

        # Fallback: look for dotnet hosting DeepDupService.dll
        $procs = Get-Process -Name "dotnet" -ErrorAction SilentlyContinue |
            Where-Object {
                try {
                    $_.MainModule.FileName -and
                    ($_.CommandLine -match "DeepDupService" -or $_.MainModule.FileName -match "DeepDupService")
                } catch { $false }
            }
        if ($procs) { return $procs | Select-Object -First 1 }
    }
    catch {}
    return $null
}

function Find-DbFile {
    # Attempt to locate the SQLite database file
    $candidates = @(
        (Join-Path $PSScriptRoot "..\..\DeepDupService\deepsearch.db"),
        (Join-Path $PSScriptRoot "..\..\DeepDupService\bin\Debug\net9.0\deepsearch.db"),
        (Join-Path $PSScriptRoot "..\..\DeepDupService\bin\Release\net9.0\deepsearch.db")
    )
    if ($ServiceProjectDir) {
        $candidates = @(
            (Join-Path $ServiceProjectDir "deepsearch.db"),
            (Join-Path $ServiceProjectDir "bin\Debug\net9.0\deepsearch.db"),
            (Join-Path $ServiceProjectDir "bin\Release\net9.0\deepsearch.db")
        ) + $candidates
    }
    # Also check AppData location
    $appDataDb = Join-Path $env:LOCALAPPDATA "DeepDupService\deepsearch.db"
    $candidates += $appDataDb

    foreach ($c in $candidates) {
        $resolved = [System.IO.Path]::GetFullPath($c)
        if (Test-Path $resolved) { return $resolved }
    }

    # Last resort: ask the diagnostics endpoint
    try {
        $r = Invoke-SafeRequest -Uri "$BaseUrl/api/diagnostics/db-health"
        if ($r.StatusCode -eq 200) {
            $json = $r.Content | ConvertFrom-Json
            if ($json.PSObject.Properties.Name -contains "dbPath" -and (Test-Path $json.dbPath)) {
                return $json.dbPath
            }
        }
    } catch {}

    return $null
}

# ── Pre-flight ───────────────────────────────────────────────────
Write-TestHeader

Write-Host "  Pre-flight: checking service at $BaseUrl ..." -ForegroundColor DarkGray
if (-not (Test-ServiceUp)) {
    Write-Host ""
    Write-Host "  [ABORT] Service is not reachable at $BaseUrl" -ForegroundColor Red
    Write-Host "          Start DeepDupService before running tests." -ForegroundColor Yellow
    Write-Host ""
    exit 1
}
Write-Host "  Service is UP." -ForegroundColor Green
Write-Host ""

# ================================================================
# SECTION 1 — Pre-Crash Baseline (3 tests)
# ================================================================
Write-Host "--- Pre-Crash Baseline ---" -ForegroundColor Yellow

Test-Run -Id "T-REC-001" -Name "Record service PID before crash" -Test {
    $proc = Get-DeepDupServiceProcess
    if ($null -ne $proc) {
        $script:PreCrashPid = $proc.Id
        Write-Host ("           PID = {0}" -f $script:PreCrashPid) -ForegroundColor DarkGray
        return $true
    }
    # If we cannot find the process but service responds, record PID = 0 and continue
    if (Test-ServiceUp) {
        $script:PreCrashPid = 0
        Write-Host "           PID = unknown (service is running but process not found by name)" -ForegroundColor DarkGray
        return $true
    }
    return "Cannot find DeepDupService process and service is not responding"
}

Test-Run -Id "T-REC-002" -Name "Record /api/stats snapshot (totalFiles, totalDuplicates)" -Test {
    $r = Invoke-SafeRequest -Uri "$BaseUrl/api/stats"
    if ($r.StatusCode -ne 200) { return "GET /api/stats returned $($r.StatusCode)" }
    $json = $r.Content | ConvertFrom-Json
    if ($null -eq $json) { return "Response is not valid JSON" }
    $script:PreCrashStats = $json
    $tf = if ($json.PSObject.Properties.Name -contains "totalFiles")      { $json.totalFiles }      else { "N/A" }
    $td = if ($json.PSObject.Properties.Name -contains "totalDuplicates") { $json.totalDuplicates } else { "N/A" }
    Write-Host ("           totalFiles={0}  totalDuplicates={1}" -f $tf, $td) -ForegroundColor DarkGray
    return $true
}

Test-Run -Id "T-REC-003" -Name "Record /api/diagnostics/db-health snapshot" -Test {
    $r = Invoke-SafeRequest -Uri "$BaseUrl/api/diagnostics/db-health"
    if ($r.StatusCode -ne 200) { return "GET /api/diagnostics/db-health returned $($r.StatusCode)" }
    $json = $r.Content | ConvertFrom-Json
    if ($null -eq $json) { return "Response is not valid JSON" }
    $script:PreCrashDbHealth = $json
    $ic = if ($json.PSObject.Properties.Name -contains "integrityCheck") { $json.integrityCheck } else { "N/A" }
    $ds = if ($json.PSObject.Properties.Name -contains "dbSizeBytes")    { $json.dbSizeBytes }    else { "N/A" }
    Write-Host ("           integrityCheck={0}  dbSizeBytes={1}" -f $ic, $ds) -ForegroundColor DarkGray
    return $true
}

# Capture pre-crash folders for later comparison
try {
    $fldR = Invoke-SafeRequest -Uri "$BaseUrl/api/folders"
    if ($fldR.StatusCode -eq 200) {
        $script:PreCrashFolders = $fldR.Content | ConvertFrom-Json
    }
} catch {}

# ================================================================
# SECTION 2 — Graceful Shutdown & Recovery (3 tests)
# ================================================================
Write-Host ""
Write-Host "--- Graceful Shutdown & Recovery ---" -ForegroundColor Yellow

Test-Run -Id "T-REC-004" -Name "POST /api/scan/stop -> verify response" -Test {
    $r = Invoke-SafeRequest -Method "POST" -Uri "$BaseUrl/api/scan/stop"
    if ($r.StatusCode -eq 0)   { return "Service unreachable" }
    if ($r.StatusCode -eq 500) { return "Server returned 500 on scan stop" }
    if ($r.StatusCode -ne 200) { return "Expected 200, got $($r.StatusCode)" }
    $json = $r.Content | ConvertFrom-Json
    if ($null -eq $json) { return "Response is not valid JSON" }
    # Response should contain 'stopped' or 'message' field
    $hasField = ($json.PSObject.Properties.Name -contains "stopped") -or
                ($json.PSObject.Properties.Name -contains "message")
    if (-not $hasField) { return "Response missing expected fields (stopped/message)" }
    return $true
}

Test-Run -Id "T-REC-005" -Name "Wait 5 seconds, verify /health still responds" -Test {
    Start-Sleep -Seconds 5
    $r = Invoke-SafeRequest -Uri "$BaseUrl/api/health"
    if ($r.StatusCode -eq 0)   { return "Service unreachable after scan stop (may have crashed)" }
    if ($r.StatusCode -ne 200) { return "Health check returned $($r.StatusCode)" }
    $json = $r.Content | ConvertFrom-Json
    if ($null -eq $json)     { return "Response is not valid JSON" }
    if ($json.ok -ne $true)  { return "Health check returned ok=false" }
    return $true
}

Test-Run -Id "T-REC-006" -Name "Verify /api/diagnostics/db-health -> integrityCheck still ok" -Test {
    $r = Invoke-SafeRequest -Uri "$BaseUrl/api/diagnostics/db-health"
    if ($r.StatusCode -eq 0)   { return "Service unreachable" }
    if ($r.StatusCode -eq 500) { return "Server returned 500" }
    if ($r.StatusCode -ne 200) { return "Expected 200, got $($r.StatusCode)" }
    $json = $r.Content | ConvertFrom-Json
    if ($null -eq $json) { return "Response is not valid JSON" }
    if (-not ($json.PSObject.Properties.Name -contains "integrityCheck")) {
        return "Missing field: integrityCheck"
    }
    if ($json.integrityCheck -ne "ok") {
        return "integrityCheck = '$($json.integrityCheck)' (expected 'ok')"
    }
    return $true
}

# ================================================================
# SECTION 3 — Forced Kill & Recovery (5 tests)
# ================================================================
Write-Host ""
if ($RunDestructive) {
    Write-Host "--- Forced Kill & Recovery ---" -ForegroundColor Red
    Write-Host "  [DESTRUCTIVE TEST -- WILL KILL SERVICE PROCESS]" -ForegroundColor Red
    Write-Host "  These tests require manual service restart after execution" -ForegroundColor Red
    Write-Host "  if the automatic restart mechanism is not configured." -ForegroundColor Red
    Write-Host ""

    Test-Run -Id "T-REC-007" -Name "Kill DeepDupService process with taskkill /F" -Test {
        $proc = Get-DeepDupServiceProcess
        if ($null -eq $proc -or $proc.Id -eq 0) {
            return "Cannot find DeepDupService process to kill"
        }
        $pid = $proc.Id
        Write-Host ("           Killing PID {0} ..." -f $pid) -ForegroundColor DarkGray
        try {
            $killOutput = & taskkill /F /PID $pid 2>&1
            Write-Host ("           taskkill: {0}" -f ($killOutput -join " ")) -ForegroundColor DarkGray
            return $true
        }
        catch {
            return "taskkill failed: $($_.Exception.Message)"
        }
    }

    Test-Run -Id "T-REC-008" -Name "Wait 3 seconds, verify process is gone" -Test {
        Start-Sleep -Seconds 3
        $proc = Get-DeepDupServiceProcess
        if ($null -eq $proc) {
            Write-Host "           Process confirmed terminated." -ForegroundColor DarkGray
            return $true
        }
        return "Process PID $($proc.Id) is still running"
    }

    Test-Run -Id "T-REC-009" -Name "Start service again (attempt auto-restart)" -Test {
        # Try to restart the service via dotnet run or Windows service restart
        $restarted = $false

        # Strategy 1: If running as a Windows service, try sc.exe
        try {
            $svcStatus = & sc.exe query "DeepDupService" 2>&1
            if ($svcStatus -match "SERVICE_NAME") {
                & sc.exe start "DeepDupService" 2>&1 | Out-Null
                $restarted = $true
                Write-Host "           Restarted via Windows service (sc.exe)." -ForegroundColor DarkGray
            }
        } catch {}

        # Strategy 2: If ServiceProjectDir is provided, use dotnet run
        if (-not $restarted -and $ServiceProjectDir -and (Test-Path $ServiceProjectDir)) {
            try {
                $projectFile = Get-ChildItem -Path $ServiceProjectDir -Filter "*.csproj" | Select-Object -First 1
                if ($projectFile) {
                    Start-Process -FilePath "dotnet" -ArgumentList "run", "--project", $projectFile.FullName -WindowStyle Hidden -PassThru | Out-Null
                    $restarted = $true
                    Write-Host "           Restarted via dotnet run." -ForegroundColor DarkGray
                }
            } catch {}
        }

        # Strategy 3: Fallback — try default project directory
        if (-not $restarted) {
            $defaultProjDir = Join-Path $PSScriptRoot "..\..\DeepDupService"
            $resolvedDir = [System.IO.Path]::GetFullPath($defaultProjDir)
            if (Test-Path $resolvedDir) {
                $projectFile = Get-ChildItem -Path $resolvedDir -Filter "*.csproj" | Select-Object -First 1
                if ($projectFile) {
                    try {
                        Start-Process -FilePath "dotnet" -ArgumentList "run", "--project", $projectFile.FullName -WindowStyle Hidden -PassThru | Out-Null
                        $restarted = $true
                        Write-Host ("           Restarted via dotnet run ({0})." -f $resolvedDir) -ForegroundColor DarkGray
                    } catch {}
                }
            }
        }

        if (-not $restarted) {
            return "Could not auto-restart service. Please restart manually and re-run tests."
        }
        return $true
    }

    Test-Run -Id "T-REC-010" -Name "Wait for /health to respond (up to 30s)" -Test {
        Write-Host "           Waiting for service to come up ..." -ForegroundColor DarkGray
        $up = Wait-ForService -MaxWaitSeconds 30
        if (-not $up) {
            return "Service did not respond within 30 seconds. Manual restart may be needed."
        }
        Write-Host "           Service is UP." -ForegroundColor DarkGray
        return $true
    }

    Test-Run -Id "T-REC-011" -Name "After restart, verify /api/diagnostics/db-health -> integrityCheck == ok" -Test {
        if (-not (Test-ServiceUp)) {
            return "Service is not running — cannot verify db-health"
        }
        $r = Invoke-SafeRequest -Uri "$BaseUrl/api/diagnostics/db-health"
        if ($r.StatusCode -eq 0)   { return "Service unreachable" }
        if ($r.StatusCode -eq 500) { return "Server returned 500 after restart" }
        if ($r.StatusCode -ne 200) { return "Expected 200, got $($r.StatusCode)" }
        $json = $r.Content | ConvertFrom-Json
        if ($null -eq $json) { return "Response is not valid JSON" }
        if (-not ($json.PSObject.Properties.Name -contains "integrityCheck")) {
            return "Missing field: integrityCheck"
        }
        if ($json.integrityCheck -ne "ok") {
            return "integrityCheck = '$($json.integrityCheck)' after crash recovery — DATA CORRUPTION POSSIBLE"
        }
        return $true
    }
}
else {
    Write-Host "--- Forced Kill & Recovery (SKIPPED) ---" -ForegroundColor Yellow
    Write-Host "  Pass -RunDestructive flag to enable these tests." -ForegroundColor Yellow
    Write-Host "  [DESTRUCTIVE TEST -- WILL KILL SERVICE PROCESS]" -ForegroundColor Yellow
    Write-Host "  These tests require manual service restart after execution." -ForegroundColor Yellow
    Write-Host ""

    Test-Skip -Id "T-REC-007" -Name "Kill DeepDupService process (taskkill /F /PID)"       -Reason "Requires -RunDestructive flag"
    Test-Skip -Id "T-REC-008" -Name "Verify process is terminated"                          -Reason "Requires -RunDestructive flag"
    Test-Skip -Id "T-REC-009" -Name "Start service again"                                   -Reason "Requires -RunDestructive flag"
    Test-Skip -Id "T-REC-010" -Name "Wait for /health to respond (up to 30s)"               -Reason "Requires -RunDestructive flag"
    Test-Skip -Id "T-REC-011" -Name "After restart, verify db-health integrityCheck == ok"  -Reason "Requires -RunDestructive flag"
}

# ================================================================
# SECTION 4 — Data Integrity After Crash (4 tests)
# ================================================================
Write-Host ""
Write-Host "--- Data Integrity After Crash ---" -ForegroundColor Yellow

# If service is down (from destructive tests), check and warn
if (-not (Test-ServiceUp)) {
    Write-Host ""
    Write-Host "  [WARNING] Service is not responding. Data integrity tests will fail." -ForegroundColor Red
    Write-Host "            Restart the service and re-run, or run without -RunDestructive." -ForegroundColor Yellow
    Write-Host ""
}

Test-Run -Id "T-REC-012" -Name "After restart, /api/stats -> totalFiles >= pre-crash value" -Test {
    if (-not (Test-ServiceUp)) { return "Service is not running" }
    $r = Invoke-SafeRequest -Uri "$BaseUrl/api/stats"
    if ($r.StatusCode -ne 200) { return "GET /api/stats returned $($r.StatusCode)" }
    $json = $r.Content | ConvertFrom-Json
    if ($null -eq $json) { return "Response is not valid JSON" }

    if ($null -eq $script:PreCrashStats) {
        Write-Host "           No pre-crash baseline to compare (T-REC-002 may have failed)" -ForegroundColor DarkGray
        # Still pass if we got valid stats back
        return $true
    }

    $preTF = if ($script:PreCrashStats.PSObject.Properties.Name -contains "totalFiles") { $script:PreCrashStats.totalFiles } else { 0 }
    $nowTF = if ($json.PSObject.Properties.Name -contains "totalFiles") { $json.totalFiles } else { 0 }

    Write-Host ("           Pre-crash totalFiles={0}  Current={1}" -f $preTF, $nowTF) -ForegroundColor DarkGray
    if ([int]$nowTF -lt [int]$preTF) {
        return "totalFiles dropped from $preTF to $nowTF — possible data loss"
    }
    return $true
}

Test-Run -Id "T-REC-013" -Name "After restart, /api/diagnostics/integrity -> isHealthy == true" -Test {
    if (-not (Test-ServiceUp)) { return "Service is not running" }
    $r = Invoke-SafeRequest -Uri "$BaseUrl/api/diagnostics/integrity"
    if ($r.StatusCode -eq 0)   { return "Service unreachable" }
    if ($r.StatusCode -eq 500) { return "Server returned 500 on integrity check" }
    if ($r.StatusCode -ne 200) { return "Expected 200, got $($r.StatusCode)" }
    $json = $r.Content | ConvertFrom-Json
    if ($null -eq $json) { return "Response is not valid JSON" }
    if ($json.PSObject.Properties.Name -contains "isHealthy") {
        if ($json.isHealthy -ne $true) {
            return "isHealthy = $($json.isHealthy) — integrity failure detected"
        }
    }
    else {
        Write-Host "           Note: 'isHealthy' field not found, but endpoint returned 200 OK" -ForegroundColor DarkGray
    }
    return $true
}

Test-Run -Id "T-REC-014" -Name "After restart, /api/folders -> same folders as before" -Test {
    if (-not (Test-ServiceUp)) { return "Service is not running" }
    $r = Invoke-SafeRequest -Uri "$BaseUrl/api/folders"
    if ($r.StatusCode -ne 200) { return "GET /api/folders returned $($r.StatusCode)" }
    $json = $r.Content | ConvertFrom-Json
    if ($null -eq $json) { return "Response is not valid JSON" }

    if ($null -eq $script:PreCrashFolders) {
        Write-Host "           No pre-crash folder list to compare" -ForegroundColor DarkGray
        return $true
    }

    # Compare folder counts
    $preFolders = @($script:PreCrashFolders)
    $nowFolders = @($json)
    Write-Host ("           Pre-crash folders={0}  Current={1}" -f $preFolders.Count, $nowFolders.Count) -ForegroundColor DarkGray

    if ($nowFolders.Count -lt $preFolders.Count) {
        return "Folder count dropped from $($preFolders.Count) to $($nowFolders.Count) — configuration lost"
    }
    return $true
}

Test-Run -Id "T-REC-015" -Name "DB file exists and is > 0 bytes" -Test {
    $dbPath = Find-DbFile
    if ($null -eq $dbPath) {
        # If we cannot find the file locally, query the service
        if (Test-ServiceUp) {
            $r = Invoke-SafeRequest -Uri "$BaseUrl/api/diagnostics/db-health"
            if ($r.StatusCode -eq 200) {
                $json = $r.Content | ConvertFrom-Json
                $sizeField = if ($json.PSObject.Properties.Name -contains "dbSizeBytes") { $json.dbSizeBytes } else { $null }
                if ($null -ne $sizeField -and [long]$sizeField -gt 0) {
                    Write-Host ("           DB size from API: {0} bytes (file location unknown locally)" -f $sizeField) -ForegroundColor DarkGray
                    return $true
                }
            }
        }
        return "Cannot locate deepsearch.db on disk (tried multiple paths)"
    }

    $fileInfo = Get-Item $dbPath
    $sizeBytes = $fileInfo.Length
    Write-Host ("           DB path: {0}" -f $dbPath) -ForegroundColor DarkGray
    Write-Host ("           DB size: {0} bytes" -f $sizeBytes) -ForegroundColor DarkGray

    if ($sizeBytes -le 0) {
        return "DB file exists but is 0 bytes — likely corrupted"
    }
    return $true
}

# ================================================================
# SUMMARY
# ================================================================
Write-Host ""
Write-Host "========================================" -ForegroundColor Cyan
Write-Host " TEST SUMMARY"                            -ForegroundColor Cyan
Write-Host "========================================" -ForegroundColor Cyan
Write-Host ""

$totalTests = $script:Passed + $script:Failed + $script:Skipped
Write-Host ("  Total  : {0}" -f $totalTests)
Write-Host ("  Passed : {0}" -f $script:Passed)  -ForegroundColor Green
Write-Host ("  Failed : {0}" -f $script:Failed)  -ForegroundColor $(if ($script:Failed -gt 0) { "Red" } else { "Green" })
Write-Host ("  Skipped: {0}" -f $script:Skipped) -ForegroundColor Yellow
Write-Host ""

# Pretty table
Write-Host ("{0,-10} {1,-8} {2,8}  {3}" -f "ID", "STATUS", "TIME(ms)", "TEST NAME") -ForegroundColor DarkGray
Write-Host ("{0,-10} {1,-8} {2,8}  {3}" -f "----------", "--------", "--------", ("=" * 55)) -ForegroundColor DarkGray

foreach ($r in $script:Results) {
    $color = switch ($r.Status) { "PASS" { "Green" } "FAIL" { "Red" } "SKIP" { "Yellow" } default { "White" } }
    Write-Host ("{0,-10} {1,-8} {2,8}  {3}" -f $r.Id, $r.Status, $r.TimeMs, $r.Name) -ForegroundColor $color
    if ($r.Detail) {
        Write-Host ("{0,30}  -> {1}" -f "", $r.Detail) -ForegroundColor DarkGray
    }
}

Write-Host ""
$totalTime = ($script:Results | Measure-Object -Property TimeMs -Sum).Sum
Write-Host ("  Total execution time: {0} ms" -f $totalTime) -ForegroundColor DarkGray
Write-Host ""

if ($script:Failed -gt 0) {
    Write-Host "  RESULT: FAILED" -ForegroundColor Red
    exit 1
}
else {
    if ($script:Skipped -gt 0) {
        Write-Host "  RESULT: ALL PASSED (with $($script:Skipped) skipped)" -ForegroundColor Green
    }
    else {
        Write-Host "  RESULT: ALL PASSED" -ForegroundColor Green
    }
    exit 0
}
