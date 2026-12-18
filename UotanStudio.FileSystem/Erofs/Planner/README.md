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
| 装配与过滤 | `ErofsPlannerImageBuilder.cs`、`ErofsPlannerImageSink.cs`、`ErofsPlannerContracts.cs`、`ErofsInclusions.cs`、`ErofsPlannerTreeFilters.cs` |

## 已知布局细节

- **metabox 构建的超级块槽位是 144 字节**（128 + 一个 16 字节扩展槽），压缩配置记录紧跟超级块槽位之后开始。
- **metabox 构建的根 nid 携带 metabox 标记**（最高位），根 inode 位于元数据盒容器内而不是块 0，因此“`RootNid * 32 >= 配置记录末偏移`”只对非 metabox 构建成立。
- **压缩配置记录按算法位升序写出**（LZ4、MicroLZMA、DEFLATE、Zstandard），读取方按同一顺序消费。

## 读回形态

- **平坦内联目录**（`datalayout = FLAT_INLINE`）是“平坦块 + 存放在 inode 记录旁的不完整块尾部”：完整块经 `u.i_blkaddr` 寻址，只有不足一块的尾部在记录旁（读取方把该部分报为 `EROFS_MAP_META`）。整份负载不足一块的目录没有完整块，`u.i_blkaddr` 保持 `EROFS_NULL_ADDR`，整份负载都是尾部。
- **partial reference**：4096 字节 pcluster 上限下的 dest-size 压缩把 12288 B 明文压进一个 4096 B pcluster，只引用其前 8192 B 的 inode 写成 compressed-full、`i_blocks = 0`、head lcluster 的 `di_advise = 0x8001`（HEAD1 + `Z_EROFS_LI_PARTIAL_REF`），extent 为 `llen = 8192`、`plen = 4096`。读取时把 head 的 partial 位带到暂存帧，按算法走前缀解码（LZ4 部分解码、MicroLZMA 非精确长度、DEFLATE 前缀读流、ZSTD 目标填满）；完整帧解码路径保持严格语义。

## 编解码器参数

- **DEFLATE 等级 `-1`** 是默认等级，创建压缩器前经 `ErofsCompressionLevel.ResolveDeflateLevel` 解析；`level=0` 不是可构建取值。
- **`ErofsOptions.WindowBits` 不参与镜像**：它只做范围校验，配置记录里没有窗口字段。
- **Zstandard 默认字典**由块大小推导（`min(1 MiB, 8 × pcluster)`），默认 4 KiB 块得到 32 KiB 字典，配置记录写 `windowlog - ZSTD_WINDOWLOG_ABSOLUTEMIN = 5`；`MaxPclusterSize == 0` 按块大小解析。
- **第二算法**：`SecondaryAlgorithm` 非空时为镜像写出两套压缩配置记录与两个算法位，并置起 `compr_head2`；每个压缩 extent 在两种编解码器之间按“覆盖输入更多、平局取更小帧”的规则选择，次算法行写成 `HEAD2`。行内尾部、packed inode 与 metabox 容器始终用主算法。第二算法与 `Dedup`/`DedupeMode=Pcluster` 互斥，也不跨文件复用编码帧；同一文件的所有 extent 都落在同一设备的 blob 上。

## 接入

本规划器是唯一布局引擎：`ErofsBuilder.Build`（目录路径/流）与 `ErofsBuilder.BuildFromTar`（tar 路径/流）都只装配本规划器，`ErofsBuilder.BuildIncremental` 把现有镜像展开为目录树与清单、叠加目录覆盖后同样经本规划器重建；请求超出其能力面时以负状态拒绝并把状态转成异常。索引形态与 advise 位由本规划器按布局推导。保留式重建与重建优化器同样走本规划器。

默认值：`VolumeName` 默认空串、`XattrNameFilter` 默认 `true`、`InlineData` 默认 `true`、`FragmentDedupeMode` 默认 `Full`。装配顺序：超级块预留 → 设备表预留 → 整树收集 → 包含/覆盖过滤 → 共享 xattr 普查/前缀表/两段字节区 → 目录树写出 → chunk/packed inode 刷出 → 设备表写出与缓冲刷出 → 最后写超级块（校验和覆盖块 0 的最终内容）。

选项映射：

