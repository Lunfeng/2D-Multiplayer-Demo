$ErrorActionPreference = 'Stop'
$configPath = Join-Path $PSScriptRoot 'Fantasy.config'
[xml]$config = Get-Content -LiteralPath $configPath -Raw
$database = $config.SelectSingleNode("//*[local-name()='database' and @isDefault='true']")
if (!$database -or $database.GetAttribute('dbConnection') -notmatch '^mongodb://(?:127\.0\.0\.1|localhost):27028/\?(?:[^&]*&)*replicaSet=multiplayer-demo(?:&|$)') {
    Write-Host 'Using the database configured in Fantasy.config.'
    exit 0
}

# 优先使用发布包内的 MongoDB 工具，未找到时从 PATH 查找。
function Resolve-MongoTool([string]$name) {
    $bundledPath = Join-Path $PSScriptRoot "MongoDB/$name"
    if (Test-Path -LiteralPath $bundledPath -PathType Leaf) {
        return (Resolve-Path -LiteralPath $bundledPath).Path
    }

    $command = Get-Command $name -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($command) { return $command.Source }

    throw "$name was not found. Add its directory to PATH or place it in the MongoDB folder beside this script."
}

$shell = Resolve-MongoTool 'mongosh.exe'
$dataPath = Join-Path $env:LOCALAPPDATA '2DMultiplayerDemo/mongo'
$logPath = Join-Path $dataPath 'mongod.log'
if (!(Get-NetTCPConnection -LocalPort 27028 -State Listen -ErrorAction SilentlyContinue)) {
    $mongod = Resolve-MongoTool 'mongod.exe'
    New-Item -ItemType Directory -Path $dataPath -Force | Out-Null
    $mongoArgs = @('--dbpath', ('"{0}"' -f $dataPath), '--bind_ip', 'localhost', '--port', '27028',
        '--replSet', 'multiplayer-demo', '--logpath', ('"{0}"' -f $logPath), '--logappend')
    Write-Host 'Starting local MongoDB...'
    Start-Process -FilePath $mongod -ArgumentList $mongoArgs -WindowStyle Hidden
}

$checkReplica = @'
let status;
try {
    status = db.adminCommand({ replSetGetStatus: 1 });
} catch (error) {
    if (error.code !== 94) {
        print(error.message);
        quit(11);
    }
    const options = db.adminCommand({ getCmdLineOpts: 1 });
    const replication = options.parsed?.replication;
    if ((replication?.replSetName || replication?.replSet) !== 'multiplayer-demo') {
        print('Port 27028 is in use by a different MongoDB instance.');
        quit(11);
    }
    try {
        db.adminCommand({
            replSetInitiate: { _id: 'multiplayer-demo', members: [{ _id: 0, host: 'localhost:27028' }] }
        });
        print('Initialized the multiplayer-demo replica set.');
    } catch (initError) {
        if (initError.code !== 23) {
            print(initError.message);
            quit(11);
        }
    }
    quit(10);
}
if (status.ok !== 1 || status.set !== 'multiplayer-demo') {
    print(status.errmsg || 'Port 27028 is in use by a different MongoDB instance.');
    quit(11);
}
const hello = db.hello();
quit(hello.isWritablePrimary ? 0 : 10);
'@
$checkReplica = $checkReplica -replace '\r?\n', ' '

$uri = 'mongodb://127.0.0.1:27028/?directConnection=true&serverSelectionTimeoutMS=1500'
$deadline = [DateTime]::UtcNow.AddSeconds(40)
do {
    $probeExit = & {
        $ErrorActionPreference = 'Continue'
        & $shell $uri --quiet --norc --eval $checkReplica 2>$null | Out-Host
        $LASTEXITCODE
    }
    switch ($probeExit) {
        0 {
            Write-Host 'MongoDB is ready.'
            exit 0
        }
        11 { throw 'The configured local MongoDB replica set is unavailable.' }
    }
    Start-Sleep -Seconds 1
} while ([DateTime]::UtcNow -lt $deadline)

throw "MongoDB did not become writable. Check port 27028 and the MongoDB log at $logPath."
