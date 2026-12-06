# 验证状态与边界

本文件记录当前可复现的验证结果与未验证边界。测试过滤器与环境门控见 `UotanStudio.Tests/AGENTS.md`。

## 门禁基线

Windows x64、Debug 配置下的当前基线：

| 项 | 结果 |
| --- | --- |
| 全量 `slnx` 构建 | 0 警告 0 错误 |
| `Devices` | 716 通过 / 0 失败 / 0 跳过 |
| `Protocols` | 785 通过 / 0 失败 / 0 跳过 |
| `Architecture` | 31 通过 / 0 失败 / 0 跳过 |
| `format whitespace` / `style` | 均零退出码 |
| NativeAOT win-x64 self-contained | 发布成功，166,593,536 字节 |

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
- 架构门已知缺口：`FormatProbeBoundaryGuardTests` 只匹配字面拼写；`ContainerBoundaryGuardTests.AllowedPaths` 为空；分层门未覆盖 `Views/Editors/ScreenMirrorPixelBuffer.cs` 对媒体解码类型的引用。
- 终端包装命令拦截：会话的 ESC/CSI/OSC 状态机已实现，协议序列原样转发、不进镜像、不置失步，仅行编辑序列交还 shell；包装命令定向测试 71/71 通过。

## 未验证边界

**固件与文件系统**

- 仓库内没有真实 IMAGEWTY 镜像；夹具按参考结构合成。真实 V1 镜像占比、`original_length` 语义与加密容器密钥未实测。`checksum` 只报告不校验，Twofish 解密未实现。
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
- HDC 文件收发、ADB 通道逐帧 trace 与调试模式未用真实设备执行；HDC 缓存复用未在 HarmonyOS 真机跑完第二轮；运行中拔插设备只经代码路径验证。
- Windows 串口 `COMn` 回退未验证；`adb-tcp:` 网络直连路径的 `Endpoint.Id` 匹配未验证。
- 各协议的握手与刷写在硬件上的行为均未经本轮改动后的实测。

**内嵌资源与字体源**

- `reference/resource/fonts-source/` 只有 MiSans 的源 TTF，JetBrains Mono 的两份可变字形上游源文件不在当前工作副本与 git 历史中。
- 字体帧按 zstd level 19 压缩；`Assets/manifest.tsv` 的本地片段只含 `fonts` 三行与 `firmware/magic` 一行。

**界面与平台**

- 日志窗口、比较窗、设备信息表、烧录页行状态与文件选择热区的视觉布局未逐项目视；桌面键鼠交互、弹层与设置页 GC 区块未人工实测。
- 设置页「硬件加速」列表与「内嵌资源」列表只经编译、静态核对与单元测试覆盖：真实点击、提权 `runas` 暂存/移除的完整往返、以及非 Windows 平台的不支持提示都未在界面上走过。
- 长会话下的 64 Mi 字符日志预算、单文件磁盘占用与磁盘写满路径未压测。
- MSIX 打包、macOS .app 打包与打包态安装冒烟未验证；`AppPaths` 首跑迁移仅经单元测试覆盖。HAP 签名与 AGC 编排未经真实账号流量验证（交接文档 `HAP_SIGNING_HANDOFF.md`）。
- 除 win-x64 外的 RID 发布未在宿主全量上执行；`loongarch-publish.yml` 的 qemu 方案未执行过。
- CI `dotnet test --solution` 路径与 Runner 机器未实测；Satori GC 的延迟与吞吐特性只在合成负载测量。
- NativeAOT 仅证明发布成功，发布产物启动冒烟未执行。

## WindowsImage / Core / FileSystem 迁移轮次（2026-12）

- 全量 Debug 解决方案构建：通过，0 警告、0 错误。
- 独立项目构建：UotanStudio.Core、UotanStudio.FileSystem、UotanStudio.WindowsImage、UotanStudio.Firmware 和宿主项目均通过。
- 架构测试：UotanStudio.Tests.Architecture 45/45 通过；UotanStudio.Tests.Firmware.Architecture 53/53 通过。
- LZMS 回归：3/3 xUnit 用例通过；另用 napbat/lzms 固定 cabinet.dll 向量验证 repeat、text、zeros、x86 filter 和 far-match，6 个 SHA-256 全部一致。
- 真实 ISO：D:\Firmware\Win11_25H2_Chinese_Simplified_x64_v2.iso 只读验证通过；UDF 文件树可遍历，sources/install.wim 为 7,578,937,450 字节，WIM 清单列出 6 个索引；image 1 的 Windows/System32/config/SYSTEM 文件流读取 smoke 成功（10,485,760 字节，registry hive 头为 72656766FD000000）。
- 纯托管依赖：LTRData DiscUtils 1.0.91 的 Core/Fat/ExFat/Ntfs/Iso9660/Udf/Wim 包均为 MIT，包内仅有托管 lib/net* 资产，没有 runtimes 原生目录。
- Core/FileSystem/Diagnostics 命名空间已完成非兼容迁移；旧 UotanStudio.Firmware.Core、UotanStudio.Firmware.FileSystem、UotanStudio.Firmware.Diagnostics C# 残留为 0。

