# UotanStudio.WindowsImage

`UotanStudio.WindowsImage` provides managed Windows installation-image access. All decoding, inspection, repacking and offline edits run in managed code; the library does not invoke external binaries, native libraries, P/Invoke or platform servicing APIs. Third-party package types stay behind UotanStudio adapters.

## Managed capabilities

- `WindowsImageProbe.Detect` checks bounded headers for ISO descriptors and WIM magic. Only the path overload classifies a WIM header with an `.esd` extension as ESD. `WindowsImageFileSystem.Open` tests a readable, seekable stream for UDF first, then ISO9660/Joliet.
- `WimContainer.Open` exposes WIM/ESD headers, resource tables, image metadata and one-based image access. `OpenResource` selects an uncompressed, compressed or solid stream. `VerifyIntegrity` checks optional uncompressed integrity tables.
- Extract ISO/UDF files with path validation, output limits, cancellation and atomic publication.
- Compressed resources use shared XPRESS, XPRESS-Huffman, LZX and LZMS decoders. This library does not expose an LZMS encoder.
- `WimRepackService.RepackAsync` and `MergeAsync` read and verify source resources and publish a deduplicated, uncompressed WIM atomically. `CaptureAsync` and `WriteAsync` expose those stages separately. `WimRepackOptions` defaults to 1 GiB per uncompressed resource, 1,000,000 resource entries and output verification before replacement.
- CBS: parse bounded catalog and manifest structures, verify declared SHA-256 digests, order component manifests dependency-first, plan installer actions, apply manifest file entries with atomic copies, and run offline file, registry and service edits as a journaled transaction with reverse-order recovery. Catalogue signature and trust verification are not supported and fail loudly.
- Offline registry and BCD: create and open offline registry hives through the managed registry adapter; edit SafeBoot options, BCD boot manager lists (timeout, default object, boot/display/tools order), application objects and typed BCD elements, with an optional BCD edit session and journal recovery. Opaque device descriptors are preserved as bytes.
- Drivers: parse bounded INF packages, build a DriverStore injection plan (file copies plus service definitions) and apply it to an offline image with atomic copies and basic SYSTEM hive service entries.
- Expose `IOfflineBootOperations` and `IDriverInjector` contracts for offline boot and driver operations.

## Current limits

- WIM repacking requires same-version inputs and rejects split containers, solid resources and compressed output. The reader rejects compressed and solid integrity tables.
- `CbsCatalogVerifier` checks SHA-256 digests only. `VerifySignature` throws `NotSupportedException`; digest matches do not establish signer trust.
- `OfflineBootEditor.SetEspBootFlags` rejects empty identifiers and throws `NotSupportedException` for valid identifiers. ESP flags require a GPT partition editor.
- BCD schema coverage is limited to the object lists, typed elements and opaque device descriptors listed in `BcdElements.DescribeBoundaries()`; custom action sequences, full debugger transport and network schemas, and firmware extensions are unsupported.
- Real ESD and BCD interoperability require separate validation against representative images and hives.
- Driver injection copies files and writes basic service entries; it does not remove existing DriverStore entries or run Windows driver installation.

## Dependencies and validation

Direct project references are `UotanStudio.Core`, `UotanStudio.FileSystem`, `UotanStudio.Compress`, `UotanStudio.Diagnostics` and `UotanStudio.Hash`. Package references provide disk abstractions, ISO9660, UDF, WIM and registry access.

```text
dotnet build UotanStudio.WindowsImage/UotanStudio.WindowsImage.csproj --nologo -c Debug
```
