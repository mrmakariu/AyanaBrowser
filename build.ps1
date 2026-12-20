param([string]$OutDir=(Join-Path $PSScriptRoot "dist"))
$ErrorActionPreference="Stop"
$OutDir=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutDir)
$publish=Join-Path $OutDir 'App'
New-Item $OutDir -ItemType Directory -Force | Out-Null
if(Test-Path -LiteralPath $publish){throw "Use a fresh output directory for each build."}
Push-Location $PSScriptRoot
try {
    dotnet restore AyanaBrowser.csproj --locked-mode -p:SelfContained=true -p:PublishSingleFile=true
    if($LASTEXITCODE){throw 'Restore failed'}
    dotnet publish AyanaBrowser.csproj --no-restore -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o $publish
    if($LASTEXITCODE){throw 'Publish failed'}
    foreach($name in 'Microsoft.Web.WebView2.Core.xml','Microsoft.Web.WebView2.WinForms.xml'){
        $doc=Join-Path $publish $name
        if(Test-Path -LiteralPath $doc){Remove-Item -LiteralPath $doc}
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive=Join-Path $OutDir 'Payload.zip'
    [IO.Compression.ZipFile]::CreateFromDirectory($publish,$archive,[IO.Compression.CompressionLevel]::Fastest,$false)
    $hash=(Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash
    $code=Join-Path $OutDir 'Payload.cs'
    Set-Content -LiteralPath $code -Encoding UTF8 -Value ('static class Payload {public const string Sha256="'+$hash+'";}')
    $installer=Join-Path $OutDir 'AyanaBrowser-Setup.exe'
    $compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    & $compiler /nologo /target:winexe /codepage:65001 /platform:x64 /optimize+ /win32icon:app.ico /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll /reference:Microsoft.CSharp.dll "/resource:$archive,Payload.zip" "/out:$installer" "installer\Setup.cs" $code
    if($LASTEXITCODE){throw 'Installer build failed'}
    Get-FileHash -LiteralPath $installer,(Join-Path $publish 'AyanaBrowser.exe')
} finally {Pop-Location}
