param([switch]$NoExplorer)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot

$root = Join-Path $PSScriptRoot '..\..'
if (Test-Path -LiteralPath "$root\tools\release.py") {
    throw 'Build from a verified source export.'
}
$checker = Join-Path $root 'tools\check-eula.ps1'
if (Test-Path -LiteralPath $checker -PathType Leaf) {
    & pwsh -NoProfile -File $checker
    if ($LASTEXITCODE -ne 0) { throw "EULA check failed ($LASTEXITCODE). Resolve it before building." }
} elseif (Test-Path -LiteralPath @("$root\AGENTS.md", "$root\EULA-REVIEW.md") | Where-Object { $_ }) {
    throw 'Missing required tools\check-eula.ps1.'
}

$sdks = & dotnet --list-sdks
if ($LASTEXITCODE -ne 0 -or !($sdks -match '^1[0-9]\.')) {
    throw 'Install the .NET 10 SDK from https://dotnet.microsoft.com/download/dotnet/10.0'
}
$cli = Get-Command macrodeck-plugin -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
if (!$cli) { throw 'Install the Macro Deck CLI first: dotnet tool install --global MacroDeck.Plugin.Cli --prerelease' }

$source = Join-Path $PSScriptRoot 'src\LandMark.MacroDeck'
$project = [xml](Get-Content -LiteralPath "$source\LandMark.MacroDeck.csproj" -Raw)
$version = $project.Project.PropertyGroup.Version
$id = 'io.github.jaredc01.landmark'
$entry = 'runtimes/win-x64/LandMark.MacroDeck.dll'
if ($version -isnot [string] -or $version -cnotmatch '\A\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?\z') {
    throw 'Expected a single plugin version in the project.'
}

function Assert-PluginManifest($manifest) {
    if ($manifest.id -isnot [string] -or $manifest.id -cne $id -or
        $manifest.version -isnot [string] -or $manifest.version -cne $version -or
        $manifest.entrypoints.'win-x64'.executable -cne $entry) {
        throw "Expected $id $version with entry point $entry."
    }
}

# True when the plugin's pipe is exactly "LandMark.Command." + the user name, with nothing appended.
# Finds that literal in the #US heap, then checks that every load of it is followed only by two calls
# (user name, concatenation) and a return.
function Test-PipeName([byte[]]$dll) {
    $latin = [Text.Encoding]::GetEncoding(28591)
    $text = $latin.GetString($dll)
    $root = $text.IndexOf('BSJB', [StringComparison]::Ordinal)
    if ($root -lt 0 -or $text.IndexOf('BSJB', $root + 1, [StringComparison]::Ordinal) -ge 0) { return $false }
    $pos = $root + 18 + [BitConverter]::ToInt32($dll, $root + 12)
    $count = [BitConverter]::ToUInt16($dll, $pos)
    $pos += 2
    $heap = -1
    $size = 0
    for ($i = 0; $i -lt $count; $i++) {
        $offset = [BitConverter]::ToInt32($dll, $pos)
        $length = [BitConverter]::ToInt32($dll, $pos + 4)
        $end = [Array]::IndexOf($dll, [byte]0, $pos + 8)
        $name = $latin.GetString($dll, $pos + 8, $end - $pos - 8)
        $pos += 8 + (($end - $pos - 8 + 4) -band -4)
        if ($name -ceq '#US') { $heap = $root + $offset; $size = $length }
    }
    if ($heap -lt 0) { return $false }
    $chars = [Text.Encoding]::Unicode.GetBytes('LandMark.Command.')
    $literal = $latin.GetString([byte[]](@($chars.Length + 1) + $chars + @(0)))
    $at = $text.IndexOf($literal, $heap, $size, [StringComparison]::Ordinal)
    if ($at -le $heap) { return $false }
    if ($text.IndexOf($literal, $at + 1, $heap + $size - $at - 1, [StringComparison]::Ordinal) -ge 0) { return $false }
    $ldstr = [regex]::Escape($latin.GetString([byte[]](@(0x72) + [BitConverter]::GetBytes([int](0x70000000 -bor ($at - $heap))))))
    $call = '\x28[\s\S]{3}\x0a'  # MemberRef only: Environment.UserName, then string.Concat
    $loads = [regex]::Matches($text, $ldstr).Count
    return $loads -gt 0 -and [regex]::Matches($text, $ldstr + $call + $call + '\x2a').Count -eq $loads
}

