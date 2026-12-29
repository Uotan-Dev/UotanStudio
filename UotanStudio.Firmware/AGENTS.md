# UotanStudio.Firmware 项目指令

在本目录内改固件格式、文件系统、Payload、启动镜像、签名或厂商容器前读这份文件。目录职责、上下文清单与重打包元数据说明见同目录 `README.md`；仓库级规则、构建命令与 Git 纪律见根 `AGENTS.md`。

## 层次边界

- `Formats/` 存放格式实现，`Shared/` 存放共享原语，`Application/` 组合处理器和容器分析能力，`Properties/` 存放程序集声明。直接依赖为可写路径、归档、共享契约、文件系统、资源、压缩、诊断和摘要库。共享契约不得引用本库、文件系统库、离线 Windows 映像库或宿主。
- 依赖方向固定为 `Application` → `Formats` → `Shared` → 基础能力。`Shared/` 不得反向引用 `Formats/`：被多个格式消费的原语留在 `Shared/`，只服务单一格式的类型留在该格式目录。
- 下载、版本发布和镜像选择能力由独立网络库提供；本库不新增网络下载、镜像选择或版本发布元数据解析逻辑。
- 区域依赖（`Application` → `Formats` → `Shared` → 基础能力）与禁止依赖环没有自动化门禁，只能靠评审。
- 每个源文件的命名空间必须由目录推导，`Properties/` 除外：`Formats/<FormatName>/` 为 `UotanStudio.Firmware.Formats.<FormatName>`，`Shared/<Name>/` 为 `UotanStudio.Firmware.Shared.<Name>`。架构命名空间检查会确认生产源文件的命名空间以所属程序集根开头。
- 压缩、解压和魔数检测只用统一压缩库的公开入口，不直接调用 `System.IO.Compression` 或第三方压缩类型；校验和与摘要使用统一摘要库。文件系统块压缩由文件系统库处理，启动镜像组件、Payload 操作及 `.cpio.gz`、`.tar.xz` 等组合的格式语义留在本库。
- 格式识别以 `Application/Formats/FirmwareFormatRegistry.RegisterAll()` 注册的处理器为准；先按扩展名候选，再用内容校验确认。不要在文件管理器、交付列表或脚本生成器里另写后缀判断。
- 新增格式：在 `Formats/<FormatName>/` 下建立目录，实现格式接口或从 `Formats/` 根下的三层基类（`FormatHandlerBase`／`ReadonlyFormatHandlerBase`／`PackableFormatHandlerBase`）派生处理器，在 `Application/Formats/FirmwareFormatRegistry` 中登记；命名按「通用格式用格式名、厂商专有格式用厂商+格式后缀」。

## 不可信输入

- 固件、ZIP、Payload、文件系统镜像和设备返回数据都视为不可信输入：优先流式与有界缓冲，不把整个镜像、压缩结果或单个归档条目一次读入内存。
- 所有偏移、长度、条目数量、解压大小、块数量和数组维度都必须先检查上限并防止整数溢出；失败路径要保留输入字节身份。
- 支持取消的 API 必须贯穿传递 `CancellationToken`；写入文件使用临时文件，完整校验后原子替换。
- 生产代码为原子替换创建的临时文件必须留在目标同目录/同卷，完成或失败后删除；测试、诊断与一次性夹具的临时镜像或目录必须创建在主机 `%TEMP%` 下，不得留在仓库或盘符根目录。
- 修改镜像后分别报告字节等价、结构等价、内容等价与容量等价，不能只靠项目内部往返测试。文件系统重建尽量继承经校验的原镜像参数；压缩率、块数、最终大小和物理布局允许重新计算，不得承诺修改后一定适合原分区容量。

## 重打包与持久化

- `RepackMetadata` 是通用来源信息、元数据路径、操作上下文与有界原子发布的统一入口；目录重建能力只来自 `IRepackMetadataProvider`。新增格式通过该契约接入，不在共享层增加具体格式判断。
- 元数据文件名、JSON schema、版本与字段构成当前持久化契约，改动会影响已保存工程；不能把它当作内部临时格式随手改。
- 文件系统库负责元数据、提取和重建。Sparse、LP/Super、DAT 和 Payload 分别归 `Formats/Sparse`、`Formats/Lp`、`Formats/Dat` 和 `Formats/Payload`。

## Hap

- `Formats/Hap` 实现 HAP 签名方案：签名块（V2 `HAP Sig Block 42`/V3 `<hap sign block>`）、1 MiB 分块内容摘要（`0x5a`/`0xa5` 前缀、区段 [entries][空块段][CD][EOCD(cd_off=块偏移)]、可选块值按序拼入）、attached CMS 摘要消息与 Profile（`.p7b`）内嵌。改动常量时须结合格式评审与真实样本验证。
- `HapZipEntry.ApplyAlignment` 对首条目数据做 4096 字节对齐，然后处理连续的 stored 条目，遇到非 stored 条目即停止。后续 `.abc`、`.an`、`libs/` 下的条目及 `.pages.info` 按 4096 字节对齐，其余按 4 字节对齐。局部和中央 extra 同步填零；不支持 ZIP64 偏移。
- fs-verity code-sign（property 块 0x20000003 内嵌 0x30000001）由 `HapCodeSigner` 实现，经 `HapSigningOptions.IncludeCodeSign` 启用（默认关闭；未启用且 `PropertyBlock` 为 null 时只输出 profile 与 signature）。须保持以下字节约定：ECDSA 签名用 RFC 3279 DER、证书集顺序 root→sub→leaf（叶子最后）、fs-verity 段字段在偏移 4/5/6、signInfo +52 为扩展计数。改动须经评审与真实样本验证。

## 文档与验证

- 项目启用 `GenerateDocumentationFile`、`TreatWarningsAsErrors` 和 `AllowUnsafeBlocks`。只保留规范函数及公共 API 的双语 XML 文档；英文在前，中文置于同一标签的 `<para>` 中。
- 指针、`fixed`、`sizeof` 与 `stackalloc`→指针必须在 `unsafe` 上下文中书写，不得放宽生产代码的 `unsafe` 要求。
- 定向验证：

```text
dotnet build UotanStudio.Firmware/UotanStudio.Firmware.csproj --nologo -c Debug
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-namespace UotanStudio.Tests.Firmware --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-namespace UotanStudio.Tests.Architecture --minimum-expected-tests 1
```

- 真实设备、原生挂载、外部工具与厂商镜像的未验证边界见根 `VERIFICATION.md`；没有仓库外证据时不得写成已通过。
