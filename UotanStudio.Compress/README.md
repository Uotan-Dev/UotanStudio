# UotanStudio.Compress

面向 .NET 10 的通用压缩支撑类库，根命名空间为 `UotanStudio.Compress`。它拥有算法选择、压缩参数与压缩流语义：调用方只描述要用哪个格式、什么等级、压缩还是解压，由本库决定具体编码器、容器封装与并行策略，不承担归档成员、文件系统簇、OTA、启动镜像或宿主的领域语义。

`UotanStudio.Firmware` 的归档、文件系统、Payload 与启动镜像路径调用本库处理外层压缩；本库不认识这些领域结构。生产调用优先使用流/文件重载，字节数组重载只用于兼容与小块数据。

## 目录与职责

| 目录 | 命名空间 | 职责 |
| --- | --- | --- |
| `Methods/<Format>` | `UotanStudio.Compress.Methods.<Format>` | 每个格式一个目录，容纳实现能力接口的压缩方法单例与格式专用裸编解码器 |
| `Contracts` | `UotanStudio.Compress.Contracts` | 仓库内通用压缩方法能力接口族：字节/流压缩解压、增量流工厂、格式探测、块编解码 |
| `Files` | `UotanStudio.Compress.Files` | 文件级编排：文件生命周期、取消、解压大小上限、进度上报与原子发布 |
| `Detection` | `UotanStudio.Compress.Detection` | 字节数组、字节跨度与流头部的魔数识别；不根据文件名猜测 |
| `Internal` | `UotanStudio.Compress.Internal` | 等级映射、有界并行、非释放包装流，以及本库自有的叶子辅助类型 |
| `Zip` | `UotanStudio.Compress.Zip` | ZIP 容器构造/打开、条目路径规范化与可选条目/单条/总量上限 |

项目根层承载公开契约：`CompressionFormat` 枚举、`CompressionFormatInfo`、`CompressionOptions`、`CompressionFormats`、`CompressionService` 、`CompressionMethods` 与内部使用的 `CompressionException`。ZIP 容器统一经 `Zip/ZipContainer` 构造或打开，其他项目不得直接使用 `ZipArchive`/`ZipFile`。

## 压缩方法能力接口族

`Contracts/` 定义仓库内通用的压缩方法形态：每个格式以 `ICompressionMethod` 标识自身，按需实现 `IByteArrayCompressor`/`IByteArrayDecompressor`（整块缓冲）、`IStreamCompressor`/`IStreamDecompressor`（单次流式）、`IIncrementalCompressionSource`/`IIncrementalDecompressionSource`（增量流工厂）与 `IFormatDetector`（魔数探测）；裸块原语走 `IBlockCodec`。`CompressionMethods.Get(format)` 从注册表取得对应方法单例，调用方通过接口消费能力，不再依赖具体压缩类的静态成员。`IBlockCodec` 定义裸块编解码的统一形态；`Methods/<Format>/` 下的格式域裸块原语（Lz4BlockCodec、ZstdBlockCodec、Lzo1x、PuffDeflateCodec）因承载各格式特有的级别、窗口与状态返回约定，仍以各自入口对外，保持既有调用契约不变。

## 压缩能力入口

`CompressionService` 提供 `Compress`、`Decompress` 的字节数组与流重载，负责选择并调用编码器，包括有界并行与流式/非流式格式的分派。

`CompressionService.CreateCompressionStream` 与 `CreateDecompressionStream` 返回增量的编码/解码流，供调用方自己控制读取节奏：它们不施加输出上限，释放返回流会写出容器尾部但不关闭调用方流。需要一次性解压并限制展开大小的场景仍用 `Decompress(Stream, Stream, CompressionFormat, long, CancellationToken)`。构造侧支持 Gzip、Zlib、Deflate、Brotli、Lz4、Bzip2、Xz、Zstd 与 `None`；解压侧不覆盖 Lzma、Lz4Legacy 与 Lzop，压缩侧不覆盖 Xz、Lzma、Lz4Legacy 与 Lzop，这些格式只有整块入口，调用它们会得到 `NotSupportedException`。

