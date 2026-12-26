using UotanStudio.Firmware.Formats.Qcn;

namespace UotanStudio.Comm.Protocols.Diag;

/// <summary>
/// Read-only identity and storage capabilities observed on a DIAG endpoint. Every member is <see langword="null"/>
/// when the device gave no usable answer for it, so a caller never mistakes an unread value for an empty one.
/// <para>在 DIAG 端点上观察到的只读身份与存储能力。设备没有给出可用应答时成员均为 <see langword="null"/>，
/// 使调用方不会把未读到的值误当作空值。</para>
/// </summary>
public sealed record DiagDeviceInfo
{
    /// <summary>Extended build identity of the baseband. <para>基带的扩展构建身份。</para></summary>
    public DiagBuildIdentity? Build { get; init; }

    /// <summary>Version response of the baseband. <para>基带的版本应答。</para></summary>
    public DiagVersionInfo? Version { get; init; }

    /// <summary>
    /// Whether a numbered NV item could be read: <see langword="true"/> when one of the probed identity items
    /// answered, <see langword="false"/> when the device answered every probe with a status or an error response
    /// but none was readable, <see langword="null"/> when the device did not answer in time.
    /// <para>是否能读取编号 NV 条目：被探测的身份条目之一给出应答时为 <see langword="true"/>；设备对每个探测都以
    /// 状态码或错误响应作答但无一可读时为 <see langword="false"/>；设备未按时应答时为 <see langword="null"/>。</para>
    /// </summary>
    public bool? NvReadable { get; init; }

    /// <summary>
    /// IMEI decoded from the numbered NV item, validated by its length byte, filler nibble and Luhn check digit;
    /// <see langword="null"/> when the items are inactive on the target or fail validation.
    /// <para>从编号 NV 条目解码出的 IMEI，经长度字节、填充半字节与 Luhn 校验位验证；条目在目标上未激活或
    /// 未通过验证时为 <see langword="null"/>。</para>
    /// </summary>
    public string? Imei { get; init; }

    /// <summary>
    /// MEID decoded from the numbered NV item; <see langword="null"/> when the items are inactive or blank.
    /// <para>从编号 NV 条目解码出的 MEID；条目未激活或为空时为 <see langword="null"/>。</para>
    /// </summary>
    public string? Meid { get; init; }

    /// <summary>
    /// Whether the EFS2 root directory could be listed: <see langword="true"/> when the listing succeeded,
    /// <see langword="false"/> when the device refused it, <see langword="null"/> when it did not answer in time.
    /// <para>是否能列出 EFS2 根目录：列出成功为 <see langword="true"/>；设备拒绝为 <see langword="false"/>；
    /// 未按时应答为 <see langword="null"/>。</para>
    /// </summary>
    public bool? Efs2Accessible { get; init; }
}

/// <summary>
/// The read-only identity half of a DIAG session: the version and build responses and the bounded probes that
/// decide what the device lets the host read.
/// <para>DIAG 会话的只读身份部分：版本与构建应答，以及判定设备允许宿主读取什么的的有界探测。</para>
/// </summary>
public sealed partial class DiagSession
{
    private const int MeidBytes = 7;

    private readonly record struct ProbeResult<T>(T Answer, bool TimedOut);

    /// <summary>
    /// Reads the extended build identity (DIAG_EXT_BUILD_ID_F).
    /// <para>读取扩展构建身份（DIAG_EXT_BUILD_ID_F）。</para>
    /// </summary>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The decoded build identity. <para>解码出的构建身份。</para></returns>
    /// <exception cref="DiagException">The device answered an error response or the deadline expired.
    /// <para>设备返回错误响应或期限已到。</para></exception>
    /// <exception cref="InvalidDataException">The reply is not a build id response.
    /// <para>应答不是 Build ID 应答。</para></exception>
    public async Task<DiagBuildIdentity> ReadBuildIdentityAsync(CancellationToken cancellationToken = default)
    {
        var reply = await ExchangeAsync([DiagConstants.ExtBuildIdRequest], cancellationToken).ConfigureAwait(false);
        return DiagIdentityPacket.DecodeBuildId(reply);
    }

    /// <summary>
    /// Reads the version response (DIAG_VERNO_F).
    /// <para>读取版本应答（DIAG_VERNO_F）。</para>
    /// </summary>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The decoded version information. <para>解码出的版本信息。</para></returns>
    /// <exception cref="DiagException">The device answered an error response or the deadline expired.
    /// <para>设备返回错误响应或期限已到。</para></exception>
    /// <exception cref="InvalidDataException">The reply is not a version response.
    /// <para>应答不是版本应答。</para></exception>
    public async Task<DiagVersionInfo> ReadVersionInfoAsync(CancellationToken cancellationToken = default)
    {
        var reply = await ExchangeAsync([DiagConstants.VersionRequest], cancellationToken).ConfigureAwait(false);
        return DiagIdentityPacket.DecodeVersion(reply);
    }

