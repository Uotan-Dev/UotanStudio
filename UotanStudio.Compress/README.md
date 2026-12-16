# UotanStudio.Compress

面向 .NET 11 的通用压缩支撑类库，根命名空间为 `UotanStudio.Compress`。它拥有算法选择、压缩参数与压缩流语义：调用方只描述要用哪个格式、什么等级、压缩还是解压，由本库决定具体编码器、容器封装与并行策略，不承担归档成员、文件系统簇、OTA、启动镜像或宿主的领域语义。

`UotanStudio.Firmware` 的归档、文件系统、Payload 与启动镜像路径调用本库处理外层压缩；本库不认识这些领域结构。生产调用优先使用流/文件重载，字节数组重载只用于兼容与小块数据。

## 分层

根目录只承担一件事：**工厂门面**。除此之外没有任何实现，也没有任何容器子目录直接暴露在根层。

| 目录 | 命名空间 | 职责 |
| --- | --- | --- |
| 根（仅 2 个文件） | `UotanStudio.Compress` | `CompressionService` 工厂门面与 `CompressionMethods` 方法解析入口 |
| `Models/Definitions` | `UotanStudio.Compress.Models.Definitions` | 格式枚举与元数据、选项、错误码与异常：本库的领域语言 |
| `Models/Abstractions` | `UotanStudio.Compress.Models.Abstractions` | 压缩方法能力接口族与裸块编解码契约 |
| `Application/Files` | `UotanStudio.Compress.Application.Files` | 文件级编排：取消、解压大小上限、进度上报与原子发布 |
| `Application/Packs` | `UotanStudio.Compress.Application.Packs` | 资源包用例：一个资源包 = 一个 zstd 帧，帧内是存储式 ZIP |
| `Formats/Zip` | `UotanStudio.Compress.Formats.Zip` | ZIP 容器编解码：构造、打开、条目路径规范化与上限 |
| `Formats/Detection` | `UotanStudio.Compress.Formats.Detection` | 字节、跨度与流头部的魔数识别，不按扩展名猜测 |
| `Processor/<Format>` | `UotanStudio.Compress.Processor.<Format>` | 每格式一个目录：能力方法单例与格式专用裸编解码器 |
| `Shared/<Area>` | `UotanStudio.Compress.Shared.<Area>` | 跨格式技术原语：`Streams`、`Buffers`、`Concurrency`、`IO`、`Codecs` |

依赖方向固定，且由 `CompressArchitectureGuardTests` 冻结：

```text
根门面 → Application → Formats → Processor → Shared → Models → 基础能力
```

规则要点：

- `Models/` 不依赖任何实现层，只描述契约与取值。
- `Processor/<Format>` 之间互不引用；跨格式共性下沉到 `Shared/`，只有单一格式使用的类型留在该格式目录。
- `Shared/` 不得反向引用 `Processor/`、`Formats/` 或 `Application/`。
- 新增或移动目录必须同步命名空间：除 `Properties/` 外，每个源文件的命名空间由目录推导。

## 压缩方法能力接口族

`Models/Abstractions` 定义仓库内通用的压缩方法形态：每个格式以 `ICompressionMethod` 标识自身，按需实现 `IByteArrayCompressor`/`IByteArrayDecompressor`（整块缓冲）、`IStreamCompressor`/`IStreamDecompressor`（单次流式）、`IIncrementalCompressionSource`/`IIncrementalDecompressionSource`（增量流工厂）、`IFormatDetector`（魔数探测）与 `IBlockCodec`（面向 span 的裸块编解码）。其中 `IFormatDetector` 与 `IBlockCodec` 目前只有接口定义、仓库内没有任何格式实现；魔数探测的实际入口是各编码器的静态 `Is*Format` 与 `Formats/Detection/CompressionDetector`。

`CompressionMethods.Get(format)` 从注册表取得对应方法单例，调用方通过接口消费能力。`Processor/<Format>/` 下的格式域裸块原语（`Lz4BlockCodec`、`ZstdBlockCodec`、`Lzo1x`、`PuffDeflateCodec`、`KiteDeflateCodec`）承载各格式特有的级别、窗口与状态返回约定，以各自入口对外。

## 压缩能力入口

`CompressionService` 提供 `Compress`、`Decompress` 的字节数组与流重载，负责选择并调用编码器，包括有界并行与流式/非流式格式的分派。

