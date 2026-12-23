[CmdletBinding()]
param([Parameter(Mandatory)][string]$SptRoot)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $SptRoot).Path
$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'RuntimeDependencies.json') -Raw | ConvertFrom-Json
foreach ($reference in $manifest.externalBuildReferences.PSObject.Properties.Name) {
    if (!(Test-Path -LiteralPath (Join-Path $root $reference) -PathType Leaf)) {
        throw "Missing build reference at $reference"
    }
}
dotnet build (Join-Path $PSScriptRoot 'WeatherAuthority.slnx') -c Release "-p:SptRoot=$root" -p:DebugType=None -p:DebugSymbols=false --nologo
exit $LASTEXITCODE
