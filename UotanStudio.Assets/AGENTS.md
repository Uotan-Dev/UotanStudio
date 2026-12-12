# UotanStudio.Assets 项目指令

在本目录内改资源、清单、帧或资源门面前读这份文件。模块职责与公共 API 见同目录 `README.md`，资源来源索引见 `Assets/README.md`；仓库级规则见根 `AGENTS.md`。

## 边界

- 引用 `UotanStudio.Hash`、`UotanStudio.Compress` 与 `UotanStudio.Net`，净依赖图由 `UotanStudio.Tests` 的 `ProjectReferenceDirectionGuardTests.Allowed` 把关；新增引用前先确认方向，不得引用其他业务项目。
- 对 `UotanStudio.Net` 的引用只服务于显式同步服务（`AssetSyncService`/`AssetUpdateService`/`HttpAssetSourceTransport`）：`AssetCatalog`/`AssetStore` 运行期默认离线，未显式调用同步服务时不得产生任何网络请求。构建期也不联网：四个帧与两个清单全部随版本库保存，`UotanStudio.Assets.csproj` 直接嵌入。
- 远程目录与文件帧仍经 `AssetSourceCatalog` 与 `IAssetSourceTransport` 消费，用于运行期同步与覆盖层更新：`index.json` 是**逐文件帧**索引，程序集内嵌的是**逐包帧**，两者布局不同；运行期同步不生成内嵌帧，构建期也不做重打包。
- 运行期覆盖层只由宿主显式装载（`AssetStore.SetOverlay`）：未装载时读内嵌资源；装载后覆盖层条目优先、未覆盖的 `(bundle, path)` 回落内嵌，覆盖文件缺失或长度/摘要不符抛 `InvalidDataException`，不得静默回落。`AssetUpdateService` 只经 `AssetSyncService` 同步，成功后才提交 `state.json` 与 `index.json` 快照，失败保留旧状态与旧负载。
- 不内嵌驱动包或 WinUSB coinstaller：`AssetNames.Bundles`/`AssetCatalog` 不暴露驱动键，csproj 不嵌入 `drivers/**`。`delivery` 不随包分发，只经 `AssetSyncService` 在线同步。
- 四个帧与两个清单是版本库事实；csproj 逐条写完整 `LogicalName`，不按 `RuntimeIdentifier` 分叉，也不再需要 `EmbeddedAssetsRoot`、`SkipBundledAssetsValidation` 或缓存校验目标。

## 一个资源包 = 一个 zstd 帧

- bundle 是内嵌与发布的单位：每个资源包恰好对应**一个** `.zst` 帧。帧解出的内容是**存储式 ZIP**（条目一律 `CompressionLevel.NoCompression`，保留逐条目 CRC 与中央目录），整个 ZIP 再包进**一个** zstd 帧，编码 `level 22`、`windowLog 23`（8 MiB 长窗口）。实现是 `UotanStudio.Compress/Application/Packs/AssetPack.cs`（命名空间 `UotanStudio.Compress.Application.Packs`），公共入口 `AssetPack.CreateFrame`/`OpenFrame`/`ReadFile`/`ExtractFrame`。
- 整包一个会话的目的，是让编码器一次看到包内全部文件：ZIP 自身的 deflate 会把跨文件冗余对 zstd 藏起来，所以条目只存储不压缩；ZIP 层只负责 CRC、长度与中央目录，压缩全部交给外层 zstd。`AssetPack` 接受相对的 `/` 分段条目名；当前四个包的条目名都是扁平文件名、不含 `/`。
- 帧逻辑资源名恒为 `assets/<bundle>.zst`；bundle 键含 `/` 时帧名也含 `/`。四个包与各自的条目：

| bundle | 条目（包内扁平名） | 载体 |
| --- | --- | --- |
| `fonts/misans` | `MiSansVF.ttf` | 版本库（字体源） |
| `fonts/jetbrains-mono` | `JetBrainsMonoVF.ttf`、`JetBrainsMonoItalicVF.ttf` | 版本库（字体源） |
| `firmware/magic` | `CompiledMagicData` | 版本库（MagicGen 生成） |
| `mirroring` | `libscrcpy_server*.z.so`、`uitest_agent*.so` | 版本库（来自 DevEco Studio 设备端文件） |

- 四个帧的物理位置都是 `Assets/frames/<bundle>.zst`，包括 `mirroring.zst`。稳定键在 `AssetNames.Bundles`/`AssetNames.Fonts`/`AssetNames.Mirroring` 与 `AssetCatalog`；改键或加文件要同步 csproj、帧、两个清单与消费方。

## 两个清单

两个清单都随程序集内嵌，职责不同，都必须与帧逐行对应，不得手改：

- `Assets/manifest.tsv` —— **文件行**，六列制表符分隔：`bundle`、`path`、解压长度、小写 SHA-256、编码（当前只接受 `zstd`）、`origin`。每行是包内一个条目，长度与摘要指该条目解出后的字节；`AssetStore` 按它逐条目校验。
- `Assets/packs.tsv` —— **包行**，三列制表符分隔：`bundle`、`zipLength`、`frameSha256`。`zipLength` 是该帧解码后的字节长度（即帧内存储式 ZIP 的大小），`frameSha256` 是 `.zst` 帧文件自身的小写 SHA-256。每行一个资源包，共四行，按 bundle 序数排序。

