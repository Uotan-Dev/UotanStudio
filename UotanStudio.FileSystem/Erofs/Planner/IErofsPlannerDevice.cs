namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// The byte sink the flush path pads blocks through, covering only what block flushing needs of
/// <c>struct erofs_vfile</c>: making room at an offset, which is all the buffer manager asks of it.
/// Implementations write into the image being built and must extend it when the offset is past the current end.
/// <para>刷出路径用于填充块的字节出口，只覆盖块刷出所需的 <c>struct erofs_vfile</c> 语义：按偏移留出空间，
/// 这也是缓冲管理器对它的全部要求。实现写入正在构建的镜像，并在偏移超过当前末尾时扩展它。</para>
/// </summary>
internal interface IErofsPlannerDevice
{
    /// <summary>
    /// Pads a tail region, mirroring <c>erofs_io_fallocate(vf, offset, len, zeroout)</c>: the planner always
    /// asks for zero-filled padding so the remaining bytes of a flushed block read back as zeros.
    /// <para>填充尾部区域，对应 <c>erofs_io_fallocate(vf, offset, len, zeroout)</c>：规划器总是要求零填充，
    /// 使刷出块剩余字节读回为零。</para>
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