`CompressionService.CreateCompressionStream` 与 `CreateDecompressionStream` 返回增量的编码/解码流，供调用方自己控制读取节奏：它们不施加输出上限，释放返回流会写出容器尾部但不关闭调用方流。需要一次性解压并限制展开大小的场景仍用 `Decompress(Stream, Stream, CompressionFormat, long, CancellationToken)`。构造侧支持 Gzip、Zlib、Deflate、Brotli、Lz4、Bzip2、Zstd 与 `None`；解压侧不覆盖 Lzma、Lz4Legacy 与 Lzop，Zopfli 因产出即 gzip 流而经 gzip 读取器解码；Zopfli、Xz、Lzma、Lz4Legacy 与 Lzop 没有增量写出器，调用构造入口会得到 `NotSupportedException`；需要一次性写出这些容器时用 `Compress(Stream, Stream, CompressionFormat, CompressionOptions)`，其中 XZ 直接委派给 `XzCompressor` 的流式写出，本库不做临时文件暂存。Zopfli 是整段载荷算法（编码器在全量输入上重排块），比内置 gzip 编码器慢约两个数量级，等待用户界面的调用方应改用 `ZopfliCompressor.CompressAsync` 或 `CompressionFile.CompressFileAsync`。

`Processor/Lz4/Lz4BlockCodec`、`Processor/Zstd/ZstdBlockCodec`、`Processor/Lzop/Lzo1x`、`Processor/Deflate/PuffDeflateCodec` 与 `Processor/KiteDeflate/KiteDeflateCodec` 是给文件系统/Payload/差分用的格式域裸原语，因 `UotanStudio.Firmware` 与 `UotanStudio.FileSystem` 直接调用而保持 public；它们不属于宿主的通用压缩门面：`Lz4BlockCodec` 保持负值返回约定（目标容量不足与数据损坏是两个不同的谓词，调用方分别处理），`ZstdBlockCodec` 的簇读取由调用方声明解码长度，因此不依赖尺寸提示；它压/解两个方向都运行在运行时内置的托管 zstd 引擎（`System.IO.Compression` 的 `ZstandardEncoder`/`ZstandardDecoder`）之上，写帧前重置会话并声明源长度，使引擎收窄窗口并记录内容尺寸，而托管引擎在解码过程中不查看任何窗口上限，所以窗口上限仍由 `Processor/Zstd/ZstdFrameHeader` 的帧头读取在本库内执行。

`KiteDeflateCodec` 按 erofs-utils `kite_deflate` 的定长输出语义工作：`Compress` 返回写入字节数并给出本次吃掉的 `consumed`，目标预算不足时 `consumed` 小于源长度，调用方必须把 `consumed != source.Length` 当作「帧放不下」而不是成功；`MaximumOutputSize` 给出保证整段被编码的保守上界。它只产出原始 DEFLATE 流，没有解压入口，解压仍由 `DeflateStream` 或格式自身承担。

`Application/Files/CompressionFile` 提供 `CompressFile`、`CompressFileAsync`、`DecompressFile`、`DecompressFileAuto`、`DetectFile`，负责文件生命周期、取消、解压大小上限、进度上报和输出的原子发布；`CompressFileAsync` 把同步的纯 CPU 编码放到线程池，语义与同步重载完全一致。

`Models/Definitions/CompressionFormats` 是格式名称、别名、扩展名与能力的统一来源；`Formats/Detection/CompressionDetector` 负责字节数组、字节跨度及流头部识别，流可定位时恢复原位置，不根据文件名猜测魔数。

不要在调用方复制格式列表或头部探测逻辑：名称解析、扩展名映射、能力判断与魔数识别都从上述入口获取。

## 格式或策略

| 格式或策略 | 实现入口 | 说明 |
| --- | --- | --- |
| Brotli | `Processor/Brotli/BrotliCompressor.cs` | 压缩、解压；无可靠固定魔数，需要显式格式或外部上下文 |
| LZ4 / LZ4HC | `Processor/Lz4/Lz4Compressor.cs` | 同一种 LZ4 格式；默认快速压缩，HC 通过 `CompressionOptions.Level` 选择，例如 9 或 12，无需独立解码器 |
| LZ4 Legacy | `Processor/Lz4/Lz4Compressor.cs` | 独立的 legacy 帧封装 |
| Zstandard | `Processor/Zstd/ZstdCompressor.cs` | 压缩、解压 |
| DEFLATE | `Processor/Deflate/DeflateCompressor.cs` | 原始 DEFLATE 流；不能依赖固定魔数自动识别 |
| gzip / zlib | `Processor/Gzip/GzipCompressor.cs`、`ZlibCompressor.cs` | 各自封装 DEFLATE，头部与校验语义不同 |
| LZMA / XZ | `Processor/Lzma/LzmaCompressor.cs`、`Processor/Xz/XzCompressor.cs` | 两种容器统一由 `Lzma.Net` 提供：`LzmaCompressor` 产出并读取 `.lzma`（LZMA-alone）帧，`XzCompressor` 产出并读取 `.xz` 容器（含 LZMA2 分块），`Processor/Lzma/` 下的裸编码器/解码器同样基于 `Lzma.Net`（代码内导入别名 `XZ`）。`XzCompressor` 写出的 `.xz` 通过 `xz -t` 校验；解码要求流在容器声明的边界处结束，容器之后跟有无关字节会按损坏拒绝 |
| bzip2 | `Processor/Bzip2/Bzip2Compressor.cs` | 压缩、解压 |
| lzop / LZO | `Processor/Lzop/LzopCompressor.cs`、`Lzo1x.cs` | lzop 容器与 LZO 块编码分层 |
| Zopfli | `Processor/Zopfli/ZopfliCompressor.cs` | 压缩走托管 `ZopfliSharp` 移植（反复重试块切分，输出为普通 gzip 流），解压仍经 gzip 读取器；没有增量写出器，`CompressionOptions.ZopfliIterations` 默认 15 |

