# EROFS 规划器

本目录是 EROFS 镜像的规划与写入层。目标是**相同输入与选项产出确定性、可复现的镜像**：尺寸、偏移、顺序与字节都固定；唯一不保证的是压缩后端编码器产生的帧字节（不同实现可有差异，但结构、块数、索引与解码内容一致）。

## 分层

| 层 | 文件 |
| --- | --- |
| 缓冲管理 | `ErofsBufferManager.cs`、`ErofsBufferHead/Block/List/Ops.cs`、`ErofsBufferAlignment.cs` |
| 规划状态 | `ErofsPlanContext.cs`、`ErofsPlannerMath.cs`、`ErofsLayoutConstants.cs`、`ErofsPlannerStatus.cs` |
| nid/记录 | `ErofsNidAllocator.cs`、`ErofsInodeRecordAllocator.cs`、`ErofsInodeRecordState.cs`、`ErofsInodePlanner.cs` |
| 作业队列 | `ErofsMkfsJob*.cs`、`ErofsDirectoryQueue.cs`、`ErofsPlannerTreeDriver.cs` |
| 目录 | `ErofsDirectoryPlanner.cs` |
| xattr | `ErofsXattrPlanner.cs`、`ErofsXattrSet.cs`、`ErofsHostXattrReader.cs` |
| 超级块 | `ErofsSuperBlockPlanner.cs`、`ErofsDeviceTablePlanner.cs` |
| 压缩 | `ErofsCompressPlanner.cs`、`ErofsCompressIndexWriter.cs`、`ErofsPclusterCompressors.cs` |
| packed inode | `ErofsPackedInode.cs`、`ErofsFragmentPlanner.cs` |
| 装配 | `ErofsPlannerImageBuilder.cs`、`ErofsPlannerImageSink.cs`、`ErofsPlannerContracts.cs` |

## 已知布局细节

- **metabox 构建（`-m#`）的超级块槽位是 144 字节**（128 + 一个 16 字节扩展槽），压缩配置记录紧跟超级块槽位之后开始。
- **metabox 构建的根 nid 携带 metabox 标记**（最高位），根 inode 位于元数据盒容器内而不是块 0，因此“`RootNid * 32 >= 配置记录末偏移`”只对非 metabox 构建成立。

## 读回形态

- **平坦内联目录**（`datalayout = FLAT_INLINE`）是“平坦块 + 存放在 inode 记录旁的不完整块尾部”：完整块经 `u.i_blkaddr` 寻址，只有不足一块的尾部在记录旁（读取方把该部分报为 `EROFS_MAP_META`）。整份负载不足一块的目录没有完整块，`u.i_blkaddr` 保持 `EROFS_NULL_ADDR`，整份负载都是尾部。把多块目录读成“从记录旁线性读”会只读到尾部（例如 423 个项目录只读到 33 个），这不是目录写入错误。
- **partial reference**：`-C4096` 的 dest-size 压缩把 12288 B 明文压进一个 4096 B pcluster，只引用其前 8192 B 的 inode 写成 compressed-full、`i_blocks = 0`、head lcluster 的 `di_advise = 0x8001`（HEAD1 + `Z_EROFS_LI_PARTIAL_REF`），extent 为 `llen = 8192`、`plen = 4096`。读取时把 head 的 partial 位带到暂存帧，按算法走前缀解码（LZ4 部分解码、MicroLZMA 非精确长度、DEFLATE 前缀读流、ZSTD 目标填满）；完整帧解码路径保持严格语义。

## 编解码器参数

- **DEFLATE 等级 `-1`** 是默认等级，创建压缩器前经 `ErofsCompressionLevel.ResolveDeflateLevel` 解析，否则负值会直接落到编码器并抛参数越界。`level=0` 不是可构建取值。
- **`ErofsOptions.WindowBits` 不参与镜像**：它只做范围校验，配置记录里没有窗口字段。
- **Zstandard 默认字典**由块大小推导（`min(1 MiB, 8 × pcluster)`），默认 4 KiB 块得到 32 KiB 字典，配置记录写 `windowlog - ZSTD_WINDOWLOG_ABSOLUTEMIN = 5`；`MaxPclusterSize == 0` 按块大小解析，否则会塌到 1 KiB 下限。

## 接入

本规划器是唯一布局引擎：`ErofsBuilder.Build`（路径、流与内部流三个重载）都只装配本规划器，请求超出其能力面（第二算法、裸 ishare、`TailPacking` 关闭且非 metabox 等）时以负状态拒绝并把状态转成异常。索引形态与 advise 位由本规划器按布局推导。保留式重建与重建优化器同样走本规划器。

