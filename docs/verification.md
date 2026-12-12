# 0.1.0-beta.2 验证记录

2026-12-12，Windows，.NET SDK 10.0.302，MioKit SDK 1.3.2，Avalonia 12.2.1。插件代码基线 `510dad2`。本轮交付物为源码、独立预览、可重复的测试和本机插件包。截图与接收页均使用合成材料。测试没有向外部接收方投递内容，也没有将插件安装到日常使用的宿主。

## 结果概要

| 层次 | 结果 | 验证方式与边界 |
| --- | --- | --- |
| 自动化回归 | Debug 与 Release 分别 100 项通过，0 失败，0 跳过，构建 0 警告 | 覆盖领域、存储、传输、主面板、浮卡、桌面窗口、宿主命令。另从暂存内容导出干净副本构建并运行 Release |
| SDK 接入 | 首次启用和已有配置两条路径通过 | 使用 SDK 设计态内存存储和模拟宿主服务。检查 8 个命令、16 个名称与别名查询、取消、调用快照、主窗口复用、保留热键及重启。匹配器使用精确匹配 |
| 交互 | 控件测试与 Windows 原生渲染通过 | Avalonia Headless 驱动鼠标、键盘、菜单、焦点与拖放。验证 380 宽度下三位数操作标签与长列表。Windows 原生窗口输出[浅色](images/light.png)与[深色](images/dark.png)画面 |
| Windows 交换 | 五种格式回读通过 | 在内存构造 OLE 数据对象，读回 CF_UNICODETEXT、CF_HDROP、CF_DIB、CF_DIBV5、CF_BITMAP。检查中文、缩进、顺序、尺寸与颜色。未写系统剪贴板 |
| Edge 接收页 | Edge 158.0.4370.61 离线验证通过 | 将原生验证器产生的合成材料载入浏览器 File 和 DataTransfer，派发拖放及粘贴事件。检查拒收、重试、同名、正文、附件、截图复用与清空。见[页面结果](images/receiver.png) |
| 打包 | 清单通过，打包后两次验包通过 | 根目录含 `MioKit.Shelf.dll` 和 `plugin.json`，图标为 `Assets/icon.png`。三者与测试和预览使用的 Release 文件逐字节一致。未携带宿主共享 DLL、测试或用户数据 |

MioKit MCP 仅提示 `miokit.shelf` 与其推荐的反向域名形式不同。沿用同组插件的命名方式，保持节点标识稳定。此次本地文件 `MioKit.Shelf.0.1.0-beta.2.nupkg` 的 SHA-256 为 `D6B4FF750F4FAF2EC3A5CFD5271A31A46F6A36D1EC0C8C5CB87F08D4776F6640`。重新打包的 NuGet 元数据可能变化。

## 窗口与浮卡预览

以下画面由独立验证器在 Windows 上用插件控件渲染。鼠标悬停和键盘焦点的按钮显示、长提示与底栏的间距、同一秒截图的序号另有控件测试。实体双屏之间移动窗口时的缩放仍需现场复核。

| 场景 | 对照图 | 复核重点 |
| --- | --- | --- |
| 空站 | [浅色](images/empty-light.png) · [深色](images/empty-dark.png) | 拖放说明、快捷键和退出提示 |
| 浏览 | [浅色](images/unselected-light.png) · [深色](images/unselected-dark.png) | 查看两行文字摘要、来源目录和图片缩略图 |
| 选中图片 | [浅色](images/single-light.png) · [深色](images/single-dark.png) | 核对单选标记和底栏的复制与拖出操作 |
| 混合多选 | [浅色](images/light.png) · [深色](images/dark.png) | 核对两段文字与三个附件能否分开取用 |
| 380 宽窄窗 | [浅色](images/narrow-light.png) · [深色](images/narrow-dark.png) | 长站名留出粘贴按钮，底栏可显示 128 段和 128 个附件 |
| 图片浮卡 | [浅色](images/floating-image-light.png) · [深色](images/floating-image-dark.png) | 查看图像比例、滚轮缩放、另存和复制入口 |
| 文本浮卡 | [浅色](images/floating-text-light.png) · [深色](images/floating-text-dark.png) | 查看换行、段落、拖出和复制入口 |

## 逐项复核调研中的五个任务

