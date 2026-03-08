# package-solution.ps1
# Combines source of each project in a solution into one text file,
# zips them together (with solution-level files), then cleans up.

param(
    [Parameter(Mandatory=$true)]
    [string]$SolutionRoot
)

if (-not (Test-Path $SolutionRoot)) {
    Write-Host "Error: Solution directory not found at '$SolutionRoot'" -ForegroundColor Red
    return
}

$timestamp = Get-Date -Format "yyyyMMdd-HHmmss"
$zipName   = "JDS_Solution_Source_$timestamp.zip"
$zipPath   = Join-Path $SolutionRoot $zipName

# Excluded directory names (any depth)
$excludeDirs = @('bin','obj','.vs','.git','.idea','.cache','packages')
# Whitelist file extensions for source code
$sourceExtensions = @(
    '.cs','.csproj','.sln','.json','.config','.props','.targets',
    '.xaml','.resx','.editorconfig','.gitignore','.md'
)
$excludePattern = '\\(' + ($excludeDirs -join '|').Replace('.', '\.') + ')(\\|$)'

$tempFilesToZip = New-Object System.Collections.ArrayList

try {
    # Find all project files (*.csproj)
    $projectFiles = Get-ChildItem -Path $SolutionRoot -Filter *.csproj -Recurse

    if ($projectFiles.Count -eq 0) {
        Write-Host "Error: No .csproj files found in '$SolutionRoot'" -ForegroundColor Red
        return
    }

    Write-Host "Found $($projectFiles.Count) projects. Packaging..."

    foreach ($projectFile in $projectFiles) {
        $projectDir  = $projectFile.DirectoryName
        $projectName = $projectFile.BaseName
        $tempCombinedFile = Join-Path $SolutionRoot "_temp_${projectName}_Source.txt"
        $tempFilesToZip.Add($tempCombinedFile) | Out-Null

        Write-Host "  -> Combining project: $projectName"

        # Find all source files (sorted, exclude build dirs)
        $sourceFiles = Get-ChildItem -Path $projectDir -Recurse -File -ErrorAction SilentlyContinue |
            Where-Object { ($_.FullName -notmatch $excludePattern) -and ($sourceExtensions -contains $_.Extension.ToLowerInvariant()) } |
            Sort-Object FullName

        # Header
        if (Test-Path $tempCombinedFile) { Clear-Content $tempCombinedFile }
        Add-Content -Path $tempCombinedFile -Value "### Project: $projectName"
        Add-Content -Path $tempCombinedFile -Value "### Path: $projectDir"
        Add-Content -Path $tempCombinedFile -Value "### Files: $($sourceFiles.Count)"
        Add-Content -Path $tempCombinedFile -Value ("#"*70)

        $demarker = "=================================================="
        $fileSeparator = "FILE:"

        foreach ($file in $sourceFiles) {
            $relativePath = $file.FullName.Substring($projectDir.Length).TrimStart('\')
            Add-Content -Path $tempCombinedFile -Value "`r`n$demarker"
            Add-Content -Path $tempCombinedFile -Value "$fileSeparator $relativePath"
            Add-Content -Path $tempCombinedFile -Value "$demarker`r`n"
            Get-Content -Path $file.FullName -Raw | Out-File -FilePath $tempCombinedFile -Append -Encoding utf8
        }
    }

    # Also include solution-level files (sln, props/targets, readme, configs)
    $solutionLevelFiles = Get-ChildItem -Path $SolutionRoot -File -Recurse |
        Where-Object {
            ($_.FullName -notmatch $excludePattern) -and
            ($sourceExtensions -contains $_.Extension.ToLowerInvariant())
        } |
        Sort-Object FullName

    if ($solutionLevelFiles.Count -gt 0) {
        $tempCombinedFile = Join-Path $SolutionRoot "_temp_SolutionLevel.txt"
        $tempFilesToZip.Add($tempCombinedFile) | Out-Null
        Add-Content -Path $tempCombinedFile -Value "### Solution-level files"
        Add-Content -Path $tempCombinedFile -Value ("#"*70)
        foreach ($file in $solutionLevelFiles) {
            $rel = $file.FullName.Substring($SolutionRoot.Length).TrimStart('\')
            Add-Content -Path $tempCombinedFile -Value "`r`nFILE: $rel"
            Add-Content -Path $tempCombinedFile -Value ("-"*50)
            Get-Content -Path $file.FullName -Raw | Out-File -FilePath $tempCombinedFile -Append -Encoding utf8
        }
    }

    # --- Zip the combined files ---
    Write-Host "Zipping combined source files..."
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    Add-Type -AssemblyName System.IO.Compression

    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
    $zip = [System.IO.Compression.ZipFile]::Open($zipPath, [System.IO.Compression.ZipArchiveMode]::Create)
    foreach ($tempFile in $tempFilesToZip) {
        $entryName = (Get-Item $tempFile).Name.Replace("_temp_", "").Replace("_Source.txt", ".txt")
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $tempFile, $entryName) | Out-Null
    }
    $zip.Dispose()
}
finally {
    # --- Clean up temporary files ---
    Write-Host "Cleaning up temporary files..."
    foreach ($tempFile in $tempFilesToZip) {
        if (Test-Path $tempFile) { Remove-Item $tempFile -Force }
    }
}

Write-Host "Success! Solution package created at:" -ForegroundColor Green
Write-Host $zipPath
