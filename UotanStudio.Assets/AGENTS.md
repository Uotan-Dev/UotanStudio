# UotanStudio.Assets 项目指令

在本目录内改资源、清单或资源门面前读这份文件。模块职责、公共 API 与用法示例见同目录 `README.md`，资源目录的来源索引见 `Assets/README.md`；仓库级规则（构建命令、Git 纪律、不可信输入上限）在根 `AGENTS.md`。

## 边界

- 引用 `UotanStudio.Hash`、`UotanStudio.Compress` 与 `UotanStudio.Net`，净依赖图由 `UotanStudio.Tests` 的 `ProjectReferenceDirectionGuardTests.Allowed` 把关；新增引用前先确认方向，不得引用其他业务项目。
- 对 `UotanStudio.Net` 的引用只服务于显式同步服务（`AssetSyncService`/`HttpAssetSourceTransport`）：`AssetCatalog`/`AssetStore` 运行期默认离线，未显式调用同步服务时不得产生任何网络请求。负载默认随程序集分发；只有宿主显式装载运行期覆盖层后，覆盖层条目才优先于内嵌资源（见下一条）。
- 远程目录与帧只经 `AssetSourceCatalog` 与 `IAssetSourceTransport` 消费：目录按 `index.json` 的 `bundles[].files[]` 结构校验后展平为 `AssetSourceEntry`，文件帧先验 `frameSha256` 再经 `CompressionService` 解压并验长度与 `sha256`，写入始终是目标同目录临时文件加原子替换。资源仓库的 `index.json` 仍是**逐文件帧**索引；程序集内嵌的是**逐包帧**，两者布局不同，转换只在 prepare 里发生。
- 运行期覆盖层只由宿主显式装载（`AssetStore.SetOverlay`）：未装载时读内嵌资源；装载后覆盖层条目优先、未覆盖的 `(bundle, path)` 回落内嵌，覆盖文件缺失或长度/摘要不符抛 `InvalidDataException`，不得静默回落。`AssetUpdateService` 只经 `AssetSyncService` 同步，成功后才提交 `state.json` 与 `index.json` 快照，失败保留旧状态与旧负载。
- 资源仓库、资源键与构建嵌入都不涉及驱动包或 WinUSB coinstaller：`AssetNames.Bundles`/`AssetCatalog` 不暴露驱动键，csproj 不嵌入 `drivers/**`；prepare 只把 `mirroring` 的来源 bundle（`ohos/device` 与可选 `scrcpy`）重打包进缓存，`delivery` 只留在资源仓库供运行期同步、不进入 prepare 缓存。
- `delivery` 不随程序集分发：卡刷更新器改为运行期经 `AssetSyncService` 在线同步，`AssetCatalog` 不再暴露 delivery 包（消费侧规则见 `UotanStudio.Pipeline/AGENTS.md`）。
- 负载只作为 `EmbeddedResource` 进程序集，不声明 RID 相关的 `Content`/`None` 复制项；所有 bundle 在所有 RID 下一致嵌入，csproj 不按 `RuntimeIdentifier` 分叉。prepare 缓存与两个合并清单与 RID 无关，因此 prepare/publish 的 `--check` 与清单测试在任何 RID 下都成立。
- 构建前必须先产出 `obj/embedded-assets/<ref>/{frames,manifest.tsv,packs.tsv}`：`dotnet run tools/prepare-embedded-assets.cs -- --source <本地资源仓库工作副本>`（不联网）或在线同步模式；`--check --source` 校验缓存帧与两个清单与源仓库一致。缓存的文件清单 = 由 `ohos/device` 与可选 `scrcpy` 重打包出的 `mirroring` 包条目 + `Assets/manifest.tsv` 的本地行；缓存的包清单 = `mirroring` 一行 + `Assets/packs.tsv` 的全部行。缓存缺失时 csproj 的 `ValidateBundledAssets` 直接失败并打印修复命令；缓存根可用 `-p:EmbeddedAssetsRoot=<dir>` 覆盖。

## 一个资源包 = 一个 zstd 帧

