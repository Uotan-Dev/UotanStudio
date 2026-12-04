# 验证状态与边界

本文件记录当前可复现的验证结果与未验证边界。测试过滤器与环境门控见 `UotanStudio.Tests/AGENTS.md`。

## 门禁基线

| 平台 | 最近验证 | 结果 |
| --- | --- | --- |
| Windows x64，Debug（紫光串口快通道修复批次） | 2026-12-04 | 修复 UNISOC 裸 COM 口到达的形态判定：`BuildUnisocArrivalWork` 原先把 `Kind` 写死为 `DeviceArrivalKind.UsbDevicePath`，而 COM 口到达携带的是裸端口名，走该分支会从 `"COM12"` 解析出 VID/PID 0:0 并构造畸形 USB 键，最终以 `ArgumentException` 失败——Boot ROM 的约两秒 CHECK_BAUD 窗口因此在进入 `PrepareSerialArrival` 之前就丢失。现改为与 MTK 到达路径一致的判定：`LooksLikeComPort(fallbackKey) ? SerialPort : UsbDevicePath`，使紫光成为真正"打开端口即发 CHECK_BAUD"的快通道。新增 `UotanStudio.Tests/Architecture/ArrivalShapeGuardTests.cs` 冻结该形态，并已实测其可用性：把源码改回硬编码 `Kind = DeviceArrivalKind.UsbDevicePath` 时该守卫失败（2 项中 1 失败），恢复修复后 2/2 通过。门禁：构建 **0 警告 0 错误**、`Devices` **716**、`Protocols` **785**、`Architecture` **31**（新守卫新增 2 项）、`format whitespace`/`style` 均零退出码、NativeAOT 发布成功（**166,593,536 字节**，2026-12-04 18:36:46）。**未验证**：真机路径；快通道的实际到达延迟与两秒窗口是否被满足仍未在硬件上验证。 |
| Windows x64，Debug（诊断消息单语化批次） | 2026-12-04 | 清理 Comm 操作层 29 处中英双语内联的**异常消息**：`EdlMaintenanceOperations` 11 处、`EdlStreamingOperations` 18 处（含 9 处 `ArgumentOutOfRangeException(nameof(x), …)` 双参重载）。按仓储约定，`Exception.Message` 只留英文，中文由宿主经 `UserError.DescribeAndLog` 与 `ErrorCode_*` 资源键呈现；本次只剥离消息内的中文字面量，XML 文档注释的双语 `<para>` 全部保留（它们才是面向开发者的双语载体）。清理前后确认 `UotanStudio.Tests` 无任何用例依赖这些文案（0 处命中）。门禁：构建 **0 警告 0 错误**、`Devices` **716**、`Protocols` **785**、`Architecture` **29**、`format whitespace`/`style` 均零退出码。按 `throw new …Exception(` 文本扫描复核后仍有 4 处命中，逐条核对为误报——异常消息本身是纯英文，命中的中文来自同一语句之后紧邻的 XML 注释。**未验证**：真机路径。 |
| Windows x64，Debug（重复实现去重批次） | 2026-12-04 | 消除两处宿主重复实现。其一：删除 `UotanStudio/Services/Flash/EdlProgrammerSession.cs`（94 行），它的清单解析、路径回退与镜像集合优先逻辑与 Comm 的 `EdlMaintenanceOperations.InitializeSessionAsync` 完全重合；5 个调用点（`FlashService`、`FlashEdlBundleService`、`FlashViewModel.Operations`、`EdlStreamingNandService`、`EdlGptPartitionService`）改为直接调 Comm。其二：把 Comm 的 `ResolvePartitionSnapshotAsync` 提升为公开，删除 `EdlGptPartitionService` 中逐行等价的宿主副本（-60 行），两处调用点改为调 Comm，全仓现仅存一份实现。门禁：构建 **0 警告 0 错误**、`Devices` **716**、`Protocols` **785**、`Architecture` **29**、`format whitespace`/`style` 均零退出码、NativeAOT 发布成功（**166,596,096 字节**，2026-12-04 17:16:02）。发布时 Avalonia 编译 XAML 的 `XamlIlTrampolines` 对 Dock 命令蹦床报出既有 IL2026（`TypeUtilities.TryConvert`），增量发布下为 0 条，与本次改动无关。**未验证**：真机路径。 |
| Windows x64，Debug（EDL 流式下沉批次） | 2026-12-04 | Streaming DLOAD 的协议实现（原宿主 `EdlStreamingFlashService`，1020 行）已迁入 Comm 的 `EdlStreamingOperations`，宿主只剩 `EdlStreamingFlashService` 转发门面（600 行）与 `StreamingProgressBridge`。为此在 Comm 新增 `EdlStreamingProgress`/`EdlStreamingFlashOutcome`/`EdlStreamingBackupOutcome` 三个契约，并把 7 个 `EdlStreaming*Result` 记录从宿主移入 Comm（宿主不再重复定义，`EdlStreamingNandService` 直接消费 Comm 类型）。宿主 `FlashProgress`/`BackupProgress` 经同步中继映射为 `EdlStreamingProgress`，`FlashResult`/`BackupResult` 在门面处由 Comm 结果重建。门禁：构建 **0 警告 0 错误**、`Devices` **716**、`Protocols` **785**、`Architecture` **29**、`format whitespace`/`style` 均零退出码。期间 `HdcServerTransferTests.RecvDirectory_TwoEntries_CreatesNestedTree` 在并行负载下超时失败一次，单跑该类 10/10 通过，判定为负载抖动而非回归。**未验证**：流式 DLOAD 真机路径（编程、回读、坏块、ECC、分区表下发与收束全部未在硬件上执行）。 |
| Windows x64，Debug（ADB 保管修复批次） | 2026-12-04 | 真机实测暴露的回归已修复：共享 ADB 池改用 `SettleAndBorrow` 之后，失效会话的拆除只归还了借用（`DeviceLease.DisposeAsync` 对已稳定设备是"归还认领"），没有撤销 Comm 的保管，于是端点被 `adb/direct-usb` 持续占用，后续打开一律以 `Endpoint is already leased` 失败。修复后池内会话持有真正的 `IDeviceLoan`（经 `TryBorrowSettled` 取得），拆除时归还借用即释放端点，Comm 的空闲清扫也因此真正可回收（此前 `SettleAndBorrow` 留下的永久借用使 `IsIdle` 恒为 false）。`DeviceOwnershipBoundaryTests` 的冻结集合从 3 项收缩到 2 项，ADB 共享池不再直接持有 `DeviceLease`。新增 `SharedAdbTeardownRaceTests` 覆盖并发拆除等待语义（gate 从 transport 移到 loan）。门禁：构建 **0 警告 0 错误**、`Devices` **716**、`Protocols` **785**、`Architecture` **29**、`format whitespace`/`style` 均零退出码。**未验证**：真实 USB 端点上"会话失效→立即重开"的运行时行为（仅静态推理 `LeaseRegistry.Release`→`_leased.Remove`）、`adb-tcp:` 网络直连路径的 `Endpoint.Id` 匹配。 |
| Windows x64，Debug（会话体清零批次） | 2026-12-04 | 全量 Debug 构建 **0 警告 0 错误**；`Devices` **716**、`Protocols` **785**、`Architecture` **29** 全通过 0 跳过（Devices 比上一批次少 15，是并行删除厂商驱动包测试后的正常减少）；`format whitespace` 与 `style` 均零退出码；NativeAOT 发布成功（`UotanStudio.Desktop.exe` **166,559,744 字节**，2026-12-04 01:51:22，体积下降是因为并行的厂商驱动包移除）；真机探针 `adb_direct_usb=PASS`、`adb_server_absent=PASS`，`hdc_direct_tcp` 仍因 127.0.0.1:5639 无监听（DevEco 模拟器未运行）而未通过，属环境而非代码。本批次把宿主最后 13 处直接做设备 I/O 的会话体全部清零（启发式复核结果为 0）：ADB push/pull 走 `AdbFileOperations`，shell 执行与流式回显走 `RunShellAsync`/`ReadShellChannelTextAsync`/`OpenShellChannel`，RKDL 复位/就绪/芯片名/loader 走 `RockchipOperations`，EDL 重启目标走 `RebootTargetAsync`，EDL 按覆盖位置读 GPT 走 `ReadGptWithEntryOverridesAsync`，MTK RPMB 状态走 `QueryRpmbStatusAsync`。**未验证**：全部非 ADB/HDC 协议的真机路径；保留为 Comm 会话方法转调的薄包装（`MtkRpmbService` 等已改走门面）；三条已登记技术债（ADB 共享会话池仍直接持有租约、EDL 8 处中英双语内联文案、`ResolvePartitionSnapshotAsync` 与 `EdlProgrammerSession` 启动路径重复实现）。 |
| Windows x64，Debug（ViewModel 接线批次） | 2026-12-04 | 全量 Debug 构建 0 警告 0 错误；`Devices` 731、`Protocols` 785、`Architecture` 29 全通过 0 跳过；`format whitespace` 与 `style` 均零退出码；NativeAOT 发布成功（`UotanStudio.Desktop.exe` 175,142,400 字节）。本批次把宿主 ViewModel 的会话体接到上一批补齐的 Comm 操作：Rockchip 12 处全部接线（设备信息/探测/等 loader/存储/分区遍历/切换/整盘擦除/LBA 读写/范围擦除/用户扇区表/三处固件擦除），Flash 页面 7 处接线（programmer 初始化、MaskROM 重启、按清单范围擦除、区域回读、misc 控制+复位、power/slot、MTK 关机），设备页 1 处接线（MTK 身份）；其余 12 处经等价性论证保留原样（进度粒度、确认时机、错误类型或缺少 Comm 参数会变）。Comm 侧另补 `RockchipOperations.ReadChipIdentityAsync`（只发一条 READ_CHIP_INFO，不探测存储）。**真机验证**：`adb_direct_usb=PASS`、`adb_server_absent=PASS`；**`hdc_direct_tcp` 本次未通过，原因是环境而非代码——127.0.0.1:5639 已无监听（此前由 DevEco 的 Emulator 持有），探针自报 `owner of 5639 = not-listening` 与连接被拒绝，无法重启该模拟器，故本批次不能声称 HDC 直连已复验**。**未验证**：EDL/MTK/紫光/全志/进迭时空/Rockchip 真机路径；保留原样的 12 处会话体。同批次追加死代码清理：删除 `EdlGptRegionService`（连同 `EdlRegionReadResult`，`EdlGptPartitionService.cs` 510→406 行）与整个 `EdlBootloaderControlWriter.cs`（131 行），两者均已被 Comm 的 `ReadLunRegionToFileAsync` 与 `WriteBootloaderControlAndResetAsync` 取代且全仓零调用；`RkdlPartitionReader` 改为调用 `RockchipOperations.ReadLbaRangeToFileAsync`（宿主不再自建临时文件与 `session.ReadLBA`）。仍保留：`FlashViewModel.Operations.cs` 的 `RunRkResetAsync`（完整功能实现但零调用，属未接线而非残留）、`DownloadRkLoaderAsync` 的两行会话体（真正逻辑在宿主 `RunRkdlLoaderTransitionAsync` 的转换与重枚举里）。 |
| Windows x64，Debug（并行补齐 Comm 操作批次） | 2026-12-04 | 全量 Debug 构建 0 警告 0 错误；`Devices` 731、`Protocols` 785、`Architecture` 29（含新增的 `DeviceOwnershipBoundaryTests`）全通过 0 跳过；`format whitespace` 与 `style` 均零退出码；真机探针三项 PASS、`EXIT=0`。本批次由 6 个子代理并行产出：`FlashServiceOperations.cs`（1280 行，宿主 `FlashService.cs` 6 处会话体下沉、2319→1997 行）、`RockchipOperations.cs`（1904 行，14 个入口）、`EdlMaintenanceOperations.cs` 扩到 2231 行（+10 项：初始化、LUN 扫描、单分区写入、按清单范围擦除、整区回读、信息采集、misc 控制、power/slot、批量回读）、`MtkMaintenanceOperations.cs` 扩到 2804 行（+6 项：可执行预览 `MtkFlashPlanPreview`、按行回读、传输速率、XML 属性、关机、身份读取）。**未验证**：五个新操作文件全部没有真机回归（本机只有一台 ADB/HDC 设备，无 EDL/MTK/紫光/全志/进迭时空/Rockchip 实机）；宿主 ViewModel 里仍有 30 处会话体未接线到这些新操作（`FlashViewModel.Operations.cs` 16 处、`Rockchip.cs` 9 处、`RockchipMaintenance.cs` 2 处、`DeviceStatus.cs` 1 处、`DeviceViewModel.Details.cs` 2 处、`Partitions.cs` 1 处），因此新操作目前只有 `FlashService.cs` 与 `MtkRpmbService` 两条链路在用。 |
| Windows x64，Debug（四族编排并行下沉批次） | 2026-12-03 | 全量 Debug 构建 0 警告 0 错误；`Devices` 731、`Protocols` 785、`Architecture` 28 全通过 0 跳过；`format whitespace` 与 `style` 均零退出码；真机探针 `adb_direct_usb`/`hdc_direct_tcp`/`adb_server_absent` 全 PASS、`EXIT=0`。本批次把四族多步编排搬入 Comm（宿主 12 文件 +236/−2243 行）：SpacemiT 刷写与重连 → `DeviceController.SpacemiTOperations.cs`；EDL GPT/UFS/存储控制 8 处 → `EdlMaintenanceOperations.cs`；MTK RPMB/bulk read/full dump/GPT repair/preloader → `MtkMaintenanceOperations.cs`（4 个宿主服务文件删除）；ADB push/pull/list/stat/shell/delete → `AdbFileOperations.cs`。**未验证**：EDL/MTK/紫光/全志/进迭时空真机路径全部未实测；ADB 的「Comm 已持有设备才走指令端口」分支未在 server 路由与投屏并发场景实测；Comm 侧保留了 8 处 EDL 的中英双语内联文案（未按结构化载荷改造）；`ResolvePartitionSnapshotAsync` 与 `EdlProgrammerSession` 启动路径各有一份重复实现待清理。 |
| Windows x64，Debug（HDC 流端口与缓存保管批次） | 2026-12-03 | 全量 Debug 构建 0 警告 0 错误；`Devices` 731 通过、`Protocols` 785 通过、`Architecture` 28 通过，均 0 失败 0 跳过；`format whitespace` 与 `format style` 均零退出码；仓库外真机探针 `adb_direct_usb=PASS`、`hdc_direct_tcp=PASS`、`adb_server_absent=PASS`、`EXIT=0`。本批次改动：HDC 流端口接通（`HdcChannelStream` 适配任务通道，能力 `{Shell, Logcat}`、8 并发、无 PTY）；`HdcDirectSessionPool` 不再持有任何租约，改为对"Comm 已稳定持有的设备"做引用计数，归零时经 `ReleaseSettledDeviceAsync` 撤销保管；`EdlConnectionCache` 与 `MtkConnectionCache` 的全部释放路径改经注入的 `ReleaseDevice`（先归还借用、再撤销保管），不再依赖 `DeviceLease.DisposeAsync` 产生真正拆除。**未验证**：HDC 通道流未在鸿蒙模拟器实测；EDL/MTK 缓存的释放语义改动没有对应真机回归（本机无 EDL/MTK 设备），只有静态与全量测试背书。同批次追加：全志（Sunxi）九项多步操作（状态、容量探测、MBR、分区回读、内存读写、地址调用、FES 重启、镜像刷写）移入 Comm 的 `DeviceController.QuerySunxiStatusAsync`/`ProbeSunxiCapacityAsync`/`ReadSunxiMbrAsync`/`ReadSunxiPartitionsAsync`/`ReadSunxiMemoryAsync`/`WriteSunxiMemoryAsync`/`ExecuteSunxiAsync`/`RebootSunxiServiceAsync`/`FlashSunxiAsync`，宿主只保留 FEL→FES 引导服务与重枚举重连（依赖宿主发现快照），并以 `SunxiServiceStatus`/`SunxiPartitionReadRequest` 在边界映射；全志真机未验证。 |
| Windows x64，Debug（统一设备发现生命周期批次） | 2026-12-03 | Debug 全量构建 0 警告 0 错误；`format whitespace` 与 `format style` 均零退出码；`Devices` 731 通过 / 0 失败 / 0 跳过、`Protocols` 782 通过、`Architecture` 28 通过；`tools/unisoc-probe` 独立构建 0 错误；`%TEMP%` 下的仓库外真机直写探针三轮均为 `adb_direct_usb=PASS`、`hdc_direct_tcp=PASS`、`adb_server_absent=PASS`、`EXIT=0`（ADB 直连 USB：`Route=direct-usb`、`UsesServer=False`、`getprop`/`id` 有输出；HDC 直连 `127.0.0.1:5639` 的 hdcd，`PeerBanner=localhost`；5037 探针 `Refused` 且命令后仍关闭）。本批次改动：单一 `BringUpAsync`（删除 7 个厂商命名公开入口）、驱动占用仲裁取代 `SerialCapableProtocols` 白名单、Comm 稳定持有（`SettleAsync`/`SettleByKeyAsync`/`SettleLease` + 空闲清扫 + 移除/模式切换释放）、指令端口/流端口/操作端口、`DeviceLease.DisposeAsync` 对已稳定租约改为"归还借用"、宿主租约原语改为经 `Operations` 借用、Unisoc 与 Tegra 编排移入 Comm、宿主串口监视器迁入 `BootPortWatcher`、MCP 网关改走指令端口（server 目标仍以 `OpenAsync+SettleLease` 交给 Comm）。**未验证**：MTK/紫光/EDL 真机（本机无实机），因此到达路径、串口仲裁与 `FailClosed` 收紧只有静态与回归背书；HDC 流端口已接通（`shell`/`logcat` 两类通道经 `HdcChannelStream` 适配，`MaxConcurrent=8`，无 PTY），但**未在鸿蒙模拟器上实测**（本轮只做静态与回归验证）；`FileTransfer` 与 `ScrcpyHandoff` 仍只对 ADB 声明；Linux/macOS 后端未验证。NativeAOT：`dotnet publish UotanStudio.Desktop/UotanStudio.Desktop.csproj -c Release -r win-x64 --self-contained` 成功，产物 `UotanStudio.Desktop.exe` 173,956,608 字节（2026-12-03 20:24），告警仍为既有 IL2026 集合，未出现新的裁剪/AOT 错误。 |
| Windows x64，Debug（测试集全量审查与精简） | 2026-11-30 | Debug 全量构建 0 警告 0 错误；本次改动文件的 format whitespace/style 双门零退出码；全量 6926 用例，6926 通过，0 失败，0 跳过。精简前基线 7024 用例，2 次复跑分别 2/1 失败，均由并行会话在仓库内遗留的 `undefined/temp/simd-probe-*/probe.csproj` 触发解决方案成员门，非产品回归；NativeAOT win-x64 self-contained 发布成功（exit 0），告警仍为既有 IL2026/IL3053/IL2104/SATORI002 集合 |
| Windows x64，Debug（C# 15/.NET 11 优化批次） | 2026-11-24 | restore、Debug 全量构建成功，0 警告 0 错误；format whitespace/style 均零退出码；全量 6643 用例，6643 通过，0 失败，0 跳过；NativeAOT win-x64 self-contained 发布成功，告警集合与未修改 HEAD 基线完全相同 |
| Linux ARM64，Debug | 2026-11-12 | 全量 9334 用例，9304 通过，0 失败，30 跳过；构建 0 警告 0 错误 |
| RISC-V（SpacemiT X60），Debug | 2026-11-12 | 全量 9334 用例，9287 通过，11 失败，36 跳过；失败均为平台环境缺口 |

