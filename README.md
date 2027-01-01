# Electron Network Share Runner

Run a trusted Electron application stored on a Windows network share with a local Electron runtime. Select its EXE to identify the application folder. The runner opens the packaged app through Electron and waits for it to exit.

## Windows x64

Download the ZIP from [Releases](https://github.com/aki-colt/electron-network-share-runner/releases), verify its SHA-256 against the published checksums, and extract to a folder you own. Open ElectronNetworkShareRunner.exe as a regular user. The release includes the .NET runtime. Electron is downloaded separately on first use of each version.

## 使用

- 双击选择 EXE，或将 EXE 拖到程序图标。也可以传入一个 EXE 路径或应用目录。支持本地盘、映射盘和 UNC 路径。
- 第三方管理器的程序字段填写 ElectronNetworkShareRunner.exe 的完整路径，参数字段填写用双引号包裹的应用路径。运行期间请勿结束 Runner 进程。
- 应用目录需要 version 文本文件（如 35.7.5）和 resources/app.asar。首次运行从 Electron 官方 GitHub Releases 获取 Windows x64 运行时并验证 SHA-256。
- 默认临时映射 EXE 同级已有的普通子目录（如 data、save、assets）。不映射文件、已有链接或重解析点。resources 和 locales 保留本地运行时的原始目录，resources/app.asar 从应用目录直接读取。
- 按住 Shift 启动并保持到文件选择框出现，或使用 --choose，手动勾选目录。取消勾选可能让应用把新存档写在本地。只支持启动时已存在的目录。
- 目录链接直接读写原目录。Windows 需要权限时会一次请求 UAC，辅助进程只建链接，应用仍使用普通用户权限。运行中请保持网络连接。退出后只删除匹配记录的链接，异常中断后会在下次启动同版本时恢复清理。若本地有同名内容或未管理的 data、save，请先核对并备份存档，Runner 会停止以防覆盖。
- 下载运行时和校验清单遇到临时网络错误最多尝试 3 次。校验不通过时不会安装。
- 同一版本一次运行一个应用。不同版本可以并存。存档位置由应用决定，Runner 不同步存档。

## PowerShell

```powershell
$runner = Join-Path (Get-Location) 'ElectronNetworkShareRunner.exe'
& $runner '\\server\share\Example App\Example.exe'
& $runner --choose '\\server\share\Example App\Example.exe'
```

使用 --check 加路径做只读预检，不下载、不创建链接、也不启动应用。通过 Start-Process -Wait -PassThru 获取退出码。0 表示路径结构和本地运行时有效，2 表示本地未安装该运行时，3 表示路径、版本或现有运行时校验异常。预检不保证应用兼容。

## Limits and safety

Only select trusted applications from trusted locations. ASAR content runs as code under your account. The selected EXE is a directory hint, so its signature does not establish trust in the ASAR. Runtime checksums cover downloads only. Older versions of Electron may lack security updates. Custom bootstraps, native extensions, licensing, or nonstandard resource paths may require the original distributor’s support.

运行时与日志位于 %LOCALAPPDATA%\HomeNAS\Electron。卸载时先退出应用，再移除 Runner 目录。运行时可留给后续版本复用。

## Build

Windows x64 with .NET 8 SDK. Run from the repository root.

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o out
```
