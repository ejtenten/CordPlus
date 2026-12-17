#requires -Version 7.3
# Optional build input. No extraction to the user's Discord installation.
$ErrorActionPreference = 'Stop'
$directory = Join-Path (Split-Path $PSScriptRoot) '.work'
New-Item -ItemType Directory -Force -Path $directory | Out-Null
$original = Join-Path $directory 'phoenix-2.0.101321.original'
$expected = 'fac6bd3e5632a0a7f4cd810a9b1db23590eda81123a78bdd0446c4794746d1bc'
if (Test-Path -LiteralPath $original) {
    if ((Get-FileHash -LiteralPath $original).Hash -ne $expected) { throw 'Existing Phoenix reference is invalid.' }
    return $original
}
$archive = Join-Path $directory 'phoenix-2.0.101321.distro'
$url = 'https://stable.dl2.discordapp.net/distro/phoenix/stable/win/x64/2.0.101321/full.distro'
if (!(Test-Path -LiteralPath $archive)) {
    Invoke-WebRequest -Uri $url -OutFile $archive -MaximumRedirection 0
}
if ((Get-FileHash -LiteralPath $archive).Hash -ne '4d138bbaa391a1bc0a0e2a149e95e6aa533d0e02fc0fccbf897afd1119cb7c1f') {
    throw 'Unexpected Discord archive. Check the cached .distro file.'
}
$temp = Join-Path $directory ([guid]::NewGuid().ToString('N') + '.tmp')
$stream = [IO.File]::OpenRead($archive)
try {
    $br = [IO.Compression.BrotliStream]::new($stream, [IO.Compression.CompressionMode]::Decompress)
    $tar = [System.Formats.Tar.TarReader]::new($br)
    try {
        while ($entry = $tar.GetNextEntry()) {
            if ($entry.Name -cne 'files/Discord.exe' -or $entry.Length -ne 502441400) { continue }
            $output = [IO.File]::Open($temp, [IO.FileMode]::CreateNew)
            try { $entry.DataStream.CopyTo($output) } finally { $output.Dispose() }
            break
        }
    } finally { $tar.Dispose(); $br.Dispose() }
    if ((Get-FileHash -LiteralPath $temp).Hash -ne $expected) { throw 'Invalid original Phoenix image.' }
    [IO.File]::Move($temp, $original)
    $original
} finally {
    $stream.Dispose()
    if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) }
}
