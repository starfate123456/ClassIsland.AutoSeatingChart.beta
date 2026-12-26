#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Package)
$ErrorActionPreference = 'Stop'
$file = Get-Item -LiteralPath $Package
if ($file.Extension -ne '.cipx') { throw '需要 .cipx 插件包' }
$target = Join-Path $file.DirectoryName ($file.BaseName + '-Portable.zip')
$temp = $target + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
$guide = Join-Path $PSScriptRoot 'Install.txt'
$names = @('AutoSeatingChart.dll','AutoSeatingChart.deps.json','icon.png','manifest.yml','README.md')
$folder = 'classisland.autoseatingchart'
$expected = @{}
function Get-EntryDigest($entry) {
    $stream = $entry.Open()
    try { (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
    finally { $stream.Dispose() }
}
function New-PortableEntry($archive, [string]$name, $inputStream) {
    $entry = $archive.CreateEntry($name)
    $entry.ExternalAttributes = [int][IO.FileAttributes]::Archive
    $entry.LastWriteTime = [DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
    $outStream = $entry.Open()
    try { $inputStream.CopyTo($outStream) } finally { $outStream.Dispose() }
}
try {
    $source = [IO.Compression.ZipFile]::OpenRead($file.FullName)
    try {
        if ($source.Entries.Count -ne $names.Count -or
            (Compare-Object $names @($source.Entries.FullName) -CaseSensitive)) { throw '原包文件清单异常' }
        foreach ($key in $names) {
            $item = $source.GetEntry($key)
            if (!$item -or !$item.Length) { throw "文件缺失或为空 $key" }
        }
        $reader = [IO.StreamReader]::new($source.GetEntry('manifest.yml').Open())
        try { $manifest = $reader.ReadToEnd() } finally { $reader.Dispose() }
        if ($manifest -cnotmatch '(?m)^id: classisland\.autoseatingchart\s*$' -or
            $manifest -cnotmatch '(?m)^entranceAssembly: "AutoSeatingChart\.dll"\s*$') {
            throw '插件标识或入口不符'
        }
        $archive = [IO.Compression.ZipFile]::Open($temp,[IO.Compression.ZipArchiveMode]::Create,[Text.Encoding]::UTF8)
        try {
            foreach ($name in $names) {
                $entry = $source.GetEntry($name)
                $path = "$folder/$name"
                $expected[$path] = Get-EntryDigest $entry
                $stream = $entry.Open()
                try { New-PortableEntry $archive $path $stream } finally { $stream.Dispose() }
            }
            $expected['先读我.txt'] = (Get-FileHash -LiteralPath $guide).Hash
            $stream = [IO.File]::OpenRead($guide)
            try { New-PortableEntry $archive '先读我.txt' $stream } finally { $stream.Dispose() }
        } finally { $archive.Dispose() }
    } finally { $source.Dispose() }

    $check = [IO.Compression.ZipFile]::OpenRead($temp)
    try {
        if (Compare-Object @($expected.Keys) @($check.Entries.FullName) -CaseSensitive) { throw '免安装包目录异常' }
        foreach ($entry in $check.Entries) {
            if ((Get-EntryDigest $entry) -ne $expected[$entry.FullName]) { throw "文件校验失败 $($entry.FullName)" }
        }
    } finally { $check.Dispose() }
    $sha = (Get-FileHash -LiteralPath $temp).Hash
    "$sha  $([IO.Path]::GetFileName($target))" | Set-Content -LiteralPath "$temp.sha256" -Encoding ascii
    [IO.File]::Move($temp, $target, $true)
    [IO.File]::Move("$temp.sha256", "$target.sha256", $true)
    Write-Host "PASS $target SHA256 $sha"
} finally {
    foreach ($scratch in @($temp, "$temp.sha256")) {
        if (Test-Path -LiteralPath $scratch) { Remove-Item -LiteralPath $scratch }
    }
}
