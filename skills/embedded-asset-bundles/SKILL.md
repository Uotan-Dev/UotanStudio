---
name: embedded-asset-bundles
description: >-
  Add, update or remove a zstd-compressed binary bundle embedded through
  UotanStudio.Assets. Use when a project needs to ship new non-source payloads
  (fonts, native libraries, generated tables), when regenerating the four
  frames and both manifests, or when an embedded asset lookup fails because
  the bundle key, frame name or manifest row is out of sync.
license: MIT
---

# 内嵌资源包增删

本 skill 定义随程序集分发二进制负载的流程：负载 → 包内条目 → 帧 → 两个清单 → `AssetCatalog`/`AssetStore`。资源统一由 `UotanStudio.Assets` 管理，四个帧与两个清单全部随版本库保存，构建期不联网、不重打包。

**一个资源包 = 一个 zstd 帧**：帧解出的内容是存储式 ZIP（条目一律不压缩，保留逐条目 CRC 与中央目录），整个 ZIP 再包进一个 zstd 帧（level 22、windowLog 23）。编解码在 `UotanStudio.Compress.Packs.AssetPack`。仓库内不再保留构建期资源打包工具，CI 也不检出资源仓库。

## 何时使用

- 需要随包分发非源码负载：字体、OpenHarmony 采集库、生成式规则表。
- 已有资源包换了负载或来源，需要同步刷新帧与两个清单。
- 消费方报 `KeyNotFoundException`、`InvalidOperationException`、清单校验失败，怀疑键、帧名或清单行不同步。

## 入口

```text
UotanStudio.Assets/Assets/frames/fonts/misans.zst           MiSans 包帧
UotanStudio.Assets/Assets/frames/fonts/jetbrains-mono.zst   JetBrains Mono 包帧
UotanStudio.Assets/Assets/frames/firmware/magic.zst         magic 包帧（负载由 MagicGen 生成）
UotanStudio.Assets/Assets/frames/mirroring.zst              设备端原生文件包帧
UotanStudio.Assets/Assets/manifest.tsv                      完整文件行清单
UotanStudio.Assets/Assets/packs.tsv                         完整包行清单
UotanStudio.Assets/UotanStudio.Assets.csproj                逐帧 EmbeddedResource
UotanStudio.Assets/AssetNames.cs                            稳定键与条目名常量
UotanStudio.Assets/AssetCatalog.cs                          对外暴露的 AssetBundle 属性
```

先确认门面已经在位：

```powershell
Test-Path UotanStudio.Assets/AssetCatalog.cs
Test-Path UotanStudio.Assets/Assets/frames/mirroring.zst
Test-Path UotanStudio.Assets/Assets/manifest.tsv
```

## 更新帧

在仓库外用 `AssetPack.CreateFrame` 生成帧、用 BCL 计算摘要，校验后把帧与两份清单一起写回 `UotanStudio.Assets/Assets/`，不要在仓库内恢复构建期工具：

1. 字体：替换 `reference/resource/fonts-source/` 下的源文件后重打 `fonts/misans.zst` 与 `fonts/jetbrains-mono.zst`，同步两份清单中对应行。
2. `firmware/magic`：`UotanStudio.Firmware.MagicGen` 写出 `Assets/firmware/magic/CompiledMagicData.zst`；解出负载、用 `AssetPack` 重打 `frames/firmware/magic.zst`，刷新两份清单里 `firmware/magic` 的行。
3. `mirroring`：设备端文件来自 DevEco Studio（见 `UotanStudio.Assets/Assets/ohos/README.md` 与 `tools/deveco-mirroring/extract.ps1`），重打 `frames/mirroring.zst` 并刷新两份清单里 `mirroring` 的行。
4. 新 bundle 还要补 `AssetNames.Bundles`、对应条目名常量、`AssetCatalog` 属性与 csproj 的一条 `EmbeddedResource`，`LogicalName` 写完整字面量 `assets/<bundle>.zst`，因为 bundle 键带 `/` 时元数据拼不出来。
5. `delivery` 不随包分发，只走 `AssetSyncService` 在线同步，不进这两个清单。

包内条目名当前都是扁平文件名、不含 `/`；`AssetPack` 接受相对 `/` 分段名，但分段会稀释整包一个 zstd 会话的跨文件冗余。

## 清单契约

- `manifest.tsv` 是**文件行**，六列制表符分隔：`bundle`、`path`、解压长度、小写 SHA-256、编码、`origin`。编码当前只接受 `zstd`；`origin` 只接受 `source` 与 `generated`（`firmware/magic` 走后者）。
- `packs.tsv` 是**包行**，三列制表符分隔：`bundle`、`zipLength`、`frameSha256`。`zipLength` 是该帧解码后的字节长度（即帧内存储式 ZIP 的大小），`frameSha256` 是 `.zst` 帧文件自身的摘要。
- 四个帧、两份清单与 csproj 的 `EmbeddedResource` 列表必须同进同退；正文按 `bundle`（再按 `path`）序数排序。
- 校验分四道：帧层（`zipLength` + `frameSha256`）→ ZIP 层（逐条目 CRC 与声明长度）→ 文件层（`manifest.tsv` 的长度与 SHA-256）→ 上限。
- 上限：`AssetLimits` 管单条目 256 MiB、单 bundle 1 GiB、清单 1 MiB、条目 4096；`AssetPack` 管单包 ZIP 256 MiB、单包条目 4096。

## 验证

```powershell
dotnet build UotanStudio.Assets/UotanStudio.Assets.csproj --nologo
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --filter-namespace UotanStudio.Tests.Assets --minimum-expected-tests 1
dotnet build UotanStudio.slnx --no-restore --nologo -c Debug
```

每个包都要核对：帧文件 SHA-256 等于 `packs.tsv` 的 `frameSha256`；帧解码长度等于 `zipLength`；每个条目解码长度与 SHA-256 等于 `manifest.tsv` 对应行。真实设备与图形路径不在本 skill 的证明范围内。

## 常见问题

- 消费方 `KeyNotFoundException`：清单里没有该 `(bundle, path)`，或 `path` 用了目录分隔符。包内条目名必须是纯文件名。
- 运行时找不到资源：csproj 漏了该帧的 `EmbeddedResource`，或 `LogicalName` 没有写成 `assets/<bundle>.zst` 的完整字面量。
- `InvalidOperationException`（bundle 未随包）：csproj 没有内嵌该包，或清单里没有该 bundle 的行。
- 清单差异出现整批重排：`origin` 或 `path` 变了；排序是序数的，按字节比较重排，不要手改回去。
- 构建不再需要 `EmbeddedAssetsRoot`、`SkipBundledAssetsValidation` 或 `obj/embedded-assets` 缓存；若仍看到这些提示，说明有旧文档或旧脚本残留。
