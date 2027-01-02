param(
    [switch]$Initialize,
    [string]$Installer,
    [string]$KeyDirectory = (Join-Path $env:LOCALAPPDATA 'CordPlusBuild'),
    [Security.Cryptography.RSACng]$LocalSigner,
    [switch]$LocalBuild
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Security
$private = Join-Path $KeyDirectory 'release-key.dpapi'
$public = Join-Path $PSScriptRoot '..\src\ReleaseKey.txt'
$scope = [Security.Cryptography.DataProtectionScope]::CurrentUser
$format = [Security.Cryptography.CngKeyBlobFormat]::GenericPrivateBlob
$publicFormat = [Security.Cryptography.CngKeyBlobFormat]::GenericPublicBlob

if ($Initialize) {
    if ((Test-Path -LiteralPath $private) -or (Test-Path -LiteralPath $public)) {
        throw 'A release key already exists. Refusing to replace it.'
    }
    [IO.Directory]::CreateDirectory($KeyDirectory) | Out-Null
    $rsa = [Security.Cryptography.RSACng]::new(3072)
    try {
        $blob = $rsa.Key.Export($format)
        $encrypted = [Security.Cryptography.ProtectedData]::Protect($blob, $null, $scope)
        $stream = [IO.File]::Open($private, 'CreateNew', 'Write', 'None')
        try { $stream.Write($encrypted, 0, $encrypted.Length) } finally { $stream.Dispose() }
        [IO.File]::WriteAllText($public, [Convert]::ToBase64String($rsa.Key.Export($publicFormat)))
        Write-Output "Created a Windows user-protected CordPlus signing key in $KeyDirectory."
    } finally {
        if ($blob) { [Array]::Clear($blob, 0, $blob.Length) }
        $rsa.Dispose()
    }
    return
}

function Write-PackageSignature([string]$Path, [Security.Cryptography.RSACng]$Signer) {
    # One distributable file. The last 384 bytes sign every preceding byte.
    $stream = [IO.File]::Open($Path, 'Open', 'ReadWrite', 'None')
    try {
        $signature = $Signer.SignData($stream, [Security.Cryptography.HashAlgorithmName]::SHA256,
            [Security.Cryptography.RSASignaturePadding]::Pkcs1)
        if ($signature.Length -ne 384) { throw 'Expected RSA-3072.' }
        $stream.Write($signature, 0, $signature.Length)
    } finally { $stream.Dispose() }
}

if ($LocalSigner) {
    if (!$LocalBuild) { throw 'A temporary key is only valid for local builds.' }
    Write-PackageSignature -Path $Installer -Signer $LocalSigner
    return
}
if (!$Installer -or !(Test-Path -LiteralPath $private)) {
    throw "Signing requires the original Windows user and key at $private."
}
$blob = [Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($private), $null, $scope)
try {
    $key = [Security.Cryptography.CngKey]::Import($blob, $format)
    $rsa = [Security.Cryptography.RSACng]::new($key)
    if ([Convert]::ToBase64String($key.Export($publicFormat)) -cne [IO.File]::ReadAllText($public).Trim()) {
        throw 'The signing key does not match the CordPlus public key.'
    }
    Write-PackageSignature -Path $Installer -Signer $rsa
} finally {
    [Array]::Clear($blob, 0, $blob.Length)
    if ($rsa) { $rsa.Dispose() }
    if ($key) { $key.Dispose() }
}
