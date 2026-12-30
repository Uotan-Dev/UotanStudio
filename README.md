<a href="README-ZH.md">查看中文说明</a>

<div id="header" align="center">
 <img src="UotanStudio/Assets/UotanStudio.png" alt="UotanStudio logo" width="160"/>
 <br/>
 <br/>
 <img src=".github/assets/uotanstudio-wordmark-light.png#gh-light-mode-only" alt="UotanStudio" width="300"/>
 <img src=".github/assets/uotanstudio-wordmark-dark.png#gh-dark-mode-only" alt="UotanStudio" width="300"/>
 <h4><i>An IDE for firmware editing, device flashing and node-based automation</i></h4>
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

## ✨ Features

- 🍀 Cross-platform: Windows, Linux and macOS
- 📦 Firmware parsing and rebuilding: file systems, partitions, OTA, boot images and vendor packages
- 🪟 Windows images: ISO/UDF browsing, WIM/ESD indexes, managed XPRESS/LZX/LZMS encoding and decoding, NTFS adapters and CBS/driver/offline-boot contracts
- 🔌 Device communication: ADB, HDC, Fastboot, Qualcomm EDL, MediaTek, Rockchip RKDL and Allwinner Sunxi (FEL/FES) over USB/TCP/UDP/serial
- 🛠 Visual programming: node canvas, workflow templates, script nodes and plugin packages
- 🤖 Embedded MCP server: companion mode inside the GUI and a headless mode for AI clients to invoke firmware and device capabilities
- 🖥 Screen mirroring: GPU presentation with a CPU fallback
- 🌍 Multilingual UI: Simplified Chinese and English
- 🌐 No ads or telemetry. Firmware parsing and packaging run locally. Automatic update checks, online resource sync, tool downloads, signing services and network device communication require network connectivity.
- ⚡ NativeAOT publishing: fast startup and lower memory overhead

## 🧩 Architecture