### 未完成或未验证边界

- 未实现许可兼容的 LZMS 编码器。LGPL wimlib 和 LGPL-3.0 CompressionWorkbench 均未纳入；napbat/lzms 只提供解码。
- Offline Registry hive create/write/reopen test: 1/1 passed; OfflineBootEditor SafeBoot/ESP test: 2/2 passed; OfflineBcdEditor Boot Manager timeout test: 1/1 passed; the test writes a service key with DWORD and string values in a temporary hive.
- INF/DriverStore tests: plan validation 2/2 passed and managed file+SYSTEM-hive injection 1/1 passed; the combination copies DriverStore files and writes basic service Start/Type values. Full Windows driver ranking, catalog/signature validation, CBS integration, and registry transaction recovery remain unimplemented.
- WIM 208-byte header 和 50-byte 64-bit resource table entry 解析已完成边界校验；合成 resource table 回归测试 1/1 通过，并提供未压缩 resource 的 bounded stream，以及按 image index/path 直接读取 image 文件的托管入口；压缩资源按 resource hash 定位后的实际 XPRESS/LZX/LZMS 解压、资源重写和 WIM capture 仍是后续实现项；CBS manifest/dependency 测试 2/2，CBS component planner 测试 2/2；CBS component installer 文件复制测试 1/1、离线 Registry hive、SafeBoot 和 ESP GUID 测试已通过。完整驱动排名/签名、CBS 组件事务和 ESP 目录视图仍未完成。
- LZMS Compression API buffer 已支持固定/可变块读取和合法 stored-block Compress fallback；2026-12-06 起 `Compress` 已接入原创熵编码器（literal + LZ match，delta match 未实现），小块或不划算时回退 stored。
- UotanStudio.WindowsImage 已接入现有 FirmwareInfoViewModel 的 ISO/UDF/WIM/ESD 信息展示；PartitionEditor 已接入 GPT GUID 预设、三个 GPT 属性位和 MBR Active。NTFS/ESP 文件系统目录视图尚未完成，未做 UI 人工点击验收。
- NTFS 适配器已编译并封装 MIT DiscUtils.Ntfs；临时镜像 512-byte/4Kn 写入、DriverStore 路径/INF 创建和重开回读测试 3/3 通过。尚未在真实 Windows/Linux/macOS 物理 NTFS 设备上写入；macOS 主机无 .NET runtime，未执行跨主机托管回环。
- FirmwareInfoViewModel 已接入 ISO/UDF 根条目和 WIM/ESD 索引摘要；ImageInputService 已识别 Windows ISO/WIM/ESD；PartitionEditor 已提供 GPT 类型 GUID 预设、GPT 三属性位和 MBR Active 编辑。尚未进行人工 UI 点击验收。
- NativeAOT `win-x64` self-contained publish 已执行并退出码 0，发布目录已生成；日志仍有既有第三方 Avalonia/Ursa/Dock/YamlDotNet/Satori trim/AOT 警告。dotnet format 全量门禁仍被仓库既有 import 顺序/末尾换行基线阻断，真实 GKI 文件系统往返尚未执行。
- 完整解决方案测试 `dotnet test --solution UotanStudio.slnx --no-restore -c Debug`：8,107 passed, 0 failed, 0 skipped；COMM/USB 诊断日志来自脚本化测试场景。Firmware registry 迁移断言已更新为扫描 Firmware 与 FileSystem handler assemblies。

### 2026-12-06 WindowsImage 剩余能力轮次

- 全量 Debug 构建：0 警告 / 0 错误；WindowsImage 定向测试 45/45、0 失败 / 0 跳过（改动前 17/17）。
- 完整解决方案测试：8,135 passed / 0 failed / 0 skipped（改动前 8,107，新增 28 个用例）；COMM/USB Error 日志仍为脚本化诊断场景。
- `dotnet format UotanStudio.slnx whitespace/style --no-restore --verify-no-changes`：189 + 183 = 372 条既有违规，与改动前基线一致；本轮新增 C# 文件零违规（已清理 7 个 LZMS 文件的末尾换行）。
- NativeAOT `win-x64` self-contained publish：退出码 0，`UotanStudio.Desktop.exe` 169,332,224 字节；39 条 trim/AOT 警告全部来自既有第三方 Avalonia/Ursa/Dock/YamlDotNet/Satori/LTRData.Extensions/Common.Logging，新增 WindowsImage 代码零 AOT 警告。
- 真实 `D:/Firmware/Win11_25H2_Chinese_Simplified_x64_v2.iso` 只读 smoke：定位 `sources/install.wim` 资源表与压缩资源，实测 WIM 使用 4 字节 chunk offset 表、高位 codec 标志 `0x40000=LZX`、chunk 32768 字节；按此帧格式读取有界压缩前缀通过。ESD solid chunk 仍显式不支持。
- LZMS 原创熵编码器（literal + LZ match，含 x86 filter 编码器）与 WIM compressed resource framing 已有往返/边界测试；CBS 事务日志与回滚、BCD 会话事务与常用元素类型化读写已通过定向测试。编码侧与 `cabinet.dll` 固定向量、真实 ESD、真实 BCD hive 的二进制互操作尚未验证。

