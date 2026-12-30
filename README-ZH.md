<a href="README.md">查看英文说明</a>

<div id="header" align="center">
 <img src="UotanStudio/Assets/UotanStudio.png" alt="UotanStudio 标志" width="160"/>
 <br/>
 <br/>
 <img src=".github/assets/uotanstudio-wordmark-light.png#gh-light-mode-only" alt="UotanStudio" width="300"/>
 <img src=".github/assets/uotanstudio-wordmark-dark.png#gh-dark-mode-only" alt="UotanStudio" width="300"/>
 <h4><i>面向固件编辑、设备烧录与节点式自动化的 IDE</i></h4>
 <div id="badges">
  <a href="https://www.uotan.cn/">
   <img src="https://img.shields.io/badge/Uotan%20Project-ff4e45?style=for-the-badge" alt="Uotan Project"/>
  </a>
  <img src="https://img.shields.io/badge/License-GPL--3.0-orange?style=for-the-badge" alt="GPL-3.0"/>
  <img src="https://img.shields.io/badge/.NET-11-5C2D91?style=for-the-badge" alt=".NET 11"/>
  <img src="https://img.shields.io/badge/Platforms-Windows%20%C2%B7%20Linux%20%C2%B7%20macOS-2f6f4f?style=for-the-badge" alt="Platforms"/>
 </div>
</div>
<br/>

## ✨ 特点

- 🍀 跨平台：Windows、Linux、macOS
- 📦 固件解析与重建：文件系统、分区、OTA、启动镜像、厂商包
- 🪟 Windows 映像：ISO/UDF 浏览、WIM/ESD 索引、纯托管 XPRESS/LZX/LZMS 编解码、NTFS 适配与 CBS/驱动/离线启动契约
- 🔌 设备通信：ADB、HDC、Fastboot、高通 EDL、MTK、Rockchip RKDL、全志 Sunxi (FEL/FES)，USB/TCP/UDP/串口全覆盖
- 🛠 可视化编程：节点画布、工作流模板、脚本节点与插件包
- 🤖 内嵌 MCP 服务器：桌面伴随模式与无头模式，供 AI 客户端调用固件与设备能力
- 🖥 设备投屏：支持 GPU 呈现并保留 CPU 回退
- 🌍 多语言界面：简体中文与英文
- 🌐 无广告、无遥测。固件解析和打包在本机执行。自动更新检查、在线资源同步、工具下载、签名服务和网络设备通信需要相应的网络连接。
- ⚡ NativeAOT 发布：急速启动，降低内存开销

## 🧩 项目架构

```mermaid
flowchart TD
 %%{init: {"theme":"base","themeVariables":{"background":"transparent","primaryColor":"#2d333b","primaryTextColor":"#e6edf3","primaryBorderColor":"#444c56","lineColor":"#768390","secondaryColor":"#22272e","tertiaryColor":"#22272e","edgeLabelBackground":"#2d333b","clusterBkg":"#22272e","clusterBorder":"#444c56","fontFamily":"-apple-system,BlinkMacSystemFont,Segoe UI,Helvetica,Arial,sans-serif","fontSize":"14px"}}}%%
 Paths["UotanStudio.Paths<br/>可写路径"]
 Diagnostics["UotanStudio.Diagnostics<br/>诊断契约"]
 Net["UotanStudio.Net<br/>网络服务"]
 DD["UotanStudio.DD<br/>磁盘烧录"]
 Scripting["UotanStudio.Scripting<br/>脚本沙箱"]
 RegexInfer["UotanStudio.RegexInfer<br/>正则推导"]
 Benchmarks["UotanStudio.Benchmarks<br/>性能基准"]
 Hash["UotanStudio.Hash<br/>校验和 · 哈希算法"]
 Compress["UotanStudio.Compress<br/>压缩 · 容器编解码"]
 Archive["UotanStudio.Archive<br/>归档模型 · ZIP · 解包 · 归档浏览"]
 Assets["UotanStudio.Assets<br/>内嵌资源 · 清单"]
 Core["UotanStudio.Core<br/>共享流 · IO · 契约"]
 FileSystem["UotanStudio.FileSystem<br/>文件系统 · NTFS"]
 WindowsImage["UotanStudio.WindowsImage<br/>ISO/UDF · WIM/ESD"]
 Firmware["UotanStudio.Firmware<br/>固件格式注册 · 签名"]
 MagicGen["UotanStudio.<br/>Firmware.MagicGen<br/>魔术号表生成"]
 Pipeline["UotanStudio.Pipeline<br/>工程会话 · 交付输出"]
 Media["UotanStudio.Media<br/>音视频解码"]
 Comm["UotanStudio.Comm<br/>ADB / HDC / Fastboot<br/>EDL / MTK / RKDL / Sunxi<br/>USB · TCP · UDP · 串口"]
 Mirroring["UotanStudio.Mirroring<br/>投屏会话"]
 Mcp["UotanStudio.Mcp<br/>内嵌 MCP 服务器"]
 Host["UotanStudio<br/>桌面宿主"]
 Desktop["UotanStudio.Desktop<br/>桌面入口 · NativeAOT"]
 Tests["UotanStudio.Tests<br/>唯一测试宿主"]

 Core --> Paths
 Core --> Diagnostics
 Assets --> Net
 DD --> Archive
 Mcp --> Net
 Pipeline --> Net
 Host --> Scripting
 Host --> RegexInfer
 Host --> FileSystem
 Host --> WindowsImage
 Host --> DD
 Benchmarks -.-> Host
 Core --> Hash
 Core --> Assets
 FileSystem --> Core
 FileSystem --> Compress
 WindowsImage --> Core
 WindowsImage --> FileSystem
 WindowsImage --> Compress
 MagicGen --> Core
 Compress --> Hash
 Archive --> Compress
 Archive --> Core
 Assets --> Compress
 Assets --> Hash
 Firmware --> Core
 Firmware --> Archive
 Firmware --> FileSystem
 Firmware --> Compress
 Firmware --> Assets
 Comm --> Firmware
 Comm --> Assets
 Pipeline --> Firmware
 Pipeline --> Assets
 Mirroring --> Comm
 Mirroring --> Assets
 Mcp --> Firmware
 Mcp --> Comm
 Mcp --> Pipeline
 Host --> Firmware
 Host --> Comm
 Host --> Assets
 Host --> Pipeline
 Host --> Mirroring
 Host --> Media
 Host --> Mcp
 Desktop --> Host
 Desktop --> Mcp
 Tests -.-> Host
```

