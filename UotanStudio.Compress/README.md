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
| `Processor/<Format>` | `UotanStudio.Compress.Processor.<Format>` | 每格式一个目录：能力方法单例与格式专用裸编解码器 |
| `Shared/<Area>` | `UotanStudio.Compress.Shared.<Area>` | 跨格式技术原语：`Streams`、`Buffers`、`Concurrency`、`IO`、`Codecs` 与 `Detection` |

依赖方向固定，且由 `CompressArchitectureGuardTests` 冻结：

```text
根门面 → Application → Processor → Shared → Models → 基础能力
```

规则要点：

- `Models/` 不依赖任何实现层，只描述契约与取值。
- `Processor/<Format>` 之间互不引用；跨格式共性下沉到 `Shared/`，只有单一格式使用的类型留在该格式目录。
- `Shared/` 不得反向引用 `Processor/` 或 `Application/`。
- 新增或移动目录必须同步命名空间：除 `Properties/` 外，每个源文件的命名空间由目录推导。

## 压缩方法能力接口族

`Models/Abstractions` 定义仓库内通用的压缩方法形态：每个格式以 `ICompressionMethod` 标识自身，按需实现 `IByteArrayCompressor`/`IByteArrayDecompressor`（整块缓冲）、`IStreamCompressor`/`IStreamDecompressor`（单次流式）、`IIncrementalCompressionSource`/`IIncrementalDecompressionSource`（增量流工厂）、`IFormatDetector`（魔数探测）与 `IBlockCodec`（面向 span 的裸块编解码）。其中 `IFormatDetector` 与 `IBlockCodec` 目前只有接口定义、仓库内没有任何格式实现；魔数探测的实际入口是各编码器的静态 `Is*Format` 与 `Shared/Detection/CompressionDetector`，二者都从 `CompressionFormats.Magic` 读取已注册的魔数（LZMA/zlib 启发式与 Brotli 短签名除外）。

`CompressionMethods.Get(format)` 从注册表取得对应方法单例，调用方通过接口消费能力。`Processor/<Format>/` 下的格式域裸块原语（`Lz4BlockCodec`、`ZstdBlockCodec`、`Lzo1x`、`PuffDeflateCodec`、`KiteDeflateCodec`）承载各格式特有的级别、窗口与状态返回约定，以各自入口对外。

## 压缩能力入口

`CompressionService` 提供 `Compress`、`Decompress` 的字节数组与流重载，负责选择并调用编码器，包括有界并行与流式/非流式格式的分派。

`CompressionService.CreateCompressionStream` 与 `CreateDecompressionStream` 返回增量的编码/解码流，供调用方自己控制读取节奏：它们不施加输出上限，释放返回流会写出容器尾部但不关闭调用方流。需要一次性解压并限制展开大小的场景仍用 `Decompress(Stream, Stream, CompressionFormat, long, CancellationToken)`。构造侧支持 Gzip、Zlib、Deflate、Brotli、Lz4、Bzip2、Zstd 与 `None`；解压侧不覆盖 Lzma、Lz4Legacy 与 Lzop，Zopfli 因产出即 gzip 流而经 gzip 读取器解码；Zopfli、Xz、Lzma、Lz4Legacy 与 Lzop 没有增量写出器，调用构造入口会得到 `NotSupportedException`；需要一次性写出这些容器时用 `Compress(Stream, Stream, CompressionFormat, CompressionOptions)`，其中 XZ 直接委派给 `XzCompressor` 的流式写出，本库不做临时文件暂存。Zopfli 是整段载荷算法（编码器在全量输入上重排块），比内置 gzip 编码器慢约两个数量级，等待用户界面的调用方应改用 `ZopfliCompressor.CompressAsync` 或 `CompressionFile.CompressFileAsync`。

