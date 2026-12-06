# DevEco 投屏运行时提取

`extract.ps1` 从本机 DevEco Studio 的 `screen-mirroring` 插件 JAR 中提取 HDC 投屏所需的设备端二进制。
这些文件不再进版本库：提取结果只是发布到远程资源仓库 `uotan-dev/uotanstudio.assets`（bundle `ohos/device`）的输入。
构建前由 `dotnet run tools/prepare-embedded-assets.cs -- --source <资源仓库工作副本>` 展开到
`UotanStudio.Assets/obj/embedded-assets/<ref>/frames/ohos/device`，再由 csproj 内嵌；运行时由 `AssetStore.Materialize`
物化，`OhscrcpyServerManager` 在会话建立时按 UI Test 版本与架构选择并推送到设备的 `/data/local/tmp`。

## 使用

```powershell
pwsh -File tools/deveco-mirroring/extract.ps1
```

默认读取：

- DevEco：`C:\Program Files\Huawei\DevEco Studio`
- 插件：`plugins\screen-mirroring\lib\hosScrcpy-1.0.20-beta.jar`
- 输出：`-Destination <dir>`，缺省是未跟踪的暂存目录 `UotanStudio.Assets\Assets\ohos\device`；建议指到 `%TEMP%` 后发布再清理

DevEco 安装在其他位置时：

```powershell
pwsh -File tools/deveco-mirroring/extract.ps1 -DevEcoRoot 'D:\Huawei\DevEco Studio'
```

脚本按正则覆盖 `libscrcpy/*.so` 与 `uitest_agent*.so` 的全部条目（当前 DevEco 26.0.1 为 17 个），条目数随 DevEco 版本变化，不写死；它会打印每个文件的大小与 SHA-256；
来源、版本和摘要记录在 `UotanStudio.Assets/Assets/ohos/README.md`。重新提取后先跑
`dotnet run tools/publish-embedded-assets.cs -- --repository <资源仓库工作副本> --version <YYYY.MM.DD> --revision <n>` 发布到资源仓库，再跑 prepare 刷新缓存，最后清理暂存目录。

## 边界

- 这些是华为 DevEco 随附的第三方二进制，不是本仓库源码；升级 DevEco 后重新运行脚本，不要手工修改内容。
- DevEco 的 JAR 只包含设备端采集库与 UI Test 代理，不包含设备系统的 `libgrpc.z.so` / `libprotobuf`。
  设备系统 ABI 是否满足采集库由设备固件决定，不由本脚本补齐。
- 脚本不参与构建；提取后的二进制已发布到资源仓库，离线构建只需要 prepare 缓存，不需要安装 DevEco。
