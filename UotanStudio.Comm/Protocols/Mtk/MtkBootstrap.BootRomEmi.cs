using UotanStudio.Firmware.Formats.Mtk;

namespace UotanStudio.Comm.Protocols.Mtk;

public static partial class MtkBootstrap
{
    /// <summary>Fills missing EMI parameters from the Boot ROM preloader before any download agent is uploaded.
    /// <para>在上传任何下载代理之前从 Boot ROM 预载器补齐缺失的 EMI 参数。</para></summary>
    /// <remarks>
    /// An explicit <see cref="MtkEmiParameters"/> value always wins and performs no device I/O. Only XFlash and
    /// Legacy startups on a session whose observed USB classification is Boot ROM attempt recovery; XML uses its
    /// host file store and never reads the preloader. Recovery runs after the loader entry identity has been
    /// validated and after the preloader watchdog has been disabled when the caller requested it, and before any
    /// download agent byte is sent.
    /// <para>显式 <see cref="MtkEmiParameters"/> 始终优先且不进行任何设备 I/O。只有观测到的 USB 分类为 Boot ROM 的
    /// 会话上的 XFlash 与 Legacy 启动会尝试恢复；XML 使用其主机文件存储，绝不读取预载器。恢复在加载器条目身份已校验、
    /// 且调用方请求的 preloader 看门狗已禁用之后，在发送任何下载代理字节之前执行。</para>
    /// XFlash requires EMI parameters on the Boot ROM path, so a missing MMM header, implausible length or
    /// unsupported EMI payload fails the startup before any download agent byte is sent. A Legacy agent requests DRAM
    /// parameters only when it needs them, so Legacy recovery is best-effort for missing or unusable EMI content: a
    /// preloader without usable EMI, or whose EMI version or length is not accepted by Legacy, leaves the startup
    /// unchanged. A protocol, timeout or cancellation failure during the read still faults the session and aborts the
    /// startup; recovery never continues on a faulted transport.
    /// <para>XFlash 在 Boot ROM 路径上必须提供 EMI 参数，因此缺少 MMM 头部、长度不可信或 EMI 负载不受支持时，
    /// 启动会在发送任何下载代理字节之前失败。Legacy 代理仅在需要时请求 DRAM 参数，因此 Legacy 恢复对“没有可用 EMI
    /// 内容”尽力而为：预载器不含可用 EMI，或其 EMI 版本或长度不被 Legacy 接受时，保持启动配置不变。读取期间的协议、
    /// 超时或取消失败仍会使会话进入 fault 状态并中止启动；恢复绝不在已 fault 的传输上继续。</para>
    /// </remarks>
    /// <param name="session">The initialized session whose observed USB classification is inspected.
    /// <para>已初始化、将检查其已观测 USB 分类的会话。</para></param>
    /// <param name="protocol">The selected download agent family. <para>选定的下载代理家族。</para></param>
    /// <param name="emi">The explicit EMI source, or <see langword="null"/> to attempt Boot ROM recovery.
    /// <para>显式 EMI 来源；为 <see langword="null"/> 时尝试 Boot ROM 恢复。</para></param>
    /// <param name="cancellationToken">The startup cancellation token. <para>启动取消令牌。</para></param>
    /// <returns>The explicit or recovered EMI parameters, or <see langword="null"/> when none applies.
    /// <para>显式或恢复出的 EMI 参数；不适用时为 <see langword="null"/>。</para></returns>
    /// <exception cref="InvalidDataException">An XFlash Boot ROM preloader has no recoverable MMM header, image length or EMI payload; no download agent byte was uploaded. The same data failure on a Legacy startup is treated as no usable EMI.
    /// <para>XFlash 的 Boot ROM 预载器没有可恢复的 MMM 头部、镜像长度或 EMI 负载；未上传任何下载代理字节。Legacy 启动中的同类数据失败按无可用 EMI 处理。</para></exception>
    /// <exception cref="MtkProtocolException">The preloader READ32 exchange was refused or malformed; the session faults and the startup aborts.
    /// <para>预载器 READ32 交换被拒绝或格式错误；会话进入 fault 状态并中止启动。</para></exception>
    /// <exception cref="TimeoutException">A preloader exchange exceeded its deadline; the startup aborts.
    /// <para>预载器交换超出截止时间；启动中止。</para></exception>
    /// <exception cref="OperationCanceledException">The caller cancelled the startup.
    /// <para>调用方取消了启动。</para></exception>
    internal static async Task<MtkEmiParameters?> ResolveBootRomEmiAsync(MtkSession session, MtkDaProtocol protocol,
        MtkEmiParameters? emi, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (emi is not null
            || protocol is not (MtkDaProtocol.XFlash or MtkDaProtocol.Legacy)
            || !MtkBootRomPreloader.IsBootRom(session))
        {
            return emi;
        }

        if (protocol == MtkDaProtocol.XFlash)
        {
            var image = await MtkBootRomPreloader.ReadAsync(session, cancellationToken).ConfigureAwait(false);
            return image.Emi;
        }

        MtkEmiParameters recovered;
        try
        {
            recovered = (await MtkBootRomPreloader.ReadAsync(session, cancellationToken).ConfigureAwait(false)).Emi;
        }
        catch (InvalidDataException)
        {
            return null;
        }

        try
        {
            MtkSession.ValidateLegacyEmi(recovered);
        }
        catch (NotSupportedException)
        {
            return null;
        }

        return recovered;
    }