`Processor/Lz4/Lz4BlockCodec`、`Processor/Zstd/ZstdBlockCodec`、`Processor/Lzop/Lzo1x`、`Processor/Deflate/PuffDeflateCodec` 与 `Processor/KiteDeflate/KiteDeflateCodec` 是给文件系统/Payload/差分用的格式域裸原语，因 `UotanStudio.Firmware` 与 `UotanStudio.FileSystem` 直接调用而保持 public；它们不属于宿主的通用压缩门面：`Lz4BlockCodec` 保持负值返回约定（目标容量不足与数据损坏是两个不同的谓词，调用方分别处理），`ZstdBlockCodec` 的簇读取由调用方声明解码长度，因此不依赖尺寸提示；它压/解两个方向都运行在运行时内置的托管 zstd 引擎（`System.IO.Compression` 的 `ZstandardEncoder`/`ZstandardDecoder`）之上，写帧前重置会话并声明源长度，使引擎收窄窗口并记录内容尺寸，而托管引擎在解码过程中不查看任何窗口上限，所以窗口上限仍由 `Processor/Zstd/ZstdFrameHeader` 的帧头读取在本库内执行。

`KiteDeflateCodec` 按定长输出语义工作：`Compress` 返回写入字节数并给出本次吃掉的 `consumed`，目标预算不足时 `consumed` 小于源长度，调用方必须把 `consumed != source.Length` 当作「帧放不下」而不是成功；`MaximumOutputSize` 给出保证整段被编码的保守上界。它只产出原始 DEFLATE 流，没有解压入口；解码使用 `RawDeflateCodec` 或格式自身的流读取逻辑。

`Application/Files/CompressionFile` 提供 `CompressFile`、`CompressFileAsync`、`DecompressFile`、`DecompressFileAuto`、`DetectFile`，负责文件生命周期、取消、解压大小上限、进度上报和输出的原子发布；`CompressFileAsync` 把同步的纯 CPU 编码放到线程池，语义与同步重载完全一致。

`Models/Definitions/CompressionFormats` 是格式名称、别名、扩展名与能力的统一来源；`Shared/Detection/CompressionDetector` 负责字节数组、字节跨度及流头部识别，流可定位时恢复原位置，不根据文件名猜测魔数。

不要在调用方复制格式列表或头部探测逻辑：名称解析、扩展名映射、能力判断与魔数识别都从上述入口获取。

## 格式或策略

| 格式或策略 | 实现入口 | 说明 |
| --- | --- | --- |
| Brotli | `Processor/Brotli/BrotliCompressor.cs` | 压缩、解压；无可靠固定魔数，需要显式格式或外部上下文 |
| LZ4 / LZ4HC | `Processor/Lz4/Lz4Compressor.cs` | 同一种 LZ4 格式，底层由 `LZ4.Managed` 包提供；默认快速压缩，HC 通过 `CompressionOptions.Level` 选择，例如 9 或 12，无需独立解码器 |
| LZ4 Legacy | `Processor/Lz4/LZ4LegacyFrame.cs`（经 `Lz4Compressor` 分派） | 独立的 legacy 帧封装：8 MiB 块、小端 4 字节长度前缀、可选零长度结束标记 |
| Zstandard | `Processor/Zstd/ZstdCompressor.cs` | 压缩、解压 |
| DEFLATE | `Processor/Deflate/DeflateCompressor.cs` | 原始 DEFLATE 流；不能依赖固定魔数自动识别 |
| gzip / zlib | `Processor/Gzip/GzipCompressor.cs`、`ZlibCompressor.cs` | 各自封装 DEFLATE，头部与校验语义不同 |
| LZMA / XZ | `Processor/Lzma/LzmaCompressor.cs`、`Processor/Xz/XzCompressor.cs` | 两种容器统一由托管 LZMA 编解码器提供：`LzmaCompressor` 产出并读取 `.lzma`（LZMA-alone）帧，`XzCompressor` 产出并读取 `.xz` 容器（含 LZMA2 分块），`Processor/Lzma/` 下的裸编码器/解码器同样基于同一托管实现（代码内导入别名 `XZ`）。解码要求流在容器声明的边界处结束，容器之后跟有无关字节会按损坏拒绝 |
| bzip2 | `Processor/Bzip2/Bzip2Compressor.cs` | 压缩、解压 |
| lzop / LZO | `Processor/Lzop/LzopCompressor.cs`、`Lzo1x.cs` | lzop 容器与 LZO 块编码分层 |
| Zopfli | `Processor/Zopfli/ZopfliCompressor.cs` | 压缩走托管 Zopfli 编码器（反复重试块切分，输出为普通 gzip 流），解压仍经 gzip 读取器；没有增量写出器，`CompressionOptions.ZopfliIterations` 默认 15 |
| Xpress / Xpress Huffman / LZX | `Processor/Xpress/XpressCodec.cs`、`Processor/Lzx/LzxCodec.cs` | Windows 映像块解码，基于托管实现，供 WIM/ESD 读取使用 |
| LZMS | `Processor/Lzms/LzmsDecoder.cs`、`LzmsEncoder.cs`、`LzmsBufferCodec.cs` | Windows WIM/ESD 的 LZMS 编解码与缓冲格式，独立托管实现 |

