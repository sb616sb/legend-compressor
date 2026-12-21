# Interactive-desktop smoke test for the WinForms front end.
# It launches the real GUI executables, drives them with Win32 messages,
# captures screenshots, and verifies the resulting files.

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Text;
using System.Runtime.InteropServices;

public static class GuiWin
{
    public delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr parent, EnumProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder buffer, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder buffer, int maxCount);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDlgItem(IntPtr dialog, int id);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "SendMessageW", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageSetText(IntPtr hWnd, int message, IntPtr wParam, string lParam);

    [DllImport("user32.dll", EntryPoint = "SendMessageW", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageGetText(IntPtr hWnd, int message, IntPtr wParam, StringBuilder lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdc, uint flags);

    public static IntPtr FindDialog(int processId)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows(delegate (IntPtr hWnd, IntPtr lParam)
        {
            uint windowProcessId;
            GetWindowThreadProcessId(hWnd, out windowProcessId);
            if (windowProcessId != (uint)processId)
            {
                return true;
            }

            StringBuilder className = new StringBuilder(64);
            GetClassName(hWnd, className, className.Capacity);
            if (className.ToString() == "#32770")
            {
                found = hWnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static IntPtr FindChildButton(IntPtr parent, string text)
    {
        IntPtr found = IntPtr.Zero;
        EnumChildWindows(parent, delegate (IntPtr hWnd, IntPtr lParam)
        {
            StringBuilder className = new StringBuilder(128);
            GetClassName(hWnd, className, className.Capacity);
            if (className.ToString().IndexOf("BUTTON", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return true;
            }

            StringBuilder caption = new StringBuilder(256);
            GetWindowText(hWnd, caption, caption.Capacity);
            if (caption.ToString() == text)
            {
                found = hWnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static bool ClickWindow(IntPtr hWnd)
    {
        return PostMessage(hWnd, 0x00F5, IntPtr.Zero, IntPtr.Zero);
    }

    public static IntPtr FindEdit(IntPtr parent)
    {
        IntPtr found = IntPtr.Zero;
        EnumChildWindows(parent, delegate (IntPtr hWnd, IntPtr lParam)
        {
            StringBuilder className = new StringBuilder(128);
            GetClassName(hWnd, className, className.Capacity);
            if (className.ToString().IndexOf("EDIT", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return true;
            }
            if (!IsWindowVisible(hWnd))
            {
                return true;
            }

            found = hWnd;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    public static string ReadEditText(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero)
        {
            return string.Empty;
        }
        StringBuilder buffer = new StringBuilder(4096);
        SendMessageGetText(hWnd, 0x000D, (IntPtr)buffer.Capacity, buffer);
        return buffer.ToString();
    }

    public static void WriteEditText(IntPtr hWnd, string text)
    {
        if (hWnd == IntPtr.Zero)
        {
            return;
        }
        SendMessageSetText(hWnd, 0x000C, IntPtr.Zero, text);
    }

    public static bool HasButton(IntPtr dialog, int id)
    {
        return GetDlgItem(dialog, id) != IntPtr.Zero;
    }

    public static bool ClickDialogButton(IntPtr dialog, int id)
    {
        IntPtr button = GetDlgItem(dialog, id);
        if (button == IntPtr.Zero)
        {
            return false;
        }
        return PostMessage(button, 0x00F5, IntPtr.Zero, IntPtr.Zero);
    }
}
'@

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
$startButtonText = (-join @(
    [char]0x5F00, [char]0x59CB, [char]0x538B, [char]0x7F29
))

$runId = 'gui-' + (Get-Date -Format 'yyyyMMdd-HHmmss')
$runRoot = Join-Path $testsDir ('runs\' + $runId)
$sourcesDir = Join-Path $runRoot 'sources'
New-Item -ItemType Directory -Path $sourcesDir -Force | Out-Null

$script:liveProcesses = New-Object System.Collections.ArrayList

function Quote-Arg {
    param([string]$Value)
    if ([string]::IsNullOrEmpty($Value)) { return '""' }
    if ($Value -notmatch '[\s"]') { return $Value }
    return '"' + $Value + '"'
}

function Start-ProcessInfo {
    param(
        [string]$FilePath,
        [string[]]$Arguments
    )
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $FilePath
    $psi.Arguments = (($Arguments | ForEach-Object { Quote-Arg $_ }) -join ' ')
    $psi.UseShellExecute = $false
    # The completion dialogs now open the output folder on OK. Suppress the
    # Explorer launch in automation while still exercising the same dialog flow.
    $psi.EnvironmentVariables['LEGEND_COMPRESSOR_NO_OPEN_FOLDER'] = '1'
    $process = [System.Diagnostics.Process]::Start($psi)
    [void]$script:liveProcesses.Add($process)
    return $process
}

function Wait-MainWindow {
    param(
        [System.Diagnostics.Process]$Process,
        [int]$TimeoutMs = 15000
    )
    $deadline = (Get-Date).AddMilliseconds($TimeoutMs)
    while ((Get-Date) -lt $deadline) {
        if ($Process.HasExited) { return [IntPtr]::Zero }
        $Process.Refresh()
        if ($Process.MainWindowHandle -ne [IntPtr]::Zero) {
            return $Process.MainWindowHandle
        }
        Start-Sleep -Milliseconds 100
    }
    return [IntPtr]::Zero
}

function Wait-Dialog {
    param(
        [System.Diagnostics.Process]$Process,
        [int]$TimeoutMs = 30000
    )
    $deadline = (Get-Date).AddMilliseconds($TimeoutMs)
    while ((Get-Date) -lt $deadline) {
        $handle = [GuiWin]::FindDialog($Process.Id)
        if ($handle -ne [IntPtr]::Zero) { return $handle }
        if ($Process.HasExited) { return [IntPtr]::Zero }
        Start-Sleep -Milliseconds 100
    }
    return [IntPtr]::Zero
}

function Save-WindowImage {
    param(
        [IntPtr]$Handle,
        [string]$Path
    )
    $rect = New-Object GuiWin+RECT
    [GuiWin]::GetWindowRect($Handle, [ref]$rect) | Out-Null
    $width = $rect.Right - $rect.Left
    $height = $rect.Bottom - $rect.Top
    $bitmap = New-Object System.Drawing.Bitmap($width, $height)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $hdc = $graphics.GetHdc()
    [GuiWin]::PrintWindow($Handle, $hdc, 2) | Out-Null
    $graphics.ReleaseHdc($hdc)
    $graphics.Dispose()
    $bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
}

function Wait-ExitOrThrow {
    param(
        [System.Diagnostics.Process]$Process,
        [string]$Label,
        [int]$TimeoutMs = 15000
    )
    if (-not $Process.WaitForExit($TimeoutMs)) {
        try { $Process.Kill() } catch { }
        throw ($Label + ': process did not exit')
    }
    $Process.WaitForExit()
}

function Click-OkButton {
    param([IntPtr]$Dialog, [string]$Label)
    $okButtonId = 0
    if ([GuiWin]::HasButton($Dialog, 1)) { $okButtonId = 1 }
    elseif ([GuiWin]::HasButton($Dialog, 2)) { $okButtonId = 2 }
    if ($okButtonId -eq 0) {
        throw ($Label + ': OK button was not found')
    }
    [GuiWin]::ClickDialogButton($Dialog, $okButtonId) | Out-Null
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
    # 1. Empty compressor main window.
    $packerProcess = Start-ProcessInfo -FilePath $packer -Arguments @()
    $mainHandle = Wait-MainWindow -Process $packerProcess
    Assert-Check ($mainHandle -ne [IntPtr]::Zero) 'compressor main window is visible'
    if ($mainHandle -ne [IntPtr]::Zero) {
        Start-Sleep -Milliseconds 450
        Save-WindowImage -Handle $mainHandle -Path (Join-Path $runRoot 'compressor-main.png')
        $packerProcess.CloseMainWindow() | Out-Null
        Wait-ExitOrThrow -Process $packerProcess -Label 'packer no-args'
    }

    # 2. Drop one file onto the compressor EXE icon (passed as a command-line argument).
    #    A new folder named after the source file is created beside the source.
    $dropSourceDir = Join-Path $sourcesDir 'single-drop'
    New-Item -ItemType Directory -Path $dropSourceDir -Force | Out-Null
    $sourcePath = Join-Path $dropSourceDir 'gui-drop-demo.txt'
    [System.IO.File]::WriteAllText(
        $sourcePath, "GUI smoke test content.`r`n", (New-Object System.Text.UTF8Encoding($false)))

    $packerProcess = Start-ProcessInfo -FilePath $packer -Arguments @($sourcePath)
    $dialog = Wait-Dialog -Process $packerProcess -TimeoutMs 30000
    Assert-Check ($dialog -ne [IntPtr]::Zero) 'compressor shows a completion dialog'
    if ($dialog -ne [IntPtr]::Zero) {
        Start-Sleep -Milliseconds 350
        Save-WindowImage -Handle $dialog -Path (Join-Path $runRoot 'compressor-success.png')
        Assert-Check ([GuiWin]::HasButton($dialog, 1) -or [GuiWin]::HasButton($dialog, 2)) 'compressor dialog offers an OK button'
        Click-OkButton -Dialog $dialog -Label 'compressor single-file dialog'
        Wait-ExitOrThrow -Process $packerProcess -Label 'packer single file'
        Assert-Check ($packerProcess.ExitCode -eq 0) 'compressor exits with success code'
    }

    $dropOutDir = Join-Path $dropSourceDir 'gui-drop-demo'
    $packagePath = Join-Path $dropOutDir 'gui-drop-demo.zip'
    $extractorPath = Join-Path $dropOutDir $extractorName
    Assert-Check (Test-Path -LiteralPath $dropOutDir) 'single-file drop creates a new folder named after the source'
    Assert-Check (Test-Path -LiteralPath $packagePath) 'the .zip package is inside the source-named folder'
    Assert-Check (Test-Path -LiteralPath $extractorPath) 'the extractor is inside the source-named folder'
    Assert-Check (-not (Test-Path -LiteralPath (Join-Path $dropSourceDir 'gui-drop-demo.zip'))) 'no archive is left loose beside the source'
    if (Test-Path -LiteralPath $packagePath) {
        Assert-Check ((Get-Item -LiteralPath $packagePath).Length -eq 1024) 'GUI-produced package is exactly 1024 bytes'
    }

    # 3. Drop the package onto its extractor EXE.
    $extractDir = Join-Path $runRoot 'extract-demo'
    New-Item -ItemType Directory -Path $extractDir -Force | Out-Null
    Copy-Item -LiteralPath $packagePath -Destination (Join-Path $extractDir 'gui-drop-demo.zip')
    Copy-Item -LiteralPath $extractorPath -Destination (Join-Path $extractDir $extractorName)
    $copiedExtractor = Join-Path $extractDir $extractorName
    $copiedPackage = Join-Path $extractDir 'gui-drop-demo.zip'

    $extractorProcess = Start-ProcessInfo -FilePath $copiedExtractor -Arguments @($copiedPackage)
    $dialog = Wait-Dialog -Process $extractorProcess -TimeoutMs 30000
    Assert-Check ($dialog -ne [IntPtr]::Zero) 'extractor shows a success dialog'
    if ($dialog -ne [IntPtr]::Zero) {
        Start-Sleep -Milliseconds 350
        Save-WindowImage -Handle $dialog -Path (Join-Path $runRoot 'extractor-success.png')
        Click-OkButton -Dialog $dialog -Label 'extractor dialog'
        Wait-ExitOrThrow -Process $extractorProcess -Label 'extractor single package'
        Assert-Check ($extractorProcess.ExitCode -eq 0) 'extractor exits with success code'
    }

    $restored = Join-Path $extractDir 'gui-drop-demo.txt'
    Assert-Check (Test-Path -LiteralPath $restored) 'file dropped onto extractor is restored'
    if (Test-Path -LiteralPath $restored) {
        $sameHash = (Get-FileHash -LiteralPath $restored -Algorithm SHA256).Hash -eq
                    (Get-FileHash -LiteralPath $sourcePath -Algorithm SHA256).Hash
        Assert-Check $sameHash 'GUI-extracted file matches the original SHA-256'
    }

    # 4. Main compressor window with a queued file. The output path starts as the
    #    source file's folder and a new folder named after the file is created.
    $uiSourceDir = Join-Path $sourcesDir 'ui-default'
    New-Item -ItemType Directory -Path $uiSourceDir -Force | Out-Null
    $uiSource = Join-Path $uiSourceDir 'ui-demo.txt'
    [System.IO.File]::WriteAllText(
        $uiSource, "Queued UI smoke test content.`r`n", (New-Object System.Text.UTF8Encoding($false)))

    $packerProcess = Start-ProcessInfo -FilePath $packer -Arguments @('/gui', $uiSource)
    $mainHandle = Wait-MainWindow -Process $packerProcess
    Assert-Check ($mainHandle -ne [IntPtr]::Zero) 'queued compressor window is visible'
    if ($mainHandle -ne [IntPtr]::Zero) {
        Start-Sleep -Milliseconds 500
        Save-WindowImage -Handle $mainHandle -Path (Join-Path $runRoot 'compressor-prefilled.png')

        $outputEdit = [GuiWin]::FindEdit($mainHandle)
        Assert-Check ($outputEdit -ne [IntPtr]::Zero) 'main window exposes an editable output path field'
        if ($outputEdit -ne [IntPtr]::Zero) {
            $initialOutputPath = [GuiWin]::ReadEditText($outputEdit)
            Assert-Check ($initialOutputPath -ieq $uiSourceDir) 'initial output path equals the source file folder'
        }

        $startButton = [GuiWin]::FindChildButton($mainHandle, $startButtonText)
        Assert-Check ($startButton -ne [IntPtr]::Zero) 'main window exposes an enabled Start Compression button'
        if ($startButton -ne [IntPtr]::Zero) {
            [GuiWin]::ClickWindow($startButton) | Out-Null

            $dialog = Wait-Dialog -Process $packerProcess -TimeoutMs 30000
            Assert-Check ($dialog -ne [IntPtr]::Zero) 'main window shows a completion dialog'
            if ($dialog -ne [IntPtr]::Zero) {
                Start-Sleep -Milliseconds 350
                Save-WindowImage -Handle $dialog -Path (Join-Path $runRoot 'compressor-ui-success.png')
                Assert-Check ([GuiWin]::HasButton($dialog, 1) -or [GuiWin]::HasButton($dialog, 2)) 'main completion dialog offers an OK button'
                Click-OkButton -Dialog $dialog -Label 'compressor main dialog'
                Start-Sleep -Milliseconds 450
                Save-WindowImage -Handle $mainHandle -Path (Join-Path $runRoot 'compressor-completed.png')
            }
        }

        $uiOutDir = Join-Path $uiSourceDir 'ui-demo'
        $uiPackage = Join-Path $uiOutDir 'ui-demo.zip'
        $uiExtractor = Join-Path $uiOutDir $extractorName
        Assert-Check (Test-Path -LiteralPath $uiOutDir) 'default compression creates a new folder named after the source'
        Assert-Check (Test-Path -LiteralPath $uiPackage) 'the .zip package is inside the source-named folder'
        if (Test-Path -LiteralPath $uiPackage) {
            Assert-Check ((Get-Item -LiteralPath $uiPackage).Length -eq 1024) 'main-window package is exactly 1024 bytes'
        }
        Assert-Check (Test-Path -LiteralPath $uiExtractor) 'the extractor is inside the source-named folder'
        Assert-Check (-not (Test-Path -LiteralPath (Join-Path $uiSourceDir 'ui-demo.zip'))) 'no package is left loose beside the source'

        if ((Test-Path -LiteralPath $uiPackage) -and $null -ne $startButton) {
            # A second compression must create "ui-demo_2" and never overwrite the first pair.
            $firstPackageHash = (Get-FileHash -LiteralPath $uiPackage -Algorithm SHA256).Hash
            $firstExtractorHash = (Get-FileHash -LiteralPath $uiExtractor -Algorithm SHA256).Hash
            [GuiWin]::ClickWindow($startButton) | Out-Null
            $secondDialog = Wait-Dialog -Process $packerProcess -TimeoutMs 30000
            Assert-Check ($secondDialog -ne [IntPtr]::Zero) 'second compression shows a completion dialog'
            if ($secondDialog -ne [IntPtr]::Zero) {
                Click-OkButton -Dialog $secondDialog -Label 'second compression dialog'
                Start-Sleep -Milliseconds 350
            }

            $secondOut = Join-Path $uiSourceDir 'ui-demo_2'
            Assert-Check (Test-Path -LiteralPath (Join-Path $secondOut 'ui-demo.zip')) 'second compression uses a fresh source-named folder'
            Assert-Check ((Get-FileHash -LiteralPath $uiPackage -Algorithm SHA256).Hash -eq $firstPackageHash) 'second compression leaves the original package untouched'
            Assert-Check ((Get-FileHash -LiteralPath $uiExtractor -Algorithm SHA256).Hash -eq $firstExtractorHash) 'second compression leaves the original extractor untouched'
        }

        $packerProcess.CloseMainWindow() | Out-Null
        Wait-ExitOrThrow -Process $packerProcess -Label 'queued compressor window' -TimeoutMs 10000
        Assert-Check ($packerProcess.ExitCode -eq 0) 'queued compressor window closes cleanly'
    }

    # 5. Custom output path typed into the editable field.
    $customSourceDir = Join-Path $sourcesDir 'ui-custom'
    New-Item -ItemType Directory -Path $customSourceDir -Force | Out-Null
    $customSource = Join-Path $customSourceDir 'ui-custom.txt'
    [System.IO.File]::WriteAllText(
        $customSource, "Custom output path smoke test content.`r`n", (New-Object System.Text.UTF8Encoding($false)))
    $customOut = Join-Path $runRoot 'custom-output'

    $packerProcess = Start-ProcessInfo -FilePath $packer -Arguments @('/gui', $customSource)
    $mainHandle = Wait-MainWindow -Process $packerProcess
    Assert-Check ($mainHandle -ne [IntPtr]::Zero) 'custom-path compressor window is visible'
    if ($mainHandle -ne [IntPtr]::Zero) {
        Start-Sleep -Milliseconds 500
        $outputEdit = [GuiWin]::FindEdit($mainHandle)
        if ($outputEdit -ne [IntPtr]::Zero) {
            $initialCustomPath = [GuiWin]::ReadEditText($outputEdit)
            Assert-Check ($initialCustomPath -ieq $customSourceDir) 'custom-path test starts from the source folder'

            [GuiWin]::WriteEditText($outputEdit, $customOut)
            Start-Sleep -Milliseconds 200
            $typedPath = [GuiWin]::ReadEditText($outputEdit)
            Assert-Check ($typedPath -ieq $customOut) 'the output path field accepts a typed custom path'
            Save-WindowImage -Handle $mainHandle -Path (Join-Path $runRoot 'compressor-custom-path.png')
        }

        $startButton = [GuiWin]::FindChildButton($mainHandle, $startButtonText)
        if ($startButton -ne [IntPtr]::Zero) {
            [GuiWin]::ClickWindow($startButton) | Out-Null
            $dialog = Wait-Dialog -Process $packerProcess -TimeoutMs 30000
            Assert-Check ($dialog -ne [IntPtr]::Zero) 'custom output path compression shows a completion dialog'
            if ($dialog -ne [IntPtr]::Zero) {
                Click-OkButton -Dialog $dialog -Label 'custom output dialog'
                Start-Sleep -Milliseconds 300
            }
        }

        $customResultDir = Join-Path $customOut 'ui-custom'
        $customPackage = Join-Path $customResultDir 'ui-custom.zip'
        Assert-Check (Test-Path -LiteralPath $customResultDir) 'custom parent path gets a new source-named folder'
        Assert-Check (Test-Path -LiteralPath $customPackage) 'custom output path receives the .zip package inside the source-named folder'
        if (Test-Path -LiteralPath $customPackage) {
            Assert-Check ((Get-Item -LiteralPath $customPackage).Length -eq 1024) 'custom-path package is exactly 1024 bytes'
        }
        Assert-Check (Test-Path -LiteralPath (Join-Path $customResultDir $extractorName)) 'custom output folder receives the extractor'
        Assert-Check (-not (Test-Path -LiteralPath (Join-Path $customSourceDir 'ui-custom.zip'))) 'custom output path is used instead of the source folder'

        $packerProcess.CloseMainWindow() | Out-Null
        Wait-ExitOrThrow -Process $packerProcess -Label 'custom-path compressor window' -TimeoutMs 10000
        Assert-Check ($packerProcess.ExitCode -eq 0) 'custom-path compressor window closes cleanly'
    }

    # 6. Extractor main window.
    $extractorProcess = Start-ProcessInfo -FilePath $copiedExtractor -Arguments @()
    $mainHandle = Wait-MainWindow -Process $extractorProcess
    Assert-Check ($mainHandle -ne [IntPtr]::Zero) 'extractor main window is visible'
    if ($mainHandle -ne [IntPtr]::Zero) {
        Start-Sleep -Milliseconds 450
        Save-WindowImage -Handle $mainHandle -Path (Join-Path $runRoot 'extractor-main.png')
        $extractorProcess.CloseMainWindow() | Out-Null
        Wait-ExitOrThrow -Process $extractorProcess -Label 'extractor no-args'
    }
}
catch {
    $failures.Add($_.Exception.Message)
    Write-Host ('ERROR ' + $_.Exception.Message) -ForegroundColor Red
}
finally {
    foreach ($process in $script:liveProcesses) {
        if ($null -ne $process) {
            try {
                if (-not $process.HasExited) { $process.Kill() }
            }
            catch { }
        }
    }
}

Write-Host ''
if ($failures.Count -eq 0) {
    Write-Host ('PASS: all ' + $checks + ' GUI checks passed.') -ForegroundColor Green
    Write-Host ('Artifacts: ' + $runRoot)
    exit 0
}

Write-Host ('FAIL: ' + $failures.Count + ' of ' + $checks + ' GUI checks failed.') -ForegroundColor Red
foreach ($failure in $failures) { Write-Host ('  - ' + $failure) -ForegroundColor Red }
Write-Host ('Artifacts: ' + $runRoot)
exit 1