- 2026-11-30 精简：删除 12 个测试/夹具文件（守墓式架构门、历史批次 Net11/Regression、零引用 SyntheticElfBuilder），剔除 16 处重复/恒真/冻结基线与退役键断言；4 个仍有唯一覆盖的批次用例按行为重命名。日志服务、MCP 检索、脚本 JSON 桥与 Adler32 向量的自动化覆盖保留。
- 2026-11-30 SIMD 全量应用批次：Debug 全量构建受并行会话遗留的 `undefined/temp/simd-probe-*` 与 `.tmp-hap-probe/` 临时目录干扰（解决方案成员门），排除该环境门后全量 7444 用例 7444 通过、0 失败、0 跳过；NativeAOT win-x64 self-contained 发布 exit 0，告警仍为既有 IL2026/IL3053/IL2104/SATORI002 集合。受影响项目单独构建均 0 警告 0 错误；`dotnet format` whitespace/style 对全部改动文件均零退出码。
- NativeAOT win-x64 发布在 2026-11-21 批次已可完成（此前记录的 `ilc` NullReferenceException 不再复现）。2026-11-24 在同一机器、同一发布命令下对照 detached HEAD `6ed78b74` 与优化工作树：两侧均为 39 条告警，代码分布为 `IL2104`×7、`IL3053`×4、`IL2026`×27、`SATORI002`×1，规范化路径后逐行比较多出 0 条、缺少 0 条；`UotanStudio.Hash` 未产生新的裁剪/AOT 警告。
- Linux ARM64 的 SIMD 内核在 AdvSIMD、SVE、SVE2 硬件上执行，`Vector<T>` 宽度为 128 位。
- RISC-V 当前 SDK 的 Roslyn 编译存在多核/R2R 冻结缺陷。测试环境使用 `DOTNET_ReadyToRun=0`、`DOTNET_PROCESSOR_COUNT=4`、`DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1`，并关闭构建期裁剪分析器与 Roslyn 分析器。11 个失败中 10 个疑与 SkiaSharp 相关；`skiasharp.nativeassets.linux` 自 3.119.0 起即含 `runtimes/linux-riscv64/native/libSkiaSharp.so`（4.157.0 要求 `GLIBC_2.38`），故这 10 个失败的根因需按新版依赖重跑复核。
- 2026-12-03 资源拆分批次：`prepare --check --source E:\uotanstudio.assets`（71 个缓存帧 / 74 行合并清单）、`compress --check`（字体片段 3 行）、`publish --check`（71 条目）均零退出码；`UotanStudio.Assets` 项目构建与 Debug 全量 `slnx` 构建 0 警告 0 错误；Assets 命名空间 88 用例 88 通过，Architecture 命名空间 28 用例 28 通过。全量测试 7632 用例通过、0 失败、0 跳过；`dotnet publish UotanStudio.Desktop/UotanStudio.Desktop.csproj -c Release -r win-x64 --self-contained` exit 0，产物 `UotanStudio.Desktop.exe` 173,827,584 字节，裁剪/AOT 告警仍为既有 `IL2026/IL3053/IL2104/SATORI002` 集合，未新增。真实网络同步、atomgit 实网取帧与 GUI 首帧覆盖层生效未验证。
- 2026-12-03 magic 回灌批次：`firmware/magic` 回到版本库内嵌（资源仓库 `2026.12.03` r2 起下架，10 bundle / 70 条目），资源仓库提交 `b447794`（`-s`，无 tag），主仓库未提交。`prepare --source E:\uotanstudio.assets` 报告 `70 unchanged, 1 orphan(s) removed`、`74 rows (70 remote + 4 local)`；`prepare --check --source` 报告 `70 frames and 74 manifest rows match`；`compress --check` 报告本地片段 4 行 up to date；`publish --check --revision 2` 报告 `70 entries match`（选择已排除 fonts 与 firmware/magic）。Debug 全量 `slnx` 构建 0 错误，另有 4 条 `xUnit1051` 警告来自并行会话新增的未跟踪文件 `UotanStudio.Tests/Devices/SettledDeviceRegistryTests.cs`（非本批次改动）；Assets 命名空间 88 用例 88 通过，Architecture 命名空间 28 用例 28 通过；`dotnet format` whitespace/style 均零退出码。

