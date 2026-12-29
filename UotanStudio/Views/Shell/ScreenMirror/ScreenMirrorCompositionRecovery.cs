namespace UotanStudio.Views.Shell.ScreenMirror;

internal sealed class ScreenMirrorCompositionRecovery
{
    private readonly Lock _gate = new();
    private int _generation;
    private bool _failed;
    private bool _terminal;

    internal int Generation
    {
        get
        {
            lock (_gate) return _generation;
        }
    }

    internal bool Failed
    {
        get
        {
            lock (_gate) return _failed;
        }
    }

    internal bool IsTerminal
    {
        get
        {
            lock (_gate) return _terminal;
        }
    }

    /// <summary>
    /// Starts a probe and returns its generation, or 0 when probing is not allowed.
    /// <para>开始一次探测并返回其代际；不允许探测时返回 0。</para>
    /// </summary>
    /// <returns>
    /// The generation the probe must match, or 0 for a terminal compositor.
    /// <para>探测必须匹配的代际；合成器终止性失败时为 0。</para>
    /// </returns>
    internal int BeginAttach()
    {
        lock (_gate)
        {
            if (_terminal) return 0;
            _failed = false;
            return ++_generation;
        }
    }

    /// <summary>
    /// Returns whether a probe or presentation still owns the current generation.
    /// <para>返回探测或呈现是否仍持有当前代际。</para>
    /// </summary>
    /// <param name="generation">Generation captured before the asynchronous step.
    /// <para>异步步骤之前捕获的代际。</para></param>
    /// <returns>
    /// True when no detach or newer attach happened since <paramref name="generation"/> was returned.
    /// <para>自 <paramref name="generation"/> 返回以来没有分离或更新的挂载时为真。</para>
    /// </returns>
    internal bool IsCurrent(int generation)
    {
        lock (_gate) return generation != 0 && generation == _generation;
    }

    /// <summary>
    /// Invalidates the installed surface and returns the new generation.
    /// <para>使已安装表面失效，并返回新的代际。</para>
    /// </summary>
    /// <returns>
    /// The generation after the detach.
    /// <para>分离后的代际。</para>
    /// </returns>
    internal int BeginDetach()
    {
        lock (_gate)
        {
            return ++_generation;
        }
    }

    /// <summary>
    /// Records a successful attach and clears the failure state.
    /// <para>记录一次成功挂载并清除失败状态。</para>
    /// </summary>
    internal void RecordAttached()
    {
        lock (_gate) _failed = false;
    }

    /// <summary>
    /// Records a failed attach or presentation and reports whether it is the first failure since the last
    /// successful attach.
    /// <para>记录一次失败的挂载或呈现，并报告它是否是自上次成功挂载以来的首次失败。</para>
    /// </summary>
    /// <param name="terminal">Whether the compositor cannot provide a surface this session.
    /// <para>合成器本会话是否已不可能提供表面。</para></param>
    /// <returns>
    /// True for the first failure of the current episode; callers log and notify only once.
    /// <para>当前失败过程的首次失败为真；调用方只记录与通知一次。</para>
    /// </returns>
    internal bool RecordFailure(bool terminal)
    {
        lock (_gate)
        {
            var first = !_failed;
            _failed = true;
            if (terminal) _terminal = true;
            return first;
        }
    }
}