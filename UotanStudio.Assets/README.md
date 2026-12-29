# UotanStudio.Assets

内嵌二进制资源的统一存储与门面，根命名空间 `UotanStudio.Assets`。构建直接将**每个资源包对应的一个 zstd 帧**（帧内是存储式 ZIP，外层 zstd 默认 level 22 / windowLog 25），连同逐文件的 `manifest.tsv` 与逐包的 `packs.tsv` 一起内嵌进程序集；运行期由 `AssetCatalog` 暴露资源包，`AssetStore` 负责解码、校验、物化与抽取。本库引用 `UotanStudio.Paths`、`UotanStudio.Hash`、`UotanStudio.Compress` 与 `UotanStudio.Net`；`Net` 只用于显式的远程同步与运行期更新服务，`AssetCatalog`/`AssetStore` 的运行期路径默认离线，未显式使用远程传输、同步或更新服务时不会产生网络请求。

## 职责

- 保存随包的二进制负载：内嵌字形、HDC 投屏采集库与控制代理、magic(5) 规则表。本库不提供任何驱动包键，也不内嵌卡刷更新器。
- 以“一个资源包一个帧”为单位内嵌、发布与解码：帧解出的是存储式 ZIP，压缩全部交给外层 zstd。
- 解析两个内嵌清单：`manifest.tsv` 的文件行模型化为 `AssetEntry`，`packs.tsv` 的包行模型化为 `AssetPackInfo`，并给每个 bundle 一个只覆盖自身行的摘要。
- 读包时先校验帧层（`zipLength` + `frameSha256`），再按 `manifest.tsv` 逐条目校验长度与 SHA-256，最后交出字节。
- 把 bundle 物化到 `PathRoots.TempRoot` 下的缓存目录，或抽取到调用方指定的目录。
- 不负责负载的来源、许可证与格式语义：来源索引见 `Assets/README.md` 与各子目录文档。

## 帧布局

每个资源包恰好对应一个 `.zst` 帧，逻辑资源名恒为 `assets/<bundle>.zst`。帧解出的内容是一个**存储式 ZIP**（条目 `CompressionLevel.NoCompression`，保留逐条目 CRC 与中央目录），再由一个 zstd 帧承载。编解码在 `UotanStudio.Compress.Application.Packs.AssetPack`，本库只消费。

| bundle | 条目（包内扁平名） | 帧逻辑名 |
| --- | --- | --- |
| `fonts/misans` | `MiSansVF.ttf` | `assets/fonts/misans.zst` |
| `fonts/jetbrains-mono` | `JetBrainsMonoVF.ttf`、`JetBrainsMonoItalicVF.ttf` | `assets/fonts/jetbrains-mono.zst` |
| `firmware/magic` | `CompiledMagicData` | `assets/firmware/magic.zst` |
| `mirroring` | HDC 投屏的 20 个 `.so` | `assets/mirroring.zst` |

整包一个 zstd 会话才能跨文件复用冗余，ZIP 自身的目录层只用于 CRC 与长度；`AssetPack` 接受相对的 `/` 分段条目名，但当前四个包都用扁平文件名。

### 校验层级

1. **帧层**：按 `packs.tsv` 的 `zipLength` 作为解帧的期望长度，并在解帧前比对帧文件自身的 `frameSha256`。
2. **ZIP 层**：`AssetPack` 逐条目校验 CRC 与中央目录声明的长度，条目名越界或帧被截断在这里就失败。
3. **文件层**：按 `manifest.tsv` 的长度与 SHA-256 校验解出的条目字节。
4. **上限**：单条目 256 MiB、单包 ZIP ≤ 256 MiB、单包条目 ≤ 4096。

## 清单

两个清单都是内嵌资源，职责不同：

