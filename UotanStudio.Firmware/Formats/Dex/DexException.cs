namespace UotanStudio.Firmware.Formats.Dex;

internal sealed class DexException : Exception
{
    /// <summary>
    /// Creates a DEX exception.
    /// <para>创建 DEX 异常。</para>
    /// </summary>
    /// <param name="message">
    /// Message describing the violated DEX constraint.
    /// <para>描述所违反 DEX 约束的消息。</para>
    /// </param>
    public DexException(string message) : base(message)
    {
    }

    /// <summary>
    /// Creates a DEX exception with an inner exception.
    /// <para>创建带内部异常的 DEX 异常。</para>
    /// </summary>
    /// <param name="message">
    /// Message describing the violated DEX constraint.
    /// <para>描述所违反 DEX 约束的消息。</para>
    /// </param>
    /// <param name="inner">
    /// Earlier exception that triggered this failure, kept for diagnostics.
    /// <para>引发本次失败的先前异常，保留用于诊断。</para>
    /// </param>
    public DexException(string message, Exception inner) : base(message, inner)
    {
    }
}