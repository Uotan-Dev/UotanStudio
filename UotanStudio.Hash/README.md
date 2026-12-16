# UotanStudio.Hash

面向 .NET 11 的校验、摘要与字节块原语类库，根命名空间为 `UotanStudio.Hash`，运行时只依赖 `System.IO.Hashing` 与 BCL，是仓库里最底层的叶子库。**全仓库的校验和与摘要计算都经由本库的公共契约**：磁盘格式规定的非标准初值、寄存器语义、无最终异或、厂商私有变体由本库自己实现；语义与 BCL 完全一致的标准式与摘要族由本库转发，转发即硬件加速实现的位置。`Simd/` 提供跨指令集分派的字节块异或与累加原语，供本库及其它项目复用。

## 目录与职责

一个类型独占一个目录时，目录名同时是命名空间最后一段与类型名（`Crc16CcittFalse/Crc16CcittFalse.cs` 声明 `namespace UotanStudio.Hash.Crc16CcittFalse`）；同族多类型集中在一个目录，命名空间为该目录名（`Sums/`、`Digests/`）。

| 类型 | 参数 | 用途 |
| --- | --- | --- |
| `Crc32Ieee` | 反射 0xEDB88320，init 0xFFFFFFFF，**做**最终异或 | ZIP 条目与目录、GPT 头与条目数组、sparse 块、XZ 块校验、LZOP、zucchini、RKDL GPT |
| `Crc32IeeeAccumulator` | 同上，跨块续算，不可播种 | 流式写出或回读校验字节的调用方 |
| `Crc32Register` | 反射 0xEDB88320，寄存器 seed，**无**最终异或 | F2FS 超级块魔数种子、EROFS、AMLogic、PAC |
| `Crc32c` | 反射 0x82F63B78，寄存器 seed，无最终异或 | EROFS、ext4 与 ext4 journal 的 crc32c |
| `Crc16Arc` | 反射 0xA001，带 seed，无末异或 | PAC 头部与数据校验 |
| `Crc16CcittReversed` | 反射 0x8408，init 0xFFFF，末异或 0xFFFF | HDLC 帧 DIAG 报文、展讯 UPDATE.APP 条目与头校验 |
| `Crc16CcittFalse` | 高位优先 0x1021，init 0xFFFF，无末异或 | RKDL loader 下载帧 |
| `Crc16Xmodem` | 高位优先 0x1021，init 0x0000，无末异或 | RKDL loader 升级写入的旧式 RK28 ID block 扇区校验、UNISOC BootROM 握手帧 |
| `CpbCrc16` | 高位优先 0x1021，32 位不截断累加器，带续算，无末异或 | 酷派 CPB 容器头与镜像负载校验和 |
| `RockchipCrc32` | 高位优先 0x04C10DB7，带 seed | RKAF 资源镜像 |
| `XzCrc64` | 反射 0xC96C5795D7870F42，全 1 初值，出值取反 | XZ 容器的 CRC-64 校验字段 |
| `Adler32` | 模 65521，按 5552 字节分块归约 | zlib 风格载荷与 DTBO/DEX 尾部校验 |
| `Xxh32` | 与 EROFS 格式一致的 XXH32 | EROFS xattr 名称过滤器 |
| `F2fsDentryHash`、`HalfMd4Hash` | 半 MD4 家族 | F2FS 目录项哈希与 ext4 HTree 目录哈希 |
| `Sums.ByteSum8` / `ByteSum16` / `ByteSum32` | 逐字节累加，mod 2^8 / 2^16 / 2^32 | HDC 负载、MTK legacy 与 XFlash 帧、ADB 消息、CPIO `070702` 负载、TAR 头块 |
| `Sums.WordSum32LittleEndian` | 小端双字求和后补尾部字节 | MTK preloader 命令校验 |
| `Sums.SprdChecksum16` | 大端 16 位字求和、折叠取反；奇数尾字节按原值累加，收发两个方向同值 | UNISOC FDL 帧校验 |
| `Digests.Md5` / `Sha1` / `Sha256` / `Sha384` / `Sha512` | 转发 `System.Security.Cryptography` | 一次性、目标缓冲区、小写十六进制、同步与异步整流、`CreateAccumulator()` 续算 |