- `assets/manifest.tsv` —— **文件行**，六列制表符分隔：`bundle`、`path`、解压长度、小写 SHA-256、编码（当前只接受 `zstd`）、`origin`。每行是包内一个条目，长度与摘要指该条目解出后的字节。
- `assets/packs.tsv` —— **包行**，三列制表符分隔：`bundle`、`zipLength`、`frameSha256`。每行一个资源包，`zipLength` 是帧解码后的长度（即帧内存储式 ZIP 的大小），`frameSha256` 是 `.zst` 帧文件自身的摘要。

版本库里的两份就是程序集内嵌的完整清单，覆盖四个包；它们与四个帧一起更新，不得手改。

## 公共 API

| 类型 | 成员 | 语义 |
| --- | --- | --- |
| `AssetCatalog` | `MiSans` | `fonts/misans` bundle：可变字形 `MiSansVF.ttf`，启动时解码进内存，宿主按请求字重设置其 `wght` 轴。 |
| `AssetCatalog` | `JetBrainsMono` | `fonts/jetbrains-mono` bundle：正体 `JetBrainsMonoVF.ttf` 与斜体 `JetBrainsMonoItalicVF.ttf`。 |
| `AssetCatalog` | `MagicRules` | `firmware/magic` bundle：`CompiledMagicData`。 |
| `AssetCatalog` | `Mirroring` | `mirroring` bundle：HDC 投屏采集库与控制代理，内嵌帧不含 `scrcpy-server.jar`。 |
| `AssetCatalog` | `Bundles` | 清单声明的全部 bundle，按声明顺序；未随包的 bundle 也在其中，只是为空。 |
| `AssetBundle` | `Key` | bundle 键，例如 `fonts/misans`；它同时是帧逻辑名里 `assets/` 与 `.zst` 之间的那一段。 |
| `AssetBundle` | `Pack` | 该资源包唯一帧的身份（`AssetPackInfo`）；未随包时为 `null`。 |
| `AssetBundle` | `Entries` | 条目，按 `Path` 序数排序。 |
| `AssetBundle` | `Digest` | 规范行（键、路径、长度、摘要）的小写 SHA-256；未随包时为空串；只覆盖本 bundle 的行，其它 bundle 变化不会让它失效。 |
| `AssetBundle` | `IsPresent` | 本次构建是否至少有一个条目。 |
| `AssetBundle` | `this[string path]` | 取包内指定条目名的条目；条目不存在抛 `KeyNotFoundException`。 |
| `AssetPackInfo` | `Bundle` / `ZipLength` / `FrameSha256` | `packs.tsv` 的一行：所属 bundle 键、帧解码后的字节长度（即帧内存储式 ZIP 的大小）、帧文件自身的小写十六进制 SHA-256。 |
| `AssetEntry` | `Bundle` / `Path` / `Length` / `Sha256` / `Encoding` | `manifest.tsv` 的一行：所属 bundle 键、包内条目名（不含分隔符）、解压字节长度、解码字节的小写十六进制 SHA-256、编码（当前只有 `AssetEncoding.Zstd`）。 |
| `AssetStore` | `Read(AssetEntry)` | 优先读取覆盖层，否则校验帧、解码该条目并按 `manifest.tsv` 校验，返回新数组；数组归调用方。 |
| `AssetStore` | `Read(AssetBundle, string)` | 同上，按 bundle 与包内条目名取条目。 |
| `AssetStore` | `Materialize(AssetBundle, CancellationToken)` | 把 bundle 的每个条目写入缓存目录并返回该目录；重复调用复用目录，复用前检查长度，覆盖层文件还要核对 SHA-256。 |
| `AssetStore` | `Extract(AssetBundle, string, CancellationToken)` | 把 bundle 的每个条目写入必须已存在的目录，按内嵌清单顺序返回条目名并追加覆盖层独有文件名。 |

`AssetNames` 提供稳定的键与条目名常量：`Bundles.MiSansFonts`/`JetBrainsMonoFonts`/`MagicRules`/`Mirroring`，`Fonts.Variable`/`Fonts.Monospace`/`Fonts.MonospaceItalic`，`Magic.Rules`，`Mirroring.ServerJar`。驱动包与内嵌卡刷更新器不属于随包资源，`AssetNames` 不提供对应的驱动键或 `delivery` 键。

