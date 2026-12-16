# 验证状态与边界

本文件记录当前可复现的验证结果与未验证边界。测试过滤器与环境门控见 `UotanStudio.Tests/AGENTS.md`。

## 门禁基线

Windows x64、Debug 配置下的当前基线：

| 项 | 结果 |
| --- | --- |
| 全量 `slnx` 构建 | 0 警告 0 错误 |
| 全量测试 `dotnet test --solution UotanStudio.slnx --no-restore` | 8718 通过 / 0 失败 / 0 跳过 |
| EROFS 镜像字节门禁 | 28/28 通过（见“EROFS 镜像字节一致性”） |

## SIMD 指令族与进程级回退

指令族支持只说明处理器或运行时报告了哪些能力，不等于对应算法内核在本机真正执行。

**本机实测（Windows x64，SDK / 运行时 11.0.100）**

- 探针报告 `Avx512F`/`Avx512BW`/`Avx512DQ`/`Avx512VBMI`/`Avx512VBMI2`、`Pclmulqdq` 的 V256/V512 形态、`Gfni`/`Gfni.V256`/`Gfni.V512`、`AvxVnni` 均可用；`Avx10v1.IsSupported=false`。
- 三个强制回退开关在本机生效：`DOTNET_EnableAVX2=0` 令 `Avx2`/`Avx512F`/`Avx512BW` 同时不可用，x86 进程因此不满足 x86-64-v3 基线并回退到跨平台/标量内核；`DOTNET_EnableAVX512=0` 只令 AVX-512 族不可用；`DOTNET_EnableHWIntrinsic=0` 令全部 x86 intrinsic 与 `Vector128.IsHardwareAccelerated` 不可用。
- 进程级强制回退在四个独立 `dotnet test` 进程中跑 baseline 与三种回退场景，结果与基线一致；驱动脚本不随仓库分发。该结论只证明回退后结果等价，不证明各场景实际选中了哪条内核，也未测吞吐。
- x86 发布基线为 x86-64-v3：`UotanStudio.Desktop.csproj` 对 `win-x64`/`linux-x64`/`linux-musl-x64`/`osx-x64` 设置 `IlcInstructionSet=x86-64-v3`，AOT 产物假定 AVX2；JIT 与不满足基线的 x86 进程由 `SimdCapabilities.X86BaselineSatisfied` 诊断，并回退到跨平台或标量内核。

**静态审查**

- `SimdOps.IsFamilyAllowed` 同时尊重 `ForceSoftwareFallback`、`ProcessSoftwareFallback` 与 `ProcessIsaCeiling`；`Adler32`、`Crc32c`、`Crc32Register` 与 `AvbFecCodec` 均在分派入口调用它，x86 算法级门控统一使用 `SimdIsa.Avx2`（CRC 的 SSE4.2 指令属于 V3 基线）。
- `SimdOpsEquivalenceTests` 显式调用每个内核，处理器不支持的内核静默回退标量，因此该套测试全绿不能推出某个 ISA 在本机执行过。
- `SimdIsa.Avx10` 只用于指令族登记、分派顺序与 `Vector512<T>` 降级准入；仓库没有 AVX10 专属 intrinsic。
- 四路交错 CRC（CPB、Rockchip CRC32、CRC16 ARC/CCITT）由 `UotanStudio.Tests/Firmware/CrcParallelEquivalenceTests.cs` 覆盖阈值两侧、长度 0–300000、随机 seed 与分块续算；8 MiB Release 临时基准：CPB 2.6–3.4×、CRC16 约 1.4×、Rockchip CRC32 约 1.2×（单机，未走 BenchmarkDotNet，冷 I/O 未计入）。非 Castagnoli CRC 未启用 PCLMULQDQ 折叠。

**LoongArch64 / RiscV64 发射内核**

- RISC-V：`sum_words32`、`add/sub_bytes`、`adler32` 与 `gf_mul_xor` 内核；Adler32 覆盖 0–1 MiB 与分块续算，GF 覆盖 255 个系数与多长度，强制回退与上限开关下结果一致。
- LoongArch64：同一组内核覆盖 LSX/LASX 两宽度（GF 覆盖 255 个系数）。没有 `Microsoft.NETCore.App.Runtime.linux-loongarch64` 运行时的主机不执行托管路径；激活自测在启动时运行，失败即保持指针为空并回退标量。
- 未扩展：CRC32c 仍走 slice-by-8（LoongArch `crcc` 与 crc32c_le 寄存器约定不符；RISC-V Zbc 内核只服务 Rockchip CRC-32）。
- RISC-V Zbc Rockchip CRC：`zbc-ready` 为真时 0–1 MiB、多 seed 与非对齐跨度与逐位参考一致；16 MiB Release 约 2.6×（811 vs 313 MB/s）。反射式 CRC 折叠未启用。