## 📦 固件格式

| 类别 | 格式 |
| --- | --- |
| 归档与压缩 | ZIP、CPIO；Brotli、Bzip2、Deflate、Gzip、LZ4、LZO、LZMA、XZ、Zlib、Zstd（ZIP 容器由 `UotanStudio.Archive` 提供，压缩算法与流编解码由 `UotanStudio.Compress` 提供） |
| 文件系统 | ext4、EROFS、F2FS、SquashFS、ROMFS、FAT12/16/32、exFAT、NTFS（托管读写适配） |
| 分区与块设备 | GPT、Android LP（`super`）、sparse 镜像、按分区名读写的分区编辑器 |
| OTA 与增量 | `payload.bin`、`.transfer.list` + `.new.dat`/`.new.dat.br` + `.patch.dat`、care_map |
| 启动与安全 | boot / recovery / vendor_boot / dtbo 解析与重打包、AVB 描述符校验与签名、hashtree 与 FEC 构建、SELinux 策略解析、boot 补丁痕迹分析 |
| Android 元数据 | `resources.arsc`、二进制 XML、DEX 反编译与 Smali、OAT/VDEX、APK、XAPK、APKS、AAB 解析与重打包、v1/v2/v3 签名与 JKS 密钥库、QCN 调制解调器配置 |
| 设备树与可执行 | DTB/DTS 编辑、ELF 信息、Qualcomm 镜像与 PBT |
| 厂商包 | OPPO/OnePlus（`.ops`）、Meizu MPK、Lenovo QSB、酷派 CPB、华为 UpdateApp、展锐 PAC、Rockchip IMG 与 RKBOOT/RKLOADER loader、LG DZ/KDZ、Amlogic ampack、海思 FWPKG、Allwinner IMAGEWTY、MediaTek、Sony SIN、NTPi、NB0、HTC RUU（`.ruu`，ROM ZIP 读取/解密解包） |
| Windows 映像 | ISO9660/Joliet/UDF、El Torito 浏览、WIM 索引、ESD 头探测、XPRESS/XPRESS-Huffman/LZX 解码、纯托管 LZMS raw-block 与缓冲区编解码、CBS/驱动/离线启动契约 |

## 🔌 设备通信