默认值：`VolumeName` 默认空串、`XattrNameFilter` 默认 `true`。装配顺序：超级块预留 → 设备表预留 → 整树收集 → 共享 xattr 普查/前缀表/两段字节区 → 目录树写出 → packed inode 刷出 → 设备表写出与缓冲刷出 → 最后写超级块（校验和覆盖块 0 的最终内容）。

选项映射：

| 选项 | 语义 |
| --- | --- |
| `BlockSize` | 512–4096 |
| `Compress` / `Algorithm` / `CompressionLevel` | lz4 / lz4hc / deflate / lzma / zstd 与其等级 |
| `Lz4HighCompression` | lz4hc 与 lz4 的选择 |
| `DictionarySize` / `WindowBits` | 字典大小；窗口位不参与记录 |
| `MaxPclusterSize` / `PackedPclusterSize` | 普通/ packed inode 的 pcluster 大小 |
| `CompressedTailPacking` | 尾内联 |
| `CompressHints` | 逐文件压缩提示（首条命中、`0` 跳过压缩、pcluster 上限提升；算法下标只接受已配置算法） |
| `UseLegacyCompressionIndexes` | 旧式完整索引行 |
| `Use48BitLayout` | 48 位布局 |
| `MaxCompressedExtentSize` | 解压 extent 上限（负值强制非对齐） |
| `Fragments` / `AllFilesAsFragments` | packed inode 承载尾部 |
| `Dedup` 或 `DedupeMode=Pcluster` | 编码后 pcluster 去重 |
| `CompressDirectories` | 目录压缩（同时置 grouped_dirdata） |
| `Metabox` / `MetaboxPclusterSize` / `MetaboxAlgorithm` | 元数据盒 |
| `Metazone` / `DirectoryDataInMetazone` | 元数据区 |
| `ChunkSize` / `BlobDeviceIds` / `BlobDevicePath` / `ChunkIndexKind` | chunk 寻址与外部 blob 设备 |
| `Uuid` / `VolumeName` / `BuildTime` / `BuildTimeNanoseconds` | 超级块身份与时间 |
| `AllRoot` / `ForceUid` / `ForceGid` / `UidOffset` / `GidOffset` | 身份覆盖 |
| `XattrNameFilter` / `InlineXattrTolerance` / `DisableExtendedAttributes` | xattr 处理 |
| `XattrNamePrefixes` / `IshareXattrPrefix` | 长名称前缀与 inode 指纹前缀 |
| `ExcludePaths` / `ExcludeRegexes` | 排除规则 |
| `FsConfigPath` / `FileContextsPath` / `FileXattrs` | 属性覆盖表 |
| `InodeFormat` | 强制紧凑/扩展 inode |
| `TailPacking` | 关闭内联尾不被支持，`false` 被拒绝 |
| `SourceEntries` / `SourceHostPaths` | 解包清单（跨平台重打包的权威来源，见下） |

**源清单（`SourceEntries`）**：保留式重建的解包目录只保证宿主保存了文件名与文件数据；条目类型、符号链接目标、设备号 `rdev`、uid/gid/mode、时间戳、硬链接归组与 xattr 都在解包元数据的 JSON 清单里。规划器把清单视为每个条目的权威：`Kind`/`Mode` 决定 inode 类型，`SymlinkTarget` 直接给出目标（不读宿主 `LinkTarget`），`Rdev` 写设备号，`MtimeSeconds/Nanoseconds` 作为 `st_mtime` 进入 `ApplyTimestampPolicy`（清单先于策略），`HardlinkGroup` 是唯一身份（不看宿主 `(dev,ino)`）。`CollectChildren` 还要把“清单有、宿主没有”的条目按名字序并入（目录→空目录，设备/FIFO/socket/链接→按清单写出，常规文件缺内容→拒绝）。宿主占位文件（链接的文本、设备的空文件）内容一律丢弃。`SourceHostPaths` 处理解包时被重命名的宿主路径。

特性位的来源：

- `INCOMPAT_LZ4_0PADDING`（0x1）只在配置了编解码器时置起；无压缩构建的 incompat 里永远没有 0x1，与 fragments/前缀/布局无关。
- `INCOMPAT_FRAGMENTS`（0x20）只有两条路径：fragment 被提交（仅压缩路径），或长前缀表被承载进 packed 文件。两者都不成立则整条 incompat 为 0x00 且不创建 packed inode。
- `INCOMPAT_XATTR_PREFIXES`（0x40）在登记任何名称前缀时置起，packed / metabox / plain 三种承载都置。
- `INCOMPAT_CHUNKED_FILE`（0x4）只由 `ChunkSize` 置起；无压缩时的 dedupe 会改用 chunk 式去重（chunk = 1 个文件系统块），但不置该位。

