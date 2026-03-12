# ========================================
# DeepSearch v1.0 -- Performance Benchmark Suite
# Fortune-10 QA Level -- Measured Performance Validation
# ========================================
#
# Usage:
#   .\Test-Performance.ps1                          # Run all benchmarks
#   .\Test-Performance.ps1 -Categories Search,Api   # Run specific categories
#   .\Test-Performance.ps1 -BaseUrl http://localhost:5000  # Custom service URL
#   .\Test-Performance.ps1 -GenerateDataset -FileCount 500 # Generate test data first
#   .\Test-Performance.ps1 -SkipThroughput           # Skip long-running throughput tests
#
# Requires: PowerShell 7+, DeepDupService running
# ========================================

[CmdletBinding()]
param(
    [string]$BaseUrl = "http://localhost:5000",
    [string[]]$Categories = @("SystemProfile","Search","Api","Memory","Cpu","Database","Throughput","Scale"),
    [switch]$GenerateDataset,
    [int]$FileCount = 1000,
    [switch]$SkipThroughput,
    [switch]$CleanupDataset,
    [string]$OutputDir = $null
)

# ============================================================
# GLOBALS & CONFIGURATION
# ============================================================

$ErrorActionPreference = "Continue"
$script:BenchmarkResults = [System.Collections.ArrayList]::new()
$script:StartTime = [System.Diagnostics.Stopwatch]::StartNew()
$script:TotalTests = 0
$script:PassCount = 0
$script:WarnCount = 0
$script:FailCount = 0
$script:SkipCount = 0
$script:ServiceAvailable = $false

if (-not $OutputDir) {
    $OutputDir = Join-Path $PSScriptRoot "results"
}
if (-not (Test-Path $OutputDir)) {
    New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
}

$script:JsonOutputPath = Join-Path $OutputDir ("perf-benchmark-{0}.json" -f (Get-Date -Format "yyyyMMdd-HHmmss"))

# ============================================================
# UNICODE BOX-DRAWING HELPERS
# ============================================================

function Write-BoxTop {
    param([int]$Width = 68)
    Write-Host ([char]0x2554) -NoNewline -ForegroundColor Cyan
    Write-Host ([string]::new([char]0x2550, $Width)) -NoNewline -ForegroundColor Cyan
    Write-Host ([char]0x2557) -ForegroundColor Cyan
}

function Write-BoxMid {
    param([int]$Width = 68)
    Write-Host ([char]0x2560) -NoNewline -ForegroundColor Cyan
    Write-Host ([string]::new([char]0x2550, $Width)) -NoNewline -ForegroundColor Cyan
    Write-Host ([char]0x2563) -ForegroundColor Cyan
}

function Write-BoxBot {
    param([int]$Width = 68)
    Write-Host ([char]0x255A) -NoNewline -ForegroundColor Cyan
    Write-Host ([string]::new([char]0x2550, $Width)) -NoNewline -ForegroundColor Cyan
    Write-Host ([char]0x255D) -ForegroundColor Cyan
}

function Write-BoxLine {
    param([string]$Text, [int]$Width = 68, [string]$Color = "White")
    $padded = $Text.PadRight($Width)
    if ($padded.Length -gt $Width) { $padded = $padded.Substring(0, $Width) }
    Write-Host ([char]0x2551) -NoNewline -ForegroundColor Cyan
    Write-Host $padded -NoNewline -ForegroundColor $Color
    Write-Host ([char]0x2551) -ForegroundColor Cyan
}

function Write-StatusLine {
    param([string]$Label, [string]$Value, [string]$Status = "", [int]$Width = 68)
    $statusTag = switch ($Status) {
        "PASS" { "[PASS]" }
        "WARN" { "[WARN]" }
        "FAIL" { "[FAIL]" }
        "SKIP" { "[SKIP]" }
        "INFO" { "[INFO]" }
        default { "" }
    }
    $statusColor = switch ($Status) {
        "PASS" { "Green" }
        "WARN" { "Yellow" }
        "FAIL" { "Red" }
        "SKIP" { "DarkGray" }
        default { "White" }
    }
    $lineContent = "  {0}: {1}" -f $Label, $Value
    $availWidth = $Width - $statusTag.Length
    $padded = $lineContent.PadRight($availWidth)
    if ($padded.Length -gt $availWidth) { $padded = $padded.Substring(0, $availWidth) }
    Write-Host ([char]0x2551) -NoNewline -ForegroundColor Cyan
    Write-Host $padded -NoNewline -ForegroundColor White
    Write-Host $statusTag -NoNewline -ForegroundColor $statusColor
    Write-Host ([char]0x2551) -ForegroundColor Cyan
}

# ============================================================
# MEASUREMENT UTILITIES
# ============================================================

function Measure-HttpRequest {
    param(
        [string]$Url,
        [string]$Method = "GET",
        [object]$Body = $null,
        [int]$TimeoutSec = 30
    )
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $result = @{
        StatusCode = 0
        LatencyMs  = 0
        Success    = $false
        Error      = $null
        Body       = $null
    }
    try {
        $params = @{
            Uri                = $Url
            Method             = $Method
            TimeoutSec         = $TimeoutSec
            UseBasicParsing    = $true
            ErrorAction        = "Stop"
        }
        if ($Body) {
            $params.Body = ($Body | ConvertTo-Json -Depth 10)
            $params.ContentType = "application/json"
        }
        $response = Invoke-WebRequest @params
        $sw.Stop()
        $result.StatusCode = $response.StatusCode
        $result.LatencyMs  = $sw.Elapsed.TotalMilliseconds
        $result.Success    = ($response.StatusCode -ge 200 -and $response.StatusCode -lt 400)
        $result.Body       = $response.Content
    }
    catch {
        $sw.Stop()
        $result.LatencyMs = $sw.Elapsed.TotalMilliseconds
        $result.Error     = $_.Exception.Message
        if ($_.Exception.Response) {
            $result.StatusCode = [int]$_.Exception.Response.StatusCode
        }
    }
    return $result
}

function Get-Percentiles {
    param([double[]]$Values)
    if ($Values.Count -eq 0) {
        return @{ Min = 0; Max = 0; Avg = 0; P50 = 0; P95 = 0; P99 = 0; Count = 0 }
    }
    $sorted = $Values | Sort-Object
    $count  = $sorted.Count
    return @{
        Min   = [math]::Round($sorted[0], 2)
        Max   = [math]::Round($sorted[-1], 2)
        Avg   = [math]::Round(($sorted | Measure-Object -Average).Average, 2)
        P50   = [math]::Round($sorted[[math]::Floor($count * 0.50)], 2)
        P95   = [math]::Round($sorted[[math]::Min($count - 1, [math]::Floor($count * 0.95))], 2)
        P99   = [math]::Round($sorted[[math]::Min($count - 1, [math]::Floor($count * 0.99))], 2)
        Count = $count
    }
}

function Record-BenchmarkResult {
    param(
        [string]$Id,
        [string]$Category,
        [string]$Name,
        [string]$Status,         # PASS, WARN, FAIL, SKIP
        [hashtable]$Metrics = @{},
        [string]$Detail = ""
    )
    $script:TotalTests++
    switch ($Status) {
        "PASS" { $script:PassCount++ }
        "WARN" { $script:WarnCount++ }
        "FAIL" { $script:FailCount++ }
        "SKIP" { $script:SkipCount++ }
    }
    $entry = @{
        Id        = $Id
        Category  = $Category
        Name      = $Name
        Status    = $Status
        Metrics   = $Metrics
        Detail    = $Detail
        Timestamp = (Get-Date).ToString("o")
    }
    $script:BenchmarkResults.Add($entry) | Out-Null
}

function Test-ServiceReachable {
    try {
        $r = Invoke-WebRequest -Uri "$BaseUrl/api/health" -TimeoutSec 5 -UseBasicParsing -ErrorAction Stop
        return ($r.StatusCode -eq 200)
    }
    catch {
        return $false
    }
}

function Format-Bytes {
    param([long]$Bytes)
    if ($Bytes -ge 1GB) { return "{0:F1} GB" -f ($Bytes / 1GB) }
    if ($Bytes -ge 1MB) { return "{0:F1} MB" -f ($Bytes / 1MB) }
    if ($Bytes -ge 1KB) { return "{0:F1} KB" -f ($Bytes / 1KB) }
    return "$Bytes B"
}

# ============================================================
# 1. HARDWARE DETECTION & SYSTEM PROFILE
# ============================================================