## SIMD 指令族实测与进程级回退

以下分「本机实测」「静态审查」「未验证边界」三类记录。指令族支持只说明处理器或运行时报告了哪些能力，不等于对应算法内核在本机真正执行。

**本机实测（Windows x64，SDK / 运行时 11.0.100）**

- 一次性 .NET 11 探针（在 `%TEMP%` 构建、运行后删除）报告 `Avx512F`/`Avx512BW`/`Avx512DQ`/`Avx512VBMI`/`Avx512VBMI2`、`Pclmulqdq` 的 V256/V512 形态、`Gfni`/`Gfni.V256`/`Gfni.V512`、`AvxVnni` 均可用；`Avx10v1.IsSupported=false`（AVX10 不可用），`Vector512<byte>.Count=64`。这属于运行时能力探测，不是算法内核的正确性或性能实测。
- 同一探针确认三个强制回退开关在本机生效：`DOTNET_EnableAVX2=0` 令 `Avx2`/`Avx512F`/`Avx512BW` 同时不可用；`DOTNET_EnableAVX512=0` 只令 AVX-512 族不可用、`Avx2` 仍可用；`DOTNET_EnableHWIntrinsic=0` 令上述 x86 intrinsic 与 `Vector128.IsHardwareAccelerated` 全部不可用，而 `Vector512<byte>.Count` 仍为 64（编译期形状不随开关变化）。
- 2026-11-30 用 `tools/simd/Invoke-SimdIsaFallback.ps1 -NoBuild` 跑四场景（baseline、`DOTNET_EnableAVX2=0`、`DOTNET_EnableAVX512=0`、`DOTNET_EnableHWIntrinsic=0`），每场是独立 `dotnet test` 进程，默认类为 `SimdOpsEquivalenceTests`、`SimdOpsProcessCeilingTests`、`Adler32VectorTests`、`AvbFecVectorMultiplicationTests`，均带 `--minimum-expected-tests 1`：四场各 461 用例、461 通过、0 失败、0 跳过、退出码 0。包装脚本 `Force-Avx2Off.ps1`、`Force-Avx512Off.ps1`、`Force-HwIntrinsicOff.ps1` 均已实测，其中 `Force-Avx512Off.ps1` 另以显式 `-Project` 参数复跑 baseline 与 AVX512-off 两场，退出码同为 0。脚本逐场打印实际环境变量、完整测试命令、结果摘要与退出码；测试宿主输出留在仓库默认 `bin/obj`，未重定向到仓库外。
- 上述通过只证明强制回退后结果与基线一致，不证明各场景实际选中了哪条内核，也未测吞吐。

