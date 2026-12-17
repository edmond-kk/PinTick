# PinTick

一张常驻 Windows 桌面的待办清单。支持置顶、透明背景和系统托盘，待办与设置保存在本机。

**[下载 PinTick.exe](https://github.com/edmond-kk/PinTick/releases/latest/download/PinTick.exe)** · [查看发布记录](https://github.com/edmond-kk/PinTick/releases)

## 快速上手

将 `PinTick.exe` 放进自己有写入权限的文件夹，双击运行。需要 .NET Framework 4.8。

- 点击右上角的 **+** 新增待办，按回车或点击空白处保存。双击文字即可修改，右键可以添加子项或设置日期和进度。
- 拖动待办调整顺序。子项默认平分工作量，也可以在父项的编辑窗口里分配占比。全部子项完成后，父项自动划掉。
- 在 **外观** 中调整色调、透明度和背景。编辑背景时可以拖动图片，用滚轮缩放。
- 默认用 <kbd>Alt</kbd> + <kbd>&#96;</kbd> 显示或隐藏清单。关闭窗口后程序仍在托盘运行，右键托盘图标选择 **退出** 即可结束。左键点击托盘图标可以解除鼠标穿透。
- 在 **设置** 中可以关闭开机自启动、更改快捷键或查看已归档事项。点击 **一键更新** 会从 GitHub Releases 获取最新正式版，校验文件后替换程序并重启。

## 数据和 AI 集成

默认数据目录为 `%LOCALAPPDATA%\PinTick`，可从设置中打开。分享程序时只需发送 `PinTick.exe`。备份时先从托盘退出，再复制数据目录。

AI 集成可选。安装对应插件后，Codex、Claude、DeepSeek Harness 或 Gemini 的兼容客户端可以按指令读取、修改待办和查询归档。使用前请留意所选客户端的数据处理方式。

## 构建与发布

在 64 位 Windows 的 PowerShell 中运行以下命令，输出为 `dist\PinTick.exe`。

```powershell
.\build.ps1
```

默认从 Git 的 `origin` 读取 GitHub 仓库名。使用源码压缩包构建时可显式指定更新源和版本。

```powershell
.\build.ps1 -Repository edmond-kk/PinTick -Version 1.8.1
```

推送形如 `v1.8.1` 的新版本标签后，GitHub Actions 会使用标签版本号构建，将当前仓库写入更新源并发布单文件程序。

## 背景署名

同人设定参考 ZipZipPipe。DeepSeek 原角色来自[上善无形](https://www.bilibili.com/opus/1233069202138464289)，背景改编采用 [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/)。
