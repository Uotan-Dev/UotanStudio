using UotanStudio.Pipeline.Projects;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Streaming output endpoint convention for the data-domain nodes. A payload that must not be materialized is written
/// to a staging file under the host temporary root and published as a <see cref="StreamArtifact"/>: the execution
/// context owns it through <see cref="INodeExecutionContext.RegisterResource"/>, deletes the staging file when the run
/// ends or restarts, and downstream nodes open it through <see cref="NodeDataUtil.OpenRead"/> instead of holding bytes.
/// A node never returns a bare <c>byte[]</c> for a payload it chose to stream.
/// <para>数据域节点的流式输出端点约定。不得整体物化的载荷写入主机临时根下的暂存文件，并以 <see cref="StreamArtifact"/>
/// 的形式发布：执行上下文通过 <see cref="INodeExecutionContext.RegisterResource"/> 持有它，在运行结束或重跑时删除暂存文件，
/// 下游节点经 <see cref="NodeDataUtil.OpenRead"/> 打开它而不是持有字节。节点对自己选择流式处理的载荷绝不返回裸 <c>byte[]</c>。</para>
/// </summary>
internal static class StreamOutputPump
{
    /// <summary>
    /// Determines whether a port value must be handled through this endpoint.
    /// <para>判断端口值是否必须经本端点处理。</para>
    /// </summary>
    /// <param name="value">The port value. <para>端口值。</para></param>
    /// <returns><see langword="true"/> when the value carries a stream, an artifact, or a file above the in-memory limit.
    /// <para>值承载流、工件或超过内存上限的文件时为 <see langword="true"/>。</para></returns>
    internal static bool ShouldStream(object? value) => NodeDataUtil.RequiresStreaming(value);

    /// <summary>
    /// Stages a produced payload and hands its lifetime to the execution context.
    /// <para>暂存产出的载荷并把其生命周期交给执行上下文。</para>
    /// </summary>
    /// <param name="context">The execution context that owns the artifact. <para>拥有该工件的执行上下文。</para></param>
    /// <param name="purpose">Short purpose tag embedded in the staging file name.
    /// <para>嵌入暂存文件名中的简短用途标签。</para></param>
    /// <param name="producer">Writes the payload to the staging stream. <para>把载荷写入暂存流。</para></param>
    /// <returns>The published artifact. <para>已发布的工件。</para></returns>
    /// <exception cref="InvalidOperationException">The execution context does not own runtime resources, so the staging
    /// file cannot be given a lifetime. <para>执行上下文不拥有运行期资源，无法给暂存文件一个生命周期。</para></exception>
    internal static StreamArtifact Publish(INodeExecutionContext context, string purpose,
        Action<Stream, CancellationToken> producer)
    {
        var artifact = NodeDataUtil.StageOutput(purpose, producer, context.CancellationToken);
        try
        {
            context.RegisterResource(artifact);
        }
        catch (NotSupportedException)
        {
            NodeDataUtil.DiscardArtifact(artifact);
            throw new InvalidOperationException(
                "A streamed node output requires an execution context that owns runtime resources.");
        }
        catch
        {
            NodeDataUtil.DiscardArtifact(artifact);
            throw;
        }

        return artifact;
    }

    /// <summary>
    /// Copies a whole port payload into a staging stream, opening the source for this copy only.
    /// <para>把整个端口载荷复制到暂存流，源只会在本次复制期间打开并关闭。</para>
    /// </summary>
    /// <param name="value">The port value to copy. <para>要复制的端口值。</para></param>
    /// <param name="target">The staging stream. <para>暂存流。</para></param>
    /// <param name="missingMessage">Message raised when the value carries no payload.
    /// <para>值不承载载荷时抛出的消息。</para></param>
    /// <param name="cancellationToken">Cancels the copy between blocks. <para>在块之间取消复制。</para></param>
    /// <returns>The number of bytes copied. <para>已复制的字节数。</para></returns>
    /// <exception cref="InvalidDataException">The value carries no payload. <para>值不承载载荷。</para></exception>
    internal static long CopyPayload(object? value, Stream target, string missingMessage,
        CancellationToken cancellationToken)
    {
        using var source = NodeDataUtil.OpenRead(value) ?? throw new InvalidDataException(missingMessage);
        return NodeDataUtil.CopyChunked(source, target, cancellationToken);
    }
}