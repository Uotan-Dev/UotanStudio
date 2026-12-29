# UotanStudio.FileSystem

`UotanStudio.FileSystem` owns cross-platform filesystem readers, writers, rebuilders, metadata, extraction, and the NTFS adapter.

## Supported formats

The seven format handlers cover EXT4, EROFS, F2FS, FAT, exFAT, ROMFS and SquashFS. `Ext4Builder`, `ErofsBuilder`, `F2fsBuilder` and `FatBuilder` build images. The exFAT, ROMFS and SquashFS handlers provide reading and extraction, not image building.

`NtfsVolume.Open` requires a readable, seekable stream. `CanWrite` reports write support. The managed adapter does not require a platform NTFS driver; the caller opens the backing image or device stream.

`Ext4ImageMaintenance` and `F2fsImageMaintenance` provide checks, dumps, repair, resizing and minimization. F2FS also supports defragmentation. `ErofsImageMaintenance` checks and dumps images, verifies extraction and repairs selected metadata on a private copy. It does not resize or minimize images.

## Boundary

- Use the `UotanStudio.FileSystem.*` namespaces.
- Direct project references: `UotanStudio.Paths`, `UotanStudio.Core`, `UotanStudio.Compress`, `UotanStudio.Diagnostics` and `UotanStudio.Hash`. Package references provide managed FAT, exFAT and NTFS support and value enumeration.
- Resolve sparse access through `SparseContainerAccess` and the shared bridge contracts without referencing the firmware project.
- Maintenance runs in managed code without external executables.

## Validation

```text
dotnet build UotanStudio.FileSystem/UotanStudio.FileSystem.csproj --nologo -c Debug
```
