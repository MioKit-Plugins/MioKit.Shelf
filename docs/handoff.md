# 接续开发

## 当前交付点

已完成 0.1.0-beta.2 的面板与浮卡改版、隔离回归、原生格式验证、离线浏览器测试和本机验包。先对照[验收记录](verification.md)与最近提交，再按环境决定下一步。

1. 若有隔离宿主，先复核「暂存选中文件」与「暂存剪贴板」在搜索、轮盘、热键三种入口的快照和焦点。再验证双屏 DPI、离线盘和真实应用中的拖放取消。
2. 若暂时没有宿主，可在 Windows 使用独立预览、[离线接收页](../tests/Browser/receiver.html)和验收记录里的命令复现。保留现场项目为未验证，不将合成事件计为实体鼠标拖放。
3. 变更数据交换或恢复时，先为问题补失败用例，再修复并跑全套。前一版的已验证结果、当前新增测试和未覆盖项分开记录。

下一轮外观检查先对照[七组明暗主题样图](verification.md#窗口与浮卡预览)。在 `preview` 中切换两种主题，核对键盘聚焦时能否看到预览和复制、图文混选时底栏会不会跳动、窄窗长标题是否挤压操作。修改后运行 `--verify`，只用合成材料更新样图。

## 接手提示词

> 接续 MioKit.Shelf，先读 docs/progress.md、docs/verification.md、docs/research.md 第四至六节和本页。查看 git status、最近提交与实际测试结果。先解决上一阶段影响数据正确性或可用性的未闭环问题，再按表选择下一阶段，说明负责的文件与验收方式。按 miokit-plugin-core 和 miokit-plugin-avalonia-ui 开发，核对公开 SDK 契约。保留其他人的改动，保证原文件不受影响，使用虚构测试数据。用实现、测试和独立复核证明功能，不能把编译通过当作跨应用验证通过。检查提交内容、更新进度与下次入口，提交并推送到 MioKit-Plugins/MioKit.Shelf，确认远端提交，再把未完成项交给下一会话继续。未经另外授权不发布 NuGet 包，不对真实联系人发送测试材料。

## 每阶段怎么交接

1. 从仓库根目录运行 `git status --short`、`git log -5 --oneline`。读取进度，核对可能还在并行修改的文件。环境要求为 Windows、.NET 10 SDK 和 nuget.org。
2. `dotnet restore MioKit.Shelf.slnx --source https://api.nuget.org/v3/index.json`，使用 `dotnet build MioKit.Shelf.slnx -c Release --no-restore` 和 `dotnet test tests -c Release --no-build`。缩小排查范围时可用 `--filter FullyQualifiedName~Domain`，交付前跑全套。
3. 每次只改变一个可验证的行为，补覆盖成功、取消、失败和重复操作的测试。需要独立界面时运行 `dotnet run --project preview`。用测试目录和模拟剪贴板，不要上传本机资料。
4. 清单、生成 GUID、打包和验包走 MioKit MCP。检查包中插件 DLL 和清单位于根目录，无宿主共享 DLL、测试数据和本机配置。
5. 在进度表记录改动、命令和结果、已知风险、下一条具体操作。按阶段提交，记录可从 git log 检索的提交主题。下一代理应主动验证上一阶段的结论。

## 模块边界

| 模块 | 改动入口与复核点 |
| --- | --- |
| 暂存规则 | `plugin/Domain` 管理内容、排序、分组、撤销与站点。不要向领域层加入磁盘操作 |
| 收取和取用 | `plugin/Transfer` 负责快照、拖放、剪贴板、编码与缓存所有权。取用失败时保留材料，不提供移动原件的操作 |
| 主面板 | `plugin/Panel` 管理混选、编辑、预览与按站排序的异步收取。等待前先复制需要的原生数据 |
| 窗口 | `plugin/Desktop` 管理把手、摇动、会话与窗口退出。`plugin/Floating` 跟随原始站点，关闭浮卡保留条目 |
| 恢复 | `plugin/Storage` 负责原子替换与格式校验。旧记录损坏时只回收新会话明确生成的截图，旧数据需要保护 |
| 宿主 | `plugin/ShelfPlugin.cs`、`ShelfRegister.cs`、`Host` 管理节点、DI 和生命周期。保留节点 ID、用户别名、热键和置顶设置 |
| 验证 | `tests` 按模块组织。`preview` 复用插件控件，`--verify` 只用合成数据。`tests/Browser` 提供离线接收页和可选 Edge 验证 |

## 升级依赖时

测试中的 SDK 设计态上下文与 Win32 OLE 适配器构造依赖特定版本。升级后先核对公开 SDK 和验证器，再检查五种 OLE 格式、焦点、主题与资源释放。反射桥只存在于测试和独立验证器，插件不依赖它。接收页启用了内联内容哈希，变更脚本与样式后需同步更新页面中的 CSP 并重跑 Edge。

## 打包与回退

使用 MioKit MCP 的 `validate_plugin_json` 检查 `plugin/plugin.json`，再以仓库根目录作为 `solutionRoot`、以目标测试版号作为 `packageVersion` 调用 `pack_plugin`，对返回路径调用 `inspect_plugin_nupkg`。包位于本地 `artifacts`，未纳入 Git。升级前备份测试环境的插件数据目录。若新版拒绝读取旧记录，先保留 `shelf.json` 与 `ShelfCache`，在副本复现原因，避免以空状态覆盖。
