#requires -Version 7.2
[CmdletBinding()]
param(
    [string]$Results = (Join-Path ([IO.Path]::GetTempPath()) ('ChartTests-' + [guid]::NewGuid())),
    [string]$HostDir,[string]$PickerFile,
    [ValidateSet("Model","Windows","Preview","All")][string]$Mode = 'Model'
)
$ErrorActionPreference='Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE='true'
$project = Split-Path $PSScriptRoot
$tests = [IO.Path]::GetFullPath($Results)
$null=New-Item -ItemType Directory -Force -Path $tests
$dotnet = Split-Path (Get-Command dotnet).Source
$compiler=Join-Path $dotnet "sdk\$(dotnet --version)\Roslyn\bincore\csc.dll"
$core=Get-ChildItem "$dotnet\shared\Microsoft.NETCore.App" -Directory -Filter '8.0.*' |
    Sort-Object {[version]$_.Name} -Descending | Select-Object -First 1
if (!$core -or !(Test-Path $compiler)){throw '需要 .NET 8 运行时及支持 C# 12 的 SDK'}
$refs=Get-ChildItem "$($core.FullName)\System*.dll" -Exclude '*.Native.dll' | ForEach-Object {'-r:'+$_.FullName}
Write-Host "结果目录 $tests"
Push-Location $project
try {
    if (!$HostDir -or !(Test-Path "$HostDir\ClassIsland.Desktop.deps.json")) { throw '请指定 ClassIsland 2.1.0.1 的程序目录' }
    $app=Join-Path $tests ('runtime-' + [guid]::NewGuid())
    $null=New-Item -ItemType Directory -Path $app
    # 只复制运行依赖。隔离配置，不启动 ClassIsland，不向原目录写入文件。
    Copy-Item "$HostDir\*.dll" $app
    $dll='.\bin\Release\net8.0-windows\AutoSeatingChart.dll'
    Copy-Item $dll "$app\AutoSeatingChart.dll" -Force
    $version=[Reflection.AssemblyName]::GetAssemblyName((Resolve-Path $dll)).Version.ToString(3)
    $versionKey="AutoSeatingChart/$version"
    $deps=Get-Content -Raw -Encoding utf8 "$HostDir\ClassIsland.Desktop.deps.json" | ConvertFrom-Json -AsHashtable
    $deps.targets[$deps.runtimeTarget.name][$versionKey]=@{runtime=@{'AutoSeatingChart.dll'=@{}}}
    $deps.libraries[$versionKey]=@{type='project';serviceable=$false;sha512=''}
    $more=Get-ChildItem "$app\Microsoft.Extensions*.dll","$app\ClassIsland.Core.dll","$app\ClassIsland.Shared*.dll","$app\Avalonia*.dll","$app\FluentAvalonia.dll" | ForEach-Object {'-r:'+$_.FullName}
    function Build-TestWindow([string]$Name) {
        dotnet $compiler -nologo -nowarn:1701,1702 -target:exe -out:"$app\$Name.dll" @refs @more "-r:$app\AutoSeatingChart.dll" ".\Tests\$Name.cs"
        if($LASTEXITCODE){throw "编译失败 $Name"}
        $deps | ConvertTo-Json -Depth 40 -Compress | Set-Content "$app\$Name.deps.json" -Encoding utf8
        Copy-Item "$HostDir\ClassIsland.Desktop.runtimeconfig.json" "$app\$Name.runtimeconfig.json"
    }
    Copy-Item -LiteralPath $PickerFile -Destination "$app\EntertainingIsland.dll"
    Copy-Item -LiteralPath .\Tests\Fixtures\M5.json -Destination "$tests\synthetic.json" -Force
    Build-TestWindow 'RollTest'
    dotnet "$app\RollTest.dll" "$tests" 2>&1 | Tee-Object "$tests\roll-test.txt"
    if ($LASTEXITCODE){throw '点名联动测试失败'}
} finally {Pop-Location}