**静态审查（截至 2026-11-30 22:40 +08:00）**

- `SimdOps.IsFamilyAllowed` 同时尊重 `ForceSoftwareFallback`、`ProcessSoftwareFallback` 与 `ProcessIsaCeiling`；算法级调用方 `Adler32`、`Crc32c`、`Crc32Register` 与 `AvbFecCodec` 均已在各自分派入口调用它， ceiling 拒绝时回退各自标量/查表路径。`Nv12ToBgraConverter` 因 Media 项目零依赖不能引用哈希库，改由宿主 `HardwareAccelerationService.ApplyPolicy` 把 ceiling 映射为 `Nv12ToBgraConverter.SimdGate` 的布尔开关，映射规则与 `DispatchOrder` 一致。
- `SimdOpsEquivalenceTests` 显式调用每个内核，处理器不支持的内核静默回退标量。因此该套测试全绿不能推出某个 ISA 在本机执行过；进程级强制回退必须靠独立进程的环境变量开关，即上述脚本。
- `SimdIsa.Avx10` 只用于指令族登记、分派顺序与 `Vector512<T>` 由 JIT 降级到 512 位寄存器的准入判断；仓库没有 AVX10 专属 intrinsic，本机 AVX10 不可用，故该族不会被选中。

**未验证边界**

- AVX10 路径本机不可执行，`Vector512<T>` 的 JIT 降级只经静态审查。
- NV12 转换已新增 `UotanStudio.Tests/Media/Nv12ConversionTests.cs`（170 用例，独立标量参考 + 多几何/matrix/range/stride/门控组合）；`tools/simd/` 脚本默认类清单需纳入该测试类后，进程级强制回退才会覆盖媒体路径。宿主 SimdGate 映射只做静态审查与单元门控等价验证，未做设置页人工点击验证。
- 脚本只屏蔽运行时 ISA 报告，不模拟物理上不支持该指令的 CPU；回退后的实际内核选择没有断言。

## 真机验证覆盖