## 用法

读取单个条目：

```csharp
using UotanStudio.Assets;

var regular = AssetStore.Read(AssetCatalog.MiSans, AssetNames.Fonts.Variable);
var monospace = AssetCatalog.JetBrainsMono[AssetNames.Fonts.Monospace];
var monospaceBytes = AssetStore.Read(monospace);
```

查看某个资源包的帧身份：

```csharp
using UotanStudio.Assets;

var pack = AssetCatalog.Mirroring.Pack;
if (pack is not null)
{
    Console.WriteLine($"{pack.Bundle}: zip={pack.ZipLength} frame={pack.FrameSha256}");
}
```

物化到缓存目录：

```csharp
using UotanStudio.Assets;

var cancellationToken = CancellationToken.None;
var directory = AssetStore.Materialize(AssetCatalog.Mirroring, cancellationToken);
foreach (var entry in AssetCatalog.Mirroring.Entries)
{
    Console.WriteLine(Path.Combine(directory, entry.Path));
}
```

抽取到指定目录：

```csharp
using UotanStudio.Assets;

var staging = Path.Combine(Path.GetTempPath(), "UotanStudio", "mirroring");
Directory.CreateDirectory(staging);
var written = AssetStore.Extract(AssetCatalog.Mirroring, staging);
```

## 远程资源同步（显式）

`AssetSyncService` 把远程资源仓库的目录与帧同步到调用方目录。它不会被 `AssetCatalog`/`AssetStore` 隐式调用；`FetchCatalogAsync`/`SynchronizeAsync` 通过注入的传输获取数据，`LocalAssetSourceTransport` 可读取本地目录。资源仓库里的帧是**逐文件**的（`frames/<bundle>/<path>.zst`），程序集内嵌的是**逐包**帧；两者布局不同，运行期同步只取逐文件帧，不生成内嵌包帧。

