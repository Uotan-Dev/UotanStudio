# F2FS 规划器

本目录实现 F2FS 镜像的格式化、目录树装载与后处理规划：按 F2FS 磁盘布局写入超级块、SIT/NAT、checkpoint、目录项、inode、quota 与扩展属性，支持 Android 配置档与标准配置档、特性位、簇压缩、大小写折叠目录以及权限/时间戳/硬链接/XAttr 的完整传递。

## 分层

| 层 | 文件 |
| --- | --- |
| 常量、特性与编码 | `F2fsPlannerConstants.cs`、`F2fsPlannerFeatures.cs`、`F2fsPlannerEncoding.cs` |
| 配置与布局 | `F2fsPlannerConfiguration.cs`、`F2fsPlannerLayout.cs`、`F2fsPlannerLabel.cs` |
| 块设备与校验和 | `F2fsPlannerBlockDevice.cs`、`F2fsPlannerChecksum.cs` |
| 元数据编码 | `F2fsPlannerSuperblockCodec.cs`、`F2fsPlannerSummaryCodec.cs`、`F2fsPlannerSitNatCodec.cs` |
| inode/目录/quota | `F2fsPlannerInodeCodec.cs`、`F2fsPlannerDentryCodec.cs`、`F2fsPlannerQuotaCodec.cs` |
| 共享写入状态 | `F2fsPlannerMetadataWriter.cs` |
| 格式化 | `F2fsMkfsPlanner.cs` |
| 编排（格式化 + 目录树装载） | `F2fsPlannerImageBuilder.cs` |
| 目录树/节点/状态 | `F2fsSloadPlanner.cs`、`F2fsSloadManifest.cs`、`F2fsSloadTree.cs`、`F2fsSloadNodes.cs`、`F2fsSloadState.cs` |
| 分配与落盘 | `F2fsSloadCompression.cs`、`F2fsSloadCheckpoint.cs` |
| Android 属性表 | `F2fsSloadFsConfig.cs` |
| 后处理校验/修复 | `F2fsSloadFsck.cs`、`F2fsSloadQuota.cs` |
| 宿主元数据读取 | `F2fsPlannerHostInfo.cs` |
| 扩展属性名称映射 | `F2fsPlannerXattrs.cs` |
| 大小写折叠与哈希 | `F2fsPlannerCasefold.cs`、`F2fsPlannerCasefoldData.cs` |

## 入口

```csharp
// 格式化
F2fsPlannerLayout Format(string path, F2fsPlannerConfiguration configuration);
F2fsPlannerLayout Format(Stream stream, F2fsPlannerConfiguration configuration);
F2fsPlannerLayout Format(Stream stream, F2fsPlannerConfiguration configuration, out F2fsPlannerBlockDevice device);
F2fsPlannerLayout Format(F2fsPlannerBlockDevice device, F2fsPlannerConfiguration configuration);
F2fsPlannerLayout F2fsPlannerGeometry.Prepare(F2fsPlannerConfiguration configuration);

// 目录树装载（在已格式化的镜像上）
F2fsSloadResult F2fsSloadPlanner.Run(F2fsPlannerBlockDevice device, F2fsSloadManifest manifest, F2fsSloadOptions? options = null);
F2fsSloadResult F2fsSloadPlanner.Run(Stream stream, F2fsSloadManifest manifest, F2fsSloadOptions? options = null, long baseOffset = 0);
F2fsSloadResult F2fsSloadPlanner.Run(string imagePath, F2fsSloadManifest manifest, F2fsSloadOptions? options = null);
```

- `Format(Stream, ...)` 以进入时 Position 为镜像基址；镜像区域 `[base, base + ImageBytes)` 必须在格式化前为零，`base != 0` 且已有内容时会先清零镜像区；返回时流回到镜像基址。
- `F2fsPlannerBlockDevice` 提供 `ReadBlock/WriteBlock/FillBlocks`（4096 字节块，支持 `baseOffset`）。
 - 目录树装载完成树构建后自动执行后处理校验/修复阶段。

## 配置项（`F2fsPlannerConfiguration`）