function Get-SystemProfile {
    Write-BoxMid
    Write-BoxLine "  System Profile" -Color Yellow

    $profile = @{}

    # CPU
    try {
        $cpu = Get-CimInstance -ClassName Win32_Processor -ErrorAction Stop | Select-Object -First 1
        $cpuName  = ($cpu.Name -replace '\s+', ' ').Trim()
        $cpuCores = $cpu.NumberOfCores
        $cpuLogical = $cpu.NumberOfLogicalProcessors
        $cpuClock = "{0:F2} GHz" -f ($cpu.MaxClockSpeed / 1000)
        $profile.Cpu = "$cpuName ($cpuCores cores / $cpuLogical threads, $cpuClock)"
        Write-StatusLine "CPU" $profile.Cpu "INFO"
    }
    catch {
        $profile.Cpu = "Detection failed: $($_.Exception.Message)"
        Write-StatusLine "CPU" "Detection failed" "WARN"
    }

    # RAM
    try {
        $os = Get-CimInstance -ClassName Win32_OperatingSystem -ErrorAction Stop
        $totalRam  = [math]::Round($os.TotalVisibleMemorySize / 1MB, 1)
        $freeRam   = [math]::Round($os.FreePhysicalMemory / 1MB, 1)
        $profile.Ram = "{0} GB total, {1} GB available" -f $totalRam, $freeRam
        $profile.RamTotalGB = $totalRam
        $profile.RamFreeGB  = $freeRam
        Write-StatusLine "RAM" $profile.Ram "INFO"
    }
    catch {
        $profile.Ram = "Detection failed"
        Write-StatusLine "RAM" "Detection failed" "WARN"
    }

    # Storage
    try {
        $driveLetter = (Split-Path $BaseUrl -ErrorAction SilentlyContinue) # fallback
        $scriptDrive = (Split-Path $PSScriptRoot -Qualifier -ErrorAction SilentlyContinue)
        if (-not $scriptDrive) { $scriptDrive = "C:" }
        $disk = Get-CimInstance -ClassName Win32_LogicalDisk -Filter "DeviceID='$scriptDrive'" -ErrorAction Stop
        $freeSpace  = Format-Bytes $disk.FreeSpace
        $totalSpace = Format-Bytes $disk.Size

        # Detect SSD vs HDD
        $driveType = "Unknown"
        try {
            $physDisks = Get-PhysicalDisk -ErrorAction Stop
            foreach ($pd in $physDisks) {
                if ($pd.MediaType -eq "SSD" -or $pd.MediaType -eq "4") { $driveType = "SSD"; break }
                if ($pd.MediaType -eq "HDD" -or $pd.MediaType -eq "3") { $driveType = "HDD"; break }
                if ($pd.BusType -eq "NVMe") { $driveType = "NVMe SSD"; break }
            }
        }
        catch {
            $driveType = "Unknown"
        }
        $profile.Storage = "$driveType, $freeSpace free / $totalSpace total ($scriptDrive)"
        Write-StatusLine "Storage" $profile.Storage "INFO"
    }
    catch {
        $profile.Storage = "Detection failed"
        Write-StatusLine "Storage" "Detection failed" "WARN"
    }

    # OS
    try {
        $osInfo = Get-CimInstance -ClassName Win32_OperatingSystem -ErrorAction Stop
        $profile.OS = "{0} (Build {1})" -f $osInfo.Caption.Trim(), $osInfo.BuildNumber
        Write-StatusLine "OS" $profile.OS "INFO"
    }
    catch {
        $profile.OS = $PSVersionTable.OS
        Write-StatusLine "OS" $profile.OS "INFO"
    }

    # .NET Runtime
    try {
        $dotnetVersion = & dotnet --version 2>$null
        if ($dotnetVersion) {
            $profile.DotNet = $dotnetVersion.Trim()
        } else {
            $profile.DotNet = "Not detected"
        }
        Write-StatusLine ".NET" $profile.DotNet "INFO"
    }
    catch {
        $profile.DotNet = "Not detected"
        Write-StatusLine ".NET" "Not detected" "WARN"
    }

    # GPU
    try {
        $gpu = Get-CimInstance -ClassName Win32_VideoController -ErrorAction Stop | Select-Object -First 1
        $profile.GPU = $gpu.Name.Trim()
        Write-StatusLine "GPU" $profile.GPU "INFO"
    }
    catch {
        $profile.GPU = "Not detected"
        Write-StatusLine "GPU" "Not detected" "INFO"
    }

    # Power
    try {
        $battery = Get-CimInstance -ClassName Win32_Battery -ErrorAction SilentlyContinue
        if ($battery) {
            $charging = if ($battery.BatteryStatus -eq 2) { "AC (charging)" }
                        elseif ($battery.BatteryStatus -eq 1) { "Battery ($($battery.EstimatedChargeRemaining)%)" }
                        else { "AC (plugged in)" }
            $profile.Power = $charging
        }
        else {
            $profile.Power = "AC (desktop / no battery)"
        }
        Write-StatusLine "Power" $profile.Power "INFO"
    }
    catch {
        $profile.Power = "Detection failed"
        Write-StatusLine "Power" "Detection failed" "WARN"
    }

    # PowerShell Version
    $profile.PowerShell = "PowerShell $($PSVersionTable.PSVersion)"
    Write-StatusLine "Shell" $profile.PowerShell "INFO"

    return $profile
}

# ============================================================
# 2. SEARCH LATENCY BENCHMARKS
# ============================================================

function Test-SearchLatency {
    Write-BoxMid
    Write-BoxLine "  Search Latency Benchmarks" -Color Yellow

    if (-not $script:ServiceAvailable) {
        Write-StatusLine "SKIP" "Service not reachable" "SKIP"
        Record-BenchmarkResult "P-SRCH-ALL" "Search" "All search tests" "SKIP" -Detail "Service not reachable"
        return
    }

    $searchTests = @(
        @{ Id = "P-SRCH-001"; Name = "Simple single-word search"; Query = "test"; Iterations = 10 }
        @{ Id = "P-SRCH-002"; Name = "Multi-word search"; Query = "project report document"; Iterations = 10 }
        @{ Id = "P-SRCH-003"; Name = "Power operator (size:>10MB)"; Query = "size:>10MB"; Iterations = 10 }
        @{ Id = "P-SRCH-004"; Name = "Extension filter (ext:.pdf)"; Query = "ext:.pdf"; Iterations = 10 }
        @{ Id = "P-SRCH-005"; Name = "Search with no results"; Query = "zzxxyy_nonexistent_99887766"; Iterations = 10 }
        @{ Id = "P-SRCH-006"; Name = "Ranked search"; Query = $null; Iterations = 10; Endpoint = "ranked" }
        @{ Id = "P-SRCH-007"; Name = "Search during scan"; Query = "test"; Iterations = 5; DuringScan = $true }
    )

    foreach ($test in $searchTests) {
        $latencies = [System.Collections.ArrayList]::new()
        try {
            # For scan-during-search test, start a scan first
            if ($test.DuringScan) {
                try {
                    Invoke-WebRequest -Uri "$BaseUrl/api/scan/start" -Method POST -TimeoutSec 5 -UseBasicParsing -ErrorAction SilentlyContinue -ContentType "application/json" -Body '{}' | Out-Null
                    Start-Sleep -Milliseconds 500
                }
                catch { }
            }

            for ($i = 0; $i -lt $test.Iterations; $i++) {
                $url = if ($test.Endpoint -eq "ranked") {
                    "$BaseUrl/api/search/ranked?q=test&limit=50"
                } else {
                    "$BaseUrl/api/search?q=$([System.Uri]::EscapeDataString($test.Query))"
                }
                $r = Measure-HttpRequest -Url $url
                if ($r.Success) {
                    $latencies.Add($r.LatencyMs) | Out-Null
                }
            }

            # Stop scan if we started one
            if ($test.DuringScan) {
                try {
                    Invoke-WebRequest -Uri "$BaseUrl/api/scan/stop" -Method POST -TimeoutSec 5 -UseBasicParsing -ErrorAction SilentlyContinue | Out-Null
                }
                catch { }
            }

            if ($latencies.Count -eq 0) {
                Record-BenchmarkResult $test.Id "Search" $test.Name "FAIL" -Detail "All requests failed"
                Write-StatusLine $test.Name "All requests failed" "FAIL"
                continue
            }

            $stats = Get-Percentiles -Values ($latencies.ToArray([double]))
            $status = if ($stats.P99 -gt 500) { "FAIL" }
                      elseif ($stats.P95 -gt 200) { "WARN" }
                      else { "PASS" }

            $detail = "p50={0}ms  p95={1}ms  p99={2}ms" -f $stats.P50, $stats.P95, $stats.P99
            Record-BenchmarkResult $test.Id "Search" $test.Name $status -Metrics $stats -Detail $detail
            Write-StatusLine $test.Name $detail $status
        }
        catch {
            Record-BenchmarkResult $test.Id "Search" $test.Name "FAIL" -Detail $_.Exception.Message
            Write-StatusLine $test.Name "Error: $($_.Exception.Message)" "FAIL"
        }
    }

    # P-SRCH-008: Throughput (50 sequential searches)
    try {
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $successCount = 0
        for ($i = 0; $i -lt 50; $i++) {
            $r = Measure-HttpRequest -Url "$BaseUrl/api/search?q=file$i"
            if ($r.Success) { $successCount++ }
        }
        $sw.Stop()
        $qps = [math]::Round($successCount / $sw.Elapsed.TotalSeconds, 2)
        $status = if ($qps -lt 5) { "FAIL" } elseif ($qps -lt 20) { "WARN" } else { "PASS" }
        $detail = "$qps queries/sec ($successCount/50 success in {0:F1}s)" -f $sw.Elapsed.TotalSeconds
        Record-BenchmarkResult "P-SRCH-008" "Search" "50 sequential searches throughput" $status `
            -Metrics @{ QueriesPerSec = $qps; SuccessCount = $successCount; ElapsedSec = [math]::Round($sw.Elapsed.TotalSeconds, 2) } `
            -Detail $detail
        Write-StatusLine "Sequential throughput" $detail $status
    }
    catch {
        Record-BenchmarkResult "P-SRCH-008" "Search" "50 sequential searches" "FAIL" -Detail $_.Exception.Message
        Write-StatusLine "Sequential throughput" "Error: $($_.Exception.Message)" "FAIL"
    }
}

# ============================================================
# 3. API RESPONSE TIME BENCHMARKS
# ============================================================

