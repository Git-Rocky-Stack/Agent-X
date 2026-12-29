<#
.SYNOPSIS
    Downloads the default GGUF model for Agent-X built-in local LLM.

.DESCRIPTION
    Downloads Llama 3.2 3B Instruct (Q4_K_M quantization, ~2 GB) from
    HuggingFace. Downloads to BOTH:
      1. The project's models/ directory (for bundling in the installer)
      2. %LOCALAPPDATA%\AgentX\Models\ (for local development/testing)

    The file name and URL are read from the app's own constants
    (DefaultModelFileName / DefaultDownloadUrl in src/AgentX.Core/AI/BuiltInModelBootstrap.cs),
    so the OFFLINE installer bundles the same build the app downloads on first run.

    A download goes to a file ending in .partial and gets its real name only when it is complete:
    as long as the server announced, a GGUF file, not below the size the app accepts for the
    model, and with the SHA-256 the app expects (MinimumValidBytes and Sha256 in
    BuiltInModelCatalog.cs). A run that fails or is stopped leaves no file that the installer
    would bundle or the app would load. A model that is there already is checked the same way.

.EXAMPLE
    .\download-model.ps1
    .\download-model.ps1 -SkipLocal
#>

param(
    # Empty = use BuiltInModelBootstrap.DefaultModelFileName. Override only for testing.
    [string]$ModelFileName,

    # Empty = use BuiltInModelBootstrap.DefaultDownloadUrl. Override only for testing.
    [string]$ModelUrl,

    [switch]$SkipLocal
)

$ErrorActionPreference = "Stop"
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectRoot = Split-Path -Parent $scriptDir

# Single source of truth: the constants the app itself downloads with.
$bootstrapSource = Join-Path $projectRoot "src\AgentX.Core\AI\BuiltInModelBootstrap.cs"
function Get-BootstrapConstant([string]$Name) {
    $text = [IO.File]::ReadAllText($bootstrapSource)
    $match = [regex]::Match($text, "const\s+string\s+$Name\s*=\s*""([^""]+)""")
    if (-not $match.Success) { throw "Could not read $Name from $bootstrapSource." }
    return $match.Groups[1].Value
}
if ([string]::IsNullOrWhiteSpace($ModelFileName)) { $ModelFileName = Get-BootstrapConstant 'DefaultModelFileName' }
if ([string]::IsNullOrWhiteSpace($ModelUrl)) { $ModelUrl = Get-BootstrapConstant 'DefaultDownloadUrl' }

# The smallest size the app accepts for a model; 0 for a file its catalog does not know.
function Get-MinimumBytes([string]$FileName) {
    $text = [IO.File]::ReadAllText((Join-Path $projectRoot "src\AgentX.Core\AI\BuiltInModelCatalog.cs"))
    $entry = [regex]::Match($text, "FileName: ""$([regex]::Escape($FileName))""[\s\S]*?MinimumValidBytes: ([\d_]+)L")
    if (-not $entry.Success) { return [long]0 }
    return [long]($entry.Groups[1].Value -replace '_', '')
}
$minimumBytes = Get-MinimumBytes $ModelFileName

# The SHA-256 the app expects of a model; nothing for a file its catalog does not know.
function Get-ExpectedHash([string]$FileName) {
    $text = [IO.File]::ReadAllText((Join-Path $projectRoot "src\AgentX.Core\AI\BuiltInModelCatalog.cs"))
    $entry = [regex]::Match($text, "FileName: ""$([regex]::Escape($FileName))""[\s\S]*?Sha256: ""([0-9a-f]{64})""")
    return $entry.Groups[1].Value
}
$expectedHash = Get-ExpectedHash $ModelFileName

