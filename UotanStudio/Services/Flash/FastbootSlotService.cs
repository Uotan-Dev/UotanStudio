using UotanStudio.Services.Devices;

namespace UotanStudio.Services.Flash;

/// <summary>Reads and changes the selected device's A/B active slot through its managed Fastboot session.<para>经由受管 Fastboot 会话读取并改换所选设备的 A/B 活动槽位。</para></summary>
public static class FastbootSlotService
{
    /// <summary>Reads the current active slot reported by the selected Fastboot device.<para>读取所选 Fastboot 设备上报的当前活动槽位。</para></summary>
    /// <param name="device">The Fastboot device to query.<para>要查询的 Fastboot 设备。</para></param>
    /// <param name="ct">Token cancelling the read.<para>用于取消读取的令牌。</para></param>
    /// <returns>The normalized slot identifier reported by the device: whitespace trimmed and one leading underscore stripped.<para>设备上报的归一化槽位标识：去除空白并剥离一个前导下划线。</para></returns>
    public static Task<string> GetCurrentSlotAsync(DetectedDevice device, CancellationToken ct)
    {
        if (device.Protocol != DeviceProtocolKind.Fastboot)
        {
            throw new ArgumentException("A Fastboot device is required.", nameof(device));
        }

        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            return App.DeviceMonitor.RunFastboot(device,
                session => NormalizeSlot(session.GetVariable("current-slot", useCache: false)), ct);
        }, ct);
    }

    /// <summary>Switches from a to b or b to a; devices without a recognized current slot are rejected.<para>在 a 与 b 之间切换，无法识别当前槽位的设备会被拒绝。</para></summary>
    /// <param name="device">The Fastboot device whose slot changes.<para>要改换槽位的 Fastboot 设备。</para></param>
    /// <param name="ct">Token cancelling the change.<para>用于取消改换的令牌。</para></param>
    /// <returns>The slot activated by the change.<para>本次改换激活的槽位。</para></returns>
    public static Task<string> SetOtherAsync(DetectedDevice device, CancellationToken ct)
    {
        if (device.Protocol != DeviceProtocolKind.Fastboot)
        {
            throw new ArgumentException("A Fastboot device is required.", nameof(device));
        }

        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            return App.DeviceMonitor.RunFastboot(device, session =>
            {
                var other = GetOtherSlot(session.GetVariable("current-slot", useCache: false));
                ct.ThrowIfCancellationRequested();
                session.SetActiveSlot(other).ThrowIfFailed();
                return other;
            }, ct);
        }, ct);
    }

    /// <summary>Sets the active slot to the specified slot.<para>将活动槽位设置为指定槽位。</para></summary>
    /// <param name="device">The Fastboot device whose slot changes.<para>要改换槽位的 Fastboot 设备。</para></param>
    /// <param name="slot">Target slot identifier (e.g., "a" or "b"); whitespace is trimmed and one leading underscore is stripped before use.<para>目标槽位标识（例如 "a" 或 "b"）；使用前去除空白并剥离一个前导下划线。</para></param>
    /// <param name="ct">Token cancelling the change.<para>用于取消改换的令牌。</para></param>
    /// <returns>The normalized slot activated by the change.<para>本次改换激活的归一化槽位。</para></returns>
    public static Task<string> SetActiveSlotAsync(DetectedDevice device, string slot, CancellationToken ct)
    {
        if (device.Protocol != DeviceProtocolKind.Fastboot)
        {
            throw new ArgumentException("A Fastboot device is required.", nameof(device));
        }

        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            var target = NormalizeSlot(slot);
            return App.DeviceMonitor.RunFastboot(device, session =>
            {
                ct.ThrowIfCancellationRequested();
                session.SetActiveSlot(target).ThrowIfFailed();
                return target;
            }, ct);
        }, ct);
    }

    /// <summary>Re-applies the currently active slot.<para>重新将当前活动槽位设为活动态。</para></summary>
    /// <param name="device">The Fastboot device whose slot is re-applied.<para>要重设当前槽位的 Fastboot 设备。</para></param>
    /// <param name="ct">Token cancelling the change.<para>用于取消改换的令牌。</para></param>
    /// <returns>The normalized active slot re-applied.<para>重新应用的归一化活动槽位。</para></returns>
    public static Task<string> ResetCurrentAsync(DetectedDevice device, CancellationToken ct)
    {
        if (device.Protocol != DeviceProtocolKind.Fastboot)
        {
            throw new ArgumentException("A Fastboot device is required.", nameof(device));
        }

        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            return App.DeviceMonitor.RunFastboot(device, session =>
            {
                var slot = NormalizeSlot(session.GetVariable("current-slot", useCache: false));
                ct.ThrowIfCancellationRequested();
                session.SetActiveSlot(slot).ThrowIfFailed();
                return slot;
            }, ct);
        }, ct);
    }

    /// <summary>
    /// Normalizes a device-reported slot value the way AOSP fastboot does: trims whitespace and removes one
    /// leading underscore so <c>_a</c> and <c>a</c> both become <c>a</c>.
    /// <para>按 AOSP fastboot 的方式归一化设备上报的槽位值：去除首尾空白并移除一个前导下划线，
    /// 使 <c>_a</c> 与 <c>a</c> 都变为 <c>a</c>。</para>
    /// </summary>
    /// <param name="slot">Raw slot value from <c>current-slot</c> or a caller; may be empty.
    /// <para>来自 <c>current-slot</c> 或调用方的原始槽位值；可为空。</para></param>
    /// <returns>The normalized slot value. <para>归一化后的槽位值。</para></returns>
    internal static string NormalizeSlot(string? slot)
    {
        var value = slot?.Trim() ?? string.Empty;
        return value.StartsWith('_') ? value[1..] : value;
    }

    /// <summary>
    /// Maps the normalized current slot <c>a</c> or <c>b</c> to the other one, rejecting unrecognized values.
    /// <para>把归一化后的当前槽位 <c>a</c> 或 <c>b</c> 映射到另一个槽位，并拒绝无法识别的值。</para>
    /// </summary>
    /// <param name="currentSlot">Raw value reported by <c>current-slot</c>. <para><c>current-slot</c> 上报的原始值。</para></param>
    /// <returns>The other slot, <c>a</c> or <c>b</c>. <para>另一个槽位（<c>a</c> 或 <c>b</c>）。</para></returns>
    /// <exception cref="InvalidOperationException">The normalized value is neither <c>a</c> nor <c>b</c>.
    /// <para>归一化后的值既不是 <c>a</c> 也不是 <c>b</c>。</para></exception>
    internal static string GetOtherSlot(string? currentSlot)
    {
        var slot = NormalizeSlot(currentSlot);
        return slot switch
        {
            "a" => "b",
            "b" => "a",
            _ => throw new InvalidOperationException($"Unrecognized active slot: {slot}")
        };
    }
}