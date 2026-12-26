using UotanStudio.Comm.Transports.Abstractions;

namespace UotanStudio.Comm.Protocols.Fastboot.Transport;

/// <summary>
/// Marks a fastboot carrier whose read is a request-response exchange rather than a byte stream.
/// <para>标记其读取是请求-应答交换而非字节流的 fastboot carrier。</para>
/// </summary>
/// <remarks>
/// This is a type marker only; it does not change the public <see cref="ICommTransport"/> contract.
/// The fastboot UDP carrier sends a fresh request and waits for its matching reply on every read, and its
/// retries repeat that request; the TCP carrier reads from a continuous framed stream. Protocol code may
/// use this marker to distinguish those semantics without casting to a concrete carrier and without
/// changing the generic transport abstraction shared with USB and serial links.
/// <para>本接口只是类型标记，不改变公共 <see cref="ICommTransport"/> 契约。fastboot UDP carrier 每次
/// 读取都发送一个新请求并等待与之匹配的应答，其重试会重发该请求；TCP carrier 则从连续的分帧流中读取。
/// 协议代码可以据此区分两种语义，而不必强转为具体 carrier，也不必改动与 USB、串口共享的通用传输抽象。</para>
/// </remarks>
public interface IRequestResponseCarrier
{
    /// <summary>
    /// Gets whether a read consumes a request and its matching reply instead of continuing a byte stream.
    /// <para>获取一次读取是否消耗一个请求及其匹配应答，而不是继续读取字节流。</para>
    /// </summary>
    /// <value><see langword="true"/> for request-response carriers; implementations of this marker always
    /// return <see langword="true"/>. <para>请求-应答 carrier 恒为 <see langword="true"/>；本标记的实现
    /// 始终返回 <see langword="true"/>。</para></value>
    bool IsRequestResponse => true;
}

/// <summary>Allows cancellation while waiting for an acknowledgement or a reply.
/// <para>允许在等待确认或应答时取消。</para></summary>
internal interface ICancellableFastbootCarrier : IRequestResponseCarrier
{
    int Read(byte[] buffer, int offset, int length, int timeoutMs, CancellationToken cancellationToken);
    long Write(byte[] data, int offset, int length, int timeoutMs, CancellationToken cancellationToken);
}