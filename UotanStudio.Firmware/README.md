# Firmware

本项目处理固件字节、格式结构及其校验。UI、项目会话、工具下载和交付编排由宿主及对应子项目负责。

## 目录与职责

业务代码分为格式实现、共享原语与应用组合三层。`Properties/` 存放程序集声明。

| 目录 | 职责 |
| --- | --- |
| `Formats/` | 统一格式层。根下 `FormatHandlerBase` 定义处理器基类，`Application/Formats/FirmwareFormatRegistry` 是内置处理器的注册入口；每个格式各占一个目录 |
| `Shared/` | Android 元数据有界读取、复合文档读写、可执行文件异常与配置补丁 |
| `Application/` | 组合层：`Formats` 注册与组装、`Containers` 容器结构分析与成员提取、`Equivalence` 等价性报告 |
| `Properties/` | 程序集级特性 |

本项目直接引用可写路径、归档、共享契约、文件系统、资源、压缩、诊断和摘要八类基础库。

## 格式处理器

格式实现位于 `Formats/<FormatName>/`，命名空间为 `UotanStudio.Firmware.Formats.<FormatName>`。处理器可直接实现格式接口，也可使用以下基类：

| 基类 | 能力 |
| --- | --- |
| `FormatHandlerBase` | 声明 `FormatName`、`FileExtensions` 与 `CanHandle`；元数据、解包与打包默认报告不支持 |
| `ReadonlyFormatHandlerBase` | 只读格式：检测、元数据与解包，从不打包 |
| `PackableFormatHandlerBase` | 可打包格式，重写 `PackAsync` 提供自己的编码器 |

`FirmwareFormatRegistry.RegisterAll()` 按顺序注册内置处理器和 Sparse 桥接实现。`FormatDetector` 先探测声明对应扩展名的候选，未命中再按注册顺序探测；只有 `CanHandle` 通过才选用。文件系统处理器包括 EXT4、EROFS、F2FS、ROMFS、SquashFS、FAT 和 exFAT。

`Formats/HisiFwpkg/` 只读解析海思 FWPKG 固件包：旧头 `0xEFBEADDF` 使用 32 字节条目名（GB18030），新头 `0xEFBEADD0..0xEFBEADDE` 带 260 字节版本名和条目名（按 UTF-8 解码）；非法序列替换为 `U+FFFD`。CRC-16/XMODEM 覆盖 `imageNum` 至条目表末尾，`imageNum` 上限为 `0xFF`。`HisiFwpkgFormatHandler` 声明扩展名 `fwpkg`，检测以内容魔数和头部边界为准；读取器通过 `CrcMatches` 报告校验结果；处理器读取元数据和解包都要求 CRC 一致，解包时检查路径及单个镜像的输出大小；按路径读取时，若未发现受支持魔数且同目录存在文件名含 `produce.ciphertext` 的旁文件，会明确报告疑似 AES 加密包（启发式，流重载无法检测）。该格式只读、不重打包，也不解密加密包。

格式目录按名称区分两类：通用格式使用格式名（`Gpt`、`Sparse`、`Avb`、`Payload`、`Cpio`、`Tar`、`BootImage`、`Apk`、`Dex`、`Hap`、`Qcn`、`DeviceTree` 等）；厂商专有格式使用「厂商+格式后缀」（`AllwinnerCardImage`、`AllwinnerImageWty`、`MtkPreloader`、`MtkLk`、`HarmonyUpdateBin`），或厂商名加子目录（`Mtk`、`Oppo`、`NTPi`、`Nb0`）。

应用层组合格式处理器，格式层调用共享原语与基础库。下载、版本查询及 Windows ISO/WIM/ESD 处理不属于本项目。

## 重打包与文件系统元数据

`RepackMetadata` 负责通用来源信息、元数据路径和操作上下文、解包后的保存顺序及有界原子发布。`IRepackMetadataProvider` 由需要重建信息的格式处理器实现：配置阶段提供该格式的配置、选项和目录打包能力，捕获阶段在 JSON 发布前完成附属数据保存。新增格式通过该契约接入，不在共享层增加具体格式类型判断。目录重建能力只来自该契约：未实现契约的处理器仍保存通用来源信息，但不声明重建能力。元数据文件名、JSON schema、版本和字段构成当前持久化契约。

