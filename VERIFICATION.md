# 验证状态与边界

自动化门禁以当前工作区为准，命令与筛选方式见 [测试指令](UotanStudio.Tests/AGENTS.md)。下文的样本、内核、真机和性能数据是特定环境的独立测量，不属于自动化门禁，也不代表当前构建已在这些环境复测。

## 门禁基线

Windows x64，SDK 11.0.101。构建和测试使用 Debug，发布使用 Release。

| 项 | 结果 |
| --- | --- |
| 解决方案构建 | 0 警告，0 错误 |
| 格式检查 | `whitespace` 和 `style` 均通过 |
| 全量测试 | 2,508 通过，0 失败，0 跳过 |
| NativeAOT win-x64 发布 | 成功；44 条警告（IL2026 × 30、IL2104 × 8、IL3053 × 5、SATORI002 × 1）。编译器另提示 Linux 网络辅助方法因程序集加载失败而始终抛出异常。未运行发布产物。 |

## EXT4 镜像与能力

`UotanStudio.FileSystem/Ext4/Planner/` 是 EXT4 镜像的规划与写入实现，`Ext4Builder` 的三个 `Build` 重载是公开入口；默认配置生成 16 MiB、4096 字节块、256 字节 inode 的镜像，并提供 `Modern` 配置。

**构建特性**：System 与 Modern 两套特性基线；`64bit`、`flex_bg`、`metadata_csum`、`metadata_csum_seed`、`orphan_file`、`resize_inode`、`sparse_super2`、`ea_inode`、多级 extent、journal-less、filetype/extra_isize/large_file/huge_file/dir_nlink/project/read-only/orphan_present 等开关；块大小 1024/2048/4096，inode 大小 128 至 1024 的 2 的幂；Profile、Features、目标容量、Inode 数量/比率、保留块百分比、日志块数、RAID stride/stripe、保留 UID/GID、FlexBg 大小、宿主扩展属性复制、构建时间、UUID/hash seed、卷标/挂载点、fs_config、file_contexts 与显式调试字段。`bigalloc`、`meta_bg`、`mmp`、quota、inline_data、encrypt、casefold、dirdata、compression、journal_dev、needs_recovery、fast_commit、lazy_bg、snapshot_bitmap、replica、shared_blocks、verity 等明确拒绝；组合依赖在构建前校验。

**读取与解压**：校验超级块、组描述符、位图、inode、目录块、extent 子树与外部 xattr 的校验和（含 `CSUM_SEED`）；日志超级块、描述符、撤销、提交与 tag 校验，日志重放失败向上抛出，不回退磁盘内容；`fast_commit`、checksum v1、未知日志/特性、压缩/加密/大小写折叠/校验保护/共享块等在读取前明确拒绝；支持 `orphan_file` 在无待恢复孤儿时读取、否则拒绝。公共解析器默认有限条目/路径/输出预算。解压在宿主能力内恢复真实符号链接、硬链接、设备/FIFO/socket、权限/属主/时间/xattr；不可用时回退占位并记录 `SymlinkFallbacks`/`HardlinkFallbacks`/`SpecialFileFallbacks`/`MetadataFallbacks` 到结果元数据。

**字节基准**：`Ext4PlannerParityTests` 对以下 9 组镜像校验整镜像 SHA-256：

| 用例 | SHA-256 |
| --- | --- |
| empty | `03cc8a8471e287d6d04081fe3e3ad179bca8c20caef10474c1e953ca6cb20d00` |
| single | `37c0658af2bb14eab8d5f5e37f7c57328ded02d15dda2ae73a3e23a776b498a0` |
| nested | `e802e38ca59f86480b8f23c0c09876fb696c101177877c397b7ae77e21da872b` |
| symlink | `6d26371352e4b487a4ca637fbfb9d5e663af688c861cc5c8d990cc85ec5f20cb` |
| largefile | `476804141b2c61476916a4a25a8b9d222cc04adcdac8f3786eeee929a66fc477` |
| multigroup | `e4527cab389b45a3e6557b8129a41201aaafc954946b8d1ad424118650e1affb` |
| caps | `72aa8833a9e054b9e1ef6ff8a66eac140303aaa04847dbf19e1525102d6d758c` |
| extra1 | `7f0ef071a7469c9fc640ee95611703f65614cbe443ee496b9296f5372152b759` |
| extra3 | `2e16a1f060bb7c68f66cdb93fba62aac1db8a0a35bc933397018dea1b4706c55` |

**当前边界**：不实现 `bigalloc`、`meta_bg`、`mmp`、quota、inline_data 构建、加密内容、casefold 构建、dirdata、compression、journal_dev、needs_recovery 修复、fast_commit、lazy_bg、snapshot_bitmap、replica、shared_blocks、verity。非 Linux 宿主无法保留真实 uid/gid 与硬链接身份，特殊节点按平台能力回退；类 Unix 宿主 statx/xattr/ACL 与特殊节点路径在 Windows 上未实际运行。公开构建默认固定构建时间；极端碎片化下特殊 inode 的内联 extent 可能不分裂；维护不重放日志、不清理 `orphan_file` 专用孤儿、htree 仅按根/叶块校验。真实 arm64/设备内核未验证；客户机内核矩阵见下文，仅小夹具。

## EROFS 镜像与能力

`UotanStudio.FileSystem/Erofs/Planner/` 是 EROFS 镜像的规划与写入实现，`ErofsBuilder` 的 `Build` 与 `BuildFromTar` 重载是公开入口。

**构建特性**：LZ4、LZ4HC、MicroLZMA、DEFLATE、Zstandard 编解码与压缩配置；big pcluster、fragments/all-fragments、fragment 去重、metabox/metazone、ztailpacking、legacy-compress、48bit、chunk/多设备、第二压缩算法 HEAD2、packed inode 与压缩目录、xattr/长前缀、compress hints、hard-dereference、`InlineData` 开关、`dsunit`/`fsalignblks`、include 白名单、whiteout/opaque 保留或剥离；`BuildFromTar` 支持 tar/压缩 tar（gzip、Zstandard、XZ、bzip2、LZ4）流或文件源，含 ustar、PAX、长名称、xattr、硬链接、符号链接、设备、FIFO、目录与 `.wh.` whiteout；`BuildIncremental` 展开现有单设备镜像树与清单、叠加覆盖目录（含 `.wh.` whiteout 与 opaque）、完整重建后原子替换。`ErofsOptions` 提供 `HardDereference`、`InlineData`、`DataUnit`、`FileSystemAlignBlocks`、`FragmentDedupeMode`（Full/Off/Inode）、`IncludePaths`/`IncludeRegexes`、`StripOverlayMetadata`、`AufsWhiteouts`、`BlobDevicePaths`、`SecondaryAlgorithm` 等。覆盖见 `ErofsTests`、`ErofsMaintenanceCheckTests`。

