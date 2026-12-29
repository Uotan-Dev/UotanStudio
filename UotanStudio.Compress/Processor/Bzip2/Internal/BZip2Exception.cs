// The BZip2 implementation is distributed under the MIT license.
// BZip2 实现按 MIT 许可分发。

namespace UotanStudio.Compress.Processor.Bzip2.Internal
{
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