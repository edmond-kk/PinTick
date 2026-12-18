param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'dist'),
    [string]$Repository = '',
    [string]$Version = '1.8.4'
)

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$source = Join-Path $PSScriptRoot 'src'
if (!$Repository -and (Test-Path -LiteralPath (Join-Path $PSScriptRoot '.git')) -and (Get-Command git -ErrorAction SilentlyContinue)) {
    $origin = git -C $PSScriptRoot config --get remote.origin.url
    if ($origin -match '^(?:https://github\.com/|git@github\.com:|ssh://git@github\.com/)([\w.-]+/[\w.-]+?)(?:\.git)?/?$') {
        $Repository = $Matches[1]
    }
}
if ($Repository -and $Repository -cnotmatch '^[a-zA-Z0-9-]+/[a-zA-Z0-9_-][a-zA-Z0-9_.-]*\z') {
    throw 'Repository must be a GitHub owner/repository name.'
}
if ($Version -cnotmatch '^(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\z' -or
    ($Version.Split('.') | Where-Object { [int]$_ -gt 65534 })) {
    throw 'Version must be a numeric major.minor.patch version.'
}
$compiler = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    throw '.NET Framework 4.x Windows compiler is missing.'
}

New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$OutputDirectory = (Resolve-Path -LiteralPath $OutputDirectory).ProviderPath
$file = Join-Path $OutputDirectory 'PinTick.exe'
$references = @(
    'System.Xaml.dll'
    'System.Runtime.Serialization.dll'
    'System.Web.Extensions.dll'
    'System.Drawing.dll'
    'System.Net.Http.dll'
    'System.Windows.Forms.dll'
    'WPF\WindowsBase.dll'
    'WPF\PresentationCore.dll'
    'WPF\PresentationFramework.dll'
) | ForEach-Object { '/reference:' + (Join-Path $framework $_) }
$sources = Get-ChildItem -LiteralPath $source -Filter '*.cs' -File | Select-Object -ExpandProperty FullName
$options = @(
    '/nologo'
    '/target:winexe'
    '/platform:anycpu'
    '/codepage:65001'
    '/optimize+'
    '/warnaserror+'
    "/out:$file"
    ('/win32manifest:' + (Join-Path $source 'app.manifest'))
    ('/win32icon:' + (Join-Path $source 'PinTick.ico'))
    ('/resource:' + (Join-Path $source 'PinTick.ico') + ',PinTick.ico')
    ('/resource:' + (Join-Path $source 'Board.xaml') + ',Board.xaml')
    ('/resource:' + (Join-Path $source 'Menus.xaml') + ',Menus.xaml')
    ('/resource:' + (Join-Path $source 'Palette.xaml') + ',Palette.xaml')
    ('/resource:' + (Join-Path $source 'Preferences.xaml') + ',Preferences.xaml')
    ('/resource:' + (Join-Path $source 'Archive.xaml') + ',Archive.xaml')
    ('/resource:' + (Join-Path $source 'TaskEditor.xaml') + ',TaskEditor.xaml')
    ('/resource:' + (Join-Path $source 'Codex\skills\pintick\SKILL.md') + ',PinTick.SKILL.md')
    ('/resource:' + (Join-Path $source 'Codex\tools.json') + ',PinTick.tools.json')
)
foreach ($name in 'GPT','Claude','DeepSeek','Gemini') {
    $options += '/resource:' + (Join-Path $source "Wallpapers\$name.png") + ",Wallpapers.$name.png"
}
$metadata = Join-Path $OutputDirectory ('Release-' + [guid]::NewGuid().ToString('N') + '.cs')
try {
    $attributes = @(
        'using System.Reflection;'
        ('[assembly: AssemblyVersion("' + $Version + '.0")]')
        ('[assembly: AssemblyFileVersion("' + $Version + '.0")]')
        ('[assembly: AssemblyMetadata("PinTickRepository", "' + $Repository + '")]')
    )
    [IO.File]::WriteAllLines($metadata, [string[]]$attributes)
    & $compiler @options @references @sources $metadata
    if ($LASTEXITCODE -ne 0) {
        throw "Build failed with exit code $LASTEXITCODE."
    }
} finally {
    [IO.File]::Delete($metadata)
}
Get-Item -LiteralPath $file
