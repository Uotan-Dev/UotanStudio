# 验证状态与边界

本文件记录当前可复现的验证结果与未验证边界。测试过滤器与环境门控见 `UotanStudio.Tests/AGENTS.md`。

## 门禁基线

Windows x64、Debug 配置下的当前基线：

| 项 | 结果 |
| --- | --- |
| 全量 `slnx` 构建 | 0 警告 0 错误 |
| 格式化校验 | `dotnet format UotanStudio.slnx whitespace/style --no-restore --verify-no-changes` 通过 |
| 全量测试 `dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --no-restore -c Debug --output Minimal --no-ansi --no-progress --no-banner --show-stdout None --show-stderr None` | 1334 通过 / 3 失败 / 0 跳过（总 1337；3 项失败为工作区未提交的 Windows Phone 分类改动导致的既有失败 `WindowsPhoneIpOverUsbTests.Classify_VerifiedPairOnNewCombiOrMi02_KeepsWindowsPhoneAndNeverClassifiesMi02`，与测试精简无关） |
| EXT4 文件系统测试（保留 `Ext4Tests`、`Ext4PlannerParityTests`、`Ext4MaintenanceTests`） | 48/48 通过 |
| EROFS 文件系统测试（保留 `ErofsTests`、`ErofsMaintenanceCheckTests`） | 48/48 通过 |
| F2FS 文件系统测试（保留 `F2fsTests`、`F2fsMaintenanceCheckTests`） | 26/26 通过 |
| 托管维护工具测试 | EXT4 24、EROFS 42、F2FS 29 通过（见“托管维护工具”） |
| SELinux file_contexts 引擎与三格式标签 | 引擎 140、EXT4 13、F2FS 14、EROFS 14 通过（见“SELinux file_contexts 引擎”） |
| 本机客户机内核挂载/读写/一致性检查矩阵 | 18/18 通过（6 个 x86_64 内核 × 3 文件系统；见“本机客户机内核往返挂载矩阵”） |
| NativeAOT win-x64 发布 | exit 0（本机缺 Windows SDK 基础库，发布时以临时 `LIB` 指向 NuGet `Microsoft.Windows.SDK.CPP.x64` 解出的 `um`/`ucrt` 库）；27 条既有 UI 框架/停靠布局 IL2026 警告，无新增 AOT/裁剪警告 |

## EXT4 镜像与能力

`UotanStudio.FileSystem/Ext4/Planner/` 是 EXT4 镜像的规划与写入实现，`Ext4Builder` 的三个 `Build` 重载是公开入口；默认配置生成 16 MiB、4096 字节块、256 字节 inode 的镜像，并提供 `Modern` 配置。

**构建特性**：System 与 Modern 两套特性基线；`64bit`、`flex_bg`、`metadata_csum`、`metadata_csum_seed`、`orphan_file`、`resize_inode`、`sparse_super2`、`ea_inode`、多级 extent、journal-less、filetype/extra_isize/large_file/huge_file/dir_nlink/project/read-only/orphan_present 等开关；块大小 1024/2048/4096，inode 大小 128 至 1024 的 2 的幂；Profile、Features、目标容量、Inode 数量/比率、保留块百分比、日志块数、RAID stride/stripe、保留 UID/GID、FlexBg 大小、宿主扩展属性复制、构建时间、UUID/hash seed、卷标/挂载点、fs_config、file_contexts 与显式调试字段。`bigalloc`、`meta_bg`、`mmp`、quota、inline_data、encrypt、casefold、dirdata、compression、journal_dev、needs_recovery、fast_commit、lazy_bg、snapshot_bitmap、replica、shared_blocks、verity 等明确拒绝；组合依赖在构建前校验。

**读取与解压**：校验超级块、组描述符、位图、inode、目录块、extent 子树与外部 xattr 的校验和（含 `CSUM_SEED`）；日志超级块、描述符、撤销、提交与 tag 校验，重放失败向上抛出而不再回退磁盘内容；`fast_commit`、checksum v1、未知日志/特性、压缩/加密/大小写折叠/校验保护/共享块等在读取前明确拒绝；支持 `orphan_file` 在无待恢复孤儿时读取、否则拒绝。公共解析器默认有限条目/路径/输出预算。解压在宿主能力内恢复真实符号链接、硬链接、设备/FIFO/socket、权限/属主/时间/xattr；不可用时回退占位并记录 `SymlinkFallbacks`/`HardlinkFallbacks`/`SpecialFileFallbacks`/`MetadataFallbacks` 到结果元数据。

**字节基准**：`Ext4PlannerParityTests` 26/26 通过，9 组基准镜像整镜像 SHA-256 与固定值一致：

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

