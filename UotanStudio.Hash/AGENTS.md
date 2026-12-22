# UotanStudio.Hash 项目指令

在本目录内计算或新增校验和、摘要前读这份文件。项目定位与算法清单见同目录 `README.md`；仓库级规则、构建命令与 Git 纪律见根 `AGENTS.md`。

## 边界

- 本库是最底层叶子库，只依赖 BCL 与 `System.IO.Hashing`，不得引用任何其他业务项目。
- 全仓库生产代码必须经本库公共契约计算校验和与摘要；调用方不得 `using System.IO.Hashing`、不得调用 `MD5`/`SHA*`/`IncrementalHash` 哈希入口，也不得自带 CRC 多项式表。`CompressionHashBoundaryGuardTests` 负责全仓扫描。
- 本库是仓库内唯一可以声明 `System.IO.Hashing` 包的项目。签名与验签、作为签名参数的 `HashAlgorithmName`、HMAC、随机数生成、AES 等厂商加解密、定时比较不在本库转发范围。
- `InternalsVisibleTo` 只给 `UotanStudio.Tests` 与 `UotanStudio.Benchmarks`；其余消费方经公共契约调用。

## 语义约定

- 与 BCL 语义一致的标准 CRC-32 和 MD5/SHA 摘要族由本库转发；格式规定的非标准初值、寄存器语义、无最终异或、厂商私有变体与加性校验和由本库实现，不能为了“统一”把两者合并。
- `Crc32Ieee` 与 `Crc32Register` 只差一次最终取反，但必须是两个类型；合并会让漏写末异或的改动静默改掉落盘 CRC 而不触发往返测试。
- 续算 API 的第二参数是上一次调用返回的打包值或 seed：`Adler32.Compute(span, previousResult)`、`Crc32Register`、`Crc16Arc`、`RockchipCrc32` 都按这个约定。不要给续算重载加默认值，否则会在单参调用处产生 `CS0121` 二义。
- 标准式流式续算用 `Crc32IeeeAccumulator`，摘要续算用 `Digests` 的 `DigestAccumulator`：`GetHashAndReset()` 定稿并重置，`GetCurrentHash()` 只观察不重置。
- 新增算法要同时加已知答案向量；CRC-16 与 Adler 的向量还应与类内逐位参考循环交叉验证，不能只钉一个常量。

## 硬件加速

- `Simd/` 是字节块异或与累加的唯一分派门面：`SimdCapabilities` 报告指令族与块宽，`SimdOps` 选择最宽内核，`ForceSoftwareFallback` 是线程级强制回退开关。新增字节块运算先扩展这里，不要在业务项目里各自写 `IsHardwareAccelerated` 分支。
- 每个内核都必须把整块之外的尾部字节以及无向量 ISA 的处理器交给同一个标量循环；新增 ISA 分支要同时登记到 `SimdIsa`、`SimdCapabilities.DetectSupported` 与 `Names`、`SimdOps.DispatchOrder`/`KernelOf`/`SelectKernel`/四个 `XxxKernel` 分派开关、`HardwareAccelerationService` 的块宽与中英文资源键，以及 `SimdOpsEquivalenceTests` 的逐内核断言。x86 基线为 x86-64-v3：AVX2 是最低 x86 内核并使用显式 intrinsic；`SimdIsa` 不登记 SSE2/SSSE3/SSE4.1/SSE4.2 指令族；AVX-512/AVX10 是高于基线的可选内核，GFNI 与 PCLMULQDQ 不属于 V3，保留为由 `IsSupported` 保护的可选加速。
- 大缓冲 CRC（`CpbCrc16`、`RockchipCrc32`、`Crc16Arc`、`Crc16CcittReversed`）在阈值以上走四路交错 + `CrcMatrix16/32` 合并；改 lane 数、阈值或步进要同步 `CrcParallelEquivalenceTests` 的逐位对照。
- RISC-V Zbc：`NativeCpuFeatures.TryGetRiscVZbcSupport` 从 `/proc/cpuinfo` 的 `isa` 解析 `zbc`/`zbb`（多字母扩展不在 HWCAP）；`NativeVectorKernels.TryActivateRiscVZbc` 发射 `riscv64_zbc.S` 并逐位自测，失败必须回退；内核入口截断 32 位 seed、出口用 `addiw` 按 RISC-V ABI 符号扩展返回值。
- ARM SVE 的 `SYSLIB5003` 只在引用它的文件内局部抑制，不得加项目级 `NoWarn`。新增 public 成员仍需中英双语 XML 注释。

## 文档与验证

- 本库全部类型都是 public，公共类型与成员必须有中英双语 XML 注释；`TreatWarningsAsErrors` 会让 `CS1591` 直接失败。仓库不维护 `PublicAPI.*.txt` 基线。
- 说明性内容写进 XML 注释，不使用行间 `//` 注释。
- 定向验证：

```text
dotnet build UotanStudio.Hash/UotanStudio.Hash.csproj --nologo
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Architecture.CompressionHashBoundaryGuardTests --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-namespace UotanStudio.Tests.Firmware --minimum-expected-tests 1
```