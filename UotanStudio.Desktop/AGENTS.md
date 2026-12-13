# UotanStudio.Desktop 项目指令

在本目录内改进程入口、平台启动或发布配置前读这份文件。仓库级规则、构建命令与 Git 纪律见根 `AGENTS.md`。

## 边界

- 本目录只放进程入口与平台启动：`Program.cs`、`app.manifest`、`Assets/*.ico` 与发布配置。界面、业务逻辑、服务与命令处理都在 `UotanStudio`，不要在这里复制。
- csproj 只引用 `UotanStudio` 与 `UotanStudio.Mcp`；需要固件、交付或设备能力时加到宿主，不要绕过宿主直接引用。
- 保持 `OutputType=WinExe`、`PublishAot=true`、`TrimMode=partial`、`IsAotCompatible`；不要引入反射式注册或动态加载，界面工厂走宿主的 `ViewModelViewRegistry`。
- `app.manifest` 必须保留；文件关联的扩展名/ProgID 表在宿主 `FileAssociationService`，本目录只提供图标。新增关联要同时改宿主表并补 `Assets/<name>.ico`。
- `.csproj.user`、`*.pubxml.user` 是机器本地文件，不要编辑或提交。
- csproj 设置 `GenerateDocumentationFile`，公共类型与成员要写中英双语 XML 注释；本项目不启用 `TreatWarningsAsErrors`，但不要用 `NoWarn` 压掉新增警告。

## 启动行为

- `Main` 的分发顺序固定：USB 驱动提权助手（`--usb-driver-takeover`/`--usb-driver-release`/`--usb-driver-package-install`/`--usb-driver-package-uninstall`）→ `--managed-device-shell` → `--mcp-headless` → `--mcp` 伴随 → GUI。managed shell 失败写 stderr 并返回 1，其余模式返回 0。
- 提权助手由宿主 `UsbDriverConfigService` 以 `runas` 重启同一个可执行文件时进入，参数由 `UotanStudio.Services.Devices.UsbDriverElevatedCommand` 解析：在 GUI 初始化之前执行设备接管、解除接管或厂商驱动包安装/移除，把结果写入 `--usb-driver-result` 指定的临时文件，成功返回 0、其余返回 1；不要在 GUI 侧复制这套参数解析或安装逻辑。
- `--managed-device-shell` 只匹配恰好三个参数 `["--managed-device-shell", "Adb|Hdc", serial]`，不要插入额外开关；该入口只服务命令行用户，`WorkspacePanelService.CreateDeviceShellProfile` 返回不带可执行文件的标签配置，设备 shell 终端由宿主进程内的 `DeviceShellConnection` 复用自己的 ADB/HDC 会话。各启动阶段经标准输出报告，失败仍写标准错误并返回 1。
- `--mcp` 伴随在 GUI 启动前 `Task.Run`，设备经 `DesktopDeviceManagerGateway`、签名经 `DeliveryKeyProvider`、审计经 `McpToolCallLog`；不要在 Desktop 复制工具实现。`--mcp-root`/`--allow-flash` 由 `UotanStudio.Mcp` 的 `McpServerConfig.Parse` 读取；伴随模式未带显式 `--mcp-root` 时使用持久化的 `McpExposeRootDirectory` 作为沙箱根（空白回退不受限沙箱并关闭刷写门控），不依赖进程工作目录。`Main` 在读取设置前先调用一次 `AppPaths.MigrateLegacyLocations`，日志目录取 `AppPaths.Logs`。
- `--open-screen-mirror <serial>` 写入 `App.StartupScreenMirrorSerial`（`Array.IndexOf`，区分大小写且必须有后继参数）；文件参数只取 `File.Exists` 的路径，由宿主决定打开解决方案还是文档。不要从 `args` 删除参数，也不要在 `Program` 里做项目打开。
- GUI 启动在 `BuildAvaloniaApp` 前调用宿主 `Services.Launch.DesktopInstanceRelay.Start`：首个进程持有 `AppPaths.Root/desktop-instance.lock` 并监听命名管道，后续普通 GUI 启动把文件与投屏参数转发给该实例后返回 0；转发失败时仍降级启动窗口而不是丢弃文件。`--mcp` 伴随进程跳过单实例，因为它独占客户端 stdio 通道。
- `BuildAvaloniaApp` 保留 `[STAThread]`、`UsePlatformDetect`、默认字体 `fonts:UotanStudio/MiSansVF#MiSans VF` 与 Dock 合并范围 `ActiveDocument`；默认字体指向宿主在 `App.Initialize` 注册的 zstd 字体集合（`UotanStudio/Fonts/ZstdEmbeddedFontCollection`），这些会影响宿主资源路径与停靠行为。
- Linux 在 `UsePlatformDetect` 之后调用 `UseWaylandWithFallback`（`Avalonia.Wayland` 包），有可用 compositor 时走原生 Wayland，否则回退 X11；该调用只有 `OperatingSystem.IsLinux()` 分支可达，NativeAOT 按 RID 折叠该判断并剔除其它 RID 的 Wayland/`NWayland` 程序集。
- 持久化的 `renderingBackend`/`renderingCompositionMode` 在启动时转换成各平台的 `*PlatformOptions`；平台不接受的值回退到自动，设置页只负责持久化并提示重启。
- `Logger.Sink` 只过滤 `LogArea.Binding` 的 Warning；不要依赖它掩盖新增绑定/裁剪警告。GUI 路径没有控制台，诊断写 `LogService`，不要写 `Console.WriteLine`。

