# UotanStudio.FileSystem

## Boundary

- Own cross-platform filesystem readers, writers, rebuilders, extraction, metadata, and NTFS access.
- Use the UotanStudio.FileSystem.* namespaces for all filesystem types.
- Reference `UotanStudio.Paths`, `UotanStudio.Core`, `UotanStudio.Compress`, `UotanStudio.Diagnostics` and `UotanStudio.Hash` only. Resolve writable roots through `PathRoots`.
- Use the managed FAT, exFAT and NTFS packages and the value-enumeration package behind the library interfaces.
- Use `SparseContainerAccess` and the shared sparse bridge contracts. Do not reference the firmware project or `FormatDetector`.
- Filesystem maintenance is implemented in managed code; do not call external executables, shells, or process-based tool boundaries.

## Safety

- Treat filesystem images as untrusted input.
- Bound offsets, counts, output sizes, and allocations.
- Use cancellation and atomic publication for writes.
- Support NTFS streams on Windows, Linux, and macOS without OS filesystem drivers.

## Validation

- Build with `dotnet build UotanStudio.FileSystem/UotanStudio.FileSystem.csproj --nologo -c Debug`.
- `AllowUnsafeBlocks`, `GenerateDocumentationFile` and `TreatWarningsAsErrors` are enabled. Document public members in English and Chinese.
