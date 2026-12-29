# UotanStudio.Pipeline 项目指令

在本目录内改工程/解决方案生命周期、持久化、工程包或交付产出前读这份文件。项目定位、独立用法与源码分组见同目录 `README.md`；仓库级规则（构建命令、Git 纪律、不可信输入的通用上限、format 双门）在根 `AGENTS.md`，宿主侧交付界面规则在 `UotanStudio/AGENTS.md`，不在此重复。

## 边界与可见性

- 直接引用 `UotanStudio.Paths`、`UotanStudio.Assets`、`UotanStudio.Compress`、`UotanStudio.Firmware`、`UotanStudio.Hash` 与 `UotanStudio.Net`；不得引用桌面宿主、界面或 `KeyLibraryService`，不依赖 UI 框架、停靠布局、节点画布引擎或桌面全局状态，启用 NativeAOT 兼容分析。新增引用前先确认它不会把宿主 UI 拉进来。
- 不声明第三方压缩或加密包：压缩走 Compress 门面（`CompressionService`），ZIP 容器走 `UotanStudio.Archive.Zip.ZipContainer`，校验和走 Hash。
- 下载、镜像选择与发布查询经 `UotanStudio.Net` 的 `HttpDownload` 和 `GitHubReleaseClient` 完成。
- 签名私钥只经 `Delivery/Models/Signing.cs` 的 `IDeliverySigningKeyProvider` 注入。桌面侧适配在 `UotanStudio/Services/Delivery/`：`DeliveryKeyProvider`、`DeliveryPlanSerializer`、`DeliveryDynamicPartitions`。
- 命名空间按源码分组：`Projects/` 下是 `UotanStudio.Pipeline.Projects`（含 `.Schemes` 与 `.Interactions`），`Delivery/` 下是 `UotanStudio.Pipeline.Delivery`；程序集为 `UotanStudio.Pipeline`。本库不提供类型转发，调用方直接引用本库并按上述命名空间解析类型；`UotanStudio.Services.Projects` 只是宿主的应用服务命名空间。
- `DeliveryService` 接受计划 JSON，提供 `Validate`、`ListOutputs`、`PrepareToolsAsync` 和 `BuildAsync`。后端使用 `DeliveryPlan`，宿主与 MCP 通过公共接口或类型访问 `IDeliveryTools`、`DeliveryOutputService`、`DeliveryValidation`、`DeliverySuperBuilder`、`DeliveryPayloadBuilder`、`DeliverySuperCapacity`、`DeliveryPackageBuilder`、`DeliveryScriptGenerator`、`DiskSpaceEstimator` 和 `DeliveryPlanStore`。不得向宿主或 MCP 开放 `InternalsVisibleTo`。
- 工程侧桌面兼容门面是宿主 `ProjectOperationsService`。不要在本库新增菜单项或改变编辑菜单的撤销目标；桌面流程、停靠布局与文档关闭归宿主。宿主需要直接使用的 `VisualPluginPackage.BundleRoot`/`BundlePath`、`VisualPluginAsset.Snapshot`、`VisualPluginBundle.EnumerateScopes`、`ProjectDiagnostics.Write`、`WorkflowJsonContext`、`AtomicJsonFile`、`ProjectSession.CurrentProjectPath` 等成员保持 public。
- `Projects/VisualPlugins/` 的清单、节点/连接/资源上限与资源 SHA-256 属于持久化契约。检查 `VisualPluginValidation`、`VisualPluginBundle` 及 `Security/` 的权限与签名规则。
- csproj 设置 `GenerateDocumentationFile`，公共类型与成员要写中英双语 XML 注释；本项目不启用 `TreatWarningsAsErrors`，但不得用 `NoWarn` 隐藏新的文档或空引用警告。

## 计划与校验

