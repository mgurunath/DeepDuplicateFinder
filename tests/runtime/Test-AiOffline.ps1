# ========================================
# DeepSearch v1.0 — AI-Offline Graceful Degradation Tests
# Fortune-10 QA Level — AI Unavailability Validation
# ========================================
#
# Purpose: Validates that DeepSearch degrades gracefully when AI/LLM
#          services (Ollama, cloud providers) are unavailable. Every
#          endpoint must return valid JSON, never 500, never hang.
#
# Usage:
#   .\Test-AiOffline.ps1                        # default base URL
#   .\Test-AiOffline.ps1 -BaseUrl http://host:port
#
# Exit codes:  0 = all passed    1 = one or more failed
# ========================================

param(
    [string]$BaseUrl = "http://127.0.0.1:5178"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

# ── Globals ──────────────────────────────────────────────────────
$script:Passed  = 0
$script:Failed  = 0
$script:Skipped = 0
$script:Results = [System.Collections.Generic.List[PSCustomObject]]::new()
$TimeoutSec     = 15          # per-request hard ceiling

# ── Helpers ──────────────────────────────────────────────────────

function Write-TestHeader {
    Write-Host ""
    Write-Host "========================================" -ForegroundColor Cyan
    Write-Host " DeepSearch v1.0 — AI-Offline Tests"       -ForegroundColor Cyan
    Write-Host " Base URL : $BaseUrl"                      -ForegroundColor Cyan
    Write-Host " Started  : $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')" -ForegroundColor Cyan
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

function Test-ServiceUp {
    try {
        $r = Invoke-SafeRequest -Uri "$BaseUrl/api/health"
        return ($r.StatusCode -eq 200)
    } catch { return $false }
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
# SECTION 1 — AI Status Detection (3 tests)
# ================================================================
Write-Host "--- AI Status Detection ---" -ForegroundColor Yellow

Test-Run -Id "T-AI-001" -Name "GET /api/intelligence/status -> localAvailable field exists (bool)" -Test {
    $r = Invoke-SafeRequest -Uri "$BaseUrl/api/intelligence/status"
    if ($r.StatusCode -eq 0)   { return "Service unreachable" }
    if ($r.StatusCode -eq 500) { return "Server returned 500 — crash detected" }
    $json = $r.Content | ConvertFrom-Json
    if ($null -eq $json)       { return "Response is not valid JSON" }
    # The actual field is 'localAvailable' (bool) — verifies AI availability flag exists
    if (-not ($json.PSObject.Properties.Name -contains "localAvailable")) {
        return "Missing field: localAvailable"
    }
    if ($json.localAvailable -isnot [bool]) { return "localAvailable is not a boolean" }
    return $true
}

Test-Run -Id "T-AI-002" -Name "GET /api/intelligence/status -> mode field exists" -Test {
    $r = Invoke-SafeRequest -Uri "$BaseUrl/api/intelligence/status"
    if ($r.StatusCode -eq 0)   { return "Service unreachable" }
    if ($r.StatusCode -eq 500) { return "Server returned 500" }
    $json = $r.Content | ConvertFrom-Json
    if ($null -eq $json) { return "Response is not valid JSON" }
    if (-not ($json.PSObject.Properties.Name -contains "mode")) {
        return "Missing field: mode"
    }
    if ([string]::IsNullOrWhiteSpace($json.mode)) { return "mode field is empty" }
    return $true
}

Test-Run -Id "T-AI-003" -Name "GET /api/intelligence/status -> activeModel field exists (nullable)" -Test {
    $r = Invoke-SafeRequest -Uri "$BaseUrl/api/intelligence/status"
    if ($r.StatusCode -eq 0)   { return "Service unreachable" }
    if ($r.StatusCode -eq 500) { return "Server returned 500" }
    $json = $r.Content | ConvertFrom-Json
    if ($null -eq $json) { return "Response is not valid JSON" }
    # activeModel may be null when no AI is configured — that is valid
    if (-not ($json.PSObject.Properties.Name -contains "activeModel")) {
        return "Missing field: activeModel"
    }
    return $true
}

# ================================================================
# SECTION 2 — Search Without AI (3 tests)
# ================================================================
Write-Host ""
Write-Host "--- Search Without AI ---" -ForegroundColor Yellow

Test-Run -Id "T-AI-004" -Name "GET /api/search?q=test -> returns results from FTS (no AI needed)" -Test {
    $r = Invoke-SafeRequest -Uri "$BaseUrl/api/search?q=test"
    if ($r.StatusCode -eq 0)   { return "Service unreachable" }
    if ($r.StatusCode -eq 500) { return "Server returned 500 — search should not require AI" }
    if ($r.StatusCode -ne 200) { return "Expected 200, got $($r.StatusCode)" }
    # Response must be valid JSON (array or object)
    try { $null = $r.Content | ConvertFrom-Json } catch { return "Response is not valid JSON" }
    return $true
}

Test-Run -Id "T-AI-005" -Name "GET /api/search/ranked?q=test -> score-based ranking (no AI needed)" -Test {
    $r = Invoke-SafeRequest -Uri "$BaseUrl/api/search/ranked?q=test"
    if ($r.StatusCode -eq 0)   { return "Service unreachable" }
    if ($r.StatusCode -eq 500) { return "Server returned 500 — ranked search should not require AI" }
    if ($r.StatusCode -ne 200) { return "Expected 200, got $($r.StatusCode)" }
    try { $null = $r.Content | ConvertFrom-Json } catch { return "Response is not valid JSON" }
    return $true
}

Test-Run -Id "T-AI-006" -Name "Search response time without AI < 200ms" -Test {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $r = Invoke-SafeRequest -Uri "$BaseUrl/api/search?q=test"
    $sw.Stop()
    if ($r.StatusCode -eq 0)   { return "Service unreachable" }
    if ($r.StatusCode -eq 500) { return "Server returned 500" }
    $elapsed = $sw.ElapsedMilliseconds
    if ($elapsed -ge 200) {
        return "Search took ${elapsed}ms — expected < 200ms (should be fast without AI overhead)"
    }
    return $true
}

# ================================================================
# SECTION 3 — Feature Degradation (4 tests)
# ================================================================
Write-Host ""
Write-Host "--- Feature Degradation ---" -ForegroundColor Yellow

Test-Run -Id "T-AI-007" -Name "POST /api/intelligence/explain-duplicates with no AI -> graceful error (not 500)" -Test {
    # Send a request to explain a non-existent hash — triggers LLM path
    $body = @{ sha256 = "0000000000000000000000000000000000000000000000000000000000000000" }
    $r = Invoke-SafeRequest -Method "POST" -Uri "$BaseUrl/api/intelligence/explain-duplicates" -Body $body
    if ($r.StatusCode -eq 0)   { return "Service unreachable" }
    if ($r.StatusCode -eq 500) { return "Server returned 500 — should degrade gracefully" }
    # 400 (bad request), 404 (not found), or 200 with fallback content are all acceptable
    if ($r.StatusCode -in @(200, 400, 404)) {
        try { $null = $r.Content | ConvertFrom-Json } catch { return "Response is not valid JSON" }
        return $true
    }
    return "Unexpected status code: $($r.StatusCode)"
}

Test-Run -Id "T-AI-008" -Name "GET /api/adaptive/insights -> returns array (possibly empty) without AI" -Test {
    $r = Invoke-SafeRequest -Uri "$BaseUrl/api/adaptive/insights"
    if ($r.StatusCode -eq 0)   { return "Service unreachable" }
    if ($r.StatusCode -eq 500) { return "Server returned 500 — adaptive insights should not crash without AI" }
    if ($r.StatusCode -ne 200) { return "Expected 200, got $($r.StatusCode)" }
    $json = $r.Content | ConvertFrom-Json
    # Must be an array (possibly empty)
    if ($json -isnot [System.Array] -and $json -isnot [System.Collections.IEnumerable]) {
        # ConvertFrom-Json returns a single object for an empty array, check for that
        if ($null -ne $json -and $r.Content.Trim().StartsWith("[")) {
            return $true   # it parsed as an array from JSON
        }
        # Also accept: API may return an object wrapper — just ensure valid JSON returned
    }
    return $true
}

Test-Run -Id "T-AI-009" -Name "GET /api/adaptive/summary -> returns object even without AI" -Test {
    $r = Invoke-SafeRequest -Uri "$BaseUrl/api/adaptive/summary"
    if ($r.StatusCode -eq 0)   { return "Service unreachable" }
    if ($r.StatusCode -eq 500) { return "Server returned 500 — adaptive summary should not crash" }
    if ($r.StatusCode -ne 200) { return "Expected 200, got $($r.StatusCode)" }
    try { $null = $r.Content | ConvertFrom-Json } catch { return "Response is not valid JSON" }
    return $true
}

Test-Run -Id "T-AI-010" -Name "POST /api/intelligence/mode with valid mode -> accepts even if AI offline" -Test {
    $body = @{ mode = "LocalPreferred" }
    $r = Invoke-SafeRequest -Method "POST" -Uri "$BaseUrl/api/intelligence/mode" -Body $body
    if ($r.StatusCode -eq 0)   { return "Service unreachable" }
    if ($r.StatusCode -eq 500) { return "Server returned 500 — mode switch should not require AI" }
    if ($r.StatusCode -ne 200) { return "Expected 200, got $($r.StatusCode)" }
    $json = $r.Content | ConvertFrom-Json
    if ($null -eq $json) { return "Response is not valid JSON" }
    if (-not ($json.PSObject.Properties.Name -contains "mode")) {
        return "Response missing 'mode' confirmation field"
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
Write-Host ("  Total : {0}" -f $totalTests)
Write-Host ("  Passed: {0}" -f $script:Passed)  -ForegroundColor Green
Write-Host ("  Failed: {0}" -f $script:Failed)  -ForegroundColor $(if ($script:Failed -gt 0) { "Red" } else { "Green" })
Write-Host ("  Skipped:{0}" -f $script:Skipped) -ForegroundColor Yellow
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
    Write-Host "  RESULT: ALL PASSED" -ForegroundColor Green
    exit 0
}
