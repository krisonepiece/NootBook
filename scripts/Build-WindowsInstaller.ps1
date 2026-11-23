#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+(?:-[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?$')]
    [string] $Version
)

$ErrorActionPreference = 'Stop'
if (-not $IsWindows) {
    throw 'Run this script on Windows to build the Windows installer.'
}

$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$artifacts = Join-Path $repo 'artifacts'
$releaseDir = Join-Path $artifacts "velopack/$Version"
$publishDir = Join-Path $artifacts "publish/installer-$([guid]::NewGuid().ToString('N'))"
$project = Join-Path $repo 'src/NootBook.Desktop/NootBook.Desktop.csproj'
$icon = Join-Path $repo 'src/NootBook.Desktop/Assets/NootBook.ico'
Push-Location -LiteralPath $repo
try {
    dotnet tool restore
    if ($LASTEXITCODE -ne 0) { throw 'Velopack tool restore failed.' }

    dotnet publish $project -c Release -r win-x64 --self-contained true -p:EnableVelopack=true "-p:Version=$Version" -o $publishDir
    if ($LASTEXITCODE -ne 0) { throw 'NootBook publish failed.' }
    Copy-Item -LiteralPath (Join-Path $repo 'LICENSE'), (Join-Path $repo 'THIRD-PARTY-NOTICES.md') -Destination $publishDir

    dotnet tool run vpk --allow-roll-forward --skip-updates pack --packId NootBook.Desktop --packTitle NootBook --packVersion $Version `
        --packDir $publishDir --mainExe NootBook.exe --icon $icon --runtime win-x64 --channel win --outputDir $releaseDir --delta None
    if ($LASTEXITCODE -ne 0) { throw 'Velopack packaging failed.' }

    $setup = Get-ChildItem -LiteralPath $releaseDir -Filter '*-Setup.exe' -File
    if ($setup.Count -ne 1) { throw 'Expected one Windows Setup.exe in the release directory.' }
    $fullPackage = Get-ChildItem -LiteralPath $releaseDir -Filter '*-full.nupkg' -File
    if ($fullPackage.Count -ne 1 -or !(Test-Path -LiteralPath (Join-Path $releaseDir 'releases.win.json') -PathType Leaf)) {
        throw 'Expected one full update package and releases.win.json in the release directory.'
    }
    Write-Output $setup.FullName
}
finally {
    Pop-Location
    if (Test-Path -LiteralPath $publishDir -PathType Container) {
        $resolvedPublish = (Resolve-Path -LiteralPath $publishDir).Path
        $publishRoot = (Resolve-Path -LiteralPath (Join-Path $artifacts 'publish')).Path
        if ([IO.Path]::GetDirectoryName($resolvedPublish) -eq $publishRoot) {
            Remove-Item -LiteralPath $resolvedPublish -Recurse -Force
        }
    }
}