function Test-ApiLatency {
    Write-BoxMid
    Write-BoxLine "  API Response Time Benchmarks" -Color Yellow

    if (-not $script:ServiceAvailable) {
        Write-StatusLine "SKIP" "Service not reachable" "SKIP"
        Record-BenchmarkResult "P-API-ALL" "API" "All API tests" "SKIP" -Detail "Service not reachable"
        return
    }

    $apiTests = @(
        @{ Id = "P-API-001"; Name = "GET /api/health";                Url = "$BaseUrl/api/health";                Threshold = 50  }
        @{ Id = "P-API-002"; Name = "GET /api/progress";              Url = "$BaseUrl/api/progress";              Threshold = 100 }
        @{ Id = "P-API-003"; Name = "GET /api/stats";                 Url = "$BaseUrl/api/stats";                 Threshold = 200 }
        @{ Id = "P-API-004"; Name = "GET /api/folders";               Url = "$BaseUrl/api/folders";               Threshold = 200 }
        @{ Id = "P-API-005"; Name = "GET /api/dupes/exact";           Url = "$BaseUrl/api/dupes/exact";           Threshold = 500 }
        @{ Id = "P-API-006"; Name = "GET /api/dupes/near";            Url = "$BaseUrl/api/dupes/near";            Threshold = 500 }
        @{ Id = "P-API-007"; Name = "GET /api/coverage";              Url = "$BaseUrl/api/coverage";              Threshold = 200 }
        @{ Id = "P-API-008"; Name = "GET /api/gamification/profile";  Url = "$BaseUrl/api/gamification/profile";  Threshold = 200 }
        @{ Id = "P-API-009"; Name = "GET /api/diagnostics";           Url = "$BaseUrl/api/diagnostics";           Threshold = 200 }
        @{ Id = "P-API-010"; Name = "GET /api/adaptive/insights";     Url = "$BaseUrl/api/adaptive/insights";     Threshold = 300 }
    )

    foreach ($test in $apiTests) {
        $latencies = [System.Collections.ArrayList]::new()
        try {
            for ($i = 0; $i -lt 5; $i++) {
                $r = Measure-HttpRequest -Url $test.Url
                if ($r.Success) {
                    $latencies.Add($r.LatencyMs) | Out-Null
                }
            }

            if ($latencies.Count -eq 0) {
                Record-BenchmarkResult $test.Id "API" $test.Name "FAIL" -Detail "All 5 requests failed"
                Write-StatusLine $test.Name "All requests failed" "FAIL"
                continue
            }

            $stats = Get-Percentiles -Values ($latencies.ToArray([double]))
            $warnThreshold = $test.Threshold
            $failThreshold = $test.Threshold * 2.5

            $status = if ($stats.P95 -gt $failThreshold) { "FAIL" }
                      elseif ($stats.P95 -gt $warnThreshold) { "WARN" }
                      else { "PASS" }

            $detail = "p50={0}ms p95={1}ms (limit={2}ms)" -f $stats.P50, $stats.P95, $test.Threshold
            Record-BenchmarkResult $test.Id "API" $test.Name $status -Metrics ($stats + @{ Threshold = $test.Threshold }) -Detail $detail
            Write-StatusLine $test.Name $detail $status
        }
        catch {
            Record-BenchmarkResult $test.Id "API" $test.Name "FAIL" -Detail $_.Exception.Message
            Write-StatusLine $test.Name "Error: $($_.Exception.Message)" "FAIL"
        }
    }
}

# ============================================================
# 4. MEMORY USAGE BENCHMARKS
# ============================================================

function Test-MemoryUsage {
    Write-BoxMid
    Write-BoxLine "  Memory Usage Benchmarks" -Color Yellow

    if (-not $script:ServiceAvailable) {
        Write-StatusLine "SKIP" "Service not reachable" "SKIP"
        Record-BenchmarkResult "P-MEM-ALL" "Memory" "All memory tests" "SKIP" -Detail "Service not reachable"
        return
    }

    # Find the DeepDupService process
    $proc = $null
    try {
        $proc = Get-Process -Name "DeepDupService" -ErrorAction SilentlyContinue | Select-Object -First 1
        if (-not $proc) {
            # Try finding by dotnet hosting the service
            $proc = Get-Process -Name "dotnet" -ErrorAction SilentlyContinue |
                Where-Object { $_.MainWindowTitle -match "DeepDup" -or $_.CommandLine -match "DeepDup" } |
                Select-Object -First 1
        }
    }
    catch { }

    # Fallback: use the /api/diagnostics endpoint
    $diagData = $null
    try {
        $r = Measure-HttpRequest -Url "$BaseUrl/api/diagnostics"
        if ($r.Success) {
            $diagData = $r.Body | ConvertFrom-Json
        }
    }
    catch { }

    # P-MEM-001: Idle memory baseline
    try {
        $workingSetBytes = if ($proc) { $proc.WorkingSet64 } elseif ($diagData) { $diagData.workingSetBytes } else { 0 }
        $workingSetMB = [math]::Round($workingSetBytes / 1MB, 1)
        $status = if ($workingSetMB -gt 300) { "FAIL" } elseif ($workingSetMB -gt 200) { "WARN" } else { "PASS" }
        $detail = "$workingSetMB MB working set"
        Record-BenchmarkResult "P-MEM-001" "Memory" "Idle memory (working set)" $status `
            -Metrics @{ WorkingSetMB = $workingSetMB; WorkingSetBytes = $workingSetBytes } `
            -Detail $detail
        Write-StatusLine "Idle memory" $detail $status
    }
    catch {
        Record-BenchmarkResult "P-MEM-001" "Memory" "Idle memory" "FAIL" -Detail $_.Exception.Message
        Write-StatusLine "Idle memory" "Error: $($_.Exception.Message)" "FAIL"
    }

    $baselineWorkingSetMB = if ($workingSetMB) { $workingSetMB } else { 0 }

    # P-MEM-002: Memory after 100 search queries
    try {
        for ($i = 0; $i -lt 100; $i++) {
            Measure-HttpRequest -Url "$BaseUrl/api/search?q=testquery$i" | Out-Null
        }

        # Re-measure
        Start-Sleep -Milliseconds 500
        if ($proc) { $proc.Refresh() }
        $postSearchBytes = 0
        if ($proc) {
            $postSearchBytes = $proc.WorkingSet64
        }
        else {
            $r2 = Measure-HttpRequest -Url "$BaseUrl/api/diagnostics"
            if ($r2.Success) {
                $d2 = $r2.Body | ConvertFrom-Json
                $postSearchBytes = $d2.workingSetBytes
            }
        }
        $postSearchMB = [math]::Round($postSearchBytes / 1MB, 1)
        $deltaMB = [math]::Round($postSearchMB - $baselineWorkingSetMB, 1)
        $status = if ($deltaMB -gt 100) { "FAIL" } elseif ($deltaMB -gt 50) { "WARN" } else { "PASS" }
        $detail = "$postSearchMB MB (+$deltaMB MB delta after 100 queries)"
        Record-BenchmarkResult "P-MEM-002" "Memory" "Memory after 100 searches" $status `
            -Metrics @{ PostSearchMB = $postSearchMB; DeltaMB = $deltaMB; BaselineMB = $baselineWorkingSetMB } `
            -Detail $detail
        Write-StatusLine "Post-100-search" $detail $status
    }
    catch {
        Record-BenchmarkResult "P-MEM-002" "Memory" "Memory after 100 searches" "FAIL" -Detail $_.Exception.Message
        Write-StatusLine "Post-100-search" "Error: $($_.Exception.Message)" "FAIL"
    }

    # P-MEM-003: Memory after hitting all endpoints
    try {
        $endpoints = @(
            "/api/health", "/api/progress", "/api/stats", "/api/stats/types",
            "/api/folders", "/api/coverage", "/api/coverage/summary",
            "/api/dupes/exact", "/api/dupes/near", "/api/dupes/folders",
            "/api/diagnostics", "/api/settings", "/api/settings/courtesy",
            "/api/gamification/profile", "/api/gamification/achievements",
            "/api/gamification/missions", "/api/gamification/feed",
            "/api/intelligence/status", "/api/intelligence/models",
            "/api/adaptive/insights", "/api/adaptive/summary",
            "/api/privacy/status", "/api/profiles",
            "/api/watcher/status", "/api/version",
            "/api/storage/status", "/api/search?q=benchmark",
            "/api/search/ranked?q=benchmark&limit=10",
            "/api/scan/history"
        )
        foreach ($ep in $endpoints) {
            Measure-HttpRequest -Url "$BaseUrl$ep" | Out-Null
        }

        Start-Sleep -Milliseconds 500
        if ($proc) { $proc.Refresh() }
        $postAllBytes = 0
        if ($proc) {
            $postAllBytes = $proc.WorkingSet64
        }
        else {
            $r3 = Measure-HttpRequest -Url "$BaseUrl/api/diagnostics"
            if ($r3.Success) {
                $d3 = $r3.Body | ConvertFrom-Json
                $postAllBytes = $d3.workingSetBytes
            }
        }
        $postAllMB = [math]::Round($postAllBytes / 1MB, 1)
        $status = if ($postAllMB -gt 500) { "FAIL" } elseif ($postAllMB -gt 300) { "WARN" } else { "PASS" }
        $detail = "$postAllMB MB after exercising all endpoints"
        Record-BenchmarkResult "P-MEM-003" "Memory" "Memory after all endpoints" $status `
            -Metrics @{ PostAllMB = $postAllMB } `
            -Detail $detail
        Write-StatusLine "Post-all-endpoints" $detail $status
    }
    catch {
        Record-BenchmarkResult "P-MEM-003" "Memory" "Memory after all endpoints" "FAIL" -Detail $_.Exception.Message
        Write-StatusLine "Post-all-endpoints" "Error: $($_.Exception.Message)" "FAIL"
    }

    # P-MEM-004: GC collection count
    try {
        $r4 = Measure-HttpRequest -Url "$BaseUrl/api/diagnostics"
        if ($r4.Success) {
            $d4 = $r4.Body | ConvertFrom-Json
            $gcMemMB = [math]::Round($d4.gcMemoryBytes / 1MB, 1)
            $detail = "GC heap: $gcMemMB MB"
            Record-BenchmarkResult "P-MEM-004" "Memory" "GC memory info" "PASS" `
                -Metrics @{ GcHeapMB = $gcMemMB } `
                -Detail $detail
            Write-StatusLine "GC memory" $detail "PASS"
        }
        else {
            Record-BenchmarkResult "P-MEM-004" "Memory" "GC memory info" "SKIP" -Detail "Diagnostics unavailable"
            Write-StatusLine "GC memory" "Diagnostics unavailable" "SKIP"
        }
    }
    catch {
        Record-BenchmarkResult "P-MEM-004" "Memory" "GC memory info" "FAIL" -Detail $_.Exception.Message
        Write-StatusLine "GC memory" "Error" "FAIL"
    }

    # P-MEM-005: Private bytes vs working set comparison
    try {
        $privateBytes = 0
        $wsBytes = 0
        if ($proc) {
            $privateBytes = $proc.PrivateMemorySize64
            $wsBytes = $proc.WorkingSet64
        }
        elseif ($diagData) {
            $wsBytes = $diagData.workingSetBytes
            $privateBytes = $wsBytes # fallback if process not accessible
        }
        $privateMB = [math]::Round($privateBytes / 1MB, 1)
        $wsMB = [math]::Round($wsBytes / 1MB, 1)
        $ratio = if ($wsMB -gt 0) { [math]::Round($privateMB / $wsMB, 2) } else { 0 }
        $status = if ($ratio -gt 2.0) { "WARN" } else { "PASS" }
        $detail = "Private: $privateMB MB / WS: $wsMB MB (ratio: $ratio)"
        Record-BenchmarkResult "P-MEM-005" "Memory" "Private bytes vs working set" $status `
            -Metrics @{ PrivateMB = $privateMB; WorkingSetMB = $wsMB; Ratio = $ratio } `
            -Detail $detail
        Write-StatusLine "Private vs WS" $detail $status
    }
    catch {
        Record-BenchmarkResult "P-MEM-005" "Memory" "Private bytes vs working set" "FAIL" -Detail $_.Exception.Message
        Write-StatusLine "Private vs WS" "Error" "FAIL"
    }
}

