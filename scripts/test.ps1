param([switch]$Ui, [switch]$Package)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$output = Join-Path $projectRoot 'source\iBMSC\iBMSC\bin\Release'
if ($Package) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $extracted = Join-Path $projectRoot ('artifacts\package-test-' + [Guid]::NewGuid().ToString('N'))
    [IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $projectRoot 'dist\aBMSC-3.1.13-Windows.zip'), $extracted)
    $output = Join-Path $extracted 'aBMSC-3.1.13-Windows'
}
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
& $compiler /nologo /codepage:65001 /target:exe "/out:$output\ComboTests.exe" "/reference:$output\aBMSC.exe" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll (Join-Path $projectRoot 'scripts\ComboTests.cs')
if ($LASTEXITCODE -ne 0) { throw 'Combo test compilation failed' }
Copy-Item -LiteralPath (Join-Path $output 'aBMSC.exe.config') -Destination (Join-Path $output 'ComboTests.exe.config') -Force
& (Join-Path $output 'ComboTests.exe') $projectRoot
if ($LASTEXITCODE -ne 0) { throw 'Judgment-line combo tests failed' }
& $compiler /nologo /target:exe "/out:$output\AudioStabilityTests.exe" "/reference:$output\aBMSC.exe" "/reference:$output\aBMSC.Audio.dll" "/reference:$output\NAudio.dll" (Join-Path $projectRoot 'scripts\AudioStabilityTests.cs')
if ($LASTEXITCODE -ne 0) { throw 'Audio stability test compilation failed' }
Copy-Item -LiteralPath (Join-Path $output 'aBMSC.exe.config') -Destination (Join-Path $output 'AudioStabilityTests.exe.config') -Force
& (Join-Path $output 'AudioStabilityTests.exe') $projectRoot
if ($LASTEXITCODE -ne 0) { throw 'Audio stability tests failed' }
& $compiler /nologo /codepage:65001 /target:exe "/out:$output\PlaybackTests.exe" "/reference:$output\aBMSC.exe" "/reference:$output\NAudio.dll" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll (Join-Path $projectRoot 'tests\PlaybackTests.cs')
if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed' }
Copy-Item -LiteralPath (Join-Path $output 'aBMSC.exe.config') -Destination (Join-Path $output 'PlaybackTests.exe.config') -Force
& $compiler /nologo /target:exe "/out:$output\PitchTests.exe" "/reference:$output\aBMSC.exe" "/reference:$output\NAudio.dll" (Join-Path $projectRoot 'tests\PitchTests.cs')
if ($LASTEXITCODE -ne 0) { throw 'Pitch test compilation failed' }
Copy-Item -LiteralPath (Join-Path $output 'aBMSC.exe.config') -Destination (Join-Path $output 'PitchTests.exe.config') -Force
& (Join-Path $output 'PitchTests.exe') $projectRoot
if ($LASTEXITCODE -ne 0) { throw 'Pitch preservation tests failed' }
if (-not $Package) {
    New-Item -ItemType Directory -Force -Path (Join-Path $output 'Data') | Out-Null
    Copy-Item -Path (Join-Path $projectRoot 'misc\Data\*.xml') -Destination (Join-Path $output 'Data') -Force
}
& (Join-Path $output 'PlaybackTests.exe') $projectRoot
if ($LASTEXITCODE -ne 0) { throw 'Playback tests failed' }
foreach ($name in @('ChartRenderingTests','RenderingTests','PlaybackMotionTests','PlaybackPixelTests','ControlsTests','HitEffectsTests')) {
    & $compiler /nologo /codepage:65001 /target:exe "/out:$output\$name.exe" "/reference:$output\aBMSC.exe" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll (Join-Path $projectRoot ('tests\' + $name + '.cs'))
    if ($LASTEXITCODE -ne 0) { throw "Rendering test compilation failed: $name" }
    Copy-Item -LiteralPath (Join-Path $output 'aBMSC.exe.config') -Destination (Join-Path $output "$name.exe.config") -Force
}
& (Join-Path $output 'ChartRenderingTests.exe')
if ($LASTEXITCODE -ne 0) { throw 'Rendering regression tests failed' }
& (Join-Path $output 'RenderingTests.exe') $projectRoot rendering-after.txt
if ($LASTEXITCODE -ne 0) { throw 'Rendering benchmark failed' }
& (Join-Path $output 'PlaybackMotionTests.exe') $projectRoot
if ($LASTEXITCODE -ne 0) { throw 'Playback motion tests failed' }
& (Join-Path $output 'PlaybackPixelTests.exe') $projectRoot
if ($LASTEXITCODE -ne 0) { throw 'Rendered pixel motion tests failed' }
& (Join-Path $output 'ControlsTests.exe')
if ($LASTEXITCODE -ne 0) { throw 'Keyboard and toolbar tests failed' }
& (Join-Path $output 'HitEffectsTests.exe') $projectRoot
if ($LASTEXITCODE -ne 0) { throw 'Hit effect tests failed' }
if ($Ui) {
    & (Join-Path $output 'AudioStabilityTests.exe') $projectRoot --device
    if ($LASTEXITCODE -ne 0) { throw 'Audio device stall regression failed' }
    & (Join-Path $output 'HitEffectsTests.exe') $projectRoot --ui
    if ($LASTEXITCODE -ne 0) { throw 'Hit effect overlay tests failed' }
    & (Join-Path $output 'PlaybackTests.exe') $projectRoot --ui
    if ($LASTEXITCODE -ne 0) { throw 'UI smoke test failed' }
    & (Join-Path $output 'PlaybackTests.exe') $projectRoot --ui-seek
    if ($LASTEXITCODE -ne 0) { throw 'Judgment-line seek tests failed' }
    & (Join-Path $output 'RenderingTests.exe') $projectRoot --ui
    if ($LASTEXITCODE -ne 0) { throw 'Scrolling smoke test failed' }
    & (Join-Path $output 'PlaybackMotionTests.exe') $projectRoot --ui
    if ($LASTEXITCODE -ne 0) { throw 'Playback animation smoke test failed' }
    & (Join-Path $output 'PlaybackMotionTests.exe') $projectRoot --ui-slow
    if ($LASTEXITCODE -ne 0) { throw 'Slow playback animation smoke test failed' }
    & (Join-Path $output 'PlaybackMotionTests.exe') $projectRoot --ui-jitter
    if ($LASTEXITCODE -ne 0) { throw 'Visible 1x follow jitter regression failed' }
}
