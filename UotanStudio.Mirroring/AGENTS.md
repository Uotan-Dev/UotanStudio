# UotanStudio.Mirroring 项目指令

在本目录内改 scrcpy 协议、会话或控制消息前读这份文件。仓库级规则、构建命令与 Git 纪律见根 `AGENTS.md`。

## 边界

- 命名空间是 `UotanStudio.Mirroring`；本项目只引用 `UotanStudio.Comm` 与 `UotanStudio.Assets`，不得引用 `UotanStudio.Media`、`UotanStudio.Firmware`、`UotanStudio.Pipeline` 或宿主 `UotanStudio`。scrcpy 不属于 Comm 协议层，也不得反向并入 Comm。
- 设备 I/O 全部经 Comm 契约：`IAdbDeviceSession`（`OpenStream`/`OpenServiceStream`/`CreateSyncClient`）、`AdbServerServices`、`IHdcDeviceSession`、`DeviceLease`。本层不得自建 socket、USB 句柄或启动 adb/hdc 进程。
- ADB server 复用由宿主决定：`DeviceMonitorService.StartMirror` 在目标由 server 管理时复用已运行的 server，不新起 server；否则使用原生 USB 会话。两种来源分别对应 `MirrorSessionFacade.StartScrcpyOverAdbServer` 与 `StartScrcpyOverUsbSession`，`ScrcpyClient` 只是内部实现。
- server jar 的获取、长度与 SHA-256 校验、暂存后原子发布、缓存摘要复验与随包回退都在宿主 `ScrcpyServerService`；本层只接收本地路径并把 jar 推到 `/data/local/tmp/scrcpy-server.jar`。
- HDC 目标的设备端产物不是安装包：采集库与 UI Test 代理的 `.so` 由远程资源仓库 `uotan-dev/uotanstudio.assets` 的 `ohos/device` bundle 提供，版本库内不保存这些二进制；构建前经 `dotnet run tools/prepare-embedded-assets.cs -- --source <资源仓库工作副本>` 解出这些文件帧并重打包成**一个** `mirroring` 包（帧内是存储式 ZIP，外层一个 zstd 帧，level 22 / windowLog 23），写入 `UotanStudio.Assets/obj/embedded-assets/<ref>/frames/mirroring.zst` 后由 csproj 内嵌为 `assets/mirroring.zst`；`scrcpy` 的 `scrcpy-server.jar` 一并进同一个包。运行时由 `UotanStudio.Assets` 的 `AssetStore.Materialize` 把 `mirroring` 包物化到 `%TEMP%/UotanStudio/assets/mirroring/<bundle 摘要前 16 位>/`，长度与 SHA-256 由 `AssetStore` 逐条目校验、帧层另有 `packs.tsv` 的 `zipLength` 与 `frameSha256`；`OhscrcpyDeviceAssets` 只是取该目录的薄适配器，`OhscrcpyServerManager.RuntimeDirectory` 返回它，选择与推送仍操作真实文件。改设备库后先 `publish` 到资源仓库再 prepare 刷新缓存；不要在运行时下载或查询 Release 来补设备库。
- 呈现不在本层：本层只交付压缩视频/音频包与控制消息；GPU 呈现与 CPU 位图回退在宿主 `ScreenMirrorGpuPresenter` / `ScreenMirrorViewModel`。
- AirPlay 接收端（`AirPlay/`）是设备**入站**的呈现连接：设备浏览 mDNS 并连到本机监听端口，因此“本层不得自建 socket”针对设备方向的 I/O，不适用于该监听器；它仍不得接触 USB 句柄、adb/HDC server 或设备端口。接收端只读，没有反向控制通道；帧形状与 scrcpy 一致（`ScrcpyVideoFrame` 的 config/key 标志），音频按 AAC-ELD 44100/2ch/480 交付。
- AirPlay 的 mDNS 广播不依赖 Bonjour，也不解析对端地址；`AirPlayOptions.FairPlayKeyPath` 是外部密钥材料入口，仓库不携带 FairPlay 密钥表，未配置时加密流必须被明确拒绝而不是解成乱码。
- csproj 设置 `GenerateDocumentationFile`，公共类型与成员要写中英双语 XML 注释；本项目不启用 `TreatWarningsAsErrors`，但不要用 `NoWarn` 压掉新增警告。

