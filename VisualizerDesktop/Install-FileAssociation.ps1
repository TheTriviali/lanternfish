param(
    [string] $Executable = (Join-Path $PSScriptRoot 'bin\Release\net10.0-windows\win-x64\publish\Lanternfish.VisualizerPreview.exe')
)

$exe = (Resolve-Path -LiteralPath $Executable -ErrorAction Stop).Path
$progId = 'Lanternfish.VisualizerPreview.Hlsl'
$classes = 'HKCU:\Software\Classes'

New-Item -Path "$classes\$progId\shell\open\command" -Force | Out-Null
New-Item -Path "$classes\$progId\DefaultIcon" -Force | Out-Null
Set-Item -Path "$classes\$progId" -Value 'Lanternfish Visualizer Preview'
Set-Item -Path "$classes\$progId\DefaultIcon" -Value "`"$exe`",0"
Set-Item -Path "$classes\$progId\shell\open\command" -Value "`"$exe`" `"%1`""

New-Item -Path "$classes\.hlsl\OpenWithProgids" -Force | Out-Null
New-ItemProperty -Path "$classes\.hlsl\OpenWithProgids" -Name $progId -Value '' -PropertyType String -Force | Out-Null
Set-Item -Path "$classes\.hlsl" -Value $progId

Write-Host "Registered .hlsl files with: $exe"
