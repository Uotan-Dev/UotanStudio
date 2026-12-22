using System.Buffers.Binary;
using System.Text;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Protocols.Bootrom;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Comm.Protocols.Edl.FlashBundle;
using UotanStudio.Firmware.Formats.Apk;
using UotanStudio.Firmware.Formats.Sparse;
using UotanStudio.Paths;

namespace UotanStudio.Comm.Devices.Operations;

/// <summary>
/// Stage one <see cref="FlashServiceOperations"/> call reports, named for the step the operation is about to run so a
/// caller renders its own text instead of receiving text from Comm.
/// <para>一次 <see cref="FlashServiceOperations"/> 调用上报的阶段，按操作即将执行的步骤命名，使调用方渲染自己的文本，
/// 而不是从 Comm 收到文本。</para>
/// </summary>
public enum FlashServiceStage
{
    /// <summary>The device was asked to restart into recovery sideload.
    /// <para>已要求设备重启进入 recovery sideload。</para></summary>
    SideloadReboot = 0,

    /// <summary>The package is streaming to the sideload node.
    /// <para>安装包正在流式推送到 sideload 节点。</para></summary>
    SideloadProgress = 1,

    /// <summary>The sideload package reached the device.
    /// <para>侧载包已送达设备。</para></summary>
    SideloadDone = 2,

    /// <summary>The image is being pushed to the device's temporary directory.
    /// <para>镜像正在推送到设备的临时目录。</para></summary>
    AdbPush = 3,

    /// <summary>The install or update command is about to run; the record carries its command line.
    /// <para>安装或更新命令即将执行；记录携带其命令行。</para></summary>
    AdbCommand = 4,

    /// <summary>The EDL single-partition program is starting.
    /// <para>EDL 单分区编程即将开始。</para></summary>
    EdlPartitionStart = 5,

    /// <summary>The EDL entry is about to be sent to the programmer.
    /// <para>EDL 条目即将发送给 programmer。</para></summary>
    EdlProgramStart = 6,

    /// <summary>The programmed range is being read back and compared.
    /// <para>正在回读已编程范围并进行比对。</para></summary>
    EdlVerify = 7,

    /// <summary>The read-back disagreed with the source image.
    /// <para>回读结果与源镜像不一致。</para></summary>
    EdlVerifyMismatch = 8,

    /// <summary>The EDL entry finished.
    /// <para>EDL 条目已结束。</para></summary>
    EdlPartitionDone = 9,

    /// <summary>The wrapped parameter image is about to be written to the parameter window.
    /// <para>封装后的 parameter 镜像即将写入 parameter 窗口。</para></summary>
    RkdlParameterWrite = 10,

    /// <summary>The parameter window was written.
    /// <para>parameter 窗口已写入。</para></summary>
    RkdlParameterWritten = 11,

    /// <summary>An image is streaming to a Rockchip partition address.
    /// <para>镜像正在流式写入 Rockchip 分区地址。</para></summary>
    RkdlPartitionProgress = 12,

    /// <summary>The addressed storage medium is about to change.
    /// <para>寻址的存储介质即将切换。</para></summary>
    RkdlStorageSwitch = 13,

    /// <summary>The blocks covering a forced-address write are being erased; the record carries the first block and the
    /// block count. <para>覆盖按地址写入的块正在擦除；记录携带首个块与块数量。</para></summary>
    RkdlErase = 14,

    /// <summary>The erase reported bad blocks. <para>擦除报告了坏块。</para></summary>
    RkdlBadBlocks = 15,

    /// <summary>An image is streaming to a forced Rockchip block address.
    /// <para>镜像正在流式写入 Rockchip 强制块地址。</para></summary>
    RkdlLbaProgress = 16,
}

/// <summary>
/// One progress entry a <see cref="FlashServiceOperations"/> call reports: the stage that just started, the partition
/// or phase label it belongs to, the completion percent and the numbers the stage carries. The record is reported in
/// order on the reporting thread and never carries localizable text.
/// <para>一次 <see cref="FlashServiceOperations"/> 调用上报的一条进度：刚开始的阶段、所属分区或阶段标签、完成百分比以及
/// 该阶段携带的数值。记录在触发上报的线程上按序上报，且绝不携带可本地化的文本。</para>
/// </summary>
/// <param name="Stage">The stage that just started. <para>刚开始的阶段。</para></param>
/// <param name="Partition">Partition or phase label the entry describes, or <see langword="null"/> when the stage is not
/// partition-specific. <para>该条进度描述的分区或阶段标签；阶段不针对分区时为 <see langword="null"/>。</para></param>
/// <param name="Percent">Completion percent from 0 through 100. <para>0 到 100 的完成百分比。</para></param>
/// <param name="Completed">Stage-specific completed quantity: transferred bytes for
/// <see cref="FlashServiceStage.SideloadProgress"/>, <see cref="FlashServiceStage.RkdlPartitionProgress"/> and
/// <see cref="FlashServiceStage.RkdlLbaProgress"/>, the erased block count for <see cref="FlashServiceStage.RkdlErase"/>
/// and the bad block count for <see cref="FlashServiceStage.RkdlBadBlocks"/>; zero otherwise.
/// <para>阶段相关的已完成数量：<see cref="FlashServiceStage.SideloadProgress"/>、
/// <see cref="FlashServiceStage.RkdlPartitionProgress"/> 与 <see cref="FlashServiceStage.RkdlLbaProgress"/> 为已传输
/// 字节数，<see cref="FlashServiceStage.RkdlErase"/> 为擦除的块数，<see cref="FlashServiceStage.RkdlBadBlocks"/> 为坏块
/// 数；其余阶段为零。</para></param>
/// <param name="Total">Stage-specific total quantity: the byte count a transfer or block count refers to, or the first
/// erased block for <see cref="FlashServiceStage.RkdlErase"/>; zero when the stage has no total.
/// <para>阶段相关的总量：传输或块计数对应的总字节数，<see cref="FlashServiceStage.RkdlErase"/> 则为首个擦除块；该阶段没有
/// 总量时为零。</para></param>
/// <param name="Detail">Stage-specific text the caller renders, currently the command line of
/// <see cref="FlashServiceStage.AdbCommand"/>; <see langword="null"/> otherwise.
/// <para>由调用方渲染的阶段相关文本，目前为 <see cref="FlashServiceStage.AdbCommand"/> 的命令行；其余阶段为
/// <see langword="null"/>。</para></param>
public readonly record struct FlashServiceProgress(
    FlashServiceStage Stage,
    string? Partition,
    int Percent,
    long Completed = 0,
    long Total = 0,
    string? Detail = null);

/// <summary>
/// The outcome of a read-back comparison: whether one was requested, passed, was skipped for lack of a basis, or did
/// not agree with the source image. <para>回读比对的结果：是否请求比对、是否通过、是否因缺少明确基准而跳过，或与源镜像
/// 不一致。</para>
/// </summary>
public enum FlashReadBackStatus
{
    /// <summary>No read-back was requested. <para>未请求回读。</para></summary>
    NotRequested = 0,

    /// <summary>The comparison had no well-defined basis and was skipped with a stated reason.
    /// <para>比对缺少明确基准，已跳过并给出原因。</para></summary>
    Skipped = 1,

    /// <summary>Every compared byte matched. <para>所有参与比对的字节都一致。</para></summary>
    Passed = 2,

    /// <summary>The device data differed from the source image. <para>设备数据与源镜像不一致。</para></summary>
    Mismatched = 3,

    /// <summary>The comparison could not complete; the diagnostic carries the failure the read or comparison raised.
    /// <para>比对无法完成；诊断携带读取或比对抛出的失败。</para></summary>
    Failed = 4,
}

/// <summary>
/// The result of one read-back comparison: its status and, when the comparison could not complete, the diagnostic text
/// in English. <para>一次回读比对的结果：状态，以及比对无法完成时的英文诊断文本。</para>
/// </summary>
/// <param name="Status">Outcome of the comparison. <para>比对结果。</para></param>
/// <param name="Diagnostic">English failure text when <paramref name="Status"/> is
/// <see cref="FlashReadBackStatus.Failed"/>; <see langword="null"/> otherwise.
/// <para><paramref name="Status"/> 为 <see cref="FlashReadBackStatus.Failed"/> 时的英文失败文本；其余情况为
/// <see langword="null"/>。</para></param>
public sealed record FlashReadBackOutcome(FlashReadBackStatus Status, string? Diagnostic);

