<#
.SYNOPSIS
    Publishes Agent-X and compiles the SLIM and/or OFFLINE Inno Setup installers.

.DESCRIPTION
    One script, two installer profiles (selected by Inno's AgentXOffline flag):
      SLIM     -> installer-output\AgentX-Setup-<ver>-x64.exe          (a few hundred MB, GitHub asset)
      OFFLINE  -> installer-output\AgentX-Setup-<ver>-x64-offline.exe   (~2 GB, hosted on R2)

    The SLIM installer omits the model (the setup wizard offers to download it on first run). The OFFLINE installer
    bundles models\llama-3.2-3b-instruct-q4_k_m.gguf; run scripts/download-model.ps1 first if it
    is missing.

.PARAMETER Profiles
    Which installers to build: 'slim', 'offline', or 'both' (default).

    What is signed and listed in SHA256SUMS.txt is what this run built: the publish folder is emptied
    before publishing, and installers of earlier runs stay in installer-output unsigned and unlisted.

.PARAMETER SkipPublish
    Reuse an existing publish\win-x64 instead of re-publishing. For trying out the installer only:
    nobody can say which source that folder came from, so -RequireSign refuses it.

.EXAMPLE
    ./build-installers.ps1                       # publish + build both
    ./build-installers.ps1 -Profiles slim        # GitHub asset only
    ./build-installers.ps1 -Profiles offline     # R2 asset only (needs the model in models\)
    ./build-installers.ps1 -Profiles slim -RequireSign -AzureSigningMetadata C:\keys\agentx-signing.json
#>

[CmdletBinding()]
param(
    [ValidateSet('slim', 'offline', 'both')]
    [string]$Profiles = 'both',
    [switch]$SkipPublish,

    # --- Code signing (AX-QA-001 / AX-QA-007) ---
    # Authenticode-sign the app binaries and installers. Supply ONE of these: the metadata file of
    # Azure Artifact Signing (the key stays in Azure), a cert-store thumbprint (no secret on the
    # command line either), or a PFX path + password. With none, the
    # build is UNSIGNED and prints a loud warning; pass -RequireSign to make that a hard error
    # (use this in the real release pipeline so an unsigned asset can never be produced).
    # A JSON file with Endpoint, CodeSigningAccountName and CertificateProfileName. Sign in first (az login).
    [string]$AzureSigningMetadata,
    # Microsoft's library for signtool. Left out, it is the one the client tools install.
    [string]$AzureSigningLibrary = (Join-Path $env:LOCALAPPDATA "Microsoft\MicrosoftArtifactSigningClientTools\Azure.CodeSigning.Dlib.dll"),
    [string]$CertificateThumbprint,
    [string]$CertificatePath,
    [string]$CertificatePassword,
    [string]$TimestampUrl = 'http://timestamp.digicert.com',
    [switch]$RequireSign
)

$ErrorActionPreference = "Stop"
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectRoot = Split-Path -Parent $scriptDir
$issPath = Join-Path $projectRoot "installer\AgentX-Setup.iss"
$publishDir = Join-Path $projectRoot "publish\win-x64"
$appProject = Join-Path $projectRoot "src\AgentX.App\AgentX.App.csproj"
$modelFile = Join-Path $projectRoot "models\llama-3.2-3b-instruct-q4_k_m.gguf"
$outputDir = Join-Path $projectRoot "installer-output"

function Find-Iscc {
    $candidates = @(
        (Join-Path $env:LOCALAPPDATA "Programs\Inno\ISCC.exe"),
        (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
    )
    foreach ($c in $candidates) { if (Test-Path $c) { return $c } }
    $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    throw "ISCC.exe (Inno Setup 6) not found. Install Inno Setup 6 or add ISCC.exe to PATH."
}

# -- Code signing (AX-QA-001 / AX-QA-007) ---------------------------------------------------
$signingConfigured = -not [string]::IsNullOrWhiteSpace($AzureSigningMetadata) -or
                     -not [string]::IsNullOrWhiteSpace($CertificateThumbprint) -or
                     -not [string]::IsNullOrWhiteSpace($CertificatePath)
if ($RequireSign -and -not $signingConfigured) {
    throw "-RequireSign was set but no signing certificate was provided. Pass -AzureSigningMetadata, -CertificateThumbprint or -CertificatePath."
}
if ($RequireSign -and $SkipPublish) {
    throw "-RequireSign makes a release, and -SkipPublish would sign a folder published earlier from unknown source. Leave one out."
}

# The Windows SDK has signtool, and so has the build tools package that every build of the app restores.
function Find-SignTool {
    foreach ($folder in "${env:ProgramFiles(x86)}\Windows Kits\10\bin", "$env:USERPROFILE\.nuget\packages\microsoft.windows.sdk.buildtools") {
        $candidates = @(Get-ChildItem -Path $folder -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\' } |
            Sort-Object FullName -Descending)
        if ($candidates) { return $candidates[0].FullName }
    }
    $cmd = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    throw "signtool.exe not found. Install the Windows SDK signing tools or add signtool.exe to PATH."
}

# Checked before the publish, which takes minutes.
if (-not [string]::IsNullOrWhiteSpace($AzureSigningMetadata)) {
    if (-not (Test-Path -LiteralPath $AzureSigningMetadata)) { throw "Azure signing metadata not found: $AzureSigningMetadata" }
    $AzureSigningMetadata = (Resolve-Path -LiteralPath $AzureSigningMetadata).Path
    $azureAccount = Get-Content -LiteralPath $AzureSigningMetadata -Raw | ConvertFrom-Json
    foreach ($name in 'Endpoint', 'CodeSigningAccountName', 'CertificateProfileName') {
        if ([string]::IsNullOrWhiteSpace($azureAccount.$name)) { throw "$AzureSigningMetadata has no $name." }
    }
    if (-not (Test-Path -LiteralPath $AzureSigningLibrary)) {
        throw "$AzureSigningLibrary not found. Install it: winget install -e --id Microsoft.Azure.ArtifactSigningClientTools"
    }
    # These certificates are valid for three days. The time stamp keeps the signature valid after that.
    if (-not $PSBoundParameters.ContainsKey('TimestampUrl')) { $TimestampUrl = 'http://timestamp.acs.microsoft.com' }
}

function Invoke-Sign {
    param([Parameter(Mandatory)][string[]]$Files)

    $signtool = Find-SignTool
    $signArgs = @('sign', '/fd', 'SHA256', '/tr', $TimestampUrl, '/td', 'SHA256', '/v')
    if (-not [string]::IsNullOrWhiteSpace($AzureSigningMetadata)) {
        $signArgs += @('/dlib', $AzureSigningLibrary, '/dmdf', $AzureSigningMetadata)
    } elseif (-not [string]::IsNullOrWhiteSpace($CertificateThumbprint)) {
        $signArgs += @('/sha1', $CertificateThumbprint)
    } else {
        if (-not (Test-Path $CertificatePath)) { throw "Certificate file not found: $CertificatePath" }
        $signArgs += @('/f', $CertificatePath)
        if (-not [string]::IsNullOrWhiteSpace($CertificatePassword)) { $signArgs += @('/p', $CertificatePassword) }
    }

    foreach ($file in $Files) {
        & $signtool @signArgs $file
        if ($LASTEXITCODE -ne 0) { throw "signtool failed for $file (exit $LASTEXITCODE)." }
    }
}

function Confirm-Signature {
    param([Parameter(Mandatory)][string[]]$Files)
    foreach ($file in $Files) {
        $sig = Get-AuthenticodeSignature -FilePath $file
        Write-Host ("  {0}: {1}" -f (Split-Path $file -Leaf), $sig.Status)
        if ($sig.Status -ne 'Valid') { throw "Signature verification failed for $file (status: $($sig.Status))." }
        if (-not $sig.TimeStamperCertificate) { throw "The signature of $file has no time stamp and would end with the certificate." }
    }
}

# AgentX.App.csproj names the resource index and drops the parts of the Windows App SDK the app does not
# use. The build says nothing when that stops working: a copy installed over an older version would show
# the pages of that one, and the download would grow by 60 MB.
function Confirm-SdkFiles {
    param([Parameter(Mandatory)][string]$Folder)
    if (-not (Test-Path (Join-Path $Folder 'resources.pri'))) {
        throw "resources.pri is not in $Folder. An upgraded copy would show the pages of the version before."
    }
    $unwanted = 'AgentX.App.pri', 'onnxruntime.dll', 'DirectML.dll', 'Microsoft.Windows.AI.MachineLearning.dll'
    $found = @(Get-ChildItem -LiteralPath $Folder -Recurse -File | Where-Object { $_.Name -in $unwanted } | ForEach-Object { $_.Name })
    if ($found) { throw "$Folder has files that AgentX.App.csproj leaves out: $($found -join ', ')." }
}

# Compiles one installer and returns its path. The file an earlier run left under that name is removed
# first, so a compile that writes nothing cannot pass the old one on to be signed.
function Build-Installer {
    param([string]$Suffix, [string[]]$Defines = @())
    $path = Join-Path $outputDir "AgentX-Setup-$version-x64$Suffix.exe"
    if (Test-Path $path) { Remove-Item $path -Force }
    & $iscc @Defines $issPath | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Building $(Split-Path $path -Leaf) failed (exit $LASTEXITCODE)." }
    if (-not (Test-Path $path)) { throw "Inno Setup did not write $path." }
    return $path
}

# 1. Publish the self-contained, unpackaged WinUI app. The installer packs every file of the folder,
# and dotnet publish leaves the files of an earlier publish where they are.
if (-not $SkipPublish) {
    if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
    Write-Host "Publishing Agent-X (Release, win-x64, self-contained)..."
    & dotnet publish $appProject -c Release -r win-x64 --self-contained true `
        -p:Platform=x64 -p:WindowsPackageType=None -o $publishDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit $LASTEXITCODE)." }
} elseif (-not (Test-Path $publishDir)) {
    throw "-SkipPublish set but $publishDir does not exist."
}

# 1b. Provenance gate (AX-QA-001): prove the PUBLISHED artifact actually contains the security
# remediation. The public v2.1.1 asset was built from stale source and shipped without it; this
# check fails the build if the security types are absent from the freshly published Core DLL.
$coreDll = Join-Path $publishDir "AgentX.Core.dll"
if (-not (Test-Path $coreDll)) { throw "Provenance check: $coreDll not found - publish incomplete." }
$dllText = [IO.File]::ReadAllText($coreDll, [Text.Encoding]::GetEncoding('iso-8859-1'))
foreach ($type in @('LocalApiSecurity', 'ResolveContainedPath')) {
    if (-not $dllText.Contains($type)) {
        throw "Provenance check FAILED: '$type' absent from published AgentX.Core.dll. This build does not contain the security remediation (AX-QA-001) - do not ship it."
    }
}
$source = if ($SkipPublish) { "unknown (reused publish folder)" } else { "commit $(& git -C $projectRoot rev-parse HEAD)" }
if (-not $SkipPublish -and (& git -C $projectRoot status --porcelain)) { $source += " with uncommitted changes" }
Write-Host "Provenance OK: security types present in published Core DLL (source: $source)."

# 1c. What the Windows App SDK put in the folder.
Confirm-SdkFiles -Folder $publishDir

# 1d. Sign the application binaries before packaging (AX-QA-007).
# The executable takes the project's assembly name (AgentX.App.csproj sets no AssemblyName), and
# installer\AgentX-Setup.iss ships it as MyAppExeName; "AgentX.exe" never existed, so signing
# failed on a missing file. Fail early with a clear message if the publish layout changes again.
$appExe = Join-Path $publishDir "AgentX.App.exe"
if (-not (Test-Path $appExe)) { throw "Application executable not found: $appExe. Check the publish output." }
# The executable only starts the program, which is in these two libraries.
$appFiles = @($appExe) + @('AgentX.App.dll', 'AgentX.Core.dll' | ForEach-Object { Join-Path $publishDir $_ })
if ($signingConfigured) {
    Write-Host "`nSigning application binaries..."
    Invoke-Sign -Files $appFiles
} else {
    Write-Warning "UNSIGNED BUILD: no signing certificate provided. Authenticode signatures are required for a public release (SmartScreen/trust). Pass -AzureSigningMetadata, -CertificateThumbprint or -CertificatePath, or -RequireSign to enforce."
}

$iscc = Find-Iscc
Write-Host "Using ISCC: $iscc"

$buildSlim = $Profiles -in @('slim', 'both')
$buildOffline = $Profiles -in @('offline', 'both')
$version = [regex]::Match([IO.File]::ReadAllText($issPath), '#define MyAppVersion "([^"]+)"').Groups[1].Value
if (-not $version) { throw "Could not read MyAppVersion from $issPath." }
$installers = @()
$sumsPath = Join-Path $outputDir "SHA256SUMS.txt"
if (Test-Path $sumsPath) { Remove-Item $sumsPath -Force }

# 2a. SLIM installer (no model bundled).
if ($buildSlim) {
    Write-Host "`nBuilding SLIM installer..."
    $installers += Build-Installer
}

# 2b. OFFLINE installer (model bundled). Requires the GGUF to be present.
if ($buildOffline) {
    if (-not (Test-Path $modelFile)) {
        throw "OFFLINE build needs the model at $modelFile. Run scripts/download-model.ps1 first."
    }
    Write-Host "`nBuilding OFFLINE installer (bundling the model)..."
    $installers += Build-Installer -Suffix '-offline' -Defines '/DAgentXOffline=1'
}

# 3. Sign installers, verify every signature, and record provenance hashes (AX-QA-001 / 007).
if ($signingConfigured) {
    Write-Host "`nSigning installers..."
    Invoke-Sign -Files $installers
    Write-Host "`nVerifying Authenticode signatures..."
    Confirm-Signature -Files ($appFiles + $installers)
}

# SHA-256 sums and the source, so a published asset can be proven to match its commit.
$lines = @("# Agent-X installers - source $source",
           "# Generated by scripts/build-installers.ps1")
$lines += $installers | ForEach-Object {
    "{0}  {1}" -f (Get-FileHash $_ -Algorithm SHA256).Hash.ToLower(), (Split-Path $_ -Leaf)
}
Set-Content -Path $sumsPath -Value $lines -Encoding ascii
Write-Host "`nWrote $sumsPath"

Write-Host "`nDone. Built in installer-output\:"
Get-Item $installers | ForEach-Object { Write-Host ("  {0}  ({1:N1} MB)" -f $_.Name, ($_.Length / 1MB)) }
if ($Profiles -ne 'both') {
    Write-Warning "SHA256SUMS.txt lists the $Profiles installer only. A release that offers both needs both from one run."
}
if (-not $signingConfigured) {
    Write-Warning "Reminder: this build is UNSIGNED and must not be published. See docs/RELEASE-SIGNING.md."
}
