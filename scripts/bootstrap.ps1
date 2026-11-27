$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$dependencyRoot = Join-Path $projectRoot 'dependencies'
New-Item -ItemType Directory -Force -Path $dependencyRoot | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
$packages = @(
    @{ Id = 'NAudio'; Version = '1.10.0'; Folder = 'naudio'; File = 'lib\net35\NAudio.dll' },
    @{ Id = 'NVorbis'; Version = '0.9.1'; Folder = 'nvorbis091'; File = 'lib\net45\NVorbis.dll' },
    @{ Id = 'SoundTouch.Net'; Version = '2.3.2'; Folder = 'soundtouch'; File = 'lib\net461\SoundTouch.Net.dll' },
    @{ Id = 'System.Memory'; Version = '4.5.5'; Folder = 'memory'; File = 'lib\net461\System.Memory.dll' },
    @{ Id = 'System.Buffers'; Version = '4.5.1'; Folder = 'buffers'; File = 'lib\net461\System.Buffers.dll' },
    @{ Id = 'System.Numerics.Vectors'; Version = '4.5.0'; Folder = 'vectors'; File = 'lib\net46\System.Numerics.Vectors.dll' },
    @{ Id = 'System.Runtime.CompilerServices.Unsafe'; Version = '4.5.3'; Folder = 'unsafe'; File = 'lib\net461\System.Runtime.CompilerServices.Unsafe.dll' },
    @{ Id = 'Microsoft.Net.Compilers.Toolset'; Version = '3.11.0'; Folder = 'compilers'; File = 'tasks\net472\csc.exe' },
    @{ Id = 'Microsoft.NETFramework.ReferenceAssemblies.net48'; Version = '1.0.3'; Folder = 'net48'; File = 'build\.NETFramework\v4.8\mscorlib.dll' }
)
foreach ($package in $packages) {
    $target = Join-Path $dependencyRoot $package.Folder
    if (Test-Path -LiteralPath (Join-Path $target $package.File)) { continue }
    $archive = Join-Path $dependencyRoot ($package.Id + '.' + $package.Version + '.nupkg')
    if (-not (Test-Path -LiteralPath $archive)) {
        $url = 'https://www.nuget.org/api/v2/package/' + $package.Id + '/' + $package.Version
        & curl.exe --fail --location --retry 2 --connect-timeout 15 --max-time 120 $url --output $archive
        if ($LASTEXITCODE -ne 0) { throw "Download failed: $($package.Id)" }
    }
    [IO.Compression.ZipFile]::ExtractToDirectory($archive, $target)
}
$soundTouchSource = Join-Path $dependencyRoot 'soundtouch.net.2.3.2-source.zip'
if (-not (Test-Path -LiteralPath $soundTouchSource)) {
    & curl.exe --fail --location --retry 2 --connect-timeout 15 --max-time 120 'https://codeload.github.com/owoudenberg/soundtouch.net/zip/98e5b8fd2f8efed0ddf7c8f66b435bfb231659dc' --output $soundTouchSource
    if ($LASTEXITCODE -ne 0) { throw 'SoundTouch source download failed' }
}
$license = Join-Path $dependencyRoot 'NAudio-LICENSE.txt'
if (-not (Test-Path -LiteralPath $license)) {
    & curl.exe --fail --location 'https://raw.githubusercontent.com/naudio/NAudio/v1.10.0/license.txt' --output $license
    if ($LASTEXITCODE -ne 0) { throw 'NAudio license download failed' }
}
