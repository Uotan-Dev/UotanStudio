# Firmware

本项目处理固件字节、格式结构及其校验。UI、项目会话、工具下载和交付编排由宿主及对应子项目负责。

## 目录与职责

顶层只有三个目录：`Formats/` 承载全部格式实现，`Shared/` 承载跨格式原语，`Application/` 承载组合。

| 目录 | 职责 |
| --- | --- |
| `Formats/` | 统一格式层。根下 `FormatHandlerBase` 定义处理器基类，`Application/Formats/FirmwareFormatRegistry` 是内置处理器的注册入口；每个格式各占一个目录 |
| `Shared/` | 不归任何单一格式所有、被多个格式消费的原语：归档模型、复合文档、补丁器、ELF 读取、Android 元数据读取、跨格式编排 |
| `Application/` | 组合层：`Formats` 注册与组装、`Containers` 容器结构分析与成员提取、`Equivalence` 等价性报告 |
| `UotanStudio.Core` | 共享基础能力位于独立项目；Firmware 只消费其公开契约 |
| `UotanStudio.FileSystem` | 文件系统实现位于独立项目；Firmware 只保留格式组合与注册适配 |
| `UotanStudio.Compress` | 通用压缩由独立项目提供；Firmware 只保留各领域的块级压缩簇封装 |

## 格式处理器

每个格式位于 `Formats/<FormatName>/`，其命名空间为 `UotanStudio.Firmware.Formats.<FormatName>`。处理器按能力继承 `Formats` 根下的三层基类：

| 基类 | 能力 |
| --- | --- |
| `FormatHandlerBase` | 声明 `FormatName`、`FileExtensions` 与 `CanHandle`；元数据、解包与打包默认报告不支持 |
| `ReadonlyFormatHandlerBase` | 只读格式：检测、元数据与解包，从不打包 |
| `PackableFormatHandlerBase` | 可打包格式，重写 `PackAsync` 提供自己的编码器 |

`Application/Formats/FirmwareFormatRegistry` 是内置处理器的唯一组装入口，集中注册全部格式处理器。`UotanStudio.Core.FormatDetector` 只面向已注册的 `IReadonlyFormatHandler`，不构造具体格式实现。新增格式时在该注册表中登记，并保持目录与命名空间一致：`UotanStudio.Tests/Architecture/NamespaceOwnershipGuardTests` 检查生产源文件的命名空间以所属程序集根开头。

格式目录按名称区分两类：通用格式使用格式名（`Gpt`、`Sparse`、`Avb`、`Payload`、`Cpio`、`Tar`、`BootImage`、`Apk`、`Dex`、`Hap`、`Qcn`、`DeviceTree` 等）；厂商专有格式使用「厂商+格式后缀」（`AllwinnerCardImage`、`AllwinnerImageWty`、`MtkPreloader`、`MtkLk`、`HarmonyUpdateBin`），或厂商名加子目录（`Mtk`、`Oppo`、`NTPi`、`Nb0`）。

依赖方向为：宿主、CLI、MCP 调用应用编排或格式入口；应用编排调用 `Formats/`；`Formats/` 使用 `Shared/` 与 `UotanStudio.Core`、`UotanStudio.FileSystem`、`UotanStudio.Compress`。`Shared/` 只依赖基础能力，不反向引用 `Formats/`。下载、GitHub 镜像与 Release 元数据由叶子库 `UotanStudio.Net` 提供。Windows ISO/WIM/ESD 逻辑归 `UotanStudio.WindowsImage`。

## 重打包与文件系统元数据

`UotanStudio.Core.Repacking.RepackMetadata` 负责通用来源信息、元数据路径和操作上下文、解包后的保存顺序及有界原子发布。`IRepackMetadataProvider` 由需要重建信息的格式处理器实现：配置阶段提供该格式的配置、选项和目录打包能力，捕获阶段在 JSON 发布前完成附属数据保存。新增格式通过该契约接入，不在共享层增加具体格式类型判断。目录重建能力只来自该契约：未实现契约的处理器仍保存通用来源信息，但不声明重建能力。元数据文件名、JSON schema、版本和字段构成当前持久化契约。

| 目录 | 职责 |
| --- | --- |
| `UotanStudio.FileSystem/Metadata` | `fs_config`、SELinux 标签、分区信息及版本化元数据文档 |
| `UotanStudio.FileSystem/Extraction` | Linux 镜像路径到宿主可用路径的映射与提取路径记录 |
| `UotanStudio.FileSystem/Rebuilding` | 原始参数读取、打包选项合并、编辑计划、内容保存与镜像重建 |
| `UotanStudio.FileSystem/Erofs/Builder` | EROFS 构建器及兼容性默认值 |

