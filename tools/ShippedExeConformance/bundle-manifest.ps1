# Lists what a single-file .NET executable holds: path, stored size and SHA-256 of the stored bytes of every bundled file, so two builds whose executables
# differ can be told apart file by file (0.6.1 B6). It only reads the file; nothing is run.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Exe)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$bytes = [System.IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $Exe).Path)

# The host holds the offset of the bundle header in the 8 bytes before this fixed signature (SHA-256 of ".net core bundle").
$signature = [byte[]](0x8b, 0x12, 0x02, 0xb9, 0x6a, 0x61, 0x20, 0x38, 0x72, 0x7b, 0x93, 0x02, 0x14, 0xd7, 0xa0, 0x32,
    0x13, 0xf5, 0xb9, 0xe6, 0xef, 0xae, 0x33, 0x18, 0xee, 0x3b, 0x2d, 0xce, 0x24, 0xb3, 0x6a, 0xae)
$latin = [System.Text.Encoding]::GetEncoding(28591)   # one character per byte, so a string search is a byte search
$at = $latin.GetString($bytes).IndexOf($latin.GetString($signature), [System.StringComparison]::Ordinal)
if ($at -lt 8) { throw 'No single-file bundle signature was found.' }
$headerOffset = [System.BitConverter]::ToInt64($bytes, $at - 8)
if ($headerOffset -le 0 -or $headerOffset -ge $bytes.Length) { throw 'The bundle header offset is outside the file.' }

$stream = [System.IO.MemoryStream]::new($bytes, $false)
$reader = [System.IO.BinaryReader]::new($stream, [System.Text.Encoding]::UTF8)
$stream.Position = $headerOffset
$major = $reader.ReadUInt32()
$null = $reader.ReadUInt32()
$count = $reader.ReadInt32()
$null = $reader.ReadString()                               # bundle id
if ($major -ge 2) { $null = $reader.ReadBytes(8 * 5) }     # deps.json and runtimeconfig.json locations, flags

$sha = [System.Security.Cryptography.SHA256]::Create()
$lines = foreach ($i in 1..$count) {
    $offset = $reader.ReadInt64()
    $size = $reader.ReadInt64()
    $compressed = if ($major -ge 6) { $reader.ReadInt64() } else { 0 }
    $null = $reader.ReadByte()                              # file type
    $path = $reader.ReadString()
    $stored = if ($compressed -ne 0) { $compressed } else { $size }
    $hash = -join ($sha.ComputeHash($bytes, [int]$offset, [int]$stored) | ForEach-Object { $_.ToString('x2') })
    "{0}`t{1}`t{2}" -f $path, $stored, $hash
}

'path' + "`t" + 'stored size' + "`t" + 'sha256'
$lines | Sort-Object
