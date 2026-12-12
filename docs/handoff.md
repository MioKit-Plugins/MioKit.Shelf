# 接续开发

## 接手提示词

> 接续 MioKit.Shelf，先读 docs/progress.md 的当前证据、docs/research.md 第四至六节和本页。查看 git status、最近提交与实际测试结果。先解决上一阶段影响数据正确性或可用性的未闭环问题，再按表选择下一阶段，说明负责的文件与验收方式。按 miokit-plugin-core 和 miokit-plugin-avalonia-ui 开发，核对公开 SDK 契约。保留其他人的改动，保证原文件不受影响，使用虚构测试数据。用实现、测试和独立复核证明功能，不能把编译通过当作跨应用验证通过。检查提交内容、更新进度与下次入口，提交并推送到 MioKit-Plugins/MioKit.Shelf，确认远端提交，再把未完成项交给下一会话继续。未经另外授权不发布 NuGet 包，不对真实联系人发送测试材料。

## 每阶段怎么交接

1. 从仓库根目录运行 `git status --short`、`git log -5 --oneline`。读取进度，核对可能还在并行修改的文件。环境要求为 Windows、.NET 10 SDK 和 nuget.org。
2. `dotnet restore MioKit.Shelf.slnx --source https://api.nuget.org/v3/index.json`，使用 `dotnet build MioKit.Shelf.slnx -c Release --no-restore` 和 `dotnet test tests -c Release --no-build`。缩小排查范围时可用 `--filter FullyQualifiedName~Domain`，交付前跑全套。
3. 每次只改变一个可验证的行为，补覆盖成功、取消、失败和重复操作的测试。需要独立界面时运行 `dotnet run --project preview`。用测试目录和模拟剪贴板，不要上传本机资料。
4. 清单、生成 GUID、打包和验包走 MioKit MCP。检查包中插件 DLL 和清单位于根目录，无宿主共享 DLL、测试数据和本机配置。
5. 在进度表记录改动、命令和结果、已知风险、下一条具体操作。按阶段提交，记录可从 git log 检索的提交主题。下一代理应主动验证上一阶段的结论。

## 模块边界

领域逻辑在 `plugin/Domain`，系统数据交换在 `plugin/Transfer`，面板在 `plugin/Panel`。窗口、存储、宿主接入由协调者统一集成。测试按模块同名目录放在 `tests` 下。