| 选项 | 语义 |
| --- | --- |
| `BlockSize` | 512–4096 |
| `Compress` / `Algorithm` / `CompressionLevel` | lz4 / lz4hc / deflate / lzma / zstd 与其等级 |
| `Lz4HighCompression` | lz4hc 与 lz4 的选择 |
| `SecondaryAlgorithm` / `SecondaryCompressionLevel` / `SecondaryLz4HighCompression` / `SecondaryDictionarySize` / `SecondaryWindowBits` | 第二磁盘算法、其上界校验与 HEAD2 索引 |
| `DictionarySize` / `WindowBits` | 字典大小；窗口位不参与记录 |
| `MaxPclusterSize` / `PackedPclusterSize` | 普通/ packed inode 的 pcluster 大小 |
| `CompressedTailPacking` | 尾内联 |
| `CompressHints` | 逐文件压缩提示（首条命中、`0` 跳过压缩、pcluster 上限提升；算法下标只接受已配置算法） |
| `UseLegacyCompressionIndexes` | 完整 8 字节索引行 |
| `Use48BitLayout` | 48 位布局；源负载超过 32 位块地址空间时自动提升 |
| `MaxCompressedExtentSize` | 解压 extent 上限（负值强制非对齐） |
| `Fragments` / `AllFilesAsFragments` | packed inode 承载尾部 |
| `FragmentDedupeMode` | fragment 负载复用：`Full`（默认）或 `Off`；`Inode` 被拒绝 |
| `Dedup` 或 `DedupeMode=Pcluster` | 编码后 pcluster 去重（`WholeFile` 与 `Pcluster` 当前都进入该阶段，且不适用于第二算法） |
| `CompressDirectories` | 目录压缩（同时置 grouped_dirdata） |
| `Metabox` / `MetaboxPclusterSize` / `MetaboxAlgorithm` | 元数据盒 |
| `Metazone` / `DirectoryDataInMetazone` | 元数据区 |
| `ChunkSize` / `BlobDeviceIds` / `BlobDevicePath` / `BlobDevicePaths` / `ChunkIndexKind` | chunk 寻址与外部 blob 设备；多设备时 `BlobDevicePaths` 与 `BlobDeviceIds` 逐项对齐 |
| `Uuid` / `VolumeName` / `BuildTime` / `BuildTimeNanoseconds` | 超级块身份与时间 |
| `AllRoot` / `HardDereference` / `ForceUid` / `ForceGid` / `UidOffset` / `GidOffset` | 身份覆盖与硬链接解引用 |
| `XattrNameFilter` / `InlineXattrTolerance` / `DisableExtendedAttributes` | xattr 处理 |
| `XattrNamePrefixes` / `IshareXattrPrefix` | 长名称前缀与 inode 指纹前缀 |
| `ExcludePaths` / `ExcludeRegexes` / `IncludePaths` / `IncludeRegexes` | 排除规则与白名单（排除先于包含；包含保留祖先目录） |
| `FsConfigPath` / `FileContextsPath` / `FileXattrs` / `MountPoint` | 属性覆盖表与 SELinux 查找前缀 |
| `InlineData` | 常规文件不足一块的尾部是否内联（`false` 时写独立数据块） |
| `DataUnit` / `FileSystemAlignBlocks` | 数据块地址对齐块倍数 / 主设备块数对齐块倍数（向上取 2 的幂） |
| `StripOverlayMetadata` / `AufsWhiteouts` | 剥离 whiteout 与 overlay 属性 / 解释 `.wh.` 与 `.wh..wh..opq` 名称 |
| `InodeFormat` | 强制紧凑/扩展 inode |
| `TailPacking` | 关闭内联尾不被支持，`false` 被拒绝（`InlineData=false` 是独立开关） |
| `SourceEntries` / `SourceHostPaths` | 解包清单（跨平台重打包的权威来源，见下） |

**源清单（`SourceEntries`）**：解包目录只保证宿主保存了文件名与文件数据；条目类型、符号链接目标、设备号 `rdev`、uid/gid/mode、时间戳、硬链接归组与 xattr 都在解包元数据的 JSON 清单里。规划器把清单视为每个条目的权威：`Kind`/`Mode` 决定 inode 类型，`SymlinkTarget` 直接给出目标（不读宿主 `LinkTarget`），`Rdev` 写设备号，`MtimeSeconds/Nanoseconds` 作为 `st_mtime` 进入 `ApplyTimestampPolicy`（清单先于策略），`HardlinkGroup` 是唯一身份（不看宿主 `(dev,ino)`；`HardDereference` 开启时不合并）。`CollectChildren` 还要把“清单有、宿主没有”的条目按名字序并入（目录→空目录，设备/FIFO/socket/链接→按清单写出，常规文件缺内容→拒绝）。宿主占位文件（链接的文本、设备的空文件）内容一律丢弃。`SourceHostPaths` 处理解包时被重命名的宿主路径。

