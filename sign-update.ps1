# Run in PowerShell 7 under the Windows account that owns the release key.
param([Parameter(Mandatory=$true)][string]$AppFolder)
$ErrorActionPreference='Stop'
$exe=Get-Item -LiteralPath (Join-Path $AppFolder 'AyanaBrowser.exe')
$version=$exe.VersionInfo.ProductVersion.Split('+')[0]
if($version -notmatch '^\d+\.\d+\.\d+$'){throw 'Expected stable x.y.z version'}
$keyName='AyanaBrowser/mrmakariu/UpdateSigning/v1'
if(![Security.Cryptography.CngKey]::Exists($keyName)){throw 'Release signing key unavailable. Refusing to replace the trusted key.'}
$key=[Security.Cryptography.CngKey]::Open($keyName)
$signer=[Security.Cryptography.ECDsaCng]::new($key)
try{
    $public=[Convert]::ToBase64String($signer.ExportSubjectPublicKeyInfo())
    if(!(Get-Content (Join-Path $PSScriptRoot 'Updates.cs') -Raw).Contains($public)){throw 'Wrong signing key'}
    $hash=(Get-FileHash -LiteralPath $exe.FullName -Algorithm SHA256).Hash
    $message=[Text.Encoding]::ASCII.GetBytes("AyanaBrowser/win-x64/v1|$version|$($exe.Length)|$hash")
    $signature=$signer.SignData($message,[Security.Cryptography.HashAlgorithmName]::SHA256)
    $info=[ordered]@{version=$version;size=$exe.Length;sha256=$hash;signature=[Convert]::ToBase64String($signature)}
    [IO.File]::WriteAllText((Join-Path $exe.DirectoryName 'update.json'),($info|ConvertTo-Json -Compress),[Text.UTF8Encoding]::new($false))
}finally{$signer.Dispose();$key.Dispose()}
