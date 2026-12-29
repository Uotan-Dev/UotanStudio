# UotanStudio.Hash

面向 .NET 11 的校验、摘要与字节块原语类库，根命名空间为 `UotanStudio.Hash`，运行时只依赖 `System.IO.Hashing` 与 BCL，是仓库里最底层的叶子库。**全仓库的校验和与摘要计算都经由本库的公共契约**：磁盘格式规定的非标准初值、寄存器语义、无最终异或、厂商私有变体由本库自己实现；语义与 BCL 完全一致的标准式与摘要族由本库转发，转发即硬件加速实现的位置。`Simd/` 提供跨指令集分派的字节块异或与累加原语，供本库及其它项目复用。

## 目录与职责

同族类型按目录与命名空间分组。例如 `Sums/` 提供加性校验和与字异或，`Digests/` 提供摘要和增量计算入口。`Crc32c/` 下的 `Crc32Combine` 合并标准 IEEE CRC-32 值，不合并 CRC-32C。

| 类型 | 参数 | 用途 |
| --- | --- | --- |
| `Crc32Ieee` | 反射 0xEDB88320，init 0xFFFFFFFF，**做**最终异或 | ZIP 条目与目录、GPT 头与条目数组、sparse 块、XZ 块校验、LZOP、RKDL GPT |
| `Crc32IeeeAccumulator` | 同上，跨块续算，不可播种 | 流式写出或回读校验字节的调用方 |
| `Crc32Register` | 反射 0xEDB88320，寄存器 seed，**无**最终异或 | F2FS 超级块魔数种子、EROFS、AMLogic、PAC |
| `Crc32c` | 反射 0x82F63B78，寄存器 seed，无最终异或 | EROFS、ext4 与 ext4 journal 的 crc32c |
| `Crc16Arc` | 反射 0xA001，带 seed，无末异或 | PAC 头部与数据校验 |
| `Crc16CcittReversed` | 反射 0x8408，init 0xFFFF，末异或 0xFFFF | HDLC 帧 DIAG 报文、展讯 UPDATE.APP 条目与头校验 |
| `Crc16CcittFalse` | 高位优先 0x1021，init 0xFFFF，无末异或 | RKDL loader 下载帧 |
| `Crc16Xmodem` | 高位优先 0x1021，init 0x0000，无末异或 | RKDL loader 升级写入的 RK28 ID block 扇区校验、UNISOC BootROM 握手帧 |
| `CpbCrc16` | 高位优先 0x1021，32 位不截断累加器，带续算，无末异或 | 酷派 CPB 容器头与镜像负载校验和 |
| `RockchipCrc32` | 高位优先 0x04C10DB7，带 seed | RKAF 资源镜像 |
| `XzCrc64` | 反射 0xC96C5795D7870F42，全 1 初值，出值取反 | XZ 容器的 CRC-64 校验字段 |
| `Adler32` | 模 65521，按 5552 字节分块归约 | zlib 风格载荷与 DTBO/DEX 尾部校验 |
| `Xxh32`、`Xxh32Accumulator` | XXH32 与增量续算 | EROFS xattr 名称过滤器等 |
| `Fnv1a64` | FNV-1a 64 位混合 | 内存身份键 |
| `Sums.WordXor16LittleEndian` | 小端 16 位字异或 | 数据块校验 |
| `F2fsDentryHash`、`HalfMd4Hash` | 半 MD4 家族 | F2FS 目录项哈希与 ext4 HTree 目录哈希 |
| `Sums.ByteSum8` / `ByteSum16` / `ByteSum32` | 逐字节累加，mod 2^8 / 2^16 / 2^32 | HDC 负载、MTK legacy 与 XFlash 帧、ADB 消息、CPIO `070702` 负载、TAR 头块 |
| `Sums.WordSum32LittleEndian` | 小端双字求和后补尾部字节 | MTK preloader 命令校验 |
| `Sums.SprdChecksum16` | 大端 16 位字求和、折叠取反；奇数尾字节按原值累加，收发两个方向同值 | UNISOC FDL 帧校验 |
| `Digests.Md5` / `Sha1` / `Sha256` / `Sha384` / `Sha512` | 转发 `System.Security.Cryptography` | 一次性、目标缓冲区、小写十六进制、同步与异步整流、`CreateAccumulator()` 续算 |

`Crc16CcittReversed` 的校验向量：ASCII `123456789` 得 `0x906E`，空输入得 `0x0000`。`Crc16CcittFalse` 同理：`123456789` 得 `0x29B1`，空输入得 `0xFFFF`，字节 `01..10` 得 `0x0FEF`。`Crc16Xmodem` 与 `Crc16CcittFalse` 只差初值：`123456789` 得 `0x31C3`，空输入得 `0x0000`。

## 硬件加速与软件回退

