# UotanStudio 宿主项目指令

在本目录内改界面、ViewModel、项目会话或应用服务前读这份文件。仓库级规则、构建命令与 Git 纪律见根 `AGENTS.md`；工程与交付后端规则见 `UotanStudio.Pipeline/AGENTS.md`，测试写法见 `UotanStudio.Tests/AGENTS.md`。

## 边界与组合

- 本目录是 UI 宿主，桌面进程入口与 `[STAThread]` 在 `UotanStudio.Desktop`；不要在这里新增 `Main`/`Program`。设备通信通过 `Comm` 的设备租约与协议客户端，投屏会话通过 `Mirroring`，整盘烧录通过 `DD`。
- `UotanStudio.csproj` 直接引用 15 个仓库项目：`Paths`、`Assets`、`Pipeline`、`Scripting`、`Comm`、`Mirroring`、`Firmware`、`FileSystem`、`WindowsImage`、`Mcp`、`Media`、`Hash`、`Net`、`RegexInfer`、`DD`。`Assets/**` 是界面资源；语法着色额外登记 `dts`、`toml`、`asm` 三套语法。
- `Platforms/Android/` 保存 Android 平台适配源码（`SafWorkDirectory` 的 SAF 存储、`AndroidUsbOthBridge` 的 USB OTG 桥、`AndroidPathRoots` 与 `AndroidPlatformBootstrap` 的契约接线）：`UotanStudio.csproj` 默认把它们从 `Compile` 移除，只有宿主以 `net11.0-android` 为目标时才纳入。桌面构建不编译这些文件，它们也不得被桌面启动路径引用；仓库不提供 Android 发布目标或 CI 作业。
- 只允许一个桌面 Shell：`ShellComposition` 在已附着工作区时抛 `InvalidOperationException`；`ProjectOperationsService.Instance` 与 `ProjectContextService.Instance` 是全局单例，不要建第二套。
- 新增 ViewModel 必须登记到 `ViewModelViewRegistry`（AOT 安全、无反射）；新增编辑器还要登记 `DocumentOpenRegistry`，它同时是打开派发、会话恢复、清理与“打开方式”菜单的唯一来源。
- 新增 XAML 使用当前 UI 框架 API 与编译绑定（`AvaloniaUseCompiledBindingsByDefault=true`），避免已标记 obsolete 的属性，不要退回反射绑定。`IsRidAgnostic=false` 用于保留 Comm 原生资产的 RID，`AllowUnsafeBlocks` 用于 `FileAssociationService` 的源生成 `LibraryImport`，都不要顺手删。
- 跨 VM/View 通知走 `WeakReferenceMessenger` + `Messages/` 记录；App 注册，退出时 `UnregisterAll`。`async void` 只用于消息处理，并经 `RunMainRequestAsync` 记录异常；ViewModel 层 async void 方法若方法体全程自捕获异常并送入统一日志，亦属合法形态。`AppFeatures.AiAssistantEnabled` 恒为 `false`，不要启用或删除占位。
- 容器入口：`App.Initialize` 用 `ServiceRegistration.Register` + `ServiceRegistration.BuildProvider` 建立依赖注入容器，并交给 `ServiceHub` 保存；`App.Services` 暴露该容器，容器未建立时为 null。`Register` 是应用级单例的完整目录，新增应用级单例要同时补注册，否则 `ServiceHub` 解析不到它。所有注册必须使用显式工厂，禁止反射式 DI、程序集扫描、`ActivatorUtilities`、无工厂的 `AddSingleton<T>()` 与开放泛型注册：宿主视图模型的内部构造函数与公共无参构造函数并存，类型映射会静默选中无参重载而丢掉已注册依赖；开放泛型在 NativeAOT 下到运行时才失败且没有编译诊断。`BuildProvider` 仅在 Debug 下开 `ValidateOnBuild`，它只校验描述符级映射，显式工厂的依赖完整性须单独核对；发布验证按根 `AGENTS.md` 的命令执行。
- 静态门面统一“容器优先、测试回退”：`LanguageService.Instance`、`LogService.Instance`、`ProjectOperationsService.Instance`、`SettingsPersistenceService.Instance` 先查 `ServiceHub`，容器未初始化或正在构建该注册时返回惰性默认实例；不启动容器的测试可直接运行。四个门面各自的 `Default` 只返回惰性默认实例、不查容器，`ServiceRegistration` 的注册工厂必须使用 `Default`：容器直接解析该类型时，工厂若调用 `Instance`，门面会经 `ServiceHub` 再次解析同一类型，被 DI 判为循环依赖。
- Windows 的 USB 树经 `UsbDriverConfigService` 管理 WinUSB。需要提权时用 `runas` 启动 `UsbDriverElevatedCommand`：`--usb-driver-takeover` 按实例 ID 与硬件 ID 接管，`--usb-driver-install-signature` 按设备描述和至少一个硬件 ID 预安装接口签名，`--usb-driver-release` 按实例 ID 解除接管。`--usb-driver-result` 指定结果文件；UAC 取消或无法重启时返回 `ElevationRequired`。
- `UsbDriverConfigService` 负责 Windows 的 WinUSB 自签接管（设备级 INF、目录签名、证书写入 `LocalMachine` 的 Root 与 TrustedPublisher，宿主不生成证书也不持有私钥，取消接管按绑定的 provider 校验后卸载包并删除证书）和 Linux 的 udev 规则安装/移除。macOS 由 `UsbTreeViewModel.ConfigureMacCaptureAsync` 调用 `MacUsbCaptureService.Default.CaptureAsync` 捕获设备，超时为三分钟。USB 树在 `IsSignatureInstallSupported` 为真时显示接口选择和签名预安装按钮；Windows 预安装接口签名，Linux 调用 `InstallUdevRule`，不安装厂商驱动包，设置页工具箱只有 Linux 的 udev 规则行带安装/移除按钮（经提权子进程执行，已安装时按钮变为移除规则）；内嵌载荷本身不可删除、不可打开目录，只有派生缓存可清除。
- `ShellComposition.CreateAsync` 在 `App.Services` 可用时从容器解析 `MenuViewModel`/`NodeEditorViewModel`/`SettingsViewModel`/`WorkspaceViewModel`，容器不可用时按手工构造装配；`ShellComposition.Create(ProjectOperationsService)` 按传入服务显式装配，供测试与基准使用。

