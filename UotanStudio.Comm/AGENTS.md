# UotanStudio.Comm 项目指令

在本目录内改设备发现、传输或协议会话前读这份文件。设备边界、层职责与协议细节见同目录 `README.md`；仓库级规则、构建命令与 Git 纪律见根 `AGENTS.md`。

## 所有权与路由

- 本项目是全部设备读写的唯一持有者：USB 句柄、TCP/UDP、串口、adb/HDC server 协议都在这里。宿主不得自行打开 socket、串口或 USB 句柄，只能消费 `DeviceController`/`DeviceLease`、`Contracts` 门面与公开协议客户端。
- `Devices/Hosting/` 是本库对协议层（内嵌 MCP）暴露的设备网关契约与无头实现：`IDeviceManagerGateway`（枚举/单次事务）、`IBootProtocolGateway`（EDL/MTK 借用一次会话）与 `DeviceSessionGateway`。桌面宿主实现同两个契约并转发到活动 `DeviceMonitorService`，因此两侧共用同一份会话语义；新增能力扩契约在这两处实现，不要在协议层另建一套设备访问。`Transports/Usb/Backend` 是内部互操作，不是宿主 API。
- scrcpy 与其它呈现协议不在 Comm；`UotanStudio.Mirroring` 只引用 Comm，`UotanStudio.Media` 不引用 Comm。不要在 `Protocols/` 下新增呈现协议。
- `Routing/DebugBridgeRoute` 只以普通 TCP 探测 adb/HDC server 是否存在；只有连接被拒绝表示 server 不存在，超时/协议失败保持上次状态。正值缓存 2 秒，拒绝不缓存。控制器在首次探测前按 `DeviceCommunicationConfiguration.RouteMode` 固定 `Auto`/`ServerOnly`/`DirectOnly`/`StartupFrozen` 模式，并把启动探测结果写成一份不可变快照；发现、开启、宿主决策都读这一份快照，快照变化推进 epoch 并盖在端点上，打开时 epoch 不符即拒绝而不是静默改路。`StartupFrozen` 不刷新快照。
- server 的 serial/connect key 是权威身份。目标存在、离线或未授权时仍属于 server 管理的目标；协议错误不得自动回退 USB。HDC 只服务其列表实际包含的 connect key，未注册键才允许直连。`ServerOnly` 一律拒绝直连，`DirectOnly`/`StartupFrozen` 在 server 监听时拒绝直写而不是切换；跨路由打开同一物理设备会被拒绝，旧 server 租约在 server 消失时由监视循环释放。`DeviceEndpointId(Source,Transport,Address)` 区分发现来源。
- `UsbPhysicalIdentity.ServerPhysicalId` 只在精确序列号、实例 ID 尾部或仅大小写差异且唯一候选时返回物理标识；VID/PID、枚举顺序与列表位置绝不用于映射。
- 设备发现只有一条生命周期：盘点 → 到达信号 → 驱动占用裁决 → 拉起 → 稳定持有。拉起只有一个公开入口 `DeviceController.BringUpAsync`，协议差异只允许出现在各协议自己的 `*BringUpPolicy` 里；**不得新增厂商命名的公开入口**（如 `HandshakeMtk*`、`HandshakeUnisoc*`、`OpenVcomLeaseAsync`、`ResolveMtkSerialPort`），串口能力不得写成通用组件内的协议白名单。`DiscoveryLifecycleSurfaceTests` 冻结公开面。
- 设备稳定后由 Comm 持有：`SettleAsync`/`SettleByKeyAsync`/`SettleLease` 之后，`DeviceLease.DisposeAsync` 的语义是"归还借用"而不是拆机；只有 `SettledDeviceRegistry` 自身的释放走 `DisposeOwnedAsync` 真正拆除。宿主只经 `Commands`（单条指令）、`Operations`（多步操作的作用域借用）与 `Streams`（shell/logcat/文件传输/投屏，按 `DeviceStreamCapability` 仲裁并发）访问设备；不得对已稳定设备再次 `OpenAsync`，也不得长期持有租约。
- 传输压缩统一经 `UotanStudio.Compress`：ADB sync v2 的 zstd/LZ4 走 `CompressionService` 增量流，HDC 传输的 LZ4 块走 `Methods/Lz4/Lz4BlockCodec` 的格式域原语，校验和走 `UotanStudio.Hash`。本项目 csproj 不声明压缩类包，也不自带压缩或校验和实现。

## USB 与生命周期

