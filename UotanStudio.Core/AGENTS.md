# UotanStudio.Core

## Boundary

- Keep shared streams, bounded IO, repack metadata, operation contracts, and bridge contracts here.
- Do not reference Firmware, FileSystem, WindowsImage, Comm, UI, or native tools.
- Keep the legacy UotanStudio.Firmware.Core.* namespaces during the migration.
- Keep stable error codes in UotanStudio.Diagnostics.

## Validation

- Build with dotnet build UotanStudio.Core/UotanStudio.Core.csproj --nologo -c Debug.
- Keep public members documented in English and Chinese.
- Do not add native binaries or P/Invoke.
