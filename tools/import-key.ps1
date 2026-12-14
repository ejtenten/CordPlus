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
    $raw = [IO.File]::ReadAllBytes($file)
    if ($raw.Length -le 44) { throw 'Niepełny plik.' }
    [byte[]]$salt = $raw[0..15]
    [byte[]]$nonce = $raw[16..27]
    [byte[]]$tag = $raw[28..43]
    [byte[]]$cipher = $raw[44..($raw.Length - 1)]
    $password = Read-Host 'Hasło do pliku transportowego (minimum 16 znaków)' -AsSecureString
    if ($password.Length -lt 16) { throw 'Za krótkie hasło.' }
    $secret = [byte[]]::new(2 * $password.Length)
    $ptr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($password)
    try { [Runtime.InteropServices.Marshal]::Copy($ptr, $secret, 0, $secret.Length) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr) }

    $derived = [Rfc2898DeriveBytes]::Pbkdf2($secret, $salt, 600000, [HashAlgorithmName]::SHA256, 32)
    $aes = [AesGcm]::new($derived, 16)
    $blob = [byte[]]::new($cipher.Length)
    try { $aes.Decrypt($nonce, $cipher, $tag, $blob) }
    catch [CryptographicException] { throw 'Błędne hasło lub uszkodzony plik.' }
    Assert-ReleaseKey $blob
    $protected = [ProtectedData]::Protect($blob, $null, $scope)
    [IO.Directory]::CreateDirectory((Split-Path $path)) | Out-Null
    $tmp = "$path.$([guid]::NewGuid()).tmp"
    try {
        [IO.File]::WriteAllBytes($tmp, $protected)
        $check = [ProtectedData]::Unprotect([IO.File]::ReadAllBytes($tmp), $null, $scope)
        try { Assert-ReleaseKey $check } finally { [Array]::Clear($check, 0, $check.Length) }
        if ([IO.File]::Exists($path)) {
            $backup = "$path.$([guid]::NewGuid()).bak"
            [IO.File]::Replace($tmp, $path, $backup)
            Write-Output "Kopia poprzedniego pliku: $backup"
        } else { [IO.File]::Move($tmp, $path) }
    } finally { [IO.File]::Delete($tmp) }
    Write-Output "Zaimportowano klucz: $path"
} finally {
    foreach ($bytes in ($blob, $secret, $derived, $again)) {
        if ($bytes) { [Array]::Clear($bytes, 0, $bytes.Length) }
    }
    if ($aes) { $aes.Dispose() }
    if ($password) { $password.Dispose() }
}
