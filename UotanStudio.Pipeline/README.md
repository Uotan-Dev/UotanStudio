# UotanStudio.Pipeline

工程／解决方案生命周期与交付产出类库，面向 .NET 11，启用 NativeAOT 兼容分析。引用 `UotanStudio.Hash`、`UotanStudio.Compress`、`UotanStudio.Assets`、`UotanStudio.Firmware` 与 `UotanStudio.Net`，不依赖 Avalonia、Dock、Nodify、Comm 或桌面全局状态。

命名空间按源码分组：`Projects/` 承载工程会话、`.uotan`／`.uotanfw`／`.uotannode` 持久化、方案快照、Scheme 与 VisualPlugins（`UotanStudio.Pipeline.Projects`，含 `.Schemes` 与 `.Interactions`）；`Delivery/` 承载交付计划校验与 Super／Payload／Recovery、DAT/BR、脚本、ZIP 包、校验和与交付工具准备（`UotanStudio.Pipeline.Delivery`）。程序集为 `UotanStudio.Pipeline`，不提供类型转发，调用方直接引用本库。

## 独立使用（工程部分）

```csharp
using UotanStudio.Pipeline.Projects;

var session = new ProjectSession();
await session.CreateNewSolutionAsync(solutionPath, cancellationToken);

var data = (ProjectDataWorkspace)session.Workspace;
data.Settings.ErofsCompLevel = 6;
await session.CreateNodeProjectAsync("Flow", cancellationToken);
data.Workflows["Flow"].Nodes.Add(new NodeDto { InstanceId = "node-1", TypeKey = "Data.FileRead" });
await session.SaveAsync(cancellationToken: cancellationToken);

await session.AddSubProjectAsync(subProjectPath, cancellationToken);
await session.SwitchSubProjectAsync(subProjectName, cancellationToken: cancellationToken);
await session.SaveAsAsync(copyPath, cancellationToken);
await session.ExportAsync(archivePath, cancellationToken);
await session.CloseAsync(cancellationToken: cancellationToken);
```

新建解决方案不会自动创建节点项目；需要时调用 `CreateNodeProjectAsync`，节点项目文件落在解决方案根的 `nodes/<name>.uotannode`，并在解决方案文件里按登记项（名称、相对路径、是否打开、是否活动）记录。保存只重写宿主 `OpenWorkflowNames` 报告的打开文档，未打开的登记项保持磁盘原样。

每个会话默认独立持有 `ProjectContext`、`ProjectHistory` 和 `ProjectDataWorkspace`。数据主机无需图形节点编辑器，保存／重新读取时保留未知节点 DTO 和缺失镜像的描述；固件检测、文件导入和实际编辑器保存需要宿主提供 `IProjectWorkspace`。数据主机的 `ImportFilesAsync` 明确拒绝未经定义的导入，而不是假定文件格式。

应在会话空闲时编辑数据，然后等待生命周期方法完成；不要在操作过程中直接修改上下文或 DTO 集合。库没有后台线程、定时器或文件监听器。它不主动恢复上一次桌面工程。

## 宿主适配

- `IProjectWorkspace` 聚合数据、文档保存、文件导入三个职责接口。`PreserveMissingImages` 与 `ChangeProjectRoot` 显式提供缺失镜像策略和根目录通知，核心不识别具体宿主类型。`HasNodeEditor` 是宿主适配器属性，核心保存不检查它。
- `BeforeProjectChangeAsync` 在项目操作门外执行，可等待／保存当前工程并询问用户；返回 `false` 会终止切换。回调不得递归启动另一次项目变更。
- 项目变更确认单独串行化，持久化／导出／关闭使用同一会话操作门。等待和复制支持取消；自动保存重叠请求跳过。进入最终发布后不在目录交换中途响应取消。
- `Changed` 在成功操作后同步通知，`ProjectContext.Changed` 通知低层上下文变化；宿主决定如何转发消息、同步外部环境和刷新界面。事件处理程序应快速完成且不抛异常。
- 会话保留调用者的同步上下文，适配器可在 UI 线程捕获和恢复数据；普通存储 I/O 不需要 UI。宿主自己的长任务由宿主管理取消。`ImportFilesAsync` 的执行策略由宿主决定，不宣称所有宿主 I/O 都由会话门控制。
- `ProjectDiagnostics.Message` 是可选的进程级日志通道，不持有项目状态；长期订阅由宿主负责解除。桌面兼容层为进程生命周期订阅一次。
- 库只计算 `.uotan/metadata` 目录，不读取或设置固件库的全局元数据根。桌面端负责桥接。

`SwitchSubProjectAsync` 默认先保存当前项目内容并保留已有页面记录，再应用目标项目设置和镜像。桌面门面关闭这一步额外保存，保存范围由宿主的自动保存策略决定。`CloseAsync` 默认经过宿主确认后清理项目、历史和数据主机状态；需要落盘时传 `persistProject: true`。已由桌面关闭流程确认并完成保存时，使用 `confirmChange: false` 避免再次提示。关闭不会删除磁盘工程。

数据主机中的文档路径按指定根重新计算，另存为保持文档身份不变；桌面文档的路径由桌面适配器捕获。工作流执行、未知节点实例化策略、Dock 和实际文档关闭都属于宿主。

## 持久化保证和边界