| 属性 | 默认 | 语义 |
| --- | --- | --- |
| `DeviceSizeBytes` | 必填 | 镜像/设备字节数，`total_sectors = size / 512` |
| `WantedTotalSectors` | `null` | 可选显式扇区数，仅小于设备扇区数时生效 |
| `WithAndroid` | `false` | Android 镜像行为：热扩展仅 `db`（`hot_ext_count=1`）、跳过未引用 dnode 清理、`version/init_version` 由配置注入 |
| `AndroidDefaults` | `false` | Android 配置档默认值：features `0x499`、quota 位 `USR|GRP|PRJ`、禁用 NAT bits、root 0:0；与 `ReadOnly` 叠加时提前返回（只保留显式 features，不推导 quota 位、不追加 encrypt/verity/quota_ino） |
| `CasefoldDefaults` / `ProjectIdDefaults` | `false` | casefold 与 project-quota 的构建默认特性 |
| `VolumeLabel` | `""` | 卷标，UTF-8 解码为 UTF-16LE 写入 `volume_name`（最多 512 字节） |
| `Uuid` | `null` | `null` 生成随机 UUID；非空按规范 UUID 字节写入 |
| `FixedTime` | `null` | Unix 秒固定时间；`null` 用当前 UTC 时间；写入 root/quota/lost+found inode 时间戳 |
| `FakeSeed` | `false` | 为真时 checkpoint 版本固定为 `0x7a21c57f` |
| `RootUid`/`RootGid` | `0` | 根/配额/lost+found inode 属主；Android 配置档强制 0:0 |
| `Features` | `None` | 超级块特性位；`F2fsPlannerFeatures.Parse("encrypt,extra_attr,ro,...")` |
| `Encoding`/`EncodingFlags` | `0`/`0` | 文件名编码与标志；`F2fsPlannerEncoding.Parse("utf8[:strict,nostrict]")`；仅 casefold 开启时写入 |
| `OverprovisionPercent` | `0` | 过量配置百分比；0 表示自动计算 |
| `LargeNatBitmap` | `false` | 启用扩展节点位图布局 |
| `Trimmed` | `true` | checkpoint 是否声明 `CP_TRIMMED_FLAG` |
| `Version` | `""` | 原样写入 `version` 与 `init_version`（256 零填充），不读取宿主环境 |
| `ColdExtensions`/`HotExtensions` | `null` | 追加到默认冷/热扩展名列表；名称 1..7 UTF-8 字节、忽略重复、合计最多 64 项 |

### 支持的超级块特性

`encrypt`、`extra_attr`、`project_quota`、`inode_checksum`、`flexible_inline_xattr`、`quota`、`inode_crtime`、`lost_found`、`verity`、`sb_checksum`、`casefold`、`compression`、`ro`。

联动与前置条件：`project_quota` 自动追加 `quota` 且 quota 位为 USR|GRP|PRJ；仅 `quota` 时 quota 位为 USR|GRP；`project_quota`、`inode_checksum`、`flexible_inline_xattr`、`inode_crtime`、`compression` 缺少 `extra_attr` 时抛出 `InvalidOperationException`；`ReadOnly` 提前返回（见上表）。

### 明确拒绝的选项

- 多设备、设备别名、`zoned`/`blkzoned`、`atomic_write` 特性位：抛出 `FileSystemUnsupportedFeatureException`。
- 非 4096 块大小、`segs_per_sec != 1`、`secs_per_zone != 1`、自定义 `blks_per_seg`。
 - 稀疏输出、write hint。
 - 未知的特性名称。

## 布局与元数据要点

- 几何固定：4096 块、512 扇区、512 块/段、1 段/section、1 section/zone；`zone_align_start_offset = 2 MiB`、`segment0_blkaddr = 512`；`major_ver=1`、`minor_ver=16`。
 - 超级块：默认扩展名列表 36 个媒体扩展；Android 镜像热扩展仅 `db`，标准配置档热扩展为 `db`、`vmdk`、`vdi`、`qcow2`；追加扩展名时去重。
