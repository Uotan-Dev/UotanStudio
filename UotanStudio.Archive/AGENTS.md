# UotanStudio.Archive 项目指令

在本目录内新增或修改归档模型、解包原语、读取栈或归档浏览前读这份文件。分层与职责见同目录 `README.md`；仓库级规则、构建命令与 Git 纪律见根 `AGENTS.md`。

## 边界

- 本库只引用 `UotanStudio.Compress`、`UotanStudio.Core`、`UotanStudio.Diagnostics`、`UotanStudio.Hash` 项目与 `RecursiveAI.OneArchive` 包；不得引用 `UotanStudio.Firmware`、`UotanStudio.FileSystem`、`UotanStudio.WindowsImage`、`UotanStudio.Comm` 或宿主工程，反向引用会形成程序集环。方向由 `ProjectReferenceDirectionGuardTests` 校验。
- 本库拥有归档条目模型与异常、ZIP 容器门面（`ZipContainer`）、安全解包原语、CPIO/TAR 读取栈、归档方言检测与多后端归档浏览；固件格式注册、处理器与 CPIO/TAR 写入器留在 `UotanStudio.Firmware`，文件系统簇、OTA、启动镜像与厂商容器语义留在各自上层项目。
- 每个源文件的命名空间必须由目录推导：`Models/`、`Extraction/`、`Writing/`、`Cpio/`、`Tar/`、`Zip/`、`Internal/` 分别映射到 `UotanStudio.Archive.<Area>`，根目录文件为 `UotanStudio.Archive`。
- `CpioArchiveReader`、`CpioFieldParser`、`CpioConstants`、`TarArchiveReader`、`TarHeaderChecksumStream` 与 `ArchiveFormatDetector` 是 internal，仅经 `InternalsVisibleTo` 向 `UotanStudio.Firmware`、`UotanStudio.Tests` 与 `UotanStudio.Benchmarks` 开放；不要把它们改成无约束的公开 API。
- 解包必须保持路径逃逸、符号链接祖先与绝对路径防护，所有偏移、声明长度与条目数量都按不可信输入施加有界检查，并贯穿 `CancellationToken`；临时文件创建在主机 `%TEMP%` 或经 `Core` 的临时路径，用完删除。

## 入口与行为

- `ArchiveBrowser` 是统一归档浏览与选择性提取入口；`SupportsPath`、`Open`、`Extract`、`Member`、`FormatName`、`Dispose` 是公开契约，`MaximumExpandedBytes` 约束解压中转临时文件与枚举总量。
- `Zip/` 的 `ZipContainer`/`ZipContainerOptions`/`ZipEndRecordRepair` 是其他生产工程的唯一 ZIP 容器入口；限界校验、条目路径规范化与 EOCD 修复只留在这里，不要在调用方复制条目规则或直接构造 `ZipArchive`。`ArchiveBrowser` 的多后端 ZIP 浏览经 `RecursiveAI.OneArchive` 完成，不与 `ZipContainer` 合并；`UotanStudio.Compress` 的资源包是唯一内部例外。
- 外层压缩统一经 `UotanStudio.Compress`（`CompressionService`/`CompressionDetector`）；不要在本库直接调用 BCL 压缩流或第三方压缩类型。
- 归档读取后端由 `RecursiveAI.OneArchive` 承担（ZIP/RAR/7z/TAR/CPIO/AR/CAB/ISO/CFB/SingleStream）；CPIO/TAR 直接由本库读取栈承担。新增容器支持时先扩展本库读取栈与检测器，再更新 `ArchiveBrowser.Member` 映射与许可证说明，不要在上层复制入口。
- 归档头/条目模型变更会影响 `UotanStudio.Firmware` 的 CPIO/TAR 处理器与测试；`ArchiveEntry` 的流式负载语义（`Data`、`DataStream`、`DataStreamFactory`、`DeclaredDataLength`）是全仓约定，不要只改一侧。

## 文档与验证

- 本库设置 `GenerateDocumentationFile` 与 `TreatWarningsAsErrors`；公共类型与成员必须有中英双语 XML 注释。
- 定向验证：

```text
dotnet build UotanStudio.Archive/UotanStudio.Archive.csproj --nologo -c Debug
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Firmware.ArchiveBrowserTests --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-namespace UotanStudio.Tests.Architecture --minimum-expected-tests 1
dotnet build UotanStudio.slnx --no-restore --nologo -c Debug
```
