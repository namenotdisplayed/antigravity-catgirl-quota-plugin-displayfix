$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'tests/run.ps1')
$manifest = Get-Content -Raw -Encoding UTF8 (Join-Path $PSScriptRoot 'plugin.json') | ConvertFrom-Json
$name = '{0}-{1}-windows-x64.zip' -f $manifest.name,$manifest.version
$out = New-Item -ItemType Directory -Force -Path (Join-Path $PSScriptRoot 'dist')
$target = Join-Path $out.FullName $name
$temp = Join-Path $out.FullName ([guid]::NewGuid().ToString('N')+'.tmp')
Add-Type -AssemblyName System.IO.Compression.FileSystem
try {
    $zip = [IO.Compression.ZipFile]::Open($temp,'Create')
    try {
        $files = @('LICENSE','THIRD_PARTY_NOTICES.md','plugin.json','hooks.json','mcp_config.json','README.md','HANDOFF.md','scripts/QuotaBuddy.exe','docs/preview.png','docs/crawler-preview.gif')
        $assetRoot = Join-Path $PSScriptRoot 'assets'
        $files += Get-ChildItem -File -Recurse -LiteralPath $assetRoot | ForEach-Object {
            'assets/'+$_.FullName.Substring($assetRoot.Length+1).Replace('\','/')
        }
        foreach ($entry in $files) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,(Join-Path $PSScriptRoot $entry),$entry)
        }
    } finally { $zip.Dispose() }
    Move-Item -LiteralPath $temp -Destination $target -Force
    $digest = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText($target+'.sha256',"$digest  $name`n")
    Write-Output $target
} finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
}
