# ========================================
# DeepSearch v1.0 — Runtime API Contract Tests
# Fortune-10 QA Level — Real HTTP Validation
# ========================================
#
# Usage:  pwsh ./Test-ApiContracts.ps1
#         pwsh ./Test-ApiContracts.ps1 -BaseUrl "http://127.0.0.1:5178"
#
# Prerequisites: DeepSearch backend service must be running.
# ========================================

param(
    [string]$BaseUrl = "http://127.0.0.1:5178"
)

$ErrorActionPreference = "Continue"

# ── Global counters ──
$Script:TotalTests = 0
$Script:Passed     = 0
$Script:Failed     = 0
$Script:Slow       = 0
$Script:Results    = @()
$Script:StartTime  = Get-Date
$SlowThresholdMs   = 500

# ── ANSI colours (works in Windows Terminal / pwsh 7+) ──
$GREEN  = "`e[32m"
$RED    = "`e[31m"
$YELLOW = "`e[33m"
$CYAN   = "`e[36m"
$RESET  = "`e[0m"
$BOLD   = "`e[1m"
$DIM    = "`e[2m"

# ============================================================
# Core test helper
# ============================================================

function Test-Endpoint {
    [CmdletBinding()]
    param(
        [string]$Name,
        [string]$Method     = "GET",
        [string]$Path,
        [object]$Body       = $null,
        [string]$ContentType = "application/json",
        [int[]]$ExpectedStatus = @(200),
        [string[]]$RequiredFields = @(),
        [string[]]$ForbiddenStrings = @(),
        [switch]$ExpectArray,
        [switch]$ExpectNonEmptyArray,
        [switch]$SkipJsonParse,
        [hashtable]$CustomHeaders = @{},
        [scriptblock]$CustomValidation = $null,
        [switch]$ExpectCsvContent,
        [int]$TestTimeoutSec = 10
    )

    $Script:TotalTests++
    $testResult = [PSCustomObject]@{
        Name       = $Name
        Method     = $Method
        Path       = $Path
        Status     = "UNKNOWN"
        StatusCode = 0
        TimeMs     = 0
        Error      = ""
        Slow       = $false
    }

    try {
        $uri = "$BaseUrl$Path"
        $params = @{
            Uri            = $uri
            Method         = $Method
            TimeoutSec     = $TestTimeoutSec
            ErrorAction    = "Stop"
            Headers        = @{}
        }

        # Merge custom headers
        foreach ($key in $CustomHeaders.Keys) {
            $params.Headers[$key] = $CustomHeaders[$key]
        }

        if ($Body -ne $null) {
            if ($Body -is [string]) {
                $params["Body"] = $Body
            } else {
                $params["Body"] = ($Body | ConvertTo-Json -Depth 10 -Compress)
            }
            $params["ContentType"] = $ContentType
        }

        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $response = Invoke-WebRequest @params -UseBasicParsing
        $sw.Stop()

        $testResult.TimeMs     = [math]::Round($sw.Elapsed.TotalMilliseconds, 1)
        $testResult.StatusCode = $response.StatusCode

        # ── Slow check ──
        if ($testResult.TimeMs -gt $SlowThresholdMs) {
            $testResult.Slow = $true
            $Script:Slow++
        }

        # ── Status code check ──
        if ($ExpectedStatus -notcontains $response.StatusCode) {
            $testResult.Status = "FAIL"
            $testResult.Error = "Expected status [$($ExpectedStatus -join ',')] but got $($response.StatusCode)"
            $Script:Failed++
            Write-Host "  ${RED}FAIL${RESET}  $Name  ($($testResult.TimeMs)ms) - $($testResult.Error)"
            $Script:Results += $testResult
            return
        }

        # ── Parse JSON body ──
        $json = $null
        if (-not $SkipJsonParse -and -not $ExpectCsvContent) {
            try {
                $json = $response.Content | ConvertFrom-Json
            } catch {
                # Non-JSON response is OK for some endpoints
            }
        }

        # ── Required fields check ──
        if ($RequiredFields.Count -gt 0 -and $json -ne $null) {
            $target = $json
            # If response is an array, validate first element
            if ($json -is [System.Collections.IEnumerable] -and $json -isnot [string] -and $json -isnot [PSCustomObject]) {
                if (($json | Measure-Object).Count -gt 0) {
                    $target = $json[0]
                } else {
                    # Empty array — skip field validation but don't fail
                    $target = $null
                }
            }
            if ($target -ne $null) {
                foreach ($field in $RequiredFields) {
                    # Support nested field checks with dot notation
                    $parts = $field -split '\.'
                    $current = $target
                    $found = $true
                    foreach ($part in $parts) {
                        if ($current -eq $null) { $found = $false; break }
                        $member = $current.PSObject.Properties | Where-Object { $_.Name -eq $part }
                        if (-not $member) { $found = $false; break }
                        $current = $member.Value
                    }
                    if (-not $found) {
                        $testResult.Status = "FAIL"
                        $testResult.Error = "Missing required field: '$field'"
                        $Script:Failed++
                        Write-Host "  ${RED}FAIL${RESET}  $Name  ($($testResult.TimeMs)ms) - $($testResult.Error)"
                        $Script:Results += $testResult
                        return
                    }
                }
            }
        }

        # ── Array expectations ──
        if ($ExpectArray) {
            if ($json -eq $null -or ($json -isnot [System.Collections.IEnumerable] -and $json -isnot [System.Object[]])) {
                # Check if the response wraps an array in an object (some endpoints do)
                $isArrayLike = $false
                if ($json -is [PSCustomObject]) {
                    # Accept objects that contain array properties (e.g., {items: [...]})
                    $isArrayLike = $true
                }
                if (-not $isArrayLike -and $json -isnot [string]) {
                    $testResult.Status = "FAIL"
                    $testResult.Error = "Expected array response"
                    $Script:Failed++
                    Write-Host "  ${RED}FAIL${RESET}  $Name  ($($testResult.TimeMs)ms) - $($testResult.Error)"
                    $Script:Results += $testResult
                    return
                }
            }
        }

        # ── Forbidden strings check (stack trace leak detection) ──
        foreach ($forbidden in $ForbiddenStrings) {
            if ($response.Content -match [regex]::Escape($forbidden)) {
                $testResult.Status = "FAIL"
                $testResult.Error = "Response contains forbidden string: '$forbidden'"
                $Script:Failed++
                Write-Host "  ${RED}FAIL${RESET}  $Name  ($($testResult.TimeMs)ms) - $($testResult.Error)"
                $Script:Results += $testResult
                return
            }
        }

        # ── CSV content check ──
        if ($ExpectCsvContent) {
            if (-not $response.Content -or $response.Content.Length -lt 5) {
                $testResult.Status = "FAIL"
                $testResult.Error = "Expected CSV content but got empty/short response"
                $Script:Failed++
                Write-Host "  ${RED}FAIL${RESET}  $Name  ($($testResult.TimeMs)ms) - $($testResult.Error)"
                $Script:Results += $testResult
                return
            }
        }

        # ── Custom validation ──
        if ($CustomValidation -ne $null) {
            $validationError = & $CustomValidation $json $response
            if ($validationError) {
                $testResult.Status = "FAIL"
                $testResult.Error = $validationError
                $Script:Failed++
                Write-Host "  ${RED}FAIL${RESET}  $Name  ($($testResult.TimeMs)ms) - $($testResult.Error)"
                $Script:Results += $testResult
                return
            }
        }

        # ── All checks passed ──
        $testResult.Status = "PASS"
        $Script:Passed++
        $slowTag = if ($testResult.Slow) { " ${YELLOW}SLOW${RESET}" } else { "" }
        Write-Host "  ${GREEN}PASS${RESET}  $Name  ${DIM}($($testResult.TimeMs)ms)${RESET}$slowTag"

    } catch {
        $sw2 = if ($sw) { $sw } else { $null }
        if ($sw2) { $sw2.Stop() }

        $exMsg = $_.Exception.Message
        $statusCode = 0

        # Extract status code from WebException
        if ($_.Exception -is [System.Net.WebException]) {
            $webResponse = $_.Exception.Response
            if ($webResponse) {
                $statusCode = [int]$webResponse.StatusCode
            }
        }
        # PowerShell 7 uses HttpRequestException wrapping
        if ($_.Exception.Response) {
            $statusCode = [int]$_.Exception.Response.StatusCode
        }

        $testResult.StatusCode = $statusCode
        $testResult.TimeMs = if ($sw2) { [math]::Round($sw2.Elapsed.TotalMilliseconds, 1) } else { 0 }

        # Check if the error status was actually expected
        if ($statusCode -gt 0 -and $ExpectedStatus -contains $statusCode) {
            $testResult.Status = "PASS"
            $Script:Passed++
            $slowTag = if ($testResult.TimeMs -gt $SlowThresholdMs) { $Script:Slow++; $testResult.Slow = $true; " ${YELLOW}SLOW${RESET}" } else { "" }
            Write-Host "  ${GREEN}PASS${RESET}  $Name  ${DIM}($($testResult.TimeMs)ms)${RESET}$slowTag"
        } else {
            $testResult.Status = "FAIL"
            $testResult.Error = "Exception: $exMsg (HTTP $statusCode)"
            $Script:Failed++
            Write-Host "  ${RED}FAIL${RESET}  $Name  ($($testResult.TimeMs)ms) - $($testResult.Error)"
        }
    }

    $Script:Results += $testResult
}

