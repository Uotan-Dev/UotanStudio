---
name: embedded-asset-bundles
description: >-
  Add, update or remove a zstd-compressed binary bundle embedded through
  UotanStudio.Assets. Use when a project needs to ship new non-source payloads
  (fonts, native libraries, generated tables), when regenerating the local
  manifest and pack fragments, or when an embedded asset lookup fails because
  the bundle key, frame name or manifest row is out of sync.
license: MIT
---

# 内嵌资源包增删

本 skill 定义随程序集分发二进制负载的流程：负载 → 包内条目 → 帧 → 两个清单 → `AssetCatalog`/`AssetStore`。资源统一由 `UotanStudio.Assets` 管理。

**一个资源包 = 一个 zstd 帧**：帧解出的内容是存储式 ZIP（条目一律不压缩，保留逐条目 CRC 与中央目录），整个 ZIP 再包进一个 zstd 帧（level 22、windowLog 23）。编解码在 `UotanStudio.Compress.Packs.AssetPack`。版本库保留**本地三个包**的帧（`fonts/misans`、`fonts/jetbrains-mono`、`firmware/magic`）；`mirroring`（OpenHarmony 采集库、控制代理与可选 scrcpy 服务端）由远程资源仓库 `uotan-dev/uotanstudio.assets` 提供，构建前经 `tools/prepare-embedded-assets.cs` 重打包进 `UotanStudio.Assets/obj/embedded-assets/<ref>` 缓存。`delivery` 不再内嵌，只在资源仓库里由运行期在线同步。

## 何时使用

- 需要随包分发非源码负载：字体、OpenHarmony 采集库、生成式规则表。
- 已有资源包换了负载或换了来源，需要刷新 prepare 缓存、本地片段或资源仓库的 `index.json`。
- 构建报缓存缺清单或帧，或消费方报 `KeyNotFoundException`、`InvalidOperationException`、清单校验失败，怀疑键、帧名或清单行不同步。

## 入口

```text
UotanStudio.Assets/Assets/frames/fonts/misans.zst           MiSans 包帧（本地）
UotanStudio.Assets/Assets/frames/fonts/jetbrains-mono.zst   JetBrains Mono 包帧（本地）
UotanStudio.Assets/Assets/frames/firmware/magic.zst         magic 包帧（本地，负载由 MagicGen 生成）
UotanStudio.Assets/Assets/manifest.tsv                      本地文件行片段，脚本生成，不手改
UotanStudio.Assets/Assets/packs.tsv                         本地包行片段，脚本生成，不手改
UotanStudio.Assets/obj/embedded-assets/<ref>/frames/mirroring.zst   远程包重打包后的帧（prepare 缓存）
UotanStudio.Assets/obj/embedded-assets/<ref>/manifest.tsv   合并文件行清单，程序集内嵌的那一份
UotanStudio.Assets/obj/embedded-assets/<ref>/packs.tsv      合并包行清单，程序集内嵌的那一份
UotanStudio.Assets/UotanStudio.Assets.csproj                逐帧的 EmbeddedResource 与校验门
UotanStudio.Assets/AssetNames.cs                            稳定键与条目名常量
UotanStudio.Assets/AssetCatalog.cs                          对外暴露的 AssetBundle 属性
tools/prepare-embedded-assets.cs                            把远程文件帧重打包成 mirroring 并合并两个清单
tools/publish-embedded-assets.cs                            把缓存帧发布回资源仓库并更新 index.json
tools/compress-embedded-assets.cs                           本地三个包的帧与两个本地片段（--check 只校验）
```

先确认门面已经在位：

```powershell
Test-Path UotanStudio.Assets/AssetCatalog.cs
Test-Path tools/prepare-embedded-assets.cs
Test-Path tools/compress-embedded-assets.cs
```

## 远程包（mirroring，来自资源仓库的 ohos/device 与可选 scrcpy）

1. 放文件帧并补索引：把帧放进资源仓库工作副本的 `frames/<bundle>/<path>.zst`，并在它的 `index.json` 补一条文件记录（`framePath`、`encoding`、`origin`、`uncompressedLength`、`sha256`、`frameSha256`）。资源仓库仍是**逐文件帧**，重打包只发生在 prepare，不要手工在资源仓库里造包帧。
2. 重打包并展开缓存：`dotnet run tools/prepare-embedded-assets.cs -- --source <资源仓库工作副本>`。它解出选中的文件帧，合并成 `mirroring` 包写入缓存，并生成两个合并清单。
3. 加 EmbeddedResource：csproj 按**帧**加一条，`LogicalName` 写完整字面量，因为 bundle 键带 `/` 时元数据拼不出来：

```xml
<EmbeddedResource Include="$(EmbeddedAssetsRoot)\frames\mirroring.zst">
  <LogicalName>assets/mirroring.zst</LogicalName>
  <WithCulture>false</WithCulture>
</EmbeddedResource>
```

4. 补稳定键：新 bundle 要同时进 `AssetNames.Bundles`（以及该包的条目名常量）与 `AssetCatalog` 的属性，否则消费方拿不到 `AssetBundle`。
5. 核对：`dotnet run tools/publish-embedded-assets.cs -- --repository <资源仓库工作副本> --version <YYYY.MM.DD> --revision <n> --check` 逐条比对 `index.json` 与 `frames/`，再审查两个合并清单的新增行。

