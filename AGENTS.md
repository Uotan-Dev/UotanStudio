# UotanStudio 项目指令

UotanStudio 是面向 Android 固件、卡刷包、线刷工具和设备通信的 .NET 11/C# 15 桌面应用。本文件只保留仓库级约束与项目地图；具体项目的规则放在各目录的 `AGENTS.md`，代理进入目录后按需读取，不要把全部子项目规则一次性堆进上下文。

## 读取顺序

1. 先读本文件，确认目标项目的边界、全局构建/验证命令与 Git 纪律。
2. 再读离目标文件最近的 `AGENTS.md`（通常是所属项目根目录的那一份）。跨项目改动时把涉及项目的文件都读一遍；子项目约束与根文件冲突时，以子项目文件为准。
3. 测试宿主、过滤器与环境门控见 [UotanStudio.Tests/AGENTS.md](UotanStudio.Tests/AGENTS.md)；实测数字、跳过项与未验证边界见 [VERIFICATION.md](VERIFICATION.md)。

## 项目地图

| 项目 | 职责 | 项目指令 |
| --- | --- | --- |
| `UotanStudio.Diagnostics` | 稳定错误码 `模块.格式.原因` 与携带英文诊断的异常契约，叶子库 | — |
| `UotanStudio.Paths` | 可写位置根契约（`IPathRoots`/`PathRoots`）与平台默认值，叶子库 | [AGENTS.md](UotanStudio.Paths/AGENTS.md) |
| `UotanStudio.Hash` | 校验和与摘要的唯一公共入口，叶子库 | [AGENTS.md](UotanStudio.Hash/AGENTS.md) |
| `UotanStudio.Core` | 跨上下文流/IO、重打包元数据与通用格式契约；统一使用 `UotanStudio.Core.*` 命名空间 | [AGENTS.md](UotanStudio.Core/AGENTS.md) |
| `UotanStudio.Net` | HTTP 下载、下载镜像、发布/版本查询与 AGC 签名材料客户端，叶子库 | [AGENTS.md](UotanStudio.Net/AGENTS.md) |
| `UotanStudio.Compress` | 通用压缩、解压与压缩流编解码 | [AGENTS.md](UotanStudio.Compress/AGENTS.md) |
| `UotanStudio.Archive` | 归档模型、ZIP 容器、解包原语、CPIO/TAR 读取栈与多格式归档浏览 | [AGENTS.md](UotanStudio.Archive/AGENTS.md) |
| `UotanStudio.DD` | 跨平台磁盘镜像探测、驱动策略与烧录/校验 | [AGENTS.md](UotanStudio.DD/AGENTS.md) |
| `UotanStudio.Assets` | 内嵌二进制资源的统一存储、清单、准备/抽取门面与显式远程同步服务，叶子下层 | [AGENTS.md](UotanStudio.Assets/AGENTS.md) |
| `UotanStudio.FileSystem` | 跨平台文件系统读取/重建与 NTFS 适配层，使用托管文件系统实现；统一使用 `UotanStudio.FileSystem.*` 命名空间 | [AGENTS.md](UotanStudio.FileSystem/AGENTS.md) |
| `UotanStudio.WindowsImage` | Windows ISO/UDF、WIM/ESD、CBS、驱动注入与离线启动操作 | [AGENTS.md](UotanStudio.WindowsImage/AGENTS.md) |
| `UotanStudio.Firmware` | Firmware 格式注册、Android/厂商固件、Payload、启动镜像与签名；引用独立 Core/FileSystem | [AGENTS.md](UotanStudio.Firmware/AGENTS.md) |
| `UotanStudio.Firmware.MagicGen` | 构建期 magic(5) 规则表生成器 | [AGENTS.md](UotanStudio.Firmware.MagicGen/AGENTS.md) |
| `UotanStudio.Comm` | ADB/HDC/Fastboot/EDL/MTK/RKDL/Sunxi 与 USB/TCP/UDP/串口 | [AGENTS.md](UotanStudio.Comm/AGENTS.md) |
| `UotanStudio.Mirroring` | 设备投屏协议与会话管理 | [AGENTS.md](UotanStudio.Mirroring/AGENTS.md) |
| `UotanStudio.Media` | 音视频解码、投屏呈现与平台媒体后端 | [AGENTS.md](UotanStudio.Media/AGENTS.md) |
| `UotanStudio.Pipeline` | 工程/解决方案生命周期与持久化；交付计划校验与 Super/Payload/Recovery 输出 | [AGENTS.md](UotanStudio.Pipeline/AGENTS.md) |
| `UotanStudio.Mcp` | 内嵌 MCP 服务器与工具目录 | [AGENTS.md](UotanStudio.Mcp/AGENTS.md) |
| `UotanStudio` | 桌面 UI 宿主：界面、ViewModel、项目会话与应用服务 | [AGENTS.md](UotanStudio/AGENTS.md) |
| `UotanStudio.Desktop` | 桌面入口、平台启动与 NativeAOT 发布 | [AGENTS.md](UotanStudio.Desktop/AGENTS.md) |
| `UotanStudio.Tests` | 唯一可执行测试宿主 | [AGENTS.md](UotanStudio.Tests/AGENTS.md) |
| `UotanStudio.Benchmarks` | 基准与性能剖析 | [AGENTS.md](UotanStudio.Benchmarks/AGENTS.md) |
| `UotanStudio.RegexInfer` | 从输入/输出样例确定性推导正则 | [AGENTS.md](UotanStudio.RegexInfer/AGENTS.md) |
| `UotanStudio.Scripting` | 沙箱脚本引擎、宿主操作白名单与有界执行结果，叶子库 | [AGENTS.md](UotanStudio.Scripting/AGENTS.md) |

