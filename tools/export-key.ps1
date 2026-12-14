#requires -Version 7.4
using namespace System.Security.Cryptography
$ErrorActionPreference = 'Stop'
$path = Join-Path $env:LOCALAPPDATA 'CordPlusBuild\release-key.dpapi'
$file = Join-Path $PSScriptRoot 'CordPlus-key.enc'
$scope = [DataProtectionScope]::CurrentUser
function Assert-ReleaseKey([byte[]]$data) {
    $key = [CngKey]::Import($data, [CngKeyBlobFormat]::GenericPrivateBlob)
    try {
        $pub = $key.Export([CngKeyBlobFormat]::GenericPublicBlob)
        if ([Convert]::ToHexString([SHA256]::HashData($pub)) -cne '88B13C89EB852EB141BD931710095043501E760E22C25E3450DFB1D5A3195260') {
            throw 'Klucz nie pasuje do wydania CordPlus 0.4.3.'
        }
    } finally { $key.Dispose() }
}
$blob = $secret = $aes = $derived = $password = $again = $null
try {
    if ([IO.File]::Exists($file)) { throw "Plik już istnieje: $file" }
    $blob = [ProtectedData]::Unprotect([IO.File]::ReadAllBytes($path), $null, $scope)
    Assert-ReleaseKey $blob
    $salt = [RandomNumberGenerator]::GetBytes(16)
    $nonce = [RandomNumberGenerator]::GetBytes(12)
    $password = Read-Host 'Hasło do pliku transportowego (minimum 16 znaków)' -AsSecureString
    if ($password.Length -lt 16) { throw 'Za krótkie hasło.' }
    $secret = [byte[]]::new(2 * $password.Length)
    $ptr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($password)
    try { [Runtime.InteropServices.Marshal]::Copy($ptr, $secret, 0, $secret.Length) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr) }
    $repeat = Read-Host 'Powtórz hasło' -AsSecureString
    $again = [byte[]]::new(2 * $repeat.Length)
    $ptr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($repeat)
    try { [Runtime.InteropServices.Marshal]::Copy($ptr, $again, 0, $again.Length) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr); $repeat.Dispose() }
    if (![CryptographicOperations]::FixedTimeEquals($secret, $again)) { throw 'Hasła są różne.' }
    $derived = [Rfc2898DeriveBytes]::Pbkdf2($secret, $salt, 600000, [HashAlgorithmName]::SHA256, 32)
    $aes = [AesGcm]::new($derived, 16)
    $tag = [byte[]]::new(16)
    $cipher = [byte[]]::new($blob.Length)
    $aes.Encrypt($nonce, $blob, $cipher, $tag)
    $stream = [IO.File]::Open($file, 'CreateNew', 'Write', 'None')
    try {
        foreach ($part in ($salt, $nonce, $tag, $cipher)) { $stream.Write($part, 0, $part.Length) }
    } finally { $stream.Dispose() }
    Write-Output "Zapisano: $file"
} finally {
    foreach ($bytes in ($blob, $secret, $derived, $again)) {
        if ($bytes) { [Array]::Clear($bytes, 0, $bytes.Length) }
    }
    if ($aes) { $aes.Dispose() }
    if ($password) { $password.Dispose() }
}