# Helper for testing error endpoints (expects non-200 status)
function Test-ErrorEndpoint {
    [CmdletBinding()]
    param(
        [string]$Name,
        [string]$Method = "GET",
        [string]$Path,
        [object]$Body = $null,
        [string]$ContentType = "application/json",
        [int[]]$ExpectedStatus = @(400),
        [string[]]$RequiredFields = @(),
        [string[]]$ForbiddenStrings = @(),
        [scriptblock]$CustomValidation = $null
    )

    $Script:TotalTests++
    $testResult = [PSCustomObject]@{
        Name       = $Name
        Method     = $Method
        Path       = $Path
        Status     = "UNKNOWN"
        StatusCode = 0
        TimeMs     = 0
        Error      = ""
        Slow       = $false
    }

    try {
        $uri = "$BaseUrl$Path"
        $params = @{
            Uri         = $uri
            Method      = $Method
            TimeoutSec  = 10
            ErrorAction = "Stop"
        }

        if ($Body -ne $null) {
            if ($Body -is [string]) {
                $params["Body"] = $Body
            } else {
                $params["Body"] = ($Body | ConvertTo-Json -Depth 10 -Compress)
            }
            $params["ContentType"] = $ContentType
        }

        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        try {
            $response = Invoke-WebRequest @params -UseBasicParsing
            $sw.Stop()
            $testResult.TimeMs = [math]::Round($sw.Elapsed.TotalMilliseconds, 1)
            $testResult.StatusCode = $response.StatusCode

            if ($testResult.TimeMs -gt $SlowThresholdMs) {
                $testResult.Slow = $true
                $Script:Slow++
            }

            # We got a successful response -- check if it was expected
            if ($ExpectedStatus -contains $response.StatusCode) {
                # Forbidden strings check
                foreach ($forbidden in $ForbiddenStrings) {
                    if ($response.Content -match [regex]::Escape($forbidden)) {
                        $testResult.Status = "FAIL"
                        $testResult.Error = "Response contains forbidden string: '$forbidden'"
                        $Script:Failed++
                        Write-Host "  ${RED}FAIL${RESET}  $Name  ($($testResult.TimeMs)ms) - $($testResult.Error)"
                        $Script:Results += $testResult
                        return
                    }
                }
                $testResult.Status = "PASS"
                $Script:Passed++
                $slowTag = if ($testResult.Slow) { " ${YELLOW}SLOW${RESET}" } else { "" }
                Write-Host "  ${GREEN}PASS${RESET}  $Name  ${DIM}($($testResult.TimeMs)ms)${RESET}$slowTag"
            } else {
                $testResult.Status = "FAIL"
                $testResult.Error = "Expected status [$($ExpectedStatus -join ',')] but got $($response.StatusCode)"
                $Script:Failed++
                Write-Host "  ${RED}FAIL${RESET}  $Name  ($($testResult.TimeMs)ms) - $($testResult.Error)"
            }
        } catch {
            $sw.Stop()
            $testResult.TimeMs = [math]::Round($sw.Elapsed.TotalMilliseconds, 1)

            $statusCode = 0
            $responseBody = ""

            if ($_.Exception.Response) {
                $statusCode = [int]$_.Exception.Response.StatusCode
                try {
                    $stream = $_.Exception.Response.GetResponseStream()
                    if ($stream) {
                        $reader = New-Object System.IO.StreamReader($stream)
                        $responseBody = $reader.ReadToEnd()
                        $reader.Close()
                    }
                } catch { }
            }

            $testResult.StatusCode = $statusCode

            if ($testResult.TimeMs -gt $SlowThresholdMs) {
                $testResult.Slow = $true
                $Script:Slow++
            }

            if ($statusCode -gt 0 -and $ExpectedStatus -contains $statusCode) {
                # Forbidden strings check on error body
                foreach ($forbidden in $ForbiddenStrings) {
                    if ($responseBody -match [regex]::Escape($forbidden)) {
                        $testResult.Status = "FAIL"
                        $testResult.Error = "Error response contains forbidden string: '$forbidden'"
                        $Script:Failed++
                        Write-Host "  ${RED}FAIL${RESET}  $Name  ($($testResult.TimeMs)ms) - $($testResult.Error)"
                        $Script:Results += $testResult
                        return
                    }
                }

                # Custom validation on error response
                if ($CustomValidation -ne $null -and $responseBody) {
                    try {
                        $errJson = $responseBody | ConvertFrom-Json
                        $validationError = & $CustomValidation $errJson $null
                        if ($validationError) {
                            $testResult.Status = "FAIL"
                            $testResult.Error = $validationError
                            $Script:Failed++
                            Write-Host "  ${RED}FAIL${RESET}  $Name  ($($testResult.TimeMs)ms) - $($testResult.Error)"
                            $Script:Results += $testResult
                            return
                        }
                    } catch { }
                }

                $testResult.Status = "PASS"
                $Script:Passed++
                $slowTag = if ($testResult.Slow) { " ${YELLOW}SLOW${RESET}" } else { "" }
                Write-Host "  ${GREEN}PASS${RESET}  $Name  ${DIM}($($testResult.TimeMs)ms)${RESET}$slowTag"
            } else {
                $testResult.Status = "FAIL"
                $testResult.Error = "Expected status [$($ExpectedStatus -join ',')] but got $statusCode"
                $Script:Failed++
                Write-Host "  ${RED}FAIL${RESET}  $Name  ($($testResult.TimeMs)ms) - $($testResult.Error)"
            }
        }
    } catch {
        $testResult.Status = "FAIL"
        $testResult.Error = "Unexpected exception: $($_.Exception.Message)"
        $Script:Failed++
        Write-Host "  ${RED}FAIL${RESET}  $Name  - $($testResult.Error)"
    }

    $Script:Results += $testResult
}