新增或删除子项目时，同步更新这张表与对应目录的 `AGENTS.md`；项目专属规则留在子文件，根文件只保留全局规则。

## 全局不变量

- 依赖只向下：`Paths`、`Hash`、`Diagnostics` 与 `Net` 是最底层叶子（`Net` 不引用任何项目；`Diagnostics` 只放稳定错误码与异常契约，不引用任何业务项目，也不做本地化或日志写入；`Paths` 只放可写位置根契约与平台默认值，不引用任何项目）；可写位置根一律经 `UotanStudio.Paths` 的 `PathRoots` 解析，不得在别处复刻根目录推导，也不得把根快照进 `static` 初始化器；`Core` 引用 `Paths`、`Assets`、`Diagnostics` 与 `Hash`；`Compress` 引用 `Paths`、`Diagnostics` 与 `Hash`；`Archive` 引用 `Compress`、`Core`、`Diagnostics` 与 `Hash`；`FileSystem` 引用 `Paths`、`Core`、`Compress`、`Diagnostics` 与 `Hash`；`WindowsImage` 引用 `Core`、`FileSystem`、`Compress`、`Diagnostics` 与 `Hash`；`DD` 引用 `Archive`、`Compress` 与 `Hash`；`Assets` 引用 `Paths`、`Compress`、`Hash` 与 `Net`；`Firmware` 引用 `Paths`、`Archive`、`Assets`、`Compress`、`Core`、`Diagnostics`、`FileSystem` 与 `Hash`；`Comm` 引用 `Assets`、`Firmware` 与 `Hash`；`Mirroring` 引用 `Assets` 与 `Comm`；`Media` 不引用 `Comm`；`Pipeline` 引用 `Paths`、`Assets`、`Compress`、`Firmware`、`Hash` 与 `Net`，不引用宿主 UI 或 `KeyLibraryService`。新增 `ProjectReference` 前先确认方向，项目文件是最终事实。
- `Assets` 对 `Net` 的引用只服务于资源同步与运行期更新服务：`AssetCatalog`/`AssetStore` 默认只读内嵌帧，未显式调用 `AssetSyncService`/`AssetUpdateService` 不产生网络请求；宿主在启动期装载运行期覆盖层（`<Root>/assets/runtime/main`，不锁定资源版本）并按 `AutoCheckUpdates` 设置在后台检测远程资源更新，失败只记日志并回退内嵌资源；`Firmware`、`Comm`、`Mirroring`、`Pipeline` 与宿主可引用 `Assets`。
- `Scripting` 是只依赖脚本引擎与 BCL 的叶子库，不引用任何业务项目；宿主通过 `IScriptHost` 以显式白名单和 JSON 文本桥注入能力，脚本只定义 `main(input)`，不暴露 CLR、文件系统、网络或反射。宿主可引用 `Scripting`；任何新业务能力必须先接入显式操作网关，不能向脚本引擎直接暴露业务对象。
- 异常消息一律中英分离：叶子库抛携带稳定错误码的异常（`模块.格式.原因`），英文诊断留在 `Exception.Message`；宿主在捕获处经 `UserError.DescribeAndLog` 把英文写入 `LogService`，弹窗只显示 `ErrorCode_*` 资源键对应的本地化文案。错误偏移附近的十六进制片段只进日志，且限长。
- 校验和与摘要统一经 `UotanStudio.Hash` 计算，所有压缩与解压统一经 `UotanStudio.Compress`（公共门面或本库公开的格式域原语），ZIP 容器统一经 `UotanStudio.Archive.Zip.ZipContainer`：任何其他生产项目不得构造 BCL 压缩流、不得直接调用 `ZipArchive`/`ZipFile`/`BrotliDecoder`、不得直连第三方压缩类型、不得使用 `System.IO.Hashing` 或 MD5/SHA 摘要入口、不得自带 CRC 多项式表或私有压缩编解码实现（`UotanStudio.Compress` 的 `Application/Packs/AssetPack` 是帧内存储式 ZIP 的唯一内部例外）。该边界由 `CompressionHashBoundaryGuardTests` 守护（豁免 `UotanStudio.Compress` 与 `UotanStudio.Archive/Zip/`）。
- 归档条目模型、ZIP 容器、安全解包与多格式归档浏览统一经 `UotanStudio.Archive`（`ArchiveBrowser`、`ZipContainer`、`ArchiveEntry`、`CpioExtractor` 等）；CPIO/TAR 读取栈在该库，固件格式处理器与 CPIO/TAR 写入器留在 `UotanStudio.Firmware`，其他生产工程不得复制归档浏览或解包入口。
- 设备读写（USB 句柄、TCP/UDP、串口、adb/HDC server 协议）只能由 `UotanStudio.Comm` 持有；宿主只消费 `DeviceController`/`DeviceLease`、`Contracts` 门面与公开协议客户端。投屏会话归 `UotanStudio.Mirroring`，不属于 Comm 协议层。操作系统块设备（`\\.\PhysicalDriveN`、`/dev/*`）的整盘镜像烧录归 `UotanStudio.DD`，不经过 USB/串口协议层。
- 设备扫描只注册 USB、ADB 服务和 HDC 服务发现源。协议分类、会话类型和拉起策略由通信库管理。
- `DeliveryPlan` 是交付后端唯一输入契约；宿主负责采集与恢复界面状态，后端负责校验与生成输出，模式互斥只在现有校验路径维护。
- 固件、ZIP、Payload、文件系统镜像和设备返回数据都按不可信输入处理：流式与有界缓冲、偏移/长度/条目/解压大小上限、整数溢出防护、贯穿 `CancellationToken`、临时文件校验后原子替换；修改镜像要分别报告字节、结构、内容与容量等价性。
- 测试夹具、诊断产物和一次性生成物必须创建在主机 `%TEMP%` 下并在使用后删除；不要把大镜像、语料或临时目录留在仓库、盘符根目录或用户目录。生产写入为原子替换而创建的临时文件仍放在目标同目录/同卷，完成或失败后删除。
- 外部工具、虚拟化环境、真实设备和 GPU 的验证边界必须单独说明；未执行的硬件、原生挂载、商店或性能验证不能写成已通过。

