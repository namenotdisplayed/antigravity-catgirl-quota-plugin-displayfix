$ErrorActionPreference='Stop'
$project=Split-Path $PSScriptRoot -Parent
& (Join-Path $project 'build.ps1')
$work=Join-Path ([IO.Path]::GetTempPath()) ('quota-buddy-test-'+[guid]::NewGuid())
$bin=New-Item -ItemType Directory -Path (Join-Path $work 'bin') -Force
try {
    Copy-Item -LiteralPath (Join-Path $project 'assets') -Destination $work -Recurse
    $fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $refs=& (Join-Path $project 'build.ps1') -CompilerReferences
    $exe=Join-Path $bin.FullName 'Regression.exe'
    $srcFiles=(Get-ChildItem -LiteralPath (Join-Path $project 'src') -Filter '*.cs').FullName
    $testFiles=(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs').FullName
    & (Join-Path $fx 'csc.exe') /nologo /codepage:65001 /platform:x64 /optimize+ /main:Regression ('/win32manifest:'+(Join-Path $project 'src\app.manifest')) ('/out:'+$exe) ('/resource:'+(Join-Path $project 'src/WidgetMenu.xaml')+',WidgetMenu.xaml') @refs $srcFiles $testFiles
    if($LASTEXITCODE){throw 'Regression build failed'}
    & $exe (Join-Path $project 'scripts\QuotaBuddy.exe')
    if($LASTEXITCODE){throw 'Regression tests failed'}
} finally {
    $tempRoot=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
    if([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($work)) -eq $tempRoot -and (Split-Path $work -Leaf) -match '^quota-buddy-test-[a-f0-9-]{36}$'){
        Remove-Item -LiteralPath $work -Recurse -Force
    }
}