**构建特性**：LZ4、LZ4HC、MicroLZMA、DEFLATE、Zstandard 编解码与压缩配置；big pcluster、fragments/all-fragments、fragment 去重、metabox/metazone、ztailpacking、legacy-compress、48bit、chunk/多设备、第二压缩算法 HEAD2、packed inode 与压缩目录、xattr/长前缀、compress hints、hard-dereference、`InlineData` 开关、`dsunit`/`fsalignblks`、include 白名单、whiteout/opaque 保留或剥离；`BuildFromTar` 支持 tar/压缩 tar（gzip、Zstandard、XZ、bzip2、LZ4）流或文件源，含 ustar、PAX、长名称、xattr、硬链接、符号链接、设备、FIFO、目录与 `.wh.` whiteout；`BuildIncremental` 展开现有单设备镜像树与清单、叠加覆盖目录（含 `.wh.` whiteout 与 opaque）、完整重建后原子替换。`ErofsOptions` 提供 `HardDereference`、`InlineData`、`DataUnit`、`FileSystemAlignBlocks`、`FragmentDedupeMode`（Full/Off/Inode）、`IncludePaths`/`IncludeRegexes`、`StripOverlayMetadata`、`AufsWhiteouts`、`BlobDevicePaths`、`SecondaryAlgorithm` 等。字节基准 28/28 通过；EROFS 测试 494/494 通过。

**读取与解压**：支持 LZ4/LZ4HC、MicroLZMA、DEFLATE、Zstandard、full/compact/extent 索引、big pcluster、fragments、ztailpacking、metabox、48bit、chunk/多设备、dedupe、压缩目录；公共构造器有限预算（默认条目 100000、路径 16 MiB、显式上限 1000000/64 MiB），`MaximumOutputBytes` 约束单负载与解包累计输出；缺外部设备流、未知算法/advise/布局等读取前明确失败。解压在宿主能力内恢复真实符号链接、硬链接、设备/FIFO/socket、权限/属主/时间/xattr，失败时回退并记录计数。

**当前边界**：S3 远程对象源不直接接入（文件系统库不引用网络层），调用方取得对象字节后以 tar/压缩 tar 流交给 `BuildFromTar`；OCI 层 tar 与压缩封装可直接消费。增量重建只支持单设备源，采用完整重建加原子替换，不做尾部追加与旧块复用；覆盖目录中的设备/FIFO/socket 等特殊文件拒绝；多设备镜像不做增量覆盖。第二算法与 Dedup/Pcluster 去重模式互斥，内联尾、packed inode、metabox 容器固定使用主算法；`fragdedupe=inode` 与非 metabox 的 `TailPacking=false` 拒绝。压缩目录内容读取仍按不支持拒绝；packed inode >4 GiB 仅覆盖索引写出单测，48-bit 自动升级仅覆盖阈值算术单测；长 extent 记录 16/32 字节组合、真实多设备镜像端到端构建、fragments+48bit 组合间隙未做完整覆盖。真实设备/arm64 内核未验证；客户机矩阵仅 LZ4 小夹具。

## F2FS 镜像与能力

`UotanStudio.FileSystem/F2fs/Planner/` 是 F2FS 镜像的规划与写入实现，`F2fsBuilder` 是公开入口；默认配置使用 Android 兼容的默认属性、校验、quota 与 SELinux 语义。

**构建特性**：`F2fsProfile`（Android、AndroidNoDefaults、Standard）、`-O` 特性集合（encrypt/extra_attr/project_quota/inode_checksum/flexible_inline_xattr/quota/inode_crtime/lost_found/verity/sb_checksum/casefold/compression/ro）；`FakeSeed`、`RootUid/RootGid` 32 位、`Trimmed`、`OverprovisionPercent`、`LargeNatBitmap`、`Encoding`、`CasefoldDirectories`、`ColdExtensions/HotExtensions`；LZ4/LZO/Zstd 压缩、log cluster 2 至 8、最小节省块、include/exclude 扩展名、只读压缩；xattr/ACL 通用写入、SELinux 直接标签与 `file_contexts` 引擎、硬链接、纳秒时间、创建时间、宿主扩展属性读取。Android 12 组基线逐字节一致；F2FS 测试 249/249 通过（包含新增构建 48、读取 54、维护 29）。

