<#
.SYNOPSIS
    Installs an Agent-X installer, checks and starts the app, and removes it again.
.DESCRIPTION
    For a computer nobody works on, such as GitHub's build machines. It refuses to run where Agent-X
    is installed or has data, because it ends with an uninstall and removes what the test wrote.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Installer,
    [string]$Screenshot,
    [int]$SecondsToOpen = 60,
    [int]$SecondsToStayOpen = 20
)

$ErrorActionPreference = 'Stop'
$programDir = Join-Path $env:LOCALAPPDATA 'Programs\Agent-X'
$dataDir = Join-Path $env:LOCALAPPDATA 'AgentX'
foreach ($folder in $programDir, $dataDir) {
    if (Test-Path $folder) { throw "$folder exists. This test only runs where Agent-X has never been." }
}

function Assert-Signed([string]$Path) {
    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    if ($signature.Status -ne 'Valid') { throw "$Path is not signed (status: $($signature.Status))." }
    Write-Host "  $(Split-Path $Path -Leaf): $($signature.SignerCertificate.Subject)"
}

Write-Host 'Signatures:'
Assert-Signed $Installer

$log = Join-Path ([IO.Path]::GetTempPath()) 'agentx-setup.log'
$setup = Start-Process $Installer -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$log`"" -Wait -PassThru
if ($setup.ExitCode -ne 0) { Get-Content $log -Tail 30 | Out-Host; throw "Setup ended with $($setup.ExitCode)." }
foreach ($file in 'AgentX.App.exe', 'AgentX.App.dll', 'AgentX.Core.dll') { Assert-Signed (Join-Path $programDir $file) }
if (-not (Test-Path (Join-Path $programDir 'THIRD-PARTY-NOTICES.txt'))) { throw 'The third-party notices were not installed.' }

$app = Start-Process (Join-Path $programDir 'AgentX.App.exe') -PassThru
try {
    $opened = $false
    foreach ($second in 1..$SecondsToOpen) {
        Start-Sleep -Seconds 1
        $app.Refresh()
        if ($app.HasExited) { break }
        if ($app.MainWindowHandle -ne 0) { $opened = $true; break }
    }
    if ($opened) { Write-Host "The window opened after $second s."; Start-Sleep -Seconds $SecondsToStayOpen; $app.Refresh() }

    if ($Screenshot -and -not $app.HasExited) {
        Add-Type -AssemblyName System.Drawing, System.Windows.Forms
        $screen = [Windows.Forms.Screen]::PrimaryScreen.Bounds
        $picture = [Drawing.Bitmap]::new($screen.Width, $screen.Height)
        [Drawing.Graphics]::FromImage($picture).CopyFromScreen($screen.Location, [Drawing.Point]::Empty, $screen.Size)
        $picture.Save($Screenshot, [Drawing.Imaging.ImageFormat]::Png)
    }
    if ($app.HasExited -or -not $opened) {
        Get-ChildItem (Join-Path $dataDir 'Logs') -File -ErrorAction SilentlyContinue | ForEach-Object { Get-Content $_.FullName -Tail 40 } | Out-Host
        throw $(if ($app.HasExited) { "The app ended by itself with $($app.ExitCode)." } else { "No window after $SecondsToOpen s." })
    }
    Write-Host "The app still runs after $SecondsToStayOpen s."
} finally {
    if (-not $app.HasExited) { $app.Kill(); $app.WaitForExit() }
}

$uninstall = Start-Process (Join-Path $programDir 'unins000.exe') -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait -PassThru
if ($uninstall.ExitCode -ne 0) { throw "The uninstall ended with $($uninstall.ExitCode)." }
if (Test-Path (Join-Path $programDir 'AgentX.App.exe')) { throw 'The uninstall left the app behind.' }
if (Test-Path $dataDir) { Remove-Item $dataDir -Recurse -Force }
Write-Host 'Installed, started and removed.'
