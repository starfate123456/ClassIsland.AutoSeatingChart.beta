#requires -Version 7.2
$ErrorActionPreference = 'Stop'
$build = Join-Path $PSScriptRoot '../../Build/ExportPortable.ps1'
$dir = Join-Path ([IO.Path]::GetTempPath()) ('AutoSeatingChart-' + [guid]::NewGuid().ToString('N'))
$inputs = Join-Path $dir 'payload'
$null = New-Item -ItemType Directory -Path $inputs
$pkg = Join-Path $dir 'chart.cipx'
$zip = Join-Path $dir 'chart-Portable.zip'
try {
    foreach ($file in @('AutoSeatingChart.dll','AutoSeatingChart.deps.json','icon.png','README.md')) {
        Set-Content -LiteralPath (Join-Path $inputs $file) -Value "fixture $file"
    }
    @('id: classisland.autoseatingchart','entranceAssembly: "AutoSeatingChart.dll"') |
        Set-Content -LiteralPath "$inputs/manifest.yml"
    [IO.Compression.ZipFile]::CreateFromDirectory($inputs, $pkg)
    (Get-Item -LiteralPath $pkg).IsReadOnly = $true
    & $build -Package $pkg
    if (!(Get-Item -LiteralPath $pkg).IsReadOnly) { throw 'Input changed' }
    $hash = (Get-FileHash -LiteralPath $zip).Hash
    if ((Get-Content -LiteralPath "$zip.sha256") -ne "$hash  chart-Portable.zip") { throw 'Digest mismatch' }
    & $build -Package $pkg
    if ((Get-FileHash -LiteralPath $zip).Hash -ne $hash) { throw 'Unstable output' }
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, "$dir/check")
    foreach ($item in Get-ChildItem -LiteralPath $inputs -File) {
        $out = Get-Item -LiteralPath "$dir/check/classisland.autoseatingchart/$($item.Name)"
        if ($out.IsReadOnly -or (Get-FileHash $out.FullName).Hash -ne (Get-FileHash $item.FullName).Hash) {
            throw "Invalid output $($item.Name)"
        }
    }
    if (!(Test-Path -LiteralPath "$dir/check/先读我.txt")) { throw 'Missing guide' }
    (Get-Item -LiteralPath $pkg).IsReadOnly = $false
    $archive = [IO.Compression.ZipFile]::Open($pkg, [IO.Compression.ZipArchiveMode]::Update)
    try { $null = $archive.CreateEntry('classroom.json') } finally { $archive.Dispose() }
    $rejected = $false
    try { & $build -Package $pkg } catch {
        if ($_.Exception.Message -ne '原包文件清单异常') { throw }
        $rejected = $true
    }
    if (!$rejected -or (Get-FileHash -LiteralPath $zip).Hash -ne $hash) { throw 'Rejected input replaced package' }
    Write-Host 'PASS portable package checks'
} finally {
    $resolved = (Resolve-Path -LiteralPath $dir).Path
    if ($resolved -eq [IO.Path]::GetFullPath($dir) -and
        [IO.Path]::GetFileName($resolved) -match '^AutoSeatingChart-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