`Crc16CcittReversed` 不声称对应任何目录学名称：不同资料里 “X.25”“CCITT-Reversed” 之类叫法的初值与末异或并不一致，因此类型文档只固定参数串与实测校验值——ASCII `123456789` 得 `0x906E`，空输入得 `0x0000`。`Crc16CcittFalse` 同理：`123456789` 得 `0x29B1`，空输入得 `0xFFFF`，字节 `01..10` 得 `0x0FEF`。`Crc16Xmodem` 与 `Crc16CcittFalse` 只差初值：`123456789` 得 `0x31C3`，空输入得 `0x0000`。

## 硬件加速与软件回退

`Simd/SimdIsa.cs`、`SimdCapabilities.cs` 与 `SimdOps.cs` 是全仓库字节块运算的统一入口。`SimdCapabilities.SupportedIsas` 报告处理器支持的指令族，`ActiveIsa` 与 `ActiveVectorWidthBytes` 报告实际选用的内核与块宽，`Describe()` 输出一行诊断信息；`SimdOps.ForceSoftwareFallback` 是线程级开关，`ProcessSoftwareFallback` 与 `ProcessIsaCeiling` 是进程级降级选择，可在诊断、设置页或测试中强制走标量或更窄内核路径。x86 基线为 x86-64-v3：AVX2 是最低 x86 内核，SSE2/SSSE3/SSE4.x 已退出分派。

`SimdOps` 按 ARM SVE/SVE2（运行时决定向量宽度）、AVX-512F/BW 与 AVX10 512 位、显式 AVX2 256 位 intrinsic 内核、AdvSIMD 128 位、`System.Numerics.Vector<T>` 的顺序选择最宽内核；x86 基线为 x86-64-v3，AVX2 是最低 x86 内核，SSE2/SSSE3/SSE4.1/SSE4.2 内核与分派已移除，不满足 V3 的 x86 进程回退到可移植 128 位或标量内核。尾部不足一个整块的字节以及完全没有向量指令集的处理器都交给同一个逐字节标量循环。AVX2 内核对每个 128 位半块移位后用 `vpmovzxbd` 扩宽两次；异或与字折叠使用 AVX2 intrinsic。`SimdIsa.Avx10` 只是指令族登记、分派顺序和 `Vector512<T>` 由 JIT 降级到 512 位寄存器的准入条件，仓库没有 AVX10 专属 intrinsic；本机实测 AVX10 不可用，实测可用的是 AVX-512F/BW/DQ/VBMI/VBMI2、PCLMULQDQ(V256/V512)、GFNI(V256/V512) 与 AvxVnni（见 `VERIFICATION.md`）。`SimdIsa` 的指令族只有同时被处理器报告且存在可运行内核时 `IsUsable` 才为真；`ProcessIsaCeiling` 只挡住本类字节块原语的分派，并且只选择已报告的族，未报告的目标会被跳过。`XorInPlace`、`XorConstantInPlace`、`SumBytes` 与 `XorFoldWords` 在任意内核、任意长度、任意开关状态下结果一致；`ByteSum8`、`ByteSum16`、`ByteSum32` 直接消费 `SumBytes`，`WordXor16LittleEndian` 在小端处理器上消费 `XorFoldWords`，`UotanStudio.Firmware` 的 OPS/OZIP 流密码与 AES-CFB 反馈 XOR 消费 `XorInPlace`。