各格式压缩方法均为 `Processor/<Format>/` 下实现能力接口的实例类（以 `Instance` 单例 / `CompressionMethods` 注册表消费），调用方统一经 `CompressionService` 与 `CompressionFile` 使用。`XzCompressor` 与 `Processor/Lzma` 只表达各自的容器/编码器契约，不解析归档成员，也不决定固件格式的块语义。

## 依赖方向

本库只引用 `UotanStudio.Hash` 与 `UotanStudio.Diagnostics` 项目，以及 `SharpCompress`、`Lzma.Net`、`ZopfliSharp` 三个第三方包；LZ4 块、标准帧与 legacy 帧编解码已 vendored 在 `Processor/Lz4`（BSD-2，见同目录 `LICENSE.txt`/`VENDOR.md`）；zlib、zstd 与 gzip/deflate/Brotli 均由运行时内置的托管引擎提供，不占用包引用。`SharpCompress` 现在只剩一个用途：`UotanStudio.Firmware` 的 IMGDIFF2 应用端需要逐字节复现补丁记录的 DEFLATE 输出（实测在记录夹具上 SharpCompress level 6 产出 86 字节，而内置 `DeflateStream` 产出 160 字节，会撑破目标缓冲区），该位点经传递依赖使用本库的包引用。

本库不得引用 `UotanStudio.Firmware`：Firmware 反过来调用本库的压缩能力，反向引用会形成程序集环。该边界由 `UotanStudio.Tests/Architecture/ProjectReferenceDirectionGuardTests.cs` 守护。

`UotanStudio.Core` 与本库是独立的低层项目。本库不引用 Core，以保持压缩边界稳定。因此本库保留最小的内部流/文件实现（现位于 `Shared/IO` 与 `Shared/Streams`）：`ScratchFile` 提供临时刮擦路径、`ExactCopy` 提供精确字节复制、`AtomicFilePublish` 提供原子发布暂存、`ByteCountingReadStream` 与 `BoundedWriteStream` 提供计数与有界流包装。Core 中的通用实现服务于其上层消费者，不构成 Compress 的反向依赖。

## 不在此项目内

下列领域封装留在 `UotanStudio.Firmware`，本库不复制其语义：

- SquashFS、EROFS、F2FS 的块级压缩簇封装（`UotanStudio.FileSystem/Squashfs/SquashfsDecompression.cs`、`UotanStudio.FileSystem/Erofs/ErofsCompression.cs`、`UotanStudio.FileSystem/F2fs/F2fsCompression.cs`）。
- boot 镜像组件封装（`BootSecurity/BootImage/Components/BootCompressor.cs`）。
- Payload 压缩操作（`OtaDelta/Payload/**`）。
- `.cpio.gz`、`.tar.xz` 等归档与压缩组合（`Archive/**`）。
- NTPi 的 `Lzma2Compressor`，它还处理 `NTDECOMP` 头部约束。
- `.dz` 厂商容器。
- 格式处理器 `CompressFormatHandler`，位于 `UotanStudio.Firmware.Application.Formats`，实现 `IFormatHandler` 并走 `UotanStudio.Core.Repacking.RepackMetadata`，属于固件的组合层。

下列固件路径直接使用第三方编码器或自带实现，不是因为漏接本库，而是本库当前不提供它们需要的控制；改动前请先确认这些前提仍然成立：