**读取与解压**：支持 LZ4/LZ4HC、MicroLZMA、DEFLATE、Zstandard、full/compact/extent 索引、big pcluster、fragments、ztailpacking、metabox、48bit、chunk/多设备、dedupe、压缩目录；公共构造器有限预算（默认条目 100000、路径 16 MiB、显式上限 1000000/64 MiB），`MaximumOutputBytes` 约束单负载与解包累计输出；缺外部设备流、未知算法/advise/布局等读取前明确失败。解压在宿主能力内恢复真实符号链接、硬链接、设备/FIFO/socket、权限/属主/时间/xattr，失败时回退并记录计数。

**当前边界**：S3 远程对象源不直接接入（文件系统库不引用网络层），调用方取得对象字节后以 tar/压缩 tar 流交给 `BuildFromTar`；OCI 层 tar 与压缩封装可直接消费。增量重建只支持单设备源，采用完整重建加原子替换，不做尾部追加与旧块复用；覆盖目录中的设备/FIFO/socket 等特殊文件拒绝；多设备镜像不做增量覆盖。第二算法与 Dedup/Pcluster 去重模式互斥，内联尾、packed inode、metabox 容器固定使用主算法；`fragdedupe=inode` 与非 metabox 的 `TailPacking=false` 拒绝。压缩目录内容读取仍按不支持拒绝；packed inode >4 GiB 仅覆盖索引写出单测，48-bit 自动升级仅覆盖阈值算术单测；长 extent 记录 16/32 字节组合、真实多设备镜像端到端构建、fragments+48bit 组合间隙未做完整覆盖。真实设备/arm64 内核未验证；客户机矩阵仅 LZ4 小夹具。

## F2FS 镜像与能力

`UotanStudio.FileSystem/F2fs/Planner/` 是 F2FS 镜像的规划与写入实现，`F2fsBuilder` 是公开入口；默认配置使用 Android 兼容的默认属性、校验、quota 与 SELinux 语义。

**构建特性**：`F2fsProfile`（Android、AndroidNoDefaults、Standard）、`-O` 特性集合（encrypt/extra_attr/project_quota/inode_checksum/flexible_inline_xattr/quota/inode_crtime/lost_found/verity/sb_checksum/casefold/compression/ro）；`FakeSeed`、`RootUid/RootGid` 32 位、`Trimmed`、`OverprovisionPercent`、`LargeNatBitmap`、`Encoding`、`CasefoldDirectories`、`ColdExtensions/HotExtensions`；LZ4/LZO/Zstd 压缩、log cluster 2 至 8、最小节省块、include/exclude 扩展名、只读压缩；xattr/ACL 通用写入、SELinux 直接标签与 `file_contexts` 引擎、硬链接、纳秒时间、创建时间、宿主扩展属性读取。覆盖见 `F2fsTests`、`F2fsMaintenanceCheckTests`。

**读取与解压**：checkpoint 选择与校验、NAT journal/版本位图、checkpoint 错误/禁用/调整容量标志处理；脏 checkpoint 在无 fsync 前滚数据、无畸形孤儿列表且孤儿不可达时接受，需要前滚时明确拒绝；孤儿 inode 不进入可见树。LZO/LZ4/Zstd/LZO-RLE 解码与算法 ID 识别、未知算法/特性/多设备/zoned/设备别名拒绝；允许 encrypt/verity/casefold 的元数据与列举，encrypt/verity 内容读取明确拒绝；公共预算与 `MaximumOutputBytes` 限制输出。解压在宿主能力内恢复真实符号链接、硬链接、设备/FIFO/socket、权限/属主/时间/xattr，失败时回退并记录 `SymlinkFallbacks`/`HardlinkFallbacks`（及共享元数据计数）。

**当前边界**：LZO-RLE 构建明确拒绝（读取支持）；非 4096 块、多设备、zoned、设备别名、sparse 输出、write hint 不支持并明确拒绝；Linux/macOS 宿主 statx/xattr/设备节点/符号链接的实际系统调用路径未在当前 Windows 环境运行验证；保留重建按全局压缩选项重新压缩，不逐文件重放源 inode 压缩 flags/level；`cp_payload>0`/`nat_bits_blocks>1` 等超大容量路径未做大规模实测；脏 checkpoint 需要 fsync 前滚或孤儿回收时拒绝；维护的 quota 重建受现有配额文件容量限制。真实设备/arm64 内核未验证。

## Android 应用包（APK / XAPK / APKS / AAB）

`Formats/Apk` 统一实现 APK、XAPK/APKM（根级 `manifest.json` 或 `info.json` 与内层 APK，APKM v5 兼容 `app_name`/`release_version`）、APKS（根级 `toc.pb` 与 `splits/`、`standalones/`、`instant/`、`universal.apk`，以及 根级 `meta.sai_v1/v2.json` + 根级 split APK）与 AAB（根级 `BundleConfig.pb`、proto XML 清单与 `resources.pb`）的检测、元数据聚合、解包、重打包、签名、验签与托管安装准备；`Formats/Xapk`、`Formats/Apks`、`Formats/Aab` 提供处理器并注册。AAB→APK split 全托管、不调用外部打包工具：`AabProtoXmlConverter` 将 proto 清单及 res XML 转为二进制 AXML（含属性 `resource_id` 资源映射与 typed value），`AabResourceTableConverter` 解析完整 `resources.pb`（Item/复杂值/Configuration）生成 64 字节配置的 ARSC 并计算 TypeSpec flags，按设备 SDK/语言/最近密度裁剪配置并收集引用文件；`AabApkConverter` 将每个 AAB 模块转为同签名 split APK（base + feature/资源模块，保留模块资源包 ID，无 dex 模块补 `hasCode=false`，过滤 ABI lib，未提供密钥时生成临时 RSA2048 密钥并清理）。`AndroidSplitSetResolver` 解析内层清单：校验包名/versionCode 一致、重复 base 与缺失 base，按 base/feature/config/unknown 分类；有设备画像时每个模块的 ABI 取 `SupportedAbis` 顺序最优者、语言取首选语言、密度取 DPI 差值最小者，保留 base、feature master、未知配置与 SDK 兼容 split；清单 `split` 缺失时按 `split_config.`/`config.` 文件名保守回退；不混 `instant/`；standalones 按设备 ABI 顺序；AAB 返回转换后的 split 集。宿主 `FlashServiceOperations.InstallOnlineAsync` 与终端 `adb install` 对 XAPK/APKS/AAB 查询设备 getprop 画像（失败回退 Unknown/null 不阻断），逐 APK push 后 `pm install-multiple -r`；APP 编辑器允许 AAB 安装。AAB 容器签名仅 JAR v1（`AndroidPackageSigner` 关闭 v2/v3，无 APK Signing Block），v1 验签支持 SHA-1/SHA-256/SHA-384/SHA-512 主段/段/条目摘要。

仓库外样本的独立测量：