`CpbCrc16`、`RockchipCrc32`、`Crc16Arc` 与 `Crc16CcittReversed` 在 16 KiB（CPB）或 8 KiB（其余）以上把输入拆成四条等长通道，在同一个循环里交错执行标量步进，再用 `CrcMatrix16/32` 的 GF(2) 零字节推进矩阵合并；结果与单流逐位一致。临时 Release 基准（8 MiB）显示 CPB 约 2.6–3.4×、CRC16 ARC/CCITT 约 1.4×、Rockchip CRC32 约 1.2×；小输入仍走单流。非 Castagnoli CRC 的并行化使用指令级并行与 GF(2) 合并，不使用 PCLMULQDQ 折叠。
RISC-V 上若 `isa` 同时宣告 `zbc` 与 `zbb`，`RockchipCrc32` 至少 256 字节的区间改用 `Simd/Native/riscv64_zbc.S` 发射的 `rv_rk_crc32`：`clmul`/`clmulh` 折叠加 GF(2) Barrett 归约，激活自测通过才启用；否则回退四路/标量。SpacemiT X60 主机 16 MiB Release 实测约 2.6×（811 vs 313 MB/s）。

LoongArch64 与 RiscV64 的 JIT 没有向量后端，`System.Numerics.Vector<T>` 在这两个架构上不可用。`Simd/NativeVectorKernels.cs` 弥补这一缺口：`Simd/Native/loongarch64.S`、`riscv64.S` 与 `riscv64_zbc.S` 手写汇编（LASX/LSX 与 RVV 1.0）经真机与交叉 GNU as 汇编出的 `.text` 以字节数组内嵌，类型初始化时经 memfd 双别名映射发布到可执行页、以无混编函数指针调用（RISC-V 附加 `riscv_flush_icache` 系统调用，发射后读回校验）。`NativeCpuFeatures` 经 `getauxval(AT_HWCAP)` 检测（LoongArch 第 4/5 位报告 LSX/LASX，RISC-V 第 21 位报告向量扩展，`vsetvli` 探针实测块宽）；激活前每个内核先与本地标量预言做确定性自测，失败即保持指针为空、分派留在标量循环。LoongArch 路径要求缓冲区 16/32 字节自然对齐（托管端剥离对齐头），RISC-V 路径接受任意长度与元素对齐。发射内核现覆盖字节块 XOR、常量 XOR、字节累加、16 位字折叠、32 位字和、字节加减、Adler32 与 AVB FEC 的 GF(2^8) 乘法，尾部统一交给标量循环。

ARM SVE intrinsic 在 BCL 中仍标记为实验性（SYSLIB5003），抑制只写在引用它的两个文件内，不做项目级 `NoWarn`。`Adler32`、`Crc32c` 与 `Crc32Register` 各自保留按算法特性定制的指令分派和查表回退，不经 `SimdOps` 转发；`Crc32c` 的 LoongArch `crcc.w.*.w` 指令族经实测与 crc32c_le 寄存器约定不匹配，暂维持 x86-64-v3 的 SSE4.2 `crc32`、ARM CRC 与查表的既有分派。固件层 `AvbFecCodec` 按 AVX2/AVX512BW/AdvSIMD（以及可选 GFNI）独立分派，媒体层 `Nv12ToBgraConverter` 按 AVX2/SSSE3/SSE2/可移植向量独立分派；二者属于格式域与呈现域，不收进 `SimdOps` 门面，但保留独立分派的同时经 `SimdOps.IsFamilyAllowed` 遵守 `ForceSoftwareFallback`、`ProcessSoftwareFallback` 与 `ProcessIsaCeiling`。`BinaryDeltaPatch` 与 `WordSum32LittleEndian` 在发射内核可用时经 `SimdOps` 的字节加减与 32 位字和入口走原生路径，其余平台仍用可移植 `Vector<T>`，并随 `ProcessIsaCeiling` 与回退开关退回可移植路径。逐内核等价性由 `UotanStudio.Tests/Firmware/SimdOpsEquivalenceTests.cs` 钉住，未支持的指令族在测试中静默退化为标量路径，因此测试全绿不等于该内核在本机执行；进程级强制回退由仓库外脚本在独立进程设置 `DOTNET_Enable*` 开关完成，实测边界见 `VERIFICATION.md`。

