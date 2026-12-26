using System.Net.Sockets;

namespace UotanStudio.Mirroring;

/// <summary>
/// Classifies one HDC mirror startup failure into the three groups the mirror UI reports: the target is not ready
/// yet and may be retried, the device does not meet the UI Test/ABI requirements, or the session started but the
/// video stream failed. Callers prefix their own bilingual detail with the group text so a cold-start race and a
/// capability gap never read the same in the log.
/// <para>把一次 HDC 投屏启动失败分成投屏界面报告的三种：目标尚未就绪（可重试）、设备不满足 UI Test/ABI 要求、
/// 会话已启动但视频流失败。调用方在自己的中英双语细节前拼接分组文案，使冷启动竞态与能力缺口在日志中不再显示为
/// 同一句话。</para>
/// </summary>
internal static class OhscrcpyFailure
{
    /// <summary>Markers in a capture-extension log that prove the device could not load the pushed library.
    /// <para>采集扩展日志中能够证明设备无法加载推送库的标记。</para></summary>
    private static readonly string[] AbiMarkers =
    [
        "dlopen",
        "cannot locate symbol",
        "undefined symbol",
        "relocation",
        "libgrpc",
        "libprotobuf",
        "unsupported abi",
        "cannot find library",
    ];

    /// <summary>Upper bound of device log text quoted in a failure message.
    /// <para>失败消息中引用的设备日志文本上限。</para></summary>
    private const int MaximumSnippetLength = 600;