- 两种 XAPK 布局分别包含 2 个和 6 个 APK。按 ABI 选择时，匹配的设备获取基础包和对应配置包，无匹配时仅保留基础包。
- 含拆分目录的 APKS 样本含 181 个 APK。排除 82 个即时应用条目后，无设备画像时选择 99 个，指定 ABI、语言、密度与 SDK 的样本画像选择 7 个。通用包选择 1 个。
- 根级元数据布局的合成夹具覆盖版本字段回退、重复或缺失基础包、包名及版本冲突和无效清单。该布局未使用设备直接导出的包验证。
- 两个 AAB 样本分别转换为 4 个和 2 个同签名拆分包。解包与重打包分别核对 564 和 875 个条目的内容及元数据。资源裁剪覆盖语言、密度与原生库选择。

仓库内覆盖见 `AabFormatTests`、`AndroidSplitSetResolverTests`、`AndroidPackageParserTests` 和 `XapkFormatTests`。

**当前边界**：AAB 每模块生成一个 APK，配置筛选在模块内执行。未提供固定签名密钥时会生成临时密钥，重复安装可能因签名不匹配而失败。APKS 选择安装集但不重写包内资源。未实现 XAPK 的 OBB 安装；样式字符串按纯文本处理，宏和自适应图标引用链未完整展开。未在真机验证安装、启动与资源呈现，未做大包性能测试。

## SELinux file_contexts 引擎

`UotanStudio.FileSystem/Metadata/Selinux/` 提供纯托管 `file_contexts` 加载与查询：文本与二进制格式、精确与正则规则、类型前缀、大小写/锚点/字符类、`<<none>>` 排除、多路径后加载优先、`Validate`/`BaseOnly`/`Subset` 等选项；覆盖见 `SelinuxFileContextsTests`。

- EXT4：`FileContextsPath` 支持最多 8 条逗号分隔路径，后加载路径优先；加载时严格校验非法正则（抛 `InvalidDataException`），但重复规则由后规则覆盖；`security.selinux` 值为 UTF-8 加结尾 NUL；标签查找失败致命。
- F2FS：直接标签与 `file_contexts` 引擎（最多 8 条路径、后匹配优先、路径/mode 查询、失败致命）并存；逐条/根直接标签优先。
- EROFS：单 `FileContextsPath`，按挂载点构造查找路径；未命中/`<<none>>` 不写并清除源标签，其他错误致命。
- 未显式提供 file_contexts 时不写 SELinux 标签；EROFS 仅支持单个 file_contexts 路径；不模拟设备默认策略句柄；不覆盖全部复杂正则语法，不校验二进制 file_contexts 的版本/架构信息；非 ASCII 路径的独立差分覆盖有限。

## 托管维护工具

所有维护操作纯托管实现，不启动外部进程：

- `UotanStudio.FileSystem.Ext4.Ext4ImageMaintenance`：`CheckAsync`、`RepairAsync`、`DumpAsync`、`MinimizeAsync`、`ResizeAsync`；私有副本、验证后原子发布；覆盖见 `Ext4MaintenanceTests`。支持 raw 与 sparse 输入、校验和/组描述符/位图/链接计数/目录/xattr/孤儿检查与修复、最小化、组内/跨组扩容与精确缩容。边界：不重放日志、`orphan_file` 专用清理未实现、htree 内部 dx 结构仅部分校验、resize 不支持 `meta_bg`/`bigalloc`/保留 GDT 块/非 extent 含间接块 inode，缩容不跨组迁移 inode，`sparse_super2` 备份重排未实现。
- `UotanStudio.FileSystem.Erofs.ErofsImageMaintenance`：`CheckAsync`、`DumpAsync`、`RepairAsync`、`ExtractAsync`、`VerifyExtractionAsync`；只读全盘检查、结构化 dump、三类安全修复（超级块校验和、目录 d_type、内联 xattr name_filter）、提取与校验；不提供 Resize/Minimize；覆盖见 `ErofsMaintenanceCheckTests`。边界：Extract 不展开压缩目录负载；长 extent 记录 16/32 字节组合无直接构建夹具；真实多设备 blob 无端到端夹具；单流/路径读取缺外部设备时仅结构检查。
- `UotanStudio.FileSystem.F2fs.F2fsImageMaintenance`：`CheckAsync`、`RepairAsync`、`DumpAsync`、`ResizeAsync`、`MinimizeAsync`、`DefragmentAsync`；覆盖见 `F2fsMaintenanceCheckTests`。边界：单次维护段数上限 65536；quota 重建受已有数据块容量限制，容量不足报错而不另行分配新块。

## 本机客户机内核往返挂载矩阵

**对象**：项目构建器产出的三个小夹具（3 个普通文件：`hello.txt`、`dir/nested.bin`、`sub/more.txt`）：EXT4 16 MiB System 配置（label=system、mount=/system、固定 fs_config 与构建时间）；EROFS 4 KiB LZ4 压缩镜像；F2FS 96 MiB Android 可写配置（固定构建时间）。

**环境与结果**：宿主 Windows x64 + 虚拟化环境、硬件虚拟化加速；本机 x86_64 客户机内核 5.10.270 / 5.15.220 / 6.1.177 / 6.6.144 / 6.12.96 / 6.18.21；5.10/5.15/6.1/6.12/6.18 使用 USB 存储，6.6 使用 NVMe。每个内核分别对 3 个镜像执行：只读挂载 → 3 文件 SHA-256 校验 →（EXT4/F2FS）创建/追加/重命名/删除/sync → 卸载 → 宿主一致性检查（全部成功）→ 二次挂载复核。

| 内核 | EXT4（读写） | EROFS（只读） | F2FS（读写） |
| --- | --- | --- | --- |
| 5.10 | PASS | PASS | PASS |
| 5.15 | PASS | PASS | PASS |
| 6.1 | PASS | PASS | PASS |
| 6.6 | PASS | PASS | PASS |
| 6.12 | PASS | PASS | PASS |
| 6.18 | PASS | PASS | PASS |

**当前边界**：仅 3 个普通文件的小夹具；未覆盖大文件/多块组/稀疏洞/硬链接/符号链接/设备节点/xattr/ACL/SELinux/纳秒时间戳/F2FS 压缩/EROFS fragments/48bit/多设备；一致性检查仅为干净镜像检查，未做损坏注入、修复、断电或 roll-forward；未覆盖 arm64 与真实设备。

## SIMD 指令族与进程级回退

指令族支持只说明处理器或运行时报告了哪些能力，不等于对应算法内核在本机真正执行。

**本机实测（Windows x64，SDK / 运行时 11.0.100）**

