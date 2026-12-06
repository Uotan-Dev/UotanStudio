---
name: embedded-asset-bundles
description: >-
  Add, update or remove a zstd-compressed binary bundle embedded through
  UotanStudio.Assets. Use when a project needs to ship new non-source payloads
  (fonts, native libraries, vendor drivers, update binaries, generated tables),
  when regenerating the local manifest fragment (fonts, firmware/magic) or the
  prepare cache, or when an embedded asset lookup fails because the bundle key,
  frame name or manifest row is out of sync.
license: MIT
---

# 内嵌资源包增删

本 skill 定义随程序集分发二进制负载的流程：负载 → 帧与清单 → `AssetCatalog`/`AssetStore`。资源统一由 `UotanStudio.Assets` 管理；版本库保留**本地 bundle**（字体帧与 `firmware/magic` 生成帧），其余 bundle（驱动、`ohos/device`、`delivery`、可选 `scrcpy`）由远程资源仓库 `uotan-dev/uotanstudio.assets` 提供，构建前经 `tools/prepare-embedded-assets.cs` 展开到 `UotanStudio.Assets/obj/embedded-assets/<ref>` 缓存，csproj 从该缓存与 `Assets/fonts`、`Assets/firmware/magic` 嵌入。

## 何时使用

- 需要随包分发非源码负载：字体、原生库、厂商 Windows 驱动、卡刷更新器、生成式规则表。
- 已有 bundle 换了负载或换了来源，需要刷新 prepare 缓存、本地清单片段或资源仓库的 `index.json`。
- 构建报缓存缺清单或帧，或消费方报 `KeyNotFoundException`、`InvalidOperationException`、清单校验失败，怀疑键、帧名或清单行不同步。

## 入口

```text
UotanStudio.Assets/Assets/fonts/<path>.zst                    字体帧（本地 bundle）
UotanStudio.Assets/Assets/firmware/magic/<path>.zst           magic 生成帧（本地 bundle）
UotanStudio.Assets/Assets/manifest.tsv                        本地清单片段，脚本生成，不手改
UotanStudio.Assets/obj/embedded-assets/<ref>/frames/<bundle>/ 远程 bundle 的帧（prepare 缓存）
UotanStudio.Assets/obj/embedded-assets/<ref>/manifest.tsv     合并清单，程序集内嵌的那一份
UotanStudio.Assets/UotanStudio.Assets.csproj                  逐 bundle 的 EmbeddedResource 与校验门
UotanStudio.Assets/AssetNames.cs                              稳定键与文件名常量
UotanStudio.Assets/AssetCatalog.cs                            对外暴露的 AssetBundle 属性
tools/prepare-embedded-assets.cs                              把远程帧与本地行展开进缓存
tools/publish-embedded-assets.cs                              把缓存帧发布回资源仓库并更新 index.json
tools/compress-embedded-assets.cs                             字体帧压缩、magic 帧索引与本地片段生成器（--check 只校验）
```

先确认门面已经在位：

```powershell
Test-Path UotanStudio.Assets/AssetCatalog.cs
Test-Path tools/prepare-embedded-assets.cs
Test-Path tools/compress-embedded-assets.cs
```

## 远程 bundle（驱动、ohos/device、delivery、可选 scrcpy）

1. 放帧并补索引：把帧放进资源仓库工作副本的 `frames/<bundle>/<path>.zst`，并在它的 `index.json` 补一条文件记录（`framePath`、`encoding`、`origin`、`uncompressedLength`、`sha256`、`frameSha256`）。
2. 展开缓存：`dotnet run tools/prepare-embedded-assets.cs -- --source <资源仓库工作副本>`。
3. 加 EmbeddedResource：csproj 按 bundle 加一组，`LogicalName` 必须写 `%(Filename)%(Extension)`，否则 `.zst` 后缀会被丢掉：

```xml
<EmbeddedResource Include="$(EmbeddedAssetsRoot)\frames\<bundle>\*.zst">
  <LogicalName>assets/<bundle>/%(Filename)%(Extension)</LogicalName>
  <WithCulture>false</WithCulture>
</EmbeddedResource>
```

