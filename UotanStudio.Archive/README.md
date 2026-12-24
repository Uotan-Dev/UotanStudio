# UotanStudio.Archive

面向 .NET 11 的归档支撑类库，根命名空间为 `UotanStudio.Archive`。它拥有归档条目模型、归档异常、ZIP 容器门面、安全解包原语、CPIO/TAR 读取栈、归档格式检测与多后端归档浏览；不拥有固件格式处理器、CPIO/TAR 写入器、文件系统语义或宿主交互。

## 分层

| 目录 | 命名空间 | 职责 |
| --- | --- | --- |
| `Models/` | `UotanStudio.Archive.Models` | 归档条目 `ArchiveEntry`、元数据 `ArchiveEntryMetadata`、方言 `ArchiveFormat` 与条目类型 `CpioFileType` |
| `Extraction/` | `UotanStudio.Archive.Extraction` | 安全解包：`CpioExtractor`、`ExtractOptions`、`AbsolutePathPolicy` |
| `Writing/` | `UotanStudio.Archive.Writing` | 写入选项 `WriteOptions` |
| `Cpio/` | `UotanStudio.Archive.Cpio` | CPIO 读取栈：`CpioArchiveReader`、`CpioFieldParser`、`CpioConstants` |
| `Tar/` | `UotanStudio.Archive.Tar` | TAR 读取栈：`TarArchiveReader`、`TarHeaderChecksumStream` |
| `Zip/` | `UotanStudio.Archive.Zip` | ZIP 容器门面：`ZipContainer`、`ZipContainerOptions`、`ZipEndRecordRepair` |
| `Internal/` | `UotanStudio.Archive.Internal` | 解包路径模式匹配 `PathPatternMatcher` |
| 根 | `UotanStudio.Archive` | 归档异常、`ArchiveFormatDetector` 与 `ArchiveBrowser` |

## 归档浏览

`ArchiveBrowser` 列出并选择性提取归档成员或单文件压缩负载，不把负载整体物化到内存。`SupportsPath` 只按相伴的扩展名与有界魔数嗅探（ZIP/RAR/7z）判定；`Open` 先用 `CompressionDetector` 与扩展名识别外层压缩，经 `CompressionService` 解压至有容量上限的临时文件，再交给 `ArchiveFormatDetector` 与 CPIO/TAR 读取栈，或经 `RecursiveAI.OneArchive` 读取 ZIP（含 APK/HAP/HSP/APP 等基于 ZIP 的包）、RAR（含 RAR5）、7z、TAR、CPIO、AR、CAB 与 ISO。`Extract` 经 `CpioExtractor` 将选中条目或目录子树安全写入目标目录。

`CpioArchiveReader`、`TarArchiveReader`、`CpioFieldParser`、`CpioConstants` 与 `ArchiveFormatDetector` 保持 internal，Firmware 的 `CpioArchive` 门面、CPIO 处理器与测试/基准通过程序集友元消费它们；不把它们当作稳定的公开契约。

## ZIP 容器

`ZipContainer` 为全仓提供唯一的 ZIP 构造、打开、条目路径规范化、复制与读取上限门面（`ZipArchive` 仍由 BCL 提供）；`ZipContainerOptions` 约束条目数与条目/总大小，`ZipEndRecordRepair` 修复未加密 ZIP32 的中央目录偏移与条目数。该目录只依赖 BCL（`System.IO.Compression`、`System.Buffers`），由 Firmware、Pipeline、Comm、DD 与宿主消费；`ArchiveBrowser` 的多后端 ZIP 浏览经 `RecursiveAI.OneArchive` 完成，不经过 `ZipContainer`。`UotanStudio.Compress` 的资源包实现是唯一内部例外，直接使用 BCL `ZipArchive` 读写帧内存储式 ZIP。

## 边界与依赖

本库引用 `UotanStudio.Compress`、`UotanStudio.Core`、`UotanStudio.Diagnostics`、`UotanStudio.Hash` 项目与 `RecursiveAI.OneArchive` 包（版本由 `Directory.Packages.props` 集中管理）。`UotanStudio.Firmware`、`UotanStudio.DD` 引用本库，Firmware 保留固件格式处理器与 CPIO/TAR 写入器；本库不得引用 Firmware、FileSystem、WindowsImage、Comm 或宿主机工程。

`UotanStudio.Core` 向本库开放 `ProgressThrottle`、`EntryCountProgress` 与 `FileExtraction` 的 `InternalsVisibleTo`；本库只向 Firmware、Tests 与 Benchmarks 开放内部类型。

## 文档与验证

```text
dotnet build UotanStudio.Archive/UotanStudio.Archive.csproj --nologo -c Debug
dotnet build UotanStudio.slnx --no-restore --nologo -c Debug
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Firmware.ArchiveBrowserTests --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-namespace UotanStudio.Tests.Architecture --minimum-expected-tests 1
```