- `CommKit` 静态构造把 `UsbAccessPolicy` 配到 `DebugBridgeSessionOpener.RequireDirectUsb`。策略未配置时，debug 接口（class `0xff`、protocol `1`、subclass `0x42`/`0x50`）必须 fail-closed，不得先开句柄再检查。
- `UsbApiKind.Auto` 与 `UsbApiKind.Native` 都解析为平台原生后端（Windows WinUSB、Linux usbfs、macOS IOKit）。原生 USB 会话按精确设备/接口路径打开，Linux 在打开后额外核对物理端口链；接口申请失败要立即释放本会话已申请的资源。
- 每设备 `DeviceCommandDispatcher` 是 FIFO、严格串行，且它就在真实命令路径上：`DeviceController.Commands`（`IDeviceCommandPort`）全部经 `borrow.Lease.Commands.EnqueueAsync(name, work, ct)` 入队，因此同一已稳定设备的两条并发提交按提交顺序逐条执行，不再由裸 `Task.Run` 直接打协议会话。取消只影响该次提交；一条命令失败或抛异常不会卡住排在它后面的队列。结果与异常通过提交的 `Task` 返回。流式工作（logcat、shell streaming、投屏）不得走命令池。`DeviceLease` 按命令池 → 会话 → 传输 → 端点占用的顺序释放且只释放一次。
- 取消只影响该次提交；Dispose 取消队列并等待正在执行的命令真正结束。取消原生传输时不得提前复用缓冲区。
- Sahara 首包一次读取不超过 64 字节的前缀；传输读取宽度使用 `PacketBurstBufferBytes`=1 KiB，`EdlProbeTransport` 同样读取 1 KiB，避免窄请求触发 URB overflow。多读字节进入待分类缓冲。链路静默只表示 HELLO 已被消费或目标正在运行 Firehose。`SaharaProtocol.LinkReportsSahara` 为真时跳过 Firehose NOP 探测并直接写 `RESET_STATE_MACHINE`，不得向 bootrom 发送 Firehose XML；预算耗尽按 `ReadPortTimeout` 上报。
- Comm 不启动或调用 adb/hdc 可执行文件；server 存活只做 TCP 探测。HDC 关闭优先走 `HdcServerClient.KillAsync` 的 host-channel `kill`；仅当 greeting 未宣告 `CMD_SERVER_KILL` 时，允许读取 pid 文件并在校验进程名与可执行路径后终止该单个进程。

## Windows 驱动与 WinUSB 接管

- `Transports/Usb/Drivers/` 是全部 Windows 驱动逻辑的唯一位置：`WinUsbDriverInstaller` 只做设备接管（`QueryState`/`InstallTakeover`/`UninstallTakeover`），`WinUsbSelfSignedDriverPackage` 生成设备级 INF、自签代码签名证书、目录（catalog）签名并把证书写入本机 `Root` 与 `TrustedPublisher`，`WinUsbTakeoverNativeMethods` 保存 crypt32/advapi32/wintrust/mssign32 的 P/Invoke。本目录实现设备级 WinUSB 自签接管，不安装第三方 INF 包。
- 接管失败必须如实报错：取消接管先读回设备绑定，绑定的 provider 不是 `UotanStudio` 时拒绝删除并报失败；解除接管只遍历 `%SystemRoot%\inf\oem*.inf` 并按 INF 声明的 provider 与本应用接管包 provider 匹配，provider 不符（包括同一 catalog 但改了 provider）一律跳过，绝不删别家暂存包。删除成功后固定移除暂存包与接管证书，不做“留着下次用”的优化；接管开始时顺带清除 `CN=UotanStudio Driver Signing` 证书（本机与当前用户信任存储，失败忽略，不能因此挡住接管）。
- 暂存走 `SetupCopyOEMInfW(SPOST_PATH)`，随后就地绑定：接管安装先经 `CMP_WaitNoPendingInstallEvents` 有界等待 PnP 安装队列排空，队列仍忙时拒绝并如实上报，不得把新工作排进已堵塞的队列。对在位设备的绑定主路径是在提权助手进程里调用 `UpdateDriverForPlugAndPlayDevices`（`INSTALLFLAG_FORCE`/`INSTALLFLAG_NONINTERACTIVE`）——它是唯一能在进程内让在位设备完成绑定与启动的原语，好的设备周期秒级完成，坏周期会等满设备启动；`CM_Reenumerate_DevNode(RETRY_INSTALLATION | ASYNCHRONOUS)`（leaf 加 `CM_Get_Parent` 父级）只作 Update 未绑定时的次级重试，物理重插会触发自动安装。设备不在位时只报"下次枚举绑定"。绑定与问题码由有界轮询读回，失败且队列仍有挂起安装时，失败消息必须写明 PnP 队列仍被占用、拔插被接管设备才能解除，不得把堵塞报成普通未绑定。接管不按硬件 ID 批量重枚举：设备只经 `UpdateDriverForPlugAndPlayDevices` 与次级 `CM_Reenumerate_DevNode` 处理。禁止同步重枚举与 `CM_Query_And_Remove_SubTree`：卡住的设备节点会让它们无限期不返回，`CM_Query_And_Remove_SubTree` 还会把节点留在无法启动的待移除状态。`UpdateDriverForPlugAndPlayDevices`/`DiInstallDriverW` 只允许出现在助手进程，宿主进程不得直接调用，它们会长时间阻塞枚举；因此接管安装即使宿主已提权也经助手重启执行。宿主等待提权助手有上限（180 秒），超时终止子进程并按失败上报，避免卡住的设备冻结界面。
- Linux 侧只有一个 udev 规则文件：`Transports/Usb/Backend/Linux/51-uotan.rules` 作为程序集内嵌资源随包，`LinuxUdevDeviceAccess` 经 `pkexec` 子进程安装或移除它并按内嵌文本判定是否已安装；USB 树的「配置设备」按需现场安装该规则，设置页工具箱的 Linux 专属行仍可安装或移除。
- 本库的驱动相关能力有三类：Windows 的 WinUSB 自签接管（`WinUsbDriverInstaller`）、Linux 的 udev 规则安装（`LinuxUdevDeviceAccess`），以及 macOS 的 IOKit/USB Host 捕获（`Backend/MacOS`，含 `MacDriverBindingProbe`）。本库不安装第三方 INF 或厂商驱动包。