`delivery` bundle 只走这条在线路径：程序集不内嵌 `update-binary-arm64`，`AssetCatalog` 不暴露 delivery 包，消费方按 `SynchronizeAsync(targetDirectory, ["delivery"], ct)` 同步到目标目录。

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
      "bundle": "mirroring",
      "files": [
        {
          "path": "libscrcpy_server0.z.so",
          "framePath": "frames/mirroring/libscrcpy_server0.z.so.zst",
          "encoding": "zstd",
          "origin": "source",
          "uncompressedLength": 3029173,
          "sha256": "09468185a89a141f23484d73f4c2d3f140604dddae2e52f4663eeadce4834bb4",
          "frameSha256": "9fc7445ea97bceb75986143fa97a0fbb4a7d6701c2187367d0488d946304a9fe"
        }
      ]
    }
  ]
}
```

`AssetSourceCatalog.Parse` 只接受 `schemaVersion=1`，并要求：`sourceRevision` 为正整数，`bundle` 总长与 `path` 长度各不超过 128 字符，`bundle` 可按 `/` 分段，`path` 必须为纯文件名，禁止穿越段；`framePath` 以 `frames/` 开头，拒绝绝对路径、盘符、反斜杠与 `..`；`encoding` 必须是 `zstd`；两个摘要都是 64 位小写十六进制；`(bundle, path)` 唯一；条目不超过 4096 条。失败抛 `InvalidDataException`，消息中英双语，稳定标记写入异常的 `Data`；`AssetSyncService` 再以携带 `AssetSyncException.ErrorCode` 的异常重抛。
### API

| 类型 | 成员 | 语义 |
| --- | --- | --- |
| `AssetSourceOptions` | `Owner` / `Repository` / `Ref` / `IndexPath` / `MaxCatalogBytes` / `MaxFrameBytes` / `EnableMirrors` / `RequestTimeout` / `ExpectedSourceVersion` / `ExpectedSourceRevision` / `ForceDowngrade` / `Validate()` | 仓库位置与传输上限；默认 `uotan-dev/uotanstudio.assets`、`main`、`index.json`、4 MiB 目录、256 MiB 帧、每次尝试 30 秒、启用镜像。 |
| `AssetSourceCatalog` | `SchemaVersion` / `SourceVersion` / `SourceRevision` / `SourceCommit` / `Entries` / `Parse(ReadOnlySpan<byte>)` / `Parse(string)` | 已校验目录；`Entries` 按 bundle、path 展平排序。 |
| `AssetSourceEntry` | `Bundle` / `Path` / `FramePath` / `Encoding` / `Origin` / `UncompressedLength` / `Sha256` / `FrameSha256` | 目录中的一个文件；`Encoding` 当前只有 `AssetEncoding.Zstd`；`FrameSha256` 是**文件帧**的摘要，与 `packs.tsv` 的**包帧**摘要是不同的两层。 |
| `IAssetSourceTransport` | `UsedHost` / `GetCatalogAsync` / `GetFrameAsync` | 目录与帧的字节来源；测试与离线工具可实现该接口。 |
| `HttpAssetSourceTransport` | `UsedHost` / `GetCatalogAsync` / `GetFrameAsync` | 默认实现：逻辑地址为 `https://github.com/{Owner}/{Repository}/raw/{Ref}/{IndexPath}` 与 `.../{FramePath}`，经 `HttpDownload` 取字节；所有前缀代理镜像按同一路径规则派生，`EnableMirrors=false` 时只走源站。 |
| `AssetSyncService` | `AssetSyncService(IAssetSourceTransport[, AssetSourceOptions])` / `AssetSyncService(HttpClient, AssetSourceOptions)` / `Options` / `FetchCatalogAsync` / `SynchronizeAsync(string targetDirectory, IReadOnlyCollection<string>? bundles = null, CancellationToken = default)` | 显式同步入口；`bundles` 为空表示全部资源包。 |
| `AssetSyncReport` | `SourceVersion` / `SourceRevision` / `RequestedBundles` / `Added` / `Updated` / `Unchanged` / `Skipped` / `TotalBytes` / `Duration` / `UsedHost` | 一次同步的统计；`TotalBytes` 只累计 Added 与 Updated 的解码字节。 |
| `AssetErrorCodes` / `AssetSyncException` | 稳定错误码与携带 `ErrorCode` 的异常 | 见下方错误码表。 |

### 流程与写入语义

1. 读取目录并检查 `MaxCatalogBytes`，解析后校验 schema 与版本元数据；设置了 `ExpectedSourceVersion`/`ExpectedSourceRevision` 时与目录比较，不一致抛 `VersionMismatch`。
2. 按 `bundles` 过滤条目，未选中的计入 `Skipped`。
3. 逐条处理：目标文件已存在且长度、SHA-256 都与目录一致时计入 `Unchanged`，不下载帧；否则下载帧，先校验 `frameSha256`，再经 `CompressionService` 以 `zstd` 解压（输出上限为声明的 `uncompressedLength`），校验长度与 `sha256`，在目标同目录写临时文件后一次移动替换。
4. 目录或帧校验失败抛 `AssetSyncException`，临时文件在 `finally` 中清理。原子替换只针对单个文件，后续失败不回滚已发布的文件。

`Ref` 默认跟随远程分支，目录的 `sourceVersion`/`sourceRevision` 由远程 `index.json` 决定，因此资源更新后无需改动本库或调用方代码。需要复现某次构建时才设置 `ExpectedSourceVersion`/`ExpectedSourceRevision`：两者为空即不校验版本，只按目录内容与摘要校验。

示例（同步远程 `delivery` bundle；程序集不内嵌它）：

