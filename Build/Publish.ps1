#requires -Version 7.2
[CmdletBinding()]
param(
    [switch]$NoRestore,
    [string]$Output = (Join-Path $PSScriptRoot '..\artifacts')
)
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = 'true'
$Output = [IO.Path]::GetFullPath($Output)
$null = New-Item -ItemType Directory -Path $Output -Force
Push-Location (Split-Path $PSScriptRoot)
try {
    # SDK 使用 cipx 作为临时打包目录。若里面有其他文件，保护原有内容。
    if (Test-Path .\cipx) {
        $foreign = Get-ChildItem .\cipx -Force | Where-Object Name -ne 'AutoSeatingChart.cipx'
        if ($foreign) { throw '请将自存文件移出 SDK 的 cipx 临时目录再打包。' }
    }
    $options = @('build','.\AutoSeatingChart.csproj','-c','Release','-m:1',
        '-p:TargetPlatformMoniker=Windows%2CVersion=7.0','-p:UseSharedCompilation=false',
        '-p:DebugType=None','-p:DebugSymbols=false','-p:CreateCipx=true','-p:GenerateHashSummary=false')
    if ($NoRestore) { $options += '--no-restore' }
    dotnet @options 2>&1 | Tee-Object (Join-Path $Output 'release-build.txt') | Out-Host
    if ($LASTEXITCODE) { throw 'Release 构建失败' }
    $bin = Resolve-Path .\bin\Release\net8.0-windows
    $version = [Reflection.AssemblyName]::GetAssemblyName("$bin\AutoSeatingChart.dll").Version
    $base = "AutoSeatingChart-$($version.ToString(3))"
    $manifest = Get-Content "$bin\manifest.yml" -Raw -Encoding utf8
    if ($manifest -notmatch '(?m)^id: classisland\.autoseatingchart\s*$' -or
        $manifest -notmatch "(?m)^version: $([regex]::Escape($version.ToString()))\s*$" -or
        $manifest -notmatch '(?m)^entranceAssembly: "AutoSeatingChart\.dll"\s*$') {
        throw '版本、插件标识或入口文件不匹配'
    }
    $inputFile = (Resolve-Path '.\cipx\AutoSeatingChart.cipx').Path
    $pkg = [IO.Compression.ZipFile]::OpenRead($inputFile)
    try {
        $required = @('AutoSeatingChart.dll','AutoSeatingChart.deps.json','manifest.yml','icon.png','README.md')
        if (Compare-Object $required @($pkg.Entries.FullName) -CaseSensitive) {
            throw '包内容异常，请检查是否混入其他文件，或缺少必需文件。'
        }
        foreach ($entry in $pkg.Entries) {
            $stream = $entry.Open()
            try { $hash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
            finally { $stream.Dispose() }
            if ($hash -ne (Get-FileHash (Join-Path $bin $entry.Name)).Hash) { throw $entry.Name }
        }
    } finally { $pkg.Dispose() }
    $file = Join-Path $Output "$base.cipx"
    Copy-Item $inputFile $file -Force
    (Get-Item -LiteralPath $file).IsReadOnly = $false
    & "$PSScriptRoot\ExportPortable.ps1" -Package $file
    $sha = (Get-FileHash $file).Hash
    "$sha  $base.cipx" | Set-Content "$file.sha256" -Encoding ascii
    Write-Host "PASS $version · $file · SHA256 $sha"
} finally {
    Pop-Location
}