## 公共门面与内部实现

- 宿主只经 `MirrorSessionFacade` 启动和管理投屏会话：`StartScrcpyOverAdbServer`、`StartScrcpyOverUsbSession`、`StartOhscrcpyOverHdcSession`、`StartAirPlayReceiver`（返回 `ManagedAirPlaySession`，宿主用 `FromAirPlay` 包装）。HDC 目标走 UI Test 扩展路径，没有 HAP 安装/更新 API；不要再加 `IsOhscrcpyInstalled`、`InstallOhscrcpyHap` 一类入口。工厂负责设备探测、推送、守护进程、fport 转发与客户端构造，并保持 `ManagedMirrorSession` / `ManagedOhscrcpySession` 的释放顺序。
- `ScrcpyClient`、`OhscrcpyClient`、`ScrcpyServerManager`、`OhscrcpyServerManager`、`OhoscrcpyGrpcTransport` 是 internal 实现，不属于公共 API；测试经 `InternalsVisibleTo("UotanStudio.Tests")` 访问。`ManagedMirrorSession` 与 `ManagedOhscrcpySession` 类型保持 public 供宿主持有，但构造函数 internal，只能由 facade 创建。
- `ScrcpyConstants`、`ScrcpyControlMessageWriter`、`ScrcpyServerOptions`、`OhscrcpyConstants`、`OhscrcpyProtocol`、`OhscrcpyLaunchOptions`、`OhscrcpyControlAction` 的帧与消息记录保持 public：宿主 ViewModel/View 仍直接使用控制常量与编码器，帧类型跨层传递。控制写入器暴露的是线协议编码而非会话管理入口，因此不随客户端类型收窄。
- 采集参数用 public 记录 `OhscrcpyLaunchOptions`（帧率、码率、关键帧间隔）在 facade 边界校验；Mirroring 不引用宿主类型，新增启动参数时同步该记录、`OhscrcpyConstants` 的上下界与设备命令。

## 协议与生命周期

