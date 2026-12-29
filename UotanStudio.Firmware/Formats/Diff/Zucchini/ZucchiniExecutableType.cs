namespace UotanStudio.Firmware.Formats.Diff.Zucchini;

internal enum ZucchiniExecutableType : uint
{
    /// <summary>
    /// NoOp element: the patch stores equivalence runs and raw deltas only, with no executable-specific model.
    /// <para>NoOp 元素：补丁仅保存等价串与原始增量，不含可执行文件专用模型。</para>
    /// </summary>
    Raw = 0x704F6F4E
}