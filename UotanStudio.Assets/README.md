# UotanStudio.Assets

内嵌二进制资源的统一存储与门面，根命名空间 `UotanStudio.Assets`。构建期把各 bundle 的 zstd 帧与 `manifest.tsv` 内嵌进程序集；运行期由 `AssetCatalog` 暴露资源包，`AssetStore` 负责解码、校验、物化与抽取。本库引用 `UotanStudio.Hash`、`UotanStudio.Compress` 与 `UotanStudio.Net`；`Net` 只用于显式的远程同步与运行期更新服务，`AssetCatalog`/`AssetStore` 的运行期路径默认离线，未显式调用 `AssetSyncService` 时不会产生网络请求。

## 职责

- 保存随包的二进制负载：MiSans 字形、OpenHarmony 采集库与控制代理、卡刷更新器、magic(5) 规则表，另有可选的 scrcpy 服务端 jar。厂商驱动包支持已移除，本库不再提供任何驱动键。
- 解析内嵌清单，把六列行模型化成 `AssetBundle`/`AssetEntry`，并给每个 bundle 一个只覆盖自身行的摘要。
- 解码 zstd 帧并按清单校验解出长度与 SHA-256 后再交出字节。
- 把 bundle 物化到 `%TEMP%` 缓存目录，或抽取到调用方指定的目录。
- 不负责负载的来源、许可证与格式语义：来源索引见 `Assets/README.md` 与各子目录文档。

## 公共 API

| 类型 | 成员 | 语义 |
| --- | --- | --- |
| `AssetCatalog` | `Fonts` | `fonts` bundle：可变字形 `MiSansVF.ttf`，启动时解码进内存，宿主按请求字重设置其 `wght` 轴。 |
| `AssetCatalog` | `OhosDevice` | `ohos/device` bundle：UI Test 采集库与控制代理。 |
| `AssetCatalog` | `DeliveryUpdater` | `delivery` bundle：`update-binary-arm64`。 |
| `AssetCatalog` | `MagicRules` | `firmware/magic` bundle：`CompiledMagicData`。 |
| `AssetCatalog` | `ScrcpyServer` | 可选 `scrcpy` bundle：`scrcpy-server.jar`；仓库不分发该二进制时 `IsPresent` 为 `false`。 |
| `AssetCatalog` | `Bundles` | 清单声明的全部 bundle，按声明顺序；未随包的 bundle 也在其中，只是为空。 |
| `AssetBundle` | `Key` | bundle 键，同时是资源根下的相对目录，例如 `ohos/device`。 |
| `AssetBundle` | `Entries` | 条目，按 `Path` 序数排序。 |
| `AssetBundle` | `Digest` | 规范行（键、路径、长度、摘要）的小写 SHA-256；未随包时为空串；只覆盖本 bundle 的行，其它 bundle 变化不会让它失效。 |
| `AssetBundle` | `IsPresent` | 本次构建是否至少有一个条目。 |
| `AssetBundle` | `this[string path]` | 取包内指定文件名的条目；文件不存在抛 `KeyNotFoundException`。 |
| `AssetEntry` | `Bundle` / `Path` / `Length` / `Sha256` / `Encoding` | 清单一行：所属 bundle 键、包内文件名（不含分隔符）、解压字节长度、解码字节的小写十六进制 SHA-256、编码（当前只有 `AssetEncoding.Zstd`）。 |
| `AssetStore` | `Read(AssetEntry)` | 解码并校验一个条目，返回新数组；数组归调用方。 |
| `AssetStore` | `Read(AssetBundle, string)` | 同上，按 bundle 与包内文件名取条目。 |
| `AssetStore` | `Materialize(AssetBundle, CancellationToken)` | 把 bundle 的每个文件写入缓存目录并返回该目录；重复调用复用目录，只重写长度与清单不符的文件。 |
| `AssetStore` | `Extract(AssetBundle, string, CancellationToken)` | 把 bundle 的每个文件写入必须已存在的目录，按清单顺序返回文件名。 |