## Amlogic 固件与烧录协议

**协议事实**

- WorldCup 线路：VID `0x1B8E`、PID `0xC003`（WorldCup）/`0xC004`（ADNL），EP `0x81` IN / `0x02` OUT，请求 `0x01`–`0x60`，阶段 `0-7-0-16`（BootROM）/`2-4-0-0`（SPL）/`v2_burning`；`WR_LARGE_MEM` 按 ≤64 KiB 分片做 16 位反码和，媒体通道用 32 位小端字和。
- ampack：头部固定 64 字节，条目 v1 128 / v2 576，CRC 覆盖 `[4, EOF)`、寄存器初值 `0xFFFFFFFF` 且无最终异或，VERIFY 记录 `sha1sum <40hex>` 48 字节且不参与对齐。

**真实厂商固件（D:\Firmware\amlogic，清单见 D:\Firmware\MANIFEST.md）**

| 样本 | 大小（字节） | 条目 | CRC-32 |
| --- | --- | --- | --- |
| Khadas VIM1 / S905X / Android 9 Pie V211022 | 1,518,060,572 | 28 | `0xDF591BCB` |
| Khadas VIM3 / S922X / Android 9 v251202 | 2,022,737,740 | 28 | `0x78A38004` |
| Khadas VIM4 / A311D2 / Android 11 v241211 | 2,162,561,312 | 33（A/B、含 super） | `0x2CC8B0FD` |

- 三份镜像均被仓库处理器识别为 `AMLogic ampack` v2，整镜像 CRC 与全部 SHA-1 VERIFY 记录通过；VIM1/VIM3 选择性解包写出 `vbmeta`/`dtbo`/`_aml_dtb` 与重打包 `metadata.json`，VIM4 解出 `platform.conf`。
- 仓库内测试：Firmware Amlogic 28 项（含真实 VIM3 16 KB 前缀夹具与 v1/v2 向量夹具）、Protocols Amlogic 75 项、Architecture 15 项，全部通过。

**测试环境限制**