- LoongArch64/RiscV64 运行时发射向量内核（2026-11-21）：SpacemiT X60（OrangePi RV2，`rv64imafdcv_zbc`，VLEN=256）上以 .NET 11 社区 SDK（filipnavara/dotnet-riscv 11.0.100）运行 `SimdProbe`：`SimdCapabilities.Describe()` 报 `supported=Scalar|RiscVVector;active=RiscVVector;width=256;native=ready`、`hardwareAccelerated=True`；四个分派原语（Xor/XorConstant/SumBytes/XorFoldWords）在 32 个边界长度（0–300000）与强制回退开关下逐位等于标量预言。同机 C 探针（gcc 14.2，同一机器码）内核等价 PASS、memfd 双映射发射页执行一致、`getauxval(AT_HWCAP)` V 位与 vlenb=32 确认；发射机器码与 GNU as 汇编产物逐字节一致（sha256 `c343a389af030751`）。
- LoongArch64 侧（3A6000，Features 含 lsx lasx crc32）：**.NET 管线级验证通过**——`SimdCapabilities.Describe()` 报 `supported=Scalar|LoongArchLsx|LoongArchLasx;active=LoongArchLasx;width=32;native=ready`、`hardwareAccelerated=True`、四原语 dispatch 等价 PASS、CRC32C 查表路径正确。C 探针同字节验证 kernels=PASS。期间发现并修复三处内核缺陷：循环曾为 do-while 结构（长度 0 越界执行一轮）；`xvilvl/vilvh` 操作数顺序与假设相反（sum 结果恰为 `(真和 mod 256) << 24`）；fold 守卫单位误用字节（应为 16/8 词，尾块被丢弃）。机器码由真机 GNU as 与 Alpine 交叉 binutils 2.45 双重汇编逐字节一致；memfd 双映射发射页执行一致（fresh/热页/flush 三态 OK）。
- Windows 真机已覆盖 EDL 设备识别、WinUSB 接管与取消接管往返、ADB 与初始 USB 快照；取消接管后设备恢复 `qcwdfserial`，Problem 0。Windows 串口 `COMn` 回退未验证。
- Windows 真机 ADB/HDC 直写端点验证（2026-12-03，统一设备发现生命周期批次的前置实测）：先关停本机 adb server（MuMu 自带 `adb.exe`，pid 29936）并确认 5037 无监听，再用 `%TEMP%` 下的独立宿主（`<Reference>`+`<HintPath>` 引用已构建的 `UotanStudio.Comm` 程序集，未写仓库任何文件）经公开 API 执行。ADB 直写：`EnumerateUsb()` 选中 `05C6:90DB` 的 `MI_05`（`FF/42/01`，USB 序列号 `6b24c48f`）→ `OpenLeaseByKeyAsync(..., DeviceSessionKind.Adb)`，`Endpoint.Route=direct-usb`、`IAdbDeviceSession.UsesServer=False`、`PeerVersion=0x1000001`，`getprop ro.product.model`=`sm6150 for arm64`、`id`=`uid=2000(shell) ... context=u:r:shell:s0`，退出码均 0。HDC 直连：`OpenNetworkHdcSession("127.0.0.1", 5639)`（该端口由模拟器 `Emulator.exe` 持有，是 hdcd；hdc server 在 17035）`PeerVersion=1`、`PeerBanner=localhost`、`uname -a` 返回 `Linux localhost 5.10.210 ... x86_64 Toybox`。未经 server 中转的反向对照：5037 实时 `Refused` 且命令执行后仍无监听；直写会话存活期间 `OpenServerAdbSession("6b24c48f","127.0.0.1",5037)` 以 `SocketException` 失败；把 daemon 握手打到 hdc server 端口 17035 被拒（`InvalidDataException: Invalid or unsupported HDC daemon header`），而 17035 以 `HdcServerClient.DetectServer=true` 与 `ListTargets()` 返回 1 行（`127.0.0.1:5639`）证明其 server 角色。hdc server 被杀后约 1.5 秒被守护进程重启（pid 26672→31372），故“server 不在监听”不作为判据。同一台 SM6150/QRD 工程机：`9806169E` 是 `MI_00`/`MI_01` 与复合父节点 `BusReportedDeviceDesc` 里的 SN 文本，`6b24c48f` 是 `MI_05` 的 USB 序列号描述符，即 `ro.serialno`。本批次未涉及 MTK/紫光/EDL 真机，`HandshakeMtk*`/`HandshakeUnisoc*`/`OpenVcomLeaseAsync` 等到达入口的真机行为**仍未验证**。
- Linux aarch64 真机已验证 EDL 串口回退：`qcserial` 绑定 9008 后经 `EdlSerialPortFallback` 找到 `/dev/ttyUSB0`，完成 Sahara、programmer 上传与 Firehose 初始化。Firehose `power reset` 在 ACK 后约 1.0 秒断开、约 39 秒重新枚举为 05C6:90db。
- SpacemiT 整包烧录已在 OrangePi RV2/K1 完成；勾选子集烧录、LE2110/ferrari 的 EDL 整包烧录与通用 fastboot 子集路径未上真机。
- 全志整机烧录、RKDL 真机维护命令、macOS/HarmonyOS USB 后端与部分 HDC 文件收发没有真机通过记录。
- 紫光展锐（Unisoc）深刷协议只有线格式与模拟传输证据：BootROM/FDL1/FDL2 阶段识别各线路、两级加载器上传、原生分区表、GPT 读取、分区读写擦、禁转义与 Chip UID 未上真机。帧校验和按大端 16 位字求和、折叠两次取反、奇数尾字节按原值累加，收发两个方向同值且无方向性字节交换；该字序由向量测试覆盖，未上真机。
- 紫光展锐刷写计划的选取范围已用真实 PAC 包核对：包内目录条目由 `type=1` 镜像、XML、FDL 与零长度操作条目组成；scheme 的 `Flag` 区分有负载的镜像步骤与无负载的操作步骤，scheme 选取的镜像集合与包内 `type=1` 条目集合相同，仅顺序不同，因此刷写计划按 scheme 声明顺序驱动，包目录顺序不参与。`flash_use` 在多数条目非零，不具选取力，未用于过滤。以上是文件级证据，写入设备仍未上真机。
- 上述方案的语义已逐条落到本仓库实现：`Flag` 按第 0 位掩码判断是否需要负载，无负载步骤是擦除或检查操作，不携带镜像；`CheckFlag` 暴露为 `SprdPacSchemeStep.IsMandatory`，表示全选也不能清除，默认仍全选。scheme 由产品名经 `/BMAConfig/ProductList/Product[@name]/SchemeName` 选取，产品名取自 PAC 头的 `szPrdName`；仓库按 `PacImage.ProductName` 精确匹配，产品名缺失或匹配不唯一时回退到第一个携带 FDL 角色的 scheme。`Flag=0` 的操作步骤中以 `EraseFlash` 开头的展开为擦除计划条目与界面行，`PhaseCheck` 等检查类步骤不列入；擦除行不参与全选，勾选时先弹确认框，执行时按分区名擦除并沿用 NV 分区保护。
- 紫光展锐厂商驱动包 `drivers/unisoc-spreadtrum`（13 个负载：`sprdadb`/`sprdvcom`/`sprdvmdm`/`rdavcom` 的 INF+CAT、`amd64__sprdvcom.sys`/`amd64__sprdvmdm.sys`/`amd64__rdavcom.sys`、`amd64__WdfCoInstaller01009.dll`、`amd64__winusbcoinstaller2.dll`）由远程资源仓库的 `drivers/unisoc-spreadtrum` bundle 提供，版本库不再保存驱动帧；`dotnet run tools/prepare-embedded-assets.cs -- --check --source E:\uotanstudio.assets` 报告 71 个缓存帧与 74 行合并清单一致，`dotnet run tools/publish-embedded-assets.cs -- --version 2026.12.03 --revision 1 --check` 报告 71 条目与资源仓库 `index.json`/`frames/` 一致。USB 树接线由 `UsbDriverInstallWiringTests` 覆盖（紫光下载口 `VID_1782&PID_4D00` 与 ADB 复合口 `VID_1782&PID_5A5B&MI_01` 经 `DriverPackageCatalog.FindMatch` 解析到该包并给出 `CanInstallDriver`，未匹配 ID、已绑定驱动、非 Windows 驱动信息三种情况保持隐藏）。本机无紫光实机，`sprdadb.inf`/`sprdvcom.inf` 的暂存与绑定未在真机验证。
- 紫光展锐主网格的列数据来自两个独立来源，均已用真实 PAC 核对：`Product/FlashTypeID`（该包为 `1`，按官方 XML 头注释即 Nand flash）提供存储介质；scheme 每个 `File` 的 `IDAlias`/`Type`/`Block@id`/`Block/Base`/`Block/Size` 提供文件标签、命令、分区、偏移与大小，与官方 `MainPage.cpp` 的 `m_lstProductInfo` 填充一致（`FileID`←`szIDAlias`、`Base`←`arrBlock[j].llBase`、`Size`←`llSize`、`FileType`←`szType`，列名见 `DLoader.rc:818` 的 `IDS_PRODUCT_INFO_COLUMN`）。PAC 目录条目的 `Addr`/`AddrNum` 在真实包中全为 `0x0`，因此偏移只能取自 scheme。该包实测：`FlashTypeID=1`，39 个 `File` 各恰有 1 个 `Block`，`Base` 除两个加载器外全为 `0x0`，`Block/Size` 仅 `ProdNV=0xA00000` 与 `PhaseCheck=0x100000` 非零。镜像字节仍从 PAC 流式读取，不做解压；文件列显示 `PAC:<包内文件名>`，用户可为单行改选外部文件，运行时只替换该行的镜像来源。界面列显示未做人工验证（本机无紫光实机，且该页依赖真实设备端点）。
- 紫光展锐主网格「偏移量」列按官方行为取分区名而不是字节偏移：`MainPage.cpp:611-617` 在 scheme 声明了分区表且 `Block@id` 非空时用 `szRepID` 覆盖 `llBase` 的显示，因为真实偏移由设备分区表决定、只有接入设备后才存在。真实包实测 39 个 `File` 中 `Block/Base` 仅两个加载器非零（`FDL=0x00005500`、`FDL2=0x9EFFFE00`），37 个为 `0x0`，而这些条目的 `Block@id` 全部有值，按官方规则代入后该列 39/39 行均有显示；PAC 目录条目的 `Addr` 全为 `0x0`，不参与。`Block/Size` 的 `0x0` 在官方列表里置空，故实现取 `Block/Size` 非零值、否则回退负载长度。设备侧真实分区偏移经 `UnisocFlasher.ResolvePartitionsAsync` 的 GPT/原生表解析，与本列显示无关。此后「读分区表」按钮在已加载 PAC 时不再整表替换，而是按 scheme 的 `Block@id` 与设备分区名匹配后只回填偏移列（大小列保留包内值），使偏移列显示设备真实字节偏移；未匹配的行保留 scheme 原值。匹配必须按分区名而非行名，因为负载行名是 scheme 标识（如 `BOOT`）而设备分区名为 `boot`。该回填要求设备已连 FDL2（`RequireStorage` 对非 FDL2 抛错），本机无紫光实机故未做端到端验证。 偏移量改为按包内分区表推导：XML `<Partitions>` 的 42 条 `Partition` 只有 `id` 与 `size`（注释写明 MB），无 offset 字段，官方 `PARTITION_T`（`BMAGlobal.h:145-151`）也只有 `szID`/`llSize`/`llGap`；官方把该表现场拼成 SPPT（`SettingsSheet.cpp:1193`，头 `"par:"`=0x3A726170、项 `"tbl:"`=0x3A6C6274）并以 `BSL_CMD_REPARTITION` 整表下发（`BootModeOpr.cpp:1138`），由设备重建后自行分配位置，因此 scheme 的 `Block/Base` 对镜像全为 0、官方界面用分区名覆盖该列。实现按声明顺序累加声明大小推导偏移，`0xFFFFFFFF`/`-1` 记为占满剩余空间且其后分区无可推导位置。真实包推导出 41 个有界分区合计 4,821,352,448 字节（4.49 GB，与 4 GiB 级 eMMC 相符）。该偏移仅用于界面显示，烧录仍按分区名寻址、不强制位置。重建逻辑本身未实现，未上真机。