`AssetNames` 提供稳定的键与文件名常量：`Bundles.Fonts`/`OhosDevice`/`DeliveryUpdater`/`MagicRules`/`ScrcpyServer`，`Fonts.Variable`/`Fonts.Monospace`/`Fonts.MonospaceItalic`、`Delivery.Updater`、`Magic.Rules`、`Scrcpy.ServerJar`。厂商驱动键已随驱动包支持一并移除。

## 用法

读取单个条目：

```csharp
using UotanStudio.Assets;

var regular = AssetStore.Read(AssetCatalog.Fonts, AssetNames.Fonts.Variable);
var monospace = AssetCatalog.Fonts[AssetNames.Fonts.Monospace];
var monospaceBytes = AssetStore.Read(monospace);
```

物化到缓存目录：

```csharp
using UotanStudio.Assets;

var cancellationToken = CancellationToken.None;
var directory = AssetStore.Materialize(AssetCatalog.OhosDevice, cancellationToken);
foreach (var entry in AssetCatalog.OhosDevice.Entries)
{
    Console.WriteLine(Path.Combine(directory, entry.Path));
}
```

抽取到指定目录：

```csharp
using UotanStudio.Assets;

var staging = Path.Combine(Path.GetTempPath(), "UotanStudio", "delivery-updater");
Directory.CreateDirectory(staging);
var written = AssetStore.Extract(AssetCatalog.DeliveryUpdater, staging);
```

## 远程资源同步（显式）

`AssetSyncService` 把远程资源仓库的目录与帧同步到调用方目录。它不会被 `AssetCatalog`/`AssetStore` 隐式调用；只有构造服务并调用 `FetchCatalogAsync`/`SynchronizeAsync` 才会联网。

### 目录契约

远程 `index.json` 由资源仓库（默认 `uotan-dev/uotanstudio.assets`）发布，结构如下：

```json
{
  "schemaVersion": 1,
  "sourceVersion": "2026.12.03",
  "sourceRevision": 5,
  "sourceCommit": "pending",
  "bundles": [
    {
      "bundle": "delivery",
      "files": [
        {
          "path": "update-binary-arm64",
          "framePath": "frames/delivery/update-binary-arm64.zst",
          "encoding": "zstd",
          "origin": "source",
          "uncompressedLength": 2002464,
          "sha256": "32cbc832c636b660b331844fdd75c5df3fd606bd10f5c9f02d9b8bc25eba9567",
          "frameSha256": "9fc7445ea97bceb75986143fa97a0fbb4a7d6701c2187367d0488d946304a9fe"
        }
      ]
    }
  ]
}
```

`AssetSourceCatalog.Parse` 只接受 `schemaVersion=1`，并要求：bundle 与 path 的各段不超过 128 字符且不含分隔符或穿越段；`framePath` 以 `frames/` 开头，拒绝绝对路径、盘符、反斜杠与 `..`；`encoding` 必须是 `zstd`；两个摘要都是 64 位小写十六进制；`(bundle, path)` 唯一；条目不超过 4096 条。失败抛 `InvalidDataException`，消息中英双语，稳定标记写入异常的 `Data`；`AssetSyncService` 再以携带 `AssetSyncException.ErrorCode` 的异常重抛。

### API