**读取与解压**：checkpoint 选择与校验、NAT journal/版本位图、checkpoint 错误/禁用/调整容量标志处理；脏 checkpoint 在无 fsync 前滚数据、无畸形孤儿列表且孤儿不可达时接受，需要前滚时明确拒绝；孤儿 inode 不进入可见树。LZO/LZ4/Zstd/LZO-RLE 解码与算法 ID 识别、未知算法/特性/多设备/zoned/设备别名拒绝；允许 encrypt/verity/casefold 的元数据与列举，encrypt/verity 内容读取明确拒绝；公共预算与 `MaximumOutputBytes` 限制输出。解压在宿主能力内恢复真实符号链接、硬链接、设备/FIFO/socket、权限/属主/时间/xattr，失败时回退并记录 `SymlinkFallbacks`/`HardlinkFallbacks`（及共享元数据计数）。

**当前边界**：LZO-RLE 构建明确拒绝（读取支持）；非 4096 块、多设备、zoned、设备别名、sparse 输出、write hint 不支持并明确拒绝；Linux/macOS 宿主 statx/xattr/设备节点/符号链接的实际系统调用路径未在当前 Windows 环境运行验证；保留重建按全局压缩选项重新压缩，不逐文件重放源 inode 压缩 flags/level；`cp_payload>0`/`nat_bits_blocks>1` 等超大容量路径未做大规模实测；脏 checkpoint 需要 fsync 前滚或孤儿回收时拒绝；维护的 quota 重建受现有配额文件容量限制。真实设备/arm64 内核未验证。

## Android 应用包（APK / XAPK / APKS / AAB）

`Formats/Apk` 统一实现 APK、XAPK/APKM（根级 `manifest.json` 或 `info.json` 与内层 APK，APKM v5 兼容 `app_name`/`release_version`）、APKS（bundletool 根级 `toc.pb` 与 `splits/`、`standalones/`、`instant/`、`universal.apk`，以及 SAI 根级 `meta.sai_v1/v2.json` + 根级 split APK）与 AAB（根级 `BundleConfig.pb`、aapt2 proto XML 清单与 `resources.pb`）的检测、元数据聚合、解包、重打包、签名、验签与托管安装准备；`Formats/Xapk`、`Formats/Apks`、`Formats/Aab` 提供处理器并注册。AAB→APK split 全托管、不调用 Java/bundletool/aapt2：`AabProtoXmlConverter` 将 proto 清单及 res XML 转为二进制 AXML（含属性 `resource_id` 资源映射与 typed value），`AabResourceTableConverter` 解析完整 `resources.pb`（Item/复杂值/Configuration）生成 64 字节配置的 ARSC 并计算 TypeSpec flags，按设备 SDK/语言/最近密度裁剪配置并收集引用文件；`AabApkConverter` 将每个 AAB 模块转为同签名 split APK（base + feature/资源模块，保留模块资源包 ID，无 dex 模块补 `hasCode=false`，过滤 ABI lib，未提供密钥时生成临时 RSA2048 密钥并清理）。`AndroidSplitSetResolver` 参考 Android SAF 安装器 SAI 的语义解析内层清单：校验包名/versionCode 一致、重复 base 与缺失 base，按 base/feature/config/unknown 分类；有设备画像时每个模块的 ABI 取 `SupportedAbis` 顺序最优者、语言取首选语言、密度取 DPI 差值最小者，保留 base、feature master、未知配置与 SDK 兼容 split；清单 `split` 缺失时按 `split_config.`/`config.` 文件名保守回退；不混 `instant/`；standalones 按设备 ABI 顺序；AAB 返回转换后的 split 集。宿主 `FlashServiceOperations.InstallOnlineAsync` 与终端 `adb install` 对 XAPK/APKS/AAB 查询设备 getprop 画像（失败回退 Unknown/null 不阻断），逐 APK push 后 `pm install-multiple -r`；APP 编辑器允许 AAB 安装。AAB 容器签名仅 JAR v1（`AndroidPackageSigner` 关闭 v2/v3，无 APK Signing Block），v1 验签支持 SHA-1/SHA-256/SHA-384/SHA-512 主段/段/条目摘要。

真实样本位于仓库外 `D:\Firmware\split-apk-samples`（来源与 SHA-256 见该目录 `README.md`）：APKPure 风格 `sample-filepeek.xapk`、APKMirror 风格 `tier1_multiabi.xapk`、由真实 AAB 经 bundletool 1.18.3 生成的未签名/已签名/universal `.apks`，以及真实已签名 AAB `install-time-permanent-modules.aab` 与 `watch-face-from-tool.aab`。参考 SAI 优化的独立验证工程共 **2154 项检查通过、0 失败**（前轮托管转换/安装 6108 项同步回归），样本 8 项哈希前后一致：

