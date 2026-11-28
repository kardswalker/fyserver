# Publish a self-contained linux-x64 build (non-AOT) and pack it into artifacts/fyserver-linux-x64.tar.gz
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$output = Join-Path $root 'artifacts\linux-x64'
$package = Join-Path $root 'artifacts\fyserver-linux-x64.tar.gz'

if (Test-Path $output) { Remove-Item -Recurse -Force $output }
dotnet publish (Join-Path $root 'fyserver.csproj') -c Release -r linux-x64 --self-contained true -p:EnableAot=false -o $output
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }
Copy-Item (Join-Path $PSScriptRoot 'install.sh'), (Join-Path $PSScriptRoot 'fyserver.service') $output
# Windows bsdtar; a GNU tar on PATH would treat "D:" as a remote host.
$tar = Join-Path $env:SystemRoot 'System32\tar.exe'
& $tar -czf $package -C $output .
if ($LASTEXITCODE -ne 0) { throw 'tar failed' }
Write-Host "Package: $package"
