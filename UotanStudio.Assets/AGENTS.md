# UotanStudio.Assets 项目指令

在本目录内改资源、清单或资源门面前读这份文件。模块职责、公共 API 与用法示例见同目录 `README.md`，资源目录的来源索引见 `Assets/README.md`；仓库级规则（构建命令、Git 纪律、不可信输入上限）在根 `AGENTS.md`。

## 边界

- 引用 `UotanStudio.Hash`、`UotanStudio.Compress` 与 `UotanStudio.Net`，净依赖图由 `UotanStudio.Tests` 的 `ProjectReferenceDirectionGuardTests.Allowed` 把关；新增引用前先确认方向，不得引用其他业务项目。
- 对 `UotanStudio.Net` 的引用只服务于显式同步服务（`AssetSyncService`/`HttpAssetSourceTransport`）：`AssetCatalog`/`AssetStore` 运行期默认离线，未显式调用同步服务时不得产生任何网络请求。负载默认随程序集分发；只有宿主显式装载运行期覆盖层后，覆盖层条目才优先于内嵌帧（见下一条）。
- 远程目录与帧只经 `AssetSourceCatalog` 与 `IAssetSourceTransport` 消费：目录按 `index.json` 的 `bundles[].files[]` 结构校验后展平为 `AssetSourceEntry`，帧先验 `frameSha256` 再经 `CompressionService` 解压并验长度与 `sha256`，写入始终是目标同目录临时文件加原子替换。
- 运行期覆盖层只由宿主显式装载（`AssetStore.SetOverlay`）：未装载时读内嵌帧；装载后覆盖层条目优先、未覆盖的 `(bundle, path)` 回落内嵌，覆盖文件缺失或长度/摘要不符抛 `InvalidDataException`，不得静默回落。`AssetUpdateService` 只经 `AssetSyncService` 同步，成功后才提交 `state.json` 与 `index.json` 快照，失败保留旧状态与旧负载。
- 资源仓库、资源键与构建嵌入都不涉及驱动包或 WinUSB coinstaller：`AssetNames.Bundles`/`AssetCatalog` 不暴露驱动键，csproj 不嵌入 `drivers/**`，prepare/publish 只处理 `ohos/device`、`delivery` 与可选 `scrcpy`。
- 负载只作为 `EmbeddedResource` 进程序集，不声明 RID 相关的 `Content`/`None` 复制项；所有 bundle 在所有 RID 下一致嵌入，csproj 不按 `RuntimeIdentifier` 分叉。prepare 缓存与合并清单与 RID 无关，因此 prepare/publish 的 `--check` 与清单测试在任何 RID 下都成立。
- 构建前必须先产出 `obj/embedded-assets/<ref>/{frames,manifest.tsv}`：`dotnet run tools/prepare-embedded-assets.cs -- --source <本地资源仓库工作副本>`（不联网）或在线同步模式；`--check --source` 校验缓存帧与清单与源仓库一致。缓存清单 = 远程 `index.json` 中 `ohos/device`、`delivery` 与可选 `scrcpy` 的条目 + `Assets/manifest.tsv` 里的本地行（fonts 与 firmware/magic）。缓存缺失时 csproj 的 `ValidateBundledAssets` 直接失败并打印修复命令；缓存根可用 `-p:EmbeddedAssetsRoot=<dir>` 覆盖。

## 资源布局与命名

