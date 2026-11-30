# 冒烟、分组及离线测试 / Smoke and isolated offline checks

本项目从仓库的 Release 产物和 `libs/` 读取程序集，不启动游戏、不访问玩家配置、不下载测试框架。
需要 .NET 10 SDK、本地游戏/加载器引用、已恢复的生产工程依赖，以及打包后的嵌入资源。
如缺少嵌入资源，先运行 `tools/Pack-EmbeddedAssets.ps1`。如生产工程尚未恢复，先使用本地 NuGet 缓存或离线源恢复它们。

Run from the repository root with .NET 10, local `libs/`, restored production dependencies, and packed default assets. No game or player data is required.

```powershell
dotnet build JipperKeyViewer.slnx -c Release --no-restore -t:Rebuild
dotnet restore tests/OfflineChecks/OfflineChecks.csproj --source (Resolve-Path libs).Path -p:NuGetAudit=false
dotnet build tests/OfflineChecks/OfflineChecks.csproj -c Release --no-restore -t:Rebuild
$checks = 'tests/OfflineChecks/bin/Release/net10.0/OfflineChecks.dll'
# Each group gets its own process and static state / 各组分别启动进程、隔离静态状态
foreach ($group in 'smoke', 'input', 'rendering', 'editor', 'storage', 'package') {
    dotnet $checks (Get-Location).Path $group
    if ($LASTEXITCODE -ne 0) { throw "Offline check group failed: $group" }
}
# Or run everything in one process / 或在一个进程中运行全套
dotnet $checks (Get-Location).Path all
```

- `smoke`：产物哈希、UMM/Melon 入口与版本、TGT 垫片接口、五项嵌入资源与源文件一致。
- `input` / `rendering` / `editor`：计数边界和组内统计、文字模糊系数与视频纹理预算记账、连续微调合并、历史容量及计数撤销与布局撤销的隔离。
- `storage`：Profile 序列化、ZIP 文本读取、临时目录原子保存、资源目录链接防护、切换回滚，以及启动文件锁、配置延迟出现、备份失败、另存为和首次启动。跨实例回归调用真实公共 `SaveSettings`，验证旧实例不改写替代者的 Profile、元数据、迁移边车及内存状态，当前实例仍能正常保存；不执行 Unity 同帧生命周期。Windows 没有创建符号链接权限时，仅链接检查明确输出 `[SKIP]`。
- `package`：在独立临时目录生成并读取真实 `.jkv`，检查描边、雨滴和字体条目及绝对路径剥离；模拟部分提交、旧配置保存与新配置重建失败；覆盖后台暂存、主线程发布、取消、并行切换配置和实时大小限制。
- `bench-totals`：可选微基准，输出 112/4096 节点总数重算的耗时中位数和 DLL 哈希；不设耗时断言。/ Optional local microbenchmark; no timing threshold.
- `bench-package`：可选导出对照测试，用固定 32 MiB 数据对比调用线程用时与端到端用时，读取 ZIP 并验证资源哈希。不设耗时断言；该结果不代表 Unity 单帧耗时。

本工具验证托管逻辑和产物契约。Unity 渲染、实体键盘、视频解码和加载器在游戏内初始化仍需实机测试。

实机复测建议使用测试 Profile：

1. 连续微调按键位置，再单独修改另一项属性。撤销一次应回到微调后的最终位置，再撤销一次应回到微调前。另试手动改计数、按几次键、改布局：撤销布局应保留新增计数，撤销改数才恢复该键的旧值。切换 Profile 后，撤销不应恢复前一个 Profile 的内容。
2. 导出包含自定义描边、雨滴、按键图片和字体的 `.jkv`，导入到独立测试配置。检查大包准备时界面是否仍可操作、取消是否清理暂存。另试完整导入，确认新 Profile 被激活，字体和图片立即生效，重名资源保留本地版本，重启后引用仍有效。
3. 视频节点同时设置普通和按下静态图，分别试可播放文件与不能解码的文件。检查坏视频回退静态图；反复重建布局后，其它可播放节点仍能正常工作。
