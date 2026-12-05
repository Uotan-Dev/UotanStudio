# UotanStudio.FileSystem

`UotanStudio.FileSystem` owns cross-platform filesystem readers, writers, rebuilders, metadata, extraction, and the NTFS adapter.

## Supported and migrated formats

This project contains the migrated EXT4, EROFS, F2FS, FAT, exFAT, ROMFS, and SquashFS implementations. The seven Firmware format handlers are part of this project. Firmware registers those handlers during format composition.

The project provides `UotanStudio.FileSystem.Ntfs.NtfsVolume`. It wraps the MIT-licensed managed `LTRData.DiscUtils.Ntfs` implementation over a seekable stream. It does not require a platform NTFS driver. It can operate on image files and unmounted raw devices when the caller has permission.

## Boundary

- Use the `UotanStudio.FileSystem.*` namespaces.
- Reference `UotanStudio.Core`, `UotanStudio.Compress`, `UotanStudio.Diagnostics`, and `UotanStudio.Hash` only.
- Use Core sparse bridge contracts. Do not reference Firmware or `FormatDetector`.
- Existing Android maintenance commands such as `mkfs.f2fs`, `e2fsck`, and `resize2fs` remain explicit optional boundaries. They are not dependencies of WindowsImage.

## Validation

```text
dotnet build UotanStudio.FileSystem/UotanStudio.FileSystem.csproj --nologo -c Debug
```