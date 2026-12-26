using System.Globalization;
using Avalonia;
using UotanStudio.Pipeline.Projects;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// File object node: exposes one local file as a lazily opened, re-openable handle instead of its bytes. Execution
/// only probes existence and length; the artifact output opens a fresh file stream every time a consumer reads it,
/// so a large file never passes through memory.
/// <para>文件对象节点：把一个本地文件暴露为惰性打开、可多次重开的句柄而不是它的字节。执行时只探测文件是否存在与长度；
/// Artifact 输出在每次消费方读取时新开一条文件流，因此大文件从不经过内存。</para>
/// </summary>
/// <remarks>
/// The node never registers a runtime resource: <see cref="FileStreamArtifact.DisposeAsync"/> is a no-op because it owns
/// no staging file, so the handle stays valid for later runs and previews of the same graph.
/// <para>节点不登记运行期资源：<see cref="FileStreamArtifact.DisposeAsync"/> 不拥有暂存文件，因此是空操作，
/// 句柄在同一图的后续运行与预览中仍然有效。</para>
/// </remarks>
public sealed class FileObjectNodeViewModel : FlowNodeViewModel
{
    /// <summary>
    /// Stable node type key of the file object node.
    /// <para>文件对象节点的稳定类型键。</para>
    /// </summary>
    /// <value><c>Input.File</c>.<para>取值 <c>Input.File</c>。</para></value>
    public const string FileObjectTypeKey = "Input.File";

    private const string PathPortTitle = "Path";
    private const string DisplayNamePortTitle = "Display Name";

    /// <summary>
    /// Creates an empty file object node with the fallback title and the data category.
    /// <para>创建具有回退标题与数据分类的空文件对象节点。</para>
    /// </summary>
    public FileObjectNodeViewModel() : base("File", NodeCategory.Data)
    {
    }

    /// <summary>
    /// Creates the file object node that turns one path into a lazy stream artifact.
    /// <para>创建把一个路径转换为惰性流工件的文件对象节点。</para>
    /// </summary>
    /// <returns>The configured node instance. <para>配置完成的节点实例。</para></returns>
    public static FileObjectNodeViewModel CreateFileObjectNode()
    {
        var node = new FileObjectNodeViewModel
        {
            Location = new Point(100, 100),
            TypeKey = FileObjectTypeKey
        };
        node.Input.Add(new NodeConnectorViewModel
        {
            Title = PathPortTitle,
            PortId = "path",
            PortType = NodePortType.Path,
            IsRequired = true
        });
        node.Input.Add(new NodeConnectorViewModel
        {
            Title = DisplayNamePortTitle,
            PortId = "display-name",
            PortType = NodePortType.Text
        });
        node.Output.Add(new NodeConnectorViewModel { Title = "Path", PortId = "out-path", PortType = NodePortType.Path });
        node.Output.Add(new NodeConnectorViewModel { Title = "Name", PortId = "name", PortType = NodePortType.Text });
        node.Output.Add(new NodeConnectorViewModel { Title = "Size", PortId = "size", PortType = NodePortType.Number });
        node.Output.Add(new NodeConnectorViewModel
        {
            Title = "Artifact",
            PortId = "artifact",
            PortType = NodePortType.Artifact
        });
        return node;
    }

    /// <summary>
    /// Probes the file named by the Path input and publishes its path, display name, length and lazy artifact.
    /// <para>探测 Path 输入指定的文件，并输出其路径、显示名、长度与惰性工件。</para>
    /// </summary>
    /// <param name="context">The execution context supplying logging and cancellation.
    /// <para>提供日志与取消的执行上下文。</para></param>
    /// <returns>A task representing the synchronous probe. <para>表示同步探测的任务。</para></returns>
    /// <exception cref="InvalidOperationException">The Path input is missing or blank.
    /// <para>缺少 Path 输入或其为空白。</para></exception>
    /// <exception cref="FileNotFoundException">The file named by the Path input does not exist.
    /// <para>Path 输入指定的文件不存在。</para></exception>
    public override Task ExecuteAsync(INodeExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!string.Equals(TypeKey, FileObjectTypeKey, StringComparison.Ordinal))
        {
            return base.ExecuteAsync(context);
        }

        var token = context.CancellationToken;
        token.ThrowIfCancellationRequested();

        var requested = Convert.ToString(ReadInput(PathPortTitle), CultureInfo.InvariantCulture);
        if (string.IsNullOrWhiteSpace(requested))
        {
            throw new InvalidOperationException(
                "The Path input is required before a file object can be created.  创建文件对象前必须提供 Path 输入。");
        }

        var fullPath = Path.GetFullPath(requested.Trim());
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("The file object source file does not exist.", fullPath);
        }

        var info = new FileInfo(fullPath);
        var length = info.Length;
        if (length < 0)
        {
            throw new InvalidDataException("The file object reported a negative length.");
        }

        token.ThrowIfCancellationRequested();
        var displayName = ResolveDisplayName(ReadInput(DisplayNamePortTitle), info.Name);

        WriteOutput("Path", fullPath);
        WriteOutput("Name", displayName);
        WriteOutput("Size", (double)length);
        WriteOutput("Artifact", new FileStreamArtifact(fullPath));
        context.Log.Write(LogLevel.Info, Title,
            $"File object '{displayName}' ({length.ToString(CultureInfo.InvariantCulture)} bytes) at '{fullPath}'.  已创建文件对象。");
        return Task.CompletedTask;
    }

    private static string ResolveDisplayName(object? value, string fallback)
    {
        var text = Convert.ToString(value, CultureInfo.InvariantCulture);
        return string.IsNullOrWhiteSpace(text) ? fallback : text.Trim();
    }
}