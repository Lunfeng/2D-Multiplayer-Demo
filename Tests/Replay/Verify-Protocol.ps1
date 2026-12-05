$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
$server = Join-Path $root 'Server/Entity/Generate/NetworkProtocol'
$client = Join-Path $root 'Client/2D Multiplayer Demo/Assets/Game/Network/Generate/NetworkProtocol'
foreach ($name in 'OuterOpcode.cs','RouteType.cs') {
    if ((Get-FileHash (Join-Path $server $name)).Hash -ne (Get-FileHash (Join-Path $client $name)).Hash) {
        throw "$name differs between .NET and Unity."
    }
}
function Read-WireFields($directory) {
    $source = Get-Content -Raw -LiteralPath (Join-Path $directory 'OuterMessage.cs')
    $classMatches = [regex]::Matches($source, '(?ms)^    public partial class (\w+).*?^    \}')
    $fields = @{}
    foreach ($class in $classMatches) {
        $names = [regex]::Matches($class.Value, '(?ms)\[ProtoMember\((\d+)\)\].*?public ([\w\[\]<>]+) (\w+) \{ get; set; \}')
        $fields[$class.Groups[1].Value] = ($names | ForEach-Object { $_.Groups[1].Value + ':' + $_.Groups[2].Value + ':' + $_.Groups[3].Value }) -join ','
    }
    return $fields
}
$serverFields = Read-WireFields $server
$clientFields = Read-WireFields $client
if ($serverFields.Count -eq 0 -or $clientFields.Count -ne $serverFields.Count) { throw 'Generated message counts differ.' }
foreach ($name in $serverFields.Keys | Sort-Object) {
    if ($serverFields[$name] -ne $clientFields[$name] -or !$clientFields.ContainsKey($name)) { throw "Wire fields differ on $name." }
    "$name $($serverFields[$name])"
}
Get-Content -LiteralPath (Join-Path $server 'OuterOpcode.cs') | Select-String 'const uint'
"Compared $($serverFields.Count) generated Outer classes, all fields, opcodes and RouteType."