`Methods/Lz4/Lz4BlockCodec`、`Methods/Zstd/ZstdBlockCodec`、`Methods/Lzop/Lzo1x` 与 `Methods/Deflate/PuffDeflateCodec` 是给文件系统/Payload/差分用的格式域裸原语，因 `UotanStudio.Firmware` 直接调用而保持 public；它们不属于宿主的通用压缩门面：`Lz4BlockCodec` 保持负值返回约定（目标容量不足与数据损坏是两个不同的谓词，调用方分别处理），`ZstdBlockCodec` 的簇读取由调用方声明解码长度，因此不依赖尺寸提示；它压/解两个方向都运行在运行时内置的托管 zstd 引擎（`System.IO.Compression` 的 `ZstandardEncoder`/`ZstandardDecoder`）之上，写帧前重置会话并声明源长度，使引擎收窄窗口并记录内容尺寸，而托管引擎在解码过程中不查看任何窗口上限，所以窗口上限仍由 `Methods/Zstd/ZstdFrameHeader` 的帧头读取在本库内执行。

`Files/CompressionFile` 提供 `CompressFile`、`DecompressFile`、`DecompressFileAuto`、`DetectFile`，负责文件生命周期、取消、解压大小上限、进度上报和输出的原子发布。

`CompressionFormats` 是格式名称、别名、扩展名与能力的统一来源；`Detection/CompressionDetector` 负责字节数组、字节跨度及流头部识别，流可定位时恢复原位置，不根据文件名猜测魔数。

不要在调用方复制格式列表或头部探测逻辑：名称解析、扩展名映射、能力判断与魔数识别都从上述入口获取。

## 格式或策略

| 格式或策略 | 实现入口 | 说明 |
| --- | --- | --- |
| Brotli | `Methods/Brotli/BrotliCompressor.cs` | 压缩、解压；无可靠固定魔数，需要显式格式或外部上下文 |
| LZ4 / LZ4HC | `Methods/Lz4/Lz4Compressor.cs` | 同一种 LZ4 格式；默认快速压缩，HC 通过 `CompressionOptions.Level` 选择，例如 9 或 12，无需独立解码器 |
| LZ4 Legacy | `Methods/Lz4/Lz4Compressor.cs` | 独立的 legacy 帧封装 |
| Zstandard | `Methods/Zstd/ZstdCompressor.cs` | 压缩、解压 |
| DEFLATE | `Methods/Deflate/DeflateCompressor.cs` | 原始 DEFLATE 流；不能依赖固定魔数自动识别 |
| gzip / zlib | `Methods/Gzip/GzipCompressor.cs`、`ZlibCompressor.cs` | 各自封装 DEFLATE，头部与校验语义不同 |
| LZMA / XZ | `Methods/Lzma/LzmaCompressor.cs`、`XzCompressor.cs` | LZMA 编码经 `Methods/Lzma/` 的 `Altemiq.IO.Compression.Lzma` 封装；XZ 容器与 LZMA2 分块由 `LzmaNet` 提供。`XzCompressor` 写出的 `.xz` 通过 `xz -t` 校验；解码要求流在容器声明的边界处结束，容器之后跟有无关字节会按损坏拒绝 |
| bzip2 | `Methods/Bzip2/Bzip2Compressor.cs` | 压缩、解压 |
| lzop / LZO | `Methods/Lzop/LzopCompressor.cs`、`Methods/Lzop/Lzo1x.cs` | lzop 容器与 LZO 块编码分层 |
| Zopfli | `CompressionFormats` / `CompressionService` | 兼容枚举只支持解压路由，经 gzip 读取器解码；未实现 Zopfli 压缩 |

各格式压缩方法均为 `Methods/<Format>/` 下实现能力接口的实例类（以 `Instance` 单例 / `CompressionMethods` 注册表消费），调用方统一经 `CompressionService` 与 `CompressionFile` 使用。`XzCompressor` 与 `Methods/Lzma` 只表达各自的容器/编码器契约，不解析归档成员，也不决定固件格式的块语义。

## 依赖方向

