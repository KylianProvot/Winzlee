[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Destination
)

$ErrorActionPreference = 'Stop'
$version = '0.1.14'
$expected = '8a0f58a9bd02595a3f9b0d89ffbf4824ccd62d6759e19cd78b140326a9dc5b2d'
$cache = Join-Path $PSScriptRoot '.cache\hatchzip'
New-Item -ItemType Directory -Force -Path $cache, $Destination | Out-Null
$Destination = (Resolve-Path -LiteralPath $Destination).Path
$download = Join-Path $cache "hatchzip-windows-v$version.zip"
if (!(Test-Path -LiteralPath $download) -or (Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash -ne $expected) {
    Invoke-WebRequest -Uri "https://github.com/xevrion/hatchzip/releases/download/v$version/hatchzip-x86_64-windows.zip" -OutFile $download
}
if ((Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash -ne $expected) {
    throw "HatchZip v$version archive checksum mismatch."
}

$archive = [System.IO.Compression.ZipFile]::OpenRead($download)
try {
    $files = 'hatchzip.exe', 'LICENSE-MIT.txt', 'LICENSE-APACHE.txt', 'LICENSE-UNRAR.txt'
    foreach ($name in $files) {
        $entries = @($archive.Entries | Where-Object Name -eq $name)
        if ($entries.Count -ne 1) { throw "Expected one $name in the official HatchZip archive." }
    }
    foreach ($name in $files) {
        $entry = $archive.Entries | Where-Object Name -eq $name
        $targetName = $name -replace '\.txt$', ''
        [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $Destination $targetName), $true)
    }
} finally {
    $archive.Dispose()
}

$reported = & (Join-Path $Destination 'hatchzip.exe') --version
if ($LASTEXITCODE -ne 0 -or $reported -notmatch [regex]::Escape($version)) {
    throw "The HatchZip executable did not report version $version."
}
Write-Output $reported