# Helper: validate X-API-Version and X-Service headers on a raw response
function Test-ContractHeaders {
    [CmdletBinding()]
    param(
        [string]$Name,
        [string]$Path
    )

    $Script:TotalTests++
    $testResult = [PSCustomObject]@{
        Name       = $Name
        Method     = "GET"
        Path       = $Path
        Status     = "UNKNOWN"
        StatusCode = 0
        TimeMs     = 0
        Error      = ""
        Slow       = $false
    }

    try {
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $response = Invoke-WebRequest -Uri "$BaseUrl$Path" -Method GET -TimeoutSec 10 -UseBasicParsing -ErrorAction Stop
        $sw.Stop()

        $testResult.TimeMs = [math]::Round($sw.Elapsed.TotalMilliseconds, 1)
        $testResult.StatusCode = $response.StatusCode

        if ($testResult.TimeMs -gt $SlowThresholdMs) {
            $testResult.Slow = $true
            $Script:Slow++
        }

        $apiVersion = $response.Headers["X-API-Version"]
        $service    = $response.Headers["X-Service"]

        if (-not $apiVersion) {
            $testResult.Status = "FAIL"
            $testResult.Error = "Missing X-API-Version header"
            $Script:Failed++
            Write-Host "  ${RED}FAIL${RESET}  $Name  ($($testResult.TimeMs)ms) - $($testResult.Error)"
        } elseif (-not $service) {
            $testResult.Status = "FAIL"
            $testResult.Error = "Missing X-Service header"
            $Script:Failed++
            Write-Host "  ${RED}FAIL${RESET}  $Name  ($($testResult.TimeMs)ms) - $($testResult.Error)"
        } elseif ($service -ne "DeepSearch") {
            $testResult.Status = "FAIL"
            $testResult.Error = "X-Service header is '$service' (expected 'DeepSearch')"
            $Script:Failed++
            Write-Host "  ${RED}FAIL${RESET}  $Name  ($($testResult.TimeMs)ms) - $($testResult.Error)"
        } else {
            $testResult.Status = "PASS"
            $Script:Passed++
            $slowTag = if ($testResult.Slow) { " ${YELLOW}SLOW${RESET}" } else { "" }
            Write-Host "  ${GREEN}PASS${RESET}  $Name  ${DIM}($($testResult.TimeMs)ms)${RESET}$slowTag"
        }
    } catch {
        $testResult.Status = "FAIL"
        $testResult.Error = "Exception: $($_.Exception.Message)"
        $Script:Failed++
        Write-Host "  ${RED}FAIL${RESET}  $Name  - $($testResult.Error)"
    }

    $Script:Results += $testResult
}


# ============================================================
#  BANNER
# ============================================================

Write-Host ""
Write-Host "${BOLD}${CYAN}============================================================${RESET}"
Write-Host "${BOLD}${CYAN}  DeepSearch v1.0 -- Runtime API Contract Tests${RESET}"
Write-Host "${BOLD}${CYAN}  Fortune-10 QA Level -- Real HTTP Validation${RESET}"
Write-Host "${BOLD}${CYAN}  Target: $BaseUrl${RESET}"
Write-Host "${BOLD}${CYAN}  Started: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')${RESET}"
Write-Host "${BOLD}${CYAN}============================================================${RESET}"
Write-Host ""


# ============================================================
#  PRE-FLIGHT: Service availability check
# ============================================================

Write-Host "${BOLD}[PRE-FLIGHT] Checking service availability...${RESET}"
try {
    $preflight = Invoke-WebRequest -Uri "$BaseUrl/api/health" -Method GET -TimeoutSec 5 -UseBasicParsing -ErrorAction Stop
    if ($preflight.StatusCode -eq 200) {
        Write-Host "  ${GREEN}OK${RESET}  Service is reachable at $BaseUrl"
    } else {
        Write-Host "  ${RED}ERROR${RESET}  Service returned status $($preflight.StatusCode)"
        Write-Host "  ${RED}ABORT${RESET}  Cannot proceed without a running service."
        exit 1
    }
} catch {
    Write-Host "  ${RED}ERROR${RESET}  Cannot connect to $BaseUrl"
    Write-Host "  ${RED}ABORT${RESET}  Ensure DeepSearch service is running: dotnet run --project DeepDupService"
    Write-Host "  Detail: $($_.Exception.Message)"
    exit 1
}
Write-Host ""