# ============================================================
# 5. CPU USAGE BENCHMARKS
# ============================================================

function Test-CpuUsage {
    Write-BoxMid
    Write-BoxLine "  CPU Usage Benchmarks" -Color Yellow

    if (-not $script:ServiceAvailable) {
        Write-StatusLine "SKIP" "Service not reachable" "SKIP"
        Record-BenchmarkResult "P-CPU-ALL" "CPU" "All CPU tests" "SKIP" -Detail "Service not reachable"
        return
    }

    # P-CPU-001: Idle CPU over 5 seconds
    try {
        $cpuSamples = [System.Collections.ArrayList]::new()
        for ($i = 0; $i -lt 5; $i++) {
            $r = Measure-HttpRequest -Url "$BaseUrl/api/diagnostics"
            if ($r.Success) {
                $d = $r.Body | ConvertFrom-Json
                $cpuSamples.Add($d.cpuPercent) | Out-Null
            }
            Start-Sleep -Seconds 1
        }
        if ($cpuSamples.Count -gt 0) {
            $avgCpu = [math]::Round(($cpuSamples | Measure-Object -Average).Average, 1)
            $maxCpu = [math]::Round(($cpuSamples | Measure-Object -Maximum).Maximum, 1)
            $status = if ($avgCpu -gt 15) { "FAIL" } elseif ($avgCpu -gt 5) { "WARN" } else { "PASS" }
            $detail = "avg={0}%, max={1}% over 5 samples" -f $avgCpu, $maxCpu
            Record-BenchmarkResult "P-CPU-001" "CPU" "Idle CPU usage" $status `
                -Metrics @{ AvgCpu = $avgCpu; MaxCpu = $maxCpu; Samples = $cpuSamples.Count } `
                -Detail $detail
            Write-StatusLine "Idle CPU" $detail $status
        }
        else {
            Record-BenchmarkResult "P-CPU-001" "CPU" "Idle CPU usage" "SKIP" -Detail "Could not collect samples"
            Write-StatusLine "Idle CPU" "No samples collected" "SKIP"
        }
    }
    catch {
        Record-BenchmarkResult "P-CPU-001" "CPU" "Idle CPU usage" "FAIL" -Detail $_.Exception.Message
        Write-StatusLine "Idle CPU" "Error" "FAIL"
    }

    # P-CPU-002: CPU during search burst
    try {
        # Take baseline reading
        $r0 = Measure-HttpRequest -Url "$BaseUrl/api/diagnostics"
        $baselineCpu = if ($r0.Success) { ($r0.Body | ConvertFrom-Json).cpuPercent } else { 0 }

        # Fire 10 search queries rapidly
        $burstSamples = [System.Collections.ArrayList]::new()
        $jobs = @()
        for ($i = 0; $i -lt 10; $i++) {
            Measure-HttpRequest -Url "$BaseUrl/api/search?q=benchmark_burst_$i" | Out-Null
        }

        # Sample CPU during and after burst
        for ($s = 0; $s -lt 3; $s++) {
            $r = Measure-HttpRequest -Url "$BaseUrl/api/diagnostics"
            if ($r.Success) {
                $burstSamples.Add(($r.Body | ConvertFrom-Json).cpuPercent) | Out-Null
            }
            Start-Sleep -Milliseconds 300
        }

        if ($burstSamples.Count -gt 0) {
            $peakCpu = [math]::Round(($burstSamples | Measure-Object -Maximum).Maximum, 1)
            $avgBurstCpu = [math]::Round(($burstSamples | Measure-Object -Average).Average, 1)
            $detail = "peak={0}%, avg={1}% (baseline={2}%)" -f $peakCpu, $avgBurstCpu, $baselineCpu
            Record-BenchmarkResult "P-CPU-002" "CPU" "CPU during search burst" "PASS" `
                -Metrics @{ PeakCpu = $peakCpu; AvgCpu = $avgBurstCpu; BaselineCpu = $baselineCpu } `
                -Detail $detail
            Write-StatusLine "Search burst CPU" $detail "PASS"
        }
        else {
            Record-BenchmarkResult "P-CPU-002" "CPU" "CPU during search burst" "SKIP" -Detail "No samples"
            Write-StatusLine "Search burst CPU" "No samples" "SKIP"
        }
    }
    catch {
        Record-BenchmarkResult "P-CPU-002" "CPU" "CPU during search burst" "FAIL" -Detail $_.Exception.Message
        Write-StatusLine "Search burst CPU" "Error" "FAIL"
    }

    # P-CPU-003: CPU governor accuracy check
    try {
        $r = Measure-HttpRequest -Url "$BaseUrl/api/diagnostics"
        if ($r.Success) {
            $d = $r.Body | ConvertFrom-Json
            $reportedCpu = $d.cpuPercent
            $detail = "Reported CPU: $reportedCpu% (from /api/diagnostics cpuPercent field)"
            # We cannot independently verify accuracy here, but we can check it is within sane bounds
            $status = if ($reportedCpu -ge 0 -and $reportedCpu -le 100) { "PASS" } else { "WARN" }
            Record-BenchmarkResult "P-CPU-003" "CPU" "CPU governor accuracy" $status `
                -Metrics @{ ReportedCpu = $reportedCpu } `
                -Detail $detail
            Write-StatusLine "CPU governor" $detail $status
        }
        else {
            Record-BenchmarkResult "P-CPU-003" "CPU" "CPU governor accuracy" "SKIP" -Detail "Diagnostics endpoint failed"
            Write-StatusLine "CPU governor" "Diagnostics unavailable" "SKIP"
        }
    }
    catch {
        Record-BenchmarkResult "P-CPU-003" "CPU" "CPU governor accuracy" "FAIL" -Detail $_.Exception.Message
        Write-StatusLine "CPU governor" "Error" "FAIL"
    }
}

# ============================================================
# 6. DATABASE PERFORMANCE
# ============================================================

