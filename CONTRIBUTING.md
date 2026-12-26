# 构建与验证

在 Windows 上使用 PowerShell 7.2 以上、.NET 8 运行时和支持 C# 12 的 SDK。从仓库根目录执行以下命令。

```powershell
dotnet run --project Tests/ReleaseChecks/ReleaseChecks.csproj -c Release
./Build/Verify.ps1 -Mode Model
./Tests/ReleaseChecks/CheckPackage.ps1
./Build/Publish.ps1
```

首次构建需要从 NuGet 还原项目依赖。本地已还原后可以用 `./Build/Publish.ps1 -NoRestore`。构建脚本核对版本、入口和文件清单，在 artifacts 生成 CIPX、Portable.zip 和各自的 SHA-256 文件。

## 模块

- Seating 管理名单、轮换、座次、备份和点名匹配。修改格式时保留对早期测试样本的读取测试。
- Views 管理设置窗口、座位表、点名事件和动效。点名联动只使用第三方点名结果，不负责抽取。
- Interop 封装 Windows 窗口行为。Diagnostics 记录运行状态，请勿写入学生信息。
- Tests/Fixtures 是 M2 至 M6 的虚构班级。禁止提交真实班级、运行目录或第三方程序。

## 桌面检查

用专用测试机，HostDir 指向包含 ClassIsland.Desktop.deps.json 的 2.1.0.1 程序目录，PickerFile 指向获准使用的 EntertainingIsland.dll。以下命令会打开独立测试窗口，需在允许相关运行库联网行为的环境操作。

```powershell
./Build/VerifyPicker.ps1 -HostDir $HostDir -PickerFile $PickerFile
./Build/Verify.ps1 -Mode Windows -HostDir $HostDir
```

另用干净宿主核对真实点名通知遮挡、触控、课件焦点、重启后班级与设置保持、计划用尽后保留末期。使用虚构名单。

## 发布

同时更新项目版本、manifest.yml、README、更新日志及工作流中的发布目标。只把已验证的两个发布包和 SHA256SUMS.txt 放入 dist。合并前检查工作流状态。不要用相同版本覆盖已发布的文件。