- JSON 使用源生成序列化，读取和写入上限均为 32 MiB，内容不变不重写，临时文件原子替换。读取磁盘快照期间允许对该文件做原子替换；取消以 `OperationCanceledException` 传播。
- 低层 `SolutionPersistenceService`／`SolutionSettingsService` 的契约是失败返回 `false`／`null`；生命周期操作检测写入失败并抛异常，历史写入失败也向上传播。读取失败及缺失内容按宽容加载策略处理，本库不等于完整的工程修复服务。
- 创建、普通保存、新增／导入子项目先暂存待发布的元数据，再批量发布；捕获到的中途发布失败恢复已发布文件，回滚自身失败时保留备份并报告组合异常。准备阶段可能留下空目录；不提供断电恢复或跨进程事务隔离。编辑器保存和固件大文件操作不属于该元数据事务。
- 另存为复制全部子项目和元数据，保留目标不冲突文件，准备完成后发布；捕获到的发布失败回滚。拒绝目录重叠、链接和源根外共享子项目。复制有界且可取消。磁盘空间开销包含准备副本和已有目标的备份。
- ZIP 导出语义：导出解决方案数据根目录，跳过 `.git`、`.deleted`、输出自身和临时输出；拒绝链接并检测复制期间文件变化。它不会自动把数据根之外的顶层 `.uotan` 文件加入压缩包。需要可重新打开的工程包时，使用独立的 `ExportPackageAsync`／`ImportPackageAsync`。
- 历史数据可在无执行工厂时加载和重存；此时不虚构可执行撤销动作。宿主工厂只负责重建动作。
- 不提供跨进程锁、多桌面解决方案并行、崩溃恢复、物理工程目录重命名／永久删除或对外发布 SDK。桌面显式绑定单一 Shell 并校验释放归属；独立会话隔离不代表应用中的其他单例已经支持多窗口。

## 边界与操作契约

- `session.State` 返回只读目录快照。`CurrentProjectPath` 从上下文读取，其 `internal` setter 只作为兼容通道；宿主通过生命周期方法变更路径。目录解析完成后才发布字段，失败保留先前状态。
- `RenameSubProjectAsync` 修改解决方案引用的显示名称，保留物理目录、文件名和编辑器身份；`RemoveSubProjectAsync` 仅移除引用，不删除文件，拒绝移除最后一个子项目。两者经过会话变更确认和互斥门。
- `ProjectFiles` 提供有界临时文件复制、不覆盖移动及 `_1` 后缀命名策略。桌面镜像导入、容器导入、导出和删除移动复用这些原语；格式检测、确认、界面集合和历史更新仍在桌面。
- 完整工程包包含顶层 `.uotan` 和同名数据目录。导入只接受不存在的目标目录，在旁边展开并验证后发布；中央目录预检上限 32 MiB、条目上限 100000、名称总量 8 Mi 字符、展开总量 64 GiB，拒绝越界／重复路径和链接。缺失或位于数据根外的子项目不能打包。工程包不携带 `.git`、`.deleted` 和源机器的可执行撤销历史；导入后历史清空。外部文档内容不保证包含在工程包内。
- `ProjectHistory.RecordAsync`、`UndoAsync`、`RedoAsync` 和 `ReconstructAsyncOperation` 支持可等待动作；成功后才移动历史栈，异常或取消保留原栈。动作执行期间拒绝历史变更；历史对象由宿主的同一同步上下文访问，不提供任意线程并发保证。优先使用会话的撤销／重做入口，以共用项目操作门。同步 API 同样存在，遇到异步条目必须使用异步入口。
- 本库的服务能力只经桌面 `ProjectOperationsService` 兼容门面暴露，不新增菜单项，也不改变编辑菜单的撤销目标。

## 交付（Delivery 部分）

- 交付策略与校验保留在本库：桌面视图只采集 `DeliveryPlan`、调用 `Delivery/Build/DeliveryService.cs` 并呈现进度；宿主通过 `UotanStudio/Services/Delivery/` 的小适配器提供界面与密钥关注点，签名私钥经 `IDeliverySigningKeyProvider` 加载。交付不依赖桌面应用、UI 或密钥库。
- 源码分组：`Delivery/Models/` 计划、来源、分组与签名契约；`Delivery/Build/` 输出、打包、Payload、Super、Recovery、校验与容量估算；`Delivery/Scripts/` 脚本生成器及其 preflight/text 分部；`Delivery/Tools/` 交付工具准备与清理。
- 固定版本的 arm64 原生 `update-binary` 回退**不随程序集分发**：程序集里没有这个文件，`AssetCatalog` 也不暴露 delivery 包；需要时经 `UotanStudio.Assets` 的 `AssetSyncService` 从远程资源仓库 `uotan-dev/uotanstudio.assets` 的 `delivery` bundle 在线同步到宿主可写目录后原子落盘，同步失败必须报错而不是静默沿用旧文件。A/B `ota.zip` 含 `payload.bin`、`payload_properties.txt` 与 Android OTA 元数据，没有设备相关的 `update-binary`：TWRP 将其识别为 A/B OTA 并走自带的 update-engine 路径，安装要求 TWRP 构建支持 A/B OTA 且 payload 被目标设备接受；整包 ZIP 签名只有当公钥位于该 TWRP 构建的 `/res/keys` 时才被接受，`META-INF/com/android/otacert` 不为 TWRP 增加信任。
- 文件名刻意保持短：`UotanStudio.Pipeline.Delivery` 命名空间已提供 `Delivery` 语境。

## 验证

`UotanStudio.Tests/Projects` 验证独立生命周期、另存为边界、取消、历史格式读取和路径身份；`UotanStudio.Tests/Delivery` 验证交付计划校验、输出与脚本。与桌面兼容测试统一由 `UotanStudio.Tests` 运行；测试使用独立会话和纯数据工作区，不初始化 Avalonia。真实 Avalonia 窗口验证属于宿主人工验证。