- `sample-filepeek.xapk`：`io.filepeek.sample` 1.0(1)、SDK 24/34、`arm64-v8a`、2 个权限、v1、外层 4 条/内层 2 个 APK；安装集无 profile 2 个、SAI Profile（多 ABI、500dpi、en/zh、sdk34）2 个、无匹配 ABI 仅 base、x86_64/x86-only 仅 base。
- `tier1_multiabi.xapk`：`com.example.blint.fixtures` 1.0(1)、SDK 24/35、5 个 ABI、v1/v2/v3、外层 7 条/内层 6 个 APK；config APK 清单 `split` 为空时经文件名回退，无 profile 6 个、arm64 2 个（base+arm64-v8a）、x86_64 2 个（base+x86_64）、x86 2 个（base+x86）、mips 仅 base。
- bundletool APKS：`com.google.android.samples.dynamicfeatures.ondemand` 1.0(1)、SDK 24/28、181 个内层 APK（82 instant + 99 splits）；无 profile 选 99 个；SAI Profile（ABIs arm64-v8a/armeabi-v7a/armeabi、500dpi、en-us/en/zh-cn/zh、sdk34）选 7 个（base-master、base-en、base-xxhdpi、assets-master、assets-xxhdpi、java-master、java-xxhdpi），每个模块仅最优 ABI/语言/最近密度；zh 优先画像选 base-zh；已签名样本原样提取、显式 keyMaterial 不重签且各 split V2/V3 Valid；universal 为 1 个。watch-default oracle：SAI Profile 6 个（base-master/xxhdpi、runtime-master/arm64_v8a/xxhdpi/en），无 arm64 时选 runtime-armeabi_v7a、仅 armeabi 时选 runtime-armeabi、zh 优先选 runtime-zh、无语言/无 ABI 均 5、600dpi 选 xxxhdpi、无 profile 100 个。
- `install-time-permanent-modules.aab`：label `On Demand Sample`、SDK 24/28/28、v1；样本自带签名陈旧（`BundleConfig.pb` 摘要不匹配），原始 `VerifyPackage` 为 V1=Invalid，重签后 V1=Valid、V2/V3=NotPresent。托管转换为 4 个 split（base/assets/initialInstall/java），base 大小无裁剪 3,502,991 B、profileA（arm64-v8a/480dpi/en/zh）2,770,978 B、profileB（arm64-v8a/160dpi/pl）2,704,495 B；base ARSC rows/files 无裁剪 4762/496、A 2297/291、B 2120/291；profileSai（500dpi）保留 xxhdpi、无 xxxhdpi 残留；`string/app_name` 默认值正确且 pl 仅在 profileB 保留；全部 split V1/V2/V3 Valid、同签名者。
- `watch-face-from-tool.aab`：`com.watchfacestudio.testinstall`、label `TestInstall`、1.0.0(10000001)、min 30/compile 33（base 清单无 targetSdk）、5 个 ABI、12 个权限、v1 原始 Valid。托管转换为 base/runtime 2 个 split；runtime 大小无裁剪 17,622,702 B、profileA 9,336,265 B、profileB 8,930,150 B；runtime ARSC rows/files 无裁剪 18756/760、A 5211/602、B 4387/602；`res/raw/watchface.xml` 为 928 B 纯文本 raw XML，原样保留未被误转 AXML；profile 下 lib 仅保留 arm64-v8a、500dpi 保留 xxhdpi 且无 xxxhdpi 残留；全部 split V1/V2/V3 Valid、同签名者。
- 合成 SAI `.apks`（16 个夹具）：根级 `meta.sai_v2.json`/`meta.sai_v1.json` + 根级 split APK + `icon.png` 被识别为 APKS，元数据 base 优先、v2 字段缺失逐项回退 v1、APKM v5 `app_name`/`release_version` 回退、Unpack/Pack 保留 meta/icon 且往返元数据一致；安装集选择 ProfileSAI 9、ProfileB2 8、无 ABI 8、无语言 7、SDK35/SDK0 10、空 ABIs 11、空语言 12、无 profile 16；真实 signed splits 合成的 SAI 导出包选 7 个且重打包后仍 7 个；重复 base、缺 base、包名不一致、versionCode 不一致、无清单、非法清单均按契约抛 `InvalidDataException`，仅 instant 的空候选返回空列表。
- 两个 AAB 解包/重打包条目内容与元数据一致（564/875 条）；托管转换输出无临时密钥残留；源码静态检查未在生产路径出现 Process.Start/ProcessStartInfo 或 Java/bundletool/aapt2 外部调用。

仓库内测试：`AabResourceConverterTests` 7、`AabApkConverterTests` 12、`AndroidSplitSetResolverTests` 12、`SaiApksFormatTests` 9、`AabFormatTests` 14、`AabHostPolicyTests` 30、`AabInstallTests` 10、`AabTerminalInstallTests` 5、`TerminalAdbInstallPackageSetTests` 9、`AndroidPackageInstallTests` 7、`AndroidPackageHostPolicyTests` 49、`AndroidPackageParserTests` 11、`XapkFormatTests` 10、`ApksFormatTests` 10、`AndroidPackageContainerIntegrationTests` 8（以上为精简前记录；当前保留 `AabFormatTests`、`AndroidSplitSetResolverTests`、`AndroidPackageParserTests`、`XapkFormatTests`）；精简前全量测试 9517/9517 通过。

