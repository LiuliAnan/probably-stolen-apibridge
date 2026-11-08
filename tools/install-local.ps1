param([string]$Settings = (Join-Path $PSScriptRoot '..\.local\settings.json'))
$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$config = Get-Content -LiteralPath $Settings -Raw | ConvertFrom-Json
$gameExe = Join-Path $config.GameDir 'Probably Stolen.exe'
if (Get-Process | Where-Object { $_.Path -eq $gameExe }) { throw '请先正常退出游戏，再安装当前构建。' }
if ((Get-FileHash -LiteralPath (Join-Path $config.GameDir 'Probably Stolen_Data\Managed\Assembly-CSharp.dll')).Hash -ne $config.GameAssemblySHA256) { throw '游戏程序集变化，请重新核对入口后构建。' }
$package = Join-Path $projectRoot 'dist\APIbridge'
$record = Get-Content -LiteralPath (Join-Path $projectRoot 'build\build-record.json') -Raw | ConvertFrom-Json
if ((Get-FileHash -LiteralPath (Join-Path $package 'APIbridge.dll')).Hash -ne $record.dll_sha256) { throw 'DLL与构建记录不符。' }
if ((Get-FileHash -LiteralPath (Join-Path $package 'manifest.xml')).Hash -ne $record.manifest_sha256) { throw '清单与构建记录不符。' }
$target = Join-Path $config.GameDir 'Mods\APIbridge'
if (Test-Path -LiteralPath $target) {
    $extra = @(Get-ChildItem -LiteralPath $target | Where-Object { $_.Name -notin @('APIbridge.dll','manifest.xml') })
    if ($extra.Count -gt 0) { throw '目标运行目录含额外文件，请先人工核对；未覆盖安装。' }
    $backup = Join-Path $projectRoot ('.local\install-backup-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
    New-Item -ItemType Directory -Path $backup | Out-Null
    Get-ChildItem -LiteralPath $target -File | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $backup }
}
New-Item -ItemType Directory -Path $target -Force | Out-Null
foreach ($name in @('APIbridge.dll','manifest.xml')) { Copy-Item -LiteralPath (Join-Path $package $name) -Destination $target -Force }
Write-Output $target
