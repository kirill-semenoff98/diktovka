[CmdletBinding()]
param([switch]$Tests,[switch]$DesktopTests,[switch]$Device)
$ErrorActionPreference='Stop'
$cc=Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
$app=Join-Path $PSScriptRoot 'dist'
$null=New-Item -ItemType Directory -Force -Path $app
$source=Get-ChildItem (Join-Path $PSScriptRoot 'source') -Filter '*.cs' | ForEach-Object FullName
$opt=@('/nologo','/warnaserror+','/platform:x64','/codepage:65001','/optimize+',"/r:$cc\WPF\UIAutomationClient.dll","/r:$cc\WPF\UIAutomationTypes.dll","/r:$cc\WPF\WindowsBase.dll",'/r:System.Security.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll')
& "$cc\csc.exe" @opt /target:winexe "/win32icon:$PSScriptRoot\qa\mic.ico" "/out:$app\Диктовка.exe" $source
if($LASTEXITCODE -ne 0){throw 'Widget build failed'}
if(!($Tests -or $DesktopTests -or $Device)){return}
$testRoot=Join-Path $PSScriptRoot ('test-output\'+[Guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Force -Path $testRoot
$checks=Get-ChildItem (Join-Path $PSScriptRoot 'qa') -Filter '*.cs' | ForEach-Object FullName
function Invoke-DictationTest([string]$Entry,[string[]]$Params=@()){
    $exe="$testRoot\$Entry.exe"
    if(!(Test-Path -LiteralPath $exe)){
        & "$cc\csc.exe" @opt /target:exe "/main:$Entry" "/out:$exe" $source $checks
        if($LASTEXITCODE -ne 0){throw "Failed to compile $Entry"}
    }
    & $exe @Params
    if($LASTEXITCODE -ne 0){throw "Test failed in $Entry $Params"}
}
Push-Location -LiteralPath $testRoot
try {
    if($Device){Invoke-DictationTest Check device}else{Invoke-DictationTest Check}
    Invoke-DictationTest Check reload
    Invoke-DictationTest HistoryCheck
    Invoke-DictationTest ContextCheck
    if($DesktopTests){
        Invoke-DictationTest ClipboardCheck
        Invoke-DictationTest InputCheck
        Invoke-DictationTest ContextCheck fixture
        Invoke-DictationTest LayerCheck
    }
} finally { Pop-Location }
