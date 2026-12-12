namespace UotanStudio.Compress.Processor.Bzip2.Internal
{
    /// <summary>
    /// Raised when a bzip2 stream is malformed, truncated, or fails its block checksum.
    /// <para>当 bzip2 流格式错误、被截断或块校验和不匹配时抛出。</para>
    /// </summary>
    /// <remarks>
    /// Vendored from SharpZipLib 1.4.2 (MIT); the upstream type derived from <c>SharpZipBaseException</c>, which the
    /// vendored tree does not carry. The derivation here is <see cref="IOException"/> because every failure this
    /// codec reports means the input stream could not be decoded, which keeps existing IO catch sites valid.
    /// <para>vendored 自 SharpZipLib 1.4.2（MIT）；上游类型派生自 <c>SharpZipBaseException</c>，vendored 树不含该类型。
    /// 本类型派生自 <see cref="IOException"/>，因为本编解码器报告的失败都表示输入流无法解码，
    /// 既有的 IO 捕获点因此继续有效。</para>
    /// </remarks>
    internal sealed class BZip2Exception : IOException
    {
        /// <summary>Initialises a new instance without a message.
        /// <para>初始化不带消息的新实例。</para></summary>
        public BZip2Exception()
        {
        }

        /// <summary>Initialises a new instance with a message describing the failure.
        /// <para>用描述失败的消息初始化新实例。</para></summary>
        /// <param name="message">Text describing the failure. <para>描述失败的文本。</para></param>
        public BZip2Exception(string message)
            : base(message)
        {
        }

        /// <summary>Initialises a new instance with a message and the underlying failure.
        /// <para>用消息与底层失败初始化新实例。</para></summary>
        /// <param name="message">Text describing the failure. <para>描述失败的文本。</para></param>
        /// <param name="innerException">The failure that caused this one. <para>导致本异常的内层失败。</para></param>
        public BZip2Exception(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}