- 既有测试直接写 `C:\` 根目录（`RepackMetadataTests` 等）与 PKCS#12 私钥导入（`AdbTlsTransportTests`）在沙箱内被拒，属环境限制，不计为代码失败。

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

- 测试集不含环境变量门控或 `Assert.Skip`；外部样本与原生工具验证在仓库外完成。
- SIMD 进程级强制回退由仓库外的驱动在独立 `dotnet test` 进程设置 `DOTNET_Enable*`，不在测试内做环境门控。
- `RealSampleIndex` 在样本变量缺失时抛错，`SelinuxPolicyParserTests` 以异常文案断言该路径；`FileMagicDifferentialTests` 依赖 GNU `file`，`PATH` 指向 WinuxCmd 等替代实现时会误报 4 例。
- `ErofsRebuildOptimizerTests` 与 `ErofsCaptureFidelityTests` 共用进程级 `ErofsBuildDefaults.RebuildOptimization`，必须在 `[Collection("Workspace state")]` 中串行。
- `HdcServerTransferTests` 在并行负载下出现并发计时抖动，单类复跑通过；全量失败不能直接归为协议缺陷。
- EROFS 用例断言 inode 形态、advise 位或镜像字节时必须固定 `BuildTime` 与源 mtime。EXT4 默认日志超级块 UUID 随机，默认参数下不保证逐字节相同。
- 测试宿主输出目录必须留在仓库内；测试临时文件必须写入 `%TEMP%` 并在结束后删除。
- 架构门只检查项目引用方向、命名空间归属与解决方案成员三项结构。
- 终端包装命令拦截：会话的 ESC/CSI/OSC 状态机已实现，协议序列原样转发、不进镜像、不置失步，仅行编辑序列交还 shell；包装命令定向测试 71/71 通过。

## 未验证边界

**固件与文件系统**

- 仓库内没有真实 IMAGEWTY 镜像；夹具按参考结构合成。真实 V1 镜像占比、`original_length` 语义与加密容器密钥未实测。`checksum` 只报告不校验，Twofish 解密未实现。
- Amlogic：没有真实 v1 厂商固件；真实镜像重打包、备份额条目结构保留与 UBI/UBIFS `fileType` 保留未实现或未实测；Linux/macOS 的解包命名安全只经平台无关字符检查。
- `prm` 命令没有实现，无法执行格式对照。

**哈希与 SIMD 发射内核**

- LoongArch `crcc.w.*.w` 指令族与 crc32c_le 寄存器约定不匹配（32 种假设均不符），LoongArch64 上 CRC32C 维持查表路径。
- RiscV64 的 CRC32C Zbc clmul 折叠未实现，维持 slice-by-8。
- Windows x64 的 AVX10 不可用，AVX10 路径与 `Vector512<T>` 的 JIT 降级未实测。
- x86-64-v3 发布基线假定 AVX2；pre-V3 x86 主机按设计不支持，未在真实 pre-V3 机器上验证 AOT 产物。
- NV12 转换已由 `UotanStudio.Tests/Media/Nv12ConversionTests.cs` 覆盖，但进程级强制回退的默认类清单尚未纳入该测试类，媒体路径未经强制回退验证。
- `CommTrace.Write` 的零分配只在类型层面成立，未做分配量基准。

**设备与协议**

- 全志协议：FEL/FES 握手、DRAM 轮询、组件槽位上传与整机烧录未验证；`Flash` tag、4 字节 flash 类型内联负载、稀疏分区写入、`(Normal, action)` 工具模式与 NAND/SPI NAND boot0 查询未验证。
- 展锐协议：BSL 探测（CHECK_BAUD 单字节/CRC16 修正线/静默重试线）、FDL 上传 528 分块、原生表 0x4C 记录与 64 位长度布局、原生表容量单位、USB 直连批量路径与 512 字节端点 ZLP 特例、macOS 串口形态未验证。帧校验和按大端 16 位字求和、折叠两次取反、奇数尾字节按原值累加，该字序只由向量测试覆盖。
- RKDL `WIPE`、子码返回值、坏块位图与 SDRAM 重枚举只有线格式证据；maskrom→usbplug 端到端与无 loader 烧录未复测。
- SPINOR/SPINAND/SATA/PCIE/UFS/RVD 的存储切换只有 eMMC/SD 可对照；READ_STORAGE 多位置位语义未观测。
- Windows 未覆盖 alt setting 切换与 Legacy/Rockusb 分支；Linux、macOS、HarmonyOS 后端只有编译与静态核对；macOS IOKit 与 HarmonyOS DDK 路径未验证。
- HDC 文件收发、ADB 通道逐帧 trace 与调试模式未验证；HDC 缓存复用未在 HarmonyOS 上验证；运行中拔插设备只经代码路径验证。
- Windows 串口 `COMn` 回退未验证；`adb-tcp:` 网络直连路径的 `Endpoint.Id` 匹配未验证。
- Amlogic：IDENTIFY、AMLC 交接、媒体通道、分区写入、校验与重启只由协议向量与脚本化传输覆盖；ADNL（`0xC004`）只识别不驱动，`UPLOAD 0x33` 未实现；BootROM→v2 的两阶段重枚举、AMLS 尾部 16..511 字节、`disk_initial`/`save_setting`/`burn_complete` 的 TPL 与 BULK 通道选择、`meson1.dtb` 内存加载、m8 擦除变体与 `upgrade_step` 未验证；烧录前整镜像校验已接入但未演练。
- 各协议的握手与刷写行为未验证。

**内嵌资源与字体源**

- `reference/resource/fonts-source/` 只有 MiSans 的源 TTF，JetBrains Mono 的两份可变字形源文件不在当前工作副本中。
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

## EROFS 镜像字节一致性

`UotanStudio.FileSystem/Erofs/Planner/` 是 EROFS 镜像的规划器与写入层，`ErofsBuilder` 的三个 `Build` 重载是它的门面；相同输入与选项产出确定性镜像。分层、选项语义与已知边界见 `UotanStudio.FileSystem/Erofs/Planner/README.md`。

**字节门禁**：`UotanStudio.Tests/Firmware/ErofsImageParityTests` 的 28 条用例把基准镜像的 SHA-256 钉成常量、纯托管复跑，覆盖无压缩、`-zlz4`、`-zlz4hc,level=9/12`、`-zdeflate,level=1`、`-zzstd` + 显式字典、`-E legacy-compress`、`-E ztailpacking`、`-E 48bit`、`-E fragments`、`-E fragments,dedupe`、`-E fragments=<pcluster>`、`--zD`、`-m 4096`、`-m 4096 -zlz4hc`、`--MZ=i`、`--chunksize=4096`、长 xattr 前缀、compress hints、`--mkfs-time`、硬链接/符号链接夹具、xattr 夹具、`-b512` 三组与确定性复跑。

**跨平台清单**：解包只保证宿主保留**文件名与文件数据**；条目类型（目录/常规文件/符号链接/字符或块设备/FIFO/套接字）、符号链接目标、设备号、uid/gid/mode、时间戳、硬链接归组与 xattr 全部记在解包元数据的 JSON 清单里，重打包时 `ErofsOptions.SourceEntries` 把这些条目交给规划器，规划器以清单为准、宿主只提供名字与常规文件内容。因此无法创建符号链接、设备节点或 FIFO 的宿主（如 Windows）也能重建出与基准逐字节相同的镜像。`SourceHostPaths` 处理解包时被重命名的宿主路径。

**特性字与默认值**：规划器按实际布局推导 compat/incompat；显式 `Features` 只接受与推导完全一致的请求，不一致返回 `-22`。`VolumeName` 默认空串、`XattrNameFilter` 默认 `true`。能力面之外的请求（第二算法、裸 ishare、`TailPacking` 关闭且非 metabox 等）以负状态拒绝，门面把负状态转成 `InvalidOperationException` / `ArgumentException` / `FileSystemUnsupportedFeatureException` / `FileSystemCorruptedException`。索引形态与 advise 位由布局自动推导。

**保留式重建**：只保证内容与属性（uid/gid/mode/xattr）等价，不复刻源镜像的逐 inode 结构（i_ino、advise 位、记录形态、extent/48bit 布局）。`ErofsRebuildMetadata.RestoreForPlanner` 恢复块大小、编解码器与等级、压缩几何、fragments/dedupe、uuid、卷标、构建时间、设备表与长名称前缀；`FileSystemEditPlan` 是清单权威，`ApplyManifestMetadata` 把属主/属组/权限、xattr 与 `SourceEntries` 喂给规划器。流目标先落到暂存镜像再拷入流。清单新增 `entryType`（RegularFile/Directory/Symlink/CharacterDevice/BlockDevice/Fifo/Socket）与 `hardlinkGroup`；`FileSystemSourceEntry` 是规划器可直接消费的清单视图。

重建与“对同一棵解包树、同 uid/gid/mode、同 xattr、同 `-b4096 -T1700000000 -U<uuid>`、压缩用例同 `-z lz4 -C4096`”的基准镜像逐字节相同；哈希已固化进 `ErofsPreservedRebuildEquivalenceTests`：

| 用例 | 基准镜像 = 重建镜像 SHA-256 |
| --- | --- |
| 原样（无压缩） | `37800FFDFB6C1DA5972D9F39ACF325A1AA677F6ACC9B6CFDA71BC8A30766CAA5` |
| 只改内容（无压缩） | `B3E0170658488EEFA2F82803BEA4FB4BD399B1C850393F10779C23DFEFEE5F31` |
| 只改 uid/gid/mode（fs_config） | `C07EE3BF280D703DA5C3A36CE3F204E3454E7139019DEE5B8B54EBD9B2452562` |
| 只改 xattr | `A5F8C1281C2736896271AA27830D1AB517FB7D287DA379670E53243BAD2A1BC9` |
| 原样（`-z lz4 -C4096`） | `B1D10E5D89E0CDC94732F9F64D107E9D9C0E12ED800C7A5AFDB18B28B1B5C258` |
| 只改内容（`-z lz4 -C4096`） | `BF57BDEDC76C7B2E31A760AF771F7E949B3EA4444525318A9D9FA13D37257784` |

**partial reference 读取**：`-C4096` 的 dest-size 压缩把 12288 B 明文压进一个 4096 B pcluster，只引用其前 8192 B 的 inode 写成 compressed-full、`i_blocks = 0`、head lcluster 的 `di_advise = 0x8001`（HEAD1 + `Z_EROFS_LI_PARTIAL_REF`），extent 为 `llen = 8192`、`plen = 4096`。解析器把 head 的 partial 位带到暂存帧，再按算法分别走前缀解码（LZ4 部分解码、MicroLZMA 非精确长度、DEFLATE 前缀读流、ZSTD 目标填满）；完整帧解码路径保持严格语义。`ErofsPclusterDedupeTests` 以两种形态守护该规则：内嵌的基准镜像字节，以及 LZ4/MicroLZMA/DEFLATE/Zstandard 四个算法的产物。

### EROFS 未验证边界

- **压缩后端帧字节**：Zstandard 在默认 32 KiB 窗口、MicroLZMA 在部分夹具上的帧与其它编码器不同（结构、块数、索引、解码内容一致；Zstandard 在显式 `dictsize` 下整镜像逐字节相同）。
- **显式拒绝、未实现**：tar/S3/OCI 非目录源、增量 in-place、多设备超过单个 blob 设备、第二压缩算法索引、裸 `ishare`、`-E fragdedupe=inode`、packed inode > 4 GiB 的完整 `fragmentoff` 形态。全部以负状态拒绝，不静默产出。
- **组合边界**：`-m ... --MZ=id` 且目录需要自有数据块时拒绝（该组合的镜像不可读）；`-E fragments,48bit` 的 extent 间隙不做保证；`--compress-hints` 的算法下标只接受已配置的算法（当前仅 0）。
- **partial reference 的覆盖**：官方字节覆盖仅 LZ4 与 DEFLATE；MicroLZMA 与 Zstandard 的 partial 路径只有本实现的产物覆盖。
- 真实内核挂载语义验证在仓库外另行搭建；本文件只声明字节一致性与结构清单一致。

## KiteDeflate 编码器

- `UotanStudio.Compress/Processor/KiteDeflate/` 提供 DEFLATE 编码（MIT）。`ErofsDeflateEncoder.Kite` 为默认，`Zlib`/`LibDeflate` 可显式选择；`CompressDeflate` 只在 `consumed == sourceLength` 时返回帧；kite 实例经 `ErofsEncoderContext` 按 level 池化。
- 仓库夹具：36 single + 2 sequence（271223 B，按输入 SHA-256 去重）加一个 16384 符号边界回归用例（22079 B）。
- 覆盖：level 1..9、dict 1..32768、紧预算/二分边界，以及 `base > 0x7FFFFFFF` 重置（含重置后的真实匹配流）。
- 未验证边界：空输入、`destination < 2`、`dstsize=1` 的边界；kite 生成的 DEFLATE 镜像未单独做真实内核挂载；单次输入 >300,000 字节与并发多实例未覆盖。

## 设备树编译器与解码器

- dts→dtb：仓库 golden 夹具（`UotanStudio.Tests/TestData/DeviceTree`，23 例，合计 33,622 B，dtb 8,055 B）覆盖值类型边界、strings 表后缀复用、phandle 首次引用顺序、`/bits/`、overlay fixups、多 memreserve、对齐边界；5 个真实 U-Boot 2022.10 硬件树（先经 cpp 展开）的 dtb 与基准一致。
- dtb→dts：同 23 例夹具 + 7 个真实 Rockchip rk3576 厂商 blob（约 10 KB/个）+ 真实树的 dtb（最大 4402 行输出）的文本输出与基准一致。
- 解码→再编码：7 个真实厂商 blob 字节不变；v16 头（缺 `size_dt_struct`）按 `total_size - off_dt_struct` 推导后可正常反编译。
- 编码规则：strings 表无前导 NUL、后缀复用；自动 phandle 从 1 起按首次引用顺序分配、显式 phandle 不推高计数器、作为节点最后属性写入；`/memreserve/` 为制表符加 16 位补零；每个子节点前无条件一个空行；值类型按内容判定；v17 头、rsvmap 8 对齐、结构块 4 对齐、无尾部填充。
- 不可信输入：对真实 blob 做 60 次随机 1-3 字节突变，解码全部以带错误码的 `InvalidDataException` 失败或成功解析，无越界异常与挂起。
- 预处理器：`#include "x"`（当前文件目录 → 搜索路径）、`#include <x>`（搜索路径 → 回退当前文件目录）、`/include/`、对象/函数/可变参宏与 `#`/`##`、`#if/#ifdef/#ifndef/#elif/#else/#endif`（`defined()`、整数与比较/逻辑）、`#error/#warning/#pragma once`；字符串/字符/注释内不展开；上限为深度 64、包含 1024 次、单文件 8 Mi 字符、总输出 16 Mi 字符、展开 100 万次；诊断带 `file:line:col`。
- 端到端：5 个真实 U-Boot 树的“预处理器 + 编译器”输出与 cpp 展开加基准编译的 dtb 字节一致；去注释、折叠空白后的文本等价。
- 仓库测试资产：`UotanStudio.Tests/TestData/DeviceTree` 23 例 golden 与 `DtcParityTests`（69 条）、`DtsPreprocessorTests`（16 条）、`DtsEscapeConformanceTests`（3 条）以及既有 `Dts*`；DT 定向 138/138 通过。
- 已知边界：普通节点体内 `/delete-property/` 被忽略、仅在 merge（`&label {}`）时生效；体内裸名 `/delete-node/` 与顶层裸名删除是本项目扩展；`off_mem_rsvmap=0` 的损坏头按规范视为无保留项；节点与属性名中的非法 UTF-8 解码为 U+FFFD；overlay 应用结构等价但属性顺序不同。

