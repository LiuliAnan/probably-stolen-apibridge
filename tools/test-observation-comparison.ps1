param([string]$Settings = (Join-Path $PSScriptRoot '..\.local\settings.json'))
# Compatibility entry point for existing validation reports.
& (Join-Path $PSScriptRoot 'test-managed.ps1') -Settings $Settings -Harness ObservationComparison