    /// <summary>
    /// Reports whether an error came from a connection that is not ready yet, which makes the surrounding step
    /// worth retrying; capability rejections are excluded even though they are raised as <see cref="IOException"/>.
    /// <para>判断错误是否来自尚未就绪的连接，从而使所在步骤值得重试；能力拒绝虽然同样以 <see cref="IOException"/>
    /// 抛出，但会被排除。</para>
    /// </summary>
    /// <param name="error">Any error from a forward, a socket open or an HTTP/2 request.
    /// <para>来自转发、套接字打开或 HTTP/2 请求的错误。</para></param>
    /// <returns><see langword="true"/> when the operation may be retried after a delay.
    /// <para>延迟后可以重试该操作时为 <see langword="true"/>。</para></returns>
    internal static bool IsConnectionFailure(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        if (IsCapabilityFailure(error))
        {
            return false;
        }

        if (IsHdcSessionLost(error))
        {
            return true;
        }

        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            if (current is SocketException or HttpRequestException or TimeoutException or EndOfStreamException)
            {
                return true;
            }

            if (current is IOException &&
                (Contains(current.Message, "connection reset")
                    || Contains(current.Message, "forcibly closed")
                    || Contains(current.Message, "prematurely")
                    || Contains(current.Message, "did not accept the connection")
                    || Contains(current.Message, "An error occurred while sending the request")
                    || Contains(current.Message, "HTTP/2")
                    || Contains(current.Message, "connection was closed")))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Reports whether the HDC session itself has faulted and can no longer open channels. A body read timeout or
    /// a transport break faults the shared message loop, after which every HDC operation reports
    /// <c>Connection not established</c> with the original fault preserved as its inner exception.
    /// <para>判断 HDC 会话本身是否已故障、无法再打开通道。报文体读取超时或传输中断会使共享消息循环故障，
    /// 此后每次 HDC 操作都会报告 <c>Connection not established</c>，并把原始故障保留为内部异常。</para>
    /// </summary>
    /// <param name="error">Any error raised by an HDC command, transfer or forward.
    /// <para>来自 HDC 命令、文件传输或转发的错误。</para></param>
    /// <returns><see langword="true"/> when the HDC session is dead and retrying on the same session cannot help.
    /// <para>当 HDC 会话已死亡、在同一会话上重试无济于事时为 <see langword="true"/>。</para></returns>
    internal static bool IsHdcSessionLost(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            if (current is InvalidOperationException && Contains(current.Message, "Connection not established"))
            {
                return true;
            }

            if (current is IOException &&
                (Contains(current.Message, "HDC frame body timed out")
                    || Contains(current.Message, "HDC frame truncated by timeout")
                    || Contains(current.Message, "HDC idle read timeout")
                    || Contains(current.Message, "HDC USB session reset by peer")
                    || Contains(current.Message, "HDC USB session did not become idle")
                    || Contains(current.Message, "Incomplete HDC transport write")
                    || Contains(current.Message, "HDC write deadline exceeded")))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns the deepest HDC diagnostic in an exception chain so a lost-session message keeps the real cause
    /// instead of only <c>Connection not established</c>.
    /// <para>返回异常链中最深层的 HDC 诊断，使会话丢失消息保留真正原因，而不只是
    /// <c>Connection not established</c>。</para>
    /// </summary>
    /// <param name="error">The error raised by the lost session. <para>丢失会话抛出的错误。</para></param>
    /// <returns>The HDC diagnostic text, or the outermost message when no specific diagnostic exists.
    /// <para>HDC 诊断文本；没有特定诊断时返回最外层消息。</para></returns>
    internal static string DescribeHdcCause(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        Exception? cause = null;
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            if (IsHdcSessionLost(current) || current is SocketException or TimeoutException or IOException)
            {
                cause = current;
            }
        }

        return Snippet((cause ?? error).Message);
    }

    /// <summary>
    /// Reports whether an error is a capability rejection rather than a transient connection problem.
    /// <para>判断错误是否为能力拒绝，而不是瞬态连接问题。</para>
    /// </summary>
    /// <param name="error">Any error raised while opening the device gRPC endpoint.
    /// <para>打开设备 gRPC 端点时抛出的错误。</para></param>
    /// <returns><see langword="true"/> for an unimplemented call or a non-gRPC peer, which retrying cannot fix.
    /// <para>调用未实现或对端不是 gRPC 时为 <see langword="true"/>；重试无法修复。</para></returns>
    internal static bool IsCapabilityFailure(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            if (current is NotSupportedException)
            {
                return true;
            }

            if (MentionsUnimplementedStatus(current.Message) || Contains(current.Message, "UNIMPLEMENTED"))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Reports whether a device log excerpt proves that the pushed capture library could not be loaded, which is a
    /// capability gap rather than a startup race.
    /// <para>判断一段设备日志是否证明推送的采集库无法加载，从而属于能力缺口而不是启动竞态。</para>
    /// </summary>
    /// <param name="deviceLog">Capture-extension log text; <see langword="null"/> is treated as empty.
    /// <para>采集扩展日志文本；<see langword="null"/> 按空串处理。</para></param>
    /// <returns><see langword="true"/> when the log carries a dynamic-loader or ABI marker.
    /// <para>日志中带有动态加载或 ABI 标记时为 <see langword="true"/>。</para></returns>
    internal static bool LooksLikeAbiIncompatibility(string? deviceLog)
    {
        if (string.IsNullOrWhiteSpace(deviceLog))
        {
            return false;
        }

        foreach (var marker in AbiMarkers)
        {
            if (Contains(deviceLog, marker))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Wraps a video-request failure into the user-facing group message, quoting the capture-extension log so a
    /// loader/ABI failure is reported as unsupported instead of being retried forever.
    /// <para>把视频请求失败包装成面向用户的分组消息，并引用采集扩展日志，使加载器/ABI 失败被报告为不支持而不是被
    /// 无限重试。</para>
    /// </summary>
    /// <param name="error">The failure raised while opening or reading the video stream.
    /// <para>打开或读取视频流时抛出的失败。</para></param>
    /// <param name="deviceLog">Capture-extension log text, or <see langword="null"/> when unavailable.
    /// <para>采集扩展日志文本；不可用时为 <see langword="null"/>。</para></param>
    /// <returns>An unsupported-target exception for a loader/ABI failure, otherwise an IO exception that asks for a
    /// retry. <para>加载器/ABI 失败时返回不支持目标的异常，否则返回要求重试的 IO 异常。</para></returns>
    internal static Exception WrapVideoFailure(Exception error, string? deviceLog)
    {
        ArgumentNullException.ThrowIfNull(error);
        var log = Snippet(deviceLog);
        if (LooksLikeAbiIncompatibility(deviceLog))
        {
            return new NotSupportedException(
                $"推送到设备的采集库无法被该设备的 UI Test 运行时加载：{error.Message}。请把 ohos/device 下的采集库换成"
                + "与该系统版本匹配的版本，或改用受支持的设备投屏。采集日志：" + log,
                error);
        }

        return new IOException(
            $"视频 gRPC 端点没有响应：{error.Message}。采集扩展可能刚刚启动，请再次开始投屏。采集日志：" + log,
            error);
    }

    /// <summary>
    /// Classifies a start in which no pushed capture library stayed running, choosing between a retryable startup
    /// race and a capability gap. A device that keeps the UI Test control daemon but never lists an extension
    /// process, and never writes a capture-extension log, did not refuse the start for a lock or standby reason:
    /// the pushed runtime could not run at all under the device's UI Test version, so retrying the whole start
    /// cannot help. <para>对「没有任何推送采集库保持运行」的启动结果分类：区分可重试的启动竞态与能力缺口。设备保持
    /// UI Test 控制守护进程、却始终不出现扩展进程且不写采集日志时，拒绝的原因不是锁屏或待机，而是推送的运行时在该
    /// 设备的 UI Test 版本下根本无法运行；此时重试整个启动无济于事。</para>
    /// </summary>
    /// <param name="device">Probed device capabilities. <para>已探测的设备能力。</para></param>
    /// <param name="candidateCount">Number of bundled libraries that were pushed and started.
    /// <para>已推送并尝试启动的随包采集库数量。</para></param>
    /// <param name="newestLibrary">File name of the newest candidate, or <see langword="null"/> when unknown.
    /// <para>最新候选的文件名；未知时为 <see langword="null"/>。</para></param>
    /// <param name="deviceLog">Last capture-extension log text; empty when the device never produced one.
    /// <para>最后的采集扩展日志文本；设备从未产生日志时为空串。</para></param>
    /// <param name="inner">Last transport error, when one exists. <para>最后的传输错误（如果有）。</para></param>
    /// <returns>An unsupported-target exception when every candidate was rejected without any device log,
    /// otherwise an IO exception that asks for a retry.</returns>
    /// <para>所有候选都在没有任何设备日志的情况下被拒绝时返回不支持目标的异常，否则返回要求重试的 IO 异常。</para>
    internal static Exception WrapRejectedCandidates(UiTestDeviceInfo device, int candidateCount,
        string? newestLibrary, string? deviceLog, Exception? inner)
    {
        ArgumentNullException.ThrowIfNull(device);
        var log = Snippet(deviceLog);
        if (!string.IsNullOrWhiteSpace(deviceLog))
        {
            return new IOException(
                $"没有任何推送的采集库在设备上保持运行（UI Test {device.UiTestVersion}，已尝试 {candidateCount} 个候选）。"
                + $"请解锁设备后重新开始投屏。最后的设备日志：{log}。",
                inner);
        }

        return new NotSupportedException(
            $"没有任何推送的采集库能在 UI Test {device.UiTestVersion}（{device.Architecture}）下启动，且设备对已尝试的 "
            + $"{candidateCount} 个候选都没有产生采集日志；随包的最新库为 {newestLibrary ?? "(未知)"}。随包的 ohos/device "
            + "运行时只面向较早的 UI Test 版本，重试启动无法修复。请更新设备工具链随带的设备运行时"
            + "（提取步骤见 Assets/ohos/README.md），或改用随包运行时支持的 UI Test 版本的设备投屏。",
            inner);
    }

    /// <summary>
    /// Bounds one log excerpt for a failure message and renders an empty excerpt as <c>(empty)</c>.
    /// <para>为失败消息裁剪日志片段，并把握空片段渲染为 <c>(empty)</c>。</para>
    /// </summary>
    /// <param name="text">Excerpt source, possibly <see langword="null"/>.
    /// <para>片段来源，可能为 <see langword="null"/>。</para></param>
    /// <returns>The single-line excerpt. <para>单行片段。</para></returns>
    internal static string Snippet(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "(empty)";
        }

        var singleLine = text.ReplaceLineEndings(" ").Trim();
        return singleLine.Length <= MaximumSnippetLength
            ? singleLine
            : singleLine[..MaximumSnippetLength] + "…";
    }

    /// <summary>
    /// Reports whether an HTTP status means the device does not implement the requested gRPC call, which is a
    /// capability gap rather than a transient failure.
    /// <para>判断某个 HTTP 状态是否表示设备没有实现所请求的 gRPC 调用，从而属于能力缺口而不是瞬态失败。</para>
    /// </summary>
    /// <param name="statusCode">HTTP status returned by the loopback gRPC endpoint.
    /// <para>回环 gRPC 端点返回的 HTTP 状态。</para></param>
    /// <returns><see langword="true"/> for 404, 405 and 501.
    /// <para>对 404、405 与 501 返回 <see langword="true"/>。</para></returns>
    internal static bool IsUnimplementedStatus(int statusCode) => statusCode is 404 or 405 or 501;

    private static bool MentionsUnimplementedStatus(string text) =>
        Contains(text, "HTTP 404") || Contains(text, "HTTP 405") || Contains(text, "HTTP 501");

    private static bool Contains(string text, string value) =>
        text.Contains(value, StringComparison.OrdinalIgnoreCase);
}