各格式压缩方法均为 `Processor/<Format>/` 下实现能力接口的实例类（以 `Instance` 单例 / `CompressionMethods` 注册表消费），调用方统一经 `CompressionService` 与 `CompressionFile` 使用。`XzCompressor` 与 `Processor/Lzma` 只表达各自的容器/编码器契约，不解析归档成员，也不决定固件格式的块语义。

## 依赖方向

本库引用 `UotanStudio.Hash`、`UotanStudio.Diagnostics`、`UotanStudio.Paths` 项目与 `LZ4.Managed`、`LTRData.DiscUtils.Core`、`Lzma.Net`、`SharpCompress`、`ZopfliSharp` 包：LZ4 块、标准帧、字典与流编解码由 `LZ4.Managed`（1.11.2.1，BSD-2-Clause AND BSD-3-Clause）承担；`Processor/Lz4` 保存本库自己的块入口封装 `Lz4BlockCodec`（含 destSize 前缀搜索与部分解码）、流式块解码器以及 legacy 帧封装 `LZ4LegacyFrame`；`SharpCompress` 仅在 `Processor/Deflate/RawDeflateCodec` 中承载原始 DEFLATE 流包装。LZMS 编解码位于 `Processor/Lzms`（MIT OR Apache-2.0，许可文件见该目录）；zlib、zstd 与 gzip/deflate/Brotli 均由运行时内置的托管引擎提供，不占用包引用。内置压缩后端用于 IMGDIFF2 应用端逐字节复现补丁记录的原始 DEFLATE 输出（经 `RawDeflateCodec.CreateExactEncodingStream` 暴露）；Windows XPRESS/LZX 块解码经 `XpressCodec`/`LzxCodec` 暴露。

本库不得引用 `UotanStudio.Firmware`：Firmware 反过来调用本库的压缩能力，反向引用会形成程序集环。该边界由 `UotanStudio.Tests/Architecture/ProjectReferenceDirectionGuardTests.cs` 守护。

`UotanStudio.Core` 与本库是独立的低层项目。本库不引用 Core，以保持压缩边界稳定。因此本库保留最小的内部流/文件实现（位于 `Shared/IO` 与 `Shared/Streams`）：`ScratchFile` 提供临时刮擦路径、`ExactCopy` 提供精确字节复制、`AtomicFilePublish` 提供原子发布暂存、`ByteCountingReadStream` 与 `BoundedWriteStream` 提供计数与有界流包装。Core 中的通用实现服务于其上层消费者，不构成 Compress 的反向依赖。

## 统一边界与格式域原语

所有生产工程（包括文件系统、固件、Windows 映像与宿主）的压缩与解压都必须经本库完成，不设例外：

