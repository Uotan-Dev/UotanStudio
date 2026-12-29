# Extraction Directory Metadata

`RepackMetadata` records one image in `metadata.json`. The extraction wrapper publishes it after successful extraction. With `UnpackOptions.MetadataOnly`, a provider that supports metadata-only operation can publish it without extracting files. Unsupported handlers return failure. `WriteAsync` also supports explicit publication.

## Storage and lookup

- `RepackMetadataContext.LocalDirectory` uses the extraction directory.
- `FromProjectRoot` accepts the metadata root, normally `{project root}/.uotan/metadata`. Writes use `<partition name>/metadata.json` beneath it. Reads try the extraction directory name and then its detected partition name without falling back to a local file.
- `Unspecified` uses `RepackMetadata.DefaultMetadataRoot`, or local storage if no root is set. An explicit `metadataRoot` overrides the ambient write root, but not an explicit context. `Capture()` fixes the current choice for subsequent operations.

`DetectPartitionName` strips the final extension and any remaining `.raw` suffix, using `unknown` for an empty name. The format provider supplies packing options, configuration and optional `fileSystemPreservation` data. The common reader checks the schema and required fields; format-specific validation belongs to the provider.

Example for an EROFS image:

```json
{
  "schema": "UotanStudio.Firmware.Repack",
  "version": 1,
  "formatName": "EROFS",
  "sourceFileName": "vendor.img",
  "sourceLength": 1048576,
  "sourceProperties": {
    "BlockSize": "4096",
    "VolumeName": "vendor"
  },
  "packingOptions": {
    "BlockSize": "4096",
    "VolumeName": "vendor"
  },
  "configuration": {
    "fileSystem": "EROFS",
    "superblock": { "volumeName": "vendor", "blockSizeBits": 12 }
  },
  "canPackDirectory": true,
  "packingNotes": "Use packingOptions and configuration. Source properties are descriptive; other fields are not automatically restored."
}
```

`sourceProperties` contains the properties exposed by the source reader and any
additional properties reported during extraction. These are observations, not
an assurance that every property can be restored. For example, Sparse filesystem
extraction records `InnerFormat` and `FilesystemBlockSize` as well as outer Sparse
metadata. Source paths are reduced to filenames so directories remain portable.

`packingOptions` contains format-specific values selected by the provider.

EXT4, EROFS and F2FS also record the parsed original superblock in
`configuration.superblock`, with numeric fields and a hexadecimal UUID.
EXT4 includes block/inode geometry, free counts, feature flags, volume name,
journal and checksum fields. EROFS includes build time, compression algorithm
flags, metadata/xattr locations and device/fragment/metabox fields. F2FS includes
sector/block/segment geometry, checkpoint/NAT/SIT/SSA/main-area locations and
feature flags. These are the fields supported by the existing superblock readers,
not a complete backup of all on-disk metadata. Sparse-wrapped filesystems record
the same inner superblock through a bounded logical stream; the outer format
identity and its packing limitations remain unchanged. Superblock observations
are not applied as packing options; physical layout and allocation are rebuilt.

EROFS also records `configuration.compression`, including algorithm-specific
dictionary/window and LZ4 distance/cluster limits. Edited EROFS builds derive
these settings and per-file inode attributes from the hash-verified captured
metadata. They preserve UUID, raw volume bytes and source timestamps. The on-disk
format does not identify encoder level or distinguish LZ4 from LZ4HC, so
`compressionLevel` is explicitly null. Compressed data boundaries, physical
layout and final image size can change. The tested feature boundaries and validation status
are recorded in [VERIFICATION.md](../VERIFICATION.md).

| Format | Recorded packing options |
| --- | --- |
| EXT4 | `BlockSize` |
| EROFS | `BlockSize`, `VolumeName` |
| F2FS | `BlockSize`, `SegmentSize`, `VolumeName` |
| FAT | `FatVariant`, `BytesPerSector`, `SectorsPerCluster`, `ReservedSectors`, `RootDirectoryEntries`, `VolumeName`, `TotalBytes` when geometry is available |

The filesystem provider can export flat attribute files separately. Its structured inode metadata does not contain the original file contents. Rebuilding requires the extracted tree.

CPIO records the archive dialect, compression container and entry headers. The repacker reads ownership and permissions from the structured preservation data in `metadata.json`. Encoding-specific framing can change.

Boot and DTBO handlers supply format-specific configuration. Boot images with an AVB footer are not eligible for directory rebuilding. The Payload directory packer builds unsigned full images; the LP packer creates default groups and geometry. Check `canPackDirectory` and `packingNotes` before selecting a workflow.

## Validation and publication

The source-generated JSON reader rejects symbolic links, files over 256 MiB, unknown schemas or versions, blank format names, negative source lengths and missing required collections. An absent metadata file returns `null`. Writes have the same size limit and use atomic replacement.

The extraction wrapper checks the local `metadata.json` before extraction. It refuses a collision when overwriting is disabled or the existing file is not recognized as metadata. This local check is not a no-overwrite guarantee for a separate project metadata root.
