param(
    [ValidateSet("backup","share")]
    [string]$Mode = "backup"  # backup = everything except junk; share = source-only for Gemini
)

$root         = "D:\Guru\Learning\DeepDuplicateFinder\DeepDupService\JDS"
$backupFolder = "D:\Guru\Learning\DeepDuplicateFinder\DeepDupService\JDS_Sourcecode_backup"
$retainCount  = 15

# Ensure backup folder exists
if (-not (Test-Path $backupFolder)) { New-Item -ItemType Directory -Path $backupFolder | Out-Null }

# Ensure trailing backslash for relative path math
if (-not $root.EndsWith('\')) { $root = $root + '\' }

$timestamp = Get-Date -Format "yyyyMMdd-HHmmss"
$zipName   = "JDS-$Mode-$timestamp.zip"
$zipPath   = Join-Path $backupFolder $zipName

# Excluded dir names (any depth)
$excludeDirs = @('bin','obj','.vs','.git','.idea','.cache','.vite')

# Regex to exclude any path containing the excluded dir names as a folder segment
$exPattern = '\\(' + ($excludeDirs -join '|').Replace('.', '\.') + ')(\\|$)'

# Whitelist patterns for "share" mode (source-only)
$shareExt = @(
    '.cs','.csproj','.sln','.json','.config','.props','.targets',
    '.yml','.yaml','.md','.ps1','.bat','.xaml','.resx',
    '.editorconfig'
)

# Collect files
$files = Get-ChildItem -Path $root -Recurse -File -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -notmatch $exPattern }

if ($Mode -ieq 'share') {
    $files = $files | Where-Object { $shareExt -contains $_.Extension.ToLowerInvariant() }
}

# Prepare .NET compression types
# --- FIX: Load BOTH required assemblies ---
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.IO.Compression # <-- THIS LINE WAS MISSING

$CompressionLevel = [System.IO.Compression.CompressionLevel]::Optimal

# Create zip
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
$zip = [System.IO.Compression.ZipFile]::Open($zipPath, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($f in $files) {
        # Relative path inside the zip (preserve structure)
        $rel = $f.FullName.Substring($root.Length).TrimStart('\')
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $f.FullName, $rel, $CompressionLevel) | Out-Null
    }
}
finally {
    $zip.Dispose()
}

# Retention: keep only newest $retainCount zips for this mode
Get-ChildItem -Path $backupFolder -Filter "JDS-$Mode-*.zip" -File |
    Sort-Object LastWriteTime -Descending |
    Select-Object -Skip $retainCount |
    Remove-Item -Force -ErrorAction SilentlyContinue

Write-Host "Backup created at $zipPath"
