# Shared

Cross-format helpers for bounded reads, compound files, executable diagnostics and configuration edits.

| 目录 | 职责 |
| --- | --- |
| `AndroidMeta/` | `AndroidMetadataReader` 按大小上限读取元数据，默认上限 256 MiB |
| `CompoundFile/` | OLE 复合文档的目录项、流布局、读写和异常 |
| `Executable/` | 可执行文件解析的异常基类与诊断 |
| `Patching/` | fstab、init.rc、属性、INI、JSON、XML、fs_config 等配置的读取与编辑 |

ELF 读取位于 `Formats/Elf/`；启动镜像和厂商流程分别位于 `Formats/BootWorkflow/` 和 `Formats/VendorWorkflow/`。归档模型和提取由归档库提供。