    /// <summary>
    /// Collects the read-only device information with bounded requests: the build and version responses, a numbered
    /// NV readability probe over the identity items, the IMEI and MEID items, and a listing of the EFS2 root
    /// directory. A probe the device refuses leaves its member <see langword="null"/> and does not fail the others;
    /// once the device stops answering, the remaining probes are skipped so the call returns within one deadline.
    /// Nothing is written to the device.
    /// <para>以有界请求收集只读设备信息：构建与版本应答、针对身份条目的编号 NV 可读性探测、IMEI 与 MEID 条目，
    /// 以及 EFS2 根目录列出。设备拒绝的探测只把对应成员留为 <see langword="null"/>，不影响其它探测；设备停止应答后
    /// 跳过剩余探测，使调用在一个期限之内返回。不向设备写入任何内容。</para>
    /// </summary>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The observed information with <see langword="null"/> for every unread member.
    /// <para>观察到的信息，未读到的成员为 <see langword="null"/>。</para></returns>
    public async Task<DiagDeviceInfo> ReadDeviceInfoAsync(CancellationToken cancellationToken = default)
    {
        var build = await ProbeAsync(ReadBuildIdentityAsync, cancellationToken).ConfigureAwait(false);
        if (build.TimedOut)
        {
            return new DiagDeviceInfo();
        }

        var version = await ProbeAsync(ReadVersionInfoAsync, cancellationToken).ConfigureAwait(false);
        if (version.TimedOut)
        {
            return new DiagDeviceInfo { Build = build.Answer };
        }

        var nv = await ProbeNvReadableAsync(cancellationToken).ConfigureAwait(false);
        if (nv.TimedOut)
        {
            return new DiagDeviceInfo { Build = build.Answer, Version = version.Answer };
        }

        var imei = await ProbeIdentifierAsync([DiagConstants.NvUeImeiItemId, DiagConstants.NvImeiItemId],
            TryDecodeImei, cancellationToken).ConfigureAwait(false);
        if (imei.TimedOut)
        {
            return new DiagDeviceInfo
            {
                Build = build.Answer,
                Version = version.Answer,
                NvReadable = nv.Answer,
            };
        }

        var meid = await ProbeIdentifierAsync([DiagConstants.NvMeidItemId, DiagConstants.NvMeidModemItemId],
            TryDecodeMeid, cancellationToken).ConfigureAwait(false);
        if (meid.TimedOut)
        {
            return new DiagDeviceInfo
            {
                Build = build.Answer,
                Version = version.Answer,
                NvReadable = nv.Answer,
                Imei = imei.Answer,
            };
        }

        bool? efs2Accessible;
        var efs2TimedOut = false;
        try
        {
            await ListEfsDirectoryAsync("/", cancellationToken).ConfigureAwait(false);
            efs2Accessible = true;
        }
        catch (DiagException exception) when (exception.TimedOut)
        {
            efs2Accessible = null;
            efs2TimedOut = true;
        }
        catch (DiagException)
        {
            efs2Accessible = false;
        }

        return new DiagDeviceInfo
        {
            Build = build.Answer,
            Version = version.Answer,
            NvReadable = nv.Answer,
            Imei = imei.Answer,
            Meid = meid.Answer,
            Efs2Accessible = efs2TimedOut ? null : efs2Accessible,
        };
    }

    private async Task<ProbeResult<T?>> ProbeAsync<T>(Func<CancellationToken, Task<T>> probe,
        CancellationToken cancellationToken) where T : class
    {
        try
        {
            return new ProbeResult<T?>(await probe(cancellationToken).ConfigureAwait(false), TimedOut: false);
        }
        catch (DiagException exception)
        {
            return new ProbeResult<T?>(null, exception.TimedOut);
        }
        catch (InvalidDataException)
        {
            return new ProbeResult<T?>(null, TimedOut: false);
        }
    }

    private async Task<ProbeResult<bool?>> ProbeNvReadableAsync(CancellationToken cancellationToken)
    {
        var answered = false;
        foreach (var itemId in DiagConstants.NvReadProbeItemIds)
        {
            try
            {
                await ReadNvItemAsync(itemId, cancellationToken).ConfigureAwait(false);
                return new ProbeResult<bool?>(true, TimedOut: false);
            }
            catch (DiagException exception) when (exception.TimedOut)
            {
                return new ProbeResult<bool?>(null, TimedOut: true);
            }
            catch (DiagException)
            {
                answered = true;
            }
        }

        return new ProbeResult<bool?>(answered ? false : null, TimedOut: false);
    }

    private async Task<ProbeResult<string?>> ProbeIdentifierAsync(ushort[] itemIds,
        TryDecodeIdentifier tryDecode, CancellationToken cancellationToken)
    {
        foreach (var itemId in itemIds)
        {
            try
            {
                var data = (await ReadNvItemAsync(itemId, cancellationToken).ConfigureAwait(false)).Data;
                if (tryDecode(data, out var identifier))
                {
                    return new ProbeResult<string?>(identifier, TimedOut: false);
                }
            }
            catch (DiagException exception) when (exception.TimedOut)
            {
                return new ProbeResult<string?>(null, TimedOut: true);
            }
            catch (DiagException)
            {
            }
        }

        return new ProbeResult<string?>(null, TimedOut: false);
    }

    private static bool TryDecodeImei(ReadOnlySpan<byte> data, out string? imei)
    {
        imei = null;
        if (data.Length < QcnImeiCodec.EncodedLength || (data[1] & 0x0F) != 0x0A)
        {
            return false;
        }

        if (!QcnImeiCodec.TryDecode(data, out var decoded, out var checkDigitValid) || !checkDigitValid ||
            decoded is null || decoded.AsSpan().IndexOfAnyExcept('0') < 0)
        {
            return false;
        }

        imei = decoded;
        return true;
    }

    private static bool TryDecodeMeid(ReadOnlySpan<byte> data, out string? meid)
    {
        meid = QcnItemCodecs.DecodeReversedHex(data, MeidBytes);
        return meid is not null && meid.AsSpan().IndexOfAnyExcept('0') >= 0
            && meid.AsSpan().IndexOfAnyExcept('F') >= 0;
    }

    private delegate bool TryDecodeIdentifier(ReadOnlySpan<byte> data, out string? identifier);
}