using Avalonia;
using Avalonia.Input;
using UotanStudio.Services;
using UotanStudio.ViewModels.Nodes;
using UotanStudio.Views.Controls;
using UotanStudio.Workflow.Nodes;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Views.Nodes;

/// <summary>
/// Canvas file drop: turns files dragged from the operating system into file-object nodes at the pointer.
/// <para>画布文件拖放：把从操作系统拖入的文件在指针处生成文件对象节点。</para>
/// </summary>
public partial class NodeEditorView
{
    private const string DropLogSource = "NodeEditorView";

    /// <summary>Upper bound of nodes one drop may create, so an accidental large folder cannot freeze the canvas.<para>单次拖放最多创建的节点数，避免误拖大目录卡住画布。</para></summary>
    private const int MaximumDropNodes = 256;

    /// <summary>Columns of the drop grid when several files arrive at once.<para>一次拖入多个文件时的网格列数上限。</para></summary>
    private const int DropGridColumns = 4;

    private const double DropGridSpacingX = 260;
    private const double DropGridSpacingY = 180;

    private CancellationTokenSource? _dropCancellation;

    /// <summary>
    /// Whether the payload is an operating-system file drop rather than the toolbox's node payload.
    /// <para>判断载荷是操作系统文件拖放而不是工具箱的节点载荷。</para>
    /// </summary>
    /// <param name="transfer">The drag payload to probe.<para>要探测的拖放数据。</para></param>
    /// <returns>True when the payload carries local files or folders.<para>载荷携带本地文件或目录时为 true。</para></returns>
    private static bool IsFileDropPayload(IDataTransfer transfer)
        => FileDropPaths.HasFilePayload(transfer, DropLogSource);

    /// <summary>
    /// Accepts an operating-system file drag over the canvas and clears any toolbox drop preview.
    /// <para>接受画布上的操作系统文件拖拽，并清除工具箱的拖放预览。</para>
    /// </summary>
    /// <param name="e">The drag arguments.<para>拖拽事件参数。</para></param>
    private void AcceptFileDragOver(DragEventArgs e)
    {
        HideNodeDropPreview();
        e.DragEffects = DragDropEffects.Copy;
        e.Handled = true;
    }

    /// <summary>
    /// Creates one file-object node per dropped file, or per file found directly inside a dropped folder, laid out on
    /// a grid around the pointer. Paths are read synchronously from the payload before the first await, because the
    /// transfer's storage items are only valid while the drop event is still being handled.
    /// <para>每个拖入文件，或每个直接位于拖入目录内的文件，在指针附近按网格生成一个文件对象节点。
    /// 路径在第一次 await 之前同步取自载荷，因为传输的存储项只在拖放事件处理期间有效。</para>
    /// </summary>
    /// <param name="e">The drop arguments.<para>拖放事件参数。</para></param>
    /// <returns>A task completing once the nodes exist or the drop was rejected.
    /// <para>节点创建完成或拖放被拒绝后完成的任务。</para></returns>
    private async Task HandleFileDropAsync(DragEventArgs e)
    {
        e.DragEffects = DragDropEffects.Copy;
        e.Handled = true;
        if (DataContext is not NodeEditorViewModel { CanEditGraph: true } vm)
        {
            return;
        }

        var paths = FileDropPaths.TryExtractPaths(e.DataTransfer, DropLogSource);
        var origin = ToNodeLocation(e.GetPosition(Editor), Editor.OffsetX, Editor.OffsetY);

        _dropCancellation?.Cancel();
        _dropCancellation?.Dispose();
        using var cancellation = new CancellationTokenSource();
        _dropCancellation = cancellation;
        var token = cancellation.Token;

        try
        {
            var files = await Task.Run(() => ExpandDroppedPaths(paths, token), token).ConfigureAwait(true);
            token.ThrowIfCancellationRequested();
            if (files.Count == 0)
            {
                LogService.Instance.Write(LogLevel.Warn, DropLogSource,
                    "The dropped payload contained no local files to turn into file objects.");
                vm.ExecutionStatus = LanguageService.Instance.GetString("Node_Drop_NoFiles");
                return;
            }

            AddFileObjectNodes(vm, files, origin);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
                                       or InvalidOperationException or ArgumentException)
        {
            LogService.Instance.Write(LogLevel.Error, DropLogSource, ex.Message);
            vm.ExecutionStatus = UserError.DescribeInner(ex);
        }
        finally
        {
            if (ReferenceEquals(_dropCancellation, cancellation))
            {
                _dropCancellation = null;
            }
        }
    }

