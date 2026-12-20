param([switch]$CompilerReferences)
$ErrorActionPreference = 'Stop'
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$out = Join-Path $PSScriptRoot 'scripts'
$refs = @('System.dll','System.Core.dll','System.Web.Extensions.dll','System.Xaml.dll','WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll','WPF\UIAutomationClient.dll','WPF\UIAutomationTypes.dll') | ForEach-Object { '/r:' + (Join-Path $fx $_) }
$refs += @('System.Runtime.dll','System.Runtime.InteropServices.WindowsRuntime.dll') | ForEach-Object { '/r:' + (Join-Path $fx $_) }
$refs += @('Windows.Foundation','Windows.Storage','Windows.Media','Windows.System','Windows.Data','Windows.UI') | ForEach-Object { '/r:' + (Join-Path $env:WINDIR ("System32/WinMetadata/$_.winmd")) }
if($CompilerReferences){return $refs}
New-Item -ItemType Directory -Force -Path $out | Out-Null
$srcFiles = (Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs').FullName
& (Join-Path $fx 'csc.exe') /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ ('/win32manifest:' + (Join-Path $PSScriptRoot 'src\app.manifest')) ('/out:' + (Join-Path $out 'QuotaBuddy.exe')) ('/resource:'+(Join-Path $PSScriptRoot 'src/WidgetMenu.xaml')+',WidgetMenu.xaml') @refs $srcFiles
if ($LASTEXITCODE) {throw "Compilation failed ($LASTEXITCODE)"}