## 设备树反向预处理（include 还原）

- 能力：`DtsIncludeHoister.Hoist`/`HoistFile` 接收一份已内联的 DTS 与既有 DTSI，按结构求差把 DTSI 贡献还原为一条 `#include`，板级残余（新增或覆盖的属性/节点）以规范文本保留在 DTS。
- 等价判定：结果会重新预处理并与输入树做引用感知比较（phandle 数字按引用目标路径比较）；`IsVerified` 表示语义等价，`IsExact` 表示连 phandle 编号在内的逐字节一致。
- 引用保真：解析器记录“属性偏移到引用目标路径”，writer 在残余中按该偏移输出 `&{/path}`，使合并解析重新编号后仍指向同一节点。
- 真实样本：U-Boot 2022.10 的 sun7i-a20-cubieboard2（70 节点加 3 个根属性）、am335x-evm（84 加 4）、tegra124-jetson-tk1（40 加 4）、hifive-unleashed-a00（10 加 3）去内联后 `IsVerified`/`IsExact` 均通过，编译出的 dtb 与基准一致（25641/65202/26000/6987 B）。
- 正确拒绝：stm32mp157a-dk1 配 stm32mp157.dtsi 时，目标树里的 `dmas` 已被其它文件的 `/delete-property/` 删除，单条 include 无法表达删除，工具返回未验证结果并给出结构差异诊断，不静默改变语义。
- 仅后端能力：未接 UI；输出为规范 DTS 文本，调用方负责落盘与后续编译，编译时需使用与生成时相同的 include 路径与宏定义。
- 仓库测试：`DtsIncludeHoisterTests` 8 条（拆分、板级覆盖、残余路径引用、错误诊断、根属性开关、自定义操作数、参数异常），全部通过。

