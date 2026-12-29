# DEFLATE 编码向量夹具

`vectors.json` 含 36 个独立用例（`singles`）和 2 个序列（`sequences`），两个序列分别包含 4 条和 16 条 4 KiB 记录。`inputs` 按输入字节的 SHA-256 去重，独立用例和序列记录用 `inputId` 引用输入。

- 独立用例覆盖 1 至 9 级压缩、4096／16384／32768 字节字典及紧张的输出空间。`expectedConsumed` 和 `expectedProduced` 表示预期消耗与产出字节数，`outputBase64` 保存预期输出。
- 序列逐条记录 `consumed`、`produced` 和 `outputBase64`。
- `symbol-limit-regression.json` 描述 16384 个符号后在输入末尾处理惰性匹配的边界。预期消耗 16385 字节、产出 8813 字节，输出摘要见 `outputSha256`。

测试项目按 `PreserveNewest` 复制这些 JSON 文件。复制规则本身不执行字节比对或解压验证。

编码器许可：GPL-2.0+ OR MIT，版权归 Alibaba Cloud / Gao Xiang。`sourceSha256` 为 `34e167d7897b715c7b4cda1d8b883417d4a2a4097642aa2b435e2851586021ee`。
