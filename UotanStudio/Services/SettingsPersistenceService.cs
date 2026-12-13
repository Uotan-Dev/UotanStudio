using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.Messaging;
using UotanStudio.Composition;
using UotanStudio.Core.IO;
using UotanStudio.Mcp;
using UotanStudio.Messages;
using UotanStudio.Models;

namespace UotanStudio.Services;

/// <summary>
/// Application settings data model, containing all settings that need to be persisted.
/// <para>应用程序设置数据模型，包含所有需要持久化的设置项。</para>
/// </summary>
public class AppSettings : IJsonOnDeserialized
{
    /// <summary>Discards the HDC path keys, the retired EROFS legacy layout switch, the retired recent-node list and the retired auto-backup switch kept in extension data, and initializes missing collections.<para>移除扩展数据里残留的 HDC 路径键、已退役的 EROFS legacy 布局开关、最近使用节点列表与自动备份开关，并初始化缺失的集合。</para></summary>
    void IJsonOnDeserialized.OnDeserialized()
    {
        ApplyHardwareAccelerationPolicy();
        AdditionalSettings?.Remove("hdcPath");
        AdditionalSettings?.Remove("HdcPath");
        AdditionalSettings?.Remove("erofsLegacyCompatibility");
        AdditionalSettings?.Remove("recentNodeTypes");
        AdditionalSettings?.Remove("RecentNodeTypes");
        AdditionalSettings?.Remove("autoBackupBeforeFlash");
        DeviceCommunication ??= new();
        AmlogicBootPackagePath ??= string.Empty;
        AmlogicPostFlashAction ??= string.Empty;
        FavoriteNodeTypes ??= [];
        ExpandedNodeCategories ??= [];
        PairedNetworkTargets ??= [];
        PairedHdcNetworkTargets ??= [];
        FlashReadbackSkipPartitions ??= FlashProtocolCatalog.DefaultReadbackSkipPartitions;
        FlashProtocolDisplay = FlashProtocolCatalog.Normalize(FlashProtocolDisplay);
        BottomBarDisplay = BottomBarCatalog.Normalize(BottomBarDisplay);
        ExpandedFlashSections ??= [];
        RemoteConnectionHistory ??= [];
        AssociatedFileExtensions ??= [.. FileAssociationService.DefaultAssociatedExtensions];
    }

    /// <summary>
    /// Applies the persisted byte-block dispatch policy to the process, so work started before the settings page
    /// exists already honours the choice.
    /// <para>把持久化的字节块分派策略应用到进程，使设置页存在之前就开始的工作已经遵循该选择。</para>
    /// </summary>
    private void ApplyHardwareAccelerationPolicy()
    {
        Services.HardwareAcceleration.HardwareAccelerationService.ApplyPolicy(IsaCeiling, UseSoftwareFallback);
    }

    /// <summary>
    /// Device-communication policy, applied at the next application startup.
    /// <para>设备通信策略，在下次应用启动时生效。</para>
    /// </summary>
    /// <value>The persisted device-communication policy. <para>持久化的设备通信策略。</para></value>
    [JsonPropertyName("deviceCommunication")]
    public Comm.DeviceCommunicationConfiguration DeviceCommunication { get; set; } = new();

    /// <summary>
    /// Whether device-mutating nodes may be offered in the node toolbox.
    /// <para>是否允许在节点工具箱中提供会修改设备的节点。</para>
    /// </summary>
    /// <value>True when mutating device nodes are visible; false hides them until explicitly enabled.<para>为 true 时显示会修改设备的节点；为 false 时隐藏，直到显式启用。</para></value>
    [JsonPropertyName("allowDeviceModification")]
    public bool AllowDeviceModification { get; set; }

    /// <summary>
    /// Maximum concurrent firmware workers. Missing or invalid persisted values use the detected physical core count.
    /// <para>并发固件工作线程上限；缺失或无效的持久值使用检测到的物理核心数。</para>
    /// </summary>
    /// <value>The worker count ceiling. <para>工作线程数量上限。</para></value>
    [JsonPropertyName("firmwareParallelism")]
    public int FirmwareParallelism
    {
        get;
        set => field = value is >= 1 and <= UotanStudio.Core.FirmwareParallelism.MaximumWorkers
            ? value : UotanStudio.Core.FirmwareParallelism.DefaultWorkers;
    } = UotanStudio.Core.FirmwareParallelism.DefaultWorkers;

    /// <summary>Copies settings with independently editable collections.<para>复制设置，隔离可编辑集合。</para></summary>
    /// <returns>The copied settings instance. <para>复制出的设置实例。</para></returns>
    internal AppSettings Copy()
    {
        var copy = (AppSettings)MemberwiseClone();
        copy.RecentProjects = [.. RecentProjects];
        copy.FavoriteNodeTypes = [.. FavoriteNodeTypes];
        copy.ExpandedNodeCategories = [.. ExpandedNodeCategories];
        copy.PairedNetworkTargets = [.. PairedNetworkTargets];
        copy.PairedHdcNetworkTargets = [.. PairedHdcNetworkTargets];
        copy.FlashProtocolDisplay = [.. FlashProtocolDisplay.Select(x => x.Clone())];
        copy.BottomBarDisplay = [.. BottomBarDisplay.Select(x => x.Clone())];
        copy.ExpandedFlashSections = [.. ExpandedFlashSections];
        copy.RemoteConnectionHistory = [.. RemoteConnectionHistory.Select(x => x.Clone())];
        copy.McpServers = [.. McpServers];
        copy.AssociatedFileExtensions = [.. AssociatedFileExtensions];
        copy.AdditionalSettings = AdditionalSettings is null ? null : new(AdditionalSettings);
        return copy;
    }

    /// <summary>
    /// Gets or sets the optional file extensions associated with UotanStudio in the OS shell.
    /// <para>获取或设置在系统外壳中关联到 UotanStudio 的可选文件扩展名列表。</para>
    /// </summary>
    /// <value>The list of associated extensions (each starting with a dot). <para>已关联的扩展名列表（均以点号开头）。</para></value>
    [JsonPropertyName("associatedFileExtensions")]
    public List<string> AssociatedFileExtensions { get; set; } = [.. FileAssociationService.DefaultAssociatedExtensions];

    /// <summary>
    /// Gets or sets whether a preserved EROFS rebuild searches the captured compression estimates for the smallest image.
    /// <para>获取或设置 EROFS 受保留重建是否在采集到的压缩估算之间搜索最小镜像。</para>
    /// </summary>
    /// <value>True when the smallest-image search runs. <para>为真时执行最小镜像搜索。</para></value>
    [JsonPropertyName("erofsRebuildOptimization")]
    public bool ErofsRebuildOptimization { get; set; } =
        UotanStudio.FileSystem.Erofs.Builder.ErofsBuildDefaults.DefaultRebuildOptimization;

    /// <summary>
    /// Gets or sets the culture name of the current language, such as "en-US" or "zh-CN"; empty follows the system.
    /// <para>获取或设置当前语言的文化名称，例如 "en-US"、"zh-CN"；空字符串表示跟随系统。</para>
    /// </summary>
    /// <value>The culture name, or an empty string to follow the system. <para>文化名称，空字符串表示跟随系统。</para></value>
    [JsonPropertyName("cultureName")]
    public string CultureName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the theme mode.
    /// <para>获取或设置主题模式。</para>
    /// </summary>
    /// <value>The selected theme mode. <para>选定的主题模式。</para></value>
    [JsonPropertyName("themeMode")]
    [JsonConverter(typeof(JsonStringEnumConverter<ThemeMode>))]
    public ThemeMode ThemeMode { get; set; }