- 通用格式走 `CompressionService` / `CompressionFile` / `CompressionDetector`。
- ZIP 容器走 `UotanStudio.Archive.Zip.ZipContainer`，其他工程不得直接构造 `ZipArchive` 或调用 `ZipFile.*`；`Application/Packs/AssetPack` 的帧内存储式 ZIP 是本库内部唯一例外，直接使用 BCL `ZipArchive`。
- 需要块级、裸流或参数化能力的格式域路径，使用本库公开的格式域原语而不是在外部直接调用 BCL 或第三方压缩库：
  - 原始 DEFLATE：`Processor/Deflate/RawDeflateCodec`（含 `Compress`、`CreateDecompressionStream`，以及供 IMGDIFF2 逐字节复现记录的 `CreateExactEncodingStream`）。
  - 裸 LZ4 块：`Processor/Lz4/Lz4BlockCodec`（span 编解码）与 `Processor/Lz4/Lz4BlockStreamingDecoder`（带 64 KiB 历史的流式解码，供 Sony SIN 等大块格式使用）。
  - LZ4 帧、legacy 帧、LZO/lzop、Zstandard（含字典、窗口与校验标志）、Brotli（含 `BrotliStreamDecoder` 严格帧封装）、LZMA/MicroLZMA、bzip2、Xpress/LZX/LZMS 均由 `Processor/<Format>/` 的实现承担。
- 格式域格式的头部/帧语义（如 EROFS 压缩配置记录、NTPi `NTDECOMP`、Payload 操作框架、`.dz` 容器、`.cpio.gz` 等归档组合）仍留在 `UotanStudio.Firmware`/`UotanStudio.FileSystem`，但不得在这些工程里直接调用 BCL 压缩流、`BrotliDecoder`、`ZipArchive` 构造函数或第三方编解码类型。
- 归档浏览（`UotanStudio.Archive/ArchiveBrowser.cs`）的多格式容器读取经归档读取后端承担，外层压缩流仍经 `CompressionService` 解压；它属于归档层而非压缩编解码器。
- 压缩与哈希边界均由 `UotanStudio.Tests/Architecture/CompressionHashBoundaryGuardTests.cs` 全仓扫描守护。

## bzip2 与多线程

bzip2 编解码由本库内的源码承担，源码位于 `Processor/Bzip2/Internal/`（BZip2 与 Checksum 子集，MIT，许可证见该目录的 `LICENSE.txt`）。`Bzip2Compressor` 在其上提供三项能力：

- 单流：消费方不传并行度时写出一个标准 `BZh9` 流。
- 多线程：`CompressionOptions.MaxDegreeOfParallelism` 大于 1 且输入至少含两个 1 MiB 块时，按 `ParallelCompression.DefaultChunkSize` 切块，每块在线程池上编码为独立 bzip2 流并按块序拼接；8 物理核实测约为串行的 4.3 至 6.3 倍，输出约大 1%，每块独立解码已验证无损。
- 串接解码：`CreateDecompressionStream` 与 `Decompress` 自动遍历拼接后的多个流；`Bzip2Compressor.CreateStrictDecompressionStream` 则只解首个流并在其尾部停止，把尾随字节留给调用方校验——不可信补丁流必须用后者，否则段尾的多余数据会被当成第二个流静默解码。

`BinaryDeltaPatch` 的 BSDIFF40/BSDF2 三流经上述入口处理：写入经 `CreateCompressionStream`，读取经 `CreateStrictDecompressionStream`，因此段尾存在剩余数据时会失败，不可信补丁的防护保持严格。

## 许可证

bzip2 的实现是本库内的源码（MIT），许可证见 `Processor/Bzip2/Internal/LICENSE.txt`。LZMS 编解码器是独立托管实现，以 MIT OR Apache-2.0 分发，许可证见 `Processor/Lzms/`。
LZ4 编解码由 `LZ4.Managed` 包提供（BSD-2-Clause AND BSD-3-Clause），legacy 帧封装与本库其他 LZ4 适配代码属本库。

LZMA 编解码器为纯托管实现（0BSD，无原生依赖、无 P/Invoke），覆盖 `.lzma`（LZMA-alone）、MicroLZMA、XZ 容器与 LZMA2 分块；Zopfli 编码为纯托管实现（Apache-2.0），采用反复重试块切分的重新打包策略。两者都不引入原生依赖，符合 NativeAOT 发布要求。

`Processor/KiteDeflate` 实现裸 DEFLATE 定长输出编码器（许可声明见源文件头）。编码器在相同输入、等级、字典与输出预算下产出确定的字节流；夹具位于 `UotanStudio.Tests/TestData/KiteDeflate/vectors.json`。
