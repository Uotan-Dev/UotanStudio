# UotanStudio.Desktop 项目指令

在本目录内改进程入口、平台启动或发布配置前读这份文件。仓库级规则、构建命令与 Git 纪律见根 `AGENTS.md`。

## 边界

- 本目录只放进程入口与平台启动：`Program.cs`、`app.manifest`、`Assets/` 下的 ICO、PNG、ICNS 图标与发布配置。界面、业务逻辑、服务与命令处理都在 `UotanStudio`，不要在这里复制。
- csproj 只引用 `UotanStudio` 与 `UotanStudio.Mcp` 两个项目，另引用桌面 UI 与 Wayland 后端包；需要固件、交付或设备能力时加到宿主，不要绕过宿主直接引用。
- 保持 `OutputType=WinExe`、`PublishAot=true`、`TrimMode=partial`、`IsAotCompatible`；不要引入反射式注册或动态加载，界面工厂走宿主的 `ViewModelViewRegistry`。
- `app.manifest` 必须保留；文件关联的扩展名/ProgID 表在宿主 `FileAssociationService`，本目录只提供图标。新增关联要同时改宿主表并补 `Assets/<name>.ico`。
- `.csproj.user`、`*.pubxml.user` 是机器本地文件，不要编辑或提交。
- csproj 设置 `GenerateDocumentationFile`，公共类型与成员要写中英双语 XML 注释；本项目不启用 `TreatWarningsAsErrors`，但不要用 `NoWarn` 压掉新增警告。

## 启动行为

- `[STAThread]` 标注在 `Main`。启动时先配置 GC 延迟，再依次检查 USB 驱动提权、文件关联提权、整盘烧录子进程和终端 CLI 桥（`UsbDriverElevatedCommand`、`FileAssociationElevatedCommand`、`FlashJobChild`、`TerminalCliBridgeClient`），命中后直接返回对应退出码。
- 常规启动先迁移路径、读取设置并配置文件日志，再按 `--managed-device-shell` → `--mcp-cli` → `--mcp-headless` → `--mcp` 伴随和 GUI 的顺序分发。命令行返回 `McpCliRunner` 的退出码，无头模式正常结束或取消时返回 0。
- Windows USB 提权助手由 `UsbDriverConfigService` 通过 `runas` 启动。`UsbDriverElevatedCommand` 按首个参数分发：`--usb-driver-takeover` 接管设备，`--usb-driver-install-signature` 安装接口签名，`--usb-driver-release` 解除接管。若指定 `--usb-driver-result`，助手向该路径写入状态与消息。成功返回 0，失败或平台不支持返回 1。
- `--managed-device-shell` 只匹配恰好三个参数 `["--managed-device-shell", "Adb|Hdc", serial]`，不要插入额外开关；该入口只服务命令行用户，`WorkspacePanelService.CreateDeviceShellProfile` 返回不带可执行文件的标签配置，设备 shell 终端由宿主进程内的 `DeviceShellConnection` 复用自己的 ADB/HDC 会话。各启动阶段经标准输出报告，失败写标准错误并返回 1。
- `--mcp` 伴随注入 `DesktopProjectSessionGateway`、`DesktopFlashExecutionGateway` 和 `DesktopMcpUiBridge`，在 GUI 启动前 `Task.Run`，设备经 `DesktopDeviceManagerGateway`、签名经 `DeliveryKeyProvider`、审计经 `McpToolCallLog`；不要在 Desktop 复制工具实现。`--mcp-root`/`--allow-flash` 由 `UotanStudio.Mcp` 的 `McpServerConfig.Parse` 读取；伴随模式未带显式 `--mcp-root` 时使用持久化的 `McpExposeRootDirectory` 作为沙箱根（空白或不可用时回退不受限沙箱并关闭刷写门控），不依赖进程工作目录。日志目录取 `AppPaths.Logs`。
- `--open-screen-mirror <serial>` 写入 `App.StartupScreenMirrorSerial`（`Array.IndexOf`，区分大小写且必须有后继参数）；文件参数只取 `File.Exists` 的路径，由宿主决定打开解决方案还是文档。不要从 `args` 删除参数，也不要在 `Program` 里做项目打开。
- 非伴随 GUI 启动时，有文件或非空投屏序列号才调用 `DesktopInstanceRelay.Start` 尝试转发，返回 `null` 时直接退出；没有待转发参数时调用 `StartPrimary` 并继续启动 GUI。`--mcp` 伴随进程独占客户端 stdio 通道，跳过实例转发。
- `BuildAvaloniaApp` 调用 `UsePlatformDetect`，依次应用窗口后端和渲染偏好。默认字体取 `BundledFont.DefaultReference`；停靠命令栏启用合并，范围为 `ActiveDocument`。
- Linux 在 `UsePlatformDetect` 之后调用 `UseWaylandWithFallback`（Wayland 后端包），有可用 compositor 时走原生 Wayland，否则回退 X11；该调用只有 `OperatingSystem.IsLinux()` 分支可达，NativeAOT 按 RID 折叠该判断并剔除其它 RID 的 Wayland 后端程序集。
- 持久化的 `forceVulkanRenderingBackend` 在启动时转换成平台选项：Windows 请求 `Win32RenderingMode.Vulkan`、Linux/X11 请求 `X11RenderingMode.Vulkan`，两者都以软件渲染兜底；macOS 无 Vulkan 时不请求，设置页只负责持久化并提示重启。
- `Logger.Sink` 仅记录 Warning 及以上级别，并滤掉 `LogArea.Binding` 的 Warning；不要依赖它掩盖新增绑定/裁剪警告。GUI 路径没有控制台，诊断写 `LogService`，不要写 `Console.WriteLine`。

