namespace UotanStudio.Diagnostics;

/// <summary>
/// A stable, machine-readable failure identifier in the form <c>module.format.reason</c>, for example
/// <c>comp.lz4.magic_invalid</c>. The code is the contract: log analysis, tests and the localization table key off it
/// instead of the free-form English text.
/// <para>形如 <c>module.format.reason</c> 的稳定、机器可读失败标识，例如 <c>comp.lz4.magic_invalid</c>。错误码是契约：
/// 日志分析、测试与本地化表都以它为准，而不是自由格式的英文文本。</para>
/// </summary>
/// <param name="Value">The canonical code text, always lower-case and dot-separated.
/// <para>规范的错误码文本，始终小写并以点分隔。</para></param>
public readonly record struct ErrorCode(string Value)
{
    /// <summary>
    /// Creates a code from its three parts, lowering each part so codes stay comparable.
    /// <para>按三段创建错误码，逐段转小写以保证可比较。</para>
    /// </summary>
    /// <param name="module">Owning module, for example <c>comp</c>. <para>所属模块，例如 <c>comp</c>。</para></param>
    /// <param name="format">Format or subsystem, for example <c>lz4</c>. <para>格式或子系统，例如 <c>lz4</c>。</para></param>
    /// <param name="reason">Failure reason, for example <c>magic_invalid</c>. <para>失败原因，例如 <c>magic_invalid</c>。</para></param>
    /// <returns>The canonical code. <para>规范错误码。</para></returns>
    /// <exception cref="ArgumentException">A part is blank.
    /// <para>某一段为空。</para></exception>
    public static ErrorCode Create(string module, string format, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(module);
        ArgumentException.ThrowIfNullOrWhiteSpace(format);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return new ErrorCode($"{module.Trim().ToLowerInvariant()}.{format.Trim().ToLowerInvariant()}.{reason.Trim().ToLowerInvariant()}");
    }

    /// <summary>
    /// Returns the canonical code text. <para>返回规范错误码文本。</para>
    /// </summary>
    /// <returns>The code, or an empty string when this value is default.
    /// <para>错误码；该值为默认值时返回空串。</para></returns>
    public override string ToString() => Value ?? string.Empty;
}