function Test-DbPerformance {
    Write-BoxMid
    Write-BoxLine "  Database Performance Benchmarks" -Color Yellow

    if (-not $script:ServiceAvailable) {
        Write-StatusLine "SKIP" "Service not reachable" "SKIP"
        Record-BenchmarkResult "P-DB-ALL" "Database" "All DB tests" "SKIP" -Detail "Service not reachable"
        return
    }

    # P-DB-001: DB file size
    try {
        $r = Measure-HttpRequest -Url "$BaseUrl/api/diagnostics"
        if ($r.Success) {
            $d = $r.Body | ConvertFrom-Json
            $dbSizeMB = [math]::Round($d.dbSizeBytes / 1MB, 2)
            $dbSizeFormatted = Format-Bytes $d.dbSizeBytes
            $detail = "$dbSizeFormatted ($($d.dbSizeBytes) bytes)"
            Record-BenchmarkResult "P-DB-001" "Database" "DB file size" "PASS" `
                -Metrics @{ DbSizeBytes = $d.dbSizeBytes; DbSizeMB = $dbSizeMB } `
                -Detail $detail
            Write-StatusLine "DB file size" $detail "PASS"
        }
        else {
            Record-BenchmarkResult "P-DB-001" "Database" "DB file size" "SKIP" -Detail "Diagnostics unavailable"
            Write-StatusLine "DB file size" "Unavailable" "SKIP"
        }
    }
    catch {
        Record-BenchmarkResult "P-DB-001" "Database" "DB file size" "FAIL" -Detail $_.Exception.Message
        Write-StatusLine "DB file size" "Error" "FAIL"
    }

    # P-DB-002: /api/diagnostics/integrity response time
    $dbEndpointTests = @(
        @{ Id = "P-DB-002"; Name = "Integrity check";   Url = "$BaseUrl/api/diagnostics/integrity";     Threshold = 2000 }
        @{ Id = "P-DB-003"; Name = "DB health";          Url = "$BaseUrl/api/diagnostics/db-health";     Threshold = 1000 }
        @{ Id = "P-DB-004"; Name = "Verify hashes";      Url = "$BaseUrl/api/diagnostics/verify-hashes"; Threshold = 5000 }
        @{ Id = "P-DB-005"; Name = "Stats aggregation";  Url = "$BaseUrl/api/stats";                     Threshold = 500  }
    )

    foreach ($test in $dbEndpointTests) {
        try {
            $latencies = [System.Collections.ArrayList]::new()
            for ($i = 0; $i -lt 3; $i++) {
                $r = Measure-HttpRequest -Url $test.Url -TimeoutSec 30
                if ($r.Success) {
                    $latencies.Add($r.LatencyMs) | Out-Null
                }
            }

            if ($latencies.Count -eq 0) {
                Record-BenchmarkResult $test.Id "Database" $test.Name "FAIL" -Detail "All requests failed"
                Write-StatusLine $test.Name "All requests failed" "FAIL"
                continue
            }

            $stats = Get-Percentiles -Values ($latencies.ToArray([double]))
            $status = if ($stats.P95 -gt ($test.Threshold * 2)) { "FAIL" }
                      elseif ($stats.P95 -gt $test.Threshold) { "WARN" }
                      else { "PASS" }
            $detail = "p50={0}ms p95={1}ms (limit={2}ms)" -f $stats.P50, $stats.P95, $test.Threshold
            Record-BenchmarkResult $test.Id "Database" $test.Name $status `
                -Metrics ($stats + @{ Threshold = $test.Threshold }) `
                -Detail $detail
            Write-StatusLine $test.Name $detail $status
        }
        catch {
            Record-BenchmarkResult $test.Id "Database" $test.Name "FAIL" -Detail $_.Exception.Message
            Write-StatusLine $test.Name "Error: $($_.Exception.Message)" "FAIL"
        }
    }
}

# ============================================================
# 7. THROUGHPUT BENCHMARKS
# ============================================================

function Test-Throughput {
    Write-BoxMid
    Write-BoxLine "  Throughput Benchmarks" -Color Yellow

    if (-not $script:ServiceAvailable) {
        Write-StatusLine "SKIP" "Service not reachable" "SKIP"
        Record-BenchmarkResult "P-THRU-ALL" "Throughput" "All throughput tests" "SKIP" -Detail "Service not reachable"
        return
    }

    if ($SkipThroughput) {
        Write-StatusLine "SKIP" "Throughput tests skipped (-SkipThroughput)" "SKIP"
        Record-BenchmarkResult "P-THRU-ALL" "Throughput" "All throughput tests" "SKIP" -Detail "Skipped by user flag"
        return
    }

    # P-THRU-001: Sequential GET /api/progress for 30 seconds
    try {
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $count = 0
        $durationSec = 30
        while ($sw.Elapsed.TotalSeconds -lt $durationSec) {
            $r = Measure-HttpRequest -Url "$BaseUrl/api/progress"
            if ($r.Success) { $count++ }
        }
        $sw.Stop()
        $rps = [math]::Round($count / $sw.Elapsed.TotalSeconds, 2)
        $status = if ($rps -lt 10) { "WARN" } else { "PASS" }
        $detail = "$rps req/sec ($count requests in {0:F1}s)" -f $sw.Elapsed.TotalSeconds
        Record-BenchmarkResult "P-THRU-001" "Throughput" "Sequential /api/progress" $status `
            -Metrics @{ RequestsPerSec = $rps; TotalRequests = $count; DurationSec = [math]::Round($sw.Elapsed.TotalSeconds, 1) } `
            -Detail $detail
        Write-StatusLine "Sequential /progress" $detail $status
    }
    catch {
        Record-BenchmarkResult "P-THRU-001" "Throughput" "Sequential /api/progress" "FAIL" -Detail $_.Exception.Message
        Write-StatusLine "Sequential /progress" "Error" "FAIL"
    }

    # P-THRU-002: Sequential GET /api/search for 30 seconds
    try {
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $count = 0
        $queryIdx = 0
        $durationSec = 30
        while ($sw.Elapsed.TotalSeconds -lt $durationSec) {
            $r = Measure-HttpRequest -Url "$BaseUrl/api/search?q=throughput$queryIdx"
            if ($r.Success) { $count++ }
            $queryIdx++
        }
        $sw.Stop()
        $qps = [math]::Round($count / $sw.Elapsed.TotalSeconds, 2)
        $status = if ($qps -lt 5) { "WARN" } else { "PASS" }
        $detail = "$qps queries/sec ($count queries in {0:F1}s)" -f $sw.Elapsed.TotalSeconds
        Record-BenchmarkResult "P-THRU-002" "Throughput" "Sequential search" $status `
            -Metrics @{ QueriesPerSec = $qps; TotalQueries = $count; DurationSec = [math]::Round($sw.Elapsed.TotalSeconds, 1) } `
            -Detail $detail
        Write-StatusLine "Sequential search" $detail $status
    }
    catch {
        Record-BenchmarkResult "P-THRU-002" "Throughput" "Sequential search" "FAIL" -Detail $_.Exception.Message
        Write-StatusLine "Sequential search" "Error" "FAIL"
    }

    # P-THRU-003: Parallel 5-thread GET /api/stats for 10 seconds
    try {
        $durationSec = 10
        $threadCount = 5
        $counters = [System.Collections.Concurrent.ConcurrentBag[int]]::new()

        $scriptBlock = {
            param($BaseUrl, $Duration)
            $sw = [System.Diagnostics.Stopwatch]::StartNew()
            $count = 0
            while ($sw.Elapsed.TotalSeconds -lt $Duration) {
                try {
                    $null = Invoke-WebRequest -Uri "$BaseUrl/api/stats" -TimeoutSec 10 -UseBasicParsing -ErrorAction Stop
                    $count++
                }
                catch { }
            }
            return $count
        }

        $jobs = @()
        for ($t = 0; $t -lt $threadCount; $t++) {
            $jobs += Start-Job -ScriptBlock $scriptBlock -ArgumentList $BaseUrl, $durationSec
        }

        $totalReqs = 0
        $jobs | ForEach-Object {
            $result = $_ | Wait-Job -Timeout 30 | Receive-Job
            if ($result) { $totalReqs += $result }
            Remove-Job $_ -Force -ErrorAction SilentlyContinue
        }

        $rps = [math]::Round($totalReqs / $durationSec, 2)
        $status = if ($rps -lt 10) { "WARN" } else { "PASS" }
        $detail = "$rps req/sec ($totalReqs total from $threadCount threads in ${durationSec}s)"
        Record-BenchmarkResult "P-THRU-003" "Throughput" "Parallel /api/stats" $status `
            -Metrics @{ RequestsPerSec = $rps; TotalRequests = $totalReqs; Threads = $threadCount; DurationSec = $durationSec } `
            -Detail $detail
        Write-StatusLine "Parallel /stats" $detail $status
    }
    catch {
        Record-BenchmarkResult "P-THRU-003" "Throughput" "Parallel /api/stats" "FAIL" -Detail $_.Exception.Message
        Write-StatusLine "Parallel /stats" "Error" "FAIL"
    }

    # P-THRU-004: Mixed workload for 10 seconds
    try {
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $count = 0
        $durationSec = 10
        $endpoints = @(
            "$BaseUrl/api/search?q=mixed",
            "$BaseUrl/api/stats",
            "$BaseUrl/api/progress"
        )
        $idx = 0
        while ($sw.Elapsed.TotalSeconds -lt $durationSec) {
            $url = $endpoints[$idx % $endpoints.Count]
            $r = Measure-HttpRequest -Url $url
            if ($r.Success) { $count++ }
            $idx++
        }
        $sw.Stop()
        $opsPerSec = [math]::Round($count / $sw.Elapsed.TotalSeconds, 2)
        $status = if ($opsPerSec -lt 10) { "WARN" } else { "PASS" }
        $detail = "$opsPerSec ops/sec ($count ops in {0:F1}s)" -f $sw.Elapsed.TotalSeconds
        Record-BenchmarkResult "P-THRU-004" "Throughput" "Mixed workload" $status `
            -Metrics @{ OpsPerSec = $opsPerSec; TotalOps = $count; DurationSec = [math]::Round($sw.Elapsed.TotalSeconds, 1) } `
            -Detail $detail
        Write-StatusLine "Mixed workload" $detail $status
    }
    catch {
        Record-BenchmarkResult "P-THRU-004" "Throughput" "Mixed workload" "FAIL" -Detail $_.Exception.Message
        Write-StatusLine "Mixed workload" "Error" "FAIL"
    }

    # P-THRU-005: POST /api/telemetry batch ingestion
    try {
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $count = 0
        $durationSec = 10
        while ($sw.Elapsed.TotalSeconds -lt $durationSec) {
            $event = @{
                event    = "benchmark_test"
                category = "performance"
                data     = @{ iteration = $count; ts = (Get-Date).ToString("o") }
            }
            $r = Measure-HttpRequest -Url "$BaseUrl/api/telemetry" -Method "POST" -Body $event
            if ($r.Success) { $count++ }
        }
        $sw.Stop()
        $eps = [math]::Round($count / $sw.Elapsed.TotalSeconds, 2)
        $status = if ($eps -lt 5) { "WARN" } else { "PASS" }
        $detail = "$eps events/sec ($count events in {0:F1}s)" -f $sw.Elapsed.TotalSeconds
        Record-BenchmarkResult "P-THRU-005" "Throughput" "Telemetry ingestion" $status `
            -Metrics @{ EventsPerSec = $eps; TotalEvents = $count; DurationSec = [math]::Round($sw.Elapsed.TotalSeconds, 1) } `
            -Detail $detail
        Write-StatusLine "Telemetry ingestion" $detail $status
    }
    catch {
        Record-BenchmarkResult "P-THRU-005" "Throughput" "Telemetry ingestion" "FAIL" -Detail $_.Exception.Message
        Write-StatusLine "Telemetry ingestion" "Error" "FAIL"
    }
}