## 当前状态

- 全量 Debug 构建：0 警告 / 0 错误。
- 全量测试 `dotnet test --solution UotanStudio.slnx --no-restore -c Debug`：8718 passed / 0 failed / 0 skipped；COMM/USB Error 日志来自脚本化诊断场景。
- `dotnet format UotanStudio.slnx whitespace/style --no-restore --verify-no-changes`：零退出码。
- 纯托管依赖：LTRData DiscUtils 1.0.91 的 Core/Fat/ExFat/Ntfs/Iso9660/Udf/Wim 包均为 MIT，仅含托管 `lib/net*` 资产。
- Core/FileSystem/Diagnostics 使用 `UotanStudio.*` 命名空间；Firmware 通过 `UotanStudio.Core` 与 `UotanStudio.FileSystem` 消费其公开契约。
- 可写持久化、设置、启动顺序、资源覆盖层与交付门控的当前约束见 `AGENTS.md` 和 `UotanStudio/AGENTS.md`。

### 未验证边界

- 未实现许可兼容的 LZMS 编码器；napbat/lzms 只提供解码。
- 编码侧与 `cabinet.dll` 固定向量、真实 ESD、真实 BCD hive 的二进制互操作未验证；ESD solid chunk 显式不支持。
- Authenticode 签名链、CBS registry database 完整语义、BCD 全 schema 未实现或未验证。
- 压缩 WIM 输出、分片 WIM、solid 资源 repack 均 fail-loud。
- NTFS/ESP 目录树 Workspace Tool 有服务层单测，未做人工 GUI 点击验收；真实物理 NTFS 设备写入未执行，macOS 主机无 .NET runtime。
- HAP 签名与 AGC 编排未经真实账号流量验证。
- 在线 GitHub Actions 运行与 musl/cross 容器内的 prepare 步骤未在本机复现。
- `linux-x64` 与 osx-* NativeAOT 跨 OS 发布在 Windows 宿主不支持；GKI 文件系统内核语义验证在仓库外另行搭建。