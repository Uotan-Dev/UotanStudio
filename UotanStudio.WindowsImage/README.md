# UotanStudio.WindowsImage

`UotanStudio.WindowsImage` provides managed Windows installation-image access. All decoding, inspection, repacking and offline edits run in managed code; the library does not invoke external binaries, native libraries, P/Invoke or platform servicing APIs. Third-party package types stay behind UotanStudio adapters.

## Managed capabilities

- Detect ISO, UDF, WIM and ESD containers from bounded headers without loading the full image.
- Read ISO9660/Joliet/UDF trees through a UotanStudio adapter over MIT-licensed LTRData DiscUtils packages.
- Read the supplied Windows 11 ISO. The verified sample contains UDF, `sources/install.wim` (7,578,937,450 bytes), and six WIM indexes.
- Read WIM/ESD headers, resource tables and metadata XML with DTD disabled and bounded input. Open uncompressed, compressed (XPRESS, XPRESS-Huffman, LZX, LZMS) and solid resources as bounded streams with chunk framing and hash verification; verify uncompressed integrity tables.
- Extract ISO/UDF files with path validation, output limits, cancellation and atomic publication.
- Decode and encode raw LZMS blocks and bounded Compression API LZMS buffers (fixed and variable block forms) in managed code. Compression falls back to stored blocks when entropy coding does not reduce the size; decoding checks block framing and output limits.
- Repack WIM containers: read and verify one or more WIM sources and write a combined, deduplicated, uncompressed WIM with atomic replacement and optional reopen verification. Compressed output, solid resources, split containers and ESD solid chunks are rejected explicitly.
- CBS: parse bounded catalog and manifest structures, verify declared SHA-256 digests, order component manifests dependency-first, plan installer actions, apply manifest file entries with atomic copies, and run offline file, registry and service edits as a journaled transaction with reverse-order recovery. Catalogue signature and trust verification are not supported and fail loudly.
- Offline registry and BCD: create and open offline registry hives through the MIT-licensed managed `LTRData.DiscUtils.Registry` package; edit SafeBoot options, BCD boot manager lists (timeout, default object, boot/display/tools order), application objects and typed BCD elements, with an optional BCD edit session and journal recovery. Opaque device descriptors are preserved as bytes.
- Drivers: parse bounded INF packages, build a DriverStore injection plan (file copies plus service definitions) and apply it to an offline image with atomic copies and basic SYSTEM hive service entries.
- Expose `IOfflineBootOperations` and `IDriverInjector` contracts for offline boot and driver operations.

## Current limits

- The LZMS encoder, decoder and buffer codec are pure managed; no native codec binary is included.
- WIM repacking writes uncompressed output only; compressed output, solid resources, split containers and ESD solid chunks are rejected. Compressed and solid integrity tables are not supported by the WIM reader.
- CBS catalogue parsing and digest checks are limited to SHA-256; catalogue signature, Authenticode trust and strong-name verification require platform crypto and fail with `NotSupportedException`.
- `OfflineBootEditor.SetEspBootFlags` is not implemented and throws `NotSupportedException`; ESP boot flags are edited through the partition editor's GPT support.
- BCD schema coverage is limited to the object lists, typed elements and opaque device descriptors listed in `BcdElements.DescribeBoundaries()`; custom action sequences, full debugger transport and network schemas, and firmware extensions are unsupported.
- Real ESD images and real BCD hive interoperability are not verified; ESD/solid decoding and BCD edits are covered by fixtures.
- Driver injection copies files and writes basic service entries; it does not remove existing DriverStore entries or run Windows driver installation.

## Validation

```text
dotnet build UotanStudio.WindowsImage/UotanStudio.WindowsImage.csproj --nologo -c Debug
```