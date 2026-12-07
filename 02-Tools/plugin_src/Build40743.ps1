param(
    [string]$GameDir = $env:EFT_40743_DIR,
    [string]$RefsDir = '',
    [string]$DotnetExe = 'dotnet'
)

$ErrorActionPreference = 'Stop'
$scriptRoot = $PSScriptRoot
$outDir = Join-Path $scriptRoot 'out'
New-Item -ItemType Directory -Path $outDir -Force | Out-Null
$outDll = Join-Path $outDir 'KuroDualRig.dll'

$refFiles = @()
if ($RefsDir -and (Test-Path -LiteralPath $RefsDir)) {
    $refFiles = Get-ChildItem -LiteralPath $RefsDir -File -Filter '*.dll' | ForEach-Object { $_.FullName }
} elseif (Test-Path -LiteralPath (Join-Path $scriptRoot 'refs')) {
    $refFiles = Get-ChildItem -LiteralPath (Join-Path $scriptRoot 'refs') -File -Filter '*.dll' | ForEach-Object { $_.FullName }
} elseif ($GameDir -and (Test-Path -LiteralPath $GameDir)) {
    $managed = Join-Path $GameDir 'EscapeFromTarkov_Data\Managed'
    $bepCore = Join-Path $GameDir 'BepInEx\core'
    $needed = @(
        'netstandard.dll', 'mscorlib.dll', 'System.dll', 'System.Core.dll',
        'Assembly-CSharp.dll', 'Comfort.dll', 'UnityEngine.dll', 'UnityEngine.CoreModule.dll',
        'UnityEngine.IMGUIModule.dll', 'UnityEngine.InputLegacyModule.dll',
        'UnityEngine.TextRenderingModule.dll', 'UnityEngine.AssetBundleModule.dll',
        'Newtonsoft.Json.dll'
    )
    foreach ($n in $needed) {
        $p = Join-Path $managed $n
        if (Test-Path -LiteralPath $p) { $refFiles += $p }
    }
    foreach ($n in @('BepInEx.dll', '0Harmony.dll')) {
        $p = Join-Path $bepCore $n
        if (Test-Path -LiteralPath $p) { $refFiles += $p }
    }
} else {
    throw 'Please pass -GameDir <EFT_40743_Root> (or set $env:EFT_40743_DIR) or provide a local .\refs\ directory.'
}

$compilerArgs = [System.Collections.Generic.List[string]]::new()
$compilerArgs.Add('/nologo')
$compilerArgs.Add('/nostdlib+')
$compilerArgs.Add('/noconfig')
$compilerArgs.Add('/target:library')
$compilerArgs.Add('/langversion:latest')
$compilerArgs.Add('/optimize+')
$compilerArgs.Add("/out:$outDll")
foreach ($r in $refFiles) {
    $compilerArgs.Add("/r:$r")
}
$sources = Get-ChildItem -LiteralPath $scriptRoot -File -Filter '*.cs' | Sort-Object Name
foreach ($s in $sources) { $compilerArgs.Add($s.FullName) }

& $DotnetExe build --version | Out-Null
$sdkBase = (& $DotnetExe --list-sdks | Select-Object -Last 1)
if (-not $sdkBase) { throw 'No .NET SDK found via dotnet --list-sdks' }
$ver = ($sdkBase -split '\s+')[0]
$sdkDir = ($sdkBase -split '\[', 2)[1].TrimEnd(']')
$csc = Join-Path $sdkDir "$ver\Roslyn\bincore\csc.dll"
if (-not (Test-Path -LiteralPath $csc)) { throw "Missing Roslyn csc.dll at $csc" }

& $DotnetExe $csc @compilerArgs
if ($LASTEXITCODE -ne 0) { throw "csc failed with $LASTEXITCODE" }
Write-Host "Built $outDll ($((Get-Item $outDll).Length) bytes)"
