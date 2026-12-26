# 构建、测试与校验

## 构建 Windows x64 版本

需要 Windows x64、.NET Framework 4.8 系列及 64 位 Framework 自带的 MSBuild、C# 编译器和 WPF 程序集。运行时使用 Windows 系统目录中的 `winsqlite3.dll`。项目不需要下载 NuGet 包。

在仓库根目录打开 Windows PowerShell，执行以下命令。

```powershell
$msbuild = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe'
& $msbuild '.\src\启动哨兵.csproj' /t:Rebuild /p:Configuration=Release /nologo
if ($LASTEXITCODE -ne 0) { throw '构建失败' }
```

输出为 `src\bin\Release\启动哨兵.exe`。把它和 `docs\使用说明.txt` 放入个人可写目录即可使用。程序首次运行会在同级目录创建 `Data`。打包时从空目录收集这两个文件，避免带入运行数据。

## 运行测试

在允许执行已审阅本地脚本的 PowerShell 环境中，从仓库根目录运行以下命令。

```powershell
.\tests\RunTests.ps1
```

测试使用临时编译的独立入口，全部工作文件写入仓库下的 `.test-work`，不需要运行正式的托盘程序。需要支持 WPF 的 Windows 桌面会话。测试夹具不会在系统启动文件夹、注册表、服务或计划任务中写入模拟启动项。

| 测试组 | 主要覆盖范围 |
| --- | --- |
| `check` | 入口解析、命令脱敏、配置比对、本地加密、临时目录监听和界面布局 |
| `counts` | 采样去重、软件匹配、跨日统计、排序、暂停与设置恢复 |
| `portable` | 目录、进程互斥、损坏记录、首次启动隐私和图标缓存 |
| `preview` | 软件分组、切换时间和排序、按钮状态、模拟界面截图 |

单独运行一组可使用 `.\tests\RunTests.ps1 -Suite portable`。每组通过后输出 PASS 和断言数。截图位于对应测试目录的 `tests\previews` 下。测试结束后可以移除本次生成的测试目录。

### 验证范围

本次在 Windows 11 x64 上以普通权限检查了托盘运行、重复启动、中断恢复、默认关闭统计和自动复核。盘符独立性通过传入多种绝对路径测试，未逐个在这些磁盘或 Windows 10 设备上运行。其他系统版本、企业策略和文件权限可能影响可见范围。

<a id="verify"></a>
## 校验发行包

从[发行页](https://github.com/lytyjrlj051066-debug/StartupGuard/releases/tag/v1.1.1)下载 ZIP 和同名的 `.sha256` 文件。在两个文件所在文件夹运行下列命令。

```powershell
$name = 'StartupGuard-v1.1.1-win-x64.zip'
$expected = ((Get-Content -LiteralPath "$name.sha256" -Raw).Trim() -split '\s+')[0]
$actual = (Get-FileHash -LiteralPath $name -Algorithm SHA256).Hash
if ($expected -notmatch '^[0-9a-fA-F]{64}$' -or $actual -ne $expected) { throw '校验失败，请勿运行' }
"SHA-256 校验通过  $actual"
```

SHA-256 用于核对下载内容与发行附件是否一致。发行程序未做代码签名。本地重新编译时，工具版本、编译时间和程序集标识可能导致生成的文件具有不同哈希。