## 验证结果

`UotanStudio.Tests/Firmware/ErofsImageParityTests` 把基准镜像的 SHA-256 钉成常量、纯托管复跑。已验证的组合：

| 夹具 | 选项 | 结果 |
| --- | --- | --- |
| plain（8 文件 4 目录） | 无压缩 | 122880 B，一致 |
| plain | `-z lz4hc,level=9` | 20480 B，一致 |
| plain | `-z lz4hc,level=10/11/12` | 一致 |
| plain | `-z deflate,level=1` | 28672 B，一致 |
| plain | `-z lz4`（快速） | 20480 B，一致 |
| 丰富（硬链接、符号链接、三层嵌套、40 项目录） | 无压缩 / `-z lz4hc,9` | 118784 B / 20480 B，一致 |
| xattr（共享区、零长度值、二进制值、硬链接别名） | `FileXattrs` 注入与宿主扫描 | 8192 B，一致 |
| 大文件（9 MB 文本 + 5 MB 随机） | 三算法 | 一致 |
| ≥16 MiB 分段（15/16MiB+4K/17/20/33 MiB） | 三算法 × fragments on/off（35 组） | 一致 |
| 索引/尾内联形态 | 旧式完整索引、ztailpacking | 一致 |
| 48-bit 布局 | `Use48BitLayout` | 122880 B，一致 |
| fragments / all-fragments / dedupe | 单项与组合 | 一致 |
| packed pcluster | 8192 B packed 簇 | 一致 |
| 长前缀表 + fragments | 三条前缀与补齐、`-b512`、空文件树（15 组） | 一致 |
| 压缩目录 | 含子目录与 12 KB 多块目录及叠加组合 | 一致 |
| 排除规则 | 路径与正则 | 一致 |
| 元数据覆盖 | `FsConfigPath` 改写 uid/gid/mode | 一致 |
| metabox / metazone | `-m`、`--MZ=i/id` 及大夹具 | 一致 |
| chunk-based / blob 设备 | `--chunksize`、`--blobdev`、48bit | 主镜像与 blob 都一致 |
| 块大小 | 512/1024/2048 × {plain, lz4hc, chunksize}（52 组） | 一致 |
| Zstandard（显式字典） | 及 `-C`/`-m`/48bit 组合 | 一致 |
| MicroLZMA | 默认与 `-C16384` | 结构、配置记录与解码一致；帧字节可不同 |

开发期对照脚本在主机 `%TEMP%`（夹具生成与 harness，不入库）。

## 边界

1. **压缩后端帧字节**：Zstandard 默认 32 KiB 窗口在高可压缩输入上帧更大，可能多占一块（fragments 下会改变 `packed_nid`）；MicroLZMA 帧字节与其它实现可不同。结构、块数、索引与解码内容一致。
2. **48-bit 自动升级**：extent 索引形态已验证，但装配层暂无 48-bit 自动升级入口。
3. **`--mkfs-time`（保留逐文件 mtime）**：Windows 上符号链接自身的 mtime 与 Linux `lstat` 语义不同，跨宿主对照需要夹具把该时间对齐。
4. **未初始化填充（48-bit 压缩）**：extent 形态映射头与首行之间的间隙在某些构建中是未初始化字节；规划器一律清零，其余结构、索引与解码内容相同。
5. **fragments / dedupe / 压缩目录**：均已实现。未覆盖：`-E fragdedupe=inode`（无可用差分基准，刻意不发布）、packed inode > 4 GiB 的 `fragmentoff` 完整形态、多设备。
6. **显式拒绝的未实现选项**（权威清单在 `ErofsPlannerImageBuilder.Build` 开头的守卫块）：多设备超过单个 blob 设备、`SecondaryAlgorithm`、裸 `IshareXattrs`、`Features != Auto`、`TailPacking = false` 且非 metabox、`MetaboxAlgorithm` 与 `Algorithm` 不同；以及非法组合（`DirectoryDataInMetazone` 而无 `Metazone`、`-m#` 非块对齐/超上限/有 `-z` 时大于 `-C`、chunk 非 2 的幂或小于块、blobdev 无 chunksize 或下标越界）。
7. **16 MiB 分段**：以 16 MiB 切片压缩，并覆盖 packed inode 自身的分段。
8. **已知不可读组合**：`-m ... --MZ=id` 且存在需要自有数据块的目录（>4 KiB）时产出会被截断，规划器在同一条件下返回 `FileSystemUnsupportedFeatureException`；小目录照常处理。

## 约定

- 尺寸、偏移与顺序都以字节一致为准；任何“看起来等价”的改写都必须重新跑对照。
- 临时镜像与夹具一律放主机 `%TEMP%`。