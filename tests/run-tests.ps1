param(
    [switch]$KeepSources
)

$ErrorActionPreference = 'Stop'
$testsDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectDir = Split-Path -Parent $testsDir
$distDir = Join-Path $projectDir 'dist'
$buildDir = Join-Path $projectDir 'build'
$extractorName = (-join @(
    [char]0x4E13, [char]0x7528, [char]0x89E3, [char]0x538B, [char]0x5668
)) + '.exe'
$templatePath = Join-Path $buildDir $extractorName

if (-not (Test-Path -LiteralPath $templatePath)) {
    throw "Extractor template not found. Run build.ps1 first."
}

$packer = Get-ChildItem -LiteralPath $distDir -Filter '*.exe' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($null -eq $packer) {
    throw "Packer executable not found in $distDir. Run build.ps1 first."
}

# Build the required Unicode names without putting non-ASCII bytes in this script.
$unicodeStem = (-join @([char]0x6D4B, [char]0x8BD5)) + ' ' +
    (-join @([char]0x6587, [char]0x4EF6)) + ' (' +
    (-join @([char]0x6700, [char]0x7EC8, [char]0x7248)) + ')'
$unicodeFileName = $unicodeStem + '.txt'
$unicodeText = (-join @(
    [char]0x7AEF, [char]0x5230, [char]0x7AEF, [char]0x6D4B, [char]0x8BD5
)) + "`r`n"