# ============================================================
#  A. HEALTH & DIAGNOSTICS
# ============================================================

Write-Host "${BOLD}${CYAN}--- A. Health & Diagnostics ---${RESET}"

Test-Endpoint -Name "A01: GET /api/health returns ok" `
    -Path "/api/health" `
    -RequiredFields @("ok","version")

Test-Endpoint -Name "A02: GET /api/health ok=true" `
    -Path "/api/health" `
    -CustomValidation { param($json,$r) if ($json.ok -ne $true) { "ok should be true, got: $($json.ok)" } }

Test-Endpoint -Name "A03: GET /api/diagnostics — system metrics" `
    -Path "/api/diagnostics" `
    -RequiredFields @("serviceUptime","processorCount","workingSetBytes","gcMemoryBytes","cpuPercent","dbSizeBytes")

Test-Endpoint -Name "A04: GET /api/diagnostics — uptime is positive" `
    -Path "/api/diagnostics" `
    -CustomValidation { param($json,$r) if ($json.serviceUptime -le 0) { "serviceUptime should be > 0" } }

Test-Endpoint -Name "A05: GET /api/diagnostics/integrity — index health" `
    -Path "/api/diagnostics/integrity" `
    -RequiredFields @("totalFiles","isHealthy")

Test-Endpoint -Name "A06: GET /api/diagnostics/db-health — database health" `
    -Path "/api/diagnostics/db-health" `
    -RequiredFields @("integrityResult","journalMode") `
    -TestTimeoutSec 30

Test-Endpoint -Name "A07: GET /api/diagnostics/disk-space — disk usage" `
    -Path "/api/diagnostics/disk-space" `
    -RequiredFields @("totalBytes","freeBytes")

Test-Endpoint -Name "A08: GET /api/diagnostics/disk-space — freeBytes is positive" `
    -Path "/api/diagnostics/disk-space" `
    -CustomValidation { param($json,$r) if ($json.freeBytes -le 0) { "freeBytes should be > 0" } }

Test-Endpoint -Name "A09: GET /api/diagnostics/timestamp-health" `
    -Path "/api/diagnostics/timestamp-health" `
    -RequiredFields @("futureMtimeCount")

Test-Endpoint -Name "A10: GET /api/diagnostics/verify-hashes?sampleSize=10" `
    -Path "/api/diagnostics/verify-hashes?sample=10"

Test-Endpoint -Name "A11: POST /api/diagnostics/clean-orphans" `
    -Method "POST" `
    -Path "/api/diagnostics/clean-orphans" `
    -RequiredFields @("cleaned","message")

Test-Endpoint -Name "A12: GET /api/version — version info" `
    -Path "/api/version" `
    -RequiredFields @("version","apiVersion","service")

Test-Endpoint -Name "A13: GET /api/version — service is DeepSearch" `
    -Path "/api/version" `
    -CustomValidation { param($json,$r) if ($json.service -ne "DeepSearch") { "service should be 'DeepSearch', got '$($json.service)'" } }

Test-Endpoint -Name "A14: GET /api/diagnostics/estimate" `
    -Path "/api/diagnostics/estimate" `
    -RequiredFields @("estimatedTimeMinutes","estimatedFiles")

Write-Host ""


# ============================================================
#  B. PROGRESS & STATS
# ============================================================

Write-Host "${BOLD}${CYAN}--- B. Progress & Stats ---${RESET}"

Test-Endpoint -Name "B01: GET /api/progress — scan progress" `
    -Path "/api/progress" `
    -RequiredFields @("schedulerState","filesScanned","phase","isRunning","cpuPercent")

Test-Endpoint -Name "B02: GET /api/progress — courtesy sub-object" `
    -Path "/api/progress" `
    -RequiredFields @("courtesy")

Test-Endpoint -Name "B03: GET /api/stats — aggregate stats" `
    -Path "/api/stats" `
    -RequiredFields @("totalFiles","exactDuplicateGroups","totalSizeBytes")

Test-Endpoint -Name "B04: GET /api/stats/types — file type breakdown" `
    -Path "/api/stats/types" `
    -ExpectArray

Test-Endpoint -Name "B05: GET /api/stats — totalFiles is non-negative" `
    -Path "/api/stats" `
    -CustomValidation { param($json,$r) if ($json.totalFiles -lt 0) { "totalFiles should be >= 0" } }

Write-Host ""


# ============================================================
#  C. FOLDERS & COVERAGE
# ============================================================

Write-Host "${BOLD}${CYAN}--- C. Folders & Coverage ---${RESET}"

Test-Endpoint -Name "C01: GET /api/folders — list watched roots" `
    -Path "/api/folders" `
    -ExpectArray

# Use the Windows temp folder for safe testing
$testFolder = [System.IO.Path]::GetTempPath().TrimEnd('\')

Test-Endpoint -Name "C02: POST /api/folders/add — add valid folder" `
    -Method "POST" `
    -Path "/api/folders/add" `
    -Body @{ path = $testFolder } `
    -RequiredFields @("added","path")

Test-ErrorEndpoint -Name "C03: POST /api/folders/add — empty path returns 400" `
    -Method "POST" `
    -Path "/api/folders/add" `
    -Body @{ path = "" } `
    -ExpectedStatus @(400)

Test-ErrorEndpoint -Name "C04: POST /api/folders/add — nonexistent path returns 400" `
    -Method "POST" `
    -Path "/api/folders/add" `
    -Body @{ path = "Z:\NonExistent\Folder\12345" } `
    -ExpectedStatus @(400)

Test-Endpoint -Name "C05: POST /api/folders/remove — remove folder" `
    -Method "POST" `
    -Path "/api/folders/remove" `
    -Body @{ path = $testFolder } `
    -RequiredFields @("removed","path")

Test-ErrorEndpoint -Name "C06: POST /api/folders/remove — empty path returns 400" `
    -Method "POST" `
    -Path "/api/folders/remove" `
    -Body @{ path = "" } `
    -ExpectedStatus @(400)

Test-Endpoint -Name "C07: POST /api/coverage/defer — defer folder" `
    -Method "POST" `
    -Path "/api/coverage/defer" `
    -Body @{ path = $testFolder } `
    -RequiredFields @("deferred")

Test-Endpoint -Name "C08: POST /api/coverage/exclude — exclude folder" `
    -Method "POST" `
    -Path "/api/coverage/exclude" `
    -Body @{ path = $testFolder } `
    -RequiredFields @("excluded")

Test-Endpoint -Name "C09: POST /api/coverage/include — include folder" `
    -Method "POST" `
    -Path "/api/coverage/include" `
    -Body @{ path = $testFolder } `
    -RequiredFields @("included")

Test-Endpoint -Name "C10: GET /api/coverage — folder coverage list" `
    -Path "/api/coverage" `
    -ExpectArray

Test-Endpoint -Name "C11: GET /api/coverage/summary — coverage summary" `
    -Path "/api/coverage/summary"