- `DeliveryPlan` 是交付后端唯一的输入契约。模式判定全部集中在 `Delivery/Build/Validate.cs`：未选任何输出方式即失败；`PackSuper` 与 `PackPayload` 互斥；`OrganizeDirectory` 与打包容器同时开启需要 `ContainerConfirmed`；打包 Super 或 Payload 且不是 Super_Empty 单出时 `Container` 不得为空；`Super.Empty` 与 `Super.Zstd` 互斥且唯一条目是 `super_empty.img`。新行为必须扩展这条校验路径，不要在 View 或后端各写一套规则。
- DAT/BR 归属必须按分区与同组的 `<partition>.transfer.list`、`<partition>.new.dat[.br]`、`<partition>.patch.dat[.br]` 关联；`Delivery/Build/Package.cs` 的组校验要求唯一的 `transfer.list` 与 `new.dat`、最多一个 `patch.dat` 且分区名一致，否则抛 `InvalidDataException`。不得只凭任意 `.dat` 或 `.br` 文件名推断分区，也不要在别处复制后缀判断。
- Super 容量与块对齐规则集中在 `Delivery/Build/Capacity.cs`（`DeliverySuperCapacity`），让面板预检与 LP 构建器共用同一套保留区算术；输出前的磁盘需求估算集中在 `Delivery/Build/Space.cs`（`DiskSpaceEstimator`，中间文件与最终镜像并存，安全系数固定为 2）。

## 持久化契约

- `.uotan`、`.uotanfw`、`.uotannode` 的 JSON 字段、`FormatVersion`、`.uotan/metadata` 目录与 `nodes/<name>.uotannode` 布局是持久化契约。读取必须兼容 `FormatVersion` 支持的版本，并为读写路径补测试；读取失败返回 `false`/`null`，生命周期操作检测到写入失败时抛异常。
- JSON 使用源生成序列化；读取与写入上限均为 32 MiB，内容不变不重写，写入走临时文件原子替换。取消以 `OperationCanceledException` 传播。
- 低层 `SolutionPersistenceService` / `SolutionSettingsService` 的契约是失败返回 `false`/`null`；生命周期操作检测写入失败并抛异常，后续写入失败也向上传播。读取失败与缺失内容按宽容加载策略处理，但本库不是完整的工程修复服务。
- 保存只重写宿主 `OpenWorkflowNames` 报告的打开文档；未打开的登记项保持磁盘原样。未知节点 DTO 与缺失镜像描述在保存/重新读取时保留。
- 解决方案根不存放 `delivery.json` 之类的交付配置文件；解决方案级状态只走 `SolutionSnapshot.State`。子项目自己的 `.uotan/` 目录语义保持不变。
- 创建、普通保存、新增/导入子项目先暂存待发布的元数据，再批量发布；捕获到的中途失败恢复已发布文件，回滚自身失败时保留备份并报告组合异常。准备阶段可能留下空目录；不提供断电恢复或跨进程事务隔离。
- 另存为复制全部子项目与元数据，保留目标不冲突文件，准备完成后发布；拒绝目录重叠、链接和源根外共享子项目。复制有界且可取消。桌面镜像导入与容器导入复用 `ProjectFiles` 的有界复制/不覆盖移动原语。
- ZIP 导出与工程包语义不同：普通导出导出数据根、跳过 `.git`、`.deleted`、输出自身和临时输出；独立 `ExportPackageAsync`/`ImportPackageAsync` 才生成可重新打开的工程包。工程包预检上限为中央目录 32 MiB、条目 100000、名称总量 8 Mi 字符、展开总量 64 GiB，拒绝越界/重复路径和链接。缺失或位于数据根外的子项目不能打包。

## 会话与并发

- 每个会话默认独立持有 `ProjectContext`、`ProjectHistory` 与 `ProjectDataWorkspace`。库没有后台线程、定时器或文件监听器；在会话空闲时编辑数据，然后等待生命周期方法完成，不要在操作过程中直接改上下文或 DTO 集合。
- `BeforeProjectChangeAsync` 在项目操作门外执行，可等待/保存当前工程并询问用户；返回 `false` 会终止切换，回调不得递归启动另一次项目变更。
- 项目变更确认单独串行化；持久化/导出/关闭使用同一会话操作门。等待与复制支持取消；自动保存重叠请求跳过；进入最终发布后不在目录交换中途响应取消。
- `Changed` 在成功操作后同步通知，`ProjectContext.Changed` 通知低层上下文变化；事件处理程序应快速完成且不抛异常。`ProjectDiagnostics.Message` 是可选的进程级日志通道，不持有项目状态。
- 撤销/重做栈只在动作成功后移动；异常或取消保留原栈。动作执行期间拒绝栈变更。优先使用会话的撤销/重做入口以共用操作门，不要绕过它直接调 `ProjectHistory`。