Assert-PluginManifest (Get-Content -LiteralPath "$source\manifest.json" -Raw -Encoding UTF8 | ConvertFrom-Json)

# Never leave an older package of this version where a failed rebuild could be mistaken for it.
$name = "$id-$version.macroDeckPlugin"
$output = Join-Path $PSScriptRoot 'output'
$destination = Join-Path $output $name
if (Test-Path -LiteralPath $destination) { Remove-Item -LiteralPath $destination -Force }

# Never reuse a prior CLI output directory, even on a retry of the same version.
$stage = Join-Path $PSScriptRoot "artifacts\$([guid]::NewGuid())"
[void][IO.Directory]::CreateDirectory($stage)
Push-Location -LiteralPath $source
try {
    & $cli.Source build --output $stage --force
    if ($LASTEXITCODE -ne 0) { throw "Plugin build failed ($LASTEXITCODE)." }
} finally {
    Pop-Location
}

$packages = @(Get-ChildItem -LiteralPath $stage -File -Force -Filter '*.macroDeckPlugin')
if ($packages.Count -ne 1 -or $packages[0].Name -cne $name) {
    throw "Expected exactly one new package named $name."
}
$package = $packages[0].FullName
& $cli.Source validate --artifact $package
if ($LASTEXITCODE -ne 0) { throw "Plugin validation failed ($LASTEXITCODE)." }

Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($package)
try {
    if ($zip.Entries | Where-Object { $_.FullName -match '\.(pdb|log|cs|ps1|md)$|(^|/)(settings|launchSettings|secrets)\.json$' }) {
        throw 'Unexpected development files in plugin package.'
    }
    foreach ($path in @('manifest.json', $entry)) {
        if (@($zip.Entries | Where-Object { $_.FullName -eq $path }).Count -ne 1 -or !$zip.GetEntry($path)) {
            throw "Missing or ambiguous package entry: $path"
        }
    }
    $reader = [IO.StreamReader]::new($zip.GetEntry('manifest.json').Open())
    try { Assert-PluginManifest ($reader.ReadToEnd() | ConvertFrom-Json) }
    finally { $reader.Dispose() }
    # Verify that this package contains the DLL produced by the current build, in its release profile.
    $stream = $zip.GetEntry($entry).Open()
    $buffer = [IO.MemoryStream]::new()
    try {
        $stream.CopyTo($buffer)
        $bytes = $buffer.ToArray()
        $strings = [Text.Encoding]::ASCII.GetString($bytes).Replace([string][char]0, '')
        if (!$strings.Contains('LandMark.Command.') -or !$strings.Contains('landmark_running') -or
            $strings.Contains('.Debug.Demo') -or $strings.Contains('PluginDevelopment')) {
            throw 'Unexpected plugin build profile.'
        }
        if (!(Test-PipeName $bytes)) { throw 'The plugin must use the standard LandMark command pipe.' }
        $buffer.Position = 0
        if ((Get-FileHash -InputStream $buffer).Hash -ne
            (Get-FileHash -LiteralPath "$source\bin\publish\win-x64\LandMark.MacroDeck.dll").Hash) {
            throw 'Packaged DLL differs from the build output.'
        }
    } finally {
        $stream.Dispose()
        $buffer.Dispose()
    }
} finally {
    $zip.Dispose()
}

[void][IO.Directory]::CreateDirectory($output)
[IO.File]::Copy($package, $destination, $true)
if ((Get-FileHash -LiteralPath $package).Hash -ne (Get-FileHash -LiteralPath $destination).Hash) {
    Remove-Item -LiteralPath $destination -Force
    throw 'Package copy verification failed.'
}
Write-Host "Done. The plugin package is in $destination"
if (!$NoExplorer) { Start-Process explorer.exe -ArgumentList ('/select,"{0}"' -f $destination) }