| 类型 | 成员 | 语义 |
| --- | --- | --- |
| `AssetSourceOptions` | `Owner` / `Repository` / `Ref` / `IndexPath` / `MaxCatalogBytes` / `MaxFrameBytes` / `EnableMirrors` / `RequestTimeout` / `ExpectedSourceVersion` / `ExpectedSourceRevision` / `Validate()` | 仓库位置与传输上限；默认 `uotan-dev/uotanstudio.assets`、`main`、`index.json`、4 MiB 目录、256 MiB 帧、每次尝试 30 秒、启用镜像。 |
| `AssetSourceCatalog` | `SchemaVersion` / `SourceVersion` / `SourceRevision` / `SourceCommit` / `Entries` / `Parse(ReadOnlySpan<byte>)` / `Parse(string)` | 已校验目录；`Entries` 按 bundle、path 展平排序。 |
| `AssetSourceEntry` | `Bundle` / `Path` / `FramePath` / `Encoding` / `Origin` / `UncompressedLength` / `Sha256` / `FrameSha256` | 目录中的一个文件；`Encoding` 当前只有 `AssetEncoding.Zstd`。 |
| `IAssetSourceTransport` | `UsedHost` / `GetCatalogAsync` / `GetFrameAsync` | 目录与帧的字节来源；测试与离线工具可实现该接口。 |
| `HttpAssetSourceTransport` | `UsedHost` / `GetCatalogAsync` / `GetFrameAsync` | 默认实现：逻辑地址为 `https://github.com/{Owner}/{Repository}/raw/{Ref}/{IndexPath}` 与 `.../{FramePath}`，经 `HttpDownload` 取字节；所有前缀代理镜像（含 atomgit）按同一路径规则派生，`EnableMirrors=false` 时只走源站。 |
| `AssetSyncService` | `AssetSyncService(IAssetSourceTransport[, AssetSourceOptions])` / `AssetSyncService(HttpClient, AssetSourceOptions)` / `Options` / `FetchCatalogAsync` / `SynchronizeAsync(string targetDirectory, IReadOnlyCollection<string>? bundles = null, CancellationToken = default)` | 显式同步入口；`bundles` 为空表示全部资源包。 |
| `AssetSyncReport` | `SourceVersion` / `SourceRevision` / `RequestedBundles` / `Added` / `Updated` / `Unchanged` / `Skipped` / `TotalBytes` / `Duration` / `UsedHost` | 一次同步的统计；`TotalBytes` 只累计 Added 与 Updated 的解码字节。 |
| `AssetErrorCodes` / `AssetSyncException` | 稳定错误码与携带 `ErrorCode` 的异常 | 见下方错误码表。 |

### 流程与写入语义

1. 读取目录并检查 `MaxCatalogBytes`，解析后校验 schema 与版本元数据；设置了 `ExpectedSourceVersion`/`ExpectedSourceRevision` 时与目录比较，不一致抛 `VersionMismatch`。
2. 按 `bundles` 过滤条目，未选中的计入 `Skipped`。
3. 逐条处理：目标文件已存在且长度、SHA-256 都与目录一致时计入 `Unchanged`，不下载帧；否则下载帧，先校验 `frameSha256`，再经 `CompressionService` 以 `zstd` 解压（输出上限为声明的 `uncompressedLength`），校验长度与 `sha256`，在目标同目录写临时文件后一次移动替换。
4. 任一步失败都抛 `AssetSyncException`（`ErrorCode` 为下表之一），既有目标保持原样，临时文件在 `finally` 中删除。

`Ref` 默认跟随远程分支，目录的 `sourceVersion`/`sourceRevision` 由远程 `index.json` 决定，因此资源更新后无需改动本库或调用方代码。需要复现某次构建时才设置 `ExpectedSourceVersion`/`ExpectedSourceRevision`：两者为空即不校验版本，只按目录内容与摘要校验。

示例：

```csharp
using UotanStudio.Assets;

using var client = new HttpClient();
var options = new AssetSourceOptions
{
    Ref = "main",
};
var service = new AssetSyncService(client, options);
var report = await service.SynchronizeAsync(targetDirectory, ["ohos/device"], cancellationToken);
```

### 错误码

| 错误码 | 触发条件 |
| --- | --- |
| `Assets.Source.CatalogUnavailable` | 没有任何候选源成功送出目录。 |
| `Assets.Source.CatalogInvalid` | 目录为空、超出上限、不是合法 JSON、`encoding` 不是 `zstd`、摘要或长度不可用、`(bundle,path)` 重复、条目超过 4096。 |
| `Assets.Source.SchemaUnsupported` | `schemaVersion` 不是 1。 |
| `Assets.Source.VersionMismatch` | `sourceVersion`/`sourceRevision` 不可用，或与 `ExpectedSourceVersion`/`ExpectedSourceRevision` 不一致。 |
| `Assets.Source.PathRejected` | bundle、path 或 `framePath` 越界、含分隔符/盘符/`..`，或解析出的目标落在目标根之外。 |
| `Assets.Source.DigestMismatch` | 帧摘要或解码后摘要与目录记录不符。 |
| `Assets.Source.LengthMismatch` | 帧不是可解出声明长度的 zstd 帧，或解出长度与声明不符。 |
| `Assets.Source.FrameMissing` | 目录引用的帧在所有源上返回 404，或传输实现给出空字节。 |
| `Assets.Source.DownloadFailed` | 帧无法下载，或帧超过 `MaxFrameBytes`。 |

