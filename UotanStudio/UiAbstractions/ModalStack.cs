namespace UotanStudio.UiAbstractions;

/// <summary>
/// One surface recorded by a <see cref="ModalStack{T}"/>, with the kind it was presented as and the
/// layer that kind occupies.
/// <para><see cref="ModalStack{T}"/> 记录的一个表面，附带其呈现类型与该类型所占据的层。</para>
/// </summary>
/// <typeparam name="T">The token type identifying a presented surface. <para>标识已呈现表面的标记类型。</para></typeparam>
/// <param name="Item">The token supplied when the surface was pushed. <para>压入该表面时提供的标记。</para></param>
/// <param name="Kind">The presentation kind the surface was opened with. <para>打开该表面时使用的呈现类型。</para></param>
/// <param name="Layer">The layer resolved from <paramref name="Kind"/>. <para>由 <paramref name="Kind"/> 解析出的层。</para></param>
public readonly record struct ModalEntry<T>(T Item, PresentKind Kind, PresentLayer Layer) where T : class;

/// <summary>
/// Layered modal stack model: tracks which surfaces are open, in which layer they sit and whether the
/// workspace underneath them is still interactive.
/// <para>分层模态栈模型：跟踪哪些表面处于打开状态、它们位于哪一层，以及其下方的工作区是否仍可交互。</para>
/// </summary>
/// <typeparam name="T">
/// The token type identifying a presented surface; use <see cref="IPresentable"/> when the token is
/// the surface itself. The stack never inspects the token, which keeps this model free of any UI
/// toolkit dependency and directly unit-testable.
/// <para>标识已呈现表面的标记类型；当标记就是表面本身时使用 <see cref="IPresentable"/>。
/// 该栈从不检查标记内容，因此本模型不依赖任何 UI 工具包，可直接单元测试。</para>
/// </typeparam>
/// <remarks>Tracks sheets on L1, modal cards and child windows on L2, and pages on L3. The highest nonempty layer supplies the top entry. Use only on the owning UI thread.
/// <para>分层与阻断语义由 <see cref="PresentKindExtensions"/> 统一定义：L1 承载 Sheet、L2 承载 ModalCard 与 ChildWindow、L3 承载 Page。层内按后进先出排序，<see cref="CurrentTop"/> 取最高非空层 的栈顶。该类型不是线程安全的，只在呈现表面所属的 UI 线程上使用。</para></remarks>
public sealed class ModalStack<T> where T : class
{
    private readonly List<ModalEntry<T>>[] _layers = [[], [], []];

    /// <summary>
    /// Gets the number of surfaces currently tracked across all layers.
    /// <para>获取当前在所有层中被跟踪的表面数量。</para>
    /// </summary>
    /// <value>The total count; 0 when nothing is presented.<para>总数；未呈现任何表面时为 0。</para></value>
    public int Count => _layers[0].Count + _layers[1].Count + _layers[2].Count;

    /// <summary>
    /// Gets a value indicating whether no surface is tracked.
    /// <para>获取一个值，指示当前没有跟踪任何表面。</para>
    /// </summary>
    /// <value><see langword="true"/> when <see cref="Count"/> is 0.<para><see cref="Count"/> 为 0 时返回 <see langword="true"/>。</para></value>
    public bool IsEmpty => Count == 0;

    /// <summary>
    /// Gets the surface the user is currently facing: the top of the highest non-empty layer.
    /// <para>获取用户当前正对的表面：最高非空层的栈顶。</para>
    /// </summary>
    /// <value>
    /// The topmost entry, or <see langword="null"/> when the stack is empty.
    /// <para>最上层条目；栈为空时为 <see langword="null"/>。</para>
    /// </value>
    public ModalEntry<T>? CurrentTop
    {
        get
        {
            for (var layer = _layers.Length - 1; layer >= 0; layer--)
            {
                var stack = _layers[layer];
                if (stack.Count > 0)
                {
                    return stack[stack.Count - 1];
                }
            }

            return null;
        }
    }

    /// <summary>
    /// Gets a value indicating whether input reaches the workspace underneath the presented surfaces.
    /// <para>获取一个值，指示输入是否可以到达已呈现表面下方的工作区。</para>
    /// </summary>
    /// <value>
    /// <see langword="true"/> when no tracked surface blocks the background (only child windows and
    /// tool surfaces are open, or nothing at all); <see langword="false"/> as soon as one blocking
    /// surface (sheet, modal card or page) is open in any layer.
    /// <para>没有跟踪中的表面阻断背景（仅打开子窗与工具表面，或什么都没打开）时为 <see langword="true"/>；
    /// 只要任一层存在阻断背景的表面（Sheet、模态卡片或页面）即为 <see langword="false"/>。</para>
    /// </value>
    public bool IsBackgroundInteractive
    {
        get
        {
            foreach (var stack in _layers)
            {
                foreach (var entry in stack)
                {
                    if (entry.Kind.BlocksBackground())
                    {
                        return false;
                    }
                }
            }

            return true;
        }
    }

    /// <summary>
    /// Pushes a surface onto the layer its kind belongs to, making it the top of that layer.
    /// <para>把表面压入其类型所属的层，使其成为该层的栈顶。</para>
    /// </summary>
    /// <param name="item">The token identifying the surface. <para>标识该表面的标记。</para></param>
    /// <param name="kind">The presentation kind, which decides the layer. <para>呈现类型，用于决定层。</para></param>
    /// <returns>The recorded entry, so the caller can inspect the resolved layer. <para>被记录的条目，供调用方检查解析出的层。</para></returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="item"/> is <see langword="null"/>.<para><paramref name="item"/> 为 <see langword="null"/> 时抛出。</para></exception>
    public ModalEntry<T> Push(T item, PresentKind kind)
    {
        ArgumentNullException.ThrowIfNull(item);
        var entry = new ModalEntry<T>(item, kind, kind.ToLayer());
        _layers[LayerIndex(entry.Layer)].Add(entry);
        return entry;
    }