- `ScrcpyConstants` 与部署的 `scrcpy-server` jar 强绑定，当前是 5.x 码流布局：session 标志 bit 63、config 标志 bit 62、keyframe 标志 bit 61，时间戳掩码为 `keyframe - 1`。改这些位必须同时换 jar；只改一边会把会话包读成帧、把负载长度解释成视频高度。
- `ScrcpyServerOptions.ServerVersion` 必须来自实际产物，只接受最长 16 字符的点分十进制。`BuildArguments` 首位必须是该版本，并使用 `send_stream_meta`/`send_frame_meta`/`tunnel_forward` 等 5.x 参数。
- scrcpy 生命周期是 Push → `StartServer` 打开 `shell:CLASSPATH=... app_process` → shell 流保持到会话结束（关闭即服务端退出）→ `StopServerAsync` 发 pkill 并最多等 3 秒。`ManagedMirrorSession.Dispose` 依序释放 shell、ADB 流与 `DeviceLease`。
- `Connect` 在会话存活期最多重试 20 次、间隔 250 ms；只对 socket 未就绪重试。非 0 哑字节立即失败；握手失败时把服务端 `ERROR:` 行折进 `IOException`，不要吞掉原始异常。
- 所有从设备读取的长度都必须有界：视频访问单元 ≤32 MiB、音频包 ≤4 MiB、设备剪贴板 ≤1 MiB、写入剪贴板 UTF-8 ≤300 字节、UI Test JSON 响应 ≤1 MiB、`uinput` 文本 ≤4096 字节。越界抛异常，不截断续读。
- 视频、音频、控制 socket 由调用方分别泵取；本层只转发。服务端日志经 `logSink` 回调，可能来自后台线程，不得依赖宿主 `LogService`。
- 剪贴板消息、控制消息与显示电源消息必须使用 `ScrcpyControlMessageWriter` 的编码；`SET_DISPLAY_POWER` 后必须带布尔字节，否则服务端会把下一条消息首字节当标志并错位。
- ohscrcpy（HDC 目标）既不是 scrcpy 兼容流，也不是已安装的 HAP：设备端是推送到 `/data/local/tmp` 的采集 `.so`，由 `/system/bin/uitest start-daemon singleness --extension-name ...` 作为 UI Test 扩展加载。`OhscrcpyConstants` 固定了 `uitest` 路径、设备目录、扩展名前缀、gRPC 路径、Unix/TCP 端点与版本门槛；改这些常量必须同步替换资源仓库 `ohos/device` 下的库并重新 prepare。
- 设备准备顺序固定：探测 UI Test 版本（低于 `MinimumUiTestVersion` 失败；视频 socket 是否走 Unix 只由 `UnixSocketMinimumVersion` 决定）→ 复用或启动不带扩展的 `uitest start-daemon singleness` 控制守护进程；需要新建控制守护进程时按版本与架构选择控制代理（`uitest > 6.0.2.1` 选 `uitest_agent_1.2.6.so`，其余按 1.1.3/1.1.5/1.1.12，`x86_64` 固定 `uitest_agent_x86_1.1.12.so`），替换前备份并在清理时恢复 → 从物化出的 `mirroring` 包选择与设备架构/版本匹配的采集库，以唯一文件名推送到 `/data/local/tmp` → 启动扩展：`uitest start-daemon singleness --extension-name <唯一名> -scale 1 -frameRate ... -bitRate ... -p 5000 -iFrameInterval ... -repeatInterval ...`。
- `MirrorSessionFacade.StartOhscrcpyOverHdcSession` 负责探测、推送与进程启动，设备 socket 只经 Comm `HdcForwardTunnel` 转发到回环端口；直连会话使用会话转发管理器，server 会话使用 `fport`。两道闸门相互独立，与设备端插件一致：**视频按 UI Test 版本**（`> UnixSocketMinimumVersion` 转发 `localabstract:scrcpy_grpc_socket`，否则 `tcp:5000`），**控制按实际选中的控制代理版本**（`≥ UnixControlAgentMinimumVersion`（1.2.0）转发 `localabstract:uitest_socket`，否则 `tcp:8012`）。因此 `x86_64` 设备即使 UI Test 已用 Unix 视频 socket，控制仍走 `tcp:8012`（它只有 1.1.12 代理）。代理名、代理版本与控制端点统一由 `UiTestDeviceInfo`（`ControlAgentFileName`/`ControlAgentVersion`/`ControlEndpoint`）给出，`EnsureControlDaemon` 推送的就是该代理，不要把选择逻辑散落到调用方。
- 视频是标准 gRPC HTTP/2：`/ScrcpyService/onStart` 服务端流返回 `ReplyMessage`，`payload["data"]` 是 Annex-B H.264 访问单元；`/ScrcpyService/onRequestIDRFrame` 请求关键帧。没有独立编码配置消息，SPS/PPS 与尺寸从首个访问单元解析（`OhscrcpyProtocol`）。`OhoscrcpyGrpcTransport` 使用明文 HTTP/2 先验知识连接，消息前缀是 1 字节压缩标志 + 4 字节大端长度，拒绝压缩消息；帧包装成 `ScrcpyVideoFrame`（config / key-frame 标志与 scrcpy 一致），GPU 解码管线无需第二套实现。
- 控制分两套通道：触摸、鼠标与轴手势走 UI Test JSON socket，按键与文本走 shell `uinput`；单次 JSON 请求预算 3 秒，连接与首帧预算见 `OhscrcpyConstants`。UHID 没有对应物，不得假装支持。
- 剪贴板写入经 `IOhscrcpyControlChannel.SetClipboard`：先用 `callHypiumApi` 逐个探测候选 pasteboard API（首个不报 application-level `exception` 的生效并在会话内缓存），全部失败时回退 shell `uinput -t` 文本注入；`paste=true` 额外注入 META_LEFT+V。写入上限 300 UTF-8 字节，读回上限 1 MiB。读取只走 Hypium RPC：没有可用的读取 API 时 `TryReadClipboard` 返回 `null`（设备无剪贴板读取 shell CLI，不得编造文本）。`OhscrcpyClient` 把 SET/GET_CLIPBOARD 映射到这两个方法，Hypium 写入才回 ACK；`ReadDeviceMessage` 只返回由显式 GET_CLIPBOARD 同步产生的剪贴板消息或 ACK。
- 清理只处理本会话拥有的对象：只停止 `ControlDaemonHandle` / `VideoDaemonHandle` 记录的 pid，删除本会话推送的扩展与控制代理，恢复被替换的代理备份，然后按 转发 → 会话 → 租约 的顺序释放。不得按进程名 `pkill`，也不得删除非本会话创建的文件。

