# UotanStudio.Firmware.MagicGen 项目指令

在本目录内改 magic(5) 解析、生成器或语料前读这份文件。项目是构建期控制台工具，不是运行时依赖；仓库级规则见根 `AGENTS.md`。

## 边界与产物

- 本项目只直接引用 `UotanStudio.Core`，输出不可打包的控制台程序，启用 `InvariantGlobalization`。位置参数依次指定语料目录和生成的 C# 文件路径，默认分别为 `UotanStudio.Firmware.MagicGen/corpus` 与 `UotanStudio.Core/Core/Magic/Generated/CompiledMagicData.g.cs`。
- 二进制默认写入 `UotanStudio.Assets/Assets/firmware/magic/CompiledMagicData.zst`。`--output <dir>` 仅改变二进制输出目录；`--dry-run` 只打印三个解析后的路径，不读语料、不写文件。运行期由核心库读取内嵌规则，不引用生成器。
- 重生成后必须把 `UotanStudio.Assets/Assets/firmware/magic/CompiledMagicData.zst` 解出的负载用 `AssetPack` 重打成 `UotanStudio.Assets/Assets/frames/firmware/magic.zst`，并同步更新 `manifest.tsv` 与 `packs.tsv` 中 `firmware/magic` 的行；帧或清单不符会让 `UotanStudio.Assets` 运行期校验失败。仓库内没有构建期打包工具，magic 也不发布到资源仓库。
- 不要手改 `CompiledMagicData.g.cs`；改解析器、发射器或语料后重新生成，并把生成物的差异一起审查。
- `corpus/LOAD_ORDER.txt` 决定规则优先级，不得重排语料或清单；语料的来源与许可信息维护在 `corpus/README.md`。

## 生成器行为

- `Magic5Parser` 只覆盖当前支持的 magic(5) 子集；不支持的 range、DER、indirect、transform、unknown type 与 malformed 片段必须计入跳过统计，不能静默丢弃或猜测语义。
- `Emitter` 序列化规则和来源行号，生成器用 zstd level 19 压缩规则表，并把 UTC 生成时间、顶层规则数、未压缩长度和 SHA-256 写入 `CompiledMagicData` 分部类。读取端 `CompiledMagicRules` 按 `AssetNames.Magic.Rules` 取条目。
- 生成器输出的单文件帧不是程序集资源。`UotanStudio.Assets.csproj` 内嵌重打包后的 `Assets/frames/firmware/magic.zst`，设置 `LogicalName=assets/firmware/magic.zst` 和 `WithCulture=false`。
- 首参数 `--smoke` 使用内置样本调用识别器，`--files <path...>` 用于查看单文件识别结果；普通运行按 `LOAD_ORDER.txt` 读取片段，缺失的片段计入 `missing` 并跳过，完成后写生成文件。不要把真实设备或仓库外大语料作为默认生成输入。
- 生成文件带 `DateTime.UtcNow` 时间戳，重生成必然产生该行差异；审查时核对规则数、blob、缺失文件数与跳过统计，不要为了消除时间戳差异手改生成文件。
- csproj 设置 `GenerateDocumentationFile`，公共类型与成员要写中英双语 XML 注释；本项目不启用 `TreatWarningsAsErrors`，但不要用 `NoWarn` 压掉新增警告。`Directory.Build.props` 对本工程启用 AOT/裁剪分析器，构建要保持零新增警告。

## 验证

```text
dotnet build UotanStudio.Firmware.MagicGen/UotanStudio.Firmware.MagicGen.csproj -c Debug --nologo
dotnet run --project UotanStudio.Firmware.MagicGen/UotanStudio.Firmware.MagicGen.csproj -- --smoke
```

生成器自身的完整重生成与 `CompiledMagicData.g.cs` 差异属于人工审查步骤；CI 的解决方案构建只保证生成物可编译，不证明语料覆盖完整。