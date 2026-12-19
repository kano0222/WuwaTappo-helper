param([ValidateSet('All','Worker','Panel','Platform','Bridge','Discovery','Boost','Claim','Pair','State')][string]$Suite='All')
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
if ($Suite -in @('All','Worker','Panel','Platform')) {
    & (Join-Path $PSScriptRoot 'Build.ps1') -Test -TestSuite $Suite
}
$bridges=switch ($Suite) {
    { $_ -in @('All','Bridge') } { 'discovery','boost','claim','pair','state' }
    { $_ -in @('Discovery','Boost','Claim','Pair','State') } { $_.ToLowerInvariant() }
}
foreach ($bridge in $bridges) {
    Write-Output "[bridge] $bridge"
    $scriptPath=Join-Path $root "tests/$bridge.cjs"
    & (Join-Path $PSScriptRoot 'RunTestProcess.ps1') -Executable (Get-Command node.exe).Source -Arguments ('"'+$scriptPath+'"') -Suite $bridge
}