- 分配顺序：root dentry（HOT_DATA 0）→ root inode（HOT_NODE 0）；每个 quota 类型先 HOT_NODE 再 HOT_DATA 两块；lost+found 先 HOT_NODE 再 HOT_DATA。
- RO 布局：`zone_align_start_offset=8192`、`ssa_blkaddr=0`、`overprovision/reserved=0`、curseg HOT_DATA/WARM/COLD=0、HOT_NODE=`total_zones-1`、SIT journal entry0=RO_HOT_DATA/entry1=RO_HOT_NODE（`n_sits=2`）、checkpoint `overprovision_segment_count=6`、`user_block_count=(usable-6)*512`、`free=usable-2`、跳过 trim/discard。
- checkpoint：flags 保留 TRIMMED/ORPHAN/DISABLED/LARGE_NAT_BITMAP，不保留 COMPACT_SUM，置 NAT_BITS；目录树装载在非 RO 下重写 pack1（flags 0x181）且 pack2 保持格式化布局，后处理修复会重写 pack2（含 `CP_NOCRC_RECOVERY_FLAG=0x200`）。
- 扩展属性：支持 `security.*`、`user.*`、`trusted.*`、`lustre.*`、`encryption.*`、`system.posix_acl_access`、`system.posix_acl_default` 与 `f2fs.indexN.*`；内联区或外部 xattr 节点承载，超出容量抛出 `FileSystemUnsupportedFeatureException` 而不是丢弃数据。
- 时间戳：精确到纳秒（`i_*_nsec` 字段）；`inode_crtime` 开启时写入创建时间与纳秒；固定构建时间会把秒/纳秒统一为构建时间且纳秒清零。
- 硬链接：按宿主身份（设备号+inode/文件索引）或保留编辑计划的硬链接标识归并，共享 inode 并累加链接数。
- 大小写折叠：目录可携带 casefold 标志；目录项哈希先做 Unicode 12.1 NFD、去除默认可忽略码点与完整大小写折叠，再计算 F2FS 名称哈希；非法 UTF-8 回退原始名称哈希；同一目录下折叠后冲突的名称会拒绝。
- 所有者/权限：32 位 uid/gid 完整写入；Android 配置档由 `fs_config` 默认表或 canned 表决定，标准配置档取源树、保留元数据或显式覆盖。

## 目录树装载规划器

 - `F2fsSloadOptions`：`Compression`、`WithAndroid`、`MountPoint`（默认 `/`，系统镜像 `/system`）、`KernelVersion`、`FsConfig`、`FileContexts`（共享 file-contexts 查找引擎）、`RootSelinuxLabel`、`RootXattrs`、`SparseMode`（显式拒绝）、`QuotaRebuildTime/QuotaRebuildUid/QuotaRebuildGid`、`CancellationToken`。
- 清单：`F2fsSloadManifest { RootChildren, FixedTime, FsConfig }`；`F2fsSloadEntry` 携带 `Name/Kind/Mode/Uid/Gid/Mtime/MtimeNanoseconds/Atime/Ctime/BirthTime/Content/SourcePath/SymlinkTarget/HardlinkKey/Capabilities/SelinuxLabel/Xattrs/Casefold/Children`。`FromDirectory(root, F2fsSloadMetadataOptions)` 按 UTF-8 字节序排序、跳过 `RepackMetadata.IsMetadataFile`/`ExcludedPaths`、校验名称、读取宿主时间/扩展属性/硬链接，默认 uid/gid=0。
- 压缩：`F2fsSloadCompressionOptions` 支持 `Lz4`（算法 id 1）、`Lzo`（id 0）、`Zstd`（id 2）；`LogClusterSize` 2..8（默认 2）、`MinBlocks` 1..cluster-1（默认 1）、`ReadOnly`（标记压缩块已释放：无填充块、无额外块计数）、`IncludeExtensions`/`ExcludeExtensions`（取路径最后一个点之后的文本，大小写敏感、互斥）；每个簇若压缩后不能至少节省 `MinBlocks` 块则回退为未压缩存储；内联文件不压缩。
- Android `fs_config`：`F2fsSloadFsConfig.cs` 内置默认表按首次命中解析目录/文件属性并支持逻辑分区别名；提供 canned 表时未列路径明确报错；`capabilities=` 只解析保留，`security.capability` 仅在显式 XAttr 中写入。
- SELinux：`FileContexts` 使用共享 `SelinuxFileContexts` 引擎（文本/编译表、正则、类型前缀、精确规则优先、后匹配覆盖、多路径后加载优先）；未列出路径在提供引擎时使运行失败；逐条目 `Xattrs["security.selinux"]` 或 `SelinuxLabel` 直接标签优先于引擎查找；根标签由 `RootXattrs["security.selinux"]`、`RootSelinuxLabel` 或引擎根查找决定。
- SELinux 字节固定期望：`selinux-system`（只读、挂载点 `/system`、canned `fs_config`、多 `file_contexts` 规则）`35bfe8d0cfba4f6b55c80e77d0e829285543021999ada0dae01889c912992d31`；`selinux-data`（数据镜像、canned `fs_config`、单 `file_contexts`）`f1dc1bcecc795b42cddaffb8725012bcd7b08b5bd72c2139adc6e731fe07d571`；`F2fsSelinuxTests` 断言这两组哈希，覆盖正则、类型前缀与多文件后匹配优先。
- 后处理校验/修复：镜像含 quota inode 时统计 measured quota、对比 v2 quota 文件并按需重建（`QuotaRebuildTime/Uid/Gid` 控制确定性），随后重写 SIT、重复/修复 checkpoint。
- 特殊文件（FIFO/设备/套接字）被跳过；`Kind=Special` 可显式表示。

