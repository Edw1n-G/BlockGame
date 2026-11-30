param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Arguments)
$ErrorActionPreference = 'Stop'
$benchDotnet = if ($env:DOTNET_HOST_PATH) { $env:DOTNET_HOST_PATH } else { 'dotnet' }
& $benchDotnet run -c Release --project (Join-Path $PSScriptRoot 'EdwinCraft.Benchmarks') -- @Arguments
exit $LASTEXITCODE