# Says what is wrong with a model file, or nothing when it can be used.
function Get-ModelFault([string]$Path) {
    $stream = [IO.File]::OpenRead($Path)
    try {
        $magic = New-Object byte[] 4
        [void]$stream.Read($magic, 0, 4)
        if ([Text.Encoding]::ASCII.GetString($magic) -ne 'GGUF') { return "it is not a GGUF model" }
        if ($stream.Length -lt $minimumBytes) { return "it has $($stream.Length) bytes and the app expects at least $minimumBytes" }
    }
    finally { $stream.Dispose() }
    if ($expectedHash -and (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $expectedHash) {
        return "its SHA-256 is not $expectedHash"
    }
}

# Downloads to $Path, which must be a name nothing else reads. Reading in pieces keeps Ctrl+C working.
function Save-Url([string]$Url, [string]$Path) {
    Add-Type -AssemblyName System.Net.Http
    $client = New-Object System.Net.Http.HttpClient
    try {
        $response = $client.GetAsync($Url, [System.Net.Http.HttpCompletionOption]::ResponseHeadersRead).GetAwaiter().GetResult()
        [void]$response.EnsureSuccessStatusCode()
        $announced = $response.Content.Headers.ContentLength
        $source = $response.Content.ReadAsStreamAsync().GetAwaiter().GetResult()
        $target = [IO.File]::Create($Path)
        try {
            $buffer = New-Object byte[] 1MB
            $received = [long]0
            $shown = -1
            while (($count = $source.Read($buffer, 0, $buffer.Length)) -gt 0) {
                $target.Write($buffer, 0, $count)
                $received += $count
                $percent = if ($announced) { [int][math]::Floor(100 * $received / $announced) } else { 0 }
                if ($percent -ne $shown) {
                    Write-Progress -Activity "Downloading $ModelFileName" -Status "$([math]::Round($received / 1MB)) MB" -PercentComplete $percent
                    $shown = $percent
                }
            }
        }
        finally { $target.Dispose() }
        Write-Progress -Activity "Downloading $ModelFileName" -Completed

        # Windows PowerShell reports a connection that closed early as a normal end of the file.
        if ($announced -and $received -ne $announced) { throw "The connection ended after $received of $announced bytes." }
    }
    finally { $client.Dispose() }
}

# Copies a checked model to where the app loads it from, under its real name only once it is whole.
function Copy-ModelToApp {
    New-Item -ItemType Directory -Path $localModelsDir -Force | Out-Null
    try {
        Copy-Item -LiteralPath $buildDestPath -Destination "$localDestPath.partial" -Force
        Move-Item -LiteralPath "$localDestPath.partial" -Destination $localDestPath -Force
    }
    finally { Remove-Item -LiteralPath "$localDestPath.partial" -Force -ErrorAction SilentlyContinue }
    Write-Host "  Copied to: $localDestPath"
}

# Primary destination: project models/ directory (for installer bundling)
$buildModelsDir = Join-Path $projectRoot "models"
$buildDestPath = Join-Path $buildModelsDir $ModelFileName

# Secondary destination: local app data (for dev/testing)
$localModelsDir = Join-Path $env:LOCALAPPDATA "AgentX\Models"
$localDestPath = Join-Path $localModelsDir $ModelFileName

# A usable model is only fetched again when asked for; a damaged one always is.
if (Test-Path -LiteralPath $buildDestPath) {
    $fault = Get-ModelFault $buildDestPath
    if ($fault) {
        Write-Host "The model at $buildDestPath cannot be used: $fault. Downloading it again."
        Remove-Item -LiteralPath $buildDestPath -Force
    } else {
        $fileSizeMB = [math]::Round((Get-Item -LiteralPath $buildDestPath).Length / 1MB, 1)
        Write-Host "Model already exists at: $buildDestPath ($fileSizeMB MB)"
        $response = Read-Host "Re-download? (y/N)"
        if ($response -ne "y") {
            if (-not $SkipLocal -and -not (Test-Path -LiteralPath $localDestPath)) { Copy-ModelToApp }
            exit 0
        }
    }
}

New-Item -ItemType Directory -Path $buildModelsDir -Force | Out-Null

Write-Host ""
Write-Host "Agent-X Local LLM Model Download"
Write-Host "================================="
Write-Host "Model:        $ModelFileName"
Write-Host "Source:        $ModelUrl"
Write-Host "Build dest:   $buildDestPath"
if (-not $SkipLocal) {
    Write-Host "Local dest:   $localDestPath"
}
Write-Host ""
Write-Host "This will download approximately 2 GB. Ensure you have sufficient disk space."
Write-Host ""

Write-Host "Downloading..."
$stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
$partialPath = "$buildDestPath.partial"
try {
    Save-Url $ModelUrl $partialPath
    $fault = Get-ModelFault $partialPath
    if ($fault) { throw "The downloaded file cannot be used: $fault." }
    Move-Item -LiteralPath $partialPath -Destination $buildDestPath -Force
}
finally { Remove-Item -LiteralPath $partialPath -Force -ErrorAction SilentlyContinue }
$stopwatch.Stop()

$fileSizeMB = [math]::Round((Get-Item -LiteralPath $buildDestPath).Length / 1MB, 1)
$sha256 = (Get-FileHash -LiteralPath $buildDestPath -Algorithm SHA256).Hash.ToLower()

Write-Host ""
Write-Host "Download complete!"
Write-Host "  File:     $buildDestPath"
Write-Host "  Size:     $fileSizeMB MB"
Write-Host "  SHA-256:  $sha256"
Write-Host "  Time:     $($stopwatch.Elapsed.ToString('mm\:ss'))"

if (-not $SkipLocal) { Copy-ModelToApp }

Write-Host ""
Write-Host "The model is ready for installer bundling and local development."