- bundle 是内嵌与发布的单位：每个资源包恰好对应**一个** `.zst` 帧。帧解出的内容是**存储式 ZIP**（条目一律 `CompressionLevel.NoCompression`，保留逐条目 CRC 与中央目录），整个 ZIP 再包进**一个** zstd 帧，编码 `level 22`、`windowLog 23`（8 MiB 长窗口）。实现是 `UotanStudio.Compress/Packs/AssetPack.cs`（命名空间 `UotanStudio.Compress.Packs`），公共入口 `AssetPack.CreateFrame`/`OpenFrame`/`ReadFile`/`ExtractFrame`。
- 整包一个会话的目的，是让编码器一次看到包内全部文件：ZIP 自身的 deflate 会把跨文件冗余对 zstd 藏起来，所以条目只存储不压缩；ZIP 层只负责 CRC、长度与中央目录，压缩全部交给外层 zstd。`AssetPack` 接受相对的 `/` 分段条目名，但当前四个包的条目名都是扁平文件名、不含 `/`：目录只有在确实需要时才引入，因为它会稀释跨文件冗余。
- 帧逻辑资源名恒为 `assets/<bundle>.zst`；bundle 键含 `/` 时帧名也含 `/`。四个包与各自的条目：

| bundle | 条目（包内扁平名） | 载体 |
| --- | --- | --- |
| `fonts/misans` | `MiSansVF.ttf` | 版本库 |
| `fonts/jetbrains-mono` | `JetBrainsMonoVF.ttf`、`JetBrainsMonoItalicVF.ttf` | 版本库 |
| `firmware/magic` | `CompiledMagicData` | 版本库（MagicGen 生成） |
| `mirroring` | `ohos/device` 的 20 个 `.so`（如 `libscrcpy_server0.z.so`）+ 可选 `scrcpy-server.jar` | 远程资源仓库（prepare 重打包） |

- 帧的物理位置：本地三个包在版本库的 `Assets/frames/<bundle>.zst`；`mirroring` 由 prepare 写进缓存 `obj/embedded-assets/<ref>/frames/mirroring.zst`。版本库不保存 `mirroring` 的负载或帧，也不含厂商驱动包。
- csproj 的 `EmbeddedResource` 逐帧内嵌并写**完整字面量** `LogicalName`（`assets/fonts/misans.zst`、`assets/mirroring.zst` …）。`%(Filename)%(Extension)` 在这里不够用：bundle 键带一级目录，元数据拼不出 `fonts/misans` 这一段。
- 稳定键在 `AssetNames.Bundles`（`MiSansFonts`、`JetBrainsMonoFonts`、`MagicRules`、`Mirroring`）与 `AssetNames.Fonts`（`Variable`、`Monospace`、`MonospaceItalic`）、`AssetNames.Mirroring`（`ServerJar`）；`AssetCatalog` 用同一组键暴露 `MiSans`/`JetBrainsMono`/`MagicRules`/`Mirroring` 与 `Bundles`。改键或加文件要同步两个清单、csproj 与消费方，否则消费方查不到条目。

## 清单

两个清单都是内嵌资源，职责不同，都不得手改：

- `assets/manifest.tsv` —— **文件行**，六列制表符分隔：`bundle`、`path`、解压长度、小写 SHA-256、编码（当前只接受 `zstd`）、`origin`。每行是包内一个条目，长度与摘要指该条目解出后的字节；`AssetStore` 按它逐条目校验。
- `assets/packs.tsv` —— **包行**，三列制表符分隔：`bundle`、`zipLength`、`frameSha256`。`zipLength` 是该帧解码后的字节长度，也就是帧内存储式 ZIP 归档的大小（即 `AssetPack` 的 `expectedLength`）；`frameSha256` 是 `.zst` 帧文件自身（解码之前）的小写 SHA-256。每行一个资源包，按 bundle 序数排序，两行 `#` 头注释。
- 版本库里的 `Assets/manifest.tsv` 与 `Assets/packs.tsv` 都是**本地片段**：manifest 由 `fonts/misans` 1 行、`fonts/jetbrains-mono` 2 行、`firmware/magic` 1 行组成；packs 由这三个本地包各 1 行组成。两者都由 `tools/compress-embedded-assets.cs` 生成。prepare 只把本地片段里的行并进缓存，其它 bundle 不能出现在本地片段里，远程 `index.json` 也不得声明这些本地包。
- `origin=source` 表示帧由原始负载压缩得到；`origin=generated` 表示负载由生成器产出。`firmware/magic` 的 `CompiledMagicData` 使用 `generated`，由 `UotanStudio.Firmware.MagicGen` 生成，`compress-embedded-assets.cs` 只读取并索引、不重新压缩。两种来源的条目都必须与 manifest 行的长度、SHA-256 逐字节一致。
- 两个清单与帧之间是双向逐行对应：manifest 覆盖 packs 中每个包的全部条目，packs 覆盖 manifest 里出现的每个 bundle。prepare 与 publish 的 `--check` 及清单测试守护这层对应；本地片段同样不得手改，改字体或 magic 帧后重跑 `tools/compress-embedded-assets.cs` 并审查差异。该脚本是 `dotnet run` 单文件工具，经 `#:project` 直接引用 `UotanStudio.Compress` 使用 `AssetPack` 编解码，摘要走 BCL，属于构建期流程，不在哈希/压缩边界门的扫描范围。

