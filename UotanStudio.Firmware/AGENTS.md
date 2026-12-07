# UotanStudio.Firmware 项目指令

在本目录内改固件格式、文件系统、Payload、启动镜像、签名或厂商容器前读这份文件。目录职责、上下文清单与重打包元数据说明见同目录 `README.md`；仓库级规则、构建命令与 Git 纪律见根 `AGENTS.md`。

## 层次边界

- 顶层只有三个目录，各自承担固定职责：`Formats/` 承载全部格式实现，`Shared/` 承载跨格式原语，`Application/` 承载组合。共享内核与跨项目契约位于独立 `UotanStudio.Core` 项目，且不得引用 Firmware、FileSystem、WindowsImage 或宿主。
- 依赖方向固定为 `Application` → `Formats` → `Shared` → 基础能力。`Shared/` 不得反向引用 `Formats/`：被多个格式消费的原语留在 `Shared/`，只服务单一格式的类型留在该格式目录。
- 下载与 GitHub Release 能力由叶子库 `UotanStudio.Net` 提供；本库不在 Firmware 内新增网络下载、镜像选择或 Release 元数据解析逻辑。
- `FirmwareArchitectureGuardTests` 冻结区域依赖基线并禁止依赖环；新增跨区域依赖必须同步更新该门禁。
- 每个源文件的命名空间必须由目录推导，`Properties/` 除外：`Formats/<FormatName>/` 为 `UotanStudio.Firmware.Formats.<FormatName>`，`Shared/<Name>/` 为 `UotanStudio.Firmware.Shared.<Name>`。`FirmwareNamespaceFolderTests.cs` 会扫描整个固件树。
- 通用压缩经 `UotanStudio.Compress` 的公共入口完成；只有 `CompressionImplementationBoundaryTests.cs` 允许列表中的格式领域例外可以直接使用 BCL 压缩流，新增例外要写明理由。SquashFS/EROFS/F2FS 的块级压缩簇、启动镜像组件、Payload 压缩操作、`.cpio.gz`/`.tar.xz` 组合仍归本项目的格式上下文。
- 格式识别以 `Firmware.Formats.FormatRegistry.RegisterAll()` 注册的处理器为准；先按扩展名候选，再用内容校验确认。不要在文件管理器、交付列表或脚本生成器里另写后缀判断。
- 新增格式：在 `Formats/<FormatName>/` 下建立目录并从 `FormatRegistry` 根下的三层基类（`FormatHandlerBase`／`ReadonlyFormatHandlerBase`／`PackableFormatHandlerBase`）派生处理器，在 `Formats/FormatRegistry` 中登记；命名按「通用格式用格式名、厂商专有格式用厂商+格式后缀」。

## 不可信输入

- 固件、ZIP、Payload、文件系统镜像和设备返回数据都视为不可信输入：优先流式与有界缓冲，不把整个镜像、压缩结果或单个归档条目一次读入内存。
- 所有偏移、长度、条目数量、解压大小、块数量和数组维度都必须先检查上限并防止整数溢出；失败路径要保留输入字节身份。
- 支持取消的 API 必须贯穿传递 `CancellationToken`；写入文件使用临时文件，完整校验后原子替换。
- 生产代码为原子替换创建的临时文件必须留在目标同目录/同卷，完成或失败后删除；测试、诊断与一次性夹具的临时镜像或目录必须创建在主机 `%TEMP%` 下，不得留在仓库或盘符根目录。
- 修改镜像后分别报告字节等价、结构等价、内容等价与容量等价，不能只靠项目内部往返测试。文件系统重建尽量继承经校验的原镜像参数；压缩率、块数、最终大小和物理布局允许重新计算，不得承诺修改后一定适合原分区容量。

## 重打包与持久化

- `UotanStudio.Core.Repacking.RepackMetadata` 是通用来源信息、元数据路径、操作上下文与有界原子发布的统一入口；目录重建能力只来自 `IRepackMetadataProvider`。新增格式通过该契约接入，不在共享层增加具体格式判断。
- 元数据文件名、JSON schema、版本与字段构成当前持久化契约，改动会影响已保存工程；不能把它当作内部临时格式随手改。
- `UotanStudio.FileSystem/Metadata`、`UotanStudio.FileSystem/Extraction`、`UotanStudio.FileSystem/Rebuilding` 的职责分工保持现状；Sparse 与 LP/Super 各自独立成 `Formats/Sparse`、`Formats/Lp` 目录，DAT/Payload 归 `Formats/Dat`、`Formats/Payload`。

## Hap

- `Formats/Hap` 实现 OpenHarmony/HarmonyOS HAP 签名方案：签名块（V2 `HAP Sig Block 42`/V3 `<hap sign block>`）、1 MiB 分块内容摘要（`0x5a`/`0xa5` 前缀、区段 [entries][空块段][CD][EOCD(cd_off=块偏移)]、可选块值按序拼入）、attached CMS 摘要消息与 Profile（`.p7b`）内嵌。全部常量经官方 `hap-sign-tool` 产物字节级标定，改动前先跑 `HapSigningTests` 的差分用例（环境变量 `UOTAN_HAP_SIGN_TOOL_JAR`）。
- 摘要一律经 `UotanStudio.Hash.Digests`；签名块插入前对首条目做 4096 对齐（零填充 extra，局部与中央同步），后续 stored 条目 4 对齐，遇第一条 deflated 条目即停（官方策略）。ZIP64 容器直接拒绝。
- fs-verity code-sign（property 块 0x20000003 内嵌 0x30000001）由 `HapCodeSigner` 实现，经 `HapSigningOptions.IncludeCodeSign` 启用（默认关闭，保持既有只含 profile+signature 的输出）。四处已标定的字节约定不可凭记忆改动：ECDSA 签名用 RFC 3279 DER、证书集顺序 root→sub→leaf（叶子最后）、fs-verity 段字段在偏移 4/5/6、signInfo +52 为扩展计数。改动后必须跑 `HapCodeSignerTests` 的差分用例（`UOTAN_HAP_SIGN_TOOL_JAR` + 真实 `UOTAN_HAP_JAVA`）。

## 文档与验证

- 本库设置 `GenerateDocumentationFile` 与 `TreatWarningsAsErrors`；公共类型和成员必须有中英双语 XML 注释，缺注释直接构建失败。说明性内容优先写 XML 注释，不堆积与实现重复的行间注释。
- 指针、`fixed`、`sizeof` 与 `stackalloc`→指针必须在 `unsafe` 上下文中书写，不得放宽生产代码的 `unsafe` 要求。
- 定向验证：

```text
dotnet build UotanStudio.Firmware/UotanStudio.Firmware.csproj --nologo
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Firmware.Architecture.FirmwareArchitectureGuardTests --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Firmware.Architecture.FirmwareNamespaceFolderTests --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-namespace UotanStudio.Tests.Firmware --minimum-expected-tests 1
```

- 真实设备、原生挂载、外部工具与厂商镜像的未验证边界见根 `VERIFICATION.md`；没有仓库外证据时不得写成已通过。