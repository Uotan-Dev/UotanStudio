# UotanStudio.Paths

## Boundary

- 本库是**可写位置根**的唯一契约与唯一默认值来源：设置、密钥、日志、缓存、刮擦目录都从它解析。
- 叶子库：**不得**引用任何其他 UotanStudio 项目（连 `Hash`/`Diagnostics` 也不引用），不得引用 UI 框架或任何 UI。
- 只放路径契约与平台约定默认值，不放文件读写、不建目录工厂（`Directory.CreateDirectory` 只允许出现在 `PathRoots.TempRoot` 的就绪保障里）。

## 契约

- `IPathRoots`：宿主提供的三个根 —— `Root`、`DefaultProjectsRoot`、`TempRoot`。
- `PathRoots`：进程级解析入口。`Register` 公布实现（最后一次生效，`null` 恢复默认），`Current`/`Root`/`DefaultProjectsRoot`/`TempRoot` 读取当前生效值。
- `PlatformPathRoots`：macOS 数据根为 `~/Library/Application Support/UotanStudio`，其他平台为 `Environment.SpecialFolder.ApplicationData` 下的 `UotanStudio`。默认工程根优先取文档目录下的 `UotanStudio`，其次取用户主目录下的同名目录，最后取系统临时目录下的 `UotanStudio-projects`。
- `TempRoot` 默认取 `Path.GetTempPath()`。读取非空白路径时尝试创建目录；捕获 `IOException` 或 `UnauthorizedAccessException` 后仍返回路径，调用方必须处理文件操作失败。

## 为什么不缓存

消费方每次都经 `PathRoots` 读取，不在静态字段里快照。桌面宿主的取值进程内不变；Android 等目标上根来自运行时授权（SAF 选定目录、可能被撤销的外置存储权限），必须可替换且立即对全部消费方生效。

**不要**在消费方使用静态初始化器缓存 `Root`。平台默认实现仅延迟缓存自身的数据根与工程根。

## 文档与验证

- 本库设置 `GenerateDocumentationFile` 与 `TreatWarningsAsErrors`：公共类型与成员必须有中英双语 XML 注释，`CS1591` 直接失败。

```text
dotnet build UotanStudio.Paths/UotanStudio.Paths.csproj --nologo -c Debug
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Architecture.PathRootsTests --minimum-expected-tests 1
```