    /// <summary>
    /// Removes the surface the user is currently facing, which must be the top of the highest
    /// non-empty layer.
    /// <para>移除用户当前正对的表面，即最高非空层的栈顶。</para>
    /// </summary>
    /// <param name="removed">The removed entry, or <see langword="default"/> when the stack was empty.<para>被移除的条目；栈为空时为 <see langword="default"/>。</para></param>
    /// <returns><see langword="true"/> when an entry was removed.<para>确有条目被移除时返回 <see langword="true"/>。</para></returns>
    public bool Pop(out ModalEntry<T> removed)
    {
        for (var layer = _layers.Length - 1; layer >= 0; layer--)
        {
            var stack = _layers[layer];
            if (stack.Count > 0)
            {
                removed = stack[stack.Count - 1];
                stack.RemoveAt(stack.Count - 1);
                return true;
            }
        }

        removed = default;
        return false;
    }

    /// <summary>
    /// Removes a specific surface wherever it sits, without requiring it to be the current top.
    /// <para>移除指定的表面，无论其位于何处，不要求它处于栈顶。</para>
    /// </summary>
    /// <param name="item">The token identifying the surface. <para>标识该表面的标记。</para></param>
    /// <param name="removed">The removed entry, or <see langword="default"/> when it was not tracked.<para>被移除的条目；未被跟踪时为 <see langword="default"/>。</para></param>
    /// <returns><see langword="true"/> when the surface was tracked and has been removed.<para>表面原本被跟踪且已被移除时返回 <see langword="true"/>。</para></returns>
    public bool Remove(T item, out ModalEntry<T> removed)
    {
        ArgumentNullException.ThrowIfNull(item);
        foreach (var stack in _layers)
        {
            for (var index = stack.Count - 1; index >= 0; index--)
            {
                if (!ReferenceEquals(stack[index].Item, item))
                {
                    continue;
                }

                removed = stack[index];
                stack.RemoveAt(index);
                return true;
            }
        }

        removed = default;
        return false;
    }

    /// <summary>
    /// Raises a tracked surface to the top of its own layer, leaving the other layers untouched.
    /// <para>把被跟踪的表面提到其所在层的栈顶，不影响其他层。</para>
    /// </summary>
    /// <param name="item">The token identifying the surface. <para>标识该表面的标记。</para></param>
    /// <returns>
    /// <see langword="true"/> when the surface was tracked; <see langword="false"/> when it is not in
    /// the stack.
    /// <para>表面被跟踪时返回 <see langword="true"/>；不在栈中时返回 <see langword="false"/>。</para>
    /// </returns>
    public bool Activate(T item)
    {
        ArgumentNullException.ThrowIfNull(item);
        foreach (var stack in _layers)
        {
            for (var index = 0; index < stack.Count; index++)
            {
                if (!ReferenceEquals(stack[index].Item, item))
                {
                    continue;
                }

                if (index != stack.Count - 1)
                {
                    var entry = stack[index];
                    stack.RemoveAt(index);
                    stack.Add(entry);
                }

                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Reports whether a surface is currently tracked.
    /// <para>报告某个表面当前是否被跟踪。</para>
    /// </summary>
    /// <param name="item">The token identifying the surface. <para>标识该表面的标记。</para></param>
    /// <returns><see langword="true"/> when the surface is in the stack.<para>表面在栈中时返回 <see langword="true"/>。</para></returns>
    public bool Contains(T item)
    {
        ArgumentNullException.ThrowIfNull(item);
        foreach (var stack in _layers)
        {
            foreach (var entry in stack)
            {
                if (ReferenceEquals(entry.Item, item))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Copies the entries of one layer, bottom first, without exposing the internal storage.
    /// <para>复制某一层的条目（栈底在前），不暴露内部存储。</para>
    /// </summary>
    /// <param name="layer">The layer to read. <para>要读取的层。</para></param>
    /// <returns>A new array holding that layer's entries; empty when the layer is unoccupied.<para>该层条目的新数组；该层未占用时为空。</para></returns>
    public IReadOnlyList<ModalEntry<T>> Snapshot(PresentLayer layer) => [.. _layers[LayerIndex(layer)]];

    /// <summary>
    /// Removes every tracked surface, as when the workspace is reloaded.
    /// <para>移除所有被跟踪的表面，例如工作区被重新载入时。</para>
    /// </summary>
    /// <returns>The removed entries, top first, so the caller can deliver their close results.<para>被移除的条目（栈顶在前），供调用方传递各自的关闭结果。</para></returns>
    public IReadOnlyList<ModalEntry<T>> Clear()
    {
        var removed = new List<ModalEntry<T>>(Count);
        while (Pop(out var entry))
        {
            removed.Add(entry);
        }

        return removed;
    }

    /// <summary>
    /// Converts a layer to its zero-based index into the backing stacks.
    /// <para>把层转换为内部栈的从 0 开始的下标。</para>
    /// </summary>
    /// <param name="layer">The layer to convert. <para>要转换的层。</para></param>
    /// <returns>The zero-based stack index. <para>从 0 开始的栈下标。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="layer"/> is not a defined value.<para><paramref name="layer"/> 不是已定义值时抛出。</para></exception>
    private static int LayerIndex(PresentLayer layer) => layer switch
    {
        PresentLayer.Sheet => 0,
        PresentLayer.Card => 1,
        PresentLayer.Page => 2,
        _ => throw new ArgumentOutOfRangeException(nameof(layer), layer, "Unknown presentation layer.")
    };
}