- 探针报告 `Avx512F`/`Avx512BW`/`Avx512DQ`/`Avx512VBMI`/`Avx512VBMI2`、`Pclmulqdq` 的 V256/V512 形态、`Gfni`/`Gfni.V256`/`Gfni.V512`、`AvxVnni` 均可用；`Avx10v1.IsSupported=false`。
- 三个强制回退开关在本机生效：`DOTNET_EnableAVX2=0` 令 `Avx2`/`Avx512F`/`Avx512BW` 同时不可用，x86 进程因此不满足 x86-64-v3 基线并回退到跨平台/标量内核；`DOTNET_EnableAVX512=0` 只令 AVX-512 族不可用；`DOTNET_EnableHWIntrinsic=0` 令全部 x86 intrinsic 与 `Vector128.IsHardwareAccelerated` 不可用。
- 进程级强制回退在四个独立 `dotnet test` 进程中跑 baseline 与三种回退场景，结果与基线一致；驱动脚本不随仓库分发。该结论只证明回退后结果等价，不证明各场景实际选中了哪条内核，也未测吞吐。
- x86 发布基线为 x86-64-v3：`UotanStudio.Desktop.csproj` 对 `win-x64`/`linux-x64`/`linux-musl-x64`/`osx-x64` 设置 `IlcInstructionSet=x86-64-v3`，AOT 产物假定 AVX2；JIT 与不满足基线的 x86 进程由 `SimdCapabilities.X86BaselineSatisfied` 诊断，并回退到跨平台或标量内核。

**静态审查**

- `SimdOps.IsFamilyAllowed` 同时尊重 `ForceSoftwareFallback`、`ProcessSoftwareFallback` 与 `ProcessIsaCeiling`；`Adler32`、`Crc32c`、`Crc32Register` 与 `AvbFecCodec` 均在分派入口调用它，x86 算法级门控统一使用 `SimdIsa.Avx2`（CRC 的 SSE4.2 指令属于 V3 基线）。
- 仓库内没有逐内核等价性测试：`UotanStudio.Tests/Hash/SimdCopyTests.cs` 只覆盖字节块拷贝的边界长度与软件回退，且处理器不支持的内核静默回退标量，因此测试全绿不能推出某个 ISA 在本机执行过。
- `SimdIsa.Avx10` 只用于指令族登记、分派顺序与 `Vector512<T>` 降级准入；仓库没有 AVX10 专属 intrinsic。
- 四路交错 CRC（CPB、Rockchip CRC32、CRC16 ARC/CCITT）没有仓库内等价性测试；8 MiB Release 临时基准：CPB 2.6–3.4×、CRC16 约 1.4×、Rockchip CRC32 约 1.2×（单机，未走基准框架，冷 I/O 未计入）。非 Castagnoli CRC 未启用 PCLMULQDQ 折叠。

**LoongArch64 / RiscV64 发射内核**

- RISC-V：`sum_words32`、`add/sub_bytes`、`adler32` 与 `gf_mul_xor` 内核；Adler32 覆盖 0–1 MiB 与分块续算，GF 覆盖 255 个系数与多长度，强制回退与上限开关下结果一致。
- LoongArch64：同一组内核覆盖 LSX/LASX 两宽度（GF 覆盖 255 个系数）。没有 `Microsoft.NETCore.App.Runtime.linux-loongarch64` 运行时的主机不执行托管路径；激活自测在启动时运行，失败即保持指针为空并回退标量。
- 未扩展：CRC32c 仍走 slice-by-8（LoongArch `crcc` 与 crc32c_le 寄存器约定不符；RISC-V Zbc 内核只服务 Rockchip CRC-32）。
- RISC-V Zbc Rockchip CRC：`zbc-ready` 为真时 0–1 MiB、多 seed 与非对齐跨度与逐位参考一致；16 MiB Release 约 2.6×（811 vs 313 MB/s）。反射式 CRC 折叠未启用。

## Amlogic 固件与烧录协议

**协议事实**

- WorldCup 线路：VID `0x1B8E`、PID `0xC003`（WorldCup）/`0xC004`（ADNL），EP `0x81` IN / `0x02` OUT，请求 `0x01`–`0x60`，阶段 `0-7-0-16`（BootROM）/`2-4-0-0`（SPL）/`v2_burning`；`WR_LARGE_MEM` 按 ≤64 KiB 分片做 16 位反码和，媒体通道用 32 位小端字和。
- ampack：头部固定 64 字节，条目 v1 128 / v2 576，CRC 覆盖 `[4, EOF)`、寄存器初值 `0xFFFFFFFF` 且无最终异或，VERIFY 记录 `sha1sum <40hex>` 48 字节且不参与对齐。

**厂商固件样本（仓库外）**

| 样本 | 大小（字节） | 条目 | CRC-32 |
| --- | --- | --- | --- |
| Khadas VIM1 / S905X / Android 9 Pie V211022 | 1,518,060,572 | 28 | `0xDF591BCB` |
| Khadas VIM3 / S922X / Android 9 v251202 | 2,022,737,740 | 28 | `0x78A38004` |
| Khadas VIM4 / A311D2 / Android 11 v241211 | 2,162,561,312 | 33（A/B、含 super） | `0x2CC8B0FD` |

- 三份镜像均被仓库处理器识别为 `AMLogic ampack` v2，整镜像 CRC 与全部 SHA-1 VERIFY 记录通过；VIM1/VIM3 选择性解包写出 `vbmeta`/`dtbo`/`_aml_dtb` 与重打包 `metadata.json`，VIM4 解出 `platform.conf`。
- 协议测试见 `UotanStudio.Tests/Protocols/AmlProtocolRegressionTests.cs`。离线传输测试不证明设备刷写成功。

## 性能

GC 测量（Release，16 逻辑 CPU，合成分配负载）：

| 模式 | churn / survival / loh | survival p99 / p999 | 累计暂停占比 | 稳态堆 |
| --- | --- | --- | --- | --- |
| 实验性 GC Interactive | 1.70–1.81 / 2.57–2.66 / 2.64–2.66 s | 54 µs / 424–441 µs | 3.65–4.00% | 124–126 MB |
| 实验性 GC LowLatency | 与 Interactive 相差 ±3% 内 | 50–52 µs / 181–182 µs | 1.60–2.08% | 252–256 MB |
| 默认工作站 GC | 分配吞吐与 实验性 GC 持平 | 2.3 ms / 4.1 ms | 30.1–31.1% | 151–208 MB |

以上为分配压测，不代表应用混合负载。

热点路径独立测量：`ErofsCompressedExtract` 2649.4 µs/8.32 MB、`Ext4MetadataWalk` 244.8 µs/938 KB、`DeliveryShaChecksumLoop` 44572.9 µs/1.08 MB、`ByteEquivalenceScan` 8202.1 µs/64.5 KB。

EROFS 打包写数据并行化：1408 个 4 KB 文件加 1 MB 大文件的 zstd 构建 1668.8–1789.6 ms，同规模 lz4 1837.6 ms，六次构建镜像 SHA-256 一致。

值枚举查询测量：块和 10.51 µs、分配 0；字段重复守卫 162.14 µs、分配 0.11 MB；接口重定位 441.46 µs、分配 0.480 MB。

### 冷启动

测量口径：进程创建（`Process.StartTime`）→ 枚举到标题为 `UotanStudio` 的可见顶层窗口。