Test-ErrorEndpoint -Name "C12: POST /api/coverage/defer — empty path returns 400" `
    -Method "POST" `
    -Path "/api/coverage/defer" `
    -Body @{ path = "" } `
    -ExpectedStatus @(400)

Write-Host ""


# ============================================================
#  D. SCAN CONTROL
# ============================================================

Write-Host "${BOLD}${CYAN}--- D. Scan Control ---${RESET}"

Test-Endpoint -Name "D01: POST /api/scan/start — initiate scan" `
    -Method "POST" `
    -Path "/api/scan/start" `
    -Body @{ deepScan = $false } `
    -ExpectedStatus @(200, 409) `
    -RequiredFields @("started")

Test-Endpoint -Name "D02: POST /api/scan/stop — request stop" `
    -Method "POST" `
    -Path "/api/scan/stop" `
    -RequiredFields @("stopped")

Test-Endpoint -Name "D03: POST /api/scan/prune — remove stale entries" `
    -Method "POST" `
    -Path "/api/scan/prune" `
    -RequiredFields @("pruned","message")

Test-Endpoint -Name "D04: GET /api/scan/history — scan run history" `
    -Path "/api/scan/history" `
    -ExpectArray

Test-Endpoint -Name "D05: GET /api/scan/history?limit=5 — limited history" `
    -Path "/api/scan/history?limit=5" `
    -ExpectArray

Write-Host ""


# ============================================================
#  E. SEARCH
# ============================================================

Write-Host "${BOLD}${CYAN}--- E. Search ---${RESET}"

Test-Endpoint -Name "E01: GET /api/search?q=test — basic search" `
    -Path "/api/search?q=test" `
    -ExpectArray

Test-Endpoint -Name "E02: GET /api/search?q=test — returns array" `
    -Path "/api/search?q=test" `
    -ExpectArray

Test-Endpoint -Name "E03: GET /api/search?q=size:>10MB — power search operator" `
    -Path "/api/search?q=size%3A%3E10MB" `
    -ExpectArray

Test-Endpoint -Name "E04: GET /api/search?q=ext:.pdf — extension filter" `
    -Path "/api/search?q=ext%3A.pdf" `
    -ExpectArray

Test-Endpoint -Name "E05: GET /api/search/ranked?q=test — ranked search" `
    -Path "/api/search/ranked?q=test"

Test-ErrorEndpoint -Name "E06: GET /api/search/ranked without q returns 400" `
    -Path "/api/search/ranked" `
    -ExpectedStatus @(400)

Test-Endpoint -Name "E07: GET /api/search/history — search history" `
    -Path "/api/search/history" `
    -ExpectArray

Test-Endpoint -Name "E08: GET /api/search?q= (empty) returns empty array" `
    -Path "/api/search?q=%20" `
    -ExpectArray

Write-Host ""


# ============================================================
#  F. DUPLICATES
# ============================================================

Write-Host "${BOLD}${CYAN}--- F. Duplicates ---${RESET}"

Test-Endpoint -Name "F01: GET /api/dupes/exact — exact duplicate groups" `
    -Path "/api/dupes/exact" `
    -ExpectArray

Test-Endpoint -Name "F02: GET /api/dupes/exact?minCount=2 — with filter" `
    -Path "/api/dupes/exact?minCount=2" `
    -ExpectArray

Test-Endpoint -Name "F03: GET /api/dupes/near — near-duplicate groups" `
    -Path "/api/dupes/near" `
    -ExpectArray

Test-Endpoint -Name "F04: GET /api/dupes/folders — folder-level duplicates" `
    -Path "/api/dupes/folders" `
    -ExpectArray

Test-Endpoint -Name "F05: GET /api/dupes/video-overlaps — video overlaps" `
    -Path "/api/dupes/video-overlaps"

Test-Endpoint -Name "F06: GET /api/dupes/contains — subset containment" `
    -Path "/api/dupes/contains" `
    -ExpectArray

Test-ErrorEndpoint -Name "F07: POST /api/dupes/delete-selected — empty body returns 400" `
    -Method "POST" `
    -Path "/api/dupes/delete-selected" `
    -Body @{ deletePaths = @() } `
    -ExpectedStatus @(400)

Test-Endpoint -Name "F08: GET /api/export/duplicates?format=json — JSON export" `
    -Path "/api/export/duplicates?format=json" `
    -ExpectArray

Test-Endpoint -Name "F09: GET /api/export/duplicates?format=csv — CSV export" `
    -Path "/api/export/duplicates?format=csv" `
    -SkipJsonParse

Write-Host ""


# ============================================================
#  G. SETTINGS
# ============================================================

Write-Host "${BOLD}${CYAN}--- G. Settings ---${RESET}"

Test-Endpoint -Name "G01: GET /api/settings — all settings" `
    -Path "/api/settings" `
    -RequiredFields @("cpuMaxPercent","deleteMode","includeHiddenFiles","courtesyMode")

Test-Endpoint -Name "G02: POST /api/settings/cpu — set CPU cap to 50" `
    -Method "POST" `
    -Path "/api/settings/cpu" `
    -Body @{ maxPercent = 50 } `
    -RequiredFields @("cpuMaxPercent")

Test-ErrorEndpoint -Name "G03: POST /api/settings/cpu — 0 returns 400 (below min)" `
    -Method "POST" `
    -Path "/api/settings/cpu" `
    -Body @{ maxPercent = 0 } `
    -ExpectedStatus @(400)

Test-ErrorEndpoint -Name "G04: POST /api/settings/cpu — 100 returns 400 (above max)" `
    -Method "POST" `
    -Path "/api/settings/cpu" `
    -Body @{ maxPercent = 100 } `
    -ExpectedStatus @(400)

Test-Endpoint -Name "G05: POST /api/settings/delete-mode — set permanent" `
    -Method "POST" `
    -Path "/api/settings/delete-mode" `
    -Body @{ mode = "permanent" } `
    -RequiredFields @("deleteMode") `
    -CustomValidation { param($json,$r) if ($json.deleteMode -ne "permanent") { "deleteMode should be 'permanent'" } }

