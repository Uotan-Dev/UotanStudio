# UotanStudio.RegexInfer 项目指令

在本目录内修改正则推导、排序或候选契约前读这份文件。仓库级规则、构建命令与 Git 纪律见根 `AGENTS.md`。

## 边界与行为

- 本项目是零依赖的确定性正则推导库，命名空间为 `UotanStudio.RegexInfer`；不要引入 UI、文件系统、网络或固件依赖，也不要依赖宿主状态。
- `RegexInfer.Infer` 接受源文本、正例、可选负例及配置；`InferDetailed` 还返回正例数和轨迹数。`Ranker` 渲染一个模式，经 .NET 正则引擎编译并检查第一个捕获组是否精确提取每个正例，返回零个或一个候选。负例命中计入 `NegativeLeaks` 并降低置信度，不直接淘汰候选。
- 同一输入与同一 `RegexInferenceOptions` 必须产生相同候选、相同顺序与相同分数。不要引入字典遍历顺序、当前文化、随机数或时间依赖。
- `MaxNodes` 和 `TopResults` 不参与推导；`MaxOutputLength` 和 `MaxTraceLength` 分别用于简洁度和轨迹支撑度评分，不限制长度或搜索规模。`Ranker.Validate` 与 `InferredRegex.TryCreateCompiled` 都使用未显式指定超时的 `new Regex(pattern)`。修改预算或超时须同时核对两处并补测试。
- `PreferAnchors` 只在每条轨迹都消费完整输入时加 `^`/`$`；`CoversWholeInput` 的这个前提不能被绕过。
- 正例按 Ordinal 定位；正例为空或不在源文本中时返回空列表。公共面只保留 `RegexInfer`、`InferredRegex`、`RegexInferenceOptions`、`RegexInferenceResult`、`CharClassKind`；`PatternTrace`/`PatternTrie` 保持 internal。
- 候选的 `PositiveMatches` 必须等于 `PositiveTotal`。评分结合正例召回率、负例排除率、轨迹支撑度和简洁度；调用方应传入正的 `MaxOutputLength`。`TryCreateCompiled` 的失败表示宿主引擎拒绝该模式。

## 文档与验证

- csproj 设置 `GenerateDocumentationFile` 与 `TreatWarningsAsErrors`；公共类型与成员必须有中英双语 XML 注释，缺注释直接构建失败。说明性内容写 XML 注释。
- 定向验证：

```text
dotnet build UotanStudio.RegexInfer/UotanStudio.RegexInfer.csproj --nologo -c Debug
```

- 本库当前**没有**自动化测试：候选契约、确定性排序与预算边界须人工评审，上文的行为规则没有测试兜底。

- 当前没有统一的正则超时或 ReDoS 兜底，不要声称对所有输入都线性、有界或对所有 .NET 版本都等价。