    /// <summary>
    /// Gets or sets whether auto-save is enabled.
    /// <para>获取或设置是否启用自动保存。</para>
    /// </summary>
    /// <value>True when edits are saved automatically. <para>为真时自动保存修改。</para></value>
    [JsonPropertyName("autoSave")]
    public bool AutoSave { get; set; }

    /// <summary>
    /// Gets or sets the default unpack tool path.
    /// <para>获取或设置默认解包工具路径。</para>
    /// </summary>
    /// <value>The configured tool path, or an empty string. <para>配置的工具路径，或空字符串。</para></value>
    [JsonPropertyName("unpackToolPath")]
    public string UnpackToolPath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the temporary file directory.
    /// <para>获取或设置临时文件目录。</para>
    /// </summary>
    /// <value>The configured directory, or an empty string. <para>配置的目录，或空字符串。</para></value>
    [JsonPropertyName("tempDirectory")]
    public string TempDirectory { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the remembered EDL signature file offered when a programmer refuses commands until vendor
    /// authentication completes.
    /// <para>获取或设置记住的 EDL 签名文件；programmer 在厂商认证完成前拒绝命令时提交该文件。</para>
    /// </summary>
    /// <value>The file path, or an empty string when no signature is configured.
    /// <para>文件路径；未配置签名时为空字符串。</para></value>
    [JsonPropertyName("edlSignaturePath")]
    public string EdlSignaturePath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the default Amlogic boot (worldcup) package path the burning page pre-fills for a new device,
    /// so choosing a vendor package once does not have to be repeated for every flash.
    /// <para>获取或设置烧录页为新设备预填的 Amlogic 默认引导（worldcup）包路径，使选择一次厂商包后不必每次烧录重复选择。</para>
    /// </summary>
    /// <value>The file path, or an empty string when no package is configured.
    /// <para>文件路径；未配置包时为空字符串。</para></value>
    [JsonPropertyName("amlogicBootPackagePath")]
    public string AmlogicBootPackagePath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets what an Amlogic flash does after the last block landed: <c>none</c> leaves the device running,
    /// <c>reboot</c> restarts it into the system and <c>poweroff</c> switches it off. The token, not a list index,
    /// is persisted so inserting another choice later cannot change an existing preference.
    /// <para>获取或设置 Amlogic 烧录在最后一块写入之后的动作：<c>none</c> 保持运行、<c>reboot</c> 重启到系统、
    /// <c>poweroff</c> 关机。持久化的是标记而不是序号，因此后续插入新选项不会改变已有偏好。</para>
    /// </summary>
    /// <value>The stored action token; an empty string means <c>none</c>.
    /// <para>已存的动作标记；空字符串表示 <c>none</c>。</para></value>
    [JsonPropertyName("amlogicPostFlashAction")]
    public string AmlogicPostFlashAction { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether an Amlogic flash reads every written block back before it reports success.
    /// <para>获取或设置 Amlogic 烧录是否在报告成功之前回读校验每个已写入的块。</para>
    /// </summary>
    /// <value><see langword="true"/> when the flash verifies written blocks.
    /// <para>烧录校验已写入块时为 <see langword="true"/>。</para></value>
    [JsonPropertyName("amlogicVerifyAfterFlash")]
    public bool AmlogicVerifyAfterFlash { get; set; }

    /// <summary>
    /// Gets or sets whether to auto-verify after unpacking.
    /// <para>获取或设置解包后是否自动校验。</para>
    /// </summary>
    /// <value>True when unpacking is followed by verification. <para>为真时解包后自动校验。</para></value>
    [JsonPropertyName("autoVerifyAfterUnpack")]
    public bool AutoVerifyAfterUnpack { get; set; } = true;

    /// <summary>
    /// Gets or sets the ADB path.
    /// <para>获取或设置 ADB 路径。</para>
    /// </summary>
    /// <value>The configured ADB path, or an empty string. <para>配置的 ADB 路径，或空字符串。</para></value>
    [JsonPropertyName("adbPath")]
    public string AdbPath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the Fastboot path.
    /// <para>获取或设置 Fastboot 路径。</para>
    /// </summary>
    /// <value>The configured Fastboot path, or an empty string. <para>配置的 Fastboot 路径，或空字符串。</para></value>
    [JsonPropertyName("fastbootPath")]
    public string FastbootPath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the device timeout in seconds.
    /// <para>获取或设置设备超时时间（秒）。</para>
    /// </summary>
    /// <value>The timeout length in seconds. <para>以秒计的超时长度。</para></value>
    [JsonPropertyName("deviceTimeoutSeconds")]
    public int DeviceTimeoutSeconds { get; set; } = 30;

    /// <summary>
    /// Gets or sets whether expert flashing controls are enabled: raw-address reads and writes, secure-boot
    /// configuration writes, OEM key programming, BootROM bypass and diagnostic crash.
    /// <para>获取或设置是否启用专家级烧录控制：原始地址读写、安全配置写入、OEM 密钥烧录、BootROM 绕过与诊断崩溃。</para>
    /// </summary>
    /// <value>True when the expert control groups are enabled. <para>为真时启用专家级控制分组。</para></value>
    [JsonPropertyName("flashExpertMode")]
    public bool FlashExpertMode { get; set; }

    /// <summary>
    /// Gets or sets whether snap-to-grid is enabled.
    /// <para>获取或设置是否启用网格对齐。</para>
    /// </summary>
    /// <value>True when positions snap to the grid. <para>为真时坐标对齐到网格。</para></value>
    [JsonPropertyName("snapToGrid")]
    public bool SnapToGrid { get; set; } = true;

    /// <summary>
    /// Gets or sets the grid size.
    /// <para>获取或设置网格大小。</para>
    /// </summary>
    /// <value>The grid spacing. <para>网格间距。</para></value>
    [JsonPropertyName("gridSize")]
    public double GridSize { get; set; } = 20;

    /// <summary>
    /// Gets or sets the connection line style index.
    /// <para>获取或设置连接线样式索引。</para>
    /// </summary>
    /// <value>The index into the connection styles. <para>连接样式列表中的索引。</para></value>
    [JsonPropertyName("connectionStyleIndex")]
    public int ConnectionStyleIndex { get; set; }

    /// <summary>
    /// Gets or sets the list of recently opened solution paths (most recent first).
    /// <para>获取或设置最近打开的解决方案路径列表（最新在前）。</para>
    /// </summary>
    /// <value>The remembered solution paths. <para>记住的解决方案路径。</para></value>
    [JsonPropertyName("recentProjects")]
    public List<string> RecentProjects { get; set; } = [];

    /// <summary>
    /// Stable node keys pinned in the toolbox, independent of project workflow data.
    /// <para>固定在工具箱中的稳定节点键，与工程工作流数据无关。</para>
    /// </summary>
    /// <value>The pinned node keys. <para>被固定的节点键。</para></value>
    public List<string> FavoriteNodeTypes { get; set; } = [];

    /// <summary>
    /// Expanded toolbox category and family identities.
    /// <para>已展开的工具箱分类与族群标识。</para>
    /// </summary>
    /// <value>The expanded category and family identities. <para>展开的分类与族群标识。</para></value>
    public List<string> ExpandedNodeCategories { get; set; } = [];

    /// <summary>
    /// Gets or sets the network debugging targets remembered after pairing, used to re-discover each
    /// daemon's secure connect port by IP address after a restart.
    /// <para>获取或设置配对成功后记住的网络调试目标，用于重启后按 IP 重新发现 adbd 的安全连接端口。</para>
    /// </summary>
    /// <value>The remembered pairing targets. <para>记住的配对目标。</para></value>
    [JsonPropertyName("pairedNetworkTargets")]
    public List<PairedNetworkTarget> PairedNetworkTargets { get; set; } = [];

    /// <summary>
    /// Gets or sets the manually registered HDC network targets, stored as <c>host:port</c> strings because an
    /// HDC daemon has no fixed port and its direct transport carries no TLS flag.
    /// <para>获取或设置手动登记的 HDC 网络目标，以 <c>host:port</c> 字符串保存，因为 HDC 守护进程没有固定端口，
    /// 且其直连传输没有 TLS 标记。</para>
    /// </summary>
    /// <value>The remembered HDC endpoints. <para>记住的 HDC 端点。</para></value>
    [JsonPropertyName("pairedHdcNetworkTargets")]
    public List<string> PairedHdcNetworkTargets { get; set; } = [];

    /// <summary>
    /// Gets or sets the manually registered fastboot network targets, stored as <c>host:port</c> strings because
    /// fastboot-over-TCP has no server and its direct transport carries no TLS flag.
    /// <para>获取或设置手动登记的 fastboot 网络目标，以 <c>host:port</c> 字符串保存，因为 fastboot-over-TCP
    /// 没有 server，且其直连传输没有 TLS 标记。</para>
    /// </summary>
    /// <value>The remembered fastboot endpoints. <para>记住的 fastboot 端点。</para></value>
    [JsonPropertyName("pairedFastbootNetworkTargets")]
    public List<string> PairedFastbootNetworkTargets { get; set; } = [];

    /// <summary>
    /// Gets or sets the manually registered fastboot-over-UDP network targets, stored as <c>host:port</c> strings;
    /// the UDP transport dials IP literals only and carries no TLS flag.
    /// <para>获取或设置手动登记的 fastboot-over-UDP 网络目标，以 <c>host:port</c> 字符串保存；
    /// UDP 传输只拨叫 IP 字面量，且没有 TLS 标记。</para>
    /// </summary>
    /// <value>The remembered fastboot UDP endpoints. <para>记住的 fastboot UDP 端点。</para></value>
    [JsonPropertyName("pairedFastbootUdpNetworkTargets")]
    public List<string> PairedFastbootUdpNetworkTargets { get; set; } = [];

    /// <summary>
    /// Gets or sets the remembered remote file connection profiles (SFTP, SCP, FTP, WebDAV).
    /// <para>获取或设置记住的远程文件连接配置（SFTP、SCP、FTP、WebDAV）。</para>
    /// </summary>
    /// <value>The remembered remote connection profiles. <para>记住的远程连接配置列表。</para></value>
    [JsonPropertyName("remoteConnectionHistory")]
    public List<RemoteConnectionProfile> RemoteConnectionHistory { get; set; } = [];

    /// <summary>
    /// Gets or sets the Id of the ADB key library entry set as the "current signature"; empty string means the runtime identity auto-generated at startup.
    /// <para>获取或设置设为"当前签名"的 ADB 密钥库条目 Id；空字符串表示使用启动自动生成的运行时身份。</para>
    /// </summary>
    /// <value>The selected ADB key Id, or an empty string. <para>选定的 ADB 密钥 Id，或空字符串。</para></value>
    public string AdbDefaultKeyId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the Id of the HDC key library entry set as the "current signature"; empty string means the runtime identity auto-generated at startup.
    /// <para>获取或设置设为"当前签名"的 HDC 密钥库条目 Id；空字符串表示使用启动自动生成的运行时身份。</para>
    /// </summary>
    /// <value>The selected HDC key Id, or an empty string. <para>选定的 HDC 密钥 Id，或空字符串。</para></value>
    public string HdcDefaultKeyId { get; set; } = string.Empty;

    /// <summary>
    /// Preserves settings from temporarily unavailable features without activating them.
    /// <para>保留暂时不可用功能的设置项，但不启用它们。</para>
    /// </summary>
    /// <value>The unmatched JSON extension data, or null. <para>未匹配的 JSON 扩展数据，或 null。</para></value>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalSettings { get; set; }

    /// <summary>
    /// Gets or sets whether debug mode is enabled (when on, logs show Trace/Debug level diagnostic details).
    /// <para>获取或设置是否启用调试模式（开启后日志显示 Trace/Debug 级别详细诊断信息）。</para>
    /// </summary>
    /// <value>True when Trace/Debug details are logged. <para>为真时记录 Trace/Debug 级别细节。</para></value>
    [JsonPropertyName("debugMode")]
    public bool DebugMode { get; set; }

    /// <summary>
    /// Gets or sets whether UotanStudio checks for updates automatically on startup.
    /// <para>获取或设置是否在启动时自动检查更新。</para>
    /// </summary>
    /// <value>True when automatic update checks are enabled. <para>为真时启用自动检查更新。</para></value>
    [JsonPropertyName("autoCheckUpdates")]
    public bool AutoCheckUpdates { get; set; } = true;

    /// <summary>
    /// Gets or sets the release version the user asked to skip, or an empty string when nothing is skipped.
    /// <para>获取或设置用户要求跳过的 Release 版本；没有跳过时为空字符串。</para>
    /// </summary>
    /// <value>The skipped version text, compared case-insensitively. <para>被跳过的版本文本，比较时不区分大小写。</para></value>
    [JsonPropertyName("skippedUpdateVersion")]
    public string SkippedUpdateVersion { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the screen mirroring video bit rate in bits per second.
    /// <para>获取或设置投屏视频码率（比特每秒）。</para>
    /// </summary>
    /// <value>The configured video bit rate. <para>配置的视频码率。</para></value>
    [JsonPropertyName("screenMirrorBitRate")]
    public int ScreenMirrorBitRate { get; set; } = 8_000_000;

    /// <summary>
    /// Gets or sets the screen mirroring maximum frame rate; zero means no limit.
    /// <para>获取或设置投屏最大帧率，零表示不限制。</para>
    /// </summary>
    /// <value>The configured frame-rate ceiling. <para>配置的帧率上限。</para></value>
    [JsonPropertyName("screenMirrorMaxFps")]
    public int ScreenMirrorMaxFps { get; set; } = 60;

    /// <summary>
    /// Gets or sets the screen mirroring maximum size; zero means no limit.
    /// <para>获取或设置投屏最大尺寸，零表示不限制。</para>
    /// </summary>
    /// <value>The configured size ceiling. <para>配置的尺寸上限。</para></value>
    [JsonPropertyName("screenMirrorMaxSize")]
    public int ScreenMirrorMaxSize { get; set; }

    /// <summary>
    /// Gets or sets the screen mirroring video codec, "h264" or "h265".
    /// <para>获取或设置投屏视频编码格式，"h264" 或 "h265"。</para>
    /// </summary>
    /// <value>The configured codec identifier. <para>配置的视频编码标识。</para></value>
    [JsonPropertyName("screenMirrorVideoCodec")]
    public string ScreenMirrorVideoCodec { get; set; } = "h264";

    /// <summary>
    /// Gets or sets whether screen mirroring forwards device audio to the application. Enabled by
    /// default; devices older than Android 11 ignore it because scrcpy cannot capture audio there.
    /// <para>获取或设置投屏是否把设备音频转发到应用内播放。默认启用；Android 11 之前的设备会忽略该项，
    /// 因为 scrcpy 无法在这些设备上采集音频。</para>
    /// </summary>
    /// <value>True when audio is forwarded; the default is <see langword="true"/>.
    /// <para>为真时转发音频；默认为 <see langword="true"/>。</para></value>
    [JsonPropertyName("screenMirrorAudioEnabled")]
    public bool ScreenMirrorAudioEnabled { get; set; } = true;
    /// <summary>
    /// Gets or sets the video decoder backend.
    /// <para>获取或设置视频解码后端。</para>
    /// </summary>
    /// <value>The selected video decoder backend. <para>选定的视频解码后端。</para></value>
    public Media.Decoding.VideoDecoderBackend ScreenMirrorDecoderBackend { get; set; }
    /// <summary>
    /// Gets or sets the source color matrix override.
    /// <para>获取或设置源色彩矩阵覆盖。</para>
    /// </summary>
    /// <value>The color matrix override. <para>色彩矩阵的覆盖值。</para></value>
    public Media.Decoding.VideoColorMatrix ScreenMirrorColorMatrix { get; set; }
    /// <summary>
    /// Gets or sets the source color range override.
    /// <para>获取或设置源色彩范围覆盖。</para>
    /// </summary>
    /// <value>The color range override. <para>色彩范围的覆盖值。</para></value>
    public Media.Decoding.VideoColorRange ScreenMirrorColorRange { get; set; }
    /// <summary>
    /// Gets or sets the audio codec name.
    /// <para>获取或设置音频编码格式。</para>
    /// </summary>
    /// <value>The configured audio codec identifier. <para>配置的音频编码标识。</para></value>
    public string ScreenMirrorAudioCodec { get; set; } = "aac";
    /// <summary>
    /// Gets or sets the audio decoder backend.
    /// <para>获取或设置音频解码后端。</para>
    /// </summary>
    /// <value>The selected audio decoder backend. <para>选定的音频解码后端。</para></value>
    public Media.Audio.AudioDecoderBackend ScreenMirrorAudioBackend { get; set; }
    /// <summary>
    /// Gets or sets the playback volume.
    /// <para>获取或设置播放音量。</para>
    /// </summary>
    /// <value>The configured playback volume. <para>配置的播放音量。</para></value>
    public float ScreenMirrorVolume { get; set; } = 1;
    /// <summary>
    /// Gets or sets whether remote input is allowed.
    /// <para>获取或设置是否允许远程输入。</para>
    /// </summary>
    /// <value>True when remote input is accepted. <para>为真时接受远程输入。</para></value>
    public bool ScreenMirrorControl { get; set; } = true;
    /// <summary>
    /// Gets or sets the screen mirror GPU zero-copy presentation preference: Auto probes capability, On forces the
    /// export path (falling back to NV12 readback when unsupported), Off forces the readback path.
    /// <para>获取或设置投屏 GPU 零拷贝呈现偏好：Auto 按能力探测，On 强制启用（不支持时回落 NV12 回读），Off 强制沿用回读路径。</para>
    /// </summary>
    /// <value>The preferred GPU zero-copy path. <para>偏好的 GPU 零拷贝路径。</para></value>
    public GpuExportPreference ScreenMirrorGpuExport { get; set; }

    /// <summary>
    /// Gets or sets the MCP server connection entries.
    /// <para>获取或设置 MCP 服务器连接条目。</para>
    /// </summary>
    /// <value>The configured server entries. <para>已配置的服务器条目。</para></value>
    [JsonPropertyName("mcpServers")]
    public List<McpClientServerConfig> McpServers { get; set; } = [];

    /// <summary>
    /// Gets or sets whether to expose this application's firmware capabilities as an MCP server
    /// (port in <see cref="McpExposePort"/>).
    /// <para>获取或设置是否把本应用的固件能力暴露为 MCP 服务器（端口见 <see cref="McpExposePort"/>）。</para>
    /// </summary>
    /// <value>True when the MCP endpoint is exposed. <para>为真时暴露 MCP 服务端点。</para></value>
    [JsonPropertyName("mcpExposeEnabled")]
    public bool McpExposeEnabled { get; set; }

    /// <summary>Default port of the embedded MCP server. <para>内嵌 MCP 服务器的默认端口。</para></summary>
    public const int DefaultMcpExposePort = 18321;

    /// <summary>
    /// Gets or sets the MCP server exposure port.
    /// <para>获取或设置 MCP 服务器暴露端口。</para>
    /// </summary>
    /// <value>The TCP port the MCP server listens on. <para>MCP 服务器监听的 TCP 端口。</para></value>
    [JsonPropertyName("mcpExposePort")]
    public int McpExposePort { get; set; } = DefaultMcpExposePort;

    /// <summary>
    /// Gets or sets the directory the embedded MCP server confines every client-supplied path to; empty
    /// leaves the server unrestricted.
    /// <para>获取或设置内嵌 MCP 服务器限制客户端路径的根目录；空字符串表示不限制。</para>
    /// </summary>
    /// <value>The confinement root directory, or an empty string. <para>限制根目录，或空字符串。</para></value>
    [JsonPropertyName("mcpExposeRootDirectory")]
    public string McpExposeRootDirectory { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether the embedded MCP server registers the flashing, wiping and reboot tools;
    /// <see langword="false"/> keeps those destructive tools absent.
    /// <para>获取或设置内嵌 MCP 服务器是否注册刷写、擦除与重启类工具；<see langword="false"/> 时不暴露这些破坏性工具。</para>
    /// </summary>
    /// <value>True when destructive tools are registered. <para>为真时注册破坏性工具。</para></value>
    [JsonPropertyName("mcpExposeAllowFlash")]
    public bool McpExposeAllowFlash { get; set; }

    /// <summary>
    /// Gets or sets the rendering backend requested at the next application start;
    /// <see cref="RenderingBackend.Auto"/> keeps the platform default fallback order.
    /// <para>获取或设置下次应用启动时请求的渲染后端；<see cref="RenderingBackend.Auto"/> 保持平台默认回退顺序。</para>
    /// </summary>
    /// <value>The persisted rendering backend.<para>持久化的渲染后端。</para></value>
    [JsonPropertyName("renderingBackend")]
    [JsonConverter(typeof(JsonStringEnumConverter<RenderingBackend>))]
    public RenderingBackend RenderingBackend { get; set; }

    /// <summary>
    /// Gets or sets the Win32 composition mode requested at the next application start;
    /// <see cref="RenderingCompositionMode.Auto"/> keeps the platform default fallback order.
    /// <para>获取或设置下次应用启动时请求的 Win32 合成模式；<see cref="RenderingCompositionMode.Auto"/> 保持平台默认回退顺序。</para>
    /// </summary>
    /// <value>The persisted composition mode; only Windows applies it.<para>持久化的合成模式；仅 Windows 生效。</para></value>
    [JsonPropertyName("renderingCompositionMode")]
    [JsonConverter(typeof(JsonStringEnumConverter<RenderingCompositionMode>))]
    public RenderingCompositionMode RenderingCompositionMode { get; set; }

    /// <summary>
    /// Gets or sets whether Win32 renders through a composition swap chain for lower presentation latency.
    /// The option only applies when composition resolves to WinUI composition or DirectComposition.
    /// <para>获取或设置 Win32 是否通过合成交换链渲染以降低呈现延迟；仅在合成模式为 WinUI 或 DirectComposition 时生效。</para>
    /// </summary>
    /// <value>True enables the swap chain; the default keeps the platform choice.<para>为真时启用交换链；默认保持平台选择。</para></value>
    [JsonPropertyName("useCompositionSwapChain")]
    public bool UseCompositionSwapChain { get; set; }

    /// <summary>
    /// Gets or sets whether X11 software rendering transfers frames through MIT-SHM shared memory.
    /// <para>获取或设置 X11 软件渲染是否通过 MIT-SHM 共享内存传输帧。</para>
    /// </summary>
    /// <value>True enables shared-memory framebuffer transfers.<para>为真时启用共享内存帧缓冲传输。</para></value>
    [JsonPropertyName("useXShmFramebuffer")]
    public bool UseXShmFramebuffer { get; set; }

    /// <summary>
    /// Gets or sets whether the X11 EGL backend presents only damaged regions.
    /// <para>获取或设置 X11 EGL 后端是否仅呈现脏区域。</para>
    /// </summary>
    /// <value>True enables partial presentation.<para>为真时启用局部呈现。</para></value>
    [JsonPropertyName("usePartialPresentation")]
    public bool UsePartialPresentation { get; set; }

    /// <summary>
    /// Gets or sets whether byte-block hashing and checksum work must use the scalar software loop instead of the
    /// processor's widest vector kernel. The choice applies to the whole process and takes effect immediately.
    /// <para>获取或设置字节块哈希与校验和运算是否必须使用标量软件循环，而不是处理器最宽的向量内核。该选择作用于整个
    /// 进程并立即生效。</para>
    /// </summary>
    /// <value>True routes every byte-block operation through the scalar loop.
    /// <para>为真时把全部字节块运算导向标量循环。</para></value>
    [JsonPropertyName("useSoftwareFallback")]
    public bool UseSoftwareFallback { get; set; }

    /// <summary>
    /// Gets or sets the instruction-set ceiling that caps the byte-block dispatch order. Any implementation ranked
    /// above the ceiling is skipped even when the processor supports it, so a kernel that misbehaves on this machine can
    /// be bypassed without forcing the scalar loop. The choice applies to the whole process and takes effect immediately.
    /// <para>获取或设置限制字节块分派顺序的指令集上限。即使处理器支持，排名高于该上限的实现也会被跳过，因此在这台机器上
    /// 表现异常的某个内核可以被绕过，而不必强制走标量循环。该选择作用于整个进程并立即生效。</para>
    /// </summary>
    /// <value><see cref="Hash.Simd.SimdIsa.None"/> selects the widest usable kernel.
    /// <para><see cref="Hash.Simd.SimdIsa.None"/> 表示选用可用的最宽内核。</para></value>
    [JsonPropertyName("isaCeiling")]
    public Hash.Simd.SimdIsa IsaCeiling { get; set; }

    /// <summary>
    /// Gets or sets the comma-separated partitions skipped by default during readback.
    /// <para>获取或设置回读时默认跳过的逗号分隔分区列表。</para>
    /// </summary>
    /// <value>The user-defined partition list; the default contains common user-data and disposable partitions.
    /// <para>用户定义的分区列表；默认包含常见用户数据与可丢弃分区。</para></value>
    [JsonPropertyName("flashReadbackSkipPartitions")]
    public string FlashReadbackSkipPartitions { get; set; } =
        FlashProtocolCatalog.DefaultReadbackSkipPartitions;

    /// <summary>
    /// Gets or sets the ordered visibility preferences for flash protocol sections, excluding image operations.
    /// <para>获取或设置烧录协议分类的有序显示偏好；镜像操作不包含在内。</para>
    /// </summary>
    /// <value>The normalized ordered protocol preferences.<para>规范化后的有序协议偏好。</para></value>
    [JsonPropertyName("flashProtocolDisplay")]
    public List<DisplayPreference> FlashProtocolDisplay { get; set; } =
        FlashProtocolCatalog.CreateDefaultDisplay();

    /// <summary>
    /// Gets or sets the ordered visibility preferences for bottom navigation items.
    /// <para>获取或设置底栏导航项的有序显示偏好。</para>
    /// </summary>
    /// <value>The normalized ordered bottom-bar preferences.<para>规范化后的有序底栏偏好。</para></value>
    [JsonPropertyName("bottomBarDisplay")]
    public List<DisplayPreference> BottomBarDisplay { get; set; } =
        BottomBarCatalog.CreateDefaultDisplay();

    /// <summary>
    /// Gets or sets the flash-page side sections that are expanded, identified by <c>edl</c>, <c>mtk</c>,
    /// <c>rockchip</c> and <c>image</c>; unlisted sections stay collapsed and unknown identifiers are ignored.
    /// <para>获取或设置烧录页面已展开的侧边分类标识（<c>edl</c>、<c>mtk</c>、<c>rockchip</c>、<c>image</c>）；
    /// 未列出的分类保持折叠，未知标识会被忽略。</para>
    /// </summary>
    /// <value>The expanded section identifiers, or an empty list when every section is collapsed.
    /// <para>已展开的分类标识；全部折叠时为空列表。</para></value>
    [JsonPropertyName("expandedFlashSections")]
    public List<string> ExpandedFlashSections { get; set; } = [];

    /// <summary>
    /// Gets or sets the main-window size, position and state restored at the next application start.
    /// <para>获取或设置下次应用启动时恢复的主窗口尺寸、位置与状态。</para>
    /// </summary>
    /// <value>The persisted placement, or <see langword="null"/> when the window was never captured.
    /// <para>持久化的窗口位置；从未捕获时为 <see langword="null"/>。</para></value>
    [JsonPropertyName("mainWindowPlacement")]
    public MainWindowPlacement? MainWindowPlacement { get; set; }
}

/// <summary>
/// User preference for the GPU zero-copy presentation path of screen mirroring.
/// <para>投屏 GPU 零拷贝呈现路径的用户偏好。</para>
/// </summary>
public enum GpuExportPreference
{
    /// <summary>Enable when the compositor interop probe succeeds. <para>合成器互操作探测成功时启用。</para></summary>
    Auto,
    /// <summary>Request the export path; unsupported platforms keep the NV12 readback. <para>请求导出路径；不支持的平台保持 NV12 回读。</para></summary>
    On,
    /// <summary>Always decode to CPU-visible planes. <para>始终解码为 CPU 可读的像素平面。</para></summary>
    Off,
}

/// <summary>
/// Persisted main-window size, position and state restored at the next application start.
/// <para>持久化的主窗口尺寸、位置与状态，在下次应用启动时恢复。</para>
/// </summary>
public sealed class MainWindowPlacement
{
    /// <summary>Gets or sets the outer width in device-independent pixels; null leaves the width untouched.
    /// <para>获取或设置设备无关像素的外层宽度；为 null 时保持原宽度。</para></summary>
    /// <value>The captured width, or <see langword="null"/> when unavailable.
    /// <para>捕获到的宽度；不可用时为 <see langword="null"/>。</para></value>
    [JsonPropertyName("width")]
    public double? Width { get; set; }

    /// <summary>Gets or sets the outer height in device-independent pixels; null leaves the height untouched.
    /// <para>获取或设置设备无关像素的外层高度；为 null 时保持原高度。</para></summary>
    /// <value>The captured height, or <see langword="null"/> when unavailable.
    /// <para>捕获到的高度；不可用时为 <see langword="null"/>。</para></value>
    [JsonPropertyName("height")]
    public double? Height { get; set; }

    /// <summary>Gets or sets the screen X coordinate in pixels; null leaves the horizontal position untouched.
    /// <para>获取或设置以像素计的屏幕 X 坐标；为 null 时保持原水平位置。</para></summary>
    /// <value>The captured horizontal position, or <see langword="null"/> when unavailable.
    /// <para>捕获到的水平位置；不可用时为 <see langword="null"/>。</para></value>
    [JsonPropertyName("x")]
    public int? X { get; set; }

    /// <summary>Gets or sets the screen Y coordinate in pixels; null leaves the vertical position untouched.
    /// <para>获取或设置以像素计的屏幕 Y 坐标；为 null 时保持原垂直位置。</para></summary>
    /// <value>The captured vertical position, or <see langword="null"/> when unavailable.
    /// <para>捕获到的垂直位置；不可用时为 <see langword="null"/>。</para></value>
    [JsonPropertyName("y")]
    public int? Y { get; set; }

    /// <summary>Gets or sets the window state applied on restore; <see cref="WindowState.Minimized"/> is never restored.
    /// <para>获取或设置恢复时应用的窗口状态；<see cref="WindowState.Minimized"/> 不会被恢复。</para></summary>
    /// <value>The captured window state; defaults to <see cref="WindowState.Normal"/>.
    /// <para>捕获到的窗口状态；默认为 <see cref="WindowState.Normal"/>。</para></value>
    [JsonPropertyName("state")]
    [JsonConverter(typeof(JsonStringEnumConverter<WindowState>))]
    public WindowState State { get; set; }

    /// <summary>Reports whether another placement carries the same width, height, position and state.
    /// <para>判断另一个窗口位置是否具有相同的宽度、高度、坐标与状态。</para></summary>
    /// <param name="other">The placement to compare with; <see langword="null"/> never matches.
    /// <para>用于比较的位置；<see langword="null"/> 永不匹配。</para></param>
    /// <returns><see langword="true"/> when every stored value is equal.
    /// <para>所有已存值相等时返回 <see langword="true"/>。</para></returns>
    internal bool Matches(MainWindowPlacement? other) => other is not null
        && Width == other.Width
        && Height == other.Height
        && X == other.X
        && Y == other.Y
        && State == other.State;
}

/// <summary>
/// A network debugging target remembered after a successful pairing for IP-based re-discovery of
/// its secure connect port.
/// <para>记住配对成功的网络调试目标，便于按 IP 地址重新发现其安全连接端口。</para>
/// </summary>
/// <param name="Address">The endpoint address as last observed.
/// <para>最后一次观测到的端点地址。</para></param>
/// <param name="RequiresTls">Whether the endpoint needs the TLS transport recorded at pairing time.
/// <para>该端点是否需要使用配对时记录的 TLS 传输。</para></param>
public sealed record PairedNetworkTarget(string Address, bool RequiresTls);

/// <summary>
/// Supported remote file transfer protocols.
/// <para>支持的远程文件传输协议。</para>
/// </summary>
public enum RemoteProtocol
{
    /// <summary>SSH File Transfer Protocol (Default Port 22).<para>SSH 文件传输协议（默认端口 22）。</para></summary>
    Sftp,

    /// <summary>Secure Copy Protocol (Default Port 22).<para>安全拷贝协议（默认端口 22）。</para></summary>
    Scp,

    /// <summary>File Transfer Protocol (Default Port 21).<para>文件传输协议（默认端口 21）。</para></summary>
    Ftp,

    /// <summary>Web Distributed Authoring and Versioning (Default Port 80/443).<para>基于 Web 的分布式创作与版本控制协议（默认端口 80/443）。</para></summary>
    WebDav
}

/// <summary>
/// Remote connection encryption mode.
/// <para>远程连接加密模式。</para>
/// </summary>
public enum RemoteEncryptionMode
{
    /// <summary>Plaintext without encryption.<para>不加密（明文）。</para></summary>
    None,

    /// <summary>Implicit TLS/SSL.<para>TLS/SSL 隐式加密。</para></summary>
    TlsImplicit,

    /// <summary>Explicit TLS/SSL.<para>TLS/SSL 显式加密。</para></summary>
    TlsExplicit,

    /// <summary>Built-in SSH encryption (for SFTP and SCP).<para>SSH 协议加密（SFTP 与 SCP 内置）。</para></summary>
    Ssh,

    /// <summary>HTTPS (TLS/SSL encryption for WebDAV).<para>HTTPS（WebDAV 的 SSL/TLS 加密）。</para></summary>
    Https
}

/// <summary>
/// Remote connection profile, describing connection parameters for SFTP, SCP, FTP, or WebDAV.
/// <para>远程连接配置档案，描述 SFTP、SCP、FTP 或 WebDAV 的连接参数。</para>
/// </summary>
public sealed class RemoteConnectionProfile
{
    /// <summary>Unique identifier of the connection profile.<para>连接配置的唯一标识。</para></summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>Remote file protocol.<para>远程文件协议。</para></summary>
    [JsonPropertyName("protocol")]
    public RemoteProtocol Protocol { get; set; } = RemoteProtocol.Sftp;

    /// <summary>Encryption mode.<para>加密模式。</para></summary>
    [JsonPropertyName("encryption")]
    public RemoteEncryptionMode Encryption { get; set; } = RemoteEncryptionMode.Ssh;

    /// <summary>Host name or IP address.<para>主机名或 IP 地址。</para></summary>
    [JsonPropertyName("host")]
    public string Host { get; set; } = string.Empty;

    /// <summary>Port number.<para>端口号。</para></summary>
    [JsonPropertyName("port")]
    public int Port { get; set; } = 22;

    /// <summary>Username for authentication.<para>认证用户名。</para></summary>
    [JsonPropertyName("username")]
    public string Username { get; set; } = string.Empty;

    /// <summary>Password for authentication.<para>认证密码。</para></summary>
    [JsonPropertyName("password")]
    public string Password { get; set; } = string.Empty;

    /// <summary>Whether anonymous login is used.<para>是否使用匿名登录。</para></summary>
    [JsonPropertyName("isAnonymous")]
    public bool IsAnonymous { get; set; }

    /// <summary>
    /// Initial remote directory the multi-column browser opens for this profile; empty means the server root.
    /// <para>多列文件浏览器为该档案打开的初始远程目录；为空表示服务器根目录。</para>
    /// </summary>
    [JsonPropertyName("initialPath")]
    public string InitialPath { get; set; } = string.Empty;

    /// <summary>Last connected time in ISO 8601 string format.<para>上次连接时间。</para></summary>
    [JsonPropertyName("lastConnected")]
    public DateTimeOffset? LastConnected { get; set; }

    /// <summary>Clones this profile instance.<para>克隆此配置实例。</para></summary>
    public RemoteConnectionProfile Clone() => new()
    {
        Id = Id,
        Protocol = Protocol,
        Encryption = Encryption,
        Host = Host,
        Port = Port,
        Username = Username,
        Password = Password,
        IsAnonymous = IsAnonymous,
        InitialPath = InitialPath,
        LastConnected = LastConnected
    };
}

/// <summary>
/// JSON serialization context for <see cref="AppSettings"/>, providing source generation support for AOT compatibility.
/// <para><see cref="AppSettings"/> 的 JSON 序列化上下文，为 AOT 兼容提供源生成支持。</para>
/// </summary>
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(Ui.Workspace.WorkspaceSessionSnapshot))]
[JsonSerializable(typeof(ThemeMode))]
[JsonSerializable(typeof(RenderingBackend))]
[JsonSerializable(typeof(RenderingCompositionMode))]
[JsonSerializable(typeof(McpClientServerConfig))]
[JsonSerializable(typeof(McpTransportKind))]
[JsonSerializable(typeof(Logging.LogFileRecord))]
[JsonSerializable(typeof(Dictionary<string, bool>))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(List<DisplayPreference>))]
[JsonSerializable(typeof(List<RemoteConnectionProfile>))]
[JsonSerializable(typeof(RemoteConnectionProfile))]
[JsonSerializable(typeof(RemoteProtocol))]
[JsonSerializable(typeof(RemoteEncryptionMode))]
[JsonSerializable(typeof(Hash.Simd.SimdIsa))]
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    Converters = [typeof(JsonStringEnumConverter<ThemeMode>), typeof(JsonStringEnumConverter<McpTransportKind>), typeof(JsonStringEnumConverter<WindowState>), typeof(JsonStringEnumConverter<RemoteProtocol>), typeof(JsonStringEnumConverter<RemoteEncryptionMode>), typeof(JsonStringEnumConverter<Hash.Simd.SimdIsa>)])]
internal partial class AppSettingsJsonContext : JsonSerializerContext;