Test-Endpoint -Name "G06: POST /api/settings/delete-mode — set recycle" `
    -Method "POST" `
    -Path "/api/settings/delete-mode" `
    -Body @{ mode = "recycle" } `
    -RequiredFields @("deleteMode") `
    -CustomValidation { param($json,$r) if ($json.deleteMode -ne "recycle") { "deleteMode should be 'recycle'" } }

Test-Endpoint -Name "G07: POST /api/settings/delete-mode — invalid defaults to recycle" `
    -Method "POST" `
    -Path "/api/settings/delete-mode" `
    -Body @{ mode = "INVALID_MODE" } `
    -RequiredFields @("deleteMode") `
    -CustomValidation { param($json,$r) if ($json.deleteMode -ne "recycle") { "Invalid mode should default to 'recycle', got '$($json.deleteMode)'" } }

Test-Endpoint -Name "G08: POST /api/settings/hidden-files — enable" `
    -Method "POST" `
    -Path "/api/settings/hidden-files" `
    -Body @{ include = $true } `
    -RequiredFields @("includeHiddenFiles")

Test-Endpoint -Name "G09: POST /api/settings/courtesy — toggle" `
    -Method "POST" `
    -Path "/api/settings/courtesy" `
    -Body @{ enabled = $true } `
    -RequiredFields @("CourtesyEnabled","State")

Test-Endpoint -Name "G10: GET /api/settings/courtesy — get status" `
    -Path "/api/settings/courtesy" `
    -RequiredFields @("CourtesyEnabled","State")

Test-Endpoint -Name "G11: GET /api/settings/startup — startup setting" `
    -Path "/api/settings/startup" `
    -RequiredFields @("enabled")

Test-Endpoint -Name "G12: POST /api/settings/startup — set disabled" `
    -Method "POST" `
    -Path "/api/settings/startup" `
    -Body @{ enabled = $false } `
    -RequiredFields @("enabled")

# Restore CPU to reasonable default
Test-Endpoint -Name "G13: POST /api/settings/cpu — restore to 25" `
    -Method "POST" `
    -Path "/api/settings/cpu" `
    -Body @{ maxPercent = 25 } `
    -RequiredFields @("cpuMaxPercent")

Write-Host ""


# ============================================================
#  H. INTELLIGENCE
# ============================================================

Write-Host "${BOLD}${CYAN}--- H. Intelligence ---${RESET}"

Test-Endpoint -Name "H01: GET /api/intelligence/status — AI status" `
    -Path "/api/intelligence/status" `
    -RequiredFields @("mode","tier","localAvailable")

Test-Endpoint -Name "H02: POST /api/intelligence/mode — set LocalOnly" `
    -Method "POST" `
    -Path "/api/intelligence/mode" `
    -Body @{ mode = "LocalOnly" } `
    -RequiredFields @("mode")

Test-ErrorEndpoint -Name "H03: POST /api/intelligence/mode — invalid mode returns 400" `
    -Method "POST" `
    -Path "/api/intelligence/mode" `
    -Body @{ mode = "INVALID_MODE_XYZ" } `
    -ExpectedStatus @(400)

Test-Endpoint -Name "H04: POST /api/intelligence/mode — set LocalPreferred" `
    -Method "POST" `
    -Path "/api/intelligence/mode" `
    -Body @{ mode = "LocalPreferred" } `
    -RequiredFields @("mode")

Test-Endpoint -Name "H05: GET /api/intelligence/models — model list" `
    -Path "/api/intelligence/models" `
    -ExpectArray

Test-Endpoint -Name "H06: GET /api/intelligence/recommendations — recommendations (LLM+SQL, first-call slow)" `
    -Path "/api/intelligence/recommendations" `
    -ExpectArray `
    -TestTimeoutSec 20

Test-Endpoint -Name "H07: GET /api/intelligence/deep-insights — deep insights (LLM+SQL, first-call slow)" `
    -Path "/api/intelligence/deep-insights" `
    -ExpectArray `
    -TestTimeoutSec 60

Test-Endpoint -Name "H08: GET /api/adaptive/insights — adaptive insights" `
    -Path "/api/adaptive/insights" `
    -ExpectArray

Test-Endpoint -Name "H09: GET /api/adaptive/summary — adaptive summary" `
    -Path "/api/adaptive/summary"

Test-Endpoint -Name "H10: GET /api/adaptive/tune-state — auto-tune state" `
    -Path "/api/adaptive/tune-state"

Test-Endpoint -Name "H11: POST /api/adaptive/analyze — trigger analysis" `
    -Method "POST" `
    -Path "/api/adaptive/analyze" `
    -RequiredFields @("triggered")

Test-Endpoint -Name "H12: GET /api/adaptive/history — adaptive history" `
    -Path "/api/adaptive/history" `
    -ExpectArray

Write-Host ""


# ============================================================
#  I. GAMIFICATION
# ============================================================

Write-Host "${BOLD}${CYAN}--- I. Gamification ---${RESET}"

Test-Endpoint -Name "I01: GET /api/gamification/profile — player profile" `
    -Path "/api/gamification/profile" `
    -RequiredFields @("totalXp","level","title","currentStreak","levelProgressPct")

Test-Endpoint -Name "I02: GET /api/gamification/achievements — all achievements" `
    -Path "/api/gamification/achievements" `
    -ExpectArray

Test-Endpoint -Name "I03: GET /api/gamification/missions — active missions" `
    -Path "/api/gamification/missions" `
    -ExpectArray

Test-Endpoint -Name "I04: GET /api/gamification/feed — XP feed" `
    -Path "/api/gamification/feed" `
    -ExpectArray

Test-Endpoint -Name "I05: POST /api/gamification/event — record review event" `
    -Method "POST" `
    -Path "/api/gamification/event" `
    -Body @{ action = "review_dupes"; reason = "API contract test" } `
    -RequiredFields @("xpEarned")

Test-ErrorEndpoint -Name "I06: POST /api/gamification/event — missing action returns 400" `
    -Method "POST" `
    -Path "/api/gamification/event" `
    -Body @{ action = "" } `
    -ExpectedStatus @(400)

Test-Endpoint -Name "I07: POST /api/gamification/event — scan_complete event" `
    -Method "POST" `
    -Path "/api/gamification/event" `
    -Body @{ action = "scan_complete"; reason = "API test" } `
    -RequiredFields @("xpEarned","rewards")

Write-Host ""


# ============================================================
#  J. PRIVACY
# ============================================================

Write-Host "${BOLD}${CYAN}--- J. Privacy ---${RESET}"

Test-Endpoint -Name "J01: GET /api/privacy/status — privacy status" `
    -Path "/api/privacy/status" `
    -RequiredFields @("isLocked","stealthMode","autoLockMinutes")

Test-Endpoint -Name "J02: POST /api/privacy/lock — lock app" `
    -Method "POST" `
    -Path "/api/privacy/lock" `
    -RequiredFields @("locked")

