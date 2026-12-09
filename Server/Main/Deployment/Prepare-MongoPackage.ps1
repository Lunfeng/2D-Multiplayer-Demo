param(
    [Parameter(Mandatory)][string]$CacheDirectory,
    [Parameter(Mandatory)][string]$BundleDirectory
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

# 计算归档文件的 SHA-256，供下载和缓存校验使用。
function Get-ArchiveSha256([string]$path) {
    $stream = [IO.File]::OpenRead($path)
    $sha256 = [Security.Cryptography.SHA256]::Create()
    try {
        return [BitConverter]::ToString($sha256.ComputeHash($stream)).Replace('-', '')
    } finally {
        $sha256.Dispose()
        $stream.Dispose()
    }
}

$packages = @(
    @{
        Url = 'https://fastdl.mongodb.org/windows/mongodb-windows-x86_64-8.0.15.zip'
        Sha256 = '14865C1BE6DCE7EE0A43E6FD7CEB6BF6B192EE596BA436EF1E7215290AB21472'
        Root = 'mongodb-win32-x86_64-windows-8.0.15'
        Files = @{
            'bin/mongod.exe' = 'mongod.exe'
            'bin/vc_redist.x64.exe' = 'Prerequisites/vc_redist.x64.exe'
            'LICENSE-Community.txt' = 'Licenses/Server/LICENSE-Community.txt'
            'MPL-2' = 'Licenses/Server/MPL-2'
            'THIRD-PARTY-NOTICES' = 'Licenses/Server/THIRD-PARTY-NOTICES'
        }
    }
    @{
        Url = 'https://downloads.mongodb.com/compass/mongosh-2.5.6-win32-x64.zip'
        Sha256 = '5D2D2DD10B1C34E3277A4A7A1D91EB042B13AA666CF47759219A7075D2164D86'
        Root = 'mongosh-2.5.6-win32-x64'
        Files = @{
            'bin/mongosh.exe' = 'mongosh.exe'
            'bin/mongosh_crypt_v1.dll' = 'mongosh_crypt_v1.dll'
            'LICENSE-mongosh' = 'Licenses/Shell/LICENSE-mongosh'
            'LICENSE-crypt-library' = 'Licenses/Shell/LICENSE-crypt-library'
            'THIRD_PARTY_NOTICES' = 'Licenses/Shell/THIRD_PARTY_NOTICES'
        }
    }
)

New-Item -ItemType Directory -Path $CacheDirectory -Force | Out-Null
foreach ($package in $packages) {
    $archiveName = Split-Path -Leaf $package.Url
    $archivePath = Join-Path $CacheDirectory $archiveName
    if (!(Test-Path -LiteralPath $archivePath -PathType Leaf) -or
        (Get-ArchiveSha256 $archivePath) -ne $package.Sha256) {
        $downloadPath = "$archivePath.$([Guid]::NewGuid().ToString('N')).download"
        try {
            Write-Host "Downloading $archiveName..."
            & curl.exe --fail --silent --show-error --location --retry 2 --connect-timeout 20 --max-time 600 --output $downloadPath $package.Url
            if ($LASTEXITCODE -ne 0 -or (Get-ArchiveSha256 $downloadPath) -ne $package.Sha256) {
                throw "Failed to download and verify $archiveName."
            }
            Move-Item -LiteralPath $downloadPath -Destination $archivePath -Force
        } finally {
            if (Test-Path -LiteralPath $downloadPath) { Remove-Item -LiteralPath $downloadPath }
        }
    }

    $archive = [IO.Compression.ZipFile]::OpenRead($archivePath)
    try {
        foreach ($file in $package.Files.GetEnumerator()) {
            $entry = $archive.GetEntry("$($package.Root)/$($file.Key)")
            if (!$entry) { throw "$($file.Key) is missing from $archiveName." }

            $destination = Join-Path $BundleDirectory $file.Value
            $existing = Get-Item -LiteralPath $destination -ErrorAction SilentlyContinue
            $entryTime = $entry.LastWriteTime.UtcDateTime
            if ($existing -and $existing.Length -eq $entry.Length -and $existing.LastWriteTimeUtc -eq $entryTime) { continue }

            New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $destination, $true)
        }
    } finally {
        $archive.Dispose()
    }
}

@'
MongoDB Community Server 8.0.15
Source: https://github.com/mongodb/mongo/tree/r8.0.15
License and notices: Server/

MongoDB Shell 2.5.6
Source: https://github.com/mongodb-js/mongosh/tree/v2.5.6
Licenses and notices: Shell/
'@ | Set-Content -LiteralPath (Join-Path $BundleDirectory 'Licenses/Sources.txt') -Encoding ascii
