[CmdletBinding()]
param([string]$OutDir=(Join-Path $PSScriptRoot 'dist\packages'))
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$null=New-Item -ItemType Directory -Force -Path $OutDir
$OutDir=(Resolve-Path -LiteralPath $OutDir).Path
Push-Location $PSScriptRoot
try {
    $exe=Get-Item -LiteralPath 'dist\Диктовка.exe'
    $version=([version]$exe.VersionInfo.FileVersion).ToString(3)
    $prefix="Diktovka-$version-win-x64"
    $base=@('dist\Диктовка.exe','LICENSE','THIRD_PARTY.md','docs\Guide.txt','docs\Guide.en.txt','docs\Whisper-LICENSE.txt','docs\whisper.cpp-LICENSE.txt','install-engine.ps1')
    $cpu=Get-ChildItem -LiteralPath 'dist\cpu' -File | Where-Object Name -Match '^(?:whisper-cli\.exe|(?:whisper|ggml[-a-z0-9]*)\.dll)$'
    if($cpu.Count -ne 13){throw 'Run install-engine.ps1 first'}
    $model='dist\models\ggml-large-v3-turbo-q8_0.bin'
    if((Get-FileHash $model).Hash -ne '317eb69c11673c9de1e1f0d459b253999804ec71ac4c23c17ecf5fbe24e259a1'){throw 'Unexpected model'}
    $sums=foreach($type in 'update','portable'){
        $zipName="$prefix-$type.zip"
        $path=Join-Path $OutDir $zipName
        $zip=[IO.Compression.ZipFile]::Open($path,[IO.Compression.ZipArchiveMode]::Create)
        try{
            $files=@($base)
            if($type -eq 'portable'){$files+=$model; $files+=@($cpu | ForEach-Object {"dist\cpu\$($_.Name)"})}
            foreach($file in $files){
                $name=($file -replace '^dist\\','').Replace('\','/')
                $null=[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,(Resolve-Path -LiteralPath $file).Path,$name,[IO.Compression.CompressionLevel]::Fastest)
            }
        }finally{$zip.Dispose()}
        (Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant()+'  '+$zipName
    }
    $sums | Set-Content -Encoding ascii -LiteralPath (Join-Path $OutDir 'SHA256SUMS.txt')
    $sums
} finally {Pop-Location}
