#Requires -Version 7.0
[CmdletBinding()]
param(
    [switch]$WithMinGit,
    [string]$RuntimeVersion = '10.0.16'
)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $project 'artifacts'
$flavor = if ($WithMinGit) { 'offline' } else { 'desktop' }
$label = "BundleFerry-win-x64-$flavor"
$folder = Join-Path $artifacts "$label-$([Guid]::NewGuid().ToString('N').Substring(0, 8))"
$archive = Join-Path $artifacts "$label.zip"
$cache = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget/packages' }
Push-Location -LiteralPath $project
try {
    dotnet publish src/BundleFerry.Desktop -c Release -r win-x64 --self-contained true -o $folder -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -p:RuntimeFrameworkVersion=$RuntimeVersion --source https://api.nuget.org/v3/index.json
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }
    Copy-Item -LiteralPath 'README.md' -Destination $folder
    Copy-Item -LiteralPath 'docs' -Destination $folder -Recurse
    $runtime = Join-Path $cache "microsoft.netcore.app.runtime.win-x64/$RuntimeVersion"
    $desktop = Join-Path $cache "microsoft.windowsdesktop.app.runtime.win-x64/$RuntimeVersion"
    Copy-Item -LiteralPath (Join-Path $runtime 'LICENSE.TXT') -Destination (Join-Path $folder 'DOTNET-LICENSE.txt')
    Copy-Item -LiteralPath (Join-Path $runtime 'THIRD-PARTY-NOTICES.TXT') -Destination $folder
    Copy-Item -LiteralPath (Join-Path $desktop 'LICENSE') -Destination (Join-Path $folder 'WPF-LICENSE.txt')
    if ($WithMinGit) {
        $name = 'MinGit-2.56.1.2-64-bit.zip'
        $url = "https://github.com/git-for-windows/git/releases/download/v2.56.1.windows.2/$name"
        $expected = 'e9a9cad9be796c049d2bf709aadb728d85615011675b8e0c67548bda66f30d28'
        $file = Join-Path $artifacts $name
        if (-not (Test-Path -LiteralPath $file)) {
            Invoke-WebRequest -Uri $url -OutFile $file -TimeoutSec 300
        }
        if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $expected) { throw 'MinGit checksum mismatch' }
        [System.IO.Compression.ZipFile]::ExtractToDirectory($file, (Join-Path $folder 'MinGit'))
    }
    $unique = "$folder.zip"
    [System.IO.Compression.ZipFile]::CreateFromDirectory($folder, $unique)
    [System.IO.File]::Move($unique, $archive, $true)
    $sum = (Get-FileHash -LiteralPath $archive).Hash.ToLowerInvariant()
    [System.IO.File]::WriteAllText("$archive.sha256", "$sum  $label.zip" + [Environment]::NewLine)
    Get-Item -LiteralPath $folder, $archive | Select-Object FullName, Length
}
finally {
    Pop-Location
}