4. 补稳定键：新 bundle 要同时进 `AssetNames.Bundles`（以及该 bundle 的文件名常量）与 `AssetCatalog` 的属性，否则消费方拿不到 `AssetBundle`。
5. 核对：`dotnet run tools/publish-embedded-assets.cs -- --repository <资源仓库工作副本> --version <YYYY.MM.DD> --revision <n> --check` 逐条比对 `index.json` 与 `frames/`，再审查合并清单 `obj/embedded-assets/<ref>/manifest.tsv` 的新增行。

资源 path 只能是纯文件名，自带目录结构的负载用 `__` 编码一级目录（`x64__usb2ser.sys` 代表 `x64/usb2ser.sys`），由消费方物化时还原。发布选择排除 `fonts` 与 `firmware/magic`，它们不会出现在资源仓库里。

## 本地 bundle（字体与 firmware/magic，随版本库）

在 `tools/compress-embedded-assets.cs` 的 `specs` 表加一条 `BundleSpec`（键、目标目录、源目录、匹配模式、`Generated`、`Optional`，需要精确挑选文件时再传 `Payloads` 表），然后：

```powershell
dotnet run tools/compress-embedded-assets.cs
dotnet run tools/compress-embedded-assets.cs -- --check
```

字体帧按原始 TTF 压缩，原始负载放在 `reference/resource/fonts-source/`（用 `--fonts-source <dir>` 指向别处），源文件缺失时非 `--check` 运行会拒绝对该面压缩；`firmware/magic` 的帧由 `UotanStudio.Firmware.MagicGen` 直接写进 `Assets/firmware/magic`，`specs` 里用 `Generated: true` 只索引、不重新压缩。脚本把这四行写进 `Assets/manifest.tsv` 这个本地片段（两行头部注释 + fonts 三行 + magic 一行），prepare 会把它们并进合并清单。

## 清单契约

- 程序集内嵌的是合并清单（远程条目 + 本地行）；版本库里的 `Assets/manifest.tsv` 只是本地片段。两者都是六列制表符分隔：`bundle`、`path`、解压长度、小写 SHA-256、编码、`origin`，正文按 `bundle` 与 `path` 序数排序。
- 编码当前只接受 `zstd`；`origin` 只接受 `source`（帧由原始负载压缩）与 `generated`（负载由生成器产出，`firmware/magic` 走这条）。
- 上限在 `AssetLimits`：单条 256 MiB、单 bundle 1 GiB、清单 1 MiB；条目总数上限 4096。
- 帧缺失、截断、不是 zstd 帧、解出长度或摘要与清单不符时抛 `InvalidDataException`，消息带资源名与期望/实际值。

## 验证

```powershell
dotnet run tools/prepare-embedded-assets.cs -- --check --source <资源仓库工作副本>
dotnet run tools/compress-embedded-assets.cs -- --check
dotnet run tools/publish-embedded-assets.cs -- --repository <资源仓库工作副本> --version <YYYY.MM.DD> --revision <n> --check
dotnet build UotanStudio.Assets/UotanStudio.Assets.csproj --nologo
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-namespace UotanStudio.Tests.Assets --minimum-expected-tests 1
dotnet build UotanStudio.slnx --no-restore --nologo -c Debug
```

三个 `--check` 通过只证明缓存、本地片段与资源仓库三者自洽；消费方能否读到条目还要看它自己的定向测试。真实设备、真实驱动暂存与图形路径不在本 skill 的证明范围内。

## 常见问题

- 消费方 `KeyNotFoundException`：清单里没有该 `(bundle, path)`，或 `path` 用了目录分隔符。资源 path 必须是纯文件名。
- 构建报缓存缺清单或帧（`ValidateBundledAssets`）：没跑 prepare，或 `-p:EmbeddedAssetsRoot` 指到了空目录。
- 运行时找不到资源：csproj 漏了该 bundle 的 `EmbeddedResource` 组，或 `LogicalName` 没写 `%(Filename)%(Extension)`。
- `InvalidOperationException`（bundle 未随包）：该 bundle 没有在资源仓库发布（`scrcpy` 默认如此），或本次构建的 RID 排除了驱动帧。
- 清单差异出现整批重排：`origin` 或 `path` 变了；排序是序数的，按字节比较重排，不要手改回去。
- `publish` 报 `Assets.Publish.ManifestStale`：缓存帧与清单行不符，重跑 prepare；本地行（fonts、firmware/magic）不会被发布，出现它们说明发布选择被改坏了。