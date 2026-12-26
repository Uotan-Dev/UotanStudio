using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Services.Sessions;
using UotanStudio.Comm.Protocols.WindowsPhone;

namespace UotanStudio.Comm.Devices.BringUp;

/// <summary>
/// Registration-order policy registry. Registration is an explicit array so the composition stays trim- and
/// NativeAOT-safe: nothing is discovered by reflection or assembly scanning.
/// <para>按注册顺序的拉取策略注册表。注册是显式数组，因此组装保持裁剪与 NativeAOT 安全：不通过反射或程序集
/// 扫描发现任何东西。</para>
/// </summary>
internal sealed class DeviceBringUpPolicyRegistry : IDeviceBringUpPolicyRegistry
{
    /// <summary>
    /// The process-wide registry built from the session factories that carry a bring-up policy. The policies themselves
    /// live beside the factories, so adding a protocol with a policy needs one registration in
    /// <see cref="DefaultDeviceSessionFactories.All"/> and no edit here.
    /// <para>由携带拉起策略的会话工厂构成的进程级注册表。策略本身与工厂相邻，因此新增带策略的协议只需在
    /// <see cref="DefaultDeviceSessionFactories.All"/> 中注册一次，无需改动此处。</para>
    /// </summary>
    internal static DeviceBringUpPolicyRegistry Default { get; } = new(
        DefaultDeviceSessionFactories.All
            .Select(static factory => factory switch
            {
                EdlDeviceSessionFactory edl => edl.BringUpPolicy,
                MtkDeviceSessionFactory mtk => mtk.BringUpPolicy,
                DiagnosticDeviceSessionFactory diagnostic => diagnostic.BringUpPolicy,
                SunxiDeviceSessionFactory sunxi => sunxi.BringUpPolicy,
                UnisocDeviceSessionFactory unisoc => unisoc.BringUpPolicy,
                AmlogicDeviceSessionFactory amlogic => amlogic.BringUpPolicy,
                WindowsPhoneDeviceSessionFactory windowsPhone => windowsPhone.BringUpPolicy,
                IpOverUsbDeviceSessionFactory ipOverUsb => ipOverUsb.BringUpPolicy,
                _ => null
            })
            .Where(static policy => policy is not null)
            .Select(static policy => policy!)
            .ToArray());

    private readonly Dictionary<string, IDeviceBringUpPolicy> _byToken;

    /// <summary>Builds a registry over an explicit policy set.
    /// <para>在显式策略集合之上构建注册表。</para></summary>
    /// <param name="policies">Policies to register; a duplicate token fails instead of silently overwriting.
    /// <para>要注册的策略；重复标记会失败而不是静默覆盖。</para></param>
    /// <exception cref="ArgumentException">A policy carries a blank or duplicate token.
    /// <para>某个策略携带空白或重复的标记。</para></exception>
    internal DeviceBringUpPolicyRegistry(IReadOnlyList<IDeviceBringUpPolicy> policies)
    {
        ArgumentNullException.ThrowIfNull(policies);
        All = [.. policies];
        _byToken = new Dictionary<string, IDeviceBringUpPolicy>(policies.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var policy in policies)
        {
            if (string.IsNullOrWhiteSpace(policy.ProtocolToken))
            {
                throw new ArgumentException("A bring-up policy must carry a non-blank protocol token.", nameof(policies));
            }

            if (!_byToken.TryAdd(policy.ProtocolToken, policy))
            {
                throw new ArgumentException(
                    $"Two bring-up policies claim the protocol token '{policy.ProtocolToken}'.", nameof(policies));
            }
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<IDeviceBringUpPolicy> All { get; }

    /// <inheritdoc/>
    public IDeviceBringUpPolicy? Find(string? protocolToken)
        => string.IsNullOrWhiteSpace(protocolToken) ? null : _byToken.GetValueOrDefault(protocolToken.Trim());

    /// <inheritdoc/>
    public IDeviceBringUpPolicy? Find(ProtocolId? protocol)
        => protocol is { } id && _byToken.GetValueOrDefault(id.Value) is { } policy ? policy : null;

    /// <inheritdoc/>
    public bool SupportsSerialTransport(string? protocolToken)
        => Find(protocolToken) is { SupportsSerialTransport: true };

    /// <inheritdoc/>
    public bool SupportsSerialTransport(ProtocolId? protocol)
        => Find(protocol) is { SupportsSerialTransport: true };
}