- win-x64 NativeAOT：启动窗 353–584 ms，主窗口 5243–5622 ms。
- Debug（含 `[cold-start]` 埋点）：进程创建→启动窗约 1862–1901 ms。
- AOT 分解（最快一次）：运行时初始化 52 ms、设置/迁移/日志/构建器 24 ms、UI 框架平台初始化约 133 ms、App.axaml 加载 26 ms、DI 3 ms、字体/语言/启动窗构造 96 ms。

## 已知不稳定项与门控

- 测试集不含环境变量门控或 `Assert.Skip`。投屏资源测试会在资源缺失时提前返回，测试通过数不代表资源断言执行次数。外部样本与原生工具验证在仓库外完成。
- SIMD 进程级强制回退由仓库外的驱动在独立 `dotnet test` 进程设置 `DOTNET_Enable*`，不在测试内做环境门控。
- EROFS 用例断言 inode 形态、advise 位或镜像字节时必须固定 `BuildTime` 与源 mtime。EXT4 默认日志超级块 UUID 随机，默认参数下不保证逐字节相同。
- 测试宿主输出目录必须留在仓库内；测试临时文件必须写入 `%TEMP%` 并在结束后删除。
- 架构门检查项目引用方向、命名空间归属、解决方案成员、压缩库分层与压缩/哈希调用边界。

## 未验证边界

**固件与文件系统**

- 仓库内没有真实 IMAGEWTY 镜像；夹具按格式结构合成。真实 V1 镜像占比、`original_length` 语义与加密容器密钥未实测。`checksum` 只报告不校验，Twofish 解密未实现。
- Amlogic：没有真实 v1 厂商固件；真实镜像重打包、备份条目结构保留与 UBI/UBIFS `fileType` 保留未实现或未实测；Linux/macOS 的解包命名安全只经平台无关字符检查。
- `prm` 命令没有实现。
- 文件系统真实设备/arm64 内核挂载、损坏注入修复、断电/roll-forward 与类 Unix 宿主元数据实际系统调用未验证；详见各文件系统章节。

**哈希与 SIMD 发射内核**

- LoongArch `crcc.w.*.w` 指令族与 crc32c_le 寄存器约定不匹配（32 种假设均不符），LoongArch64 上 CRC32C 维持查表路径。
- RiscV64 的 CRC32C Zbc clmul 折叠未实现，维持 slice-by-8。
- Windows x64 的 AVX10 不可用，AVX10 路径与 `Vector512<T>` 的 JIT 降级未实测。
- x86-64-v3 发布基线假定 AVX2；pre-V3 x86 主机按设计不支持，未在低于此指令集基线的设备验证 AOT 产物。
- NV12 转换由 `UotanStudio.Tests/Media/Nv12ConversionTests.cs` 按 SIMD 门控组合与标量参考逐一对照；进程级强制回退（`DOTNET_Enable*`）下的媒体路径未验证。
- `CommTrace.Write` 的零分配只在类型层面成立，未做分配量基准。

**设备与协议**

- 全志协议：FEL/FES 握手、DRAM 轮询、组件槽位上传与整机烧录未验证；`Flash` tag、4 字节 flash 类型内联负载、稀疏分区写入、`(Normal, action)` 工具模式与 NAND/SPI NAND boot0 查询未验证。
- 展锐协议：BSL 探测（CHECK_BAUD 单字节/CRC16 修正线/静默重试线）、FDL 上传 528 分块、原生表 0x4C 记录与 64 位长度布局、原生表容量单位、USB 直连批量路径与 512 字节端点 ZLP 特例、macOS 串口形态未验证。帧校验和按大端 16 位字求和、折叠两次取反、奇数尾字节按原值累加，该字序只由向量测试覆盖。
- RKDL `WIPE`、子码返回值、坏块位图与 SDRAM 重枚举只有线格式证据；maskrom→usbplug 端到端与无 loader 烧录未经实机验证。
- SPINOR/SPINAND/SATA/PCIE/UFS/RVD 的存储切换只有 eMMC/SD 可对照；READ_STORAGE 多位置位语义未观测。
- Windows 未覆盖 alt setting 切换与 Legacy/Rockusb 分支；Linux、macOS、HarmonyOS 后端只有编译与静态核对；macOS IOKit 与 HarmonyOS DDK 路径未验证。
- HDC 文件收发、ADB 通道逐帧 trace 与调试模式未验证；HDC 缓存复用未在 HarmonyOS 上验证；运行中拔插设备只经代码路径验证。
- Windows 串口 `COMn` 回退未验证；`adb-tcp:` 网络直连路径的 `Endpoint.Id` 匹配未验证。
- Amlogic：IDENTIFY、AMLC 交接、媒体通道、分区写入、校验与重启只由协议向量与脚本化传输覆盖；ADNL（`0xC004`）只识别不驱动，`UPLOAD 0x33` 未实现；BootROM→v2 的两阶段重枚举、AMLS 尾部 16..511 字节、`disk_initial`/`save_setting`/`burn_complete` 的 TPL 与 BULK 通道选择、`meson1.dtb` 内存加载、m8 擦除变体与 `upgrade_step` 未验证；烧录前整镜像校验已接入但未演练。
- 真机只读查询不能证明握手、写入、擦除及重启链路在其他设备上可用。

**内嵌资源与字体源**

- 内嵌字形按资源清单校验。源字体是否齐备与已打包帧能否读取是两个独立条件。
- 每个资源包只产出一个 zstd 帧（存储式 ZIP + zstd 默认 level 22 / windowLog 25），单包 ZIP 上限 256 MiB、单包条目上限 4096；`Assets/manifest.tsv` 与 `Assets/packs.tsv` 分别含四个包的 24 条文件行与 4 条包行。

**界面与平台**

- 日志窗口、比较窗、设备信息表、烧录页行状态与文件选择热区的视觉布局未逐项目视；桌面键鼠交互、弹层与设置页 GC 区块未人工实测。
- Amlogic 设备管理器面板、USB 树徽章、烧录页分类与烧录包计划只经编译、门控注册检查与数据链路测试，未人工点验界面。
- 设置页「硬件加速」列表与「内嵌资源」列表只经编译、静态核对与单元测试覆盖：真实点击、提权 `runas` 暂存/移除的完整往返、以及非 Windows 平台的不支持提示都未在界面上走过。
- 长会话下的 64 Mi 字符日志预算、单文件磁盘占用与磁盘写满路径未压测。
- MSIX 打包、macOS .app 打包与打包态安装冒烟未验证；`AppPaths.MigrateLegacyLocations` 没有单元测试覆盖。HAP 签名与 AGC 编排未经真实账号流量验证。
- 除 win-x64 外的 RID 发布未在宿主全量上执行。
- CI `dotnet test --solution` 路径与 Runner 机器未实测；实验性 GC 的延迟与吞吐特性只在合成负载测量。
- 发布验证不包含启动冒烟测试。

## Windows Phone（Nokia Lumia）正常模式

`UotanStudio.Comm/Protocols/WindowsPhone/` 实现 Nokia Care Suite JSON-RPC 与 Windows Phone 正常模式设备支持：

