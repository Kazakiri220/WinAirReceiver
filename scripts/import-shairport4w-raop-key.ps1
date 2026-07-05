param(
    [string]$Shairport4wRoot = "G:\git repositories\Shairport4w",
    [string]$OutFile = ".\.secrets\raop-key.b64"
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$source = Join-Path $Shairport4wRoot "src\Shairport4w.cpp"
if (-not (Test-Path -LiteralPath $source)) {
    throw "Could not find Shairport4w.cpp at $source"
}

$text = Get-Content -LiteralPath $source -Raw
$start = $text.IndexOf('strPrivateKey')
if ($start -lt 0) {
    throw "Could not locate strPrivateKey in $source"
}

$end = $text.IndexOf('static bool digest_ok', $start)
if ($end -lt 0) {
    throw "Could not locate end of strPrivateKey block in $source"
}

$block = $text.Substring($start, $end - $start)
$matches = [regex]::Matches($block, '"([A-Za-z0-9+/=]+)"')
if ($matches.Count -eq 0) {
    throw "No base64 string fragments found in strPrivateKey block."
}

$key = ($matches | ForEach-Object { $_.Groups[1].Value }) -join ''
try {
    [Convert]::FromBase64String($key) | Out-Null
} catch {
    throw "Extracted key is not valid base64."
}

$resolvedOutFile = if ([System.IO.Path]::IsPathRooted($OutFile)) { $OutFile } else { Join-Path $repo $OutFile }
$dir = Split-Path -Parent $resolvedOutFile
New-Item -ItemType Directory -Force -Path $dir | Out-Null
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($resolvedOutFile, $key, $utf8NoBom)
Write-Host "Wrote local RAOP key blob to $resolvedOutFile"
Write-Host "This file is under .secrets/ and must not be committed."