- 厂商驱动包（`drivers/*`）已按用户决定在 2026-12-03 整体移除：资源仓库帧与条目、`AssetNames`/`AssetCatalog` 资源键、csproj 嵌入、`DriverPackageCatalog/Installer/Assets/InfReader`、工具箱驱动行与 `--usb-driver-package-*` 提权模式全部删除，USB 树不再有「安装驱动」按钮。当前只保留三条驱动相关路径：Windows WinUSB 自签接管、Linux udev 规则安装、macOS IOKit/USB Host 捕获。上方关于 `drivers/*` 的历史记录（含紫光驱动包暂存与 `UsbDriverInstallWiringTests`）属于移除前的验证，不代表当前构建；移除后全量 7713 个测试通过，`dotnet publish -c Release -r win-x64 --self-contained` 成功。

## 性能

GC 测量（2026-11-07，Release，16 逻辑 CPU，合成分配负载）：

| 模式 | churn / survival / loh | survival p99 / p999 | 累计暂停占比 | 稳态堆 |
| --- | --- | --- | --- | --- |
| Satori Interactive | 1.70–1.81 / 2.57–2.66 / 2.64–2.66 s | 54 µs / 424–441 µs | 3.65–4.00% | 124–126 MB |
| Satori LowLatency | 与 Interactive 相差 ±3% 内 | 50–52 µs / 181–182 µs | 1.60–2.08% | 252–256 MB |
| 默认工作站 GC | 分配吞吐与 Satori 持平 | 2.3 ms / 4.1 ms | 30.1–31.1% | 151–208 MB |

默认 GC 的 survival 完成时间为 11.8–12.2 s，约为 Satori 的 4.5 倍。以上为分配压测，不代表应用混合负载。

包与构建性能：

- ZLinq 同作业对照：`PclusterBlockSum` 46.10→10.51 µs，分配 64 KB→0；`FieldDuplicateGuard` 476.30→162.14 µs，分配 1.55 MB→0.11 MB；`InterfaceRelocation` 耗时 318.93→441.46 µs，分配 1.216 MB→0.480 MB。
- EROFS 打包写数据并行化后，1408 个 4 KB 文件加 1 MB 大文件的 zstd 构建 2587.7–2810.6 ms→1668.8–1789.6 ms，约 1.55×；同规模 lz4 2923.7→1837.6 ms。六次构建镜像 SHA-256 一致。
- 当前 HotPath 基线：`ErofsCompressedExtract` 2649.4 µs/8.32 MB、`Ext4MetadataWalk` 244.8 µs/938 KB、`DeliveryShaChecksumLoop` 44572.9 µs/1.08 MB、`ByteEquivalenceScan` 8202.1 µs/64.5 KB。

C# 15/.NET 11 优化前后（2026-11-24）：Windows x64、Ryzen 7 8845HS、.NET 11.0.0、BenchmarkDotNet 0.15.8、Release、`Short`、`InProcessEmit`、`MemoryDiagnoser`，3 次预热、3 次实际迭代；基线为 detached HEAD `6ed78b74`，两侧使用完全相同的基准源码与固定随机种子 42。基准串行执行，未与构建或测试并行。`Short` 样本量小，以下作为前后筛选值，不作为长期稳态保证。

| 场景 | 基线均值 / 分配 | 优化后均值 / 分配 | 变化 |
| --- | --- | --- | --- |
| Adler32，64 B | 23.135 ns / 0 B | 4.146 ns / 0 B | 耗时约 −82.1% |
| Adler32，65536 B | 18.5359 µs / 0 B | 2.381496 µs / 0 B | 耗时约 −87.1% |
| LP Metadata，1 分区 | 440.0 ns / 2.49 KB | 453.6 ns / 2.38 KB | 耗时在误差范围内，分配约 −4.4% |
| LP Metadata，256 分区 | 158.9102 µs / 155.9 KB | 45.8925 µs / 137.47 KB | 耗时约 −71.1%，分配约 −11.8% |
| Zstd 解压，1024 B | 242.6 ns / 2.05 KB | 184.1 ns / 1.02 KB | 耗时约 −24.1%，分配约 −50.2% |
| Zstd 解压，1 MiB | 267.824 µs / 2049.46 KB | 95.5228 µs / 1024.67 KB | 耗时约 −64.3%，分配约 −50.0% |
| 日志导出，1 条 | 1.332 µs / 6.8 KB | 563.4 ns / 1.5 KB | 耗时约 −57.7%，分配约 −77.9% |
| 日志导出，256 条 | 204.145 µs / 403.09 KB | 188.5097 µs / 389.41 KB | 耗时约 −7.7% 但误差较大，分配约 −3.4% |

### C# 15/.NET 11 特性适配（2026-11-24）

| 位置 | 采用项与理由 | 性能假设与证据 |
| --- | --- | --- |
| `UotanStudio.Hash/Adler32/Adler32.cs` | 各 SIMD 宽度的水平归约改用 `Vector128/256/512<T>.Sum`，保持块大小、Nmax 窗口、非零 seed、标量尾和溢出契约 | 减少逐 lane 提取；上方 64 B/65536 B 基准分别约 −82.1%/−87.1%，标量、禁用 AVX2/AVX512、禁用全部硬件内建路径各 35/0/0 |
| `UotanStudio.Compress/Internal/Lzma2Encoder.cs` | 用固定分块长度直接计算窗口起点，删除只保存索引的 `List<int>` | 减少一次列表分配与写入；无独立基准，该批次窗口边界用例已随测试集精简删除，改动须人工复核 |
| `UotanStudio.Compress/Codecs/Zstd/ZstdBlockCodec.cs` | 精确填满时直接返回原缓冲，短结果使用 `GC.AllocateUninitializedArray<byte>`；截断帧在部分消费后明确失败 | 减少短输出清零与重复缓冲；1024 B/1 MiB 基准分配约减半，该批次 DecompressAuto 用例已随测试集精简删除 |
| `UotanStudio.Compress/Zip/ZipContainer.cs` | 使用 `ReadOnlySpan<char>.Split(char)` 与 `SpanSplitEnumerator<char>` 校验路径段 | 避免路径分段字符串分配；无独立基准，合法/非法路径边界测试通过 |
| `UotanStudio.Compress/Internal/NonDisposingStream.cs` | 直接转发 `Stream` 的 `Memory<byte>`/`ReadOnlyMemory<byte>` 异步重载与可取消 `FlushAsync` | 避免异步数组路径的额外桥接；该批次计数流用例已随测试集精简删除，未测吞吐 |
| `UotanStudio.Firmware/BlockImage/Lp/MetadataReader.cs`、`MetadataBuilder.cs` | descriptor 完整校验后 `EnsureCapacity`；名称查重改用 `HashSet<T>`；构建前 checked 计数并预留表容量 | 消除重复名称扫描的 O(n²) 成本与多次扩容；256 分区基准耗时约 −71.1%、分配约 −11.8%，该批次 golden/容量用例已随测试集精简删除 |
| `UotanStudio.Firmware/BlockImage/Gpt/GptReader.cs` | 仅对 entries 副本 `Array.Sort` 检查重叠，移除 LINQ 排序管道 | 减少排序分配并保持 image order；重叠/反序非重叠测试通过，未测大分区表耗时 |
| `UotanStudio.DD/Images/ImageProbe.cs` | 单遍统计 ZIP 文件条目并限制诊断名称数量与长度 | 消除二次枚举并限制异常消息分配；该批次诊断消息用例已随测试集精简删除，未测大型 ZIP |
| `UotanStudio.Comm/Routing/DebugBridgeRoute.cs` | 用 .NET 11 `Socket.ConnectAsync(EndPoint, CancellationToken)` 替换手工 SAEA/TCS/取消注册 | 降低连接探针实现与分配复杂度；当前由 `DebugBridgeRouteTests` 覆盖模式、TTL、取消与 deadline 映射，未测吞吐 |
| `UotanStudio.Net/Agc/AgcClient.cs` | 六个 JSON 解析入口接受 `ReadOnlyMemory<byte>`，数组热路径直接 `JsonDocument.Parse`，Span 入口保持兼容 | 避免 Span 入口为 JSON 文档复制整包；该批次 Memory/span 用例已随测试集精简删除，当前由 `AgcClientTests` 覆盖解析语义，未测真实网络吞吐 |
| `UotanStudio.Net/Http/HttpDownload.cs` | 32 个镜像源测速共用 `ArrayPool<byte>` 租借的 64 KiB 缓冲 | 减少每轮镜像探测的固定大数组分配；超时、取消、重试与发布语义不变，未测真实网络吞吐 |
| `UotanStudio/Services/Logging/LogFileService.cs`、`LogFileSink.cs` | `Utf8JsonWriter` 直接写 UTF-8 NDJSON，配合 `PipeWriter`、源生成 JSON、`Utf8JsonWriter.Reset` 连续输出多个根值 | 移除 JSON 中间字符串和重复 UTF-8 编码；1 条日志耗时约 −57.7%、分配约 −77.9%，256 条分配约 −3.4%；golden、Unicode/转义/空枚举、预取消不写入、多记录 sink 均有测试 |
| `UotanStudio.Pipeline/Delivery/Tools/Tools.cs` | 首次 await 前判定 zstd 需求，统一准备目标平台；同时补齐 Recovery-only Linux zstd 暂存遗漏 | 避免按不完整平台集合重复执行异步准备；该批次定向用例已随测试集精简删除，当前未测完整交付耗时 |
| `UotanStudio.Scripting/Apis/ScriptApis.cs` | 模拟 API 的手写 JSON 改为具体 record 与 `JsonSerializerContext` 源生成 | 降低字符串拼接分配并适合 NativeAOT；字段、转义、Unicode、NUL 与字符串桥测试通过，未测脚本吞吐 |
| `UotanStudio.Mcp/Tools/McpMetaToolFactory.cs` | 构造时缓存规范化 `SearchIndex`，查询只规范化一次，结果列表按目录容量预留 | 避免每次搜索重复规范化全部 action；golden 排序/分数、limit、domain fallback 测试通过，未测大目录搜索耗时 |

