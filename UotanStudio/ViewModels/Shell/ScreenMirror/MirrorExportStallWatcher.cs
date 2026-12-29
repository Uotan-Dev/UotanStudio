namespace UotanStudio.ViewModels.Shell.ScreenMirror;

internal sealed class MirrorExportStallWatcher
{
    internal const long StallMilliseconds = 3000;

    private long _baselineTicks;
    private long _baselineComposited;
    private bool _triggered;

    /// <summary>
    /// Feeds one arrived video packet. Returns <see langword="true"/> exactly once when packets have arrived for
    /// <see cref="StallMilliseconds"/> while composition coverage stayed asserted and the composited-frame counter
    /// never advanced. Dropping coverage or observing progress re-arms the window instead of triggering.
    /// <para>喂数据包。当数据包在合成覆盖保持有效且完成帧计数从未前进的状态下持续到达满
    /// <see cref="StallMilliseconds"/> 时，恰好返回一次 <see langword="true"/>。覆盖被撤销或观察到进展都会
    /// 重置观察窗口而不是触发。</para>
    /// </summary>
    /// <param name="nowTicks">Monotonic environment tick count of this packet.
    /// <para>本数据包的单调环境计时。</para></param>
    /// <param name="compositedFrames">The presenter's completed composition-frame counter.
    /// <para>呈现器的已完成合成帧计数。</para></param>
    /// <param name="compositionCovering">Whether composition presentation currently claims the video area.
    /// <para>合成呈现当前是否声称持有视频区域。</para></param>
    internal bool OnPacketArrived(long nowTicks, long compositedFrames, bool compositionCovering)
    {
        if (_triggered || !compositionCovering)
        {
            _baselineTicks = 0;
            return false;
        }

        if (_baselineTicks == 0 || compositedFrames != _baselineComposited)
        {
            _baselineTicks = nowTicks;
            _baselineComposited = compositedFrames;
            return false;
        }

        if (nowTicks - _baselineTicks < StallMilliseconds)
        {
            return false;
        }

        _triggered = true;
        return true;
    }
}