**归档源（`BuildFromTar`）**：从流或文件读取 ustar/PAX/长名称头部 tar，并透明解码 gzip、Zstandard、XZ、bzip2 与 LZ4 帧压缩容器（经共享压缩门面，解码字节有上限）；常规文件正文流式落盘，清单由归档头与 PAX 扩展属性生成。支持 PAX `path`/`linkpath`/`size`/`uid`/`gid`/`mtime`（含纳秒）、`SCHILY.xattr.*` 与 `LIBARCHIVE.xattr.*`（键 URL 解码、值 base64）、长名称/长链接扩展头、硬链接、符号链接、字符/块设备、FIFO、目录与卷标头。缺少父目录条目时补默认目录（045755、root 属主、时间 0）；硬链接在 `HardDereference` 下变成独立文件。`AufsWhiteouts` 把 `.wh.<name>` 作为该名称的 whiteout、把 `.wh..wh..opq` 作为父目录的 `trusted.overlay.opaque=y`。稀疏条目、未知条目类型、非法校验和、绝对/越界路径、超过条目/路径/元数据/解码大小上限的归档被拒绝。

**增量重建（`BuildIncremental`）**：要求现存单设备 EROFS 镜像与覆盖目录。规划器先完整展开镜像树并把每个条目的元数据记入清单，再叠加覆盖目录：同名目录合并（覆盖条目以宿主扫描元数据发布，除非目录标记 opaque）、常规文件替换并重新扫描内容与时间、符号链接按清单写成、`.wh.<name>` 删除基础条目（未剥离 overlay 元数据时发布 whiteout 字符设备）、`.wh..wh..opq` 删除目录下基础后代并写入 opaque 属性。未变条目保留其记录的类型/属主/权限/时间/目标/设备号/硬链接与 xattr；新镜像完整构建后在原路径原子替换，不追加、不复用旧镜像块，也不支持尾部追加语义。镜像声明额外设备或 `ErofsOptions.SourceEntries`/`SourceHostPaths` 已设置时拒绝。

**overlay 元数据**：设备号为零的字符设备是 whiteout 条目。未剥离时，承载 whiteout 的目录写入空的 `trusted.overlay.origin` 属性；`StripOverlayMetadata` 开启时移除所有 whiteout 条目与 `trusted.overlay.opaque`、`trusted.overlay.origin`、`trusted.overlay.impure` 属性且不写 origin。

**多 blob 设备**：`BlobDeviceIds` 可列出多个已声明设备（1..`ExtraDeviceCount`），`BlobDevicePaths` 给出逐项对齐的输出路径（单个设备也可用 `BlobDevicePath` 或单元素列表）。每个常规文件的全部 chunk 放在同一设备上，文件按遍历顺序轮换设备；chunk 索引记录该设备号与设备内首块，每个设备的最终块数写回设备表。缺少路径、路径重复、下标越界或未声明设备时拒绝。

特性位的来源：

- `INCOMPAT_LZ4_0PADDING`（0x1）只在配置了编解码器时置起；无压缩构建的 incompat 里永远没有 0x1。
- `INCOMPAT_COMPR_CFGS` / `INCOMPAT_BIG_PCLUSTER`（0x2）在存在非 LZ4 编解码器或跨块 pcluster 时置起。
- `INCOMPAT_COMPR_HEAD2`（0x8）在声明 `SecondaryAlgorithm` 时置起。
- `INCOMPAT_FRAGMENTS`（0x20）只有两条路径：fragment 被提交（仅压缩路径），或长前缀表被承载进 packed 文件。两者都不成立则整条 incompat 为 0x00 且不创建 packed inode。
- `INCOMPAT_XATTR_PREFIXES`（0x40）在登记任何名称前缀时置起，packed / metabox / plain 三种承载都置。
- `INCOMPAT_CHUNKED_FILE`（0x4）只由 `ChunkSize` 置起；无压缩时的 dedupe 会改用 chunk 式去重（chunk = 1 个文件系统块），但不置该位。
- `INCOMPAT_48BIT`（0x80）由 `Use48BitLayout`、源负载超过 32 位块地址空间时的自动提升、元数据盒根或显式布局需求置起。

## SELinux

- 显式设置 `FileContextsPath` 时由共享引擎 `UotanStudio.FileSystem.Metadata.SelinuxFileContexts` 执行查找，支持精确/正则规则、类型前缀、`<<none>>` 排除、精确优先于正则、后匹配覆盖、文本与编译二进制规则；文件缺失或格式错误使构建失败且不发布输出。
- 查找键：`MountPoint` 为 `null` 时是 `"/" + 镜像相对路径`（根为 `/`）；设置时是 `"/" + mount_point + "/" + 相对路径`，挂载点先剥离一个尾随 `/`，连续 `/` 折叠、尾随 `/` 去掉。查找 mode 取 inode 完整 POSIX 模式。
- 命中时写 `security.selinux`，值为标签的 UTF-8 字节且不带终止 NUL；未命中或 `<<none>>` 不写标签且丢弃源已有的 `security.selinux`，其余 xattr 保留；合并后的属性表按键后值字节序排序。
- 未设置 `FileContextsPath` 时不写 SELinux 标签，源已有标签经清单/`FileXattrs` 原字节保留；内部 `FileContexts` 表仅作无引擎时的精确路径回退且不替换已有标签。`MountPoint` 同时装饰 canned `fs_config` 查找键。
- 未做原生挂载侧 SELinux 读取验证；只有单个 `FileContextsPath`；非 ASCII 路径与上下文由共享引擎单测覆盖。

