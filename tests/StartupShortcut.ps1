# Run in PowerShell 7 on Windows after build.ps1. Never use the user's Startup folder.
param([string]$Binary = (Join-Path $PSScriptRoot '..\dist\PinTick.exe'))
$ErrorActionPreference = 'Stop'
$exe = [IO.Path]::GetFullPath((Resolve-Path -LiteralPath $Binary).ProviderPath)
$dir = Join-Path $PSScriptRoot ('..\.verification\startup-' + [guid]::NewGuid().ToString('N'))
$dir = (New-Item -Path $dir -ItemType Directory -Force).FullName
$file = Join-Path $dir 'PinTick.lnk'
$shell = New-Object -ComObject WScript.Shell
$type = [Reflection.Assembly]::LoadFile($exe).GetType('PinTick.StartupShortcut', $true)
$shortcut = [Activator]::CreateInstance($type, [object[]]@([string]$dir))
$repair = $type.GetMethod('RepairAfterMove', [Reflection.BindingFlags]'NonPublic, Instance')

function Test-UnchangedLink([string]$scenario) {
    $before = (Get-FileHash -LiteralPath $file).Hash
    $time = [IO.File]::GetLastWriteTimeUtc($file)
    $repair.Invoke($shortcut, $null)
    if ((Get-FileHash -LiteralPath $file).Hash -ne $before -or [IO.File]::GetLastWriteTimeUtc($file) -ne $time) {
        throw "Unexpected rewrite for $scenario"
    }
    "PASS $scenario"
}

$shortcut.Enabled = $true
if (!$shortcut.Enabled) { throw 'Startup was not enabled' }
Test-UnchangedLink 'correct shortcut'
$shortcut.Enabled = $false
$repair.Invoke($shortcut, $null)
if (Test-Path -LiteralPath $file) { throw 'Opted-out startup was re-enabled' }
'PASS disabled startup'

$shortcut.Enabled = $true
$old = Join-Path $dir 'old copy\PinTick.exe'
$link = $shell.CreateShortcut($file)
$link.TargetPath = $old
$link.WorkingDirectory = Split-Path -Parent $old
$link.Save()
$before = $shell.CreateShortcut($file)
"Before repair: $($before.Description) -> $($before.TargetPath) [$($before.WorkingDirectory)]"
$repair.Invoke($shortcut, $null)
$link = $shell.CreateShortcut($file)
if (!$shortcut.Enabled -or $link.TargetPath -ne $exe -or $link.WorkingDirectory -ne (Split-Path -Parent $exe)) {
    throw "Expected $exe, got $($link.Description) -> $($link.TargetPath) [$($link.WorkingDirectory)]"
}
'PASS missing old directory'
Test-UnchangedLink 'second launch'

foreach ($legacy in 'PinTick · 工作清单','PinTick · ????','PinTick ? ????') {
    $link = $shell.CreateShortcut($file)
    $link.TargetPath = $old
    $link.Description = $legacy
    $link.Save()
    $repair.Invoke($shortcut, $null)
    if (!$shortcut.Enabled -or $shell.CreateShortcut($file).Description -ne 'PinTick - Startup') {
        throw "Legacy shortcut was not repaired: $legacy"
    }
}
'PASS legacy shortcut descriptions across locales'
$link = $shell.CreateShortcut($file)

New-Item -ItemType Directory -Path (Split-Path -Parent $old) | Out-Null
$link.WorkingDirectory = Split-Path -Parent $old
$link.Save()
$repair.Invoke($shortcut, $null)
if ($shell.CreateShortcut($file).WorkingDirectory -ne (Split-Path -Parent $exe)) { throw 'Stale working directory' }
'PASS Windows tracked the target only'

$link = $shell.CreateShortcut($file)
$link.TargetPath = $old
$link.WorkingDirectory = Split-Path -Parent $old
$link.Arguments = '--custom'
$link.Save()
Test-UnchangedLink 'custom arguments'
$link.Arguments = ''
$description = $link.Description
$link.Description = 'Another application'
$link.Save()
Test-UnchangedLink 'unrelated link with the same name'
$link.Description = $description
$link.Save()
$repair.Invoke($shortcut, $null)
if (!$shortcut.Enabled) { throw 'Missing executable was not repaired' }
'PASS moved executable with old folder still present'

Copy-Item -LiteralPath $exe -Destination $old
$link = $shell.CreateShortcut($file)
$link.TargetPath = $old
$link.WorkingDirectory = Split-Path -Parent $old
$link.Save()
Test-UnchangedLink 'another existing copy'

$moved = Join-Path $dir '移动 后'
New-Item -ItemType Directory -Path $moved | Out-Null
$movedExe = Join-Path $moved 'PinTick.exe'
Copy-Item -LiteralPath $exe -Destination $movedExe
$movedType = [Reflection.Assembly]::LoadFile($movedExe).GetType('PinTick.StartupShortcut', $true)
$movedShortcut = [Activator]::CreateInstance($movedType, [object[]]@([string]$dir))
$link = $shell.CreateShortcut($file)
$link.TargetPath = Join-Path $dir 'gone.exe'
$link.Save()
$null = $movedType.GetMethod('RepairAfterMove', [Reflection.BindingFlags]'NonPublic, Instance').Invoke($movedShortcut, $null)
if (!$movedShortcut.Enabled) { throw 'Unicode path was not repaired' }
'PASS new location with Chinese characters and spaces'