    /// <summary>
    /// Expands the dropped paths into a bounded list of absolute file paths: files pass through, folders contribute
    /// their direct children only, and the result stops at <see cref="MaximumDropNodes"/> entries.
    /// <para>把拖入路径展开为有界的绝对文件路径列表：文件原样保留，目录只贡献其直接子文件，结果在
    /// <see cref="MaximumDropNodes"/> 项处停止。</para>
    /// </summary>
    /// <param name="paths">The paths read from the drag payload.<para>从拖放载荷读取的路径。</para></param>
    /// <param name="cancellationToken">Token cancelled when a newer drop supersedes this one.
    /// <para>被更新的拖放取代时取消的令牌。</para></param>
    /// <returns>The bounded file list.<para>有界的文件列表。</para></returns>
    private static IReadOnlyList<string> ExpandDroppedPaths(IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        var files = new List<string>(Math.Min(paths.Count, MaximumDropNodes));
        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (files.Count >= MaximumDropNodes)
            {
                break;
            }
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }
            if (File.Exists(path))
            {
                files.Add(Path.GetFullPath(path));
                continue;
            }
            if (!Directory.Exists(path))
            {
                continue;
            }
            foreach (var child in Directory.EnumerateFiles(path, "*", SearchOption.TopDirectoryOnly))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (files.Count >= MaximumDropNodes)
                {
                    break;
                }
                files.Add(child);
            }
        }
        return files;
    }

    /// <summary>
    /// Adds one file-object node per path on a grid anchored at the drop point and selects them.
    /// <para>以落点为基准按网格为每个路径添加一个文件对象节点并选中它们。</para>
    /// </summary>
    /// <param name="vm">The editor receiving the nodes.<para>接收节点的编辑器。</para></param>
    /// <param name="files">The absolute file paths to expose.<para>要暴露的绝对文件路径。</para></param>
    /// <param name="origin">The canvas location of the pointer.<para>指针在画布坐标中的位置。</para></param>
    private void AddFileObjectNodes(NodeEditorViewModel vm, IReadOnlyList<string> files, Point origin)
    {
        var columns = Math.Clamp((int)Math.Ceiling(Math.Sqrt(files.Count)), 1, DropGridColumns);
        var created = new List<FlowNodeViewModel>(files.Count);
        for (var index = 0; index < files.Count; index++)
        {
            if (DataContext is not NodeEditorViewModel { CanEditGraph: true } current || !ReferenceEquals(current, vm))
            {
                break;
            }
            var node = CreateFileObjectNode();
            node.Location = new Point(
                origin.X + ((index % columns) * DropGridSpacingX),
                origin.Y + ((index / columns) * DropGridSpacingY));
            if (node.Input.FirstOrDefault(port => string.Equals(port.PortId, "path", StringComparison.Ordinal)) is { } pathPort)
            {
                pathPort.InitialValue = files[index];
            }
            vm.AddNode(node, preserveLocation: true);
            created.Add(node);
        }
        if (created.Count > 0)
        {
            vm.SetSelection(created);
        }
    }

    /// <summary>
    /// Creates the file-object node through its registered descriptor, falling back to the direct factory when the
    /// catalog has not published it yet.
    /// <para>经已注册的描述符创建文件对象节点；目录尚未发布该类型时回退到直接工厂。</para>
    /// </summary>
    /// <returns>The new node instance.<para>新的节点实例。</para></returns>
    private static FlowNodeViewModel CreateFileObjectNode()
        => NodeFactoryRegistrar.Descriptors.FirstOrDefault(descriptor =>
                string.Equals(descriptor.TypeKey, FileObjectNodeViewModel.FileObjectTypeKey, StringComparison.Ordinal))?.Factory()
           ?? FileObjectNodeViewModel.CreateFileObjectNode();
}