## 验证结果

`UotanStudio.Tests/Firmware/ErofsImageParityTests` 把基准镜像的 SHA-256 钉成常量、纯托管复跑，28 条用例覆盖无压缩、各编解码器与等级、索引形态、48-bit、fragments/all-fragments/dedupe、packed pcluster、目录压缩、xattr 前缀、压缩提示、时间策略、硬链接/符号链接、xattr、块大小与确定性复跑，全部通过。

新增构建测试：`ErofsBuildTarTests`（tar 源元数据/长路径/硬链接/设备/往返/非可寻址流/确定性/Aufs whiteout/拒绝）、`ErofsBuildIncrementalTests`（增量合并/替换/删除/opaque/元数据保留/确定性/whiteout 发布/输入拒绝）、`ErofsBuildOptionsTests`（硬链接解引用、内联数据开关、数据单元与设备对齐、包含白名单、fragment 去重模式、overlay 属性保留与剥离、第二算法索引与配置、多 blob 设备、packed inode > 4 GiB 的完整 fragmentoff 索引形态、48-bit 阈值）。

## 边界

1. **压缩后端帧字节**：Zstandard 默认窗口在高可压缩输入上帧可能更大（fragments 下会改变 `packed_nid`）；MicroLZMA 帧字节可不同。结构、块数、索引与解码内容一致。
2. **48-bit 自动升级**：仅当源常规文件字节总量单独达到 32 位块地址空间上限时在分配前自动提升；其余情况需显式 `Use48BitLayout` 或由布局需求触发。该阈值路径用单元测试验证算术边界，未构造 16 TiB 源镜像做端到端构建。
3. **逐文件 mtime 保留**：不同宿主对符号链接自身的 mtime 语义不同，跨宿主对照需要夹具把该时间对齐。
4. **未初始化填充（48-bit 压缩）**：extent 形态映射头与首行之间的间隙一律清零。
5. **fragments / dedupe / 压缩目录**：均已实现；`FragmentDedupeMode` 的 `Inode` 明确拒绝。packed inode > 4 GiB 的完整 `fragmentoff` 索引形态由单元测试钉住（索引行高 32 位、映射头低 32 位与完整行形态）。
6. **显式拒绝的未实现选项**（权威清单在 `ErofsPlannerImageBuilder.Build` 开头的守卫块）：裸 `IshareXattrs`、`FeatureDedupeMode.Inode`、`SecondaryAlgorithm` 等于主算法/无压缩/搭配 `Dedup` 或 `DedupeMode=Pcluster`、`TailPacking = false` 且非 metabox、`MetaboxAlgorithm` 与 `Algorithm` 不同、多 blob 缺路径或重复路径；以及非法组合（`DirectoryDataInMetazone` 而无 `Metazone`、`MetaboxPclusterSize` 非块对齐/超上限/有 `Compress` 时大于 `MaxPclusterSize`、chunk 非 2 的幂或小于块、blob 设备无 `ChunkSize` 或下标越界）。
7. **16 MiB 分段**：以 16 MiB 切片压缩，并覆盖 packed inode 自身的分段。
8. **已知不可读组合**：同时启用 metabox 与 `Metazone`/`DirectoryDataInMetazone` 且存在需要自有数据块的目录（>4 KiB）时产出会被截断，规划器在同一条件下返回 `FileSystemUnsupportedFeatureException`；小目录照常处理。
9. **源能力边界**：tar 源接受未压缩归档与 gzip/Zstandard/XZ/bzip2/LZ4 帧压缩容器；S3/OCI 拉取不在本库依赖面内（本库不引用网络层），调用方取得归档字节后可作为流交给 `BuildFromTar`，OCI 层 tar 与其压缩封装均可直接消费。增量重建要求单设备源镜像；多设备镜像可整体构建但尚未支持增量覆盖。

## 约定

- 尺寸、偏移与顺序都以字节一致为准；任何“看起来等价”的改写都必须重新跑对照。
- 临时镜像与夹具一律放主机 `%TEMP%`。
