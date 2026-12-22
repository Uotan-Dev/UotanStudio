# UotanStudio.WindowsImage

## Boundary

- Own managed ISO9660/UDF, WIM/ESD (compressed and solid resources), WIM repacking, CBS, offline registry and BCD editing, driver injection, and offline boot contracts; XPRESS/LZX/LZMS codec implementations live in `UotanStudio.Compress` (`Processor/Xpress`, `Processor/Lzx`, `Processor/Lzms`) and are consumed only through those types.
- Reference Core, FileSystem, Compress, Diagnostics, and Hash only; MIT-licensed LTRData DiscUtils packages are the managed container and registry dependencies.
- Do not invoke external binaries, native libraries, P/Invoke, or platform servicing and trust APIs.
- Keep third-party types behind UotanStudio-owned adapters.
- The LZMS port and its license files/attribution now live in `UotanStudio.Compress/Processor/Lzms/`; keep them there. Do not copy LGPL code; keep LZMS coding independent and managed.
- Keep CBS catalogue parsing and digest verification inside the managed SHA-256 boundary; signature and trust verification fails loudly instead of claiming support.

## Safety

- Use bounded streams, 64-bit offsets, output limits, cancellation, and atomic writes.
- Validate UDF descriptors, WIM headers, resource tables, CBS manifests and catalogs, and XML with DTD disabled.
- Treat compressed and solid WIM chunks, LZMS buffers, INF packages and registry hives as untrusted input: enforce framing, dimension, path-containment and value-size limits.
- Report unsupported ESD solid repacking, compressed WIM output, split containers, CBS signature verification and ESP flag writes explicitly.

## Validation

- Build with dotnet build UotanStudio.WindowsImage/UotanStudio.WindowsImage.csproj --nologo -c Debug.
- Validate against D:\Firmware\Win11_25H2_Chinese_Simplified_x64_v2.iso.
- Keep public members documented in English and Chinese.