本库只引用 `UotanStudio.Hash` 项目，以及 `LZ4.Managed`、`SharpCompress`、`Altemiq.IO.Compression.Lzma`、`LzmaNet` 四个第三方包；zlib、zstd 与 gzip/deflate/Brotli 均由运行时内置的托管引擎提供，不占用包引用。

本库不得引用 `UotanStudio.Firmware`：Firmware 反过来调用本库的压缩能力，反向引用会形成程序集环。该边界由 `UotanStudio.Tests/Firmware/Architecture/CompressProjectBoundaryTests.cs` 守护，它同时校验每个源文件声明的命名空间与文件夹路径一致。

`UotanStudio.Core` 与本库是独立的低层项目。本库只引用 `UotanStudio.Diagnostics` 与 `UotanStudio.Hash`，不引用 Core，以保持压缩边界稳定。因此本库保留最小的内部流/文件实现：`Internal/ScratchFile` 提供临时刮擦路径、`Internal/ExactCopy` 提供精确字节复制、`Internal/AtomicFilePublish` 提供原子发布暂存、`Internal/ByteCountingReadStream` 与 `Internal/BoundedWriteStream` 提供计数与有界流包装。Core 中的通用实现服务于其上层消费者，不构成 Compress 的反向依赖。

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

- `UotanStudio.FileSystem/Erofs/ErofsCompression.cs`：MicroLZMA（经 `Methods/Lzma` 的 `LzmaEncoder`/`LzmaDecoder`，属性字节与取反字节由格式自己写）、带 `windowBits`/策略选择的裸 DEFLATE、无帧 LZ4 块、写入 `windowLog` 的 zstd 帧，以及按簇复用压缩上下文。本库只有容器/流级入口，没有裸块 span 编解码与这些参数。
- `UotanStudio.FileSystem/F2fs/F2fsCompression.cs` 的 zstd 解压分支：依赖 `Unwrap(source, expectedSize)` 的尺寸提示并原样返回数组，本库的 span 解压返回写入字节数，替换会静默改变数组长度。
- `BootSecurity/BootImage/Components/BootCompressor.cs` 的 `Detect`：它的魔数表与 `Detection/CompressionDetector` 有意不等价（空输入返回 `None` 而非抛异常、4 字节短路、`5D 00 00` 的裸 LZMA 判据、9 字节 lzop 魔数、额外的 `0B 0A` brotli 规则），且 `DecompressOrReturn` 依赖“未识别即原样返回”。解压分支已全部走本库。
- `VendorFirmware/NTPi/Lzma2Compressor.cs`、`VendorFirmware/SonySin/SonySinFormatHandler.cs`、`OtaDelta/Diff/StrictBrotliReadStream.cs`、`OtaDelta/Payload/**` 的 zstd 字典与 `checksumFlag`/`windowLog` 设置：分别属于 `NTDECOMP` 成帧、厂商私有 LZ、严格帧校验（拒绝尾字节与截断）与载荷字典语义，本库不提供也不应提供这些语义。puffin 局部解压已统一到本库的 `PuffDeflateCodec`。
- `OtaDelta/Diff/BinaryDeltaPatch.cs` 的 BSDIFF40/BSDF2 三流：写入与解压直连 SharpCompress 的 `BZip2Stream` 并固定 `decompressConcatenated: false`，让每段补丁流在段尾出现剩余数据时抛错——本库通用解压入口按串接语义打开（`concatenated: true`），替换会放宽对不可信补丁的防护；压缩侧参数与本库 `Bzip2Compressor` 完全一致。
- `Archive/Browsing/ArchiveBrowser.cs` 的多格式归档浏览：经 SharpCompress 归档层读取 ZIP/TAR 等容器，条目上限由浏览会话自管；外层压缩流（`.tgz`/`.txz`/`.tzst` 等）仍经 `CompressionService.Decompress` 解压。

## 许可证


`Altemiq.IO.Compression.Lzma`（MIT）提供 LZMA 编解码器，`Lzma.Net`（0BSD，XZ Utils 5.8.5 的托管移植）提供 XZ 容器与 LZMA2 分块；`LZMA-SDK` 已不再引用。两者都是纯托管实现，不引入原生依赖，符合 NativeAOT 发布要求。