```mermaid
flowchart TD
 %%{init: {"theme":"base","themeVariables":{"background":"transparent","primaryColor":"#2d333b","primaryTextColor":"#e6edf3","primaryBorderColor":"#444c56","lineColor":"#768390","secondaryColor":"#22272e","tertiaryColor":"#22272e","edgeLabelBackground":"#2d333b","clusterBkg":"#22272e","clusterBorder":"#444c56","fontFamily":"-apple-system,BlinkMacSystemFont,Segoe UI,Helvetica,Arial,sans-serif","fontSize":"14px"}}}%%
 Paths["UotanStudio.Paths<br/>Writable paths"]
 Diagnostics["UotanStudio.Diagnostics<br/>Diagnostics"]
 Net["UotanStudio.Net<br/>Network services"]
 DD["UotanStudio.DD<br/>Disk imaging"]
 Scripting["UotanStudio.Scripting<br/>Script sandbox"]
 RegexInfer["UotanStudio.RegexInfer<br/>Regex inference"]
 Benchmarks["UotanStudio.Benchmarks<br/>Benchmarks"]
 Hash["UotanStudio.Hash<br/>Checksums · hashing"]
 Compress["UotanStudio.Compress<br/>Compression · containers"]
 Archive["UotanStudio.Archive<br/>Archive models · ZIP · extraction · browsing"]
 Assets["UotanStudio.Assets<br/>Bundled assets · manifest"]
 Core["UotanStudio.Core<br/>Shared streams · contracts"]
 FileSystem["UotanStudio.FileSystem<br/>File systems · NTFS"]
 WindowsImage["UotanStudio.WindowsImage<br/>ISO/UDF · WIM/ESD"]
 Firmware["UotanStudio.Firmware<br/>Format registry · signing"]
 MagicGen["UotanStudio.<br/>Firmware.MagicGen<br/>Magic tables"]
 Pipeline["UotanStudio.Pipeline<br/>Sessions · delivery"]
 Media["UotanStudio.Media<br/>Audio/video decoding"]
 Comm["UotanStudio.Comm<br/>ADB / HDC / Fastboot<br/>EDL / MTK / RKDL / Sunxi<br/>USB · TCP · UDP · serial"]
 Mirroring["UotanStudio.Mirroring<br/>Mirroring sessions"]
 Mcp["UotanStudio.Mcp<br/>Embedded MCP server"]
 Host["UotanStudio<br/>desktop host"]
 Desktop["UotanStudio.Desktop<br/>Entry point · NativeAOT"]
 Tests["UotanStudio.Tests<br/>Single test host"]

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

## 📦 Firmware formats

| Area | Formats |
| --- | --- |
| Archives and compression | ZIP, CPIO; Brotli, Bzip2, Deflate, Gzip, LZ4, LZO, LZMA, XZ, Zlib, Zstd (the ZIP container is provided by `UotanStudio.Archive`; compression algorithms and stream codecs are provided by `UotanStudio.Compress`) |
| File systems | ext4, EROFS, F2FS, SquashFS, ROMFS, FAT12/16/32, exFAT, NTFS (managed read/write adapter) |
| Partitions and block devices | GPT, Android LP (`super`), sparse images, partition editor with per-partition read and write |
| OTA and deltas | `payload.bin`, `.transfer.list` + `.new.dat`/`.new.dat.br` + `.patch.dat`, care_map |
| Boot and security | boot / recovery / vendor_boot / dtbo parsing and repacking, AVB descriptor verification and signing, hashtree and FEC construction, SELinux policy parsing, boot patch footprint analysis |
| Android metadata | `resources.arsc`, binary XML, DEX decompilation and Smali, OAT/VDEX, APK, XAPK, APKS and AAB parsing and repacking, v1/v2/v3 signing with JKS key stores, QCN modem configuration |
| Device tree and executables | DTB/DTS editing, ELF inspection, Qualcomm images and PBT |
| Vendor packages | OPPO/OnePlus (`.ops`), Meizu MPK, Lenovo QSB, Coolpad CPB, Huawei UpdateApp, Unisoc PAC, Rockchip IMG and RKBOOT/RKLOADER loaders, LG DZ/KDZ, Amlogic ampack, HiSilicon FWPKG, Allwinner IMAGEWTY, MediaTek, Sony SIN, NTPi, NB0, HTC RUU (`.ruu`, ROM ZIP read/decrypt/unpack) |
| Windows images | ISO9660/Joliet/UDF, El Torito browsing, WIM indexes, ESD header detection, XPRESS/XPRESS-Huffman/LZX decoding, pure-managed LZMS raw-block and buffer encoding and decoding, CBS/driver/offline-boot contracts |

## 🔌 Device communication

- **ADB**: direct USB and TCP, server routing, shell, sync file transfer, `localabstract` multiplexing, wireless debugging pairing (QR plus mDNS discovery)
- **Fastboot**: device profiles and variants, per-partition flashing with `download`/`upload` read-back, pre-flight checks, unlock capability query
- **HDC**: HarmonyOS device channel and app management
- **Qualcomm EDL**: Sahara handshake and transfer, Firehose flash/read/erase, partition operations named from the device GPT, GPT repair, UFS descriptors and provisioning plans, memory debug and crash dump, project-level authentication
- **MediaTek**: XFlash and Legacy DA paths, BootROM and DA interaction, chip table, scatter/GPT plans, DA patching and digest repair
- **Rockchip RKDL**: BootROM USB protocol, fail-closed geometry checks, transfer and flashing
- **Other protocols**: the communication library also exposes Sunxi, Unisoc, Tegra, Amlogic, HiSilicon VCOM, SEBOOT, DFU, Windows Phone and IpOverUsb sessions. Actions depend on device state and host integration.
- **Native USB**: interface selection by exact physical path through platform-native backends

## 🚀 Delivery packaging and scripts

- `DeliveryPlan` is the input contract for the delivery backend; the mutual exclusion between Super, Payload, Recovery and pure-script modes lives in the single validation path.
- DAT/BR files are associated through the partition's own `.transfer.list`, `.new.dat`/`.new.dat.br` and patch files rather than by guessing from any suffix.
- Recovery scripts use the Edify capabilities of a validated native updater (`block_image_verify`, `block_image_update`, `package_extract_file`, `file_getprop`); shell commands are never presented as recovery scripts.
- Windows bat, Linux/macOS shell and recovery scripts share one file-orchestration result; compressed images are decompressed by the script before being handed to fastboot.
- Publishing uses temporary directories, checksums and atomic replacement, so an existing output survives a failed run.
- Tool preparation downloads the pinned device and decompression tools for each target platform and verifies their SHA-256.

## 🖥 Workspace and automation

- Docked workspace: project explorer, packaging settings, properties, output and device logs, terminal, image management, all dockable and detachable
- Editors: hex, text/log, file manager, APK, ARSC, DEX, DTB, ELF, QCN, partition, manifest, firmware info, Qualcomm image
- Tool windows: flash, file and folder compare, checksum, key manager, APK signer, boot patch, plugin manager
- Visual programming: node canvas, workflow templates and plugin package import
- Script nodes: JavaScript `main(input)` accepts and returns bounded JSON. Host operations require an explicit allowlist.
- MCP: `--mcp-headless` runs the stdio server without a GUI, `--mcp` starts the companion server next to the GUI, `--mcp-root <dir>` restricts the path sandbox, `--allow-flash` explicitly enables flashing; the settings page can expose Streamable HTTP on `127.0.0.1` only
- `--mcp-cli --list-actions` lists command-line actions. `--open-screen-mirror <serial>` selects a mirroring target at startup.
- Command line: `--managed-device-shell <Adb|Hdc> <serial>` runs an interactive shell in the current terminal over the existing server channel; passing file paths opens the corresponding project or document, and when an instance already exists the request is forwarded to it and this process exits

## ⚙️ Development

Build, run and verify:

```bash
dotnet restore UotanStudio.slnx
dotnet build UotanStudio.slnx --no-restore --nologo -c Debug
dotnet format UotanStudio.slnx whitespace --no-restore --verify-no-changes
dotnet format UotanStudio.slnx style --no-restore --verify-no-changes
dotnet test --solution UotanStudio.slnx --no-restore -c Debug
```

Targeted runs use the test framework's native filters:

```bash
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build \
  --filter-class UotanStudio.Tests.Firmware.ErofsTests --minimum-expected-tests 1
