using UotanStudio.Pipeline.Projects;
using UotanStudio.Scripting;
using UotanStudio.Services.Interactions;
using UotanStudio.Services.Patching;
using UotanStudio.Services.Ui.Workspace;

namespace UotanStudio.Workflow.Execution;

/// <summary>Controls how the workflow engine handles a node failure.<para>控制工作流引擎如何处理节点失败。</para></summary>
public enum ExecutionFailurePolicy
{
    /// <summary>Record the failure and continue executing independent downstream nodes.<para>记录失败并继续执行独立的下游节点。</para></summary>
    Continue,

    /// <summary>Skip every downstream dependent of the failed node.<para>跳过失败节点的每个下游依赖。</para></summary>
    SkipDependents,

    /// <summary>Stop the workflow as soon as the first node fails.<para>首个节点失败即停止工作流。</para></summary>
    FailFast
}

/// <summary>Execution policy supplied to <see cref="NodeExecutionEngine.ExecuteAsync"/>.<para>供给执行引擎的执行策略。</para></summary>
public sealed record NodeExecutionOptions
{
    public IWorkflowDocuments? Documents { get; init; }

    /// <summary>Optional host operations exposed to sandboxed JavaScript nodes.
    /// <para>暴露给沙箱 JavaScript 节点的可选宿主操作。</para></summary>
    public IScriptHost? ScriptHost { get; init; }
    internal IReadOnlyDictionary<string, bool>? EntryActivation { get; init; }
    /// <summary>Declarative interaction service available to this execution.<para>本次执行可用的声明式交互服务。</para></summary>
    /// <value>The interaction service instance.<para>交互服务实例。</para></value>
    public IWorkflowInteractionService Interactions { get; init; } = UnsupportedWorkflowInteractionService.Instance;

    /// <summary>Gets the failure policy. The default blocks dependents but preserves independent branches.<para>获取失败策略，默认阻断依赖但保留独立分支。</para></summary>
    /// <value>The configured failure policy.<para>已配置的失败策略。</para></value>
    public ExecutionFailurePolicy FailurePolicy { get; init; } = ExecutionFailurePolicy.SkipDependents;

    /// <summary>Executes only preview-safe nodes and discards patch effects after validation.<para>仅执行预览安全节点，并在校验后丢弃补丁效果。</para></summary>
    /// <value>Whether preview mode is enabled.<para>是否启用预览模式。</para></value>
    public bool Preview { get; init; }

    /// <summary>Package-local resources available to this graph, overridden by nested composites.<para>本图可用的包内资源，由嵌套复合节点覆盖。</para></summary>
    /// <value>The package-local resource set.<para>包内资源集合。</para></value>
    public VisualPluginPackage? Package { get; init; }

    /// <summary>Optional validation of the current dependency scope.<para>对当前依赖范围的可选校验。</para></summary>
    /// <value>Delegate returning the validated dependency names.<para>返回已校验依赖名称的委托。</para></value>
    public Func<IReadOnlyList<string>>? ValidatePackage { get; init; }

    internal PatchRun? SharedPatches { get; init; }
}