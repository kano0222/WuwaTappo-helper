param([switch]$Show, [switch]$Alert, [switch]$Harvest, [switch]$Logs, [switch]$Statistics, [switch]$Settings)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$output = Join-Path $root 'build\full-panel-preview'
[void][IO.Directory]::CreateDirectory($output)
$exe = Join-Path $output 'FullPanelPreview.exe'
$imageName = 'full-panel'
$previewArgs = @()
if ($Alert) {
    $imageName += '-alert'
    $previewArgs += '--alert'
}
if ($Harvest) {
    $imageName += '-harvest'
    $previewArgs += '--harvest'
}
if ($Logs) {
    $imageName += '-logs'
    $previewArgs += '--logs'
}
if ($Statistics) {
    $imageName += '-statistics'
    $previewArgs += '--statistics'
}
if ($Settings) {
    $imageName += '-settings'
    $previewArgs += '--settings'
}
$png = Join-Path $output ($imageName + '.png')

$references = @('System.Xml.dll', 'System.Xaml.dll', 'WPF\WindowsBase.dll',
    'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll') | ForEach-Object {
    '/reference:' + (Join-Path $framework $_)
}
& $compiler /nologo /codepage:65001 /platform:x64 ("/out:$exe") @references (Join-Path $PSScriptRoot 'Preview.cs')
if ($LASTEXITCODE -ne 0) { throw 'Could not compile the WPF preview.' }

& $exe $root $png @previewArgs
if ($LASTEXITCODE -ne 0) { throw 'Could not render the WPF preview.' }
Write-Output $png

if ($Show) {
    & $exe $root --show @previewArgs
    if ($LASTEXITCODE -ne 0) { throw 'Could not open the WPF preview.' }
}
