# 鼠标连点器 MouseClicker

一个面向 Windows 的轻量鼠标连点工具。支持全局热键、固定坐标、可拖动悬浮点击点，以及 Interception 驱动输入和 Windows `SendInput` 后备输入。

![在游戏中使用鼠标连点器](docs/game-demo.png)

> 图示为目标游戏运行画面。请遵守游戏或软件的使用规则，自动化操作可能带来账号风险。

## 功能

- `F6` 全局开始 / 暂停
- `F7` 获取当前鼠标坐标
- `F8` 紧急停止（系统热键与独立按键检测双通道）
- 左键、右键、中键；单击或双击
- 跟随鼠标位置或固定坐标点击
- 可拖动的圆形悬浮点击点，运行时自动鼠标穿透
- 支持有限次数和持续点击
- 高 DPI / 4K 屏幕 Per-Monitor V2 坐标
- Interception 驱动输入不可用时自动切换到 Windows 后备输入

## 下载与运行

从 [Releases](https://github.com/DingYY-debug/MouseClicker/releases/latest) 下载 `MouseClicker.exe`。程序面向 64 位 Windows，已打包为单文件，无需另装 .NET 运行时。

由于程序需要发送全局输入，启动时会请求管理员权限。Windows SmartScreen 首次运行自行编译或未签名的软件时可能给出提示，请只从本仓库的 Release 页面下载。

## 使用方法

1. 设置点击间隔、鼠标键和单击/双击。
2. 选择“跟随鼠标”，或按 `F7` 记录固定坐标。
3. 若需定位游戏按钮，点击“悬浮点”，拖动圆形准星到目标位置。
4. 按 `F6` 或单击悬浮点开始；再次按 `F6` 暂停。
5. 任何时候按 `F8` 都会紧急停止。

## Interception 驱动

程序会优先使用已安装的 Interception 驱动发送鼠标输入；驱动不可用时自动使用 Windows `SendInput`。界面右上角会显示当前状态。

本仓库不附带第三方驱动。需要驱动级输入时，请从 [Interception 官方项目](https://github.com/oblitum/Interception) 获取并按其说明安装。安装或卸载后必须重启 Windows。若键鼠出现异常，请使用官方安装器的 `/uninstall` 参数卸载后重启，不要手工删除系统驱动文件。

## 从源码构建

需要 .NET 9 SDK：

```powershell
dotnet restore
dotnet build -c Release
dotnet publish -c Release -r win-x64 --self-contained true -o release
```

## 隐私与限制

- 完全本地运行，不联网、不读取游戏数据、不注入目标进程。
- 如果目标程序以管理员权限运行，本工具也必须以管理员权限运行。
- 独占输入、反作弊或软件安全策略仍可能阻止自动点击。
- 使用者应自行确认目标游戏或软件是否允许自动化操作。

## 许可证

项目源码采用 [MIT License](LICENSE)。Interception 及其他第三方组件适用各自的许可证。
