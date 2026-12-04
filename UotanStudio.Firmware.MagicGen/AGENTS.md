# UotanStudio.Firmware.MagicGen 项目指令

在本目录内改 magic(5) 解析、生成器或语料前读这份文件。项目是构建期控制台工具，不是运行时依赖；仓库级规则见根 `AGENTS.md`。

## 边界与产物

- 生成物为版本库里的 `UotanStudio.Assets/Assets/firmware/magic/CompiledMagicData.zst` 与 `UotanStudio.Firmware/Core/Magic/Generated/CompiledMagicData.g.cs`，两者都随主仓库提交。默认输出目录是版本库内的 `Assets/firmware/magic`，`--output <dir>` 可整体覆盖，`--dry-run` 只打印解析结果而不写盘。固件库经 `AssetCatalog`/`AssetStore` 读取规则帧，不得反向引用本工程。
- 重生成后必须跑 `dotnet run tools/compress-embedded-assets.cs` 把 `UotanStudio.Assets/Assets/manifest.tsv` 里 `firmware/magic` 行的长度与 SHA-256 更新为新帧的值（该脚本只索引生成帧，不重新压缩）：清单缺失或不符会让 `UotanStudio.Assets` 构建失败。之后再跑一次 `dotnet run tools/prepare-embedded-assets.cs -- --source <资源仓库工作副本>` 刷新缓存清单即可；magic 不再发布到资源仓库。
- 不要手改 `CompiledMagicData.g.cs`；改解析器、发射器或语料后重新生成，并把生成物的差异一起审查。
- `corpus/LOAD_ORDER.txt` 决定规则优先级，不得重排语料或清单；语料的来源与许可信息维护在 `corpus/README.md`。

## 生成器行为

- `Magic5Parser` 只覆盖当前支持的 magic(5) 子集；不支持的 range、DER、indirect、transform、unknown type 与 malformed 片段必须计入跳过统计，不能静默丢弃或猜测语义。
- `Emitter` 的输出布局（序列化 blob、顶层规则数）与生成物形态（`firmware/magic` bundle 的单帧 + 只含生成时间/规则数/长度/摘要常量的 `partial class CompiledMagicData`）是固件读取端的契约；改 blob 布局、压缩级别或生成物文件名时，要同步 `UotanStudio.Assets/Assets/manifest.tsv` 的 `firmware/magic` 行与 `CompiledMagicResourceTests`。读取端 `CompiledMagicRules` 只按 `AssetNames.Magic.Rules` 取条目，不感知存储层细节。
- 生成物文件名不要出现看起来像文化名的中间段（`CompiledMagicData.bin.zst` 里的 `bin` 会被 MSBuild 的 `AssignCulture` 当成文化，把资源编成 satellite assembly）；帧由 `UotanStudio.Assets.csproj` 以 `LogicalName=assets/firmware/magic/%(Filename)%(Extension)` 内嵌并声明 `WithCulture=false`，重命名生成物时两处一起改。
- `--smoke` 用于快速验证内置样本，`--files <path...>` 用于查看单文件识别结果；普通运行会读取整个 corpus 并写生成文件。不要把真实设备或仓库外大语料作为默认生成输入。
- 生成文件带 `DateTime.UtcNow` 时间戳，重生成必然产生该行差异；审查时只看规则数、blob 与跳过统计，不要为了消除时间戳差异手改生成文件。
- csproj 设置 `GenerateDocumentationFile`，公共类型与成员要写中英双语 XML 注释；本项目不启用 `TreatWarningsAsErrors`，但不要用 `NoWarn` 压掉新增警告。`Directory.Build.props` 仍对本工程启用 AOT/裁剪分析器，构建要保持零新增警告。

## 验证

```text
dotnet build UotanStudio.Firmware.MagicGen/UotanStudio.Firmware.MagicGen.csproj --nologo
dotnet run --project UotanStudio.Firmware.MagicGen/UotanStudio.Firmware.MagicGen.csproj -- --smoke
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Firmware.FileMagicTests --minimum-expected-tests 1
```

生成器自身的完整重生成与 `CompiledMagicData.g.cs` 差异属于人工审查步骤；CI 的解决方案构建只保证生成物可编译，不证明语料覆盖完整。