dotnet test --project UotanStudio.Tests/UotanStudio.Tests.csproj --no-build \
  --filter-class UotanStudio.Tests.Architecture.CompressionHashBoundaryGuardTests --minimum-expected-tests 1
```

Benchmarks run on their own:

```bash
dotnet run -c Release --project UotanStudio.Benchmarks -- --filter <BenchmarkName>
```

## 💝 Open-source projects and acknowledgements

Thanks to the authors and maintainers of the open-source projects and components below. Each project follows its own license; the same list is available under Open Source Projects in the application's About dialog.

### UI and desktop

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

### Core libraries and protocols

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

### Runtime and rendering

- [.NET Runtime](https://github.com/dotnet/runtime) — MIT
- [SkiaSharp](https://github.com/mono/SkiaSharp) — MIT / BSD-3-Clause (Skia)
- [HarfBuzzSharp](https://github.com/mono/SkiaSharp) — MIT
- [ANGLE](https://github.com/AvaloniaUI/angle) — BSD-3-Clause
- [Microsoft Terminal (ConPTY)](https://github.com/microsoft/terminal) — MIT
- [Sdcb.SimdCodecs](https://github.com/sdcb/SimdCodecs) — MIT
- [ZLinq](https://github.com/Cysharp/ZLinq) — MIT

### Fonts and testing

- MiSans fonts — Proprietary (MiSans Fonts IP License)
- [JetBrains Mono](https://github.com/JetBrains/JetBrainsMono) — SIL OFL 1.1
- [xunit](https://github.com/xunit/xunit) — Apache-2.0
- [BenchmarkDotNet](https://github.com/dotnet/BenchmarkDotNet) — MIT

The MiSans fonts used in the interface are copyright Xiaomi Inc.; the JetBrains Mono fonts are copyright The JetBrains Mono Project Authors.

## 🧾 License and notes

- This project is published under the GNU General Public License v3.0; see `LICENSE.txt`.
- Bundled fonts and components are distributed under their respective licenses; license information is in the repository's license and notice files.
- Flashing, erasing, patching boot images, and unlocking change device state and can leave a device unusable. Use your own devices, take a full backup first, and make sure you are authorized to operate the target.
