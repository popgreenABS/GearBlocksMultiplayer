<#
.SYNOPSIS
    Builds the mod and creates the archive players download (dist\GearBlocksMultiplayer-<version>.zip).
    The archive is extracted straight into the game folder.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$dll = "$root\bin\Release\GearBlocksMultiplayer.dll"

$version = ([xml](Get-Content "$root\GearBlocksMultiplayer.csproj" -Raw)).SelectSingleNode('//Version').InnerText
if (-not (Select-String -Path "$root\src\Plugin.cs" -SimpleMatch "Version = `"$version`"" -Quiet)) {
    throw "The version in src\Plugin.cs is not $version, as in the project file."
}

Remove-Item $dll -ErrorAction SilentlyContinue
dotnet build "$root\GearBlocksMultiplayer.csproj" -c Release -v q --nologo --no-incremental
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $dll)) { throw 'Build failed.' }

$stage = "$root\obj\package"
Remove-Item $stage -Recurse -ErrorAction SilentlyContinue
$plugin = New-Item -ItemType Directory "$stage\BepInEx\plugins\GearBlocksMultiplayer"
Copy-Item $dll $plugin
Copy-Item "$root\docs\LISEZMOI.txt" "$plugin\LISEZMOI.txt"
Copy-Item "$root\LICENSE" "$plugin\LICENSE.txt"

New-Item -ItemType Directory -Force "$root\dist" | Out-Null
$zip = "$root\dist\GearBlocksMultiplayer-$version.zip"
Remove-Item $zip -ErrorAction SilentlyContinue
# Entry by entry: Windows PowerShell would write "\" in the paths, which some tools do not understand.
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::Open($zip, 'Create')
try {
    foreach ($file in Get-ChildItem $stage -Recurse -File) {
        $name = $file.FullName.Substring($stage.Length + 1).Replace('\', '/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $name)
    }
}
finally { $archive.Dispose() }
"$zip"
"SHA-256: $((Get-FileHash $zip -Algorithm SHA256).Hash.ToLower())"
