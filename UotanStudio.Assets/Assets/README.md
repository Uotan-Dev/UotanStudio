# UotanStudio.Assets/Assets

随包二进制资源的来源索引与本地帧存放点。版本库内只保留**本地三个资源包**的帧：`fonts/misans`、`fonts/jetbrains-mono` 与 `firmware/magic` 各一个 `Assets/frames/<bundle>.zst`。`mirroring`（OpenHarmony 采集库、控制代理与可选 `scrcpy-server.jar`）由远程资源仓库 `uotan-dev/uotanstudio.assets` 提供，本仓库不保存其负载或帧；`delivery` 更新器同样只留在资源仓库、不再内嵌。本仓库也没有 `drivers/**` 资源。

每个资源包恰好一个 zstd 帧：帧内是存储式 ZIP，外层 zstd level 22 / windowLog 23。构建前先运行 `dotnet run tools/prepare-embedded-assets.cs -- --source <资源仓库工作副本>`：它把 `ohos/device` 与可选 `scrcpy` 的文件帧解码后重打包成 `obj/embedded-assets/<ref>/frames/mirroring.zst`，并把 `mirroring` 的条目与 `Assets/manifest.tsv` 的本地行合并成 `obj/embedded-assets/<ref>/manifest.tsv`，把对应的包行合并成 `obj/embedded-assets/<ref>/packs.tsv`。csproj 从版本库的 `Assets/frames/` 与缓存的 `frames/` 嵌入这四个帧和两个清单，逻辑资源名分别是 `assets/<bundle>.zst`、`assets/manifest.tsv` 与 `assets/packs.tsv`；缓存缺失时构建直接失败。

## 来源与许可证索引

下表记录每个资源包负载的来源与授权。`frames/` 下的本地帧随版本库；`mirroring` 的负载只存在于资源仓库工作副本与 prepare 缓存里（路径相对资源仓库根）。

| bundle | 条目 | 来源与许可 |
| --- | --- | --- |
| `fonts/misans` | `MiSansVF.ttf` | MiSans 可变字形（`wght` 轴 150–700），许可见 `fonts/NOTICE.md`；原始文件取自 `reference/resource/fonts-source/MiSans/可变字体/` |
| `fonts/jetbrains-mono` | `JetBrainsMonoVF.ttf`、`JetBrainsMonoItalicVF.ttf` | JetBrains Mono v2.304 正/斜体可变字形（`wght` 轴 100–800，SIL OFL 1.1），许可见 `fonts/NOTICE.md`；原始文件取自 `reference/resource/fonts-source/JetBrainsMono/fonts/variable/` |
| `firmware/magic` | `CompiledMagicData` | 由 `UotanStudio.Firmware.MagicGen` 从 vendored magic(5) 语料生成，语料来源与 BSD-4-Clause 许可见 `UotanStudio.Firmware.MagicGen/corpus/README.md` |
| `mirroring` | `libscrcpy_server*.z.so`、`uitest_agent*.so`，可选 `scrcpy-server.jar` | DevEco Studio 随附的设备端原生文件，来源、版本与许可见 `ohos/README.md`；提取脚本 `tools/deveco-mirroring/extract.ps1`。资源仓库默认不发布 scrcpy 服务端，此时该条目缺席 |

## 原始负载与压缩帧

- 字体：帧 `Assets/frames/fonts/misans.zst` 与 `Assets/frames/fonts/jetbrains-mono.zst` 随版本库提交，原始 `.ttf` 留在 `reference/resource/fonts-source/`；JetBrains Mono 的两份可变字形上游源文件不在当前工作副本里，换字体前要先补齐源文件再重压缩。
- `firmware/magic`：MagicGen 把负载写成 `Assets/firmware/magic/CompiledMagicData.zst`，`compress-embedded-assets.cs` 解出该负载后再用 `AssetPack` 打成 `Assets/frames/firmware/magic.zst` 并随版本库提交；重生成后重跑脚本刷新两个本地片段。
- 远程资源（`mirroring` 的来源 `ohos/device` 与可选 `scrcpy`，以及不再内嵌的 `delivery`）：原始负载只留在 `reference/` 或资源仓库工作副本里，仓库既不提交原始负载也不提交帧；`prepare` 把文件帧拉到缓存并重打包成 `mirroring`，`publish` 把文件帧发布回资源仓库并更新它的 `index.json`。
- 本仓库与资源仓库都不发布 `drivers/**`，csproj 不嵌入驱动帧，也没有任何 `RuntimeIdentifier` 分块；原始驱动包只留在 `reference/driver/driver-pkg/` 作核对，不进入资源仓库或构建。USB 转 UART 桥接芯片（Silicon Labs CP210x、FTDI CDM）与 WCH 一样不随包，标准 CDC ACM 设备由 Windows 内置 `usbser` 覆盖。
- 帧由 `AssetPack.CreateFrame` 以 zstd level 22 / windowLog 23 产出，脚本每次按源负载重新打包；原始负载被删除时，非 `--check` 运行会删掉对应的孤立帧。`generated` 来源的 `firmware/magic` 由 MagicGen 产出，脚本只重新打包、不重新生成负载。
- 不要把 `%TEMP%` 下的物化副本、调试输出或脚本临时产物放回本目录。

## 两个本地片段

- `Assets/manifest.tsv` —— **文件行**，六列制表符分隔（`bundle`、`path`、解压长度、小写 SHA-256、编码 `zstd`、`origin`）：`fonts/misans` 1 行、`fonts/jetbrains-mono` 2 行、`firmware/magic` 1 行，共 4 行加两行生成器注释，由 `dotnet run tools/compress-embedded-assets.cs` 生成。
- `Assets/packs.tsv` —— **包行**，三列制表符分隔（`bundle`、`zipLength`、`frameSha256`）：这三个本地包各 1 行加两行生成器注释。`zipLength` 是帧解码后的字节长度（即帧内存储式 ZIP 的大小），`frameSha256` 是 `.zst` 帧文件自身的摘要。
- 程序集内嵌的是合并结果：`obj/embedded-assets/<ref>/manifest.tsv` = `mirroring` 的条目 + 这 4 条本地文件行；`obj/embedded-assets/<ref>/packs.tsv` = `mirroring` 一行 + 这 3 条本地包行。
- 不得手改：改完字体后重跑脚本，`dotnet run tools/compress-embedded-assets.cs -- --check` 只校验不写盘，并审查两个片段的差异。
- manifest 一行的长度与 SHA-256 必须与包内该条目的字节完全一致，packs 一行的 `zipLength` 与 `frameSha256` 必须与对应 `.zst` 帧一致；运行期由 `AssetStore` 分层校验，不一致直接失败。

资源布局、命名规则、新增 bundle 与 MagicGen 流程见上一级 `AGENTS.md`，公共 API 与缓存布局见 `../../README.md`。