# ============================================================
# 8. DATASET SCALE MEASUREMENT
# ============================================================

function Test-DatasetScale {
    Write-BoxMid
    Write-BoxLine "  Dataset Scale Benchmarks" -Color Yellow

    if (-not $script:ServiceAvailable) {
        Write-StatusLine "SKIP" "Service not reachable" "SKIP"
        Record-BenchmarkResult "P-SCALE-ALL" "Scale" "All scale tests" "SKIP" -Detail "Service not reachable"
        return
    }

    $statsData = $null
    $diagData  = $null

    try {
        $r = Measure-HttpRequest -Url "$BaseUrl/api/stats"
        if ($r.Success) { $statsData = $r.Body | ConvertFrom-Json }
    }
    catch { }

    try {
        $r = Measure-HttpRequest -Url "$BaseUrl/api/diagnostics"
        if ($r.Success) { $diagData = $r.Body | ConvertFrom-Json }
    }
    catch { }

    # P-SCALE-001: Total files indexed
    try {
        $totalFiles = 0
        if ($statsData) {
            # Try common field names from stats response
            $totalFiles = if ($statsData.totalFiles) { $statsData.totalFiles }
                          elseif ($statsData.filesIndexed) { $statsData.filesIndexed }
                          elseif ($statsData.total) { $statsData.total }
                          else { 0 }
        }
        $detail = "$totalFiles files indexed"
        Record-BenchmarkResult "P-SCALE-001" "Scale" "Total files indexed" "PASS" `
            -Metrics @{ TotalFiles = $totalFiles } `
            -Detail $detail
        Write-StatusLine "Total files" $detail "PASS"
    }
    catch {
        Record-BenchmarkResult "P-SCALE-001" "Scale" "Total files indexed" "FAIL" -Detail $_.Exception.Message
        Write-StatusLine "Total files" "Error" "FAIL"
    }

    # P-SCALE-002: Total duplicates found
    try {
        $r = Measure-HttpRequest -Url "$BaseUrl/api/dupes/exact"
        $dupeCount = 0
        if ($r.Success) {
            $dupeData = $r.Body | ConvertFrom-Json
            $dupeCount = if ($dupeData -is [array]) { $dupeData.Count } else { 0 }
        }
        $detail = "$dupeCount duplicate groups"
        Record-BenchmarkResult "P-SCALE-002" "Scale" "Total duplicate groups" "PASS" `
            -Metrics @{ DuplicateGroups = $dupeCount } `
            -Detail $detail
        Write-StatusLine "Duplicate groups" $detail "PASS"
    }
    catch {
        Record-BenchmarkResult "P-SCALE-002" "Scale" "Total duplicate groups" "FAIL" -Detail $_.Exception.Message
        Write-StatusLine "Duplicate groups" "Error" "FAIL"
    }

    # P-SCALE-003: Search response time vs dataset size correlation
    try {
        $searchLatencies = [System.Collections.ArrayList]::new()
        $queries = @("a", "the", "file", "doc", "img")
        foreach ($q in $queries) {
            $r = Measure-HttpRequest -Url "$BaseUrl/api/search?q=$q"
            if ($r.Success) {
                $searchLatencies.Add($r.LatencyMs) | Out-Null
            }
        }
        if ($searchLatencies.Count -gt 0) {
            $avgLatency = [math]::Round(($searchLatencies | Measure-Object -Average).Average, 2)
            $filesCount = if ($totalFiles) { $totalFiles } else { "unknown" }
            $detail = "avg {0}ms across {1} queries (dataset: {2} files)" -f $avgLatency, $searchLatencies.Count, $filesCount
            Record-BenchmarkResult "P-SCALE-003" "Scale" "Search vs dataset size" "PASS" `
                -Metrics @{ AvgLatencyMs = $avgLatency; QueryCount = $searchLatencies.Count; DatasetSize = $totalFiles } `
                -Detail $detail
            Write-StatusLine "Search vs scale" $detail "PASS"
        }
        else {
            Record-BenchmarkResult "P-SCALE-003" "Scale" "Search vs dataset size" "SKIP" -Detail "No successful queries"
            Write-StatusLine "Search vs scale" "No data" "SKIP"
        }
    }
    catch {
        Record-BenchmarkResult "P-SCALE-003" "Scale" "Search vs dataset size" "FAIL" -Detail $_.Exception.Message
        Write-StatusLine "Search vs scale" "Error" "FAIL"
    }

    # P-SCALE-004: Coverage total folders
    try {
        $r = Measure-HttpRequest -Url "$BaseUrl/api/coverage"
        $folderCount = 0
        if ($r.Success) {
            $covData = $r.Body | ConvertFrom-Json
            $folderCount = if ($covData -is [array]) { $covData.Count } else { 0 }
        }
        $detail = "$folderCount folders in coverage"
        Record-BenchmarkResult "P-SCALE-004" "Scale" "Coverage total folders" "PASS" `
            -Metrics @{ TotalFolders = $folderCount } `
            -Detail $detail
        Write-StatusLine "Coverage folders" $detail "PASS"
    }
    catch {
        Record-BenchmarkResult "P-SCALE-004" "Scale" "Coverage total folders" "FAIL" -Detail $_.Exception.Message
        Write-StatusLine "Coverage folders" "Error" "FAIL"
    }

    # P-SCALE-005: DB file size per 1000 indexed files
    try {
        $dbSizeBytes = if ($diagData) { $diagData.dbSizeBytes } else { 0 }
        $files = if ($totalFiles -and $totalFiles -gt 0) { $totalFiles } else { 1 }
        $bytesPerKFiles = [math]::Round(($dbSizeBytes / $files) * 1000, 0)
        $effFormatted = Format-Bytes $bytesPerKFiles
        $detail = "$effFormatted per 1000 files (DB: $(Format-Bytes $dbSizeBytes), Files: $files)"
        Record-BenchmarkResult "P-SCALE-005" "Scale" "DB efficiency (per 1K files)" "PASS" `
            -Metrics @{ BytesPer1KFiles = $bytesPerKFiles; DbSizeBytes = $dbSizeBytes; TotalFiles = $files } `
            -Detail $detail
        Write-StatusLine "DB efficiency" $detail "PASS"
    }
    catch {
        Record-BenchmarkResult "P-SCALE-005" "Scale" "DB efficiency" "FAIL" -Detail $_.Exception.Message
        Write-StatusLine "DB efficiency" "Error" "FAIL"
    }
}

# ============================================================
# 9. DATASET GENERATOR
# ============================================================

