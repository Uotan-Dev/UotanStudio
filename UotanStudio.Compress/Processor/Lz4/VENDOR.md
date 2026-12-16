# Vendored LZ4.Managed

- Source: https://github.com/azhmur/lz4managed
- Commit: 85f809a70e35eb98154dd9748b682bb6cbbed7f6 (package 1.11.2.1)
- License: BSD-2-Clause (LZ4 Library) and BSD-3-Clause (Zstandard portions); see LICENSE.txt and LICENSE-Zstandard.txt.

The complete library source is vendored directly beside the repository's own LZ4 files (this directory and
`Internal/`) so the block compressor can gain the `LZ4_compress_destSize` / `LZ4_compress_HC_destSize`
fill-output paths that the NuGet package does not expose. Namespaces are rewritten from `LZ4.Managed` to
`UotanStudio.Compress.Processor.Lz4` and `UotanStudio.Compress.Processor.Lz4.Internal` to satisfy the
repository namespace-ownership guard. No other behavior is changed.