## 代码与文档

- 目标 .NET 11/C# 15；`global.json` 固定 SDK `11.0.100` 并 `rollForward: latestMinor`，`LangVersion` 取 `latest`。遵循根 `.editorconfig`：4 空格缩进、禁止 Tab、file-scoped namespace、使用 `var` 与规则要求的现代写法、控制流必须有花括号、`insert_final_newline = false`。API 保持明确可空标注，DTO 必需值使用 `required` 或合理默认值。
- 指针声明与 `&`、`fixed`、`sizeof`、`stackalloc`→指针都必须在 `unsafe` 上下文中书写，生产代码的 `unsafe` 要求保持不变。
- 启用 `GenerateDocumentationFile` 的项目必须为公共类型与成员提供中英双语 XML 注释；`CS1591` 与 `TreatWarningsAsErrors` 的差异见各项目文件。公共形态只由代码与 XML 注释声明，不维护 `PublicAPI.*.txt`。
- 生产代码不得用项目级 `NoWarn` 隐藏新的生产警告，也不得用它掩盖可修复的空引用、裁剪或异步问题。裁剪兼容性优先修复真实调用链；避免在生产路径使用 `StackFrame.GetMethod()` 等需要反射元数据的 API，确需使用时要标注并验证裁剪边界，不能为了安静构建而全局禁用 IL2026。
- LINQ 与值枚举查询：热路径可按需使用值枚举实现，但必须显式写 `AsValueEnumerable()`（不启用自动替换生成器），以保留“哪些查询走值枚举”的可读边界。**不得**把 `List<T>`、`T[]` 上的 `.Where(...).ToList()` 改为值枚举实现：实测该形态慢约 2 倍且不减少分配（源为 `List<T>`/`T[]` 时 System.Linq 的链本就零分配），`.Where(...).ToArray()`/`.Count()`/`.FirstOrDefault()` 才按站点收益取舍。`UotanStudio.Tests` 不引入值枚举实现。值枚举的 `ValueEnumerable` 在 .NET 9+ 是 `ref struct`，不能跨 `await`/`yield`、不能作 `IEnumerable<T>` 参数、不能存入字段或装箱、不能在循环中重新赋值；遇到这些形态保持 System.Linq，或在链尾物化后再脱离。