## 分层与依赖

- 依赖方向固定为 `Views` → `ViewModels` → 应用服务；`ViewModels` 不得引用 `Views`，`Services`（排除 `Services/Ui`）不得引用 `ViewModels` 或 `Views`。
- `Services/Ui` 仅承载 UI 框架绑定的 UI 服务（对话框、窗口交互、文档保存/通知、工作区自动保存与文档打开登记），可以引用 `ViewModels` 与 `Views`；业务逻辑不要放进这一层，也不要让非 UI 服务继续新增对它的依赖。
- `UiAbstractions` 只放视图模型可依赖的契约（`EditorOpenMode`、`SyntaxLanguageRegistry`、`IWindowService`、`IWorkspaceDockFactory` 等），不得引用 `Views`；窗口与对话框由 `Views/UiWindowService` 实现，经 `ShellComposition`/App 注入。
- `Views` 触达宿主行为只经 `ViewModels`、`UiAbstractions` 或 `Services.Ui`；直接导入其他应用服务命名空间的例外要逐项评审，不要放宽整条规则。

## UI、本地化与编辑器

- 本地化资源固定为 `Locale/` 下 7 个 `.resx` 模块；中英 key 集合必须一致，同一语言内 key 必须唯一。改 key 要同步 `Locale/LocaleKeySets.cs`；评审时核对键集合并通过构建检查资源生成（源生成器从 `AdditionalFiles` 读 `.resx`）。
- `.resx` 只作为 `AdditionalFiles` 并从 SDK 默认 `EmbeddedResource` glob 移除，否则会生成 satellite assembly。UI 可见文本只走资源字典，不能在界面中拼接中英文。
- 已生成脚本文本只在生成时确定语言；切换界面语言不得改写已生成内容。
- 编辑器明确选择“按文本打开”时必须保持文本模式（`EditorOpenMode.Text`），即使文件含 NUL 或使用二进制扩展名；只有 `Auto` 才允许按扩展名或内容探测。
- `FlashControlGate` 控制动作启用状态；协议不匹配时禁用动作，不按设备隐藏按钮。进入页面时收起侧边分类；切换设备时展开对应分类，不折叠其他分类。`FlashExpertMode` 控制专家选项显隐，AVB 和 Root 的子选项跟随各自的复选框。禁用 AVB、添加 Root、清空数据、重启、显示所有分区、删除 COW、进迭时空校验、生成烧录计划八个复选框以及 `AvbOptionsPanel` 和 `RootOptionsPanel` 均登记为 `BusyOnly`。`ResolveFlashTarget` 汇总包与命令的协议要求，冲突或协议不匹配时由 `CheckFlashTarget` 报告。
- “发送引导程序”按钮在 EDL 端点上还要等高通分类给出 programmer（下拉框选中的 ELF，或自选 Programmer 且地址栏指向仍存在的文件）：`CanSendBootLoader` 把该条件叠加到 `LoaderOnly` 门控的启用意图上，点击后经 `RunEdlAsync` → `ConfigureEdlAsync` 上传 programmer，使 bootrom 从 Sahara 切到 Firehose，绝不自行打开选择框；设备进入 Firehose 阶段后按钮按 `IsLoaderStageLoadable` 关闭。设备信息读取只发布到通用部分的 `DeviceStatus` 表（`FlashDeviceStatusRowKeys.EdlInfo` 分组、按设备键缓存、按世代号丢弃过期读取）；高通分类不维护独立的信息栏目、标题或列表集合。
- 字形来自 `UotanStudio.Assets` 的两个字体包：`fonts/misans`（可变字形 `MiSansVF.ttf`）与 `fonts/jetbrains-mono`（`JetBrainsMonoVF.ttf` 与 `JetBrainsMonoItalicVF.ttf`）。每个字体包恰好一个 zstd 帧，帧内是存储式 ZIP，本地帧在 `UotanStudio.Assets/Assets/frames/fonts/`，逻辑资源名为 `assets/fonts/misans.zst` 与 `assets/fonts/jetbrains-mono.zst`，条目身份记在 `Assets/manifest.tsv`（文件行）与 `Assets/packs.tsv`（包行）；启动时由 `ZstdEmbeddedFontCollection.DecompressFaces` 经 `AssetStore.Read` 取已校验字节并注册到 `FontManager`，宿主按请求字重设置其 `wght` 轴。所有界面的字体族统一为复合链 `fonts:UotanStudio/JetBrainsMonoVF#JetBrains Mono, fonts:UotanStudio/MiSansVF#MiSans VF`：拉丁字形使用首选字族，中文及其他 CJK 字形使用回退字族；`App.axaml` 的 `DefaultFontFamily`/`SemiFontFamilyRegular`/`CodeFontFamily`/`MonospaceFontFamily` 与全局 `Control` 样式、`BundledFont.DefaultReference`、`Program.BuildAvaloniaApp` 的 `DefaultFamilyName` 及 `SplashViewModel.SplashFontFamily` 必须保持同一条链。`RegisterBundledFonts()` 在 `App.OnFrameworkInitializationCompleted` 创建启动窗前运行，不放在 `App.Initialize`；注册失败只记录错误日志并回退平台字体，不能把用户困在启动窗上。
- `.dat`、`.new.dat`、`.patch.dat`、`.br`、`.transfer.list` 的识别复用现有格式注册与判定（`ImageInputService`、`ImageOutputService`、`ProjectExplorerView`）；不要在 View 复制后缀判断。