## 校验层级

读出一个条目要过四道，缺一不可：

1. **帧层**：按 `packs.tsv` 的 `zipLength` 作为 `AssetPack` 的 `expectedLength` 解帧，并在解帧前比对帧文件自身的 `frameSha256`。
2. **ZIP 层**：`AssetPack` 逐条目校验 CRC 与中央目录声明的长度；条目名越界、条目缺失或帧被截断在这里就失败。
3. **文件层**：按 `manifest.tsv` 的长度与 SHA-256 校验解出的条目字节（`AssetStore.Read`）。
4. **上限**：单条目 256 MiB、单包 ZIP ≤ 256 MiB、单包条目 ≤ 4096、清单 1 MiB、单 bundle 声明总长 1 GiB。

## 新增 bundle

远程 bundle（并入 `mirroring` 的那一路：`ohos/device` 与可选 `scrcpy`）：

1. 把帧按 `frames/<bundle>/<path>.zst` 放进资源仓库工作副本，并在它的 `index.json` 补对应文件记录（`framePath`、`encoding`、`origin`、解压长度与两个 SHA-256）。资源仓库仍是逐文件帧布局，重打包只发生在 prepare；资源仓库自身的结构说明以该仓库的 README 为准。
2. 运行 `dotnet run tools/prepare-embedded-assets.cs -- --source <资源仓库工作副本>` 让缓存出现重打包后的 `frames/mirroring.zst` 与两个合并清单，再跑 `dotnet run tools/publish-embedded-assets.cs -- --repository <资源仓库工作副本> --version <YYYY.MM.DD> --revision <n> --check` 核对 `index.json` 与文件帧是否自洽。
3. 在 `UotanStudio.Assets.csproj` 加一条 `<EmbeddedResource Include="$(EmbeddedAssetsRoot)\frames\<bundle>.zst"><LogicalName>assets/<bundle>.zst</LogicalName><WithCulture>false</WithCulture></EmbeddedResource>`，并让 `ValidateBundledAssets` 的提示覆盖它。
4. 把新键补进 `AssetNames.Bundles` 与 `AssetCatalog`，再跑 prepare 刷新缓存后构建。

本地 bundle（`fonts/misans`、`fonts/jetbrains-mono`、`firmware/magic`）：在 `tools/compress-embedded-assets.cs` 的 `specs` 表加一条 `BundleSpec`（bundle 键、帧目标 `Assets/frames/<bundle>.zst`、源目录、匹配模式、`Generated`、`Optional`，需要精确挑选文件时再传 `Payloads` 表），运行脚本写出帧与两个本地片段，然后 `dotnet run tools/compress-embedded-assets.cs -- --check` 并审查 `Assets/manifest.tsv` 与 `Assets/packs.tsv` 的差异；csproj 里对应一条 `Assets/frames/<bundle>.zst` 的 `EmbeddedResource`。同样的流程与常见故障见 `skills/embedded-asset-bundles/SKILL.md`。

## MagicGen 引导顺序

`firmware/magic` 的负载由 `UotanStudio.Firmware.MagicGen` 产出并随版本库保存；帧缺失或需要更新时按固定顺序执行：

