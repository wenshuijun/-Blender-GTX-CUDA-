# Rebuild the GTX CUDA Guard Windows installer from the sources in this folder.
# Requires Windows PowerShell 5+ and the C# compiler shipped with .NET Framework 4.x.
$ErrorActionPreference = 'Stop'

$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "csc.exe not found: $csc" }

$root  = $PSScriptRoot
$src   = Join-Path $root 'installer_Program.cs'
$addon = Join-Path $root 'gtx_cuda_guard.py'
$out   = Join-Path $root 'GTX_CUDA_Guard_Installer.exe'

$argsList = @(
    '/nologo', '/target:winexe', '/codepage:65001', '/optimize+',
    "/out:$out",
    "/resource:$addon,gtx_cuda_guard.py",
    '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll',
    '/r:System.Core.dll', '/r:System.dll',
    $src
)
& $csc @argsList
if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }
Write-Host "Built: $out"
Write-Host "The output is the same binary that is shipped as the one-click installer in the release zip."