## 标准式与寄存器式是两个类型

`Crc32Ieee` 与 `Crc32Register` 只差一次按位取反：`Crc32Ieee.Compute(d) == Crc32Register.Compute(d, 0xFFFFFFFF)` 的取反结果。两者刻意不合并成一个类型的两个重载，因为写错一次末异或不会让往返测试变红——它只会静默改掉每个落盘的 CRC 字段。`UotanStudio.Tests/Firmware/Crc32SemanticsEquivalenceTests.cs` 直接对照 BCL 钉住这条恒等式与分块续算等价性。

## 可见性边界

本库所有类型都是 public，新增或调整公共成员必须写中英双语 XML 注释（`TreatWarningsAsErrors` 使 `CS1591` 直接失败）。公开 API 形态不受基线文件约束，不维护 `PublicAPI.*.txt`。`Properties/AssemblyInfo.cs` 的 `InternalsVisibleTo` 只开放给 `UotanStudio.Tests` 与 `UotanStudio.Benchmarks`；其他项目一律通过公共契约消费，不得以扩大 `InternalsVisibleTo` 的方式绕开文档要求。

## 转发边界

`UotanStudio.Hash` 之外不得出现下列调用，由 `UotanStudio.Tests/Firmware/Architecture/HashBoundaryGuardTests.cs` 全仓扫描把关：`System.IO.Hashing` 的 using 与限定调用、`MD5`/`SHA1`/`SHA256`/`SHA384`/`SHA512` 的 `HashData`/`Create`、`IncrementalHash.CreateHash`，以及本地 CRC 多项式表常量。`System.IO.Hashing` 包也只允许在本库的 csproj 中声明。

转发范围限于**摘要与校验和**。不转发的部分留在 BCL：`RSA`/`ECDsa`/`DSA` 签名与验签、作为签名参数传递的 `HashAlgorithmName`、`HMAC*`、`RandomNumberGenerator`、`Aes` 与其它厂商加解密、`CryptographicOperations` 定时比较。边写边算哈希的流包装位于 `UotanStudio.Core/Core/Streams/`，不在本库。

按流偏移读取再求和的**覆盖规则**也不进本库：RomFS 的大端双字求和经带边界检查的读取访问器进行，并以“含校验字段的区间求和为 0”判定有效性，属于格式覆盖语义而非可复用的摘要算法，因此在本库之外。

## 续算约定

`Adler32.Compute(ReadOnlySpan<byte>, uint previousResult)` 的第二个参数是**上一次调用返回的打包值**（低半部 `a`、高半部 `b`），空区间原样返回该值；逐块折叠与对拼接后的完整字节调用一次单参重载结果相同。`Crc16Arc`、`Crc32Register` 与 `RockchipCrc32` 采用同一表述方式：把上次结果作为下次的 seed 传入即可续算。这些重载刻意不给默认值，否则会在 `Compute(span)` 处产生 CS0121 二义。

不需要任意种子的标准式续算走 `Crc32IeeeAccumulator`（`Append`/`GetCurrentHash`/`Reset`），摘要续算走 `Digests` 的 `DigestAccumulator`：`GetHashAndReset()` 定稿并重置，`GetCurrentHash()` 只观察不重置（Payload 签名先对 header+manifest 取摘要签名，再继续并入数据区）。

## 校验向量

每个类型的已知答案向量放在消费者所在域：`UotanStudio.Tests/Firmware/RockchipCrc32Tests.cs`、`Crc16CcittReversedTests.cs`、`Crc16CcittFalseTests.cs`、`Crc16XmodemTests.cs`、`SprdChecksum16Tests.cs`、`Adler32ContinuationTests.cs`、`Crc32SemanticsEquivalenceTests.cs`。CRC-16 与 Adler 的向量测试同时用类内逐位参考循环交叉验证查表实现，避免只钉一个常量而让表构建失去检验。