function New-TestDataset {
    param(
        [int]$FileCount = 1000,
        [string]$BasePath = (Join-Path $env:TEMP "DeepSearch_TestData"),
        [switch]$IncludeDuplicates,
        [switch]$IncludeLargeFiles,
        [switch]$IncludeDeepPaths
    )

    Write-Host "`n  Generating test dataset: $FileCount files at $BasePath" -ForegroundColor Yellow

    if (Test-Path $BasePath) {
        Write-Host "  Cleaning existing test data..." -ForegroundColor DarkGray
        Remove-Item -Recurse -Force $BasePath -ErrorAction SilentlyContinue
    }

    New-Item -ItemType Directory -Path $BasePath -Force | Out-Null

    # Sub-directories
    $dirs = @(
        (Join-Path $BasePath "Documents"),
        (Join-Path $BasePath "Images"),
        (Join-Path $BasePath "PDFs"),
        (Join-Path $BasePath "Code"),
        (Join-Path $BasePath "Mixed"),
        (Join-Path $BasePath "Archive"),
        (Join-Path $BasePath "Unicode_Test")
    )
    foreach ($d in $dirs) { New-Item -ItemType Directory -Path $d -Force | Out-Null }

    $loremIpsum = @(
        "Lorem ipsum dolor sit amet, consectetur adipiscing elit.",
        "Sed do eiusmod tempor incididunt ut labore et dolore magna aliqua.",
        "Ut enim ad minim veniam, quis nostrud exercitation ullamco laboris.",
        "Duis aute irure dolor in reprehenderit in voluptate velit esse.",
        "Excepteur sint occaecat cupidatat non proident, sunt in culpa.",
        "Curabitur pretium tincidunt lacus. Nulla gravida orci a odio.",
        "Nullam varius, turpis et commodo pharetra, est eros bibendum elit.",
        "Nunc auctor bibendum eros. Maecenas porta accumsan mauris.",
        "Praesent dapibus, neque id cursus faucibus, tortor neque egestas augue.",
        "Integer ante arcu, accumsan a, consectetuer eget, posuere ut, mauris."
    )

    $rng = [System.Random]::new(42)  # Deterministic seed for reproducibility
    $createdFiles = 0
    $totalBytes = 0

    # Calculate distribution
    $txtCount   = [math]::Floor($FileCount * 0.40)
    $jpgCount   = [math]::Floor($FileCount * 0.20)
    $pdfCount   = [math]::Floor($FileCount * 0.15)
    $codeCount  = [math]::Floor($FileCount * 0.15)
    $miscCount  = $FileCount - $txtCount - $jpgCount - $pdfCount - $codeCount

    # .txt files with lorem ipsum
    for ($i = 0; $i -lt $txtCount; $i++) {
        try {
            $lines = $rng.Next(5, 50)
            $content = ""
            for ($l = 0; $l -lt $lines; $l++) {
                $content += $loremIpsum[$rng.Next($loremIpsum.Count)] + "`n"
            }
            $fileName = "document_{0:D5}.txt" -f $i
            $targetDir = $dirs[$rng.Next($dirs.Count - 1)]  # Exclude Unicode_Test for now
            $filePath = Join-Path $targetDir $fileName
            [System.IO.File]::WriteAllText($filePath, $content)
            $totalBytes += $content.Length
            $createdFiles++
        }
        catch { }
    }

    # .jpg placeholder files (small random binary data with JFIF header)
    $jpgHeader = [byte[]]@(0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00)
    for ($i = 0; $i -lt $jpgCount; $i++) {
        try {
            $size = $rng.Next(1024, 65536)
            $data = [byte[]]::new($size)
            $rng.NextBytes($data)
            [System.Array]::Copy($jpgHeader, 0, $data, 0, [math]::Min($jpgHeader.Length, $data.Length))
            $fileName = "image_{0:D5}.jpg" -f $i
            $filePath = Join-Path $dirs[1] $fileName  # Images dir
            [System.IO.File]::WriteAllBytes($filePath, $data)
            $totalBytes += $size
            $createdFiles++
        }
        catch { }
    }

    # .pdf placeholder files (minimal PDF structure)
    $pdfTemplate = @"
%PDF-1.4
1 0 obj
<< /Type /Catalog /Pages 2 0 R >>
endobj
2 0 obj
<< /Type /Pages /Kids [3 0 R] /Count 1 >>
endobj
3 0 obj
<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << >> >>
endobj
4 0 obj
<< /Length {0} >>
stream
BT /F1 12 Tf 100 700 Td ({1}) Tj ET
endstream
endobj
xref
0 5
0000000000 65535 f
0000000009 00000 n
0000000058 00000 n
0000000115 00000 n
0000000236 00000 n
trailer
<< /Size 5 /Root 1 0 R >>
startxref
{2}
%%EOF
"@

    for ($i = 0; $i -lt $pdfCount; $i++) {
        try {
            $text = "Test PDF document number $i - " + $loremIpsum[$rng.Next($loremIpsum.Count)]
            $streamContent = "BT /F1 12 Tf 100 700 Td ($text) Tj ET"
            $content = $pdfTemplate -f $streamContent.Length, $text, 350
            $fileName = "report_{0:D5}.pdf" -f $i
            $filePath = Join-Path $dirs[2] $fileName  # PDFs dir
            [System.IO.File]::WriteAllText($filePath, $content)
            $totalBytes += $content.Length
            $createdFiles++
        }
        catch { }
    }

    # Code files (.cs, .js, .py, .json)
    $codeExts = @(".cs", ".js", ".py", ".json")
    for ($i = 0; $i -lt $codeCount; $i++) {
        try {
            $ext = $codeExts[$rng.Next($codeExts.Count)]
            $content = switch ($ext) {
                ".cs"   { "using System;`nnamespace Test$i {`n    class Program$i {`n        static void Main() { Console.WriteLine(`"Hello $i`"); }`n    }`n}" }
                ".js"   { "// Module $i`nconst value$i = $i;`nfunction process$i(data) { return data.map(x => x * $i); }`nmodule.exports = { process$i };" }
                ".py"   { "# Script $i`ndef main():`n    data = list(range($i))`n    result = [x ** 2 for x in data]`n    print(f'Result: {len(result)} items')`n`nif __name__ == '__main__':`n    main()" }
                ".json" { "{ `"id`": $i, `"name`": `"item_$i`", `"value`": $($rng.Next(1, 10000)), `"tags`": [`"test`", `"benchmark`"] }" }
            }
            $fileName = "module_{0:D5}{1}" -f $i, $ext
            $filePath = Join-Path $dirs[3] $fileName  # Code dir
            [System.IO.File]::WriteAllText($filePath, $content)
            $totalBytes += $content.Length
            $createdFiles++
        }
        catch { }
    }

    # Misc files
    for ($i = 0; $i -lt $miscCount; $i++) {
        try {
            $size = $rng.Next(256, 8192)
            $data = [byte[]]::new($size)
            $rng.NextBytes($data)
            $fileName = "misc_{0:D5}.dat" -f $i
            $filePath = Join-Path $dirs[4] $fileName  # Mixed dir
            [System.IO.File]::WriteAllBytes($filePath, $data)
            $totalBytes += $size
            $createdFiles++
        }
        catch { }
    }

    # Duplicate files (exact copies)
    if ($IncludeDuplicates) {
        Write-Host "  Creating duplicate files..." -ForegroundColor DarkGray
        try {
            $sourceDir = $dirs[0]  # Documents
            $sourceFiles = Get-ChildItem -Path $sourceDir -File -ErrorAction SilentlyContinue | Select-Object -First 20
            $dupeDir = Join-Path $BasePath "Duplicates"
            New-Item -ItemType Directory -Path $dupeDir -Force | Out-Null
            foreach ($sf in $sourceFiles) {
                $dupeName = "copy_of_" + $sf.Name
                $dupePath = Join-Path $dupeDir $dupeName
                Copy-Item -Path $sf.FullName -Destination $dupePath -ErrorAction SilentlyContinue
                $createdFiles++
                $totalBytes += $sf.Length
            }
        }
        catch { }
    }

    # Large files (> 100MB)
    if ($IncludeLargeFiles) {
        Write-Host "  Creating large files (this may take a moment)..." -ForegroundColor DarkGray
        try {
            $largeDir = Join-Path $BasePath "LargeFiles"
            New-Item -ItemType Directory -Path $largeDir -Force | Out-Null
            for ($i = 0; $i -lt 2; $i++) {
                $size = 100MB + ($rng.Next(0, 50MB))
                $filePath = Join-Path $largeDir ("large_file_{0:D2}.bin" -f $i)
                $fs = [System.IO.FileStream]::new($filePath, [System.IO.FileMode]::Create)
                try {
                    $buffer = [byte[]]::new(1MB)
                    $written = 0
                    while ($written -lt $size) {
                        $rng.NextBytes($buffer)
                        $chunk = [math]::Min($buffer.Length, $size - $written)
                        $fs.Write($buffer, 0, $chunk)
                        $written += $chunk
                    }
                }
                finally {
                    $fs.Close()
                    $fs.Dispose()
                }
                $totalBytes += $size
                $createdFiles++
            }
        }
        catch {
            Write-Host "  Warning: Could not create large files: $($_.Exception.Message)" -ForegroundColor Yellow
        }
    }

    # Deep path files (10+ levels deep)
    if ($IncludeDeepPaths) {
        Write-Host "  Creating deep path structures..." -ForegroundColor DarkGray
        try {
            $deepBase = $BasePath
            for ($depth = 0; $depth -lt 12; $depth++) {
                $deepBase = Join-Path $deepBase ("level_{0:D2}" -f $depth)
            }
            New-Item -ItemType Directory -Path $deepBase -Force | Out-Null
            for ($i = 0; $i -lt 5; $i++) {
                $content = "Deep file at level 12, index $i. " + $loremIpsum[$rng.Next($loremIpsum.Count)]
                $filePath = Join-Path $deepBase ("deep_file_{0:D3}.txt" -f $i)
                [System.IO.File]::WriteAllText($filePath, $content)
                $createdFiles++
                $totalBytes += $content.Length
            }
        }
        catch {
            Write-Host "  Warning: Could not create deep paths: $($_.Exception.Message)" -ForegroundColor Yellow
        }
    }

    # Unicode filenames
    try {
        $unicodeNames = @(
            "resume_2024.txt",
            "projekt_bericht.txt",
            "notes_final.txt",
            "data_export.csv",
            "config_backup.json"
        )
        foreach ($name in $unicodeNames) {
            $content = "Unicode filename test: $name`n" + $loremIpsum[$rng.Next($loremIpsum.Count)]
            $filePath = Join-Path $dirs[6] $name  # Unicode_Test dir
            [System.IO.File]::WriteAllText($filePath, $content)
            $createdFiles++
            $totalBytes += $content.Length
        }
    }
    catch { }

    # Set various timestamps
    try {
        $files = Get-ChildItem -Path $BasePath -Recurse -File -ErrorAction SilentlyContinue | Select-Object -First 30
        $now = Get-Date
        for ($i = 0; $i -lt $files.Count; $i++) {
            try {
                $daysBack = switch ($i % 3) {
                    0 { $rng.Next(0, 30) }      # Recent
                    1 { $rng.Next(180, 365) }    # Old
                    2 { -$rng.Next(1, 30) }      # Future (negative = forward)
                }
                $newTime = $now.AddDays(-$daysBack)
                $files[$i].LastWriteTime = $newTime
                $files[$i].CreationTime = $newTime.AddDays(-$rng.Next(0, 60))
            }
            catch { }
        }
    }
    catch { }

    $totalFormatted = Format-Bytes $totalBytes
    Write-Host "  Dataset created: $createdFiles files, $totalFormatted total size" -ForegroundColor Green
    Write-Host "  Location: $BasePath" -ForegroundColor Green

    return @{
        Path         = $BasePath
        FileCount    = $createdFiles
        TotalBytes   = $totalBytes
        HasDuplicates = $IncludeDuplicates.IsPresent
        HasLargeFiles = $IncludeLargeFiles.IsPresent
        HasDeepPaths  = $IncludeDeepPaths.IsPresent
    }
}

function Remove-TestDataset {
    param([string]$BasePath = (Join-Path $env:TEMP "DeepSearch_TestData"))

    if (Test-Path $BasePath) {
        Write-Host "`n  Removing test dataset at $BasePath..." -ForegroundColor Yellow
        try {
            Remove-Item -Recurse -Force $BasePath -ErrorAction Stop
            Write-Host "  Test dataset removed successfully." -ForegroundColor Green
        }
        catch {
            Write-Host "  Warning: Could not fully remove dataset: $($_.Exception.Message)" -ForegroundColor Yellow
        }
    }
    else {
        Write-Host "  No test dataset found at $BasePath." -ForegroundColor DarkGray
    }
}

# ============================================================
# REPORT GENERATION
# ============================================================

function Write-FinalReport {
    param([hashtable]$SystemProfile)

    $elapsed = $script:StartTime.Elapsed
    $passRate = if ($script:TotalTests -gt 0) {
        [math]::Round(($script:PassCount / $script:TotalTests) * 100, 1)
    } else { 0 }

    Write-Host ""
    Write-BoxTop
    Write-BoxLine "          DeepSearch v1.0 -- Performance Benchmark Report" -Color Yellow
    Write-BoxMid
    Write-BoxLine "  System Profile" -Color Yellow
    if ($SystemProfile) {
        if ($SystemProfile.Cpu)        { Write-BoxLine ("  CPU:     " + $SystemProfile.Cpu) }
        if ($SystemProfile.Ram)        { Write-BoxLine ("  RAM:     " + $SystemProfile.Ram) }
        if ($SystemProfile.Storage)    { Write-BoxLine ("  Storage: " + $SystemProfile.Storage) }
        if ($SystemProfile.OS)         { Write-BoxLine ("  OS:      " + $SystemProfile.OS) }
        if ($SystemProfile.DotNet)     { Write-BoxLine ("  .NET:    " + $SystemProfile.DotNet) }
        if ($SystemProfile.GPU)        { Write-BoxLine ("  GPU:     " + $SystemProfile.GPU) }
        if ($SystemProfile.Power)      { Write-BoxLine ("  Power:   " + $SystemProfile.Power) }
        if ($SystemProfile.PowerShell) { Write-BoxLine ("  Shell:   " + $SystemProfile.PowerShell) }
    }
    Write-BoxMid
    Write-BoxLine "  Results Summary" -Color Yellow
    Write-BoxLine ("  Total:    {0} benchmarks" -f $script:TotalTests)

    $passColor = if ($passRate -ge 90) { "Green" } elseif ($passRate -ge 70) { "Yellow" } else { "Red" }
    Write-BoxLine ("  Pass:     {0} ({1}%)" -f $script:PassCount, $passRate) -Color $passColor

    if ($script:WarnCount -gt 0) {
        Write-BoxLine ("  Warn:     {0}" -f $script:WarnCount) -Color Yellow
    }
    else {
        Write-BoxLine ("  Warn:     0")
    }

    if ($script:FailCount -gt 0) {
        Write-BoxLine ("  Fail:     {0}" -f $script:FailCount) -Color Red
    }
    else {
        Write-BoxLine ("  Fail:     0")
    }

    if ($script:SkipCount -gt 0) {
        Write-BoxLine ("  Skip:     {0}" -f $script:SkipCount) -Color DarkGray
    }

    Write-BoxLine ("  Duration: {0:F1}s" -f $elapsed.TotalSeconds)

    # Per-category breakdown
    $categories = $script:BenchmarkResults | Group-Object { $_.Category }
    foreach ($cat in $categories) {
        Write-BoxMid
        Write-BoxLine ("  {0}" -f $cat.Name) -Color Yellow

        foreach ($result in $cat.Group) {
            $statusColor = switch ($result.Status) {
                "PASS" { "Green" }
                "WARN" { "Yellow" }
                "FAIL" { "Red" }
                "SKIP" { "DarkGray" }
                default { "White" }
            }
            $statusTag = "[{0}]" -f $result.Status
            $lineText = "  {0}: {1}" -f $result.Name, $result.Detail
            $availWidth = 68 - $statusTag.Length
            $padded = $lineText.PadRight($availWidth)
            if ($padded.Length -gt $availWidth) { $padded = $padded.Substring(0, $availWidth) }

            Write-Host ([char]0x2551) -NoNewline -ForegroundColor Cyan
            Write-Host $padded -NoNewline -ForegroundColor White
            Write-Host $statusTag -NoNewline -ForegroundColor $statusColor
            Write-Host ([char]0x2551) -ForegroundColor Cyan
        }
    }

    Write-BoxBot
}

function Export-ResultsJson {
    param([hashtable]$SystemProfile)

    $elapsed = $script:StartTime.Elapsed

    $report = @{
        meta = @{
            tool       = "DeepSearch v1.0 Performance Benchmark Suite"
            version    = "1.0.0"
            timestamp  = (Get-Date).ToString("o")
            durationSec = [math]::Round($elapsed.TotalSeconds, 2)
            baseUrl    = $BaseUrl
        }
        system = $SystemProfile
        summary = @{
            total  = $script:TotalTests
            pass   = $script:PassCount
            warn   = $script:WarnCount
            fail   = $script:FailCount
            skip   = $script:SkipCount
            passRate = if ($script:TotalTests -gt 0) { [math]::Round(($script:PassCount / $script:TotalTests) * 100, 1) } else { 0 }
        }
        results = $script:BenchmarkResults.ToArray()
    }

    try {
        $json = $report | ConvertTo-Json -Depth 10
        [System.IO.File]::WriteAllText($script:JsonOutputPath, $json)
        Write-Host "`n  Results exported to: $($script:JsonOutputPath)" -ForegroundColor Green
    }
    catch {
        Write-Host "`n  Warning: Could not export JSON results: $($_.Exception.Message)" -ForegroundColor Yellow
    }
}

# ============================================================
# MAIN EXECUTION
# ============================================================

Write-Host ""
Write-BoxTop
Write-BoxLine "          DeepSearch v1.0 -- Performance Benchmark Suite" -Color Yellow
Write-BoxLine "          Fortune-10 QA Level -- Measured Performance" -Color DarkGray
Write-BoxLine ""
Write-BoxLine "  Target:   $BaseUrl"
Write-BoxLine "  Started:  $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
Write-BoxLine "  Output:   $OutputDir"

# Dataset generation (if requested)
if ($GenerateDataset) {
    Write-BoxMid
    Write-BoxLine "  Dataset Generation" -Color Yellow
    $datasetResult = New-TestDataset -FileCount $FileCount -IncludeDuplicates -IncludeDeepPaths
    if ($datasetResult) {
        Write-BoxLine ("  Created {0} files ({1})" -f $datasetResult.FileCount, (Format-Bytes $datasetResult.TotalBytes))
        Write-BoxLine ("  Path: {0}" -f $datasetResult.Path)
    }
}

# Check service availability
Write-BoxMid
Write-BoxLine "  Service Connectivity Check" -Color Yellow
$script:ServiceAvailable = Test-ServiceReachable
if ($script:ServiceAvailable) {
    Write-StatusLine "Service" "ONLINE at $BaseUrl" "PASS"
    try {
        $healthResp = Measure-HttpRequest -Url "$BaseUrl/api/health"
        if ($healthResp.Success) {
            $healthData = $healthResp.Body | ConvertFrom-Json
            $version = if ($healthData.version) { $healthData.version } else { "unknown" }
            Write-StatusLine "Version" $version "INFO"
            Write-StatusLine "Health RTT" ("{0:F1}ms" -f $healthResp.LatencyMs) "INFO"
        }
    }
    catch { }
}
else {
    Write-StatusLine "Service" "OFFLINE - benchmarks requiring service will be SKIPPED" "WARN"
    Write-BoxLine "  Hint: Start DeepDupService before running benchmarks." -Color DarkGray
    Write-BoxLine "  System profile and dataset tests will still run." -Color DarkGray
}

# Run system profile
$sysProfile = $null
if ($Categories -contains "SystemProfile") {
    $sysProfile = Get-SystemProfile
}

# Run benchmark categories
if ($Categories -contains "Search") {
    Test-SearchLatency
}

if ($Categories -contains "Api") {
    Test-ApiLatency
}

if ($Categories -contains "Memory") {
    Test-MemoryUsage
}

if ($Categories -contains "Cpu") {
    Test-CpuUsage
}

if ($Categories -contains "Database") {
    Test-DbPerformance
}

if ($Categories -contains "Throughput") {
    Test-Throughput
}

if ($Categories -contains "Scale") {
    Test-DatasetScale
}

# Final report
Write-FinalReport -SystemProfile $sysProfile
Export-ResultsJson -SystemProfile $sysProfile

# Cleanup if requested
if ($CleanupDataset) {
    Remove-TestDataset
}

$script:StartTime.Stop()
Write-Host "`n  Benchmark suite completed in {0:F1} seconds.`n" -f $script:StartTime.Elapsed.TotalSeconds
