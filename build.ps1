# Builds build\installer\Calepin-<version>-setup.exe. Needs the .NET 10 SDK, Visual Studio C++ tools and Inno Setup 6.
#   .\build.ps1                    editor + installer
#   .\build.ps1 -Version 9.9.9     override the version (update tests)
#   .\build.ps1 -Test              also run the self-test: it starts the app code, so prefer a virtual machine
param([string]$Version, [switch]$Test)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
if (-not $Version) { $Version = ([xml](Get-Content "$root\src\Calepin\Calepin.csproj")).Project.PropertyGroup[0].Version }
Write-Host "Calepin $Version" -ForegroundColor Cyan

if (-not (Test-Path "$root\native\bin\Scintilla.dll")) { & "$root\native\build-scintilla.ps1" }

if ($Test) {
    dotnet build "$root\tests" -c Debug -v q -nologo -o "$root\build\tests"
    if ($LASTEXITCODE) { throw "Build failed" }
    & "$root\build\tests\Calepin.Tests.exe" | Write-Host
    if ($LASTEXITCODE) { throw "Self-test failed" }
}

if (Test-Path "$root\build\app") { Remove-Item "$root\build\app" -Recurse -Force }
dotnet publish "$root\src\Calepin" -c Release -v q -nologo -p:Version=$Version -o "$root\build\app"
if ($LASTEXITCODE) { throw "Publish failed" }

$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "Inno Setup 6 not found (winget install JRSoftware.InnoSetup)" }
& $iscc /Q "/DAppVersion=$Version" "$root\installer\calepin.iss"
if ($LASTEXITCODE) { throw "Inno Setup failed" }
Get-Item "$root\build\installer\Calepin-$Version-setup.exe" | Select-Object Name, @{ n = "MB"; e = { [math]::Round($_.Length / 1MB, 1) } }