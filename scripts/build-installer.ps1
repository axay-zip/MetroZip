# Rebuilds self-contained MetroZip.App, packages payload.zip, and publishes MetroZipSetup.exe
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root

try {
    if (Test-Path "dist\app") { Remove-Item "dist\app" -Recurse -Force }
    if (Test-Path "dist\payload.zip") { Remove-Item "dist\payload.zip" -Force }

    dotnet publish src\MetroZip.App\MetroZip.App.csproj -c Release -r win-x64 --self-contained true -o dist\app
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Compress-Archive -Path "dist\app\*" -DestinationPath "dist\payload.zip" -CompressionLevel Optimal -Force

    dotnet publish src\MetroZip.Installer\MetroZip.Installer.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist\setup
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Output "Built installer: $(Resolve-Path 'dist\setup\MetroZipSetup.exe')"
}
finally {
    Pop-Location
}
