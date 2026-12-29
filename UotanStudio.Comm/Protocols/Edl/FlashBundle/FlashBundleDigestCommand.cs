using UotanStudio.Hash.Digests;

namespace UotanStudio.Comm.Protocols.Edl.FlashBundle;

internal sealed record FlashBundleDigestCommand(byte[] Digest, string DigestHex, long ByteCount, int PacketCount,
    string CommandXml)
{
    internal const string MissingSignatureReason =
        "A digest-bound program entry must declare digest_signature and signature_size; nothing was written.";

    internal const string DigestMismatchReason =
        "The declared write digest does not match the bytes this program entry would write; nothing was written.";

    internal const string PacketCapacityReason =
        "The write sequence exceeds the packet digests one signed digest table set can carry; nothing was written.";

    internal const string RangeReason =
        "The digest-bound program range is outside the validated write bounds; nothing was written.";

    internal const string DigestFormatReason =
        "The declared write digest is not 64 hexadecimal characters; nothing was written.";

    internal const string SignatureFormatReason =
        "The declared digest signature does not decode to the declared signature size; nothing was written.";

    /// <summary>
    /// Hashes the exact wire byte sequence of a digest-bound program entry and builds its command document,
    /// reporting a refusal instead of throwing so the caller can record the item and write nothing.
    /// <para>对摘要绑定 program 条目的上线字节序列做哈希并构造其命令文档，报告拒绝而不抛出异常，
    /// 使调用方能够记录该条目且不写入任何内容。</para>
    /// </summary>
    /// <param name="entry">The parsed program entry that declares a write digest.
    /// <para>声明了写入摘要的已解析 program 条目。</para></param>
    /// <param name="source">The source stream positioned at the first byte the program path reads; its position
    /// is restored before returning. <para>定位在编程路径首个读取字节的源流，返回前会恢复其位置。</para></param>
    /// <param name="sectorSize">The sector size the range was planned with.
    /// <para>本范围规划所用的扇区大小。</para></param>
    /// <param name="numSectors">The resolved number of sectors to program.
    /// <para>解析出的待编程扇区数。</para></param>
    /// <param name="startSector">The absolute starting sector. <para>绝对起始扇区。</para></param>
    /// <param name="payloadChunkBytes">The effective write chunk, from
    /// <see cref="EffectiveChunkBytes"/>. <para>实际写入块大小，取自
    /// <see cref="EffectiveChunkBytes"/>。</para></param>
    /// <param name="slot">The slot emitted with the command. <para>随命令输出的槽位。</para></param>
    /// <param name="cancellationToken">Cancellation observed while the source is hashed.
    /// <para>哈希源期间观察到的取消令牌。</para></param>
    /// <returns>A task whose result reports whether the command was built, carrying the prepared command when every
    /// check passed and the refusal reason when one failed.
    /// <para>任务结果指示命令是否构造成功：全部校验通过时携带已准备的命令，校验失败时携带拒绝理由。</para></returns>
    /// <exception cref="OperationCanceledException">The token was cancelled while hashing the source.
    /// <para>哈希源期间令牌被取消。</para></exception>
    internal static async Task<(bool Prepared, FlashBundleDigestCommand? Command, string? Refusal)> TryPrepareAsync(
        RawProgramEntry entry, Stream source, long sectorSize, long numSectors, long startSector,
        long payloadChunkBytes, int? slot, CancellationToken cancellationToken)
    {
        if (entry.DigestSignature is not { Length: > 0 } declaredSignature
            || entry.SignatureSize is < 1 or > int.MaxValue)
        {
            return (false, null, MissingSignatureReason);
        }

        long byteCount;
        try
        {
            byteCount = FirehoseXmlBuilder.ValidateProgramRange(sectorSize, numSectors,
                entry.PhysicalPartitionNumber, startSector, slot);
        }
        catch (ArgumentOutOfRangeException)
        {
            return (false, null, RangeReason);
        }
        catch (OverflowException)
        {
            return (false, null, RangeReason);
        }

        if (payloadChunkBytes <= 0 || payloadChunkBytes > 16777216 || payloadChunkBytes % sectorSize != 0)
        {
            return (false, null, RangeReason);
        }

        var position = source.Position;
        var available = source.Length - position;
        long tailPaddingBytes;
        try
        {
            tailPaddingBytes = FlashProgramLength.ResolveTailPadding(available, numSectors, sectorSize);
        }
        catch (ArgumentOutOfRangeException)
        {
            source.Position = position;
            return (false, null, RangeReason);
        }
        catch (OverflowException)
        {
            source.Position = position;
            return (false, null, RangeReason);
        }

        var chunk = new byte[(int)payloadChunkBytes];
        using var hasher = Sha256.CreateAccumulator();
        var dataBytes = byteCount - tailPaddingBytes;
        long written = 0;
        var packets = 0;
        try
        {
            while (written < byteCount)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var toRead = (int)Math.Min(payloadChunkBytes, byteCount - written);
                var readable = (int)Math.Min(toRead, dataBytes - written);
                if (readable > 0)
                {
                    await source.ReadExactlyAsync(chunk.AsMemory(0, readable), cancellationToken)
                        .ConfigureAwait(false);
                }

                if (readable < toRead)
                {
                    chunk.AsSpan(readable, toRead - readable).Clear();
                }

                hasher.Append(chunk.AsSpan(0, toRead));
                written += toRead;
                packets++;
                if (packets > EdlConstants.MaximumPacketDigestCount)
                {
                    return (false, null, PacketCapacityReason);
                }
            }
        }
        finally
        {
            source.Position = position;
        }

        var digest = hasher.GetHashAndReset();
        var digestHex = Convert.ToHexStringLower(digest);
        if (!string.Equals(digestHex, entry.Digest, StringComparison.OrdinalIgnoreCase))
        {
            return (false, null, DigestMismatchReason);
        }

        try
        {
            return (true, new FlashBundleDigestCommand(digest, digestHex, byteCount, packets,
                FirehoseXmlBuilder.BuildProgramWithDigest(sectorSize, numSectors, entry.Filename,
                    entry.PhysicalPartitionNumber, startSector, digestHex, declaredSignature,
                    (int)entry.SignatureSize, string.IsNullOrEmpty(entry.Label) ? null : entry.Label, slot)), null);
        }
        catch (ArgumentOutOfRangeException)
        {
            return (false, null, DigestFormatReason);
        }
        catch (FormatException)
        {
            return (false, null, SignatureFormatReason);
        }
        catch (OverflowException)
        {
            return (false, null, RangeReason);
        }
    }

    /// <summary>
    /// Derives the write chunk the program path uses from the negotiated payload and the explicit write-chunk
    /// bound, rounded down to a whole sector, so a digest computed here covers the same packet boundaries the
    /// transfer stage produces.
    /// <para>依据协商负载与显式写入块上限推导编程路径使用的写入块，并向下取整到整扇区，使此处计算的
    /// 摘要与传输阶段产生的包边界一致。</para>
    /// </summary>
    /// <param name="configuration">The live Firehose configuration. <para>当前 Firehose 配置。</para></param>
    /// <returns>The effective chunk in bytes. <para>实际写入块大小（字节）。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException">The configuration carries no usable sector size.
    /// <para>配置未提供可用的扇区大小。</para></exception>
    internal static long EffectiveChunkBytes(FirehoseConfiguration configuration)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(configuration.SectorSize);
        var bounded = Math.Min(configuration.MaxPayloadSizeToTarget, configuration.MaxProgramChunkBytes);
        if (bounded < configuration.SectorSize)
        {
            throw new ArgumentOutOfRangeException(nameof(configuration),
                "The effective write chunk is smaller than one sector.");
        }

        return checked(bounded - (bounded % configuration.SectorSize));
    }
}