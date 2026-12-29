using System.Collections.Concurrent;

namespace UotanStudio.Comm.Transports.Usb.Core;

internal static class UsbOpenFailures
{
    private const int MaximumEntries = 64;

    private static readonly ConcurrentDictionary<string, string> Details = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentQueue<string> Order = new();

    /// <summary>
    /// Retains the failure text for one device path.
    /// <para>为一条设备路径保留失败原文。</para>
    /// </summary>
    /// <param name="devicePath">The exact path the backend tried to open; blank paths are ignored.
    /// <para>后端尝试打开的精确路径；空白路径被忽略。</para></param>
    /// <param name="detail">The backend's own error text. <para>后端自己的错误原文。</para></param>
    internal static void Record(string? devicePath, string detail)
    {
        if (string.IsNullOrWhiteSpace(devicePath) || string.IsNullOrWhiteSpace(detail))
        {
            return;
        }

        Details[devicePath] = detail;
        Order.Enqueue(devicePath);
        while (Details.Count > MaximumEntries && Order.TryDequeue(out var oldest))
        {
            Details.TryRemove(oldest, out _);
        }
    }

    /// <summary>
    /// Returns the retained failure text for one device path.
    /// <para>返回某条设备路径保留的失败原文。</para>
    /// </summary>
    /// <param name="devicePath">The exact device path. <para>精确设备路径。</para></param>
    /// <returns>The recorded text, or <see langword="null"/> when nothing was recorded for that path.
    /// <para>已记录的原文；该路径没有记录时为 <see langword="null"/>。</para></returns>
    internal static string? TryGet(string? devicePath)
        => string.IsNullOrWhiteSpace(devicePath) ? null
            : Details.TryGetValue(devicePath, out var detail) ? detail : null;
}