`FileSystemRepackMetadata` 统一处理 EXT4、EROFS、F2FS 和包含这些文件系统的 Sparse 输入。Boot 的配置和 AVB 限制由 `Formats/BootImage` 处理器提供，DTBO 配置由 `Formats/DeviceTree` 处理器提供。通用元数据对象不依赖这些解析器或构建器。

`FileSystemByteProgress` 位于共享契约中，因为格式接口的打包重载和 `UnpackOptions` 对所有调用方公开该进度类型。它不负责选择文件系统实现。

## 压缩能力入口

通用压缩由 `UotanStudio.Compress` 提供：`CompressionService` 负责算法选择与流/字节数组的压缩解压，`Files/CompressionFile` 负责文件生命周期、取消、大小上限、进度与原子发布，`CompressionFormats` 是格式名称、别名、扩展名与能力的统一来源，`Shared/Detection/CompressionDetector` 负责字节与流头部识别。不要在调用方复制格式列表或头部探测逻辑。

`CompressFormatHandler` 位于 `Application/Formats`，把这些能力接入固件格式处理流程，并走 `UotanStudio.Core.Repacking.RepackMetadata`。它消费 `UotanStudio.Compress` 的公开入口，各格式目录内的领域压缩簇继续由该格式自己解析。

## 归档能力入口

CPIO 和 TAR 是归档格式，描述文件成员及其元数据；它们本身不等同于压缩算法。`.cpio.gz`、`.tar.xz` 等输入由归档与压缩能力组合处理。

- `Application/Containers/ContainerStructureAnalyzer`：新建项目的 ZIP 容器列表只把扩展名为 `.bin` 且前缀通过 `Formats/Gpt/GptHeaderProbe` 严格校验（主头 CRC、分区条目数组 CRC、唯一标识与非重叠范围、至少一个合法非空分区）的成员展开为 `gpt_main.img`（保护性 MBR、主 GPT 头部与条目数组）、每个分区一份 `<分区名>.img` 以及 `gpt_backup.img`（备份条目数组与备份头部），按磁盘顺序显示；普通 `.bin` 成员与其他归档格式不受影响。`Formats/Gpt/GptFormatHandler.UnpackAsync` 对独立整盘镜像也切出这些镜像并保留 `gpt-partitions.tsv` 清单。
- 多格式归档浏览与选择性提取入口由 `UotanStudio.Archive` 的 `ArchiveBrowser` 提供（含单文件压缩浏览）。第三方容器经 `RecursiveAI.OneArchive` 读取，覆盖 ZIP（含 APK/HAP/HSP/APP 这类基于 ZIP 的包）、RAR（含 RAR5）、7z、TAR、CPIO、AR、CAB 与 ISO；ARJ、ACE、ARC、LZW 与 compress (.Z) 没有后端读取器，不在 `SupportsPath` 声明的扩展名内。
- 归档条目、异常、提取策略、写入选项与 CPIO/TAR 读取栈位于 `UotanStudio.Archive` 的 `Models`、`Extraction`、`Writing`、`Cpio`、`Tar` 目录；本库保留 CPIO/TAR 写入器与格式处理器。
- `Formats/Cpio/`、`Formats/Tar/`：分别实现 CPIO 与 TAR 读写，两个格式目录彼此独立，TAR 不嵌套在 CPIO 目录下。
- `Formats/Cpio/CpioArchive.cs` 承载 CPIO/TAR 读写行为，`Formats/Cpio/CpioArchiveEditor.cs` 负责编辑，`Formats/Cpio/CpioFormatHandler.cs` 负责格式接入。

## 当前不支持的归档

下面这些归档**没有注册格式 handler**：`FirmwareFormatRegistry` 不声明它们的扩展名，`ContainerStructureAnalyzer` 也不会把它们识别成容器或列出内部条目。它们目前不属于受支持输入，请先用外部工具解压，再把解出的文件或目录导入子项目。

| 输入 | 现状与原因 |
| --- | --- |
| `.7z` | 注册表没有 7z 处理器，格式识别与容器分析都不会命中 |
| `.rar`（含 RAR5） | 注册表没有 RAR 处理器；`UotanStudio.Archive.ArchiveBrowser` 的第三方浏览路径只是独立浏览入口，不参与格式注册、创建子项目的容器分析与按条目提取 |
| `.iso` | ISO/UDF 归 `UotanStudio.WindowsImage`，本库不注册该格式 |
| `.img.xz` / `.img.bz2` | 组合扩展名没有对应处理器；通用“压缩文件”入口只处理单文件压缩流，不会产出可导入的镜像条目 |