- 压缩帧路径：远程 bundle 在 prepare 缓存里是 `obj/embedded-assets/<ref>/frames/<bundle>/<path>.zst`；字体帧在版本库的 `Assets/fonts/<path>.zst`，`firmware/magic` 的生成帧在 `Assets/firmware/magic/<path>.zst`。版本库不保存 `ohos/device`、`delivery` 与可选 `scrcpy` 的负载，也不含厂商驱动包。
- 逻辑资源名恒为 `assets/<bundle>/<path>.zst`，由 csproj 的 `EmbeddedResource` 逐 bundle 指定，运行时按同一规则拼名。`LogicalName` 必须写成 `%(Filename)%(Extension)`，因为 `%(Filename)` 会丢掉 `.zst` 后缀。
- bundle 是资源根下的相对目录（`fonts`、`ohos/device`、`delivery`、`firmware/magic`，另有可选 `scrcpy`），path 是纯文件名、不含任何分隔符；bundle 键总长上限 128 字符，每个目录段与文件名也各不超过 128 字符。其中 `fonts` 与 `firmware/magic` 随版本库（本地 bundle），其余 bundle 的帧都由 prepare 缓存提供；`scrcpy` 只在资源仓库发布该 bundle 时才随包。
- 稳定键在 `AssetNames.Bundles` 与 `AssetNames.Fonts`/`AssetNames.Delivery`/`AssetNames.Magic`/`AssetNames.Scrcpy`；`AssetCatalog` 用同一组键暴露 `AssetBundle`。改键或加文件要同步清单、csproj 与消费方，否则消费方查不到条目。

## 清单

- 程序集内嵌的清单是 prepare 的合并结果 `obj/embedded-assets/<ref>/manifest.tsv`（逻辑名 `assets/manifest.tsv`）：远程 `index.json` 中 `ohos/device`、`delivery` 与可选 `scrcpy` 的条目加本地 `Assets/manifest.tsv` 的全部行。六列制表符分隔：`bundle`、`path`、解压长度、小写 SHA-256、编码（当前只接受 `zstd`）、`origin`。
- 版本库里的 `Assets/manifest.tsv` 是**本地片段**（两行头部注释 + fonts 三行 + `firmware/magic` 一行），由 `tools/compress-embedded-assets.cs` 生成；prepare 按“本地 bundle”（fonts、firmware/magic）合并进缓存清单，其它 bundle 不能出现在本地片段里，远程 `index.json` 也不得声明这两个 bundle。
- `origin=source` 表示帧由原始负载压缩得到；`origin=generated` 表示负载由生成器产出。`firmware/magic` 的 `CompiledMagicData.zst` 使用 `generated`，由 `UotanStudio.Firmware.MagicGen` 生成，`compress-embedded-assets.cs` 只读取并索引、不重新压缩。两种来源的帧都必须与清单行的长度、SHA-256 逐字节一致。
- 清单与帧的逐行双射由 prepare 与 publish 的 `--check` 及清单测试守护；本地片段同样不得手改，改字体或 magic 生成帧后重跑 `tools/compress-embedded-assets.cs` 并审查差异。该脚本是 `dotnet run` 单文件工具，直用运行时内置的 `System.IO.Compression` zstd 编解码与 BCL `SHA256.HashData`，属于构建期流程，不在哈希/压缩边界门的扫描范围。

## 新增 bundle

远程 bundle（`ohos/device`、`delivery`、可选 `scrcpy`）：

1. 把帧按 `frames/<bundle>/<path>.zst` 放进资源仓库工作副本，并在它的 `index.json` 补对应文件记录（`framePath`、`encoding`、`origin`、解压长度与两个 SHA-256）；资源仓库自身的结构说明以该仓库的 README 为准。
2. 运行 `dotnet run tools/prepare-embedded-assets.cs -- --source <资源仓库工作副本>` 让缓存出现该帧与清单行，再跑 `dotnet run tools/publish-embedded-assets.cs -- --repository <资源仓库工作副本> --version <YYYY.MM.DD> --revision <n> --check` 核对 `index.json` 与帧是否自洽。
3. 在 `UotanStudio.Assets.csproj` 加一组 `<EmbeddedResource Include="$(EmbeddedAssetsRoot)\frames\<bundle>\*.zst"><LogicalName>assets/<bundle>/%(Filename)%(Extension)</LogicalName><WithCulture>false</WithCulture></EmbeddedResource>`。
4. 把新键补进 `AssetNames` 与 `AssetCatalog`，再跑 prepare 刷新缓存后构建。