/// <summary>
/// What one EDL manifest-entry program left behind: whether the image was truncated by the declared sector count and
/// how a requested read-back ended. <para>一次 EDL 清单条目编程留下的结果：镜像是否被声明的扇区数截断，以及所请求的回读
/// 如何结束。</para>
/// </summary>
/// <param name="TruncatedByDeclaration">Whether the entry declared fewer sectors than the image holds, so only the
/// declared range was programmed. <para>条目声明的扇区数少于镜像实际容量，因此只编程了声明范围内的数据。</para></param>
/// <param name="ReadBack">How the requested read-back ended. <para>所请求的回读如何结束。</para></param>
/// <param name="SkipReason">English reason the read-back was skipped when <paramref name="ReadBack"/> is
/// <see cref="FlashReadBackStatus.Skipped"/>; <see langword="null"/> otherwise.
/// <para><paramref name="ReadBack"/> 为 <see cref="FlashReadBackStatus.Skipped"/> 时跳过回读的英文原因；其余情况为
/// <see langword="null"/>。</para></param>
/// <param name="Diagnostic">English failure text when <paramref name="ReadBack"/> is
/// <see cref="FlashReadBackStatus.Failed"/>; <see langword="null"/> otherwise.
/// <para><paramref name="ReadBack"/> 为 <see cref="FlashReadBackStatus.Failed"/> 时的英文失败文本；其余情况为
/// <see langword="null"/>。</para></param>
public sealed record EdlPartitionProgramOutcome(bool TruncatedByDeclaration, FlashReadBackStatus ReadBack,
    string? SkipReason, string? Diagnostic);

/// <summary>
/// Why a flash service operation refused to continue, so the caller raises the failure with its own localized text.
/// <para>烧录服务操作拒绝继续的原因，使调用方用自己的本地化文本抛出失败。</para>
/// </summary>
public enum FlashServiceFailure
{
    /// <summary>The manifest entry names no image file. <para>清单条目未指明镜像文件。</para></summary>
    EntryNamesNoImage = 0,

    /// <summary>The image the entry references does not exist. <para>条目引用的镜像不存在。</para></summary>
    ImageMissing = 1,

    /// <summary>The programmer reported no usable sector size. <para>programmer 未报出可用扇区大小。</para></summary>
    SectorSizeRequired = 2,

    /// <summary>The entry's declared sector size differs from the programmer's. <para>条目声明的扇区大小与 programmer 不符。</para></summary>
    SectorSizeMismatch = 3,

    /// <summary>A sparse image was given a non-zero file sector offset. <para>稀疏镜像给出了非零的文件扇区偏移。</para></summary>
    SparseOffset = 4,

    /// <summary>The entry's file sector offset falls outside the image. <para>条目的文件扇区偏移落在镜像之外。</para></summary>
    SourceOffset = 5,

    /// <summary>The entry resolves to an empty range. <para>条目解析出的范围为空。</para></summary>
    EmptyImage = 6,

    /// <summary>The device's sector size differs from the programmer's. <para>设备的扇区大小与 programmer 不符。</para></summary>
    DeviceSectorSize = 7,

    /// <summary>The target rejected a sparse program. <para>目标拒绝了稀疏编程。</para></summary>
    SparseProgramRejected = 8,

    /// <summary>The target rejected a program. <para>目标拒绝了编程。</para></summary>
    ProgramRejected = 9,

    /// <summary>The session exposes no Firehose protocol instance. <para>会话未提供 Firehose 协议实例。</para></summary>
    NoFirehose = 10,

    /// <summary>The device did not come back in sideload mode. <para>设备未以 sideload 模式重新出现。</para></summary>
    SideloadReconnect = 11,

    /// <summary>The device rejected the install or update command. <para>设备拒绝了安装或更新命令。</para></summary>
    DeviceCommandRejected = 12,

    /// <summary>The device is proven to be in mask ROM, where no write is possible.
    /// <para>设备被证实处于 mask ROM，无法执行任何写入。</para></summary>
    Maskrom = 13,

    /// <summary>The device switched to a different storage medium than the one requested.
    /// <para>设备切换到的存储介质不是所请求的那一个。</para></summary>
    StorageSwitch = 14,
}

/// <summary>
/// Raised when a flash service operation refuses to continue: the failure names what the caller must report and the
/// diagnostic carries the English evidence, never localized text.
/// <para>烧录服务操作拒绝继续时抛出的异常：失败原因指明调用方必须上报的内容，诊断携带英文证据，绝不携带本地化文本。</para>
/// </summary>
public sealed class FlashServiceOperationException : InvalidOperationException
{
    /// <summary>Initializes the failure with what was refused and the evidence behind it.
    /// <para>用被拒绝的动作与其证据初始化该失败。</para>
    /// </summary>
    /// <param name="failure">What the operation refused to do. <para>操作拒绝执行的内容。</para></param>
    /// <param name="diagnostic">English evidence, such as the rejected response or the observed storage mask;
    /// <see langword="null"/> when the failure needs none.
    /// <para>英文证据，例如被拒绝的响应或观测到的存储掩码；失败不需要证据时为 <see langword="null"/>。</para></param>
    /// <param name="code">Optional numeric detail the caller renders, such as the exit code of a rejected device
    /// command; zero when the failure carries none.
    /// <para>由调用方渲染的可选数值细节，例如被拒绝的设备命令退出码；失败没有时为零。</para></param>
    public FlashServiceOperationException(FlashServiceFailure failure, string? diagnostic = null, long code = 0)
        : base(BuildMessage(failure, diagnostic))
    {
        Failure = failure;
        Diagnostic = diagnostic;
        Code = code;
    }

    /// <summary>Gets what the operation refused to do. <para>获取操作拒绝执行的内容。</para></summary>
    /// <value>The failure kind the caller maps onto its own localized text.
    /// <para>调用方映射到自己本地化文本的失败种类。</para></value>
    public FlashServiceFailure Failure { get; }

    /// <summary>Gets the English evidence behind the refusal, or <see langword="null"/> when the failure needs none.
    /// <para>获取拒绝背后的英文证据；失败不需要证据时为 <see langword="null"/>。</para></summary>
    /// <value>The rejected response, the observed storage mask, the image path or the device's standard error.
    /// <para>被拒绝的响应、观测到的存储掩码、镜像路径或设备的标准错误。</para></value>
    public string? Diagnostic { get; }

    /// <summary>Gets the numeric detail the caller renders, or zero when the failure carries none.
    /// <para>获取由调用方渲染的数值细节；失败没有时为零。</para></summary>
    /// <value>The exit code of a rejected device command, otherwise zero.
    /// <para>被拒绝的设备命令退出码，其余情况为零。</para></value>
    public long Code { get; }

