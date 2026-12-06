# UotanStudio.WindowsImage

`UotanStudio.WindowsImage` provides managed Windows installation-image access. It does not call DISM, CBS services, wimlib, cabinet.dll, Windows APIs, P/Invoke, or external binaries.

## Implemented managed capabilities

- Detect ISO, UDF, WIM, and ESD containers without loading the full image.
- Read ISO9660/Joliet/UDF trees through a UotanStudio adapter over MIT-licensed LTRData DiscUtils packages.
- Read files from the supplied Windows 11 ISO. The verified sample contains UDF, `sources/install.wim` (7,578,937,450 bytes), and six WIM indexes.
- Read WIM image indexes and metadata XML with DTD disabled and bounded input.
- Parse the 208-byte WIM header and 50-byte 64-bit resource-table entries with file-bound checks. Locate resources by 20-byte hash and open uncompressed resources through bounded streams; compressed resources report an explicit unsupported boundary until codec framing is integrated. ESD header detection exists, but ESD metadata is not yet verified because its LZMS chunk decoder is not integrated into the WIM resource layer.
- Extract ISO/UDF files with path validation, output limits, cancellation, and atomic publication.
- Use managed XPRESS, XPRESS-Huffman, and LZX decoder adapters from LTRData DiscUtils.
- Decode raw LZMS blocks with a pure managed port based on the Apache-2.0/MIT `napbat/lzms` reference. The module keeps both license texts and attribution in `Lzms/`.
- Parse bounded CBS manifest XML, including assembly identities, file entries, and package dependencies; order component manifests dependency-first and reject dependency cycles.
- Edit offline Windows registry hives through the MIT managed `LTRData.DiscUtils.Registry` package, including SafeBoot service values and the Windows Boot Manager timeout element in BCD. The wrapper supports creating/opening hives, subkey/value reads and writes, bounded offline service-entry edits, and SafeBoot option writes without Windows Registry APIs.
- Parse bounded INF driver packages and build a safe DriverStore injection plan. Managed injection copies files into an offline image and can write basic service entries into a SYSTEM hive with atomic file copies.
- Expose offline boot-operation contracts.

## Current limits

- The LZMS raw-block decoder is implemented and verified against six fixed `cabinet.dll` vectors, but it is not yet connected to WIM/ESD resources. A compatible-license encoder was not found; no LGPL implementation is included. LZMS encoding remains an independent implementation task.
- DiscUtils.Wim is used through a read-only adapter. WIM metadata/resource rewriting and full WIM capture/repack are not yet complete.
- `IDriverInjector` and `IOfflineBootOperations` define the managed boundary. DriverStore mutation, offline registry hive edits, safe-mode writes, and ESP flag writes still require implementation and fixture coverage.
- No real physical NTFS device was written. macOS had no .NET runtime on the verification host; image-file testing remains the next cross-platform step.

## Validation

```text
dotnet build UotanStudio.WindowsImage/UotanStudio.WindowsImage.csproj --nologo -c Debug
```