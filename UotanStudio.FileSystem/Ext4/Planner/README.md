# EXT4 构建与规划

`Ext4Builder.Build` 从宿主目录构建原始 EXT4 镜像，推荐写入流或目标路径；返回整幅镜像字节数组的重载标有 `Obsolete`。`Ext4FormatHandler` 将打包选项映射到同一规划器。路径写入通过目标同目录临时文件原子发布，暂存文件与最终输出必须位于源目录树之外。

## 1. 配置与特性

- `Ext4Options.Profile` 选择基线：
  - `System`（默认）：compat `0x2C`（`has_journal,ext_attr,dir_index`）、incompat `0x42`（`filetype,extent`）、ro_compat `0x7B`（`sparse_super,large_file,huge_file,uninit_bg,dir_nlink,extra_isize`），32 字节块组描述符（`s_desc_size = 0`），不写元数据 CRC32C 校验和。
  - `Modern`：compat `0x103C`（`has_journal,ext_attr,resize_inode,dir_index,orphan_file`）、incompat `0x22C2`（`filetype,extent,64bit,flex_bg,metadata_csum_seed`）、ro_compat `0x46B`（`sparse_super,large_file,huge_file,dir_nlink,extra_isize,metadata_csum`），64 字节块组描述符与 CRC32C 元数据校验和。
- `Ext4Options.Features` 以逗号或空白分隔的特性编辑串在基线上继续增删：`name` 启用、`^name` 或 `-name` 关闭、`none` 先清空再应用后续记号；名称不区分大小写。未知名称与启用不受支持的特性直接拒绝。
- 可开关且落盘的特性：`has_journal`、`ext_attr`、`resize_inode`、`dir_index`、`dir_prealloc`、`imagic_inodes`、`sparse_super2`、`stable_inodes`、`orphan_file`、`sparse_super`、`large_file`、`huge_file`、`uninit_bg`/`uninit_groups`、`dir_nlink`、`extra_isize`、`metadata_csum`、`read-only`、`project`、`orphan_present`、`filetype`、`extent`/`extents`、`64bit`、`flex_bg`、`ea_inode`、`large_dir`、`metadata_csum_seed`。
- 被拒绝的特性：`bigalloc`、`meta_bg`、`mmp`、`quota`、`inline_data`、`encrypt`、`casefold`/`fname_encoding`、`dirdata`、`compression`、`journal_dev`、`needs_recovery`、`fast_commit`、`lazy_bg`、`snapshot_bitmap`、`replica`、`shared_blocks`、`verity`；清除 `extents` 被拒绝。
- 组合约束：`metadata_csum_seed` 要求 `metadata_csum`；`orphan_file` 要求 `has_journal`；`orphan_present` 要求 `orphan_file`；`resize_inode` 要求 `sparse_super`；`ea_inode` 要求 `ext_attr`；`extra_isize` 与 `project` 要求 inode 至少 160 字节。启用 `metadata_csum` 会清除 `uninit_bg` 位并改用 CRC32C 块组校验和。
- 几何与配置：`BlockSize` 支持 1024/2048/4096；`InodeSize` 支持 128..1024 的 2 的幂且不超过块大小；`TargetSizeBytes` 未设置时使用 4096 块，显式值必须为正且按块对齐，初始化按 `rem < overhead + 50` 裁剪尾块；`InodesCount`/`InodeRatio`、`ReservedBlocksPercent`（0..50）、`JournalBlocks`（1024..10240000 且不超过空闲块一半，要求 `has_journal`）、`RaidStride`（0..65535）、`RaidStripeWidth`、`ReservedUid`/`ReservedGid`（0..65535）、`FlexBgSize`（1..32768 的 2 的幂，默认 16，要求 `flex_bg`）、`BuildTime`、`VolumeName`、`Uuid`（16 字节）、`HashSeed`（16 字节且非全零）、`MountPoint` 均有边界校验。
- 规划器内存块存储上限 `1<<26` 块；单组/多组布局、块大小 1024 时的引导区偏移（`s_first_data_block = 1`）与超级块位于块 1 均由几何推导；需要 `meta_bg` 才能容纳描述符的尺寸被拒绝。

## 2. 布局与元数据