**当前边界**：AAB 安装转换为每模块一个 split APK（base + feature/资产模块），不复刻 bundletool 的 config split 粒度；资源裁剪按配置在模块 APK 内完成，不生成 config split。宿主/Comm/终端默认用临时 RSA2048 密钥为 AAB 转换出的 split 签名（调用方可传入 `ApkSignerKeyMaterial` 固定密钥），因此重复安装同一 AAB 且未提供固定密钥时可能因签名变化需要先卸载。未在真实 Android 设备上执行 `pm install-multiple`、启动、运行时资源解析/渲染验证，安装命令仅由 fake ADB/gateway 与离线 APK/ARSC/AXML 校验覆盖；XAPK OBB 扩展安装未实现，参考 SAI 的无匹配 ABI/语言与超大包提示尚未接入宿主 UI；AAB StyledString 降级为纯文本、Macro 忽略（真实样本未出现），自适应 XML 图标引用链未展开（观察：AAB 裁剪后 `ApkParser.Analyze` 可能优先解析自适应图标背景矢量层）；`watch-face-from-tool.aab` 的 base 清单未声明 targetSdk（bundletool 输出同样无），因此 TargetSdk=0；未做大型容器性能基准；APKS 安装集按设备画像过滤 split，不重写 split 内部资源。相对 SAI：保留 vNN SDK split 裁剪、ABI 清单含 riscv64、Locale 按 2-3 字母主语言匹配、空 split 属性按文件名回退，且不检测 APK 内重复 manifest 元素；SAI 自有 `.apks` 形态仅以合成夹具与真实 splits 重组验证，未取得设备端导出的真实文件。

## SELinux file_contexts 引擎

`UotanStudio.FileSystem/Metadata/Selinux/` 提供纯托管 `file_contexts` 加载与查询：文本与二进制格式、精确与正则规则、类型前缀、大小写/锚点/字符类、`<<none>>` 排除、多路径后加载优先、`Validate`/`BaseOnly`/`Subset` 等选项；`SelinuxFileContextsTests` 140 项、标签推断测试 32 项通过。

- EXT4：`FileContextsPath` 支持最多 8 条逗号分隔路径，后加载路径优先；加载时严格校验非法正则（抛 `InvalidDataException`），但重复规则由后规则覆盖；`security.selinux` 值为 UTF-8 加结尾 NUL；标签查找失败致命；`Ext4SelinuxTests` 13/13 通过。
- F2FS：直接标签与 `file_contexts` 引擎（最多 8 条路径、后匹配优先、路径/mode 查询、失败致命）并存；逐条/根直接标签优先；`F2fsSelinuxTests` 14/14 通过。
- EROFS：单 `FileContextsPath`，按挂载点构造查找路径；未命中/`<<none>>` 不写并清除源标签，其他错误致命；`ErofsSelinuxTests` 14/14 通过。
- 未显式提供 file_contexts 时不写 SELinux 标签；EROFS 仅支持单个 file_contexts 路径；不模拟设备默认策略句柄；不覆盖全部复杂正则语法，不校验二进制 file_contexts 的版本/架构信息；非 ASCII 路径的独立差分覆盖有限。

## 托管维护工具

所有维护操作纯托管实现，不启动外部进程：