资源仓库里的 path 只能是纯文件名。包内条目名当前也都是扁平文件名、不含 `/`（`AssetPack` 接受相对的 `/` 分段名，但分段会稀释整包一个 zstd 会话的跨文件冗余）；资源 path 用 `__` 编码的一级目录在重打包进包时仍还原成扁平的纯文件名。

## 本地包（fonts/misans、fonts/jetbrains-mono、firmware/magic）

在 `tools/compress-embedded-assets.cs` 的 `specs` 表加一条 `BundleSpec`（bundle 键、帧目标 `Assets/frames/<bundle>.zst`、源目录、匹配模式、`Generated`、`Optional`，需要精确挑选文件时再传 `Payloads` 表），然后：

```powershell
dotnet run tools/compress-embedded-assets.cs
dotnet run tools/compress-embedded-assets.cs -- --check
```

字体源放在 `reference/resource/fonts-source/`（用 `--fonts-source <dir>` 指向别处）：`MiSans/可变字体/MiSansVF.ttf` 进 `fonts/misans`，`JetBrainsMono/fonts/variable/` 的正体与斜体两个 VF 一起进 `fonts/jetbrains-mono`；源文件缺失时非 `--check` 运行会拒绝对该包打包。`firmware/magic` 的负载由 `UotanStudio.Firmware.MagicGen` 写进 `Assets/firmware/magic/CompiledMagicData.zst`，脚本解出该负载后用 `AssetPack` 重新打包，`specs` 里用 `Generated: true` 标记它不重新生成负载。

脚本写出本地帧与两个片段：`Assets/manifest.tsv`（4 条文件行）与 `Assets/packs.tsv`（3 条包行），prepare 会把它们并进两个合并清单。

## 清单契约

- 程序集内嵌的是合并结果（`mirroring` 的远程条目 + 本地行）；版本库里的两个文件只是本地片段。
- `manifest.tsv` 是**文件行**，六列制表符分隔：`bundle`、`path`、解压长度、小写 SHA-256、编码、`origin`。编码当前只接受 `zstd`；`origin` 只接受 `source`（帧由原始负载压缩）与 `generated`（负载由生成器产出，`firmware/magic` 走这条）。
- `packs.tsv` 是**包行**，三列制表符分隔：`bundle`、`zipLength`、`frameSha256`。`zipLength` 是该帧解码后的字节长度（即帧内存储式 ZIP 的大小，也是 `AssetPack` 的 `expectedLength`）；`frameSha256` 是 `.zst` 帧文件自身的摘要。两个清单正文都按 `bundle`（再按 `path`）序数排序。
- 校验分四道：帧层（`zipLength` + `frameSha256`）→ ZIP 层（逐条目 CRC 与声明长度）→ 文件层（`manifest.tsv` 的长度与 SHA-256）→ 上限。
- 上限：`AssetLimits` 管单条目 256 MiB、单 bundle 1 GiB、清单 1 MiB、条目 4096；`AssetPack` 管单包 ZIP 256 MiB、单包条目 4096。
- 帧缺失、截断、不是 zstd 帧、解出长度与 `zipLength` 不符、帧摘要与 `frameSha256` 不符，或条目摘要与清单不符时抛 `InvalidDataException`，消息带资源名与期望/实际值。

## 验证

```powershell
dotnet run tools/prepare-embedded-assets.cs -- --check --source <资源仓库工作副本>
dotnet run tools/compress-embedded-assets.cs -- --check
dotnet run tools/publish-embedded-assets.cs -- --repository <资源仓库工作副本> --version <YYYY.MM.DD> --revision <n> --check
dotnet build UotanStudio.Assets/UotanStudio.Assets.csproj --nologo
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-namespace UotanStudio.Tests.Assets --minimum-expected-tests 1
dotnet build UotanStudio.slnx --no-restore --nologo -c Debug
```

三个 `--check` 通过只证明缓存、本地片段与资源仓库三者自洽；消费方能否读到条目还要看它自己的定向测试。真实设备与图形路径不在本 skill 的证明范围内。

## 常见问题

- 消费方 `KeyNotFoundException`：清单里没有该 `(bundle, path)`，或 `path` 用了目录分隔符。包内条目名必须是纯文件名。
- 构建报缓存缺清单或帧（`ValidateBundledAssets`）：没跑 prepare，或 `-p:EmbeddedAssetsRoot` 指到了空目录。
- 运行时找不到资源：csproj 漏了该帧的 `EmbeddedResource`，或 `LogicalName` 没有写成 `assets/<bundle>.zst` 的完整字面量。
- `InvalidOperationException`（bundle 未随包）：该 bundle 没有在资源仓库发布（`mirroring` 里的 scrcpy 服务端默认如此），或本次构建没有内嵌它。
- 清单差异出现整批重排：`origin` 或 `path` 变了；排序是序数的，按字节比较重排，不要手改回去。
- `publish` 报 `Assets.Publish.ManifestStale`：缓存帧与清单行不符，重跑 prepare；本地行不会被发布，出现它们说明发布选择被改坏了。