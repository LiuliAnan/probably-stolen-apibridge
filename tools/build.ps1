param(
    [string]$Settings = (Join-Path $PSScriptRoot '..\.local\settings.json'),
    [switch]$VerifyUiDiscovery
)
$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$config = Get-Content -LiteralPath $Settings -Raw | ConvertFrom-Json
$managed = Join-Path $config.GameDir 'Probably Stolen_Data\Managed'
$gameAssembly = Join-Path $managed 'Assembly-CSharp.dll'
$hash = (Get-FileHash -LiteralPath $gameAssembly).Hash
if ($hash -ne $config.GameAssemblySHA256) { throw '游戏程序集变化，需要先重新核对入口。' }
$mono = Join-Path $config.UnityData 'MonoBleedingEdge\bin\mono.exe'
$csc = Join-Path $config.UnityData 'MonoBleedingEdge\lib\mono\msbuild\Current\bin\Roslyn\csc.exe'
$build = Join-Path $projectRoot 'build'
$package = Join-Path $projectRoot 'dist\APIbridge'
New-Item -ItemType Directory -Path $build,$package -Force | Out-Null
$references = @('mscorlib.dll','netstandard.dll','System.dll','System.Core.dll','Assembly-CSharp.dll','Newtonsoft.Json.dll','Unity.TextMeshPro.dll','Febucci.TextAnimator.Runtime.dll','QFSW.QC.dll','0Harmony.dll') | ForEach-Object {Join-Path $managed $_}
$references += @(Get-ChildItem -LiteralPath $managed -Filter 'UnityEngine*.dll' | ForEach-Object {$_.FullName})
$arguments = @('-nologo','-target:library','-langversion:latest','-nostdlib+','-optimize+','-deterministic+',('-out:' + (Join-Path $build 'APIbridge.dll')))
if ($VerifyUiDiscovery) { $arguments += '-define:APIBRIDGE_VERIFY_UI_DISCOVERY' }
$arguments += @($references | ForEach-Object {'-reference:' + $_})
$arguments += @(Get-ChildItem -LiteralPath (Join-Path $projectRoot 'src') -Recurse -Filter '*.cs' | ForEach-Object {$_.FullName})
& $mono $csc @arguments
if ($LASTEXITCODE -ne 0) {throw ('编译失败：' + $LASTEXITCODE)}
Copy-Item -LiteralPath (Join-Path $build 'APIbridge.dll') -Destination $package -Force
# Preserve the validated manifest bytes even when Git supplies LF source text.
$manifestText = [IO.File]::ReadAllText((Join-Path $projectRoot 'manifest.xml'))
$manifestText = $manifestText.Replace("`r`n", "`n").Replace("`r", "`n").Replace("`n", "`r`n")
[IO.File]::WriteAllText((Join-Path $package 'manifest.xml'), $manifestText, [Text.UTF8Encoding]::new($false))
if (@(Get-ChildItem -LiteralPath $package -File).Count -ne 2) {throw '运行目录出现额外文件，需核对。'}
@{generated_at=(Get-Date -Format o);game_sha256=$hash;dll_sha256=(Get-FileHash -LiteralPath (Join-Path $package 'APIbridge.dll')).Hash;manifest_sha256=(Get-FileHash -LiteralPath (Join-Path $package 'manifest.xml')).Hash;scan='not_run';runtime='not_run';verify_ui_discovery=[bool]$VerifyUiDiscovery} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $build 'build-record.json') -Encoding utf8
Write-Output $package