- `UotanStudio.FileSystem.Ext4.Ext4ImageMaintenance`：`CheckAsync`、`RepairAsync`、`DumpAsync`、`MinimizeAsync`、`ResizeAsync`；私有副本、验证后原子发布；`Ext4MaintenanceTests` 15 项与 `Ext4MaintenanceResizeTests` 9 项通过。支持 raw 与 sparse 输入、校验和/组描述符/位图/链接计数/目录/xattr/孤儿检查与修复、最小化、组内/跨组扩容与精确缩容。边界：不重放日志、`orphan_file` 专用清理未实现、htree 内部 dx 结构仅部分校验、resize 不支持 `meta_bg`/`bigalloc`/保留 GDT 块/非 extent 含间接块 inode，缩容不跨组迁移 inode，`sparse_super2` 备份重排未实现。
- `UotanStudio.FileSystem.Erofs.ErofsImageMaintenance`：`CheckAsync`、`DumpAsync`、`RepairAsync`、`ExtractAsync`、`VerifyExtractionAsync`；只读全盘检查、结构化 dump、三类安全修复（超级块校验和、目录 d_type、内联 xattr name_filter）、提取与校验；不提供 Resize/Minimize；`ErofsMaintenance*` 42 项通过。边界：Extract 不展开压缩目录负载；长 extent 记录 16/32 字节组合无直接构建夹具；真实多设备 blob 无端到端夹具；单流/路径读取缺外部设备时仅结构检查。
- `UotanStudio.FileSystem.F2fs.F2fsImageMaintenance`：`CheckAsync`、`RepairAsync`、`DumpAsync`、`ResizeAsync`、`MinimizeAsync`、`DefragmentAsync`；`F2fsMaintenance*` 29 项通过。边界：单次维护段数上限 65536；quota 重建受已有数据块容量限制，容量不足报错而不另行分配新块。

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
- `SimdOpsEquivalenceTests` 显式调用每个内核，处理器不支持的内核静默回退标量，因此该套测试全绿不能推出某个 ISA 在本机执行过。
- `SimdIsa.Avx10` 只用于指令族登记、分派顺序与 `Vector512<T>` 降级准入；仓库没有 AVX10 专属 intrinsic。
- 四路交错 CRC（CPB、Rockchip CRC32、CRC16 ARC/CCITT）由 `UotanStudio.Tests/Firmware/CrcParallelEquivalenceTests.cs` 覆盖阈值两侧、长度 0–300000、随机 seed 与分块续算；8 MiB Release 临时基准：CPB 2.6–3.4×、CRC16 约 1.4×、Rockchip CRC32 约 1.2×（单机，未走基准框架，冷 I/O 未计入）。非 Castagnoli CRC 未启用 PCLMULQDQ 折叠。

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

