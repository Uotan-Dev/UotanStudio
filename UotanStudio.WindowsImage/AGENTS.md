# UotanStudio.WindowsImage

## Boundary

- Own managed ISO9660/UDF, WIM/ESD, XPRESS/LZX/LZMS, CBS, driver injection, and offline boot contracts.
- Reference Core, FileSystem, Compress, Diagnostics, and Hash only.
- Do not invoke DISM, CBS services, wimlib, cabinet.dll, Windows APIs, P/Invoke, or external binaries.
- Keep third-party types behind UotanStudio-owned adapters.
- LZMS decoder sources use the Apache-2.0/MIT napbat/lzms reference. Keep both license files and attribution.
- Do not copy LGPL wimlib or LGPL CompressionWorkbench code.
- LZMS compression must be an independent managed implementation unless a compatible license is verified.

## Safety

- Use bounded streams, 64-bit offsets, output limits, cancellation, and atomic writes.
- Validate UDF descriptors, WIM headers, resource tables, and XML with DTD disabled.
- Report unsupported ESD features explicitly.

## Validation

- Build with dotnet build UotanStudio.WindowsImage/UotanStudio.WindowsImage.csproj --nologo -c Debug.
- Validate against D:\Firmware\Win11_25H2_Chinese_Simplified_x64_v2.iso.
- Keep public members documented in English and Chinese.
