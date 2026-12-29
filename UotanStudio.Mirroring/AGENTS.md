# UotanStudio.Mirroring 项目指令

在本目录内修改投屏协议、会话或控制消息前读这份文件。仓库级规则、构建命令与 Git 纪律见根 `AGENTS.md`。

## 边界

- 命名空间为 `UotanStudio.Mirroring`。仅直接引用设备通信与内嵌资源库，不引用媒体、固件、交付或宿主项目。投屏会话独立于设备通信协议层。
- 设备 I/O 全部经通信契约：`IAdbDeviceSession`（`OpenStream`/`OpenServiceStream`/`CreateSyncClient`）、`AdbServerServices`、`IHdcDeviceSession`、`DeviceLease`。HDC 视频客户端只连接转发后的回环端点，不得直接打开设备 socket、USB 句柄或启动 adb/hdc 进程。
- ADB server 复用由宿主决定：`DeviceMonitorService.StartMirror` 在目标由 server 管理时复用已运行的 server，不新起 server；否则使用原生 USB 会话。两种来源分别对应 `MirrorSessionFacade.StartScrcpyOverAdbServer` 与 `StartScrcpyOverUsbSession`，`ScrcpyClient` 只是内部实现。
- 宿主 `ScrcpyServerService` 优先使用摘要校验通过的已部署 jar，再检查 `AssetNames.Mirroring.ServerJar`，最后检查程序目录下的 `Assets` 和程序目录本身。本层接收本地路径并推送至 `/data/local/tmp/scrcpy-server.jar`。
- 内嵌 `assets/mirroring.zst` 是存储式 ZIP 外包一个 zstd 帧（编码默认 level 22 / windowLog 25）。内嵌清单列出 HDC 采集库和 UI Test 代理 `.so`，不含 jar。`OhscrcpyDeviceAssets` 延迟调用 `AssetStore.Materialize(AssetCatalog.Mirroring)` 并缓存目录，`OhscrcpyServerManager.RuntimeDirectory` 提供该目录。更新设备库时同步帧与两份清单，核对帧长度、摘要和条目长度、摘要；不在投屏路径下载设备库。
- 呈现不在本层：本层只交付压缩视频/音频包与控制消息；GPU 呈现与 CPU 位图回退在宿主 `ScreenMirrorGpuPresenter` / `ScreenMirrorViewModel`。
- csproj 设置 `GenerateDocumentationFile`，公共类型与成员要写中英双语 XML 注释；本项目不启用 `TreatWarningsAsErrors`，但不要用 `NoWarn` 压掉新增警告。

## 公共门面与内部实现

- 宿主只经 `MirrorSessionFacade` 启动和管理投屏会话：`StartScrcpyOverAdbServer`、`StartScrcpyOverUsbSession`、`StartOhscrcpyOverHdcSession`。HDC 目标走 UI Test 扩展路径，没有 HAP 安装/更新 API。工厂负责设备探测、推送、守护进程、fport 转发与客户端构造，并保持 `ManagedMirrorSession` / `ManagedOhscrcpySession` 的释放顺序。
- `ScrcpyClient`、`OhscrcpyClient`、`ScrcpyServerManager`、`OhscrcpyServerManager`、`OhoscrcpyGrpcTransport` 是 internal 实现，不属于公共 API；测试经 `InternalsVisibleTo("UotanStudio.Tests")` 访问。`ManagedMirrorSession` 与 `ManagedOhscrcpySession` 类型保持 public 供宿主持有，但构造函数 internal，只能由 facade 创建。
- `ScrcpyConstants`、`ScrcpyControlMessageWriter`、`ScrcpyServerOptions`、`OhscrcpyConstants`、`OhscrcpyProtocol`、`OhscrcpyLaunchOptions`、`OhscrcpyControlAction` 的帧与消息记录保持 public：宿主 ViewModel/View 仍直接使用控制常量与编码器，帧类型跨层传递。控制写入器暴露的是线协议编码而非会话管理入口，因此不随客户端类型收窄。
- 采集参数用 public 记录 `OhscrcpyLaunchOptions`（帧率、码率、关键帧间隔）在 facade 边界校验；Mirroring 不引用宿主类型，新增启动参数时同步该记录、`OhscrcpyConstants` 的上下界与设备命令。