## 发布与验证

- 交叉原生脚本在 `build/cross-natives/`：`build.sh` 构建 onigwrap 与 Porta.Pty，`build-porta-pty.sh` 只构建 Porta.Pty，两者都由 `onig-native.yml` 与 `ci.yml` 在交叉镜像内以 `bash /work/src/build/cross-natives/...` 调用。
- 发布以 `.github/workflows/release.yml` 为准：八个 RID（`win-x64`、`win-arm64`、`linux-x64`、`linux-arm64`、`linux-musl-x64`、`linux-musl-arm64`、`osx-x64`、`osx-arm64`），`dotnet publish ... -c Release -r <rid> --self-contained`。musl 两个 RID 在官方 `dotnet/sdk:11.0-alpine` 容器内发布（glibc runner 缺 musl 工具链）。`PublishAot` 由 csproj 声明，不要再用命令行 `-p:PublishAot=true` 传入：那会把属性变成全局属性传给所有被引用项目。Release 默认 `DebugType=none`（不产 PDB），与 CI 一致。`Properties/PublishProfiles/FolderProfile.pubxml` 是本机 win-x64/单文件配置，不代表 CI。
- `workflow_dispatch` 的 `rid` 输入可指定单个 RID 或逗号分隔的多个 RID，留空与 tag 推送都全量发布六个 RID；`prepare` job 校验 RID、去重并生成 `include` 矩阵交给 `build`，非法 RID 直接失败。
- 两个交叉工作流的资产选择必须按“前缀 + RID 后缀”匹配，不能拼 SDK 版本：`Private.SourceBuilt.Artifacts` 资产带的是 source-build 版本（`11.0.100-rtm.26561.199`），拼 `Artifacts.<sdk 版本>.` 会得到 `null`，随后 `curl` 把字面量 `null` 当主机名（`Could not resolve host: null`）。官方 x64 SDK 版本同样要从社区 tag 取前三段，不能直接用 tag。交叉镜像以 `--skipemulation` 构建、不带 qemu，且不设 `WORKDIR`：容器脚本必须先 `cd /work/src`。riscv64 用 cross JIT，不需要模拟器；`loongarch-publish.yml` 仍用 qemu，需 `tdnf install qemu-user-static-loongarch64`（二进制名带 `-static` 后缀）。
- 自包含发布使用 csproj 指定的 `PublishWithSatoriGC` SDK；`riscv64`/`loongarch64` 显式设置 `UseSatoriGC=false` 并使用默认 GC。运行时通过 `GC.GetConfigurationVariables()` 的 `SatoriGC` 键检测 GC；`NETCoreSdkVersion` 写入 `AssemblyMetadata.DotNetSdkVersion` 供设置页展示。
- `WindowsCompositionRoots.xml` 只在 win RID 发布时作为 `TrimmerRootDescriptor` 注入，保留 `Avalonia.Win32.WindowImpl.CompositionEffectsSurface` 供设置页报告实际合成宿主；不要改成无条件引用，否则 Linux/macOS 发布会保留 Win32 平台实现。
- `UotanStudio.Tests` 不引用 Desktop，`Program.cs` 与命令行没有自动化测试。改动后必须 Release 构建 + 对应 RID 发布，并手工冒烟 GUI、`--managed-device-shell`、`--mcp-headless`、`--mcp` 四种模式；不能写成“已测试”。
- 文件关联只能人工验证：Windows 首次启动后检查 `HKCU\Software\Classes\.uotan` 指向 `UotanStudio.uotan`，图标来自输出目录 `Assets/`；Linux 检查 `~/.local/share/icons/hicolor/<size>x<size>/mimetypes/` 下生成对应 `<name>.png`；macOS 检查应用包 `Contents/Info.plist` 的 `CFBundleTypeIconFile` 及随包 `.icns`。

```text
dotnet restore UotanStudio.slnx
dotnet build UotanStudio.slnx --no-restore --nologo -c Debug
```