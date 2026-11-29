# Prints the SHA-256 fingerprint of the bridge source: every *.cs file and manifest.xml, in ordinal
# name order, each as "<name>\n<content>\n" with CRLF read as LF. test/bundle.test.ts computes the
# same value to check that the committed bridge/ bundle was built from the current source.
param([string] $Directory = $PSScriptRoot)

$ErrorActionPreference = 'Stop'
$names = [string[]] @(Get-ChildItem -LiteralPath $Directory -File | Where-Object { $_.Extension -eq '.cs' -or $_.Name -eq 'manifest.xml' } | ForEach-Object Name)
[Array]::Sort($names, [StringComparer]::Ordinal)

$latin1 = [Text.Encoding]::GetEncoding(28591)
$stream = New-Object IO.MemoryStream
foreach ($name in $names) {
    $text = $latin1.GetString([IO.File]::ReadAllBytes((Join-Path $Directory $name))).Replace("`r`n", "`n")
    $bytes = $latin1.GetBytes("$name`n$text`n")
    $stream.Write($bytes, 0, $bytes.Length)
}
$hash = [Security.Cryptography.SHA256]::Create().ComputeHash($stream.ToArray())
($hash | ForEach-Object { $_.ToString('x2') }) -join ''