    /// <summary>Fills missing EMI parameters on a matched startup before any download agent is uploaded.
    /// <para>在上传任何下载代理之前为已匹配的启动配置补齐缺失的 EMI 参数。</para></summary>
    /// <param name="session">The initialized session whose observed USB classification is inspected.
    /// <para>已初始化、将检查其已观测 USB 分类的会话。</para></param>
    /// <param name="protocol">The selected download agent family. <para>选定的下载代理家族。</para></param>
    /// <param name="startup">The matched startup whose missing EMI is filled. <para>待补齐缺失 EMI 的已匹配启动配置。</para></param>
    /// <param name="cancellationToken">The startup cancellation token. <para>启动取消令牌。</para></param>
    /// <returns>The original startup when recovery is not applicable, otherwise a copy carrying the explicit or recovered EMI parameters.
    /// <para>不适用恢复时返回原启动配置，否则返回携带显式或已恢复 EMI 参数的副本。</para></returns>
    /// <exception cref="InvalidDataException">An XFlash Boot ROM preloader has no recoverable MMM header, image length or EMI payload; no download agent byte was uploaded. The same data failure on a Legacy startup is treated as no usable EMI.
    /// <para>XFlash 的 Boot ROM 预载器没有可恢复的 MMM 头部、镜像长度或 EMI 负载；未上传任何下载代理字节。Legacy 启动中的同类数据失败按无可用 EMI 处理。</para></exception>
    /// <exception cref="MtkProtocolException">The preloader READ32 exchange was refused or malformed; the session faults and the startup aborts.
    /// <para>预载器 READ32 交换被拒绝或格式错误；会话进入 fault 状态并中止启动。</para></exception>
    /// <exception cref="TimeoutException">A preloader exchange exceeded its deadline; the startup aborts.
    /// <para>预载器交换超出截止时间；启动中止。</para></exception>
    /// <exception cref="OperationCanceledException">The caller cancelled the startup.
    /// <para>调用方取消了启动。</para></exception>
    internal static async Task<MtkAutoStartup> ResolveBootRomEmiAsync(MtkSession session, MtkDaProtocol protocol,
        MtkAutoStartup startup, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(startup);
        var emi = await ResolveBootRomEmiAsync(session, protocol, startup.EmiParameters, cancellationToken)
            .ConfigureAwait(false);
        return ReferenceEquals(emi, startup.EmiParameters) ? startup : startup with { EmiParameters = emi };
    }
}