```csharp
using UotanStudio.Assets;

using var client = new HttpClient();
var options = new AssetSourceOptions
{
    Ref = "main",
};
var service = new AssetSyncService(client, options);
var report = await service.SynchronizeAsync(targetDirectory, ["delivery"], cancellationToken);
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

镜像路由由 `UotanStudio.Net` 的内置镜像列表决定，本库不持有镜像地址：`HttpDownload` 对 `github.com` 地址追加启用中的镜像，源站与所有前缀代理镜像共用 `/{owner}/{repo}/raw/{ref}/...` 路径形状；`EnableMirrors=true` 才是启用镜像的开关。

## 运行期覆盖层与自动更新

主程序运行期不锁定资源版本：宿主（`AssetOverlayCoordinator`）在启动期装载已提交的覆盖层，按 `AutoCheckUpdates` 设置在后台检查远程目录。`UotanStudio.Assets` 只提供状态、覆盖层与检查/更新 API，装载时机与失败策略由宿主决定。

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
| `AssetUpdateResult` | `Outcome` / `PreviousState` / `CurrentState` / `Synchronization` / `Downloaded` / `RemoteSourceVersion` / `RemoteSourceRevision` | 前后状态、同步报告与实际是否下载了帧；`Downloaded` 只在 Added/Updated 非零时为真。 |
| `AssetUpdateService` | `AssetUpdateService(IAssetSourceTransport, AssetSourceOptions)` / `AssetUpdateService(HttpClient, AssetSourceOptions)` / `CheckAndUpdateAsync(payloadDirectory, stateDirectory, ct)` | 摘要比对 → 版本比较 → 同步 → 提交状态与快照。 |
| `AssetOverlay` | `Load(payloadDirectory, stateDirectory)` / `PayloadDirectory` / `State` / `Entries` / `TryRead(bundle, path, out payload)` | 已提交负载的已校验视图；`Entries` 暴露 `AssetOverlayEntry` 的 `Bundle`/`Path`/`Length`/`Sha256`/`LocalPath`。 |
| `AssetStore` | `SetOverlay(overlay)` / `Overlay` | 宿主显式安装或清除覆盖层；`Read`/`Materialize`/`Extract` 覆盖优先、缺失回落、摘要不符报错。 |

### 检查与提交语义

1. 读取 `state.json`（坏文件立即失败），取远程 `index.json` 并计算小写 SHA-256。
2. 状态存在且 `indexSha256` 与远程一致 → `UpToDate`：不请求任何帧，也不写状态。
3. 远程版本先按 `yyyy.MM.dd` 日期比较（无法解析时按字符串序数比较），相同时再按 `sourceRevision` 比较；远程更旧时默认返回 `UpToDate` 并保留本地，只有 `AssetSourceOptions.ForceDowngrade = true` 才允许替换。
4. 其余情况调用 `AssetSyncService.SynchronizeAsync` 再次获取目录并同步全部资源包：已存在且长度、SHA-256 一致的文件计 `Unchanged`，不重下；每个文件独立校验并原子发布。
5. 同步成功后先写首次获取的目录快照，再保存状态，返回 `Updated`。这两次写入各自原子替换，不与负载构成整体事务。更新服务从不设置 `ExpectedSourceVersion`/`ExpectedSourceRevision`。

### 覆盖层语义

- 宿主在启动期、首个窗口之前调用 `AssetOverlay.Load` 与 `AssetStore.SetOverlay`；装载或更新失败只应记录日志并继续使用已有覆盖层与内嵌资源。
- 覆盖层包含 `(bundle, path)` 时，`AssetStore.Read(AssetEntry)`、`Read(AssetBundle, string)`、`Materialize`、`Extract` 优先使用覆盖文件；未覆盖的组合回落内嵌资源。
- `Materialize`/`Extract` 还会追加覆盖层中该 bundle 独有、内嵌清单没有的文件；`Extract` 返回的名单为内嵌顺序加追加项。
- 覆盖层文件缺失、长度或 SHA-256 与目录不符时抛 `InvalidDataException`（`Assets.Source.OverlayPayloadInvalid`），绝不静默回落内嵌资源。
- 未调用 `SetOverlay` 时只使用内嵌资源；覆盖层只由宿主显式装载。

状态与覆盖层错误码：`Assets.Source.UpdateStateInvalid`（状态或快照不可用）、`Assets.Source.OverlayPayloadInvalid`（覆盖层文件缺失或长度、摘要不符）。

## 缓存布局

```text
<PathRoots.TempRoot>/UotanStudio/assets/<bundle>/<bundle 摘要前 16 位>/
```

- bundle 键按 `/` 拆成多级目录，例如 `<PathRoots.TempRoot>/UotanStudio/assets/fonts/misans/1f3c9a2b7d4e5061/`。
- 末级目录名取 `AssetBundle.Digest` 的前 16 位十六进制：内嵌内容改变时使用新目录；仅有覆盖层条目时按包键及覆盖条目的路径、长度、摘要计算目录前缀，无关 bundle 的缓存不受影响。
- 物化复用同一目录，复用前检查长度，覆盖层文件还要核对 SHA-256；写入经同目录临时文件加原子替换，失败时删除临时文件。
- 缓存目录是派生产物，可随时删除；下一次 `Materialize` 会重建。

## 异常语义

| 情形 | 异常 |
| --- | --- |
| `bundle` 或 `entry` 参数为 `null` | `ArgumentNullException` |
| `Extract` 的目标目录参数为空或空白 | `ArgumentException` |
| `Extract` 的目标目录不存在 | `DirectoryNotFoundException` |
| 内嵌与覆盖层均无条目时调用 `Materialize` 或 `Extract` | `InvalidOperationException` |
| 包内没有该条目名 | `KeyNotFoundException` |
| 帧缺失、被截断、不是 zstd、解出长度与 `zipLength` 不符或帧摘要与 `frameSha256` 不符 | `InvalidDataException` |
| 条目 CRC 或 ZIP 声明长度不符，或条目长度、摘要与 `manifest.tsv` 不符 | `InvalidDataException` |
| 远程目录或帧同步失败 | `AssetSyncException`（`ErrorCode` 见“远程资源同步（显式）”的错误码表） |

异常消息中英双语，并带上资源名、期望值与实际值。内嵌资源校验由资源库执行，调用方不要重复实现。

## 上限常量

上限分两处声明：`AssetLimits`（internal）由清单解析与条目读取执行，`AssetPack` 由帧编码与解码执行。

| 常量 | 值 | 含义 |
| --- | ---: | --- |
| `AssetLimits.MaximumManifestBytes` | 1 MiB | `manifest.tsv` 与 `packs.tsv` 各自的字节上限 |
| `AssetLimits.MaximumEntries` | 4,096 | 清单条目数与包数上限 |
| `AssetLimits.MaximumBundleKeyLength` | 128 | bundle 键长度上限 |
| `AssetLimits.MaximumPathLength` | 128 | 包内条目名的单个段长度上限 |
| `AssetLimits.MaximumEntryBytes` | 256 MiB | 单条目解压长度上限，也是 `packs.tsv` 里 `zipLength` 的上限 |
| `AssetLimits.MaximumBundleBytes` | 1 GiB | 单个 bundle 声明总长上限 |
| `AssetPack.MaximumFiles` | 4,096 | 单包条目数上限 |
| `AssetPack.MaximumFrameBytes` | 256 MiB | 单包 ZIP（帧解码后）的字节上限 |
| `AssetPack.MaximumFileBytes` | 256 MiB | 单条目解码长度上限 |
| `AssetPack.MaximumLevel` / `AssetPack.LongWindowLog` | 22 / 25 | 帧的 zstd 级别与窗口对数（32 MiB 长窗口） |

资源布局、两个清单的列定义与新增 bundle 的接入流程见 `AGENTS.md`；资源来源与许可证索引见 `Assets/README.md`。