## 第二轮 Windows Image 剩余能力（2026-12-06）

- 全量 Debug 构建：0 警告 / 0 错误；WindowsImage 定向测试 79/79（新增 WIM repack 9、ESD solid 8、LZMS delta 3、CBS catalog/BCD schema 等），UI 目录树服务层 9/9。
- 完整解决方案测试：8,178 passed / 0 failed / 0 skipped（第一轮 8,135，新增 43 个用例）。
- `dotnet format UotanStudio.slnx whitespace/style --no-restore --verify-no-changes`：187 + 183 = 370 条既有违规（比第一轮 372 少 2）；本轮新增 C# 文件零违规，已清理 10 个改动文件的末尾换行；未清理全仓库既有违规以免改动任务外文件。
- NativeAOT `win-x64` self-contained publish：退出码 0，`UotanStudio.Desktop.exe` 169,425,408 字节；39 条 trim/AOT 警告全部来自既有第三方，新增代码零 AOT 警告。
- 新增能力：WIM capture/merge/repack（去重、metadata/image count/boot index 保持、原子替换与回滚；仅未压缩输出）；LZMS delta match 与 ESD solid chunk（16 字节头 + uint32 chunk size 表 + 跨 chunk x86 filter 状态 + 窗口 SHA-1）与 integrity table 校验；CBS catalog DER/PKCS#7 结构解析与 SHA-256 digest 表、BCD 常用 element/object schema 扩充；NTFS/ESP 目录树 Workspace Tool（纯 VM/service 层单测，人工 GUI 验收未做）。
- RID 矩阵：`linux-x64` NativeAOT 发布在 Windows 宿主失败（`Cross-OS native compilation is not supported`，ILCompiler 硬限制），osx-* 同理，未声称通过；GKI 文件系统往返因无 QEMU/WSL 被沙箱拒绝未执行；真实物理设备写入未执行。
- 未验证边界：真实 ESD solid / 真实 BCD hive / 真实 Microsoft catalog 布局的二进制互操作；Authenticode 签名链、CBS registry database 完整语义、BCD 全 schema；压缩 WIM 输出、分片 WIM、solid 资源 repack 均 fail-loud；UI 人工验收。

## CI 内嵌资源与 WIM 路由修复（2026-12-06）

- CI 根因：`dotnet publish` 前未物化远程资源帧，`UotanStudio.Assets` 的 `ValidateBundledAssets` 在空 `obj/embedded-assets/main` 上失败。gate/build（含 musl 容器）与 cross 容器在构建/发布前统一运行 `dotnet run tools/prepare-embedded-assets.cs -p:SkipBundledAssetsValidation=true --`；该属性只让工具自身跳过缓存守卫与远程 `EmbeddedResource`，正式构建仍照常校验并嵌入。
- WIM 回落根因：宿主自动打开规则的固件/文件系统探测先于 Windows 映像专用探测，WIM 没有注册进 Firmware 格式表，因此 `.wim`/`.esd` 与带 WIM 魔数的 `.img` 会落到文件系统/十六进制路径。现在 `WindowsImageProbe.Detect(ReadOnlySpan<byte>)` 参与内容路由并排在通用探测之前，`.wim`/`.esd`/`.iso` 扩展名直接路由到固件信息面板（其已接入 WIM/ESD/ISO 展示）；同时修正了探针原来在 34,823–38,918 字节样本上读取越界的边界。
- 验证：全量 Debug 构建 0 警告 / 0 错误；`DocumentOpenRoutingTests` 10/10、WindowsImage 79/79、全解决方案 8,182/8,182；`dotnet format whitespace/style --verify-no-changes` 均退出 0（已应用全仓库格式与末尾换行基线，`LeaseAccessGuardTests` 冻结行号随格式变更同步更新）；NativeAOT `win-x64` self-contained publish 退出 0，39 条 trim/AOT 警告均为既有第三方。
- 未验证边界：在线 GitHub Actions 运行本身未在本机复现（仅验证了 prepare 工具在空缓存下的引导属性与 CI 步骤配置）；musl/cross 容器内的 prepare 步骤未在容器环境实跑；WIM 路由只做了服务层打开方式单测，未做人工 GUI 点击验收。