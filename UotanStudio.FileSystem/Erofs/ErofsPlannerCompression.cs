namespace UotanStudio.FileSystem.Erofs;

internal static class ErofsPlannerCompression
{
    /// <summary>
    /// Encodes one candidate span with the planner's context.
    /// <para>用规划器的上下文编码一个候选跨度。</para>
    /// </summary>
    /// <param name="codec">Codec selection this probe encodes with, primary or secondary.
    /// <para>本次探测使用的编解码器选择，主或次。</para></param>
    /// <param name="options">Build options supplying the pcluster budget and codec defaults.
    /// <para>提供 pcluster 预算与编解码器默认值的构建选项。</para></param>
    /// <param name="context">Encoder state borrowed by the calling worker for the payload being planned, or
    /// <see langword="null"/> to allocate private state for this call.
    /// <para>调用工作者为正在规划的负载借用的编码器状态；为 <see langword="null"/> 时仅为本调用分配私有状态。</para></param>
    /// <param name="source">Buffer holding the candidate bytes. <para>存放候选字节的缓冲区。</para></param>
    /// <param name="sourceIndex">Offset in <paramref name="source"/> where the candidate starts.
    /// <para><paramref name="source"/> 中候选的起始偏移。</para></param>
    /// <param name="sourceLength">Candidate length in bytes. <para>候选的字节长度。</para></param>
    /// <param name="target">Buffer receiving the encoded frame. <para>接收编码帧的缓冲区。</para></param>
    /// <param name="targetLength">Destination capacity in bytes. <para>目标容量（字节）。</para></param>
    /// <returns>The encoded length, or <c>0</c> when the frame does not fit the destination.
    /// <para>编码长度；帧放不进目标时为 <c>0</c>。</para></returns>
    internal static int Compress(ErofsCodec codec, ErofsOptions options, ErofsEncoderContext? context,
        byte[] source, int sourceIndex, int sourceLength, byte[] target, int targetLength)
        => ErofsCompression.AlgorithmCompress(codec, options, context, source, sourceIndex, sourceLength, target, 0, targetLength);
}