# UotanStudio.FileSystem

## Boundary

- Own cross-platform filesystem readers, writers, rebuilders, extraction, metadata, and NTFS access.
- Preserve the UotanStudio.Firmware.FileSystem.* namespaces during migration.
- Reference Core, Compress, Diagnostics, and Hash only.
- Use managed NuGet implementations where they meet the contract. LTRData.DiscUtils packages are MIT licensed.
- Do not reference Firmware or FormatDetector. Use Core bridge contracts for sparse access.
- Existing optional Android maintenance tools may remain explicit external-tool boundaries. Do not add them to WindowsImage.

## Safety

- Treat filesystem images as untrusted input.
- Bound offsets, counts, output sizes, and allocations.
- Use cancellation and atomic publication for writes.
- Support NTFS streams on Windows, Linux, and macOS without OS filesystem drivers.

## Validation

- Build with dotnet build UotanStudio.FileSystem/UotanStudio.FileSystem.csproj --nologo -c Debug.
- Keep public members documented in English and Chinese.
