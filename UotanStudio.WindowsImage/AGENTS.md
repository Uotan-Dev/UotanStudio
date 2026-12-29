# UotanStudio.WindowsImage

## Boundary

- Own ISO9660/UDF, WIM/ESD resource access, WIM repacking, CBS, offline registry and BCD editing, driver injection, and offline boot contracts. Consume XPRESS, LZX and LZMS codecs from the shared compression library.
- Reference only `UotanStudio.Core`, `UotanStudio.FileSystem`, `UotanStudio.Compress`, `UotanStudio.Diagnostics` and `UotanStudio.Hash`. Managed packages provide ISO9660, UDF, WIM, shared disk abstractions and registry access.
- Do not invoke external binaries, native libraries, P/Invoke, or platform servicing and trust APIs.
- Keep third-party types behind UotanStudio-owned adapters.
- Keep LZMS implementation and license materials with the shared codec. Do not copy LGPL code.
- Limit managed CBS catalogue digest verification to SHA-256 and reject signature and trust verification explicitly.

## Safety

- Use bounded streams, 64-bit offsets, output limits, cancellation, and atomic writes.
- Validate UDF descriptors, WIM headers, resource tables, CBS manifests and catalogs, and XML with DTD disabled.
- Treat compressed and solid WIM chunks, LZMS buffers, INF packages and registry hives as untrusted input: enforce framing, dimension, path-containment and value-size limits.
- Repack only same-version, non-split WIM inputs without solid resources and write uncompressed output. Reject unsupported combinations, CBS signature verification and ESP flag writes explicitly.

## Validation

- Build with `dotnet build UotanStudio.WindowsImage/UotanStudio.WindowsImage.csproj --nologo -c Debug`.
- For real-image validation, use a local Windows installation ISO and report the sample, operations and limits separately from fixture checks.
- `GenerateDocumentationFile` and `TreatWarningsAsErrors` are enabled. Document public members in English and Chinese.
