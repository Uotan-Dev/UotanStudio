# UotanStudio.FileSystem

## Boundary

- Own cross-platform filesystem readers, writers, rebuilders, extraction, metadata, and NTFS access.
- Use the UotanStudio.FileSystem.* namespaces for all filesystem types.
- Reference Core, Compress, Diagnostics, and Hash only.
- Use managed NuGet implementations where they meet the contract. LTRData.DiscUtils packages are MIT licensed.
- Do not reference Firmware or FormatDetector. Use Core bridge contracts for sparse access.
- Filesystem maintenance is implemented in managed code; do not call external executables, shells, or process-based tool boundaries.

## Safety

- Treat filesystem images as untrusted input.
- Bound offsets, counts, output sizes, and allocations.
- Use cancellation and atomic publication for writes.
- Support NTFS streams on Windows, Linux, and macOS without OS filesystem drivers.

## Validation

- Build with dotnet build UotanStudio.FileSystem/UotanStudio.FileSystem.csproj --nologo -c Debug.
- Keep public members documented in English and Chinese.
