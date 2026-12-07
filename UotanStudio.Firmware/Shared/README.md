# Shared

Cross-format primitives of \`UotanStudio.Firmware\`: code that no single format owns but several formats consume.

共享原语目录：不归任何一个格式所有、却被多个格式消费的代码。

| 目录 | 职责 |
| --- | --- |
| \`Archive/\` | 归档成员、路径、元数据、浏览、提取与写入的通用模型 |
| \`CompoundFile/\` | OLE 复合文档容器读取，被 QCN 与厂商容器复用 |
| \`Patching/\` | fstab、init.rc、property、INI、JSON、XML、fs_config 等镜像配置补丁 |
| \`Executable/\` | ELF 可执行文件的通用读取 |
| \`AndroidMeta/\` | Android 元数据共享读取器与字符串池 |
| \`BootWorkflow/\` | 启动镜像相关的多格式编排 |
| \`VendorWorkflow/\` | 厂商固件相关的多格式编排 |

一个格式专属的实现放在 \`Formats/<FormatName>/\`，不要放进这里。
