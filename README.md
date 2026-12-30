# Codex QuickDock

在 Windows 版 Codex 的左下角输入项目名，回车打开空白对话。切到「最近」可以找回之前的工作，切到「运行中」可以查看还在执行的本地对话。

![QuickDock 的默认输入框和运行中列表，使用虚构示例](docs/preview.png)

QuickDock 是一款非官方桌面辅助工具。它用 Windows 浮层贴在 Codex 原窗口上，独立启动和退出。它不通过 Codex 插件市场安装，不修改 Codex 安装文件，也不需要调试端口。项目由社区维护，与 OpenAI 无隶属关系。

## 快速开始

需要 Windows 10 或 11 x64、Microsoft Store 版 Codex 桌面端和 [.NET 10 桌面运行时（Windows x64）](https://dotnet.microsoft.com/download/dotnet/10.0)。

1. 从 [Releases](https://github.com/kyrsi/codex-quickdock/releases) 下载 Windows 压缩包，解压到可写文件夹并保留目录结构。也可以按下文从源码构建。
2. 在文件资源管理器中双击 `Start.cmd`。如果 Codex 已打开，左下角就会出现输入框。否则 QuickDock 会等你打开 Codex。第一次加载会话可能需要几秒。
3. 输入项目名，例如 `Paperlight`，然后按回车。匹配到多个项目时，请点选，或按 ↑ ↓ 选择后回车。新对话保持空白，不会自动提交消息。
4. 点击输入框左边的 `>_` 展开设置。点「−」「＋」调整面板宽度，点中间的数字恢复默认宽度。按 Esc 返回搜索列表，再按一次收起列表。
5. 在设置中选择「收起为小按钮」可以临时让出侧栏，点小按钮即可展开。选择「退出 QuickDock」或双击 `Stop.cmd` 可以关闭程序。

### 随 Codex 重新打开

`Start.cmd` 通过 `QuickDock.exe --follow` 启动跟随模式。关闭 Codex 后浮层消失，QuickDock 在后台每 1.5 秒检查一次主窗口。待机时停止检查头像点击和读取会话。重新打开 Codex 后，浮层会自动恢复。直接运行不带参数的 `dist\QuickDock.exe` 仍然只跟随本次窗口。

若想重启电脑后继续跟随，可在项目目录用 PowerShell 执行以下命令，为当前用户添加登录启动快捷方式。它不会主动启动 Codex。

```powershell
.\Startup.ps1 -Action Enable
```

双击 `Stop.cmd` 或在面板中选择「退出 QuickDock」可停止本次跟随。再次双击 `Start.cmd` 即可恢复。要取消今后登录时自动启动，执行 `.\Startup.ps1 -Action Disable`，或在文件资源管理器的 `shell:startup` 中删除 `Codex QuickDock.lnk`。移动程序目录前请先取消，移动后再启用。

### 打开个人菜单

点击 Codex 左下角的头像或账号名，QuickDock 会暂时隐藏，包括收起后的小按钮。选择菜单项、点击空白处、再点一次头像或按 Esc 后，面板会恢复。输入的关键词、面板宽度和小按钮模式会保留。

QuickDock 根据账号行的位置和点击动作判断菜单开关。它只在 Codex 或 QuickDock 位于前台时检查鼠标主键，临时隐藏时还会检查 Esc。它不记录点击坐标或按键，不拦截操作。自定义侧栏宽度、很快的轻触或键盘打开菜单时，判断可能与实际菜单状态不同。如果菜单已关闭但面板仍隐藏，点一下正文或按 Esc 即可恢复。

<details>
<summary>查看设置面板</summary>

<img src="docs/settings-panel.png" width="328" alt="面板宽度调节、收起和退出操作">

</details>

## 常用操作

| 目标 | 操作 |
| --- | --- |
| 在指定项目下新建对话 | 输入 `帮我跳转到 Paperlight 并开一个新的对话` |
| 查看顶部自定义组 | 点「项目组」，或输入 `项目组 画布`，选中分组后按回车 |
| 在组内查找 | 输入标题关键词筛选，点击对话打开。点左箭头或按 Esc 返回项目组列表 |
| 继续之前的工作 | 点「最近」，输入项目名或原标题的关键词 |
| 查看仍在执行的任务 | 点「运行中」，可继续输入项目名筛选 |
| 集中查看已完成未读的对话 | 点「已完成」，也可输入「蓝点」「未读」或「Paperlight 已完成」 |
| 确认两个同名项目 | 悬停查看完整路径，再点选目标 |
| 立即重新加载会话 | 点结果列表右上角的刷新按钮 |

指令在本机按固定规则解析。项目支持名称、目录名和本地绝对路径匹配。跳转使用 [Codex 官方深层链接](https://learn.chatgpt.com/docs/reference/commands#deep-links)。工具保留已有标题，空标题显示为「未命名对话」。

「项目组」沿用 Codex 侧边栏顶部自定义组及其对话的排列顺序。只显示含有当前账号未归档本地对话的组，带蓝点表示组内有已完成未读对话。组内的项目文件夹不会展开或计入对话数量。更改分组后可点刷新同步。

QuickDock 只读查询 `CODEX_HOME\.codex-global-state.sqlite` 的 `sidebar-custom-sections-v3` 设置，按对话 ID 与当前账号的会话清单匹配。此内部格式可能随 Codex 更新而变化。分组归属由 Codex 管理，「新对话」仍按本地目录创建。

## 自定义项目名

默认按当前账号本地会话的工作目录发现项目。若要使用自定义名称或加入尚无对话的目录，在 `Start.cmd` 同级新建 `local\projects.json`，用 UTF-8 保存后重启。非空清单会替代自动发现的项目列表。若 `dist\local\projects.json` 存在，程序优先读取它以兼容旧版。

```json
[
  { "Label": "Paperlight", "Path": "D:\\Work\\paperlight" },
  { "Label": "笔记", "Path": "D:\\Work\\pine-notes" }
]
```

请换成本机已有的目录。找不到目录时会提示检查路径，不会切到其他项目。

## 运行状态与隐私

- 通过本机 [Codex app-server](https://learn.chatgpt.com/docs/app-server) 的 `thread/list` 请求当前账号未归档的主会话。列表响应可能包含预览，程序只使用会话 ID、目录、已有标题、更新时间、运行状态和未读回执。
- 「已完成」只显示 Codex 仍标为未读、最后一轮状态为 `completed` 且当前未运行的本地对话。「最近」里也会显示对应的蓝点。打开分类不会清除蓝点，已读状态由 Codex 管理。列表展开时约每 10 秒刷新一次，点右上角可立即刷新。未提供未读回执的版本会显示提示。
- 独立服务可能把桌面端的活跃对话标为 `notLoaded`。QuickDock 通过 Windows 自带的 SQLite 只读打开 `CODEX_HOME\thread_history_1.sqlite`，默认目录为 `%USERPROFILE%\.codex`。查询仅限上述会话的最新轮次状态和起止时间，不查询消息正文，也不扫描聊天记录文件。
- 列表计入接口明确报告的活动会话，以及本次系统启动后开始、状态为 `inProgress` 且未结束的轮次。缺少开始时间或早于本次开机的遗留记录不会仅凭索引计入。异常退出后，同一次开机期间仍可能留下未结束的旧记录。
- 「运行中」展开时，已加载会话约每 2 秒更新状态，会话清单约每 30 秒重载。新开的对话可点刷新提前载入。索引是 Codex 的内部格式，未来可能变化。不可用时界面会提示状态不完整，可点回 Codex 正文后按 `Ctrl+Alt+U` 查看原生活动视图。
- 不主动上传项目列表或聊天数据。配置和本地构建目录已加入 Git 忽略规则。请勿直接分享个人使用中的安装目录。

## 从源码构建

安装 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)，在项目根目录打开 PowerShell。无需安装第三方 NuGet 包。

```powershell
dotnet publish .\QuickDock.csproj -c Release -o .\dist --no-self-contained
.\Start.cmd
```

更新前先执行 `.\Stop.cmd`。运行离线自测时使用隐藏测试窗口和模拟数据，不打开真实会话。

```powershell
$test = Start-Process .\dist\QuickDock.exe -ArgumentList '--self-test' -WindowStyle Hidden -Wait -PassThru
Get-Content .\dist\test.txt
if ($test.ExitCode -ne 0) { throw 'QuickDock 自测失败' }
```

## 已知限制

- 浮层按原窗口左下角定位，不会自动挤开原侧栏列表，也无法感知侧栏折叠或宽度变化。挡住内容时可手动收起。
- 界面按 Windows 的应用主题选择浅色或深色。调整系统主题后需要重启 QuickDock。
- 仅支持本地 Windows 工作目录。远程和云端任务不属于本地状态索引的覆盖范围。
- 看不到输入框时先确认 Codex 主窗口已打开，再检查 `dist\quickdock.status`。其中 `owned` 表示浮层已关联，`shown` 是系统显示标记，`centerHit` 表示浮层中心可接收鼠标操作。被其他窗口遮挡时，最后一项可能为 False。

## 许可证

[MIT](LICENSE)
