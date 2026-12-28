# Records the running game and opens a page with flame graphs of CPU, RAM, GPU and VRAM. See docs/flame-graphs.md.
param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Arguments)
$ErrorActionPreference = 'Stop'
$flameDotnet = if ($env:DOTNET_HOST_PATH) { $env:DOTNET_HOST_PATH } else { 'dotnet' }
& $flameDotnet run -c Release --project (Join-Path $PSScriptRoot 'tools/FlameGraphs') -- @Arguments
exit $LASTEXITCODE
