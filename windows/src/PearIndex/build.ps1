# Builds the drive index service (PearIndex.exe) into a folder: one small native program, which needs Visual Studio's C++ tools like the other native parts.
param([Parameter(Mandatory)][string]$Out)
$ErrorActionPreference = 'Stop'
$path = $env:PATH
try {
    $env:PATH += ";${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer"   # the .NET SDK looks for vswhere.exe there to find the linker
    $made = Join-Path $PSScriptRoot 'bin\publish'
    dotnet publish (Join-Path $PSScriptRoot 'PearIndex.csproj') -c Release -o $made --nologo -v minimal
    if ($LASTEXITCODE -ne 0) { throw 'Building PearIndex.exe failed.' }
}
finally { $env:PATH = $path }
New-Item -ItemType Directory -Force $Out | Out-Null
Copy-Item (Join-Path $made 'PearIndex.exe') $Out -Force
