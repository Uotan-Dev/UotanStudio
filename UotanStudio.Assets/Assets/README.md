# UotanStudio.Assets/Assets

随包二进制资源的来源索引与帧存放点。四个资源包的帧都在 `frames/<bundle>.zst`，两个完整清单分别是 `manifest.tsv`（文件行）与 `packs.tsv`（包行），全部随版本库保存并由 `UotanStudio.Assets.csproj` 直接内嵌；构建不需要资源仓库检出或构建期重打包。`delivery` 更新器只经 `AssetSyncService` 在线同步，本仓库也没有 `drivers/**` 资源。

每个资源包恰好一个 zstd 帧：帧内是存储式 ZIP，外层 zstd level 22 / windowLog 23。逻辑资源名分别是 `assets/<bundle>.zst`、`assets/manifest.tsv` 与 `assets/packs.tsv`。

## 来源与许可证索引

| bundle | 条目 | 来源与许可 |
| --- | --- | --- |
| `fonts/misans` | `MiSansVF.ttf` | MiSans 可变字形（`wght` 轴 150–700），许可见 `fonts/NOTICE.md`；原始文件取自 `reference/resource/fonts-source/MiSans/可变字体/` |
| `fonts/jetbrains-mono` | `JetBrainsMonoVF.ttf`、`JetBrainsMonoItalicVF.ttf` | JetBrains Mono v2.304 正/斜体可变字形（`wght` 轴 100–800，SIL OFL 1.1），许可见 `fonts/NOTICE.md`；原始文件取自 `reference/resource/fonts-source/JetBrainsMono/fonts/variable/` |
| `firmware/magic` | `CompiledMagicData` | 由 `UotanStudio.Firmware.MagicGen` 从 vendored magic(5) 语料生成，语料来源与 BSD-4-Clause 许可见 `UotanStudio.Firmware.MagicGen/corpus/README.md` |
| `mirroring` | `libscrcpy_server*.z.so`、`uitest_agent*.so` | DevEco Studio 随附的设备端原生文件，来源、版本与许可见 `ohos/README.md`；提取脚本在仓库外（DevEco 提取脚本，步骤见 `ohos/README.md`） |

## 原始负载与压缩帧

- 字体：帧 `frames/fonts/misans.zst` 与 `frames/fonts/jetbrains-mono.zst` 随版本库提交，原始 `.ttf` 留在 `reference/resource/fonts-source/`；JetBrains Mono 的两份可变字形上游源文件不在当前工作副本里，换字体前要先补齐源文件再重压缩。
- `firmware/magic`：MagicGen 把负载写成 `firmware/magic/CompiledMagicData.zst`，再解出负载并用 `AssetPack` 打成 `frames/firmware/magic.zst` 随版本库提交。
- `mirroring`：设备端原生文件来自 DevEco Studio；帧 `frames/mirroring.zst` 随版本库提交，运行期同步仍可从资源仓库获取覆盖层或 `delivery`，但那不参与内嵌。
- 帧由 `AssetPack.CreateFrame` 以 zstd level 22 / windowLog 23 产出。`origin=generated` 的 `firmware/magic` 只重新打包、不重新生成负载。
- 不要把 `%TEMP%` 下的物化副本、调试输出或临时产物放回本目录。

## 两个清单

- `manifest.tsv` —— **文件行**，六列制表符分隔（`bundle`、`path`、解压长度、小写 SHA-256、编码 `zstd`、`origin`），覆盖四个包的全部条目。
- `packs.tsv` —— **包行**，三列制表符分隔（`bundle`、`zipLength`、`frameSha256`），四个包各一行。`zipLength` 是帧解码后的字节长度（即帧内存储式 ZIP 的大小），`frameSha256` 是 `.zst` 帧文件自身的摘要。
- 两份清单与四个帧必须同步更新；更新后在仓库外按 `AssetPack` 与 BCL 摘要逐条核对，再审查差异。
- manifest 一行的长度与 SHA-256 必须与包内该条目的字节完全一致，packs 一行的 `zipLength` 与 `frameSha256` 必须与对应 `.zst` 帧一致；运行期由 `AssetStore` 分层校验，不一致直接失败。

资源布局、命名规则与更新流程见上一级 `AGENTS.md`，公共 API 与缓存布局见 `../../README.md`。