## 危险操作

- EDL `FlashBundleOptions.WipeConfirmation` 必须携带精确短语 `WIPE`，整存储擦除还需要 `AllowEntireStorageWipe`；两道门都在生成命令文档之前拒绝，设备零写入。
- MTK preloader 内存写/跳转、EDL streaming 写与 flash mode 等危险入口必须有显式确认参数；未确认时在任何字节上线前失败。

## 文档与验证

- 本库设置 `GenerateDocumentationFile`、`TreatWarningsAsErrors` 与 `AllowUnsafeBlocks`；公共类型和成员必须有中英双语 XML 注释。`IsRidAgnostic=false` 保留宿主集成的 RID 传播；宿主只经公共契约消费本库，本库不向宿主或任何生产项目开放 `InternalsVisibleTo`，只保留对 `UotanStudio.Tests` 与 `UotanStudio.Benchmarks` 的测试授权。
- 真实设备测试优先只读；重启、刷写、提权、安装、卸载、清日志或清数据只在用户明确要求且已隔离时执行。缺少环境变量或设备时跳过并写明原因，跳过不等于通过。
- 定向验证：

```text
dotnet build UotanStudio.slnx --no-restore --nologo -c Debug
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-namespace UotanStudio.Tests.Devices --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-namespace UotanStudio.Tests.Protocols --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Architecture.DependencyInjectionBoundaryGuardTests --minimum-expected-tests 1
```

- 设备 I/O 归属与 scrcpy 分离没有自动架构门禁，只能靠评审；Windows-only 构建与测试不证明 Linux/macOS 后端或 NativeAOT 行为。

### 架构评审清单（新增协议/策略/流能力）

新增或改动协议、`IDeviceBringUpPolicy`、会话工厂或流能力时，逐一核对并在评审中勾验下列文档位置，使注释与实现同步、不留下演进措辞：

- [ ] 新增协议：在 `README.md` 的「Layers」表登记其 `Protocols/` 目录；若有 VID/PID 枚举分类，同步 `Protocols/BootPort/BootPortTable.cs`（协议与 (VID,PID) 映射的单一事实来源）。
- [ ] 新增 `IDeviceBringUpPolicy`：在 `README.md` 的 BringUpPolicy 清单与 `Devices/BringUp/DeviceBringUpPolicyRegistry.cs` 的显式数组中同时登记；若协议走串口回退，确认 `CommDeviceTransportOpener` 经策略分派而不写厂商分支。
- [ ] 新增会话工厂或 `DeviceSessionKind`：同步 `Devices/Services/Sessions/DefaultDeviceSessionFactories.All`、`README.md` 的会话与工厂说明，并核对冻结公开面的 `DiscoveryLifecycleSurfaceTests` 是否需要显式更新断言（不是放宽）。
- [ ] 改 `DeviceStreamCapability`（新流类型、MaxConcurrent、AllowsCommandsDuringStream）：同步 `README.md` 中 ADB/HDC 的流类型与并发通道数描述，并核对 `Devices/Streams/DeviceStreamCapability.cs` 的 `For(...)` 分派与 `Devices/Streams/IDeviceStreamPort.cs` 契约。
- [ ] 新增或改名公开成员：补齐中英双语 XML 注释；文档只描述当前契约，不写「已移除/此前/改为/不再/previously/removed/used to」等与历史草稿的演进对比。
- [ ] 新增平台后端：只在 `Transports/Usb/Backend/<OS>/` 下建目录，并在 `UsbBackendLayoutGuardTests.OperatingSystemAdapters` 中登记该操作系统名；厂商行为一律进 `Protocols/<Vendor>/`，不得在 `Backend/` 下建厂商目录（`UsbBackendLayoutGuardTests` 会直接失败）。后端适配器继承根目录的 `UsbDevice`，不得复制传输机制。
- [ ] 真机、Linux/macOS 后端与 NativeAOT 行为未被 Windows-only 构建证明；未执行的验证在报告中标记为跳过，不写成通过。