远程同步不改变 `AssetCatalog`/`AssetStore` 的行为，也不参与内嵌帧的读取；它只把经过同一套长度与摘要规则的字节写到调用方目录。

镜像路由由 `UotanStudio.Net` 的内置镜像列表决定，本库不持有镜像地址：`HttpDownload` 对 `github.com` 地址追加启用中的镜像，源站与所有前缀代理镜像共用 `/{owner}/{repo}/raw/{ref}/...` 路径形状（`atomgit` 因此得到 `https://atomgit.com/{owner}/{repo}/raw/{ref}/...`）。因此 `tools/embedded-assets-source.json` 的 `mirrors` 字段只用于记录与人工核对，`EnableMirrors=true` 才是启用镜像的开关。

## 运行期覆盖层与自动更新

主程序运行期不锁定资源版本：宿主（`AssetOverlayCoordinator`）在启动期装载已提交的覆盖层，随后在后台检查远程目录。`UotanStudio.Assets` 只提供状态、覆盖层与检查/更新 API，装载时机与失败策略由宿主决定。

### 持久化布局

`AssetUpdateService.CheckAndUpdateAsync(payloadDirectory, stateDirectory, ct)` 维护两个目录：

```text
<stateDirectory>/state.json              已提交状态：sourceVersion、sourceRevision、sourceCommit、indexSha256、syncedAt
<stateDirectory>/index.json              本次提交的目录快照，与 state.indexSha256 对应
<payloadDirectory>/<bundle>/<path>       已校验负载
```

两个文件各自经同目录临时文件原子替换，且只在同步全部成功后才提交。快照摘要是两者的绑定：`AssetOverlay.Load(payloadDirectory, stateDirectory)` 在状态缺失、快照缺失、快照摘要不符或快照版本与状态不一致时返回 `null`。

### API

| 类型 | 成员 | 语义 |
| --- | --- | --- |
| `AssetUpdateState` | `SourceVersion` / `SourceRevision` / `SourceCommit` / `IndexSha256` / `SyncedAt` / `Load(path)` / `Save(path, state)` | 已提交状态；文件缺失时 `Load` 返回 `null`，坏文件抛 `InvalidDataException`。 |
| `AssetUpdateOutcome` | `UpToDate` / `Updated` | 本次检查的结局。 |
| `AssetUpdateResult` | `Outcome` / `PreviousState` / `CurrentState` / `Synchronization` / `Downloaded` | 前后状态、同步报告与实际是否下载了帧；`Downloaded` 只在 Added/Updated 非零时为真。 |
| `AssetUpdateService` | `AssetUpdateService(IAssetSourceTransport, AssetSourceOptions)` / `AssetUpdateService(HttpClient, AssetSourceOptions)` / `CheckAndUpdateAsync(payloadDirectory, stateDirectory, ct)` | 摘要比对 → 版本比较 → 同步 → 提交状态与快照。 |
| `AssetOverlay` | `Load(payloadDirectory, stateDirectory)` / `PayloadDirectory` / `State` / `Entries` / `TryRead(bundle, path, out payload)` | 已提交负载的已校验视图；`Entries` 暴露 `AssetOverlayEntry` 的 `Bundle`/`Path`/`Length`/`Sha256`/`LocalPath`。 |
| `AssetStore` | `SetOverlay(overlay)` / `Overlay` | 宿主显式安装或清除覆盖层；`Read`/`Materialize`/`Extract` 覆盖优先、缺失回落、摘要不符报错。 |

### 检查与提交语义

