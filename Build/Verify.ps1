#requires -Version 7.2
[CmdletBinding()]
param(
    [string]$Results = (Join-Path ([IO.Path]::GetTempPath()) ('ChartTests-' + [guid]::NewGuid())),
    [string]$HostDir,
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
    if ($Mode -in 'Model','All') {
        $temp=Join-Path $tests ([guid]::NewGuid().ToString())
        $files=Get-ChildItem .\Seating\*.cs | ForEach-Object FullName
        dotnet $compiler -nologo -optimize+ -nullable:enable -target:exe -out:"$tests\CheckClassroom.dll" @refs .\Tests\Global.cs .\Tests\CheckClassroom.cs @files
        if ($LASTEXITCODE) { throw '模型测试编译失败' }
        '{"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}' |
            Set-Content "$tests\CheckClassroom.runtimeconfig.json" -Encoding utf8
        $fixtures=2..6 | ForEach-Object {".\Tests\Fixtures\M$_.json"}
        dotnet "$tests\CheckClassroom.dll" "$temp\instance" "$temp\demo" @fixtures |
            Tee-Object "$tests\results.txt" | Select-Object -Last 5
        if($LASTEXITCODE){ throw '模型检查未通过' }
        Copy-Item "$temp\demo\classroom.json" "$tests\example.json" -Force
        $passed=@(Get-Content "$tests\results.txt" | Where-Object {$_ -match '^PASS'}).Count
        Write-Host "PASS $passed checks"
    }
    if ($Mode -eq 'Model') { return }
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
    $example=if(Test-Path "$tests\example.json"){"$tests\example.json"}else{".\Tests\Fixtures\M5.json"}
    if ($Mode -in 'Windows','All') {
        Build-TestWindow 'LocalViews'
        $view=Join-Path $tests 'view'
        $null=New-Item -ItemType Directory -Path $view -Force
        (Get-Content -Raw $example | ConvertFrom-Json).Students.Name | Set-Content -Encoding utf8 "$view\roster.txt"
        function Invoke-LocalView([string]$phase) {
            dotnet "$app\LocalViews.dll" "$view" "$state" "$phase" 2>&1 | Tee-Object -FilePath "$view\$phase-test.txt"
            if($LASTEXITCODE){throw "窗口验证失败 $phase"}
            Copy-Item "$state\island.log" -Destination "$view\$phase-island.log" -Force
        }
        $state="$view\state-"+[guid]::NewGuid().ToString()
        Invoke-LocalView 'initial'
        $hash=(Get-FileHash "$state\classroom.json").Hash
        Invoke-LocalView 'restart'
        if($hash -ne (Get-FileHash "$state\classroom.json").Hash){throw '重启后数据意外改变'}
        'PASS SHA-256 unchanged after restart and 10 openings' | Tee-Object "$view\persist.txt"
        $state="$view\state-"+[guid]::NewGuid().ToString()
        Invoke-LocalView 'tools'
        & "$PSScriptRoot\Measure.ps1" -Results $tests
    }
    if ($Mode -in 'Preview','All') {
        Build-TestWindow 'MotionDemo'
        $view=Join-Path $tests 'frames'
        $sample=Join-Path $view ([guid]::NewGuid().ToString())
        $null=New-Item -Path $sample -ItemType Directory -Force
        Copy-Item $example "$sample\classroom.json"
        dotnet "$app\MotionDemo.dll" "$view" "$sample" "motion" 2>&1 | Tee-Object "$view\demo-test.txt"
        if($LASTEXITCODE){throw '预览检查未通过'}
    }
} finally {
    Pop-Location
}
