# UotanStudio.Archive 项目指令

在本目录内新增或修改归档模型、解包原语、读取栈或归档浏览前读这份文件。分层与职责见同目录 `README.md`；仓库级规则、构建命令与 Git 纪律见根 `AGENTS.md`。

## 边界

- 项目引用仅限 `UotanStudio.Compress`、`UotanStudio.Core`、`UotanStudio.Diagnostics`、`UotanStudio.Hash`；另使用一个多格式归档读取包。不得反向引用固件、文件系统、Windows 映像、通信或宿主工程。
- 本库拥有归档条目模型与异常、ZIP 容器门面（`ZipContainer`）、安全解包原语、CPIO/TAR 读取栈、归档方言检测与多后端归档浏览；固件格式注册、处理器与 CPIO/TAR 写入器留在 `UotanStudio.Firmware`，文件系统簇、OTA、启动镜像与厂商容器语义留在各自上层项目。
- 每个源文件的命名空间必须由目录推导：`Models/`、`Extraction/`、`Writing/`、`Cpio/`、`Tar/`、`Zip/`、`Internal/` 分别映射到 `UotanStudio.Archive.<Area>`，根目录文件为 `UotanStudio.Archive`。
- `CpioArchiveReader`、`CpioFieldParser`、`CpioConstants`、`TarArchiveReader`、`TarHeaderChecksumStream` 与 `ArchiveFormatDetector` 是 internal，仅经 `InternalsVisibleTo` 向 `UotanStudio.Firmware`、`UotanStudio.Tests` 与 `UotanStudio.Benchmarks` 开放；不要把它们改成无约束的公开 API。
- 解包必须保持路径逃逸、符号链接祖先与绝对路径防护，所有偏移、声明长度与条目数量都按不可信输入施加有界检查，并贯穿 `CancellationToken`；临时文件创建在主机 `%TEMP%` 或经 `Core` 的临时路径，用完删除。

## 入口与行为

- `ArchiveBrowser` 提供 `SupportsPath`、`Open`、`FormatName`、`Members`、`Extract` 和 `Dispose`。`Open` 的 `maximumExpandedBytes` 默认取 `MaximumExpandedBytes`（64 GiB），限制解压临时文件、单个成员和成员累计字节数。
- ZIP 读写使用 `ZipContainer`，通过 `ZipContainerOptions` 设置上限。`ZipEndRecordRepair` 仅在库内处理 ZIP32 结束记录。调用方不得复制条目规则或直接构造 `ZipArchive`；压缩库的帧内资源包是内部例外。
- 通过 `CompressionDetector` 和 `CompressionService` 识别、解开外层压缩，不直接调用 BCL 压缩流或第三方压缩类型。
- 浏览器按解压后的文件名将 ZIP 及其应用包扩展名、RAR、7z 交给多格式读取后端。CPIO/TAR 使用本库读取栈。魔数命中仅是探测结果，不代表 `Open` 能选中后端。扩展格式时同步检查探测、路由、`ArchiveBrowser.Member` 映射与许可说明。
- 归档头/条目模型变更会影响 `UotanStudio.Firmware` 的 CPIO/TAR 处理器与测试；`ArchiveEntry` 的流式负载语义（`Data`、`DataStream`、`DataStreamFactory`、`DeclaredDataLength`）是全仓约定，不要只改一侧。

## 文档与验证

- 本库设置 `GenerateDocumentationFile` 与 `TreatWarningsAsErrors`；公共类型与成员必须有中英双语 XML 注释。
- 定向验证：

```text
dotnet build UotanStudio.Archive/UotanStudio.Archive.csproj --nologo -c Debug
dotnet build UotanStudio.slnx --no-restore --nologo -c Debug
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Firmware.ArchiveBrowserTests --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-namespace UotanStudio.Tests.Architecture --minimum-expected-tests 1
```