- **ADB**：USB 与 TCP 直连、server 路由、shell、sync 文件传输、`localabstract` 多流、无线调试配对（QR + mDNS 发现）
- **Fastboot**：变体与设备 profile、按分区刷写与 `download`/`upload` 读回、刷写前预检、解锁能力查询
- **HDC**：HarmonyOS 设备通道与应用管理
- **Qualcomm EDL**：Sahara 握手与传输、Firehose 刷写/读取/擦除、按 GPT 分区名操作、GPT 修复、UFS 描述符与 provision 计划、内存调试与 crashdump、项目级认证
- **MediaTek**：XFlash、Legacy DA、BootROM 与 DA 交互、芯片表、scatter/GPT 计划、DA 补丁与摘要修复
- **Rockchip RKDL**：BootROM USB 协议、失败即拒的几何校验、传输与刷写
- **其他协议**：通信库还包含 Sunxi、Unisoc、Tegra、Amlogic、海思 VCOM、SEBOOT、DFU、Windows Phone 和 IpOverUsb 会话；可用动作取决于设备状态与宿主接入
- **原生 USB**：按物理路径精确筛选接口，使用各平台原生后端

## 🚀 交付打包与脚本

- `DeliveryPlan` 是交付后端的输入契约，Super、Payload、Recovery 与纯脚本模式的互斥关系由统一校验路径负责。
- DAT/BR 文件按分区与同组 `.transfer.list`、`.new.dat`/`.new.dat.br`、补丁文件关联，不靠任意后缀猜测。
- 卡刷脚本使用经校验的原生更新器提供的 Edify 能力（`block_image_verify`、`block_image_update`、`package_extract_file`、`file_getprop`），不把 shell 命令冒充卡刷脚本。
- Windows bat、Linux/macOS shell 与卡刷脚本共用同一份文件编排结果；压缩镜像先由脚本解压再交给 fastboot。
- 输出发布使用临时目录、校验和原子替换；失败时保留既有输出。
- 工具准备按目标平台下载钉定版本的设备通信与解压工具并校验 SHA-256。

## 🖥 工作区与自动化

- 可停靠工作区：项目资源管理器、打包设置、属性、输出/设备日志、终端、镜像管理，可停靠、可拖出
- 编辑器：十六进制、文本/日志、文件管理、APK、ARSC、DEX、DTB、ELF、QCN、分区、清单、固件信息、Qualcomm 镜像
- 工具窗口：烧录、文件与文件夹比较、校验器、密钥管理、APK 签名器、Boot 修补、插件管理器
- 可视化编程：节点画布、工作流模板、插件包导入
- 脚本节点：JavaScript 的 `main(input)` 接收并返回有界 JSON；宿主操作只能通过显式授权的接口调用。
- MCP：`--mcp-headless` 以 stdio 运行无头服务器，`--mcp` 在 GUI 内启动伴随服务器，`--mcp-root <目录>` 限定路径沙箱，`--allow-flash` 显式放开刷写；设置页可开启仅监听 `127.0.0.1` 的 Streamable HTTP
- `--mcp-cli --list-actions` 列出命令行动作；`--open-screen-mirror <序列号>` 指定启动时的投屏目标。
- 命令行：`--managed-device-shell <Adb|Hdc> <serial>` 在当前终端复用 server 通道执行交互 shell；直接传入文件路径会打开对应工程或文档，已有实例时转发到该实例并退出

## ⚙️ 开发

构建、运行与验证：

```bash
dotnet restore UotanStudio.slnx
dotnet build UotanStudio.slnx --no-restore --nologo -c Debug
dotnet format UotanStudio.slnx whitespace --no-restore --verify-no-changes
dotnet format UotanStudio.slnx style --no-restore --verify-no-changes
dotnet test --solution UotanStudio.slnx --no-restore -c Debug
```

定向测试使用测试框架原生过滤器：

```bash
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build \
  --filter-class UotanStudio.Tests.Firmware.ErofsTests --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build \
  --filter-class UotanStudio.Tests.Architecture.CompressionHashBoundaryGuardTests --minimum-expected-tests 1
```

基准测试项目独立运行：

```bash
dotnet run -c Release --project UotanStudio.Benchmarks -- --filter <BenchmarkName>
```

## 💝 开源项目与致谢

感谢下列开源项目与组件的作者与维护者。各项目遵循其各自的许可证；界面内可在“关于”对话框的“开源项目”中查看同样的列表。

### 界面与桌面

