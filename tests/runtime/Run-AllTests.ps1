# ========================================
# DeepSearch v1.0 - Fortune-10 Runtime Validation Master Runner
# Executes all runtime test suites and generates unified report
# ========================================
param(
    [string]$BaseUrl = "http://127.0.0.1:5178",
    [switch]$RunDestructive,
    [switch]$SkipThroughput,
    [switch]$GenerateDataset,
    [int]$FileCount = 1000,
    [string]$OutputDir = "$PSScriptRoot\results"
)

$ErrorActionPreference = "Continue"
$ScriptDir = $PSScriptRoot
$Timestamp = Get-Date -Format "yyyy-MM-dd_HH-mm-ss"

# Create output directory
if (!(Test-Path $OutputDir)) { New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null }

# ── System Profile ───────────────────────────────────────
Write-Host ""
Write-Host "  ╔══════════════════════════════════════════════════════════════════╗" -ForegroundColor Cyan
Write-Host "  ║     DeepSearch v1.0 - Fortune-10 Runtime Validation Suite       ║" -ForegroundColor Cyan
Write-Host "  ║     Master Test Runner                                          ║" -ForegroundColor Cyan
Write-Host "  ╚══════════════════════════════════════════════════════════════════╝" -ForegroundColor Cyan
Write-Host ""

# Detect system
$cpu = (Get-CimInstance Win32_Processor | Select-Object -First 1)
$os  = (Get-CimInstance Win32_OperatingSystem)
$ramTotal = [math]::Round($os.TotalVisibleMemorySize / 1MB, 1)
$ramFree  = [math]::Round($os.FreePhysicalMemory / 1MB, 1)
$drive = Get-PSDrive -Name ($ScriptDir.Substring(0,1)) -ErrorAction SilentlyContinue

Write-Host "  System Profile:" -ForegroundColor Yellow
Write-Host "    CPU:     $($cpu.Name)" -ForegroundColor Gray
Write-Host "    Cores:   $($cpu.NumberOfCores) cores / $($cpu.NumberOfLogicalProcessors) threads" -ForegroundColor Gray
Write-Host "    RAM:     $ramTotal GB total / $ramFree GB free" -ForegroundColor Gray
if ($drive) {
    $driveFree = [math]::Round($drive.Free / 1GB, 1)
    $driveUsed = [math]::Round($drive.Used / 1GB, 1)
    Write-Host "    Storage: $($drive.Name): $driveFree GB free / $([math]::Round(($drive.Free + $drive.Used) / 1GB, 1)) GB total" -ForegroundColor Gray
}
Write-Host "    OS:      $($os.Caption) Build $($os.BuildNumber)" -ForegroundColor Gray

# Detect battery
try {
    $battery = Get-CimInstance Win32_Battery -ErrorAction SilentlyContinue
    if ($battery) {
        Write-Host "    Power:   Battery ($($battery.EstimatedChargeRemaining)%)" -ForegroundColor Yellow
    } else {
        Write-Host "    Power:   AC (desktop or plugged in)" -ForegroundColor Gray
    }
} catch { Write-Host "    Power:   Unknown" -ForegroundColor Gray }

Write-Host ""

# ── Service Check ────────────────────────────────────────
Write-Host "  Pre-flight: Checking service at $BaseUrl ..." -ForegroundColor Yellow
$serviceRunning = $false
try {
    $resp = Invoke-WebRequest -Uri "$BaseUrl/health" -TimeoutSec 5 -UseBasicParsing -ErrorAction Stop
    if ($resp.StatusCode -eq 200) {
        $serviceRunning = $true
        Write-Host "  Service:   ONLINE" -ForegroundColor Green
    }
} catch {
    Write-Host "  Service:   OFFLINE - Runtime tests will be limited" -ForegroundColor Red
    Write-Host "             Start DeepDupService first: dotnet run --project DeepDupService" -ForegroundColor Yellow
}

Write-Host ""
Write-Host "  ────────────────────────────────────────────────────────" -ForegroundColor DarkGray

# ── Test Suite Execution ────────────────────────────────
$suites = @(
    @{ Name = "API Contract Tests";      Script = "Test-ApiContracts.ps1";    Args = @("-BaseUrl", $BaseUrl) },
    @{ Name = "Failure Injection Tests";  Script = "Test-FailureInjection.ps1"; Args = @("-BaseUrl", $BaseUrl) },
    @{ Name = "Performance Benchmarks";   Script = "Test-Performance.ps1";     Args = @("-BaseUrl", $BaseUrl) },
    @{ Name = "AI-Offline Tests";         Script = "Test-AiOffline.ps1";       Args = @("-BaseUrl", $BaseUrl) },
    @{ Name = "Crash Recovery Tests";     Script = "Test-CrashRecovery.ps1";   Args = @("-BaseUrl", $BaseUrl) }
)

if ($RunDestructive) {
    $suites[4].Args += @("-RunDestructive")
}
if ($SkipThroughput) {
    $suites[2].Args += @("-SkipThroughput")
}

$suiteResults = @()
$totalSw = [System.Diagnostics.Stopwatch]::StartNew()

