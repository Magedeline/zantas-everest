<#
Builds this fork of Everest and packs it.

  scripts/build-release.ps1 -Target 1.5 -Build 6843 [-Revision 0] [-Out artifacts] [-Setup]

-Target 1.4 needs nothing else. -Target 1.5 needs reference copies of Celeste 1.5's Celeste.dll and FNA.dll
in lib-celeste-1.5/ (never commit those). -Setup also builds the Windows installer around the package.
Works in Windows PowerShell and in pwsh on any system; the setup program itself only builds on Windows.
#>
param(
    [ValidateSet('1.4', '1.5')][string]$Target = '1.5',
    [Parameter(Mandatory)][int]$Build,
    [int]$Revision = 0,
    [string]$Out = 'artifacts',
    [switch]$Setup
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (-not [IO.Path]::IsPathRooted($Out)) { $Out = Join-Path $root $Out }
$tfm = if ($Target -eq '1.5') { 'net10.0' } else { 'net8.0' }

if ($Target -eq '1.5') {
    foreach ($f in 'Celeste.dll', 'FNA.dll') {
        if (-not (Test-Path (Join-Path $root "lib-celeste-1.5/$f"))) { throw "lib-celeste-1.5/$f is missing. Copy it from your own Celeste 1.5 install." }
    }
}

$commit = (git -C $root rev-parse --short=7 HEAD).Trim()
$version = "1.$Build.$Revision-lhotse-$commit"
$everestCs = Join-Path $root 'Celeste.Mod.mm/Mod/Everest/Everest.cs'
$original = [IO.File]::ReadAllBytes($everestCs)
$utf8 = New-Object Text.UTF8Encoding($true)
$text = $utf8.GetString($original)
$pattern = '(?<=public readonly static string VersionString = ")[^"]*'
if (-not [regex]::IsMatch($text, $pattern)) { throw 'VersionString was not found in Everest.cs.' }

$stage = Join-Path $Out "stage-$Target"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force "$stage/main" | Out-Null
try {
    [IO.File]::WriteAllBytes($everestCs, $utf8.GetBytes([regex]::Replace($text, $pattern, $version)))
    foreach ($p in 'NETCoreifier', 'Celeste.Mod.mm', 'MiniInstaller') {
        $publish = Join-Path $root "$p/bin/Release/$tfm/publish"
        if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
        dotnet publish (Join-Path $root "$p/$p.csproj") -c Release "-p:CelesteTarget=$Target" -v:q -nologo -clp:NoSummary
        if ($LASTEXITCODE -ne 0) { throw "Building $p failed." }
        Copy-Item "$publish/*" "$stage/main" -Recurse -Force
    }
} finally {
    [IO.File]::WriteAllBytes($everestCs, $original)
}

# Celeste 1.5 keeps the libraries it ships with, so the replacements for 1.4's (FMOD 1.10 among them) are not needed.
if ($Target -eq '1.5') {
    Remove-Item "$stage/main/everest-lib/lib-vanilla" -Recurse -Force -ErrorAction SilentlyContinue
}
Copy-Item (Join-Path $root 'LICENSE') "$stage/main/everest-LICENSE.txt"

# Nothing that belongs to the game may ever end up in a release.
$forbidden = Get-ChildItem "$stage/main" -Recurse -File | Where-Object { $_.Name -in 'Celeste.dll', 'Celeste.exe', 'Celeste.Content.dll' -or $_.Extension -eq '.bank' }
if ($forbidden) { throw "Game files in the package: $($forbidden.FullName -join ', ')" }

Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$zip = Join-Path $stage "main-celeste-$Target.zip"
$prefix = (Resolve-Path "$stage/main").Path.Length + 1
$archive = [IO.Compression.ZipFile]::Open($zip, 'Create')
try {
    foreach ($f in Get-ChildItem "$stage/main" -Recurse -File) {
        $name = 'main/' + $f.FullName.Substring($prefix).Replace('\', '/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $f.FullName, $name, 'Optimal')
    }
} finally { $archive.Dispose() }

$files = @($zip)
if ($Setup) {
    dotnet build (Join-Path $root 'Setup/Setup.csproj') -c Release -v:q -nologo -clp:NoSummary "-p:Payload=$zip" "-p:EverestVersion=$version" "-p:Version=1.$Build.$Revision" -o "$stage/setup"
    if ($LASTEXITCODE -ne 0) { throw 'Building the setup program failed.' }
    Copy-Item "$stage/setup/Lhotse-Setup.exe" $stage
    $files += Join-Path $stage 'Lhotse-Setup.exe'
}
$files | ForEach-Object { (Get-FileHash $_ -Algorithm SHA256).Hash.ToLower() + '  ' + (Split-Path $_ -Leaf) } | Set-Content "$stage/SHA256SUMS.txt" -Encoding ascii
Write-Output "Built $version for Celeste $Target"
Get-Content "$stage/SHA256SUMS.txt"
