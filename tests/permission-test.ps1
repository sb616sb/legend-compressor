# Permission-fallback test (NTFS / icacls required).
# It temporarily removes write permission from disposable folders inside this
# run, verifies that packing still works when the source folder is read-only,
# and verifies that extraction falls back to a writable output folder.

$ErrorActionPreference = 'Stop'
$testsDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectDir = Split-Path -Parent $testsDir
$distDir = Join-Path $projectDir 'dist'

$packer = (Get-ChildItem -LiteralPath $distDir -Filter '*.exe' |
    Sort-Object LastWriteTime -Descending |
    Select-Object -First 1).FullName
if ([string]::IsNullOrEmpty($packer)) {
    throw 'Packer executable not found. Run build.ps1 first.'
}

$extractorName = (-join @(
    [char]0x4E13, [char]0x7528, [char]0x89E3, [char]0x538B, [char]0x5668
)) + '.exe'

$runId = 'perm-' + (Get-Date -Format 'yyyyMMdd-HHmmss')
$runRoot = Join-Path $testsDir ('runs\' + $runId)
$sourceDir = Join-Path $runRoot 'readonly-source'
$packedDir = Join-Path $runRoot 'packed'
$extractDir = Join-Path $runRoot 'readonly-extract'
$fallbackDir = Join-Path $runRoot 'writable-fallback'
New-Item -ItemType Directory -Path $sourceDir, $packedDir, $extractDir, $fallbackDir -Force | Out-Null

$identity = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
$protectedDirs = New-Object System.Collections.ArrayList

function Quote-Arg {
    param([string]$Value)
    if ([string]::IsNullOrEmpty($Value)) { return '""' }
    if ($Value -notmatch '[\s"]') { return $Value }
    return '"' + $Value + '"'
}

function Invoke-Native {
    param(
        [string]$FilePath,
        [string[]]$Arguments,
        [hashtable]$Environment = @{},
        [int]$TimeoutMs = 120000
    )

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $FilePath
    $psi.Arguments = (($Arguments | ForEach-Object { Quote-Arg $_ }) -join ' ')
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    foreach ($key in $Environment.Keys) {
        $psi.EnvironmentVariables[[string]$key] = [string]$Environment[$key]
    }

    $process = [System.Diagnostics.Process]::Start($psi)
    if (-not $process.WaitForExit($TimeoutMs)) {
        try { $process.Kill() } catch { }
        throw ('Timed out waiting for ' + $FilePath)
    }
    $process.WaitForExit()
    return $process.ExitCode
}

function Protect-FromWrites {
    param([string]$Directory)
    & icacls $Directory /deny ($identity + ':(OI)(CI)(WD,AD)') | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw ('icacls failed to deny write access: ' + $Directory)
    }
    [void]$protectedDirs.Add($Directory)

    $probe = Join-Path $Directory ('.write-probe-' + [guid]::NewGuid().ToString('N'))
    $writeDenied = $false
    try {
        [System.IO.File]::WriteAllText($probe, 'probe')
    }
    catch {
        $writeDenied = $true
    }
    if (Test-Path -LiteralPath $probe) {
        Remove-Item -LiteralPath $probe -Force
    }
    if (-not $writeDenied) {
        throw ('Could not make this folder read-only with icacls: ' + $Directory)
    }
}

function Restore-Writes {
    param([string]$Directory)
    & icacls $Directory /remove:d $identity | Out-Null
    [void]$protectedDirs.Remove($Directory)
}

$checks = 0
$failures = New-Object System.Collections.Generic.List[string]
function Assert-Check {
    param([bool]$Condition, [string]$Message)
    $script:checks++
    if (-not $Condition) {
        $script:failures.Add($Message)
        Write-Host ('FAIL  ' + $Message) -ForegroundColor Red
    }
    else {
        Write-Host ('ok    ' + $Message)
    }
}

try {
    $sourcePath = Join-Path $sourceDir 'permission-demo.txt'
    [System.IO.File]::WriteAllText(
        $sourcePath, "Read-only source permission test.`r`n", (New-Object System.Text.UTF8Encoding($false)))

    # A: packer reads from a folder where it cannot write; output goes elsewhere.
    Protect-FromWrites -Directory $sourceDir
    $packCode = Invoke-Native -FilePath $packer -Arguments @('/pack', $sourcePath, $packedDir)
    Assert-Check ($packCode -eq 0) 'read-only source: compressor still succeeds'
    $packedPackage = Join-Path $packedDir 'permission-demo.zip'
    $packedExtractor = Join-Path $packedDir $extractorName
    Assert-Check (Test-Path -LiteralPath $packedPackage) 'read-only source: package was written to the writable output folder'
    if (Test-Path -LiteralPath $packedPackage) {
        Assert-Check ((Get-Item -LiteralPath $packedPackage).Length -eq 1024) 'read-only source: package is still 1024 bytes'
    }

    # B: package and extractor are read-only; extraction must fall back.
    Copy-Item -LiteralPath $packedPackage -Destination (Join-Path $extractDir 'permission-demo.zip')
    Copy-Item -LiteralPath $packedExtractor -Destination (Join-Path $extractDir $extractorName)
    Protect-FromWrites -Directory $extractDir

    $extractCode = Invoke-Native -FilePath (Join-Path $extractDir $extractorName) -Arguments @(
        (Join-Path $extractDir 'permission-demo.zip'), '/quiet'
    ) -Environment @{ LEGEND_COMPRESSOR_OUTPUT_BASE = $fallbackDir }

    Assert-Check ($extractCode -eq 0) 'read-only archive folder: extractor still succeeds'
    $fallbackFile = Join-Path $fallbackDir 'permission-demo.txt'
    Assert-Check (Test-Path -LiteralPath $fallbackFile) 'read-only archive folder: file was restored in the writable fallback folder'
    Assert-Check (-not (Test-Path -LiteralPath (Join-Path $extractDir 'permission-demo.txt'))) 'read-only archive folder: nothing was written into the protected folder'
    if (Test-Path -LiteralPath $fallbackFile) {
        $sameHash = (Get-FileHash -LiteralPath $fallbackFile -Algorithm SHA256).Hash -eq
                    (Get-FileHash -LiteralPath $sourcePath -Algorithm SHA256).Hash
        Assert-Check $sameHash 'read-only archive folder: restored content matches'
    }
}
catch {
    $failures.Add($_.Exception.Message)
    Write-Host ('ERROR ' + $_.Exception.Message) -ForegroundColor Red
}
finally {
    foreach ($directory in @($protectedDirs)) {
        try {
            & icacls $directory /remove:d $identity | Out-Null
        }
        catch { }
    }
}

Write-Host ''
if ($failures.Count -eq 0) {
    Write-Host ('PASS: all ' + $checks + ' permission-fallback checks passed.') -ForegroundColor Green
    Write-Host ('Artifacts: ' + $runRoot)
    exit 0
}

Write-Host ('FAIL: ' + $failures.Count + ' of ' + $checks + ' permission-fallback checks failed.') -ForegroundColor Red
foreach ($failure in $failures) { Write-Host ('  - ' + $failure) -ForegroundColor Red }
Write-Host ('Artifacts: ' + $runRoot)
exit 1
