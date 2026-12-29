namespace UotanStudio.FileSystem.Erofs.Planner;

internal interface IErofsPlannerDevice
{
    /// <summary>
    /// Pads a tail region: the planner always asks for zero-filled padding so the remaining bytes of a flushed
    /// block read back as zeros.
    /// <para>填充尾部区域：规划器总是要求零填充，使刷出块剩余字节读回为零。</para>
    /// </summary>
    /// <param name="offset">Byte offset of the region to pad. <para>待填充区域的字节偏移。</para></param>
    /// <param name="length">Length in bytes to pad. <para>待填充的字节长度。</para></param>
    /// <param name="zeroOut"><see langword="true"/> to store zeros; <see langword="false"/> allows a
    /// punch-hole style reservation. <para><see langword="true"/> 表示写入零；<see langword="false"/> 允许
    /// 采用打洞式预留。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status from
    /// <see cref="ErofsPlannerStatus"/>. <para>返回 <see cref="ErofsPlannerStatus.Success"/> 或
    /// <see cref="ErofsPlannerStatus"/> 中的负状态。</para></returns>
    int Fallocate(ulong offset, int length, bool zeroOut);
}