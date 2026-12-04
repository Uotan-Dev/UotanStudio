using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Comm.Protocols.Edl.Programmer;
using UotanStudio.Services.Devices;

namespace UotanStudio.Services.Flash;

/// <summary>
/// The result of an on-target SHA-256 query: the partition name, its range and the hex digest reported by
/// the target.
/// <para>目标侧 SHA-256 摘要读取结果：分区名、范围与目标上报的十六进制摘要。</para>
/// </summary>
/// <param name="Partition">The partition that was hashed. <para>被摘要的分区名。</para></param>
/// <param name="StartSector">The partition start sector. <para>分区起始扇区。</para></param>
/// <param name="SectorCount">The sector count covered by the digest. <para>参与摘要的扇区数。</para></param>
/// <param name="Lun">The owning physical partition number. <para>所在物理分区号。</para></param>
/// <param name="Sha256Hex">The hex digest reported by the target; <see langword="null"/> when the target
/// reported none. <para>目标上报的十六进制摘要；目标未上报时为 <see langword="null"/>。</para></param>
public sealed record EdlPartitionDigest(string Partition, long StartSector, long SectorCount, int Lun,
    string? Sha256Hex);

/// <summary>
/// Runs the Firehose setbootablestoragedrive and getsha256digest verbs through Comm, which owns the programmer
/// upload, the device-GPT resolution and the verbs themselves.
/// <para>经 Comm 执行 Firehose 的 setbootablestoragedrive 与 getsha256digest 动词；programmer 上传、设备 GPT 解析
/// 与动词本身都由 Comm 持有。</para>
/// </summary>
internal static class EdlStorageControlService
{
    /// <summary>
    /// Sets the target bootable storage drive to the given number, accepting values from 0 through 255.
    /// A target NAK is reported as a failure result.
    /// <para>把目标的可引导存储驱动器设为指定编号，接受 0 到 255。目标返回 NAK 时以失败结果上报。</para>
    /// </summary>
    /// <param name="device">The target EDL device. <para>目标 EDL 设备。</para></param>
    /// <param name="value">The bootable storage drive number, UFS→1 and eMMC→0. <para>可引导存储驱动器编号，
    /// UFS→1、eMMC→0。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <param name="programmerPath">Optional programmer override path; ignored when
    /// <paramref name="programmerImages"/> is supplied. <para>可选的编程器覆盖路径；提供了
    /// <paramref name="programmerImages"/> 时忽略。</para></param>
    /// <param name="initialization">Optional session authentication options. <para>可选的会话认证选项。</para></param>
    /// <param name="programmerImages">Optional pre-built programmer image set, e.g. an in-memory inferred
    /// mapping; it takes precedence over <paramref name="programmerPath"/>.
    /// <para>可选的预构建 programmer 镜像集合，例如内存推断的映射；优先于 <paramref name="programmerPath"/>。</para></param>
    /// <returns>The set result. <para>设置结果。</para></returns>
    internal static async Task<FlashResult> SetBootableStorageDriveAsync(DeviceTarget device, int value,
        CancellationToken ct, string? programmerPath = null, EdlInitializationOptions? initialization = null,
        EdlProgrammerImageSet? programmerImages = null)
    {
        var outcome = await App.DeviceMonitor.RunEdlAsync(device.Endpoint, session =>
            EdlMaintenanceOperations.SetBootableStorageDriveAsync(session, value, programmerPath, initialization,
                programmerImages, ct), ct).ConfigureAwait(false);
        return new FlashResult { Success = outcome.Success, Summary = outcome.Summary };
    }

    /// <summary>
    /// Asks the target to compute a SHA-256 over the full range of the named partition in its own GPT without
    /// reading the partition data back. The name is matched exactly, and a null LUN scans across LUNs.
    /// <para>请求目标对自身 GPT 中具名分区的完整范围计算 SHA-256，无需把分区数据读回。分区名精确匹配，
    /// LUN 为空时跨 LUN 扫描定位。</para>
    /// </summary>
    /// <param name="device">The target EDL device. <para>目标 EDL 设备。</para></param>
    /// <param name="partition">The partition name to digest. <para>要摘要的分区名。</para></param>
    /// <param name="lun">The explicit LUN; <see langword="null"/> scans by name. <para>显式 LUN；为空时按名
    /// 扫描。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <param name="programmerPath">Optional programmer override path; ignored when
    /// <paramref name="programmerImages"/> is supplied. <para>可选的编程器覆盖路径；提供了
    /// <paramref name="programmerImages"/> 时忽略。</para></param>
    /// <param name="initialization">Optional session authentication options. <para>可选的会话认证选项。</para></param>
    /// <param name="programmerImages">Optional pre-built programmer image set, e.g. an in-memory inferred
    /// mapping; it takes precedence over <paramref name="programmerPath"/>.
    /// <para>可选的预构建 programmer 镜像集合，例如内存推断的映射；优先于 <paramref name="programmerPath"/>。</para></param>
    /// <returns>The digest result. <para>摘要结果。</para></returns>
    internal static async Task<EdlPartitionDigest> GetPartitionSha256Async(DeviceTarget device, string partition,
        int? lun, CancellationToken ct, string? programmerPath = null,
        EdlInitializationOptions? initialization = null, EdlProgrammerImageSet? programmerImages = null)
    {
        var result = await App.DeviceMonitor.RunEdlAsync(device.Endpoint, session =>
            EdlMaintenanceOperations.GetPartitionSha256Async(session, partition, lun, programmerPath, initialization,
                programmerImages, ct), ct).ConfigureAwait(false);
        return new EdlPartitionDigest(result.Partition, result.StartSector, result.SectorCount, result.Lun,
            result.Sha256Hex);
    }
}