本批次未采用的语言/BCL 特性：union 类型、closed/extension/indexer 语法与 labeled break 没有不改变公共契约的合适落点；`Enumerable.Join` 的 full join、ZIP CRC 新入口、AES Key Wrap/X25519、随机数新 API 等没有对应的现有业务路径；`AssetBundle` 当前仅 15 项，冻结集合的构建与查找收益不足，保留原实现。附件中的集合表达式 `with(capacity: ...)`/`with(comparer: ...)` 在 SDK 11.0.100/C# 15.0.0 的前置、后置形式均编译失败；`Process.StartSuspended`、`Vector*.Concat`、`Utf8JsonWriter.Reset(JsonWriterOptions)` 不存在。新增 Stream 类型只确认三种，AES Key Wrap 的增量是 RFC 5649 padded 形态，均未为满足清单而改造生产代码。

设备链路（真机）：

- eMMC 整盘写入 8,791,261,184 B 耗时 5 min 28 s（约 27 MB/s），回读前 1 MiB 一致；整盘写入后的启动未验证。
- SPINOR 4 MiB loader 全量回读一致，用例 35 s；末块擦除后回读全为 `0xFF`。
- HDC 详情 11 条查询合并会话后 8106 ms→约 1215 ms；ADB 详情合并查询与静态属性缓存使完整读取 3829 ms→650 ms。
- Windows USB 全量扫描 32–34 ms，增量 13–18 ms；48 个端点，连续增量集合一致。

## 已知不稳定项与门控

- 当前测试集不含环境变量门控或 `Assert.Skip`；外部样本、原生工具与真机验证在仓库外完成。
- SIMD 进程级强制回退不在测试内做环境门控，而是由 `tools/simd/` 脚本在独立 `dotnet test` 进程设置 `DOTNET_Enable*`；测试集本身仍无 `Assert.Skip`。
- `RealSampleIndex` 在样本变量缺失时抛错，`SelinuxPolicyParserTests` 以异常文案断言该路径；`FileMagicDifferentialTests` 依赖 GNU `file`，`PATH` 指向 WinuxCmd 等替代实现时会误报 4 例。
- `ErofsRebuildOptimizerTests` 与 `ErofsCaptureFidelityTests` 共用进程级 `ErofsBuildDefaults.RebuildOptimization`，必须在 `[Collection("Workspace state")]` 中串行。`NodeTypeRegistry`/`PluginRegistry.Shared` 的写入方必须在 `[Collection("Node type registry")]` 中串行。
- `HdcServerTransferTests` 在并行负载下出现并发计时抖动，单类复跑通过；全量失败不能直接归为协议缺陷。
- EROFS 用例断言 inode 形态、advise 位或镜像字节时必须固定 `BuildTime` 与源 mtime。EXT4 默认日志超级块 UUID 随机，默认参数下不保证逐字节相同。
- 测试宿主输出目录必须留在仓库内；测试临时文件必须写入 `%TEMP%` 并在结束后删除。
- 架构门已知缺口：`FormatProbeBoundaryGuardTests` 只匹配字面拼写；`ContainerBoundaryGuardTests.AllowedPaths` 为空；分层门未覆盖 `Views/Editors/ScreenMirrorPixelBuffer.cs` 对 `UotanStudio.Media.Decoding` 的导入；`ProjectReferenceDirectionGuardTests` 跳过 `UotanStudio.Tests`。
- 终端包装命令拦截：会话的 ESC/CSI/OSC 状态机已实现（协议序列原样转发、不进镜像、不置失步；仅方向键、Home/End/Delete、Tab 等行编辑序列交还 shell），包装命令定向测试 71/71 通过。真实 GUI 人工键盘输入的端到端复核未执行，属未验证边界。

## 未验证边界

**固件与文件系统**

- 仓库内没有真实 IMAGEWTY 镜像；夹具按参考结构合成。真实 V1 镜像占比、`original_length` 语义与加密容器密钥未实测。`checksum` 只报告不校验，Twofish 解密未实现。
- 多片 NAND/NOR 整片擦除、eMMC `ERASE_LBA` 分支、SD/UFS/PCIE/SATA 按地址写入与擦除未上机；eMMC 整盘写入后的启动未验证。
- `prm` 命令没有实现，无法执行格式对照。

**哈希与 SIMD 发射内核**

- LoongArch `crcc.w.*.w` 指令族与 crc32c_le 寄存器约定不匹配（16 个 (seed, byte) 采样点与正常域/反射域共 32 种假设均不符），LoongArch64 上 CRC32C 维持查表路径；指令语义反推未完成，属开放项。
- RiscV64 的 CRC32C Zbc clmul 折叠未实现（反射域寄存器与多项式消息的映射推导未完成），维持 slice-by-8。
- Windows x64 的 AVX10 不可用，AVX10 路径与 `Vector512<T>` 的 JIT 降级未实测；算法级 `IsFamilyAllowed` 接入与 NV12 自动化门禁状态见「SIMD 指令族实测与进程级回退」。

**设备与协议**

- 没有全志设备：FEL/FES 握手、DRAM 轮询、组件槽位上传与整机烧录未上机；`Flash` tag、4 字节 flash 类型内联负载、稀疏分区写入、`(Normal, action)` 工具模式与 NAND/SPI NAND boot0 查询待真机确认。
- 没有展锐下载设备：BSL 探测（CHECK_BAUD 单字节/CRC16 修正线/静默重试线）、FDL 上传 528 分块、原生表 0x4C 记录与 64 位长度布局（80/88 字节）、原生表容量单位、USB 直连批量路径与 512 字节端点 ZLP 特例、macOS 串口形态均未实测；`1782:4D00` 之外的产品 id 未纳入发现。
- RKDL `WIPE`、子码返回值、坏块位图与 SDRAM 重枚举只有线格式证据；maskrom→usbplug 端到端与无 loader 烧录未复测；`bcdUSB` 阶段证据未在真机观测。
- SPINOR/SPINAND/SATA/PCIE/UFS/RVD 的存储切换只有 eMMC/SD 可对照官方工具；READ_STORAGE 多位置位语义未观测。
- Windows 未覆盖 alt setting 切换与 Legacy/Rockusb 分支；Linux、macOS、HarmonyOS 后端只有编译与静态核对；macOS IOKit 与 HarmonyOS DDK 路径未上机。
- HDC 文件收发、ADB 通道逐帧 trace 与调试模式未用真实设备执行；HDC 缓存复用未在 HarmonyOS 真机跑完第二轮；运行中拔插设备只经代码路径验证。