1. 先跑 `dotnet run tools/prepare-embedded-assets.cs -- --source <资源仓库工作副本>` 产出缓存与两个合并清单；MagicGen 依赖本工程可构建，缓存缺失时 csproj 的 `ValidateBundledAssets` 会先失败。
2. 运行 MagicGen 重生成规则表：它把 `CompiledMagicData.zst` 写进版本库的 `UotanStudio.Assets/Assets/firmware/magic`，并把 `CompiledMagicData.g.cs` 写进 `UotanStudio.Core` 项目；`--output <dir>` 可改目标目录，`--dry-run` 只打印解析结果。
3. 跑 `dotnet run tools/compress-embedded-assets.cs`：脚本解出该 `.zst` 的负载，再用 `AssetPack` 重新打成 `Assets/frames/firmware/magic.zst`，并刷新两个本地片段里 `firmware/magic` 的条目行与包行。
4. 再跑 `dotnet run tools/prepare-embedded-assets.cs -- --source <资源仓库工作副本>` 刷新缓存的两个清单，然后构建与测试。

`ValidateBundledAssets` 只判断“缓存清单在且至少有一个缓存帧”，清单与帧的逐行比对由 prepare/publish 的 `--check` 与清单测试守护。prepare 工具本身引用本工程，空缓存下会先撞上该守卫；CI 自行检出资源仓库到工作区内，用 `dotnet run tools/prepare-embedded-assets.cs -p:SkipBundledAssetsValidation=true -- --source .assets-source` 引导：该属性只跳过缓存守卫与远程 `EmbeddedResource`，不改动工具行为，缓存生成后的正式构建仍照常校验并嵌入。

## 失败语义与上限

- manifest 不可解析时抛 `InvalidDataException`：非 UTF-8、列数不是六、bundle 或文件名不可用、长度为 0 或超过 256 MiB、SHA-256 不是 64 位小写十六进制、编码不是 `zstd`、`origin` 不是 `source`/`generated`、`(bundle, path)` 重复、条目超过 4096 条、单 bundle 声明总长超过 1 GiB。
- packs 不可解析时抛 `InvalidDataException`：非 UTF-8、列数不是三、bundle 不可用、`zipLength` 不是正整数或超过 256 MiB、`frameSha256` 不是 64 位小写十六进制、bundle 重复、包数超过上限。
- 取条目走 `AssetBundle` 的索引器：条目不在包内抛 `KeyNotFoundException`。未随包的 bundle 走 `Materialize`/`Extract` 抛 `InvalidOperationException`；`Extract` 的目标目录不存在抛 `DirectoryNotFoundException`，目标路径为空抛 `ArgumentException`。
- 帧缺失、被截断、不是 zstd 帧、解出长度与 `zipLength` 不符、帧摘要与 `frameSha256` 不符、条目 CRC 或声明长度不符、条目摘要与清单不符，一律抛 `InvalidDataException`，消息含资源名、期望值与实际值。
- `AssetUpdateState.Load` 对坏状态文件抛 `InvalidDataException`；`AssetOverlay.Load` 在状态或快照缺失、快照摘要不符、快照版本与状态不一致时返回 `null`，覆盖层文件损坏则在使用时抛 `InvalidDataException`。
- 上限常量分两处：`AssetLimits` 管清单与条目声明（单条 256 MiB、单 bundle 1 GiB、清单 1 MiB），`AssetPack` 管帧与包（`MaximumFiles` 4096、`MaximumFrameBytes` 256 MiB 即单包 ZIP 上限、`MaximumFileBytes` 256 MiB）。

## 文档与验证

- `GenerateDocumentationFile` 与 `TreatWarningsAsErrors` 都已开启：公共类型与成员必须有中英双语 XML 注释，`CS1591` 会直接失败。说明性内容写进 XML 注释，不用行间 `//` 注释。
- 定向验证：

```text
dotnet build UotanStudio.Assets/UotanStudio.Assets.csproj --nologo
dotnet run tools/prepare-embedded-assets.cs -- --source <资源仓库工作副本>
dotnet run tools/prepare-embedded-assets.cs -- --check --source <资源仓库工作副本>
dotnet run tools/compress-embedded-assets.cs -- --check
dotnet run tools/publish-embedded-assets.cs -- --repository <资源仓库工作副本> --version <YYYY.MM.DD> --revision <n> --check
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-namespace UotanStudio.Tests.Assets --minimum-expected-tests 1
```