foreach ($suite in $suites) {
    $scriptPath = Join-Path $ScriptDir $suite.Script

    if (!(Test-Path $scriptPath)) {
        Write-Host ""
        Write-Host "  [$($suite.Name)] MISSING - $($suite.Script) not found" -ForegroundColor Red
        $suiteResults += @{
            Name = $suite.Name
            Status = "MISSING"
            ExitCode = -1
            Duration = 0
        }
        continue
    }

    Write-Host ""
    Write-Host "  ═══════════════════════════════════════════════════════" -ForegroundColor Cyan
    Write-Host "  Running: $($suite.Name)" -ForegroundColor Cyan
    Write-Host "  Script:  $($suite.Script)" -ForegroundColor DarkGray
    Write-Host "  ═══════════════════════════════════════════════════════" -ForegroundColor Cyan
    Write-Host ""

    $sw = [System.Diagnostics.Stopwatch]::StartNew()

    try {
        $argStr = $suite.Args -join " "
        & pwsh -NoProfile -File $scriptPath @($suite.Args) 2>&1 | ForEach-Object { Write-Host "  $_" }
        $exitCode = $LASTEXITCODE
    } catch {
        Write-Host "  ERROR: $($_.Exception.Message)" -ForegroundColor Red
        $exitCode = 99
    }

    $sw.Stop()
    $duration = [math]::Round($sw.Elapsed.TotalSeconds, 1)

    $status = if ($exitCode -eq 0) { "PASS" } elseif ($exitCode -eq -1) { "SKIP" } else { "FAIL" }
    $color = switch ($status) { "PASS" { "Green" } "FAIL" { "Red" } default { "Yellow" } }

    Write-Host ""
    Write-Host "  Suite Result: $status (exit code $exitCode, ${duration}s)" -ForegroundColor $color

    $suiteResults += @{
        Name     = $suite.Name
        Status   = $status
        ExitCode = $exitCode
        Duration = $duration
    }
}

$totalSw.Stop()
$totalDuration = [math]::Round($totalSw.Elapsed.TotalSeconds, 1)

# ── Master Summary ──────────────────────────────────────
$passCount = ($suiteResults | Where-Object { $_.Status -eq "PASS" }).Count
$failCount = ($suiteResults | Where-Object { $_.Status -eq "FAIL" }).Count
$skipCount = ($suiteResults | Where-Object { $_.Status -eq "SKIP" -or $_.Status -eq "MISSING" }).Count
$totalCount = $suiteResults.Count

Write-Host ""
Write-Host ""
Write-Host "  ╔══════════════════════════════════════════════════════════════════╗" -ForegroundColor Cyan
Write-Host "  ║        DeepSearch v1.0 - Master Test Runner Summary             ║" -ForegroundColor Cyan
Write-Host "  ╠══════════════════════════════════════════════════════════════════╣" -ForegroundColor Cyan
Write-Host "  ║                                                                  ║" -ForegroundColor Cyan
Write-Host ("  ║  Suites Run:    {0,-49}║" -f $totalCount) -ForegroundColor Cyan
Write-Host ("  ║  Passed:        {0,-49}║" -f "$passCount ($([math]::Round($passCount/$totalCount*100,1))%)") -ForegroundColor Cyan
Write-Host ("  ║  Failed:        {0,-49}║" -f $failCount) -ForegroundColor Cyan
Write-Host ("  ║  Skipped:       {0,-49}║" -f $skipCount) -ForegroundColor Cyan
Write-Host ("  ║  Total Time:    {0,-49}║" -f "${totalDuration}s") -ForegroundColor Cyan
Write-Host "  ║                                                                  ║" -ForegroundColor Cyan
Write-Host "  ╠══════════════════════════════════════════════════════════════════╣" -ForegroundColor Cyan

foreach ($r in $suiteResults) {
    $statusTag = switch ($r.Status) {
        "PASS" { "[PASS]" }
        "FAIL" { "[FAIL]" }
        "SKIP" { "[SKIP]" }
        "MISSING" { "[MISS]" }
        default { "[????]" }
    }
    $statusColor = switch ($r.Status) {
        "PASS" { "Green" }
        "FAIL" { "Red" }
        default { "Yellow" }
    }
    $line = "  ║  {0,-6} {1,-40} {2,6}s  ║" -f $statusTag, $r.Name, $r.Duration
    Write-Host $line -ForegroundColor $statusColor
}

Write-Host "  ║                                                                  ║" -ForegroundColor Cyan
Write-Host "  ╚══════════════════════════════════════════════════════════════════╝" -ForegroundColor Cyan
Write-Host ""

# ── Save Results ────────────────────────────────────────
$reportData = @{
    timestamp    = (Get-Date -Format "o")
    system       = @{
        cpu    = $cpu.Name
        cores  = $cpu.NumberOfCores
        ramGB  = $ramTotal
        os     = "$($os.Caption) Build $($os.BuildNumber)"
    }
    service      = @{ available = $serviceRunning; url = $BaseUrl }
    suites       = $suiteResults
    summary      = @{
        total    = $totalCount
        passed   = $passCount
        failed   = $failCount
        skipped  = $skipCount
        duration = $totalDuration
    }
}

$jsonPath = Join-Path $OutputDir "master-results-$Timestamp.json"
$reportData | ConvertTo-Json -Depth 5 | Out-File -FilePath $jsonPath -Encoding utf8
Write-Host "  Results saved to: $jsonPath" -ForegroundColor DarkGray
Write-Host ""

# Exit code
if ($failCount -gt 0) { exit 1 } else { exit 0 }
