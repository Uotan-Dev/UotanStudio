# UotanStudio.Tests 项目指令

在本目录内写测试前读这份文件，并读被测项目根目录的 `AGENTS.md` 以确认该项目的边界与不变量。仓库级规则在根 `AGENTS.md`，实测数字与门禁覆盖缺口在根 `VERIFICATION.md`。

## 宿主与命令

- 本目录是唯一的可执行测试宿主。根 `global.json` 通过 `test.runner` 选择测试平台；项目设置 `OutputType=Exe` 和 `IsTestProject=true`。项目级与解决方案级入口分别为 `--project` 和 `--solution`。当运行时标识包含 `riscv64` 或 `loongarch64` 时，项目设置 `UseSatoriGC=false`。
- 测试宿主直接引用 `Paths`、`Pipeline`、`WindowsImage`、`FileSystem`、`Firmware`、`Hash`、`Compress`、`DD`、`Assets`、`Net`、`Comm`、`Mirroring`、`RegexInfer`、`Scripting`、`Mcp`、`Media` 与宿主 `UotanStudio`。`TestData/` 中的 `.json` 和 `.deflate` 按 `PreserveNewest` 复制到输出目录，设备树样本不在这两项复制规则内。
- 测试按目录分组。`Architecture/` 包含压缩库分层、压缩和哈希调用边界、项目引用方向、命名空间归属、解决方案成员检查，以及路径根行为测试。新增项目或移动目录后，核对 `ProjectReferenceDirectionGuardTests`、`NamespaceOwnershipGuardTests`、`SolutionMembershipGuardTests` 的清单。
- 定向跑优先用原生简单过滤器 `--filter-class`、`--filter-method`、`--filter-namespace`、`--filter-trait`，并且每条都带 `--minimum-expected-tests 1`，防止选择器失效时把"零测试"当成成功：

  ```text
  dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Architecture.ProjectReferenceDirectionGuardTests --minimum-expected-tests 1
  dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-method UotanStudio.Tests.Architecture.SolutionMembershipGuardTests.EveryRepositoryProject_IsDeclaredInTheSolution --minimum-expected-tests 1
  dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter "FullyQualifiedName~ErofsTests" --minimum-expected-tests 1
  dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build -c Debug --filter-namespace UotanStudio.Tests.Architecture --minimum-expected-tests 1
  dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --no-restore -c Debug --output Minimal --no-ansi --no-progress --no-banner --show-stdout None --show-stderr None
  dotnet test --solution UotanStudio.slnx --no-restore -c Release
  ```

- 固件测试在 `Firmware/`，设备协议测试在 `Protocols/`。按对应类别补充端到端、契约与安全边界测试，不引入组合矩阵式用例。
- 本地全量运行统一追加 `--output Minimal --no-ansi --no-progress --no-banner --show-stdout None --show-stderr None`，只输出摘要与失败详情；需要完整日志时用 `--output Normal` 覆盖。CI 使用上面的 Release 解决方案命令。

- 同一命令不得把原生 `--filter-*` 与 `--filter` 或 `--filter-query` 混用。`--filter` 用于兼容过滤表达式。过滤后返回零条时先检查选择器。
- `--no-build` 使用现有构建产物。源码有改动时先重建；并行会话共享 `bin/` 时，先确认加载的程序集与待测源码一致。
- 全量单轮的上限与 CI Test 步骤一致，为 15 分钟：超过就按挂死处理，先定位阻塞的 collection，不靠抬高上限。本地跑整套用同一个上限。
- 测试宿主的输出目录必须留在仓库内。结构门从宿主输出目录向上定位 `UotanStudio.slnx`，重定向到仓库外会让根定位失败。
- 测试用例的临时文件、临时镜像、解压目录与诊断产物必须创建在主机 `%TEMP%`（`Path.GetTempPath()`）下，并在用例或夹具释放时删除；不得写到仓库根、盘符根、测试输出目录或 `artifacts/`。上一条只约束测试宿主输出，不约束这些临时文件。

## 写法

- 测试名用 `Method_Scenario_ExpectedBehavior`，按 Arrange/Act/Assert 组织。优先验证真实格式互操作性、失败回滚、取消与边界，而不是只断言内部对象往返。
- 异步测试用 `async Task` + `await` + `TestContext.Current.CancellationToken`。测试方法里禁止 `.Result`、`.Wait()` 与 `.GetAwaiter().GetResult()`；同步等待只能留在明确的同步基础设施边界，且不得因此触发测试框架 analyzer 报警。
- 断言的偏移与长度要从几何推导，不要从被测缓冲区自身的长度反推；`out` 参数的 `TryParse` 在拒绝分支仍可能保留已解析值，别断言零。
- 源码只保留规范的函数与公共 API 文档，夹具意图写在测试名与断言里。需要跳过时必须在代码中显式注明原因。
- 测试不引用整镜像内存型构建 API；需要内存镜像字节时经 `InMemoryImage` 走流式重载构建。生产代码必须走文件路径或流式重载。不要用项目级 `NoWarn` 掩盖生产警告、空引用、裁剪或异步问题。
- 共享进程全局状态（节点类型注册表、语言服务、`WeakReferenceMessenger`、静态缓存）的测试要显式登记并清理，不能依赖别的类先跑过；单跑一个类必须给出与全量一致的结果，否则算隔离缺陷而不是偶发。
- 会因首次生成而泄漏环境参数的测试固定在同一个 `[CollectionDefinition(..., DisableParallelization = true)]` 里串行；现有定义（`"Path roots"`、`"Workflow node registry"`、`"Composite device cards"`、`"NV12 SIMD gate"`、`"Document unpack"`）在各自的测试文件内声明，新增时要按同样方式登记。
- 构建镜像并断言 inode 形态、advise 位或镜像字节的用例必须固定时间：给 `ErofsOptions.BuildTime` 一个常量，源时间早于该常量时同时用 `File.SetLastWriteTimeUtc`/`Directory.SetLastWriteTimeUtc` 固定源时间，不得依赖墙钟。构建默认把超级块纪元取作当前秒，源 mtime 早于纪元会命中 `ErofsInodeRecordAllocator.ResolveRecordWidth` 中 mtime 不等于纪元即拓宽记录的分支而写成扩展 inode，扩展记录不写 nlink-one/dot-omitted advise 位，于是同一条用例在并行负载下会随机换成另一种布局。

## 环境门控

测试源码未使用环境变量或 `Assert.Skip` 门控。部分检查有运行条件：`OhscrcpyDeviceAssetsTests` 的三个用例在 `AssetCatalog.Mirroring.IsPresent` 为假时直接返回，不执行资源断言。报告时区分条件未满足与实际验证通过；外部样本、原生工具与硬件验证单独说明。