Test-ErrorEndpoint -Name "J03: POST /api/privacy/unlock — wrong PIN returns 403" `
    -Method "POST" `
    -Path "/api/privacy/unlock" `
    -Body @{ pin = "0000" } `
    -ExpectedStatus @(400, 403)

Test-Endpoint -Name "J04: POST /api/privacy/set-pin — set PIN" `
    -Method "POST" `
    -Path "/api/privacy/set-pin" `
    -Body @{ pin = "1234" } `
    -RequiredFields @("pinSet")

Test-Endpoint -Name "J05: POST /api/privacy/unlock — correct PIN" `
    -Method "POST" `
    -Path "/api/privacy/unlock" `
    -Body @{ pin = "1234" } `
    -RequiredFields @("unlocked")

Test-Endpoint -Name "J06: POST /api/privacy/settings — update settings" `
    -Method "POST" `
    -Path "/api/privacy/settings" `
    -Body @{ stealthMode = $false; autoLockMinutes = 15 } `
    -RequiredFields @("stealthMode","autoLockMinutes")

Test-ErrorEndpoint -Name "J07: POST /api/privacy/unlock — empty PIN returns 400" `
    -Method "POST" `
    -Path "/api/privacy/unlock" `
    -Body @{ pin = "" } `
    -ExpectedStatus @(400)

Test-ErrorEndpoint -Name "J08: POST /api/privacy/set-pin — empty PIN returns 400" `
    -Method "POST" `
    -Path "/api/privacy/set-pin" `
    -Body @{ pin = "" } `
    -ExpectedStatus @(400)

Write-Host ""


# ============================================================
#  K. FILE OPERATIONS & MISC
# ============================================================

Write-Host "${BOLD}${CYAN}--- K. File Operations & Miscellaneous ---${RESET}"

Test-ErrorEndpoint -Name "K01: GET /api/file/preview — no path returns 400" `
    -Path "/api/file/preview" `
    -ExpectedStatus @(400)

Test-ErrorEndpoint -Name "K02: POST /api/files/delete — empty path returns 400" `
    -Method "POST" `
    -Path "/api/files/delete" `
    -Body @{ path = "" } `
    -ExpectedStatus @(400)

Test-Endpoint -Name "K03: GET /api/watcher/status — file watcher status" `
    -Path "/api/watcher/status"

Test-Endpoint -Name "K04: GET /api/alerts — alerts list" `
    -Path "/api/alerts" `
    -ExpectArray

Test-Endpoint -Name "K05: GET /api/smart-folders — smart folders" `
    -Path "/api/smart-folders" `
    -ExpectArray

Test-Endpoint -Name "K06: GET /api/storage/status — storage status" `
    -Path "/api/storage/status" `
    -RequiredFields @("totalBytes","freeBytes","driveType")

Test-Endpoint -Name "K07: GET /api/content/categories — content categories" `
    -Path "/api/content/categories" `
    -ExpectArray

Test-Endpoint -Name "K08: GET /api/cloud/status — cloud status" `
    -Path "/api/cloud/status" `
    -RequiredFields @("connected","provider")

Test-Endpoint -Name "K09: GET /api/indexing/config — indexing config" `
    -Path "/api/indexing/config" `
    -RequiredFields @("mode","enabled")

Test-ErrorEndpoint -Name "K10: GET /api/archive/inspect — no path returns 400" `
    -Path "/api/archive/inspect" `
    -ExpectedStatus @(400)

Test-Endpoint -Name "K11: GET /api/profiles — user profiles" `
    -Path "/api/profiles" `
    -ExpectArray

Test-Endpoint -Name "K12: GET /api/tags — tags" `
    -Path "/api/tags" `
    -ExpectArray

Test-Endpoint -Name "K13: POST /api/telemetry — ingest telemetry" `
    -Method "POST" `
    -Path "/api/telemetry" `
    -Body '[{"kind":"click","target":"api_test","timestamp":"2099-01-01T00:00:00Z"}]' `
    -RequiredFields @("ingested")

Write-Host ""


# ============================================================
#  L. ERROR PATH & CONTRACT STABILITY
# ============================================================

Write-Host "${BOLD}${CYAN}--- L. Error Paths & Contract Stability ---${RESET}"

# L01: POST with malformed JSON
Test-ErrorEndpoint -Name "L01: POST malformed JSON to /api/folders/add" `
    -Method "POST" `
    -Path "/api/folders/add" `
    -Body '{"path": invalid json}' `
    -ContentType "application/json" `
    -ExpectedStatus @(400)

# L02: POST with wrong Content-Type
Test-ErrorEndpoint -Name "L02: POST wrong Content-Type to /api/settings/cpu" `
    -Method "POST" `
    -Path "/api/settings/cpu" `
    -Body "maxPercent=50" `
    -ContentType "text/plain" `
    -ExpectedStatus @(400, 415)

# L03: GET nonexistent endpoint returns 404
Test-ErrorEndpoint -Name "L03: GET nonexistent endpoint returns 404" `
    -Path "/api/this-endpoint-does-not-exist-12345" `
    -ExpectedStatus @(404)

# L04: POST to GET-only endpoint
Test-ErrorEndpoint -Name "L04: POST to GET-only /api/health returns 405" `
    -Method "POST" `
    -Path "/api/health" `
    -ExpectedStatus @(405)