- 当前测试中直接写 `C:\` 根目录（`RepackMetadataTests` 等）与 PKCS#12 私钥导入（`AdbTlsTransportTests`）在沙箱内被拒，属环境限制，不计为代码失败。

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

值枚举查询同作业对照：`PclusterBlockSum` 10.51 µs、分配 0；`FieldDuplicateGuard` 162.14 µs、分配 0.11 MB；`InterfaceRelocation` 441.46 µs、分配 0.480 MB。

### 冷启动

测量口径：进程创建（`Process.StartTime`）→ 枚举到标题为 `UotanStudio` 的可见顶层窗口。

- win-x64 NativeAOT：启动窗 353–584 ms，主窗口 5243–5622 ms。
- Debug（含 `[cold-start]` 埋点）：进程创建→启动窗约 1862–1901 ms。
- AOT 分解（最快一次）：运行时初始化 52 ms、设置/迁移/日志/构建器 24 ms、UI 框架平台初始化约 133 ms、App.axaml 加载 26 ms、DI 3 ms、字体/语言/启动窗构造 96 ms。

## 已知不稳定项与门控

- 测试集不含环境变量门控或 `Assert.Skip`；外部样本与原生工具验证在仓库外完成。
- SIMD 进程级强制回退由仓库外的驱动在独立 `dotnet test` 进程设置 `DOTNET_Enable*`，不在测试内做环境门控。
- `RealSampleIndex` 在样本变量缺失时抛错，`SelinuxPolicyParserTests` 以异常文案断言该路径；`FileMagicDifferentialTests` 依赖宿主提供的文件类型识别能力，环境差异会误报 4 例。
- `ErofsRebuildOptimizerTests` 与 `ErofsCaptureFidelityTests` 共用进程级 `ErofsBuildDefaults.RebuildOptimization`，必须在 `[Collection("Workspace state")]` 中串行。
- `HdcServerTransferTests` 在并行负载下出现并发计时抖动，单类复跑通过；全量失败不能直接归为协议缺陷。
- EROFS 用例断言 inode 形态、advise 位或镜像字节时必须固定 `BuildTime` 与源 mtime。EXT4 默认日志超级块 UUID 随机，默认参数下不保证逐字节相同。
- 测试宿主输出目录必须留在仓库内；测试临时文件必须写入 `%TEMP%` 并在结束后删除。
- 架构门只检查项目引用方向、命名空间归属与解决方案成员三项结构。
- 终端包装命令拦截：会话的 ESC/CSI/OSC 状态机已实现，协议序列原样转发、不进镜像、不置失步，仅行编辑序列交还 shell；包装命令定向测试 71/71 通过。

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

- 字体源中只有一套内嵌字体的源 TTF，另一套正/斜体可变字形源文件不在当前工作副本中。
- 每个资源包只产出一个 zstd 帧（存储式 ZIP + zstd level 22 / windowLog 23），单包 ZIP 上限 256 MiB、单包条目上限 4096；`Assets/manifest.tsv` 与 `Assets/packs.tsv` 分别含四个包的 24 条文件行与 4 条包行。

**界面与平台**

- 日志窗口、比较窗、设备信息表、烧录页行状态与文件选择热区的视觉布局未逐项目视；桌面键鼠交互、弹层与设置页 GC 区块未人工实测。
- Amlogic 设备管理器面板、USB 树徽章、烧录页分类与烧录包计划只经编译、门控注册检查与数据链路测试，未人工点验界面。
- 设置页「硬件加速」列表与「内嵌资源」列表只经编译、静态核对与单元测试覆盖：真实点击、提权 `runas` 暂存/移除的完整往返、以及非 Windows 平台的不支持提示都未在界面上走过。
- 长会话下的 64 Mi 字符日志预算、单文件磁盘占用与磁盘写满路径未压测。
- MSIX 打包、macOS .app 打包与打包态安装冒烟未验证；`AppPaths.MigrateLegacyLocations` 仅经单元测试覆盖。HAP 签名与 AGC 编排未经真实账号流量验证。
- 除 win-x64 外的 RID 发布未在宿主全量上执行；`loongarch-publish.yml` 的虚拟化方案未执行过。
- CI `dotnet test --solution` 路径与 Runner 机器未实测；Satori GC 的延迟与吞吐特性只在合成负载测量。
- NativeAOT win-x64 发布成功（exit 0；27 条既有 UI 框架/停靠布局 IL2026 警告，文件系统相关 0 条）；发布产物启动冒烟未执行。

## Windows Phone（Nokia Lumia）正常模式

`UotanStudio.Comm/Protocols/WindowsPhone/` 实现 Nokia Care Suite JSON-RPC 与 Windows Phone 正常模式设备支持：

- **接口与分类**：Lumia 正常模式复合设备的 NewCombi 接口（`0421:0661` 观测为 MI_03，bulk OUT `0x09` / IN `0x88`）承载 Nokia Care Suite JSON-RPC。`Knowledge/Ports/WindowsPhoneNormalModeTable.cs` 集中已知组合（`0421:0661`、`0421:06FC`、`045E:0A00` → MI_03；`0421:0660`、`0421:0713`、`045E:0A01` → MI_04），分类器按 `DevicePath`/`DeviceInstanceId` 的 `MI_xx` 判定（元数据路径的 `Interfaces[0].InterfaceNumber=0` 不影响），MI_01/MI_02 不认领为 `windowsphone`。
- **会话与查询**：`DeviceSessionKind.WindowsPhone`、`ProtocolId.WindowsPhone("windowsphone")`、`WindowsPhoneBringUpPolicy`（仅 USB、无串口回退）、`WindowsPhoneDeviceSessionFactory`；`WindowsPhoneDeviceSession.ReadInfoAsync` 只读调用 14 个 JSON-RPC 方法（OperatorName、ManufacturerModelName、ProductCode、SwVersion、HwVersion、SerialNumber(SubscriptionId 0/1)、PublicId、BtId、WlanMacAddress1..4、ProductionDoneState、GetSecurityMode、SimlockActive、GetUefiCertificateStatus），单方法错误/缺字段只留空对应字段；请求为无换行 ASCII JSON-RPC 2.0（`jsonrpc,id,method,params`，`MessageVersion:0`），响应按单次 bulk IN（≤0x10000，有界续读）解析。`DeviceController.QueryWindowsPhoneInfoAsync(deviceKey)` 以作用域借用读取并在调用后归还。
- **相关协议**：`IpOverUsbTransfer`（9 字节传输头、CRC-32 经 `Crc32Ieee` 对 CRC 置零字段计算、命令头、长度 512 倍数时末尾 1 字节零填充）、`IpOverUsbHandshake`、`IpOverUsbSession`（握手、可靠序列 ACK/重传、SOCKS4 打开流、分片 DATA、DATA_DELIVERED、关闭）、`SirepProtocol`/`SirepClient`（Srp0 帧、Eci0/Gfi0/Pfl0/Gfl0/Spr0）、`CoreConProtocol`（28 字节消息头、命令 1 系统信息、22/25 安装/更新载荷、握手辅助）。仅内存测试与参考向量，未真机验证。
- **宿主**：`DeviceProtocolKind.WindowsPhone`；`DeviceMonitorService` 分类、会话映射、`QueryWindowsPhoneInfoAsync` 转发；`DeviceViewModel.EnrichWindowsPhoneInfoAsync`（后台读取、8s 超时）；`DeviceInfo` 新增 `IsWindowsPhone`、`Wp*` 字段与 `ApplyWindowsPhoneInfo`；`DeviceWindow.axaml` 新增与 ADB/HDC 同风格的 `InfoCard`（型号、产品代码、运营商、软件/硬件版本、IMEI、引导安全模式、SIM 锁、WLAN/蓝牙 MAC、公共 ID）；`Device.resx`/`Device.zh-CN.resx` 与 `LocaleKeySets` 同步 12 个 `Device_Wp*`/`Device_WindowsPhoneInfo` 键；设备列表项与详情头部各新增一个 `IsWindowsPhone` 的 `ModeChip` 徽章（文本 `Mode` 即 "Windows Phone"，与 ADB/HDC 徽章同一样式与位置）；`DeviceInfo.Mode` 的徽章文本对直连 ADB/HDC 显示平台名 Android/HarmonyOS，server 路由仍显示 ADB server/HDC server，其它协议保持原协议标签（MTK 协议标签改为 MediaTek）；`EdlBadge` 文本改为 Qualcomm（已校验协议时为 `Qualcomm · Sahara/Firehose/...`），MTK 在列表项与详情头部新增独立 `MtkBadge`（MediaTek）徽章，MTK 信息卡标题同步改为 MediaTek。
- **修复的枚举问题**：`UsbDeviceIdentity.BuildPhysicalKey` 对 Windows 复合接口路径追加 `|MIxx` 段，避免共享 VID/PID、接口三元组与序列号的 MI_01/MI_02/MI_03 被跨后端去重成一个物理键（原来仅保留先枚举到的 MI_02）；`WinUSBDevice.GetSerialNumber` 在 `WinUsb_GetDescriptor` 以 64 字节缓冲“成功”截断时按字符串描述符 `bLength` 重新读取（真机 Lumia 序列号 `bLength=66`、32 字符），修复发现序列号与打开会话序列号相差 1 字符导致按键重开报“设备已不在位”。
- **真机只读验证**（Windows x64，Nokia Lumia 925 RM-910，`VID_0421 PID_0661`）：经新 `DeviceController.QueryWindowsPhoneInfoAsync` 读取成功：`ManufacturerModelName=RM-910_apac_prc_200`、`ProductCode=059S6S1`、`OperatorName=UNI-CN`、`SoftwareVersion=3051.50009.1451.1005`、`HardwareVersion=0645`、`SerialNumber=355939052303559`、`SecurityMode=Restricted`、`SimLockActive=false`、`ProductionDone=true`、`BootPolicy=Unsecure`、4 个 WLAN MAC、`PublicId` 20 字节；`SubscriptionId=1` 返回 JSON-RPC error 并留空（单卡机）。全过程只读，未刷写、重启、安装或写设备。真机探针原始响应见 `reference/protocol/windows-mobile/DEVICE_PROBE_LUMIA925.md`。
- **验证**（2026-12-25 测试集精简前的历史记录，所列多数定向类已删除）：全量 slnx Debug 构建 0 警告 0 错误；定向测试 `WindowsPhoneNcsTests` 63/63、`WindowsPhoneNetworkProtocolTests` 58/58、`UsbDeviceIdentityCompositeKeyTests` 4/4、`DeviceBringUpPolicyRegistryTests` 37/37、`ProtocolIdTests` 8/8、`DiscoveryLifecycleSurfaceTests` 6/6、`UotanStudio.Tests.Usb` 170/170、`UotanStudio.Tests.Architecture` 17/17；全量测试 10181/10181 通过（0 失败 0 跳过，约 3 分钟，已覆盖当前字节）；精简后当前基线见“门禁基线”：1337 项中 1334 通过、3 项既有 Windows Phone 失败、约 34 秒。NativeAOT `dotnet publish UotanStudio.Desktop/UotanStudio.Desktop.csproj -c Release -r win-x64 --self-contained` 退出码 0（仅既有 Avalonia/Dock IL2026 与 Makaretu.Dns 警告）；本次改动文件的 whitespace/style 校验通过，全解决方案仍有 7 个既有无关文件的 FINALNEWLINE 基线项；用户运行中的 UotanStudio.Desktop 锁定其 Debug 输出时完整 slnx 重建会在复制阶段失败（非编译错误），已单独重建 UotanStudio.Tests 0 警告 0 错误并在此字节上完成全量测试。
- **未验证边界**：MI_02（接口 GUID `{31648e59-…}`）用途未识别；MI_01 的 IpOverUsb 与 Sirep/CoreCon 未接真机验证（仅参考向量与内存会话测试，CoreCon 启动编排、ReceiveFile 未实现）；UFP/UEFI 闪存、SimpleIO、DLOAD（Lumia 闪存/恢复模式）未实现；宿主卡片 XAML 渲染未人工目视验证；Linux/macOS 后端未验证；发布产物启动冒烟未执行。

