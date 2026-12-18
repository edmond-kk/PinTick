<h1 align="center">PinTick</h1>

<p align="center">
  一张贴在 Windows 桌面上的待办清单。随手记下小事，把大事拆成几步，抬眼就能看到进度。
</p>

<p align="center">
  <a href="https://github.com/edmond-kk/PinTick/releases/latest/download/PinTick.exe"><strong>下载 PinTick.exe</strong></a>
  &nbsp; · &nbsp; <a href="https://github.com/edmond-kk/PinTick/releases">版本记录</a>
  &nbsp; · &nbsp; <a href="https://github.com/edmond-kk/PinTick/issues">反馈问题</a>
</p>

<p align="center">
  <img src="docs/images/tasks.png" width="46%" alt="工作清单，方案评审已完成三个子项中的两个，进度为 70%">
  &nbsp;
  <img src="docs/images/background.png" width="46%" alt="生活清单，搭配紫色主题和内置 GPT 背景">
</p>

**免安装，无需注册。** 日常记事可以离线使用，待办和设置保存在本机。需要 .NET Framework 4.8。

## 从第一条待办开始

下载后，把 `PinTick.exe` 放在自己有写入权限的文件夹里，双击运行。

1. **记下来**　点右上角的 **＋**，输入待办，按回车或点击空白处保存。双击文字就能改，拖动可以调整顺序。
2. **拆成几步**　右键待办，选 **添加子待办**。每按一次回车就保存一条，接着可以输入下一条。
3. **做完划掉**　点左侧圆点标记完成，再点对勾可以撤销。子项全部完成，父项也会自动划掉。

已完成的事项默认在 7 天后归档，可以到 **设置 → 已归档** 搜索、还原。**删除会直接生效，没有确认弹窗**，想留记录时请用归档。

## 进度跟得上计划吗？

看上图的「准备周五的方案评审」。整理记录、完成演示稿、团队预演分别占 25%、45%、30%。做完前两项，右上角显示 **2/3**，进度条显示 **70%**。白色短线是今天的预计进度，彩色进度条还没到白线，说明比计划慢了一点。

右键父项，选择 **编辑待办** 即可设置。

- **完成进度**　没有子项时可以手动填写或清除。有子项时默认均分工作量，也可以自定每项占比，合计需为 100%。
- **预计进度**　填好起止日期后，PinTick 按工作日自动计算。默认周一到周五，可在 **设置** 中更改。

## 让清单留在桌面上

点图钉可以置顶。打开右上角的调节按钮，选 **外观** 就能调色、改变透明度，或换上内置背景和自己的图片。拖动图片调整位置，滚轮缩放，确认前就能看到文字是否清晰。

| 想做什么 | 怎么操作 |
| --- | --- |
| 显示或隐藏清单 | <kbd>Alt</kbd> + <kbd>&#96;</kbd>，反引号键通常在 Esc 下方 |
| 让鼠标点到清单后面的窗口 | <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>&#96;</kbd> 切换鼠标穿透 |
| 找回清单或解除穿透 | 单击 Windows 右下角的 PinTick 托盘图标 |
| 完全退出 | 右键托盘图标，选择 **退出 PinTick**。关闭窗口只会隐藏清单 |

**设置** 里可以改快捷键、标题、字号和行间距，也可以关闭默认开启的开机自启动和全屏时隐藏。

移动程序时，先从托盘退出，再将 `PinTick.exe` 移到新位置并手动打开一次。PinTick 会自动修复指向旧位置的失效启动快捷方式。已经关闭的自启动会保持关闭。

## 让 AI 帮你整理待办（可选）

打开右上角菜单，选择 **AI集成 → 安装插件**。支持 Codex、Claude Desktop / Code、DeepSeek Harness，以及 Gemini 对应的 Antigravity / Gemini CLI。安装后在 Codex 新对话中使用，其他客户端请先重启。

已安装旧版插件时，选择 **AI集成 → 更新插件**。插件 1.6.0 会沿用已有简称，标题尽量控制在 15 个字以内。新建子项时按工作量分配占比，难以判断时均分。日期和完成进度只填有依据的部分。

不用每次都说「PinTick」。试试在同一段对话里这样说。

> 帮我记个待办，周五评审方案。分成整理访谈记录、完成演示稿和团队预演三步。

> 演示稿做好了，预演还没开始。

> 帮我写本周周报，按项目列出成果和延期风险。

AI 会根据对话识别待办，跟进已关联任务的进度。上例中只勾选「完成演示稿」。生成周报会读取清单和归档，不会改动任务。说「先别同步」可以暂停跟进。触发由客户端在对话中判断，使用前请确认哪些内容适合交给该客户端处理。

## 更新、备份与分享

- **更新**　打开清单右上角的菜单，点击「设置」下方的 **更新**。发现新版后，PinTick 会从 GitHub Releases 下载、校验并重启。
- **数据目录**　默认保存在 `%LOCALAPPDATA%\PinTick`。打开 **设置 → 数据目录**，点右侧文件夹图标查看文件，点 **更改** 选择新位置。清单、归档、设置和当前背景会一起迁移。目标目录已有同名数据时不会覆盖。
- **备份**　打开当前数据目录，从托盘退出后复制清单、设置和背景文件。目录位置记录和已安装的 AI 插件保留在原来的应用目录。更改位置后，请重启已连接的 AI 客户端。
- **分享**　把[下载链接](https://github.com/edmond-kk/PinTick/releases/latest/download/PinTick.exe)或单独的 `PinTick.exe` 发给朋友即可。你的待办、个人设置和自选图片都留在本机。

<details>
<summary>开发者指南 · 构建与发布</summary>

在 64 位 Windows 的 PowerShell 中运行以下命令，输出为 `dist\PinTick.exe`。

```powershell
.\build.ps1
```

默认从 Git 的 `origin` 读取 GitHub 仓库名。使用源码压缩包构建时可显式指定更新源和版本。

```powershell
.\build.ps1 -Repository edmond-kk/PinTick -Version 1.8.4
```

推送形如 `v1.8.4` 的新版本标签后，GitHub Actions 会使用标签版本号构建，将当前仓库写入更新源并发布单文件程序。

</details>

## 背景署名

同人设定参考 ZipZipPipe。DeepSeek 原角色来自[上善无形](https://www.bilibili.com/opus/1233069202138464289)，背景改编采用 [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/)。
