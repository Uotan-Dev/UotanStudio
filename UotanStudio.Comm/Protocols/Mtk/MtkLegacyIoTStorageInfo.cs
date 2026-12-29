namespace UotanStudio.Comm.Protocols.Mtk;

/// <summary>Validated NOR storage reported by an IoT download agent.
/// <para>物联网下载代理报告且已校验的 NOR 存储信息。</para></summary>
/// <param name="HardwareCode">Boot hardware code. <para>启动硬件码。</para></param>
/// <param name="CapacityBytes">Addressable NOR capacity in bytes. <para>NOR 可寻址字节容量。</para></param>
/// <param name="FlashId">Reported NOR flash identifier. <para>上报的 NOR 闪存标识。</para></param>
public sealed record MtkLegacyIoTStorageInfo(ushort HardwareCode, long CapacityBytes, ushort FlashId)
{
    /// <summary>Physical NOR base reported by the chip-database variant; not an offset to add to commands.
    /// <para>芯片库变体上报的 NOR 物理基址，不叠加到命令偏移。</para></summary>
    public uint? BaseAddress { get; init; }
}

internal sealed record MtkIoTStage(uint LoadAddress, uint SignatureLength, ReadOnlyMemory<byte> Data);

public sealed partial class MtkSession
{
    /// <summary>Gets the validated IoT NOR inventory, if available.
    /// <para>获取已校验的物联网 NOR 存储信息（若有）。</para></summary>
    public MtkLegacyIoTStorageInfo? LegacyIoTStorage { get; private set; }

    /// <summary>Digest of the loader used for this live IoT session.
    /// <para>当前物联网会话使用的加载器摘要。</para></summary>
    public string? LegacyIoTLoaderSha256 { get; internal set; }
}