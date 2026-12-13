# 验证状态与边界

本文件记录当前可复现的验证结果与未验证边界。测试过滤器与环境门控见 `UotanStudio.Tests/AGENTS.md`。

## 门禁基线

Windows x64、Debug 配置下的当前基线：

| 项 | 结果 |
| --- | --- |
| 全量 `slnx` 构建 | 0 警告 0 错误 |
| `Devices` | 912 通过 / 1 环境失败（`AdbTlsTransportTests` 的 PKCS#12 导入被拒）/ 0 跳过 |
| `Protocols` | 1035 通过 / 0 失败 / 0 跳过（Amlogic 三类 75/75） |
| `Architecture` | 15 通过 / 0 失败 / 0 跳过（仅结构门） |
| `Firmware`（含 Amlogic） | 4871 通过 / 48 环境失败（写 `C:\` 根目录、keystore、symlink 特权）/ 0 跳过 |
| 全量测试程序集 | 8389 项 / 51 失败（48 环境 + 1 PKCS#12 + 2 并行抖动，单独复跑通过）/ 0 跳过 |
| `format whitespace` / `style` | 均零退出码 |
| NativeAOT win-x64 self-contained | 通过（publish 退出码 0；仅 SATORI002 实验性 GC 与既有 Avalonia/Dock IL2026，无 Amlogic 相关警告） |

其他平台基线：Linux ARM64 全量 9334 用例、9304 通过、0 失败、30 跳过；RISC-V（SpacemiT X60）9334 用例、9287 通过、11 失败（均为平台环境缺口）、36 跳过。

## SIMD 指令族与进程级回退

指令族支持只说明处理器或运行时报告了哪些能力，不等于对应算法内核在本机真正执行。

**本机实测（Windows x64，SDK / 运行时 11.0.100）**

- 探针报告 `Avx512F`/`Avx512BW`/`Avx512DQ`/`Avx512VBMI`/`Avx512VBMI2`、`Pclmulqdq` 的 V256/V512 形态、`Gfni`/`Gfni.V256`/`Gfni.V512`、`AvxVnni` 均可用；`Avx10v1.IsSupported=false`。
- 三个强制回退开关在本机生效：`DOTNET_EnableAVX2=0` 令 `Avx2`/`Avx512F`/`Avx512BW` 同时不可用；`DOTNET_EnableAVX512=0` 只令 AVX-512 族不可用；`DOTNET_EnableHWIntrinsic=0` 令全部 x86 intrinsic 与 `Vector128.IsHardwareAccelerated` 不可用。
- `tools/simd/Invoke-SimdIsaFallback.ps1 -NoBuild` 在四个独立 `dotnet test` 进程中跑 baseline 与三种回退场景，结果与基线一致。该结论只证明回退后结果等价，不证明各场景实际选中了哪条内核，也未测吞吐。

**静态审查**

- `SimdOps.IsFamilyAllowed` 同时尊重 `ForceSoftwareFallback`、`ProcessSoftwareFallback` 与 `ProcessIsaCeiling`；`Adler32`、`Crc32c`、`Crc32Register` 与 `AvbFecCodec` 均在分派入口调用它。
- `SimdOpsEquivalenceTests` 显式调用每个内核，处理器不支持的内核静默回退标量，因此该套测试全绿不能推出某个 ISA 在本机执行过。
- `SimdIsa.Avx10` 只用于指令族登记、分派顺序与 `Vector512<T>` 降级准入；仓库没有 AVX10 专属 intrinsic。

## 真机验证覆盖

- Windows 真机覆盖 EDL 设备识别、WinUSB 接管与取消接管往返、ADB 与初始 USB 快照；取消接管后设备恢复 `qcwdfserial`，Problem 0。
- Windows 真机 ADB/HDC 直写端点经公开 API 验证：ADB 直写与 HDC 直连均通过，adb server 缺席场景通过。
- Linux aarch64 真机验证 EDL 串口回退：`qcserial` 绑定 9008 后经 `EdlSerialPortFallback` 找到 `/dev/ttyUSB0`，完成 Sahara、programmer 上传与 Firehose 初始化。
- LoongArch64（3A6000）与 RiscV64（SpacemiT X60，`rv64imafdcv_zbc`，VLEN=256）运行时发射向量内核，`SimdCapabilities.Describe()` 报告对应指令族。
- SpacemiT 整包烧录在 OrangePi RV2/K1 完成。
- 设备链路实测：eMMC 整盘写入 8,791,261,184 B 耗时 5 min 28 s（约 27 MB/s）；SPINOR 4 MiB loader 全量回读一致；HDC 详情查询合并会话后约 1215 ms，ADB 详情完整读取约 650 ms；Windows USB 全量扫描 32–34 ms、增量 13–18 ms。
- 紫光展锐刷写计划的选取范围与主网格列数据已用真实 PAC 包核对：`Flag` 第 0 位判断是否需要负载，`CheckFlag` 暴露为 `SprdPacSchemeStep.IsMandatory`，偏移量列按官方行为取分区名而非字节偏移。

## Amlogic 固件与烧录协议（2026-12-13）

**参考源码与协议事实**

- 13 个上游项目（合计约 36.8 MB）入库：`reference/format/amlogic`（官方 `android_hardware_amlogic_tools_imagepacker`、`mkamlimage`、`ampack`、`AmlImg`、`aml-imgpack` 等）、`reference/flash/amlogic`（Khadas utils、aml-flash-tool、aml-linux-usb-burn）、`reference/protocol/amlogic`（pyamlboot、amlogic-update、x96-revival）。来源、提交与许可证见 `reference/protocol/amlogic/SOURCES.md`。
- WorldCup 线路事实：VID `0x1B8E`、PID `0xC003`（WorldCup）/`0xC004`（ADNL），EP `0x81` IN / `0x02` OUT，请求 `0x01`–`0x60`，阶段 `0-7-0-16`（BootROM）/`2-4-0-0`（SPL）/`v2_burning`；`WR_LARGE_MEM` 按 ≤64 KiB 分片做 16 位反码和，媒体通道用 32 位小端字和。
- ampack 事实：头部固定 64 字节，条目 v1 128 / v2 576，CRC 覆盖 `[4, EOF)`、寄存器初值 `0xFFFFFFFF` 且无最终异或，VERIFY 记录 `sha1sum <40hex>` 48 字节且不参与对齐。

**真实厂商固件（D:\Firmware\amlogic，清单见 D:\Firmware\MANIFEST.md）**

| 样本 | 大小（字节） | 条目 | CRC-32 |
| --- | --- | --- | --- |
| Khadas VIM1 / S905X / Android 9 Pie V211022 | 1,518,060,572 | 28 | `0xDF591BCB` |
| Khadas VIM3 / S922X / Android 9 v251202 | 2,022,737,740 | 28 | `0x78A38004` |
| Khadas VIM4 / A311D2 / Android 11 v241211 | 2,162,561,312 | 33（A/B、含 super） | `0x2CC8B0FD` |

- 三份镜像均被仓库处理器识别为 `AMLogic ampack` v2，整镜像 CRC 与全部 SHA-1 VERIFY 记录通过；VIM1/VIM3 选择性解包写出 `vbmeta`/`dtbo`/`_aml_dtb` 与重打包 `metadata.json`，VIM4 解出 `platform.conf`。
- 仓库内测试：Firmware Amlogic 28 项（含真实 VIM3 16 KB 前缀夹具与 Go 参考工具 v1/v2 夹具）、Protocols Amlogic 75 项、Architecture 15 项，全部通过；全量 `slnx` 构建 0 警告 0 错误；NativeAOT win-x64 publish 退出码 0，未出现 Amlogic 相关裁剪/AOT 警告。

**测试环境限制**

- 本会话 `dotnet test` 的 Microsoft.Testing.Platform 命名管道被沙箱拒绝，测试改用 `UotanStudio.Tests.exe` 独立运行，并把 `TEMP`/`TMP` 重定向到工作区临时目录。
- 既有测试直接写 `C:\` 根目录（`RepackMetadataTests` 等 48 项）与 PKCS#12 私钥导入（`AdbTlsTransportTests`）在沙箱内被拒，属环境限制，不计为代码失败。

## 性能

GC 测量（Release，16 逻辑 CPU，合成分配负载）：

| 模式 | churn / survival / loh | survival p99 / p999 | 累计暂停占比 | 稳态堆 |
| --- | --- | --- | --- | --- |
| Satori Interactive | 1.70–1.81 / 2.57–2.66 / 2.64–2.66 s | 54 µs / 424–441 µs | 3.65–4.00% | 124–126 MB |
| Satori LowLatency | 与 Interactive 相差 ±3% 内 | 50–52 µs / 181–182 µs | 1.60–2.08% | 252–256 MB |
| 默认工作站 GC | 分配吞吐与 Satori 持平 | 2.3 ms / 4.1 ms | 30.1–31.1% | 151–208 MB |

以上为分配压测，不代表应用混合负载。

当前 HotPath 基线：`ErofsCompressedExtract` 2649.4 µs/8.32 MB、`Ext4MetadataWalk` 244.8 µs/938 KB、`DeliveryShaChecksumLoop` 44572.9 µs/1.08 MB、`ByteEquivalenceScan` 8202.1 µs/64.5 KB。

EROFS 打包写数据并行化：1408 个 4 KB 文件加 1 MB 大文件的 zstd 构建 1668.8–1789.6 ms，同规模 lz4 1837.6 ms，六次构建镜像 SHA-256 一致。

ZLinq 同作业对照：`PclusterBlockSum` 10.51 µs、分配 0；`FieldDuplicateGuard` 162.14 µs、分配 0.11 MB；`InterfaceRelocation` 441.46 µs、分配 0.480 MB。

### 冷启动

测量口径：进程创建（`Process.StartTime`）→ 枚举到标题为 `UotanStudio` 的可见顶层窗口。

- win-x64 NativeAOT：启动窗 353–584 ms，主窗口 5243–5622 ms。
- Debug（含 `[cold-start]` 埋点）：进程创建→启动窗约 1862–1901 ms。
- AOT 分解（最快一次）：运行时初始化 52 ms、设置/迁移/日志/构建器 24 ms、Avalonia 平台初始化约 133 ms、App.axaml 加载 26 ms、DI 3 ms、字体/语言/启动窗构造 96 ms。

## 已知不稳定项与门控

- 测试集不含环境变量门控或 `Assert.Skip`；外部样本、原生工具与真机验证在仓库外完成。
- SIMD 进程级强制回退由 `tools/simd/` 脚本在独立 `dotnet test` 进程设置 `DOTNET_Enable*`，不在测试内做环境门控。
- `RealSampleIndex` 在样本变量缺失时抛错，`SelinuxPolicyParserTests` 以异常文案断言该路径；`FileMagicDifferentialTests` 依赖 GNU `file`，`PATH` 指向 WinuxCmd 等替代实现时会误报 4 例。
- `ErofsRebuildOptimizerTests` 与 `ErofsCaptureFidelityTests` 共用进程级 `ErofsBuildDefaults.RebuildOptimization`，必须在 `[Collection("Workspace state")]` 中串行。
- `HdcServerTransferTests` 在并行负载下出现并发计时抖动，单类复跑通过；全量失败不能直接归为协议缺陷。
- EROFS 用例断言 inode 形态、advise 位或镜像字节时必须固定 `BuildTime` 与源 mtime。EXT4 默认日志超级块 UUID 随机，默认参数下不保证逐字节相同。
- 测试宿主输出目录必须留在仓库内；测试临时文件必须写入 `%TEMP%` 并在结束后删除。
- 架构门已收窄为项目引用方向、命名空间归属与解决方案成员三项结构检查；原源码扫描类架构门及其白名单缺口一并移除。
- 终端包装命令拦截：会话的 ESC/CSI/OSC 状态机已实现，协议序列原样转发、不进镜像、不置失步，仅行编辑序列交还 shell；包装命令定向测试 71/71 通过。

## 未验证边界

**固件与文件系统**

- 仓库内没有真实 IMAGEWTY 镜像；夹具按参考结构合成。真实 V1 镜像占比、`original_length` 语义与加密容器密钥未实测。`checksum` 只报告不校验，Twofish 解密未实现。
- Amlogic：没有真实 v1 厂商固件；真实镜像重打包、备份额条目结构保留与 UBI/UBIFS `fileType` 保留未实现或未实测；Linux/macOS 的解包命名安全只经平台无关字符检查。
- 多片 NAND/NOR 整片擦除、eMMC `ERASE_LBA` 分支、SD/UFS/PCIE/SATA 按地址写入与擦除未上机；eMMC 整盘写入后的启动未验证。
- `prm` 命令没有实现，无法执行格式对照。

**哈希与 SIMD 发射内核**

- LoongArch `crcc.w.*.w` 指令族与 crc32c_le 寄存器约定不匹配（32 种假设均不符），LoongArch64 上 CRC32C 维持查表路径。
- RiscV64 的 CRC32C Zbc clmul 折叠未实现，维持 slice-by-8。
- Windows x64 的 AVX10 不可用，AVX10 路径与 `Vector512<T>` 的 JIT 降级未实测。
- NV12 转换已由 `UotanStudio.Tests/Media/Nv12ConversionTests.cs` 覆盖，但 `tools/simd/` 脚本默认类清单尚未纳入该测试类，进程级强制回退未覆盖媒体路径。
- `CommTrace.Write` 的零分配只在类型层面成立，未做分配量基准。

**设备与协议**

- 没有全志设备：FEL/FES 握手、DRAM 轮询、组件槽位上传与整机烧录未上机；`Flash` tag、4 字节 flash 类型内联负载、稀疏分区写入、`(Normal, action)` 工具模式与 NAND/SPI NAND boot0 查询待真机确认。
- 没有展锐下载设备：BSL 探测（CHECK_BAUD 单字节/CRC16 修正线/静默重试线）、FDL 上传 528 分块、原生表 0x4C 记录与 64 位长度布局、原生表容量单位、USB 直连批量路径与 512 字节端点 ZLP 特例、macOS 串口形态均未实测。帧校验和按大端 16 位字求和、折叠两次取反、奇数尾字节按原值累加，该字序只由向量测试覆盖，未上真机。
- RKDL `WIPE`、子码返回值、坏块位图与 SDRAM 重枚举只有线格式证据；maskrom→usbplug 端到端与无 loader 烧录未复测。
- SPINOR/SPINAND/SATA/PCIE/UFS/RVD 的存储切换只有 eMMC/SD 可对照官方工具；READ_STORAGE 多位置位语义未观测。
- Windows 未覆盖 alt setting 切换与 Legacy/Rockusb 分支；Linux、macOS、HarmonyOS 后端只有编译与静态核对；macOS IOKit 与 HarmonyOS DDK 路径未上机。
- HDC 文件收发、ADB 通道逐帧 trace 与调试模式未用真实设备执行；HDC 缓存复用未在 HarmonyOS 真机验证；运行中拔插设备只经代码路径验证。
- Windows 串口 `COMn` 回退未验证；`adb-tcp:` 网络直连路径的 `Endpoint.Id` 匹配未验证。
- Amlogic：无真机，IDENTIFY、AMLC 交接、媒体通道、分区写入、校验与重启只由参考源码与脚本化传输覆盖；ADNL（`0xC004`）只识别不驱动，`UPLOAD 0x33` 未实现；BootROM→v2 的两阶段重枚举、AMLS 尾部 16..511 字节、`disk_initial`/`save_setting`/`burn_complete` 的 TPL 与 BULK 通道选择、`meson1.dtb` 内存加载、m8 擦除变体与 `upgrade_step` 未上机；烧录前整镜像校验已接入，但未在硬件上演练。
- 各协议的握手与刷写在硬件上的行为未实测。

**内嵌资源与字体源**

- `reference/resource/fonts-source/` 只有 MiSans 的源 TTF，JetBrains Mono 的两份可变字形上游源文件不在当前工作副本与 git 历史中。
- 每个资源包只产出一个 zstd 帧（存储式 ZIP + zstd level 22 / windowLog 23），单包 ZIP 上限 256 MiB、单包条目上限 4096；`Assets/manifest.tsv` 与 `Assets/packs.tsv` 两个本地片段分别只含三个本地包的 4 条文件行与 3 条包行。

**界面与平台**

- 日志窗口、比较窗、设备信息表、烧录页行状态与文件选择热区的视觉布局未逐项目视；桌面键鼠交互、弹层与设置页 GC 区块未人工实测。
- Amlogic 设备管理器面板、USB 树徽章、烧录页分类与烧录包计划只经编译、门控注册检查与数据链路测试，未人工点验界面。
- 设置页「硬件加速」列表与「内嵌资源」列表只经编译、静态核对与单元测试覆盖：真实点击、提权 `runas` 暂存/移除的完整往返、以及非 Windows 平台的不支持提示都未在界面上走过。
- 长会话下的 64 Mi 字符日志预算、单文件磁盘占用与磁盘写满路径未压测。
- MSIX 打包、macOS .app 打包与打包态安装冒烟未验证；`AppPaths` 首跑迁移仅经单元测试覆盖。HAP 签名与 AGC 编排未经真实账号流量验证。
- 除 win-x64 外的 RID 发布未在宿主全量上执行；`loongarch-publish.yml` 的 qemu 方案未执行过。
- CI `dotnet test --solution` 路径与 Runner 机器未实测；Satori GC 的延迟与吞吐特性只在合成负载测量。
- NativeAOT 仅证明发布成功，发布产物启动冒烟未执行。

## 当前状态

- 全量 Debug 构建：0 警告 / 0 错误。
- WindowsImage 定向测试：79/79 通过 / 0 失败 / 0 跳过；UI 目录树服务层 9/9 通过。
- 完整解决方案测试 `dotnet test --solution UotanStudio.slnx --no-restore -c Debug`：8,093 passed / 0 failed / 0 skipped；COMM/USB Error 日志来自脚本化诊断场景。
- 结构门 `UotanStudio.Tests.Architecture`：6/6 通过；资源定向测试 `UotanStudio.Tests.Assets`：96/96 通过。
- LZMS 回归：3/3 xUnit 用例通过；napbat/lzms 固定 cabinet.dll 向量验证 repeat、text、zeros、x86 filter 和 far-match，6 个 SHA-256 一致。
- `dotnet format UotanStudio.slnx whitespace/style --no-restore --verify-no-changes`：零退出码。
- NativeAOT `win-x64` self-contained publish：本机本次未完成，MSVC 链接器报 `LNK1181: 无法打开输入文件“advapi32.lib”`，且沙箱拦截 `reg.exe`；输出中的 trim/AOT 警告来自第三方依赖。该失败属于本机工具链/沙箱边界，不能写成发布通过。
- 真实 `D:/Firmware/Win11_25H2_Chinese_Simplified_x64_v2.iso` 只读 smoke：`sources/install.wim` 使用 4 字节 chunk offset 表、高位 codec 标志 `0x40000=LZX`、chunk 32768 字节；有界压缩前缀读取通过。
- 纯托管依赖：LTRData DiscUtils 1.0.91 的 Core/Fat/ExFat/Ntfs/Iso9660/Udf/Wim 包均为 MIT，仅含托管 `lib/net*` 资产。
- Core/FileSystem/Diagnostics 使用 `UotanStudio.*` 命名空间；Firmware 通过 `UotanStudio.Core` 与 `UotanStudio.FileSystem` 消费其公开契约。
- 可写持久化、设置、启动顺序、资源覆盖层与交付门控的当前约束见 `AGENTS.md` 和 `UotanStudio/AGENTS.md`。

### 未验证边界

- 未实现许可兼容的 LZMS 编码器；LGPL wimlib 不在依赖内，napbat/lzms 只提供解码。
- 编码侧与 `cabinet.dll` 固定向量、真实 ESD、真实 BCD hive 的二进制互操作未验证；ESD solid chunk 显式不支持。
- Authenticode 签名链、CBS registry database 完整语义、BCD 全 schema 未实现或未验证。
- 压缩 WIM 输出、分片 WIM、solid 资源 repack 均 fail-loud。
- NTFS/ESP 目录树 Workspace Tool 有服务层单测，未做人工 GUI 点击验收；真实物理 NTFS 设备写入未执行，macOS 主机无 .NET runtime。
- HAP 签名与 AGC 编排未经真实账号流量验证。
- 在线 GitHub Actions 运行与 musl/cross 容器内的 prepare 步骤未在本机复现。
- `linux-x64` 与 osx-* NativeAOT 跨 OS 发布在 Windows 宿主不支持；GKI 文件系统内核语义验证在仓库外另行搭建；真实物理设备写入未执行。
