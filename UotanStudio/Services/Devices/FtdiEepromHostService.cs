using UotanStudio.Comm.Protocols.Ftdi;

namespace UotanStudio.Services.Devices;

/// <summary>
/// Host-side facade over the FTDI configuration-area service. It forwards to <c>UotanStudio.Comm</c>,
/// which is the only project allowed to hold device handles and the only place the byte layout lives,
/// so the host never duplicates a rule the library already owns.
/// <para>FTDI 配置区服务的宿主侧门面。它转发到 <c>UotanStudio.Comm</c>——只有该项目允许持有设备句柄，也是
/// 字节布局的唯一所在——因此宿主不重复库已拥有的任何规则。</para>
/// </summary>
public interface IFtdiEepromHostService
{
    /// <summary>Whether any access path can reach an FTDI chip on this host. <para>本机是否存在可到达 FTDI 芯片的访问路径。</para></summary>
    bool IsSupported { get; }

    /// <summary>Enumerates the reachable FTDI chips. <para>枚举可到达的 FTDI 芯片。</para></summary>
    /// <returns>The chips; empty when none is attached. <para>芯片列表；未接入时为空。</para></returns>
    IReadOnlyList<FtdiDeviceDescriptor> Enumerate();

    /// <summary>Reads one configuration area. <para>读取一个配置区。</para></summary>
    /// <param name="device">The chip to read. <para>要读取的芯片。</para></param>
    /// <param name="cancellationToken">A cancellation token. <para>取消令牌。</para></param>
    /// <returns>The area and its decoded view. <para>区域及其解码视图。</para></returns>
    Task<FtdiEepromImage> ReadAsync(FtdiDeviceDescriptor device, CancellationToken cancellationToken = default);

    /// <summary>Writes one configuration area and verifies it by read-back. <para>写入一个配置区并经读回校验。</para></summary>
    /// <param name="device">The chip to write. <para>要写入的芯片。</para></param>
    /// <param name="bytes">The complete area to write. <para>要写入的完整区域。</para></param>
    /// <param name="cancellationToken">A cancellation token. <para>取消令牌。</para></param>
    /// <returns>What the read-back found. <para>读回得到的结果。</para></returns>
    Task<FtdiEepromWriteResult> WriteAsync(FtdiDeviceDescriptor device, IReadOnlyList<byte> bytes,
        CancellationToken cancellationToken = default);

    /// <summary>Encodes a field view into the bytes a write would store. <para>把字段视图编码成写入会存储的字节。</para></summary>
    /// <param name="original">The area read earlier from the same chip. <para>早前从同一芯片读到的区域。</para></param>
    /// <param name="configuration">The field values to encode. <para>要编码的字段值。</para></param>
    /// <param name="info">The layout of the chip. <para>芯片布局。</para></param>
    /// <returns>The sealed area bytes. <para>已封存的区域字节。</para></returns>
    byte[] BuildImage(IReadOnlyList<byte> original, FtdiEepromConfiguration configuration, FtdiChipInfo info);

    /// <summary>Writes bytes into the EEPROM user area and verifies them by read-back. <para>把字节写入 EEPROM 用户区并经读回校验。</para></summary>
    /// <param name="device">The chip to write. <para>要写入的芯片。</para></param>
    /// <param name="image">The whole area read from this chip. <para>从该芯片读到的整块区域。</para></param>
    /// <param name="userArea">The bytes to place in the user area. <para>要写入用户区的字节。</para></param>
    /// <param name="cancellationToken">A cancellation token. <para>取消令牌。</para></param>
    /// <returns>What the read-back found. <para>读回得到的结果。</para></returns>
    Task<FtdiEepromWriteResult> WriteUserAreaAsync(FtdiDeviceDescriptor device, IReadOnlyList<byte> image,
        IReadOnlyList<byte> userArea, CancellationToken cancellationToken = default);
}

/// <summary>
/// The default host facade backed by the shared configuration-area service.
/// <para>由共享配置区服务支撑的默认宿主门面。</para>
/// </summary>
public sealed class FtdiEepromHostService : IFtdiEepromHostService
{
    private static readonly Lazy<FtdiEepromHostService> _default = new(() => new FtdiEepromHostService());

    private readonly IFtdiEepromService _service;

    /// <summary>Creates the facade over the default configuration-area service.
    /// <para>在默认配置区服务之上创建门面。</para></summary>
    public FtdiEepromHostService()
        : this(FtdiEepromService.Default)
    {
    }

    /// <summary>Creates the facade over an injected service, so tests never touch a real chip.
    /// <para>在注入的服务之上创建门面，使测试绝不接触真实芯片。</para></summary>
    /// <param name="service">The configuration-area service. <para>配置区服务。</para></param>
    public FtdiEepromHostService(IFtdiEepromService service)
    {
        ArgumentNullException.ThrowIfNull(service);
        _service = service;
    }

    /// <summary>The shared instance used by the host. <para>宿主使用的共享实例。</para></summary>
    public static FtdiEepromHostService Default => _default.Value;

    /// <inheritdoc />
    public bool IsSupported => _service.IsAvailable;

    /// <inheritdoc />
    public IReadOnlyList<FtdiDeviceDescriptor> Enumerate() => _service.Enumerate();

    /// <inheritdoc />
    public Task<FtdiEepromImage> ReadAsync(FtdiDeviceDescriptor device,
        CancellationToken cancellationToken = default)
        => _service.ReadAsync(device, cancellationToken);

    /// <inheritdoc />
    public Task<FtdiEepromWriteResult> WriteAsync(FtdiDeviceDescriptor device,
        IReadOnlyList<byte> bytes, CancellationToken cancellationToken = default)
        => _service.WriteAsync(device, bytes, cancellationToken);

    /// <inheritdoc />
    public byte[] BuildImage(IReadOnlyList<byte> original, FtdiEepromConfiguration configuration,
        FtdiChipInfo info)
        => _service.BuildImage(original, configuration, info);

    /// <inheritdoc />
    public Task<FtdiEepromWriteResult> WriteUserAreaAsync(FtdiDeviceDescriptor device,
        IReadOnlyList<byte> image, IReadOnlyList<byte> userArea, CancellationToken cancellationToken = default)
        => _service.WriteUserAreaAsync(device, image, userArea, cancellationToken);
}