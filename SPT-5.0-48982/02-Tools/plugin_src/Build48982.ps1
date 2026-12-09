param(
    [string]$GameDir = $env:EFT_48982_DIR,
    [string]$DotnetExe = 'dotnet'
)

$ErrorActionPreference = 'Stop'
if (-not $GameDir -or -not (Test-Path -LiteralPath $GameDir)) {
    throw 'Please pass -GameDir <EFT_48982_Root> (or set $env:EFT_48982_DIR).'
}

$scriptRoot = $PSScriptRoot
$outDir = Join-Path $scriptRoot 'out'
New-Item -ItemType Directory -Path $outDir -Force | Out-Null
$outDll = Join-Path $outDir 'KuroDualRig.dll'

$refDirs = @(
    (Join-Path $GameDir 'BepInEx\core'),
    (Join-Path $GameDir 'BepInEx\interop'),
    (Join-Path $GameDir 'BepInEx\plugins\sptushonka'),
    (Join-Path $GameDir 'BepInEx\unity-libs')
)

$refMap = @{}
foreach ($dir in $refDirs) {
    if (-not (Test-Path -LiteralPath $dir)) { continue }
    foreach ($f in Get-ChildItem -LiteralPath $dir -File -Filter '*.dll') {
        if (-not $refMap.ContainsKey($f.Name)) {
            $refMap[$f.Name] = $f.FullName
        }
    }
}

$wantedNames = @(
    '0Harmony.dll',
    'BepInEx.Core.dll',
    'BepInEx.Unity.IL2CPP.dll',
    'Il2CppInterop.Common.dll',
    'Il2CppInterop.Runtime.dll',
    'Assembly-CSharp.dll',
    'Sirenix.Serialization.dll',
    'Diz.Binding.dll',
    'Il2Cppmscorlib.dll',
    'Il2CppSystem.dll',
    'Il2CppSystem.Core.dll',
    'UnityEngine.dll',
    'UnityEngine.CoreModule.dll',
    'UnityEngine.AnimationModule.dll',
    'UnityEngine.IMGUIModule.dll',
    'UnityEngine.InputLegacyModule.dll',
    'UnityEngine.TextRenderingModule.dll',
    'UnityEngine.UI.dll',
    'UnityEngine.UIModule.dll'
)

$sdkBase = (& $DotnetExe --list-sdks | Select-Object -Last 1)
if (-not $sdkBase) { throw 'No .NET SDK found via dotnet --list-sdks' }
$ver = ($sdkBase -split '\s+')[0]
$sdkRoot = ($sdkBase -split '\[', 2)[1].TrimEnd(']')
$dotnetRoot = Split-Path -Parent $sdkRoot
$refPack = Get-ChildItem -LiteralPath (Join-Path $dotnetRoot 'packs\Microsoft.NETCore.App.Ref') -Directory |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
$framework = Join-Path $refPack.FullName 'ref\net10.0'
if (-not (Test-Path -LiteralPath $framework)) {
    $framework = Get-ChildItem -LiteralPath (Join-Path $refPack.FullName 'ref') -Directory | Select-Object -First 1 -ExpandProperty FullName
}
$csc = Join-Path $sdkRoot "$ver\Roslyn\bincore\csc.dll"
if (-not (Test-Path -LiteralPath $csc)) { throw "Missing Roslyn csc.dll at $csc" }

$compilerRefs = [System.Collections.Generic.List[string]]::new()
foreach ($f in Get-ChildItem -LiteralPath $framework -File -Filter '*.dll') {
    $compilerRefs.Add('/r:' + $f.FullName)
}
foreach ($name in $wantedNames) {
    $p = $refMap[$name]
    if (-not $p) { throw "Missing reference DLL: $name" }
    $compilerRefs.Add('/r:' + $p)
}

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'

$sources = Get-ChildItem -LiteralPath $scriptRoot -File -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName }
& $DotnetExe $csc /nologo /target:library /optimize+ /deterministic "/out:$outDll" @compilerRefs @sources
if ($LASTEXITCODE -ne 0) { throw "Roslyn failed with exit code $LASTEXITCODE." }

$cecilDll = $refMap['Mono.Cecil.dll']
if ($cecilDll -and (Test-Path -LiteralPath $cecilDll)) {
    $null = [Reflection.Assembly]::LoadFrom($cecilDll)
    $resolver = [Mono.Cecil.DefaultAssemblyResolver]::new()
    $resolver.AddSearchDirectory($framework)
    foreach ($dir in $refDirs) {
        if (Test-Path -LiteralPath $dir) { $resolver.AddSearchDirectory($dir) }
    }
    $reader = [Mono.Cecil.ReaderParameters]::new()
    $reader.AssemblyResolver = $resolver
    $assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($outDll, $reader)
    $unresolved = [System.Collections.Generic.List[string]]::new()
    $checked = 0
    try {
        foreach ($reference in @($assembly.MainModule.GetTypeReferences()) + @($assembly.MainModule.GetMemberReferences())) {
            $checked++
            try {
                if ($null -eq $reference.Resolve()) { $unresolved.Add($reference.FullName) }
            }
            catch { $unresolved.Add("$($reference.FullName): $($_.Exception.Message)") }
        }
    }
    finally {
        $assembly.Dispose()
        $resolver.Dispose()
    }
    if ($unresolved.Count -ne 0) { throw ("Unresolved Cecil references:`n" + ($unresolved -join "`n")) }
    Write-Output "Cecil: $checked references, 0 unresolved."
}

Write-Host "Built $outDll ($((Get-Item $outDll).Length) bytes)"