/// <summary>
/// Settings persistence service, responsible for serialization, deserialization, and file storage of application settings.
/// <para>设置持久化服务，负责应用程序设置的序列化、反序列化及文件存储。</para>
/// </summary>
public class SettingsPersistenceService
{
    private static readonly Lazy<SettingsPersistenceService> LazyInstance = new(() => new SettingsPersistenceService());
    private static int _containerLookup;

    private readonly string _settingsDirectory;
    private readonly string _settingsFilePath;

    /// <summary>
    /// Gets the singleton instance: the container instance when <see cref="ServiceHub"/> is
    /// initialized, otherwise the lazy default used by tests and by code that runs before the
    /// composition root exists.
    /// <para>获取单例实例：<see cref="ServiceHub"/> 已初始化时返回容器实例，否则返回测试与组合根建立前
    /// 代码使用的惰性默认实例。</para>
    /// </summary>
    /// <value>The lazily created singleton. <para>惰性创建的单例实例。</para></value>
    public static SettingsPersistenceService Instance
    {
        get
        {
            if (Interlocked.CompareExchange(ref _containerLookup, 1, 0) == 0)
            {
                try
                {
                    if (ServiceHub.TryGet<SettingsPersistenceService>() is { } registered)
                    {
                        return registered;
                    }
                }
                finally
                {
                    Volatile.Write(ref _containerLookup, 0);
                }
            }

            return LazyInstance.Value;
        }
    }