## 发布与验证

- 交叉原生脚本位于 `build/cross-natives/`：`build.sh` 构建正则引擎与终端原生桥，`build-porta-pty.sh` 单独构建终端原生桥。具体调用见 `onig-native.yml` 与 `ci.yml`。
- 发布以 `.github/workflows/ci.yml`（Release (NativeAOT)）为准：八个 RID（`win-x64`、`win-arm64`、`linux-x64`、`linux-arm64`、`linux-musl-x64`、`linux-musl-arm64`、`osx-x64`、`osx-arm64`），`dotnet publish ... -c Release -r <rid> --self-contained`。musl 两个 RID 在 .NET SDK 的 Linux musl 容器内发布（glibc runner 缺 musl 工具链）。`PublishAot` 由 csproj 声明，不要再用命令行 `-p:PublishAot=true` 传入：那会把属性变成全局属性传给所有被引用项目。Release 默认 `DebugType=none`（不产 PDB），与 CI 一致。四个 x64 RID 使用 `IlcInstructionSet=x86-64-v3`。
- `prepare` job 解析八个稳定 RID 的 `include` 矩阵与版本/渠道交给 `build`；`workflow_dispatch` 的输入是 `version`、`channel`、`sdk_release` 与 `runtime_tag`，不提供 RID 选择；pull request 只跑 `gate`。`osx-arm64` 的构建与 DMG 打包都在 `macos-26-intel` 上执行，由 x64 宿主交叉编译 arm64，避免 arm64 macOS runner 排队缺失。
- `cross` 作业另行构建 `linux-riscv64` 和 `linux-loongarch64`，使用对应架构的交叉编译镜像。交叉构建从 `Private.SourceBuilt.Artifacts` 前缀与 RID 后缀匹配资产，不能用 SDK 版本拼接资产版本。
- 自包含发布使用项目配置的低延迟垃圾回收器，`riscv64` 与 `loongarch64` 使用默认垃圾回收器。`Program.Main` 通过 `GC.GetConfigurationVariables()` 检测低延迟回收器，并在 `DOTNET_GCLatencyMode` 未设置或为空时启用 `GCLatencyMode.LowLatency`。`NETCoreSdkVersion` 写入 `AssemblyMetadata.DotNetSdkVersion` 供设置页展示。
- 桌面启动分发需要单独验收。改动后必须 Release 构建 + 对应 RID 发布，并手工冒烟 GUI、`--managed-device-shell`、`--mcp-cli`、`--mcp-headless`、`--mcp` 五种模式；不能写成“已测试”。
- 文件关联只能人工验证：Windows 在设置页应用关联后检查 `HKCU\Software\Classes\.uotan` 指向 `UotanStudio.uotan`，图标来自输出目录 `Assets/`；Linux 检查 `~/.local/share/icons/hicolor/<size>x<size>/mimetypes/` 下生成对应 `<name>.png`；macOS 检查应用包 `Contents/Info.plist` 的 `CFBundleTypeIconFile` 及随包 `.icns`。

```text
dotnet restore UotanStudio.slnx
dotnet build UotanStudio.slnx --no-restore --nologo -c Debug
```