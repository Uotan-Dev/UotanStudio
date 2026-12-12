# UotanStudio.Benchmarks 项目指令

在本目录内新增基准、剖析运行器或性能结论前读这份文件。仓库级规则、构建命令与 Git 纪律见根 `AGENTS.md`。

## 边界

- 本项目是独立的 BenchmarkDotNet 控制台程序，已在 `UotanStudio.slnx` 内，随解决方案构建、format 与测试门一起运行；基准运行仍需单独执行。
- 它引用 `Firmware`、`Hash`、`Compress`、`Comm` 与宿主 `UotanStudio`，用于基准、启动测量与 headless UI 夹具；这些引用只服务测量，不得把测量专用类型或开关反向加到生产项目。
- `Avalonia.Headless` 的 `PackageVersion` 必须留在 `Directory.Packages.props`；删掉后本项目的 `dotnet restore` 会以 `NU1010` 失败，而解决方案门仍然全绿。
- 基准不引用整镜像内存型构建 API；构建负载统一走文件路径或流式重载，镜像文件留在各自的临时根目录内。

## 运行方式

- 普通基准：`dotnet run -c Release --project UotanStudio.Benchmarks -- --filter <BenchmarkName>`。
- 运行时剖析：`--profile --workload <name> [--repeats N] [--files N] [--megabytes N] [--out <path>]`。当前工作负载包括 `erofs-zstd-pack`、`erofs-zstd-unpack`、`erofs-lz4-pack`、`erofs-lz4-unpack`、`erofs-lzma-pack`、`erofs-lzma-unpack` 与 `ext4-*`。
- 真实镜像：`--image-run <facts|read|read-parallel|extract|pack|compare|all> --image <path> [--work <dir>] [--worker-counts 1,8] [--no-compress]`；`pack` 依赖先前的 `extract` 目录，`compare` 需要 `--rebuilt`。
- 文件系统构建器：`--fs-build [--builders a,b] [--corpora mixed,many,large] [--worker-counts 1,2,4,8,16] [--repeats N] [--warmup N] [--out <dir>]`；按 `FirmwareParallelism.Workers` 扫描并发度，记录墙钟/CPU/分配/Gen2/镜像大小与 SHA-256，并向 `<out>/fs-build.csv` 追加行。`--single <builder> --corpora <name> --worker-counts N` 只跑一次构建，供 `dotnet-trace` 采样。默认包含 `erofs-lzma`；该配置在 44 MiB 混合语料上单次构建可达十分钟级，常规扫描请用 `--builders` 排除。
- `--fs-build` 的语料在 `%TEMP%` 生成并固定时间戳：`mixed` 44 MiB/33 文件、`many` 2000×8 KiB、`large` 单个 64 MiB；结束或失败时删除，`artifacts/fs-build/` 只保留 CSV、`machine.txt`、报告与 trace。不同 worker 数必须产出相同 SHA-256，出现不一致要按失败处理。
- 两种运行器都会输出镜像 SHA-256。涉及构建输出的改动要与改动前逐字节比较，不能只看耗时。

## 测量纪律

- 只在 Release 下测；比较前后使用同一台机器、同一输入、同一参数与同样的并发背景。不要在有构建、测试或其它基准同时运行时给出对比结论。
- `RuntimeProfile` 的订阅本身有开销；只有同一记录器的两次运行可以互相比，剖析绝对值不能与未剖析运行直接比较。
- 修改生产代码与运行基准要分开提交或至少分开运行；不要用基准结果掩盖行为变化，也不要把一次噪声波动写成稳定改进。
- 基准日志与输出放在 `artifacts/` 或 `--out` 指定位置；提交前确认没有把大镜像、语料或临时目录带进仓库。
- 基准与剖析产生的临时镜像、解压目录和中间文件必须创建在主机 `%TEMP%` 下，运行结束或失败退出时删除；`artifacts/` 或 `--out` 只保留最终日志、报告和需要复现的产物。

## 验证

```text
dotnet restore UotanStudio.Benchmarks/UotanStudio.Benchmarks.csproj
dotnet build UotanStudio.Benchmarks/UotanStudio.Benchmarks.csproj --no-restore --nologo -c Release
dotnet run -c Release --project UotanStudio.Benchmarks -- --profile --workload erofs-zstd-pack --repeats 1
```

- 本项目没有自动化正确性门禁；基准通过不等于功能正确，性能数字也不能替代定向测试与真实设备/镜像验证。

## EROFS 基准与语义门

- `Firmware/ErofsBenchmarkCorpus.cs` 在 `%TEMP%` 生成确定性混合语料（文本/结构化/随机/单个大文件/符号链接/硬链接，约 44 MiB），基准结束或失败退出时删除。
- `Firmware/ErofsFillPlannerBenchmarks.cs` 覆盖 LZ4 4K 全索引、LZ4HC 4K/64K 与 Zstd 构建；`Firmware/ErofsExtractionThroughputBenchmarks.cs` 覆盖 `ErofsParser.ExtractToDirectory`（1/8 worker）与 `ErofsFormatHandler.UnpackAsync`。
- 运行：`dotnet run -c Release --project UotanStudio.Benchmarks -- --filter '*ErofsBuildFillBenchmarks*'`；提取与处理器类替换过滤器即可。
- 44.51 MiB 实测基线只作性能参考；基准数字不能替代定向正确性测试与真实镜像验证。仓库内的 GKI 内核语义门已移除，如需内核侧验收须在仓库外单独搭建并标注边界。
