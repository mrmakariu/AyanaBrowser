param([Parameter(Mandatory=$true)][string]$ExtensionPath)
$ErrorActionPreference='Stop'
$env:AYANA_TEST_EXTENSION=(Resolve-Path -LiteralPath $ExtensionPath).Path
if(!(Test-Path (Join-Path $env:AYANA_TEST_EXTENSION 'manifest.json'))){throw "Missing manifest.json"}
$src=(Get-Item $PSScriptRoot).Parent.FullName
$tmp=Join-Path ([IO.Path]::GetTempPath()) ('Ayana-Extension-'+[Guid]::NewGuid().ToString('N'))
New-Item $tmp -ItemType Directory | Out-Null
Copy-Item "$src\*.cs","$src\*.csproj","$src\app.ico","$src\packages.lock.json" -Exclude Checks.cs,WorkspaceTests.cs,SeriesTests.cs,SceneTests.cs,MemoryTests.cs -Destination $tmp
Copy-Item "$src\ui" -Destination $tmp -Recurse
Copy-Item "$PSScriptRoot\Extensions.cs" (Join-Path $tmp 'Smoke.cs') -Force
Push-Location $tmp
try{
    dotnet build -c Release -p:RestoreLockedMode=true -p:SelfContained=true -p:PublishSingleFile=true -v:q
    if($LASTEXITCODE){throw 'build failed'}
    $bin=Join-Path $tmp 'bin\Release\net8.0-windows\win-x64'
    $p=Start-Process -FilePath (Join-Path $bin 'AyanaBrowser.exe') -ArgumentList '--selftest' -PassThru -Wait -WindowStyle Hidden
    Get-Content -LiteralPath (Join-Path $bin 'selftest.log')
    if($p.ExitCode){throw 'Test failed'}
}finally{Pop-Location}
