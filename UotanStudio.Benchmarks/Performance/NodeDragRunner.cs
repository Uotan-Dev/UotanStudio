using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NodifyM.Avalonia.Controls;
using UotanStudio.Fonts;
using UotanStudio.Services;
using UotanStudio.ViewModels.Nodes;
using UotanStudio.Views.Nodes;
using UotanStudio.Workflow.Nodes;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Benchmarks.Performance;

/// <summary>Measures headless node canvas drag cost per pointer move across node, link and minimap counts.
/// <para>测量无头节点画布在不同节点、连线和小地图数量下每次指针移动的拖拽开销。</para>
/// </summary>
internal static class NodeDragRunner
{
    public static int Run(string[] args)
    {
        var options = NodeDragOptions.Parse(args);
        var fixture = new NodeDragUiFixture();
        var exitCode = 0;
        try
        {
            fixture.DispatchAsync(() =>
            {
                try
                {
                    exitCode = RunOnDispatcher(options);
                }
                catch (Exception error)
                {
                    Console.Error.WriteLine(error);
                    exitCode = 1;
                }

                return Task.CompletedTask;
            }, CancellationToken.None).GetAwaiter().GetResult();
        }
        finally
        {
            fixture.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        return exitCode;
    }

    private static int RunOnDispatcher(NodeDragOptions options)
    {
        InitializeServices();
        var editorModel = new NodeEditorViewModel { ShowMinimap = options.Minimap };
        var nodes = AddNodes(editorModel, options);
        AddConnections(editorModel, nodes, options);
        var view = new NodeEditorView { DataContext = editorModel };
        var window = new Window
        {
            Width = 1400,
            Height = 900,
            Content = view,
        };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        var editor = view.GetVisualDescendants().OfType<NodifyEditor>().First();
        editor.Zoom = 1;
        editor.OffsetX = 0;
        editor.OffsetY = 0;
        editor.ViewTranslateTransform.X = 0;
        editor.ViewTranslateTransform.Y = 0;
        editor.AllowAlign = !options.DisableAlign;
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var dragged = nodes[0];
        var nodeVisual = editor.GetVisualDescendants()
            .OfType<BaseNode>()
            .FirstOrDefault(visual => ReferenceEquals(visual.DataContext, dragged));
        if (nodeVisual is null || nodeVisual.Bounds.Width <= 0 || nodeVisual.Bounds.Height <= 0)
        {
            Console.Error.WriteLine("The first node did not realize a visual container.");
            window.Close();
            return 1;
        }

        var center = nodeVisual.TranslatePoint(
            new Point(Math.Min(24, nodeVisual.Bounds.Width / 3), Math.Min(10, nodeVisual.Bounds.Height / 4)), window);
        if (center is not { } press)
        {
            Console.Error.WriteLine("The first node has no window coordinate.");
            window.Close();
            return 1;
        }

        var startLocation = dragged.Location;
        var moveModifiers = RawInputModifiers.LeftMouseButton
            | (options.NoAlign ? RawInputModifiers.Shift : RawInputModifiers.None);
        window.MouseDown(press, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        for (var warmup = 0; warmup < options.WarmupMoves; warmup++)
        {
            window.MouseMove(PointAt(press, warmup, options.PendingBaseline), moveModifiers);
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
        }

        long layoutTicks = 0;
        var samples = new double[options.Moves];
        var allocationsStart = GC.GetAllocatedBytesForCurrentThread();
        var gen0Start = GC.CollectionCount(0);
        var gen1Start = GC.CollectionCount(1);
        var gen2Start = GC.CollectionCount(2);
        for (var move = 0; move < options.Moves; move++)
        {
            var point = PointAt(press, move, options.PendingBaseline);
            var tick = Stopwatch.GetTimestamp();
            window.MouseMove(point, moveModifiers);
            var layoutStart = Stopwatch.GetTimestamp();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var end = Stopwatch.GetTimestamp();
            samples[move] = (end - tick) * 1000.0 / Stopwatch.Frequency;
            layoutTicks += end - layoutStart;
        }

        var allocations = GC.GetAllocatedBytesForCurrentThread() - allocationsStart;
        var gen0 = GC.CollectionCount(0) - gen0Start;
        var gen1 = GC.CollectionCount(1) - gen1Start;
        var gen2 = GC.CollectionCount(2) - gen2Start;
        window.MouseUp(PointAt(press, options.Moves - 1, options.PendingBaseline), MouseButton.Left);
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var moved = dragged.Location - startLocation;
        var sorted = samples.OrderBy(sample => sample).ToArray();
        var p95 = sorted[Math.Clamp((int)Math.Ceiling(sorted.Length * 0.95) - 1, 0, sorted.Length - 1)];
        var summary = string.Create(CultureInfo.InvariantCulture,
            $"nodes={nodes.Count} links={editorModel.Connections.Count} minimap={options.Minimap} pending={options.PendingBaseline} noAlign={options.NoAlign} alignOff={options.DisableAlign} isolate={options.IsolateDrag} spread={options.Spread} moves={options.Moves} " +
            $"moved=({moved.X:F1},{moved.Y:F1}) avg_ms={samples.Average():F3} p95_ms={p95:F3} " +
            $"alloc_kb_per_move={allocations / 1024.0 / options.Moves:F2} gc0={gen0} gc1={gen1} gc2={gen2} " +
            $"layout_ms_per_move={layoutTicks * 1000.0 / Stopwatch.Frequency / options.Moves:F3} " +
            $"align_type={editor.AlignmentLine.GetType().Name}");
        Console.WriteLine(summary);
        window.Close();
        Dispatcher.UIThread.RunJobs();
        editorModel.Dispose();
        return options.PendingBaseline || (moved.X * moved.X) + (moved.Y * moved.Y) > 0.25 ? 0 : 1;
    }

    private static Point PointAt(Point origin, int index, bool pendingBaseline = false)
    {
        if (pendingBaseline)
        {
            return new Point(origin.X + (Math.Sin(index * 0.11) * 0.5), origin.Y + (Math.Cos(index * 0.11) * 0.5));
        }

        var angle = index * 0.11;
        return new Point(
            origin.X + (Math.Sin(angle) * 90),
            origin.Y + (Math.Cos(angle) * 60));
    }

    private static List<FlowNodeViewModel> AddNodes(NodeEditorViewModel editor, NodeDragOptions options)
    {
        var nodes = new List<FlowNodeViewModel>(options.Nodes);
        var columns = Math.Max(1, (int)Math.Round(Math.Sqrt(options.Nodes)));
        for (var index = 0; index < options.Nodes; index++)
        {
            var node = new FlowNodeViewModel("Node " + index, NodeCategory.Data);
            for (var port = 0; port < options.Inputs; port++)
            {
                node.Input.Add(new NodeConnectorViewModel
                {
                    Title = "In " + port,
                    PortType = NodePortType.Number,
                });
            }

            for (var port = 0; port < options.Outputs; port++)
            {
                node.Output.Add(new NodeConnectorViewModel
                {
                    Title = "Out " + port,
                    PortType = NodePortType.Number,
                });
            }

            node.Location = new Point(
                300 + ((index % columns) * (options.Spread ? 1200 : 260)) + ((index * 13) % 29),
                200 + ((index / columns) * (options.Spread ? 1200 : 180)) + ((index * 17) % 23));
            editor.AddNode(node, preserveLocation: true);
            nodes.Add(node);
        }

        return nodes;
    }

    private static void AddConnections(
        NodeEditorViewModel editor,
        IReadOnlyList<FlowNodeViewModel> nodes,
        NodeDragOptions options)
    {
        if (nodes.Count < 2 || options.Inputs == 0 || options.Outputs == 0)
        {
            return;
        }

        var isolate = options.IsolateDrag ? 1 : 0;
        var connectable = nodes.Count - isolate;
        if (connectable < 2)
        {
            return;
        }

        var usedTargets = new HashSet<NodeConnectorViewModel>();
        var count = Math.Min(options.Links, nodes.Count * Math.Min(options.Inputs, options.Outputs));
        for (var index = 0; index < count; index++)
        {
            var sourceNode = nodes[isolate + (index % connectable)];
            var targetNode = nodes[isolate + ((index + 1 + (index / connectable)) % connectable)];
            if (ReferenceEquals(sourceNode, targetNode))
            {
                targetNode = nodes[isolate + ((index + 2) % connectable)];
            }

            var target = targetNode.Input[(index / connectable) % targetNode.Input.Count];
            if (!usedTargets.Add(target))
            {
                target = targetNode.Input.FirstOrDefault(port => usedTargets.Add(port)) ?? target;
            }

            var source = sourceNode.Output[index % sourceNode.Output.Count];
            editor.Connections.Add(new NodeConnectionViewModel(source, target));
        }
    }

    private static void InitializeServices()
    {
        LanguageService.Instance.Initialize();
        LanguageService.Instance.ApplyLanguage("en-US");
        NodeFactoryRegistrar.RegisterAll();
        if (!ZstdEmbeddedFontCollection.FacesDecoded)
        {
            var faces = ZstdEmbeddedFontCollection.DecompressFaces();
            FontManager.Current.AddFontCollection(new ZstdEmbeddedFontCollection(faces));
            FontManager.Current.AddFontCollection(ZstdEmbeddedFontCollection.CreateMonospaceCollection());
            ZstdEmbeddedFontCollection.MarkFacesDecoded();
        }
    }

    private sealed record NodeDragOptions(
        int Nodes,
        int Links,
        int Inputs,
        int Outputs,
        int Moves,
        int WarmupMoves,
        bool Minimap,
        bool PendingBaseline,
        bool NoAlign,
        bool IsolateDrag,
        bool DisableAlign,
        bool Spread)
    {
        public static NodeDragOptions Parse(string[] args)
        {
            var nodes = 24;
            var links = 48;
            var inputs = 2;
            var outputs = 2;
            var moves = 120;
            var warmup = 12;
            var minimap = true;
            var pending = false;
            var noAlign = false;
            var isolate = false;
            var disableAlign = false;
            var spread = false;
            for (var index = 0; index < args.Length; index++)
            {
                var argument = args[index];
                if (argument == "--node-drag")
                {
                    continue;
                }

                if (argument == "--no-minimap")
                {
                    minimap = false;
                    continue;
                }

                if (argument == "--pending")
                {
                    pending = true;
                    continue;
                }

                if (argument == "--no-align")
                {
                    noAlign = true;
                    continue;
                }

                if (argument == "--isolate-drag")
                {
                    isolate = true;
                    continue;
                }

                if (argument == "--disable-align")
                {
                    disableAlign = true;
                    continue;
                }

                if (argument == "--spread")
                {
                    spread = true;
                    continue;
                }

                if (index + 1 >= args.Length)
                {
                    throw new ArgumentException("Missing value for " + argument);
                }

                var value = args[++index];
                switch (argument)
                {
                    case "--nodes":
                        nodes = int.Parse(value, CultureInfo.InvariantCulture);
                        break;
                    case "--links":
                        links = int.Parse(value, CultureInfo.InvariantCulture);
                        break;
                    case "--inputs":
                        inputs = int.Parse(value, CultureInfo.InvariantCulture);
                        break;
                    case "--outputs":
                        outputs = int.Parse(value, CultureInfo.InvariantCulture);
                        break;
                    case "--moves":
                        moves = int.Parse(value, CultureInfo.InvariantCulture);
                        break;
                    case "--warmup":
                        warmup = int.Parse(value, CultureInfo.InvariantCulture);
                        break;
                    default:
                        throw new ArgumentException("Unknown option " + argument);
                }
            }

            return new NodeDragOptions(
                Math.Max(1, nodes),
                Math.Max(0, links),
                Math.Max(1, inputs),
                Math.Max(1, outputs),
                Math.Max(1, moves),
                Math.Max(0, warmup),
                minimap,
                pending,
                noAlign,
                isolate,
                disableAlign,
                spread);
        }
    }
}

internal sealed class NodeDragUiFixture : IAsyncDisposable
{
    private readonly HeadlessUnitTestSession _session = HeadlessUnitTestSession.StartNew(typeof(UotanStudio.App));

    public Task DispatchAsync(Func<Task> action, CancellationToken token) => _session.Dispatch(() =>
    {
        var work = action();
        if (!work.IsCompleted)
        {
            using var finished = CancellationTokenSource.CreateLinkedTokenSource(token);
            _ = work.ContinueWith(_ => finished.Cancel(), CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            Dispatcher.UIThread.MainLoop(finished.Token);
        }

        return work;
    }, token).Unwrap();

    public ValueTask DisposeAsync() => _session.DisposeAsync();
}