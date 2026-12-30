using Avalonia.Collections;

namespace UotanStudio.Views.Nodes;

/// <summary>Holds the alignment guides produced by the node canvas during one drag move for the lightweight guide layer.
/// <para>保存一次拖动移动期间节点画布生成的对齐辅助线，供轻量辅助线层绘制。</para>
/// </summary>
internal sealed class CoalescedAlignmentLineList : AvaloniaList<object>
{
    private readonly List<object> _pending = [];

    /// <summary>Gets the current guides. <para>获取当前辅助线。</para></summary>
    public IReadOnlyList<object> Guides => _pending;

    /// <summary>Raised after a drag move finishes staging guides. <para>拖动移动完成辅助线暂存后触发。</para></summary>
    public event EventHandler? Changed;

    /// <inheritdoc />
    public override void Clear()
    {
        _pending.Clear();
    }

    /// <inheritdoc />
    public override void Add(object item)
    {
        _pending.Add(item);
    }

    /// <summary>Publishes the staged guides to the guide layer. <para>将暂存的辅助线发布给辅助线层。</para></summary>
    public void Commit()
    {
        Changed?.Invoke(this, EventArgs.Empty);
    }
}