`manifest.tsv` 覆盖 `packs.tsv` 中每个包的全部条目，`packs.tsv` 覆盖清单里出现的每个 bundle。四个帧、两份清单与 csproj 的 `EmbeddedResource` 列表必须同进同退。

## 校验层级

读出一个条目要过四道，缺一不可：

1. **帧层**：按 `packs.tsv` 的 `zipLength` 作为 `AssetPack` 的 `expectedLength` 解帧，并在解帧前比对帧文件自身的 `frameSha256`。
2. **ZIP 层**：`AssetPack` 逐条目校验 CRC 与中央目录声明的长度；条目名越界、条目缺失或帧被截断在这里就失败。
3. **文件层**：按 `manifest.tsv` 的长度与 SHA-256 校验解出的条目字节（`AssetStore.Read`）。
4. **上限**：单条目 256 MiB、单包 ZIP ≤ 256 MiB、单包条目 ≤ 4096、清单 1 MiB、单 bundle 声明总长 1 GiB。

## 更新帧与清单

仓库内不再保留构建期资源打包工具，CI 也不检出资源仓库。更新负载时在仓库外用 `AssetPack.CreateFrame` 生成帧、用 BCL 计算摘要，校验后把帧与两份清单一起写回本目录，并审查差异：

1. 字体：替换 `reference/resource/fonts-source/` 下的源文件后重打 `fonts/misans.zst` 与 `fonts/jetbrains-mono.zst`，同步两份清单中对应行。
2. `firmware/magic`：`UotanStudio.Firmware.MagicGen` 把规则表写进 `Assets/firmware/magic/CompiledMagicData.zst`；再解出该负载、用 `AssetPack` 重打 `Assets/frames/firmware/magic.zst`，并刷新两份清单里 `firmware/magic` 的行。
3. `mirroring`：设备端原生文件来自 DevEco Studio（见 `Assets/ohos/README.md` 与 `tools/deveco-mirroring/`），重打 `Assets/frames/mirroring.zst` 并刷新两份清单里 `mirroring` 的行。`delivery` 仍只走运行期同步，不进这两个清单。
4. 每个包都要核对：帧文件 SHA-256 等于 `packs.tsv` 的 `frameSha256`；帧解码长度等于 `zipLength`；每个条目解码长度与 SHA-256 等于 `manifest.tsv` 对应行。

## 失败语义与上限

- manifest 不可解析时抛 `InvalidDataException`：非 UTF-8、列数不是六、bundle 或文件名不可用、长度为 0 或超过 256 MiB、SHA-256 不是 64 位小写十六进制、编码不是 `zstd`、`origin` 不是 `source`/`generated`、`(bundle, path)` 重复、条目超过 4096 条、单 bundle 声明总长超过 1 GiB。
- packs 不可解析时抛 `InvalidDataException`：非 UTF-8、列数不是三、bundle 不可用、`zipLength` 不是正整数或超过 256 MiB、`frameSha256` 不是 64 位小写十六进制、bundle 重复、包数超过上限。
- 取条目走 `AssetBundle` 的索引器：条目不在包内抛 `KeyNotFoundException`。未随包的 bundle 走 `Materialize`/`Extract` 抛 `InvalidOperationException`；`Extract` 的目标目录不存在抛 `DirectoryNotFoundException`，目标路径为空抛 `ArgumentException`。
- 帧缺失、被截断、不是 zstd 帧、解出长度与 `zipLength` 不符、帧摘要与 `frameSha256` 不符、条目 CRC 或声明长度不符、条目摘要与清单不符，一律抛 `InvalidDataException`，消息含资源名、期望值与实际值。
- `AssetUpdateState.Load` 对坏状态文件抛 `InvalidDataException`；`AssetOverlay.Load` 在状态或快照缺失、快照摘要不符、快照版本与状态不一致时返回 `null`，覆盖层文件损坏则在使用时抛 `InvalidDataException`。
- 上限常量分两处：`AssetLimits` 管清单与条目声明，`AssetPack` 管帧与包（`MaximumFiles` 4096、`MaximumFrameBytes` 256 MiB 即单包 ZIP 上限、`MaximumFileBytes` 256 MiB）。

## 文档与验证

- `GenerateDocumentationFile` 与 `TreatWarningsAsErrors` 都已开启：公共类型与成员必须有中英双语 XML 注释，`CS1591` 会直接失败。说明性内容写进 XML 注释，不用行间 `//` 注释。
- 定向验证：

```text
dotnet build UotanStudio.Assets/UotanStudio.Assets.csproj --nologo
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --filter-namespace UotanStudio.Tests.Assets --minimum-expected-tests 1
dotnet build UotanStudio.slnx --no-restore --nologo -c Debug
```