## 公共选项 `F2fsOptions` 与 `F2fsBuilder`

| 属性 | 默认 | 说明 |
| --- | --- | --- |
| `BlockSize` / `SegmentSize` | `4096` / `2 MiB` | 仅支持 4096 块与 512 块/段 |
| `Profile` | `Android` | `Android`、`AndroidNoDefaults`、`Standard` |
| `Features` | `None` | `F2fsFeature` 位或 `F2fsFeatures.Parse` |
| `VolumeName` / `Uuid` | `""` / `null` | 超级块卷标与 UUID |
| `ImageSizeBytes` | `null` | 精确容量；`null` 按内容自动定容，显式容量过小抛 `InvalidOperationException` |
| `BuildTime` | `null` | 固定构建时间；同时作为格式化与目录树装载的固定时间以及 quota 重建时间 |
| `KernelVersion` | `null` | 超级块 `version/init_version`（≤256 UTF-8 字节） |
| `EnableCompression` | `false` | 开启簇压缩并追加 `extra_attr,compression` 特性 |
| `CompressionAlgorithm` | `Lz4` | `Lz4`/`Lzo`/`Zstd` |
| `CompressionLogClusterSize` / `CompressionMinBlocks` | `2` / `1` | 簇大小与最小节省块数 |
| `CompressionReadOnly` | `false` | 压缩文件标记为已释放 |
| `CompressionIncludeExtensions` / `CompressionExcludeExtensions` | `null` | 压缩扩展名过滤（互斥） |
| `ReadOnly` | `false` | Android 只读系统镜像配置：追加 `ro,extra_attr,project_quota` |
| `MountPoint` | `"/"` | 装载阶段挂载点前缀 |
| `RootUid` / `RootGid` | `0` | 根属主；Android 配置档强制 0:0 |
| `Trimmed` / `FakeSeed` | `true` / `true` | checkpoint 裁剪标志与固定版本 |
| `OverprovisionPercent` / `LargeNatBitmap` | `0` / `false` | 过量配置与扩展节点位图 |
| `Encoding` | `null` | 如 `utf8`、`utf8:strict`；casefold 开启且未指定时默认 `utf8` |
| `CasefoldDirectories` | `null` | 镜像内相对目录路径列表，标记 casefold 并启用折叠哈希 |
| `ColdExtensions` / `HotExtensions` | `null` | 追加扩展名列表 |
| `FsConfigPath` | `null` | Android canned `fs_config` 文件 |
| `FileContextsPath` | `null` | 逗号分隔的 `file_contexts` 路径（最多 8 个） |
| `FileXattrs` | `null` | 按镜像相对路径（根为空串）的显式扩展属性覆盖表 |
| `CancellationToken` | `default` | 贯穿扫描、格式化、装载与发布 |

`F2fsBuilder` 的 `Build(path/stream)`、`BuildAsync` 与内部 `BuildWithProgress` 全部经 `F2fsPlannerImageBuilder` 执行；路径重载写入同目录临时文件并原子发布，流重载写临时暂存流后拷入并保留前缀。自动定容按清单估算 inode/数据/目录/dnode 块需求，并在容量不足时按 1.125× 向上对齐到 2 MiB 重试（最多 16 次）；进度按 `EnumeratePayloadSizes()` 在镜像构建完成后按常规文件累计上报。

### 源树扫描