    /// <summary>
    /// Gets the lazy default instance without resolving the container, so a registration factory can
    /// return it without re-entering <c>Instance</c> or the service provider.
    /// <para>获取不解析容器的惰性默认实例，使注册工厂返回它时不会重新进入 <c>Instance</c> 或服务提供程序。</para>
    /// </summary>
    /// <value>The shared default instance. <para>共享的默认实例。</para></value>
    internal static SettingsPersistenceService Default => LazyInstance.Value;

    /// <summary>
    /// Gets the full path of the settings file.
    /// <para>获取设置文件的完整路径。</para>
    /// </summary>
    /// <value>The absolute file path used for persistence. <para>用于持久化的绝对文件路径。</para></value>
    public string SettingsFilePath => _settingsFilePath;

    private SettingsPersistenceService()
    {
        _settingsDirectory = AppPaths.Root;
        _settingsFilePath = Path.Combine(_settingsDirectory, "settings.json");
    }

    /// <summary>
    /// Loads application settings from file. Returns default settings if the file does not exist or is corrupted.
    /// <para>从文件加载应用程序设置。若文件不存在或已损坏，则返回默认设置。</para>
    /// </summary>
    /// <returns>
    /// The loaded <see cref="AppSettings"/> instance; returns a default instance on failure.
    /// <para>加载的 <see cref="AppSettings"/> 实例；加载失败时返回默认值实例。</para>
    /// </returns>
    public AppSettings LoadSettings()
    {
        try
        {
            if (!File.Exists(_settingsFilePath))
            {
                return new AppSettings();
            }

            var json = File.ReadAllText(_settingsFilePath);
            var settings = JsonSerializer.Deserialize(json, AppSettingsJsonContext.Default.AppSettings) ?? new AppSettings();

            return settings;
        }
        catch (JsonException)
        {
            return new AppSettings();
        }
        catch (IOException)
        {
            return new AppSettings();
        }
    }