## 验证

```text
dotnet build UotanStudio.Mirroring/UotanStudio.Mirroring.csproj --nologo
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Mirroring.OhscrcpyControlChannelTests --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Mirroring.OhscrcpyServerManagerTests --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Mirroring.OhscrcpyClientTests --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Mirroring.ScrcpyToOhscrcpyControlAdapterTests --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Mirroring.MirrorSessionFacadeTests --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Mirroring.ScrcpyVideoMetadataTests --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Mirroring.ScrcpyClientConnectTests --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Mirroring.ScrcpyServerProtocolOptionsTests --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Devices.HdcSessionRoutingTests --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build --filter-class UotanStudio.Tests.Mirroring.ScrcpyControlMessageTests --minimum-expected-tests 1
```

- 单元验证范围：gRPC 帧与 `ReplyMessage` 解析、SPS 几何（`UotanStudio.Tests.Mirroring.OhscrcpyControlChannelTests`）；控制代理/采集库选择与设备启动命令构造（`OhscrcpyServerManagerTests`）；客户端 gRPC 解复用、视频元数据与控制分发（`OhscrcpyClientTests`）；scrcpy 控制消息到 UI Test JSON/uinput 的映射（`ScrcpyToOhscrcpyControlAdapterTests`）；facade 参数、端口与采集参数校验（`MirrorSessionFacadeTests`）；HDC 会话路由决策（`UotanStudio.Tests.Devices.HdcSessionRoutingTests`，覆盖 server 拥有目标、无 server 与 ServerOnly 拒绝直连）。
- 直连控制/转发全链路（`fport` → gRPC/UI Test JSON）没有自动化覆盖，须人工评审与真机验证。
- server 会话的投屏链路（server 路由的 shell 探测、sync 文件推送与 `fport` 回退）从未被自动化覆盖；推送、转发与控制没有硬件通过记录，不能写成已验证。
- scrcpy 的真实投屏结论目前来自模拟器回环端口；设备→客户端剪贴板推送未在硬件上观察到，不能写成已验证。
- 不要用 `--filter-namespace UotanStudio.Tests.Mirroring` 当门禁：`AirPlayReceiverSessionTests` 会绑定 `TcpListener`，在受限主机上以 `SocketException`（访问套接字被拒绝）失败 5 项，属环境限制而非产品缺陷；该命名空间请按类单跑，跳过 AirPlay 接收端相关类。
- HDC 视频路径未在本机硬件验证：采集库需要设备侧匹配的 protobuf/gRPC ABI（模拟器还缺 `libgrpc.z.so`），`dlopen` 失败时视频解码/播放与 UI 渲染都不可用；设备库随包分发只代表文件存在，不代表可加载，不能写成已验证。