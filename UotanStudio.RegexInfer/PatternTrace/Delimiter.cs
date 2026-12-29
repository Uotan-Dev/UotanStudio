namespace UotanStudio.RegexInfer.PatternTrace;

internal readonly struct Delimiter
{
    /// <summary>Creates a delimiter with a run length and direction. <para>使用重复长度和方向创建分隔符。</para></summary>
    /// <param name="text">The literal delimiter text, unescaped. <para>未转义的分隔符字面文本。</para></param>
    /// <param name="expectedRunLength">How many output characters this delimiter claims from the side it faces. <para>该分隔符从其所朝一侧索取的输出字符数。</para></param>
    /// <param name="facesRight"><see langword="true"/> for a trailing delimiter, <see langword="false"/> for a leading one. <para>尾部分隔符为 <see langword="true"/>，首部分隔符为 <see langword="false"/>。</para></param>
    public Delimiter(string text, int expectedRunLength, bool facesRight)
    {
        Text = text;
        ExpectedRunLength = expectedRunLength;
        FacesRight = facesRight;
    }

    /// <summary>The literal delimiter text, unescaped. <para>未转义的分隔符字面文本。</para></summary>
    public string Text { get; }

    /// <summary>How many output characters this delimiter claims from the side it faces. <para>该分隔符从其所朝一侧索取的输出字符数。</para></summary>
    public int ExpectedRunLength { get; }

    /// <summary>Whether this is a trailing delimiter. <para>是否为尾部分隔符。</para></summary>
    public bool FacesRight { get; }
}