namespace UotanStudio.Comm.Devices.Commands;

/// <summary>
/// Outcome of one submitted command, carrying the peer's own captured streams.
/// <para>一条已提交指令的结果，携带对端自己捕获的流。</para>
/// </summary>
/// <param name="Succeeded">Whether the command ran and returned. <para>命令是否执行并返回。</para></param>
/// <param name="ExitCode">The peer's exit code, or <c>-1</c> when it reported none.
/// <para>对端的退出码；对端未报告时为 <c>-1</c>。</para></param>
/// <param name="StandardOutput">Captured standard output text. <para>捕获的标准输出文本。</para></param>
/// <param name="StandardError">Captured standard error text. <para>捕获的标准错误文本。</para></param>
/// <param name="Failure">Why the command could not run; <see langword="null"/> on success.
/// <para>命令无法执行的原因；成功时为 <see langword="null"/>。</para></param>
public sealed record DeviceCommandResult(bool Succeeded, int ExitCode, string StandardOutput,
    string StandardError, string? Failure = null)
{
    /// <summary>Builds a failure that never ran on the device. <para>构造一个未在设备上执行的失败结果。</para></summary>
    /// <param name="failure">Why it could not run. <para>无法执行的原因。</para></param>
    /// <returns>A failed result with no output. <para>无输出的失败结果。</para></returns>
    public static DeviceCommandResult Failed(string failure)
        => new(false, -1, string.Empty, string.Empty, failure);
}