$runId = 'run-' + (Get-Date -Format 'yyyyMMdd-HHmmss')
$runRoot = Join-Path $testsDir ('runs\' + $runId)
$sourcesDir = Join-Path $runRoot 'sources'
New-Item -ItemType Directory -Path $sourcesDir -Force | Out-Null

$script:checkCount = 0
$script:failures = New-Object System.Collections.Generic.List[string]

function Assert-Check {
    param(
        [bool]$Condition,
        [string]$Message
    )
    $script:checkCount++
    if (-not $Condition) {
        $script:failures.Add($Message)
        Write-Host ('FAIL  ' + $Message) -ForegroundColor Red
    }
    else {
        Write-Host ('ok    ' + $Message)
    }
}

function Quote-Arg {
    param([string]$Value)
    if ($null -eq $Value) { return '""' }
    if ($Value.Length -eq 0) { return '""' }
    if ($Value -notmatch '[\s"]') { return $Value }

    $escaped = [regex]::Replace($Value, '(\\*)"', '$1$1\"')
    $escaped = [regex]::Replace($escaped, '(\\+)$', '$1$1')
    return '"' + $escaped + '"'
}

function Invoke-Native {
    param(
        [string]$FilePath,
        [string[]]$Arguments,
        [int]$TimeoutMs = 120000
    )

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $FilePath
    $psi.Arguments = (($Arguments | ForEach-Object { Quote-Arg $_ }) -join ' ')
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true

    $process = [System.Diagnostics.Process]::Start($psi)
    if (-not $process.WaitForExit($TimeoutMs)) {
        try { $process.Kill() } catch { }
        throw ('Timed out waiting for ' + $FilePath)
    }
    $process.WaitForExit()
    return $process.ExitCode
}

function New-RandomFile {
    param(
        [string]$Path,
        [int]$Length
    )
    $bytes = New-Object byte[] $Length
    if ($Length -gt 0) {
        $rng = New-Object System.Security.Cryptography.RNGCryptoServiceProvider
        try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    }
    [System.IO.File]::WriteAllBytes($Path, $bytes)
}

function Get-Sha256 {
    param([string]$Path)
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
}

function Get-OutputNames {
    param([string]$Directory)
    return @(Get-ChildItem -LiteralPath $Directory -Force | ForEach-Object { $_.Name })
}

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$latin1 = [System.Text.Encoding]::GetEncoding(28591)

# ----------------------------------------------------------------------
# Test corpus
# ----------------------------------------------------------------------

$helloPath = Join-Path $sourcesDir 'hello.txt'
$helloText = "Hello KBX!`r`nKBX-PLAINTEXT-MARKER-$runId`r`n" + $unicodeText
[System.IO.File]::WriteAllText($helloPath, $helloText, $utf8NoBom)

$emptyPath = Join-Path $sourcesDir 'empty.dat'
[System.IO.File]::WriteAllText($emptyPath, '', $utf8NoBom)

New-RandomFile (Join-Path $sourcesDir 'one.bin') 1
New-RandomFile (Join-Path $sourcesDir 'fifteen.bin') 15
New-RandomFile (Join-Path $sourcesDir 'sixteen.bin') 16
New-RandomFile (Join-Path $sourcesDir 'seventeen.bin') 17
New-RandomFile (Join-Path $sourcesDir 'random-64k.bin') 65536
New-RandomFile (Join-Path $sourcesDir 'large-2m.bin') 2097152

$unicodePath = Join-Path $sourcesDir $unicodeFileName
[System.IO.File]::WriteAllText($unicodePath, $unicodeText, $utf8NoBom)

$cases = @(
    [pscustomobject]@{ Slug = 'hello';    Name = 'hello.txt';       Path = $helloPath },
    [pscustomobject]@{ Slug = 'empty';    Name = 'empty.dat';       Path = $emptyPath },
    [pscustomobject]@{ Slug = 'one';      Name = 'one.bin';         Path = (Join-Path $sourcesDir 'one.bin') },
    [pscustomobject]@{ Slug = 'fifteen';  Name = 'fifteen.bin';     Path = (Join-Path $sourcesDir 'fifteen.bin') },
    [pscustomobject]@{ Slug = 'sixteen';  Name = 'sixteen.bin';     Path = (Join-Path $sourcesDir 'sixteen.bin') },
    [pscustomobject]@{ Slug = 'seventeen'; Name = 'seventeen.bin';  Path = (Join-Path $sourcesDir 'seventeen.bin') },
    [pscustomobject]@{ Slug = 'random';   Name = 'random-64k.bin';  Path = (Join-Path $sourcesDir 'random-64k.bin') },
    [pscustomobject]@{ Slug = 'large';    Name = 'large-2m.bin';    Path = (Join-Path $sourcesDir 'large-2m.bin') },
    [pscustomobject]@{ Slug = 'unicode';  Name = $unicodeFileName;  Path = $unicodePath }
)

$templateLength = (Get-Item -LiteralPath $templatePath).Length
$caseResults = @{}

Write-Host ''
Write-Host ('Run directory: ' + $runRoot)
Write-Host ''
Write-Host '--- Round trip ---'

foreach ($case in $cases) {
    $outDir = Join-Path $runRoot ('pack-' + $case.Slug)
    $stem = [System.IO.Path]::GetFileNameWithoutExtension($case.Path)
    $packagePath = Join-Path $outDir ($stem + '.zip')
    $extractorPath = Join-Path $outDir $extractorName
    $restoredPath = Join-Path $outDir $case.Name

    $packCode = Invoke-Native -FilePath $packer.FullName -Arguments @('/pack', $case.Path, $outDir)
    Assert-Check ($packCode -eq 0) ($case.Slug + ': packer exit code is 0')
    Assert-Check ((Test-Path -LiteralPath $packagePath) -and (Test-Path -LiteralPath $extractorPath)) ($case.Slug + ': both deliverables exist')
    if (-not (Test-Path -LiteralPath $packagePath)) { continue }

    Assert-Check ((Get-Item -LiteralPath $packagePath).Length -eq 1024) ($case.Slug + ': package is exactly 1024 bytes')
    Assert-Check ((Get-Item -LiteralPath $extractorPath).Length -gt $templateLength) ($case.Slug + ': dedicated extractor contains appended payload')

    $extractCode = Invoke-Native -FilePath $extractorPath -Arguments @($packagePath, '/quiet')
    Assert-Check ($extractCode -eq 0) ($case.Slug + ': extractor exit code is 0')
    Assert-Check (Test-Path -LiteralPath $restoredPath) ($case.Slug + ': restored file exists with original name')

    if (Test-Path -LiteralPath $restoredPath) {
        $sameLength = (Get-Item -LiteralPath $restoredPath).Length -eq (Get-Item -LiteralPath $case.Path).Length
        $sameHash = (Get-Sha256 $restoredPath) -eq (Get-Sha256 $case.Path)
        Assert-Check $sameLength ($case.Slug + ': restored length matches')
        Assert-Check $sameHash ($case.Slug + ': restored SHA-256 matches')
    }

    $caseResults[$case.Slug] = [pscustomobject]@{
        OutDir = $outDir
        PackagePath = $packagePath
        ExtractorPath = $extractorPath
        RestoredPath = $restoredPath
    }

    if ($case.Slug -eq 'hello') {
        $packageBytes = [System.IO.File]::ReadAllBytes($packagePath)
        $packageText = $latin1.GetString($packageBytes)
        Assert-Check ($packageText.IndexOf('KBX-PLAINTEXT-MARKER') -lt 0) 'hello: package does not contain the plaintext marker'
        Assert-Check ($packageText.IndexOf('Hello KBX!') -lt 0) 'hello: package does not contain plaintext file content'
    }
}

Write-Host ''
Write-Host '--- Collision, pairing, tamper, and overwrite protection ---'

# Old .kbx-named packages are still accepted by the new extractor.
if ($null -ne $caseResults['hello']) {
    $legacyDir = Join-Path $runRoot 'legacy-extension'
    New-Item -ItemType Directory -Path $legacyDir -Force | Out-Null
    Copy-Item -LiteralPath $caseResults['hello'].ExtractorPath -Destination (Join-Path $legacyDir $extractorName)
    Copy-Item -LiteralPath $caseResults['hello'].PackagePath -Destination (Join-Path $legacyDir 'hello.kbx')
    $legacyExtractor = Join-Path $legacyDir $extractorName
    $legacyCode = Invoke-Native -FilePath $legacyExtractor -Arguments @((Join-Path $legacyDir 'hello.kbx'), '/quiet')
    $legacyRestored = Join-Path $legacyDir 'hello.txt'
    Assert-Check ($legacyCode -eq 0) 'legacy extension: .kbx package is still accepted'
    Assert-Check ((Test-Path -LiteralPath $legacyRestored) -and ((Get-Sha256 $legacyRestored) -eq (Get-Sha256 $helloPath))) 'legacy extension: restored content matches'

    $legacyLczDir = Join-Path $runRoot 'legacy-lcz-extension'
    New-Item -ItemType Directory -Path $legacyLczDir -Force | Out-Null
    Copy-Item -LiteralPath $caseResults['hello'].ExtractorPath -Destination (Join-Path $legacyLczDir $extractorName)
    Copy-Item -LiteralPath $caseResults['hello'].PackagePath -Destination (Join-Path $legacyLczDir 'hello.lcz')
    $legacyLczCode = Invoke-Native -FilePath (Join-Path $legacyLczDir $extractorName) -Arguments @((Join-Path $legacyLczDir 'hello.lcz'), '/quiet')
    $legacyLczRestored = Join-Path $legacyLczDir 'hello.txt'
    Assert-Check ($legacyLczCode -eq 0) 'legacy extension: .lcz package is still accepted'
    Assert-Check ((Test-Path -LiteralPath $legacyLczRestored) -and ((Get-Sha256 $legacyLczRestored) -eq (Get-Sha256 $helloPath))) 'legacy extension: .lcz restored content matches'
}

# Restoring the same package twice must not overwrite the first result.
$hello = $caseResults['hello']
if ($null -ne $hello) {
    $collisionCode = Invoke-Native -FilePath $hello.ExtractorPath -Arguments @($hello.PackagePath, '/quiet')
    $collisionPath = Join-Path $hello.OutDir 'hello (1).txt'
    Assert-Check ($collisionCode -eq 0) 'collision: second extraction succeeds'
    Assert-Check (Test-Path -LiteralPath $collisionPath) 'collision: second result is renamed instead of overwriting'
    if (Test-Path -LiteralPath $collisionPath) {
        Assert-Check ((Get-Sha256 $collisionPath) -eq (Get-Sha256 $helloPath)) 'collision: renamed result has correct content'
    }
}

# Another file's package must not work with this dedicated extractor.
if ($null -ne $caseResults['hello'] -and $null -ne $caseResults['random']) {
    $wrongDir = Join-Path $runRoot 'wrong-pairing'
    New-Item -ItemType Directory -Path $wrongDir -Force | Out-Null
    $wrongExtractor = Join-Path $wrongDir $extractorName
    $wrongPackage = Join-Path $wrongDir 'random-64k.zip'
    Copy-Item -LiteralPath $caseResults['hello'].ExtractorPath -Destination $wrongExtractor
    Copy-Item -LiteralPath $caseResults['random'].PackagePath -Destination $wrongPackage

    $wrongCode = Invoke-Native -FilePath $wrongExtractor -Arguments @($wrongPackage, '/quiet')
    Assert-Check ($wrongCode -ne 0) 'pairing: extractor rejects a package from another file'
    Assert-Check (-not (Test-Path -LiteralPath (Join-Path $wrongDir 'random-64k.bin'))) 'pairing: rejection produces no output file'
    $wrongFiles = Get-OutputNames $wrongDir
    Assert-Check ($wrongFiles.Count -eq 2) 'pairing: rejection leaves no temporary files behind'
}

# Changing any byte in the random padding must invalidate the key derived from the whole package.
if ($null -ne $caseResults['hello']) {
    $tamperDir = Join-Path $runRoot 'tampered-package'
    New-Item -ItemType Directory -Path $tamperDir -Force | Out-Null
    $tamperExtractor = Join-Path $tamperDir $extractorName
    $tamperPackage = Join-Path $tamperDir 'hello.zip'
    Copy-Item -LiteralPath $caseResults['hello'].ExtractorPath -Destination $tamperExtractor
    $tamperBytes = [System.IO.File]::ReadAllBytes($caseResults['hello'].PackagePath)
    $tamperBytes[100] = $tamperBytes[100] -bxor 0xFF
    [System.IO.File]::WriteAllBytes($tamperPackage, $tamperBytes)

    $tamperCode = Invoke-Native -FilePath $tamperExtractor -Arguments @($tamperPackage, '/quiet')
    Assert-Check ($tamperCode -ne 0) 'tamper: modified 1KB package is rejected'
    Assert-Check (-not (Test-Path -LiteralPath (Join-Path $tamperDir 'hello.txt'))) 'tamper: rejection produces no output file'
    Assert-Check ((Get-OutputNames $tamperDir).Count -eq 2) 'tamper: rejection leaves no temporary files behind'
}

# A random 1024-byte file and a truncated file are not valid packages.
if ($null -ne $caseResults['hello']) {
    $invalidDir = Join-Path $runRoot 'invalid-packages'
    New-Item -ItemType Directory -Path $invalidDir -Force | Out-Null
    $invalidExtractor = Join-Path $invalidDir $extractorName
    Copy-Item -LiteralPath $caseResults['hello'].ExtractorPath -Destination $invalidExtractor

    $randomPackage = Join-Path $invalidDir 'random.zip'
    New-RandomFile $randomPackage 1024
    $code1 = Invoke-Native -FilePath $invalidExtractor -Arguments @($randomPackage, '/quiet')
    Assert-Check ($code1 -ne 0) 'invalid: random 1024-byte file is rejected'

    $shortPackage = Join-Path $invalidDir 'short.zip'
    [System.IO.File]::WriteAllBytes($shortPackage, (New-Object byte[] 512))
    $code2 = Invoke-Native -FilePath $invalidExtractor -Arguments @($shortPackage, '/quiet')
    Assert-Check ($code2 -ne 0) 'invalid: 512-byte file is rejected'
    Assert-Check (-not (Test-Path -LiteralPath (Join-Path $invalidDir 'hello.txt'))) 'invalid: rejections produce no output file'
}

# Existing output files in a chosen output folder must not be overwritten.
if ($null -ne $caseResults['hello']) {
    $beforePackage = Get-Sha256 $hello.PackagePath
    $beforeExtractor = Get-Sha256 $hello.ExtractorPath
    $overwriteCode = Invoke-Native -FilePath $packer.FullName -Arguments @('/pack', $helloPath, $hello.OutDir)
    Assert-Check ($overwriteCode -ne 0) 'overwrite: packer refuses an output folder with existing deliverables'
    Assert-Check ((Get-Sha256 $hello.PackagePath) -eq $beforePackage) 'overwrite: existing package is untouched'
    Assert-Check ((Get-Sha256 $hello.ExtractorPath) -eq $beforeExtractor) 'overwrite: existing extractor is untouched'
}

# A missing source file must fail cleanly and not create an output folder.
$missingDir = Join-Path $runRoot 'missing-output'
$missingCode = Invoke-Native -FilePath $packer.FullName -Arguments @('/pack', (Join-Path $sourcesDir 'does-not-exist.txt'), $missingDir)
Assert-Check ($missingCode -ne 0) 'missing source: packer returns failure'
Assert-Check (-not (Test-Path -LiteralPath $missingDir)) 'missing source: no output folder is created'

# ----------------------------------------------------------------------
# Summary
# ----------------------------------------------------------------------

Write-Host ''
if ($script:failures.Count -eq 0) {
    Write-Host ('PASS: all ' + $script:checkCount + ' checks passed.') -ForegroundColor Green
    Write-Host ('Artifacts: ' + $runRoot)
    exit 0
}

Write-Host ('FAIL: ' + $script:failures.Count + ' of ' + $script:checkCount + ' checks failed.') -ForegroundColor Red
foreach ($failure in $script:failures) {
    Write-Host ('  - ' + $failure) -ForegroundColor Red
}
Write-Host ('Artifacts: ' + $runRoot)
exit 1