- `UotanStudio.FileSystem/Erofs/ErofsCompression.cs`：MicroLZMA（经 `Processor/Lzma` 的 `LzmaEncoder`/`LzmaDecoder`，属性字节与取反字节由格式自己写）、带 `windowBits`/策略选择的裸 DEFLATE、无帧 LZ4 块、写入 `windowLog` 的 zstd 帧，以及按簇复用压缩上下文。本库只有容器/流级入口，没有裸块 span 编解码与这些参数。
- `UotanStudio.FileSystem/F2fs/F2fsCompression.cs` 的 zstd 解压分支：依赖 `Unwrap(source, expectedSize)` 的尺寸提示并原样返回数组，本库的 span 解压返回写入字节数，替换会静默改变数组长度。
- `BootSecurity/BootImage/Components/BootCompressor.cs` 的 `Detect`：它的魔数表与 `Formats/Detection/CompressionDetector` 有意不等价（空输入返回 `None` 而非抛异常、4 字节短路、`5D 00 00` 的裸 LZMA 判据、9 字节 lzop 魔数、额外的 `0B 0A` brotli 规则），且 `DecompressOrReturn` 依赖“未识别即原样返回”。解压分支已全部走本库。
- `VendorFirmware/NTPi/Lzma2Compressor.cs`、`VendorFirmware/SonySin/SonySinFormatHandler.cs`、`OtaDelta/Diff/StrictBrotliReadStream.cs`、`OtaDelta/Payload/**` 的 zstd 字典与 `checksumFlag`/`windowLog` 设置：分别属于 `NTDECOMP` 成帧、厂商私有 LZ、严格帧校验（拒绝尾字节与截断）与载荷字典语义，本库不提供也不应提供这些语义。puffin 局部解压已统一到本库的 `PuffDeflateCodec`。
- `Formats/Cpio/ArchiveBrowser.cs`（位于 `UotanStudio.Firmware`）的多格式归档浏览：经 `RecursiveAI.OneArchive` 归档层读取 ZIP/RAR/7z/TAR/CPIO/AR/CAB/ISO 等容器，条目上限由浏览会话自管；外层压缩流（`.tgz`/`.txz`/`.tzst` 等）仍经 `CompressionService.Decompress` 解压。该浏览入口不属于本库，本库仍只负责通用压缩与容器编解码。

## bzip2 与多线程

bzip2 编解码由本库内的 vendored 实现承担，源码位于 `Processor/Bzip2/Internal/`（取自 SharpZipLib v1.4.2 的 BZip2 与 Checksum 子集，MIT，许可证见该目录的 `LICENSE.txt`）。`Bzip2Compressor` 在其上提供三项能力：

- 单流：消费方不传并行度时写出一个标准 `BZh9` 流，输出与上游 SharpZipLib 及参考 bzip2 工具逐字节一致。
- 多线程：`CompressionOptions.MaxDegreeOfParallelism` 大于 1 且输入至少含两个 1 MiB 块时，按 `ParallelCompression.DefaultChunkSize` 切块，每块在线程池上编码为独立 bzip2 流并按块序拼接；8 物理核实测约为串行的 4.3 至 6.3 倍，输出约大 1%，每块独立解码已验证无损。
- 串接解码：`CreateDecompressionStream` 与 `Decompress` 自动遍历拼接后的多个流；`Bzip2Compressor.CreateStrictDecompressionStream` 则只解首个流并在其尾部停止，把尾随字节留给调用方校验——不可信补丁流必须用后者，否则段尾的多余数据会被当成第二个流静默解码。

`BinaryDeltaPatch` 的 BSDIFF40/BSDF2 三流经上述入口处理：写入经 `CreateCompressionStream`，读取经 `CreateStrictDecompressionStream`，因此段尾存在剩余数据时会失败，不可信补丁的防护保持严格。

## 许可证

bzip2 的实现是本库内的 vendored 源码（SharpZipLib v1.4.2，MIT），许可证见 `Processor/Bzip2/Internal/LICENSE.txt`。

LZMA 编解码器全部由 `Lzma.Net`（0BSD，XZ Utils 5.8.5 的纯托管移植，无原生依赖、无 P/Invoke）提供，覆盖 `.lzma`（LZMA-alone）、MicroLZMA、XZ 容器与 LZMA2 分块；`ZopfliSharp`（Apache-2.0，Google Zopfli 的纯 C# 移植）提供 Zopfli 编码，采取与参考 C 实现逐字节一致的重新打包策略。两者都是纯托管实现，不引入原生依赖，符合 NativeAOT 发布要求。

`Processor/KiteDeflate` 是 erofs-utils `lib/kite_deflate.c`（GPL-2.0+ OR MIT，Copyright (C) 2023 Alibaba Cloud / Gao Xiang）的 C# 移植，按上游双许可选择 MIT，文件头保留出处。移植目标是相同输入、等级、字典与输出预算下与上游逐字节一致；夹具由 hash 固定的 C 参考实现生成（`UotanStudio.Tests/TestData/KiteDeflate/vectors.json`）。