## 项目、快照与交付

- 新建、打开、关闭、另存为必须经过 `ProjectOperationsService`。保存失败保留源上下文与原目标内容；另存为成功后才切换项目根目录。自动保存失败要放行项目操作门，不能静默卡住。
- 解决方案快照中的交付计划、面板可见性与项目资源管理器展开状态只写 `SolutionSnapshot.State`（键 `delivery`/`panels`/`explorer`）；解决方案根目录不存放 `delivery.json`。子项目自己的 `.uotan/` 语义保持不变。
- 交付页面保持现有控件与布局语义；新行为优先复用 `DeliveryViewModel`、`DeliveryCompositionView`、`DeliveryView.Operations.cs`，不要在 View 层维护第二套镜像归属、确认状态或输出集合。`DeliveryPlan` 是交付后端唯一输入。
- 可写持久化位置统一经 `AppPaths`（`Services/AppPaths.cs`）解析：`AppPaths.Root` 委托给 `PathRoots.Root`。桌面默认根目录在 Windows 为 `%APPDATA%\UotanStudio`、macOS 为 `~/Library/Application Support/UotanStudio`、Linux 为 XDG 数据目录（`~/.local/share/UotanStudio`）；新增持久化目录必须挂在 `AppPaths.Root` 下，不得从本体目录或进程工作目录推导。`AppPaths.MigrateLegacyLocations` 在 `Program.Main` 启动早期调用一次，在 Windows 将 `%LOCALAPPDATA%\UotanStudio\delivery-tools` 归并到 `AppPaths.DeliveryTools`，在 macOS 将应用数据目录下的 `UotanStudio` 内容归并到 `AppPaths.Root`；`%TEMP%` 下的一次性产物规则不变，adb/hdc 密钥保留 `~/.android`、`~/.hdc` 生态约定路径。安装目录只读是 MSIX 与 macOS .app 发布的硬约束：`AppContext.BaseDirectory` 只允许只读探测。
- HarmonyOS 安装链路：设备页对未签名 `.hap/.hsp` 提供"签名并安装"，编排经 `Services/Harmony/HapSigningService`（材料在 `AppPaths.Root/harmony/hap-signing/<包名>/`）与 `AgcSessionService`（回环浏览器登录，会话在 `AppPaths.Root/harmony/session.json`，仅存 JWT）；AGC 端点与格式细节由 `HapSigningService`/`AgcSessionService` 实现。
- 设置写入 `AppPaths.Root/settings.json`，使用临时文件 + 原子替换；新设置项同时加 `AppSettings` 与 `AppSettingsJsonContext`。未知或归档键留在 `AdditionalSettings`，损坏文件回退默认值。主窗口尺寸、位置与状态存为 `mainWindowPlacement`（`MainWindowPlacement`），烧录页面侧边分类（`edl`/`mtk`/`rockchip`/`sunxi`/`unisoc`/`nvidia`/`amlogic`/`image`）的展开状态存为 `expandedFlashSections`；`SettingsViewModel.SaveSettings` 保存前必须从磁盘最新设置合并这两个键，窗口几何只存 `settings.json` 的 `mainWindowPlacement`。
- 渲染只在启动期保留一个“强制启用 Vulkan 渲染后端”开关：设置页只写 `forceVulkanRenderingBackend` 并提示重启，桌面入口在下一次启动时于 Windows/X11 优先请求 Vulkan 并以软件渲染兜底；渲染后端、合成模式、合成交换链与 X11 帧缓冲选项不持久化，也不动态报告当前后端。
- MCP 暴露由 `McpExposureService` 启动：只监听 `127.0.0.1`；沙箱根为空或无法规范化时回退不受限沙箱，并强制关闭刷写门控；签名经 `DeliveryKeyProvider`。
- MCP 能力一律经宿主真实对象注入，不在协议层复制实现：`DesktopDeviceManagerGateway`（含 `IBootProtocolGateway` 的 EDL/MTK 转发）、`DesktopProjectSessionGateway`（活动 `ProjectSession`）、`DesktopFlashExecutionGateway`（`FlashService` 真写入）、`Services/Ui/Mcp/DesktopMcpUiBridge`（`Dispatcher.UIThread.Post` 到外壳）。新增 MCP 能力时扩展 `McpServerComposition` 并在此注入，端口为 null 时工具必须如实失败。
- `KeyLibraryService`（`AppPaths.Keys`）是密钥生成/导入/导出的唯一路径；发布与导出使用不覆盖语义，不得覆盖已有密钥或证书。
- 节点身份与工厂只来自 `NodeFactoryRegistrar`；增删节点须人工核对 `NodeFactoryRegistrar.BuiltInTypeKeys` 与插件注册的一致性。`Script.JavaScript` 是纯计算内置节点，只接受有界 JSON 输入输出，能力经 `INodeExecutionContext.ScriptHost` 的显式白名单提供；不得在该节点直接开放设备、文件或网络对象。