    /// <summary>
    /// Serializes and saves application settings to file.
    /// <para>将应用程序设置序列化并保存到文件。</para>
    /// </summary>
    /// <param name="settings">
    /// The application settings instance to save.
    /// <para>要保存的应用程序设置实例。</para>
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="settings"/> is null.
    /// <para>当 <paramref name="settings"/> 为 null 时抛出。</para>
    /// </exception>
    public void SaveSettings(AppSettings settings)
        => TrySaveSettings(settings, out _);

    internal bool TrySaveSettings(AppSettings settings, out string? error)
    {
        ArgumentNullException.ThrowIfNull(settings);
        error = null;

        try
        {
            if (!Directory.Exists(_settingsDirectory))
            {
                Directory.CreateDirectory(_settingsDirectory);
            }

            var json = JsonSerializer.Serialize(settings, AppSettingsJsonContext.Default.AppSettings);
            var tempPath = TempFileHelper.CreateAdjacentPath(_settingsFilePath);
            try
            {
                File.WriteAllText(tempPath, json);
                File.Move(tempPath, _settingsFilePath, overwrite: true);
            }
            catch
            {
                try { File.Delete(tempPath); } catch { }
                throw;
            }
            return true;
        }
        catch (IOException ex)
        {
            error = ex.Message;
            WeakReferenceMessenger.Default.Send(new SettingsSaveFailedMessage(ex.Message));
        }
        catch (UnauthorizedAccessException ex)
        {
            error = ex.Message;
            WeakReferenceMessenger.Default.Send(new SettingsSaveFailedMessage(ex.Message));
        }
        return false;
    }