**内嵌资源与字体源**

- 字体源缺口（2026-12-03）：`reference/resource/fonts-source/` 只有 MiSans 的源 TTF，JetBrains Mono 的两份可变字形上游源文件在当前工作副本和 git 历史里都不存在。`Assets/manifest.tsv` 的三行是用既有字体帧解出的字节重建的（字体帧字节未变，`compress-embedded-assets.cs --check` 通过），但上游源文件未重新验证；补齐源文件后重压缩仍属未验证边界。
- 资源拆分（2026-12-03）：驱动、`ohos/device` 与 `delivery` 的帧改由 prepare 缓存嵌入，版本库不再保存这些二进制；`firmware/magic` 曾短暂改由资源仓库提供，随后按用户决定回到版本库内嵌（`UotanStudio.Assets/Assets/firmware/magic/CompiledMagicData.zst`），资源仓库相应降到 10 bundle / 70 条目（`2026.12.03` r2）。magic 帧是逐字节从资源仓库复制回来的，解压校验为 3,045,111 字节、sha256 `9bc9461d…`；MagicGen 的默认输出路径只用 `--dry-run` 核对，未在默认路径真实重生成，`CompiledMagicData.g.cs` 未重写（仓库版本与当前生成器的头注释行有历史差异，常量一致）。

**界面与平台**

- 日志窗口、比较窗、设备信息表、烧录页行状态与文件选择热区的视觉布局未逐项目视；桌面键鼠交互、弹层与设置页 GC 区块未人工实测。
- 设置页「硬件加速」列表（检测到的内核族单选、自动/降级目标下拉）与「内嵌资源」列表（内嵌载荷与派生缓存的导出/清除、驱动包安装与卸载按钮态）只经编译、静态核对与单元测试覆盖，未人工实测：真实点击、提权 `runas` 暂存/移除的完整往返、卸载后按钮回到安装态的刷新时机、以及非 Windows 平台的不支持提示都未在界面上走过。
- 「内嵌资源」第三轮调整（内嵌载荷、驱动包、网络下载缓存与 Root 补丁包合并为单一列表，去掉重复条目；安装/卸载按钮只在驱动包条目上出现，非驱动条目不再渲染该按钮；下载到本地的非内嵌组件追加「版本详情」小箭头，展开后逐条显示版本名与磁盘路径）只经编译与静态核对：折叠状态的箭头旋转、展开后子行的截断宽度、以及驱动包在安装态切到卸载态时按钮文本与可用性的联动都未人工实测。
- 驱动包条目不在 Windows 上随包，可安装性由 `DriverPackageCatalog.IsAvailable` 内嵌的 `OperatingSystem.IsWindows()` 承担，设置页不再额外加平台判断；该路径在非 Windows 宿主上的实际表现（条目仍列出、按钮不渲染）未在实物系统上确认。
- 「内嵌资源」第四轮调整（Root 补丁包条目追加体积与路径下拉框、展开后每条派生条目各自带删除按钮、驱动包条目补上导出按钮、安装/卸载文本统一为「安装驱动 / 移除驱动」并与其他操作按钮对齐）只经编译与静态核对：下拉展开后的行高与路径截断、逐条删除后父行的体积/计数刷新、导出成功/取消时的状态提示都未人工实测。
- 设置卡片行对齐修复（2026-11-27）把「硬件加速」下拉框从竖向 `settings-row-block` 移入 `settings-row` 网格的 `Grid.Column="1"`，与其他设置卡片一致，标题与控件同行；同时修复「内嵌资源」条目容器 `StackPanel`/`Grid` 的缩进错位。根因是控件作为竖向栈的兄弟节点会独占一行，以及 XAML 缩进层级塌陷，与换行符无关（已核对文件为纯 CRLF、无 `&#10;` 类实体、`Settings*.resx` 无内嵌换行）。该修复只经编译与静态核对，行内对齐、窄窗口下标题换行与下拉框右对齐未人工实测。
- 长会话下的 64 Mi 字符日志预算、单文件磁盘占用与磁盘写满路径未压测；真实 `%AppData%/UotanStudio/logs` 会话未跑完。
- MSIX 打包、macOS .app 打包与打包态安装冒烟未验证；AppPaths 首跑迁移仅经单元测试覆盖，真实升级路径未实测。HAP 签名与 AGC 编排未经真实账号流量验证；真机装机链路未验证（交接文档 `HAP_SIGNING_HANDOFF.md`）。
- 除 win-x64 外的 RID 发布未在宿主全量上执行：riscv64 cross JIT 方案（官方 x64 `ILCompiler` 宿主包 + 自建 `libclrjit_unix_riscv64_x64.so`）尚未在 runner 上端到端跑通；`loongarch-publish.yml` 的 qemu 方案未执行过。release.yml 的 musl 两个 RID（alpine 容器发布）与 package.yml 的 MSIX/DMG/deb/rpm/apk/pacman 打包链均未在 runner 上运行。
- CI `dotnet test --solution` 路径与 Runner 机器未实测；Satori GC 的延迟与吞吐特性只在合成负载测量，应用混合负载与长期运行未验证。
- C# 15/.NET 11 批次未执行真机、GPU、原生文件系统挂载或发布产物启动冒烟；NativeAOT 仅证明发布成功。基准因 BenchmarkDotNet 0.15.8 的进程外工具链不识别 `net11.0` runtime moniker 而使用 InProcess，且 `Short` 只有 3 次实际迭代，不能替代长期稳态或 AOT 性能测量。`DebugBridgeRoute` 的公共 3 秒墙钟截止、跨 OS connect backlog 行为与 `LogFileSink` 的 64 KiB flush 阈值没有独立可观察验证。
- `CommTrace.Write` 的零分配只在类型层面成立，未做分配量基准。

## 冷启动性能（2026-11-23）

- 测量口径：进程创建（`Process.StartTime`）→ 枚举到标题为 `UotanStudio` 的可见顶层窗口；`Process.MainWindowHandle` 统计的是启动完成后的主窗口，不能用于启动窗。
- win-x64 NativeAOT（2026-11-16 构建，优化前）：启动窗 4502–4887 ms，主窗口 5034–5413 ms（各 3 次）。
- win-x64 NativeAOT（2026-11-23 构建，优化后）：启动窗 353–584 ms（3 次），主窗口 5243–5622 ms。
- Debug（优化后，含 `[cold-start]` 埋点）：进程创建→启动窗约 1862–1901 ms；其中运行时初始化约 255 ms、设置/迁移约 180 ms、Avalonia 平台初始化约 140 ms、App.axaml 加载约 560 ms（Debug JIT）、字体解压/启动窗构造约 490 ms、`Show` 约 140 ms。设备监视器构造（同步全量 USB 枚举约 4.15 s）已从 `App.Initialize` 后移到启动窗之后的扫描线程。
- AOT 优化后分解（最快一次）：运行时初始化 52 ms、设置/迁移/日志/构建器 24 ms、Avalonia 平台初始化约 133 ms、App.axaml 加载 26 ms、DI 3 ms、字体/语言/启动窗构造 96 ms、`Show` 41 ms。
- 200 ms 目标未达成：运行时初始化（52–274 ms，受冷缓存与安全软件影响）加 Avalonia 平台初始化（约 133–185 ms）已超过 200 ms，属于框架/平台下限。应用侧可移出的工作（设备枚举、格式注册、插件能力探测）已全部移出启动窗关键路径。
- 单实例转发已端到端验证：已有主实例时第二个进程 304 ms 内以 0 退出，主实例日志确认打开被转发文件（`Properties - Refreshed for Hex document ... forwarded.img`）。
- 设备枚举后移（2026-11-23，Debug）：启动阶段顺序变为 `ApplyingSettings → Services`，不再出现 `Scanning/DevicesFound` 等待；`Workspace` 97 ms、`Window` 2093 ms，监视器在 Shell 之后后台启动（启动窗 2.4 s 时扫描尚未开始），扫描在 `Ready` 后完成（0 台设备）。修复前 `Workspace` 阶段曾因 `AdbLogViewModel`/`ImageViewModel` 构造函数直接访问 `App.DeviceMonitor` 阻塞 1.76–3.55 s。