# UotanStudio.Scripting 项目指令

在本目录内新增或修改脚本执行能力前读这份文件。仓库级规则、构建命令与 Git 纪律见根 `AGENTS.md`；测试写法见 `UotanStudio.Tests/AGENTS.md`。

## 边界

- 本库只直接引用 JavaScript 引擎包，使用 BCL 和引擎的语法解析依赖，不引用业务项目。脚本不能接触文件系统、网络、CLR 类型、反射或模块加载。
- 脚本源码必须定义 `function main(input)`。宿主把输入 JSON 文本解析为值并传给 `main`，再把返回值序列化为 JSON；未定义返回值归一为 `null`，不可序列化的返回值直接失败。
- 宿主能力只经 `ClrFunction` 注册的 `__host(operation, argumentsJson)` 调用。除内建日志操作外，按 `IScriptHost.Operations` 以 Ordinal 精确匹配。禁止通过 `engine.SetValue(name, object)` 注入 CLR 对象或开启引擎的 CLR 互操作。
- `log.write` 是引擎内建的有界操作，日志始终收回 `ScriptExecutionResult.Logs`；其余操作由宿主实现 `IScriptHost.Invoke`，输入与返回都必须是 JSON 文本。纯计算的 `uotan.math` 由内置 JavaScript 预置提供，不能成为绕过宿主权限的通道。
- 每次执行使用全新 `Engine` 并在结束时释放；不得在信任域之间复用引擎或全局状态。
- 资源上限由 `ScriptLimits` 表达并在 `ScriptRunner.RunAsync` 施加：超时、语句数、内存、递归、源码/输入/输出长度、AST 节点数、日志条数、宿主调用数、JSON 深度与集合项数都必须保持有界。超限必须明确失败，不得截断后当作合法 JSON。
- 约束是协作式的，不能替代操作系统级隔离；恶意或不信任插件仍需在宿主进程边界外评估。

## 契约

- `ScriptRunner.RunAsync(source, inputJson, host?, limits?, cancellationToken)` 接受 JSON 文本（默认 `{}`）。成功时 `ScriptExecutionResult.Output` 是已校验的 JSON 文本，脚本失败时返回错误及已收集日志。空白源码或输入触发参数异常，调用方取消向上传播。
- `ScriptHost.cs` 定义 `IScriptHost` 和 `EmptyScriptHost`。`__host` 只接受操作名和 JSON 文本两个字符串；操作名长度为 1 至 128，未登记的外部操作、非法参数和非法 JSON 返回值必须拒绝。宿主不得把原始路径、文件流或 CLR 对象放进 JSON 桥。
- `ScriptExecutionResult.Logs` 只保留有界日志；调用方负责把日志写入统一日志服务或向用户呈现。
- 公共类型与成员必须有中英双语 XML 注释；`TreatWarningsAsErrors` 会让 `CS1591` 失败。

## 验证

```text
dotnet build UotanStudio.Scripting/UotanStudio.Scripting.csproj --nologo -c Debug
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-namespace UotanStudio.Tests.Scripting --minimum-expected-tests 1 --output Minimal --no-ansi --no-progress --no-banner
```