## 启动与呈现

- `App.Initialize` 建立服务容器，`OnFrameworkInitializationCompleted` 初始化语言。桌面路径在首个窗口前装载运行期资源覆盖层并注册字体，再显示启动窗。`RunStartupSequenceAsync` 加载设置后注册固件格式、探测插件能力、配置设备通信和并行度，在后台刷新文件关联，随后应用主题与语言、配置 MCP 服务端和客户端。`ShellComposition.CreateAsync` 依次报告 `Services`、`Nodes`、`Workspace`；主窗口装入并预热顶层页后处理启动文件或投屏请求，最后报告 `Ready`。首次设备扫描不阻塞启动。单视图路径经 `RunSingleViewStartupAsync` 组装主视图，不创建桌面主窗口。
- 顶层页面启动预热：主窗口预建页面装入后，`MainWindow.PrewarmTopLevelPagesAsync` 经 `MainSplashWindow.PrewarmPageAsync` 在启动窗内不可见宿主（`Opacity=0`、不参与命中测试）中逐页完成两轮正常调度器布局，再由 `MainView.PrewarmTopLevelPagesAsync` 把各页还原到自己的 `ContentPage`。预热宿主的数据上下文取该内容页当前的数据上下文（节点/设置页未选中时绑定可能尚未解析，直接从 `MainViewModel` 取对应 VM），页面自身的本地 DataContext 绑定保持不动；工作区页含 DockControl，不能安全地临时重挂预热，必须跳过。预热只用于缩短首次进入各顶层页和主窗口初始显示的布局延迟，不得改用嵌套 `RunJobs`；单页失败只记日志并继续其余页面，不得阻断启动或丢失页面。
- 运行期资源覆盖层由 `Services/Assets/AssetOverlayCoordinator` 管理，资源版本不在运行期锁定：`Start()` 在首个窗口之前同步装载 `AppPaths.Root/assets/runtime/main` 下已提交的覆盖层并调用 `AssetStore.SetOverlay`，随后在线程池线程用 `AssetUpdateService`（`Ref="main"`，不设置 `ExpectedSourceVersion`/`ExpectedSourceRevision`）检测远程资源更新，成功后只在新状态可装载时重新装载覆盖层。装载或更新失败只记日志并使用已有覆盖层与内嵌资源，不得冒泡到启动路径或阻塞窗口；后台检测使用设置项 `AutoCheckUpdates`，关闭时记一条 Info 日志；`OnDesktopExit` 调 `Stop()` 取消后台检测。资源消费方仍只经 `AssetCatalog`/`AssetStore` 读取。
- 启动窗必须尽早显示：`App.Initialize` 不得构造设备监视器（容器登记 `App.DefaultDeviceMonitor` 工厂）；`FirmwareFormatRegistry.RegisterAll()` 与插件能力探测在设置加载之后执行。`RegisterBundledFonts()` 在首个窗口之前执行：全局文本样式引用内嵌字体，缺失字体会让启动窗首次布局直接抛异常。冷启动阶段以 `Debug` 级别写入 `[cold-start]` 行（含进程创建后的毫秒数），新增阻塞步骤要同步维护。
- 设备枚举（USB 总线清单与 adb/HDC 可用性探测）不得出现在启动关键路径：启动序列不等待扫描，`DeviceViewModel` 构造后只在后台线程解析并启动监视器、首次扫描完成再回填设备列表；停靠布局中的 `AdbLogViewModel`、`ImageViewModel` 等不得在构造函数里直接引用 `App.DeviceMonitor`，否则会把监视器构造拉回 UI 线程。
- 启动文件经 `LaunchRequestApplier`（`Services/Ui/Launch`）打开：`.uotan` 按工程打开，`.uotanfw`/`.uotannode` 打开其所属解决方案并切到对应子工程/节点工程，其余文件走 `WorkspaceVM.OpenDocumentAsync` 的文档链路；不得把这些文件导入镜像清单（未打开工程时导入会被直接丢弃）。`DesktopInstanceRelay` 转发的后续启动复用同一条路径。
- 文件关联由设置页显式应用；启动序列在后台调用 `FileAssociationService.EnsureRegistration`，仅当已注册且命令或扩展名映射与当前可执行文件不符时重注册，使搬移或重建后的可执行文件仍能打开关联文件。
- 启动窗文本只由 `SplashViewModel.AdvanceAsync` 的 `SplashPhase` 驱动，阶段只能前进；状态文案写在 `Common.resx`/`Common.zh-CN.resx`，新增阶段要同时改 `LocaleKeySets` 与两份 resx。进度条为确定态：`AdvanceAsync` 依 `SplashPhase` 单调写入 `TargetProgress`（0..1），`MainSplashWindow` 用合成层 `Scale` 补间动画平滑填充，阶段跳变不表现为长度突变；动画跑在合成线程，UI 线程预构建主窗口时仍持续推进。不得改为 `IsIndeterminate`，也不得增加第二条“完成到 100%”的百分比进度条。
- `App.Initialize` 先建立容器并调用 `ServiceHub.Initialize`，`OnFrameworkInitializationCompleted` 保持当前启动顺序；`App.DeviceMonitor` 在容器已注册实例时取容器实例，否则回退组合根持有的默认监视器。
- 投屏的 GPU 呈现只在 `ScreenMirrorGpuPresenter` 真实取得合成 GPU 上下文并准备好呈现路径后启用；失败时关闭 GPU 导出并保留 CPU 位图回退。不要把“取得 surface”写成“已启用 GPU 解码”。
- GUI 路径没有控制台；诊断写 `LogService`，不要写 `Console.WriteLine`。文件关联注册失败只记日志。
- 日志文本的构建统一按级别惰性执行：插值消息直接用 `$"..."` 传给 `IUnifiedLog.Write`，由 `UnifiedLogMessage` 处理器在条目落不到任何目标时跳过格式化；已经提前拼好字符串或需要遍历、走栈、序列化等昂贵前置计算时，先用 `IsEnabled(level)` 守卫。不要用 `IsEnabled` 包住插值调用，也不要用 `string.Format` + 参数数组替代插值重载。
- 条目级元数据只在确有来源时填充：`Scope` 用于一组条目的关联（工作流按阶段名附加），`Fields` 用于结构化键值（日志桥接从生产者状态提取），渲染统一走 `LogMetadataFormat`，不要在窗口、导出或文件接收端各自拼格式。

## 验证

```text
dotnet build UotanStudio.slnx --no-restore --nologo -c Debug
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-namespace UotanStudio.Tests.Architecture --minimum-expected-tests 1
```

- 全局窗口、停靠布局、XAML 渲染与真实目录选择交互须人工验证；构建通过不代表界面已验证。
- 修改共享的 `WorkspacePanelService` 时，核对主工作区与停靠面板的状态同步和退出清理。