`Simd/SimdIsa.cs`、`SimdCapabilities.cs` 与 `SimdOps.cs` 是全仓库字节块运算的统一入口。`SimdCapabilities.SupportedIsas` 报告处理器支持的指令族，`ActiveIsa` 与 `ActiveVectorWidthBytes` 报告实际选用的内核与块宽，`Describe()` 输出一行诊断信息；`SimdOps.ForceSoftwareFallback` 是线程级开关，`ProcessSoftwareFallback` 与 `ProcessIsaCeiling` 是进程级降级选择，可在诊断、设置页或测试中强制走标量或更窄内核路径。x86 基线为 x86-64-v3：AVX2 是最低 x86 内核，不满足 V3 的 x86 进程使用跨平台向量或标量内核。

`SimdOps.DispatchOrder` 列出分派优先级，包括 LASX、LSX、RVV、SVE2、SVE、AVX10、AVX-512、AVX2、AdvSIMD、ARM 专用能力、跨平台向量与标量。`IsIsaUsable` 同时检查处理器支持和可运行内核。`CopyNonOverlapping` 用于不重叠的复制；`XorInPlace`、`XorConstantInPlace`、`SumBytes`、`XorFoldWords`、`AddInPlace` 和 `SubtractInPlace` 分别处理异或、求和、折叠及字节加减。

`CpbCrc16` 的四路交错阈值为 16 KiB，`RockchipCrc32`、`Crc16Arc` 和 `Crc16CcittReversed` 为 8 KiB。四条通道经 `CrcMatrix16` 或 `CrcMatrix32` 合并。
RISC-V 的 `zbc`、`zbb` 从 `/proc/cpuinfo` 识别，专用 CRC 内核自测通过后才启用。

`Simd/NativeVectorKernels.cs` 内嵌 LoongArch64 和 RISC-V 原生内核字节，汇编对应 `Simd/Native/`。`NativeCpuFeatures` 探测硬件能力，`ExecutableCodePage` 管理可执行页。激活前的自测失败时使用回退路径。

SVE 的 `SYSLIB5003` 只在 `SimdCapabilities.cs` 与 `SimdOps.cs` 局部抑制。`Adler32`、`Crc32c` 与 `Crc32Register` 还包含算法专用分派。测试通过不代表每种硬件内核均已执行。

## 标准式与寄存器式是两个类型

对同一输入 `d`，`Crc32Ieee.Compute(d) == ~Crc32Register.Compute(d, 0xFFFFFFFF)`。两种 API 用不同类型区分是否执行最终取反。

## 可见性边界

新增或调整公共成员必须写中英双语 XML 注释（`TreatWarningsAsErrors` 使 `CS1591` 直接失败）。公开 API 形态不受基线文件约束，不维护 `PublicAPI.*.txt`。`Properties/AssemblyInfo.cs` 的 `InternalsVisibleTo` 只开放给 `UotanStudio.Tests` 与 `UotanStudio.Benchmarks`；其他项目一律通过公共契约消费，不得以扩大 `InternalsVisibleTo` 的方式绕开文档要求。

## 转发边界

`UotanStudio.Hash` 之外不得出现下列调用，由 `UotanStudio.Tests/Architecture/CompressionHashBoundaryGuardTests.cs` 全仓扫描把关：`System.IO.Hashing` 的 using 与限定调用、`MD5`/`SHA1`/`SHA256`/`SHA384`/`SHA512` 的 `HashData`/`Create`、`IncrementalHash.CreateHash`，以及本地 CRC 多项式表常量。`System.IO.Hashing` 包也只允许在本库的 csproj 中声明。

转发范围限于**摘要与校验和**。不转发的部分留在 BCL：`RSA`/`ECDsa`/`DSA` 签名与验签、作为签名参数传递的 `HashAlgorithmName`、`HMAC*`、`RandomNumberGenerator`、`Aes` 与其它厂商加解密、`CryptographicOperations` 定时比较。边写边算哈希的流包装位于 `UotanStudio.Core/Core/Streams/`，不在本库。

按流偏移读取再求和的**覆盖规则**也不进本库：RomFS 的大端双字求和经带边界检查的读取访问器进行，并以“含校验字段的区间求和为 0”判定有效性，属于格式覆盖语义而非可复用的摘要算法，因此在本库之外。

## 续算约定

`Adler32.Compute(ReadOnlySpan<byte>, uint previousResult)` 的第二个参数是**上一次调用返回的打包值**（低半部 `a`、高半部 `b`），空区间原样返回该值；逐块折叠与对拼接后的完整字节调用一次单参重载结果相同。`Crc16Arc`、`Crc32Register` 与 `RockchipCrc32` 采用同一表述方式：把上次结果作为下次的 seed 传入即可续算。这些重载刻意不给默认值，否则会在 `Compute(span)` 处产生 CS0121 二义。

不需要任意种子的标准式续算走 `Crc32IeeeAccumulator`（`Append`/`GetCurrentHash`/`Reset`），摘要续算走 `Digests` 的 `DigestAccumulator`：`GetHashAndReset()` 定稿并重置，`GetCurrentHash()` 只观察不重置（Payload 签名先对 header+manifest 取摘要签名，再继续并入数据区）。

## 校验向量

`UotanStudio.Tests/Hash/SimdCopyTests.cs` 检查字节复制。校验算法还需结合已知答案向量、分块续算和格式读写用例验证，不能从复制测试推断其他内核的覆盖范围。