    /// <summary>
    /// Updates the recently opened solutions list: merges on top of the latest settings on disk so other
    /// settings are never overwritten.
    /// <para>更新最近打开的解决方案列表：以磁盘上最新设置为基础合并写入，避免覆盖其他设置项。</para>
    /// </summary>
    /// <param name="recentProjects">
    /// The new recent project paths (most recent first).
    /// <para>新的最近打开路径列表（最新在前）。</para>
    /// </param>
    public void UpdateRecentProjects(List<string> recentProjects)
    {
        var settings = LoadSettings();
        settings.RecentProjects = recentProjects ?? [];
        SaveSettings(settings);
    }

    /// <summary>
    /// Persists the main-window size, position and state, merging on top of the latest settings on disk so
    /// other settings are never overwritten.
    /// <para>持久化主窗口尺寸、位置与状态：以磁盘上最新设置为基础合并写入，避免覆盖其他设置项。</para>
    /// </summary>
    /// <param name="placement">The captured placement to store. <para>要保存的捕获窗口位置。</para></param>
    /// <returns><see langword="true"/> when the placement was already stored or the save succeeded;
    /// <see langword="false"/> when the write failed and the error was logged.
    /// <para>位置已存在或保存成功时返回 <see langword="true"/>；写入失败并已记录错误时返回
    /// <see langword="false"/>。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="placement"/> is <see langword="null"/>.
    /// <para><paramref name="placement"/> 为 <see langword="null"/>。</para></exception>
    public bool SaveMainWindowPlacement(MainWindowPlacement placement)
    {
        ArgumentNullException.ThrowIfNull(placement);
        var settings = LoadSettings();
        if (settings.MainWindowPlacement is { } stored && stored.Matches(placement))
        {
            return true;
        }
        settings.MainWindowPlacement = placement;
        return TrySaveSettings(settings, out _);
    }

