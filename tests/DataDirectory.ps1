# PowerShell 7 on Windows. Only use temporary data inside this checkout.
param([string]$Binary = (Join-Path $PSScriptRoot '..\dist\PinTick.exe'))
$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Binary).ProviderPath
$dir = Join-Path $PSScriptRoot ('..\.verification\move-' + [guid]::NewGuid().ToString('N'))
$dir = (New-Item -ItemType Directory -Path $dir -Force).FullName
$root = Join-Path $dir 'original'
$target = Join-Path $dir '新位置 1'
$conflict = Join-Path $dir 'existing'
$plugin = Join-Path $root 'codex'
New-Item -ItemType Directory -Path $plugin,$target,$conflict | Out-Null
$type = [Reflection.Assembly]::LoadFile($exe).GetType('PinTick.MemoStore', $true)
$flags = [Reflection.BindingFlags]'Instance,NonPublic'
function Open-TestStore {
    $s = [Activator]::CreateInstance($type, [object[]]@([string]$root))
    $null = $type.GetMethod('ResolveLocation', $flags).Invoke($s, $null)
    return $s
}
function Move-TestData([string]$path) {
    $null = $type.GetMethod('MoveData', $flags).Invoke($store, [object[]]@($path))
}
$memo = Join-Path $root 'memo.json'
$marker = Join-Path $root 'data-location.txt'
$photo = 'background-b298937b072944e4bb3a802932b6bf19.png'
$archived = '3aea5f45-c2ed-4a13-9cd0-9c151792b69e'
$done = [DateTime]::UtcNow.Ticks
Set-Content -LiteralPath $memo -Value ('{"Version":3,"Ordered":true,"Tasks":[{"Id":"504d6a31-d51e-4225-a7c3-7351fbddf19d","Text":"keep","ManualProgress":45},{"Id":"'+$archived+'","Text":"finished","CompletedAt":'+$done+'}],"Photo":{"Id":"b298937b-0729-44e4-bb3a-802932b6bf19","Width":300,"Height":340}}')
Set-Content -LiteralPath (Join-Path $root 'preferences.json') -Value ('{"Title":"Test","Marks":[{"Id":"'+$archived+'","CompletedAt":'+$done+'}]}')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\docs\images\tasks.png') -Destination (Join-Path $root $photo)
Set-Content -LiteralPath (Join-Path $conflict 'memo.json') -Value 'do not overwrite'
Set-Content -LiteralPath (Join-Path $plugin 'enabled') -Value 'test'
$helper = Join-Path $plugin 'PinTick.Mcp.exe'
Copy-Item -LiteralPath $exe -Destination $helper
$store = Open-TestStore
$original = (Get-FileHash $memo).Hash
Move-TestData $root
try { Move-TestData $conflict; throw 'Accepted existing data' }
catch { if ($_.Exception.GetBaseException() -isnot [IO.InvalidDataException]) { throw } }
if ((Get-Content (Join-Path $conflict 'memo.json')) -ne 'do not overwrite') { throw 'Overwrite' }
'PASS conflict and same folder'
$lock = [IO.File]::OpenRead((Join-Path $root 'preferences.json'))
try {
    try { Move-TestData $target; throw 'Moved locked source' }
    catch { if ($_.Exception.GetBaseException() -isnot [IO.IOException]) { throw } }
} finally { $lock.Dispose() }
if ((Test-Path $marker) -or (Get-ChildItem $target) -or (Get-FileHash $memo).Hash -ne $original) { throw 'Rollback failed' }
'PASS rollback after partial transfer'
Move-TestData $target
$store = Open-TestStore
$state = $store.Load()
if ($state.Tasks.Count -ne 1 -or $state.Tasks[0].ManualProgress -ne 45 -or
    $type.GetField('Archived',$flags).GetValue($store).Count -ne 1 -or
    $type.GetField('Options',$flags).GetValue($store).Title -ne 'Test' -or
    !(Test-Path (Join-Path $target $photo)) -or (Test-Path $memo)) { throw 'Missing data' }
'PASS progress, archive, settings, photo and reload'
$previous = $env:PINTICK_DATA_DIR
try {
    $env:PINTICK_DATA_DIR = $root
    $request = '{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"add_tasks","arguments":{"tasks":[{"title":"offline"}]}}}'
    $reply = $request | & $helper --mcp | Out-String
    if ($reply -notmatch 'offline') { throw "MCP request failed $reply" }
} finally { $env:PINTICK_DATA_DIR = $previous }
if ($store.Load().Tasks.Count -ne 2 -or (Test-Path $memo)) { throw 'MCP used wrong location' }
'PASS offline MCP write'
Move-TestData $root
if ((Test-Path $marker) -or (Get-ChildItem $target) -or (Open-TestStore).Load().Tasks.Count -ne 2) { throw 'Restore failed' }
'PASS return to default directory'
