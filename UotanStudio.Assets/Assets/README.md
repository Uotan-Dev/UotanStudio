# UotanStudio.Assets/Assets

随包二进制资源的来源索引与本地帧存放点。版本库内保留两类负载：字体帧 `fonts/*.zst` 与 `firmware/magic` 的生成帧；鸿蒙设备库与 `delivery` 更新器由远程资源仓库 `uotan-dev/uotanstudio.assets` 提供，仓库内不再保存。全部厂商驱动包已移除，不再有 `drivers/**` 资源。

构建前先运行 `dotnet run tools/prepare-embedded-assets.cs -- --source <资源仓库工作副本>`：它把远程帧展开到 `UotanStudio.Assets/obj/embedded-assets/<ref>/frames/<bundle>/<path>.zst`，并把远程条目与 `Assets/manifest.tsv` 里的本地行（fonts 与 firmware/magic）合并成 `obj/embedded-assets/<ref>/manifest.tsv`。csproj 从该缓存的 `frames/` 与仓库内的 `Assets/fonts/`、`Assets/firmware/magic/` 嵌入，逻辑资源名分别是 `assets/<bundle>/<path>.zst` 与 `assets/manifest.tsv`；缓存缺失时构建直接失败。

## 来源与许可证索引

下表记录每个 bundle 负载的来源与授权。`fonts/` 与 `firmware/magic/` 的帧随版本库，其余 bundle 的帧只存在于资源仓库工作副本与 prepare 缓存里（路径相对资源仓库根）。

| 目录 | 负载 | 来源与许可 |
| --- | --- | --- |
| `fonts/` | `MiSansVF.ttf`、`JetBrainsMonoVF.ttf`、`JetBrainsMonoItalicVF.ttf` | MiSans 可变字形（`wght` 轴 150–700）与 JetBrains Mono v2.304 正/斜体可变字形（`wght` 轴 100–800，SIL OFL 1.1），许可见 `fonts/NOTICE.md`；原始文件取自 `reference/resource/fonts-source/` |
| `ohos/device/` | `libscrcpy_server*.z.so`、`uitest_agent*.so` | DevEco Studio 随附的设备端原生文件，来源、版本与许可见 `ohos/README.md`；提取脚本 `tools/deveco-mirroring/extract.ps1` |
| `delivery/` | `update-binary-arm64` | 固定版本的原生 arm64 Edify 更新器，用途、卡刷调用与设备侧边界见 `UotanStudio.Pipeline/README.md` |
| `firmware/magic/` | `CompiledMagicData.zst` | 由 `UotanStudio.Firmware.MagicGen` 从 vendored magic(5) 语料生成，语料来源与 BSD-4-Clause 许可见 `UotanStudio.Firmware.MagicGen/corpus/README.md` |
| `scrcpy/` | `scrcpy-server.jar`（可选） | 资源仓库默认不发布该 bundle；缺失时 `AssetCatalog.ScrcpyServer.IsPresent` 为 `false` |

## 原始负载与压缩帧

- 字体：帧 `Assets/fonts/<face>.ttf.zst` 随版本库提交，原始 `.ttf` 留在 `reference/resource/fonts-source/`；JetBrains Mono 的两份可变字形上游源文件不在当前工作副本里，换字体前要先补齐源文件再重压缩。
- `firmware/magic`：帧 `Assets/firmware/magic/CompiledMagicData.zst` 由 `UotanStudio.Firmware.MagicGen` 直接产出并随版本库提交，重生成后跑 `dotnet run tools/compress-embedded-assets.cs` 更新本地清单行。
- 其余远程 bundle（`ohos/device`、`delivery` 与可选 `scrcpy`）：原始负载只留在 `reference/` 或资源仓库工作副本里，仓库既不提交原始负载也不提交帧；`prepare` 把帧拉到缓存，`publish` 把缓存里的帧发布回资源仓库并更新它的 `index.json`。
- 厂商驱动包支持已整体移除：资源仓库不再发布 `drivers/**`，csproj 不再嵌入驱动帧，也没有任何 `RuntimeIdentifier` 分块。原始驱动包仍留在 `reference/driver/driver-pkg/` 仅作历史核对，不再进入资源仓库或构建；USB 转 UART 桥接芯片（Silicon Labs CP210x、FTDI CDM）与 WCH 一样不随包，标准 CDC ACM 设备由 Windows 内置 `usbser` 覆盖。
- 字体帧按 zstd level 19 压缩，脚本每次按原始负载重写；原始负载被删除时，非 `--check` 运行会删掉对应的孤立帧。`generated` 来源的 `firmware/magic` 帧由 MagicGen 产出，脚本只读取并索引、不重新压缩。
- 不要把 `%TEMP%` 下的物化副本、调试输出或脚本临时产物放回本目录。

## manifest.tsv

- `Assets/manifest.tsv` 是**本地清单片段**：两行生成器注释加 `fonts` 三行与 `firmware/magic` 一行，六列制表符分隔（`bundle`、`path`、解压长度、小写 SHA-256、编码 `zstd`、`origin`），由 `dotnet run tools/compress-embedded-assets.cs` 生成；`prepare` 把这些本地行并进缓存清单。
- 程序集内嵌的是合并清单 `obj/embedded-assets/<ref>/manifest.tsv`：资源仓库 `index.json` 中 `ohos/device`、`delivery` 与可选 `scrcpy` 的条目加这四行本地行。
- 不得手改：改完字体后重跑脚本，`dotnet run tools/compress-embedded-assets.cs -- --check` 只校验不写盘，并审查差异。
- 清单一行的长度与 SHA-256 必须与 `<bundle>/<path>.zst` 解出的字节完全一致；运行期由 `AssetStore` 校验，不一致直接失败。

资源布局、命名规则、新增 bundle 与 MagicGen 流程见上一级 `AGENTS.md`，公共 API 与缓存布局见 `../../README.md`。