- 默认 `System` 使用 4096 个 4096 字节块（16 MiB）与 256 字节 inode。非 flex 布局逐组放置位图与 inode 表；多组时备份超级块和 GDT 由稀疏序列决定。
- 启用 `flex_bg` 时，块位图、inode 位图与 inode 表在 flex 组内连续分配并按 flex 偏移规则落位，组空闲计数在分配时更新；未启用时按组内搜索，`RaidStride` 非零时按步长偏移非 flex 表布局。
- `resize_inode` 启用时计算保留 GDT 块；inode 7 以双间接指针引用主保留 GDT 块，并在每个备份 GDT 块中写入备份块号列表。
- `orphan_file` 启用时在 journal 之后创建独立 inode（默认 16MiB 为 inode 12，32 块，内容为尾部魔数 `0x0B10CA04` 的零块），写入 `s_orphan_file_inum`，默认块数为 32/512 或容量的 1/4096。
- `metadata_csum` 启用时：超级块写 CRC32C 校验和与校验类型 1；块组描述符使用 CRC32C（64 字节描述符保存完整高/低 16 位，32 字节描述符保存低 16 位）；inode 写 CRC32C 校验和（`extra_isize >= 4` 时写高 16 位）；块位图与 inode 位图校验和写入块组描述符；目录块写 12 字节校验和尾；extent 索引块、xattr 块、orphan 块写 CRC32C；保留 inode 也写零值 inode 与其校验和。`metadata_csum_seed` 启用时 `s_checksum_seed` 写入由 UUID 派生的种子，否则校验和种子由 UUID 派生但不落盘。
- 启用 `64bit` 时 `s_desc_size = 64`，块组描述符使用 64 字节并支持高 32 位块号；否则 32 字节。
- journal 使用独立 inode 8，按容量推导默认块数（1024/4096/8192/...），超级块位于日志首块，日志数据块清零；`^has_journal` 时不创建日志且不写日志字段。
- 填充与配置阶段按两阶段执行：populate（源树遍历、目录/符号链接/常规文件/特殊 inode 创建、硬链接合并、宿主扩展属性复制、按源时间或固定时间写 inode）与 configure（时间戳、SELinux 标签、fs_config 权限与能力）；两阶段各自使用独立的写入统计与 inode 缓存，关闭时只更新主超级块与主块组描述符。

## 3. 保真能力

- **SELinux/file_contexts**：`FileContextsPath` 为最多 8 个逗号分隔路径，按顺序加载（后者优先，支持文本或编译后的二进制文件及首个路径旁的 `.homedirs`/`.local`）。查找使用挂载点路径与改写前模式，写入 `security.selinux`（标签加结尾 NUL）；未命中、`<<none>>` 排除或非法键使构建失败；`lost+found` 仅写标签。未提供时不写任何标签；提供该值会启用配置阶段。
- **fs_config**：`FsConfigPath` 按 `path uid gid mode [capabilities=...]` 解析，空白切分、后项覆盖、缺项失败；根查找键为空、`lost+found` 为 `lost+found`、其余为去掉挂载点前缀的镜像路径。`capabilities` 写入 `security.capability` v2。`FileContextsPath` 非空且未提供 `FsConfigPath` 时使用内置默认表；两者都为空时不运行配置阶段。
- **宿主 xattr/ACL**：`CopyHostExtendedAttributes`（默认开启）在支持扩展属性的宿主上复制可读的 `user.*`、`trusted.*`、`security.*`、`system.posix_acl_access`、`system.posix_acl_default` 等标签；显式 `FileContextsPath`/`FsConfigPath` 写入的同名属性覆盖复制值；关闭 `ext_attr` 时复制属性或写入属性会失败。
- **硬链接与特殊文件**：同一设备号/inode 且 `nlink > 1` 的非目录条目合并为硬链接并递增链接计数；FIFO、字符设备、块设备与 socket 按 `rdev` 创建特殊 inode。Linux 宿主通过 `statx` 读取真实 `uid/gid/mode/nlink/dev/ino/rdev` 与纳秒时间；Windows 宿主通过句柄身份合并文件硬链接并使用固定模式/属主。
- **xattr 存储**：小值优先内联在 inode 尾部，其次放在单个外部 xattr 块；启用 `ea_inode` 时，超过 `块大小 - 56` 字节的值或外部块无空间的值写入专用值 inode（引用计数、哈希与 64 KiB 上限），属性条目哈希按名称与值/值 inode 哈希组合计算。
- **extent 与时间戳**：常规文件、目录与 journal 使用 extent 映射，extent 树支持多级节点分裂与合并；inode 时间写入 `atime/ctime/mtime` 及扩展字段（纳秒与纪元位），源码树时间在固定时间模式下统一为 `BuildTime`，在源时间模式下保留纳秒；`FileXattrs`/`FileMetadata`/`RenamedHostPaths` 保留注入钩子。

## 4. 验证范围

- 固定 UUID、目录哈希种子、时间和源元数据，比较字节数组、流与路径输出，检查流前缀和路径发布失败时的目标保留行为。
- 分别验证 `System` 与 `Modern` 的特性字、块组几何、日志、校验和、扩展属性、硬链接与多级 extent。镜像字节、结构、内容和容量应分别报告；宿主相关的元数据读取与原生挂载需要独立验证。

## 5. 边界

- 不输出稀疏容器镜像（raw ext4 之外的容器封装由外层处理）；不创建 HTree 目录索引；不实现 `bigalloc`、`meta_bg`、`mmp`、`quota`（含 quota inode）、`inline_data`、`encrypt`、`casefold`、`dirdata`、`compression`、`verity`、`shared_blocks`、`fast_commit`。
- 无法使用 `statx` 接口的类 Unix 宿主退化为基础属性读取（不提供真实 `uid/gid` 与硬链接身份）；Windows 宿主不提供 POSIX 扩展属性与特殊文件源条目。
- 特殊 inode（journal、resize、orphan）的内联 extent 辅助路径在内联表满时仍按布局顺序写入；极度碎片化的特殊文件布局超出当前布局的容纳保证。
- 保留重建路径不接收显式覆盖选项；编辑计划驱动的重建由共享保留层收口。