### XML 注释

- 标签顺序为 `<summary>`、`<typeparam>`、`<param>`、`<returns>`、`<exception>`、`<example>`；英文在前，中文置于同一标签的 `<para>` 中，接口实现可用 `<inheritdoc/>`。
- 注释简述契约、参数边界、返回值、失败条件与副作用；用 `<paramref>`、`<c>`、`<see cref>` 标注代码标识符，不逐行复述实现。
- 代码说明与仓库文档只写当前契约和验证边界。仅保留规范的函数与公共 API 文档注释，不写普通行注释、行尾注释或块注释。说明文字使用功能描述；保留必要的技术标识、命令、许可证与署名。

## 构建与验证

```text
dotnet restore UotanStudio.slnx
dotnet build UotanStudio.slnx --no-restore --nologo -c Debug
dotnet format UotanStudio.slnx whitespace --no-restore --verify-no-changes
dotnet format UotanStudio.slnx style --no-restore --verify-no-changes
```

日常修改可用项目级构建：Desktop 项目覆盖宿主与库，Firmware 项目只覆盖固件层。最终验证必须执行全量 slnx 构建、`dotnet format` 与测试。

Debug 构建必须显式写 `-c Debug`；`dotnet restore UotanStudio.slnx` 不带配置属性。仓库里没有按 `$(Configuration)` 求值的还原期资产条件，`UotanStudio.Desktop.csproj` 的 Release `DebugType`/`DebugSymbols` 只影响编译，不影响还原。CI 以 Release 配置构建并运行解决方案测试。

测试命令、过滤器和跳过门控见 `UotanStudio.Tests/AGENTS.md`；性能基准见 `UotanStudio.Benchmarks/AGENTS.md`。项目硬性要求 NativeAOT：最终验证必须包含一次 `dotnet publish UotanStudio.Desktop/UotanStudio.Desktop.csproj -c Release -r win-x64 --self-contained`，且不得出现新的裁剪/AOT 警告；`PublishAot` 由 `UotanStudio.Desktop.csproj` 声明，Release 默认 `DebugType=none`。反射式 DI 注册、未标注的 JSON 反射序列化与动态程序集扫描都不被接受。修改后报告实际变更、构建命令、定向测试、跳过项与未验证边界。

文件系统内核验收环境位于仓库外；如需客户机内核侧语义验证，须在仓库外单独搭建并在报告中标注加速方式与未验证边界。

内嵌二进制资源统一由 `UotanStudio.Assets` 管理，消费方只经 `AssetCatalog`/`AssetStore` 读取。**一个资源包 = 一个 zstd 帧**：帧内是存储式 ZIP（条目不压缩），外层 zstd 编码默认使用 level 22 / windowLog 25，编解码在 `UotanStudio.Compress/Application/Packs/AssetPack.cs`。随包的是 4 个包：`fonts/misans`、`fonts/jetbrains-mono`、`firmware/magic`、`mirroring`；四个帧与两个清单都随版本库保存在 `UotanStudio.Assets/Assets/`，`UotanStudio.Assets.csproj` 直接逐帧内嵌。卡刷更新器不内嵌，优先复用工具缓存；需要同步 `delivery` 时，`UOTANSTUDIO_ASSETS_DIR` 可指定本地资源目录，否则使用远程源。`firmware/magic` 由 `UotanStudio.Firmware.MagicGen` 重新生成后，按 `UotanStudio.Assets/AGENTS.md` 的流程更新帧与两个清单。运行期不锁定资源版本：宿主 `AssetOverlayCoordinator` 在启动期同步装载 `<Root>/assets/runtime/main` 下已提交的覆盖层，并按 `AutoCheckUpdates` 设置在后台检测远程资源更新，校验通过后原子替换并重新装载；装载或更新失败只记日志，继续使用已有覆盖层与内嵌资源。负载更新与校验层级见 `UotanStudio.Assets/AGENTS.md`。

## Git 与工作区

- 当前工作区可能包含多个并行功能改动。只编辑完成当前任务所需的文件，保留无关修改。
- 禁止使用 `git reset --hard`、全量恢复或删除未知来源文件来“清理”工作区。
- 不要提交、推送、合并或改写现有提交，除非用户明确要求。需要提交时使用英文 Conventional Commit、`git commit -s`，并保持现有签名约定。