上表描述的是**不支持**的现状，不是已实现能力：不要为这些扩展名在调用方另写后缀判断；要真正支持时按本文件“格式处理器”一节新增处理器、在 `Application/Formats/FirmwareFormatRegistry` 登记，并补相应测试与文档。

## 内部职责分类

目录决定命名空间，例如 `Formats/Sparse/IO/SparseReader.cs` 使用 `UotanStudio.Firmware.Formats.Sparse.IO`。同一类型的 partial 文件放在同一职责目录，保持相同命名空间。与格式状态紧密相关的私有方法留在所属类型中，不为每个方法建立转发类。

| 格式 | 内部职责归属 |
| --- | --- |
| `Formats/Apk` | `Signing` 签名与密钥材料；根层解析、模型与重打包 |
| `Formats/Xapk` | XAPK/APKM 包集合处理器（`manifest.json`/`info.json` 外层校验、解包与重打包）；元数据聚合与签名由 `Formats/Apk` 提供 |
| `Formats/Apks` | APKS 包集合处理器（bundletool `toc.pb` 与 SAI `meta.sai_v1/v2.json`）；安装集解析/校验、签名与验签由 `Formats/Apk` 提供 |
| `Formats/Aab` | Android App Bundle（AAB）处理器；托管 proto XML 清单与 `resources.pb` 解析/裁剪、v1-only JAR 签名/验签与 split 转换由 `Formats/Apk` 协同 |
| `Formats/AXml` / `Formats/Arsc` | 解析、写入、模型；字符串池归 `Formats/AXml` |
| `Formats/Dex` | `Models` 格式模型、`Smali` 汇编与反汇编、`Decompile` 反编译、`Obfuscation` 重命名与字符串解密 |
| `Formats/Avb` | `Signing` 签名、`Verification` 验证；根层头部与描述符模型 |
| `Formats/BootImage` | `Models` 格式模型、`Parser` 解析、`Components` ramdisk/bootconfig/内嵌 DTB 组合、`Formats` 特殊封装 |
| `Formats/Patcher` | `Kernel` 内核补丁及版本识别；服务编排留在根层 |
| `Formats/DeviceTree` | 设备树及头部、DTS 文本（含 `#include`/dtsi 预处理器与反向 include 还原）、DTB 二进制、DTBO overlay 容器与合并 |
| `Formats/Sparse` | `Models` 块模型、`IO` 镜像流读写、`DataProviders` 数据来源 |
| `Formats/Lp` | LP/Super 磁盘布局、读取与元数据构建 |
| `Formats/Dat` | transfer list 模型、序列化、读写与文件组匹配 |
| `Formats/Payload` | `Models` 头部及元数据、`Proto` 协议模型、`Builder` 构建、`IO` extent/校验流、`Verification` 哈希校验 |
| `Formats/Diff` | `Zucchini` 差分协议分组；差分编排留在根层 |
| `Formats/NTPi` | `Models` 头部与区域模型、`Writer` 区域构建与 XML 生成 |
| `Formats/Nb0` | `Models` 条目与元数据 |
| `Formats/Oppo` | `Crypto` 密钥派生与解密、`Parsers` 分格式解析器、`Models` 容器模型、`Exceptions` 异常契约 |

Sparse 描述块映射，LP/Super 描述分区布局，二者不拥有目录和 inode，因此各自独立成目录；分区表探测与归一化模型归 `Formats/PartitionTable`。Zucchini 是差分协议，归 `Formats/Diff` 而非厂商容器。

NTPi 的 `Lzma2Compressor` 还处理 `NTDECOMP` 头部、长度和填充约束，因此归入 `Formats/NTPi`。

## 命名空间与调用入口

命名空间由目录决定：格式实现为 `UotanStudio.Firmware.Formats.<FormatName>`，跨格式原语为 `UotanStudio.Firmware.Shared.<Name>`，组合层为 `UotanStudio.Firmware.Application.<Name>`，重打包元数据位于 `UotanStudio.Core.Repacking`，压缩模块位于 `UotanStudio.Compress`。

文件操作入口是 `UotanStudio.Compress.Application.Files.CompressionFile` 的 `CompressFile`、`DecompressFile`、`DecompressFileAuto`、`DetectFile`；头部识别入口是 `CompressionDetector.Detect`；字节数组与流重载入口是 `CompressionService.Compress`、`Decompress`。程序集不携带其它命名空间的类型转发，外部调用方只能按当前命名空间引用公开类型。
