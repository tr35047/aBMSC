param([switch]$Test)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
& (Join-Path $PSScriptRoot 'bootstrap.ps1')
$msbuild = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\MSBuild.exe'
& $msbuild (Join-Path $projectRoot 'source\iBMSC\iBMSC\iBMSC.vbproj') /t:Build /p:Configuration=Release /verbosity:minimal /nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
& python (Join-Path $PSScriptRoot 'create-demo.py')
if ($LASTEXITCODE -ne 0) { throw 'Demo generation failed' }
if ($Test) { & (Join-Path $PSScriptRoot 'test.ps1') }
$packageRoot = Join-Path $projectRoot 'dist\aBMSC-3.1.11-Windows'
New-Item -ItemType Directory -Force -Path $packageRoot,(Join-Path $packageRoot 'Data'),(Join-Path $packageRoot 'Demo'),(Join-Path $packageRoot 'Licenses') | Out-Null
$output = Join-Path $projectRoot 'source\iBMSC\iBMSC\bin\Release'
foreach ($file in @('aBMSC.exe','aBMSC.exe.config','aBMSC.Audio.dll','NAudio.dll','NVorbis.dll','SoundTouch.Net.dll','System.Memory.dll','System.Buffers.dll','System.Numerics.Vectors.dll','System.Runtime.CompilerServices.Unsafe.dll')) {
    Copy-Item -LiteralPath (Join-Path $output $file) -Destination $packageRoot -Force
}
Copy-Item -Path (Join-Path $projectRoot 'misc\Data\*.xml') -Destination (Join-Path $packageRoot 'Data') -Force
Copy-Item -Path (Join-Path $projectRoot 'artifacts\demo\*') -Destination (Join-Path $packageRoot 'Demo') -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'dependencies\NAudio-LICENSE.txt') -Destination (Join-Path $packageRoot 'Licenses') -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'dependencies\nvorbis091\LICENSE') -Destination (Join-Path $packageRoot 'Licenses\NVorbis-LICENSE.txt') -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'dependencies\soundtouch\LICENSE\LICENSE') -Destination (Join-Path $packageRoot 'Licenses\SoundTouch-LICENSE.txt') -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'dependencies\soundtouch.net.2.3.2-source.zip') -Destination (Join-Path $packageRoot 'Licenses\SoundTouch-2.3.2-source.zip') -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'THIRD-PARTY.txt') -Destination (Join-Path $packageRoot 'Licenses\THIRD-PARTY.txt') -Force
foreach ($dependency in @('memory','buffers','vectors','unsafe')) {
    Copy-Item -LiteralPath (Join-Path $projectRoot "dependencies\$dependency\LICENSE.TXT") -Destination (Join-Path $packageRoot "Licenses\$dependency-LICENSE.txt") -Force
    Copy-Item -LiteralPath (Join-Path $projectRoot "dependencies\$dependency\THIRD-PARTY-NOTICES.TXT") -Destination (Join-Path $packageRoot "Licenses\$dependency-NOTICES.txt") -Force
}
Copy-Item -LiteralPath (Join-Path $projectRoot 'WINDOWS-README.txt') -Destination (Join-Path $packageRoot '使用说明.txt') -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'README.md') -Destination (Join-Path $packageRoot '源码说明.md') -Force
$archive = Join-Path $projectRoot 'dist\aBMSC-3.1.11-Windows.zip'
Compress-Archive -LiteralPath $packageRoot -DestinationPath $archive -Force
Get-Item -LiteralPath $archive | Select-Object FullName,Length
Get-FileHash -LiteralPath $archive -Algorithm SHA256