    /// <summary>Renders the English message from the refused action and its evidence.
    /// <para>按被拒绝的动作与其证据渲染英文消息。</para>
    /// </summary>
    /// <param name="failure">What the operation refused to do. <para>操作拒绝执行的内容。</para></param>
    /// <param name="diagnostic">English evidence, possibly <see langword="null"/>.
    /// <para>英文证据，可为 <see langword="null"/>。</para></param>
    /// <returns>The message stored on the exception. <para>保存在异常上的消息。</para></returns>
    private static string BuildMessage(FlashServiceFailure failure, string? diagnostic)
    {
        var message = failure switch
        {
            FlashServiceFailure.EntryNamesNoImage => "The manifest entry names no image file",
            FlashServiceFailure.ImageMissing => "The image the manifest entry references is missing",
            FlashServiceFailure.SectorSizeRequired => "The programmer reported no usable sector size",
            FlashServiceFailure.SectorSizeMismatch => "The entry sector size differs from the programmer sector size",
            FlashServiceFailure.SparseOffset => "A sparse image cannot program from a non-zero file sector offset",
            FlashServiceFailure.SourceOffset => "The file sector offset falls outside the image",
            FlashServiceFailure.EmptyImage => "The entry resolves to an empty range",
            FlashServiceFailure.DeviceSectorSize => "The device sector size differs from the programmer sector size",
            FlashServiceFailure.SparseProgramRejected => "The target rejected the sparse program",
            FlashServiceFailure.ProgramRejected => "The target rejected the program",
            FlashServiceFailure.NoFirehose => "The EDL session exposes no Firehose protocol instance",
            FlashServiceFailure.SideloadReconnect => "The device did not come back in sideload mode",
            FlashServiceFailure.DeviceCommandRejected => "The device rejected the install or update command",
            FlashServiceFailure.Maskrom => "The device is in mask ROM mode, where no write is possible",
            FlashServiceFailure.StorageSwitch => "The device switched to a different storage medium than requested",
            _ => "The flash operation was refused",
        };
        return string.IsNullOrWhiteSpace(diagnostic) ? message + "." : message + ": " + diagnostic;
    }
}

/// <summary>
/// Flash work orchestrated inside Comm on the session the caller's lease opened: the ADB sideload and online-install
/// paths, the EDL manifest-entry program and the RKDL partition, forced-address and erase paths. The caller keeps the
/// lease and renders every progress entry and result summary itself, so no localizable text and no session decision
/// crosses the boundary in either direction.
/// <para>在调用方租约打开的会话上于 Comm 内部编排的烧录工作：ADB 侧载与在线安装路径、EDL 清单条目编程，以及 RKDL
/// 分区、强制按地址写入与擦除路径。租约仍由调用方持有，每条进度与结果摘要都由调用方自行渲染，因此没有可本地化文本或
/// 会话决策跨过边界。</para>
/// </summary>
public static class FlashServiceOperations
{
    /// <summary>Partition label the sideload entries report. <para>侧载条目上报的分区标签。</para></summary>
    private const string SideloadPartition = "sideload";

    /// <summary>Partition label the online-install entries report. <para>在线安装条目上报的分区标签。</para></summary>
    private const string AdbPartition = "adb";

    /// <summary>Remote node the sideload package is pushed to.
    /// <para>侧载包推送到的远端节点。</para></summary>
    private const string SideloadRemotePath = "/sideload/package.zip";

    /// <summary>Recovery mode the device is restarted into. <para>设备重启进入的 recovery 模式。</para></summary>
    private const string SideloadMode = "sideload";

    /// <summary>Device directory a pushed image is staged in before the install command runs.
    /// <para>推送镜像在安装命令执行前的设备暂存目录。</para></summary>
    private const string TemporaryDirectory = "/data/local/tmp/";

    /// <summary>Reconnect attempts spent waiting for the device to reappear in sideload mode.
    /// <para>等待设备以 sideload 模式重新出现的重连尝试次数。</para></summary>
    private const int SideloadReconnectAttempts = 30;

    /// <summary>Delay between two reconnect attempts, in milliseconds.
    /// <para>两次重连尝试之间的延迟毫秒数。</para></summary>
    private const int SideloadReconnectDelayMs = 1000;

    /// <summary>Buffer size one read-back comparison works through, keeping both sides bounded.
    /// <para>一次回读比对使用的缓冲区大小，使两侧内存占用有界。</para></summary>
    private const int CompareChunkBytes = 65536;

    /// <summary>Whole-sector block size one RKDL read-back pulls per request.
    /// <para>RKDL 回读每次请求拉取的整扇区块大小。</para></summary>
    private const int ReadbackBlockBytes = 65536;