- **接口与分类**：Lumia 正常模式复合设备的 NewCombi 接口（`0421:0661` 观测为 MI_03，bulk OUT `0x09` / IN `0x88`）承载 Nokia Care Suite JSON-RPC。`Knowledge/Ports/WindowsPhoneNormalModeTable.cs` 集中已知组合（`0421:0661`、`0421:06FC`、`045E:0A00` → MI_03；`0421:0660`、`0421:0713`、`045E:0A01` → MI_04），分类器按 `DevicePath`/`DeviceInstanceId` 的 `MI_xx` 判定（元数据路径的 `Interfaces[0].InterfaceNumber=0` 不影响），MI_01/MI_02 不认领为 `windowsphone`。
- **会话与查询**：`DeviceSessionKind.WindowsPhone`、`ProtocolId.WindowsPhone("windowsphone")`、`WindowsPhoneBringUpPolicy`（仅 USB、无串口回退）、`WindowsPhoneDeviceSessionFactory`；`WindowsPhoneDeviceSession.ReadInfoAsync` 只读调用 14 个 JSON-RPC 方法（OperatorName、ManufacturerModelName、ProductCode、SwVersion、HwVersion、SerialNumber(SubscriptionId 0/1)、PublicId、BtId、WlanMacAddress1..4、ProductionDoneState、GetSecurityMode、SimlockActive、GetUefiCertificateStatus），单方法错误/缺字段只留空对应字段；请求为无换行 ASCII JSON-RPC 2.0（`jsonrpc,id,method,params`，`MessageVersion:0`），响应按单次 bulk IN（≤0x10000，有界续读）解析。`DeviceController.QueryWindowsPhoneInfoAsync(deviceKey)` 以作用域借用读取并在调用后归还。
- **相关协议**：`IpOverUsbTransfer`（9 字节传输头、CRC-32 经 `Crc32Ieee` 对 CRC 置零字段计算、命令头、长度 512 倍数时末尾 1 字节零填充）、`IpOverUsbHandshake`、`IpOverUsbSession`（握手、可靠序列 ACK/重传、SOCKS4 打开流、分片 DATA、DATA_DELIVERED、关闭）、`SirepProtocol`/`SirepClient`（Srp0 帧、Eci0/Gfi0/Pfl0/Gfl0/Spr0）、`CoreConProtocol`（28 字节消息头、命令 1 系统信息、22/25 安装/更新载荷、握手辅助）。`IpOverUsbSession.StartAsync` 先发握手请求并在等待期间按至多 1 s 的间隔重发（真机手机从不主动发送握手，请求后 1–40 ms 应答）；`IpOverUsbDeviceSession.ReadInfoAsync` 并发探测 Sirep 与 CoreCon，Sirep 应答窗口 2 s。真机只读验证（同一台 Lumia 925 的 MI_01，经 `DeviceController.QueryIpOverUsbInfoAsync`）：握手伙伴 GUID `00000011-c274-99cf-0000-000000000000`、连接缓冲 16000；单次 1.03–1.29 s，其中约 1 s 是手机对 6791 的 SOCKS4 拒绝（`0x5B`）延迟；Sirep `Eci0` 多数时候被接受，但手机服务一次只服务一个客户端，上一会话收尾期间或空闲后首次连接可能不应答（等满 2 s 窗口）或直接关闭流，此时只记录状态字符串；CoreCon 因手机未运行 ConMan 客户端而被拒绝，系统版本字段为空。
- **宿主**：`DeviceProtocolKind.WindowsPhone`；`DeviceMonitorService` 分类、会话映射、`QueryWindowsPhoneInfoAsync` 转发；`DeviceViewModel.EnrichWindowsPhoneInfoAsync`（后台读取、8s 超时）；`DeviceInfo` 提供 `IsWindowsPhone`、`Wp*` 字段与 `ApplyWindowsPhoneInfo`；`DeviceWindow.axaml` 含与 ADB/HDC 同风格的 `InfoCard`（型号、产品代码、运营商、软件/硬件版本、IMEI、引导安全模式、SIM 锁、WLAN/蓝牙 MAC、公共 ID）；`Device.resx`/`Device.zh-CN.resx` 与 `LocaleKeySets` 同步 13 个 `Device_Wp*` 键；设备列表项与详情头部各有一个 `IsWindowsPhone` 的 `ModeChip` 徽章（文本 `Mode` 即 "Windows Phone"，与 ADB/HDC 徽章同一样式与位置）；`DeviceInfo.Mode` 的徽章文本对直连 ADB/HDC 显示平台名 Android/HarmonyOS，server 路由显示 ADB server/HDC server，其它协议显示原协议标签（MTK 协议标签为 MediaTek）；`EdlBadge` 文本为 Qualcomm（已校验协议时为 `Qualcomm · Sahara/Firehose/...`），MTK 在列表项与详情头部有独立 `MtkBadge`（MediaTek）徽章，MTK 信息卡标题为 MediaTek。
- **枚举键与序列号**：`UsbDeviceIdentity.BuildPhysicalKey` 对 Windows 复合接口路径追加 `|MIxx` 段，共享 VID/PID、接口三元组与序列号的 MI_01/MI_02/MI_03 不被跨后端去重成一个物理键；`WinUSBDevice.GetSerialNumber` 在 `WinUsb_GetDescriptor` 以 64 字节缓冲截断字符串描述符时按 `bLength` 重新读取（真机 Lumia 序列号 `bLength=66`、32 字符），发现序列号与打开会话的序列号保持一致，按键重开不会因序列号相差 1 字符而报“设备已不在位”。
- **真机只读验证**：Windows x64 上的 Lumia 925（`0421:0661`）可经 `DeviceController.QueryWindowsPhoneInfoAsync` 读取型号、产品代码、运营商、软硬件版本及安全状态。
- **未验证边界**：MI_02（接口 GUID `{31648e59-…}`）用途未识别；MI_01 的 IpOverUsb 已真机只读验证到握手与 Sirep/CoreCon 探测，CoreCon 系统信息因手机未运行 ConMan 客户端而未取得（CoreCon 启动编排、ReceiveFile 未实现）；UFP/UEFI 闪存、SimpleIO、DLOAD（Lumia 闪存/恢复模式）未实现；宿主卡片 XAML 渲染未人工目视验证；Linux/macOS 后端未验证；发布产物启动冒烟未执行。

## 麒麟（HiSilicon Kirin）VCOM 通信

`UotanStudio.Comm/Protocols/Hisi/` 实现海思麒麟 VCOM（USB COM 1.0）下载通道，只识别精确 `12D1:3609`：

