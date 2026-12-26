using System.Globalization;
using Avalonia;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Directory enumeration node: produces a bounded, path-sorted list of files under a directory using a
/// simple wildcard pattern.
/// <para>目录枚举节点：按简单通配符模式列出目录下的文件，产出有界且按路径排序的列表。</para>
/// </summary>
public sealed class DirectoryListNodeViewModel : FlowNodeViewModel
{
    private const int MaxFileCount = 10_000;

    /// <summary>
    /// Creates a directory-list node with the specified display title.
    /// <para>创建具有指定显示标题的目录列表节点。</para>
    /// </summary>
    /// <param name="title">The display title of the node. <para>节点的显示标题。</para></param>
    public DirectoryListNodeViewModel(string title) : base(title, NodeCategory.Data)
    {
    }

    /// <summary>
    /// Creates the directory-to-list node with a default wildcard and non-recursive enumeration.
    /// <para>创建目录到列表节点，默认通配符为非递归枚举。</para>
    /// </summary>
    /// <returns>The configured node instance. <para>配置完成的节点实例。</para></returns>
    public static FlowNodeViewModel CreateDirectoryListNode()
    {
        var node = new DirectoryListNodeViewModel("Directory to List")
        {
            Location = new Point(100, 100),
            TypeKey = "Data.List.FromDirectory"
        };
        node.Input.Add(new NodeConnectorViewModel
        {
            Title = "Directory",
            PortType = NodePortType.Path,
            IsDirectoryPath = true,
            IsRequired = true
        });
        node.Input.Add(new NodeConnectorViewModel { Title = "Pattern", PortType = NodePortType.Text, InitialValue = "*" });
        node.Input.Add(new NodeConnectorViewModel { Title = "Recursive", PortType = NodePortType.Boolean, InitialValue = false });
        node.Output.Add(new NodeConnectorViewModel { Title = "List", PortType = NodePortType.List });
        node.Output.Add(new NodeConnectorViewModel { Title = "Count", PortType = NodePortType.Number });
        return node;
    }

    /// <summary>
    /// Enumerates at most <c>10000</c> matching files, sorts them by path and writes the list and its count.
    /// <para>最多枚举 <c>10000</c> 个匹配文件，按路径排序后写入列表与计数。</para>
    /// </summary>
    /// <param name="context">The execution context. <para>执行上下文。</para></param>
    /// <returns>A task representing the asynchronous execution. <para>表示异步执行的任务。</para></returns>
    /// <exception cref="DirectoryNotFoundException">The directory does not exist. <para>目录不存在。</para></exception>
    public override Task ExecuteAsync(INodeExecutionContext context)
    {
        try
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (!string.Equals(TypeKey, "Data.List.FromDirectory", StringComparison.Ordinal))
            {
                return base.ExecuteAsync(context);
            }

            ExecuteDirectoryList(context);
            context.CancellationToken.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            context.Log.Write(LogLevel.Error, Title,
                $"Failed to enumerate directory: {ex.Message}  枚举目录失败。");
            throw;
        }
    }

    private void ExecuteDirectoryList(INodeExecutionContext context)
    {
        var directory = Convert.ToString(ReadInput("Directory"), CultureInfo.InvariantCulture);
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new InvalidDataException("The Directory input is required.");
        }

        var fullPath = Path.GetFullPath(directory);
        if (!Directory.Exists(fullPath))
        {
            throw new DirectoryNotFoundException($"The directory does not exist: {fullPath}");
        }

        var pattern = Convert.ToString(ReadInput("Pattern"), CultureInfo.InvariantCulture);
        if (string.IsNullOrWhiteSpace(pattern))
        {
            pattern = "*";
        }

        var recursive = NodeDataUtil.ToBool(ReadInput("Recursive"));
        var searchOption = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        var paths = new List<string>();
        foreach (var path in Directory.EnumerateFiles(fullPath, pattern, searchOption))
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (paths.Count >= MaxFileCount)
            {
                break;
            }
            paths.Add(path);
        }

        paths.Sort(StringComparer.Ordinal);
        var items = paths.Select(static path => (object?)path).ToList();
        WriteOutput("List", (IReadOnlyList<object?>)items);
        WriteOutput("Count", (double)items.Count);
        context.Log.Write(LogLevel.Info, Title,
            $"Enumerated {items.Count} file(s) from '{fullPath}' with pattern '{pattern}'.  已从目录枚举文件。");
    }
}