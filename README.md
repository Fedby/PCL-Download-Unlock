# PCL2 下载解锁工具（单文件 EXE）

`PCLUnlockTool.exe` 把「安装」和「卸载」都做进了一个文件里，内嵌插件 DLL，不需要任何额外文件。
发行商：`Fedby`（CompanyName），版本 1.0.2.0。

## 界面用法

**右键 `PCLUnlockTool.exe` → 「以管理员身份运行」**（写 `E:\download` 等目录、以及拖放都需要管理员权限）：

1. 选择 PCL2 所在文件夹（或把 `Plain Craft Launcher 2.exe` 直接拖进窗口）；
2. 点 **安装解锁** → 释放 `PCLUnlock.dll` 并写入 `Plain Craft Launcher 2.exe.config`；
3. 点 **卸载还原** → 还原/删除配置并删除 `PCLUnlock.dll`；
4. 日志框会实时显示每一步结果。

管理员模式下窗口同样可以拖放：工具不使用 OLE 拖放（跨完整性级别会被 UIPI 拦截），而是走 `WM_DROPFILES` 通道——对进程和每个窗口放行 `WM_DROPFILES`/`WM_COPYDATA`/`WM_COPYGLOBALDATA`，所有控件调用 `DragAcceptFiles`，主窗口与子控件分别挂接拖放处理；拖到窗口任意位置都有效。

## 命令行用法

```bat
PCLUnlockTool.exe --install   "E:\download\pcl2.99" --silent
PCLUnlockTool.exe --uninstall "E:\download\pcl2.99" --silent
```

退出码 0 成功，1 失败；同目录生成 `pclunlock-tool-cli.log`。

## 原理

2.99.0.0 起 PCL2 把下载入口挂在 `PCL.ModSecret.HasDeveloperKey` 后面。工具写入的
`.exe.config` 通过 .NET **AppDomainManager** 注入 `PCLUnlock.dll`：主程序集加载后，
反射把 `HasDeveloperKey` 的静态缓存字段写成 `true` 并把 `StaticLocalInitFlag` 置为已初始化，
于是下载页、整合包安装、资源安装等检查全部放行。不依赖任何版本密钥，不改 PCL2.exe 本体。

注意：`.exe.config` 里的
`AppContextSwitchOverrides=Switch.System.IO.UseLegacyPathHandling=false;Switch.System.IO.BlockLongPaths=false`
不能删——注入 AppDomainManager 后 CLR 会退回旧路径校验，导致 PCL 用 `\\?\` 调 `File.Exists`
时报「PCL 没有对当前文件夹的权限」。

## 验证

安装后直接启动 PCL2，查看 `PCL\pclunlock.log` 应出现：

```
ok: HasDeveloperKey -> true
```

PCL 自身日志里不再出现 `加载器 LoaderTask`2 关闭下载`。

## 目标目录写入被拒时

如果提示「访问被拒绝」，请完全关闭正在运行的 PCL2，并确认工具是以管理员身份启动的。

## 源码与构建

`src/` 内是工具与插件的完整源码（C#）：

- `src/PCLUnlock.cs`：AppDomainManager 插件本体；
- `src/Tool.cs`、`src/AssemblyInfo.cs`：单文件工具界面与安装/卸载逻辑，元数据 `CompanyName=Fedby`；
- `src/build.bat`：用 .NET Framework 4.x 自带 `csc.exe` 依次编译插件 DLL 并把它作为资源打进 `..\PCLUnlockTool.exe`。

## legacy-scripts

上一版散件（DLL、源码、PowerShell/bat 安装脚本、配置模板）保留在此，单文件 EXE 已内置同样的逻辑。