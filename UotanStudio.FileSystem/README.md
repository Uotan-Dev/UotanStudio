# UotanStudio.FileSystem

`UotanStudio.FileSystem` owns cross-platform filesystem readers, writers, rebuilders, metadata, extraction, and the NTFS adapter.

## Supported formats

This project implements EXT4, EROFS, F2FS, FAT, exFAT, ROMFS, and SquashFS. The seven Firmware format handlers are part of this project. Firmware registers those handlers during format composition.

The project provides `UotanStudio.FileSystem.Ntfs.NtfsVolume`. It wraps the MIT-licensed managed `LTRData.DiscUtils.Ntfs` implementation over a seekable stream. It does not require a platform NTFS driver. It can operate on image files and unmounted raw devices when the caller has permission.

## Boundary

- Use the `UotanStudio.FileSystem.*` namespaces.
- Reference `UotanStudio.Core`, `UotanStudio.Compress`, `UotanStudio.Diagnostics`, and `UotanStudio.Hash` only.
- Use Core sparse bridge contracts. Do not reference Firmware or `FormatDetector`.
- Filesystem maintenance (checking, repair, dump and resizing) is implemented in managed code; no external executables or process boundaries are used.

## Validation

```text
dotnet build UotanStudio.FileSystem/UotanStudio.FileSystem.csproj --nologo -c Debug
```