- **协议身份与路由**：`ProtocolId.Hisi("hisi")`、`DeviceSessionKind.Hisi`、`BootPortTable` 行 `12D1:3609` 归入 `hisi`（BootRom 阶段），`UsbProtocolClassifier` 与 `UsbInterfaceCatalog` 由同一张表派生；HDC/ADB/Fastboot/USB Update 不被认领。`HisiBringUpPolicy` 声明串口合法并实现 `ISerialLinePolicy`（115200 8N1、RTS/CTS 硬件流控、DTR 置位）；`DownloadSerialPortLease.TryOpen` 按协议策略设置这些选项，其他下载协议默认使用无流控设置。串口只打开驱动仲裁或调用方明确给出的端口。
- **会话**：`HisiDeviceSessionFactory` 支持串口与原生 USB；原生 USB 要求实际打开的批量 IN/OUT 端点对上存在唯一接口，拒绝缺失、多义或与已知调试桥三元组冲突的接口。CDC 线路编码（`SET_LINE_CODING`，115200 8N1）与控制线状态（`SET_CONTROL_LINE_STATE`，DTR|RTS）延迟到首次通过校验且显式确认的传输前执行，并检查精确传输长度；扫描、连接、验证失败与取消都不发送 USB 控制请求。
- **镜像传输**：`HisiSession.DownloadImageAsync` 仅接受 `HisiImageTarget.HiKey960Xloader`（地址 `0x20000`），不接受手机型号推断。调用方提供 ≤1 MiB 的精确流与独立可信 SHA-256；镜像长度或摘要不符、缺少 `confirmed` 时零写入；帧为 `FE 00 FF 01` 头（大端长度/地址）、`DA` 数据帧（≤0x400 字节）、`ED` 尾帧，CRC16-XMODEM 大端，逐帧要求单字节 `0xAA` 应答；写不全、无应答、异常应答、准备失败、取消或传输中失败都会使会话失效，必须归还租约后重连，避免在不确定链路上重放。
- **设备管理器**：`DeviceMonitorService` 将 `hisi` 映射为 `DeviceProtocolKind.Hisi`，列表/详情徽章显示 `Kirin VCOM`；USB 与仅 COM 两种入口，COM 行按端口名唯一匹配并核对 PnP 实例 ID（`FastBootPort.DeviceInstanceId`），同型号、同 COM 名但实例不符、缺失或重名都拒绝；`RunHisiAsync` 只对所选端点借用稳定会话或建立临时精确租约，失败/取消后归还，绝不回退到另一台同型号设备。`BootPortWatcher` 增加可选移除通知，串口枚举失败不清空已知端口；移除时刷新并只释放仍属于旧条目的稳定会话（`ReleaseSettledDeviceAsync(ISettledDevice)` 条件释放），不会误拆同端口重插后的新会话。
- **USB 过滤与预装签名**：USB 树只显示已识别协议的节点；`hisi` 徽章文本为 `Kirin VCOM`；手动接管描述为 `UotanStudio WinUSB (Kirin VCOM)`。预装选择器 `UsbInterfaceCatalog` 提供 `hisi` 项，硬件 ID 仅 `USB\VID_12D1&PID_3609`；Windows 自签索引构建的 INF 在 `NTx86`、`NTamd64`、`NTarm64` 均只绑定该硬件 ID；Linux udev 规则匹配 `12d1:3609` 这一行，不扩展为整个 `12d1` 厂商。预装链路使用 `UsbDriverConfigService`/提权助手与 `WinUsbSelfSignedDriverPackage`，驱动安装、签名和证书修改未经实机验证。
- **诊断**：`comm.hisi.unconfirmed`、`comm.hisi.image_invalid`、`comm.hisi.write_failed`、`comm.hisi.timeout`、`comm.hisi.ack_invalid` 附在原有异常类型上（保留调用方 catch 形态），中英文资源与 `LocaleKeySets` 同步。
- **USB Update（`Protocols/HisiUpdate`，`hisi-update`）**：`ProtocolId.HisiUpdate`、`DeviceSessionKind.HisiUpdate`、`HisiUpdateBringUpPolicy` 与 `HisiUpdateDeviceSessionFactory` 已注册；`UsbProtocolClassifier` 仅在华为厂商 `12D1` 且接口三元组为 `ff/13/23` 时认领，复合设备保留 ADB/HDC/Fastboot 主端点并额外投影 `hisi-update` 端点；Windows `FastBootPortEnumerator` 从 PnP 三元组识别 DBAdapter COM，不按 `12D1:107E` VID/PID 猜测。帧使用 `0x7E` 定界与 `0x7D` 转义；CRC16-X25 由 `UotanStudio.Hash.Crc16X25` 提供；命令覆盖握手 `0x26`（参考的特殊无前导 `0x7E` 形态）、解锁 `0x0B`、分区头 `0x41`、数据 `0x0F`（`0x20000` 块经 `UotanStudio.Compress` 做 zlib 压缩）、尾 `0x43`、重启 `0x0A` 与强制重启 `0x32`；所有写操作要求 `confirmed`，未确认零 I/O，开始写后的失败、超时、协议错或取消使会话失效。串口回退为 9600、无流控、无 DTR；Linux VCOM 使用 `Handshake.None`/`DtrEnable=false`，Linux USB 路径跳过 modem-line 控制请求；枚举复用原生 USB 优先与驱动占用仲裁，未新增内核驱动、libusb 桥或模拟 IOCTL 层。
- **UPDATE.APP 与宿主**：`UpdateAppProcessor` 对标准头读取 60..91 的 32 字节名称（旧短头保留 16 字节窗口），`UpdateAppBuilder` 写入端同步允许最多 32 字节并可拒绝超长名称；新增有界流式解锁码读取器与 USB 头规范化辅助。宿主新增 `DeviceProtocolKind.HisiUpdate`（"Kirin USB Update"）及发现、受控会话、端口移除处理与 `RunHisiUpdateAsync`；设备管理器新增麒麟信息卡，显示模式、USB ID、接口、传输与 LinkPort，中英资源与 `LocaleKeySets` 成对新增 7 个键。
- **未验证边界**：没有真实设备进入麒麟 VCOM 或 USB Update 模式（本机仅做过 HarmonyOS 救援态 Fastboot 的只读探针，见救援态 Fastboot 一节）；VCOM 实际时序、厂商串口/CDC 驱动绑定、跨平台串口与 USB 行为、HiKey960 实板响应均未测试；USB Update 实际固件传输、设备侧 zlib 解码、Windows DBAdapter PnP/COM、Linux `usbfs`/`option` 驱动绑定未验证；驱动预装、`--usb-driver-install-signature` 提权助手与证书写入未执行；USB 树/设备卡片界面的实际渲染与交互未人工目视验证；SoC `.ktl` loader 解锁链、BootROM pwn/head-resend、软测试点/Xloader 修补、分区刷写与 Fastboot 华为 OEM 强类型操作未实现；Linux VCOM 打开失败后回退 modem-line 的参考路径未移植；只支持 `HiKey960Xloader` 目标，不代表任何手机型号。发布产物启动冒烟未执行。

## 海思 SEBOOT、DFU 与 FWPKG

