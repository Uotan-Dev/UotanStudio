# UotanStudio.Compress 项目指令

在本目录内新增或修改压缩/解压能力前读这份文件。分层表、职责与格式表见同目录 `README.md`；仓库级规则、构建命令与 Git 纪律见根 `AGENTS.md`。

## 边界

- 本库只引用 `UotanStudio.Hash` 与 `UotanStudio.Diagnostics`，不得引用 `UotanStudio.Firmware` 或任何上层项目；反向引用会形成程序集环。该方向由 `UotanStudio.Tests/Architecture/ProjectReferenceDirectionGuardTests.cs` 校验。
- 根层只放工厂门面：`CompressionService` 与 `CompressionMethods`。不要在根层新增实现、容器或工具类；`Zip/`、`Packs/`、`Methods/`、`Internal/` 这类目录不得再直接出现在根层。
- 每个源文件的命名空间必须由目录推导，`Properties/` 除外：
  - `Models/Definitions/` → `UotanStudio.Compress.Models.Definitions`
  - `Models/Abstractions/` → `UotanStudio.Compress.Models.Abstractions`
  - `Application/<Area>/` → `UotanStudio.Compress.Application.<Area>`
  - `Formats/<Area>/` → `UotanStudio.Compress.Formats.<Area>`
  - `Processor/<Format>/` → `UotanStudio.Compress.Processor.<Format>`（`Processor/` 根下的文件为 `UotanStudio.Compress.Processor`）
  - `Shared/<Area>/` → `UotanStudio.Compress.Shared.<Area>`
  不要移动目录后留下旧命名空间。
- 本库只拥有通用算法选择、压缩参数、流与文件编排、容器编解码；归档成员、文件系统簇、OTA、启动镜像、厂商容器语义留在 `UotanStudio.Firmware`，不要在这里复制。
- 通用压缩只在 `UotanStudio.Compress` 内实现：其他生产工程不得直接 `new GZipStream`、`DeflateStream`、`ZLibStream` 或 `BrotliStream`，必须经本库门面。保留的 BCL 例外与理由集中登记在本文件与 `README.md` 的例外一节——原登记处 `CompressionImplementationBoundaryTests.cs` 在仓库中已不存在，当前没有针对该边界允许列表的守卫测试，新增例外只能靠评审与文档同步。第三方编解码库（`LZ4.Managed`、`SharpCompress`、`Lzma.Net`）是本库的实现细节，生产工程不得直连其类型；固件格式域直接使用第三方编码器的路径与理由登记在 `README.md` 的例外一节。`SharpCompress` 目前唯一的存留理由是 IMGDIFF2 应用端要逐字节复现补丁记录的 DEFLATE 输出（`UotanStudio.Firmware/Formats/Diff/ImageDeltaPatch.cs`，实测内置 `DeflateStream` 在记录夹具上产出 160 字节而补丁记录 87/86 字节）；除此之外的归档浏览已改由 `RecursiveAI.OneArchive` 承担。
- ZIP 容器的构造与打开统一经 `Formats/Zip/ZipContainer`；其他生产工程不得直接 `new ZipArchive` 或调用 `ZipFile.Open*`，条目路径规范化与可选上限由该门面提供；该边界目前没有守卫测试（`ContainerBoundaryGuardTests` 在仓库中不存在），`UotanStudio.Tests/Compress/ZipContainerTests.cs` 只覆盖门面自身行为。

## 分层

依赖方向固定为 `根门面 → Application → Formats → Processor → Shared → Models`，由 `CompressArchitectureGuardTests` 冻结。

- `Models/` 只描述契约与取值，不依赖任何实现层。
- `Processor/<Format>` 之间互不引用；跨格式共性下沉到 `Shared/`，只服务单一格式的类型留在该格式目录。
- `Shared/` 不得反向引用 `Processor/`、`Formats/` 或 `Application/`。
- 新增格式：在 `Processor/<Format>/` 下实现能力接口并以 `Instance` 单例暴露，在 `Processor/Registry` 登记，同时在 `Models/Definitions/CompressionFormats` 增加名称、别名、扩展名、魔数与能力条目。

## 入口与行为

- 公共契约以 `Models/Abstractions/` 下的压缩方法能力接口族、`CompressionMethods` 注册表、`CompressionService`、`Application/Files/CompressionFile`、`Models/Definitions/CompressionFormats`、`Formats/Detection/CompressionDetector` 为准。各格式方法以 `Processor/<Format>/` 实现接口并通过 `Instance` 单例消费；不得在新代码中引用具体压缩类的静态成员。不要在调用方复制格式名称、别名、扩展名、能力判断或魔数探测；`CompressionFormats` 是唯一来源。
- `CreateCompressionStream` / `CreateDecompressionStream` 返回增量流，不施加输出上限，释放时只写容器尾部、不关闭调用方流。需要一次性解压并限制展开大小时使用带 `long` 上限的 `Decompress` 重载。
- 文件级操作必须保留取消、进度、解压大小上限与临时文件原子发布；不要为了简化而把整文件读入内存。失败时保留原目标内容。
- `Processor/Lz4/Lz4BlockCodec`、`Processor/Zstd/ZstdBlockCodec`、`Processor/Lzop/Lzo1x`、`Processor/Deflate/PuffDeflateCodec` 与 `Processor/KiteDeflate/KiteDeflateCodec` 是给固件与文件系统格式域（`UotanStudio.Firmware`、`UotanStudio.FileSystem`）使用的格式域原语，因这些上层项目需要直接调用而保持 public；它们不是宿主可用的通用压缩门面，宿主仍应走 `CompressionService`/`CompressionFile`。本库不对任何生产项目开放 `InternalsVisibleTo`（仅测试与基准）。
- 现有格式入口的能力差异（哪些格式只有整块入口、哪些返回 `NotSupportedException`）是当前契约；改动前先读 README 的“压缩能力入口”，不要用“补一个重载”掩盖。

## 文档与验证

- 本库设置 `GenerateDocumentationFile` 与 `TreatWarningsAsErrors`；公共类型和成员必须有中英双语 XML 注释，缺注释直接构建失败。
- 定向验证：

```text
dotnet build UotanStudio.Compress/UotanStudio.Compress.csproj --nologo
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Architecture.CompressArchitectureGuardTests --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Architecture.NamespaceOwnershipGuardTests --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Architecture.ProjectReferenceDirectionGuardTests --minimum-expected-tests 1
```
