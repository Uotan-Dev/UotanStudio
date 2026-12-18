# KiteDeflate 黄金向量夹具

`vectors.json` 是 `kite_deflate` 编码器的字节级黄金夹具：36 个 single + 2 个 sequence（20 条记录）。
输入按内容 SHA-256 去重放在顶层 `inputs`，case 通过 `inputId` 引用。

- 编码器：`kite_deflate.c`，SHA-256
  `34e167d7897b715c7b4cda1d8b883417d4a2a4097642aa2b435e2851586021ee`（GPL-2.0+ OR MIT，版权归 Alibaba Cloud / Gao Xiang）。
- 夹具组成：只保留 `destinationSize >= 2` 且输出体积可控的 single；覆盖 level 1..9、dict 4096/16384/32768、边界尺寸与紧预算。
  sequence 只保留 4K 记录（64K 记录会使夹具体积超限）。
- 逐项校验：夹具按 manifest 记录 `inputSha256`/`outputSha256` 与字节数；仓库内测试再做逐字节与解压断言。
- `symbol-limit-regression.json` 固定一个额外边界：慢路径在 `symbols == 16384` 且 EOF 有惰性匹配时仍从备用槽位正确输出
  第 16385 个符号。期望哈希固定该用例的基准输出。