- 普通目录：遍历宿主树（排除输出/临时全路径，跳过 `RepackMetadata.IsMetadataFile`），名称经 `FileSystemNameLimits.ValidateEntryName(name, "F2FS")`；读取宿主属主/权限/时间与纳秒/创建时间/扩展属性（Windows 与 Linux 读取宿主身份，Windows 无扩展属性）；符号链接目标 UTF-8 入库；硬链接按宿主身份归并；`CasefoldDirectories` 标记对应目录。
- 编辑/保留重建（`FileSystemEditPlan.Current != null`）：`plan.Includes` 过滤、`plan.Get` 取保留条目、`plan.ContentSource` 取内容；Mode/Uid/Gid/时间（含纳秒/crtime）/符号链接目标/硬链接标识/全部 XAttr 来自计划并覆盖宿主值；同时把扫描到的全部条目合成一份完整的 `FsConfig` 表（防止 Android 默认表覆盖保留属性）；根 XAttr 与根 SELinux 标签单独传递。
- 特殊文件按跳过处理；`F2fsOptions.FileXattrs` 对普通目录与保留重建都追加/覆盖属性；属性超出 inode 内联与外部节点容量时构建明确失败。

### 格式处理器 `F2fsFormatHandler` 打包键

`F2fsFormatHandler.CreatePackingOptions` 读取以下打包选项键（未设置时使用各配置项默认值）：

- 配置与身份：`F2fsProfile`、`F2fsFeatures`、`BlockSize`、`SegmentSize`、`VolumeName`、`Uuid`、`BuildTime`、`KernelVersion`、`ImageSizeBytes`/`AndroidImageSizeBytes`、`MountPoint`、`AndroidNativeProfile`、`ReadOnly`、`RootUid`、`RootGid`、`FakeSeed`、`Trimmed`、`OverprovisionPercent`、`LargeNatBitmap`、`F2fsEncoding`、`CasefoldDirectories`、`ColdExtensions`、`HotExtensions`。
- 压缩：`EnableCompression`、`CompressionAlgorithm`、`CompressionLogClusterSize`、`CompressionMinBlocks`、`CompressionReadOnly`、`CompressionIncludeExtensions`、`CompressionExcludeExtensions`。
- 属性：`FsConfigPath`、`FileContextsPath`；若目录带保留表（`metadata.json`），优先使用其中的 `FsConfig`/`FileContexts` 表并忽略路径键。
- 容器：`OutputSparseContainer` 先写临时原始镜像再原子转换为稀疏容器。

## 验证

```text
dotnet build UotanStudio.FileSystem/UotanStudio.FileSystem.csproj --nologo -c Debug
dotnet build UotanStudio.Tests/UotanStudio.Tests.csproj --nologo -c Debug
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter "FullyQualifiedName~F2fs" --minimum-expected-tests 1
```

测试位于 `UotanStudio.Tests/Firmware/F2fs*.cs`：规划器与构建字节一致性、时间戳/压缩/扩展属性/大小写折叠/选项与处理器键映射测试。

## 边界

- 非 4096 块大小、多设备、zoned、设备别名、sparse 输出与自定义段几何不支持并明确拒绝。
- 读取侧 `F2fsParser`/`F2fsXattrs`/`F2fsCompression` 不自动读取宿主扩展属性；Windows 宿主没有扩展属性来源，需通过 `FileXattrs` 或保留编辑计划传入。
- `fs_config` 的 `capabilities=` 仅解析保留，不自动生成 `security.capability` 属性；需要时用 `FileXattrs` 显式写入。
- 超大容量路径（`cp_payload > 0`、`nat_bits_blocks > 1`）按公式实现并做结构测试，未做超大规模镜像实测。
- 大小写折叠哈希使用 Unicode 12.1 NFD/完整大小写折叠规则；`strict` 标志写入超级块但不改变哈希回退策略。
- 压缩负载字节依赖托管编解码器输出；LZ4 与固定哈希用例一致，LZO/Zstd 以解码往返与结构一致性验证；LZO-RLE 仅支持读取解码，构建时明确拒绝。
- 保留重建按全局压缩选项重新压缩符合条件的文件，不逐文件重放源 inode 的压缩 flags 与压缩等级。
- 本目录只实现镜像构建与规划，不涉及设备或原生挂载验证。
