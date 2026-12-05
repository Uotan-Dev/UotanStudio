# UotanStudio.FilesystemFixture 项目指令

## 边界

- 本项目是手动验证宿主，随 UotanStudio.slnx 构建；真实镜像往返仍需单独执行。
- 引用 UotanStudio.FileSystem、UotanStudio.Core 和 UotanStudio.Hash。不要在这里改生产格式行为。
- 夹具可关闭 AOT/裁剪分析，但不要把设置复制到生产项目。

## 行为

- 输入镜像按不可信输入处理；解包、重打包和读取走 FileSystem 的公开 API。
- 默认要求 preservation 成功；只有显式 --allow-fresh 才允许全新构建。
- 清单必须覆盖路径、类型、mode、uid/gid、大小、内容 SHA-256、符号链接、硬链接和 xattr。
- 临时目录由调用方清理；夹具不把镜像或提取树写进仓库。

## 运行

```text
dotnet build UotanStudio.FilesystemFixture/UotanStudio.FilesystemFixture.csproj -c Debug
dotnet run --project UotanStudio.FilesystemFixture/UotanStudio.FilesystemFixture.csproj -c Debug -- roundtrip --format EROFS --source <image> --work <dir> --repacked <image> --manifest <tsv> --report <json>
```