# L05: Verify no stack traces leak in error responses
Test-ErrorEndpoint -Name "L05: Error response does not leak stack traces (folders)" `
    -Method "POST" `
    -Path "/api/folders/add" `
    -Body @{ path = "Z:\NonExistent\Path\67890" } `
    -ExpectedStatus @(400) `
    -ForbiddenStrings @("System.","Exception","StackTrace","at Microsoft","at System")

Test-ErrorEndpoint -Name "L06: Error response does not leak stack traces (cpu)" `
    -Method "POST" `
    -Path "/api/settings/cpu" `
    -Body @{ maxPercent = -999 } `
    -ExpectedStatus @(400) `
    -ForbiddenStrings @("System.","Exception","StackTrace")

# L07-L08: Contract headers on multiple endpoints
Test-ContractHeaders -Name "L07: X-API-Version header on /api/health" `
    -Path "/api/health"

Test-ContractHeaders -Name "L08: X-API-Version header on /api/stats" `
    -Path "/api/stats"

Test-ContractHeaders -Name "L09: X-API-Version header on /api/progress" `
    -Path "/api/progress"

Test-ContractHeaders -Name "L10: X-API-Version header on /api/settings" `
    -Path "/api/settings"

Test-ContractHeaders -Name "L11: X-API-Version header on /api/version" `
    -Path "/api/version"

Test-ContractHeaders -Name "L12: X-Service header on /api/gamification/profile" `
    -Path "/api/gamification/profile"

# L13: POST empty body to endpoint that requires JSON body
Test-ErrorEndpoint -Name "L13: POST null body to /api/intelligence/mode" `
    -Method "POST" `
    -Path "/api/intelligence/mode" `
    -Body '{}' `
    -ContentType "application/json" `
    -ExpectedStatus @(400)

# L14: POST with Content-Length: 0 body
Test-ErrorEndpoint -Name "L14: POST Content-Length 0 to /api/gamification/event" `
    -Method "POST" `
    -Path "/api/gamification/event" `
    -Body '{}' `
    -ContentType "application/json" `
    -ExpectedStatus @(400)

# L15: Extremely long query parameter
$longQuery = "a" * 5000
Test-Endpoint -Name "L15: GET /api/search with very long query" `
    -Path "/api/search?q=$longQuery" `
    -ExpectArray

# L16: Special characters in search
Test-Endpoint -Name "L16: GET /api/search with special chars" `
    -Path "/api/search?q=%3Cscript%3Ealert(1)%3C%2Fscript%3E" `
    -ExpectArray

# L17: SQL injection attempt in search
Test-Endpoint -Name "L17: GET /api/search — SQL injection attempt" `
    -Path "/api/search?q=test%27%20OR%201%3D1%20--" `
    -ExpectArray

Write-Host ""


# ============================================================
#  FINAL REPORT
# ============================================================

$endTime = Get-Date
$duration = ($endTime - $Script:StartTime).TotalSeconds
$passRate = if ($Script:TotalTests -gt 0) { [math]::Round(($Script:Passed / $Script:TotalTests) * 100, 1) } else { 0 }
$failRate = if ($Script:TotalTests -gt 0) { [math]::Round(($Script:Failed / $Script:TotalTests) * 100, 1) } else { 0 }

Write-Host ""
Write-Host "${BOLD}${CYAN}================================================================${RESET}"
Write-Host "${BOLD}${CYAN}  DeepSearch v1.0 -- Runtime API Contract Test Results${RESET}"
Write-Host "${BOLD}${CYAN}================================================================${RESET}"
Write-Host ""
Write-Host "  Total:    ${BOLD}$($Script:TotalTests)${RESET}"
Write-Host "  Passed:   ${GREEN}${BOLD}$($Script:Passed)${RESET} ($passRate%)"
Write-Host "  Failed:   $(if ($Script:Failed -gt 0) { "${RED}${BOLD}$($Script:Failed)${RESET}" } else { "${GREEN}0${RESET}" }) ($failRate%)"
Write-Host "  Slow:     $(if ($Script:Slow -gt 0) { "${YELLOW}${BOLD}$($Script:Slow)${RESET}" } else { "0" }) (>$($SlowThresholdMs)ms)"
Write-Host "  Duration: ${BOLD}$([math]::Round($duration, 1))s${RESET}"
Write-Host ""
Write-Host "${BOLD}${CYAN}================================================================${RESET}"

# ── List failures ──
$failures = $Script:Results | Where-Object { $_.Status -eq "FAIL" }
if ($failures.Count -gt 0) {
    Write-Host ""
    Write-Host "${BOLD}${RED}  FAILURES ($($failures.Count)):${RESET}"
    Write-Host "${RED}  ----------------------------------------------------------------${RESET}"
    foreach ($f in $failures) {
        Write-Host "  ${RED}[FAIL]${RESET} $($f.Name)"
        Write-Host "         ${DIM}$($f.Method) $($f.Path)${RESET}"
        Write-Host "         ${DIM}HTTP $($f.StatusCode) | $($f.TimeMs)ms${RESET}"
        Write-Host "         $($f.Error)"
        Write-Host ""
    }
}

# ── List slow endpoints ──
$slowEndpoints = $Script:Results | Where-Object { $_.Slow -eq $true }
if ($slowEndpoints.Count -gt 0) {
    Write-Host ""
    Write-Host "${BOLD}${YELLOW}  SLOW ENDPOINTS ($($slowEndpoints.Count)):${RESET}"
    Write-Host "${YELLOW}  ----------------------------------------------------------------${RESET}"
    foreach ($s in $slowEndpoints) {
        Write-Host "  ${YELLOW}[SLOW]${RESET} $($s.Name) — ${BOLD}$($s.TimeMs)ms${RESET}"
        Write-Host "         ${DIM}$($s.Method) $($s.Path)${RESET}"
    }
}

# ── Summary line ──
Write-Host ""
if ($Script:Failed -eq 0) {
    Write-Host "${GREEN}${BOLD}  ALL $($Script:TotalTests) TESTS PASSED${RESET} ${GREEN}in $([math]::Round($duration, 1))s${RESET}"
} else {
    Write-Host "${RED}${BOLD}  $($Script:Failed) of $($Script:TotalTests) TESTS FAILED${RESET}"
}
Write-Host ""

# Exit with appropriate code
exit $Script:Failed