| 任务 | 本轮结果 | 仍需现场观察 |
| --- | --- | --- |
| 三个目录取件，两份同名 | 从独立测试目录收取，核对完整路径、顺序和子集。显示最近的不同上级目录，指向来源可查看全路径。Edge 首次拒收为零项，重试收到两份同名文件 | 用资源管理器实际拖到目标网页，观察网页自己的重名覆盖和文件夹策略 |
| 两段文字调序 | 手动改变列表顺序后合并，中文和行内缩进得到保留。OLE 回读与 Edge 正文检查通过。重复文字允许共存 | 记事本和常用聊天输入框如何归一化换行，编辑器是否自行添加格式 |
| 连收两张截图 | 同一个临时路径先后写入两幅不同内容，捕获后替换剪贴板样本并删掉源。第一张复制仍为 680 × 420，附件 PNG 分别为 680 × 420 和 560 × 400 | 截图软件的实际格式组合、文档粘贴和资源管理器落盘 |
| 描述、日志、截图写工单 | 两段文字加一份日志和两张图。复制正文无路径，附件单独按序取用，重复使用第一张图。模拟目标还提供了路径形态的回退文本，页面没有把它写进正文 | 在实际工单草稿和聊天草稿中核对，不点击发送 |
| 跨屏取消、离线与撤销 | 负坐标与 150% 缩放的工作区计算通过。Esc 取消排序、拖离接收区、移除模拟来源、显式筛选可用项、清空与按原顺序撤销均通过。原件内容复核一致 | 物理双屏不同 DPI、热拔显示器、网络盘断连、真实系统拖动中按 Esc |

应用间的全程物理鼠标拖放和真人试用未计入自动通过项。上述合成流程不要求使用者手工另存截图。真人返回原窗口次数、误触率和第三方编辑器的处理结果尚无观测数据。

## 可复现步骤

从仓库根目录执行。Windows 原生验证使用临时目录，完成后在 `artifacts/native` 留下检查结果、14 张明暗主题截图和合成样本。不要将输出目录指向存放个人文件的目录。

```powershell
dotnet restore MioKit.Shelf.slnx --source https://api.nuget.org/v3/index.json
dotnet build MioKit.Shelf.slnx -c Release --no-restore
dotnet test tests -c Release --no-build
dotnet test tests -c Debug --no-restore
$output = Join-Path (Get-Location) "artifacts/native"
dotnet run --project preview -c Release --no-build -- --verify $output
Get-Content -LiteralPath artifacts/native/check.txt
```

可选的离线页面测试使用本机 Edge、Node.js 20 和 Playwright Core。npm 只在准备工具时下载依赖，测试页面不联网。以下命令将工具装在忽略提交的目录内。

```powershell
npm install --prefix ./artifacts/browser-tools --ignore-scripts --no-fund --no-audit playwright-core@1.66.0
$env:NODE_PATH = (Resolve-Path ./artifacts/browser-tools/node_modules).Path
node tests/Browser/verify.cjs
```

只想手动试用时可直接在浏览器打开本地 [receiver.html](../tests/Browser/receiver.html)，再运行 `dotnet run --project preview -c Release`。将预览和浏览器并排，点「添加示例」。先勾「拒收拖放」验证源列表仍在，取消勾选后重试。按正文、附件、重复使用一张图片的顺序操作，核对字节数、文件名和图片尺寸。接收页支持清空，不做上传。

## 正式发布前的实机检查

- 在可用的隔离 MioKit 环境中，分别用新配置和已有配置加载本地包。测试搜索、热键、轮盘和主窗口，特别记录每种入口是否带活动资源管理器选区或剪贴板快照。没有选区时不可回退读取剪贴板。
- 测试「保持展开」、置顶和自动收起。默认关闭摇动唤起，开启后分别尝试拖窗口、选文字、平移画布和真实拖附件，记录误触及是否抢走原窗口焦点。停用后检查把手、浮卡、全局处理器均已释放。
- 重做上表最后一列。按宿主版本、目标应用版本、屏幕缩放、操作步骤、实际结果、返回原窗口次数、是否额外另存记录，附脱敏后的失败用例。检查默认退出清空、开启后恢复、再次关闭恢复三个分支。

本机默认 Host MCP 接口未连接。没有更改用户宿主配置、覆盖系统剪贴板或向联系人投递测试数据。

## 试验功能取舍

- 逐条取用由「复制下一条」配合手动粘贴完成。路径失效会告知该次未写入，再次执行可继续。TXT 导出与单项 TXT 附件已支持。
- 混排图文先分别交付正文与附件，保留接收方可明确识别的格式。未声明支持通用富文本。网页只提供 URL 时保留文字，不自动下载。
- 虚拟附件没有可用路径或位图时，面板提示先另存或解压。已知短期解压路径会拒绝导入，不能保证识别所有第三方临时路径。
- 图片查看用缩略预览，长边最多 2048 像素。复制或导出另读原数据，单张像素解码限制为 64 × 1024 × 1024。超大本地图片仍可按文件取用。会话 JSON 上限为 32 MiB，保存失败会反馈并保护上次有效文件。
