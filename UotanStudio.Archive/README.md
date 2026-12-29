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

`ArchiveBrowser.SupportsPath` 检查归档和压缩扩展名，未命中时读取有限的文件头检查 ZIP、RAR 和 7z 签名。签名匹配不保证改名文件能打开。

`Open` 先用 `CompressionDetector` 和扩展名识别外层压缩，通过 `CompressionService` 解到关闭时删除的临时文件。解压后的扩展名为 `.zip`、`.apk`、`.xapk`、`.apks`、`.apkm`、`.aab`、`.hap`、`.hsp`、`.app`、`.rar` 或 `.7z` 时使用多格式读取后端。其余输入由 `ArchiveFormatDetector` 和 CPIO/TAR 读取栈处理；未识别为归档的外层压缩负载可作为单个文件浏览。

`Members` 提供成员路径、大小和类型。解压临时文件、单个成员与成员总大小默认分别限 64 GiB，可通过 `maximumExpandedBytes` 指定。成员最多 100,000 个，名称合计不超过 8,388,608 个 UTF-16 代码单元。`Extract` 通过 `CpioExtractor` 提取所选条目或目录子树。

`CpioArchiveReader`、`TarArchiveReader`、`CpioFieldParser`、`CpioConstants` 与 `ArchiveFormatDetector` 保持 internal，Firmware 的 `CpioArchive` 门面、CPIO 处理器与测试/基准通过程序集友元消费它们；不把它们当作稳定的公开契约。

## ZIP 容器

`ZipContainer` 通过 `OpenRead`、`Create`、`CreateFromDirectory`、`NormalizeEntryPath` 和 `CopyEntryTo` 提供 ZIP 读写、路径规范化与复制功能。`ZipContainerOptions` 可限制条目数量、单项与总大小；内部 `ZipEndRecordRepair` 处理未加密 ZIP32 的中央目录偏移与条目数。`ArchiveBrowser` 的 ZIP 浏览使用多格式读取后端；压缩库的资源包在帧内单独读写存储式 ZIP。

## 边界与依赖

项目引用为 `UotanStudio.Compress`、`UotanStudio.Core`、`UotanStudio.Diagnostics`、`UotanStudio.Hash`，另依赖多格式归档读取包。本库不反向引用固件、文件系统、Windows 映像、通信或宿主工程。通过 `InternalsVisibleTo` 向固件、测试和基准工程开放内部类型。

## 文档与验证

```text
dotnet build UotanStudio.Archive/UotanStudio.Archive.csproj --nologo -c Debug
dotnet build UotanStudio.slnx --no-restore --nologo -c Debug
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Firmware.ArchiveBrowserTests --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-namespace UotanStudio.Tests.Architecture --minimum-expected-tests 1
```