## 脚本与产物

- DAT 卡刷的原生 Edify 更新器由 `Delivery/Build/Updater.cs` 解析。优先使用 `RecoveryUpdaterPath`，否则在 DAT 所在目录及上级目录查找 `META-INF/com/google/android/update-binary`：唯一候选直接校验，多个候选转用工具服务，无候选报错。校验包括 ELF 头、长度和所需函数名等字节标记，并不执行更新器。脚本为 `META-INF/com/google/android/updater-script`，例如：

  ```edify
  block_image_update(
      "/dev/block/bootdevice/by-name/system",
      package_extract_file("system.transfer.list"),
      "system.new.dat.br",
      "system.patch.dat"
  ) || abort("E2001: Failed to update system image.");
  ```
- `DeliveryToolService.ResolveUpdaterAsync` 复用工具缓存中的 `update-binary-arm64`；缓存缺失时同步 `delivery` 资源包，校验后原子发布并设置可执行权限。`UOTANSTUDIO_ASSETS_DIR` 指向含 `index.json` 的本地资源目录时使用本地源，否则从远程同步。默认缓存为 `PathRoots.Root` 下的 `delivery-tools`。
- Bat、Linux/macOS shell 与卡刷脚本由 `Delivery/Scripts/Generator.cs` 基于同一份文件编排结果生成；机型代号、作者信息与生成元数据一律取自 `DeliveryPlan`，不得在各模板里重复硬编码。脚本语言只在生成时确定，切换界面语言不得改写已生成内容。
- ZIP 与目录内部路径统一使用 `/`（相对路径经 `Replace('\\', '/')`）。成员集合以 `Delivery/Build/Output.cs` 末尾的枚举为准：`PackPayload` 时生成项归入 `ZipFileName(plan, "ota.zip")`，`PackSuper` 时走 `OrganizedImageRelativePath`，两者都不是时镜像落在 `images/`；脚本集合排除 `updater-script` 与 `update-binary`，最后统一附加 `README.txt` 与 `checksums.sha256`。`Delivery/Build/Payload.cs` 在 payload 输出旁边写 `payload_properties.txt`，`Delivery/Build/Output.cs` 负责把它从镜像目录里剔除，不要把它当可刷写镜像列出。
- `TXT` 是清单格式：压缩镜像不得直接列为可刷写镜像，必须由脚本先解压到临时路径再交给 fastboot。
- `Delivery/Tools/Tools.cs` 按平台准备刷写与解压工具，可使用 `LocalZstd` 指定本地可执行文件。下载包固定版本并校验 SHA-256：Windows win64 使用 1.5.7；Linux amd64、arm64、loong64 及 macOS arm64、x86_64 使用 1.5.6。未提供 riscv64 下载项。
- 输出发布先进暂存目录，再逐项 `File.Move` 替换，并为被覆盖的既有文件留备份；失败时按逆序回滚备份，保留既有输出。不得先删除用户已有文件。

## 验证

```text
dotnet build UotanStudio.Pipeline/UotanStudio.Pipeline.csproj --nologo -c Debug
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-namespace UotanStudio.Tests.Delivery --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-namespace UotanStudio.Tests.Architecture --minimum-expected-tests 1
```

- 交付测试住在唯一测试宿主的 `UotanStudio.Tests/Delivery/`（命名空间 `UotanStudio.Tests.Delivery`）。工程会话与持久化改动没有自动化门禁，必须人工评审并跑 `UotanStudio.Tests.Architecture`。
- 工程测试使用独立会话和纯数据工作区，不初始化 UI 框架；真实窗口生命周期属于宿主验证。
- 交付测试要覆盖失败回滚、取消、超限与字节身份，而不是只断言内部对象往返；把外部工具、真实设备与刷写结果留在仓库外验证。

## 未验证边界

- 真实 Recovery 安装、设备对 A/B `ota.zip` 的接受情况、原生更新器行为和签名信任判定需要目标设备证据。`META-INF/com/android/otacert` 不会自行将公钥加入设备信任库。
