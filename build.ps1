param()

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'

if (-not (Test-Path -LiteralPath $csc)) {
    throw "Cannot find the .NET Framework 4.x compiler: $csc"
}

$buildDir = Join-Path $root 'build'
$distDir = Join-Path $root 'dist'
New-Item -ItemType Directory -Path $buildDir -Force | Out-Null
New-Item -ItemType Directory -Path $distDir -Force | Out-Null

$templateName = (-join @(
    [char]0x4E13, [char]0x7528, [char]0x89E3, [char]0x538B, [char]0x5668
)) + '.exe'
$template = Join-Path $buildDir $templateName
$packerName = (-join @(
    [char]0x4F20, [char]0x5947, [char]0x65E0, [char]0x635F,
    [char]0x538B, [char]0x7F29, [char]0x5668
)) + '.exe'
$packer = Join-Path $distDir $packerName

$icon = Join-Path $root 'assets\legend.ico'
$manifest = Join-Path $root 'src\app.manifest'
if (-not (Test-Path -LiteralPath $icon)) {
    throw "Application icon not found: $icon"
}
if (-not (Test-Path -LiteralPath $manifest)) {
    throw "Application manifest not found: $manifest"
}

$common = @(
    '/nologo',
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    '/debug-',
    '/codepage:65001',
    ('/win32icon:' + $icon),
    ('/win32manifest:' + $manifest),
    '/r:System.dll',
    '/r:System.Core.dll',
    '/r:System.Windows.Forms.dll',
    '/r:System.Drawing.dll',
    '/r:System.IO.Compression.dll'
)

$extractorSources = @(
    (Join-Path $root 'src\AssemblyInfo.cs'),
    (Join-Path $root 'src\KbxFormat.cs'),
    (Join-Path $root 'src\UiHelpers.cs'),
    (Join-Path $root 'src\ExtractorForm.cs'),
    (Join-Path $root 'src\ExtractorProgram.cs')
)

$packerSources = @(
    (Join-Path $root 'src\AssemblyInfo.cs'),
    (Join-Path $root 'src\KbxFormat.cs'),
    (Join-Path $root 'src\UiHelpers.cs'),
    (Join-Path $root 'src\PackerForm.cs'),
    (Join-Path $root 'src\PackerProgram.cs')
)

Write-Host 'Compiling the dedicated extractor template...'
$templateArg = '/out:' + $template
& $csc @common $templateArg @extractorSources
if ($LASTEXITCODE -ne 0) {
    throw "Extractor template compilation failed (exit code $LASTEXITCODE)."
}

Write-Host 'Compiling the packer and embedding the extractor template as a resource...'
$resourceArg = '/resource:' + $template + ',KBXExtractorTemplate.exe'
$packerArg = '/out:' + $packer
& $csc @common $resourceArg $packerArg @packerSources
if ($LASTEXITCODE -ne 0) {
    throw "Packer compilation failed (exit code $LASTEXITCODE)."
}

$templateInfo = Get-Item -LiteralPath $template
$packerInfo = Get-Item -LiteralPath $packer
Write-Host ("Template: {0} ({1:N0} bytes)" -f $templateInfo.FullName, $templateInfo.Length)
Write-Host ("Packer:   {0} ({1:N0} bytes)" -f $packerInfo.FullName, $packerInfo.Length)
Write-Host 'Build complete.'
