# UotanStudio.Benchmarks 项目指令

在本目录内新增基准、剖析运行器或性能结论前读这份文件。仓库级规则、构建命令与 Git 纪律见根 `AGENTS.md`。

## 边界

- 本项目是 `UotanStudio.slnx` 中的独立控制台程序，设置 `OutputType=Exe`、`IsPackable=false`。解决方案构建包含本项目，运行解决方案测试不会执行基准。
- 项目直接引用 `Firmware`、`Hash`、`Compress`、`Comm` 与宿主 `UotanStudio`，用于固件、压缩、通信、启动测量与无头界面夹具。不得为测量向生产项目反向添加专用类型或开关。
- 无头界面、基准框架和值枚举依赖的版本由 `Directory.Packages.props` 集中管理。
- 基准不引用整镜像内存型构建 API；构建负载统一走文件路径或流式重载，镜像文件留在各自的临时根目录内。

## 运行方式

`Program.cs` 按首个参数分派专用运行器，其他参数交给程序集基准入口。以下选项均放在 `dotnet run -c Release --project UotanStudio.Benchmarks --` 之后。

- 普通基准：`--filter <BenchmarkName>`。`PayloadExtractBenchmarks` 和 `OperationProcessorBenchmarks` 需要将 `UOTAN_PERF_RAW` 指向含 `odm` 分区的原始 Payload；`OtaZipExtractBenchmarks` 使用 `UOTAN_PERF_ZIP` 指向 OTA ZIP。视频解码需要 `UOTAN_BENCH_H264` 指向至少含 30 个访问单元的 Annex-B H.264 码流，`UOTAN_BENCH_H264_SIZE` 指定编码尺寸，如 `1600x896`。
- 运行时剖析：`--profile [--workload <name>] [--repeats N] [--files N] [--megabytes N] [--out <path>]`。默认 `erofs-zstd-pack`、3 次、384 个 4 KiB 文件和一个 4 MiB 大文件。EROFS 支持 `erofs-{zstd|lz4|lzma}-{pack|unpack}`，以 `ext4` 开头的名称均执行 Ext4 构建。控制台输出镜像 SHA-256，`--out` 指定 JSON 报告文件。
- 真实 EROFS 镜像：`--image-run <facts|read|read-parallel|extract|pack|compare|all> --image <path> [--work <dir>] [--worker-counts 1,8] [--repeats N] [--level N] [--no-compress]`。各模式先输出镜像信息；`all` 依次读取、解包、重打包，不含 `read-parallel` 和 `compare`。`pack` 使用工作目录中最后一个指定线程数对应的 `extract-wN`，`compare` 需要 `--rebuilt <path>`。请使用独立临时工作目录，默认目录为 `%TEMP%/uotan-real-image`；最终解包树和重建镜像须手动清理。
- 节点拖拽渲染：`--node-drag [--nodes N] [--links N] [--inputs N] [--outputs N] [--moves N] [--warmup N] [--no-minimap] [--no-align] [--disable-align] [--pending] [--isolate-drag] [--spread]`。在无头 UI 调度器上创建节点编辑器并模拟拖动，输出每次移动的平均/95 分位耗时、每次移动分配、GC 次数与布局耗时；`--pending` 只保留输入事件作为基线，`--disable-align` 关闭对齐吸附，`--no-minimap` 关闭小地图，`--no-align` 按住 Shift 跳过对齐，`--isolate-drag` 让被拖节点不带连线，`--spread` 拉开节点间距。该工具不覆盖真实 GPU 合成帧率，性能数字只能与同机同参数的另一次运行比较。

### 文件系统构建器

- `--fs-build [--builders a,b] [--corpora mixed,many,large] [--worker-counts 1,2,4,8,16] [--repeats N] [--warmup N] [--out <dir>]` 扫描 EROFS、Ext4、F2FS 和 FAT 构建器。默认使用全部配置（含 `erofs-lzma`）、`mixed` 语料、1 次预热和 3 次测量。工作线程数限制在 1 到 `FirmwareParallelism.MaximumWorkers` 之间，去重后升序运行。
- 语料在 `%TEMP%` 生成并固定时间戳：`mixed` 为 33 个常规文件共 44 MiB，不含链接；`many` 为 2000 个 8 KiB 文件；`large` 为单个 64 MiB 文件。
- 常规扫描在 `--out`（默认 `artifacts/fs-build/`）写入 `machine.txt`，向 `fs-build.csv` 追加耗时、CPU、分配、Gen2 回收、镜像大小与 SHA-256。每组构建器和语料以首个线程数为参照比较长度与摘要。即使 `sha_stable` 为假，扫描正常结束也返回 0，验收时必须检查该列并将不一致视为失败。
- `--single <builder>` 使用第一种语料和最小线程数，无预热，仅构建一次，适合单次采样。
- `--emit-images <dir> [--emit-prefix <path>] [--passes N]` 优先于 `--single`，只接受一种语料，使用最大线程数，保留镜像、逐文件摘要清单和 `manifest.json`。默认构建一次；多次构建的镜像长度或摘要不一致时返回 1。`--emit-prefix` 仅指定清单内的路径前缀。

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

- `Firmware/ErofsBenchmarkCorpus.cs` 生成 44 MiB 确定性混合语料，含文本、结构化数据、随机数据和单个大文件。符号链接与硬链接按宿主能力创建，结果分别记录在 `SymlinkCreated` 和 `HardLinkCreated`。
- `Firmware/ErofsFillPlannerBenchmarks.cs` 覆盖 LZ4 4K 全索引、LZ4HC 4K/64K 与 Zstd 构建；`Firmware/ErofsExtractionThroughputBenchmarks.cs` 覆盖 `ErofsParser.ExtractToDirectory`（1/8 worker）与 `ErofsFormatHandler.UnpackAsync`。
- 运行：`dotnet run -c Release --project UotanStudio.Benchmarks -- --filter '*ErofsBuildFillBenchmarks*'`；提取与处理器类替换过滤器即可。
- 性能数字不能替代定向正确性测试与真实镜像验证。文件系统内核语义验收须在仓库外单独搭建环境并标注边界。