- [Avalonia](https://github.com/AvaloniaUI/Avalonia) — MIT
- [AvaloniaEdit](https://github.com/AvaloniaUI/AvaloniaEdit) — MIT
- [Avalonia.Controls.DataGrid](https://github.com/AvaloniaUI/Avalonia.Controls.DataGrid) — MIT
- [Dock](https://github.com/wieslawsoltes/Dock) — MIT
- [Semi.Avalonia](https://github.com/irihitech/Semi.Avalonia) — MIT
- [Semi.Avalonia.DataGrid](https://github.com/irihitech/Semi.Avalonia) — MIT
- Semi.Avalonia.AvaloniaEdit — Proprietary (IRIHI EULA)
- Semi.Avalonia.Dock — Proprietary (IRIHI EULA)
- [Irihi.Ursa](https://github.com/irihitech/Ursa.Avalonia) — MIT
- [Irihi.Iconica.TDesign](https://github.com/irihitech/Irihi.Iconica) — MIT
- [NodifyM.Avalonia](https://github.com/MakesYT/NodifyM.Avalonia) — MIT
- [Iciclecreek.Avalonia.Terminal](https://github.com/tomlm/Iciclecreek.Avalonia.Terminal) — MIT
- [XTerm.NET](https://github.com/tomlm/XTerm.NET) — MIT
- [Porta.Pty](https://github.com/tomlm/Porta.Pty) — MIT
- [Tint](https://github.com/sebastienros/tint) — MIT
- [Shirasagi0012.SmoothScroll.Avalonia](https://github.com/Shirasagi0012/SmoothScroll.Avalonia) — MIT

### 基础库与协议

- [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) — MIT
- [Irihi.Lingua](https://github.com/irihitech/Irihi.Lingua) — MIT
- [Jint](https://github.com/sebastienros/jint) — BSD-2-Clause
- [QRCoder](https://github.com/Shane32/QRCoder) — MIT
- [Makaretu.Dns.Multicast](https://github.com/richardschneider/net-mdns) — MIT
- [TLS](https://github.com/HMBSbige/TLS) — MIT
- [CryptoBase](https://github.com/HMBSbige/CryptoBase) — MIT
- [SharpCompress](https://github.com/adamhathcock/sharpcompress) — MIT
- [LZ4.Managed](https://github.com/azhmur/lz4managed) — BSD-2-Clause AND BSD-3-Clause
- [Lzma.Net](https://github.com/zcsizmadia/Lzma.Net) — 0BSD
- [ZopfliSharp](https://github.com/fderenty/ZopfliSharp) — Apache-2.0
- [Google.Protobuf](https://github.com/protocolbuffers/protobuf) — BSD-3-Clause
- [BsDiff (.NET port)](https://github.com/LogosBible/bsdiff.net) — MIT / BSD-2-Clause (bsdiff)
- [YamlDotNet](https://github.com/aaubry/YamlDotNet) — MIT
- [DiffPlex](https://github.com/mmanela/diffplex) — Apache-2.0
- [DiscUtils (LTRData fork)](https://github.com/LTRData/DiscUtils) — MIT
- [RecursiveAI.OneArchive](https://github.com/recursive-ai-oss/onearchive-csharp) — MIT OR Apache-2.0
- [ModelContextProtocol C# SDK](https://github.com/modelcontextprotocol/csharp-sdk) — Apache-2.0
- [FluentFTP](https://github.com/robinrodricks/FluentFTP) — MIT
- [SshSharp](https://github.com/zcsizmadia/SshSharp) — MIT

### 运行时与渲染

- [.NET Runtime](https://github.com/dotnet/runtime) — MIT
- [SkiaSharp](https://github.com/mono/SkiaSharp) — MIT / BSD-3-Clause (Skia)
- [HarfBuzzSharp](https://github.com/mono/SkiaSharp) — MIT
- [ANGLE](https://github.com/AvaloniaUI/angle) — BSD-3-Clause
- [Microsoft Terminal (ConPTY)](https://github.com/microsoft/terminal) — MIT
- [Sdcb.SimdCodecs](https://github.com/sdcb/SimdCodecs) — MIT
- [ZLinq](https://github.com/Cysharp/ZLinq) — MIT

### 字体与测试

- MiSans 字体 — Proprietary (MiSans Fonts IP License)
- [JetBrains Mono](https://github.com/JetBrains/JetBrainsMono) — SIL OFL 1.1
- [xunit](https://github.com/xunit/xunit) — Apache-2.0
- [BenchmarkDotNet](https://github.com/dotnet/BenchmarkDotNet) — MIT

界面使用的 MiSans 字体版权归 Xiaomi Inc. 所有；JetBrains Mono 字体版权归 The JetBrains Mono Project Authors 所有。

## 🧾 许可与说明

- 本项目在 GNU General Public License v3.0 下发布，详见 `LICENSE.txt`。
- 随包字体与组件按各自许可证分发，许可信息见仓库内相关许可与声明文件。
- 烧录、擦除、修补 Boot、解锁等操作会改变设备状态并可能使设备不可用。请使用自己的设备，先做完整备份，并确认你对目标设备拥有相应权限。