1. 读取 `state.json`（坏文件立即失败），取远程 `index.json` 并计算小写 SHA-256。
2. 状态存在且 `indexSha256` 与远程一致 → `UpToDate`：不请求任何帧，也不写状态。
3. 远程版本按 `yyyy.MM.dd` 日期版本、再按 `sourceRevision` 比较；远程更旧时默认返回 `UpToDate` 并保留本地，只有 `AssetSourceOptions.ForceDowngrade = true` 才允许替换。
4. 其余情况调用 `AssetSyncService.SynchronizeAsync` 同步全部资源包：已存在且长度、SHA-256 一致的文件计 `Unchanged`，不重下；任一帧失败都不会覆盖既有文件。
5. 同步成功后才写快照与状态并返回 `Updated`；失败时旧状态、旧快照与旧负载保持不变。更新服务从不设置 `ExpectedSourceVersion`/`ExpectedSourceRevision`。

### 覆盖层语义

- 宿主在启动期、首个窗口之前调用 `AssetOverlay.Load` 与 `AssetStore.SetOverlay`；装载或更新失败只应记录日志并继续使用已有覆盖层与内嵌资源。
- 覆盖层包含 `(bundle, path)` 时，`AssetStore.Read(AssetEntry)`、`Read(AssetBundle, string)`、`Materialize`、`Extract` 优先使用覆盖文件；未覆盖的组合回落内嵌帧。
- `Materialize`/`Extract` 还会追加覆盖层中该 bundle 独有、内嵌清单没有的文件；`Extract` 返回的名单为内嵌顺序加追加项。
- 覆盖层文件缺失、长度或 SHA-256 与目录不符时抛 `InvalidDataException`（`Assets.Source.OverlayPayloadInvalid`），绝不静默回落内嵌帧。
- 未调用 `SetOverlay` 时行为与之前完全一致；覆盖层只由宿主显式装载。

新增错误码：`Assets.Source.UpdateStateInvalid`（状态或快照不可用）、`Assets.Source.OverlayPayloadInvalid`（覆盖层文件缺失或长度、摘要不符）。
## 缓存布局

```text
%TEMP%/UotanStudio/assets/<bundle>/<bundle 摘要前 16 位>/
```

- bundle 键按 `/` 拆成多级目录，例如 `%TEMP%/UotanStudio/assets/ohos/device/1f3c9a2b7d4e5061/`。
- 末级目录名取 `AssetBundle.Digest` 的前 16 位十六进制：bundle 内容一变就落到新目录，无关 bundle 的缓存不受影响。
- 物化复用同一目录，只重写长度与清单不符的文件；写入经同目录临时文件加原子替换，失败时删除临时文件。
- 缓存目录是派生产物，可随时删除；下一次 `Materialize` 会重建。

## 异常语义

| 情形 | 异常 |
| --- | --- |
| `bundle` 或 `entry` 参数为 `null` | `ArgumentNullException` |
| `Extract` 的目标目录参数为空或空白 | `ArgumentException` |
| `Extract` 的目标目录不存在 | `DirectoryNotFoundException` |
| bundle 未随包就调用 `Materialize` 或 `Extract` | `InvalidOperationException` |
| 包内没有该文件名 | `KeyNotFoundException` |
| 帧缺失、被截断、不是 zstd、解出长度或摘要与清单不符 | `InvalidDataException` |
| 远程目录或帧同步失败 | `AssetSyncException`（`ErrorCode` 见“远程资源同步（显式）”的错误码表） |

异常消息中英双语，并带上资源名、期望值与实际值。长度与摘要校验只发生在 `AssetStore` 内部，调用方不要重复实现。

## 上限常量

上限由 `AssetLimits`（internal）声明，并由清单解析与帧读取执行：

| 常量 | 值 | 含义 |
| --- | ---: | --- |
| `MaximumManifestBytes` | 1 MiB | `manifest.tsv` 字节上限 |
| `MaximumEntries` | 4,096 | 清单条目数上限 |
| `MaximumBundleKeyLength` | 128 | bundle 键（含 `/` 的完整相对目录）长度上限 |
| `MaximumPathLength` | 128 | bundle 的单个目录段与包内文件名长度上限 |
| `MaximumEntryBytes` | 256 MiB | 单条解压长度上限，也是单个内嵌帧的字节上限 |
| `MaximumBundleBytes` | 1 GiB | 单个 bundle 声明总长上限 |

资源布局、清单六列与新 bundle 的接入流程见 `AGENTS.md`；资源来源与许可证索引见 `Assets/README.md`。