- **SEBOOT/Ymodem（`Protocols/HisiSeboot`）**：`ProtocolId.HisiSeboot`（`hisi-seboot`）、`DeviceSessionKind.HisiSeboot`、`HisiSebootBringUpPolicy` 与 `HisiSebootDeviceSessionFactory` 已注册。帧支持 `0xDEADBEEF` 与旧 `0xF5E6D7C8` 起始符、小端长度/字段、type 与反码、CRC-16/XMODEM；Ymodem 覆盖 133 B 文件头/结束头、128/1024/2048/4096/8192 B 数据包、ACK/C/EOT。会话覆盖 ROM/LOADER 握手、flash 下载、全片擦除、内存读取/导出、eFuse 读取、hash 校验、flash 锁定、复位、切换 DFU；写入/擦除/锁定要求 `confirmed: true`，未确认零 I/O；写入/协议/超时/传输开始后的取消会使会话失效，回复与重试均有上限。握手只回显调用方配置的线路参数，不解析设备通告，也不自动重配波特率。
- **USB DFU / DfuSe（`Protocols/Dfu`）**：`ProtocolId.Dfu`（`dfu`）、`DeviceSessionKind.Dfu`、`DfuBringUpPolicy`、`DfuDeviceSessionFactory` 已注册；`FE/01` 类接口可被识别（已知 bootrom、已知 fastboot 与调试桥接口优先）。支持标准 DFU 请求（GETSTATUS/CLRSTATUS/GETSTATE/ABORT/DETACH/DNLOAD/UPLOAD）、功能描述符解析、分块下载/上传、零长完成包与 manifestation 轮询；DfuSe 使用 dfu-util 实际线序（SET_ADDRESS `[0x21, addr]`、ERASE_PAGE `[0x41, addr]`、MASS_ERASE `[0x41]`、READ_UNPROTECT `[0x92]`）。固件写入与 DfuSe 写入需 `FLASH`，擦页/整片擦除需 `ERASE`，读保护解除需 `UNPROTECT`；未确认零 I/O。HID DFU 未实现。
- **COM→DFU（`Protocols/HisiComDfu`）**：loader 经 SEBOOT 写入并发送 `0x1E` 切换，后续镜像作为 SEBOOT 帧经 DFU DNLOAD 写入；计划可在写 loader 前按声明的 DFU 传输大小预检块号空间，确认门与失败边界有测试。自动 USB 重枚举、HID DFU 与 DFU UPLOAD 读命令响应不在本层；读命令响应仍需调用方经 DFU 会话读取。
- **FWPKG（`Formats/HisiFwpkg`）**：包头 `0xEFBEADDF`（32 B 条目名，按 GB18030 解码）与包头 `0xEFBEADD0..0xEFBEADDE`（260 B 版本名/条目名，按 UTF-8 解码）均可只读解析；CRC-16/XMODEM 覆盖 `imageNum` 至条目表末尾，`imageNum ≤ 0xFF`，并校验边界、上溢、路径穿越与大小上限。`HisiFwpkgFormatHandler` 已注册且扩展名声明 `fwpkg`，只读、不重打包、不支持 AES 解密；按路径读取时若未知魔数且同目录有 `produce.ciphertext` 旁文件，会明确报告疑似加密包（启发式，流重载无法检测）。
- **宿主接入**：`UsbProtocolClassifier`、`ProtocolId`、`DeviceSessionKind`、`DeviceSessionLifecycleAdapter`、`DefaultDeviceSessionFactories` 与 `DeviceBringUpPolicyRegistry` 已接入；宿主 `DeviceProtocolKind.Dfu` 映射、`DeviceMonitorService.Dfu` 的 `RunDfuAsync`/`QueryDfuStatusAsync` 目前是 internal 助手且无生产调用方、无界面刷写动作。`hisi-seboot` 与 ComDfu 编排为库级能力，SEBOOT 串口芯片没有稳定 VID/PID/接口类，不自动发现。
- **未验证边界**：未接触真实海思设备、串口、USB DFU/DfuSe 设备或真实厂商 FWPKG 样本；无真机烧写、枚举、驱动绑定与时序验证；HID DFU、自动 COM→DFU 重枚举、DFU UPLOAD 读命令响应、AES 解密、SEBOOT 波特率自动重配与 Ymodem 8K 包硬件支持均未实现或未验证；NativeAOT 产物未做启动冒烟。

## 华为 HarmonyOS 救援态（RESCUE MODE）Fastboot

设备 `12D1:1100`（`HarmonyOS Device`，`RESCUE MODE`）的 Windows 只读验证范围：

- **接口**：单接口 `FF/FF/00`，批量端点 IN `0x81` / OUT `0x01`，最大包长 1024。设备响应 Fastboot 状态帧，不在 HDC 列表中。
- **会话**：`DeviceControllerFactory.CreateDefault()` 将设备识别为 `fastboot`，`FastbootSession` 查询 `rescue_version` 返回 `rescue0.9`，查询 `product` 返回 `Command not allowed`。
- **识别**：标准接口三元组优先。已知档案 `12D1:1100`、`12D1:1101` 可在三元组不匹配时参与分类，打开时要求非零批量端点对。未知设备不能仅凭 `FF/FF/00` 归为 Fastboot。
- **离线测试**：`HarmonyFastbootTests` 覆盖档案分类、标准接口优先级和端点校验。
- **未验证边界**：未验证 `12D1:1101`、其他 PID、完整救援命令集、写入、重启、跨平台设备后端或界面操作。

## MTK 会话与存储读取

- `MtkSession.ReadXFlashStorageAsync` 在首次请求前校验完整范围，按设备报告的 `ReadPacketLength` 分块，单块上限 1 MiB。文件回读和校验使用同一读取路径。可选完成状态的探测超时默认 500 ms，省略状态的判定限于当前会话。
- `MtkConnectionCache` 管理会话复用和握手失败后的租约释放。自动提取 EMI 要求明确的 Boot ROM USB 分类；显式 EMI 优先。
- `MtkDirectoryKeyStore` 从用户目录读取认证材料。显式认证文件仅覆盖 DAA 配置，SLA 私钥在首次访问时加载；无效密钥会报告错误。
- 离线测试覆盖分块边界、越界拒绝、预载器参数、目录密钥及宿主配置。未验证真机认证交换、慢速设备完成时序、连接重建及完整读写流程。

## Linux USB 热插拔与设备规则

- `UdevHotplugMonitor` 将设备事件中的 `DEVNAME` 规范化为 `/dev/` 下的路径。增量提示无法处理时，枚举器执行完整枚举。`LinuxHotplugEventTests` 覆盖路径与回退逻辑。
- `LinuxUdevRuleTests` 检查 `51-uotan.rules` 中的设备标识与通配规则。离线规则匹配不证明主机权限、驱动解绑或安装流程正确。
- 独立的 Linux arm64 设备测量覆盖到达事件及 37 个分区的回读，文件长度和摘要符合该次清单。35 个文件与 Windows 样本逐字节相同，`nvcfg` 与 `md_udc` 内容不同，原因未经同会话重复读取确认。未验证整盘读取、写入、擦除或规则安装。