    /// <summary>
    /// Replaces the expanded flash-page side sections, merging on top of the latest settings on disk so other
    /// settings are never overwritten.
    /// <para>替换烧录页面已展开的侧边分类：以磁盘上最新设置为基础合并写入，避免覆盖其他设置项。</para>
    /// </summary>
    /// <param name="sections">The section identifiers that are expanded; empty collapses every section.
    /// <para>已展开的分类标识；为空时折叠所有分类。</para></param>
    /// <returns><see langword="true"/> when the stored list already matched or the save succeeded;
    /// <see langword="false"/> when the write failed and the error was logged.
    /// <para>已存列表与目标一致或保存成功时返回 <see langword="true"/>；写入失败并已记录错误时返回
    /// <see langword="false"/>。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="sections"/> is <see langword="null"/>.
    /// <para><paramref name="sections"/> 为 <see langword="null"/>。</para></exception>
    public bool SaveExpandedFlashSections(IReadOnlyList<string> sections)
    {
        ArgumentNullException.ThrowIfNull(sections);
        var settings = LoadSettings();
        List<string> normalized = [.. sections
            .Where(section => !string.IsNullOrWhiteSpace(section))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.Ordinal)];
        if (settings.ExpandedFlashSections is { } stored && stored.SequenceEqual(normalized, StringComparer.Ordinal))
        {
            return true;
        }
        settings.ExpandedFlashSections = normalized;
        return TrySaveSettings(settings, out _);
    }

    /// <summary>
    /// Replaces the remembered pairing targets, merging on top of the latest settings on disk so
    /// other settings are never overwritten.
    /// <para>替换记住的配对目标：以磁盘上最新设置为基础合并写入，避免覆盖其他设置项。</para>
    /// </summary>
    /// <param name="targets">The current remembered targets; <c>null</c> clears them.
    /// <para>当前应记住的目标；为 <c>null</c> 时清空。</para></param>
    public void UpdatePairedNetworkTargets(List<PairedNetworkTarget> targets)
    {
        var settings = LoadSettings();
        settings.PairedNetworkTargets = targets ?? [];
        SaveSettings(settings);
    }

    /// <summary>
    /// Replaces the remembered manual HDC network targets, merging on top of the latest settings on disk so
    /// other settings are never overwritten.
    /// <para>替换记住的手动 HDC 网络目标：以磁盘上最新设置为基础合并写入，避免覆盖其他设置项。</para>
    /// </summary>
    /// <param name="targets">The current remembered HDC endpoints; <c>null</c> clears them.
    /// <para>当前应记住的 HDC 端点；为 <c>null</c> 时清空。</para></param>
    public void UpdatePairedHdcNetworkTargets(List<string> targets)
    {
        var settings = LoadSettings();
        settings.PairedHdcNetworkTargets = targets ?? [];
        SaveSettings(settings);
    }

    /// <summary>
    /// Replaces the remembered remote file connection profiles, merging on top of the latest settings on disk.
    /// <para>替换记住的远程文件连接配置记录，以磁盘上最新设置合并保存。</para>
    /// </summary>
    /// <param name="history">The current remembered remote connection profiles; <c>null</c> clears them.
    /// <para>当前应记住的远程连接记录；为 <c>null</c> 时清空。</para></param>
    public void UpdateRemoteConnectionHistory(List<RemoteConnectionProfile> history)
    {
        var settings = LoadSettings();
        settings.RemoteConnectionHistory = history ?? [];
        SaveSettings(settings);
    }

    /// <summary>
    /// Replaces the remembered manual fastboot network targets, merging on top of the latest settings on disk
    /// so other settings are never overwritten.
    /// <para>替换记住的手动 fastboot 网络目标：以磁盘上最新设置为基础合并写入，避免覆盖其他设置项。</para>
    /// </summary>
    /// <param name="targets">The current remembered fastboot endpoints; <c>null</c> clears them.
    /// <para>当前应记住的 fastboot 端点；为 <c>null</c> 时清空。</para></param>
    public void UpdatePairedFastbootNetworkTargets(List<string> targets)
    {
        var settings = LoadSettings();
        settings.PairedFastbootNetworkTargets = targets ?? [];
        SaveSettings(settings);
    }

    /// <summary>
    /// Replaces the remembered manual fastboot-over-UDP network targets, merging on top of the latest settings
    /// on disk so other settings are never overwritten.
    /// <para>替换记住的手动 fastboot-over-UDP 网络目标：以磁盘上最新设置为基础合并写入，避免覆盖其他设置项。</para>
    /// </summary>
    /// <param name="targets">The current remembered fastboot UDP endpoints; <c>null</c> clears them.
    /// <para>当前应记住的 fastboot UDP 端点；为 <c>null</c> 时清空。</para></param>
    public void UpdatePairedFastbootUdpNetworkTargets(List<string> targets)
    {
        var settings = LoadSettings();
        settings.PairedFastbootUdpNetworkTargets = targets ?? [];
        SaveSettings(settings);
    }

    /// <summary>
    /// Updates the default key Id set as the "current signature": merges on top of the latest settings on
    /// disk so other settings are never overwritten.
    /// <para>更新设为"当前签名"的默认密钥 Id：以磁盘上最新设置为基础合并写入，避免覆盖其他设置项。</para>
    /// </summary>
    /// <param name="kind">
    /// The key kind: "Adb" writes <see cref="AdbDefaultKeyId"/>, "Hdc" writes <see cref="HdcDefaultKeyId"/>.
    /// <para>密钥类型，"Adb" 写入 <see cref="AdbDefaultKeyId"/>，"Hdc" 写入 <see cref="HdcDefaultKeyId"/>。</para>
    /// </param>
    /// <param name="keyId">
    /// The default key Id; null is treated as an empty string (fall back to the runtime identity).
    /// <para>默认密钥 Id；null 视为空字符串（恢复使用运行时身份）。</para>
    /// </param>
    /// <returns>
    /// Whether the settings were saved successfully.
    /// <para>是否保存成功。</para>
    /// </returns>
    public bool UpdateDefaultKeyId(string kind, string? keyId)
    {
        var settings = LoadSettings();
        var value = keyId ?? string.Empty;
        switch (kind)
        {
            case "Adb":
                settings.AdbDefaultKeyId = value;
                break;
            case "Hdc":
                settings.HdcDefaultKeyId = value;
                break;
            default:
                return false;
        }
        return TrySaveSettings(settings, out _);
    }

    /// <summary>
    /// Remembers the EDL signature file path, merging it into the latest on-disk settings so other keys stay
    /// untouched; a null or blank path clears the remembered file.
    /// <para>记住 EDL 签名文件路径，并合并进磁盘上最新的设置以保持其它键不变；null 或空白路径表示清除记住的文件。</para>
    /// </summary>
    /// <param name="path">The signature file path, or <see langword="null"/> to clear it.
    /// <para>签名文件路径；为 <see langword="null"/> 时清除。</para></param>
    /// <returns>Whether the settings were saved successfully. <para>是否保存成功。</para></returns>
    public bool UpdateEdlSignaturePath(string? path)
    {
        var settings = LoadSettings();
        settings.EdlSignaturePath = path ?? string.Empty;
        return TrySaveSettings(settings, out _);
    }

    /// <summary>
    /// Resets all settings to default values and saves to file.
    /// <para>重置所有设置为默认值并保存到文件。</para>
    /// </summary>
    /// <returns>
    /// A new <see cref="AppSettings"/> instance with default values.
    /// <para>包含默认值的新 <see cref="AppSettings"/> 实例。</para>
    /// </returns>
    public AppSettings ResetToDefaults()
    {
        var defaults = new AppSettings();
        SaveSettings(defaults);
        return defaults;
    }
}