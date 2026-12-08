# Build a per-user Windows x64 setup. This script does not install or publish a release.
param()
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    [xml]$project = Get-Content -LiteralPath DiskMap.csproj -Raw
    $version = $project.SelectSingleNode("/Project/PropertyGroup/Version").InnerText
    if ($version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') { throw 'Invalid Disk Map version.' }
    $versionOfTool = $project.SelectSingleNode("/Project/ItemGroup/PackageReference[@Include='Velopack']").GetAttribute("Version")
    $toolDir = Join-Path $PSScriptRoot "bin\installer-tools\$versionOfTool"
    $vpk = Join-Path $toolDir 'vpk.exe'
    if (!(Test-Path -LiteralPath $vpk)) {
        dotnet tool install vpk --tool-path $toolDir --version $versionOfTool --source https://api.nuget.org/v3/index.json
        if ($LASTEXITCODE -ne 0) { throw 'Could not restore the pinned Velopack builder.' }
    }
    $run = Join-Path $PSScriptRoot ('bin\installers\'+$version+'-'+[guid]::NewGuid().ToString('N'))
    $payload = Join-Path $run 'app\a\b'
    $release = Join-Path $run 'release'
    # WinUI build output preserves App.xbf and the app PRI; dotnet publish can omit both.
    dotnet build DiskMap.csproj -c Release -p:Platform=x64 -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o $payload
    if ($LASTEXITCODE -ne 0) { throw 'Disk Map build failed.' }
    foreach ($required in 'DiskMap.exe','DiskMap.dll','DiskMap.ico','App.xbf','DiskMap.pri','Microsoft.UI.Xaml.dll','coreclr.dll') { if (!(Test-Path -LiteralPath (Join-Path $payload $required) -PathType Leaf)) { throw "Disk Map payload is missing $required." } }
    if (Get-ChildItem -LiteralPath $payload -Filter '*.pdb' -Recurse -File) { throw 'Public payload unexpectedly contains debug symbols.' }
    & $vpk pack --packId PLEXFX.DiskMap --packTitle 'Disk Map' --packAuthors PLEXFX --packVersion $version --packDir $payload --mainExe DiskMap.exe --runtime win-x64 --icon DiskMap.ico --shortcuts StartMenuRoot --outputDir $release
    if ($LASTEXITCODE -ne 0) { throw 'Disk Map packaging failed.' }
    $setups = @(Get-ChildItem -LiteralPath $release -File -Filter '*Setup.exe')
    if ($setups.Count -ne 1) { throw 'Expected one setup file.' }
    $setup = Join-Path $release 'DiskMap-Setup.exe'
    if ($setups[0].FullName -ne $setup) { Move-Item -LiteralPath $setups[0].FullName -Destination $setup }
    $hash = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  DiskMap-Setup.exe" | Set-Content -LiteralPath (Join-Path $release 'SHA256SUMS.txt') -Encoding ascii
    "DISKMAP_SETUP=$setup"
    "DISKMAP_PAYLOAD=$payload"
}
finally { Pop-Location }