本地 bundle（`fonts`、`firmware/magic`）：把帧放进 `Assets/<bundle>/`，在 `tools/compress-embedded-assets.cs` 的 `specs` 表加一条 `BundleSpec`（键、目标目录、源目录、匹配模式、`Generated`、`Optional`，需要精确挑选文件时再传 `Payloads` 表），运行脚本写出帧与本地清单片段，然后 `dotnet run tools/compress-embedded-assets.cs -- --check` 并审查 `Assets/manifest.tsv` 的差异；csproj 里对应一组 `Assets\<bundle>\*.zst` 的 `EmbeddedResource`。同样的流程与常见故障见 `skills/embedded-asset-bundles/SKILL.md`。

## MagicGen 引导顺序

`firmware/magic` 的帧由 `UotanStudio.Firmware.MagicGen` 产出并随版本库保存；帧缺失或需要更新时按固定顺序执行：

1. 先跑 `dotnet run tools/prepare-embedded-assets.cs -- --source <资源仓库工作副本>` 产出缓存与合并清单；MagicGen 依赖本工程可构建，缓存缺失时 csproj 的 `ValidateBundledAssets` 会先失败。
2. 运行 MagicGen 重生成规则表：它把 `CompiledMagicData.zst` 写进版本库的 `UotanStudio.Assets/Assets/firmware/magic`，并把 `CompiledMagicData.g.cs` 写进 `UotanStudio.Core` 项目；`--output <dir>` 可改帧的目标目录，`--dry-run` 只打印解析结果。
3. 跑 `dotnet run tools/compress-embedded-assets.cs` 把本地片段里 `firmware/magic` 行的长度与 SHA-256 更新为新帧的值（该脚本只索引生成帧，不重新压缩）。
4. 再跑 `dotnet run tools/prepare-embedded-assets.cs -- --source <资源仓库工作副本>` 刷新缓存清单，然后构建与测试。

`ValidateBundledAssets` 只判断“缓存清单在且至少有一个缓存帧”，清单与帧的逐行双比由 prepare/publish 的 `--check` 与清单测试守护。prepare 工具本身引用本工程，空缓存下会先撞上该守卫；CI 自行检出资源仓库到工作区内，用 `dotnet run tools/prepare-embedded-assets.cs -p:SkipBundledAssetsValidation=true -- --source .assets-source` 引导：该属性只跳过缓存守卫与远程 `EmbeddedResource`，不改动工具行为，缓存生成后的正式构建仍照常校验并嵌入。

## 失败语义与上限

- 清单不可解析时抛 `InvalidDataException`：非 UTF-8、列数不是六、bundle 或文件名不可用、长度为 0 或超过 256 MiB、SHA-256 不是 64 位小写十六进制、编码不是 `zstd`、`origin` 不是 `source`/`generated`、`(bundle, path)` 重复、条目超过 4096 条、单 bundle 声明总长超过 1 GiB。
- 取条目走 `AssetBundle` 的索引器：文件不在包内抛 `KeyNotFoundException`。未随包的 bundle 走 `Materialize`/`Extract` 抛 `InvalidOperationException`；`Extract` 的目标目录不存在抛 `DirectoryNotFoundException`，目标路径为空抛 `ArgumentException`。
- 帧缺失、被截断、不是 zstd 帧、解出长度与清单不符或摘要与清单不符，一律抛 `InvalidDataException`，消息含资源名、期望值与实际值。
- `AssetUpdateState.Load` 对坏状态文件抛 `InvalidDataException`；`AssetOverlay.Load` 在状态或快照缺失、快照摘要不符、快照版本与状态不一致时返回 `null`，覆盖层文件损坏则在使用时抛 `InvalidDataException`。
- 上限常量在 `AssetLimits`：单条 256 MiB、单 bundle 1 GiB、清单 1 MiB。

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