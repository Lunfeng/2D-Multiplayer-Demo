param([string]$OutputDirectory)

$ErrorActionPreference = 'Stop'
$projectDirectory = Split-Path -Parent $PSScriptRoot
$repositoryDirectory = (Resolve-Path -LiteralPath (Join-Path $projectDirectory '../..')).Path
if (!$OutputDirectory) {
    $OutputDirectory = Join-Path $repositoryDirectory 'Build/Server'
}

$output = [IO.Path]::GetFullPath($OutputDirectory)
$parent = Split-Path -Parent $output
if (!$parent) {
    throw 'The publish output must be a directory below a drive or share root.'
}
New-Item -ItemType Directory -Path $parent -Force | Out-Null
$parent = (Resolve-Path -LiteralPath $parent).Path
$output = Join-Path $parent (Split-Path -Leaf $output)
$stage = Join-Path $parent ('.server-publish-' + [Guid]::NewGuid().ToString('N'))
$previous = "$output.previous"

$configPath = Join-Path $projectDirectory 'BattleConfig/BattleConfig.json'
if (!(Test-Path -LiteralPath $configPath -PathType Leaf)) {
    throw "Missing $configPath. Export BattleConfig from the Unity battle scene before publishing."
}

try {
    $publishLock = New-Object IO.FileStream(
        "$output.publish-lock", [IO.FileMode]::CreateNew, [IO.FileAccess]::Write,
        [IO.FileShare]::None, 4096, [IO.FileOptions]::DeleteOnClose)
} catch [IO.IOException] {
    throw "Cannot acquire the publish lock for $output. Another publish may be running."
}

try {
    foreach ($path in @($output, $previous)) {
        $item = Get-Item -LiteralPath $path -ErrorAction SilentlyContinue
        if ($item -and (!$item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint))) {
            throw "Expected a regular publish directory at $path."
        }
        if ($item -and !(Test-Path -LiteralPath (Join-Path $path 'Server.Main.exe') -PathType Leaf)) {
            throw "Refusing to replace a directory that does not contain a published server: $path."
        }
    }

    & dotnet publish (Join-Path $projectDirectory 'Main.csproj') -c Release -r win-x64 --self-contained true -o $stage
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    $required = @(
        'Server.Main.exe', 'Fantasy.config', 'BattleConfig/BattleConfig.json',
        'start-server.cmd', 'Start-LocalMongo.ps1', 'MongoDB/mongod.exe', 'MongoDB/mongosh.exe'
    )
    foreach ($relativePath in $required) {
        if (!(Test-Path -LiteralPath (Join-Path $stage $relativePath) -PathType Leaf)) {
            throw "Published file is missing: $relativePath."
        }
    }

    $movedPrevious = Test-Path -LiteralPath $output
    if ($movedPrevious) {
        if (Test-Path -LiteralPath $previous) {
            Remove-Item -LiteralPath $previous -Recurse -Force
        }
        [IO.Directory]::Move($output, $previous)
    }

    try {
        [IO.Directory]::Move($stage, $output)
    } catch {
        if ($movedPrevious -and !(Test-Path -LiteralPath $output)) {
            [IO.Directory]::Move($previous, $output)
        }
        throw
    }

    Write-Host "Server published to $output."
    if (Test-Path -LiteralPath $previous) {
        Write-Host "Previous package retained at $previous."
    }
} finally {
    try {
        if (Test-Path -LiteralPath $stage) {
            Remove-Item -LiteralPath $stage -Recurse -Force
        }
    } finally {
        $publishLock.Dispose()
    }
}
