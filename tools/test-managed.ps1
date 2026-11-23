[CmdletBinding()]
param(
    [string]$Settings = (Join-Path $PSScriptRoot '..\.local\settings.json'),
    [ValidateSet('AppraisalEvidence','ApprovedSaleGuard','NativeExpense','ObservationComparison','PlumbingAccess','RunMemory','SaveAccess','StorageOrganizer')]
    [string[]]$Harness
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$config = Get-Content -LiteralPath $Settings -Raw | ConvertFrom-Json
$managed = Join-Path $config.GameDir 'Probably Stolen_Data\Managed'
$mono = Join-Path $config.UnityData 'MonoBleedingEdge\bin\mono.exe'
$csc = Join-Path $config.UnityData 'MonoBleedingEdge\lib\mono\msbuild\Current\bin\Roslyn\csc.exe'
$build = Join-Path $root 'build\harnesses'
New-Item -ItemType Directory -Path $build -Force | Out-Null

# Explicit source lists: a harness compiles only the implementation it exercises.
$sources = [ordered]@{
    AppraisalEvidence = @('AppraisalEvidence.cs')
    ApprovedSaleGuard = @('ApprovedSaleGuard.cs')
    NativeExpense = @('NativeExpenseObserver.cs')
    ObservationComparison = @('ObservationComparison.cs')
    PlumbingAccess = @('PlumbingAccess.cs', 'OperationBoundary.cs')
    RunMemory = @('RunMemory.cs')
    SaveAccess = @('SaveAccess.cs', 'OperationBoundary.cs')
    StorageOrganizer = @('StorageOrganizer.cs', 'OperationBoundary.cs')
}
if (-not $Harness) { $Harness = @($sources.Keys) }

foreach ($name in $Harness) {
    $references = @('mscorlib.dll', 'System.dll', 'System.Core.dll')
    if ($name -ne 'AppraisalEvidence') { $references += @('netstandard.dll', 'Newtonsoft.Json.dll') }
    $output = Join-Path $build ($name + 'Harness.exe')
    $compilerArgs = @('-nologo', '-nostdlib+', '-target:exe', ('-out:' + $output))
    $compilerArgs += @($references | ForEach-Object { '-reference:' + (Join-Path $managed $_) })
    $compilerArgs += @($sources[$name] | ForEach-Object { Join-Path $root ('src\' + $_) })
    $compilerArgs += Join-Path $root ('tests\' + $name + 'Harness.cs')
    & $mono $csc @compilerArgs
    if ($LASTEXITCODE -ne 0) { throw "$name harness compilation failed ($LASTEXITCODE)" }
    $previousMonoPath = $env:MONO_PATH
    try {
        if ($name -ne 'AppraisalEvidence') { $env:MONO_PATH = $managed }
        & $mono $output
        if ($LASTEXITCODE -ne 0) { throw "$name harness failed ($LASTEXITCODE)" }
    }
    finally { $env:MONO_PATH = $previousMonoPath }
}