    /// <summary>
    /// Restarts the device into recovery sideload, waits for it to reappear and streams the package to the sideload
    /// node. <para>把设备重启进入 recovery sideload，等待其重新出现，并把安装包流式推送到 sideload 节点。</para>
    /// </summary>
    /// <param name="session">Connected ADB session the caller's lease opened.
    /// <para>调用方租约打开的已连接 ADB 会话。</para></param>
    /// <param name="packagePath">Existing OTA package to stream. <para>要流式推送的已存在 OTA 安装包。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the reconnect wait and every pushed packet.
    /// <para>取消重连等待与每个推送数据包。</para></param>
    /// <returns>A task completing when the device acknowledged the final packet.
    /// <para>设备确认最后一个数据包后完成的任务。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="packagePath"/> is blank.
    /// <para><paramref name="packagePath"/> 为空白。</para></exception>
    /// <exception cref="FileNotFoundException"><paramref name="packagePath"/> does not exist.
    /// <para><paramref name="packagePath"/> 不存在。</para></exception>
    /// <exception cref="FlashServiceOperationException">The device did not reappear in sideload mode.
    /// <para>设备未以 sideload 模式重新出现。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static async Task SideloadAsync(IAdbDeviceSession session, string packagePath,
        IProgress<FlashServiceProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(packagePath);
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(packagePath))
        {
            throw new FileNotFoundException("The OTA package was not found: " + packagePath, packagePath);
        }

        progress?.Report(new FlashServiceProgress(FlashServiceStage.SideloadReboot, SideloadPartition, 5));
        session.CreateDeviceServices().Reboot(SideloadMode);
        await WaitForSideloadReconnectAsync(session, cancellationToken).ConfigureAwait(false);
        await using var sync = session.CreateSyncClient();
        await using var source = File.OpenRead(packagePath);
        var totalBytes = source.Length;
        await using var reporting = new ProgressReportingStream(source, written =>
            progress?.Report(new FlashServiceProgress(FlashServiceStage.SideloadProgress, SideloadPartition,
                totalBytes > 0 ? (int)Math.Min(100, written * 100L / totalBytes) : 0, written, totalBytes)));
        await sync.PushStreamAsync(reporting, SideloadRemotePath, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        progress?.Report(new FlashServiceProgress(FlashServiceStage.SideloadDone, SideloadPartition, 100));
    }

    /// <summary>
    /// Pushes an image to the device's temporary directory and runs the command that installs an Android package
    /// (APK or split package set: XAPK, APKS, APKM, AAB) or applies an update package. Split package sets and AAB
    /// bundles query the device profile and install every APK reported by
    /// <c>AndroidPackageInstaller.ExtractInstallableApksAsync</c> through one <c>pm install-multiple -r</c> command.
    /// <para>把镜像推送到设备的临时目录，并执行安装 Android 包（APK 或 XAPK、APKS、APKM、AAB
    /// 拆分包集合）或应用更新包的命令。拆分包集合与 AAB 会查询设备画像，并把
    /// <c>AndroidPackageInstaller.ExtractInstallableApksAsync</c> 报告的每个 APK 经一条 <c>pm install-multiple -r</c>
    /// 命令安装。</para>
    /// </summary>
    /// <param name="session">Connected ADB session the caller's lease opened.
    /// <para>调用方租约打开的已连接 ADB 会话。</para></param>
    /// <param name="imagePath">Existing image to push and install. <para>要推送并安装的已存在镜像。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the push and the command.
    /// <para>取消推送与命令。</para></param>
    /// <returns>A task completing when the install command exited successfully.
    /// <para>安装命令成功退出后完成的任务。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="imagePath"/> is blank.
    /// <para><paramref name="imagePath"/> 为空白。</para></exception>
    /// <exception cref="FileNotFoundException"><paramref name="imagePath"/> does not exist.
    /// <para><paramref name="imagePath"/> 不存在。</para></exception>
    /// <exception cref="FlashServiceOperationException">The device rejected the install command, or an XAPK/APKS/APKM/AAB
    /// file carries no valid installable package content.
    /// <para>设备拒绝了安装命令，或 XAPK/APKS/APKM/AAB 文件不包含有效的可安装包内容。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static async Task InstallOnlineAsync(IAdbDeviceSession session, string imagePath,
        IProgress<FlashServiceProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(imagePath))
        {
            throw new FileNotFoundException("The image was not found: " + imagePath, imagePath);
        }

        var extension = Path.GetExtension(imagePath);
        var isZip = extension.Equals(".zip", StringComparison.OrdinalIgnoreCase);
        var kind = isZip ? AndroidPackageKind.None : DetectAndroidPackageKind(imagePath);
        var isAab = extension.Equals(".aab", StringComparison.OrdinalIgnoreCase);
        if (isAab && kind != AndroidPackageKind.Aab)
        {
            throw new FlashServiceOperationException(FlashServiceFailure.DeviceCommandRejected,
                "The file is not a valid Android App Bundle (AAB): " + imagePath);
        }

        var claimsPackageSet = extension.Equals(".xapk", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".apks", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".apkm", StringComparison.OrdinalIgnoreCase);
        if (claimsPackageSet && kind == AndroidPackageKind.None)
        {
            throw new FlashServiceOperationException(FlashServiceFailure.DeviceCommandRejected,
                "The file is not a valid Android package set: " + imagePath);
        }

        if (kind is AndroidPackageKind.Xapk or AndroidPackageKind.Apks or AndroidPackageKind.Aab)
        {
            await InstallPackageSetAsync(session, imagePath, progress, cancellationToken).ConfigureAwait(false);
            return;
        }

        var fileName = Path.GetFileName(imagePath);
        var remotePath = TemporaryDirectory + fileName;
        progress?.Report(new FlashServiceProgress(FlashServiceStage.AdbPush, AdbPartition, 30));
        await using (var sync = session.CreateSyncClient())
        {
            await sync.PushAsync(imagePath, remotePath, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        var isPackage = kind == AndroidPackageKind.Apk
            || extension.Equals(".apk", StringComparison.OrdinalIgnoreCase);
        var command = isPackage ? $"pm install -r \"{remotePath}\"" : $"apply update \"{remotePath}\"";
        progress?.Report(new FlashServiceProgress(FlashServiceStage.AdbCommand, AdbPartition, 70,
            Detail: command));
        var result = await session.ExecuteCommandAsync(command, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            var standardError = Encoding.UTF8.GetString(result.Stderr).Trim();
            throw new FlashServiceOperationException(FlashServiceFailure.DeviceCommandRejected, standardError,
                result.ExitCode);
        }
    }

    private static AndroidPackageKind DetectAndroidPackageKind(string path)
    {
        try
        {
            return AndroidPackageParser.DetectKind(path);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException
            or UnauthorizedAccessException or ArgumentException or NotSupportedException or OverflowException)
        {
            return AndroidPackageKind.None;
        }
    }

    private static async Task InstallPackageSetAsync(IAdbDeviceSession session, string imagePath,
        IProgress<FlashServiceProgress>? progress, CancellationToken cancellationToken)
    {
        var stagingDirectory = Path.Combine(PathRoots.TempRoot, "uotan-package-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stagingDirectory);
        var remotePaths = new List<string>();
        try
        {
            var profile = await QueryDeviceProfileAsync(session, cancellationToken).ConfigureAwait(false);
            var effectiveProfile = ReferenceEquals(profile, AndroidDeviceProfile.Unknown) ? null : profile;
            IReadOnlyList<string> apks;
            try
            {
                apks = await AndroidPackageInstaller.ExtractInstallableApksAsync(
                    imagePath, stagingDirectory, effectiveProfile, null, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception) when (exception is InvalidDataException or IOException
                or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                throw new FlashServiceOperationException(FlashServiceFailure.DeviceCommandRejected,
                    exception.Message);
            }

            if (apks.Count == 0)
            {
                throw new FlashServiceOperationException(FlashServiceFailure.DeviceCommandRejected,
                    "The package contains no installable APK.");
            }

            var remoteToken = Guid.NewGuid().ToString("N");
            for (var index = 0; index < apks.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var remotePath = $"{TemporaryDirectory}uotan_{remoteToken}_{index}.apk";
                remotePaths.Add(remotePath);
                progress?.Report(new FlashServiceProgress(FlashServiceStage.AdbPush, AdbPartition,
                    20 + (int)(40L * (index + 1) / apks.Count)));
                await using (var sync = session.CreateSyncClient())
                {
                    await sync.PushAsync(apks[index], remotePath, cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            var command = "pm install-multiple -r " + BuildQuotedArguments(remotePaths);
            progress?.Report(new FlashServiceProgress(FlashServiceStage.AdbCommand, AdbPartition, 70,
                Detail: command));
            var result = await session.ExecuteCommandAsync(command, cancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0)
            {
                var standardError = Encoding.UTF8.GetString(result.Stderr).Trim();
                throw new FlashServiceOperationException(FlashServiceFailure.DeviceCommandRejected, standardError,
                    result.ExitCode);
            }
        }
        finally
        {
            await RemoveRemoteFilesBestEffortAsync(session, remotePaths).ConfigureAwait(false);
            TryDeleteDirectory(stagingDirectory);
        }
    }

    private static async Task<AndroidDeviceProfile> QueryDeviceProfileAsync(IAdbDeviceSession session,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await session.ExecuteCommandAsync(
                AndroidDeviceProfile.GetpropProbeCommand, cancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0 || result.Stdout.Length == 0)
            {
                return AndroidDeviceProfile.Unknown;
            }

            return AndroidDeviceProfile.ParseGetpropOutput(Encoding.UTF8.GetString(result.Stdout));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return AndroidDeviceProfile.Unknown;
        }
    }

    private static string BuildQuotedArguments(IReadOnlyList<string> paths)
    {
        var builder = new StringBuilder();
        foreach (var path in paths)
        {
            if (builder.Length > 0)
            {
                builder.Append(' ');
            }

            builder.Append('"').Append(path).Append('"');
        }

        return builder.ToString();
    }

    private static async Task RemoveRemoteFilesBestEffortAsync(IAdbDeviceSession session, List<string> remotePaths)
    {
        if (remotePaths.Count == 0)
        {
            return;
        }

        try
        {
            await session.ExecuteCommandAsync("rm -f " + BuildQuotedArguments(remotePaths), CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception)
        {
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception)
        {
        }
    }

    /// <summary>
    /// Starts the session without a programmer upload, then programs one rawprogram manifest entry with a single
    /// Firehose command and optionally reads the programmed range back.
    /// <para>不带 programmer 上传启动会话，然后把单条 rawprogram 清单条目经一条 Firehose 命令编程，并可选地回读已编程
    /// 范围。</para>
    /// </summary>
    /// <param name="session">Initialized EDL session the caller's lease opened.
    /// <para>调用方租约打开的已初始化 EDL 会话。</para></param>
    /// <param name="entry">The manifest entry to program. <para>要编程的清单条目。</para></param>
    /// <param name="imageDir">Directory that holds the entry's image when the entry names no source path.
    /// <para>条目未给出源路径时承载其镜像的目录。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the geometry read, the program and the read-back.
    /// <para>取消几何读取、编程与回读。</para></param>
    /// <param name="verify">Whether to read the programmed range back and compare it with the source file.
    /// <para>是否回读已编程范围并与源文件比对。</para></param>
    /// <returns>What the program left behind and how the read-back ended.
    /// <para>编程留下的结果以及回读如何结束。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> or <paramref name="entry"/> is
    /// <see langword="null"/>. <para><paramref name="session"/> 或 <paramref name="entry"/> 为
    /// <see langword="null"/>。</para></exception>
    /// <exception cref="FlashServiceOperationException">The session exposes no Firehose instance, or the target refused
    /// the program. <para>会话缺少 Firehose 实例，或目标拒绝了编程。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static async Task<EdlPartitionProgramOutcome> FlashPartitionAsync(EdlSession session,
        RawProgramEntry entry, string imageDir, IProgress<FlashServiceProgress>? progress,
        CancellationToken cancellationToken, bool verify = false)
    {
        ArgumentNullException.ThrowIfNull(session);
        await EdlMaintenanceOperations.InitializeSessionAsync(session, programmerPath: null, initialization: null,
            programmerImages: null, cancellationToken).ConfigureAwait(false);
        var firehose = session.Firehose
            ?? throw new FlashServiceOperationException(FlashServiceFailure.NoFirehose);
        return await FlashPartitionAsync(firehose, entry, imageDir, progress, cancellationToken, verify)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Programs one rawprogram manifest entry with a single Firehose command against a configured protocol instance,
    /// resolving the target range through the device's own storage geometry.
    /// <para>对已配置的协议实例把单条 rawprogram 清单条目经一条 Firehose 命令编程，并经设备自身的存储几何求出目标范围。</para>
    /// </summary>
    /// <param name="firehose">Configured Firehose protocol instance. <para>已配置的 Firehose 协议实例。</para></param>
    /// <param name="entry">The manifest entry to program. <para>要编程的清单条目。</para></param>
    /// <param name="imageDir">Directory that holds the entry's image when the entry names no source path.
    /// <para>条目未给出源路径时承载其镜像的目录。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the geometry read, the program and the read-back.
    /// <para>取消几何读取、编程与回读。</para></param>
    /// <param name="verify">Whether to read the programmed range back and compare it with the source file.
    /// <para>是否回读已编程范围并与源文件比对。</para></param>
    /// <returns>What the program left behind and how the read-back ended.
    /// <para>编程留下的结果以及回读如何结束。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="firehose"/> or <paramref name="entry"/> is
    /// <see langword="null"/>. <para><paramref name="firehose"/> 或 <paramref name="entry"/> 为
    /// <see langword="null"/>。</para></exception>
    /// <exception cref="FlashServiceOperationException">The entry is unusable, the geometry disagrees with the entry or
    /// the target refused the program. <para>条目不可用、几何与条目不符，或目标拒绝了编程。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static async Task<EdlPartitionProgramOutcome> FlashPartitionAsync(FirehoseProtocol firehose,
        RawProgramEntry entry, string imageDir, IProgress<FlashServiceProgress>? progress,
        CancellationToken cancellationToken, bool verify = false)
    {
        ArgumentNullException.ThrowIfNull(firehose);
        ArgumentNullException.ThrowIfNull(entry);

        var displayName = string.IsNullOrEmpty(entry.Label) ? entry.Filename : entry.Label;
        progress?.Report(new FlashServiceProgress(FlashServiceStage.EdlPartitionStart, displayName, 10));
        if (string.IsNullOrEmpty(entry.Filename))
        {
            throw new FlashServiceOperationException(FlashServiceFailure.EntryNamesNoImage, displayName);
        }

        var sourceFile = ResolveEntrySource(entry, imageDir);
        if (!File.Exists(sourceFile))
        {
            throw new FlashServiceOperationException(FlashServiceFailure.ImageMissing, sourceFile);
        }

        var sectorSize = firehose.Configuration.SectorSize;
        if (sectorSize <= 0 || sectorSize > 65536)
        {
            throw new FlashServiceOperationException(FlashServiceFailure.SectorSizeRequired);
        }

        ArgumentOutOfRangeException.ThrowIfNegative(entry.SectorSizeInBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(entry.NumPartitionSectors);
        if (entry.SectorSizeInBytes > 0 && entry.SectorSizeInBytes != sectorSize)
        {
            throw new FlashServiceOperationException(FlashServiceFailure.SectorSizeMismatch);
        }

        var startSector = entry.StartSector;
        long? verifyNumSectors = null;
        var verifyStartSector = 0L;
        string? verifySkipReason = null;
        var truncated = false;

        progress?.Report(new FlashServiceProgress(FlashServiceStage.EdlProgramStart, displayName, 30));
        using var stream = File.OpenRead(sourceFile);
        if (entry.IsSparse || IsSparseImage(stream))
        {
            verifySkipReason = "the image was programmed through the Android sparse path";
            if (entry.FileSectorOffset != 0)
            {
                throw new FlashServiceOperationException(FlashServiceFailure.SparseOffset);
            }

            stream.Position = 0;
            var geometry = await firehose.GetStorageGeometryAsync(entry.PhysicalPartitionNumber, cancellationToken)
                .ConfigureAwait(false);
            if (geometry.SectorSize != sectorSize)
            {
                throw new FlashServiceOperationException(FlashServiceFailure.DeviceSectorSize);
            }

            var resolvedStart = geometry.ResolveRange(startSector, 1);
            var maximumSectors = geometry.SectorCount - resolvedStart;
            if (entry.NumPartitionSectors > 0)
            {
                geometry.ResolveRange(startSector, entry.NumPartitionSectors);
                maximumSectors = entry.NumPartitionSectors;
            }

            var sparseResponse = await firehose.ProgramSparseAsync(stream, startSector, entry.Filename,
                entry.PhysicalPartitionNumber, maximumSectors, cancellationToken).ConfigureAwait(false);
            if (!sparseResponse.IsAck)
            {
                throw new FlashServiceOperationException(FlashServiceFailure.SparseProgramRejected,
                    DescribeFailure(sparseResponse));
            }
        }
        else
        {
            var sourceOffset = checked(entry.FileSectorOffset * sectorSize);
            if (sourceOffset < 0 || sourceOffset >= stream.Length)
            {
                throw new FlashServiceOperationException(FlashServiceFailure.SourceOffset);
            }

            stream.Position = sourceOffset;
            var lengthFromOffset = stream.Length - stream.Position;
            var numSectors = FlashProgramLength.ResolveSectors(lengthFromOffset, entry.NumPartitionSectors,
                sectorSize);
            if (numSectors <= 0)
            {
                throw new FlashServiceOperationException(FlashServiceFailure.EmptyImage, displayName);
            }

            truncated = FlashProgramLength.IsTruncatedByDeclaration(lengthFromOffset, entry.NumPartitionSectors,
                sectorSize);
            var geometry = await firehose.GetStorageGeometryAsync(entry.PhysicalPartitionNumber, cancellationToken)
                .ConfigureAwait(false);
            if (geometry.SectorSize != sectorSize)
            {
                throw new FlashServiceOperationException(FlashServiceFailure.DeviceSectorSize);
            }

            var resolvedStart = geometry.ResolveRange(startSector, numSectors);
            var response = await firehose.ProgramAsync(stream, startSector, numSectors, entry.Filename,
                entry.PhysicalPartitionNumber, cancellationToken).ConfigureAwait(false);
            if (!response.IsAck)
            {
                throw new FlashServiceOperationException(FlashServiceFailure.ProgramRejected,
                    DescribeFailure(response));
            }

            if (sourceOffset != 0)
            {
                verifySkipReason =
                    "the entry programs from a non-zero file_sector_offset, so the device range does not start at the source file's first byte";
            }
            else if (checked(numSectors * sectorSize) > stream.Length)
            {
                verifySkipReason = "the final sector is zero-filled past the last image byte";
            }
            else if (checked(numSectors * sectorSize) < stream.Length)
            {
                verifySkipReason = "the image is longer than the programmed range";
            }
            else
            {
                verifyNumSectors = numSectors;
                verifyStartSector = resolvedStart;
            }
        }

        if (!verify)
        {
            progress?.Report(new FlashServiceProgress(FlashServiceStage.EdlPartitionDone, displayName, 100));
            return new EdlPartitionProgramOutcome(truncated, FlashReadBackStatus.NotRequested, null, null);
        }

        if (verifyNumSectors is null)
        {
            progress?.Report(new FlashServiceProgress(FlashServiceStage.EdlPartitionDone, displayName, 100));
            return new EdlPartitionProgramOutcome(truncated, FlashReadBackStatus.Skipped, verifySkipReason, null);
        }

        progress?.Report(new FlashServiceProgress(FlashServiceStage.EdlVerify, displayName, 90));
        try
        {
            using var verificationStream = File.OpenRead(sourceFile);
            await firehose.VerifyProgramAsync(verificationStream, verifyStartSector, verifyNumSectors.Value,
                entry.Filename, entry.PhysicalPartitionNumber, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            progress?.Report(new FlashServiceProgress(FlashServiceStage.EdlVerifyMismatch, displayName, 100));
            return new EdlPartitionProgramOutcome(truncated, FlashReadBackStatus.Failed, verifySkipReason,
                failure.Message);
        }

        progress?.Report(new FlashServiceProgress(FlashServiceStage.EdlPartitionDone, displayName, 100));
        return new EdlPartitionProgramOutcome(truncated, FlashReadBackStatus.Passed, null, null);
    }

    /// <summary>
    /// Writes one image at a partition address in 512-byte sectors on a device that answers the storage commands,
    /// reporting the transferred bytes; the loader must already be running.
    /// <para>在能应答存储命令的设备上把一幅镜像写入 512 字节扇区的分区地址，并上报已传输字节；loader 必须已在运行。</para>
    /// </summary>
    /// <param name="session">Open RKDL session the caller's lease opened.
    /// <para>调用方租约打开的已打开 RKDL 会话。</para></param>
    /// <param name="partition">Partition name the progress entries carry.
    /// <para>进度条目携带的分区名。</para></param>
    /// <param name="startSector">Start address in 512-byte sectors. <para>512 字节扇区的起始地址。</para></param>
    /// <param name="imagePath">Existing image to stream. <para>要流式写入的已存在镜像。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the transfer between packets.
    /// <para>在数据包之间取消传输。</para></param>
    /// <returns>The byte count the device acknowledged. <para>设备确认的字节数。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="startSector"/> is negative.
    /// <para><paramref name="startSector"/> 为负数。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="imagePath"/> is blank.
    /// <para><paramref name="imagePath"/> 为空白。</para></exception>
    /// <exception cref="FileNotFoundException"><paramref name="imagePath"/> does not exist.
    /// <para><paramref name="imagePath"/> 不存在。</para></exception>
    /// <exception cref="FlashServiceOperationException">The device is proven to be in mask ROM.
    /// <para>设备被证实处于 mask ROM。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static async Task<long> WritePartitionAsync(RkdlSession session, string partition, long startSector,
        string imagePath, IProgress<FlashServiceProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentOutOfRangeException.ThrowIfNegative(startSector);
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        EnsureLoaderStage(session);
        if (!File.Exists(imagePath))
        {
            throw new FileNotFoundException("The image was not found: " + imagePath, imagePath);
        }

        using var stream = File.OpenRead(imagePath);
        var totalBytes = stream.Length;
        var byteProgress = new Progress<long>(written =>
            progress?.Report(new FlashServiceProgress(FlashServiceStage.RkdlPartitionProgress, partition,
                totalBytes > 0 ? 40 + (int)Math.Min(60, written * 60L / totalBytes) : 40, written, totalBytes)));
        return await Task.Run(() => session.WriteLBA(startSector, stream, totalBytes, byteProgress,
            cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes the vendor-wrapped parameter image at the parameter window address, reporting the write itself; the
    /// loader must already be running. <para>把厂商封装的 parameter 镜像写入 parameter 窗口地址，并上报写入本身；loader
    /// 必须已在运行。</para>
    /// </summary>
    /// <param name="session">Open RKDL session the caller's lease opened.
    /// <para>调用方租约打开的已打开 RKDL 会话。</para></param>
    /// <param name="partition">Partition name the progress entries carry.
    /// <para>进度条目携带的分区名。</para></param>
    /// <param name="startSector">Start address of the parameter window in 512-byte sectors.
    /// <para>parameter 窗口的起始地址（512 字节扇区）。</para></param>
    /// <param name="payload">Already wrapped parameter bytes to write.
    /// <para>已封装待写入的 parameter 字节。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the transfer between packets.
    /// <para>在数据包之间取消传输。</para></param>
    /// <returns>The byte count the device acknowledged. <para>设备确认的字节数。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> or <paramref name="payload"/> is
    /// <see langword="null"/>. <para><paramref name="session"/> 或 <paramref name="payload"/> 为
    /// <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="startSector"/> is negative.
    /// <para><paramref name="startSector"/> 为负数。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="payload"/> is empty.
    /// <para><paramref name="payload"/> 为空。</para></exception>
    /// <exception cref="FlashServiceOperationException">The device is proven to be in mask ROM.
    /// <para>设备被证实处于 mask ROM。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static async Task<long> WriteParameterAsync(RkdlSession session, string partition, long startSector,
        byte[] payload, IProgress<FlashServiceProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentOutOfRangeException.ThrowIfNegative(startSector);
        if (payload.Length == 0)
        {
            throw new ArgumentException("The parameter payload must not be empty.", nameof(payload));
        }

        EnsureLoaderStage(session);
        progress?.Report(new FlashServiceProgress(FlashServiceStage.RkdlParameterWrite, partition, 40));
        using var stream = new MemoryStream(payload, writable: false);
        var written = await Task.Run(() => session.WriteLBA(startSector, stream, payload.Length, null,
            cancellationToken), cancellationToken).ConfigureAwait(false);
        progress?.Report(new FlashServiceProgress(FlashServiceStage.RkdlParameterWritten, partition, 100, written,
            payload.Length));
        return written;
    }

    /// <summary>
    /// Compares the device range the caller just wrote with the source image through a bounded whole-sector read-back,
    /// never holding the whole range in memory. <para>用有界的整扇区回读把调用方刚写入的设备范围与源镜像比对，绝不把
    /// 整个范围放进内存。</para>
    /// </summary>
    /// <param name="session">Open RKDL session the caller's lease opened.
    /// <para>调用方租约打开的已打开 RKDL 会话。</para></param>
    /// <param name="startSector">First sector of the written range. <para>已写入范围的首个扇区。</para></param>
    /// <param name="imagePath">Existing image the range was written from.
    /// <para>该范围写入时所用的已存在镜像。</para></param>
    /// <param name="byteLength">Byte count to compare. <para>要比对的字节数。</para></param>
    /// <param name="cancellationToken">Cancels each read and each comparison block.
    /// <para>取消每次读取与每个比对块。</para></param>
    /// <returns>How the comparison ended. <para>比对如何结束。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="startSector"/> or
    /// <paramref name="byteLength"/> is negative. <para><paramref name="startSector"/> 或
    /// <paramref name="byteLength"/> 为负数。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="imagePath"/> is blank.
    /// <para><paramref name="imagePath"/> 为空白。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static async Task<FlashReadBackOutcome> VerifyPartitionAsync(RkdlSession session, long startSector,
        string imagePath, long byteLength, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentOutOfRangeException.ThrowIfNegative(startSector);
        ArgumentOutOfRangeException.ThrowIfNegative(byteLength);
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        try
        {
            var matches = await Task.Run(async () =>
            {
                using var readback = new RkdlReadbackStream(session, startSector, byteLength);
                return await CompareReadbackAsync(imagePath, readback, byteLength, cancellationToken)
                    .ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
            return matches
                ? new FlashReadBackOutcome(FlashReadBackStatus.Passed, null)
                : new FlashReadBackOutcome(FlashReadBackStatus.Mismatched, null);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            return new FlashReadBackOutcome(FlashReadBackStatus.Failed, failure.Message);
        }
    }

    /// <summary>
    /// Writes one image at a forced block address, switching to the requested medium and block-erasing it first when the
    /// medium only accepts data inside erased blocks; the loader must already be running.
    /// <para>把一幅镜像写入强制的块地址：介质只在已擦除的块内接受数据时，先切换到所请求的介质并按块擦除；loader 必须
    /// 已在运行。</para>
    /// </summary>
    /// <param name="session">Open RKDL session the caller's lease opened.
    /// <para>调用方租约打开的已打开 RKDL 会话。</para></param>
    /// <param name="partition">Row name the progress entries carry.
    /// <para>进度条目携带的行名。</para></param>
    /// <param name="address">Start address in 512-byte sectors. <para>512 字节扇区的起始地址。</para></param>
    /// <param name="imagePath">Existing image to stream. <para>要流式写入的已存在镜像。</para></param>
    /// <param name="storageId">Protocol storage identifier to switch to, or <see langword="null"/> to keep the medium
    /// the device is already on. <para>要切换到的协议存储标识；为 <see langword="null"/> 时沿用设备当前介质。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the erase and the transfer.
    /// <para>取消擦除与传输。</para></param>
    /// <returns>The byte count the device acknowledged. <para>设备确认的字节数。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="address"/> is negative.
    /// <para><paramref name="address"/> 为负数。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="imagePath"/> is blank.
    /// <para><paramref name="imagePath"/> 为空白。</para></exception>
    /// <exception cref="FileNotFoundException"><paramref name="imagePath"/> does not exist.
    /// <para><paramref name="imagePath"/> 不存在。</para></exception>
    /// <exception cref="FlashServiceOperationException">The device is proven to be in mask ROM, or it switched to a
    /// different medium than requested. <para>设备被证实处于 mask ROM，或切换到的介质不是所请求的那一个。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static async Task<long> WriteAtLbaAsync(RkdlSession session, string partition, long address,
        string imagePath, int? storageId, IProgress<FlashServiceProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentOutOfRangeException.ThrowIfNegative(address);
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        EnsureLoaderStage(session);
        if (!File.Exists(imagePath))
        {
            throw new FileNotFoundException("The image was not found: " + imagePath, imagePath);
        }

        if (storageId is { } requested)
        {
            progress?.Report(new FlashServiceProgress(FlashServiceStage.RkdlStorageSwitch, partition, 0));
            session.ChangeStorage((byte)requested);
            var mask = session.ReadStorageMask();
            if (RkdlStorage.IndexOfMask(mask) != Array.IndexOf(RkdlStorage.WireBits, (byte)requested))
            {
                throw new FlashServiceOperationException(FlashServiceFailure.StorageSwitch,
                    RkdlStorage.DescribeMask(mask));
            }
        }

        var length = new FileInfo(imagePath).Length;
        await using var stream = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.Read,
            128 * 1024, FileOptions.SequentialScan);
        var sectors = (length + RkdlConstants.SectorSize - 1) / RkdlConstants.SectorSize;
        if (NeedsEraseBeforeWrite(storageId))
        {
            var blockSectors = Math.Max((int)session.ReadFlashInfo().BlockSizeSectors, 1);
            var firstBlock = (uint)(address / blockSectors);
            var blockCount = (uint)(((address % blockSectors) + sectors + blockSectors - 1) / blockSectors);
            progress?.Report(new FlashServiceProgress(FlashServiceStage.RkdlErase, partition, 0, blockCount,
                firstBlock));
            var badBlocks = session.EraseBlocks(firstBlock, blockCount, force: true);
            if (badBlocks > 0)
            {
                progress?.Report(new FlashServiceProgress(FlashServiceStage.RkdlBadBlocks, partition, 0,
                    badBlocks));
            }
        }

        var byteProgress = new Progress<long>(written =>
            progress?.Report(new FlashServiceProgress(FlashServiceStage.RkdlLbaProgress, partition,
                length > 0 ? (int)Math.Clamp(written * 100 / length, 0, 100) : 0, written, length)));
        return await Task.Run(() => session.WriteLBA(address, stream, length, byteProgress, cancellationToken),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Erases a run of 512-byte sectors on a device that answers the storage commands; the loader must already be
    /// running. <para>在能应答存储命令的设备上擦除一段 512 字节扇区；loader 必须已在运行。</para>
    /// </summary>
    /// <param name="session">Open RKDL session the caller's lease opened.
    /// <para>调用方租约打开的已打开 RKDL 会话。</para></param>
    /// <param name="address">First sector of the range. <para>该范围的首个扇区。</para></param>
    /// <param name="sectorCount">Number of 512-byte sectors to erase. <para>要擦除的 512 字节扇区数。</para></param>
    /// <param name="cancellationToken">Cancels the erase between commands.
    /// <para>在命令之间取消擦除。</para></param>
    /// <returns>A task completing when the device acknowledged the erase.
    /// <para>设备确认擦除后完成的任务。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="address"/> is negative or
    /// <paramref name="sectorCount"/> is not positive. <para><paramref name="address"/> 为负数或
    /// <paramref name="sectorCount"/> 不是正数。</para></exception>
    /// <exception cref="FlashServiceOperationException">The device is proven to be in mask ROM.
    /// <para>设备被证实处于 mask ROM。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public static async Task EraseLbaRangeAsync(RkdlSession session, long address, long sectorCount,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentOutOfRangeException.ThrowIfNegative(address);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sectorCount);
        EnsureLoaderStage(session);
        await Task.Run(() => session.EraseLbaRange(address, sectorCount, null, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Waits for the device to reappear in sideload mode and reconnect, retrying once per second for the configured
    /// attempt budget. <para>等待设备以 sideload 模式重新出现并重新连接，在配置的尝试预算内每秒重试一次。</para>
    /// </summary>
    /// <param name="session">The session to reconnect. <para>待重连的会话。</para></param>
    /// <param name="cancellationToken">Cancels the wait between attempts.
    /// <para>在尝试之间取消等待。</para></param>
    /// <returns>A task completing when the session is connected again.
    /// <para>会话重新连接后完成的任务。</para></returns>
    /// <exception cref="FlashServiceOperationException">The device did not reappear within the attempt budget.
    /// <para>设备未在尝试预算内重新出现。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    private static async Task WaitForSideloadReconnectAsync(IAdbDeviceSession session, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < SideloadReconnectAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await session.ConnectAsync(cancellationToken).ConfigureAwait(false);
                if (session.IsConnected && (session.UsesServer || session.PeerVersion > 0))
                {
                    return;
                }
            }
            catch (Exception failure) when (failure is not OperationCanceledException)
            {
            }

            await Task.Delay(SideloadReconnectDelayMs, cancellationToken).ConfigureAwait(false);
        }

        throw new FlashServiceOperationException(FlashServiceFailure.SideloadReconnect);
    }

    /// <summary>
    /// Refuses to continue before any byte is issued when the descriptor proves the device still runs from mask ROM,
    /// so a caller can keep that refusal ahead of its own lookups.
    /// <para>描述符证实设备仍在 mask ROM 中运行时，在发出任何字节之前拒绝继续，使调用方可以把该拒绝放在自身的查找之前。</para>
    /// </summary>
    /// <param name="session">The session the write would run on. <para>写入将执行的会话。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="FlashServiceOperationException">The device is proven to be in mask ROM.
    /// <para>设备被证实处于 mask ROM。</para></exception>
    public static void EnsureLoaderStage(RkdlSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.IsMaskromMode)
        {
            throw new FlashServiceOperationException(FlashServiceFailure.Maskrom);
        }
    }

    /// <summary>
    /// Determines whether a medium only accepts data after its blocks were erased: SPI NOR, SPI NAND and the generic
    /// flash selection are block-erased before a forced-address write, while eMMC, SD and the RAM-like media overwrite
    /// in place. <para>判断某介质是否必须先擦除块才能写入：SPI NOR、SPI NAND 与通用 flash 选择在按地址写入前先按块擦除，
    /// eMMC、SD 与内存类介质则原地覆盖。</para>
    /// </summary>
    /// <param name="storageId">Protocol storage identifier, or <see langword="null"/> when the caller kept the current
    /// medium. <para>协议存储标识；调用方沿用当前介质时为 <see langword="null"/>。</para></param>
    /// <returns><see langword="true"/> when the write needs the target blocks erased first.
    /// <para>写入前需要先擦除目标块时为 <see langword="true"/>。</para></returns>
    private static bool NeedsEraseBeforeWrite(int? storageId)
    {
        if (storageId is not { } id)
        {
            return false;
        }

        var index = Array.IndexOf(RkdlStorage.WireBits, (byte)id);
        return index >= 0 && RkdlStorage.Names[index] is "FLASH" or "SPINAND" or "SPINOR";
    }

    /// <summary>
    /// Renders a rejected program response as diagnostic text, preferring the evidence-backed error classification over
    /// the bare response value. <para>把被拒绝的编程响应渲染成诊断文本，优先使用有证据支撑的错误分类，而不是裸响应值。</para>
    /// </summary>
    /// <param name="response">The parsed response. <para>已解析的响应。</para></param>
    /// <returns>The classified description with its kind and evidence, the raw value, or a placeholder.
    /// <para>分类描述连同其类别与观测取值；未分类时为原始值，无文本时为占位文本。</para></returns>
    private static string DescribeFailure(FirehoseResponse response) =>
        response.Error is { } error
            ? $"{error.Description} ({error})"
            : response.RawValue ?? "no response value reported";

    /// <summary>
    /// Resolves the source image path of a manifest entry: its own source path when that file exists, otherwise the
    /// declared file name inside the image directory. <para>解析清单条目的源镜像路径：自身源路径存在时使用它，否则在镜像
    /// 目录中拼接声明的文件名。</para>
    /// </summary>
    /// <param name="entry">The manifest entry. <para>清单条目。</para></param>
    /// <param name="imageDir">The image directory. <para>镜像目录。</para></param>
    /// <returns>The resolved source path, or an empty string when the entry names no file.
    /// <para>解析出的源路径；条目未指明文件时为空字符串。</para></returns>
    private static string ResolveEntrySource(RawProgramEntry entry, string imageDir)
    {
        return !string.IsNullOrEmpty(entry.SourceFile) && File.Exists(entry.SourceFile)
            ? entry.SourceFile
            : string.IsNullOrEmpty(entry.Filename)
            ? string.Empty
            : Path.Combine(imageDir, entry.Filename);
    }

    /// <summary>
    /// Detects the Android sparse image magic at the current stream position and restores the position afterwards.
    /// <para>在流的当前位置检测 Android 稀疏镜像魔数，检测后恢复位置。</para>
    /// </summary>
    /// <param name="stream">The stream to probe. <para>待探测的流。</para></param>
    /// <returns><see langword="true"/> when the sparse magic is present.
    /// <para>命中稀疏镜像魔数时为 <see langword="true"/>。</para></returns>
    private static bool IsSparseImage(Stream stream)
    {
        var position = stream.Position;
        try
        {
            Span<byte> magic = stackalloc byte[4];
            return stream.Read(magic) == 4 &&
                   BinaryPrimitives.ReadUInt32LittleEndian(magic) == SparseFormat.SparseHeaderMagic;
        }
        finally
        {
            stream.Position = position;
        }
    }

    /// <summary>
    /// Compares a device read-back stream against the source file byte for byte using a bounded buffer, returning
    /// <see langword="false"/> early when the source is shorter or any block differs.
    /// <para>用有界缓冲把设备回读流与源文件逐字节比对，源文件较短或任一块不一致时提前返回
    /// <see langword="false"/>。</para>
    /// </summary>
    /// <param name="sourceFile">Path of the source image file. <para>源镜像文件路径。</para></param>
    /// <param name="deviceStream">The stream yielding device bytes. <para>提供设备回读字节的流。</para></param>
    /// <param name="length">The number of bytes to compare. <para>要比对的字节数。</para></param>
    /// <param name="cancellationToken">Cancels each block comparison.
    /// <para>取消每个比对块。</para></param>
    /// <returns><see langword="true"/> when every compared byte matched.
    /// <para>所有比对字节都一致时为 <see langword="true"/>。</para></returns>
    private static async Task<bool> CompareReadbackAsync(string sourceFile, Stream deviceStream, long length,
        CancellationToken cancellationToken)
    {
        if (length <= 0)
        {
            return true;
        }

        using var source = File.OpenRead(sourceFile);
        if (source.Length < length)
        {
            return false;
        }

        var sourceBuffer = new byte[CompareChunkBytes];
        var deviceBuffer = new byte[CompareChunkBytes];
        var remaining = length;
        while (remaining > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = (int)Math.Min(CompareChunkBytes, remaining);
            await source.ReadExactlyAsync(sourceBuffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
            var filled = 0;
            while (filled < count)
            {
                var read = await deviceStream.ReadAsync(deviceBuffer.AsMemory(filled, count - filled),
                    cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    return false;
                }

                filled += read;
            }

            if (!sourceBuffer.AsSpan(0, count).SequenceEqual(deviceBuffer.AsSpan(0, count)))
            {
                return false;
            }

            remaining -= count;
        }

        return true;
    }

    /// <summary>
    /// Wraps a source stream and reports how many bytes were read from it.
    /// <para>包装源流，并按读取字节数上报。</para>
    /// </summary>
    private sealed class ProgressReportingStream : Stream
    {
        private readonly Stream _inner;
        private readonly Action<long> _onRead;
        private long _position;

        /// <summary>Wraps one source stream. <para>包装一个源流。</para></summary>
        /// <param name="inner">The stream reads are served from. <para>提供读取的流。</para></param>
        /// <param name="onRead">Callback invoked with the cumulative read byte count.
        /// <para>按累计读取字节数调用的回调。</para></param>
        internal ProgressReportingStream(Stream inner, Action<long> onRead)
        {
            _inner = inner;
            _onRead = onRead;
        }

        /// <inheritdoc/>
        public override bool CanRead => _inner.CanRead;

        /// <inheritdoc/>
        public override bool CanSeek => _inner.CanSeek;

        /// <inheritdoc/>
        public override bool CanWrite => false;

        /// <inheritdoc/>
        public override long Length => _inner.Length;

        /// <inheritdoc/>
        public override long Position
        {
            get => _inner.Position;
            set => _inner.Position = value;
        }

        /// <inheritdoc/>
        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = _inner.Read(buffer, offset, count);
            if (read > 0)
            {
                _position += read;
                _onRead(_position);
            }

            return read;
        }

        /// <inheritdoc/>
        public override int Read(Span<byte> buffer)
        {
            var read = _inner.Read(buffer);
            if (read > 0)
            {
                _position += read;
                _onRead(_position);
            }

            return read;
        }

        /// <inheritdoc/>
        public override void Flush() => _inner.Flush();

        /// <inheritdoc/>
        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);

        /// <inheritdoc/>
        public override void SetLength(long value) => throw new NotSupportedException();

        /// <inheritdoc/>
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// Wraps a range of <see cref="RkdlSession.ReadLBA"/> as a pull-based read-only stream, fetching device data in
    /// bounded whole-sector blocks so a full read-back never lands in memory.
    /// <para>把 <see cref="RkdlSession.ReadLBA"/> 的区间读取包装为拉取式只读流：每次以有界的整扇区块向设备取数，避免整段
    /// 回读进入内存。</para>
    /// </summary>
    /// <param name="session">The open session the range is read from. <para>读取该范围的已打开会话。</para></param>
    /// <param name="startLba">The first sector of the device range. <para>设备范围的首个扇区。</para></param>
    /// <param name="length">The total bytes the stream yields. <para>该流输出的总字节数。</para></param>
    private sealed class RkdlReadbackStream(RkdlSession session, long startLba, long length) : Stream
    {
        private readonly byte[] _block = new byte[ReadbackBlockBytes];
        private int _blockLength;
        private int _blockPosition;
        private long _fetched;

        /// <inheritdoc/>
        public override bool CanRead => true;

        /// <inheritdoc/>
        public override bool CanSeek => false;

        /// <inheritdoc/>
        public override bool CanWrite => false;

        /// <inheritdoc/>
        public override long Length => length;

        /// <inheritdoc/>
        public override long Position
        {
            get => _fetched;
            set => throw new NotSupportedException();
        }

        /// <inheritdoc/>
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        /// <inheritdoc/>
        public override int Read(Span<byte> buffer)
        {
            if (_blockPosition >= _blockLength)
            {
                var remaining = length - _fetched;
                if (remaining <= 0)
                {
                    return 0;
                }

                var toFetch = (int)Math.Min(ReadbackBlockBytes, remaining);
                using var blockStream = new MemoryStream(_block, 0, toFetch, writable: true);
                session.ReadLBA(startLba + _fetched / RkdlConstants.SectorSize, blockStream, toFetch);
                _blockLength = toFetch;
                _blockPosition = 0;
                _fetched += toFetch;
            }

            var copy = Math.Min(buffer.Length, _blockLength - _blockPosition);
            _block.AsSpan(_blockPosition, copy).CopyTo(buffer);
            _blockPosition += copy;
            return copy;
        }

        /// <inheritdoc/>
        public override void Flush()
        {
        }

        /// <inheritdoc/>
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        /// <inheritdoc/>
        public override void SetLength(long value) => throw new NotSupportedException();

        /// <inheritdoc/>
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}