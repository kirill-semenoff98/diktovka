[CmdletBinding()]
param(
    [switch]$Cuda,
    [string]$Destination = (Join-Path $PSScriptRoot 'dist'),
    [string]$Cache = (Join-Path $PSScriptRoot '.cache')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$null = New-Item -ItemType Directory -Force -Path $Cache,$Destination
$Cache = (Resolve-Path -LiteralPath $Cache).Path
$Destination = (Resolve-Path -LiteralPath $Destination).Path

function Get-VerifiedFile([string]$Name,[string]$Url,[string]$Hash) {
    $file = Join-Path $Cache $Name
    if (!(Test-Path -LiteralPath $file)) {
        $partial = $file + '.' + [Guid]::NewGuid().ToString('N') + '.part'
        Write-Host "Downloading $Url"
        try {
            & curl.exe --fail --location --retry 3 --proto '=https' --output $partial $Url
            if ($LASTEXITCODE -ne 0) { throw "Download failed for $Name" }
            if ((Get-FileHash -LiteralPath $partial -Algorithm SHA256).Hash -ne $Hash) { throw "SHA256 mismatch for $Name" }
            Move-Item -LiteralPath $partial -Destination $file
        } finally {
            if (Test-Path -LiteralPath $partial) { Remove-Item -LiteralPath $partial }
        }
    } elseif ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $Hash) {
        throw "SHA256 mismatch for $file"
    }
    return $file
}
function Install-DictationEngine([string]$Folder,[string]$Name,[string]$Hash) {
    $url = 'https://github.com/ggml-org/whisper.cpp/releases/download/b5907/' + $Name
    $archive = Get-VerifiedFile $Name $url $Hash
    $out = Join-Path $Destination $Folder
    $null = New-Item -ItemType Directory -Path $out -Force
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        foreach ($entry in $zip.Entries) {
            if ($entry.FullName -match '^Release/(whisper-cli\.exe|(?:whisper|ggml[-a-z0-9]*|cublas(?:Lt)?64_12|cudart64_12)\.dll)$') {
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,(Join-Path $out $entry.Name),$true)
            }
        }
    } finally { $zip.Dispose() }
    Write-Host "Verified and installed $Folder"
}
$model = 'ggml-large-v3-turbo-q8_0.bin'
$hash = '317eb69c11673c9de1e1f0d459b253999804ec71ac4c23c17ecf5fbe24e259a1'
$models = Join-Path $Destination 'models'
$null = New-Item -ItemType Directory -Force -Path $models
$target = Join-Path $models $model
if (!(Test-Path -LiteralPath $target)) {
    $data = Get-VerifiedFile $model "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/$model" $hash
    Copy-Item -LiteralPath $data -Destination $target
}
if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne $hash) { throw "Unexpected model in $models" }
Install-DictationEngine 'cpu' 'whisper-bin-x64.zip' 'ecca07b277d943e9b9f4712856a144b857271a6b333104e511e1988e80db582b'
if ($Cuda) {
    Install-DictationEngine 'cuda' 'whisper-bin-win-cuda-12.4.0-x64.zip' '34f872ce724ca1ff0a4afca481853e5ee74250f8cb22153e499f953562846039'
}
