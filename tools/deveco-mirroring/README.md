# DevEco 投屏运行时提取

`extract.ps1` 从本机 DevEco Studio 的 `screen-mirroring` 插件 JAR 与 CLI 资源目录提取 HDC 投屏所需的设备端二进制。
提取结果是重建 `UotanStudio.Assets/Assets/frames/mirroring.zst` 与两份清单的输入；脚本不参与构建，
也不要把原始二进制提交进版本库。

## 使用

```powershell
pwsh -File tools/deveco-mirroring/extract.ps1
```

默认读取：

- DevEco：`C:\Program Files\Huawei\DevEco Studio`
- 插件：`plugins\screen-mirroring\lib\hosScrcpy-1.0.20-beta.jar`
- 输出：`-Destination <dir>`，缺省是未跟踪的暂存目录 `UotanStudio.Assets\Assets\ohos\device`；建议指到 `%TEMP%` 后重建帧并清理

DevEco 安装在其他位置时：

```powershell
pwsh -File tools/deveco-mirroring/extract.ps1 -DevEcoRoot 'D:\Huawei\DevEco Studio'
```

脚本按正则覆盖 `libscrcpy/*.so` 与 `uitest_agent*.so` 的全部条目（当前 DevEco 26.0.1 为 17 个），条目数随 DevEco 版本变化，不写死；它会打印每个文件的大小与 SHA-256；
来源、版本和摘要记录在 `UotanStudio.Assets/Assets/ohos/README.md`。重新提取后在仓库外用 `AssetPack` 重打
`UotanStudio.Assets/Assets/frames/mirroring.zst`，同步 `Assets/manifest.tsv` 与 `Assets/packs.tsv` 里 `mirroring` 的行，
最后清理暂存目录。运行期同步仍可从资源仓库获取覆盖层或 `delivery`，但那不参与内嵌帧。

## 边界

- 这些是华为 DevEco 随附的第三方二进制，不是本仓库源码；升级 DevEco 后重新运行脚本，不要手工修改内容。
- DevEco 的 JAR 只包含设备端采集库与 UI Test 代理，不包含设备系统的 `libgrpc.z.so` / `libprotobuf`。
  设备系统 ABI 是否满足采集库由设备固件决定，不由本脚本补齐。
- 脚本不参与构建；离线构建只需要版本库中的四个帧与两份清单，不需要安装 DevEco。