文件系统库负责 `fs_config`、SELinux 标签、分区信息、宿主路径映射、编辑计划和内容重建。`FileSystemRepackMetadata` 处理 EXT4、EROFS、F2FS 及其 Sparse 输入。启动镜像和 DTBO 的重建配置分别由 `Formats/BootImage`、`Formats/DeviceTree` 的处理器提供。

`FileSystemByteProgress` 位于共享契约中，因为格式接口的打包重载和 `UnpackOptions` 对所有调用方公开该进度类型。它不负责选择文件系统实现。

## 压缩能力入口

`Application/Formats/CompressFormatHandler` 将单文件压缩接入格式识别和 `RepackMetadata`。`CompressionFile.DetectFile` 探测文件内容，`CompressionFormats` 提供扩展名与能力信息。解包通过 `CompressionService.DecompressWithOptions` 执行，受 `MaximumOutputBytes` 和取消令牌约束，输出原子发布。

## 归档能力入口

CPIO 和 TAR 是归档格式，描述文件成员及其元数据；它们本身不等同于压缩算法。`.cpio.gz`、`.tar.xz` 等输入由归档与压缩能力组合处理。

- `Application/Containers/ContainerStructureAnalyzer`：新建项目的 ZIP 容器列表只把扩展名为 `.bin` 且前缀通过 `Formats/Gpt/GptHeaderProbe` 严格校验（主头 CRC、分区条目数组 CRC、唯一标识与非重叠范围、至少一个合法非空分区）的成员展开为 `gpt_main.img`（保护性 MBR、主 GPT 头部与条目数组）、每个分区一份 `<分区名>.img` 以及 `gpt_backup.img`（备份条目数组与备份头部），按磁盘顺序显示；普通 `.bin` 成员与其他归档格式不受影响。`Formats/Gpt/GptFormatHandler.UnpackAsync` 对独立整盘镜像也切出这些镜像并保留 `gpt-partitions.tsv` 清单。
- `CpioFormatHandler` 接入 CPIO/TAR 及其压缩组合。`CpioArchive` 通过归档库读取和提取成员，`CpioArchiveEditor` 负责编辑，写入器分别位于 `Formats/Cpio/` 和 `Formats/Tar/`。
- `ArchiveBrowser` 是独立浏览入口，支持 ZIP、RAR、7z 等。格式注册表没有 RAR、7z 或 ISO 专用处理器，浏览能力不代表能直接创建固件子项目。
- 对 `.img.xz` 和 `.img.bz2`，单文件压缩处理器解出 `.img` 文件。对解压后的镜像另行检测，不把压缩流视为带分区表的归档。

## 内部职责分类

目录决定命名空间，例如 `Formats/Sparse/IO/SparseReader.cs` 使用 `UotanStudio.Firmware.Formats.Sparse.IO`。同一类型的 partial 文件放在同一职责目录，保持相同命名空间。与格式状态紧密相关的私有方法留在所属类型中，不为每个方法建立转发类。

| 格式 | 内部职责归属 |
| --- | --- |
| `Formats/Apk` | `Signing` 签名与密钥材料；根层解析、模型与重打包 |
| `Formats/Xapk` | XAPK/APKM 包集合处理器（`manifest.json`/`info.json` 外层校验、解包与重打包）；元数据聚合与签名由 `Formats/Apk` 提供 |
| `Formats/Apks` | APKS 包集合处理器；根级 `toc.pb`、`meta.sai_v1.json` 或 `meta.sai_v2.json` 之一与至少一个 APK 条目共同标识包布局；安装集解析、签名与验签由 `Formats/Apk` 提供 |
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
| `Formats/HisiFwpkg` | FWPKG 旧/新头部、镜像表、CRC16 校验与只读安全解包 |

Sparse 描述块映射，LP/Super 描述分区布局，二者不拥有目录和 inode，因此各自独立成目录；分区表探测与归一化模型归 `Formats/PartitionTable`。Zucchini 是差分协议，归 `Formats/Diff` 而非厂商容器。

NTPi 的 `Lzma2Compressor` 还处理 `NTDECOMP` 头部、长度和填充约束，因此归入 `Formats/NTPi`。

## 命名空间与调用入口

格式、共享原语与组合层的命名空间分别以 `UotanStudio.Firmware.Formats`、`UotanStudio.Firmware.Shared` 和 `UotanStudio.Firmware.Application` 开头。调用方通过 `FirmwareFormatRegistry.RegisterAll()` 发布处理器，再通过 `FormatDetector` 选择实现。