## 协议与生命周期

- `ScrcpyConstants` 与部署的投屏服务端 jar 强绑定，当前是 5.x 码流布局：session 标志 bit 63、config 标志 bit 62、keyframe 标志 bit 61，时间戳掩码为 `keyframe - 1`。改这些位必须同时换 jar；只改一边会把会话包读成帧、把负载长度解释成视频高度。
- `ScrcpyServerOptions.ServerVersion` 必须来自实际产物，长度为 1 至 16 个字符，仅允许 ASCII 数字和点，并且至少包含一个点。`BuildArguments` 首位必须是该版本，并使用 `send_stream_meta`/`send_frame_meta`/`tunnel_forward` 等 5.x 参数。
- ADB 投屏生命周期是 Push → `StartServer` 打开 `shell:CLASSPATH=... app_process` → shell 流保持到会话结束（关闭即服务端退出）→ `ManagedMirrorSession.Dispose` 依次释放客户端流、shell、可选 ADB 会话和租约。显式停止入口 `StopServerAsync` 单独发送 `pkill`，最多等待 3 秒。
- `ManagedMirrorSession.Connect` 在会话存活时最多尝试 20 次，间隔 250 ms。每次调用 `_client.Connect(3000)`；首个流在预算内遇到 I/O 或无效数据异常时每隔 50 ms 重试。非零哑字节使本次握手失败。最终失败时将捕获到的服务端错误并入 `IOException`。
- 所有从设备读取的长度都必须有界：视频访问单元 ≤32 MiB、音频包 ≤4 MiB、设备剪贴板 ≤1 MiB、写入剪贴板 UTF-8 ≤300 字节、UI Test JSON 响应 ≤1 MiB、`uinput` 文本 ≤4096 字节。越界抛异常，不截断续读。
- 视频、音频、控制 socket 由调用方分别泵取；本层只转发。服务端日志经 `logSink` 回调，可能来自后台线程，不得依赖宿主 `LogService`。
- 剪贴板消息、控制消息与显示电源消息必须使用 `ScrcpyControlMessageWriter` 的编码；`ScrcpyControlMessageWriter.SetDisplayPower` 之后必须带布尔字节，否则服务端会把下一条消息首字节当标志并错位。
- HDC 投屏既不是 ADB 投屏兼容流，也不是已安装的 HAP：设备端是推送到 `/data/local/tmp` 的采集 `.so`，由 `/system/bin/uitest start-daemon singleness --extension-name ...` 作为 UI Test 扩展加载。`OhscrcpyConstants` 固定了 `uitest` 路径、设备目录、扩展名前缀、gRPC 路径、Unix/TCP 端点与版本门槛；调整常量时核对采集库与代理兼容性。
- 设备准备顺序固定：探测 UI Test 版本（低于 `MinimumUiTestVersion` 失败；视频 socket 是否走 Unix 只由 `UnixSocketMinimumVersion` 决定）→ 复用或启动不带扩展的 `uitest start-daemon singleness` 控制守护进程；需要新建控制守护进程时按版本与架构选择控制代理（`uitest > 6.0.2.1` 选 `uitest_agent_1.2.6.so`，其余按 1.1.3/1.1.5/1.1.12，`x86_64` 固定 `uitest_agent_x86_1.1.12.so`），替换前备份并在清理时恢复 → 从物化出的 `mirroring` 包选择与设备架构/版本匹配的采集库，以唯一文件名推送到 `/data/local/tmp` → 启动扩展：`uitest start-daemon singleness --extension-name <唯一名> -scale 1 -frameRate ... -bitRate ... -p 5000 -iFrameInterval ... -repeatInterval ...`。
- `MirrorSessionFacade.StartOhscrcpyOverHdcSession` 负责探测、推送与进程启动，设备 socket 只经 `HdcForwardTunnel` 转发到回环端口；直连会话使用会话转发管理器，server 会话使用 `fport`。两个端点独立选择：**视频按 UI Test 版本**（`> UnixSocketMinimumVersion` 转发 `localabstract:scrcpy_grpc_socket`，否则 `tcp:5000`），**控制按实际选中的控制代理版本**（`≥ UnixControlAgentMinimumVersion`（1.2.0）转发 `localabstract:uitest_socket`，否则 `tcp:8012`）。因此 `x86_64` 设备即使 UI Test 已用 Unix 视频 socket，控制仍走 `tcp:8012`（它只有 1.1.12 代理）。代理名、代理版本与控制端点统一由 `UiTestDeviceInfo`（`ControlAgentFileName`/`ControlAgentVersion`/`ControlEndpoint`）给出，`EnsureControlDaemon` 推送的就是该代理，不要把选择逻辑散落到调用方。
- 视频是标准 gRPC HTTP/2：`/ScrcpyService/onStart` 服务端流返回 `ReplyMessage`，`payload["data"]` 是 Annex-B H.264 访问单元；`/ScrcpyService/onRequestIDRFrame` 请求关键帧。没有独立编码配置消息，SPS/PPS 与尺寸从首个访问单元解析（`OhscrcpyProtocol`）。`OhoscrcpyGrpcTransport` 使用明文 HTTP/2 先验知识连接，消息前缀是 1 字节压缩标志 + 4 字节大端长度，拒绝压缩消息；帧包装成 `ScrcpyVideoFrame`（config / key-frame 标志与 ADB 投屏一致），GPU 解码管线无需第二套实现。
- 控制分两套通道：触摸、鼠标与轴手势走 UI Test JSON socket，按键与文本走 shell `uinput`；单次 JSON 请求预算 3 秒，连接与首帧预算见 `OhscrcpyConstants`。UHID 没有对应物，不得假装支持。
- 剪贴板写入经 `IOhscrcpyControlChannel.SetClipboard`：先用 `callHypiumApi` 逐个探测候选 pasteboard API（首个不报 application-level `exception` 的生效并在会话内缓存），全部失败时回退 shell `uinput -t` 文本注入；`paste=true` 额外注入 META_LEFT+V。写入上限 300 UTF-8 字节，读回上限 1 MiB。读取只走 Hypium RPC：没有可用的读取 API 时 `TryReadClipboard` 返回 `null`（设备无剪贴板读取 shell CLI，不得编造文本）。`OhscrcpyClient` 把 SET/GET_CLIPBOARD 映射到这两个方法，Hypium 写入才回 ACK；`ReadDeviceMessage` 只返回由显式 GET_CLIPBOARD 同步产生的剪贴板消息或 ACK。
- 启动视频前 `StopLeftoverExtensions` 按扩展名前缀查找并停止残留进程。会话释放时只处理本会话拥有的对象：只停止 `ControlDaemonHandle` / `VideoDaemonHandle` 记录的 pid，删除本会话推送的扩展与控制代理，恢复被替换的代理备份，然后按 转发 → 会话 → 租约 的顺序释放。不得按进程名 `pkill`，也不得删除非本会话创建的文件。

## 验证

```text
dotnet build UotanStudio.slnx --no-restore --nologo -c Debug
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Mirroring.MirrorProtocolRegressionTests --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Mirroring.MirrorSessionFacadeTests --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Mirroring.OhscrcpyDeviceAssetsTests --minimum-expected-tests 1
```

- `MirrorProtocolRegressionTests` 检查音视频与控制通道协商、哑字节和首帧；`MirrorSessionFacadeTests` 检查参数、端口、采集边界及读帧超时。`OhscrcpyDeviceAssetsTests` 只在资源包存在时断言物化目录、文件名和重复访问行为。
- ADB 设备剪贴板推送、HDC 直连及服务端路由的探测、推送、转发与控制需单独真机验证。HDC 采集库依赖设备侧匹配的 protobuf/gRPC ABI；存在可物化文件不代表 `dlopen`、视频解码或呈现可用。
